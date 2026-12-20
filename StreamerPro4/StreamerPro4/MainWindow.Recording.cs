using System.Windows;

namespace StreamerPro4;

/// <summary>GRABAR y «Guardar clip» (la lógica está en StudioViewModel.Recording).</summary>
public partial class MainWindow
{
    async void Grabar_Click(object sender, RoutedEventArgs e) => await _vm.ToggleRecordAsync();

    async void Clip_Click(object sender, RoutedEventArgs e) => await _vm.SaveClipAsync();
}
