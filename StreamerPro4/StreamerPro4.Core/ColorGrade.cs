using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace StreamerPro4.Core;

/// <summary>
/// Color de una fuente (cámara, video o imagen): un LUT (cubo de color) con su intensidad y los ajustes rápidos.
/// Falta (null) o todo en neutro = sin filtros: no cuesta nada. Lo dibujan filtros de OBS en la tarjeta:
/// «clut_filter» (el LUT) y «color_filter_v2» (los ajustes), en ese orden y antes del estilo.
/// </summary>
public sealed class SourceColor
{
    /// <summary>El LUT: «incluido:slog3» (los que trae Streamer Pro) o la ruta de un .cube / .png. Falta = sin LUT.</summary>
    public string? Lut { get; set; }
    /// <summary>Intensidad del LUT, 0..1 (clut_amount de OBS).</summary>
    public double Amount { get; set; } = 1.0;
    /// <summary>Ajustes rápidos, −1..1 (0 = neutro).</summary>
    public double Exposure { get; set; }
    public double Contrast { get; set; }
    public double Temperature { get; set; }
    public double Saturation { get; set; }

    [JsonIgnore] public bool HasLut => !string.IsNullOrWhiteSpace(Lut);
    /// <summary>Algún ajuste rápido no está en neutro (si no, el filtro de ajustes no se pone).</summary>
    [JsonIgnore] public bool HasAdjustments => Math.Abs(Exposure) > 0.004 || Math.Abs(Contrast) > 0.004 || Math.Abs(Temperature) > 0.004 || Math.Abs(Saturation) > 0.004;
    [JsonIgnore] public bool IsActive => HasLut || HasAdjustments;

    public SourceColor Clone() => (SourceColor)MemberwiseClone();

    public SourceColor Normalize()
    {
        static double C(double v, double lo, double hi, double def) => double.IsNaN(v) || double.IsInfinity(v) ? def : Math.Clamp(v, lo, hi);
        Amount = C(Amount, 0, 1, 1);
        Exposure = C(Exposure, -1, 1, 0);
        Contrast = C(Contrast, -1, 1, 0);
        Temperature = C(Temperature, -1, 1, 0);
        Saturation = C(Saturation, -1, 1, 0);
        if (string.IsNullOrWhiteSpace(Lut)) Lut = null;
        else Lut = Lut.Trim();
        return this;
    }

    /// <summary>Sin LUT ni ajustes: no hace falta guardarlo.</summary>
    public SourceColor? OrNull() => IsActive ? this : null;

    public void ResetAdjustments() { Exposure = Contrast = Temperature = Saturation = 0; }

    /// <summary>
    /// Los ajustes en los números de color_filter_v2 (OBS 33):
    /// gamma (−1..1, positivo aclara los medios sin quemar blancos), contrast (−4..4), saturation (−1..5) y
    /// color_multiply (0x00BBGGRR) para la temperatura (cálido: menos azul; frío: menos rojo).
    /// </summary>
    public (double Gamma, double Contrast, double Saturation, long ColorMultiply) FilterValues()
    {
        double gamma = Exposure * 0.6;
        double contrast = Contrast * 0.6;
        double sat = Saturation >= 0 ? Saturation * 1.0 : Saturation * 0.9;
        double t = Temperature;
        double r = t < 0 ? 1 + 0.16 * t : 1, g = 1 - 0.035 * Math.Abs(t), b = t > 0 ? 1 - 0.18 * t : 1;
        static long B(double v) => (long)Math.Round(Math.Clamp(v, 0, 1) * 255);
        long mul = B(r) | (B(g) << 8) | (B(b) << 16);
        return (gamma, contrast, sat, mul);
    }
}

/// <summary>Los LUT que trae Streamer Pro 4 (carpeta «luts» junto a la app; los genera <see cref="LutFactory"/>).</summary>
public sealed record BuiltInLut(string Key, string Group, string Name, string NameEn, string File, string Description)
{
    public const string Prefix = "incluido:";
    public const string GroupCamera = "camara", GroupLook = "look";
    public string Id => Prefix + Key;
}

public static class BuiltInLuts
{
    public static readonly IReadOnlyList<BuiltInLut> All = new[]
    {
        new BuiltInLut("slog3", BuiltInLut.GroupCamera, "Sony S-Log3", "Sony S-Log3", "sp4-sony-slog3-sgamut3cine-a-709.cube", "S-Log3 / S-Gamut3.Cine → Rec.709"),
        new BuiltInLut("vlog", BuiltInLut.GroupCamera, "Panasonic V-Log", "Panasonic V-Log", "sp4-panasonic-vlog-vgamut-a-709.cube", "V-Log / V-Gamut → Rec.709"),
        new BuiltInLut("clog3", BuiltInLut.GroupCamera, "Canon C-Log3", "Canon C-Log3", "sp4-canon-clog3-cinemagamut-a-709.cube", "Canon Log 3 / Cinema Gamut → Rec.709"),
        new BuiltInLut("flog", BuiltInLut.GroupCamera, "Fujifilm F-Log", "Fujifilm F-Log", "sp4-fujifilm-flog-fgamut-a-709.cube", "F-Log / F-Gamut → Rec.709"),
        new BuiltInLut("nlog", BuiltInLut.GroupCamera, "Nikon N-Log", "Nikon N-Log", "sp4-nikon-nlog-ngamut-a-709.cube", "N-Log / N-Gamut → Rec.709"),
        new BuiltInLut("dlog", BuiltInLut.GroupCamera, "DJI D-Log", "DJI D-Log", "sp4-dji-dlog-dgamut-a-709.cube", "D-Log / D-Gamut → Rec.709"),
        new BuiltInLut("calido", BuiltInLut.GroupLook, "Cálido", "Warm", "sp4-look-calido.cube", "Corillo"),
        new BuiltInLut("frio", BuiltInLut.GroupLook, "Frío", "Cool", "sp4-look-frio.cube", "Corillo"),
        new BuiltInLut("contraste-suave", BuiltInLut.GroupLook, "Contraste suave", "Soft contrast", "sp4-look-contraste-suave.cube", "Corillo"),
        new BuiltInLut("noche-gamer", BuiltInLut.GroupLook, "Noche gamer", "Gamer night", "sp4-look-noche-gamer.cube", "Corillo"),
    };

    public static BuiltInLut? Find(string? id) =>
        id != null && id.StartsWith(BuiltInLut.Prefix, StringComparison.Ordinal) ? All.FirstOrDefault(l => l.Id == id) : null;

    public static bool IsBuiltIn(string? id) => id != null && id.StartsWith(BuiltInLut.Prefix, StringComparison.Ordinal);

    /// <summary>La ruta del archivo de un LUT (incluido: dentro de <paramref name="lutDir"/>; si no, la ruta tal cual). null si no se sabe.</summary>
    public static string? PathFor(string? id, string lutDir)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        if (Find(id) is { } b) return Path.Combine(lutDir, b.File);
        return IsBuiltIn(id) ? null : id;
    }

    /// <summary>Nombre para la interfaz.</summary>
    public static string DisplayName(string? id, bool english = false)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        if (Find(id) is { } b) return english ? b.NameEn : b.Name;
        return Path.GetFileNameWithoutExtension(id);
    }

    /// <summary>Archivos de LUT que entiende OBS (clut_filter): .cube y .png.</summary>
    public static bool IsLutFile(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".cube", StringComparison.OrdinalIgnoreCase) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Un cubo de color (LUT 3D, o 1D) como lo lee OBS: .cube de Adobe/Resolve (rojo cambia primero) o PNG de 512×512
/// (64 cuadros de 64×64). Sirve para generar los incluidos, leer los de la carpeta del usuario y hacer las miniaturas
/// de la galería en el CPU (sin poner filtros en libobs).
/// </summary>
public sealed class CubeLut
{
    public int Size { get; }
    public bool Is1D { get; }
    /// <summary>RGB por entrada; en 3D el índice es r + g·N + b·N² (como el .cube).</summary>
    public float[] Data { get; }
    public string Title { get; set; } = "";
    public double[] DomainMin { get; } = { 0, 0, 0 };
    public double[] DomainMax { get; } = { 1, 1, 1 };

    public CubeLut(int size, float[] data, bool is1D = false)
    {
        Size = size; Data = data; Is1D = is1D;
        int need = (is1D ? size : size * size * size) * 3;
        if (size < 2 || data.Length != need) throw new ArgumentException($"LUT de tamaño {size} con {data.Length} números (esperaba {need})");
    }

    /// <summary>Genera un 3D de <paramref name="size"/>³ con una función de color (entrada y salida 0..1).</summary>
    public static CubeLut Generate(int size, Func<double, double, double, (double R, double G, double B)> f, string title)
    {
        var d = new float[size * size * size * 3];
        int i = 0;
        for (int b = 0; b < size; b++)
            for (int g = 0; g < size; g++)
                for (int r = 0; r < size; r++)
                {
                    var (R, G, B) = f(r / (double)(size - 1), g / (double)(size - 1), b / (double)(size - 1));
                    d[i++] = (float)Math.Clamp(R, 0, 1); d[i++] = (float)Math.Clamp(G, 0, 1); d[i++] = (float)Math.Clamp(B, 0, 1);
                }
        return new CubeLut(size, d) { Title = title };
    }

    /// <summary>Escribe el .cube (4 decimales: más fino que lo que guarda OBS, que lo pasa a medio float).</summary>
    public void Write(TextWriter w, IEnumerable<string>? comments = null)
    {
        w.NewLine = "\n";
        foreach (var c in comments ?? Array.Empty<string>()) w.WriteLine("# " + c);
        if (Title.Length > 0) w.WriteLine($"TITLE \"{Title.Replace('"', '\'')}\"");
        w.WriteLine(Is1D ? $"LUT_1D_SIZE {Size}" : $"LUT_3D_SIZE {Size}");
        w.WriteLine("DOMAIN_MIN 0.0 0.0 0.0");
        w.WriteLine("DOMAIN_MAX 1.0 1.0 1.0");
        var sb = new StringBuilder(Data.Length * 7);
        for (int i = 0; i < Data.Length; i += 3)
            sb.Append(F(Data[i])).Append(' ').Append(F(Data[i + 1])).Append(' ').Append(F(Data[i + 2])).Append('\n');
        w.Write(sb.ToString());
        static string F(float v) => v.ToString("0.0000", CultureInfo.InvariantCulture);
    }

    public string ToCubeText(IEnumerable<string>? comments = null)
    {
        using var sw = new StringWriter(CultureInfo.InvariantCulture);
        Write(sw, comments);
        return sw.ToString();
    }

    /// <summary>Lee un .cube (3D o 1D). Lanza FormatException si no se entiende.</summary>
    public static CubeLut Parse(TextReader reader)
    {
        int size3 = 0, size1 = 0;
        string title = "";
        double[] dmin = { 0, 0, 0 }, dmax = { 1, 1, 1 };
        var values = new List<float>(35937 * 3);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            var t = line.Trim();
            // Un archivo binario con nombre .cube: se para aquí, sin echar sus bytes (con \0) al registro.
            if (t.Contains('\0')) throw new FormatException("el archivo no es un .cube de texto (parece binario)");
            if (t.Length == 0 || t[0] == '#') continue;
            if (char.IsLetter(t[0]))
            {
                var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                switch (parts[0].ToUpperInvariant())
                {
                    case "TITLE": title = t.Length > 5 ? t[5..].Trim().Trim('"') : ""; break;
                    case "LUT_3D_SIZE": size3 = int.Parse(parts[1], CultureInfo.InvariantCulture); break;
                    case "LUT_1D_SIZE": size1 = int.Parse(parts[1], CultureInfo.InvariantCulture); break;
                    case "DOMAIN_MIN": for (int k = 0; k < 3; k++) dmin[k] = double.Parse(parts[k + 1], CultureInfo.InvariantCulture); break;
                    case "DOMAIN_MAX": for (int k = 0; k < 3; k++) dmax[k] = double.Parse(parts[k + 1], CultureInfo.InvariantCulture); break;
                }
                continue;
            }
            // Sin Split (un 65³ son 274 625 líneas): los tres números se leen del span.
            ReadOnlySpan<char> rest = t;
            int got = 0;
            while (got < 3)
            {
                rest = rest.TrimStart();
                if (rest.IsEmpty) break;
                int end = rest.IndexOfAny(' ', '\t');
                var num = end < 0 ? rest : rest[..end];
                if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                    throw new FormatException($"el .cube tiene un número que no se entiende: «{Muestra(num)}»");
                values.Add(v);
                got++;
                rest = end < 0 ? ReadOnlySpan<char>.Empty : rest[end..];
            }
            if (got is > 0 and < 3) { values.RemoveRange(values.Count - got, got); }
        }
        bool is1D = size3 == 0 && size1 > 0;
        int size = is1D ? size1 : size3;
        if (size < 2) throw new FormatException("al .cube le falta LUT_3D_SIZE");
        int need = (is1D ? size : size * size * size) * 3;
        if (values.Count < need) throw new FormatException($"el .cube trae {values.Count / 3} colores y dice {need / 3}");
        if (values.Count > need) values.RemoveRange(need, values.Count - need);
        var lut = new CubeLut(size, values.ToArray(), is1D) { Title = title };
        for (int k = 0; k < 3; k++) { lut.DomainMin[k] = dmin[k]; lut.DomainMax[k] = dmax[k]; }
        return lut;
    }

    /// <summary>Un trozo corto del texto para el mensaje de error, sin caracteres de control (que no ensucie el registro).</summary>
    static string Muestra(ReadOnlySpan<char> s)
    {
        const int Max = 24;
        var sb = new StringBuilder(Max + 1);
        foreach (char c in s.Length > Max ? s[..Max] : s) sb.Append(char.IsControl(c) || c == '\uFFFD' ? '?' : c);
        if (s.Length > Max) sb.Append('…');
        return sb.ToString();
    }

    public static CubeLut Load(string path)
    {
        using var r = new StreamReader(path);
        return Parse(r);
    }

    /// <summary>
    /// Un LUT en PNG como los de OBS: 512×512 con 64 cuadros de 64×64 (azul = qué cuadro, rojo = x, verde = y).
    /// <paramref name="rgba"/> son los píxeles 8 bits RGBA.
    /// </summary>
    public static CubeLut FromPng(int width, int height, byte[] rgba)
    {
        const int N = 64;
        if (width % N != 0 || height % N != 0 || width * height != N * N * N) throw new FormatException($"un LUT en PNG tiene que ser de 512×512 (es de {width}×{height})");
        int macroW = width / N, macroH = height / N;
        var d = new float[N * N * N * 3];
        int i = 0;
        for (int z = 0; z < N; z++)
        {
            int zx = z % macroW * N, zy = z / macroH * N; // como OBS (make_clut_texture_png)
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int p = ((zy + y) * width + zx + x) * 4;
                    d[i++] = rgba[p] / 255f; d[i++] = rgba[p + 1] / 255f; d[i++] = rgba[p + 2] / 255f;
                }
        }
        return new CubeLut(N, d);
    }

    /// <summary>Aplica el LUT a un color (0..1), interpolando (trilineal en 3D).</summary>
    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        double In(double v, int k) => Math.Clamp((v - DomainMin[k]) / (DomainMax[k] - DomainMin[k]), 0, 1) * (Size - 1);
        double x = In(r, 0), y = In(g, 1), z = In(b, 2);
        if (Is1D)
            return (Lerp1(x, 0), Lerp1(y, 1), Lerp1(z, 2));
        int x0 = Math.Min((int)x, Size - 2), y0 = Math.Min((int)y, Size - 2), z0 = Math.Min((int)z, Size - 2);
        double fx = x - x0, fy = y - y0, fz = z - z0;
        double R = 0, G = 0, B = 0;
        for (int c = 0; c < 8; c++)
        {
            int dx = c & 1, dy = (c >> 1) & 1, dz = (c >> 2) & 1;
            double w = (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy) * (dz == 1 ? fz : 1 - fz);
            if (w == 0) continue;
            int idx = (((z0 + dz) * Size + (y0 + dy)) * Size + (x0 + dx)) * 3;
            R += w * Data[idx]; G += w * Data[idx + 1]; B += w * Data[idx + 2];
        }
        return (R, G, B);
    }

    double Lerp1(double x, int ch)
    {
        int i0 = Math.Min((int)x, Size - 2);
        double f = x - i0;
        return Data[i0 * 3 + ch] * (1 - f) + Data[(i0 + 1) * 3 + ch] * f;
    }

    /// <summary>Aplica el LUT a una imagen RGBA de 8 bits (en su lugar), con intensidad 0..1. Para las miniaturas.</summary>
    public void ApplyRgba(byte[] rgba, double amount = 1)
    {
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            double r = rgba[i] / 255.0, g = rgba[i + 1] / 255.0, b = rgba[i + 2] / 255.0;
            var (R, G, B) = Apply(r, g, b);
            rgba[i] = To8(r + (R - r) * amount); rgba[i + 1] = To8(g + (G - g) * amount); rgba[i + 2] = To8(b + (B - b) * amount);
        }
        static byte To8(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }
}
