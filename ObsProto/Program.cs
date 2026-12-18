// ObsProto: prueba mínima de Streamer Pro sobre libobs.
// Arranca libobs (D3D11), carga solo los módulos necesarios, crea una fuente,
// codifica con x264 + AAC y transmite por RTMP durante N segundos.
//
// Uso (desde la carpeta bin\64bit del OBS portable, o con --obs):
//   ObsProto.exe --obs C:\obs --server rtmp://media.corillo.live/pruebas --name obs-prueba
//                [--seconds 60] [--source video|color|monitor|game] [--video archivo.mp4]
//                [--window "Titulo:Clase:juego.exe"] [--encoder obs_x264] [--probe-monitor]
// La clave va por la variable de entorno CORILLO_PRUEBAS_KEY (nunca por argumento ni en el registro).
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using static ObsProto.Obs;

namespace ObsProto;

internal static unsafe class Program
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static int logErrors;

    static void Say(string msg) => Console.WriteLine($"[proto {Clock.Elapsed.TotalSeconds,6:0.0}s] {msg}");

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void LogHandler(int level, byte* fmt, IntPtr args, IntPtr param)
    {
        if (level >= 400) return; // LOG_DEBUG
        byte* buf = stackalloc byte[4096];
        int n = Win32._vsnprintf(buf, 4095, fmt, args);
        if (n < 0) n = 4095;
        buf[n] = 0;
        string text = Encoding.UTF8.GetString(buf, n);
        string tag = level <= 100 ? "ERROR" : level <= 200 ? "WARN " : "info ";
        if (level <= 100) Interlocked.Increment(ref logErrors);
        Console.WriteLine($"[obs {tag}] {text}");
    }

    static string Arg(string[] a, string name, string def)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
    }

    delegate bool EnumFn(nuint idx, out IntPtr id);

    static List<string> Types(EnumFn f)
    {
        var list = new List<string>();
        for (nuint i = 0; f(i, out IntPtr id); i++) list.Add(Str(id) ?? "?");
        return list;
    }

    static int Main(string[] args)
    {
        string exeDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        string obsRoot = Path.GetFullPath(Arg(args, "--obs", Path.Combine(exeDir, "..", "..")));
        string binDir = Path.Combine(obsRoot, "bin", "64bit");
        string server = Arg(args, "--server", "rtmp://media.corillo.live/pruebas");
        string name = Arg(args, "--name", "obs-prueba");
        int seconds = int.Parse(Arg(args, "--seconds", "60"));
        string sourceKind = Arg(args, "--source", "video");
        string videoFile = Arg(args, "--video", "");
        string encoderId = Arg(args, "--encoder", "obs_x264");
        string window = Arg(args, "--window", "");
        bool probeMonitor = args.Contains("--probe-monitor");
        int monitorIdx = int.Parse(Arg(args, "--monitor", "0"));
        int captureMethod = int.Parse(Arg(args, "--method", "0")); // 0 auto, 1 DXGI, 2 WGC
        // Lienzo por defecto 1080p: cualquier monitor o juego se reescala a 1920x1080 (decisión de Marcos, 17-dic).
        uint outW = uint.Parse(Arg(args, "--width", "1920"));
        uint outH = uint.Parse(Arg(args, "--height", "1080"));
        int bitrate = int.Parse(Arg(args, "--bitrate", "6000"));
        string secret = Environment.GetEnvironmentVariable("CORILLO_PRUEBAS_KEY") ?? "";

        bool dpi = Win32.SetProcessDpiAwarenessContext(new IntPtr(-4));
        Say($"OBS en {obsRoot}");
        Say($"DPI per-monitor v2: {(dpi ? "sí" : $"no (error {Marshal.GetLastWin32Error()})")}");
        if (!File.Exists(Path.Combine(binDir, "obs.dll"))) { Say("No encuentro bin\\64bit\\obs.dll"); return 2; }

        // libobs busca data\libobs y core\<módulo> relativo a la carpeta actual (como obs64.exe).
        Directory.SetCurrentDirectory(binDir);
        Win32.SetDllDirectoryW(binDir);
        Win32.AddDllDirectory(binDir);
        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (lib, _, _) =>
            lib == "obs" ? NativeLibrary.Load(Path.Combine(binDir, "obs.dll")) : IntPtr.Zero);

        base_set_log_handler(&LogHandler, IntPtr.Zero);
        Say($"libobs {Str(obs_get_version_string())}");

        if (!obs_startup("es-ES", IntPtr.Zero, IntPtr.Zero)) { Say("obs_startup falló"); return 3; }
        obs_add_data_path(Path.Combine(obsRoot, "data", "libobs").Replace('\\', '/') + "/");

        var oai = new obs_audio_info { samples_per_sec = 48000, speakers = 2 };
        if (!obs_reset_audio(ref oai)) { Say("obs_reset_audio falló"); return 4; }

        IntPtr gfx = Marshal.StringToCoTaskMemUTF8("libobs-d3d11");
        var ovi = new obs_video_info
        {
            graphics_module = gfx, fps_num = 30, fps_den = 1,
            base_width = outW, base_height = outH, output_width = outW, output_height = outH,
            output_format = 2, adapter = 0, gpu_conversion = true, colorspace = 2, range = 1, scale_type = 2,
        };
        var t0 = Clock.Elapsed;
        int rv = obs_reset_video(ref ovi);
        Say($"obs_reset_video(libobs-d3d11) = {rv} ({(Clock.Elapsed - t0).TotalMilliseconds:0} ms)");
        if (rv != OBS_VIDEO_SUCCESS)
        {
            Say("D3D11 no inició. Códigos: -1 FAIL, -2 NOT_SUPPORTED, -3 INVALID_PARAM, -4 ACTIVE, -5 MODULE_NOT_FOUND");
            return 5;
        }

        // Solo los módulos que Streamer Pro necesitaría (en OBS 33 viven en core\<módulo>\).
        string[] modules = {
            "image-source",   // color_source, imagen
            "obs-ffmpeg",     // ffmpeg_source, ffmpeg_aac, AMF (texture-amf)
            "obs-x264",       // obs_x264
            "obs-nvenc",      // NVENC
            "obs-qsv11",      // Intel QuickSync
            "obs-outputs",    // rtmp_output
            "rtmp-services",  // rtmp_custom / rtmp_common
            "win-capture",    // monitor_capture, window_capture, game_capture
            "win-wasapi",     // audio del sistema y micrófono
        };
        foreach (var m in modules)
        {
            string dll = Path.Combine(obsRoot, "core", m, m + ".dll").Replace('\\', '/');
            string data = Path.Combine(obsRoot, "core", m, "data").Replace('\\', '/');
            int code = obs_open_module(out IntPtr mod, dll, data);
            bool ok = code == 0 && obs_init_module(mod);
            Say($"módulo {m,-14} open={code} init={(ok ? "ok" : "FALLÓ")}");
        }
        obs_post_load_modules();

        var sources = Types(obs_enum_source_types);
        var encoders = Types(obs_enum_encoder_types);
        Say("fuentes: " + string.Join(", ", sources));
        Say("codificadores: " + string.Join(", ", encoders));
        Say("salidas: " + string.Join(", ", Types(obs_enum_output_types)));
        Say("servicios: " + string.Join(", ", Types(obs_enum_service_types)));

        if (probeMonitor)
        {
            // ¿Hay pantalla que capturar? (en el runner de GitHub suele no haber escritorio real)
            IntPtr ms = obs_data_create();
            obs_data_set_int(ms, "method", 0); // auto (DXGI o WGC)
            IntPtr mon = obs_source_create("monitor_capture", "monitor", ms, IntPtr.Zero);
            obs_data_release(ms);
            obs_set_output_source(0, mon);
            Thread.Sleep(3000);
            Say($"monitor_capture: {(mon == IntPtr.Zero ? "no se creó" : $"{obs_source_get_width(mon)}x{obs_source_get_height(mon)}")}");
            obs_set_output_source(0, IntPtr.Zero);
            if (mon != IntPtr.Zero) obs_source_release(mon);
        }

        // Fuente principal
        IntPtr ss = obs_data_create();
        string srcId;
        switch (sourceKind)
        {
            case "color":
                srcId = "color_source_v3";
                obs_data_set_int(ss, "color", 0xFFD06020); // ABGR
                obs_data_set_int(ss, "width", (long)outW);
                obs_data_set_int(ss, "height", (long)outH);
                break;
            case "monitor":
                srcId = "monitor_capture";
                break;
            case "game":
                srcId = "game_capture";
                if (window == "") obs_data_set_string(ss, "capture_mode", "any_fullscreen");
                else { obs_data_set_string(ss, "capture_mode", "window"); obs_data_set_string(ss, "window", window); }
                obs_data_set_bool(ss, "anti_cheat_hook", true);
                obs_data_set_bool(ss, "capture_cursor", false);
                break;
            case "window":
                srcId = "window_capture";
                obs_data_set_string(ss, "window", window);
                obs_data_set_int(ss, "method", 0);
                break;
            default:
                srcId = "ffmpeg_source";
                obs_data_set_bool(ss, "is_local_file", true);
                obs_data_set_string(ss, "local_file", Path.GetFullPath(videoFile));
                obs_data_set_bool(ss, "looping", true);
                obs_data_set_bool(ss, "hw_decode", false);
                break;
        }
        IntPtr src = obs_source_create(srcId, "principal", ss, IntPtr.Zero);
        obs_data_release(ss);
        if (src == IntPtr.Zero) { Say($"No se pudo crear la fuente {srcId}"); return 6; }
        Say($"fuente {srcId} creada");

        if (sourceKind == "monitor")
        {
            // Sin "monitor_id" la fuente queda en DUMMY (0x0) y sale negro: escoger uno de la lista.
            IntPtr props = obs_source_properties(src);
            IntPtr plist = props == IntPtr.Zero ? IntPtr.Zero : obs_properties_get(props, "monitor_id");
            int count = plist == IntPtr.Zero ? 0 : (int)obs_property_list_item_count(plist);
            // La lista puede traer primero «[Seleccionar pantalla…]» con valor vacío: se salta y no cuenta.
            string? chosen = null;
            int real = 0;
            for (int i = 0; i < count; i++)
            {
                string? n = Str(obs_property_list_item_name(plist, (nuint)i));
                string? v = Str(obs_property_list_item_string(plist, (nuint)i));
                if (string.IsNullOrEmpty(v) || v == "DUMMY") continue;
                Say($"monitor {real}: {n}");
                if (real == monitorIdx) chosen = v;
                real++;
            }
            count = real;
            if (props != IntPtr.Zero) obs_properties_destroy(props);
            if (string.IsNullOrEmpty(chosen)) { Say($"No hay monitor {monitorIdx} ({count} en la lista)"); return 7; }
            IntPtr upd = obs_data_create();
            obs_data_set_string(upd, "monitor_id", chosen);
            obs_data_set_bool(upd, "capture_cursor", true);
            obs_data_set_int(upd, "method", captureMethod);
            Say($"método de captura: {(captureMethod switch { 1 => "DXGI", 2 => "WGC", _ => "auto" })}");
            obs_source_update(src, upd);
            obs_data_release(upd);
            Thread.Sleep(1500);
        }

        // Escena con la fuente ajustada al lienzo, centrada y sin deformar.
        IntPtr scene = obs_scene_create("escena");
        IntPtr item = obs_scene_add(scene, src);
        obs_sceneitem_set_bounds_type(item, 2);
        obs_sceneitem_set_bounds_alignment(item, 0);
        float* bounds = stackalloc float[2] { outW, outH };
        obs_sceneitem_set_bounds(item, bounds);
        obs_set_output_source(0, obs_scene_get_source(scene));
        if (sourceKind == "monitor")
        {
            // La captura solo arranca cuando la fuente se muestra (duplicator_capture_tick): medir después de ponerla en la salida.
            uint mw = 0, mh = 0;
            for (int t = 0; t < 16 && mw == 0; t++) { Thread.Sleep(500); mw = obs_source_get_width(src); mh = obs_source_get_height(src); }
            Say($"monitor {monitorIdx} escogido: {mw}x{mh}");
            if (mw == 0 || mh == 0) { Say("La captura de monitor da 0x0: no se transmite (saldría negro)"); return 8; }
        }

        // Audio del sistema y micrófono como fuentes separadas (canales 1 y 2), si hay dispositivos.
        IntPtr desk = IntPtr.Zero, mic = IntPtr.Zero;
        if (sourceKind is "game" or "monitor" or "window")
        {
            desk = obs_source_create("wasapi_output_capture", "escritorio", IntPtr.Zero, IntPtr.Zero);
            mic = obs_source_create("wasapi_input_capture", "micro", IntPtr.Zero, IntPtr.Zero);
            obs_set_output_source(1, desk);
            obs_set_output_source(2, mic);
        }

        // Codificadores
        IntPtr vs = obs_data_create();
        obs_data_set_string(vs, "rate_control", "CBR");
        obs_data_set_int(vs, "bitrate", bitrate);
        obs_data_set_int(vs, "keyint_sec", 2);
        obs_data_set_string(vs, "preset", "veryfast");
        obs_data_set_string(vs, "profile", "main");
        IntPtr venc = obs_video_encoder_create(encoderId, "video", vs, IntPtr.Zero);
        obs_data_release(vs);
        IntPtr asx = obs_data_create();
        obs_data_set_int(asx, "bitrate", 160);
        IntPtr aenc = obs_audio_encoder_create("ffmpeg_aac", "audio", asx, 0, IntPtr.Zero);
        obs_data_release(asx);
        if (venc == IntPtr.Zero || aenc == IntPtr.Zero) { Say($"codificador nulo: video={venc != IntPtr.Zero} audio={aenc != IntPtr.Zero}"); return 7; }
        obs_encoder_set_video(venc, obs_get_video());
        obs_encoder_set_audio(aenc, obs_get_audio());

        // Servicio RTMP propio y salida
        IntPtr svs = obs_data_create();
        obs_data_set_string(svs, "server", server);
        obs_data_set_string(svs, "key", secret == "" ? name : $"{name}?secret={secret}");
        IntPtr service = obs_service_create("rtmp_custom", "corillo", svs, IntPtr.Zero);
        obs_data_release(svs);
        IntPtr output = obs_output_create("rtmp_output", "stream", IntPtr.Zero, IntPtr.Zero);
        obs_output_set_video_encoder(output, venc);
        obs_output_set_audio_encoder(output, aenc, 0);
        obs_output_set_service(output, service);

        Say($"conectando a {server}/{name} (clave {(secret == "" ? "no" : "sí")}) con {encoderId} {bitrate} kbps a {outW}x{outH} + AAC 160 kbps, {seconds} s");
        int exit = 0;
        if (!obs_output_start(output))
        {
            Say($"obs_output_start falló: {Str(obs_output_get_last_error(output))}");
            exit = 8;
        }
        else
        {
            var start = Clock.Elapsed;
            Say("transmitiendo (la conexión sigue en otro hilo; ver líneas [rtmp stream])");
            while ((Clock.Elapsed - start).TotalSeconds < seconds)
            {
                Thread.Sleep(5000);
                if (!obs_output_active(output)) { Say($"la salida se cayó: {Str(obs_output_get_last_error(output))}"); exit = 9; break; }
                double secs = (Clock.Elapsed - start).TotalSeconds;
                ulong bytes = obs_output_get_total_bytes(output);
                Say($"t={secs,5:0}s  bytes={bytes,10}  ~{bytes * 8 / 1000.0 / secs,6:0} kbps  cuadros={obs_output_get_total_frames(output)}  perdidos={obs_output_get_frames_dropped(output)}  fuente={obs_source_get_width(src)}x{obs_source_get_height(src)}");
            }
            ulong total = obs_output_get_total_bytes(output);
            int frames = obs_output_get_total_frames(output), dropped = obs_output_get_frames_dropped(output);
            obs_output_stop(output);
            for (int i = 0; i < 100 && obs_output_active(output); i++) Thread.Sleep(100);
            Say($"RESUMEN bytes={total} cuadros={frames} perdidos={dropped} errores_obs={logErrors}");
            if (exit == 0 && (total == 0 || frames == 0)) exit = 10;
        }

        obs_output_release(output);
        obs_service_release(service);
        obs_encoder_release(venc);
        obs_encoder_release(aenc);
        obs_set_output_source(0, IntPtr.Zero);
        obs_set_output_source(1, IntPtr.Zero);
        obs_set_output_source(2, IntPtr.Zero);
        obs_scene_release(scene);
        obs_source_release(src);
        if (desk != IntPtr.Zero) obs_source_release(desk);
        if (mic != IntPtr.Zero) obs_source_release(mic);
        obs_shutdown();
        Marshal.FreeCoTaskMem(gfx);
        Say($"fin, código {exit}");
        return exit;
    }
}
