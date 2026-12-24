using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>Una copia del lienzo (lo que sale al aire) para medir píxeles exactos y guardar capturas de cerca.</summary>
public sealed class CanvasShot
{
    public int W { get; }
    public int H { get; }
    readonly byte[] _rgba;

    CanvasShot(int w, int h, byte[] rgba) { W = w; H = h; _rgba = rgba; }

    public static CanvasShot? Grab(ObsEngine engine) => engine.GrabCanvas() is { } g ? new CanvasShot(g.W, g.H, g.Rgba) : null;
    /// <summary>Lo mismo de otro lienzo (el vertical).</summary>
    public static CanvasShot? Grab(ObsCanvas canvas) => canvas.Grab() is { } g ? new CanvasShot(g.W, g.H, g.Rgba) : null;

    /// <summary>Brillo promedio (0..255) de un rectángulo, muestreado cada pocos píxeles.</summary>
    public double Luma(double x0, double y0, double w, double h)
    {
        double sum = 0; int n = 0;
        for (double y = y0; y < y0 + h; y += Math.Max(1, h / 24))
            for (double x = x0; x < x0 + w; x += Math.Max(1, w / 24)) { var (r, g, b) = At(x, y); sum += 0.2126 * r + 0.7152 * g + 0.0722 * b; n++; }
        return n == 0 ? 0 : sum / n;
    }

    public (int R, int G, int B) At(double x, double y)
    {
        int xi = Math.Clamp((int)Math.Floor(x), 0, W - 1), yi = Math.Clamp((int)Math.Floor(y), 0, H - 1);
        int i = (yi * W + xi) * 4;
        return (_rgba[i], _rgba[i + 1], _rgba[i + 2]);
    }

    BitmapSource Bitmap(int x0, int y0, int w, int h, int scale)
    {
        var px = new byte[w * scale * h * scale * 4];
        for (int y = 0; y < h * scale; y++)
            for (int x = 0; x < w * scale; x++)
            {
                var (r, g, b) = At(x0 + x / scale, y0 + y / scale);
                int i = (y * w * scale + x) * 4;
                px[i] = (byte)b; px[i + 1] = (byte)g; px[i + 2] = (byte)r; px[i + 3] = 255;
            }
        return BitmapSource.Create(w * scale, h * scale, 96, 96, PixelFormats.Bgra32, null, px, w * scale * 4);
    }

    public void Save(string path) => Screenshot.SavePng(Bitmap(0, 0, W, H, 1), path);

    /// <summary>Un pedazo cuadrado de <paramref name="size"/> píxeles alrededor de (cx, cy), ampliado sin suavizar (se ven los píxeles reales).</summary>
    public void SaveZoom(string path, double cx, double cy, int size, int scale)
    {
        int x0 = Math.Clamp((int)(cx - size / 2.0), 0, Math.Max(0, W - size));
        int y0 = Math.Clamp((int)(cy - size / 2.0), 0, Math.Max(0, H - size));
        Screenshot.SavePng(Bitmap(x0, y0, Math.Min(size, W), Math.Min(size, H), scale), path);
    }
}

public sealed partial class AutoTest
{
    /// <summary>Lo que debe encontrar --autotest-reopen.</summary>
    public const string ReopenFile = "reabrir-esperado.json";

    static string Rgb((int R, int G, int B) c) => $"{c.R},{c.G},{c.B}";
    static bool IsBlue((int R, int G, int B) c) => c.B - c.R > 120;
    static bool IsOrange((int R, int G, int B) c) => c.R > 200 && c.G is > 50 and < 140 && c.B < 90;
    static int Blueness((int R, int G, int B) c) => c.B - c.R;

    async Task<double> FrameMedianMs(int samples = 10)
    {
        var v = new List<double>();
        for (int i = 0; i < samples; i++) { v.Add(await Task.Run(_vm.Engine!.AverageFrameTimeMs)); await Task.Delay(400); }
        v.Sort();
        return Math.Round(v[v.Count / 2], 3);
    }

    SourceVM? Find(string id) => _vm.Sources.FirstOrDefault(s => s.Config.Id == id);

    /// <summary>
    /// La cámara, sin cámara: el runner no tiene webcam. 1) dshow_input carga, lista dispositivos y una fuente «Cámara» se
    /// crea con su estilo y se quita sin romper nada. 2) Un video hace de cámara por el mismo camino (plantillas, estilos,
    /// tiradores, el mismo filtro). 3) Con colores lisos se miden píxeles exactos: esquinas transparentes, borde del color,
    /// sombra que oscurece, bordes suavizados. 4) Cuánto cuesta el estilo (tiempo de cuadro) y que apagado no corre.
    /// Todo en vivo: al final se exige 0 cuadros perdidos en la transmisión.
    /// </summary>
    async Task CheckCamera()
    {
        var r = new Dictionary<string, object>();
        _result["camara"] = r;
        try
        {
            var eng = _vm.Engine!;
            var (cw, ch) = ObsEngine.Canvas;
            var render0 = await Task.Run(eng.GetRenderStats);

            // ---- 1. dshow_input de verdad
            bool mod = eng.LoadedModules.Any(m => m.Equals("win-dshow", StringComparison.OrdinalIgnoreCase));
            r["modulo_win_dshow"] = mod;
            r["filtro_estilo_registrado"] = ObsStyleFilter.IsRegistered;
            if (!mod) _failures.Add("cámara: no cargó win-dshow");
            if (!ObsStyleFilter.IsRegistered) _failures.Add("cámara: el filtro de estilo no se registró");
            var cams = await Task.Run(() => ObsCatalog.Cameras(eng));
            r["camaras_en_el_runner"] = cams.Count;
            AppLog.Info($"Autotest cámara: win-dshow {(mod ? "cargado" : "NO")}, {cams.Count} cámaras en el runner");
            var camCfg = new SourceConfig { Kind = SourceKind.Camera, Name = "Cámara (dshow)" };
            CameraDefaults.Apply(camCfg, cw, ch);
            if (cams.Count > 0) camCfg.Settings["video_device_id"] = cams[0].Value;
            _vm.AddSource(camCfg);
            await Task.Delay(1500);
            var dshow = Find(camCfg.Id);
            r["dshow_creada"] = dshow?.Obs != null;
            r["dshow_con_estilo"] = _vm.HasStyleFilter(camCfg.Id);
            if (dshow?.Item != null) { var b = dshow.Item.GetBox(); r["dshow_caja"] = $"{b.X:0},{b.Y:0} {b.W:0}x{b.H:0} tipo {b.BoundsType}"; }
            if (dshow?.Obs == null) _failures.Add("cámara: no se creó la fuente dshow_input");
            else if (!_vm.HasStyleFilter(camCfg.Id)) _failures.Add("cámara: la cámara nueva no trae el estilo de fábrica");
            if (dshow != null) _vm.RemoveSource(dshow);
            await Task.Delay(500);
            r["dshow_quitada"] = Find(camCfg.Id) == null && !_vm.HasStyleFilter(camCfg.Id);

            // ---- 2. Un video hace de cámara (mismo camino: fuente nueva de cámara, mismo filtro)
            string? camVideo = _o.CameraVideoPath ?? _o.VideoPath;
            if (string.IsNullOrEmpty(camVideo)) { _failures.Add("cámara: falta --camera-video para la cámara de prueba"); return; }
            var cfg = new SourceConfig
            {
                Kind = SourceKind.Media, Name = AutoTestNames.Camera, Muted = true,
                Settings = { ["local_file"] = Path.GetFullPath(camVideo), ["looping"] = "true" },
            };
            CameraDefaults.Apply(cfg, cw, ch);
            _vm.AddSource(cfg);
            var cam = Find(cfg.Id);
            for (int i = 0; i < 20 && (cam?.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(250);
            await Task.Delay(1600); // el reloj de 1 s la reacomoda con su tamaño real
            if (cam?.Item == null || cam.Obs == null) { _failures.Add("cámara: no se creó la cámara de prueba"); return; }
            var vis = _vm.VisibleRect(cam);
            var expectBr = LayoutMath.Template(LayoutTemplate.BottomRight, cw, ch, 16.0 / 9.0, false)!.Value;
            var box = cam.Item.GetBox();
            var expectBox = LayoutMath.BoundsFor(vis, LayoutMath.StylePadCanvas(cam.Config.Style!, vis, cam.Obs.BaseWidth, cam.Obs.BaseHeight));
            r["nueva_visible"] = $"{vis.X:0.0},{vis.Y:0.0} {vis.W:0.0}x{vis.H:0.0}";
            r["nueva_caja_obs"] = $"{box.X:0.0},{box.Y:0.0} {box.W:0.0}x{box.H:0.0}";
            r["nueva_plantilla"] = _vm.CurrentTemplate(cam)?.ToString() ?? "ninguna";
            if (Math.Abs(vis.Right - expectBr.Right) > 1.5 || Math.Abs(vis.Bottom - expectBr.Bottom) > 1.5 || Math.Abs(vis.W - expectBr.W) > 1.5)
                _failures.Add($"cámara: la nueva no quedó abajo a la derecha ({r["nueva_visible"]})");
            if (Math.Abs(box.X - expectBox.X) > 1 || Math.Abs(box.W - expectBox.W) > 1)
                _failures.Add($"cámara: la caja en libobs no es la esperada ({r["nueva_caja_obs"]})");
            Shot("30-camara-nueva.png");
            CanvasShot.Grab(eng)?.Save(Path.Combine(_o.OutDir, "30b-lienzo-camara-nueva.png"));

            // Plantillas de un clic
            var plantillas = new Dictionary<string, object>();
            r["plantillas"] = plantillas;
            foreach (var (t, file) in new[] { (LayoutTemplate.TopLeft, "31-plantilla-arriba-izq.png"), (LayoutTemplate.TopRight, "32-plantilla-arriba-der.png"),
                                             (LayoutTemplate.BottomLeft, "33-plantilla-abajo-izq.png"), (LayoutTemplate.Full, "34-plantilla-completa.png"),
                                             (LayoutTemplate.BottomRight, "") })
            {
                _vm.ApplyTemplate(cam, t);
                await Task.Delay(700);
                var now = _vm.CurrentTemplate(cam);
                var v = _vm.VisibleRect(cam);
                plantillas[t.ToString()] = $"{v.X:0},{v.Y:0} {v.W:0}x{v.H:0} → {now}";
                if (now != t) _failures.Add($"cámara: la plantilla {t} quedó como {now}");
                if (file != "") Shot(file);
            }

            // Estilos de un clic: captura de la ventana y de cerca (lienzo real, píxeles ampliados) de la esquina.
            var estilos = new Dictionary<string, object>();
            r["estilos"] = estilos;
            foreach (var id in new[] { SourceStyle.PresetClean, SourceStyle.PresetCircle, SourceStyle.PresetCorillo, SourceStyle.PresetRounded })
            {
                _vm.SetStyle(cam, SourceStyle.Preset(id));
                await Task.Delay(900);
                var v = _vm.VisibleRect(cam);
                bool filter = _vm.HasStyleFilter(cfg.Id);
                estilos[id] = new { filtro = filter, visible = $"{v.X:0},{v.Y:0} {v.W:0}x{v.H:0}" };
                if (filter != (id != SourceStyle.PresetClean)) _failures.Add($"cámara: estilo {id} con filtro={filter}");
                Shot($"35-estilo-{id}.png");
                var shot = CanvasShot.Grab(eng);
                if (shot != null)
                {
                    double k = id == SourceStyle.PresetCircle ? v.W * 0.146 : Math.Min(v.W, v.H) * 0.06; // en el arco
                    shot.SaveZoom(Path.Combine(_o.OutDir, $"40-cerca-{id}.png"), v.Right - k, v.Bottom - k, 72, 6);
                    shot.SaveZoom(Path.Combine(_o.OutDir, $"40b-cerca-sombra-{id}.png"), v.CenterX, v.Bottom, 96, 4);
                }
            }

            // Costo: con estilo (redondeada + sombra, lo de fábrica) contra «Limpia» (sin filtro), alternando tres veces
            // (el runner está ocupado con x264 y WARP: un solo par de medidas sale con mucho ruido). Y apagado no corre.
            var on = new List<double>(); var off = new List<double>(); var shape = new List<double>();
            int perSecOn = 0, perSecOff = 0;
            var shapeOnly = SourceStyle.Preset(SourceStyle.PresetRounded);
            shapeOnly.Shadow = false;
            for (int round = 0; round < 3; round++)
            {
                _vm.SetStyle(cam, SourceStyle.Preset(SourceStyle.PresetClean));
                await Task.Delay(700);
                int n0 = ObsStyleFilter.Renders;
                off.Add(await FrameMedianMs(6));
                if (round == 0) perSecOff = ObsStyleFilter.Renders - n0;
                _vm.SetStyle(cam, SourceStyle.Preset(SourceStyle.PresetRounded));
                await Task.Delay(700);
                n0 = ObsStyleFilter.Renders;
                var t0 = DateTime.Now;
                on.Add(await FrameMedianMs(6));
                if (round == 0) perSecOn = (int)((ObsStyleFilter.Renders - n0) / Math.Max(0.5, (DateTime.Now - t0).TotalSeconds));
                _vm.SetStyle(cam, shapeOnly);
                await Task.Delay(700);
                shape.Add(await FrameMedianMs(6));
            }
            _vm.SetStyle(cam, SourceStyle.Preset(SourceStyle.PresetRounded));
            static double Med(List<double> v) { var c = v.OrderBy(x => x).ToList(); return Math.Round(c[c.Count / 2], 3); }
            double msOn = Med(on), msOff = Med(off), msShape = Med(shape);
            var diffs = on.Zip(off, (a, b) => a - b).ToList();
            r["costo"] = new
            {
                cuadro_ms_con_estilo = msOn, cuadro_ms_solo_forma = msShape, cuadro_ms_sin_estilo = msOff,
                diferencia_ms = Med(diffs), rondas_con = on, rondas_sin = off, rondas_forma = shape,
                dibujos_por_segundo_con_estilo = perSecOn, dibujos_en_rondas_sin_estilo = perSecOff,
                nota = "runner sin tarjeta: libobs dibuja con WARP (el CPU hace de tarjeta) y el CPU está casi lleno con x264",
            };
            AppLog.Info($"Autotest cámara: tiempo de cuadro (mediana de 3 rondas) con estilo {msOn:0.000} ms, solo la forma {msShape:0.000} ms, sin estilo {msOff:0.000} ms, diferencia {Med(diffs):0.000} ms; el filtro se dibuja {perSecOn}/s con estilo y {perSecOff} veces sin él");
            if (perSecOn < 10) _failures.Add($"cámara: el filtro de estilo casi no se dibuja ({perSecOn}/s)");
            if (perSecOff != 0) _failures.Add($"cámara: sin estilo el filtro sigue corriendo ({perSecOff}/s)");

            // Tiradores: se ven, mover y cambiar el tamaño con el «ratón».
            await CheckHandles(cam, r);

            // El panel «Estilo»
            _vm.SelectedSource = cam;
            _window.RefreshSourceBar();
            _window.BotonEstilo.IsChecked = true;
            await Task.Delay(800);
            ShotPopup(_window.PanelEstilo.Child, "41-panel-estilo.png");
            _window.BotonEstilo.IsChecked = false;

            // ---- 3. Píxeles exactos con colores lisos
            await CheckStylePixels(r);

            // ---- 3b. Acercar y encuadrar dentro de la forma
            await CheckZoom(cam, r);

            // ---- 4. Lo que tiene que encontrar la app al volver a abrir (--autotest-reopen)
            _vm.ApplyTemplate(cam, LayoutTemplate.TopLeft);
            var final = SourceStyle.Preset(SourceStyle.PresetCorillo);
            final.Shape = StyleShapes.Circle;
            _vm.SetStyle(cam, final);
            // Acercada 1.6× con el foco en (0.5, 0.35): tiene que volver igual al reabrir.
            _vm.SetZoom(cam, CanvasKind.Horizontal, 1.6, 0.5, 0.35, final: true);
            await Task.Delay(1200);
            var fv = _vm.VisibleRect(cam);
            var fb = cam.Item.GetBox();
            var expect = new
            {
                id = cfg.Id,
                transform = cam.Config.Transform,
                style = cam.Config.Style,
                visible = new[] { fv.X, fv.Y, fv.W, fv.H },
                caja = new[] { fb.X, fb.Y, fb.W, fb.H },
            };
            File.WriteAllText(Path.Combine(_o.OutDir, ReopenFile), JsonSerializer.Serialize(expect, new JsonSerializerOptions { WriteIndented = true }));
            Shot("43-camara-final-circulo-borde.png");

            var render1 = await Task.Run(eng.GetRenderStats);
            r["cuadros_atrasados_durante"] = render1.LaggedFrames - render0.LaggedFrames;
            r["cuadros_saltados_durante"] = render1.SkippedFrames - render0.SkippedFrames;
            await CheckCameraSettingsSafety(r);
        }
        catch (Exception ex) { _failures.Add("cámara: " + ex.Message); AppLog.Error("Autotest cámara", ex); }
    }

    /// <summary>
    /// Ajustes de captura sin perder nada (revisión de Copilot, PR #3):
    /// - una lectura vieja de otro aparato no pisa la del aparato escogido (#2);
    /// - si el aparato no da su lista (desconectado), la resolución y los fps guardados se conservan (#3);
    /// - «Guardar» no se puede usar mientras se lee el aparato (#8); y «Agregar» espera al aparato escogido (#7).
    /// </summary>
    async Task CheckCameraSettingsSafety(Dictionary<string, object> r)
    {
        var eng = _vm.Engine!;
        var saved = new Dictionary<string, string>
        {
            [CameraKeys.Resolution] = "1920x1080", [CameraKeys.Fps] = "59.94", [CameraKeys.KeepActive] = "true", [CameraKeys.UseAudio] = "true",
            ["video_device_id"] = "sp4-prueba-desconectada:\\?\\nada", ["label"] = "Capturadora desconectada",
        };
        // #2: dos lecturas seguidas; la primera termina después y se descarta.
        var panel = new Controls.CameraSettingsPanel();
        var first = panel.LoadAsync(eng, "sp4-prueba-a", "A", null, 30);
        var second = panel.LoadAsync(eng, "sp4-prueba-b", "B", saved, 30);
        bool firstApplied = await first, secondApplied = await second;
        var got = panel.Collect();
        r["lectura_vieja"] = new { primera_aplicada = firstApplied, segunda_aplicada = secondApplied, listo_a = panel.IsLoadedFor("sp4-prueba-a"), listo_b = panel.IsLoadedFor("sp4-prueba-b") };
        if (firstApplied || !secondApplied || panel.IsLoadedFor("sp4-prueba-a") || !panel.IsLoadedFor("sp4-prueba-b"))
            _failures.Add("cámara: una lectura vieja de otro aparato no se descartó");
        // #3: el aparato no dio lista: lo guardado se conserva tal cual.
        r["guardado_sin_verificar"] = got;
        if (!got.TryGetValue(CameraKeys.Resolution, out var res) || res != "1920x1080" || !got.TryGetValue(CameraKeys.Fps, out var fps) || fps != "59.94"
            || !got.ContainsKey(CameraKeys.KeepActive) || !got.ContainsKey(CameraKeys.UseAudio) || !panel.KeepsUnverifiedSaved)
            _failures.Add($"cámara: sin lista del aparato se perdió lo guardado ({string.Join(", ", got.Select(kv => kv.Key + "=" + kv.Value))})");

        // #8: la ventana de una capturadora guardada: «Guardar» apagado hasta que termina de leer.
        var cfg = new SourceConfig { Kind = SourceKind.Camera, Name = "Capturadora desconectada", Settings = new(saved) };
        var w = new Windows.CameraSettingsWindow(_vm, new SourceVM(cfg, () => { }), loadDevice: true) { Owner = _window };
        bool before = w.CanSave;
        w.Show();
        for (int i = 0; i < 40 && !w.CanSave; i++) await Task.Delay(100);
        bool after = w.CanSave;
        var inWindow = w.SettingsPanel.Collect();
        Shot("44-camara-sin-lista-guardada.png");
        w.Close();
        r["guardar_mientras_lee"] = new { antes = before, despues = after, resolucion = inWindow.GetValueOrDefault(CameraKeys.Resolution), fps = inWindow.GetValueOrDefault(CameraKeys.Fps) };
        if (before) _failures.Add("cámara: «Guardar» se podía usar antes de leer el aparato");
        if (!after) _failures.Add("cámara: «Guardar» no se habilitó al terminar de leer");
        if (inWindow.GetValueOrDefault(CameraKeys.Resolution) != "1920x1080") _failures.Add("cámara: la ventana de ajustes perdió la resolución guardada");
        AppLog.Info($"Autotest ajustes de captura: lectura vieja descartada {!firstApplied}, guardado conservado {res}@{got.GetValueOrDefault(CameraKeys.Fps)}, Guardar antes/después {before}/{after}");
    }

    async Task CheckHandles(SourceVM cam, Dictionary<string, object> r)
    {
        var ed = _window.Editor;
        if (ed == null) { _failures.Add("tiradores: no hay editor de la vista previa"); return; }
        var h = new Dictionary<string, object>();
        r["tiradores"] = h;
        _vm.SelectedSource = cam;
        ed.ForceShow = true;
        ed.Refresh();
        await Task.Delay(700);
        h["dibujados"] = PreviewOverlay.State != null;
        if (PreviewOverlay.State == null) _failures.Add("tiradores: no se dibujan");
        Shot("39-tiradores.png");

        var (cw, ch) = ObsEngine.Canvas;
        // Mover: del centro de la cámara, 120 px de pantalla a la izquierda y 60 arriba (lejos de bordes y centro).
        var before = _vm.VisibleRect(cam);
        var (sx, sy) = ed.CanvasToScreen(before.CenterX, before.CenterY);
        var (ex, ey) = ed.CanvasToScreen(before.CenterX - 300, before.CenterY - 150);
        ed.SimulateDrag(sx, sy, ex, ey, shift: false);
        await Task.Delay(600);
        var moved = _vm.VisibleRect(cam);
        double dx = moved.X - before.X, dy = moved.Y - before.Y;
        h["mover"] = $"{dx:0.0},{dy:0.0} (esperado ≈ -300,-150)";
        if (Math.Abs(dx + 300) > 6 || Math.Abs(dy + 150) > 6 || Math.Abs(moved.W - before.W) > 0.5) _failures.Add($"tiradores: mover dio {h["mover"]}");

        // Esquina de abajo a la derecha: más grande sin deformar; la de arriba a la izquierda no se mueve.
        var (cx0, cy0) = ed.CanvasToScreen(moved.Right, moved.Bottom);
        var (cx1, cy1) = ed.CanvasToScreen(moved.Right + 160, moved.Bottom + 20);
        ed.SimulateDrag(cx0, cy0, cx1, cy1, shift: false);
        await Task.Delay(600);
        var grown = _vm.VisibleRect(cam);
        h["agrandar"] = $"{grown.X:0},{grown.Y:0} {grown.W:0}x{grown.H:0} proporción {grown.W / grown.H:0.000}";
        if (Math.Abs(grown.X - moved.X) > 2 || Math.Abs(grown.Y - moved.Y) > 2) _failures.Add($"tiradores: al agrandar se movió la esquina fija ({h["agrandar"]})");
        if (Math.Abs(grown.W / grown.H - 16.0 / 9.0) > 0.02) _failures.Add($"tiradores: al agrandar se deformó ({h["agrandar"]})");
        if (grown.W < moved.W + 100) _failures.Add($"tiradores: no se agrandó ({h["agrandar"]})");
        Shot("39b-tiradores-agrandada.png");

        // Con Shift: libre.
        var (fx0, fy0) = ed.CanvasToScreen(grown.Right, grown.Bottom);
        var (fx1, fy1) = ed.CanvasToScreen(grown.Right - 120, grown.Bottom + 90);
        ed.SimulateDrag(fx0, fy0, fx1, fy1, shift: true);
        await Task.Delay(600);
        var free = _vm.VisibleRect(cam);
        h["libre"] = $"{free.W:0}x{free.H:0} proporción {free.W / free.H:0.000}, estirada {cam.Config.Transform?.Stretch}";
        if (cam.Config.Transform?.Stretch != true || Math.Abs(free.W / free.H - 16.0 / 9.0) < 0.05) _failures.Add($"tiradores: con Shift no quedó libre ({h["libre"]})");

        // Pegar al centro.
        var c = _vm.VisibleRect(cam);
        var (mx0, my0) = ed.CanvasToScreen(c.CenterX, c.CenterY);
        var (mx1, my1) = ed.CanvasToScreen(cw / 2.0 + 3, ch / 2.0 - 2);
        ed.SimulateDrag(mx0, my0, mx1, my1, shift: false);
        await Task.Delay(500);
        var snapped = _vm.VisibleRect(cam);
        h["pegar_centro"] = $"{snapped.CenterX - cw / 2.0:0.0},{snapped.CenterY - ch / 2.0:0.0}";
        if (Math.Abs(snapped.CenterX - cw / 2.0) > 0.6 || Math.Abs(snapped.CenterY - ch / 2.0) > 0.6) _failures.Add($"tiradores: no se pegó al centro ({h["pegar_centro"]})");

        // Escoger con un clic en la vista previa: clic donde está la cámara la deja escogida.
        _vm.SelectedSource = _vm.Sources.FirstOrDefault(s => s != cam && !s.Config.IsAudioOnly);
        var (px, py) = ed.CanvasToScreen(snapped.CenterX, snapped.CenterY);
        ed.SimulateDrag(px, py, px, py, shift: false, steps: 1);
        h["clic_escoge"] = _vm.SelectedSource == cam;
        if (_vm.SelectedSource != cam) _failures.Add("tiradores: un clic en la cámara no la escogió");
        var after = _vm.VisibleRect(cam);
        if (Math.Abs(after.X - snapped.X) > 0.01) _failures.Add("tiradores: un clic sin arrastrar movió la fuente");

        // Windows le quita el ratón a mitad de arrastre (Alt+Tab, una ventana que sale): el arrastre termina donde se ve,
        // y pasar el ratón después ya no mueve la fuente (antes se quedaba pegada al ratón sin apretar nada).
        var (lx0, ly0) = ed.CanvasToScreen(after.CenterX, after.CenterY);
        var (lx1, ly1) = ed.CanvasToScreen(after.CenterX - 200, after.CenterY + 100);
        ed.SimulateDrag(lx0, ly0, lx1, ly1, shift: false, captureLost: true);
        await Task.Delay(300);
        var lost = _vm.VisibleRect(cam);
        var (hx, hy) = ed.CanvasToScreen(lost.CenterX + 150, lost.CenterY - 80);
        ed.SimulateHover(hx, hy);
        var hovered = _vm.VisibleRect(cam);
        bool stuck = Math.Abs(hovered.X - lost.X) > 0.01 || Math.Abs(hovered.Y - lost.Y) > 0.01;
        h["raton_perdido"] = $"{lost.X - after.X:0.0},{lost.Y - after.Y:0.0} (esperado ≈ -200,100), arrastrando después {ed.Dragging}, se pegó al ratón {stuck}";
        if (lost.X - after.X > -150 || lost.Y - after.Y < 50) _failures.Add($"tiradores: al perder el ratón no quedó donde se veía ({h["raton_perdido"]})");
        if (ed.Dragging || stuck) _failures.Add($"tiradores: al perder el ratón el arrastre siguió ({h["raton_perdido"]})");

        _vm.ApplyTemplate(cam, LayoutTemplate.BottomRight);
        ed.ForceShow = false;
        ed.Refresh();
        await Task.Delay(300);
        AppLog.Info($"Autotest tiradores: mover {h["mover"]}; agrandar {h["agrandar"]}; libre {h["libre"]}; centro {h["pegar_centro"]}; ratón perdido {h["raton_perdido"]}");
    }

    /// <summary>
    /// Fondo gris liso y una «cámara» azul lisa, el resto escondido: así cada píxel dice algo. Esquinas redondeadas y el
    /// círculo dejan ver el fondo; la sombra oscurece el gris debajo; el borde sale del color escogido; el filo tiene
    /// píxeles intermedios (suavizado), no escalones.
    /// </summary>
    async Task CheckStylePixels(Dictionary<string, object> r)
    {
        var eng = _vm.Engine!;
        var (cw, ch) = ObsEngine.Canvas;
        var px = new Dictionary<string, object>();
        r["pixeles"] = px;
        var hidden = _vm.Sources.Where(s => s.Visible && !s.Config.IsAudioOnly).ToList();
        foreach (var s in hidden) s.Visible = false;
        var bg = new SourceConfig { Kind = SourceKind.Color, Name = "Fondo gris de prueba", Settings = { ["color"] = "4291348680" } };   // #C8C8C8
        var blue = new SourceConfig { Kind = SourceKind.Color, Name = "Cámara azul de prueba", Settings = { ["color"] = "4294933306" } }; // #3A7BFF
        CameraDefaults.Apply(blue, cw, ch);
        try
        {
            _vm.AddSource(bg);
            _vm.AddSource(blue);
            await Task.Delay(1500);
            var cam = Find(blue.Id)!;

            async Task<(CanvasShot S, LayoutRect V)> Look(string id, Action<SourceStyle>? tweak = null)
            {
                var st = SourceStyle.Preset(id);
                tweak?.Invoke(st);
                _vm.SetStyle(cam, st);
                await Task.Delay(900);
                var v = _vm.VisibleRect(cam);
                var shot = CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
                shot.Save(Path.Combine(_o.OutDir, $"42-pixeles-{id}.png"));
                return (shot, v);
            }

            // Redondeada con sombra (lo de fábrica)
            {
                var (s, v) = await Look(SourceStyle.PresetRounded);
                double rad = SourceStyle.DefaultRadius * Math.Min(v.W, v.H);
                var corner = s.At(v.X + 1, v.Y + 1);
                var center = s.At(v.CenterX, v.CenterY);
                var edge = s.At(v.X + 3, v.CenterY);
                var under = s.At(v.CenterX, v.Bottom + 0.03 * Math.Min(v.W, v.H));
                var far = s.At(v.CenterX, Math.Max(2, v.Y - 0.45 * Math.Min(v.W, v.H)));
                // Suavizado: en el arco de la esquina hay píxeles entre el fondo y el azul.
                int partial = 0, total = 0;
                for (int y = (int)v.Y; y < v.Y + rad; y++)
                    for (int x = (int)v.X; x < v.X + rad; x++)
                    {
                        int b = Blueness(s.At(x, y));
                        total++;
                        if (b > 25 && b < Blueness(center) - 25) partial++;
                    }
                px["redondeada"] = new { esquina = Rgb(corner), centro = Rgb(center), filo = Rgb(edge), sombra_debajo = Rgb(under), fondo_lejos = Rgb(far), pixeles_suavizados_en_esquina = partial, radio_px = Math.Round(rad, 1) };
                AppLog.Info($"Autotest píxeles redondeada: esquina {Rgb(corner)}, centro {Rgb(center)}, filo {Rgb(edge)}, debajo {Rgb(under)}, lejos {Rgb(far)}, suavizados {partial}/{total}");
                if (IsBlue(corner)) _failures.Add($"estilo: la esquina redondeada no es transparente ({Rgb(corner)})");
                if (!IsBlue(center) || !IsBlue(edge)) _failures.Add("estilo: la cámara redondeada no se ve");
                if (under.R > far.R - 12) _failures.Add($"estilo: la sombra no oscurece debajo ({Rgb(under)} contra {Rgb(far)})");
                if (Math.Abs(far.R - 200) > 6) _failures.Add($"estilo: lejos de la cámara el fondo cambió ({Rgb(far)})");
                if (partial < 3) _failures.Add($"estilo: el filo de la esquina no está suavizado ({partial} píxeles intermedios)");
                s.SaveZoom(Path.Combine(_o.OutDir, "44-cerca-pixeles-redondeada.png"), v.X + rad * 0.3, v.Y + rad * 0.3, 48, 8);
            }

            // Círculo
            {
                var (s, v) = await Look(SourceStyle.PresetCircle);
                var corner = s.At(v.X + 2, v.Y + 2);
                var center = s.At(v.CenterX, v.CenterY);
                var top = s.At(v.CenterX, v.Y + 3);
                var diag = s.At(v.CenterX + v.W * 0.5 * 0.68, v.CenterY - v.H * 0.5 * 0.68); // dentro (0.68·√2 < 1)
                px["circulo"] = new { cuadrado = Math.Abs(v.W - v.H) < 0.5, esquina = Rgb(corner), centro = Rgb(center), arriba = Rgb(top), diagonal = Rgb(diag) };
                if (Math.Abs(v.W - v.H) > 0.5) _failures.Add($"estilo: el círculo no es redondo ({v.W:0.0}x{v.H:0.0})");
                if (IsBlue(corner)) _failures.Add($"estilo: la esquina del círculo no es transparente ({Rgb(corner)})");
                if (!IsBlue(center) || !IsBlue(top) || !IsBlue(diag)) _failures.Add("estilo: el círculo no está lleno");
                s.SaveZoom(Path.Combine(_o.OutDir, "44-cerca-pixeles-circulo.png"), v.CenterX + v.W * 0.3536, v.CenterY - v.H * 0.3536, 48, 8);
            }

            // Limpia: sin filtro, esquina en cuadro y sin sombra.
            {
                var (s, v) = await Look(SourceStyle.PresetClean);
                var corner = s.At(v.X + 1, v.Y + 1);
                var under = s.At(v.CenterX, v.Bottom + 3);
                px["limpia"] = new { esquina = Rgb(corner), debajo = Rgb(under), filtro = _vm.HasStyleFilter(blue.Id) };
                if (!IsBlue(corner)) _failures.Add($"estilo: «Limpia» no llega a la esquina ({Rgb(corner)})");
                if (Math.Abs(under.R - 200) > 4) _failures.Add($"estilo: «Limpia» deja sombra ({Rgb(under)})");
            }

            // Con borde Corillo
            {
                var (s, v) = await Look(SourceStyle.PresetCorillo);
                double bpx = SourceStyle.DefaultBorder * ch / 1080.0;
                var left = s.At(v.X + bpx / 2, v.CenterY);
                var bottom = s.At(v.CenterX, v.Bottom - bpx / 2);
                var inside = s.At(v.X + bpx + 3, v.CenterY);
                px["borde"] = new { grosor_px = Math.Round(bpx, 1), izquierda = Rgb(left), abajo = Rgb(bottom), adentro = Rgb(inside) };
                AppLog.Info($"Autotest píxeles borde: izquierda {Rgb(left)}, abajo {Rgb(bottom)}, adentro {Rgb(inside)}");
                if (!IsOrange(left) || !IsOrange(bottom)) _failures.Add($"estilo: el borde no es naranja Corillo ({Rgb(left)}, {Rgb(bottom)})");
                if (!IsBlue(inside)) _failures.Add($"estilo: el borde tapa la cámara ({Rgb(inside)})");
                s.SaveZoom(Path.Combine(_o.OutDir, "44-cerca-pixeles-borde.png"), v.X + 6, v.Y + 6, 48, 8);
            }
        }
        finally
        {
            foreach (var id in new[] { blue.Id, bg.Id })
                if (Find(id) is { } s) _vm.RemoveSource(s);
            foreach (var s in hidden) s.Visible = true;
            await Task.Delay(500);
        }
    }
}
