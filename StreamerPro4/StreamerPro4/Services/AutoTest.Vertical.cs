using System.Diagnostics;
using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// La salida vertical (9:16) de punta a punta: en «Horizontal» no existe nada del vertical; en «Horizontal + Vertical»
/// salen las dos a la vez a pruebas/…  y pruebas/…_v; cortar solo el vertical no tumba el horizontal; en «Vertical» no
/// hay codificador horizontal; las plantillas, el recorte y el lienzo activo; y lo que debe volver al reabrir.
/// </summary>
public sealed partial class AutoTest
{
    public const string ReopenVerticalFile = "reabrir-vertical.json";

    /// <summary>En vivo en «Horizontal» (de fábrica): ni lienzo, ni espejos, ni vista previa, ni codificador del vertical.</summary>
    async Task CheckHorizontalHasNoVertical(string when)
    {
        var encoders = await Task.Run(_vm.Engine!.LiveEncoderNames);
        var r = new Dictionary<string, object>
        {
            ["formato"] = OutputFormats.ToId(_vm.Format),
            ["lienzo_vertical"] = _vm.VerticalCanvasExists,
            ["espejos"] = ObsMirror.Count,
            ["vista_previa_vertical"] = _vm.VerticalPreviewCreated,
            ["codificadores_vivos"] = encoders,
            ["cuadro_ms"] = await FrameMedianMs(8),
        };
        _result["horizontal_sin_vertical_" + when] = r;
        AppLog.Info($"Autotest vertical ({when}): formato {r["formato"]}, lienzo vertical {r["lienzo_vertical"]}, espejos {r["espejos"]}, vista previa vertical {r["vista_previa_vertical"]}, codificadores [{string.Join(", ", encoders)}], cuadro {r["cuadro_ms"]} ms");
        if (_vm.Format != OutputFormat.Horizontal) _failures.Add($"vertical: el formato de fábrica no es Horizontal ({when})");
        if (_vm.VerticalCanvasExists || ObsMirror.Count > 0 || _vm.VerticalPreviewCreated) _failures.Add($"vertical: en «Horizontal» existe algo del vertical ({when})");
        if (encoders.Any(e => e.EndsWith("-v"))) _failures.Add($"vertical: en «Horizontal» hay un codificador del vertical ({when})");
    }

    /// <summary>
    /// El audio del «Video de prueba» (tono de 660 Hz) en la mezcla que recibe el codificador (pista 1), solo: todo lo demás
    /// del mezclador se silencia mientras se mide (la voz silenciada tampoco dispara «Bajar al hablar»), y después vuelve
    /// como estaba. Así se compara el mismo sonido en «Horizontal», «Horizontal + Vertical» y «Vertical».
    /// </summary>
    async Task<(double Rms, double Peak)> MeasureVideoAudio(string label, Dictionary<string, object> r)
    {
        var eng = _vm.Engine!;
        var video = _vm.Scenes.SelectMany(sc => sc.Sources).FirstOrDefault(x => x.Name == AutoTestNames.Video);
        if (video?.Obs == null) { _failures.Add("audio del video: no está el «Video de prueba»"); return (-100, -100); }
        // Primero la mezcla completa un segundo (que el medidor oye algo), después solo el video.
        double fullRms;
        using (var full = ObsMixMeter.Start(eng))
        {
            await Task.Delay(1200);
            fullRms = full?.Read().RmsDb ?? -100;
        }
        var vch = _vm.Mixer.FirstOrDefault(c => c.Config.Id == video.Config.Id);
        var muted = new List<(ObsSource Src, bool Was)>();
        foreach (var ch in _vm.Mixer)
            if (ch.Obs != null && !ReferenceEquals(ch.Obs, video.Obs) && ch.Config.Id != video.Config.Id) { muted.Add((ch.Obs, ch.Obs.Muted)); ch.Obs.Muted = true; }
        bool videoWasMuted = video.Obs.Muted;
        video.Obs.Muted = false;
        // Sin 🎧 mientras se mide: con «Escuchar» prendido libobs calla la fuente en la mezcla si hay una captura del
        // escritorio del mismo aparato que no está silenciada (obs-audio.c should_silence_monitored_source), y en el
        // runner esa captura no tiene aparato, así que nunca procesa su silencio. Es lo correcto en una PC; aquí estorba.
        bool videoWasMonitored = vch?.Monitor ?? false;
        if (vch != null) vch.Monitor = false;
        try
        {
            if (video.Obs.MediaState is MediaState.Ended or MediaState.Stopped) video.Obs.MediaRestart();
            using var meter = ObsMixMeter.Start(eng);
            if (meter == null) { _failures.Add("audio del video: no se pudo medir la mezcla"); return (-100, -100); }
            await Task.Delay(1500);
            meter.Reset();
            await Task.Delay(3000);
            var (rms, peak, n) = meter.Read();
            var diag = new
            {
                visible = video.Visible, silenciado = video.Obs.Muted, volumen = video.Obs.Volume, medidor_canal_db = vch?.LeftDb,
                canal_en_mezclador = vch != null, silenciados = muted.Count, mezcla_completa_rms = fullRms,
            };
            r["audio_video_" + label] = new { rms_dbfs = rms, pico_dbfs = peak, muestras = n, estado_video = video.Obs.MediaState.ToString(), diag };
            AppLog.Info($"Autotest audio del video ({label}): RMS {rms} dBFS, pico {peak} dBFS ({n} muestras, {video.Obs.MediaState}); {System.Text.Json.JsonSerializer.Serialize(diag)}");
            return (rms, peak);
        }
        finally
        {
            video.Obs.Muted = videoWasMuted;
            if (vch != null) vch.Monitor = videoWasMonitored;
            foreach (var (src, was) in muted) src.Muted = was;
        }
    }

    /// <summary>--juego-real: pone el juego como fuente y anota, segundo a segundo, si hay imagen y si salió el aviso.</summary>
    async Task WatchRealGame(string exe)
    {
        var steps = new List<string>();
        _result["juego_real"] = steps;
        var window = Obs.ObsCatalog.Windows(_vm.Engine!, true).FirstOrDefault(w => string.Equals(w.Executable, exe, StringComparison.OrdinalIgnoreCase));
        if (window == null) { _failures.Add($"juego real: «{exe}» no sale en la lista"); return; }
        var cfg = new SourceConfig { Kind = SourceKind.Game, Name = "Juego real", Settings = { ["window"] = window.Id } };
        var t = System.Diagnostics.Stopwatch.StartNew();
        _vm.AddSource(cfg);
        var src = _vm.Sources.First(x => x.Config == cfg);
        string last = "";
        while (t.Elapsed.TotalSeconds < _o.Seconds)
        {
            await Task.Delay(250);
            string now = $"imagen {src.Obs?.Width}x{src.Obs?.Height}" + (_vm.GameHookNoticeVisible ? " · aviso: " + _vm.GameHookNoticeText : "");
            if (now != last) steps.Add($"{DateTime.Now:HH:mm:ss.f} (+{t.Elapsed.TotalSeconds:0.0} s) {last = now}");
        }
        if (!(src.Obs?.Width > 0)) _failures.Add("juego real: terminó sin imagen");
        if (src.Obs is { } o && _vm.Engine!.GrabSource(o, 960) is { } g)
        {
            double sum = 0;
            for (int i = 0; i < g.Rgba.Length; i += 4) sum += g.Rgba[i] + g.Rgba[i + 1] + g.Rgba[i + 2];
            steps.Add($"brillo promedio {sum / (g.Rgba.Length / 4 * 3):0.0}");
        }
        _vm.RemoveSource(src);
    }

    /// <summary>Capturas de las barritas de señal en cada nivel.</summary>
    async Task ShowSignals()
    {
        var card = (System.Windows.FrameworkElement)_window.FindName("TarjetaTransmision");
        foreach (var level in Enum.GetValues<SignalLevel>())
        {
            _vm.PreviewSignal(level, level is SignalLevel.Mediocre ? "Twitch" : null);
            await Task.Delay(60);
            Draw(card, $"97-senal-{(int)level}-{level}.png");
        }
        _vm.PreviewSignal(SignalLevel.Off);
    }

    /// <summary>--solo-vertical: para probar en una PC sin salir en vivo (una «cámara» de video y el video de «juego»).</summary>
    async Task CheckVerticalOnly()
    {
        if (_o.RealGame != null) { await WatchRealGame(_o.RealGame); return; }
        if (_o.VstOnly) { await ShowSignals(); await CheckVst(); return; }
        if (_o.ChatOnly) { await CheckChat(); return; }
        if (_o.AsideOnly) { await CheckCameraAside(); return; }
        var cfg = new SourceConfig
        {
            Kind = SourceKind.Media, Name = AutoTestNames.Camera, Muted = true,
            Settings = { ["local_file"] = Path.GetFullPath(_o.CameraVideoPath ?? _o.VideoPath ?? ""), ["looping"] = "true" },
        };
        CameraDefaults.Apply(cfg, 1280, 720);
        _vm.AddSource(cfg);
        await Task.Delay(2000);
        
        if (_o.RepeatOnly) { await CheckRepeat(); return; }
        if (_o.ScenesOnly) { await CheckSceneOrder(); return; }
        if (_o.CropOnly) { await CheckSideCrop(); return; }
        if (_o.SharedCameraOnly) { await CheckSharedCamera(); return; }
        if (_o.AdOnly) { await CheckAd(); return; }
        if (_o.TitlesOnly) { await CheckTitles(); return; }
        if (_o.BackgroundsOnly) { await CheckBackgrounds(); return; }
        if (_o.BordersOnly) { await CheckAnimatedBorders(); return; }
        if (_o.DestinationsOnly) { await CheckDestinationSwitches(); return; }
        if (!_o.SourcesOnly) await CheckReplay();
        if (_o.ReplayOnly) return;
        await CheckSourceCanvases();
        await CheckDevicesClear();
        if (_o.SourcesOnly) return;
        await CheckSceneOrder();
        await CheckOverlays();
        await CheckBusyGame();
        await CheckVertical();
        await CheckVerticalNotSetUp();
    }

    /// <summary>
    /// «Otro programa ya tiene el juego» (informes SP4-52VC y SP4-JYA4, cod.exe): se toma el canal del gancho de una ventana
    /// propia, se pone como Juego y tiene que avisar; al soltarlo, la app sigue sola sin tocar nada.
    /// </summary>
    async Task CheckBusyGame()
    {
        var r = new Dictionary<string, object>();
        _result["juego_ocupado"] = r;
        using var form = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe",
            "-NoProfile -Command \"Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'SP4 juego de prueba'; $f.Width = 640; $f.Height = 400; [void]$f.ShowDialog()\"")
            { CreateNoWindow = true, UseShellExecute = false })!;
        string? log = null;
        void Line(Obs.ObsLogLevel _, string t) { if (t.StartsWith("[game-capture: 'Ocupado")) log = t; }
        SourceVM? src = null;
        try
        {
            string? window = null;
            for (int i = 0; i < 40 && window == null; i++)
            {
                await Task.Delay(250);
                window = Obs.ObsCatalog.Windows(_vm.Engine!, true).FirstOrDefault(w => w.Title.Contains("SP4 juego de prueba"))?.Id;
            }
            if (window == null) { _failures.Add("juego ocupado: no salió la ventana de prueba"); return; }
            var cfg = new SourceConfig { Kind = SourceKind.Game, Name = "Ocupado", Settings = { ["window"] = window } };
            Obs.ObsEngine.Log += Line;
            using (new System.IO.Pipes.NamedPipeServerStream("CaptureHook_Pipe" + form.Id, System.IO.Pipes.PipeDirection.InOut, 1))
            {
                _vm.AddSource(cfg);
                src = _vm.Sources.FirstOrDefault(x => x.Config == cfg);
                for (int i = 0; i < 40 && !_vm.GameHookNoticeVisible; i++) await Task.Delay(250);
                r["linea"] = log ?? "";
                r["aviso"] = _vm.GameHookNoticeVisible ? _vm.GameHookNoticeText : "";
                if (!_vm.GameHookNoticeVisible) _failures.Add("juego ocupado: no avisó");
                await Task.Delay(300);
                if (Screenshot.Capture(new System.Windows.Interop.WindowInteropHelper(_window).Handle) is { } shot) Screenshot.SavePng(shot, Path.Combine(_o.OutDir, "58-juego-ocupado.png"));
            }
            await Task.Delay(5000);
            r["al_soltarlo"] = log ?? "";
            if (log == null || log.Contains("init_pipe")) _failures.Add("juego ocupado: al soltarlo no volvió a intentar");
        }
        finally
        {
            Obs.ObsEngine.Log -= Line;
            if (src != null) _vm.RemoveSource(src);
            _vm.CloseGameHookNotice();
            try { form.Kill(); } catch (InvalidOperationException) { }
        }
    }

    /// <summary>
    /// Cada archivo de --capas, puesto desde «Imagen»: un rectángulo naranja en el centro y transparente alrededor. Las
    /// que se llaman «animada…» además se tienen que mover.
    /// </summary>
    async Task CheckOverlays()
    {
        if (string.IsNullOrEmpty(_o.OverlayDir)) return;
        var r = new Dictionary<string, object>();
        _result["capas"] = r;
        // Cambiar de escena mientras se convierte: la animación entra en la escena donde se pidió.
        string webp = Path.Combine(_o.OverlayDir, "animada.webp");
        if (File.Exists(webp) && _vm.SelectedScene is { } home)
        {
            var adding = _window.AddFileAsync(SourceKind.Image, webp);
            _vm.AddScene();
            var other = _vm.SelectedScene!;
            var added = await adding;
            bool ok = other != home && home.Sources.Any(x => x.Config == added) && other.Sources.All(x => x.Config != added);
            r["cambio_de_escena"] = ok;
            if (!ok) _failures.Add("capas: al cambiar de escena, la animación no entró donde se pidió");
            _vm.RemoveScene(other);
            _vm.SelectedScene = home;
            if (home.Sources.FirstOrDefault(x => x.Config == added) is { } extra) _vm.RemoveSource(extra);
            await Task.Delay(300);
        }
        foreach (string path in Directory.GetFiles(_o.OverlayDir).OrderBy(p => p))
        {
            string name = Path.GetFileName(path);
            var cfg = await _window.AddFileAsync(SourceKind.Image, path);
            if (cfg == null) { _failures.Add($"capas: «{name}» no se pudo abrir"); continue; }
            await Task.Delay(1000);
            var s = _vm.Sources.FirstOrDefault(x => x.Config == cfg);
            var a = s?.Obs == null ? null : _vm.Engine!.GrabSource(s.Obs, 640);
            await Task.Delay(230);
            var b = s?.Obs == null ? null : _vm.Engine!.GrabSource(s.Obs, 640);
            if (a is { } g && b is { } h && g.Rgba.Length == h.Rgba.Length)
            {
                // Transparente: en el lienzo, la orilla de la capa enseña el cielo del video de abajo (no negro).
                var sky = CanvasShot.Grab(_vm.Engine!)?.At(_vm.Settings.Width * 0.6, _vm.Settings.Height * 0.18) ?? (0, 0, 0);
                if (name.StartsWith("animada-vp9")) CanvasShot.Grab(_vm.Engine!)?.Save(Path.Combine(_o.OutDir, "59-capa-webm.png"));
                if (name == "animada.webp") CanvasShot.Grab(_vm.Engine!)?.Save(Path.Combine(_o.OutDir, "59b-capa-webp.png"));
                // El color se mira en el lienzo (lo que sale al aire): la foto de un video de 12 bits sale en luz lineal.
                var mid = CanvasShot.Grab(_vm.Engine!)?.At(_vm.Settings.Width * 0.5, _vm.Settings.Height * 0.65) ?? (0, 0, 0);
                int moved = 0;
                for (int i = 0; i < g.Rgba.Length; i += 4) if (Math.Abs(g.Rgba[i] - h.Rgba[i]) > 60) moved++;
                bool center = mid.R > 200 && mid.G is > 95 and < 185 && mid.B < 90, clear = sky.B > 100;
                r[name] = new { tipo = cfg.Kind.ToString(), tamano = $"{s!.Obs!.BaseWidth}x{s.Obs.BaseHeight}", centro = $"{mid.R},{mid.G},{mid.B}", debajo = $"{sky.R},{sky.G},{sky.B}", se_mueve = moved };
                if (!center) _failures.Add($"capas: «{name}» no se ve");
                if (!clear) _failures.Add($"capas: «{name}» perdió la transparencia");
                if (name.StartsWith("animada") && moved < 50) _failures.Add($"capas: «{name}» no se mueve");
            }
            else { r[name] = new { tipo = cfg.Kind.ToString(), tamano = "nada" }; _failures.Add($"capas: «{name}» no se ve"); }
            if (s != null) _vm.RemoveSource(s);
        }
    }

    /// <summary>
    /// Quien configuró solo su plataforma y dejó el vertical en Corillo sin canal ni clave: el horizontal sale y se avisa.
    /// (Con --server a un servidor RTMP de esta misma PC.)
    /// </summary>
    async Task CheckVerticalNotSetUp()
    {
        _window.SelectFormat(OutputFormat.Both);
        await Task.Delay(1000);
        string before = _vm.VerticalStatusText;
        Shot("70-vertical-sin-configurar.png");
        bool started = await _vm.StartLiveAsync();
        for (int i = 0; i < 20 && _vm.LiveState == LiveState.Connecting; i++) await Task.Delay(500);
        await Task.Delay(1500);
        _result["vertical_sin_configurar"] = new { antes = before, salio = started, en_vivo = _vm.IsLive, vertical = _vm.VerticalState.ToString(), aviso = _vm.Banner ?? "", reintentar = _vm.VerticalCanRetry };
        Shot("71-solo-horizontal-con-aviso.png");
        if (before != L.T("s.v.estado.falta")) _failures.Add($"vertical sin configurar: dice «{before}»");
        if (!started || !_vm.IsLive) _failures.Add("vertical sin configurar: el horizontal no salió en vivo");
        if (_vm.VerticalState != VerticalLiveState.Off || string.IsNullOrEmpty(_vm.Banner)) _failures.Add("vertical sin configurar: no avisó");
        if (!_vm.VerticalCanRetry) _failures.Add("vertical sin configurar: no ofrece «Reintentar»");
        await _vm.StopLiveAsync();
        // Solo «Vertical»: ahí sí se detiene y dice qué falta (no hay otra cosa que salga).
        _window.SelectFormat(OutputFormat.Vertical);
        await Task.Delay(1000);
        if (await _vm.StartLiveAsync()) { _failures.Add("«Vertical» sin configurar: salió en vivo"); await _vm.StopLiveAsync(); }
        else if (string.IsNullOrEmpty(_vm.Banner)) _failures.Add("«Vertical» sin configurar: no dijo qué falta");
        _window.SelectFormat(OutputFormat.Horizontal);
        await Task.Delay(500);
    }

    /// <summary>El cuadro a mano: la línea entre franjas, un lado, moverlo sin teclas y «Verla entera» / «Llenar».</summary>
    async Task CheckFreeFrame(ObsCanvas vc, SourceVM? cam, SourceVM game, Dictionary<string, object> r)
    {
        var ed = _window.VerticalEditor!;
        if (cam?.VConfig == null || game.VConfig == null) return;
        _vm.ApplyVerticalTemplate(VerticalTemplate.CameraGamePanel);
        await Task.Delay(500);
        // El juego se ve completo en su franja, también ultra ancho (a lo más el redondeo).
        var band = VerticalMath.RegionPx(game.VConfig!); var cut = game.VItem!.GetCrop();
        r["juego_completo"] = new { juego = $"{game.Obs!.BaseWidth}x{game.Obs.BaseHeight}", franja = $"{band.W:0}x{band.H:0}", recorte = $"{cut.L},{cut.T},{cut.R},{cut.B}" };
        if (cut.L + cut.T + cut.R + cut.B > 4) _failures.Add("vertical: la plantilla de tres franjas corta el juego");
        var c0 = VerticalMath.RegionPx(cam.VConfig!); var g0 = VerticalMath.RegionPx(game.VConfig!);
        // La cámara escogida; se agarra su orilla de abajo (la línea con el juego) lejos de los tiradores.
        var (px, py) = ed.CanvasToScreen(c0.CenterX, c0.CenterY);
        ed.SimulateClick(px, py);
        await Task.Delay(200);
        var (lx, ly) = ed.CanvasToScreen(c0.CenterX, c0.Bottom);
        var (_, ly2) = ed.CanvasToScreen(c0.CenterX, c0.Bottom + 150);
        ed.SimulateDrag(lx, ly, lx, ly2, shift: false);
        await Task.Delay(400);
        var c1 = VerticalMath.RegionPx(cam.VConfig!); var g1 = VerticalMath.RegionPx(game.VConfig!);
        r["linea_entre_franjas"] = new { camara = $"{c0.H:0} → {c1.H:0}", juego_y = $"{g0.Y:0} → {g1.Y:0}", juego_alto = $"{g0.H:0} → {g1.H:0}" };
        if (c1.H < c0.H + 80) _failures.Add("vertical: arrastrar la orilla de la cámara no cambió su alto");
        if (Math.Abs(g1.Y - c1.Bottom) > 2) _failures.Add("vertical: el juego no siguió la línea de la cámara");
        CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "66-vertical-linea.png"));

        // El juego: moverlo sin teclas mueve el cuadro, no la imagen.
        var (gx, gy) = ed.CanvasToScreen(g1.CenterX, g1.CenterY);
        ed.SimulateClick(gx, gy);
        await Task.Delay(200);
        double focus = game.VConfig!.FocusX;
        var (_, gy2) = ed.CanvasToScreen(g1.CenterX, g1.CenterY + 160);
        ed.SimulateDrag(gx, gy, gx, gy2, shift: false);
        await Task.Delay(300);
        var g2 = VerticalMath.RegionPx(game.VConfig);
        r["mover_cuadro"] = new { y = $"{g1.Y:0} → {g2.Y:0}" };
        if (g2.Y < g1.Y + 60 || Math.Abs(game.VConfig.FocusX - focus) > 1e-6) _failures.Add("vertical: arrastrar no movió el cuadro");
        // Un cuadro alto: llenándolo se recorta; «Verla entera» no corta nada.
        _vm.SetVerticalRect(game, new LayoutRect(100, 700, 500, 900), final: true);
        _vm.SetVerticalFill(game, true);
        await Task.Delay(300);
        var full = game.VItem!.GetCrop();
        _vm.SetVerticalFill(game, false);
        await Task.Delay(300);
        var whole = game.VItem.GetCrop();
        r["llenar_entera"] = new { llenar = $"{full.L},{full.T},{full.R},{full.B}", entera = $"{whole.L},{whole.T},{whole.R},{whole.B}" };
        if (full.L + full.R <= 0) _failures.Add("vertical: «Llenar el cuadro» no recortó");
        if (whole.L + whole.T + whole.R + whole.B != 0) _failures.Add("vertical: «Verla entera» sigue recortando");
        _vm.SetVerticalFill(game, true);
    }

    /// <summary>El mapa del juego: un pedazo aparte en el vertical, del mismo color que el original y sin otra captura.</summary>
    async Task CheckGameMap(ObsCanvas vc, SourceVM game, Dictionary<string, object> r)
    {
        _vm.ApplyVerticalTemplate(VerticalTemplate.CameraGamePanel);
        await Task.Delay(300);
        var region = new CropRegion(0.05, 0.05, 0.25, 0.25);
        double aspect = _vm.SnapshotForCrop(game)?.Aspect ?? 0;
        var map = aspect > 0 ? _vm.AddGameCrop(game, region, GameCrop.Wide, aspect) : null;
        await Task.Delay(700);
        if (map?.VItem == null || map.Obs == null) { _failures.Add("mapa: no se puso en el vertical"); return; }
        int w = map.Obs.BaseWidth, h = map.Obs.BaseHeight, gw = game.Obs!.BaseWidth, gh = game.Obs.BaseHeight;
        if (Math.Abs(w - gw * 0.25) > 1 || Math.Abs(h - gh * 0.25) > 1) _failures.Add($"mapa: mide {w}x{h} y el juego {gw}x{gh}");
        // Lo que se ve en el lienzo contra la misma zona de la fuente (el video se mueve: se compara el promedio).
        var at = _vm.VerticalVisibleRect(map);
        var shot = CanvasShot.Grab(vc);
        var orig = _vm.SnapshotForCrop(game);
        double seen = shot?.Luma(at.X + 4, at.Y + 4, at.W - 8, at.H - 8) ?? 0, want = 0;
        if (orig is { } o)
        {
            int n = 0;
            for (int y = (int)(o.H * 0.06); y < o.H * 0.29; y += 4)
                for (int x = (int)(o.W * 0.06); x < o.W * 0.29; x += 4) { int i = (y * o.W + x) * 4; want += 0.2126 * o.Rgba[i] + 0.7152 * o.Rgba[i + 1] + 0.0722 * o.Rgba[i + 2]; n++; }
            want /= Math.Max(1, n);
        }
        shot?.Save(Path.Combine(_o.OutDir, "67-vertical-mapa.png"));
        r["mapa"] = new { tamano = $"{w}x{h}", sitio = $"{at.X:0},{at.Y:0} {at.W:0}x{at.H:0}", brillo = Math.Round(seen), brillo_original = Math.Round(want), en_horizontal = _window.Editor != null && _vm.HitTest(5, 5) == map };
        if (seen < 5) _failures.Add("mapa: sale negro en el vertical");
        if (Math.Abs(seen - want) > 20) _failures.Add($"mapa: no se ve igual que en el juego (brillo {seen:0} contra {want:0})");
        // La ventana para escogerlo, y cambiarlo a círculo.
        var win = _window.OpenCropWindow(map, modal: false);
        await Task.Delay(1200);
        if (win == null) _failures.Add("mapa: no abrió la ventana para escogerlo");
        else { Shot(win, "68-escoger-mapa.png"); win.Close(); }
        _vm.UpdateGameCrop(map, game, GameCrop.Reshape(region, GameCrop.Circle, aspect), GameCrop.Circle, aspect);
        await Task.Delay(500);
        if (!_vm.HasVerticalStyleFilter(map)) _failures.Add("mapa: en círculo no tiene la forma");
        CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "67b-vertical-mapa-circulo.png"));
        Shot("67c-mapa-ventana.png");
        int mirrors = ObsMirror.Count;
        _vm.RemoveSource(map);
        await Task.Delay(500);
        r["mapa_espejos"] = $"{mirrors} → {ObsMirror.Count}";
        if (ObsMirror.Count >= mirrors) _failures.Add("mapa: al quitarlo no se soltó");
    }

    async Task CheckVertical()
    {
        var r = new Dictionary<string, object>();
        _result["vertical"] = r;
        var eng = _vm.Engine!;
        try
        {
            // ---- 0. El audio del video en «Horizontal» (la referencia)
            // (Con --solo-vertical no: no hay nada en vivo con qué compararlo.)
            var audioH = _o.VerticalOnly ? 0 : (await MeasureVideoAudio("horizontal", r)).Item1;
            if (audioH < -45) _failures.Add($"audio del video: en «Horizontal» no se oye el video ({audioH} dBFS): la prueba no sirve");

            // ---- 1. «Horizontal + Vertical»: el lienzo nace con la plantilla de fábrica
            var sw = Stopwatch.StartNew();
            bool ok = _window.SelectFormat(OutputFormat.Both);
            r["crear_ms"] = sw.ElapsedMilliseconds;
            await Task.Delay(1500);
            r["formato_ambos"] = ok && _vm.Format == OutputFormat.Both;
            r["lienzo_creado"] = _vm.VerticalCanvasExists;
            r["vista_previa_vertical"] = _vm.VerticalPreviewCreated;
            r["espejos"] = ObsMirror.Count;
            r["pestanas"] = _window.TabMode;
            if (!ok || !_vm.VerticalCanvasExists) { _failures.Add("vertical: no se creó el lienzo vertical"); return; }
            if (!_vm.VerticalPreviewCreated) _failures.Add("vertical: no se creó la vista previa vertical");
            var vc = _vm.VerticalObsCanvas!;
            var sc = _vm.SelectedScene!;
            r["plantilla_inicial"] = _vm.CurrentVerticalTemplate()?.ToString() ?? "ninguna";
            if (_vm.CurrentVerticalTemplate() != VerticalTemplate.CameraGamePanel) _failures.Add($"vertical: la plantilla de fábrica no es la de tres franjas ({r["plantilla_inicial"]})");
            CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "60a-vertical-tres-franjas.png"));
            _vm.ApplyVerticalTemplate(VerticalTemplate.CameraTop); // el resto de la prueba mide esta
            await Task.Delay(700);
            var cam = sc.Sources.FirstOrDefault(s => s.Name == AutoTestNames.Camera);
            // El juego del vertical es lo que el público ve de fondo en el horizontal (aquí el video, que tapa la pantalla).
            var gameCfg = VerticalMath.FindGame(sc.Config.Sources, VerticalMath.FindCamera(sc.Config.Sources));
            var game = sc.Sources.FirstOrDefault(s => s.Config == gameCfg);
            r["escondidas_en_vertical"] = sc.Sources.Where(s => s.VConfig is { Visible: false }).Select(s => s.Name).ToList();
            r["camara_y_juego"] = new { camara = cam?.Name, juego = game?.Name };
            if (cam?.VItem == null || game?.VItem == null) _failures.Add("vertical: la cámara o el juego no están en el vertical");
            // El horizontal no cambió (cada lienzo tiene su sitio) y el vertical no hereda su estilo.
            if (cam != null) r["camara_estilo_vertical"] = _vm.HasVerticalStyleFilter(cam);
            if (cam != null && _vm.HasVerticalStyleFilter(cam)) _failures.Add("vertical: la cámara heredó el estilo del horizontal");
            Shot("60-formato-ambos.png");
            // Con los dos, el audio sale una vez (el lienzo vertical no mezcla): igual que en «Horizontal», no 6 dB más.
            var audioB = _o.VerticalOnly ? audioH : (await MeasureVideoAudio("ambos", r)).Item1;
            if (Math.Abs(audioB - audioH) > 1.5) _failures.Add($"audio del video: en «Horizontal + Vertical» va a {audioB} dBFS y en «Horizontal» a {audioH} (¿doble o perdido?)");
            // Vista previa apagada: las dos vistas nativas se esconden (si no, la vertical tapa «Vista previa apagada»).
            _vm.PreviewOn = false;
            await Task.Delay(800);
            r["vista_apagada_ambos"] = new { horizontal = _window.Vista.Visibility.ToString(), vertical = _window.VistaVertical.Visibility.ToString(), aviso = _window.VistaApagada.Visibility.ToString() };
            Shot("60b-ambos-vista-apagada.png");
            if (_window.VistaVertical.Visibility == System.Windows.Visibility.Visible || _window.Vista.Visibility == System.Windows.Visibility.Visible)
                _failures.Add("vertical: con la vista previa apagada una vista nativa sigue visible (tapa el aviso)");
            _vm.PreviewOn = true;
            await Task.Delay(800);

            // Lo que sale: la cámara arriba (un tercio) y el juego abajo, llenos (sin barras negras).
            var shot = CanvasShot.Grab(vc);
            if (shot == null) _failures.Add("vertical: no se pudo leer el lienzo vertical");
            else
            {
                shot.Save(Path.Combine(_o.OutDir, "61-vertical-camara-arriba.png"));
                double top = shot.Luma(40, 40, 1000, 560), bottom = shot.Luma(40, 700, 1000, 1180);
                double leftStrip = shot.Luma(0, 700, 12, 1180), rightStrip = shot.Luma(1068, 700, 12, 1180);
                r["brillo"] = new { camara = Math.Round(top), juego = Math.Round(bottom), orilla_izq = Math.Round(leftStrip), orilla_der = Math.Round(rightStrip) };
                AppLog.Info($"Autotest vertical: brillo cámara {top:0}, juego {bottom:0}, orillas {leftStrip:0}/{rightStrip:0}");
                if (top < 8 || bottom < 8) _failures.Add("vertical: el lienzo vertical sale negro");
                if (leftStrip < 4 && rightStrip < 4) _failures.Add("vertical: el juego no llena su región (barras a los lados)");
            }
            if (game?.VItem != null)
            {
                var crop = game.VItem.GetCrop();
                r["juego_recorte"] = $"{crop.L},{crop.T},{crop.R},{crop.B}";
                if (crop.L + crop.R <= 0) _failures.Add("vertical: el juego no se recortó para llenar su franja");
            }

            // ---- 2. Todas las plantillas
            var plantillas = new Dictionary<string, object>();
            foreach (var tpl in Enum.GetValues<VerticalTemplate>())
            {
                _vm.ApplyVerticalTemplate(tpl);
                await Task.Delay(700);
                var cur = _vm.CurrentVerticalTemplate();
                plantillas[tpl.ToString()] = new { marcada = cur?.ToString() ?? "ninguna", camara_visible = cam?.VConfig?.Visible, camara_estilo = cam != null && _vm.HasVerticalStyleFilter(cam) };
                if (cur != tpl) _failures.Add($"vertical: la plantilla {tpl} no quedó marcada");
                if (tpl == VerticalTemplate.Floating && cam != null && !_vm.HasVerticalStyleFilter(cam)) _failures.Add("vertical: la burbuja flotante no tiene estilo");
                if (tpl == VerticalTemplate.GameOnly && cam?.VConfig?.Visible != false) _failures.Add("vertical: «Solo juego» enseña la cámara");
                CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, $"62-vplantilla-{tpl}.png"));
            }
            r["plantillas"] = plantillas;
            _vm.ApplyVerticalTemplate(VerticalTemplate.CameraTop);
            await Task.Delay(500);
            // Cuánto cuesta dibujar los dos lienzos sin transmitir (la referencia: «horizontal_sin_vertical_en_vivo»).
            r["cuadro_ms_ambos_sin_transmitir"] = await FrameMedianMs(10);

            // ---- 2b. Acercar la cámara en el vertical (su propio zoom y encuadre; el horizontal no cambia)
            if (cam?.VItem != null && cam.VConfig != null)
            {
                double hZoom = cam.Config.Style?.Zoom ?? 1;
                var c0 = cam.VItem.GetCrop();
                var (sw0, sh0) = (cam.Obs?.BaseWidth ?? 0, cam.Obs?.BaseHeight ?? 0);
                _vm.SetZoom(cam, CanvasKind.Vertical, 2.0, 0.5, 0.45, final: true);
                await Task.Delay(700);
                var c1 = cam.VItem.GetCrop();
                double w0 = sw0 - c0.L - c0.R, w1 = sw0 - c1.L - c1.R, h0 = sh0 - c0.T - c0.B, h1 = sh0 - c1.T - c1.B;
                CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "69-vertical-zoom-camara.png"));
                _vm.ApplyVerticalTemplate(VerticalTemplate.Floating);
                await Task.Delay(700);
                var floatZoom = cam.VConfig?.Style?.Zoom ?? 0;
                bool floatFilter = _vm.HasVerticalStyleFilter(cam);
                CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "69b-vertical-zoom-burbuja.png"));
                _vm.ApplyVerticalTemplate(VerticalTemplate.CameraTop);
                await Task.Delay(700);
                r["zoom_camara"] = new
                {
                    recorte_1x = $"{c0.L},{c0.T},{c0.R},{c0.B}", recorte_2x = $"{c1.L},{c1.T},{c1.R},{c1.B}",
                    ventana = $"{w0:0}x{h0:0} → {w1:0}x{h1:0}", zoom_horizontal = $"{hZoom} → {cam.Config.Style?.Zoom ?? 1}",
                    burbuja_zoom = floatZoom, burbuja_filtro = floatFilter, de_vuelta = cam.VConfig?.Style?.Zoom ?? 0,
                };
                if (sw0 > 0 && (Math.Abs(w1 - w0 / 2) > 2 || Math.Abs(h1 - h0 / 2) > 2)) _failures.Add($"vertical: acercar 2× la cámara no dejó la mitad ({w0:0}x{h0:0} → {w1:0}x{h1:0})");
                if (Math.Abs((cam.Config.Style?.Zoom ?? 1) - hZoom) > 1e-9) _failures.Add("vertical: acercar en el vertical cambió el zoom del horizontal");
                if (Math.Abs(floatZoom - 2.0) > 1e-9 || !floatFilter) _failures.Add($"vertical: la burbuja no se quedó con el zoom ({floatZoom}, filtro {floatFilter})");
                if (Math.Abs((cam.VConfig?.Style?.Zoom ?? 0) - 2.0) > 1e-9) _failures.Add("vertical: al volver a «Cámara arriba» se perdió el zoom");
            }

            // ---- 3. Lienzo activo: un clic en la vista previa vertical; arrastrar el juego mueve el recorte; Ctrl mueve la región
            var ed = _window.VerticalEditor!;
            if (game?.VConfig != null)
            {
                var region = VerticalMath.RegionPx(game.VConfig);
                var (cx, cy) = ed.CanvasToScreen(region.CenterX, region.CenterY);
                ed.SimulateClick(cx, cy);
                await Task.Delay(300);
                if (ed.CanvasToScreen(region.CenterX, region.CenterY) != (cx, cy)) _failures.Add("vertical: al tocarlo la vista previa brincó bajo el ratón");
                r["activo_tras_clic"] = _vm.ActiveCanvas.ToString();
                r["escogida_tras_clic"] = _vm.SelectedSource?.Name ?? "";
                if (_vm.ActiveCanvas != CanvasKind.Vertical) _failures.Add("vertical: el clic no hizo activo el lienzo vertical");
                _vm.VerticalDragsImage = true; // «Arrastrar mueve: la imagen»; con Ctrl, el cuadro
                double fx0 = game.VConfig.FocusX;
                var crop0 = game.VItem!.GetCrop();
                var (tx, _) = ed.CanvasToScreen(region.CenterX + 200, region.CenterY);
                ed.SimulateDrag(cx, cy, tx, cy, shift: false);
                await Task.Delay(400);
                var crop1 = game.VItem.GetCrop();
                r["arrastre_recorte"] = new { foco_antes = Math.Round(fx0, 3), foco_despues = Math.Round(game.VConfig.FocusX, 3), recorte_antes = $"{crop0.L},{crop0.R}", recorte_despues = $"{crop1.L},{crop1.R}" };
                if (!(game.VConfig.FocusX < fx0 - 0.05) || crop1.L >= crop0.L) _failures.Add("vertical: arrastrar el juego no movió lo que se ve");
                ed.ForceShow = true;
                ed.Refresh();
                await Task.Delay(600);
                Shot("63-lienzo-activo-vertical.png");
                ed.ForceShow = false;
                // Ctrl + arrastrar: mueve la región (y se guarda como «a mano»).
                var before = VerticalMath.RegionPx(game.VConfig);
                var (_, ty) = ed.CanvasToScreen(region.CenterX, region.CenterY + 100);
                ed.SimulateDrag(cx, cy, cx, ty, shift: false, ctrl: true);
                await Task.Delay(300);
                var after = VerticalMath.RegionPx(game.VConfig);
                r["ctrl_arrastre"] = new { y_antes = Math.Round(before.Y), y_despues = Math.Round(after.Y), plantilla = _vm.CurrentVerticalTemplate()?.ToString() ?? "a mano" };
                if (after.Y <= before.Y + 20) _failures.Add("vertical: Ctrl + arrastrar no movió la región");
                _vm.VerticalDragsImage = false;
                await CheckFreeFrame(vc, cam, game, r);
                await CheckGameMap(vc, game, r);
                // De vuelta a la plantilla, con el recorte que se escogió (se respeta).
                _vm.ApplyVerticalTemplate(VerticalTemplate.CameraTop);
                _vm.ActiveCanvas = CanvasKind.Horizontal;
                await Task.Delay(400);
            }

            // ---- 4. Ajustes → Vertical (Corillo automático y TikTok con su nota)
            var settings = new Windows.SettingsWindow(_vm, focusVertical: true) { Owner = _window };
            settings.Show();
            await Task.Delay(1200);
            settings.ScrollToVertical();
            await Task.Delay(500);
            Shot(settings, "64-ajustes-vertical.png");
            settings.SelectVerticalDestination(VerticalDestinations.TikTok);
            await Task.Delay(600);
            Shot(settings, "64b-ajustes-vertical-tiktok.png");
            settings.Close(); // sin guardar
            if (_o.VerticalOnly) return;

            // ---- 5. En vivo los dos a la vez
            var startV = DateTime.Now;
            var render0 = await Task.Run(eng.GetRenderStats);
            var vframes0 = vc.GetVideoFrames();
            // Respaldo por salida: el vertical pide AMF (el runner no lo tiene, como una tarjeta que no abre) y tiene que
            // seguir con x264 avisando; el horizontal sigue con lo suyo.
            _vm.TestForceVerticalEncoderId = "h264_texture_amf";
            await _vm.StartLiveAsync();
            for (int i = 0; i < 40 && (_vm.LiveState == LiveState.Connecting || _vm.VerticalState == VerticalLiveState.Connecting); i++) await Task.Delay(500);
            r["ambos_conectaron"] = new { horizontal = _vm.IsLive, vertical = _vm.VerticalState.ToString(), segundos = Math.Round((DateTime.Now - startV).TotalSeconds, 1) };
            if (!_vm.IsLive || _vm.VerticalState != VerticalLiveState.Live) { _failures.Add($"vertical: no salieron los dos en vivo ({_vm.VerticalState}; {_vm.Banner})"); if (_vm.IsLive) await _vm.StopLiveAsync(); return; }
            AppLog.Info("Autotest: VERTICAL EN VIVO (horizontal y vertical a la vez)");
            var encoders = await Task.Run(eng.LiveEncoderNames);
            r["codificadores_ambos"] = encoders;
            if (!encoders.Contains("sp4-video") || !encoders.Contains("sp4-video-v")) _failures.Add("vertical: en «Horizontal + Vertical» no están los dos codificadores");
            _vm.TestForceVerticalEncoderId = null;
            r["respaldo_vertical"] = CheckVerticalFallback();
            _vm.Banner = null;
            // Diagnóstico del codificador durante este minuto con los dos en vivo (lo que mandaría quien prueba).
            double frameNoDiag = await FrameMedianMs(10);
            bool diagOn = _vm.StartDiagnostics(_o.OutDir);
            var diag = _vm.Diagnostics;
            double frameDiag = 0;
            var cpu = new List<double>();
            var hk = new List<double>();
            var vk = new List<double>();
            var liveStart = DateTime.Now;
            bool shot2 = false;
            double frameBoth = 0;
            while ((DateTime.Now - liveStart).TotalSeconds < 60)
            {
                await Task.Delay(5000);
                if (double.TryParse(_vm.CpuText.Replace("%", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double c)) cpu.Add(c);
                if (double.TryParse(_vm.KbpsText, out double hkb)) hk.Add(hkb);
                if (double.TryParse(_vm.VerticalKbpsText, out double vkb)) vk.Add(vkb);
                AppLog.Info($"Autotest ambos: t={(DateTime.Now - liveStart).TotalSeconds:0}s horizontal {_vm.KbpsText} kbps ({_vm.DroppedText} perdidos), vertical {_vm.VerticalKbpsText} kbps ({_vm.VerticalDroppedText} perdidos, {_vm.VerticalState}), cpu {_vm.CpuText}, fps {_vm.FpsText}");
                if (!_vm.IsLive) { _failures.Add("vertical: el horizontal se cayó con los dos en vivo"); break; }
                if (_vm.VerticalState != VerticalLiveState.Live) { _failures.Add($"vertical: el vertical se cayó ({_vm.VerticalState})"); break; }
                if (!shot2 && (DateTime.Now - liveStart).TotalSeconds >= 10)
                {
                    shot2 = true;
                    Shot("65-transmision-ambos.png");
                    frameBoth = await FrameMedianMs(10);
                    frameDiag = frameBoth;
                }
            }
            _vm.StopDiagnostics();
            r["diagnostico"] = diagOn ? await CheckDiagnosticsFile(diag, frameNoDiag, frameDiag) : new Dictionary<string, object> { ["error"] = _vm.Banner ?? "?" };
            if (!diagOn) _failures.Add("diagnóstico: no arrancó: " + (_vm.Banner ?? "?"));
            var render1 = await Task.Run(eng.GetRenderStats);
            var vframes1 = vc.GetVideoFrames();
            var vstats = await Task.Run(_vm.VerticalStats);
            r["costo_ambos"] = new
            {
                cuadro_ms = frameBoth,
                cuadros_con_retraso = render1.LaggedFrames - render0.LaggedFrames,
                cuadros_hechos = render1.TotalRendered - render0.TotalRendered,
                horizontal_saltados = render1.SkippedFrames - render0.SkippedFrames,
                vertical_saltados = vframes1.Skipped - vframes0.Skipped,
                vertical_cuadros = vframes1.Total - vframes0.Total,
                cpu_promedio = cpu.Count == 0 ? 0 : Math.Round(cpu.Average(), 1),
                kbps_horizontal = hk.Count == 0 ? 0 : Math.Round(hk.Skip(1).DefaultIfEmpty(0).Average()),
                kbps_vertical = vk.Count == 0 ? 0 : Math.Round(vk.Skip(1).DefaultIfEmpty(0).Average()),
                codificador_vertical = _vm.VerticalEncoderId ?? "",
                vertical_perdidos = vstats.DroppedFrames,
                vertical_bytes = vstats.TotalBytes,
            };
            AppLog.Info("Autotest costo ambos: " + JsonSerializer.Serialize(r["costo_ambos"]));
            if (vstats.DroppedFrames != 0) _failures.Add($"vertical: {vstats.DroppedFrames} cuadros perdidos en el vertical");

            // ---- 6. Cortar solo el vertical: el horizontal sigue
            await _vm.StopVerticalAsync("prueba: corte del vertical");
            await Task.Delay(10000);
            r["corte_vertical"] = new { horizontal_en_vivo = _vm.IsLive, kbps_horizontal = _vm.KbpsText, vertical = _vm.VerticalState.ToString(), reintentar = _vm.VerticalCanRetry, vertical_bytes = _vm.LastVerticalTotals?.Bytes ?? 0 };
            AppLog.Info($"Autotest: vertical cortado; horizontal en vivo {_vm.IsLive} a {_vm.KbpsText} kbps; vertical {_vm.VerticalState}");
            if (!_vm.IsLive) _failures.Add("vertical: cortar el vertical tumbó el horizontal");
            if (!double.TryParse(_vm.KbpsText, out double after0) || after0 < 500) _failures.Add($"vertical: tras cortar el vertical el horizontal va a {_vm.KbpsText} kbps");
            if (!_vm.VerticalCanRetry) _failures.Add("vertical: tras caerse no ofrece «Reintentar»");
            Shot("65b-vertical-cortado.png");
            await _vm.StopLiveAsync();
            var t = _vm.LastTotals;
            r["ambos_totales_horizontal"] = new { bytes = t?.Bytes ?? 0, perdidos = t?.Dropped ?? -1 };
            if (t == null || t.Bytes == 0 || t.Dropped != 0) _failures.Add($"vertical: el horizontal de la prueba doble terminó con {t?.Dropped} perdidos / {t?.Bytes} bytes");
            await Task.Delay(1500);

            // ---- 7. «Vertical» solo: no hay codificador horizontal
            ok = _window.SelectFormat(OutputFormat.Vertical);
            await Task.Delay(1500);
            r["formato_vertical"] = ok && _vm.Format == OutputFormat.Vertical;
            r["vertical_mezcla_audio"] = _vm.VerticalObsCanvas?.MixesAudio ?? false;
            Shot("66-formato-vertical.png");
            await _vm.StartLiveAsync();
            for (int i = 0; i < 40 && _vm.LiveState == LiveState.Connecting; i++) await Task.Delay(500);
            if (!_vm.IsLive) _failures.Add("vertical: en «Vertical» no salió en vivo: " + (_vm.Banner ?? "?"));
            else
            {
                AppLog.Info("Autotest: SOLO VERTICAL EN VIVO");
                // Lo que se oye en «Vertical»: el video tiene que sonar igual que en «Horizontal» (su espejo entrega el audio).
                var (audioV, _) = await MeasureVideoAudio("vertical", r);
                if (audioV < audioH - 1.5 || audioV > audioH + 1.5) _failures.Add($"audio del video: en «Vertical» va a {audioV} dBFS y en «Horizontal» a {audioH}");
                await Task.Delay(9000);
                var encV = await Task.Run(eng.LiveEncoderNames);
                r["codificadores_solo_vertical"] = encV;
                if (encV.Contains("sp4-video") || !encV.Contains("sp4-video-v")) _failures.Add("vertical: en «Vertical» existe el codificador horizontal (o falta el vertical)");
                bool mainProgram = await Task.Run(() => eng.HasOutputSource(0));
                r["programa_horizontal_en_solo_vertical"] = mainProgram;
                if (mainProgram) _failures.Add("vertical: en «Vertical» el lienzo horizontal sigue dibujando la escena");
                Shot("66b-solo-vertical-en-vivo.png");
                await _vm.StopLiveAsync();
                var tv = _vm.LastTotals;
                r["solo_vertical_totales"] = new { bytes = tv?.Bytes ?? 0, perdidos = tv?.Dropped ?? -1, codificador = tv?.Encoder ?? "" };
                if (tv == null || tv.Bytes == 0 || tv.Dropped != 0) _failures.Add($"vertical: «Vertical» terminó con {tv?.Dropped} perdidos / {tv?.Bytes} bytes");
            }
            // Antes del arreglo (espejos sin audio): la misma medida, para ver la diferencia en el informe.
            _vm.MirrorAudioOffForTest = true;
            _vm.RebuildVerticalForTest();
            var (audioVOld, _) = await MeasureVideoAudio("vertical_espejo_sin_audio", r);
            _vm.MirrorAudioOffForTest = false;
            _vm.RebuildVerticalForTest();
            r["audio_video_resumen"] = new { horizontal = audioH, ambos = audioB, vertical = r.ContainsKey("audio_video_vertical") ? r["audio_video_vertical"] : "no midió", vertical_sin_arreglo = audioVOld };

            // ---- 8. De vuelta a «Horizontal»: todo lo del vertical se va
            ok = _window.SelectFormat(OutputFormat.Horizontal);
            await Task.Delay(1500);
            r["volver_horizontal"] = new { lienzo = _vm.VerticalCanvasExists, espejos = ObsMirror.Count, vista_previa = _vm.VerticalPreviewCreated, codificadores = await Task.Run(eng.LiveEncoderNames) };
            if (_vm.VerticalCanvasExists || ObsMirror.Count > 0 || _vm.VerticalPreviewCreated) _failures.Add("vertical: al volver a «Horizontal» quedó algo del vertical");
            Shot("67-formato-horizontal.png");
            // El vertical que se acomodó no se pierde al cambiar de formato.
            r["vertical_guardado_en_horizontal"] = sc.Config.Vertical != null;
            if (sc.Config.Vertical == null) _failures.Add("vertical: cambiar a «Horizontal» borró el vertical guardado");

            // ---- 9. Se queda en «Horizontal + Vertical» para la prueba de reabrir
            _window.SelectFormat(OutputFormat.Both);
            await Task.Delay(1200);
            if (game?.VConfig != null)
            {
                var exp = new
                {
                    formato = OutputFormats.ToId(_vm.Format),
                    plantilla = _vm.CurrentVerticalTemplate()?.ToString() ?? "",
                    juego = game.Config.Id,
                    foco_x = game.VConfig.FocusX,
                    foco_y = game.VConfig.FocusY,
                    recorte = game.VItem?.GetCrop() is { } cr ? new[] { cr.L, cr.T, cr.R, cr.B } : Array.Empty<int>(),
                    camara = cam?.Config.Id ?? "",
                    camara_zoom = cam?.VConfig?.Style?.Zoom ?? 1,
                    camara_foco = new[] { cam?.VConfig?.Style?.FocusX ?? 0.5, cam?.VConfig?.Style?.FocusY ?? 0.5 },
                };
                File.WriteAllText(Path.Combine(_o.OutDir, ReopenVerticalFile), JsonSerializer.Serialize(exp, new JsonSerializerOptions { WriteIndented = true }));
                r["reabrir_esperado"] = exp;
            }
            Shot("68-formato-ambos-final.png");
        }
        catch (Exception ex)
        {
            AppLog.Error("Autotest vertical", ex);
            _failures.Add("vertical: excepción: " + ex.Message);
        }
    }
}
