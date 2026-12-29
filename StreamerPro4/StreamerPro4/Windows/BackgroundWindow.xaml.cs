using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>
/// Escoger un fondo animado. Las muestras se mueven con los colores y la velocidad escogidos: las dibuja la misma tarjeta
/// de video con el mismo efecto que sale al aire, pero chiquitas y aparte. Nada cambia en la escena hasta aceptar.
/// </summary>
public partial class BackgroundWindow : Window
{
    const int CardW = 288, CardH = 162;

    readonly ObsEngine _engine;
    /// <summary>Lo que se está escogiendo.</summary>
    public SourceConfig Draft { get; }
    /// <summary>Se aceptó: con esto se crea o se cambia la fuente.</summary>
    public event Action<SourceConfig>? Accepted;
    /// <summary>Cómo tienen que verse las muestras. Lo cambia la interfaz y lo lee la tarea que las dibuja.</summary>
    volatile BackgroundLook _look;
    // Solo los toca la tarea que dibuja (una a la vez).
    ObsBackgroundSheet? _sheet;
    BackgroundLook? _shown;
    int _stillFor;
    readonly List<WriteableBitmap> _cards = new();
    readonly List<Action> _show = new(); // ponen los controles de color según el borrador
    /// <summary>Tiempo entre cuadros (ms): fluidas (60 por segundo), o 30 si se está al aire.</summary>
    readonly double _pace;
    /// <summary>Hasta dónde puede bajar en una computadora apretada: 15 por segundo, o 5 si se está al aire.</summary>
    readonly double _slowest;
    double _next, _cost;
    /// <summary>Tarjetitas que se quedaron con el cuadro anterior porque la pantalla las estaba copiando, y cuántas veces se pintó cada una.</summary>
    readonly bool[] _stale;
    readonly int[] _written;
    /// <summary>Quietas y ya pintadas: no se pide nada hasta que cambie algo.</summary>
    bool _idle;
    readonly int _pxW;
    bool _busy, _closed, _loading = true;
    Task _last = Task.CompletedTask;

    /// <summary>Cuántas veces se pintó la muestra que menos (autotest).</summary>
    public int Painted => _written.Min();
    /// <summary>Lo que cuesta un cuadro de todas las muestras (pedirlo y pintarlo), en ms (promedio).</summary>
    public double CostMs => _cost;

    /// <param name="onAir">Transmitiendo o grabando: las muestras van a la mitad de los cuadros.</param>
    public BackgroundWindow(ObsEngine engine, SourceConfig? current, bool onAir = false)
    {
        InitializeComponent();
        _engine = engine;
        Draft = new SourceConfig { Kind = SourceKind.Color, Name = L.T("s.tipo.fondo") };
        if (current != null) AnimatedBackgrounds.Copy(current, Draft);
        else AnimatedBackgrounds.Set(Draft, AnimatedBackgrounds.Aurora, "", "", "", 1);
        _look = SourceFactory.BackgroundLookOf(Draft) with { Kind = 0 };
        (_pace, _slowest) = onAir ? (1000 / 30.0, 1000 / 5.0) : (1000 / 60.0, 1000 / 15.0);
        BotonAceptar.SetResourceReference(ContentProperty, current == null ? "s.fondo.poner" : "s.guardar");
        MaxHeight = SystemParameters.WorkArea.Height - 16; // en una pantalla chica, lo del medio se desliza
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);

        // Nítidas también con la pantalla al 150 % (16:9 exacto: múltiplo de 16).
        double scale = Math.Clamp(VisualTreeHelper.GetDpi(Application.Current.MainWindow ?? (Visual)this).DpiScaleX, 1, 2);
        _pxW = (int)Math.Round(CardW * scale / 16) * 16;
        foreach (var kind in AnimatedBackgrounds.All)
        {
            var bmp = new WriteableBitmap(_pxW, _pxW * 9 / 16, 96, 96, PixelFormats.Bgr32, null);
            _cards.Add(bmp);
            var card = new RadioButton { Style = (Style)FindResource("Muestra"), Tag = kind, Content = L.T("s.fondo." + kind), IsChecked = kind == AnimatedBackgrounds.KindOf(Draft),
                Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill } };
            card.Checked += (_, _) => Change(kind: kind);
            Fondos.Children.Add(card);
        }
        (_stale, _written) = (new bool[_cards.Count], new int[_cards.Count]);
        foreach (var p in AnimatedBackgrounds.Palettes) Paletas.Children.Add(PaletteButton(p));
        ColorRow("s.fondo.a", AnimatedBackgrounds.ColorA, "#FF5A1F", "#FF2D55", "#FFD23F", "#2FD39A", "#22D3EE", "#FF4FD8");
        ColorRow("s.fondo.b", AnimatedBackgrounds.ColorB, "#2458FF", "#6A2BFF", "#0E8F5C", "#B3123B", "#0E7490", "#4B5DFF");
        ColorRow("s.fondo.c", AnimatedBackgrounds.ColorC, "#FFFFFF", "#FFF1D0", "#CFE8FF", "#FFD6EC", "#D8FFE6", "#FFD23F");
        Velocidad.Value = AnimatedBackgrounds.SpeedOf(Draft) * 100;
        _loading = false;
        ShowAll();

        Loaded += (_, _) => { if (!_closed) CompositionTarget.Rendering += Tick; };
        Closed += async (_, _) =>
        {
            _closed = true;
            CompositionTarget.Rendering -= Tick;
            await _last; // Paint nunca lanza
            if (_sheet is { } s) await Task.Run(s.Dispose);
        };
    }

    // ================================================================ las muestras

    /// <summary>
    /// Va con la pantalla, no con un reloj aparte: así el movimiento sale parejo. Pide el próximo cuadro si el anterior ya llegó, y si
    /// a esta computadora le cuesta, baja sola el paso (nunca más de la cuarta parte del tiempo).
    /// </summary>
    void Tick(object? sender, EventArgs e)
    {
        if (_busy || _closed || _idle || WindowState == WindowState.Minimized) return;
        double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, pace = Math.Clamp(_cost * 4, _pace, _slowest);
        if (now < _next - 3) return; // las pantallas no caen exacto en 60
        _next = Math.Max(_next + pace, now);
        _busy = true;
        _last = Paint();
    }

    async Task Paint()
    {
        try
        {
            var look = _look;
            var (got, ms, still) = await Task.Run(() => NextSheet(look));
            // Quietas: no se para hasta que todas tengan el último cuadro (las que falten se copian sin volver a pedirlo).
            bool pending = still && _stale.Contains(true);
            _idle = still && !pending && ReferenceEquals(look, _look);
            if (!got && !pending || _closed || _sheet is not { } s) return;
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < _cards.Count; i++)
            {
                if (!got && !_stale[i]) continue;
                // Si la pantalla todavía está copiando esa tarjetita, WritePixels se quedaría esperando (~0.2 s) y trancaría la interfaz: queda para el próximo cuadro.
                if (_stale[i] = !_cards[i].TryLock(new Duration(TimeSpan.Zero))) continue;
                try { _cards[i].WritePixels(new Int32Rect(0, 0, s.Width, s.Height), s.Pixels, s.Width * 4, i * s.Height * s.Width * 4); _written[i]++; }
                finally { _cards[i].Unlock(); }
            }
            if (!got) return;
            _cost += (ms + Ms(t) - _cost) * 0.1;
        }
        catch (Exception ex) { AppLog.Warn($"[fondo] las muestras no se pudieron dibujar: {ex.Message}"); CompositionTarget.Rendering -= Tick; }
        finally { _busy = false; }
    }

    /// <summary>Fuera de la interfaz. Los cambios de color se aplican aquí, así mover la velocidad nunca espera por la tarjeta.</summary>
    (bool got, double ms, bool still) NextSheet(BackgroundLook look)
    {
        var kinds = Enumerable.Range(0, AnimatedBackgrounds.All.Length);
        if (_sheet == null) _sheet = new ObsBackgroundSheet(_engine, kinds.Select(k => look with { Kind = k }).ToList(), _pxW);
        else if (_shown != look) foreach (int k in kinds) _sheet.Set(k, look with { Kind = k });
        if (_shown != look || look.Speed > 0) _stillFor = 0;
        _shown = look;
        if (_stillFor >= 4) return (false, 0, true);
        long t = Stopwatch.GetTimestamp();
        bool got = _sheet.Next();
        if (got) _stillFor++;
        return (got, Ms(t), false);
    }

    static double Ms(long since) => (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;

    // ================================================================ lo que se escoge

    void Change(string? kind = null, string? a = null, string? b = null, string? c = null, double? speed = null)
    {
        if (_loading) return;
        AnimatedBackgrounds.Set(Draft, kind ?? AnimatedBackgrounds.KindOf(Draft), a ?? Color(AnimatedBackgrounds.ColorA), b ?? Color(AnimatedBackgrounds.ColorB),
            c ?? Color(AnimatedBackgrounds.ColorC), speed ?? AnimatedBackgrounds.SpeedOf(Draft));
        ShowAll();
        _look = SourceFactory.BackgroundLookOf(Draft) with { Kind = 0 };
        _idle = false;
    }

    string Color(string key) => AnimatedBackgrounds.ColorOf(Draft, key);
    static Color Rgb(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    void ShowAll()
    {
        _loading = true;
        foreach (var show in _show) show();
        int v = (int)Math.Round(AnimatedBackgrounds.SpeedOf(Draft) * 100);
        VelocidadTexto.Text = v == 0 ? L.T("s.fondo.quieto") : v + " %";
        _loading = false;
    }

    RadioButton PaletteButton(AnimatedBackgrounds.Palette p)
    {
        var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        foreach (var hex in new[] { p.A, p.B, p.C })
            dots.Children.Add(new Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Rgb(hex)), Margin = new Thickness(0, 0, 3, 0) });
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(dots);
        content.Children.Add(new TextBlock { Text = L.T("s.fondo.paleta." + p.Id), VerticalAlignment = VerticalAlignment.Center });
        var b = new RadioButton { Style = (Style)FindResource("Pastilla"), GroupName = "paleta", Tag = p.Id, Content = content, Margin = new Thickness(0, 0, 6, 6) };
        b.Checked += (_, _) => Change(a: p.A, b: p.B, c: p.C);
        _show.Add(() => b.IsChecked = Color(AnimatedBackgrounds.ColorA) == p.A && Color(AnimatedBackgrounds.ColorB) == p.B && Color(AnimatedBackgrounds.ColorC) == p.C);
        return b;
    }

    void ColorRow(string label, string key, params string[] ready)
    {
        var title = new TextBlock { Text = L.T(label), Style = (Style)FindResource("T.Tenue"), Margin = new Thickness(0, 4, 0, 3) };
        var row = new WrapPanel();
        var hex = new TextBox { Width = 84, MaxLength = 7, VerticalAlignment = VerticalAlignment.Center, Tag = key };
        hex.SetResourceReference(ToolTipProperty, "s.estilo.color.hex");
        void Put(string v)
        {
            if (key == AnimatedBackgrounds.ColorA) Change(a: v); else if (key == AnimatedBackgrounds.ColorB) Change(b: v); else Change(c: v);
        }
        var buttons = new List<Button>();
        foreach (var c in ready)
        {
            var b = new Button { Style = (Style)FindResource("MuestraColor"), CommandParameter = c, ToolTip = c, Margin = new Thickness(0, 0, 5, 4), Background = new SolidColorBrush(Rgb(c)) };
            b.Click += (_, _) => Put(c);
            buttons.Add(b);
            row.Children.Add(b);
        }
        hex.TextChanged += (_, _) => { if (!_loading && BorderPalette.Normalize(hex.Text) is { } c) Put(c); };
        row.Children.Add(hex);
        Propios.Children.Add(title);
        Propios.Children.Add(row);
        _show.Add(() =>
        {
            string now = Color(key);
            foreach (var b in buttons) b.Tag = (string)b.CommandParameter == now ? "True" : "";
            if (BorderPalette.Normalize(hex.Text) != now) hex.Text = now; // escribiendo no se le cambia lo escrito
        });
    }

    void Velocidad_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => Change(speed: Velocidad.Value / 100);

    // ================================================================ cerrar

    public void Accept()
    {
        Accepted?.Invoke(Draft);
        Close();
    }

    void Aceptar_Click(object sender, RoutedEventArgs e) => Accept();
    void Cancelar_Click(object sender, RoutedEventArgs e) => Close();
}
