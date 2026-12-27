using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Lo que hace falta para grabar un lienzo en la PC (archivo y/o clips).</summary>
public sealed record RecordRequest
{
    /// <summary>Lienzo que se graba: null = el principal (horizontal); si no, p. ej. el vertical.</summary>
    public ObsCanvas? Canvas { get; init; }
    /// <summary>
    /// Si este lienzo ya se transmite, se reusa el codificador de esa transmisión (no se codifica dos veces; la calidad
    /// es la del stream). Si no (o no se puede), uno propio a calidad constante, pensado para editar.
    /// </summary>
    public ObsStream? ShareFrom { get; init; }
    /// <summary>Archivo de la grabación larga; null = no se graba (solo clips).</summary>
    public string? FilePath { get; init; }
    /// <summary>Carpeta de los clips; null = sin clips.</summary>
    public string? ClipFolder { get; init; }
    /// <summary>Formato del nombre de los clips (os_generate_formatted_filename), sin extensión.</summary>
    public string ClipNameFormat { get; init; } = "Clip %CCYY-%MM-%DD %hh-%mm-%ss";
    public int ClipSeconds { get; init; } = 30;
    public string EncoderPreference { get; init; } = "auto";
    /// <summary>Solo pruebas: un id fijo aunque libobs no lo tenga (ver <see cref="StreamRequest.ForceEncoderId"/>).</summary>
    public string? ForceEncoderId { get; init; }
    public string X264Preset { get; init; } = "veryfast";
    /// <summary>Calidad constante (CQP en NVENC, AMF y QSV / CRF en x264). 18 = casi sin pérdida a la vista, para editar después.</summary>
    public int Quality { get; init; } = 18;
    public int AudioBitrateKbps { get; init; } = 192;
    /// <summary>Sufijo de los nombres en libobs y en el registro («-h», «-v»).</summary>
    public string Tag { get; init; } = "";
}

public enum RecordEventKind { RecordingStopped, ClipsStopped, ClipSaved }

/// <summary>Un aviso de la grabación. Code: código de parada de libobs (-7 = disco lleno).</summary>
public readonly record struct RecordEvent(RecordEventKind Kind, int Code, DateTime At);

/// <summary>Estado de la grabación en un momento.</summary>
public readonly record struct RecordStats(bool Recording, bool ClipsOn, ulong RecordedBytes, int TotalFrames, int DroppedFrames);

/// <summary>
/// Graba un lienzo en la PC: con el codificador de su transmisión si ya sale en vivo (sin codificar dos veces), o con
/// uno propio (NVENC, AMF, QSV o x264 a calidad constante) + AAC. Ese codificador alimenta dos salidas: la grabación larga
/// (mp4_output = MP4 híbrido de OBS 30.2+, que no se pierde si la PC se apaga; si no está, ffmpeg_muxer) y el búfer de
/// clips (replay_buffer: guarda los últimos N segundos al pedirlo). No toca otras salidas: si la grabación falla, la
/// transmisión sigue.
/// </summary>
public sealed unsafe class ObsRecorder : IDisposable
{
    public const int CodeNoSpace = -7;

    readonly ObsEngine _engine;
    IntPtr _venc, _aenc, _record, _replay, _recSignals, _repSignals;
    GCHandle _self;

    public ConcurrentQueue<RecordEvent> Events { get; } = new();
    public string EncoderId { get; private set; } = "";
    /// <summary>Usa el codificador de la transmisión (true) o uno propio a calidad constante (false).</summary>
    public bool SharesEncoder { get; private set; }
    /// <summary>El propio que se escogió primero (si <see cref="FellBack"/>, el que falló).</summary>
    public string RequestedEncoderId { get; private set; } = "";
    /// <summary>El propio de la tarjeta no arrancó y esta grabación va con x264.</summary>
    public bool FellBack { get; private set; }
    public string? FallbackReason { get; private set; }
    public string? LastError { get; private set; }
    public string? FilePath { get; private set; }
    /// <summary>Qué salida se usó para el archivo (mp4_output o ffmpeg_muxer).</summary>
    public string? RecordOutputId { get; private set; }

    public ObsRecorder(ObsEngine engine) { _engine = engine; }

    public bool Start(RecordRequest req) => _engine.Invoke(() =>
    {
        StopCore();
        FellBack = false;
        FallbackReason = null;
        if (req.ShareFrom != null && req.ShareFrom.TryShareEncoders(out var sv, out var sa))
        {
            _venc = sv; _aenc = sa;
            SharesEncoder = true;
            if (StartCore(req, req.ShareFrom.EncoderId)) return true;
            ObsEngine.Emit(ObsLogLevel.Warning, $"[grabación{req.Tag}] con el codificador del stream no arrancó ({LastError}); pruebo con uno propio");
            StopCore();
        }
        SharesEncoder = false;
        var chain = EncoderChoice.Chain(_engine.EncoderTypes, req.EncoderPreference, req.ForceEncoderId);
        RequestedEncoderId = chain[0];
        for (int i = 0; i < chain.Count; i++)
        {
            if (StartCore(req, chain[i])) { FellBack = i > 0; return true; }
            if (i + 1 < chain.Count)
            {
                FallbackReason = LastError;
                ObsEngine.Emit(ObsLogLevel.Warning, $"[grabación{req.Tag}] {chain[i]} ({EncoderChoice.Vendor(chain[i])}) no arrancó ({LastError}); pruebo con {chain[i + 1]}");
            }
            StopCore();
        }
        return false;
    });

    /// <summary>Codificador propio a calidad constante (más que la del stream: es para editar).</summary>
    bool CreateEncoders(RecordRequest req, string encoderId, IntPtr video)
    {
        var vs = EncoderChoice.RecordSettings(encoderId, req.Quality, req.X264Preset);
        IntPtr vd = vs.ToData();
        _venc = obs_video_encoder_create(encoderId, "sp4-video-grabar" + req.Tag, vd, IntPtr.Zero);
        obs_data_release(vd);
        IntPtr ad = new ObsSettings { ["bitrate"] = req.AudioBitrateKbps }.ToData();
        _aenc = obs_audio_encoder_create("ffmpeg_aac", "sp4-audio-grabar" + req.Tag, ad, 0, IntPtr.Zero);
        obs_data_release(ad);
        if (_venc == IntPtr.Zero || _aenc == IntPtr.Zero)
        {
            LastError = $"no se pudo crear el codificador ({(_venc == IntPtr.Zero ? encoderId : "AAC")})";
            return false;
        }
        obs_encoder_set_video(_venc, video);
        obs_encoder_set_audio(_aenc, obs_get_audio());
        return true;
    }

    bool StartCore(RecordRequest req, string encoderId)
    {
        EncoderId = encoderId;
        LastError = null;
        FilePath = null;
        string tag = req.Tag;
        if (req.FilePath == null && req.ClipFolder == null) { LastError = "nada que grabar"; return false; }
        IntPtr video = req.Canvas == null ? obs_get_video() : req.Canvas.Video;
        if (video == IntPtr.Zero) { LastError = "el lienzo no tiene video"; return false; }
        if (!SharesEncoder && !CreateEncoders(req, encoderId, video)) return false;
        if (!_self.IsAllocated) _self = GCHandle.Alloc(this);
        IntPtr me = GCHandle.ToIntPtr(_self);
        string how = SharesEncoder ? $"{encoderId} de la transmisión" : $"{encoderId} propio, calidad {req.Quality}";
        string size = req.Canvas == null ? "lienzo principal" : $"{req.Canvas.Width}x{req.Canvas.Height}";

        if (req.FilePath != null && !StartFileCore(req, how, size)) return false;
        if (req.ClipFolder != null && !StartReplayCore(req, how, size)) return FilePath != null;
        return true;
    }

    /// <summary>Abre el MP4 sobre los codificadores que ya hay.</summary>
    bool StartFileCore(RecordRequest req, string how, string size)
    {
        string tag = req.Tag;
        IntPtr me = GCHandle.ToIntPtr(_self);
        RecordOutputId = _engine.OutputTypes.Contains("mp4_output") ? "mp4_output" : "ffmpeg_muxer";
        IntPtr od = new ObsSettings { ["path"] = req.FilePath }.ToData();
        _record = obs_output_create(RecordOutputId, "sp4-grabar" + tag, od, IntPtr.Zero);
        obs_data_release(od);
        if (_record == IntPtr.Zero) { LastError = $"no se pudo crear la salida {RecordOutputId}"; return false; }
        obs_output_set_video_encoder(_record, _venc);
        obs_output_set_audio_encoder(_record, _aenc, 0);
        _recSignals = obs_output_get_signal_handler(_record);
        if (_recSignals != IntPtr.Zero) signal_handler_connect(_recSignals, "stop", &OnRecordStop, me);
        ObsEngine.Emit(ObsLogLevel.Info, $"[grabación{tag}] {RecordOutputId}, {how}, {size}");
        if (!obs_output_start(_record))
        {
            LastError = Str(obs_output_get_last_error(_record)) ?? "no arrancó la grabación";
            return false;
        }
        FilePath = req.FilePath;
        return true;
    }

    /// <summary>
    /// GRABAR con REPLAY prendido: abre el archivo con el mismo codificador, sin vaciar el búfer. false si no se pudo (el
    /// motivo en <see cref="LastError"/>); los clips siguen.
    /// </summary>
    public bool StartRecording(RecordRequest req) => _engine.Invoke(() =>
    {
        if (_record != IntPtr.Zero || req.FilePath == null || _venc == IntPtr.Zero || _aenc == IntPtr.Zero || !_self.IsAllocated) { LastError = "no hay codificador"; return false; }
        string how = SharesEncoder ? $"{EncoderId} de la transmisión" : $"{EncoderId} propio";
        if (StartFileCore(req, how, req.Canvas == null ? "lienzo principal" : $"{req.Canvas.Width}x{req.Canvas.Height}")) return true;
        ReleaseRecord();
        return false;
    });

    public bool ClipsOn => _replay != IntPtr.Zero;

    /// <summary>Crea y arranca el búfer de clips sobre los codificadores que ya hay. false = sin clips (lo demás sigue).</summary>
    bool StartReplayCore(RecordRequest req, string how, string size)
    {
        string tag = req.Tag;
        if (!_self.IsAllocated) _self = GCHandle.Alloc(this);
        IntPtr me = GCHandle.ToIntPtr(_self);
        int secs = Math.Clamp(req.ClipSeconds, 5, 600);
        IntPtr rd = new ObsSettings
        {
            ["directory"] = req.ClipFolder,
            ["format"] = req.ClipNameFormat,
            ["extension"] = "mp4",
            ["allow_spaces"] = true,
            ["max_time_sec"] = secs,
            // Tope de memoria: ~25 MB por cada 10 s a calidad alta en juegos movidos; 2 GB máximo.
            ["max_size_mb"] = Math.Min(2048, Math.Max(512, secs * 25)),
        }.ToData();
        _replay = obs_output_create("replay_buffer", "sp4-clips" + tag, rd, IntPtr.Zero);
        obs_data_release(rd);
        if (_replay == IntPtr.Zero)
        {
            // Sin clips, la grabación (si hay) sigue.
            LastError = "no se pudo crear el búfer de clips";
            ObsEngine.Emit(ObsLogLevel.Warning, $"[clips{tag}] {LastError}");
            return false;
        }
        obs_output_set_video_encoder(_replay, _venc);
        obs_output_set_audio_encoder(_replay, _aenc, 0);
        _repSignals = obs_output_get_signal_handler(_replay);
        if (_repSignals != IntPtr.Zero)
        {
            signal_handler_connect(_repSignals, "saved", &OnClipSaved, me);
            signal_handler_connect(_repSignals, "stop", &OnClipsStop, me);
        }
        ObsEngine.Emit(ObsLogLevel.Info, $"[clips{tag}] búfer de {secs} s, {how}, {size}");
        if (!obs_output_start(_replay))
        {
            LastError = "no arrancó el búfer de clips: " + (Str(obs_output_get_last_error(_replay)) ?? "?");
            ObsEngine.Emit(ObsLogLevel.Warning, $"[clips{tag}] {LastError}");
            ReleaseReplay();
            return false;
        }
        return true;
    }

    /// <summary>
    /// Prende los clips en una grabación que ya corre, con el mismo codificador (sin cortar el archivo). false si no se
    /// pudo (el motivo en <see cref="LastError"/>).
    /// </summary>
    public bool StartClips(RecordRequest req) => _engine.Invoke(() =>
    {
        if (_replay != IntPtr.Zero) return true;
        if (_venc == IntPtr.Zero || _aenc == IntPtr.Zero) { LastError = "no hay codificador"; return false; }
        string how = SharesEncoder ? $"{EncoderId} de la transmisión" : $"{EncoderId} propio";
        return StartReplayCore(req, how, req.Canvas == null ? "lienzo principal" : $"{req.Canvas.Width}x{req.Canvas.Height}");
    });

    /// <summary>La grabación del archivo está en pausa.</summary>
    public bool Paused { get; private set; }

    /// <summary>
    /// libobs deja pausar esta grabación: la salida lo permite (mp4_output y ffmpeg_muxer sí) y el codificador es propio.
    /// Con el de la transmisión, pausar pausaría el codificador de la transmisión: no se permite (igual que OBS).
    /// </summary>
    public bool CanPause => !SharesEncoder && _record != IntPtr.Zero && (_canPause ??= _engine.Invoke(() => _record != IntPtr.Zero && obs_output_can_pause(_record)));
    bool? _canPause; // no cambia mientras dura la salida: se pregunta una vez

    /// <summary>Pausa o reanuda el archivo (los clips del mismo codificador también se pausan). false si libobs no pudo.</summary>
    public bool Pause(bool pause) => _engine.Invoke(() =>
    {
        if (_record == IntPtr.Zero || SharesEncoder || !obs_output_can_pause(_record)) return false;
        if (!obs_output_pause(_record, pause)) return false;
        Paused = obs_output_paused(_record);
        return Paused == pause;
    });

    /// <summary>Quita solo el búfer de clips (se cayó): la grabación del archivo sigue con el mismo codificador.</summary>
    public void DropClips() => _engine.InvokeIfAlive(() =>
    {
        if (_replay == IntPtr.Zero) return;
        obs_output_stop(_replay);
        ReleaseReplay();
    });

    /// <summary>
    /// Termina solo la grabación del archivo (se paró sola, p. ej. disco lleno, o PARAR con REPLAY prendido): los clips
    /// siguen. Espera hasta 10 s a que libobs cierre el MP4. Devuelve el archivo (lo
    /// que alcanzó a grabar queda: el MP4 híbrido se puede abrir).
    /// </summary>
    public string? DropRecording() => _engine.Invoke(() =>
    {
        string? file = FilePath;
        if (_record != IntPtr.Zero)
        {
            // En pausa el codificador está parado, y el búfer de clips vive de él: se reanuda antes de cerrar el archivo.
            if (obs_output_paused(_record)) obs_output_pause(_record, false);
            obs_output_stop(_record);
            for (int i = 0; i < 100 && obs_output_active(_record); i++) Thread.Sleep(100);
            ReleaseRecord();
        }
        FilePath = null;
        Paused = false;
        _canPause = null;
        return file;
    });

    /// <summary>Guarda los últimos N segundos. El archivo llega después: aviso ClipSaved y <see cref="LastClipPath"/>.</summary>
    public bool SaveClip() => _engine.Invoke(() =>
    {
        if (_replay == IntPtr.Zero || !obs_output_active(_replay)) return false;
        IntPtr ph = obs_output_get_proc_handler(_replay);
        if (ph == IntPtr.Zero) return false;
        var cd = new calldata_t();
        try { return proc_handler_call(ph, "save", ref cd); }
        finally { FreeCalldata(ref cd); }
    });

    /// <summary>
    /// Mete un capítulo en el MP4 que se está grabando, en el momento de ahora (proc «add_chapter» de mp4_output, OBS 30.2+;
    /// libobs lo guarda en memoria y lo escribe al cerrar el archivo). Con ffmpeg_muxer no hay capítulos: false.
    /// </summary>
    public bool AddChapter(string name) => _engine.Invoke(() =>
    {
        if (_record == IntPtr.Zero || RecordOutputId != "mp4_output" || !obs_output_active(_record)) return false;
        IntPtr ph = obs_output_get_proc_handler(_record);
        if (ph == IntPtr.Zero) return false;
        var cd = new calldata_t();
        try
        {
            byte[] text = System.Text.Encoding.UTF8.GetBytes(name + "\0");
            fixed (byte* p = text) calldata_set_data(ref cd, "chapter_name", p, (nuint)text.Length);
            return proc_handler_call(ph, "add_chapter", ref cd);
        }
        catch (EntryPointNotFoundException) { return false; }
        finally { FreeCalldata(ref cd); }
    });

    /// <summary>La ruta del último clip guardado, preguntada a libobs (get_last_replay); null si no se sabe.</summary>
    public string? LastClipPath() => _engine.Invoke(() =>
    {
        if (_replay == IntPtr.Zero) return null;
        IntPtr ph = obs_output_get_proc_handler(_replay);
        if (ph == IntPtr.Zero) return null;
        var cd = new calldata_t();
        try
        {
            if (!proc_handler_call(ph, "get_last_replay", ref cd)) return null;
            return calldata_get_string(ref cd, "path", out IntPtr p) ? Str(p) : null;
        }
        catch (EntryPointNotFoundException) { return null; }
        finally { FreeCalldata(ref cd); }
    });

    static void FreeCalldata(ref calldata_t cd)
    {
        if (!cd.@fixed && cd.stack != IntPtr.Zero) bfree((void*)cd.stack);
        cd = default;
    }

    public RecordStats GetStats() => _engine.Invoke(() =>
    {
        bool rec = _record != IntPtr.Zero && obs_output_active(_record);
        bool clips = _replay != IntPtr.Zero && obs_output_active(_replay);
        IntPtr o = _record != IntPtr.Zero ? _record : _replay;
        return o == IntPtr.Zero ? default : new RecordStats(rec, clips,
            _record != IntPtr.Zero ? obs_output_get_total_bytes(_record) : 0,
            obs_output_get_total_frames(o), obs_output_get_frames_dropped(o));
    });

    public string? ReadLastError(bool clips = false) => (clips ? _replay : _record) == IntPtr.Zero ? LastError : _engine.Invoke(() =>
    {
        IntPtr o = clips ? _replay : _record; // en el hilo del motor: nadie la suelta mientras se lee
        return o == IntPtr.Zero ? LastError : Str(obs_output_get_last_error(o)) ?? LastError;
    });

    /// <summary>Termina la grabación (cierra el MP4) y apaga los clips. Espera hasta 10 s a que libobs cierre.</summary>
    public void Stop() => _engine.InvokeIfAlive(StopCore);

    void StopCore()
    {
        foreach (var o in new[] { _replay, _record })
        {
            if (o == IntPtr.Zero) continue;
            obs_output_stop(o);
        }
        for (int i = 0; i < 100 && ((_record != IntPtr.Zero && obs_output_active(_record)) || (_replay != IntPtr.Zero && obs_output_active(_replay))); i++)
            Thread.Sleep(100);
        ReleaseAll();
    }

    // ---- señales ----

    static ObsRecorder? From(IntPtr param)
    {
        try { return GCHandle.FromIntPtr(param).Target as ObsRecorder; } catch { return null; }
    }

    static int Code(IntPtr cd)
    {
        long code = 0;
        if (cd != IntPtr.Zero) calldata_get_data(cd, "code", &code, (nuint)sizeof(long));
        return (int)code;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnRecordStop(IntPtr param, IntPtr cd) =>
        From(param)?.Events.Enqueue(new RecordEvent(RecordEventKind.RecordingStopped, Code(cd), DateTime.Now));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnClipsStop(IntPtr param, IntPtr cd) =>
        From(param)?.Events.Enqueue(new RecordEvent(RecordEventKind.ClipsStopped, Code(cd), DateTime.Now));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnClipSaved(IntPtr param, IntPtr cd) =>
        // Llega desde el hilo de la salida con el archivo ya cerrado; la ruta se pregunta después (LastClipPath).
        From(param)?.Events.Enqueue(new RecordEvent(RecordEventKind.ClipSaved, 0, DateTime.Now));

    void ReleaseReplay()
    {
        if (_replay == IntPtr.Zero) return;
        if (_repSignals != IntPtr.Zero && _self.IsAllocated)
        {
            IntPtr me = GCHandle.ToIntPtr(_self);
            signal_handler_disconnect(_repSignals, "saved", &OnClipSaved, me);
            signal_handler_disconnect(_repSignals, "stop", &OnClipsStop, me);
        }
        _repSignals = IntPtr.Zero;
        obs_output_release(_replay);
        _replay = IntPtr.Zero;
    }

    void ReleaseRecord()
    {
        if (_record == IntPtr.Zero) return;
        if (_recSignals != IntPtr.Zero && _self.IsAllocated) signal_handler_disconnect(_recSignals, "stop", &OnRecordStop, GCHandle.ToIntPtr(_self));
        _recSignals = IntPtr.Zero;
        obs_output_release(_record);
        _record = IntPtr.Zero;
    }

    void ReleaseAll()
    {
        Paused = false;
        _canPause = null;
        ReleaseReplay();
        ReleaseRecord();
        if (_venc != IntPtr.Zero) { obs_encoder_release(_venc); _venc = IntPtr.Zero; }
        if (_aenc != IntPtr.Zero) { obs_encoder_release(_aenc); _aenc = IntPtr.Zero; }
    }

    public void Dispose()
    {
        Stop();
        if (_self.IsAllocated) _self.Free();
    }
}
