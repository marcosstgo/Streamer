using System.Globalization;

namespace StreamerPro4.Core;

/// <summary>
/// Ajustes de una cámara o capturadora (dshow_input), guardados en <see cref="SourceConfig.Settings"/> como texto.
/// Falta = lo de siempre (OBS decide), así las escenas viejas abren igual.
/// </summary>
public static class CameraKeys
{
    public const string Resolution = "resolution", Fps = "fps";
    /// <summary>auto | nv12 | yuy2 | mjpeg.</summary>
    public const string Format = "format";
    /// <summary>auto | partial | full.</summary>
    public const string Range = "color_range";
    /// <summary>auto | 709 | 601.</summary>
    public const string Space = "color_space";
    /// <summary>auto | on | off.</summary>
    public const string Buffering = "buffering";
    /// <summary>"true": no se suelta cuando no se ve (deactivate_when_not_showing = false).</summary>
    public const string KeepActive = "keep_active";
    /// <summary>"true": el audio HDMI de la capturadora entra a la mezcla (con su tarjeta en el mezclador).</summary>
    public const string UseAudio = "use_audio";
    /// <summary>Retraso del audio en ms (sync_offset), para cuadrar labios y voz. Cualquier fuente con audio.</summary>
    public const string AudioDelayMs = "audio_delay_ms";
    /// <summary>Se agregó con «Consola / capturadora».</summary>
    public const string ConsoleMode = "console_mode";

    public static string Get(SourceConfig c, string key, string def = "") => c.Settings.TryGetValue(key, out var v) && v != null ? v : def;
    public static bool Flag(SourceConfig c, string key) => Get(c, key) == "true";

    /// <summary>video_format de dshow (VideoFormat de libdshowcapture: Any 0, NV12 201, P010 204, YUY2 301, MJPEG 400).</summary>
    public static long DshowFormat(string? id) => id switch { "nv12" => 201, "yuy2" => 301, "mjpeg" => 400, _ => 0 };
    public const long DshowP010 = 204;

    /// <summary>buffering de dshow: 0 auto, 1 sí, 2 no.</summary>
    public static long DshowBuffering(string? id) => id switch { "on" => 1, "off" => 2, _ => 0 };
    /// <summary>color_range de dshow: «default», «partial» o «full».</summary>
    public static string DshowRange(string? id) => id is "partial" or "full" ? id : "default";
    /// <summary>color_space de dshow: «default», «709» o «601».</summary>
    public static string DshowSpace(string? id) => id is "709" or "601" ? id : "default";

    /// <summary>Retraso del audio guardado (ms), entre −2000 y 2000 (0 si falta o no se entiende).</summary>
    public static int AudioDelay(SourceConfig c) =>
        int.TryParse(Get(c, AudioDelayMs), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) ? Math.Clamp(ms, -2000, 2000) : 0;
}

/// <summary>Un modo que da el aparato: tamaño, cuadros por segundo que acepta y formatos.</summary>
public sealed record CameraMode(int Width, int Height, IReadOnlyList<double> Fps, IReadOnlyList<long> Formats)
{
    public string Resolution => $"{Width}x{Height}";
    public bool HasP010 => Formats.Contains(CameraKeys.DshowP010);
}

/// <summary>Reconocer capturadoras y escoger el modo de fábrica.</summary>
public static class CaptureDevices
{
    /// <summary>Nombres de capturadoras HDMI (las webcams no llevan esto en el nombre).</summary>
    static readonly string[] Words =
    {
        "cam link", "elgato", "game capture", "hd60", "4k60", "4k x", "4k pro", "avermedia", "live gamer", "rode", "røde",
        "streamer x", "capture", "usb video", "hdmi", "magewell", "blackmagic", "decklink", "ezcap", "genki", "razer ripsaw",
    };

    /// <summary>¿Parece una capturadora por su nombre? (Cam Link, Elgato, AVerMedia, RØDE Streamer X, «Capture», «USB Video», HDMI…)</summary>
    public static bool LooksLikeCaptureCard(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string n = name.ToLowerInvariant();
        // «Facecam» de Elgato es una webcam aunque diga Elgato.
        if (n.Contains("facecam")) return false;
        return Words.Any(w => n.Contains(w));
    }

    /// <summary>
    /// El modo de fábrica: el más grande hasta 1080p (4K para un cuadrito gasta de más), y de cuadros 60 si el lienzo va a
    /// 60, si no 30 (o lo más cercano que dé el aparato). null si el aparato no dice sus modos.
    /// </summary>
    public static (CameraMode Mode, double Fps)? PickDefault(IReadOnlyList<CameraMode> modes, int canvasFps)
    {
        if (modes.Count == 0) return null;
        bool Fits(CameraMode m) => m.Height <= 1080 && m.Width <= 1920;
        var pool = modes.Where(Fits).ToList();
        if (pool.Count == 0) pool = modes.OrderBy(m => (long)m.Width * m.Height).Take(1).ToList();
        double want = canvasFps >= 50 ? 60 : 30;
        // Preferir los que dan los cuadros que se quieren; luego el más grande.
        var best = pool
            .OrderByDescending(m => m.Fps.Any(f => Math.Abs(f - want) < 0.6))
            .ThenByDescending(m => (long)m.Width * m.Height)
            .ThenByDescending(m => m.Fps.Count == 0 ? 0 : m.Fps.Max())
            .First();
        double fps = best.Fps.Count == 0 ? want
            : best.Fps.Any(f => Math.Abs(f - want) < 0.6) ? want
            : best.Fps.OrderBy(f => Math.Abs(f - want)).First();
        return (best, fps);
    }

    /// <summary>Intervalo de dshow (unidades de 100 ns) para unos cuadros por segundo: 30 → 333333; 59.94 → 166833.</summary>
    public static long Interval(double fps) => fps <= 0 ? -1 : (long)Math.Round(10_000_000.0 / fps);
    public static double FpsFromInterval(long interval) => interval <= 0 ? 0 : Math.Round(10_000_000.0 / interval, 2);

    /// <summary>Texto corto de unos fps («30», «59.94»).</summary>
    public static string FpsText(double fps) => Math.Abs(fps - Math.Round(fps)) < 0.01 ? Math.Round(fps).ToString(CultureInfo.InvariantCulture) : fps.ToString("0.##", CultureInfo.InvariantCulture);
}
