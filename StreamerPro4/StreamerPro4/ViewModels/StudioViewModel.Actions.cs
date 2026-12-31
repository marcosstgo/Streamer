using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Acciones para el Stream Deck y las teclas globales (docs/stream-deck.md, «Más acciones»): pausar la grabación,
/// prender/apagar los clips, mostrar/ocultar una fuente, captura del lienzo y LUT de una fuente. Cada una usa lo que ya
/// hace la app (el mismo plan de grabación, el ojo de la fuente, la galería de LUTs). Nada corre si no se pide: sin
/// temporizadores; las teclas solo existen si la persona las asigna en Ajustes (ninguna de fábrica).
/// </summary>
public partial class StudioViewModel
{
    readonly Dictionary<string, (GlobalHotkey Key, string Text)> _actionKeys = new();
    readonly HashSet<string> _actionKeysFailed = new();

    // ================================================================ pausar la grabación

    /// <summary>Alguna grabación de archivo está en pausa.</summary>
    public bool RecordingPaused => (_recH?.FilePath != null && _recH.Paused) || (_recV?.FilePath != null && _recV.Paused);

    /// <summary>Hay archivo grabándose y libobs deja pausarlo (codificador propio).</summary>
    public bool CanPauseRecording =>
        RecordingOn && new[] { _recH, _recV }.Where(r => r?.FilePath != null).All(r => r!.CanPause);

    /// <summary>
    /// Pausa o reanuda todas las grabaciones de archivo. null = salió; si no, el código de error y el motivo en español.
    /// Si alguna usa el codificador de la transmisión no se pausa ninguna (pausaría la transmisión: libobs pausa el
    /// codificador entero, como en OBS).
    /// </summary>
    public async Task<(string Error, string Message)?> SetRecordingPausedAsync(bool pause)
    {
        // La tecla y el Stream Deck pueden llegar casi juntos: entre los await de abajo otra llamada vería el estado a
        // medias (hallazgo de DeepSeek en #11). Una a la vez; la segunda dice «ocupado».
        if (_pauseBusy) return (ControlProtocol.Errors.Busy, L.T("s.ac.pausa.ocupado"));
        _pauseBusy = true;
        try { return await SetRecordingPausedCoreAsync(pause); }
        finally { _pauseBusy = false; }
    }

    bool _pauseBusy;

    async Task<(string Error, string Message)?> SetRecordingPausedCoreAsync(bool pause)
    {
        var recs = new[] { (_recH, false), (_recV, true) }.Where(x => x.Item1?.FilePath != null).Select(x => (R: x.Item1!, V: x.Item2)).ToList();
        if (recs.Count == 0) return (ControlProtocol.Errors.NotRecording, L.T("s.ac.pausa.nada"));
        if (recs.All(x => x.R.Paused == pause)) return null;
        if (pause && recs.Any(x => x.R.SharesEncoder))
            return (ControlProtocol.Errors.CannotPause, L.T("s.ac.pausa.stream"));
        if (pause && !await Task.Run(() => recs.All(x => x.R.CanPause)))
            return (ControlProtocol.Errors.CannotPause, L.T("s.ac.pausa.nopuede"));
        var done = new List<(ObsRecorder R, bool V)>();
        foreach (var x in recs)
        {
            if (x.R.Paused == pause) continue;
            if (await Task.Run(() => x.R.Pause(pause))) { done.Add(x); _markers.RecordingPaused(x.R.FilePath!, pause); continue; }
            // Que no quede uno en pausa y el otro no.
            foreach (var d in done) { await Task.Run(() => d.R.Pause(!pause)); _markers.RecordingPaused(d.R.FilePath!, !pause); }
            AppLog.Warn($"Grabación {(x.V ? "vertical" : "horizontal")}: libobs no pudo {(pause ? "pausar" : "reanudar")}");
            return (ControlProtocol.Errors.CannotPause, L.T("s.ac.pausa.nopuede"));
        }
        AddActivity(L.T(pause ? "s.ac.pausa.si" : "s.ac.pausa.no"), "info");
        AppLog.Info($"Grabación {(pause ? "en pausa" : "reanudada")} ({recs.Count} archivo{(recs.Count == 1 ? "" : "s")})");
        UpdateRecordText();
        RaiseRecording();
        return null;
    }

    // ================================================================ clips sí / no

    /// <summary>Los clips están prendidos en Ajustes (el búfer existe solo en vivo o grabando).</summary>
    public bool ClipsEnabled => Recording.NormalizeClipCanvas(Settings.ClipCanvas) != Recording.Off;

    /// <summary>
    /// Prende o apaga los clips: cambia «Clips con tecla» en Ajustes (y lo guarda) y pone el plan de grabación. Si ya se
    /// graba, el búfer se prende o apaga sobre el mismo codificador sin cortar el archivo. Al prender vuelve al lienzo
    /// que estaba escogido antes (o el horizontal; el vertical si el formato es solo vertical). false = no se pudo ahora
    /// (el plan de grabación se estaba poniendo): quien pidió lo dice («ocupado») en vez de darlo por hecho.
    /// </summary>
    public async Task<bool> SetClipsEnabledAsync(bool on)
    {
        if (ClipsEnabled == on) return true;
        // Si el plan de grabación se está poniendo ahora (otro toque, Ajustes), no cambiar el ajuste: quedaría sin aplicar.
        // Hallazgo de Codex en #14: antes se callaba y el Stream Deck lo daba por hecho.
        if (_applyingRecord)
        {
            AppLog.Info($"Clips {(on ? "prender" : "apagar")}: la grabación se estaba poniendo, no se cambió");
            return false;
        }
        string cur = Recording.NormalizeClipCanvas(Settings.ClipCanvas);
        if (on)
        {
            string want = Recording.NormalizeClipCanvas(Settings.LastClipCanvas);
            if (want == Recording.Off) want = Recording.Both; // lo que tenga el formato
            Settings.ClipCanvas = want; // si el formato no lo tiene, Recording.ClipsFrom usa el que haya
            _recFailed.RemoveWhere(f => f.Clips);
        }
        else
        {
            Settings.LastClipCanvas = cur;
            Settings.ClipCanvas = Recording.Off;
            _replayArmed = false;
        }
        SaveAppSettings();
        string from = Recording.ClipsFrom(Settings, Format);
        AddActivity(on ? L.F("s.ac.clips.si", from == Recording.Both ? L.T("s.replay.losdos") : CanvasName(from == Recording.Vertical)) : L.T("s.ac.clips.no"), "info");
        AppLog.Info($"Clips {(on ? "prendidos (" + from + ")" : "apagados")} desde la botonera o la tecla");
        await ApplyRecordPlanAsync();
        RaiseSettingsTexts();
        ExpireClipsOffNotice();
        return true;
    }

    // ================================================================ fuentes

    IEnumerable<(string Scene, bool IsProgram, SourceVM Item, string Id, string Name)> AllSources() =>
        Scenes.SelectMany(sc => sc.Sources.Select(s => (sc.Name, sc.IsProgram || sc == SelectedScene, s, s.Config.Id, s.Config.Name)));

    /// <summary>La fuente de un comando: en la escena pedida o, si no, primero en la que sale.</summary>
    public SourceVM? FindSourceFor(string source, string? scene) => ControlProtocol.FindSource(AllSources(), source, scene);

    /// <summary>Lista para el Stream Deck: cada fuente de cada escena con su ojo y su LUT.</summary>
    public List<ControlSource> ControlSources() =>
        Scenes.SelectMany(sc => sc.Sources.Select(s => new ControlSource(s.Config.Id, s.Config.Name, sc.Name, s.Visible, IsVisual(s.Config), s.Config.Color?.Lut))).ToList();

    /// <summary>Muestra u oculta (lo mismo que el ojo de la lista de fuentes).</summary>
    public void SetSourceVisible(SourceVM s, bool visible)
    {
        if (s.Visible == visible) return;
        s.Visible = visible;
        AppLog.Info($"Fuente «{s.Config.Name}»: {(visible ? "visible" : "oculta")} desde la botonera");
    }

    // ================================================================ LUT

    /// <summary>Los LUT que se pueden escoger desde la botonera: los incluidos y los favoritos de la galería que existen.</summary>
    public List<ControlLut> ControlLuts()
    {
        // El estado se arma cada 0.4 s con un cliente conectado: la lista (que mira el disco) solo se rehace si cambian
        // los favoritos o el idioma.
        string key = L.Language + "|" + string.Join("|", Settings.LutFavorites);
        if (_lutsCache != null && _lutsKey == key) return _lutsCache;
        _lutsKey = key;
        return _lutsCache = BuildControlLuts();
    }

    List<ControlLut>? _lutsCache;
    string? _lutsKey;

    List<ControlLut> BuildControlLuts()
    {
        bool en = L.Language == "en";
        var list = BuiltInLuts.All.Select(b => new ControlLut(b.Id, en ? b.NameEn : b.Name)).ToList();
        foreach (var f in Settings.LutFavorites)
            if (!BuiltInLuts.IsBuiltIn(f) && BuiltInLuts.IsLutFile(f) && list.All(l => l.Id != f) && File.Exists(f))
                list.Add(new ControlLut(f, BuiltInLuts.DisplayName(f)));
        return list;
    }

    /// <summary>Pone el LUT (o lo quita con ""), por la misma galería: ApplyLut / RemoveLut.</summary>
    public void SetSourceLut(SourceVM s, string lutId)
    {
        if (lutId.Length == 0) { RemoveLut(s); AppLog.Info($"Color de «{s.Config.Name}»: LUT quitado desde la botonera"); return; }
        if (s.Config.Color?.Lut == lutId) return;
        ApplyLut(s, lutId);
    }

    /// <summary>Esa fuente puede llevar LUT (tiene imagen).</summary>
    public static bool CanHaveLut(SourceVM s) => IsVisual(s.Config);

    // ================================================================ captura del lienzo

    /// <summary>
    /// Foto del lienzo de programa en PNG, en la carpeta de grabaciones: el horizontal y el vertical si existe
    /// («Captura horizontal 2026-12-20 21-30-05.png»). Copia un cuadro (detiene el hilo de gráficos un momento) y
    /// comprime fuera del hilo de la interfaz.
    /// </summary>
    public async Task<List<(string Canvas, string File, int W, int H, long Ms)>> SaveScreenshotsAsync()
    {
        var done = new List<(string, string, int, int, long)>();
        if (Engine == null) return done;
        string folder = RecordFolderPath;
        var now = DateTime.Now;
        var targets = new List<(bool Vertical, Func<(int W, int H, byte[] Rgba)?> Grab)>();
        if (Format.HasHorizontal()) targets.Add((false, Engine.GrabCanvas));
        if (_vCanvas is { } vc) targets.Add((true, vc.Grab));
        foreach (var (vertical, grab) in targets)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var frame = await Task.Run(grab);
                if (frame is not { } f) { AppLog.Warn($"Captura {(vertical ? "vertical" : "horizontal")}: no hay cuadro"); continue; }
                string file = Recording.UniquePath(folder, $"Captura {(vertical ? "vertical" : "horizontal")} {now:yyyy-MM-dd HH-mm-ss}.png", File.Exists);
                bool ok = await Task.Run(() => SavePng(f.W, f.H, f.Rgba, file));
                sw.Stop();
                if (!ok) continue;
                done.Add((vertical ? "vertical" : "horizontal", file, f.W, f.H, sw.ElapsedMilliseconds));
                AppLog.Info($"Captura {(vertical ? "vertical" : "horizontal")}: {f.W}x{f.H} en {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception ex) { AppLog.Error("captura del lienzo", ex); }
        }
        if (done.Count > 0) AddActivity(L.F("s.ac.captura", string.Join(", ", done.Select(d => Path.GetFileName(d.Item2)))), "ok");
        else AddActivity(L.T("s.ac.captura.no"), "warn");
        return done;
    }

    static bool SavePng(int w, int h, byte[] rgba, string file)
    {
        var bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4) { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = 255; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        bmp.Freeze();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
        return true;
    }

    // ================================================================ teclas globales de las acciones

    /// <summary>Registra (o suelta) las teclas que la persona asignó en Ajustes. Ninguna de fábrica.</summary>
    void UpdateActionKeys()
    {
        if (!OperatingSystem.IsWindows() || EngineState != EngineState.Ready) return;
        foreach (var a in Hotkeys.Actions.All)
        {
            string want = Settings.ActionHotkeys.TryGetValue(a, out var t) ? t : "";
            if (_actionKeys.TryGetValue(a, out var cur) && cur.Text != want)
            {
                cur.Key.Dispose();
                _actionKeys.Remove(a);
                _actionKeysFailed.Remove(a);
                AppLog.Info($"Tecla de «{a}» {cur.Text} soltada");
            }
            if (want.Length == 0 || _actionKeys.ContainsKey(a) || _actionKeysFailed.Contains(a) || !Hotkeys.TryParse(want, out var combo)) continue;
            var key = GlobalHotkey.Register(combo.Modifiers, combo.Vk, () => _ = RunActionKeyAsync(a), "sp4-tecla-" + a);
            if (key == null)
            {
                _actionKeysFailed.Add(a);
                AddActivity(L.F("s.ac.error.tecla", want), "warn");
                continue;
            }
            _actionKeys[a] = (key, want);
            AppLog.Info($"Tecla de «{a}» {want} registrada");
        }
    }

    /// <summary>Lo que hace cada tecla (lo mismo que el botón del Stream Deck).</summary>
    public async Task RunActionKeyAsync(string action)
    {
        try
        {
            switch (action)
            {
                case Hotkeys.Actions.Pause:
                    if (await SetRecordingPausedAsync(!RecordingPaused) is { } err) AddActivity(err.Message, "warn");
                    break;
                case Hotkeys.Actions.Clips:
                    if (!await SetClipsEnabledAsync(!ClipsEnabled)) AddActivity(L.T("s.ac.clips.ocupado"), "warn");
                    break;
                case Hotkeys.Actions.Mic:
                    var mic = Mixer.FirstOrDefault(c => c.IsMic);
                    if (mic == null) AddActivity(L.T("s.sd.mic.nohay"), "warn");
                    else { mic.Muted = !mic.Muted; AddActivity(L.T(mic.Muted ? "s.ac.mic.si" : "s.ac.mic.no"), "info"); }
                    break;
                case Hotkeys.Actions.Screenshot:
                    await SaveScreenshotsAsync();
                    break;
                case Hotkeys.Actions.Ad:
                    if (ToggleAd() is { } why) AddActivity(why, "warn");
                    break;
            }
        }
        catch (Exception ex) { AppLog.Error($"tecla de «{action}»", ex); }
    }

    void ApplyActionKeySettings()
    {
        _actionKeysFailed.Clear();
        UpdateActionKeys();
    }

    void DisposeActionKeys()
    {
        foreach (var (k, _) in _actionKeys.Values) k.Dispose();
        _actionKeys.Clear();
    }
}
