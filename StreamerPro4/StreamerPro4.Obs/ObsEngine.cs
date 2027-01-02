using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Resolución del lienzo y de la salida, y cuadros por segundo.</summary>
public sealed record VideoSettings(int Width = 1920, int Height = 1080, int Fps = 30)
{
    public int OutputWidth { get; init; } = Width;
    public int OutputHeight { get; init; } = Height;
}

/// <summary>Nivel de un mensaje del registro de libobs (util/base.h).</summary>
public enum ObsLogLevel { Error = 100, Warning = 200, Info = 300, Debug = 400 }

/// <summary>
/// El motor: libobs vive en su propio hilo MTA (la interfaz WPF es STA). Todo lo que cambia el estado de libobs
/// pasa por la cola de ese hilo con <see cref="Invoke{T}"/> o <see cref="InvokeAsync{T}"/>.
/// La vista previa y los medidores de audio llegan por callbacks desde hilos de libobs (gráficos y audio).
/// </summary>
public sealed unsafe class ObsEngine : IDisposable
{
    /// <summary>Módulos de OBS que Streamer Pro necesita (en OBS 33 viven en core\&lt;módulo&gt;\).</summary>
    public static readonly string[] Modules =
    {
        // De primero: al cargar lanza un ayudante de OBS (get-graphics-offsets) que tarda 0.8 s o más, y la primera fuente
        // Juego lo espera. Así corre mientras se cargan los demás.
        "win-capture",    // monitor_capture, window_capture, game_capture
        "image-source",   // color_source, imagen
        "obs-ffmpeg",     // ffmpeg_source, ffmpeg_aac, AMF
        "obs-filters",    // compressor_filter (bajar el juego al hablar), noise_suppress_filter_v2 (RNNoise)
        "obs-x264",       // obs_x264
        "obs-nvenc",      // NVENC
        "obs-qsv11",      // Intel QuickSync
        "obs-outputs",    // rtmp_output
        "rtmp-services",  // rtmp_custom
        "win-wasapi",     // audio del sistema y micrófono
        "win-dshow",      // cámaras (dshow_input)
    };

    readonly BlockingCollection<Action> _queue = new();
    readonly Thread _thread;
    readonly string _obsRoot;
    IntPtr _graphicsModule;
    bool _started, _disposed;
    /// <summary>libobs ya se apagó. Solo se toca en el hilo del motor.</summary>
    bool _down;

    // El lienzo actual, para el callback de la vista previa (hilo de gráficos).
    internal static volatile int CanvasWidth = 1920, CanvasHeight = 1080;
    /// <summary>Tamaño del lienzo (píxeles de la transmisión).</summary>
    public static (int W, int H) Canvas => (CanvasWidth, CanvasHeight);

    /// <summary>Mensajes del registro de libobs (cualquier hilo).</summary>
    public static event Action<ObsLogLevel, string>? Log;

    public string ObsRoot => _obsRoot;
    public string BinDir => Path.Combine(_obsRoot, "bin", "64bit");
    public string Version { get; private set; } = "";
    public VideoSettings Video { get; private set; } = new();
    public IReadOnlyList<string> SourceTypes { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> EncoderTypes { get; private set; } = Array.Empty<string>();
    /// <summary>Salidas que registró libobs (rtmp_output, mp4_output, replay_buffer...).</summary>
    public IReadOnlyList<string> OutputTypes { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<string> LoadedModules { get; private set; } = Array.Empty<string>();
    public bool IsStarted => _started;

    public ObsEngine(string obsRoot)
    {
        _obsRoot = Path.GetFullPath(obsRoot);
        _thread = new Thread(Loop) { IsBackground = true, Name = "libobs" };
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>Busca el runtime de OBS: carpeta «obs» junto a la app, o la propia carpeta si la app vive en bin\64bit.</summary>
    public static string? FindObsRoot(string appDir)
    {
        foreach (var candidate in new[] { Path.Combine(appDir, "obs"), Path.GetFullPath(Path.Combine(appDir, "..", "..")) })
            if (File.Exists(Path.Combine(candidate, "bin", "64bit", "obs.dll"))) return candidate;
        return null;
    }

    void Loop()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            try { work(); }
            catch (Exception ex) { Emit(ObsLogLevel.Error, $"[motor] {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    public bool IsOnEngineThread => Thread.CurrentThread == _thread;

    /// <summary>Corre en el hilo de libobs y espera el resultado.</summary>
    public T Invoke<T>(Func<T> f)
    {
        if (IsOnEngineThread) return f();
        return InvokeAsync(f).GetAwaiter().GetResult();
    }

    public void Invoke(Action a) => Invoke(() => { a(); return true; });

    /// <summary>Para soltar recursos: si el motor ya se apagó no hace nada (libobs ya liberó todo).</summary>
    internal void InvokeIfAlive(Action a)
    {
        if (_disposed) return;
        // Se mira otra vez dentro del hilo: pudo quedar en la cola mientras Shutdown apagaba libobs.
        try { Invoke(() => { if (!_down) a(); }); } catch (ObjectDisposedException) { }
    }

    public Task<T> InvokeAsync<T>(Func<T> f)
    {
        if (IsOnEngineThread) return Task.FromResult(f());
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _queue.Add(() =>
            {
                try { tcs.SetResult(f()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
        }
        catch (InvalidOperationException) { tcs.SetException(new ObjectDisposedException(nameof(ObsEngine))); }
        return tcs.Task;
    }

    public Task InvokeAsync(Action a) => InvokeAsync(() => { a(); return true; });

    // ------------------------------------------------------------------ arranque

    static int _resolverSet;

    /// <summary>Dónde está el Visual C++ de Windows. Solo la prueba automática lo cambia, para simular uno dañado.</summary>
    public static string WindowsRuntimeDir { get; set; } = Environment.SystemDirectory;

    /// <summary>Arranca libobs con D3D11, el audio a 48 kHz estéreo y carga los módulos.</summary>
    public Task StartAsync(VideoSettings video) => InvokeAsync(() => Start(video));

    void Start(VideoSettings video)
    {
        if (_started) return;
        // Una DLL dañada no debe abrir la ventana «Bad Image» de Windows: el error lo dice la app.
        Win32.SetThreadErrorMode(Win32.SEM_FAILCRITICALERRORS, out uint before);
        try { StartCore(video); }
        finally { Win32.SetThreadErrorMode(before, out _); }
    }

    void StartCore(VideoSettings video)
    {
        string bin = BinDir;
        if (!File.Exists(Path.Combine(bin, "obs.dll")))
            throw new FileNotFoundException($"No encuentro el motor de OBS en {bin}\\obs.dll");

        // libobs busca data\libobs y sus DLL (libobs-d3d11, libobs-winrt) relativo a la carpeta actual y al PATH de DLL.
        Directory.SetCurrentDirectory(bin);
        Win32.SetDllDirectoryW(bin);
        Win32.AddDllDirectory(bin);
        if (Interlocked.Exchange(ref _resolverSet, 1) == 0)
            NativeLibrary.SetDllImportResolver(typeof(ObsEngine).Assembly, (lib, _, _) =>
                lib == Lib ? NativeLibrary.Load(Path.Combine(bin, "obs.dll")) : IntPtr.Zero);

        string runtime = VcRuntime.Load(AppContext.BaseDirectory, WindowsRuntimeDir) ?? throw new VcRuntimeException();
        Emit(ObsLogLevel.Info, $"[motor] Visual C++ {VcRuntime.SetVersion(runtime)} desde {runtime}");
        base_set_log_handler(&LogHandler, IntPtr.Zero);
        Version = Str(obs_get_version_string()) ?? "?";
        Emit(ObsLogLevel.Info, $"[motor] libobs {Version} desde {_obsRoot}");

        int queue = AudioQueue.Start();
        if (queue < 0) Emit(ObsLogLevel.Warning, $"[motor] la cola de audio de Windows no prendió (0x{queue:X8})");
        if (!obs_startup("es-ES", IntPtr.Zero, IntPtr.Zero)) throw new InvalidOperationException("obs_startup falló");
        obs_add_data_path(Path.Combine(_obsRoot, "data", "libobs").Replace('\\', '/') + "/");

        var oai = new obs_audio_info { samples_per_sec = 48000, speakers = 2 };
        if (!obs_reset_audio(ref oai)) throw new InvalidOperationException("obs_reset_audio falló");

        _graphicsModule = Marshal.StringToCoTaskMemUTF8("libobs-d3d11");
        int rv = ResetVideoCore(video);
        if (rv != OBS_VIDEO_SUCCESS)
            throw new InvalidOperationException($"obs_reset_video(D3D11) = {rv} (-1 falló, -2 no soportado, -3 parámetro, -5 falta el módulo)");

        var loaded = new List<string>();
        foreach (var m in Modules)
        {
            var (dll, data) = ModulePaths(m);
            if (dll == null) { Emit(ObsLogLevel.Warning, $"[motor] módulo {m}: no está en el paquete"); continue; }
            int code = obs_open_module(out IntPtr mod, dll, data!);
            bool ok = code == 0 && obs_init_module(mod);
            Emit(ok ? ObsLogLevel.Info : ObsLogLevel.Warning, $"[motor] módulo {m}: {(ok ? "cargado" : $"falló (open={code})")}");
            if (ok) loaded.Add(m);
        }
        obs_post_load_modules();
        LoadedModules = loaded;
        try { ObsStyleFilter.Register(); }
        catch (Exception ex) { Emit(ObsLogLevel.Warning, $"[estilo] no se pudo registrar el filtro: {ex.Message}"); }
        try { ObsMirror.Register(); }
        catch (Exception ex) { Emit(ObsLogLevel.Warning, $"[espejo] no se pudo registrar: {ex.Message}"); }
        try { ObsOverlay.Register(); }
        catch (Exception ex) { Emit(ObsLogLevel.Warning, $"[anuncio] no se pudo registrar: {ex.Message}"); }
        try { ObsPanel.Register(); } catch (Exception ex) { Emit(ObsLogLevel.Error, "[panel] no se pudo registrar: " + ex.Message); }
        try { ObsTitle.Register(); } catch (Exception ex) { Emit(ObsLogLevel.Error, "[titulo] no se pudo registrar: " + ex.Message); }
        try { ObsCameraAside.Register(); }
        catch (Exception ex) { Emit(ObsLogLevel.Warning, $"[cámara aparte] no se pudo registrar: {ex.Message}"); }
        try { ObsBackground.Register(); }
        catch (Exception ex) { Emit(ObsLogLevel.Warning, $"[fondo] no se pudo registrar: {ex.Message}"); }
        SourceTypes = EnumTypes(obs_enum_source_types);
        EncoderTypes = EnumTypes(obs_enum_encoder_types);
        Emit(ObsLogLevel.Info, "[motor] codificadores: " + string.Join(", ", EncoderTypes));
        OutputTypes = EnumTypes(obs_enum_output_types);
        Emit(ObsLogLevel.Info, "[motor] salidas: " + string.Join(", ", OutputTypes));
        _started = true;
    }

    bool? _vst;
    /// <summary>El módulo de los efectos VST3, la primera vez que hace falta: quien no los usa no lo paga.</summary>
    public bool LoadVstModule() => Invoke(() =>
    {
        if (_vst is { } known) return known;
        var (dll, data) = ModulePaths("sp-vst3");
        bool ok = dll != null && obs_open_module(out IntPtr mod, dll, data!) == 0 && obs_init_module(mod);
        Emit(ok ? ObsLogLevel.Info : ObsLogLevel.Warning, $"[motor] módulo sp-vst3: {(ok ? "cargado" : dll == null ? "no está en el paquete" : "falló")}");
        _vst = ok;
        return ok;
    });

    (string? dll, string? data) ModulePaths(string m)
    {
        // OBS 33: core\<m>\<m>.dll y core\<m>\data. Versiones anteriores: obs-plugins\64bit + data\obs-plugins\<m>.
        string a = Path.Combine(_obsRoot, "core", m, m + ".dll");
        if (File.Exists(a)) return (a.Replace('\\', '/'), Path.Combine(_obsRoot, "core", m, "data").Replace('\\', '/'));
        string b = Path.Combine(_obsRoot, "obs-plugins", "64bit", m + ".dll");
        if (File.Exists(b)) return (b.Replace('\\', '/'), Path.Combine(_obsRoot, "data", "obs-plugins", m).Replace('\\', '/'));
        return (null, null);
    }

    delegate bool EnumFn(nuint idx, out IntPtr id);
    static List<string> EnumTypes(EnumFn f)
    {
        var list = new List<string>();
        for (nuint i = 0; f(i, out IntPtr id); i++) list.Add(Str(id) ?? "?");
        return list;
    }

    /// <summary>Cambia lienzo y fps. Falla (false) si hay una transmisión activa.</summary>
    /// <summary>Nivel de blanco SDR que tiene libobs ahora (nits). 0 = vista previa negra en monitores HDR.</summary>
    public float SdrWhiteLevel() => Invoke(() => obs_get_video_sdr_white_level());

    public bool ResetVideo(VideoSettings video) => Invoke(() => ResetVideoCore(video) == OBS_VIDEO_SUCCESS);

    /// <summary>Los ajustes de video de libobs (NV12, Rec. 709, rango parcial, conversión en la tarjeta): los mismos para cada lienzo.</summary>
    internal obs_video_info VideoInfo(int baseW, int baseH, int outW, int outH, int fps) => new()
    {
        graphics_module = _graphicsModule,
        fps_num = (uint)fps, fps_den = 1,
        base_width = (uint)baseW, base_height = (uint)baseH,
        output_width = (uint)outW, output_height = (uint)outH,
        output_format = 2, adapter = 0, gpu_conversion = true, colorspace = 2, range = 1, scale_type = 2,
    };

    /// <summary>Valores de fábrica de OBS Studio (Ajustes → Avanzado → Video: «Nivel de blanco SDR» y «Pico nominal HDR»).</summary>
    public const float SdrWhiteNits = 300f, HdrPeakNits = 1000f;
    float _sdrWhite = SdrWhiteNits;

    /// <summary>
    /// El blanco SDR que usa Windows en la pantalla con HDR (Services/SdrWhite): así la captura HDR no sale ni oscura ni
    /// sobreexpuesta en la transmisión. Solo guarda un número; no cuesta nada por cuadro.
    /// </summary>
    public void SetSdrWhiteLevel(float nits) => Invoke(() =>
    {
        if (nits < 80f || nits > 480f || Math.Abs(nits - _sdrWhite) < 0.5f) return;
        _sdrWhite = nits;
        if (IsStarted) obs_set_video_levels(_sdrWhite, HdrPeakNits);
        Emit(ObsLogLevel.Info, $"[motor] blanco SDR de Windows: {nits:0} nits");
    });

    int ResetVideoCore(VideoSettings v)
    {
        var ovi = VideoInfo(v.Width, v.Height, v.OutputWidth, v.OutputHeight, v.Fps);
        var sw = Stopwatch.StartNew();
        int rv = obs_reset_video(ref ovi);
        Emit(ObsLogLevel.Info, $"[motor] video {v.Width}x{v.Height} → {v.OutputWidth}x{v.OutputHeight} @ {v.Fps} fps: {(rv == 0 ? "ok" : rv.ToString())} ({sw.ElapsedMilliseconds} ms)");
        if (rv == OBS_VIDEO_SUCCESS)
        {
            // Lo mismo que hace OBS Studio después de obs_reset_video (OBSBasic::ResetVideo, valores de fábrica 300 y 1000).
            // Sin esto el nivel de blanco queda en 0: en un monitor en HDR la vista previa se dibuja en scRGB multiplicando
            // por blanco/80 = 0 y TODO sale negro (PC de Adrián, AMD + HDR, beta 8). En SDR no cambia nada; costo cero.
            obs_set_video_levels(_sdrWhite, HdrPeakNits);
            Emit(ObsLogLevel.Info, $"[motor] niveles de video: blanco SDR {obs_get_video_sdr_white_level():0} nits, pico HDR {HdrPeakNits:0} nits");
            Video = v;
            CanvasWidth = v.Width;
            CanvasHeight = v.Height;
        }
        return rv;
    }

    /// <summary>Rendimiento del render: fps activos, cuadros con retraso y cuadros saltados del codificador.</summary>
    public RenderStats GetRenderStats() => Invoke(() =>
    {
        IntPtr video = obs_get_video();
        return new RenderStats(obs_get_active_fps(), obs_get_lagged_frames(), obs_get_total_frames(),
            video == IntPtr.Zero ? 0 : video_output_get_skipped_frames(video),
            video == IntPtr.Zero ? 0 : video_output_get_total_frames(video));
    });

    /// <summary>Tiempo promedio de un cuadro en el hilo de gráficos de libobs (ms), vista previa incluida.</summary>
    public double AverageFrameTimeMs() => Invoke(() => obs_get_average_frame_time_ns() / 1_000_000.0);

    /// <summary>
    /// Copia el último cuadro del lienzo (lo que sale al aire, sin la vista previa) a la memoria: RGBA, ancho × alto.
    /// Solo para pruebas y capturas: detiene un momento el hilo de gráficos. null si no hay cuadro.
    /// </summary>
    public (int W, int H, byte[] Rgba)? GrabCanvas() => Invoke(() =>
    {
        obs_enter_graphics();
        IntPtr surf = IntPtr.Zero;
        try
        {
            IntPtr tex = obs_get_main_texture();
            if (tex == IntPtr.Zero) return ((int, int, byte[])?)null;
            int fmt = gs_texture_get_color_format(tex); // OBS 33: el lienzo es BGRA (8 bits, sRGB)
            if (fmt is not (GS_RGBA or GS_BGRA or GS_BGRX)) return null;
            uint w = gs_texture_get_width(tex), h = gs_texture_get_height(tex);
            surf = gs_stagesurface_create(w, h, fmt);
            if (surf == IntPtr.Zero) return null;
            gs_stage_texture(surf, tex);
            byte* data; uint line;
            if (!gs_stagesurface_map(surf, &data, &line)) return null;
            var pixels = new byte[w * h * 4];
            try
            {
                fixed (byte* dst = pixels)
                    for (uint y = 0; y < h; y++) Buffer.MemoryCopy(data + y * line, dst + y * w * 4, w * 4, w * 4);
            }
            finally { gs_stagesurface_unmap(surf); }
            if (fmt != GS_RGBA)
                for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); // BGRA → RGBA
            return ((int)w, (int)h, pixels);
        }
        finally
        {
            if (surf != IntPtr.Zero) gs_stagesurface_destroy(surf);
            obs_leave_graphics();
        }
    });

    /// <summary>Lee una imagen (PNG, JPG, WebP fijo…) a la memoria, RGBA con alfa directo. null si no se pudo.</summary>
    public static (int W, int H, byte[] Rgba)? ReadImage(string path)
    {
        int format = 0, space = 0; uint cx = 0, cy = 0;
        byte* data;
        fixed (byte* p = System.Text.Encoding.UTF8.GetBytes(path + "\0")) data = gs_create_texture_file_data3(p, 0, &format, &cx, &cy, &space);
        if (data == null) return null;
        try
        {
            if (format is not (GS_RGBA or GS_BGRX or GS_BGRA) || cx == 0 || cy == 0) return null;
            var px = new byte[cx * cy * 4];
            Marshal.Copy((IntPtr)data, px, 0, px.Length);
            for (int i = 0; i < px.Length; i += 4)
            {
                if (format != GS_RGBA) (px[i], px[i + 2]) = (px[i + 2], px[i]);
                if (format == GS_BGRX) px[i + 3] = 255;
            }
            return ((int)cx, (int)cy, px);
        }
        finally { bfree(data); }
    }

    /// <summary>
    /// Una foto chiquita de una fuente (p. ej. 96 px de ancho), <b>sin</b> los filtros que se pasan (color y estilo): para
    /// las miniaturas de la galería de LUTs. Los filtros se apagan y se vuelven a prender dentro del candado de gráficos,
    /// así que ningún cuadro del stream ni de la vista previa sale sin ellos. null si la fuente todavía no da imagen.
    /// </summary>
    public (int W, int H, byte[] Rgba)? GrabSource(ObsSource source, int width, IEnumerable<ObsFilter>? bypass = null) => Invoke(() =>
    {
        if (!source.IsAlive) return ((int, int, byte[])?)null;
        uint sw = obs_source_get_base_width(source.Handle), sh = obs_source_get_base_height(source.Handle);
        if (sw == 0 || sh == 0) return null;
        int w = Math.Clamp(width, 8, (int)sw), h = Math.Max(2, (int)Math.Round(w * (double)sh / sw));
        var off = (bypass ?? Array.Empty<ObsFilter>()).Where(f => f.IsAlive).Select(f => f.Handle).ToList();
        var was = new List<bool>();
        return GrabCore(() =>
        {
            foreach (var f in off) { was.Add(obs_source_enabled(f)); obs_source_set_enabled(f, false); }
            try
            {
                gs_blend_state_push();
                gs_blend_function(GS_BLEND_ONE, GS_BLEND_ZERO);
                obs_source_video_render(source.Handle);
                gs_blend_state_pop();
            }
            finally { for (int i = 0; i < was.Count; i++) obs_source_set_enabled(off[i], was[i]); }
        }, w, h, sw, sh);
    });

    /// <summary>Dibuja un lienzo que no es el principal en una textura y la copia a la memoria (RGBA). En el hilo del motor.</summary>
    internal (int W, int H, byte[] Rgba)? GrabCore(Action render, int w, int h, float orthoW = 0, float orthoH = 0)
    {
        obs_enter_graphics();
        IntPtr tr = IntPtr.Zero, surf = IntPtr.Zero;
        try
        {
            tr = gs_texrender_create(GS_BGRA, 0);
            if (tr == IntPtr.Zero || !gs_texrender_begin(tr, (uint)w, (uint)h)) return null;
            float* black = stackalloc float[4] { 0, 0, 0, 1 };
            gs_clear(GS_CLEAR_COLOR, black, 0, 0);
            gs_ortho(0, orthoW > 0 ? orthoW : w, 0, orthoH > 0 ? orthoH : h, -100.0f, 100.0f);
            render();
            gs_texrender_end(tr);
            IntPtr tex = gs_texrender_get_texture(tr);
            if (tex == IntPtr.Zero) return null;
            surf = gs_stagesurface_create((uint)w, (uint)h, GS_BGRA);
            if (surf == IntPtr.Zero) return null;
            gs_stage_texture(surf, tex);
            byte* data; uint line;
            if (!gs_stagesurface_map(surf, &data, &line)) return null;
            var pixels = new byte[w * h * 4];
            try
            {
                fixed (byte* dst = pixels)
                    for (int y = 0; y < h; y++) Buffer.MemoryCopy(data + y * line, dst + y * w * 4, w * 4, w * 4);
            }
            finally { gs_stagesurface_unmap(surf); }
            for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]); // BGRA → RGBA
            return (w, h, pixels);
        }
        finally
        {
            if (surf != IntPtr.Zero) gs_stagesurface_destroy(surf);
            if (tr != IntPtr.Zero) gs_texrender_destroy(tr);
            obs_leave_graphics();
        }
    }

    /// <summary>Nombres de los codificadores que libobs tiene vivos (para comprobar que lo que no se usa no existe).</summary>
    public List<string> LiveEncoderNames() => Invoke(() =>
    {
        var list = new List<string>();
        var h = GCHandle.Alloc(list);
        try { obs_enum_encoders(&CollectEncoder, GCHandle.ToIntPtr(h)); }
        finally { h.Free(); }
        return list;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static byte CollectEncoder(IntPtr param, IntPtr encoder)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is List<string> l) l.Add(Str(obs_encoder_get_name(encoder)) ?? "?");
        }
        catch { }
        return 1;
    }

    /// <summary>
    /// Aparatos de salida para «Escuchar por» (obs_enum_audio_monitoring_devices): nombre completo e id de WASAPI.
    /// Sin aparatos (p. ej. el runner del CI) devuelve una lista vacía. No incluye «Predeterminado» (id «default»).
    /// </summary>
    public List<(string Name, string Id)> MonitoringDevices() => Invoke(() =>
    {
        var list = new List<(string, string)>();
        var h = GCHandle.Alloc(list);
        try { obs_enum_audio_monitoring_devices(&CollectMonitorDevice, GCHandle.ToIntPtr(h)); }
        finally { h.Free(); }
        return list;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static byte CollectMonitorDevice(IntPtr param, IntPtr name, IntPtr id)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is List<(string, string)> l) l.Add((Str(name) ?? "?", Str(id) ?? ""));
        }
        catch { }
        return 1;
    }

    /// <summary>Por dónde se oye «Escuchar» (obs_set_audio_monitoring_device). id «default» = el predeterminado de Windows.</summary>
    public bool SetMonitoringDevice(string name, string id) => Invoke(() => obs_set_audio_monitoring_device(name, id));

    /// <summary>El aparato de «Escuchar» que tiene libobs ahora (nombre, id).</summary>
    public (string Name, string Id) GetMonitoringDevice() => Invoke(() =>
    {
        obs_get_audio_monitoring_device(out IntPtr n, out IntPtr i);
        return (Str(n) ?? "", Str(i) ?? "");
    });

    /// <summary>¿Hay una salida que hable este protocolo? («RTMPS»: lo necesitan Kick y Facebook.)</summary>
    public bool SupportsProtocol(string protocol) => Invoke(() => obs_is_output_protocol_registered(protocol));

    /// <summary>Pone una fuente (o escena) en un canal de salida: 0 = programa, 1..5 = audio global.</summary>
    public void SetOutputSource(int channel, ObsSource? source) =>
        Invoke(() => obs_set_output_source((uint)channel, source?.Handle ?? IntPtr.Zero));

    /// <summary>¿Hay algo en ese canal del lienzo principal? (autotest: en «Vertical» el programa horizontal queda vacío)</summary>
    public bool HasOutputSource(int channel) => Invoke(() =>
    {
        IntPtr src = obs_get_output_source((uint)channel);
        if (src != IntPtr.Zero) obs_source_release(src);
        return src != IntPtr.Zero;
    });

    internal void SetOutputSourceRaw(int channel, IntPtr source) =>
        Invoke(() => obs_set_output_source((uint)channel, source));

    // ------------------------------------------------------------------ registro

    internal static void Emit(ObsLogLevel level, string text) => Log?.Invoke(level, text);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void LogHandler(int level, byte* fmt, IntPtr args, IntPtr param)
    {
        if (level >= (int)ObsLogLevel.Debug) return;
        try
        {
            byte* buf = stackalloc byte[4096];
            int n = Win32._vsnprintf(buf, 4095, fmt, args);
            if (n < 0 || n > 4095) n = 4095;
            buf[n] = 0;
            Emit((ObsLogLevel)level, Encoding.UTF8.GetString(buf, n));
        }
        catch { /* nunca lanzar hacia código nativo */ }
    }

    // ------------------------------------------------------------------ apagado

    /// <summary>Apaga libobs. Antes hay que soltar fuentes, escenas, salidas y la vista previa.</summary>
    public void Shutdown()
    {
        if (_disposed) return;
        try
        {
            Invoke(() =>
            {
                if (_started)
                {
                    for (uint ch = 0; ch < 64; ch++) obs_set_output_source(ch, IntPtr.Zero);
                    // Esperar a que libobs termine de destruir lo que ya se soltó (si no: «Double destroy»).
                    // Destruir una escena suelta sus fuentes, que se destruyen en otra vuelta: se repite hasta que no quede nada.
                    var sw = Stopwatch.StartNew();
                    List<string> left;
                    do
                    {
                        obs_wait_for_destroy_queue();
                        left = LiveSourceNames();
                        if (left.Count > 0) Thread.Sleep(50);
                    } while (left.Count > 0 && sw.ElapsedMilliseconds < 3000);
                    if (left.Count > 0) Emit(ObsLogLevel.Warning, "[motor] fuentes sin soltar al apagar: " + string.Join(", ", left));
                    _down = true;
                    obs_shutdown();
                    AudioQueue.Stop();
                    Emit(ObsLogLevel.Info, "[motor] libobs apagado");
                }
                _started = false;
                if (_graphicsModule != IntPtr.Zero) { Marshal.FreeCoTaskMem(_graphicsModule); _graphicsModule = IntPtr.Zero; }
            });
        }
        finally
        {
            _disposed = true;
            _queue.CompleteAdding();
            if (!IsOnEngineThread) _thread.Join(5000);
        }
    }

    public void Dispose() => Shutdown();

    /// <summary>Nombres de las fuentes y escenas públicas que libobs todavía tiene vivas.</summary>
    public static List<string> LiveSourceNames()
    {
        var list = new List<string>();
        var h = GCHandle.Alloc(list);
        try
        {
            obs_enum_sources(&CollectName, GCHandle.ToIntPtr(h));
            obs_enum_scenes(&CollectName, GCHandle.ToIntPtr(h));
        }
        finally { h.Free(); }
        return list;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static byte CollectName(IntPtr param, IntPtr source)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is List<string> l) l.Add(Str(obs_source_get_name(source)) ?? "?");
        }
        catch { }
        return 1;
    }
}

public readonly record struct RenderStats(double ActiveFps, uint LaggedFrames, uint TotalRendered, uint SkippedFrames, uint TotalEncoded);
