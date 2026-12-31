using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Controls;

/// <summary>Textos de los LUT incluidos para la interfaz.</summary>
public static class LutText
{
    /// <summary>Cámaras: la conversión (técnica, igual en los dos idiomas). Looks: qué hace, en el idioma de la app.</summary>
    public static string Describe(BuiltInLut b) => b.Group == BuiltInLut.GroupLook ? L.T("s.color.look." + b.Key) : b.Description;
}

/// <summary>
/// Panel «Color» de la fuente escogida. Los deslizadores cambian el filtro en vivo y guardan medio segundo después de
/// soltar (como el panel de estilo). Antes / después apaga los filtros de color un momento (no se guarda).
/// </summary>
public partial class ColorPanel : UserControl
{
    StudioViewModel? _vm;
    SourceVM? _source;
    bool _syncing;
    DispatcherTimer? _save;
    SourceVM? _saveTarget;
    DateTime _downAt;
    bool _latched;

    /// <summary>La galería abierta (para el autotest y para no abrir dos).</summary>
    public LutGalleryWindow? Gallery { get; private set; }

    public ColorPanel() { InitializeComponent(); }

    /// <summary>Muestra el color de <paramref name="s"/> (null = nada escogido).</summary>
    public void Show(StudioViewModel vm, SourceVM? s)
    {
        if (_vm == null) { vm.ColorChanged += c => { if (c == _source) Sync(); }; }
        _vm = vm;
        if (_source != s) FlushSave();
        _source = s;
        Sync();
    }

    void Sync()
    {
        if (_vm == null) return;
        _syncing = true;
        try
        {
            var c = _source?.Config.Color;
            bool en = L.Language == "en";
            bool hasLut = c?.HasLut == true;
            NombreLut.Text = hasLut ? BuiltInLuts.DisplayName(c!.Lut, en) : L.T("s.color.sinlut");
            DetalleLut.Text = !hasLut ? L.T("s.color.sinlut.desc")
                : BuiltInLuts.Find(c!.Lut) is { } b ? LutText.Describe(b)
                : Path.GetDirectoryName(c.Lut) ?? "";
            DetalleLut.ToolTip = hasLut ? c!.Lut : null;
            // Sin LUT es lo normal (la cámara entra en Rec.709): el texto se lee entero, sin «…».
            DetalleLut.TextWrapping = hasLut ? TextWrapping.NoWrap : TextWrapping.Wrap;
            BotonQuitar.Visibility = hasLut ? Visibility.Visible : Visibility.Collapsed;
            FilaIntensidad.IsEnabled = hasLut;
            FilaIntensidad.Opacity = hasLut ? 1 : 0.45;
            Intensidad.Value = Math.Round((c?.Amount ?? 1) * 100);
            Exposicion.Value = c?.Exposure ?? 0;
            Contraste.Value = c?.Contrast ?? 0;
            Temperatura.Value = c?.Temperature ?? 0;
            Saturacion.Value = c?.Saturation ?? 0;
            if (c?.HasAdjustments == true) Ajustes.IsExpanded = true;
            // «Usar el último»: el último LUT que se escogió en cualquier fuente, si esta no tiene ese.
            string? last = _vm.Settings.LastLut;
            bool showLast = !string.IsNullOrEmpty(last) && last != c?.Lut && (BuiltInLuts.IsBuiltIn(last) || File.Exists(last));
            BotonUltimo.Visibility = showLast ? Visibility.Visible : Visibility.Collapsed;
            if (showLast)
            {
                TextoUltimo.Text = L.F("s.color.ultimo", BuiltInLuts.DisplayName(last, en));
                BotonUltimo.ToolTip = L.T("s.color.ultimo.ayuda");
            }
            Texts();
            TextoAntes.Text = L.T(_vm.ColorBypass ? "s.color.antes" : "s.color.despues");
            BotonAntes.Background = (System.Windows.Media.Brush)FindResource(_vm.ColorBypass ? "B.AcentoSuave" : "B.Tarjeta");
        }
        finally { _syncing = false; }
    }

    void Texts()
    {
        TextoIntensidad.Text = $"{Intensidad.Value:0} %";
        TextoExposicion.Text = Signed(Exposicion.Value);
        TextoContraste.Text = Signed(Contraste.Value);
        TextoTemperatura.Text = Temperatura.Value > 0.005 ? $"{L.T("s.color.calido")} {Temperatura.Value * 100:0}" : Temperatura.Value < -0.005 ? $"{L.T("s.color.frio")} {-Temperatura.Value * 100:0}" : "0";
        TextoSaturacion.Text = Signed(Saturacion.Value);
    }

    static string Signed(double v) => Math.Abs(v) < 0.005 ? "0" : $"{v * 100:+0;−0}";

    SourceColor FromPanel()
    {
        var c = _source?.Config.Color?.Clone() ?? new SourceColor();
        c.Amount = Intensidad.Value / 100.0;
        c.Exposure = Exposicion.Value;
        c.Contrast = Contraste.Value;
        c.Temperature = Temperatura.Value;
        c.Saturation = Saturacion.Value;
        return c;
    }

    void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || !IsLoaded || _vm == null || _source == null) return;
        Texts();
        _vm.SetColor(_source, FromPanel(), final: false);
        _saveTarget = _source;
        if (_save == null)
        {
            _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _save.Tick += (_, _) => FlushSave();
        }
        _save.Stop();
        _save.Start();
    }

    /// <summary>Guarda ya el último cambio de un deslizador (si hay uno esperando). También al cerrar la app.</summary>
    public void FlushSave()
    {
        _save?.Stop();
        if (_saveTarget is { } t && _vm != null) _vm.SetColor(t, t.Config.Color, final: true);
        _saveTarget = null;
    }

    void Restablecer_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _source == null) return;
        var c = _source.Config.Color?.Clone() ?? new SourceColor();
        c.ResetAdjustments();
        _vm.SetColor(_source, c);
    }

    void Quitar_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _source == null) return;
        FlushSave();
        _vm.RemoveLut(_source);
    }

    void Ultimo_Click(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _source == null || _vm.Settings.LastLut is not { } last) return;
        FlushSave();
        _vm.ApplyLut(_source, last);
    }

    void Galeria_Click(object sender, RoutedEventArgs e) => OpenGallery();

    /// <summary>Abre la galería de LUTs para la fuente escogida (una sola a la vez).</summary>
    public LutGalleryWindow? OpenGallery(bool modal = false)
    {
        if (_vm == null || _source == null) return null;
        FlushSave();
        if (Gallery is { IsLoaded: true } g) { g.Activate(); return g; }
        Gallery = new LutGalleryWindow(_vm, _source) { Owner = Window.GetWindow(this) };
        Gallery.Closed += (_, _) => Gallery = null;
        // El panel es un Popup: se cierra al abrir la ventana; la galería se queda abierta para probar varios.
        if (Window.GetWindow(this) is MainWindow mw) mw.CloseColorPanel();
        if (modal) Gallery.ShowDialog(); else Gallery.Show();
        return Gallery;
    }

    // Antes / después: clic = se queda; aguantado (más de 0.35 s) = vuelve al soltar.
    void Antes_Down(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null) return;
        _downAt = DateTime.UtcNow;
        _vm.ColorBypass = !_latched;
        Sync();
        BotonAntes.CaptureMouse();
        e.Handled = true;
    }

    void Antes_Up(object sender, MouseButtonEventArgs e)
    {
        if (_vm == null) return;
        BotonAntes.ReleaseMouseCapture();
        if ((DateTime.UtcNow - _downAt).TotalMilliseconds < 350) _latched = !_latched;
        _vm.ColorBypass = _latched;
        Sync();
        e.Handled = true;
    }

    void Antes_Leave(object sender, MouseEventArgs e) { }

    /// <summary>Al cerrar el panel: se guarda lo pendiente y vuelve el color (antes / después no se queda pegado).</summary>
    public void Closing()
    {
        FlushSave();
        _latched = false;
        if (_vm != null) _vm.ColorBypass = false;
    }
}
