namespace StreamerPro4.Core;

/// <summary>Curvas Log de cámara que convierten los LUT incluidos.</summary>
public enum LogCurve { SLog3, VLog, CLog3, FLog, NLog, DLog }

/// <summary>
/// Fórmulas publicadas por cada fabricante (escritas a mano desde sus documentos; ningún .cube de ellos se copia).
///
/// Señal de entrada: lo que OBS entrega de una cámara por HDMI/USB en rango limitado (lo normal): el «nivel de video»
/// v = (código10 − 64) / 876, es decir, 0 = negro de video y 1 = blanco de video. Sony, Panasonic, Fujifilm, Nikon y DJI
/// escriben sus curvas sobre el código de 10 bits completo (código/1023), así que primero se pasa v a código/1023;
/// Canon escribe C-Log3 sobre el nivel de video directo (y la luz sale ×0.9).
///
/// Lineal de escena: 0.18 = cartulina gris del 18 %, 0.90 = blanco del 90 %.
/// </summary>
public static class LogCurves
{
    /// <summary>Nivel de video (rango limitado leído como 0..1) → código de 10 bits / 1023.</summary>
    public static double VideoToCode(double v) => (v * 876.0 + 64.0) / 1023.0;
    public static double CodeToVideo(double c) => (c * 1023.0 - 64.0) / 876.0;

    /// <summary>Nivel de video → luz lineal de escena.</summary>
    public static double ToLinear(LogCurve curve, double v) => curve switch
    {
        LogCurve.SLog3 => SLog3ToLin(VideoToCode(v)),
        LogCurve.VLog => VLogToLin(VideoToCode(v)),
        LogCurve.CLog3 => CLog3ToLin(v),
        LogCurve.FLog => FLogToLin(VideoToCode(v)),
        LogCurve.NLog => NLogToLin(VideoToCode(v)),
        LogCurve.DLog => DLogToLin(VideoToCode(v)),
        _ => v,
    };

    /// <summary>Luz lineal de escena → nivel de video (lo que mandaría la cámara). Para las pruebas.</summary>
    public static double FromLinear(LogCurve curve, double lin) => curve switch
    {
        LogCurve.SLog3 => CodeToVideo(LinToSLog3(lin)),
        LogCurve.VLog => CodeToVideo(LinToVLog(lin)),
        LogCurve.CLog3 => LinToCLog3(lin),
        LogCurve.FLog => CodeToVideo(LinToFLog(lin)),
        LogCurve.NLog => CodeToVideo(LinToNLog(lin)),
        LogCurve.DLog => CodeToVideo(LinToDLog(lin)),
        _ => lin,
    };

    // ---- Sony S-Log3 (Sony, «Technical Summary for S-Gamut3.Cine/S-Log3 and S-Gamut3/S-Log3»). x = código/1023.
    public static double SLog3ToLin(double x) => x >= 171.2102946929 / 1023.0
        ? Math.Pow(10, (x * 1023.0 - 420.0) / 261.5) * (0.18 + 0.01) - 0.01
        : (x * 1023.0 - 95.0) * 0.01125 / (171.2102946929 - 95.0);

    public static double LinToSLog3(double lin) => lin >= 0.01125
        ? (420.0 + Math.Log10((lin + 0.01) / (0.18 + 0.01)) * 261.5) / 1023.0
        : (lin * (171.2102946929 - 95.0) / 0.01125 + 95.0) / 1023.0;

    // ---- Panasonic V-Log (Panasonic, «V-Log/V-Gamut Reference manual»). x = código/1023.
    const double VB = 0.00873, VC = 0.241514, VD = 0.598206;
    public static double VLogToLin(double x) => x < 0.181 ? (x - 0.125) / 5.6 : Math.Pow(10, (x - VD) / VC) - VB;
    public static double LinToVLog(double lin) => lin < 0.01 ? 5.6 * lin + 0.125 : VC * Math.Log10(lin + VB) + VD;

    // ---- Canon Log 3 (Canon, «Canon Log Gamma Curves – Description of the Canon Log, Canon Log 2 and Canon Log 3»).
    // x = nivel de video (IRE/100); la fórmula da luz/0.9 (reflectancia del 90 % = 1.0).
    public static double CLog3ToLin(double x)
    {
        double o = x < 0.097465473 ? -(Math.Pow(10, (0.12783901 - x) / 0.36726845) - 1) / 14.98325
            : x <= 0.15277891 ? (x - 0.12512219) / 1.9754798
            : (Math.Pow(10, (x - 0.12240537) / 0.36726845) - 1) / 14.98325;
        return o * 0.9;
    }

    public static double LinToCLog3(double lin)
    {
        double o = lin / 0.9;
        return o < -0.014 ? 0.12783901 - 0.36726845 * Math.Log10(-14.98325 * o + 1)
            : o <= 0.014 ? 1.9754798 * o + 0.12512219
            : 0.36726845 * Math.Log10(14.98325 * o + 1) + 0.12240537;
    }

    // ---- Fujifilm F-Log (Fujifilm, «F-Log Data Sheet», la F-Log original; F-Log2 es otra curva). x = código/1023.
    const double FA = 0.555556, FB = 0.009468, FC = 0.344676, FD = 0.790453, FE = 8.735631, FF = 0.092864, FCut2 = 0.100537775223865;
    public static double FLogToLin(double x) => x >= FCut2 ? (Math.Pow(10, (x - FD) / FC) - FB) / FA : (x - FF) / FE;
    public static double LinToFLog(double lin) => lin >= 0.00089 ? FC * Math.Log10(FA * lin + FB) + FD : FE * lin + FF;

    // ---- Nikon N-Log (Nikon, «N-Log Specification Document»), sobre el código de 10 bits.
    public static double NLogToLin(double x)
    {
        double y = x * 1023.0;
        return y < 452.0 ? Math.Pow(y / 650.0, 3) - 0.0075 : Math.Exp((y - 619.0) / 150.0);
    }

    public static double LinToNLog(double lin) =>
        (lin < 0.328 ? 650.0 * Math.Cbrt(lin + 0.0075) : 150.0 * Math.Log(lin) + 619.0) / 1023.0;

    // ---- DJI D-Log (DJI, «White Paper on D-Log and D-Gamut of DJI Cinema Color System»). x = código/1023.
    // Es la D-Log de las Zenmuse/Ronin; la «D-Log M» de los Osmo y Mini no tiene fórmula publicada.
    public static double DLogToLin(double x) => x <= 0.14 ? (x - 0.0929) / 6.025 : (Math.Pow(10, 3.89616 * x - 2.27752) - 0.0108) / 0.9892;
    public static double LinToDLog(double lin) => lin <= 0.0078 ? 6.025 * lin + 0.0929 : (Math.Log10(lin * 0.9892 + 0.0108) + 2.27752) / 3.89616;

    // ================================================================ gamas (primarios xy, blanco D65 en todas)

    public sealed record Gamut(string Name, double Rx, double Ry, double Gx, double Gy, double Bx, double By);

    public static readonly Gamut Rec709 = new("Rec.709", 0.640, 0.330, 0.300, 0.600, 0.150, 0.060);
    /// <summary>Sony S-Gamut3.Cine (documento de Sony).</summary>
    public static readonly Gamut SGamut3Cine = new("S-Gamut3.Cine", 0.766, 0.275, 0.225, 0.800, 0.089, -0.087);
    /// <summary>Panasonic V-Gamut (V-Log/V-Gamut Reference manual).</summary>
    public static readonly Gamut VGamut = new("V-Gamut", 0.730, 0.280, 0.165, 0.840, 0.100, -0.030);
    /// <summary>Canon Cinema Gamut (documento de Canon).</summary>
    public static readonly Gamut CinemaGamut = new("Cinema Gamut", 0.740, 0.270, 0.170, 1.140, 0.080, -0.100);
    /// <summary>F-Gamut y N-Gamut: sus fabricantes dicen que son los primarios de BT.2020.</summary>
    public static readonly Gamut Rec2020 = new("BT.2020", 0.708, 0.292, 0.170, 0.797, 0.131, 0.046);
    /// <summary>DJI D-Gamut (white paper de DJI).</summary>
    public static readonly Gamut DGamut = new("D-Gamut", 0.71, 0.31, 0.21, 0.88, 0.09, -0.08);

    public static Gamut GamutOf(LogCurve c) => c switch
    {
        LogCurve.SLog3 => SGamut3Cine,
        LogCurve.VLog => VGamut,
        LogCurve.CLog3 => CinemaGamut,
        LogCurve.FLog or LogCurve.NLog => Rec2020,
        LogCurve.DLog => DGamut,
        _ => Rec709,
    };

    const double Wx = 0.3127, Wy = 0.3290;

    /// <summary>Matriz RGB → XYZ de unos primarios con blanco D65 (la «NPM» de SMPTE RP 177).</summary>
    public static double[,] Npm(Gamut g)
    {
        double[] X(double x, double y) => new[] { x / y, 1.0, (1 - x - y) / y };
        var r = X(g.Rx, g.Ry); var gg = X(g.Gx, g.Gy); var b = X(g.Bx, g.By); var w = X(Wx, Wy);
        var p = new double[3, 3];
        for (int i = 0; i < 3; i++) { p[i, 0] = r[i]; p[i, 1] = gg[i]; p[i, 2] = b[i]; }
        var s = Mul(Inv(p), w);
        var m = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) m[i, j] = p[i, j] * s[j];
        return m;
    }

    /// <summary>De la gama de la cámara a Rec.709 (mismo blanco D65: sin adaptación).</summary>
    public static double[,] ToRec709(Gamut from) => Mul(Inv(Npm(Rec709)), Npm(from));

    public static double[] Mul(double[,] m, double[] v) => new[]
    {
        m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2],
        m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2],
        m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2],
    };

    public static double[,] Mul(double[,] a, double[,] b)
    {
        var m = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) m[i, j] += a[i, k] * b[k, j];
        return m;
    }

    public static double[,] Inv(double[,] m)
    {
        double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
        double A = e * i - f * h, B = -(d * i - f * g), C = d * h - e * g;
        double det = a * A + b * B + c * C;
        return new double[3, 3]
        {
            { A / det, -(b * i - c * h) / det, (b * f - c * e) / det },
            { B / det, (a * i - c * g) / det, -(a * f - c * d) / det },
            { C / det, -(a * h - b * g) / det, (a * e - b * d) / det },
        };
    }
}

/// <summary>
/// Arma los LUT incluidos: cada Log → Rec.709 (gamma 2.4) con una curva suave de cine (los altos no se queman de golpe),
/// y cuatro looks de Corillo sobre una imagen ya normal. Las pruebas comprueban que los .cube de la carpeta «luts» son
/// exactamente lo que sale de aquí (para regenerarlos: SP4_REGENERAR_LUTS=1 dotnet test).
/// </summary>
public static class LutFactory
{
    public const int Size = 33;

    /// <summary>A qué nivel de 709 (gamma 2.4) llega la cartulina gris del 18 %: lo normal en una cámara en Rec.709 (≈0.41).</summary>
    public const double GrayTarget = 0.42;
    /// <summary>Hasta aquí (luz de pantalla) la curva es recta; de ahí el hombro se acerca a 1 sin quemar de golpe.</summary>
    public const double Knee = 0.5;

    /// <summary>Cuánto se apaga el color en las sombras: k = y / (y + esto), con y la luz de pantalla.</summary>
    public const double ShadowChroma = 0.004;

    /// <summary>Exposición: 18 % → <see cref="GrayTarget"/> (en la parte recta de la curva).</summary>
    public static readonly double Exposure = Math.Pow(GrayTarget, 2.4) / 0.18;

    /// <summary>Hombro de cine: recto hasta la rodilla y luego exponencial hacia 1 (pendiente continua).</summary>
    public static double ToneMap(double x)
    {
        if (x <= Knee) return Math.Max(0, x);
        double room = 1 - Knee;
        return Knee + room * (1 - Math.Exp(-(x - Knee) / room));
    }

    /// <summary>Rec.709 con gamma 2.4 (BT.1886): luz de pantalla → nivel.</summary>
    public static double Encode709(double y) => Math.Pow(Math.Clamp(y, 0, 1), 1 / 2.4);
    public static double Decode709(double v) => Math.Pow(Math.Clamp(v, 0, 1), 2.4);

    /// <summary>Colores fuera de 709 (un rojo de la cámara más puro que lo que 709 puede mostrar): se lavan hacia el gris de su misma luz en vez de cortarse (no cambia el tono).</summary>
    static double[] FitGamut(double[] c)
    {
        double y = 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
        double min = Math.Min(c[0], Math.Min(c[1], c[2]));
        if (min >= 0) return c;
        if (y <= 0) return new[] { 0.0, 0.0, 0.0 };
        double t = y / (y - min);
        return new[] { y + (c[0] - y) * t, y + (c[1] - y) * t, y + (c[2] - y) * t };
    }

    /// <summary>Nivel de video en Log → nivel en Rec.709.</summary>
    public static Func<double, double, double, (double, double, double)> LogTo709(LogCurve curve)
    {
        var m = LogCurves.ToRec709(LogCurves.GamutOf(curve));
        return (r, g, b) =>
        {
            var lin = new[] { LogCurves.ToLinear(curve, r), LogCurves.ToLinear(curve, g), LogCurves.ToLinear(curve, b) };
            var c = FitGamut(LogCurves.Mul(m, lin));
            double R = ToneMap(c[0] * Exposure), G = ToneMap(c[1] * Exposure), B = ToneMap(c[2] * Exposure);
            // En las sombras el color se va apagando poco a poco hacia el gris (k = y / (y + 0.004): 97 % del color en el
            // gris medio, 88 % en una sombra de 0.23, nada en el negro). En Log las sombras son casi todo ruido de color, y
            // así el cubo de 33 no le pone tinte al gris al interpolar entre sus puntos (medido: ≤ 3.5/255 en toda la rampa).
            double y = 0.2126 * R + 0.7152 * G + 0.0722 * B, k = y / (y + ShadowChroma);
            R = y + (R - y) * k; G = y + (G - y) * k; B = y + (B - y) * k;
            return (Encode709(R), Encode709(G), Encode709(B));
        };
    }

    static double Smooth(double e0, double e1, double x) { double t = Math.Clamp((x - e0) / (e1 - e0), 0, 1); return t * t * (3 - 2 * t); }
    /// <summary>Recorte suave arriba: desde 0.9 se acerca a 1 sin cortar.</summary>
    static double SoftClip(double v) => v <= 0.9 ? Math.Max(0, v) : 0.9 + 0.1 * Math.Tanh((v - 0.9) / 0.1);
    static double Luma(double r, double g, double b) => 0.2126 * r + 0.7152 * g + 0.0722 * b;

    static (double, double, double) Saturate(double r, double g, double b, double k)
    {
        double y = Luma(r, g, b);
        return (y + (r - y) * k, y + (g - y) * k, y + (b - y) * k);
    }

    /// <summary>Tinte en luz lineal (cálido o frío), más suave en los blancos para que el blanco siga casi blanco.</summary>
    static (double, double, double) Tint(double r, double g, double b, double kr, double kg, double kb)
    {
        double w = 0.55 * Smooth(0.65, 1.0, Math.Max(r, Math.Max(g, b)));
        double R = Decode709(r) * (kr + (1 - kr) * w), G = Decode709(g) * (kg + (1 - kg) * w), B = Decode709(b) * (kb + (1 - kb) * w);
        return (Encode709(SoftClip(R)), Encode709(SoftClip(G)), Encode709(SoftClip(B)));
    }

    public static (double, double, double) Warm(double r, double g, double b)
    {
        var (R, G, B) = Tint(r, g, b, 1.07, 1.0, 0.84);
        return Saturate(R, G, B, 1.05);
    }

    public static (double, double, double) Cool(double r, double g, double b)
    {
        var (R, G, B) = Tint(r, g, b, 0.88, 0.985, 1.07);
        return Saturate(R, G, B, 1.0);
    }

    /// <summary>Negros un poco levantados, blancos un poco bajados y un poco de contraste en el medio (no se ve lavado).</summary>
    public static (double, double, double) SoftContrast(double r, double g, double b)
    {
        static double C(double x) => 0.035 + 0.93 * (x + 0.6 * x * (1 - x) * (x - 0.5));
        return Saturate(C(r), C(g), C(b), 0.95);
    }

    /// <summary>
    /// Para jugar de noche con luces RGB: levanta las sombras (se ve la cara con poca luz) y calma los colores muy puros y
    /// brillantes (las tiras LED moradas o azules que lo pintan todo), sin tocar los colores normales de la piel.
    /// </summary>
    public static (double, double, double) GamerNight(double r, double g, double b)
    {
        static double Lift(double x) => 0.03 + 0.97 * Math.Pow(Math.Clamp(x, 0, 1), 0.85);
        double R = Lift(r), G = Lift(g), B = Lift(b);
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
        double sat = max > 1e-6 ? (max - min) / max : 0;
        double k = 1 - 0.45 * Smooth(0.5, 1.0, sat) * Smooth(0.3, 0.9, max);
        return Saturate(R, G, B, k);
    }

    public static Func<double, double, double, (double, double, double)> For(BuiltInLut lut) => lut.Key switch
    {
        "slog3" => LogTo709(LogCurve.SLog3),
        "vlog" => LogTo709(LogCurve.VLog),
        "clog3" => LogTo709(LogCurve.CLog3),
        "flog" => LogTo709(LogCurve.FLog),
        "nlog" => LogTo709(LogCurve.NLog),
        "dlog" => LogTo709(LogCurve.DLog),
        "calido" => Warm,
        "frio" => Cool,
        "contraste-suave" => SoftContrast,
        "noche-gamer" => GamerNight,
        _ => (r, g, b) => (r, g, b),
    };

    public static CubeLut Build(BuiltInLut lut) => CubeLut.Generate(Size, For(lut), $"Streamer Pro 4 - {lut.Name} ({lut.Description.Replace("→", "->")})");

    /// <summary>El texto del .cube tal cual va en la carpeta «luts».</summary>
    public static string CubeText(BuiltInLut lut)
    {
        var comments = new List<string>
        {
            "Streamer Pro 4 (Corillo) - generado por StreamerPro4.Core/LogCurves.cs (LutFactory). GPL-3.0-or-later.",
        };
        if (lut.Group == BuiltInLut.GroupCamera)
        {
            comments.Add("Formula publicada del fabricante; entrada en nivel de video (rango limitado, lo que entrega OBS).");
            comments.Add($"Salida Rec.709 gamma 2.4; gris del 18 por ciento a {GrayTarget:0.00}; hombro suave desde {Knee:0.0} de luz de pantalla.");
        }
        else comments.Add("Look de Corillo sobre una imagen ya normal (Rec.709).");
        return Build(lut).ToCubeText(comments);
    }
}
