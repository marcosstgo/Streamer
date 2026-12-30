namespace StreamerPro4.Core;

/// <summary>Una letra de las que trae la app: su nombre dentro del archivo (Assets/Titulos) y su familia para agruparlas.</summary>
public sealed record TitleFont(string Id, string Family, string Group, bool Bold = false);

/// <summary>Cómo se pinta el relleno: liso, de arriba abajo, con una ola de dos colores, el segundo color en la última línea, metal con reflejos, o en franjas como un juego viejo.</summary>
public enum TitleFill { Solid, Vertical, Wave, LastLine, Gold, Steps }

/// <summary>Un estilo: su letra, medidas (para un cuadro de 1920 de ancho) y colores de fábrica. El movimiento está en <see cref="TitleMotion"/>.</summary>
public sealed record TitleStyle(string Id, string Font, double Size, double Line, double Spacing, TitleFill Fill, string A, string B, string C)
{
    /// <summary>Velo oscuro detrás de las letras (para que se lean) y resplandor de color.</summary>
    public double Shade { get; init; } = .45;
    public double Glow { get; init; }
    /// <summary>Copia sólida corrida detrás (relieve), en píxeles; con (0,0) es el tubo apagado del neón.</summary>
    public (double X, double Y)? Drop { get; init; }
    public string DropColor { get; init; } = "#1A0A3A";
    public bool Left { get; init; }
    /// <summary>¿Se ven el segundo color y el del brillo? (La ventana solo ofrece los que hacen algo.)</summary>
    public bool UsesB => Fill != TitleFill.Solid || Id is Titles.Elegant or Titles.Modern or Titles.Typewriter or Titles.Block or Titles.Scanner or Titles.Gamer or Titles.Ribbons or Titles.Countdown;
    public bool UsesC => Glow > 0 || Id is Titles.Glass or Titles.Ribbons;
    /// <summary>Siempre en mayúsculas.</summary>
    public bool Upper { get; init; }
    /// <summary>Tamaño de lo que se escribe después de la primera línea (veces el del título); 0 = todo igual.</summary>
    public double Sub { get; init; }
    /// <summary>Lleva un reloj que cuenta hacia atrás.</summary>
    public bool Counts => Id == Titles.Countdown;
}

/// <summary>
/// «Título»: una fuente de imagen (<see cref="SourceKind.Image"/>) sin archivo y con el ajuste «titulo». Así una versión vieja de la
/// app que abra la escena no enseña nada ahí, pero no pierde la fuente, y en el vertical va como cualquier imagen.
/// </summary>
public static class Titles
{
    public const string Key = "titulo", Text = "titulo_texto", Font = "titulo_letra", ColorA = "titulo_a", ColorB = "titulo_b", ColorC = "titulo_c", Animated = "titulo_animado", Minutes = "titulo_minutos";
    /// <summary>El cuadro del título. Es fijo: cambiar el texto o el estilo no mueve lo que ya se acomodó en la escena.</summary>
    public const int Width = 1920, Height = 640;
    public const int MaxText = 90, MaxLines = 3, MaxMinutes = 99, DefaultMinutes = 5;
    public const string Elegant = "elegante", Modern = "moderno", Neon = "neon", Cinema = "cine", Cheerful = "alegre", Impact = "impacto", Wave = "ola", Spin = "giro", Typewriter = "maquina",
        Block = "bloque", Signature = "firma", Scanner = "escaner", Gold = "oro", Arcade = "arcade", Code = "codigo",
        Gamer = "gamer", Glass = "vidrio", Ribbons = "cintas", Countdown = "cuenta";

    const string White = "#FFFFFF", Orange = "#FF5A1F", Blue = "#2F63FF";

    public static readonly TitleFont[] Fonts =
    {
        new("outfit", "Outfit", "moderna", true), new("montserrat", "SP4 Montserrat", "moderna"), new("sora", "SP4 Sora", "moderna"), new("righteous", "Righteous", "moderna"),
        new("playfair", "SP4 Playfair", "elegante"), new("cinzel", "SP4 Cinzel", "elegante"), new("abril", "Abril Fatface", "elegante"), new("limelight", "Limelight", "elegante"),
        new("bebas", "Bebas Neue", "fuerte"), new("anton", "Anton", "fuerte"), new("oswald", "SP4 Oswald", "fuerte"), new("archivo", "Archivo Black", "fuerte"), new("bangers", "Bangers", "fuerte"),
        new("russo", "Russo One", "gamer"), new("audiowide", "Audiowide", "gamer"), new("arcade", "Press Start 2P", "gamer"), new("sharetech", "Share Tech Mono", "gamer"), new("tiltneon", "SP4 TiltNeon", "gamer"),
        new("greatvibes", "Great Vibes", "manuscrita"), new("pacifico", "Pacifico", "manuscrita"), new("kaushan", "Kaushan Script", "manuscrita"), new("courier", "Courier Prime", "manuscrita", true),
    };

    /// <summary>En orden: la posición es el número que recibe la tarjeta de video (los nuevos, al final).</summary>
    public static readonly TitleStyle[] Styles =
    {
        new(Elegant, "playfair", 250, 1.12, 0, TitleFill.Solid, White, "#FFB489", "#FFC9A8") { Glow = .10 },
        new(Modern, "outfit", 168, 1.2, 0, TitleFill.Solid, White, Orange, White) { Shade = .4, Left = true },
        new(Neon, "tiltneon", 235, 1.2, 0, TitleFill.Solid, "#FFE9DC", Orange, "#FF7A45") { Shade = .55, Glow = 1.05, Drop = (0, 0), DropColor = "#3A2A3F" },
        new(Cinema, "cinzel", 128, 1.35, .125, TitleFill.Vertical, White, "#FFD9BF", Orange) { Shade = .5, Glow = .16 },
        new(Cheerful, "pacifico", 220, 1.35, 0, TitleFill.Vertical, "#FFE2CF", Orange, White) { Shade = .2, Drop = (0, 9), DropColor = "#7A2408" },
        new(Impact, "bebas", 270, .95, .015, TitleFill.LastLine, White, Orange, White) { Shade = .5, Drop = (8, 8) },
        new(Wave, "outfit", 300, 1.12, 0, TitleFill.Wave, "#FF7A3D", "#9DB8FF", White) { Shade = .75, Glow = .12 },
        new(Spin, "righteous", 300, 1.12, .013, TitleFill.Vertical, "#FFE7D6", "#FF7A3D", White) { Shade = .55, Drop = (0, 10), DropColor = "#7A2408" },
        new(Typewriter, "courier", 190, 1.2, 0, TitleFill.Solid, "#FFF3E8", Orange, Orange) { Shade = .6 },
        new(Block, "anton", 250, 1.2, .028, TitleFill.Solid, White, Orange, White) { Shade = 0, DropColor = "#0B1024" },
        new(Signature, "greatvibes", 330, 1.05, 0, TitleFill.Solid, White, Orange, "#FF7A45") { Glow = .16 },
        new(Scanner, "audiowide", 170, 1.3, 0, TitleFill.Solid, "#EAF2FF", Orange, Blue) { Shade = .5, Glow = .30 },
        new(Gold, "abril", 300, 1.12, 0, TitleFill.Gold, "#FFF1C4", "#D8922E", "#FFE3A8") { Shade = .6, Glow = .12, Drop = (4, 7), DropColor = "#4A2508" },
        new(Arcade, "arcade", 190, 1.3, 0, TitleFill.Steps, "#FFE3C2", Orange, White) { Shade = .25, Drop = (15, 15), DropColor = "#1B2FA8" },
        new(Code, "sharetech", 210, 1.15, 0, TitleFill.Solid, "#F1F6FF", Orange, "#5B8CFF") { Shade = .6, Glow = .25 },
        new(Gamer, "russo", 215, 1.2, .028, TitleFill.Solid, White, "#FF3A1A", "#1FB6FF") { Shade = .5, Glow = .22, Upper = true },
        new(Glass, "sora", 158, 1.2, 0, TitleFill.LastLine, White, "#FFD9C6", Orange) { Shade = .3, DropColor = "#141B2B", Sub = .38 },
        new(Ribbons, "oswald", 118, 1.2, 0, TitleFill.Solid, White, Orange, "#2450E0") { Shade = 0, Upper = true },
        new(Countdown, "outfit", 92, 1.2, 0, TitleFill.Solid, White, Orange, White) { Shade = .4, DropColor = "#0B1024" },
    };

    public static bool Is(SourceConfig c) => c.Kind == SourceKind.Image && c.Settings.ContainsKey(Key);

    /// <summary>Lo guardado tal cual: vacío = lo del estilo.</summary>
    public static string Get(SourceConfig c, string key) => c.Settings.TryGetValue(key, out var v) ? v : "";

    public static int IndexOf(SourceConfig c) => Math.Max(0, Array.FindIndex(Styles, s => s.Id == Get(c, Key)));
    public static TitleStyle StyleOf(SourceConfig c) => Styles[IndexOf(c)];
    public static string TextOf(SourceConfig c) => Clean(Get(c, Text));
    /// <summary>La letra escogida; si no hay (o es de una versión más nueva), la del estilo.</summary>
    public static TitleFont FontOf(SourceConfig c) => FontById(Get(c, Font)) ?? FontById(StyleOf(c).Font)!;
    public static TitleFont? FontById(string id) => Array.Find(Fonts, f => f.Id == id);
    public static string ColorOf(SourceConfig c, string key)
    {
        var s = StyleOf(c);
        return BorderPalette.Normalize(Get(c, key)) ?? (key == ColorA ? s.A : key == ColorB ? s.B : s.C);
    }
    public static bool IsAnimated(SourceConfig c) => Get(c, Animated) != "false";
    /// <summary>Los minutos de la cuenta regresiva.</summary>
    public static int MinutesOf(SourceConfig c) => int.TryParse(Get(c, Minutes), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int m) ? Math.Clamp(m, 1, MaxMinutes) : DefaultMinutes;
    /// <summary>«#RRGGBB» a 0xRRGGBB sin crear texto nuevo: se usa al dibujar cada cuadro, letra por letra.</summary>
    public static int Rgb(string hex) => int.Parse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Tal como se dibuja: sin espacios de más, hasta <see cref="MaxLines"/> líneas y <see cref="MaxText"/> letras (sin partir un emoji ni un acento).</summary>
    public static string Clean(string text)
    {
        var lines = text.Replace("\r", "").Replace('\t', ' ').Split('\n').Select(l => string.Join(' ', l.Split(' ', StringSplitOptions.RemoveEmptyEntries))).Where(l => l.Length > 0).ToList();
        if (lines.Count > MaxLines) lines = lines.Take(MaxLines - 1).Append(string.Join(' ', lines.Skip(MaxLines - 1))).ToList();
        string all = string.Join('\n', lines);
        var si = new System.Globalization.StringInfo(all);
        return si.LengthInTextElements <= MaxText ? all : si.SubstringByTextElements(0, MaxText).TrimEnd();
    }

    /// <summary>font y colores vacíos = los del estilo (así al cambiar de estilo cambian con él).</summary>
    public static void Set(SourceConfig c, string style, string text, string font = "", string a = "", string b = "", string glow = "", bool animated = true, int minutes = DefaultMinutes)
    {
        c.Settings[Key] = Styles.Any(s => s.Id == style) ? style : Elegant;
        c.Settings[Text] = Clean(text);
        c.Settings[Font] = FontById(font)?.Id ?? "";
        c.Settings[ColorA] = BorderPalette.Normalize(a) ?? "";
        c.Settings[ColorB] = BorderPalette.Normalize(b) ?? "";
        c.Settings[ColorC] = BorderPalette.Normalize(glow) ?? "";
        c.Settings[Animated] = animated ? "true" : "false";
        c.Settings[Minutes] = Math.Clamp(minutes, 1, MaxMinutes).ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static void Copy(SourceConfig from, SourceConfig to) =>
        Set(to, StyleOf(from).Id, Get(from, Text), Get(from, Font), Get(from, ColorA), Get(from, ColorB), Get(from, ColorC), IsAnimated(from), MinutesOf(from));
}

/// <summary>Reparte el texto en líneas y escoge el tamaño para que nunca se salga del cuadro.</summary>
public static class TitleFit
{
    /// <summary>Lo que se deja libre a cada lado para el resplandor y el movimiento.</summary>
    public const double MarginX = 90, MarginY = 40;

    /// <param name="width">Ancho de una línea con la letra a tamaño 1.</param>
    /// <param name="size">El tamaño del estilo: nunca crece más que eso.</param>
    /// <param name="line">Separación entre líneas (veces el tamaño).</param>
    /// <param name="glyph">Alto de una línea de tilde a rabito (veces el tamaño).</param>
    public static (string[] Lines, double Size) Fit(string text, Func<string, double> width, double size, double line, double glyph, double boxW = Titles.Width, double boxH = Titles.Height)
    {
        double maxW = boxW - 2 * MarginX, maxH = boxH - 2 * MarginY;
        double SizeOf(string[] ls) => Math.Min(size, Math.Min(maxW / Math.Max(1e-6, ls.Max(width)), maxH / (glyph + line * (ls.Length - 1))));
        var best = text.Split('\n');
        double s = SizeOf(best);
        if (best.Length > 1 || s >= size * .999) return (best, s); // las líneas que puso la persona se respetan
        var words = text.Split(' ');
        for (int n = 2; n <= Math.Min(Titles.MaxLines, words.Length); n++)
        {
            var ls = Balance(words, n, width);
            double t = SizeOf(ls);
            if (t > s * 1.08) (best, s) = (ls, t); // otra línea solo si de verdad la agranda
        }
        return (best, s);
    }

    /// <summary>Las palabras en n líneas, con la más larga lo más corta posible.</summary>
    static string[] Balance(string[] words, int n, Func<string, double> width)
    {
        string Join(int from, int to) => string.Join(' ', words[from..to]);
        string[]? best = null;
        double least = double.MaxValue;
        void Try(int from, int left, List<string> so, double longest)
        {
            if (longest >= least) return;
            if (left == 1)
            {
                string last = Join(from, words.Length);
                longest = Math.Max(longest, width(last));
                if (longest < least) (best, least) = (so.Append(last).ToArray(), longest);
                return;
            }
            for (int to = from + 1; to <= words.Length - left + 1; to++)
            {
                string l = Join(from, to);
                so.Add(l);
                Try(to, left - 1, so, Math.Max(longest, width(l)));
                so.RemoveAt(so.Count - 1);
            }
        }
        Try(0, n, new List<string>(), 0);
        return best!;
    }
}
