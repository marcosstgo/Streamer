using System.Globalization;

namespace StreamerPro4.Core;

/// <summary>
/// «Fondo animado»: una fuente de color (<see cref="SourceKind.Color"/>) con el ajuste «fondo». Así una versión vieja de la
/// app que abra la escena enseña un color liso en vez de perder la fuente, y en el vertical llena todo, como el color.
/// </summary>
public static class AnimatedBackgrounds
{
    public const string Key = "fondo", ColorA = "fondo_a", ColorB = "fondo_b", ColorC = "fondo_c", Speed = "fondo_velocidad";
    public const string Aurora = "aurora", Waves = "ondas", Particles = "particulas", Neon = "neon";
    /// <summary>El de la casa: las ondas de señal, con el logo en el centro o con el centro libre para la cámara o un título.</summary>
    public const string Signal = "streamerpro", SignalClear = "streamerpro_libre";
    /// <summary>En orden: la posición es el número que recibe la tarjeta de video.</summary>
    public static readonly string[] All = { Aurora, Waves, Particles, Neon, Signal, SignalClear };
    public const double MaxSpeed = 2;

    /// <summary>Tres colores que se ven bien juntos: el cálido, el frío y el del brillo.</summary>
    public sealed record Palette(string Id, string A, string B, string C);
    /// <summary>El primero es el de fábrica.</summary>
    public static readonly Palette[] Palettes =
    {
        new("streamerpro", "#FF5A1F", "#2458FF", "#FFFFFF"),
        new("neon", "#FF2D9B", "#6A2BFF", "#FFFFFF"),
        new("oceano", "#19E3C2", "#1466FF", "#FFFFFF"),
        new("bosque", "#A6E22E", "#0E8F5C", "#F4FFE0"),
        new("fuego", "#FFB020", "#E01E37", "#FFF1D0"),
        new("hielo", "#9AD8FF", "#4B5DFF", "#FFFFFF"),
    };

    public static bool Is(SourceConfig c) => c.Kind == SourceKind.Color && c.Settings.ContainsKey(Key);

    static string Get(SourceConfig c, string key, string def) => c.Settings.TryGetValue(key, out var v) ? v : def;

    public static string KindOf(SourceConfig c) => Get(c, Key, "") is var k && All.Contains(k) ? k : Aurora;
    /// <summary>Uno de sus colores, #RRGGBB; el de fábrica si falta o está mal escrito.</summary>
    public static string ColorOf(SourceConfig c, string key) => BorderPalette.Normalize(Get(c, key, ""))
        ?? (key == ColorA ? Palettes[0].A : key == ColorB ? Palettes[0].B : Palettes[0].C);
    public static double SpeedOf(SourceConfig c) =>
        double.TryParse(Get(c, Speed, "1"), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? Math.Clamp(v, 0, MaxSpeed) : 1;

    static int Rgb(string hex) => int.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    /// <summary>Todo junto, con números: cuál (su puesto en <see cref="All"/>), los tres colores (0xRRGGBB) y la velocidad.</summary>
    public static (int Kind, int A, int B, int C, double Speed) LookOf(SourceConfig c) =>
        (Array.IndexOf(All, KindOf(c)), Rgb(ColorOf(c, ColorA)), Rgb(ColorOf(c, ColorB)), Rgb(ColorOf(c, ColorC)), SpeedOf(c));

    public static void Set(SourceConfig c, string kind, string a, string b, string white, double speed)
    {
        c.Settings[Key] = All.Contains(kind) ? kind : Aurora;
        c.Settings[ColorA] = BorderPalette.Normalize(a) ?? Palettes[0].A;
        c.Settings[ColorB] = BorderPalette.Normalize(b) ?? Palettes[0].B;
        c.Settings[ColorC] = BorderPalette.Normalize(white) ?? Palettes[0].C;
        c.Settings[Speed] = Math.Clamp(speed, 0, MaxSpeed).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Pasa el fondo, los colores y la velocidad de una fuente a otra.</summary>
    public static void Copy(SourceConfig from, SourceConfig to) =>
        Set(to, KindOf(from), ColorOf(from, ColorA), ColorOf(from, ColorB), ColorOf(from, ColorC), SpeedOf(from));

    /// <summary>En qué puesto de la lista entra uno nuevo: detrás de todo, pero encima de los colores lisos y fondos que ya estén abajo (lo taparían).</summary>
    public static int NewIndex(IList<SourceConfig> sources)
    {
        int i = sources.Count;
        while (i > 0 && sources[i - 1].Kind == SourceKind.Color) i--;
        return i;
    }
}
