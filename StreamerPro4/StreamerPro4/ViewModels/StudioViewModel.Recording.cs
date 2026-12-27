using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// «Grabar en esta PC» y los clips. El botón GRABAR graba sin transmitir (sin clave ni internet); también se puede
/// grabar al salir en vivo, y el vertical con destino «No transmitir (solo grabar)» se graba mientras el horizontal sale.
/// Un ObsRecorder por lienzo: reusa el codificador de la transmisión de ese lienzo si ya sale; si no, uno propio a
/// calidad constante (para editar). Sin grabar ni clips no existe nada de esto (costo cero). Si algo falla aquí, la
/// transmisión sigue.
/// </summary>
public partial class StudioViewModel
{
    ObsRecorder? _recH, _recV;
    bool _recordButton;
    /// <summary>REPLAY prendido con el botón: el búfer existe aunque no se transmita ni se grabe. No se guarda al cerrar.</summary>
    bool _replayArmed;
    bool _applyingRecord;
    DateTime? _recSince;
    GlobalHotkey? _clipKey;
    string? _clipKeyText;
    bool _clipKeyFailed;
    /// <summary>
    /// Lo que falló en esta sesión, por lienzo y por salida (archivo o clips): no se reintenta solo (se dice una vez), y
    /// que se caigan los clips no para la grabación del archivo ni al revés.
    /// </summary>
    readonly HashSet<(bool Vertical, bool Clips)> _recFailed = new();

    static string MyVideos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } v
        ? v : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");

    public string RecordFolderPath => Recording.Folder(Settings, MyVideos);

    /// <summary>Se está grabando algún archivo (no cuenta el búfer de clips solo).</summary>
    public bool RecordingOn => _recH?.FilePath != null || _recV?.FilePath != null;
    /// <summary>GRABAR está prendido (grabación sin depender de la transmisión).</summary>
    public bool RecordButtonOn => _recordButton;
    public bool ClipsOn => _recH?.ClipsOn == true || _recV?.ClipsOn == true;
    /// <summary>La tecla de clips que está puesta ahora; null si ninguna.</summary>
    public string? ClipKeyActive => _clipKeyText;
    string ClipLength => Recording.LengthText(Settings.ClipSeconds);
    public string ReplayButtonText => L.T("s.replay.boton");
    public string ReplayButtonTip => ClipsOn ? L.F("s.replay.apagar", ClipLength) : L.F("s.replay.tip", ClipLength, Settings.ClipHotkey);
    public string RecordButtonText => _recordButton ? L.T("s.rec.parar") : L.T("s.rec.boton");

    string _recordText = "";
    /// <summary>«REC 00:01:23 · 245 MB» o «Clips listos · últimos 30 s».</summary>
    public string RecordText { get => _recordText; private set => Set(ref _recordText, value); }
    public bool RecordStatusVisible => RecordingOn || ClipsOn;
    public string ClipButtonTip => L.F("s.rec.clip.tip", ClipLength, Settings.ClipHotkey);
    /// <summary>En vivo (o conectando) o grabando un archivo: el búfer de clips solo existe entonces.</summary>
    bool ClipsActive => LiveState is LiveState.Connecting or LiveState.Live or LiveState.Reconnecting || RecordingOn;
    /// <summary>«Guardar clip» se ve con el búfer prendido, o en vivo/grabando con los clips apagados (avisa y ofrece prenderlos).</summary>
    public bool ClipButtonVisible => Recording.ShowClipButton(ClipsEnabled, ClipsOn, ClipsActive);

    /// <summary>Archivos de la última sesión de grabación (autotest).</summary>
    public List<string> LastRecordedFiles { get; } = new();
    public List<string> LastClipFiles { get; } = new();
    /// <summary>Para el autotest: qué codificador usa cada grabación («obs_x264 propio» / «… del stream»).</summary>
    public string RecordEncoderInfo(bool vertical) => (vertical ? _recV : _recH) is { } r ? $"{r.EncoderId} {(r.SharesEncoder ? "del stream" : "propio")}" : "";

    void RaiseRecording()
    {
        Raise(nameof(RecordingOn)); Raise(nameof(RecordButtonOn)); Raise(nameof(ClipsOn)); Raise(nameof(RecordButtonText));
        Raise(nameof(RecordStatusVisible)); Raise(nameof(CanEditVideo)); Raise(nameof(VerticalStatusText)); Raise(nameof(ClipButtonTip));
        Raise(nameof(ClipButtonVisible)); Raise(nameof(ReplayButtonText)); Raise(nameof(ReplayButtonTip));
        Raise(nameof(StatusText));
    }

    static string CanvasName(bool vertical) => vertical ? L.T("s.rec.lienzo.v") : L.T("s.rec.lienzo.h");

    // ================================================================ GRABAR

    public async Task ToggleRecordAsync()
    {
        if (Engine == null || EngineState != EngineState.Ready || _applyingRecord) return;
        if (_recordButton) { _recordButton = false; await ApplyRecordPlanAsync(); RaiseRecording(); return; }
        if (Recording.MissingCanvas(Settings, Format) is { } missing)
        {
            Banner = missing == Recording.Vertical ? L.T("s.rec.falta.vertical") : L.T("s.rec.falta.horizontal");
            AddActivity(Banner, "warn");
            return;
        }
        _recordButton = true;
        _recFailed.Clear();
        await ApplyRecordPlanAsync();
        if (!RecordingOn && !ClipsOn) _recordButton = false;
        RaiseRecording();
    }

    /// <summary>
    /// REPLAY: prende el búfer de los últimos segundos sin transmitir ni grabar, o lo apaga. Es lo mismo que los clips
    /// (<see cref="ClipsEnabled"/>): apagado aquí, tampoco hay clips en el próximo directo.
    /// </summary>
    public async Task ToggleReplayAsync()
    {
        if (Engine == null || EngineState != EngineState.Ready || _applyingRecord) return;
        if (ClipsOn) { await SetClipsEnabledAsync(false); return; }
        if (Recording.MissingClipCanvas(Settings, Format) is { } missing)
        {
            Banner = missing == Recording.Vertical ? L.T("s.rec.falta.vertical") : L.T("s.rec.falta.horizontal");
            AddActivity(Banner, "warn");
            return;
        }
        _replayArmed = true;
        if (!ClipsEnabled) await SetClipsEnabledAsync(true);
        else { _recFailed.RemoveWhere(f => f.Clips); await ApplyRecordPlanAsync(); }
        AppLog.Info($"REPLAY {(ClipsOn ? "prendido" : "no arrancó")} ({Settings.ClipCanvas}, {Settings.ClipSeconds} s)");
    }

    /// <summary>
    /// Pone la grabación como dice el plan (formato, en vivo o no, GRABAR, ajustes). Lo que ya está como debe se deja
    /// quieto (la grabación no se corta al salir en vivo ni al terminar si GRABAR sigue prendido).
    /// </summary>
    public async Task ApplyRecordPlanAsync()
    {
        if (Engine == null || _applyingRecord) return;
        _applyingRecord = true;
        try
        {
            bool live = LiveState is LiveState.Connecting or LiveState.Live or LiveState.Reconnecting;
            if (!live && !_recordButton && !_replayArmed) _recFailed.Clear();
            var plan = Recording.Plan(Settings, Format, live, _recordButton, _replayArmed);
            if (_recFailed.Contains((false, false))) plan = plan with { RecordHorizontal = false };
            if (_recFailed.Contains((true, false))) plan = plan with { RecordVertical = false };
            if (_recFailed.Contains((false, true))) plan = plan with { ClipsHorizontal = false };
            if (_recFailed.Contains((true, true))) plan = plan with { ClipsVertical = false };
            if (plan.NeedsVertical && _vCanvas == null && Format.HasVertical()) ApplyFormat();
            if (plan.NeedsVertical && _vCanvas == null) plan = plan with { RecordVertical = false, ClipsVertical = false };

            bool needCheck = (plan.NeedsHorizontal && !Matches(_recH, plan.RecordHorizontal, plan.ClipsHorizontal))
                          || (plan.NeedsVertical && !Matches(_recV, plan.RecordVertical, plan.ClipsVertical));
            string folder = RecordFolderPath;
            if (needCheck && CheckFolder(folder) is { } problem)
            {
                Banner = problem;
                AddActivity(problem, "error");
                AppLog.Warn($"Grabación: la carpeta no sirve ({problem})");
                plan = plan with
                {
                    RecordHorizontal = plan.RecordHorizontal && _recH?.FilePath != null,
                    RecordVertical = plan.RecordVertical && _recV?.FilePath != null,
                    ClipsHorizontal = plan.ClipsHorizontal && _recH?.ClipsOn == true,
                    ClipsVertical = plan.ClipsVertical && _recV?.ClipsOn == true,
                };
            }
            bool wasRecording = RecordingOn;
            _recH = await SetRecorderAsync(_recH, false, plan.RecordHorizontal, plan.ClipsHorizontal, folder, live);
            _recV = await SetRecorderAsync(_recV, true, plan.RecordVertical, plan.ClipsVertical, folder, live);
            if (!ClipsOn) _replayArmed = false; // no arrancó, se cayó o se apagó
            // El reloj de REC es el del archivo: con REPLAY prendido desde antes no cuenta ese rato.
            if (RecordingOn && !wasRecording) _recSince = DateTime.Now;
            if (!RecordingOn) _recSince = null;
            UpdateClipKey();
            UpdateMarkerKey();
            UpdateRecordText();
        }
        catch (Exception ex) { AppLog.Error("grabación", ex); }
        finally
        {
            _applyingRecord = false;
            RaiseRecording();
        }
    }

    static bool Matches(ObsRecorder? r, bool rec, bool clips) =>
        r == null ? !rec && !clips : (rec || clips) && (r.FilePath != null) == rec && r.ClipsOn == clips;

    /// <summary>
    /// Clips solos (sin archivo que cortar) con el codificador que no toca: al salir en vivo pasan al de la transmisión
    /// (no se codifica dos veces) y al terminar, a uno propio. El búfer empieza de nuevo.
    /// </summary>
    bool WrongEncoder(ObsRecorder? r, bool vertical) =>
        r is { FilePath: null, ClipsOn: true } && r.SharesEncoder != (StreamFor(vertical) != null);

    /// <summary>La transmisión de ese lienzo, si sale ahora (para reusar su codificador).</summary>
    ObsStream? StreamFor(bool vertical)
    {
        if (LiveState is LiveState.Idle or LiveState.Stopping) return null;
        if (!vertical) return Format.HasHorizontal() ? _stream : null;
        if (Format == OutputFormat.Vertical) return _stream;
        return VerticalState is VerticalLiveState.Connecting or VerticalLiveState.Live or VerticalLiveState.Reconnecting ? _vStream : null;
    }

    async Task<ObsRecorder?> SetRecorderAsync(ObsRecorder? cur, bool vertical, bool rec, bool clips, string folder, bool live)
    {
        if (Matches(cur, rec, clips) && !WrongEncoder(cur, vertical)) return cur;
        // PARAR GRABACIÓN con los clips prendidos: se cierra el archivo y el búfer sigue sin perder lo guardado.
        if (cur is { FilePath: not null, ClipsOn: true, Paused: false } && !rec && clips && cur.SharesEncoder == (StreamFor(vertical) != null))
        {
            await FinishRecorderAsync(cur, vertical, keepClips: true);
            return cur;
        }
        // Solo cambian los clips (botón «Clips» o tecla) y el archivo sigue: se prenden o apagan sobre el mismo
        // codificador, sin cortar la grabación.
        if (cur?.FilePath != null && rec && cur.ClipsOn != clips)
        {
            if (!clips)
            {
                await Task.Run(cur.DropClips);
                AppLog.Info($"Clips {(vertical ? "vertical" : "horizontal")}: apagados (la grabación sigue)");
                return cur;
            }
            var creq = MakeRecordRequest(vertical, null, true, folder);
            if (await Task.Run(() => cur.StartClips(creq)))
            {
                AddActivity(L.F("s.rec.clips.listos", CanvasName(vertical), Settings.ClipHotkey, ClipLength), "info");
                AppLog.Info($"Clips {(vertical ? "vertical" : "horizontal")}: prendidos sobre la grabación que corre");
            }
            else
            {
                _recFailed.Add((vertical, true));
                AddActivity(L.F("s.rec.error.clips", CanvasName(vertical), cur.LastError ?? "?"), "warn");
            }
            return cur;
        }
        // GRABAR con REPLAY prendido: el archivo se abre sobre el mismo codificador y el búfer no se vacía.
        if (cur is { FilePath: null, ClipsOn: true } && rec && clips && !WrongEncoder(cur, vertical))
        {
            var freq = MakeRecordRequest(vertical, Recording.UniquePath(folder, Recording.FileName(vertical, DateTime.Now), File.Exists), true, folder);
            if (await Task.Run(() => cur.StartRecording(freq))) { NoteRecordingStarted(cur, vertical); return cur; }
            AppLog.Warn($"Grabación {(vertical ? "vertical" : "horizontal")}: sobre el búfer no arrancó ({cur.LastError}); se rehace");
        }
        if (cur != null) await FinishRecorderAsync(cur, vertical);
        if (!rec && !clips) return null;

        string? file = rec ? Recording.UniquePath(folder, Recording.FileName(vertical, DateTime.Now), File.Exists) : null;
        var req = MakeRecordRequest(vertical, file, clips, folder);
        var r = new ObsRecorder(Engine!);
        bool ok = await Task.Run(() => r.Start(req));
        if (!ok || (rec && r.FilePath == null))
        {
            string msg = L.F("s.rec.error.noarranco", CanvasName(vertical), r.LastError ?? "?") + (live ? " " + L.T("s.rec.sigue") : "");
            AppLog.Error($"Grabación {(vertical ? "vertical" : "horizontal")}: no arrancó ({r.LastError})");
            ReportService.Session.RecordingFailed();
            AddActivity(msg, "error");
            Banner = msg;
            if (!ok) { _recFailed.Add((vertical, false)); _recFailed.Add((vertical, true)); r.Dispose(); return null; }
            if (rec && r.FilePath == null) _recFailed.Add((vertical, false));
        }
        if (ok && r.FellBack) NotifyFallback(L.F("s.cod.salida.grabar", CanvasName(vertical)), r.RequestedEncoderId, r.FallbackReason);
        if (r.FilePath != null) NoteRecordingStarted(r, vertical);
        if (clips && !r.ClipsOn)
        {
            _recFailed.Add((vertical, true));
            AddActivity(L.F("s.rec.error.clips", CanvasName(vertical), r.LastError ?? "?"), "warn");
        }
        if (r.ClipsOn)
        {
            AddActivity(L.F("s.rec.clips.listos", CanvasName(vertical), Settings.ClipHotkey, ClipLength), "info");
            AppLog.Info($"Clips {(vertical ? "vertical" : "horizontal")}: búfer de {Settings.ClipSeconds} s ({r.EncoderId}, {(r.SharesEncoder ? "el de la transmisión" : "propio")})");
        }
        return r;
    }

    void NoteRecordingStarted(ObsRecorder r, bool vertical)
    {
        MarkerRecordingStarted(r, vertical);
        AddActivity(L.F("s.rec.empezo", Path.GetFileName(r.FilePath)), "live");
        AppLog.Info($"Grabando {(vertical ? "vertical" : "horizontal")} con {r.EncoderId} ({(r.SharesEncoder ? "el de la transmisión" : "propio")}) vía {r.RecordOutputId}");
    }

    RecordRequest MakeRecordRequest(bool vertical, string? file, bool clips, string folder) => new()
    {
        Canvas = vertical ? _vCanvas : null,
        ShareFrom = StreamFor(vertical),
        FilePath = file,
        ClipFolder = clips ? folder : null,
        ClipNameFormat = Recording.ClipNameFormat(vertical),
        ClipSeconds = Settings.ClipSeconds,
        EncoderPreference = Settings.Encoder,
        X264Preset = Options.X264Preset ?? "veryfast",
        AudioBitrateKbps = Math.Max(192, Settings.AudioBitrateKbps),
        Tag = vertical ? "-gv" : "-gh",
    };

    /// <summary>Cierra la grabación (el MP4 queda listo) y dice dónde quedó.</summary>
    async Task FinishRecorderAsync(ObsRecorder r, bool vertical, bool keepClips = false)
    {
        string? file = r.FilePath;
        MarkerRecordingEnded(file); // un marcador de ahora en adelante ya no va a este archivo
        var stats = await Task.Run(r.GetStats);
        if (keepClips) await Task.Run(r.DropRecording);
        else await Task.Run(r.Dispose);
        await DrainRecorderEventsAsync(r, vertical);
        if (file == null) return;
        long size = File.Exists(file) ? new FileInfo(file).Length : 0;
        LastRecordedFiles.Add(file);
        AddActivity(L.F("s.rec.guardado", Path.GetFileName(file), size / 1048576.0), "ok");
        AppLog.Info($"Grabación {(vertical ? "vertical" : "horizontal")} terminada: {size} bytes, {stats.TotalFrames} cuadros, {stats.DroppedFrames} perdidos ({r.EncoderId})");
    }

    // ================================================================ clips

    /// <summary>«Guardar clip» (botón o tecla): los últimos N segundos del lienzo escogido, o de los dos a la vez.</summary>
    public async Task<bool> SaveClipAsync()
    {
        var on = new[] { _recH, _recV }.Where(r => r?.ClipsOn == true).Select(r => r!).ToList();
        if (on.Count == 0) { ClipAskedWithoutBuffer(); return false; }
        bool ok = await Task.Run(() => on.Count(r => r.SaveClip()) > 0);
        AppLog.Info($"Clip pedido: {(ok ? "guardando" : "no se pudo")}");
        if (!ok) AddActivity(L.T("s.rec.clip.nohay"), "warn");
        return ok;
    }

    /// <summary>
    /// Pidieron un clip y no hay búfer. Con los clips apagados sale el aviso «Los clips están apagados» con el botón
    /// «Prender clips» (no es una ventana: no roba el foco del juego ni bloquea nada). Devuelve el motivo, para el Stream Deck.
    /// </summary>
    public string ClipAskedWithoutBuffer()
    {
        var ask = Recording.WhenClipAsked(ClipsEnabled, ClipsOn, ClipsActive);
        AppLog.Info($"Clip pedido sin búfer: {ask}");
        switch (ask)
        {
            case ClipAsk.Off:
                ShowClipsOffNotice();
                return L.T("s.clips.aviso.corto");
            case ClipAsk.NotActive:
                AddActivity(L.T("s.clips.reposo"), "info");
                return L.T("s.clips.reposo");
            default:
                AddActivity(L.T("s.clips.nofunciona"), "warn");
                return L.T("s.clips.nofunciona");
        }
    }

    // ================================================================ aviso «Los clips están apagados»

    bool _clipsOffNotice;
    DateTime _clipsOffNoticeUntil;
    /// <summary>Cuánto se queda el aviso si nadie lo toca (la persona puede estar en el juego y verlo después).</summary>
    static readonly TimeSpan ClipsOffNoticeTime = TimeSpan.FromMinutes(2);

    /// <summary>El aviso de arriba con «Prender clips» (se quita solo al prenderlos, con la X o a los 2 min).</summary>
    public bool ClipsOffNoticeVisible { get => _clipsOffNotice; private set { if (Set(ref _clipsOffNotice, value)) Raise(nameof(ClipsOffNoticeText)); } }
    public string ClipsOffNoticeText => L.F("s.clips.aviso", Settings.ClipHotkey, ClipLength);

    void ShowClipsOffNotice()
    {
        _clipsOffNoticeUntil = DateTime.Now + ClipsOffNoticeTime;
        if (!ClipsOffNoticeVisible) AddActivity(L.T("s.clips.aviso.corto"), "warn");
        Raise(nameof(ClipsOffNoticeText));
        ClipsOffNoticeVisible = true;
    }

    public void CloseClipsOffNotice() => ClipsOffNoticeVisible = false;

    /// <summary>«Prender clips» del aviso: lo mismo que el ajuste «Clips con tecla» (o la acción del Stream Deck).</summary>
    public async Task TurnOnClipsFromNoticeAsync()
    {
        if (!await SetClipsEnabledAsync(true)) { AddActivity(L.T("s.ac.clips.ocupado"), "warn"); return; }
        if (ClipsEnabled) ClipsOffNoticeVisible = false;
    }

    /// <summary>Cada segundo: el aviso se va si ya se prendieron (en Ajustes, Stream Deck…) o pasó su tiempo.</summary>
    void ExpireClipsOffNotice()
    {
        if (ClipsOffNoticeVisible && (ClipsEnabled || DateTime.Now > _clipsOffNoticeUntil)) ClipsOffNoticeVisible = false;
    }

    void UpdateClipKey()
    {
        bool want = Recording.WantsClipKey(ClipsEnabled, ClipsOn, ClipsActive);
        if (!want) _clipKeyFailed = false;
        if (_clipKey != null && (!want || _clipKeyText != Settings.ClipHotkey))
        {
            _clipKey.Dispose();
            _clipKey = null;
            _clipKeyText = null;
            AppLog.Info("Tecla de clip soltada");
        }
        if (want && _clipKey == null && !_clipKeyFailed && OperatingSystem.IsWindows() && Hotkeys.TryParse(Settings.ClipHotkey, out var combo))
        {
            _clipKey = GlobalHotkey.Register(combo.Modifiers, combo.Vk, () => _ = SaveClipAsync());
            _clipKeyFailed = _clipKey == null; // se dice una vez
            if (_clipKey == null) { AddActivity(L.F("s.rec.error.tecla", Settings.ClipHotkey), "warn"); return; }
            _clipKeyText = Settings.ClipHotkey;
            AppLog.Info($"Tecla de clip {_clipKeyText} registrada{(ClipsOn ? "" : " (clips apagados: avisa)")}");
        }
    }

    /// <summary>Se guardaron los Ajustes: si cambió la tecla, se suelta la vieja y se registra la nueva.</summary>
    void ApplyClipKeySettings()
    {
        _clipKeyFailed = false;
        UpdateClipKey();
    }

    // ================================================================ aviso «Clip guardado»

    readonly List<string> _savedClips = new();
    DateTime _savedClipsAt;
    static readonly TimeSpan SavedClipNoticeTime = TimeSpan.FromSeconds(20);

    /// <summary>«Clip guardado», con Ver y Abrir carpeta. No es ventana: no roba el foco del juego. Se va solo a los 20 s.</summary>
    public bool ClipSavedVisible => _savedClips.Count > 0;
    public string ClipSavedText => _savedClips.Count switch
    {
        0 => "",
        1 => L.F("s.rec.clip.guardado", Path.GetFileName(_savedClips[0])),
        _ => L.T("s.replay.guardados"),
    };

    void ShowClipSaved(string path)
    {
        // El horizontal y el vertical de la misma tecla llegan casi juntos: un solo aviso.
        if (DateTime.Now - _savedClipsAt > TimeSpan.FromSeconds(4) || _savedClips.Count >= 2) _savedClips.Clear();
        _savedClips.Add(path);
        _savedClipsAt = DateTime.Now;
        RaiseClipSaved();
    }

    void RaiseClipSaved() { Raise(nameof(ClipSavedVisible)); Raise(nameof(ClipSavedText)); }

    public void CloseClipSaved() { _savedClips.Clear(); RaiseClipSaved(); }

    void ExpireClipSaved()
    {
        if (ClipSavedVisible && DateTime.Now - _savedClipsAt > SavedClipNoticeTime) CloseClipSaved();
    }

    /// <summary>Ver el clip en el reproductor de la PC, o enseñarlo en su carpeta.</summary>
    public void OpenSavedClip(bool inFolder)
    {
        if (_savedClips.FirstOrDefault(File.Exists) is not { } file) return;
        try
        {
            System.Diagnostics.Process.Start(inFolder
                ? new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true }
                : new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex) { AppLog.Error("abrir el clip", ex); }
    }

    // ================================================================ cada segundo

    async Task TickRecordingAsync()
    {
        foreach (var (r, vertical) in new[] { (_recH, false), (_recV, true) })
            if (r != null) await DrainRecorderEventsAsync(r, vertical);
        UpdateRecordText();
    }

    async Task DrainRecorderEventsAsync(ObsRecorder r, bool vertical)
    {
        while (r.Events.TryDequeue(out var ev))
        {
            AppLog.Info($"Grabación {(vertical ? "vertical" : "horizontal")}: {ev.Kind} (código {ev.Code})");
            switch (ev.Kind)
            {
                case RecordEventKind.ClipSaved:
                    string? path = await Task.Run(r.LastClipPath) ?? NewestClip(vertical);
                    if (path != null) { LastClipFiles.Add(path); ShowClipSaved(path); }
                    AddActivity(L.F("s.rec.clip.guardado", path == null ? "?" : Path.GetFileName(path)), "ok");
                    AppLog.Info($"Clip guardado: {(path == null ? "?" : Path.GetFileName(path))}");
                    break;
                case RecordEventKind.RecordingStopped when ev.Code != 0 && !_applyingRecord:
                case RecordEventKind.ClipsStopped when ev.Code != 0 && !_applyingRecord:
                    string why = ev.Code == ObsRecorder.CodeNoSpace ? L.T("s.rec.error.disco") : r.ReadLastError(ev.Kind == RecordEventKind.ClipsStopped) ?? StreamEvent.DescribeStopCode(ev.Code);
                    string msg = L.F(ev.Kind == RecordEventKind.ClipsStopped ? "s.rec.error.clips" : "s.rec.error.caida", CanvasName(vertical), why)
                        + (IsLive ? " " + L.T("s.rec.sigue") : "");
                    ReportService.Session.RecordingFailed();
                    AddActivity(msg, "error");
                    Banner = msg;
                    AppLog.Error($"Grabación {(vertical ? "vertical" : "horizontal")} ({(ev.Kind == RecordEventKind.ClipsStopped ? "clips" : "archivo")}) se paró: {why}");
                    // Solo esa salida: si se cayeron los clips, el archivo sigue, y al revés.
                    if (ev.Kind == RecordEventKind.ClipsStopped)
                    {
                        _recFailed.Add((vertical, true));
                        await Task.Run(r.DropClips);
                    }
                    else
                    {
                        _recFailed.Add((vertical, false));
                        MarkerRecordingEnded(r.FilePath);
                        if (await Task.Run(r.DropRecording) is { } partial && File.Exists(partial)) LastRecordedFiles.Add(partial);
                    }
                    _ = ApplyRecordPlanAsync();
                    break;
            }
        }
    }

    /// <summary>Si libobs no dice la ruta del clip: el más nuevo de la carpeta.</summary>
    string? NewestClip(bool vertical)
    {
        try
        {
            var d = new DirectoryInfo(RecordFolderPath);
            return d.Exists ? d.GetFiles($"Clip {(vertical ? "vertical" : "horizontal")} *.mp4").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName : null;
        }
        catch { return null; }
    }

    ulong _vRecLastBytes;
    DateTime _vRecLastAt;

    void UpdateRecordText()
    {
        // Vertical «solo grabar»: la tarjeta del vertical dice a cuánto graba y si pierde cuadros.
        if (_recV?.FilePath != null && Recording.VerticalRecordsOnly(Settings))
        {
            var st = _recV.GetStats();
            var now = DateTime.Now;
            double dt = (now - _vRecLastAt).TotalSeconds;
            if (dt > 0.3 && dt < 10 && st.RecordedBytes >= _vRecLastBytes) VerticalKbpsText = $"{(st.RecordedBytes - _vRecLastBytes) * 8 / 1000.0 / dt:0}";
            _vRecLastBytes = st.RecordedBytes; _vRecLastAt = now;
            VerticalDroppedText = $"{st.DroppedFrames}";
        }
        if (!RecordingOn && !ClipsOn) { RecordText = ""; return; }
        if (!RecordingOn) { RecordText = L.F("s.rec.soloclips", ClipLength, Settings.ClipHotkey); return; }
        ulong bytes = 0;
        foreach (var r in new[] { _recH, _recV })
            if (r?.FilePath != null) bytes += r.GetStats().RecordedBytes;
        var t = _recSince.HasValue ? DateTime.Now - _recSince.Value : TimeSpan.Zero;
        RecordText = (RecordingPaused ? L.T("s.rec.pausa") + " · " : "") + L.F("s.rec.texto", t.ToString(@"hh\:mm\:ss"), bytes / 1048576.0);
    }

    // ================================================================ carpeta

    /// <summary>Revisa la carpeta (la crea si falta). null = sirve; si no, el mensaje en español.</summary>
    static string? CheckFolder(string folder)
    {
        var p = Recording.Check(folder, CanWrite, FreeBytes);
        return p switch
        {
            RecordFolderProblem.None => null,
            RecordFolderProblem.Empty => L.T("s.rec.error.carpeta.vacia"),
            RecordFolderProblem.CannotCreate => L.F("s.rec.error.carpeta.crear", folder),
            RecordFolderProblem.NoPermission => L.F("s.rec.error.carpeta.permiso", folder),
            _ => L.F("s.rec.error.carpeta.espacio", folder),
        };
    }

    static bool? CanWrite(string folder)
    {
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) { AppLog.Warn($"Grabación: no se pudo crear la carpeta ({ex.GetType().Name})"); return null; }
        string probe = Path.Combine(folder, $".sp4-prueba-{Environment.ProcessId}.tmp");
        try { File.WriteAllBytes(probe, new byte[] { 1 }); File.Delete(probe); return true; }
        catch (Exception ex) { AppLog.Warn($"Grabación: no se puede escribir en la carpeta ({ex.GetType().Name})"); return false; }
    }

    static long? FreeBytes(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch { return null; }
    }

    public void OpenRecordFolder()
    {
        try
        {
            Directory.CreateDirectory(RecordFolderPath);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RecordFolderPath) { UseShellExecute = true });
        }
        catch (Exception ex) { AppLog.Error("abrir carpeta", ex); }
    }

    /// <summary>Autotest: después de cambiar ajustes de grabación o el destino del vertical a mano.</summary>
    public void RefreshTextsForTest() { RaiseVerticalTexts(); RaiseSettingsTexts(); RaiseRecording(); }

    void DisposeRecording()
    {
        _clipKey?.Dispose();
        _clipKey = null;
        _recH?.Dispose(); _recH = null;
        _recV?.Dispose(); _recV = null;
    }
}
