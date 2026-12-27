using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>
/// El anuncio en pantalla: estilo, lo que dice, logo, colores, dónde, cuánto dura y cada cuánto sale. La vista previa usa los
/// mismos dibujos y la misma animación que salen al aire. Nada se guarda hasta «Guardar».
/// </summary>
public partial class AdWindow : Window
{
    readonly StudioViewModel _vm;
    readonly AdSettings _ad;
    readonly AdPreview _preview = new();
    readonly DispatcherTimer _rebuild = new() { Interval = TimeSpan.FromMilliseconds(180) };
    bool _loading = true;

    public AdWindow(StudioViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        _ad = vm.Settings.Ad.Copy();
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Vista.Children.Add(_preview);
        _rebuild.Tick += (_, _) => { _rebuild.Stop(); Rebuild(restart: false); };
        Closed += (_, _) => { _rebuild.Stop(); _preview.Stop(); };

        foreach (RadioButton b in Estilos.Children) b.IsChecked = (string)b.Tag == _ad.Style;
        foreach (RadioButton b in Sitios.Children) b.IsChecked = (string)b.Tag == _ad.Place;
        Nombre.Text = _ad.Name; Texto.Text = _ad.Text; Enlace.Text = _ad.Link; TituloQr.Text = _ad.QrTitle;
        Minutos.Text = _ad.EveryMinutes.ToString();
        Solo.IsChecked = _ad.Auto; Sonido.IsChecked = _ad.Sound;
        Segundos.Value = _ad.Seconds;
        Swatches(ColoresAcento, () => _ad.Accent, c => _ad.Accent = c, AdSettings.DefaultAccent, "#FF2D55", "#FFD23F", "#FFFFFF", "#22D3EE", "#FF4FD8", "#2FD39A", "#3B82F6", "#A855F7");
        Swatches(ColoresFondo, () => _ad.Back, c => _ad.Back = c, AdSettings.DefaultBack, "#0B0E14", "#FFFFFF", "#3B1D6E", "#7A1022", "#0F5C4C", "#FF6A3D", "#FF2D55", "#3B82F6");
        if (vm.Format == OutputFormat.Vertical) VerV.IsChecked = true;
        _loading = false;
        Rebuild(restart: true);
    }

    /// <summary>Unos colores listos (el de fábrica primero) y uno propio con su #RRGGBB.</summary>
    void Swatches(WrapPanel to, Func<string> get, Action<string> set, params string[] ready)
    {
        var hex = new TextBox { Width = 84, MaxLength = 7, Text = get(), VerticalAlignment = VerticalAlignment.Center };
        hex.SetResourceReference(ToolTipProperty, "s.estilo.color.hex");
        void Mark() { foreach (var b in to.Children.OfType<Button>()) b.Tag = string.Equals((string)b.CommandParameter, get(), StringComparison.OrdinalIgnoreCase) ? "True" : ""; }
        foreach (var c in ready)
        {
            var b = new Button { Style = (Style)FindResource("MuestraColor"), CommandParameter = c, ToolTip = c, Margin = new Thickness(0, 0, 5, 6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)) };
            b.Click += (_, _) => hex.Text = c;
            to.Children.Add(b);
        }
        hex.TextChanged += (_, _) =>
        {
            if (BorderPalette.Normalize(hex.Text) is not { } c) return;
            set(c); Mark(); Changed();
        };
        to.Children.Add(hex);
        Mark();
    }

    void Texto_Changed(object sender, TextChangedEventArgs e) => Changed();

    void Segundos_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SegundosTexto != null) SegundosTexto.Text = L.F("s.anuncio.segundos", (int)Segundos.Value);
        Changed();
    }

    void Cambio(object sender, RoutedEventArgs e) { if (!_loading) Rebuild(restart: true); }

    void Changed()
    {
        if (_loading) return;
        _rebuild.Stop(); _rebuild.Start(); // al escribir no se rehacen los dibujos en cada letra
    }

    /// <summary>Lo escrito, como quedaría guardado.</summary>
    AdSettings Read()
    {
        _ad.Style = (string)(Estilos.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag ?? AdStyles.Strip);
        _ad.Place = (string)(Sitios.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag ?? AdPlaces.BottomLeft);
        _ad.Name = Nombre.Text; _ad.Text = Texto.Text; _ad.Link = Enlace.Text; _ad.QrTitle = TituloQr.Text;
        _ad.Auto = Solo.IsChecked == true; _ad.Sound = Sonido.IsChecked == true;
        _ad.Seconds = (int)Segundos.Value;
        if (int.TryParse(Minutos.Text, out int m)) _ad.EveryMinutes = m;
        return _ad.Normalize();
    }

    void Rebuild(bool restart)
    {
        var ad = Read().Copy();
        // Solo lo que usa el estilo escogido.
        static Visibility Show(bool v) => v ? Visibility.Visible : Visibility.Collapsed;
        PanelNombre.Visibility = Show(ad.Style != AdStyles.Qr);
        PanelTituloQr.Visibility = Show(ad.Style == AdStyles.Qr);
        PanelTexto.Visibility = Show(ad.Style is AdStyles.Strip or AdStyles.Card);
        PanelEnlace.Visibility = Show(ad.Style is AdStyles.Strip or AdStyles.Qr);
        PanelLogo.Visibility = Show(ad.Style != AdStyles.Qr);
        AyudaEstilo.Text = L.T("s.anuncio.ayuda." + ad.Style);
        // La franja va de lado a lado y el logo al centro: solo miran arriba o abajo.
        bool sides = ad.Style is AdStyles.Card or AdStyles.Qr;
        SitioAbajoDer.Visibility = SitioArribaDer.Visibility = Show(sides);
        SitioAbajo.Content = L.T(sides ? "s.anuncio.sitio.ai" : "s.anuncio.sitio.a");
        SitioArriba.Content = L.T(sides ? "s.anuncio.sitio.ri" : "s.anuncio.sitio.r");
        if (!sides && AdPlaces.Right(ad.Place)) { (AdPlaces.Top(ad.Place) ? SitioArriba : SitioAbajo).IsChecked = true; return; } // vuelve a entrar aquí
        bool can = ad.CanShow(ad.Style);
        bool vertical = VerV.IsChecked == true;
        var (w, h) = vertical ? (VerticalMath.Width, VerticalMath.Height) : (1920, 1080);
        var art = AdArt.Build(ad, ad.Style, w, h);
        VistaLogo.Source = ad.LogoPath != null && !art.LogoFailed ? AdArt.LoadLogo(ad.LogoPath) : BrandLogo;
        LogoDeSP.Visibility = Show(ad.LogoPath != null);
        Aviso.Text = !can ? L.T(ad.Style == AdStyles.Qr ? "s.anuncio.falta.enlace" : "s.anuncio.falta.texto") : art.LogoFailed ? L.T("s.anuncio.sinlogo") : "";
        BotonProbar.IsEnabled = can;
        _preview.Play(can ? art : null, w, h, restart);
    }

    static readonly BitmapSource BrandLogo = new BitmapImage(new Uri("pack://application:,,,/Assets/streamerpro.png"));

    void Logo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("s.anuncio.imagen.escoger"), Filter = L.T("s.anuncio.imagen.filtro") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp" };
        if (dlg.ShowDialog(this) == true) UseLogo(dlg.FileName);
    }

    /// <summary>Pone ese logo (también lo usa el autotest).</summary>
    public void UseLogo(string? path) { _ad.LogoPath = path; Rebuild(restart: true); }

    void LogoDeSP_Click(object sender, RoutedEventArgs e) => UseLogo(null);

    /// <summary>Autotest: escoge un estilo como lo haría una persona.</summary>
    public void UseStyle(string style) { foreach (RadioButton b in Estilos.Children) if ((string)b.Tag == style) b.IsChecked = true; }

    /// <summary>Autotest: deja la vista previa quieta en ese segundo.</summary>
    public void FreezeAt(double seconds) => _preview.Freeze(seconds);

    void Probar_Click(object sender, RoutedEventArgs e) => Aviso.Text = _vm.ShowAd(trial: Read().Copy()) ?? "";

    void Cancelar_Click(object sender, RoutedEventArgs e) => Close();

    void Guardar_Click(object sender, RoutedEventArgs e) { Save(); Close(); }

    public void Save() => _vm.SaveAd(Read().Copy());
}

/// <summary>El anuncio sobre un juego de mentira, corriendo una y otra vez.</summary>
sealed class AdPreview : FrameworkElement
{
    readonly Stopwatch _clock = new();
    AdArt? _art;
    int _w = 1920, _h = 1080;
    double _frozen = double.NaN;
    bool _on;

    public void Play(AdArt? art, int w, int h, bool restart)
    {
        (_art, _w, _h) = (art, w, h);
        if (restart || !_clock.IsRunning) _clock.Restart();
        if (!_on) { CompositionTarget.Rendering += Tick; _on = true; }
        InvalidateVisual();
    }

    public void Freeze(double t) { _frozen = t; InvalidateVisual(); }
    public void Stop() { if (_on) CompositionTarget.Rendering -= Tick; _on = false; }
    void Tick(object? s, EventArgs e) { if (double.IsNaN(_frozen)) InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double k = Math.Min(ActualWidth / _w, ActualHeight / _h);
        if (k <= 0) return;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, (ActualWidth - _w * k) / 2, (ActualHeight - _h * k) / 2));
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, _w, _h)));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(52, 78, 104), Color.FromRgb(28, 38, 46), 90), null, new Rect(0, 0, _w, _h));
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(38, 52, 46)), null, new Rect(0, _h * .56, _w, _h * .44));
        foreach (var (x, w, h) in new[] { (.08, .1, .2), (.27, .07, .28), (.5, .12, .17), (.72, .08, .25), (.88, .1, .15) })
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(44, 54, 66)), null, new Rect(_w * x, _h * (.56 - h), _w * w, _h * h));
        if (_art is { } art)
        {
            double t = double.IsNaN(_frozen) ? _clock.Elapsed.TotalSeconds % (art.Layout.Seconds + .8) : _frozen;
            art.Render(dc, t);
        }
        dc.Pop(); dc.Pop();
    }
}
