using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>GRABAR y «Guardar clip» (la lógica está en StudioViewModel.Recording) y los puntos rojos mientras graba.</summary>
public partial class MainWindow
{
    void InitRecording() => _vm.PropertyChanged += OnRecordingChanged;

    void OnRecordingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(StudioViewModel.RecordingOn) or nameof(StudioViewModel.LiveState) or nameof(StudioViewModel.VerticalState))) return;
        // Corre después de UpdateLiveVisuals / UpdateCanvasLabels (se suscribió después): solo pinta lo de grabar.
        if (e.PropertyName == nameof(StudioViewModel.RecordingOn)) { UpdateLiveVisuals(); UpdateCanvasLabels(); }
        var red = (Brush)FindResource("B.Vivo");
        if (_vm.LiveState == LiveState.Idle && _vm.RecordingOn) PuntoEstado.Fill = red;
        if (_vm.RecordingOn && Recording.VerticalRecordsOnly(_vm.Settings)) PuntoVertical.Fill = red;
    }

    async void Grabar_Click(object sender, RoutedEventArgs e) => await _vm.ToggleRecordAsync();

    async void Clip_Click(object sender, RoutedEventArgs e) => await _vm.SaveClipAsync();
}
