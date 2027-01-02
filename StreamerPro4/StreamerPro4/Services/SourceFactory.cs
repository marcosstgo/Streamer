using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>Convierte una fuente guardada (SourceConfig) en una fuente de libobs con sus ajustes.</summary>
public static class SourceFactory
{
    public static string TypeFor(SourceKind k) => k switch
    {
        SourceKind.Monitor => SourceTypes.Monitor,
        SourceKind.Window => SourceTypes.Window,
        SourceKind.Game => SourceTypes.Game,
        SourceKind.AudioOutput => SourceTypes.AudioOutput,
        SourceKind.AudioInput => SourceTypes.AudioInput,
        SourceKind.Media => SourceTypes.Media,
        SourceKind.Music => SourceTypes.Media, // la misma fuente de FFmpeg, un archivo a la vez
        SourceKind.Color => SourceTypes.Color,
        SourceKind.Image => SourceTypes.Image,
        SourceKind.Camera => SourceTypes.Camera,
        _ => SourceTypes.Color,
    };

    public static BackgroundLook BackgroundLookOf(SourceConfig c)
    {
        var (kind, a, b, white, speed) = AnimatedBackgrounds.LookOf(c);
        return new BackgroundLook(kind, a, b, white, speed);
    }

    public static ObsSettings SettingsFor(SourceConfig c)
    {
        string Get(string k, string def = "") => c.Settings.TryGetValue(k, out var v) ? v : def;
        var s = new ObsSettings();
        switch (c.Kind)
        {
            case SourceKind.Monitor:
                if (Get("monitor_id") != "") s["monitor_id"] = Get("monitor_id");
                s["capture_cursor"] = Get("cursor", "true") == "true";
                s["method"] = MonitorMethod(c).ObsMethod; // Automático: WGC si la pantalla está en HDR (MonitorCapture)
                break;
            case SourceKind.Window:
                s["window"] = Get("window");
                s["method"] = WindowCapture.ObsMethod(c); // 0 = automático de OBS; «wgc» (la que reemplaza a un Juego) = 2
                if (WindowCapture.Priority(c) is int prio) s["priority"] = prio;
                s["cursor"] = Get("cursor", "true") == "true";
                break;
            case SourceKind.Game:
                // Lección del prototipo: modo ventana con «Título:Clase:exe» y anti_cheat_hook.
                if (Get("window") == "") s["capture_mode"] = "any_fullscreen";
                else { s["capture_mode"] = "window"; s["window"] = Get("window"); }
                s["anti_cheat_hook"] = true;
                s["capture_cursor"] = Get("cursor", "false") == "true";
                break;
            case SourceKind.AudioOutput:
            case SourceKind.AudioInput:
                s["device_id"] = Get("device_id", "default");
                // La hora la pone la PC al recibir el sonido. Con la del aparato (lo normal en OBS para la salida), un pedacito
                // que se quedó esperando durante un silencio llega con su hora vieja: OBS sube la espera del audio a casi un
                // segundo y reinicia la fuente («audio is lagging», visto a diario con SteelSeries Sonar).
                s["use_device_timing"] = false;
                break;
            case SourceKind.Media when VideoKeys.IsPlaylist(c):
                // Lista de videos: como «Música», un archivo a la vez y sin bucle; al terminar, el reproductor pone el
                // siguiente en la misma fuente (la caja, el estilo y el color de la escena no se tocan).
                // Cambio rápido: el siguiente entra en cuanto termina; ffmpeg_source_start borra la imagen al abrirlo
                // (clear_on_media_end y looping apagados: obs-ffmpeg-source.c L327–330), así que puede verse un instante de negro.
                // Con pausa: al terminar se limpia (negro) y el siguiente entra después de la pausa.
                s["is_local_file"] = true;
                s["local_file"] = Get(MusicKeys.TrackFile);
                s["looping"] = false;
                s["restart_on_activate"] = false;
                s["close_when_inactive"] = false;
                s["clear_on_media_end"] = VideoKeys.Gap(c) > 0;
                s["hw_decode"] = Get("hw_decode", "false") == "true";
                break;
            case SourceKind.Media:
                s["is_local_file"] = true;
                s["local_file"] = Get("local_file");
                s["looping"] = Get("looping", "true") == "true";
                s["restart_on_activate"] = false;
                s["hw_decode"] = Get("hw_decode", "false") == "true";
                break;
            case SourceKind.Music:
                // Un archivo a la vez y sin bucle: al terminar, libobs avisa «media_ended» y MusicPlayer pone el siguiente.
                s["is_local_file"] = true;
                s["local_file"] = Get(MusicKeys.TrackFile);
                s["looping"] = false;
                s["restart_on_activate"] = false;
                s["close_when_inactive"] = false;
                s["clear_on_media_end"] = false;
                s["hw_decode"] = false;
                break;
            case SourceKind.Color when AnimatedBackgrounds.Is(c):
                return ObsBackground.Settings(BackgroundLookOf(c));
            case SourceKind.Color:
                s["color"] = long.TryParse(Get("color", "4280687124"), out long col) ? col : 4280687124L; // 0xAABBGGRR
                s["width"] = 1920;
                s["height"] = 1080;
                break;
            case SourceKind.Image when ChatPanel.Is(c): return ChatHub.Settings(c);
            case SourceKind.Image when InfoBar.Is(c): return ObsPanel.Settings(c.Id, PanelArt.Bar(c, TitleArt.CanvasDensity));
            case SourceKind.Image when Titles.Is(c):
                return ObsTitle.Settings(c.Id, TitleArt.Build(c, TitleArt.CanvasDensity, ObsTitle.Current(c.Id)));
            case SourceKind.Image:
                s["file"] = Get("file");
                break;
            case SourceKind.Camera:
                // dshow_input (win-dshow). Sin resolución escogida: la que la cámara prefiere (lo de fábrica de OBS).
                s["video_device_id"] = Get("video_device_id");
                s["last_video_device_id"] = Get("video_device_id");
                if (Get(CameraKeys.Resolution) != "")
                {
                    s["res_type"] = 1; // personalizada
                    s["resolution"] = Get(CameraKeys.Resolution);
                    s["last_resolution"] = Get(CameraKeys.Resolution);
                    // fps: «30» o «59.94» → intervalo en unidades de 100 ns; sin fps escogidos, los del lienzo.
                    s["frame_interval"] = double.TryParse(Get(CameraKeys.Fps), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double fps) && fps > 0 ? CaptureDevices.Interval(fps) : -1L;
                    s["video_format"] = CameraKeys.DshowFormat(Get(CameraKeys.Format)); // 0 = cualquiera
                }
                else s["res_type"] = 0;
                // «Avanzado» (sin escoger = automático, lo de fábrica de OBS).
                s["color_range"] = CameraKeys.DshowRange(Get(CameraKeys.Range));
                s["color_space"] = CameraKeys.DshowSpace(Get(CameraKeys.Space));
                s["buffering"] = CameraKeys.DshowBuffering(Get(CameraKeys.Buffering));
                // Soltar la cámara cuando no se ve (escena sin ella u ojo apagado): otra app la puede usar y no gasta.
                // «Mantener activa» (capturadoras): no se suelta, así al cambiar de escena no tarda en volver la imagen.
                s["deactivate_when_not_showing"] = Get(CameraKeys.KeepActive) != "true";
                // El audio del aparato (HDMI de una capturadora) sale por la fuente; si no se usa, se silencia en el estudio.
                s["audio_output_mode"] = 0; // capturarlo (el estudio decide si entra a la mezcla)
                break;
        }
        return s;
    }

    /// <summary>Para el autotest y pruebas en una PC sin DXGI: cambia cómo se averigua el HDR de la pantalla.</summary>
    public static Func<string?, DisplayFacts?> ProbeDisplay { get; set; } = DisplayProbe.Probe;

    /// <summary>
    /// Qué método usa la fuente Monitor y por qué. Lo escribe en sp4.log una vez por fuente y cambio (crear, cambiar el
    /// método o la pantalla): «Monitor «X»: captura WGC (automático: la pantalla está en HDR…)».
    /// </summary>
    public static MonitorCaptureDecision MonitorMethod(SourceConfig c)
    {
        var saved = MonitorCapture.Saved(c);
        // Escogido a mano: no hace falta preguntarle a DXGI.
        var facts = saved == MonitorCaptureMethod.Auto ? ProbeDisplay(c.Settings.TryGetValue("monitor_id", out var id) ? id : null) : null;
        var d = MonitorCapture.Decide(saved, facts);
        string line = $"Monitor «{c.Name}»: captura {d.Name} (method={d.ObsMethod}; {d.Reason})";
        lock (LastLogged)
        {
            if (!LastLogged.TryGetValue(c.Id, out var prev) || prev != line) { LastLogged[c.Id] = line; AppLog.Info(line); }
        }
        return d;
    }

    static readonly Dictionary<string, string> LastLogged = new();

    /// <summary>Nombre de la fuente en libobs (el que sale en sus líneas de registro, p. ej. «[game-capture: '…']»).</summary>
    public static string InternalName(SourceConfig c) => $"{c.Name} [{c.Id[..Math.Min(6, c.Id.Length)]}]";

    /// <summary>Solo pruebas: una PC sin cámara ni juego (el runner) usa otra fuente, p. ej. un video, en su lugar.</summary>
    internal static Func<SourceConfig, SourceConfig?>? CameraStandIn { get; set; }

    static SourceConfig Real(SourceConfig c) => c.Kind is SourceKind.Camera or SourceKind.Game ? CameraStandIn?.Invoke(c) ?? c : c;

    /// <summary>Los ajustes de una cámara tal como van a libobs.</summary>
    public static ObsSettings CameraSettings(SourceConfig c) => SettingsFor(Real(c));

    /// <summary>¿Una cámara que se abre en su propio programa? (GoPro: si su pieza falla, no se lleva la app)</summary>
    static bool Aside(SourceConfig c) => c.Kind == SourceKind.Camera && ObsCameraAside.Handles(CameraKeys.Get(c, "video_device_id"));

    public static ObsSource? Create(ObsEngine engine, SourceConfig c, string? internalName = null)
    {
        // Nombre interno único (en libobs dos fuentes con el mismo nombre se confunden).
        string name = internalName ?? InternalName(c);
        var real = Real(c);
        var src = ObsSource.Create(engine, AnimatedBackgrounds.Is(real) ? ObsBackground.TypeId : Titles.Is(real) ? ObsTitle.TypeId : ChatPanel.Is(real) || InfoBar.Is(real) ? ObsPanel.TypeId : Aside(real) ? ObsCameraAside.TypeId : TypeFor(real.Kind), name, SettingsFor(real));
        AppLog.Info(src == null ? $"Fuente NO creada: {c.Kind} «{c.Name}»" : $"Fuente creada: {c.Kind} «{c.Name}»");
        return src;
    }
}
