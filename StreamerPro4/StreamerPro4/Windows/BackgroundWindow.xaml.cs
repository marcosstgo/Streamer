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
    BackgroundLook? _shown; // solo la toca la tarea que dibuja
    readonly List<WriteableBitmap> _cards = new();
    readonly List<Action> _show = new(); // ponen los controles de color según el borrador
    readonly int _pxW;
    readonly SamplePlayer _player;
    bool _loading = true;

    /// <summary>Cuántas veces se pintaron las muestras (autotest).</summary>
    public int Painted => _player.Painted;
    /// <summary>Lo que cuesta un cuadro de todas las muestras (pedirlo y pintarlo), en ms (promedio).</summary>
    public double CostMs => _player.CostMs;

    /// <param name="onAir">Transmitiendo o grabando: las muestras van a la mitad de los cuadros.</param>
    public BackgroundWindow(ObsEngine engine, SourceConfig? current, bool onAir = false)
    {
        InitializeComponent();
        _engine = engine;
        Draft = new SourceConfig { Kind = SourceKind.Color, Name = L.T("s.tipo.fondo") };
        if (current != null) AnimatedBackgrounds.Copy(current, Draft);
        else AnimatedBackgrounds.Set(Draft, AnimatedBackgrounds.Aurora, "", "", "", 1);
        _look = SourceFactory.BackgroundLookOf(Draft) with { Kind = 0 };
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
        foreach (var p in AnimatedBackgrounds.Palettes) Paletas.Children.Add(PaletteButton(p));
        ColorRow("s.fondo.a", AnimatedBackgrounds.ColorA, "#FF5A1F", "#FF2D55", "#FFD23F", "#2FD39A", "#22D3EE", "#FF4FD8");
        ColorRow("s.fondo.b", AnimatedBackgrounds.ColorB, "#2458FF", "#6A2BFF", "#0E8F5C", "#B3123B", "#0E7490", "#4B5DFF");
        ColorRow("s.fondo.c", AnimatedBackgrounds.ColorC, "#FFFFFF", "#FFF1D0", "#CFE8FF", "#FFD6EC", "#D8FFE6", "#FFD23F");
        Velocidad.Value = AnimatedBackgrounds.SpeedOf(Draft) * 100;
        _loading = false;
        ShowAll();

        _player = new SamplePlayer(this, _cards, onAir, NextSheet);
    }

    /// <summary>Fuera de la interfaz. Los cambios de color se aplican aquí, así mover la velocidad nunca espera por la tarjeta.</summary>
    (ObsSampleSheet, bool Moves) NextSheet(ObsSampleSheet? sheet)
    {
        var look = _look;
        int h = _pxW * 9 / 16;
        var all = Enumerable.Range(0, AnimatedBackgrounds.All.Length).Select(k => ObsBackground.Settings(look with { Kind = k }, h));
        bool moves = _shown != look || look.Speed > 0;
        if (sheet == null) sheet = new ObsSampleSheet(_engine, ObsBackground.TypeId, all, ObsBackground.Width, ObsBackground.Height, _pxW);
        else if (_shown != look) { int i = 0; foreach (var s in all) sheet.Set(i++, s); }
        _shown = look;
        return (sheet, moves);
    }

    // ================================================================ lo que se escoge

    void Change(string? kind = null, string? a = null, string? b = null, string? c = null, double? speed = null)
    {
        if (_loading) return;
        AnimatedBackgrounds.Set(Draft, kind ?? AnimatedBackgrounds.KindOf(Draft), a ?? Color(AnimatedBackgrounds.ColorA), b ?? Color(AnimatedBackgrounds.ColorB),
            c ?? Color(AnimatedBackgrounds.ColorC), speed ?? AnimatedBackgrounds.SpeedOf(Draft));
        ShowAll();
        _look = SourceFactory.BackgroundLookOf(Draft) with { Kind = 0 };
        _player.Wake();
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
