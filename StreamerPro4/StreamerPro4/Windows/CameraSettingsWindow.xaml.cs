using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>Ajustes de captura de una cámara o capturadora que ya está en la escena.</summary>
public partial class CameraSettingsWindow : Window
{
    readonly StudioViewModel _vm;
    readonly SourceVM _source;

    public CameraSettingsWindow(StudioViewModel vm, SourceVM source, bool loadDevice = true)
    {
        InitializeComponent();
        _vm = vm;
        _source = source;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        string label = CameraKeys.Get(source.Config, "label", source.Name);
        Subtitulo.Text = label;
        if (CameraKeys.Get(source.Config, "video_device_id") is { Length: > 0 } device)
            Panel.SetInUse(CameraSharing.UsedBy(vm.Collection, device, source.Config), joining: CameraSharing.DeviceOf(source.Config) == null);
        if (loadDevice && vm.Engine is { } engine)
        {
            // Guardar espera a que el panel tenga lo guardado: antes, Collect daría los valores iniciales y se borraría
            // la resolución, el formato, «Mantener activa» y el audio del HDMI (revisión de Copilot, PR #3).
            _ready = false;
            BotonGuardar.IsEnabled = false;
            Loaded += async (_, _) =>
            {
                await Panel.LoadAsync(engine, CameraKeys.Get(source.Config, "video_device_id"), label, source.Config.Settings, vm.Settings.Fps);
                _ready = true;
                BotonGuardar.IsEnabled = true;
            };
        }
    }

    bool _ready = true;
    /// <summary>¿Ya se puede guardar? (el panel terminó de leer el aparato)</summary>
    public bool CanSave => _ready;

    /// <summary>El panel (el autotest le da modos inventados).</summary>
    public Controls.CameraSettingsPanel SettingsPanel => Panel;

    void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return; // Enter mientras se lee el aparato: no se guarda nada a medias
        _vm.UpdateCamera(_source, Panel.Collect());
        Finish(true);
    }

    void Cancelar_Click(object sender, RoutedEventArgs e) => Finish(false);

    void Finish(bool ok)
    {
        try { DialogResult = ok; }
        catch (InvalidOperationException) { Close(); }
    }
}
