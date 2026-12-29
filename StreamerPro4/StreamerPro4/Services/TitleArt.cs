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
        if (before?.SheetKey == key) return before with { A = a, B = b, C = glow, Animated = animated, Loop = loop };
        if (text.Length == 0) return new TitleArtwork(index, new TitlePlan(Array.Empty<TitleLetter>(), Array.Empty<TitleLine>(), style.Size), Array.Empty<TitleGlyph>(), 0, 0, Array.Empty<byte>(), (float)density, a, b, glow, animated, key, loop);

        // El tamaño y las líneas. Se mide con la letra a 100 y se escala: el ancho no cambia de forma con el tamaño.
        var face = Face(font);
        const double M = 100;
        double Width(string s) => Measure(s, face, M).WidthIncludingTrailingWhitespace / M + (Joined(s) ? 0 : style.Spacing) * (new StringInfo(s).LengthInTextElements - 1);
        var (up, down) = Ink(string.Concat(text.Split('\n')), face);
        double apart = Math.Max(style.Line, (up + down) * 1.02); // que una coma no toque la tilde de la línea de abajo
        var (lines, size) = TitleFit.Fit(text, Width, style.Size, apart, up + down);
        double cap = Ink("H", face).Up * size, step = size * apart;
        // Centrado por las mayúsculas, pero sin que una tilde o un rabito se acerquen al borde.
        double first = (Titles.Height - cap - step * (lines.Length - 1)) / 2 + cap;
        first = Math.Min(first, Titles.Height - TitleFit.MarginY - down * size - step * (lines.Length - 1));
        first = Math.Max(first, TitleFit.MarginY + up * size);

        double widest = lines.Max(Width) * size, px = size * density;
        int pad = (int)Math.Ceiling(px * Pad), word = 0;
        var cells = new Dictionary<string, Cell>();
        var letters = new List<TitleLetter>();
        var placed = new List<(Cell Cell, float Left, float Top)>();
        var rows = new TitleLine[lines.Length];
        for (int j = 0; j < lines.Length; j++)
        {
            double w = Width(lines[j]) * size, x0 = (Titles.Width - (style.Left ? widest : w)) / 2, line = Math.Round((first + step * j) * density) / density;
            rows[j] = new TitleLine(x0, x0 + w, line, cap);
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
                Add(ch, x0 + (Width(upTo) - Measure(ch, face, M).WidthIncludingTrailingWhitespace / M) * size);
            }
            word++;

            void Add(string ch, double at)
            {
                if (!cells.TryGetValue(ch, out var cell)) cells[ch] = cell = new Cell(ch, Measure(ch, face, px), pad);
                double pen = Math.Round(at * density);
                var box = cell.Box;
                letters.Add(new TitleLetter((pen + box.X + box.Width / 2) / density, line + (box.Y + box.Height / 2) / density, box.Width / density, j, word, letters.Count));
                placed.Add((cell, (float)((pen + cell.OffX) / density), (float)(line + cell.OffY / density)));
            }
        }

        var (sheetW, sheetH) = Pack(cells.Values);
        var sheet = Render(cells.Values, sheetW, sheetH, px);
        var glyphs = placed.Select(p => new TitleGlyph(p.Cell.X, p.Cell.Y, p.Cell.W, p.Cell.H, p.Left, p.Top)).ToArray();
        var plan = new TitlePlan(letters.ToArray(), rows, size) { Low = Math.Max(rows[^1].Base, placed.Select(p => p.Top + (p.Cell.H - pad) / density).DefaultIfEmpty(0).Max()), High = Math.Min(rows[0].Base - cap, placed.Select(p => p.Top + pad / density).DefaultIfEmpty(1e4).Min()) };
        return new TitleArtwork(index, plan, glyphs, sheetW, sheetH, sheet, (float)density, a, b, glow, animated, key, loop);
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
        public readonly int OffX, OffY, W, H;
        public int X, Y;
        public Cell(string ch, FormattedText t, int pad)
        {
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

    static byte[] Render(IEnumerable<Cell> cells, int w, int h, double size)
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
            var soft = Blur(ink, c.W, c.H, size * SoftBlur);
            var glow = Blur(ink, c.W, c.H, size * GlowBlur);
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
