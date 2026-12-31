using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4;

/// <summary>GRABAR y «Guardar clip» (la lógica está en StudioViewModel.Recording) y los puntos rojos mientras graba.</summary>
public partial class MainWindow
{
    void InitRecording() => _vm.PropertyChanged += OnRecordingChanged;

    void OnRecordingChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Corre después de los que pintan la pastilla y las etiquetas (se suscribió después): con cualquier aviso que los
        // repinte, vuelve a poner el rojo de grabar encima.
        if (e.PropertyName == nameof(StudioViewModel.RecordingOn)) { UpdateLiveVisuals(); UpdateCanvasLabels(); }
        if (!_vm.RecordingOn) return;
        // En pausa, el punto va en ámbar (la pastilla dice «EN PAUSA»).
        var red = (Brush)FindResource(_vm.RecordingPaused ? "B.Aviso" : "B.Vivo");
        if (_vm.LiveState == LiveState.Idle && _vm.RecordingOn) PuntoEstado.Fill = red;
        if (_vm.RecordingOn && Recording.VerticalRecordsOnly(_vm.Settings)) PuntoVertical.Fill = red;
    }

    async void Grabar_Click(object sender, RoutedEventArgs e) => await _vm.ToggleRecordAsync();

    async void Clip_Click(object sender, RoutedEventArgs e) => await _vm.SaveClipAsync();

    async void Replay_Click(object sender, RoutedEventArgs e) => await _vm.ToggleReplayAsync();

    void Anuncio_Click(object sender, RoutedEventArgs e) { if (_vm.ToggleAd() is { } why) _vm.AddActivity(why, "warn"); }

    void AnuncioAjustes_Click(object sender, RoutedEventArgs e) => OpenAdSettings();

    public AdWindow OpenAdSettings(bool modal = true)
    {
        var w = new AdWindow(_vm) { Owner = this };
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    void VerClip_Click(object sender, RoutedEventArgs e) => _vm.OpenSavedClip(inFolder: false);

    void CarpetaClip_Click(object sender, RoutedEventArgs e) => _vm.OpenSavedClip(inFolder: true);

    void CerrarClipGuardado_Click(object sender, RoutedEventArgs e) => _vm.CloseClipSaved();

    async void PrenderClips_Click(object sender, RoutedEventArgs e) => await _vm.TurnOnClipsFromNoticeAsync();

    void CerrarAvisoClips_Click(object sender, RoutedEventArgs e) => _vm.CloseClipsOffNotice();
}
