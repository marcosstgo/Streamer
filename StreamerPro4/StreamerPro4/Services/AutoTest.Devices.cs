using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// Cámara y micrófono claros: «Ajustes» con nombre y con clic derecho, avisar antes de cambiarle la resolución a las otras
    /// escenas, qué micrófono se usa y la voz doble con Sonar. Sin prender ninguna cámara (un video hace de aparato).
    /// </summary>
    async Task CheckDevicesClear()
    {
        var r = new Dictionary<string, object>();
        _result["aparatos_claros"] = r;
        void Expect(bool ok, string what) { if (!ok) _failures.Add("aparatos: " + what); }
        string? video = _o.CameraVideoPath ?? _o.VideoPath;
        if (string.IsNullOrEmpty(video)) { Expect(false, "falta el video que hace de cámara"); return; }
        var first = _vm.SelectedScene!;
        var keepIn = SourceFactory.CameraStandIn;
        SceneVM? second = null;
        Window? open = null;
        var added = new List<SourceConfig>();
        var quiet = _vm.Mixer.Where(m => m.IsMic && m.Muted).ToList();
        SourceFactory.CameraStandIn = c => CameraKeys.Get(c, "video_device_id") == "prueba:claros"
            ? new SourceConfig { Kind = SourceKind.Media, Name = c.Name, Settings = { ["local_file"] = Path.GetFullPath(video), ["looping"] = "true" } } : null;
        SourceConfig Cam(string name) => new()
        {
            Kind = SourceKind.Camera, Name = name,
            Settings = { ["video_device_id"] = "prueba:claros", ["label"] = "Cámara de prueba", [CameraKeys.Resolution] = "1920x1080", [CameraKeys.Fps] = "60" },
        };
        try
        {
            // ---- Cámara: el botón dice «Ajustes», y el clic derecho también los abre
            var ca = Cam("Mi cámara");
            _vm.AddSource(ca);
            _vm.AddScene();
            second = _vm.SelectedScene!;
            var cb = Cam("Mi cámara 2");
            cb.Settings["label"] = "Cámara de prueba 2";
            _vm.AddSource(cb);
            var cam = _vm.SelectedSource!;
            await Task.Delay(900);
            Expect(cam.Config == cb && _window.BotonCaptura.IsVisible && _window.BotonCaptura.ActualWidth > 60, "el botón de ajustes de la cámara no se ve con su nombre");
            // Clic derecho de verdad sobre la fila; «Ajustes» abre la ventana de esa cámara (se cierra sola)
            _window.ListaFuentes.ScrollIntoView(cam);
            _window.ListaFuentes.UpdateLayout();
            var row = (FrameworkElement)_window.ListaFuentes.ItemContainerGenerator.ContainerFromItem(cam);
            row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Right) { RoutedEvent = System.Windows.Input.Mouse.MouseUpEvent });
            await Task.Delay(400);
            var opened = PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => OpenMenu(s.RootVisual)).FirstOrDefault(m => m != null);
            var items = (opened ?? _window.SourceContextMenu(cam, row)).Items.OfType<MenuItem>().ToList();
            Expect(opened != null, "el clic derecho no abrió el menú");
            string? settingsOf = null;
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            closer.Tick += (_, _) => { foreach (var win in Application.Current.Windows.OfType<StreamerPro4.Windows.CameraSettingsWindow>().ToList()) { settingsOf = win.Subtitulo.Text; win.Close(); } };
            _vm.SelectedScene = first; // con otra escena escogida, tiene que abrir igual la de la fila que se tocó
            closer.Start();
            try { items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); }
            finally { closer.Stop(); if (opened != null) opened.IsOpen = false; }
            Expect(settingsOf == "Cámara de prueba 2", "el menú abrió los ajustes de otra cámara: " + settingsOf);
            _vm.SelectedScene = second;
            _vm.SelectedSource = cam;
            await Task.Delay(500);
            var menu = items.Select(i => i.Header as string).ToList();
            r["clic_derecho"] = string.Join(" · ", menu);
            Expect(menu.FirstOrDefault() == L.T("s.camara.ajustes") && menu.Count == 2, "el clic derecho no ofrece los ajustes de la cámara");
            Draw(Root(_window), "98a-ajustes-camara.png");
            double wide = _window.Width;
            _window.Width = _window.MinWidth; // en la ventana más angosta, el botón no puede quedar cortado
            await Task.Delay(700);
            var bar = (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(_window.BotonCaptura));
            double right = _window.BotonCaptura.TranslatePoint(new Point(_window.BotonCaptura.ActualWidth, 0), bar).X;
            r["ventana_angosta"] = $"el botón termina en {right:0} de {bar.ActualWidth:0}";
            Expect(right <= bar.ActualWidth, "en la ventana angosta, «Ajustes» se sale: " + r["ventana_angosta"]);
            Draw(Root(_window), "98e-angosta.png");
            _window.Width = wide;
            await Task.Delay(500);

            // ---- Avisar antes de cambiar la cámara de las otras escenas
            var modes = new List<CameraMode>
            {
                new(3840, 2160, new[] { 30.0 }, new long[] { 400, CameraKeys.DshowP010 }),
                new(1920, 1080, new[] { 60.0, 30 }, new long[] { 201, 301, 400, CameraKeys.DshowP010 }),
            };
            var w = _window.OpenCameraSettings(cam, modal: false, loadDevice: false)!;
            open = w;
            var panel = w.SettingsPanel;
            panel.SetModes(modes, new Dictionary<string, string> { [CameraKeys.Resolution] = "1920x1080", [CameraKeys.Fps] = "30" }, 60, "Cámara de prueba");
            Expect(panel.WarnsOthers, "30 fps en vez de 60 no avisó"); // y lo que se recupera abajo sale de la otra escena
            panel.SetModes(modes, cb.Settings, 60, "Cámara de prueba");
            Expect(!panel.WarnsOthers, "avisa sin haber cambiado nada");
            panel.SetModes(modes, new Dictionary<string, string> { [CameraKeys.Resolution] = "1920x1080", [CameraKeys.Fps] = "30" }, 60, "Cámara de prueba");
            panel.Resolucion.SelectedIndex = 1; // 4K
            await Task.Delay(400);
            r["aviso_4k"] = panel.TextoCompartida.Text;
            Expect(panel.WarnsOthers, "4K no avisó que cambia la otra escena");
            Draw(Root(w), "98b-aviso-4k.png");
            panel.RestoreShared();
            Expect(!panel.WarnsOthers && panel.Collect().GetValueOrDefault(CameraKeys.Resolution) == "1920x1080" && panel.Collect().GetValueOrDefault(CameraKeys.Fps) == "60",
                "«Dejarla como estaba» no volvió a 1920x1080 a 60");
            await Task.Delay(300);
            Draw(Root(w), "98c-como-estaba.png");
            w.Close();
            Expect(ca.Settings[CameraKeys.Resolution] == "1920x1080", "la otra escena cambió sin guardar");

            // ---- Qué micrófono usa: el nombre que dio OBS
            var mic = _vm.Mixer.FirstOrDefault(m => m.IsMic && m.Config.Settings.GetValueOrDefault("device_id") is null or "" or "default");
            r["microfono"] = mic == null ? "sin micrófono" : $"{mic.Name}: {mic.DeviceLine}";
            if (mic?.OpenedDevice != null) Expect(mic.DeviceLine == AudioNames.Short(mic.OpenedDevice), "el mezclador no dice qué micrófono usa");
            else if (ObsHasDefaultMic()) Expect(false, "no se supo qué micrófono abrió OBS");

            // ---- La voz dos veces: avisa, y el botón silencia el micrófono (nada cambia solo)
            foreach (var q in quiet) q.Muted = false;
            var own = new SourceConfig { Kind = SourceKind.AudioInput, Name = "Micrófono de prueba", Settings = { ["device_id"] = "prueba", ["label"] = "Prueba" } };
            var mix = new SourceConfig { Kind = SourceKind.AudioOutput, Name = "SteelSeries Sonar - Stream", Settings = { ["device_id"] = "prueba", ["label"] = "SteelSeries Sonar - Stream" } };
            var own2 = new SourceConfig { Kind = SourceKind.AudioInput, Name = "Micrófono de prueba 2", Settings = { ["device_id"] = "prueba2", ["label"] = "Prueba 2" } };
            foreach (var c in new[] { own, own2, mix }) { added.Add(c); _vm.AddSource(c); }
            Expect(new[] { own, mix }.All(c => SourceFactory.SettingsFor(c)["use_device_timing"] is false), "el audio usa la hora del aparato");
            await Task.Delay(500);
            var mics = _vm.Mixer.Where(m => m.IsMic && !m.Muted).ToList();
            r["voz_doble"] = _vm.VoiceTwiceText;
            Expect(_vm.VoiceTwiceVisible && _window.AvisoVozDoble.IsVisible && mics.Contains(_vm.Mixer.First(m => m.Config == own)), "no avisó de la voz doble, o cambió algo sola");
            Draw(Root(_window), "98d-voz-doble.png");
            // Cada vez silencia uno; mientras quede otro micrófono abierto, el aviso pasa a ese
            for (int i = 1; i <= mics.Count; i++)
            {
                _window.BotonSilenciarMic.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Expect(mics.Count(m => m.Muted) == i && _vm.VoiceTwiceVisible == i < mics.Count, $"el botón, vez {i} de {mics.Count}: no silenció uno, o el aviso no quedó como debe");
            }
            r["microfonos_abiertos"] = mics.Count;
            // Desde el mezclador: abierto otra vez, el aviso regresa; con la X ya no
            foreach (var m in mics) // cualquiera de ellos, no solo el último que se silenció
            {
                m.Muted = false;
                Expect(_vm.VoiceTwiceVisible, $"abierto «{m.Name}», el aviso no regresó");
                m.Muted = true;
                Expect(!_vm.VoiceTwiceVisible, $"silenciado «{m.Name}», el aviso se quedó");
            }
            foreach (var m in mics) m.Muted = false;
            Expect(_vm.VoiceTwiceVisible, "abierto otra vez, el aviso no regresó");
            var mixCh = _vm.Mixer.First(m => m.Config == mix);
            mixCh.Muted = true;
            Expect(!_vm.VoiceTwiceVisible, "con la mezcla en silencio, el aviso se quedó");
            mics[0].Muted = true; // con la mezcla callada se cambia de micrófono
            mixCh.Muted = false;
            Expect(mics.Count >= 2 && _vm.VoiceTwiceVisible, "abierta la mezcla con otro micrófono, el aviso no regresó");
            mics[0].Muted = false;
            _vm.CloseVoiceNotice();
            foreach (var m in mics) { m.Muted = true; m.Muted = false; }
            Expect(!_vm.VoiceTwiceVisible, "cerrado con la X, volvió a salir");
            // Quitar la mezcla lo olvida; agregarla otra vez avisa
            _vm.RemoveAudio(mixCh);
            _vm.AddSource(mix);
            Expect(_vm.VoiceTwiceVisible, "no volvió a avisar al agregarla otra vez");
            _vm.RemoveAudio(_vm.Mixer.First(m => m.Config == mix));
            Expect(!_vm.VoiceTwiceVisible, "sin la mezcla, el aviso se quedó");
        }
        catch (Exception ex) { AppLog.Error("Autotest aparatos", ex); Expect(false, "excepción: " + ex.Message); }
        finally
        {
            open?.Close();
            foreach (var c in added) if (_vm.Mixer.FirstOrDefault(m => m.Config == c) is { } ch) _vm.RemoveAudio(ch);
            foreach (var q in quiet) q.Muted = true;
            if (second != null) _vm.RemoveScene(second);
            _vm.SelectedScene = first;
            foreach (var s in first.Sources.Where(s => s.Config.Name == "Mi cámara").ToList()) _vm.RemoveSource(s);
            SourceFactory.CameraStandIn = keepIn;
            await Task.Delay(400);
        }

        static ContextMenu? OpenMenu(DependencyObject? d)
        {
            if (d is null or ContextMenu) return d is ContextMenu { IsOpen: true } menu ? menu : null;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) if (OpenMenu(VisualTreeHelper.GetChild(d, i)) is { } found) return found;
            return null;
        }

        static FrameworkElement Root(Window w) => (FrameworkElement)w.Content;

        // Una PC sin micrófono (el runner) no tiene nada que decir.
        bool ObsHasDefaultMic() => ObsCatalog.AudioDevices(_vm.Engine!, output: false).Any(d => !d.IsDefault);
    }
}
