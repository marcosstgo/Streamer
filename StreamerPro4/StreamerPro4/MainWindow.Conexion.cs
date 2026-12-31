using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.Windows;

namespace StreamerPro4;

/// <summary>
/// Sugerencia de la prueba de conexión antes del primer SALIR EN VIVO del día, solo si nunca se ha probado
/// (docs/bitrate-dinamico.md). Una vez al día como mucho; «Salir en vivo igual» sigue como siempre.
/// </summary>
public partial class MainWindow
{
    /// <summary>true = se abrió la prueba y NO se sale en vivo ahora (el usuario vuelve a darle cuando quiera).</summary>
    /// <param name="bringToFront">Lo pidió una botonera: se trae SP4 al frente para que la pregunta se vea.</param>
    bool SuggestConnectionTest(bool bringToFront = false)
    {
        var s = _vm.Settings;
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (_vm.Options.StudioAutoTest || _vm.IsLive || s.ConnectionTestedOn != null || s.ConnectionHintDay == today
            || _vm.Format == OutputFormat.Vertical || _vm.Engine == null) return false;
        // Con todos los destinos apagados no se prueba ninguno: SALIR EN VIVO dice que hay que prender uno.
        if (_vm.HorizontalMain is not { } main) return false;
        s.ConnectionHintDay = today;
        _vm.Store.SaveSettings(s);
        var ask = new PromptWindow(L.T("s.red.sugerir"), null) { Owner = this };
        ask.Si.Content = L.T("s.red.sugerir.si");
        ask.No.Content = L.T("s.red.sugerir.no");
        if (bringToFront)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }
        if (ask.ShowDialog() != true) return false;

        var platform = Platforms.Get(main.Platform) ?? Platforms.Detect(main.ServerUrl);
        var (server, channel) = Platforms.Resolve(main);
        var w = new ConnectionTestWindow(_vm, platform, server, channel, _vm.CurrentKey(), s.BitrateKbps) { Owner = this };
        if (w.ShowDialog() == true && w.RecommendedKbps is int rec)
        {
            // Lo aceptó con «Usar este bitrate»: solo el bitrate cambia.
            s.BitrateKbps = rec;
            _vm.Store.SaveSettings(s);
            _vm.AddActivity(L.F("s.red.act.usado", rec), "ok");
            AppLog.Info($"Prueba de conexión: el usuario aceptó {rec} kbps");
        }
        return true;
    }
}
