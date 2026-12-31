using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StreamerPro4.Core;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Lo que hace falta para salir en vivo.</summary>
public sealed record StreamRequest
{
    /// <summary>Servidor RTMP, p. ej. rtmp://media.corillo.live/live</summary>
    public required string Server { get; init; }
    /// <summary>Lo que va después del servidor: «canal?secret=clave» en Corillo, o la clave sola en otras plataformas.</summary>
    public required string StreamKey { get; init; }
    public int VideoBitrateKbps { get; init; } = 6000;
    public int AudioBitrateKbps { get; init; } = 160;
    /// <summary>auto (NVIDIA, AMD o Intel si hay, si no x264), nvenc, amf, qsv o x264 (ver <see cref="EncoderChoice"/>).</summary>
    public string EncoderPreference { get; init; } = "auto";
    /// <summary>Solo pruebas: un id de codificador fijo aunque libobs no lo tenga (para probar el respaldo a x264 sin tarjeta).</summary>
    public string? ForceEncoderId { get; init; }
    /// <summary>Preset de x264 (CPU). veryfast por defecto; la prueba en CI usa uno más liviano porque el runner no tiene GPU.</summary>
    public string X264Preset { get; init; } = "veryfast";
    public bool Reconnect { get; init; } = true;
    public int ReconnectRetries { get; init; } = 20;
    public int ReconnectDelaySec { get; init; } = 3;
    /// <summary>Lienzo que se transmite: null = el principal (horizontal); si no, p. ej. el vertical.</summary>
    public ObsCanvas? Canvas { get; init; }
    /// <summary>Sufijo de los nombres de los objetos de libobs («-v» para el vertical): así se distinguen en el registro.</summary>
    public string Tag { get; init; } = "";
    /// <summary>Umbral de botar cuadros (ms). 2000 en vivo; null = el de siempre.</summary>
    public int? DropThresholdMs { get; init; }
}

/// <summary>Red de la salida: la cola (en ms, aproximada) y el bitrate que tiene el codificador ahora.</summary>
public readonly record struct StreamNetStats(double CongestionRatio, double QueueMs, int VideoKbps);

/// <summary>Estado de la salida en un momento.</summary>
public readonly record struct StreamStats(bool Active, bool Reconnecting, ulong TotalBytes, int TotalFrames, int DroppedFrames, int ConnectTimeMs, float Congestion);

/// <summary>Lo que avisa libobs por las señales de la salida.</summary>
public enum StreamEventKind { Started, Stopped, Reconnecting, Reconnected }

/// <summary>Un aviso de la salida. Code es el código de parada de libobs (0 = normal, -2 no conectó, -5 se desconectó...).</summary>
public readonly record struct StreamEvent(StreamEventKind Kind, int Code, DateTime At)
{
    public static string DescribeStopCode(int code) => code switch
    {
        0 => "terminó normal",
        -1 => "la dirección del servidor no es válida",
        -2 => "no se pudo conectar al servidor",
        -3 => "el servidor rechazó la transmisión (¿clave o canal?)",
        -4 => "error en la salida",
        -5 => "se perdió la conexión",
        -6 => "el servidor no acepta este formato",
        -8 => "el codificador falló",
        _ => $"código {code}",
    };
}

/// <summary>Transmisión RTMP: codificador de video (NVENC, AMF, QSV o x264) + AAC, servicio rtmp_custom y salida rtmp_output.</summary>
public sealed unsafe class ObsStream : IDisposable
{
    readonly ObsEngine _engine;
    IntPtr _output, _service, _venc, _aenc, _signals;
    int _dropMs = 2000;
    GCHandle _self;

    static readonly TlsTurn Turn = new(TimeSpan.FromSeconds(4));
    /// <summary>Un solo saludo RTMPS a la vez entre todas las salidas. Solo la prueba «tls-doble» lo apaga, para comparar.</summary>
    public static bool OneTlsAtATime { get; set; } = true;
    long _turn;
    int _stops;
    /// <summary>El último Start no salió porque se pidió parar mientras esperaba su turno (no es una falla).</summary>
    public bool Cancelled { get; private set; }

    /// <summary>Avisos de libobs (llegan desde sus hilos); la interfaz los saca con TryDequeue.</summary>
    public ConcurrentQueue<StreamEvent> Events { get; } = new();
    public string EncoderId { get; private set; } = "";
    /// <summary>El que se escogió primero (si <see cref="FellBack"/>, el que falló).</summary>
    public string RequestedEncoderId { get; private set; } = "";
    /// <summary>El de la tarjeta no arrancó y esta salida va con x264.</summary>
    public bool FellBack { get; private set; }
    /// <summary>Por qué no arrancó el de la tarjeta (si <see cref="FellBack"/>).</summary>
    public string? FallbackReason { get; private set; }
    public string? LastError { get; private set; }

    public ObsStream(ObsEngine engine) { _engine = engine; }

    public bool IsActive => GetStats().Active;

    /// <summary>
    /// Arranca la transmisión. Si el codificador de la tarjeta (NVIDIA, AMD o Intel) no arranca, prueba una vez con x264,
    /// solo para esta salida (<see cref="FellBack"/> y <see cref="FallbackReason"/> dicen qué pasó).
    /// </summary>
    public bool Start(StreamRequest req) => InTurn(req, () =>
    {
        FellBack = false;
        FallbackReason = null;
        var chain = EncoderChoice.Chain(_engine.EncoderTypes, req.EncoderPreference, req.ForceEncoderId);
        RequestedEncoderId = chain[0];
        for (int i = 0; i < chain.Count; i++)
        {
            if (StartCore(req, chain[i])) { FellBack = i > 0; return true; }
            if (i + 1 >= chain.Count) break;
            FallbackReason = LastError;
            ObsEngine.Emit(ObsLogLevel.Warning, $"[salida{req.Tag}] {chain[i]} ({EncoderChoice.Vendor(chain[i])}) no arrancó ({LastError}); pruebo con {chain[i + 1]}");
            ReleaseAll();
        }
        return false;
    });

    /// <summary>
    /// Para lo que hubiera y corre <paramref name="start"/> en el hilo del motor. Si va por RTMPS espera antes su turno (fuera
    /// del hilo del motor, que sigue atendiendo a las demás salidas) y lo suelta al conectar, al fallar o al parar.
    /// </summary>
    bool InTurn(StreamRequest req, Func<bool> start)
    {
        Cancelled = false;
        int stops = Volatile.Read(ref _stops);
        bool Stopped() => Volatile.Read(ref _stops) != stops;
        long turn = 0;
        if (OneTlsAtATime && !_engine.IsOnEngineThread && req.Server.StartsWith("rtmps://", StringComparison.OrdinalIgnoreCase))
        {
            // Si su intento anterior sigue conectando, se para primero (y ahí suelta el turno): no se espera a sí misma.
            if (Interlocked.Read(ref _turn) != 0) _engine.Invoke(StopCore);
            turn = Turn.Take(Stopped);
        }
        try
        {
            return _engine.Invoke(() =>
            {
                Cancelled = Stopped();
                if (Cancelled) { Turn.Release(turn); LastError = "se paró antes de conectar"; return false; }
                StopCore();
                Interlocked.Exchange(ref _turn, turn);
                bool ok = false;
                try { ok = start(); }
                finally { if (!ok) ReleaseTurn(); }
                return ok;
            });
        }
        catch { Turn.Release(turn); throw; }
    }

    void ReleaseTurn() => Turn.Release(Interlocked.Exchange(ref _turn, 0));

    bool StartCore(StreamRequest req, string encoderId)
    {
        EncoderId = encoderId;
        LastError = null;
        _adaptive = null;
        _videoKbps = req.VideoBitrateKbps; _audioKbps = req.AudioBitrateKbps;

        var vs = EncoderChoice.StreamSettings(encoderId, req.VideoBitrateKbps, req.X264Preset);
        IntPtr vd = vs.ToData();
        string tag = req.Tag ?? "";
        _venc = obs_video_encoder_create(encoderId, "sp4-video" + tag, vd, IntPtr.Zero);
        obs_data_release(vd);

        IntPtr ad = new ObsSettings { ["bitrate"] = req.AudioBitrateKbps }.ToData();
        _aenc = obs_audio_encoder_create("ffmpeg_aac", "sp4-audio" + tag, ad, 0, IntPtr.Zero);
        obs_data_release(ad);
        if (_venc == IntPtr.Zero || _aenc == IntPtr.Zero)
        {
            LastError = $"no se pudo crear el codificador ({(_venc == IntPtr.Zero ? encoderId : "AAC")})";
            return false;
        }
        IntPtr video = req.Canvas == null ? obs_get_video() : req.Canvas.Video;
        if (video == IntPtr.Zero) { LastError = "el lienzo no tiene video"; return false; }
        obs_encoder_set_video(_venc, video);
        obs_encoder_set_audio(_aenc, obs_get_audio());
        return StartOutput(req, shared: false);
    }

    /// <summary>
    /// «Varias plataformas a la vez»: sale con los codificadores de <paramref name="source"/> (otra salida ya arrancada del
    /// mismo lienzo), sin codificar otra vez. Toma sus propias referencias (obs_encoder_get_ref) y las suelta al parar, así
    /// que si la otra salida para, esta sigue. No hay respaldo a x264 aquí: el codificador es del grupo y lo cambia la
    /// principal; si falla en vivo, esta salida se para con −8 y se vuelve a enganchar al nuevo.
    /// </summary>
    public bool StartShared(StreamRequest req, ObsStream source) => InTurn(req, () =>
    {
        FellBack = false;
        FallbackReason = null;
        LastError = null;
        if (ReferenceEquals(source, this) || !source.TryShareEncoders(out var v, out var a))
        {
            LastError = "no hay una transmisión con codificador para compartir";
            return false;
        }
        _venc = v; _aenc = a;
        _adaptive = null; _videoKbps = 0; // el codificador es de la otra: esta no le cambia la calidad
        EncoderId = RequestedEncoderId = source.EncoderId;
        if (StartOutput(req, shared: true)) return true;
        ReleaseAll();
        return false;
    });

    bool StartOutput(StreamRequest req, bool shared)
    {
        string tag = req.Tag ?? "";
        string encoderId = EncoderId;
        IntPtr sd = new ObsSettings { ["server"] = req.Server, ["key"] = req.StreamKey }.ToData();
        _service = obs_service_create("rtmp_custom", "sp4-servicio" + tag, sd, IntPtr.Zero);
        obs_data_release(sd);

        // OBS bota cuadros cuando el búfer de envío pasa de 700 ms (900 los P). En conexiones de casa un tropiezo de
        // 1–2 s es normal: con 2 s / 2.5 s de margen se aguanta y se pone al día después, como hacía Streamer Pro 3
        // (FFmpeg nunca botaba cuadros).
        int dropMs = req.DropThresholdMs ?? 2000;
        _dropMs = dropMs;
        var os = new ObsSettings { ["drop_threshold_ms"] = dropMs, ["pframe_drop_threshold_ms"] = dropMs + 500 };
        IntPtr od = os.ToData();
        _output = obs_output_create("rtmp_output", "sp4-salida" + tag, od, IntPtr.Zero);
        obs_data_release(od);
        if (_service == IntPtr.Zero || _output == IntPtr.Zero) { LastError = "no se pudo crear la salida RTMP"; return false; }
        obs_output_set_video_encoder(_output, _venc);
        obs_output_set_audio_encoder(_output, _aenc, 0);
        obs_output_set_service(_output, _service);
        obs_output_set_reconnect_settings(_output, req.Reconnect ? req.ReconnectRetries : 0, req.ReconnectDelaySec);
        ConnectSignals();
        // Solo H.264, que es lo que H264Priority entiende. Se va con la salida.
        if (Marshal.PtrToStringUTF8(obs_encoder_get_codec(_venc)) == "h264")
            unsafe { obs_output_add_packet_callback(_output, &OnPacket, IntPtr.Zero); }

        ObsEngine.Emit(ObsLogLevel.Info, $"[salida{tag}] conectando{(req.Canvas == null ? "" : $" ({req.Canvas.Width}x{req.Canvas.Height})")} con {encoderId}{(shared ? " (compartido: sin otro codificado)" : "")} a {req.VideoBitrateKbps} kbps + AAC {req.AudioBitrateKbps} kbps, reconexión {(req.Reconnect ? $"{req.ReconnectRetries}×{req.ReconnectDelaySec}s" : "no")}");
        if (!obs_output_start(_output))
        {
            LastError = Str(obs_output_get_last_error(_output)) ?? "obs_output_start falló";
            return false;
        }
        return true;
    }

    public StreamStats GetStats()
    {
        if (_output == IntPtr.Zero) return default;
        // La salida se lee ya en el hilo del motor: mientras se esperaba el turno, un reintento (Start) pudo soltar la de
        // antes y poner otra. Con la de antes, libobs leía memoria liberada y la app se cerraba de golpe.
        return _engine.Invoke(() =>
        {
            var o = _output;
            return o == IntPtr.Zero ? default : new StreamStats(
                obs_output_active(o), obs_output_reconnecting(o), obs_output_get_total_bytes(o),
                obs_output_get_total_frames(o), obs_output_get_frames_dropped(o), obs_output_get_connect_time_ms(o),
                obs_output_get_congestion(o));
        });
    }

    /// <summary>
    /// Referencias propias a los codificadores de esta transmisión (la grabación del mismo lienzo los reusa: un solo
    /// codificado). Quien las recibe las suelta con obs_encoder_release; si la transmisión para, siguen vivos para él.
    /// </summary>
    internal bool TryShareEncoders(out IntPtr video, out IntPtr audio)
    {
        video = audio = IntPtr.Zero;
        // También mientras conecta: el codificador ya existe y la grabación lo arranca si hace falta.
        if (_output == IntPtr.Zero || _venc == IntPtr.Zero || _aenc == IntPtr.Zero) return false;
        video = obs_encoder_get_ref(_venc);
        audio = obs_encoder_get_ref(_aenc);
        if (video != IntPtr.Zero && audio != IntPtr.Zero) return true;
        if (video != IntPtr.Zero) obs_encoder_release(video);
        if (audio != IntPtr.Zero) obs_encoder_release(audio);
        video = audio = IntPtr.Zero;
        return false;
    }

    /// <summary>
    /// Cola de envío y bitrate actual del codificador (el bitrate dinámico de libobs lo cambia sin avisar por señal).
    /// La cola en ms es congestión × umbral de botar cuadros (rtmp-stream.c:1786).
    /// </summary>
    public StreamNetStats GetNetStats()
    {
        if (_output == IntPtr.Zero) return default;
        return _engine.Invoke(() =>
        {
            if (_output == IntPtr.Zero) return default(StreamNetStats);
            float c = obs_output_get_congestion(_output);
            int kbps = 0;
            if (_venc != IntPtr.Zero)
            {
                IntPtr d = obs_encoder_get_settings(_venc);
                if (d != IntPtr.Zero) { kbps = (int)obs_data_get_int(d, "bitrate"); obs_data_release(d); }
            }
            return new StreamNetStats(c, c * _dropMs, kbps);
        });
    }

    AdaptiveBitrate? _adaptive;
    bool _noDynamicLogged;
    int _videoKbps, _audioKbps, _adaptDropped;
    ulong _adaptBytes;
    double _adaptAt;

    /// <summary>
    /// Un segundo de «bajar la calidad si el internet se traba» (<see cref="AdaptiveBitrate"/>). Devuelve los kbps si está
    /// bajada, o 0 si va a la de siempre. Con <paramref name="on"/> en falso devuelve el bitrate a su sitio.
    /// Solo para la salida dueña del codificador, no para las que lo comparten.
    /// </summary>
    public int Adapt(bool on, double now, StreamStats s)
    {
        if (!on && _adaptive == null) return 0;
        return _engine.Invoke(() =>
        {
            if (_output == IntPtr.Zero || _venc == IntPtr.Zero || _videoKbps <= 0) return 0;
            if (!on)
            {
                // Con la salida cayéndose el codificador puede estar cerrándose: se deja para la próxima vuelta o para el final.
                if (_adaptive!.Lowered && (!obs_output_active(_output) || obs_output_reconnecting(_output))) return _adaptive.Current;
                RestoreBitrate();
                return 0;
            }
            if (_adaptive == null)
            {
                // Lo mismo que mira OBS (rtmp-stream.c, init_connect): sin esto el ajuste cambia pero el video sigue igual.
                if ((obs_encoder_get_caps(_venc) & EncoderCapDynBitrate) == 0)
                {
                    if (!_noDynamicLogged) ObsEngine.Emit(ObsLogLevel.Info, $"[salida] {EncoderId} no cambia de calidad en vivo: la calidad automática no se usa");
                    _noDynamicLogged = true;
                    return 0;
                }
                _adaptive = new AdaptiveBitrate(_videoKbps, _audioKbps);
                (_adaptBytes, _adaptDropped, _adaptAt) = (s.TotalBytes, s.DroppedFrames, now);
                return 0;
            }
            double dt = now - _adaptAt;
            if (dt < 0.5) return _adaptive.Lowered ? _adaptive.Current : 0;
            // Conectando otra vez: los contadores empiezan de cero y la cola no dice nada.
            bool measurable = s.Active && !s.Reconnecting && s.TotalBytes >= _adaptBytes && s.DroppedFrames >= _adaptDropped && dt < 5;
            double sent = measurable ? (s.TotalBytes - _adaptBytes) * 8 / 1000.0 / dt : 0;
            int dropped = measurable ? s.DroppedFrames - _adaptDropped : 0;
            (_adaptBytes, _adaptDropped, _adaptAt) = (s.TotalBytes, s.DroppedFrames, now);
            if (!measurable) _adaptive.Interrupted();
            else
            {
                double queue = obs_output_get_congestion(_output) * _dropMs;
                if (_adaptive.Step(now, queue, sent, dropped) is { } kbps)
                {
                    SetBitrate(kbps);
                    ObsEngine.Emit(ObsLogLevel.Info, $"[salida] calidad a {kbps} kbps (cola {queue:0} ms, salieron {sent:0} kbps, {dropped} perdidos)");
                }
            }
            return _adaptive.Lowered ? _adaptive.Current : 0;
        });
    }

    void SetBitrate(int kbps)
    {
        IntPtr d = new ObsSettings { ["bitrate"] = kbps }.ToData();
        obs_encoder_update(_venc, d);
        obs_data_release(d);
    }

    /// <summary>La grabación puede seguir con este mismo codificador después de parar: se le devuelve su calidad.</summary>
    void RestoreBitrate()
    {
        if (_adaptive is { Lowered: true } && _venc != IntPtr.Zero) SetBitrate(_videoKbps);
        _adaptive = null;
    }

    /// <summary>Error que dejó libobs cuando la salida se cayó sola.</summary>
    public string? ReadLastError() => _output == IntPtr.Zero ? LastError : _engine.Invoke(() => _output == IntPtr.Zero ? LastError : Str(obs_output_get_last_error(_output)) ?? LastError);

    /// <summary>Para la transmisión y espera (hasta 6 s) a que libobs vacíe y cierre.</summary>
    public void Stop()
    {
        Interlocked.Increment(ref _stops); // un Start que esté esperando su turno ya no arranca
        _engine.InvokeIfAlive(StopCore);
    }

    void StopCore()
    {
        if (_output != IntPtr.Zero)
        {
            // También si aún está conectando: obs_output_stop no hace daño si no está activa.
            obs_output_stop(_output);
            for (int i = 0; i < 60 && obs_output_active(_output); i++) Thread.Sleep(100);
        }
        ReleaseAll();
        // Al final: ReleaseAll espera a que la conexión y sus avisos terminen; ya no queda un saludo a medias de esta salida.
        ReleaseTurn();
    }

    // ---- señales: un callback estático por señal; el GCHandle lleva a este objeto ----

    void ConnectSignals()
    {
        if (!_self.IsAllocated) _self = GCHandle.Alloc(this);
        _signals = obs_output_get_signal_handler(_output);
        if (_signals == IntPtr.Zero) return;
        IntPtr me = GCHandle.ToIntPtr(_self);
        signal_handler_connect(_signals, "start", &OnStart, me);
        signal_handler_connect(_signals, "stop", &OnStop, me);
        signal_handler_connect(_signals, "reconnect", &OnReconnect, me);
        signal_handler_connect(_signals, "reconnect_success", &OnReconnected, me);
    }

    void DisconnectSignals()
    {
        if (_signals == IntPtr.Zero || !_self.IsAllocated) return;
        IntPtr me = GCHandle.ToIntPtr(_self);
        signal_handler_disconnect(_signals, "start", &OnStart, me);
        signal_handler_disconnect(_signals, "stop", &OnStop, me);
        signal_handler_disconnect(_signals, "reconnect", &OnReconnect, me);
        signal_handler_disconnect(_signals, "reconnect_success", &OnReconnected, me);
        _signals = IntPtr.Zero;
    }

    static void Push(IntPtr param, StreamEventKind kind, int code)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is not ObsStream s) return;
            if (kind is StreamEventKind.Started or StreamEventKind.Stopped) s.ReleaseTurn(); // conectó o falló: que siga la otra
            s.Events.Enqueue(new StreamEvent(kind, code, DateTime.Now));
        }
        catch { }
    }

    /// <summary>
    /// Deja que libobs pueda botar los cuadros que no son clave (<see cref="H264Priority"/>). Los datos pueden ser también de
    /// la grabación o de otro destino: el cambio no se nota en la imagen y hacerlo dos veces da lo mismo.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static unsafe void OnPacket(IntPtr output, EncoderPacket* p, IntPtr time, IntPtr param)
    {
        const int Video = 1; // OBS_ENCODER_VIDEO
        if (p == null || p->Type != Video || p->Keyframe != 0 || p->Data == null || p->Size > int.MaxValue) return;
        if (!H264Priority.Relax(new Span<byte>(p->Data, (int)p->Size))) return;
        p->Priority = Math.Min(p->Priority, 2);
        p->DropPriority = Math.Min(p->DropPriority, 2);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnStart(IntPtr param, IntPtr cd) => Push(param, StreamEventKind.Started, 0);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnStop(IntPtr param, IntPtr cd)
    {
        long code = 0;
        if (cd != IntPtr.Zero) calldata_get_data(cd, "code", &code, (nuint)sizeof(long));
        Push(param, StreamEventKind.Stopped, (int)code);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnReconnect(IntPtr param, IntPtr cd) => Push(param, StreamEventKind.Reconnecting, 0);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnReconnected(IntPtr param, IntPtr cd) => Push(param, StreamEventKind.Reconnected, 0);

    void ReleaseAll()
    {
        DisconnectSignals();
        if (_output != IntPtr.Zero) { obs_output_release(_output); _output = IntPtr.Zero; }
        RestoreBitrate(); // ya sin la salida: nadie está cerrando el codificador mientras se cambia
        if (_service != IntPtr.Zero) { obs_service_release(_service); _service = IntPtr.Zero; }
        if (_venc != IntPtr.Zero) { obs_encoder_release(_venc); _venc = IntPtr.Zero; }
        if (_aenc != IntPtr.Zero) { obs_encoder_release(_aenc); _aenc = IntPtr.Zero; }
    }

    public void Dispose()
    {
        Stop();
        if (_self.IsAllocated) _self.Free();
    }
}
