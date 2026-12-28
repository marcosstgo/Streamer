using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// La misma cámara en dos escenas: se abre una sola vez, no se corta al cambiar rápido, cada escena conserva su borde y su
    /// color, y la imagen es idéntica a la del aparato. El runner no tiene cámara: un video hace de aparato
    /// (<see cref="SourceFactory.CameraStandIn"/>); lo demás es el mismo camino.
    /// </summary>
    async Task CheckSharedCamera()
    {
        var r = new Dictionary<string, object>();
        _result["camara_compartida"] = r;
        void Fail(string t) => _failures.Add("cámara compartida: " + t);
        string? video = _o.CameraVideoPath ?? _o.VideoPath;
        if (string.IsNullOrEmpty(video)) { Fail("falta el video que hace de cámara"); return; }
        var eng = _vm.Engine!;
        var keepFormat = _vm.Format;
        var first = _vm.SelectedScene!;
        var keepVertical = first.Config.Vertical; // el vertical de la escena se deja como estaba (null = sin armar)
        SceneVM? second = null;
        SourceVM? a = null, b = null;
        int count0 = _vm.SharedCameraCount;
        SceneVM? third = null;
        SourceFactory.CameraStandIn = c => CameraKeys.Get(c, c.Kind == SourceKind.Game ? "window" : "video_device_id").StartsWith("prueba:", StringComparison.Ordinal)
            ? new SourceConfig { Kind = SourceKind.Media, Name = c.Name, Settings = { ["local_file"] = Path.GetFullPath(video), ["looping"] = "true" } } : null;
        static SourceConfig Cam(string name) => new() { Kind = SourceKind.Camera, Name = name, Settings = { ["video_device_id"] = "prueba:1" } };
        try
        {
            _window.SelectFormat(OutputFormat.Horizontal);
            // ---- 1. Dos escenas, un aparato, cada una con lo suyo
            var ca = Cam("Compartida A");
            ca.Settings[CameraKeys.Resolution] = "1920x1080"; ca.Settings[CameraKeys.Fps] = "30";
            ca.Transform = new SourceTransform { X = 0, Y = 0, W = 1, H = 1 };
            _vm.AddSource(ca);
            a = Find(ca.Id);
            _vm.AddScene();
            second = _vm.SelectedScene!;
            var cb = Cam("Compartida B");
            cb.Transform = new SourceTransform { X = 0.6, Y = 0.6, W = 0.35, H = 0.35 };
            cb.Style = SourceStyle.Preset(SourceStyle.PresetCircle);
            cb.Color = new SourceColor { Saturation = -1 };
            _vm.AddSource(cb);
            b = Find(cb.Id);
            if (a?.Obs == null || b?.Obs == null) { Fail("no se crearon las dos cámaras"); return; }
            var device = _vm.SharedCameraOf(a);
            for (int i = 0; i < 30 && (device?.BaseWidth ?? 0) == 0; i++) await Task.Delay(200);
            await Task.Delay(1200); // el reloj la acomoda con su tamaño
            r["aparatos_abiertos"] = _vm.SharedCameraCount - count0;
            r["tamano"] = $"{a.Obs.BaseWidth}x{a.Obs.BaseHeight} y {b.Obs.BaseWidth}x{b.Obs.BaseHeight}";
            if (_vm.SharedCameraCount - count0 != 1) Fail($"se abrieron {_vm.SharedCameraCount - count0} aparatos y era 1");
            if (device == null || !ReferenceEquals(device, _vm.SharedCameraOf(b))) { Fail("no usan el mismo aparato"); return; }
            if (a.Obs.BaseWidth == 0 || a.Obs.BaseWidth != b.Obs.BaseWidth) Fail("tamaños distintos: " + r["tamano"]);
            if (cb.Settings.GetValueOrDefault(CameraKeys.Resolution) != "1920x1080") Fail("la segunda, en automático, no tomó la resolución de la primera");
            r["filtros"] = $"A {ObsFilter.CountOn(eng, a.Obs)}, B {ObsFilter.CountOn(eng, b.Obs)}, aparato {ObsFilter.CountOn(eng, device)}";
            if (ObsFilter.CountOn(eng, a.Obs) != 0 || ObsFilter.CountOn(eng, b.Obs) != 2 || ObsFilter.CountOn(eng, device) != 0) Fail("el borde o el color no quedaron solo en su escena: " + r["filtros"]);

            // ---- 2. La imagen: la del espejo tiene que ser la del aparato, píxel por píxel (video en pausa)
            device.MediaPlayPause(true);
            await Task.Delay(500);
            _vm.SelectedScene = first;
            await Task.Delay(500);
            var g1 = eng.GrabSource(device, 640); var g2 = eng.GrabSource(a.Obs, 640);
            if (g1 is { } p && g2 is { } q && p.Rgba.Length == q.Rgba.Length)
            {
                int worst = 0; for (int i = 0; i < p.Rgba.Length; i++) worst = Math.Max(worst, Math.Abs(p.Rgba[i] - q.Rgba[i]));
                r["diferencia_mayor"] = worst;
                if (IsBlank(p.Rgba)) Fail("la foto del aparato salió negra");
                if (worst > 1) Fail($"la imagen del espejo no es igual a la del aparato (diferencia {worst})");
            }
            else Fail("no se pudo comparar la imagen");
            device.MediaPlayPause(false);

            // ---- 3. Cambios rápidos: en todos se tiene que ver, y el aparato sigue siendo el mismo
            int black = 0, shots = 0;
            for (int i = 0; i < 24; i++)
            {
                _vm.SelectedScene = i % 2 == 0 ? second : first;
                await Task.Delay(i % 3 == 0 ? 40 : 120);
                if (CanvasShot.Grab(eng) is not { } shot) continue;
                shots++;
                var v = _vm.VisibleRect(i % 2 == 0 ? b : a);
                bool any = false; // algún punto con luz dentro de la cámara
                for (double fx = 0.3; fx < 0.75 && !any; fx += 0.1)
                    for (double fy = 0.3; fy < 0.75 && !any; fy += 0.1) { var px = shot.At(v.X + v.W * fx, v.Y + v.H * fy); any = px.R + px.G + px.B > 45; }
                if (!any) black++;
            }
            r["cambios_rapidos"] = new { fotos = shots, sin_camara = black };
            if (shots < 20) Fail($"solo {shots} fotos del lienzo");
            if (black > 0) Fail($"{black} de {shots} cambios sin imagen de la cámara");
            if (!ReferenceEquals(device, _vm.SharedCameraOf(a)) || !device.IsAlive) Fail("el aparato se volvió a abrir al cambiar de escena");
            _vm.SelectedScene = second; await Task.Delay(500);
            CanvasShot.Grab(eng)?.Save(Path.Combine(_o.OutDir, "45-camara-compartida-b.png"));
            _vm.SelectedScene = first; await Task.Delay(500);
            CanvasShot.Grab(eng)?.Save(Path.Combine(_o.OutDir, "45-camara-compartida-a.png"));

            // ---- 3b. Al pasar por una escena sin la cámara sigue prendida (al volver no tarda); apagada con el ojo, se suelta
            _vm.AddScene();
            third = _vm.SelectedScene!;
            await Task.Delay(1500);
            bool warm = _vm.IsCaptureOn(a);
            // ---- 3c. El juego: uno solo para las tres escenas, y otro juego aparte
            SourceConfig Game(string w) => new() { Kind = SourceKind.Game, Name = "Juego " + w, Settings = { ["window"] = "prueba:" + w }, Transform = new SourceTransform { X = 0, Y = 0, W = 0.3, H = 0.3 } };
            SourceVM? In(string id) => _vm.Scenes.SelectMany(x => x.Sources).FirstOrDefault(x => x.Config.Id == id); // en cualquier escena
            int before = _vm.SharedCameraCount;
            var g3 = Game("uno"); _vm.AddSource(g3, third);
            var gb = Game("uno"); _vm.AddSource(gb, second);
            var other = Game("dos"); _vm.AddSource(other, third);
            int games = _vm.SharedCameraCount - before;
            bool same = ReferenceEquals(_vm.SharedCameraOf(In(g3.Id)!), _vm.SharedCameraOf(In(gb.Id)!)) && !ReferenceEquals(_vm.SharedCameraOf(In(g3.Id)!), _vm.SharedCameraOf(In(other.Id)!));
            for (int i = 0; i < 30 && (In(g3.Id)?.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(200);
            int gw = In(gb.Id)?.Obs?.BaseWidth ?? 0;
            _vm.RemoveScene(third); third = null;
            _vm.SelectedScene = second; _vm.RemoveSource(In(gb.Id)!);
            int left = _vm.SharedCameraCount - before;
            _vm.SelectedScene = first;
            await Task.Delay(300);
            a.InHorizontal = false;
            await Task.Delay(1200);
            bool eye = !_vm.IsCaptureOn(a);
            a.InHorizontal = true;
            await Task.Delay(300);
            r["prendidas"] = new { sin_ella_en_escena = warm, apagada_con_el_ojo = eye, juegos = games, mismo_juego = same, ancho_juego = gw, juegos_al_quitarlos = left };
            if (!warm) Fail("se apagó al pasar por una escena sin ella");
            if (!eye) Fail("apagada con el ojo no se soltó");
            if (games != 2 || !same || gw == 0) Fail($"juego: {games} capturas para 2 juegos (mismo: {same}, ancho {gw})");
            if (left != 0) Fail("juego: quedó capturado sin que nadie lo use");
            _vm.SelectedScene = second;
            await Task.Delay(300);

            // ---- 3d. Se queda sin imagen un momento (0×0): al volver tiene que estar del mismo tamaño y en el mismo sitio
            var boxB = b.Item!.GetBox();
            device.MediaPlayPause(true);
            await Task.Delay(400);
            device.ClearImage();
            await Task.Delay(1500); // más de una vuelta del reloj, que es quien la reacomoda
            int off = b.Obs!.BaseWidth;
            var boxOff = b.Item.GetBox();
            device.MediaPlayPause(false);
            for (int i = 0; i < 30 && b.Obs.BaseWidth == 0; i++) await Task.Delay(100);
            r["sin_imagen"] = new { ancho_apagada = off, caja_igual = boxB == boxOff };
            if (off != 0) Fail("sin imagen: la prueba no la dejó en 0×0");
            if (boxB != boxOff) Fail($"al quedarse sin imagen cambió de tamaño ({boxB} → {boxOff})");
            await Task.Delay(1200);

            // ---- 4. Cambiar la cámara en una escena la cambia en todas; con su audio, esa va sola y no pierde nada
            var fps60 = new Dictionary<string, string> { [CameraKeys.Resolution] = "1280x720", [CameraKeys.Fps] = "60" };
            _vm.UpdateCamera(a, fps60);
            if (cb.Settings.GetValueOrDefault(CameraKeys.Fps) != "60" || cb.Settings.GetValueOrDefault(CameraKeys.Resolution) != "1280x720") Fail("el cambio de resolución no llegó a la otra escena");
            _vm.SelectedScene = second;
            _vm.AddSource(new SourceConfig { Kind = SourceKind.Color, Name = "Encima", Transform = new SourceTransform { X = 0, Y = 0, W = 0.1, H = 0.1 }, Settings = { ["color"] = "4278190335" } });
            await Task.Delay(300);
            var box = b.Item!.GetBox();
            _vm.UpdateCamera(b, new Dictionary<string, string>(fps60) { [CameraKeys.UseAudio] = "true" });
            for (int i = 0; i < 30 && (b.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(200);
            await Task.Delay(1200);
            var alone = b.Item?.GetBox();
            bool styled = _vm.HasStyleFilter(cb.Id) && _vm.HasAdjustFilter(cb.Id), inMixer = _vm.Mixer.Any(m => m.Config == cb);
            r["con_audio"] = new { propia = b.Obs?.HasAudio, borde_y_color = styled, en_mezclador = inMixer, aparatos = _vm.SharedCameraCount - count0 };
            if (_vm.SharedCameraOf(b) != null || b.Obs?.HasAudio != true || !inMixer) Fail("con audio no quedó con su propia fuente");
            if (!styled || alone is not { } z || Math.Abs(z.X - box.X) > 1.5 || Math.Abs(z.W - box.W) > 1.5) Fail("al prender el audio perdió su borde, color o lugar");
            _vm.UpdateCamera(b, new Dictionary<string, string>()); // en automático: toma lo de la otra, no se lo borra
            await Task.Delay(600);
            if (ca.Settings.GetValueOrDefault(CameraKeys.Resolution) != "1280x720" || cb.Settings.GetValueOrDefault(CameraKeys.Resolution) != "1280x720") Fail("al volver a compartir se perdió la resolución");
            if (!ReferenceEquals(_vm.SharedCameraOf(b), device) || _vm.Mixer.Any(m => m.Config == cb)) Fail("al apagar el audio no volvió a compartir");

            // ---- 5. En el vertical también, sin abrir otra
            _window.SelectFormat(OutputFormat.Both);
            await Task.Delay(1200);
            r["vertical"] = $"{b.VMirror?.BaseWidth}x{b.VMirror?.BaseHeight}";
            if ((b.VMirror?.BaseWidth ?? 0) == 0) Fail("no salió en el vertical");
            if (_vm.SharedCameraCount - count0 != 1) Fail("el vertical abrió otro aparato");
            _window.SelectFormat(OutputFormat.Horizontal);

            // ---- 6. Quitarla de una escena no la apaga en la otra; quitarla de las dos cierra el aparato
            _vm.RemoveScene(second); second = null; b = null;
            await Task.Delay(500);
            if (_vm.SharedCameraCount - count0 != 1 || !device.IsAlive || a.Obs.BaseWidth == 0) Fail("al borrar una escena se apagó la cámara de la otra");
            _vm.SelectedScene = first;
            _vm.RemoveSource(a); a = null;
            await Task.Delay(500);
            r["al_quitarlas"] = _vm.SharedCameraCount - count0;
            if (_vm.SharedCameraCount != count0 || device.IsAlive) Fail("el aparato quedó abierto sin que nadie lo use");
        }
        catch (Exception ex) { Fail(ex.Message); AppLog.Error("autotest cámara compartida", ex); }
        finally
        {
            if (third != null) _vm.RemoveScene(third);
            if (second != null) _vm.RemoveScene(second);
            _vm.SelectedScene = first;
            if (a != null && first.Sources.Contains(a)) _vm.RemoveSource(a);
            SourceFactory.CameraStandIn = null;
            _window.SelectFormat(OutputFormat.Horizontal); // sin lienzo vertical, para cambiar lo guardado
            first.Config.Vertical = keepVertical;
            _window.SelectFormat(keepFormat);
            AppLog.Info("Autotest cámara compartida: " + System.Text.Json.JsonSerializer.Serialize(r));
        }

        static bool IsBlank(byte[] px) { for (int i = 0; i < px.Length; i += 4) if (px[i] + px[i + 1] + px[i + 2] > 45) return false; return true; }
    }
}
