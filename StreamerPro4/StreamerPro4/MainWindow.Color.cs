using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4;

/// <summary>Botón «Color» (LUT y ajustes), ajustes de captura de cámaras, «Consola / capturadora» y retraso del audio.</summary>
public partial class MainWindow
{
    /// <summary>Fuentes que pueden llevar color: todas las de imagen menos «Color» (un color fijo) y el recorte (trae el de su fuente).</summary>
    internal static bool CanColor(SourceVM s) => !s.Config.IsAudioOnly && s.Config.Kind is not (SourceKind.Color or SourceKind.Crop);

    /// <summary>Lo llama RefreshSourceBar: muestra u oculta «Color» y «Captura» para la fuente escogida.</summary>
    void RefreshColorButtons(SourceVM? s)
    {
        bool color = s != null && CanColor(s);
        BotonColor.Visibility = color ? Visibility.Visible : Visibility.Collapsed;
        BotonColor.Tag = color && s!.Config.Color?.IsActive == true ? "True" : "";
        BotonCaptura.Visibility = s != null && HasCaptureSettings(s) ? Visibility.Visible : Visibility.Collapsed;
        BotonCaptura.SetResourceReference(ToolTipProperty, CaptureSettingsKey(s));
        if (!color) BotonColor.IsChecked = false;
        else if (PanelColor.IsOpen) ContenidoColor.Show(_vm, s);
    }

    /// <summary>El panel «Color» (para el autotest).</summary>
    public Controls.ColorPanel ColorPanelControl => ContenidoColor;
    public bool ColorPanelOpen { get => PanelColor.IsOpen; set => BotonColor.IsChecked = value; }

    public void CloseColorPanel() => BotonColor.IsChecked = false;

    void PanelColor_Opened(object? sender, EventArgs e) => ContenidoColor.Show(_vm, VisualSelected);

    void PanelColor_Closed(object? sender, EventArgs e)
    {
        ContenidoColor.Closing();
        if (VisualSelected is { } s) BotonColor.Tag = s.Config.Color?.IsActive == true ? "True" : "";
    }

    static bool HasCaptureSettings(SourceVM s) => s.Config.Kind is SourceKind.Camera or SourceKind.Monitor || AnimatedBackgrounds.Is(s.Config) || Titles.Is(s.Config) || ChatPanel.Is(s.Config) || InfoBar.Is(s.Config);

    static string CaptureSettingsKey(SourceVM? s) => s == null ? "s.camara.ajustes"
        : AnimatedBackgrounds.Is(s.Config) ? "s.fondo.ajustes" : Titles.Is(s.Config) ? "s.titulo.ajustes" : ChatPanel.Is(s.Config) ? "s.chat.ajustes" : InfoBar.Is(s.Config) ? "s.barra.ajustes" : s.Config.Kind == SourceKind.Monitor ? "s.monitor.ajustes" : "s.camara.ajustes";

    void Captura_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is { } s) OpenCaptureSettings(s);
    }

    void OpenCaptureSettings(SourceVM s)
    {
        if (s.Config.Kind == SourceKind.Monitor) OpenMonitorMethodMenu(s);
        else if (AnimatedBackgrounds.Is(s.Config)) OpenBackgroundWindow(s);
        else if (Titles.Is(s.Config)) OpenTitleWindow(s);
        else if (ChatPanel.Is(s.Config)) OpenPanelWindow(PanelMode.Chat, s);
        else if (InfoBar.Is(s.Config)) OpenPanelWindow(PanelMode.Bar, s);
        else OpenCameraSettings(s);
    }

    public CameraSettingsWindow? OpenCameraSettings(SourceVM s, bool modal = true, bool loadDevice = true)
    {
        if (s.Config.Kind != SourceKind.Camera) return null;
        var w = new CameraSettingsWindow(_vm, s, loadDevice) { Owner = this };
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    void MenuFondo_Click(object sender, RoutedEventArgs e) => OpenBackgroundWindow(null);

    /// <summary>Escoger un fondo animado nuevo (null) o cambiar uno que ya está. Nada cambia al aire hasta aceptar.</summary>
    public BackgroundWindow? OpenBackgroundWindow(SourceVM? s, bool modal = true)
    {
        if (_vm.Engine == null) return null;
        var w = new BackgroundWindow(_vm.Engine, s?.Config, onAir: _vm.IsLive || _vm.RecordingOn) { Owner = this };
        w.Accepted += cfg => { if (s == null) _vm.AddSource(cfg, to: ChosenTarget); else _vm.UpdateBackground(s, cfg); };
        if (!modal && _vm.Options is { AutoTest: true, Aside: true }) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = Left + 100; w.Top = 100; w.ShowActivated = false; }
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    void MenuChat_Click(object sender, RoutedEventArgs e) => OpenPanelWindow(PanelMode.Chat, null);
    void MenuBarra_Click(object sender, RoutedEventArgs e) => OpenPanelWindow(PanelMode.Bar, null);
    void MenuPortada_Click(object sender, RoutedEventArgs e) => OpenPanelWindow(PanelMode.Cover, null);

    /// <summary>El chat, la barra de datos o la portada completa. Nada cambia al aire hasta aceptar.</summary>
    public PanelWindow? OpenPanelWindow(PanelMode mode, SourceVM? s, bool modal = true)
    {
        if (_vm.Engine == null) return null;
        var w = new PanelWindow(mode, s?.Config, _vm.AnyChat, _vm.Settings.Channel, _vm.IsLive || _vm.RecordingOn) { Owner = this };
        w.Accepted += () =>
        {
            if (mode == PanelMode.Cover) _vm.AddCover(w.Chat, w.Bar, w.CountMinutes);
            else if (s == null) _vm.AddSource(mode == PanelMode.Chat ? w.Chat : w.Bar, to: ChosenTarget);
            else _vm.UpdatePanel(s, mode == PanelMode.Chat ? w.Chat : w.Bar);
        };
        if (!modal && _vm.Options is { AutoTest: true, Aside: true }) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = Left + 100; w.Top = 100; w.ShowActivated = false; }
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    void MenuTitulo_Click(object sender, RoutedEventArgs e) => OpenTitleWindow(null);

    /// <summary>Escribir un título nuevo (null) o cambiar uno que ya está. Nada cambia al aire hasta aceptar.</summary>
    public TitleWindow? OpenTitleWindow(SourceVM? s, bool modal = true)
    {
        if (_vm.Engine == null) return null;
        var w = new TitleWindow(_vm.Engine, s?.Config, onAir: _vm.IsLive || _vm.RecordingOn) { Owner = this };
        w.Accepted += cfg => { if (s == null) _vm.AddSource(cfg, to: ChosenTarget); else _vm.UpdateTitle(s, cfg); };
        if (!modal && _vm.Options is { AutoTest: true, Aside: true }) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = Left + 100; w.Top = 100; w.ShowActivated = false; }
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    void MenuConsola_Click(object sender, RoutedEventArgs e) => AddSourceOfKind(SourceKind.Camera, console: true);

    void Retraso_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ButtonBase { DataContext: AudioChannelVM ch, CommandParameter: string p }) return;
        int step = int.Parse(p, System.Globalization.CultureInfo.InvariantCulture);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) step *= 5; // Shift: de 50 en 50
        ch.DelayMs += step;
    }

    void RetrasoCero_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && sender is FrameworkElement { DataContext: AudioChannelVM ch }) ch.DelayMs = 0;
    }
}
