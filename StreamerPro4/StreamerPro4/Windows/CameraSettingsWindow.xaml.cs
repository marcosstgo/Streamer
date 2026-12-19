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
        if (loadDevice && vm.Engine is { } engine)
            Loaded += async (_, _) => await Panel.LoadAsync(engine, CameraKeys.Get(source.Config, "video_device_id"), label, source.Config.Settings, vm.Settings.Fps);
    }

    /// <summary>El panel (el autotest le da modos inventados).</summary>
    public Controls.CameraSettingsPanel SettingsPanel => Panel;

    void Guardar_Click(object sender, RoutedEventArgs e)
    {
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
