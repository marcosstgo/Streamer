using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>
/// Escribir un título y escoger su estilo. Las muestras son el mismo título que sale al aire (misma letra, mismo efecto), en chiquito
/// y repitiendo la entrada. Nada cambia en la escena hasta aceptar.
/// </summary>
public partial class TitleWindow : Window
{
    const int CardW = 300, Behind = 0x141B2B;
    /// <summary>Cada cuánto vuelve a entrar una muestra (segundos).</summary>
    const double Loop = 5.5;

    /// <summary>Lo que se está escogiendo.</summary>
    public SourceConfig Draft { get; }
    /// <summary>Se aceptó: con esto se crea o se cambia la fuente.</summary>
    public event Action<SourceConfig>? Accepted;

    readonly ObsEngine _engine;
    readonly SamplePlayer _player;
    readonly string _id = "muestra" + Guid.NewGuid().ToString("N")[..8];
    readonly int _pxW;
    readonly TitleArtwork?[] _arts = new TitleArtwork?[Titles.Styles.Length]; // solo las toca el hilo de las letras
    /// <summary>WPF dibuja las letras en un hilo con su propio Dispatcher; aparte, para que escribir no se tranque en una computadora modesta.</summary>
    readonly Dispatcher _maker = MakerThread();
    bool _making, _again;
    volatile bool _closed;
    /// <summary>Las muestras que hay que enseñar. Las cambia la interfaz y las lee la tarea que las dibuja.</summary>
    volatile TitleArtwork[] _wanted = Array.Empty<TitleArtwork>();
    TitleArtwork[]? _shown; // solo la toca la tarea que dibuja
    /// <summary>Escribiendo: se espera a que pare un momento antes de volver a dibujar las letras.</summary>
    readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly List<Action> _show = new();
    bool _loading = true;

    /// <summary>Cuántas veces se pintaron las muestras (autotest).</summary>
    public int Painted => _player.Painted;
    public double CostMs => _player.CostMs;
    public IReadOnlyList<double> Costs => _player.Costs;
    /// <summary>Lo que tardó en hacer las letras de todas las muestras la última vez (ms).</summary>
    public double LettersMs { get; private set; }

    public TitleWindow(ObsEngine engine, SourceConfig? current, bool onAir = false)
    {
        InitializeComponent();
        _engine = engine;
        Draft = new SourceConfig { Kind = SourceKind.Image, Name = L.T("s.tipo.titulo") };
        string[] phrases = L.T("s.titulo.frases").Split('|');
        if (current != null) Titles.Copy(current, Draft);
        else Titles.Set(Draft, Titles.Elegant, phrases[0]);
        BotonAceptar.SetResourceReference(ContentProperty, current == null ? "s.fondo.poner" : "s.guardar");
        MaxHeight = SystemParameters.WorkArea.Height - 16;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);

        double scale = Math.Clamp(VisualTreeHelper.GetDpi(Application.Current.MainWindow ?? (Visual)this).DpiScaleX, 1, 2);
        _pxW = (int)Math.Round(CardW * scale / 12) * 12; // 3:1 exacto
        var cards = new List<WriteableBitmap>();
        foreach (var s in Titles.Styles)
        {
            var bmp = new WriteableBitmap(_pxW, _pxW * Titles.Height / Titles.Width, 96, 96, PixelFormats.Bgr32, null);
            cards.Add(bmp);
            var card = new RadioButton { Style = (Style)FindResource("Muestra"), Tag = s.Id, Content = L.T("s.titulo." + s.Id), IsChecked = s.Id == Titles.StyleOf(Draft).Id,
                Background = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill } };
            card.Checked += (_, _) => Change(style: s.Id);
            Estilos.Children.Add(card);
        }
        foreach (var p in phrases)
        {
            var b = new Button { Style = (Style)FindResource("BotonSecundario"), Content = p, FontSize = 12, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => { Frase.Text = p; Frase.CaretIndex = p.Length; };
            Frases.Children.Add(b);
        }
        Letra.Items.Add(new ComboBoxItem { Tag = "", Content = L.T("s.titulo.delestilo") });
        foreach (var f in Titles.Fonts)
            Letra.Items.Add(new ComboBoxItem { Tag = f.Id, Content = f.Family.Replace("SP4 ", ""), FontFamily = TitleArt.Family(f), FontSize = f.Id == "arcade" ? 11 : 15 });
        ColorRow("s.titulo.a", Titles.ColorA, _ => true, "#FFFFFF", "#FFE7D6", "#FF7A3D", "#FFD23F", "#2FD39A", "#22D3EE", "#FF4FD8");
        ColorRow("s.titulo.b", Titles.ColorB, s => s.UsesB, "#FF5A1F", "#FF2D55", "#FFD23F", "#2F63FF", "#6A2BFF", "#22D3EE", "#FFFFFF");
        ColorRow("s.titulo.c", Titles.ColorC, s => s.UsesC, "#FFC9A8", "#FF7A45", "#FFD23F", "#2FD39A", "#22D3EE", "#FF4FD8", "#FFFFFF");
        MinutesRow(1, 3, 5, 10, 15, 30);
        Frase.Text = Titles.TextOf(Draft);
        ShowAll();
        _loading = false;
        _player = new SamplePlayer(this, cards, onAir, NextSheet);
        Letters();
        _typing.Tick += (_, _) => { _typing.Stop(); Letters(); };
        Loaded += (_, _) => { Frase.Focus(); Frase.SelectAll(); };
        Closed += (_, _) => { _closed = true; _typing.Stop(); _maker.BeginInvokeShutdown(DispatcherPriority.Background); };
    }

    // ================================================================ las muestras

    static Dispatcher MakerThread()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "letras de los títulos", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    }

    /// <summary>Las letras de cada muestra, fuera de la interfaz. Si llega otro cambio mientras se hacen, al terminar se hace solo el último.</summary>
    async void Letters()
    {
        _again = true;
        if (_making) return;
        _making = true;
        while (_again && !_closed)
        {
            _again = false;
            var draft = new SourceConfig { Kind = SourceKind.Image };
            Titles.Copy(Draft, draft);
            try
            {
                var (arts, ms) = await _maker.InvokeAsync(() => Make(draft));
                if (_closed) break;
                (_wanted, LettersMs) = (arts, ms);
                _player.Wake();
            }
            catch (OperationCanceledException) { } // se cerró la ventana
            catch (Exception ex) { AppLog.Warn($"[titulos] no se pudieron hacer las letras: {ex.Message}"); } // si hubo otro cambio mientras tanto, ese sí se hace
        }
        _making = false;
    }

    /// <summary>En el hilo de las letras. Lo que no cambió se queda.</summary>
    (TitleArtwork[] Arts, double Ms) Make(SourceConfig draft)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < _arts.Length && !_closed; i++)
        {
            draft.Settings[Titles.Key] = Titles.Styles[i].Id;
            _arts[i] = TitleArt.Build(draft, _pxW / (double)Titles.Width, _arts[i], Loop);
        }
        return (_arts.ToArray()!, clock.Elapsed.TotalMilliseconds);
    }

    /// <summary>Fuera de la interfaz.</summary>
    (ObsSampleSheet?, bool Moves) NextSheet(ObsSampleSheet? sheet)
    {
        var want = _wanted;
        if (want.Length == 0) return (sheet, false); // las primeras letras todavía se están haciendo
        bool changed = _shown != want;
        if (sheet == null) sheet = new ObsSampleSheet(_engine, ObsTitle.TypeId, want.Select((a, i) => ObsTitle.Settings(_id + i, a)).ToList(), Titles.Width, Titles.Height, _pxW, Behind);
        else if (changed) for (int i = 0; i < want.Length; i++) if (!ReferenceEquals(_shown![i], want[i])) sheet.Set(i, ObsTitle.Settings(_id + i, want[i]));
        _shown = want;
        return (sheet, changed || want[0].Animated);
    }

    // ================================================================ lo que se escoge

    void Change(string? style = null, string? font = null, string? a = null, string? b = null, string? c = null, bool? animated = null, string? text = null, int? minutes = null)
    {
        if (_loading) return;
        string Now(string key) => Titles.Get(Draft, key);
        Titles.Set(Draft, style ?? Titles.StyleOf(Draft).Id, text ?? Now(Titles.Text), font ?? Now(Titles.Font), a ?? Now(Titles.ColorA), b ?? Now(Titles.ColorB), c ?? Now(Titles.ColorC), animated ?? Titles.IsAnimated(Draft), minutes ?? Titles.MinutesOf(Draft));
        if (text != null) { BotonAceptar.IsEnabled = Titles.TextOf(Draft).Length > 0; _typing.Stop(); _typing.Start(); return; }
        ShowAll();
        if (style == null) Letters(); // otro estilo no cambia las muestras: ya están todas
    }

    void ShowAll()
    {
        bool was = _loading;
        _loading = true;
        foreach (var show in _show) show();
        string font = Titles.Get(Draft, Titles.Font);
        Letra.SelectedItem = Letra.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == font);
        Animado.IsChecked = Titles.IsAnimated(Draft);
        ColoresDelEstilo.Visibility = new[] { Titles.ColorA, Titles.ColorB, Titles.ColorC }.Any(k => Titles.Get(Draft, k) != "") ? Visibility.Visible : Visibility.Hidden;
        _loading = was;
    }

    void ColorRow(string label, string key, Func<TitleStyle, bool> used, params string[] ready)
    {
        static Color Rgb(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        var all = new StackPanel { Tag = key };
        var row = new WrapPanel();
        var hex = new TextBox { Width = 84, MaxLength = 7, VerticalAlignment = VerticalAlignment.Center, Tag = key };
        hex.SetResourceReference(ToolTipProperty, "s.estilo.color.hex");
        void Put(string v)
        {
            if (key == Titles.ColorA) Change(a: v); else if (key == Titles.ColorB) Change(b: v); else Change(c: v);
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
        all.Children.Add(new TextBlock { Text = L.T(label), Style = (Style)FindResource("T.Tenue"), Margin = new Thickness(0, 4, 0, 3) });
        all.Children.Add(row);
        Colores.Children.Add(all);
        _show.Add(() =>
        {
            all.Visibility = used(Titles.StyleOf(Draft)) ? Visibility.Visible : Visibility.Collapsed;
            string now = Titles.ColorOf(Draft, key);
            foreach (var b in buttons) b.Tag = (string)b.CommandParameter == now ? "True" : "";
            if (BorderPalette.Normalize(hex.Text) != now) hex.Text = now; // escribiendo no se le cambia lo escrito
        });
    }

    /// <summary>Los minutos de la cuenta regresiva: los de siempre con un clic, o los que se escriban.</summary>
    void MinutesRow(params int[] ready)
    {
        var other = new TextBox { Name = "OtrosMinutos", Width = 52, MaxLength = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        var buttons = new List<Button>();
        foreach (int m in ready)
        {
            var b = new Button { Content = m.ToString(), Tag = m, FontSize = 12, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => Change(minutes: m);
            buttons.Add(b);
            Minutos.Children.Add(b);
        }
        other.TextChanged += (_, _) => { if (!_loading && int.TryParse(other.Text, out int m) && m is >= 1 and <= Titles.MaxMinutes) Change(minutes: m); };
        Minutos.Children.Add(other);
        _show.Add(() =>
        {
            var style = Titles.StyleOf(Draft);
            Cuenta.Visibility = style.Counts ? Visibility.Visible : Visibility.Collapsed;
            NotaVidrio.Visibility = style.Sub > 0 ? Visibility.Visible : Visibility.Collapsed;
            int now = Titles.MinutesOf(Draft);
            foreach (var b in buttons) b.Style = (Style)FindResource((int)b.Tag == now ? "BotonPrimario" : "BotonSecundario");
            if (!int.TryParse(other.Text, out int typed) || typed != now) other.Text = now.ToString();
        });
    }

    void Frase_Changed(object sender, TextChangedEventArgs e) => Change(text: Frase.Text);
    void Letra_Changed(object sender, SelectionChangedEventArgs e) { if (Letra.SelectedItem is ComboBoxItem i) Change(font: (string)i.Tag); }
    void Animado_Changed(object sender, RoutedEventArgs e) => Change(animated: Animado.IsChecked == true);
    void ColoresDelEstilo_Click(object sender, RoutedEventArgs e) => Change(a: "", b: "", c: "");

    // ================================================================ cerrar

    public void Accept()
    {
        if (Titles.TextOf(Draft).Length == 0) return;
        Accepted?.Invoke(Draft);
        Close();
    }

    void Aceptar_Click(object sender, RoutedEventArgs e) => Accept();
    void Cancelar_Click(object sender, RoutedEventArgs e) => Close();
}
