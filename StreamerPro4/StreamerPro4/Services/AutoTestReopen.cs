using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// --autotest-reopen: la app se abre otra vez con los datos que dejó --autotest (sin borrarlos ni transmitir) y revisa
/// que la cámara de prueba volvió en el mismo sitio, del mismo tamaño y con el mismo estilo (círculo con borde Corillo),
/// en escenas.json y en libobs, y que en el lienzo el borde sale naranja donde debe. Escribe autotest-reabrir.json.
/// </summary>
public sealed class AutoTestReopen
{
    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly AppOptions _o;
    readonly Dictionary<string, object> _result = new();
    readonly List<string> _failures = new();

    public AutoTestReopen(MainWindow window, StudioViewModel vm, AppOptions o) { _window = window; _vm = vm; _o = o; }

    /// <summary>La ventana abrió donde se cerró (ajustes.json → Window), ajustada a los monitores que hay.</summary>
    void CheckBounds()
    {
        var saved = _window.SavedBounds;
        var now = ScreenAreas.WindowRect(new System.Windows.Interop.WindowInteropHelper(_window).Handle);
        var (areas, primary) = ScreenAreas.WorkAreas();
        PixelRect? expected = saved == null ? null : WindowFit.Fit(saved, areas, primary);
        _result["ventana"] = new
        {
            guardada = saved?.Rect.ToString() ?? "nada",
            esperada = expected?.ToString() ?? "",
            abrio = now?.ToString() ?? "",
            monitores = areas.Select(a => a.ToString()).ToList(),
        };
        AppLog.Info($"Autotest (reabrir): ventana guardada {saved?.Rect.ToString() ?? "nada"}, esperada {expected}, abrió {now}");
        if (saved == null) _failures.Add("ventana: al cerrar no se guardó dónde estaba");
        else if (now != expected) _failures.Add($"ventana: abrió en {now}, se esperaba {expected}");
    }

    /// <summary>
    /// --autotest dejó la marca de una sesión «caída» (proceso que ya no existe): al abrir se tiene que notar, y la
    /// pregunta y la ventana del informe se ven bien (capturas). Nada se envía.
    /// </summary>
    async Task CheckCrashPrompt()
    {
        var u = ReportService.UncleanSession;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var windows = await Task.Run(() => ReportService.CrashInfo(u));
        _result["cierre_inesperado"] = new { detectado = u != null, version = u?.Version ?? "", windows = windows?["windows"], windows_error = (string?)windows?["windows_error"], windows_ms = watch.ElapsedMilliseconds };
        if (windows?["windows_error"] is { } bad) _failures.Add($"informe: no se pudo leer lo que Windows anotó ({bad})");
        AppLog.Info($"Autotest (reabrir): cierre inesperado detectado = {u != null} ({u?.Version})");
        if (u == null || u.Version != "4.0.0-prueba-cierre") { _failures.Add("no se notó el cierre inesperado de la vez anterior"); return; }
        var ask = new Windows.PromptWindow(L.F("s.informe.preguntar", u.Version, ReportService.When(u)), null,
            L.T("s.informe.preguntar.si"), L.T("s.informe.preguntar.no")) { Owner = _window };
        ask.Show();
        await Task.Delay(700);
        Save(ask, "99-cierre-pregunta.png");
        ask.Close();
        var rw = _window.OpenReport(Core.Diagnostics.ReportReasons.Crash, u, modal: false);
        await Task.Delay(700);
        Save(rw, "99b-cierre-informe.png");
        rw.Close();
    }

    void Save(System.Windows.Window w, string file)
    {
        bool ok = Screenshot.Save(w, Path.Combine(_o.OutDir, file));
        AppLog.Info($"Captura {file}: {(ok ? "ok" : "falló")}");
    }

    public async Task RunAsync()
    {
        int code = 1;
        _ = Task.Delay(TimeSpan.FromSeconds(200)).ContinueWith(_ => { AppLog.Error("Autotest (reabrir): se acabó el tiempo"); Environment.Exit(21); });
        try { code = await RunCore(); }
        catch (Exception ex) { AppLog.Error("Autotest (reabrir) falló", ex); _failures.Add("excepción: " + ex.Message); code = 1; }
        _result["ok"] = code == 0;
        _result["fallas"] = _failures;
        File.WriteAllText(Path.Combine(_o.OutDir, "autotest-reabrir.json"), JsonSerializer.Serialize(_result, new JsonSerializerOptions { WriteIndented = true }));
        AppLog.Info($"Autotest (reabrir) terminado: {(code == 0 ? "BIEN" : "FALLÓ: " + string.Join("; ", _failures))}");
        App.ExitCode = code;
        _window.Close();
        await Task.Delay(30000);
        Environment.Exit(code == 0 ? 22 : code);
    }

    async Task<int> RunCore()
    {
        CheckBounds();
        await CheckCrashPrompt();
        _window.Width = 1600; _window.Height = 900; _window.Left = 0; _window.Top = 0;
        for (int i = 0; i < 60 && _vm.EngineState == EngineState.Starting; i++) await Task.Delay(500);
        if (_vm.EngineState != EngineState.Ready) { _failures.Add("el motor no arrancó"); return 2; }
        string file = Path.Combine(_o.OutDir, AutoTest.ReopenFile);
        if (!File.Exists(file)) { _failures.Add("falta " + AutoTest.ReopenFile + " (¿corrió --autotest?)"); return 3; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var root = doc.RootElement;
        string id = root.GetProperty("id").GetString() ?? "";
        var t = root.GetProperty("transform").Deserialize<SourceTransform>()!;
        var st = root.GetProperty("style").Deserialize<SourceStyle>()!;
        double[] vis = root.GetProperty("visible").Deserialize<double[]>()!;
        double[] box = root.GetProperty("caja").Deserialize<double[]>()!;

        var cam = _vm.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Config.Id == id);
        if (cam == null) { _failures.Add("la cámara de prueba no volvió"); return 4; }
        _vm.SelectedScene = _vm.Scenes.First(s => s.Sources.Contains(cam));
        for (int i = 0; i < 20 && (cam.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(250);
        await Task.Delay(2000); // el reloj de 1 s la reacomoda con su tamaño real
        var ct = cam.Config.Transform;
        var cs = cam.Config.Style;
        _result["guardado"] = new { transform = ct, style = cs };
        bool sameT = ct != null && Math.Abs(ct.X - t.X) < 1e-9 && Math.Abs(ct.Y - t.Y) < 1e-9 && Math.Abs(ct.W - t.W) < 1e-9 && Math.Abs(ct.H - t.H) < 1e-9 && ct.Stretch == t.Stretch;
        bool sameS = cs != null && cs.Shape == st.Shape && cs.Shadow == st.Shadow && cs.Border == st.Border && cs.BorderColor == st.BorderColor
            && Math.Abs(cs.BorderWidth - st.BorderWidth) < 1e-9 && Math.Abs(cs.Radius - st.Radius) < 1e-9 && Math.Abs(cs.Softness - st.Softness) < 1e-9;
        // El acercamiento y el encuadre (1.6× con el foco en 0.5, 0.35) vuelven igual.
        bool sameZ = cs != null && Math.Abs(cs.Zoom - st.Zoom) < 1e-9 && Math.Abs(cs.FocusX - st.FocusX) < 1e-9 && Math.Abs(cs.FocusY - st.FocusY) < 1e-9;
        _result["zoom"] = new { guardado = cs == null ? "" : $"{cs.Zoom:0.000} @ {cs.FocusX:0.000},{cs.FocusY:0.000}", esperado = $"{st.Zoom:0.000} @ {st.FocusX:0.000},{st.FocusY:0.000}" };
        if (!sameZ) _failures.Add($"el zoom o el encuadre cambiaron al volver a abrir ({_result["zoom"]})");
        if (st.Zoom < 1.5) _failures.Add($"la prueba no dejó la cámara acercada (zoom esperado {st.Zoom})");
        if (!sameT) _failures.Add("la posición guardada cambió al volver a abrir");
        if (!sameS) _failures.Add("el estilo guardado cambió al volver a abrir");

        var v = _vm.VisibleRect(cam);
        var b = cam.Item?.GetBox() ?? default;
        _result["visible"] = $"{v.X:0.0},{v.Y:0.0} {v.W:0.0}x{v.H:0.0} (antes {vis[0]:0.0},{vis[1]:0.0} {vis[2]:0.0}x{vis[3]:0.0})";
        _result["caja_obs"] = $"{b.X:0.0},{b.Y:0.0} {b.W:0.0}x{b.H:0.0} (antes {box[0]:0.0},{box[1]:0.0} {box[2]:0.0}x{box[3]:0.0})";
        _result["filtro_estilo"] = _vm.HasStyleFilter(id);
        if (Math.Abs(v.X - vis[0]) > 0.5 || Math.Abs(v.Y - vis[1]) > 0.5 || Math.Abs(v.W - vis[2]) > 0.5 || Math.Abs(v.H - vis[3]) > 0.5)
            _failures.Add($"la cámara no quedó en el mismo sitio: {_result["visible"]}");
        if (Math.Abs(b.X - box[0]) > 0.5 || Math.Abs(b.Y - box[1]) > 0.5 || Math.Abs(b.W - box[2]) > 0.5 || Math.Abs(b.H - box[3]) > 0.5)
            _failures.Add($"la caja en libobs cambió: {_result["caja_obs"]}");
        if (!_vm.HasStyleFilter(id)) _failures.Add("no se volvió a poner el filtro de estilo");
        if (_vm.CurrentTemplate(cam) != LayoutTemplate.TopLeft) _failures.Add($"la plantilla ya no es arriba a la izquierda ({_vm.CurrentTemplate(cam)})");

        // El borde naranja del círculo en el lienzo (arriba, abajo, izquierda, derecha).
        var shot = CanvasShot.Grab(_vm.Engine!);
        if (shot == null) _failures.Add("no se pudo leer el lienzo");
        else
        {
            var (_, ch) = ObsEngine.Canvas;
            double half = st.BorderWidth * ch / 1080.0 / 2;
            var pts = new[] { (v.CenterX, v.Y + half), (v.CenterX, v.Bottom - half), (v.X + half, v.CenterY), (v.Right - half, v.CenterY) };
            var colors = pts.Select(p => shot.At(p.Item1, p.Item2)).ToList();
            _result["borde_rgb"] = colors.Select(c => $"{c.R},{c.G},{c.B}").ToList();
            if (!colors.All(c => c.R > 200 && c.G is > 50 and < 140 && c.B < 90)) _failures.Add("el borde del círculo no salió naranja al volver a abrir");
            shot.Save(Path.Combine(_o.OutDir, "50-reabierta-lienzo.png"));
            shot.SaveZoom(Path.Combine(_o.OutDir, "50b-reabierta-cerca.png"), v.CenterX + v.W * 0.3536, v.CenterY + v.H * 0.3536, 64, 6);
        }
        _vm.SelectedSource = cam;
        await Task.Delay(500);
        CheckVertical();
        CheckColor();
        CheckMonitor();
        CheckPlaylist();
        bool ok = Screenshot.Save(_window, Path.Combine(_o.OutDir, "50-reabierta.png"));
        await CheckGallery(cam);
        // Lo último: jugar y solo grabar sin internet (el CI bloquea la salida de red de la app con el firewall).
        await CheckOfflineRecording();
        AppLog.Info($"Autotest (reabrir): {_result["visible"]}; caja {_result["caja_obs"]}; filtro {_result["filtro_estilo"]}; captura {(ok ? "ok" : "falló")}");
        return _failures.Count == 0 ? 0 : 5;
    }

    /// <summary>La lista de videos vuelve con su carpeta, en pausa (sin leer nada) y en el mismo video.</summary>
    void CheckPlaylist()
    {
        string file = Path.Combine(_o.OutDir, AutoTest.ReopenPlaylistFile);
        if (!File.Exists(file)) { _failures.Add("falta " + AutoTest.ReopenPlaylistFile); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var e = doc.RootElement;
        string id = e.GetProperty("id").GetString() ?? "";
        int idx = e.GetProperty("indice").GetInt32();
        var s = _vm.VideoPlaylists.FirstOrDefault(x => x.Config.Id == id);
        var p = s?.Player;
        _result["lista_videos"] = new
        {
            volvio = p != null, videos = p?.Count, indice = p?.CurrentIndex, indice_esperado = idx, tocando = p?.IsPlaying,
            archivo_cargado = p?.CurrentFile, titulo = p?.Title, posicion = p?.PositionText,
        };
        if (p == null) { _failures.Add("lista de videos: no volvió al reabrir"); return; }
        if (p.Count != 3) _failures.Add($"lista de videos: al reabrir tiene {p.Count} videos");
        if (p.CurrentIndex != idx) _failures.Add($"lista de videos: al reabrir va por {p.CurrentIndex} (esperaba {idx})");
        if (p.IsPlaying || p.CurrentFile != null) _failures.Add("lista de videos: al reabrir empezó a tocar sola");
    }

    /// <summary>«Escuchar» que dejó --autotest: el video con 🎧 (y en libobs MONITOR_AND_OUTPUT), el juego sin él, y el aparato.</summary>
    void CheckMonitor()
    {
        string file = Path.Combine(_o.OutDir, AutoTest.ReopenMonitorFile);
        if (!File.Exists(file)) { _failures.Add("falta " + AutoTest.ReopenMonitorFile); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var e = doc.RootElement;
        string videoId = e.GetProperty("video").GetString() ?? "", gameId = e.GetProperty("juego").GetString() ?? "", dev = e.GetProperty("aparato").GetString() ?? "";
        var video = _vm.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Config.Id == videoId);
        var game = _vm.ChannelFor(gameId);
        var libobsDev = _vm.Engine!.GetMonitoringDevice();
        _result["escuchar"] = new
        {
            video_guardado = video?.Config.Monitor, video_tipo_libobs = video?.Obs?.MonitoringType,
            juego_guardado = game?.Config.Monitor, juego_tipo_libobs = game?.Obs?.MonitoringType,
            aparato = _vm.Settings.MonitorDeviceId, aparato_esperado = dev, aparato_libobs = libobsDev.Id,
        };
        if (video == null || !video.Config.Monitor || video.Obs?.MonitoringType != 2) _failures.Add("escuchar: al reabrir el video no volvió con 🎧 prendido");
        if (gameId.Length > 0 && (game == null || game.Config.Monitor || game.Obs?.MonitoringType != 0)) _failures.Add("escuchar: al reabrir el juego no quedó apagado");
        if (_vm.Settings.MonitorDeviceId != dev || libobsDev.Id != dev) _failures.Add($"escuchar: al reabrir «Escuchar por» es {_vm.Settings.MonitorDeviceId} / libobs {libobsDev.Id} (esperaba {dev})");
    }

    /// <summary>El LUT, su intensidad y los ajustes que dejó --autotest en la cámara de prueba vuelven, con sus filtros.</summary>
    void CheckColor()
    {
        string file = Path.Combine(_o.OutDir, AutoTest.ReopenColorFile);
        if (!File.Exists(file)) { _failures.Add("falta " + AutoTest.ReopenColorFile); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var e = doc.RootElement;
        string id = e.GetProperty("id").GetString() ?? "";
        string lut = e.GetProperty("lut").GetString() ?? "";
        double amount = e.GetProperty("amount").GetDouble(), exposure = e.GetProperty("exposure").GetDouble();
        var s = _vm.Scenes.SelectMany(x => x.Sources).FirstOrDefault(x => x.Config.Id == id);
        var c = s?.Config.Color;
        _result["color"] = new
        {
            lut = c?.Lut, intensidad = c?.Amount, exposicion = c?.Exposure, lut_esperado = lut, intensidad_esperada = amount,
            filtro_lut = _vm.HasLutFilter(id), filtro_ajustes = _vm.HasAdjustFilter(id),
        };
        if (c == null || c.Lut != lut || Math.Abs(c.Amount - amount) > 1e-9 || Math.Abs(c.Exposure - exposure) > 1e-9)
            _failures.Add($"color: al reabrir el LUT o la intensidad cambiaron ({c?.Lut} {c?.Amount} {c?.Exposure})");
        if (!_vm.HasLutFilter(id) || !_vm.HasAdjustFilter(id)) _failures.Add("color: al reabrir no se pusieron los filtros de color");
    }

    /// <summary>
    /// La galería al volver a abrir: la carpeta de LUTs, el favorito de la subcarpeta y el último LUT siguen en
    /// ajustes.json; la galería de la cámara (que tiene un LUT creativo de Rec.709) abre en «Para Rec.709», con la
    /// biblioteca completa y el LUT puesto marcado.
    /// </summary>
    async Task CheckGallery(SourceVM cam)
    {
        string file = Path.Combine(_o.OutDir, AutoTest.ReopenGalleryFile);
        if (!File.Exists(file)) { _failures.Add("falta " + AutoTest.ReopenGalleryFile); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var e = doc.RootElement;
        string folder = e.GetProperty("carpeta").GetString() ?? "", fav = e.GetProperty("favorito").GetString() ?? "", lut = e.GetProperty("lut").GetString() ?? "";
        int total = e.GetProperty("total").GetInt32();
        var st = _vm.Settings;
        bool folderOk = string.Equals(st.LutFolder, folder, StringComparison.OrdinalIgnoreCase);
        bool favOk = st.LutFavorites.Contains(fav);
        bool lastOk = string.Equals(st.LastLut, lut, StringComparison.OrdinalIgnoreCase);
        if (!folderOk) _failures.Add($"galería: al reabrir la carpeta es «{st.LutFolder}»");
        if (!favOk) _failures.Add("galería: al reabrir no está el favorito de la subcarpeta");
        if (!lastOk) _failures.Add($"galería: al reabrir el último LUT es «{st.LastLut}»");
        _window.ColorPanelControl.Show(_vm, cam);
        var gal = _window.ColorPanelControl.OpenGallery();
        if (gal == null) { _failures.Add("galería: no abrió al reabrir"); return; }
        try
        {
            gal.Left = 40; gal.Top = 40;
            await Task.WhenAny(gal.ScanTask, Task.Delay(30000));
            await gal.WaitVisibleThumbsAsync(15000);
            var cur = gal.Find(lut);
            var favTile = gal.Find(fav);
            _result["galeria"] = new
            {
                carpeta = folderOk, favorito = favOk, ultimo = lastOk, encontrados = gal.LastScan?.Entries.Count, esperados = total,
                filtro = gal.Chip.ToString(), lut_marcado = cur?.IsCurrent, favorito_marcado = favTile?.IsFavorite,
                miniaturas_visibles_ms = Math.Round(gal.VisibleThumbsMs ?? -1), del_disco = gal.ThumbsFromDisk,
            };
            if (gal.LastScan?.Entries.Count != total) _failures.Add($"galería: al reabrir encontró {gal.LastScan?.Entries.Count} (esperaba {total})");
            if (gal.Chip != LutChip.Rec709) _failures.Add($"galería: con un LUT creativo de Rec.709 abrió en {gal.Chip} (esperaba Rec709)");
            if (cur?.IsCurrent != true) _failures.Add("galería: al reabrir el LUT de la subcarpeta no salió marcado");
            if (favTile?.IsFavorite != true) _failures.Add("galería: al reabrir el favorito no salió marcado");
            await gal.ScrollToFolderAsync();
            await gal.WaitVisibleThumbsAsync(10000);
            await Screenshot.SaveSettledAsync(gal, Path.Combine(_o.OutDir, "51-reabierta-galeria.png"));
        }
        finally { gal.Close(); }
    }

    /// <summary>
    /// GRABAR sin clave y sin red: graba los dos lienzos ~15 s y guarda un clip vertical. Si el CI bloqueó la red,
    /// conectar a media.corillo.live tiene que fallar (se anota). Agrega los archivos a grabaciones.json para el ffprobe.
    /// </summary>
    async Task CheckOfflineRecording()
    {
        var s = _vm.Settings;
        bool net;
        try
        {
            using var tcp = new System.Net.Sockets.TcpClient();
            net = tcp.ConnectAsync("media.corillo.live", 1935).Wait(4000) && tcp.Connected;
        }
        catch { net = false; }
        s.ProtectedKeys = new();
        s.Channel = "";
        s.RecordFolder = Path.Combine(_o.OutDir, "grabaciones");
        s.RecordWhat = Recording.Both;
        s.ClipCanvas = Recording.Vertical;
        s.ClipSeconds = 15;
        _vm.RefreshTextsForTest();
        _vm.LastRecordedFiles.Clear();
        _vm.LastClipFiles.Clear();
        await _vm.ToggleRecordAsync();
        bool rec = _vm.RecordingOn, live = _vm.LiveState != LiveState.Idle;
        await Task.Delay(9000);
        if (_vm.ClipsOn) await _vm.SaveClipAsync();
        for (int i = 0; i < 20 && _vm.LastClipFiles.Count == 0; i++) await Task.Delay(500);
        await Task.Delay(6000);
        await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "94-grabando-sin-red.png"));
        if (_vm.RecordButtonOn) await _vm.ToggleRecordAsync();
        var files = _vm.LastRecordedFiles.ToList();
        _result["grabar_sin_red"] = new
        {
            red_disponible = net, grabando = rec, salio_en_vivo = live,
            archivos = files.Select(f => new { archivo = Path.GetFileName(f), bytes = File.Exists(f) ? new FileInfo(f).Length : 0 }).ToList(),
            clips = _vm.LastClipFiles.Select(Path.GetFileName).ToList(),
        };
        AppLog.Info($"Autotest (reabrir): grabar sin red → red {net}, archivos {files.Count}, clips {_vm.LastClipFiles.Count}");
        if (!rec) _failures.Add("grabar sin red: GRABAR no grabó: " + (_vm.Banner ?? "?"));
        if (live) _failures.Add("grabar sin red: GRABAR intentó salir en vivo");
        if (files.Count < 2) _failures.Add($"grabar sin red: esperaba 2 archivos (horizontal y vertical) y hay {files.Count}");
        if (_vm.LastClipFiles.Count == 0) _failures.Add("grabar sin red: el clip no se guardó");
        // Para el ffprobe del CI.
        string list = Path.Combine(_o.OutDir, AutoTest.RecordingsFile);
        var items = File.Exists(list) ? JsonSerializer.Deserialize<List<JsonElement>>(File.ReadAllText(list)) ?? new() : new();
        var all = items.Cast<object>().ToList();
        foreach (var f in files)
            all.Add(new { archivo = f, vertical = Path.GetFileName(f).StartsWith("Vertical"), minimo_s = 12, tipo = "sin_red", ancho = s.Width, alto = s.Height });
        foreach (var c in _vm.LastClipFiles)
            all.Add(new { archivo = c, vertical = true, minimo_s = 8, tipo = "clip_sin_red", ancho = s.Width, alto = s.Height });
        File.WriteAllText(list, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>El formato y el vertical que dejó --autotest (plantilla y punto de recorte del juego) vuelven igual.</summary>
    void CheckVertical()
    {
        string file = Path.Combine(_o.OutDir, AutoTest.ReopenVerticalFile);
        if (!File.Exists(file)) { _failures.Add("falta " + AutoTest.ReopenVerticalFile); return; }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var e = doc.RootElement;
        string formato = e.GetProperty("formato").GetString() ?? "";
        string plantilla = e.GetProperty("plantilla").GetString() ?? "";
        string juego = e.GetProperty("juego").GetString() ?? "";
        double fx = e.GetProperty("foco_x").GetDouble(), fy = e.GetProperty("foco_y").GetDouble();
        int[] crop = e.GetProperty("recorte").Deserialize<int[]>() ?? Array.Empty<int>();
        var g = _vm.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Config.Id == juego);
        var c = g?.VItem?.GetCrop();
        _result["vertical"] = new
        {
            formato = OutputFormats.ToId(_vm.Format), esperado = formato,
            lienzo = _vm.VerticalCanvasExists, vista_previa = _vm.VerticalPreviewCreated,
            plantilla = _vm.CurrentVerticalTemplate()?.ToString() ?? "", plantilla_esperada = plantilla,
            foco = g?.VConfig == null ? "" : $"{g.VConfig.FocusX:0.000},{g.VConfig.FocusY:0.000}", foco_esperado = $"{fx:0.000},{fy:0.000}",
            recorte = c is { } cc ? $"{cc.L},{cc.T},{cc.R},{cc.B}" : "", recorte_esperado = string.Join(",", crop),
        };
        if (OutputFormats.ToId(_vm.Format) != formato) _failures.Add($"vertical: el formato no volvió ({OutputFormats.ToId(_vm.Format)} y no {formato})");
        if (!_vm.VerticalCanvasExists) _failures.Add("vertical: al reabrir no se creó el lienzo vertical");
        if ((_vm.CurrentVerticalTemplate()?.ToString() ?? "") != plantilla) _failures.Add("vertical: la plantilla no volvió");
        if (g?.VConfig == null || Math.Abs(g.VConfig.FocusX - fx) > 1e-9 || Math.Abs(g.VConfig.FocusY - fy) > 1e-9) _failures.Add("vertical: el punto de recorte del juego no volvió");
        if (c is { } k && crop.Length == 4 && (Math.Abs(k.L - crop[0]) > 1 || Math.Abs(k.R - crop[2]) > 1 || Math.Abs(k.T - crop[1]) > 1 || Math.Abs(k.B - crop[3]) > 1))
            _failures.Add($"vertical: el recorte en libobs cambió ({_result["vertical"]})");
        // El zoom de la cámara en el vertical (aparte del horizontal) vuelve igual.
        if (e.TryGetProperty("camara_zoom", out var cz) && e.TryGetProperty("camara", out var cid))
        {
            var cam = _vm.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Config.Id == cid.GetString());
            double[] cf = e.GetProperty("camara_foco").Deserialize<double[]>() ?? new[] { 0.5, 0.5 };
            var vs = cam?.VConfig?.Style;
            _result["vertical_zoom"] = new { guardado = vs == null ? "" : $"{vs.Zoom:0.000} @ {vs.FocusX:0.000},{vs.FocusY:0.000}", esperado = $"{cz.GetDouble():0.000} @ {cf[0]:0.000},{cf[1]:0.000}" };
            if (vs == null || Math.Abs(vs.Zoom - cz.GetDouble()) > 1e-9 || Math.Abs(vs.FocusX - cf[0]) > 1e-9 || Math.Abs(vs.FocusY - cf[1]) > 1e-9)
                _failures.Add($"vertical: el zoom de la cámara no volvió ({_result["vertical_zoom"]})");
        }
        if (_vm.VerticalObsCanvas is { } vc) CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "51-reabierta-vertical.png"));
    }
}
