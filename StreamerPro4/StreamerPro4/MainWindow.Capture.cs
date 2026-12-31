using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>⚙ de la fuente Monitor (método de captura) y el aviso «Este juego no deja que se capture como Juego».</summary>
public partial class MainWindow
{
    /// <summary>Un menú pequeño bajo el ⚙: Automático / DXGI / WGC (se aplica al escoger, sin ventana).</summary>
    void OpenMonitorMethodMenu(SourceVM s)
    {
        var menu = new ContextMenu { PlacementTarget = BotonCaptura, Placement = BotonCaptura.IsVisible ? PlacementMode.Top : PlacementMode.MousePoint };
        menu.Items.Add(new MenuItem { Header = FindResource("s.monitor.metodo"), IsEnabled = false });
        var current = _vm.MonitorMethodOf(s);
        foreach (var m in new[] { MonitorCaptureMethod.Auto, MonitorCaptureMethod.Dxgi, MonitorCaptureMethod.Wgc })
        {
            var item = new MenuItem
            {
                Header = FindResource("s.monitor.metodo." + MonitorCapture.ToSetting(m)),
                IsCheckable = true,
                IsChecked = m == current,
                ToolTip = m == MonitorCaptureMethod.Auto ? FindResource("s.monitor.metodo.auto.desc") : null,
            };
            item.Click += (_, _) => _vm.SetMonitorMethod(s, m);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    void CambiarAVentana_Click(object sender, RoutedEventArgs e) => _vm.ReplaceGameFromNotice();

    void SilenciarMic_Click(object sender, RoutedEventArgs e) => _vm.MuteMicFromNotice();

    void CerrarAvisoVoz_Click(object sender, RoutedEventArgs e) => _vm.CloseVoiceNotice();

    void CerrarAvisoJuego_Click(object sender, RoutedEventArgs e) => _vm.CloseGameHookNotice();
}
