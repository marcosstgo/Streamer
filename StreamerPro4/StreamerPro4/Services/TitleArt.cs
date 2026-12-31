using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>
/// Convierte un título guardado en lo que sube a la tarjeta: reparte el texto, mide cada letra y las pinta una sola vez en una hoja
/// (nítida, desenfocada y con resplandor). Todo se hace al crear o cambiar el título; mientras está al aire no se vuelve a tocar.
/// </summary>
public static class TitleArt
{
    /// <summary>Margen de cada letra y desenfoques, en veces el tamaño de la letra.</summary>
    const double Pad = .42, SoftBlur = .031, GlowBlur = .11;

    /// <summary>Más detalle en un lienzo de 1440p o 4K, para que las letras sigan nítidas.</summary>
    public static double CanvasDensity => Math.Clamp(Math.Min(ObsEngine.Canvas.W, ObsEngine.Canvas.H) / 1080.0, 1, 2);

    static readonly Dictionary<string, Typeface> Faces = new();
    public static FontFamily Family(TitleFont f) =>
        new(new Uri("pack://application:,,,/"), $"./Assets/{(f.Id == "outfit" ? "Fonts" : "Titulos")}/#{f.Family}, Segoe UI, Segoe UI Emoji");
    static Typeface Face(TitleFont f)
    {
        lock (Faces)
            return Faces.TryGetValue(f.Id, out var t) ? t : Faces[f.Id] = new Typeface(Family(f), FontStyles.Normal, f.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
    }

    static FormattedText Measure(string s, Typeface face, double size) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White, 1);

    /// <param name="before">El dibujo que ya tiene: si solo cambió un color se usa la misma hoja.</param>
    /// <param name="loop">Para una muestra: cada cuántos segundos vuelve a entrar.</param>
    public static TitleArtwork Build(SourceConfig c, double density, TitleArtwork? before = null, double loop = 0)
    {
        int index = Titles.IndexOf(c);
        var style = Titles.Styles[index];
        var font = Titles.FontOf(c);
        string text = Titles.TextOf(c), key = string.Join('|', style.Id, font.Id, density.ToString(CultureInfo.InvariantCulture), text);
        static int Rgb(string hex) => Convert.ToInt32(hex[1..], 16);
        int a = Rgb(Titles.ColorOf(c, Titles.ColorA)), b = Rgb(Titles.ColorOf(c, Titles.ColorB)), glow = Rgb(Titles.ColorOf(c, Titles.ColorC));
        bool animated = Titles.IsAnimated(c);
        int seconds = Titles.MinutesOf(c) * 60;
        if (before?.SheetKey == key)
            return before with { A = a, B = b, C = glow, Animated = animated, Loop = loop, Plan = before.Plan.Clock is { } old && old.Seconds != seconds ? before.Plan with { Clock = old with { Seconds = seconds } } : before.Plan };
        if (text.Length == 0) return new TitleArtwork(index, new TitlePlan(Array.Empty<TitleLetter>(), Array.Empty<TitleLine>(), style.Size), Array.Empty<TitleGlyph>(), 0, 0, Array.Empty<byte>(), (float)density, a, b, glow, animated, key, loop);

        if (style.Upper) text = text.ToUpperInvariant();
        bool ribbon = style.Id == Titles.Ribbons;
        if (ribbon) text = text.Replace('\n', ' ') + "   •   "; // en una cinta la frase va seguida y se repite
        // La parte del cuadro donde va la frase: el vidrio necesita sitio alrededor y el reloj va debajo.
        var (areaW, areaY, areaH) = style.Id == Titles.Glass ? (1740.0, 45.0, 550.0) : style.Counts ? (Titles.Width, 0.0, 215.0) : (Titles.Width, 0.0, Titles.Height);
        string[] small = Array.Empty<string>();
        if (style.Sub > 0 && text.Split('\n') is { Length: > 1 } parts) (text, small) = (parts[0], parts[1..]);
        string whole = string.Concat(small.Prepend(text)).Replace("\n", "");

        // El tamaño y las líneas. Se mide con la letra a 100 y se escala: el ancho no cambia de forma con el tamaño.
        var face = Face(font);
        const double M = 100;
        double Width(string s) => Measure(s, face, M).WidthIncludingTrailingWhitespace / M + (Joined(s) ? 0 : style.Spacing) * (new StringInfo(s).LengthInTextElements - 1);
        var (up, down) = Ink(whole, face);
        double apart = Math.Max(style.Line, (up + down) * 1.02); // que una coma no toque la tilde de la línea de abajo
        var (lines, size) = ribbon ? (new[] { text }, style.Size) : TitleFit.Fit(text, Width, style.Size, apart, up + down, areaW, areaH);
        double tiny = 0;
        if (small.Length > 0)
        {
            tiny = Math.Min(size * style.Sub, (areaW - 2 * TitleFit.MarginX) / Math.Max(1e-6, small.Max(Width)));
            double tall = size * (up + down + apart * (lines.Length - 1) + .20) + tiny * (up + down + apart * (small.Length - 1)), shrink = Math.Min(1, (areaH - 2 * TitleFit.MarginY) / tall);
            (size, tiny) = (size * shrink, tiny * shrink);
        }
        int big = lines.Length;
        lines = lines.Concat(small).ToArray();
        double SizeOf(int j) => j < big ? size : tiny;
        // De la primera línea a cada una.
        var fall = new double[lines.Length];
        for (int j = 1; j < fall.Length; j++) fall[j] = fall[j - 1] + (j < big ? size * apart : j == big ? size * (down + .20) + tiny * up : tiny * apart);
        double cap = Ink("H", face).Up * size, end = down * SizeOf(lines.Length - 1);
        // Centrado por las mayúsculas, pero sin que una tilde o un rabito se acerquen al borde.
        double first = areaY + (areaH - cap - fall[^1]) / 2 + cap;
        first = Math.Min(first, areaY + areaH - TitleFit.MarginY - end - fall[^1]);
        first = Math.Max(first, areaY + TitleFit.MarginY + up * size);

        double widest = lines.Select((l, j) => Width(l) * SizeOf(j)).Max();
        int word = 0;
        var cells = new Dictionary<(string, double), Cell>();
        var letters = new List<TitleLetter>();
        var placed = new List<(Cell Cell, float Left, float Top)>();
        var rows = new TitleLine[lines.Length];
        for (int j = 0; j < lines.Length; j++)
        {
            double own = SizeOf(j), px = own * density;
            int pad = (int)Math.Ceiling(px * Pad);
            double w = Width(lines[j]) * own, x0 = (Titles.Width - (style.Left ? widest : w)) / 2, line = Math.Round((first + fall[j]) * density) / density;
            rows[j] = new TitleLine(x0, x0 + w, line, cap / size * own);
            if (Joined(lines[j]))
            {
                Add(lines[j], x0);
                word++;
                continue;
            }
            string upTo = "";
            var each = StringInfo.GetTextElementEnumerator(lines[j]);
            while (each.MoveNext())
            {
                string ch = each.GetTextElement();
                upTo += ch;
                if (ch == " ") { word++; continue; }
                // El puesto sale de lo que ocupa la línea hasta aquí: así cada par de letras se junta como la tipografía manda.
                Add(ch, x0 + (Width(upTo) - Measure(ch, face, M).WidthIncludingTrailingWhitespace / M) * own);
            }
            word++;

            void Add(string ch, double at)
            {
                if (!cells.TryGetValue((ch, own), out var cell)) cells[(ch, own)] = cell = new Cell(Measure(ch, face, px), pad, px);
                double pen = Math.Round(at * density);
                var box = cell.Box;
                letters.Add(new TitleLetter((pen + box.X + box.Width / 2) / density, line + (box.Y + box.Height / 2) / density, box.Width / density, j, word, letters.Count));
                placed.Add((cell, (float)((pen + cell.OffX) / density), (float)(line + cell.OffY / density)));
            }
        }

        var (clock, figures) = style.Counts ? Clock(c, density, seconds) : (null, Array.Empty<Cell>());
        var all = cells.Values.Concat(figures).ToArray();
        var (sheetW, sheetH) = Pack(all);
        var sheet = Render(all, sheetW, sheetH);
        var glyphs = placed.Select(p => new TitleGlyph(p.Cell.X, p.Cell.Y, p.Cell.W, p.Cell.H, p.Left, p.Top)).ToArray();
        var plan = new TitlePlan(letters.ToArray(), rows, size) { Low = Math.Max(rows[^1].Base, placed.Select(p => p.Top + (p.Cell.H - p.Cell.Pad) / density).DefaultIfEmpty(0).Max()), High = Math.Min(rows[0].Base - cap, placed.Select(p => p.Top + p.Cell.Pad / density).DefaultIfEmpty(1e4).Min()),
            SubY = small.Length > 0 ? (rows[big - 1].Base + down * size + rows[big].Base - up * tiny) / 2 : 1e5, Repeat = ribbon ? (Width(text) + style.Spacing) * size : 0, Clock = clock };
        var digits = figures.Select(f => new TitleGlyph(f.X, f.Y, f.W, f.H, (float)((f.OffX - f.Box.X - f.Box.Width / 2) / density), (float)(f.OffY / density))).ToArray();
        // Los dos puntos, a media altura de los números.
        if (digits.Length > 10) digits[10] = digits[10] with { Top = (float)((f10().OffY - (f10().Box.Y + f10().Box.Height / 2) + (figures[0].Box.Y + figures[0].Box.Height / 2)) / density) };
        Cell f10() => figures[10];
        return new TitleArtwork(index, plan, glyphs, sheetW, sheetH, sheet, (float)density, a, b, glow, animated, key, loop) { Digits = digits };
    }

    /// <summary>El reloj de la cuenta: sus números van en la letra escogida o, si no hay, en una alta y estrecha. Todos ocupan lo mismo, para que no bailen.</summary>
    static (TitleClock, Cell[]) Clock(SourceConfig c, double density, int seconds)
    {
        const string All = "0123456789:";
        const double Y0 = 225, Y1 = 545, Around = 30, Gap = 45;
        var face = Face(Titles.FontById(Titles.Get(c, Titles.Font)) ?? Titles.FontById("oswald")!);
        var ink = All[..10].Select(d => Measure(d.ToString(), face, 100).BuildGeometry(new Point()).Bounds).ToArray();
        double wide = ink.Max(b => b.Width) / 100, high = Ink("0123456789", face) is var (u, d2) ? u + d2 : 1, up = Ink("0", face).Up;
        double size = Math.Min((Y1 - Y0 - 2 * Around) / high, (1700 - 2 * Gap - 4 * 26) / (4 * wide)), slot = wide * size + 26, mid = Titles.Width / 2.0;
        double tall = high * size + 2 * Around, y0 = (Y0 + Y1 - tall) / 2, px = size * density;
        var figures = All.Select(ch => new Cell(Measure(ch.ToString(), face, px), (int)Math.Ceiling(px * .12), px)).ToArray();
        return (new TitleClock(new[] { mid - Gap - slot * 1.5, mid - Gap - slot * .5, mid, mid + Gap + slot * .5, mid + Gap + slot * 1.5 }, slot, y0, y0 + tall, Math.Round(((y0 + y0 + tall) / 2 + up * size / 2) * density) / density, seconds), figures);
    }

    /// <summary>¿Letras que cambian de forma según la vecina o van de derecha a izquierda (árabe, hebreo, hindi…)? Sueltas saldrían mal: la línea va en una pieza.</summary>
    static bool Joined(string s) => s.Any(c => c is >= '\u0590' and <= '\u0DFF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFE');

    /// <summary>Lo que el texto sube y baja de la línea (veces el tamaño), con sus tildes y rabitos de verdad.</summary>
    static (double Up, double Down) Ink(string text, Typeface face)
    {
        var t = Measure(text, face, 100);
        var b = t.BuildGeometry(new Point(0, 0)).Bounds;
        return b.IsEmpty ? (.8, .2) : (Math.Max(0, t.Baseline - b.Top) / 100, Math.Max(0, b.Bottom - t.Baseline) / 100);
    }

    /// <summary>Una letra distinta (las repetidas usan la misma). Box: su tinta, medida desde la pluma y la línea.</summary>
    sealed class Cell
    {
        public readonly Geometry Shape;
        public readonly Rect Box;
        public readonly int OffX, OffY, W, H, Pad;
        /// <summary>Tamaño de la letra, en píxeles de la hoja.</summary>
        public readonly double Size;
        public int X, Y;
        public Cell(FormattedText t, int pad, double size)
        {
            (Pad, Size) = (pad, size);
            Shape = t.BuildGeometry(new Point(0, -t.Baseline));
            Shape.Freeze();
            Box = Shape.Bounds;
            if (Box.IsEmpty) { Box = new Rect(0, 0, 0, 0); return; }
            (OffX, OffY) = ((int)Math.Floor(Box.X) - pad, (int)Math.Floor(Box.Y) - pad);
            (W, H) = ((int)Math.Ceiling(Box.Right) + pad - OffX, (int)Math.Ceiling(Box.Bottom) + pad - OffY);
        }
    }

    static (int W, int H) Pack(IEnumerable<Cell> cells)
    {
        const int Max = 4096;
        int x = 0, y = 0, row = 0, w = 0;
        foreach (var c in cells.Where(c => c.W > 0).OrderByDescending(c => c.H))
        {
            if (x > 0 && x + c.W > Max) { y += row; x = row = 0; }
            (c.X, c.Y) = (x, y);
            x += c.W; row = Math.Max(row, c.H); w = Math.Max(w, x);
        }
        return (w, y + row);
    }

    static byte[] Render(IEnumerable<Cell> cells, int w, int h)
    {
        if (w <= 0 || h <= 0) return Array.Empty<byte>();
        var list = cells.Where(c => c.W > 0).ToArray();
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
            foreach (var c in list)
            {
                dc.PushTransform(new TranslateTransform(c.X - c.OffX, c.Y - c.OffY));
                dc.DrawGeometry(Brushes.White, null, c.Shape);
                dc.Pop();
            }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        // Con la mitad de los núcleos: puede haber un juego y una transmisión corriendo.
        Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, c =>
        {
            var ink = new float[c.W * c.H];
            for (int y = 0; y < c.H; y++) for (int x = 0; x < c.W; x++) ink[y * c.W + x] = px[((c.Y + y) * w + c.X + x) * 4 + 3];
            var soft = Blur(ink, c.W, c.H, c.Size * SoftBlur);
            var glow = Blur(ink, c.W, c.H, c.Size * GlowBlur);
            for (int y = 0; y < c.H; y++)
                for (int x = 0; x < c.W; x++)
                {
                    int i = y * c.W + x, o = ((c.Y + y) * w + c.X + x) * 4;
                    px[o] = (byte)(glow[i] + .5f); px[o + 1] = (byte)(soft[i] + .5f); px[o + 2] = (byte)ink[i]; px[o + 3] = 255;
                }
        });
        return px;
    }

    /// <summary>Tres promedios seguidos dan casi una gaussiana, y tardan lo mismo sea ancho o no el desenfoque.</summary>
    static float[] Blur(float[] src, int w, int h, double sigma)
    {
        int r = Math.Max(1, (int)Math.Round((Math.Sqrt(4 * sigma * sigma + 1) - 1) / 2)); // tres cajas de 2r+1
        var a = src;
        var b = new float[src.Length];
        var spare = new float[src.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            Box(a, b, w, h, 1, w, r);     // a lo ancho
            Box(b, spare, h, w, w, 1, r); // a lo alto
            a = spare;
        }
        return a;
    }

    /// <summary>Promedio corrido de n puntos separados por <paramref name="step"/>, en cada una de las <paramref name="rows"/> filas.</summary>
    static void Box(float[] from, float[] to, int n, int rows, int step, int next, int r)
    {
        float k = 1f / (2 * r + 1);
        for (int j = 0; j < rows; j++)
        {
            int o = j * next;
            float sum = 0;
            for (int i = 0; i < Math.Min(r, n); i++) sum += from[o + i * step];
            for (int i = 0; i < n; i++)
            {
                if (i + r < n) sum += from[o + (i + r) * step];
                to[o + i * step] = Math.Max(0, sum * k);
                if (i - r >= 0) sum -= from[o + (i - r) * step];
            }
        }
    }
}
