using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>Pinta el fondo del chat, cada mensaje y la barra de datos. Una vez cada uno; moverlos es cosa de la tarjeta de video.</summary>
public static class PanelArt
{
    public static readonly Color TwitchColor = Color.FromRgb(145, 70, 255), CorilloColor = Color.FromRgb(255, 90, 31);
    static readonly Color[] Names = { Color.FromRgb(0x7C, 0xE0, 0xFF), Color.FromRgb(0xFF, 0xD1, 0x66), Color.FromRgb(0x8C, 0xF2, 0x9B), Color.FromRgb(0xFF, 0x9E, 0xCF), Color.FromRgb(0xFF, 0xB4, 0x89), Color.FromRgb(0xC9, 0xB6, 0xFF) };
    /// <summary>Donde suben los mensajes, dentro del cuadro.</summary>
    public static readonly LayoutRect Area = new(30, 108, ChatPanel.Width - 60, ChatPanel.Height - 108 - 22);
    const double TextSize = 28, NameSize = 26, LineH = 38, Gap = 8;
    const int MaxLines = 3, MaxChars = 600;

    static readonly FontFamily Family = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Outfit, Segoe UI, Segoe UI Emoji");
    static readonly Typeface Regular = Face(FontWeights.Normal), Medium = Face(FontWeights.Medium), Bold = Face(FontWeights.SemiBold);
    static Typeface Face(FontWeight w) => new(Family, FontStyles.Normal, w, FontStretches.Normal);
    static Brush Fill(Color c, double a = 1) { var b = new SolidColorBrush(c) { Opacity = a }; b.Freeze(); return b; }
    static readonly Brush White = Fill(Color.FromRgb(245, 247, 255)), Soft = Fill(Color.FromRgb(225, 230, 245)), Faint = Fill(Colors.White, .08), Peach = Fill(Color.FromRgb(255, 194, 160)), Line = Fill(Colors.White, .19);
    static FormattedText T(string s, Typeface f, double size, Brush b) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, size, b, 1);

    static PanelCard Paint(string key, double w, double h, double density, Action<DrawingContext> draw)
    {
        int pw = Math.Max(1, (int)Math.Round(w * density)), ph = Math.Max(1, (int)Math.Round(h * density));
        var v = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(density, density));
            draw(dc);
        }
        var bmp = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var px = new byte[pw * ph * 4];
        bmp.CopyPixels(px, pw * 4, 0);
        return new PanelCard(key, pw, ph, px);
    }

    static void Glass(DrawingContext dc, double w, double h, double radius)
    {
        var body = new LinearGradientBrush(Color.FromArgb(178, 17, 23, 48), Color.FromArgb(196, 9, 13, 30), 90);
        var rim = new LinearGradientBrush(Color.FromArgb(110, 255, 255, 255), Color.FromArgb(40, 255, 255, 255), 90);
        dc.DrawRoundedRectangle(body, new Pen(rim, 2), new Rect(1, 1, w - 2, h - 2), radius, radius);
    }

    /// <param name="hint">Lo que dice mientras nadie ha escrito; null cuando ya hay mensajes.</param>
    public static PanelCard ChatBack(bool twitch, bool corillo, string title, string? hint, double density) =>
        Paint($"fondo|{twitch}|{corillo}|{title}|{hint}|{density}", ChatPanel.Width, ChatPanel.Height, density, dc =>
        {
            Glass(dc, ChatPanel.Width, ChatPanel.Height, 34);
            var t = T(title, Bold, 34, Brushes.White);
            dc.DrawText(t, new Point(32, 48 - t.Height / 2));
            double x = ChatPanel.Width - 32;
            foreach (var (on, name, color) in new[] { (corillo, "Corillo", CorilloColor), (twitch, "Twitch", TwitchColor) })
            {
                if (!on) continue;
                var f = T(name, Medium, 23, Soft);
                dc.DrawText(f, new Point(x - f.Width, 48 - f.Height / 2));
                dc.DrawEllipse(Fill(color), null, new Point(x - f.Width - 17, 48), 7, 7);
                x -= f.Width + 46;
            }
            dc.DrawRectangle(Line, null, new Rect(30, 91, ChatPanel.Width - 60, 2));
            if (hint == null) return;
            var h = T(hint, Regular, 27, Soft);
            (h.MaxTextWidth, h.TextAlignment) = (ChatPanel.Width - 140, TextAlignment.Center);
            dc.DrawText(h, new Point(70, Area.Y + (Area.H - h.Height) / 2));
        });

    /// <summary>El color de su nombre; los oscuros se aclaran para que se lean sobre el vidrio.</summary>
    internal static Color NameColor(string hex, string name)
    {
        if (hex.Length != 7) { uint h = 2166136261; foreach (char c in name) h = (h ^ c) * 16777619; return Names[h % (uint)Names.Length]; }
        double r = Convert.ToInt32(hex[1..3], 16), g = Convert.ToInt32(hex[3..5], 16), b = Convert.ToInt32(hex[5..7], 16);
        double light = .299 * r + .587 * g + .114 * b;
        double k = light >= 150 ? 0 : (150 - light) / (255 - light);
        return Color.FromRgb((byte)(r + (255 - r) * k), (byte)(g + (255 - g) * k), (byte)(b + (255 - b) * k));
    }

    abstract record Piece(double W);
    sealed record Word(FormattedText Text, double W) : Piece(W);
    sealed record Picture(ImageSource Image, double W, double H) : Piece(W);

    /// <param name="emote">La imagen de una carita, o null si todavía no llega (se deja su espacio) o no se pudo (sale su nombre).</param>
    public static PanelCard Message(ChatMessage m, double density, Func<string, (BitmapSource? Image, bool Failed)> emote)
    {
        double wide = Area.W, room = wide - 36, total = 0;
        // Lo que no cabe en tres líneas no se mide ni se dibuja.
        if (m.Text.Length > MaxChars) m = m with { Text = m.Text[..(char.IsHighSurrogate(m.Text[MaxChars - 1]) ? MaxChars - 1 : MaxChars)] };
        var words = new List<List<Piece>>(); // cada palabra puede llevar letras y emojis pegados
        void Text(string s)
        {
            foreach (var word in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (total > room * (MaxLines + 1)) return;
                var now = new List<Piece>();
                double w = 0;
                void Put(Piece p)
                {
                    if (now.Count > 0 && w + p.W > room) { words.Add(now); (now, w) = (new(), 0); } // «jajajaja…» sin espacios
                    now.Add(p); w += p.W; total += p.W;
                }
                var run = "";
                void Flush()
                {
                    while (run.Length > 0)
                    {
                        var f = T(run, Regular, TextSize, White);
                        if (f.WidthIncludingTrailingWhitespace <= room) { Put(new Word(f, f.WidthIncludingTrailingWhitespace)); break; }
                        var si = new StringInfo(run);
                        int n = Math.Max(1, (int)(si.LengthInTextElements * room / f.WidthIncludingTrailingWhitespace * .95));
                        var part = si.SubstringByTextElements(0, n);
                        var cut = T(part, Regular, TextSize, White);
                        if (n > 1 && cut.WidthIncludingTrailingWhitespace > room) { part = si.SubstringByTextElements(0, n / 2); cut = T(part, Regular, TextSize, White); }
                        Put(new Word(cut, cut.WidthIncludingTrailingWhitespace));
                        run = run[part.Length..];
                    }
                    run = "";
                }
                var each = StringInfo.GetTextElementEnumerator(word);
                while (total <= room * (MaxLines + 1) && each.MoveNext())
                {
                    var e = each.GetTextElement();
                    if (EmojiArt.Is(e) && EmojiArt.Get(e, (int)Math.Round(36 * density)) is { } image) { Flush(); Put(new Picture(image, 36, 36)); }
                    else run += e;
                }
                Flush();
                if (now.Count > 0) words.Add(now);
            }
        }
        int at = 0;
        foreach (var e in m.Emotes)
        {
            if (e.Start < at || e.Start + e.Length > m.Text.Length) continue;
            Text(m.Text[at..e.Start]);
            var (image, failed) = emote(e.Id);
            if (failed) Text(m.Text.Substring(e.Start, e.Length));
            else words.Add(new() { new Picture(image!, image == null ? 38 : Math.Min(room, 38.0 * image.PixelWidth / image.PixelHeight), 38) });
            at = e.Start + e.Length;
        }
        Text(m.Text[at..]);

        var lines = new List<List<(Piece P, double X)>> { new() };
        double x = 0;
        bool cutShort = false;
        foreach (var word in words)
        {
            double w = word.Sum(p => p.W), from = x == 0 ? 0 : x + 9;
            if (from > 0 && from + w > room)
            {
                if (lines.Count == MaxLines) { cutShort = true; break; }
                lines.Add(new()); from = 0;
            }
            foreach (var p in word) { lines[^1].Add((p, from)); from += p.W; }
            x = from;
        }
        double h = 54 + LineH * lines.Count + 12;
        return Paint(m.Platform + m.Id, wide, h + Gap, density, dc =>
        {
            dc.DrawRoundedRectangle(Faint, null, new Rect(0, 0, wide, h), 18, 18);
            dc.DrawEllipse(Fill(m.Platform == "twitch" ? TwitchColor : CorilloColor), null, new Point(30, 28), 14, 14);
            var name = T(m.User, Bold, NameSize, Fill(NameColor(m.Color, m.User)));
            (name.MaxTextWidth, name.MaxLineCount, name.Trimming) = (wide - 76, 1, TextTrimming.CharacterEllipsis);
            var letter = T(new StringInfo(m.User).SubstringByTextElements(0, 1).ToUpperInvariant(), Bold, 17, Brushes.White);
            dc.DrawText(letter, new Point(30 - letter.Width / 2, 28 - letter.Height / 2));
            dc.DrawText(name, new Point(58, 28 - name.Height / 2));
            for (int i = 0; i < lines.Count; i++)
            {
                double mid = 54 + LineH * (i + .5);
                foreach (var (p, px) in lines[i])
                    if (p is Word t) dc.DrawText(t.Text, new Point(18 + px, mid - t.Text.Height / 2));
                    else if (p is Picture { Image: { } } pic) dc.DrawImage(pic.Image, new Rect(18 + px, mid - pic.H / 2, pic.W, pic.H));
                if (i == lines.Count - 1 && cutShort) { var dots = T("…", Bold, TextSize, White); dc.DrawText(dots, new Point(wide - dots.Width - 6, mid - dots.Height / 2)); }
            }
        });
    }

    public static PanelArtwork Bar(SourceConfig c, double density)
    {
        var items = InfoBar.Of(c).Where(i => i.Label.Length + i.Value.Length > 0).ToArray();
        var back = Paint("barra", InfoBar.Width, InfoBar.Height, density, dc =>
        {
            Glass(dc, InfoBar.Width, InfoBar.Height, 30);
            double w = (double)InfoBar.Width / Math.Max(1, items.Length);
            for (int i = 0; i < items.Length; i++)
            {
                void Put(string s, Typeface f, double size, Brush b, double y)
                {
                    if (s.Length == 0) return;
                    var t = T(s, f, size, b);
                    if (t.Width > w - 60) t = T(s, f, size * (w - 60) / t.Width, b);
                    dc.DrawText(t, new Point(w * (i + .5) - t.Width / 2, y - t.Height / 2));
                }
                var (label, value) = items[i];
                Put(label, Regular, 24, Peach, value.Length == 0 ? 57 : 36);
                Put(value, Bold, 36, Brushes.White, label.Length == 0 ? 57 : 76);
                if (i > 0) dc.DrawRectangle(Line, null, new Rect(w * i - 1, 24, 2, 66));
            }
        });
        return new PanelArtwork(InfoBar.Width, InfoBar.Height, density, back, Array.Empty<PanelCard>(), new LayoutRect(0, 0, InfoBar.Width, InfoBar.Height));
    }

    /// <summary>El panel completo en una sola imagen, quieto: para la ventana de ajustes.</summary>
    public static BitmapSource Preview(PanelArtwork art)
    {
        static BitmapSource Bmp(PanelCard c) => BitmapSource.Create(c.Width, c.Height, 96, 96, PixelFormats.Pbgra32, null, c.Pixels, c.Width * 4);
        int w = (int)Math.Round(art.Width * art.Density), h = (int)Math.Round(art.Height * art.Density);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawImage(Bmp(art.Back), new Rect(0, 0, w, h));
            var a = new Rect(art.Area.X * art.Density, art.Area.Y * art.Density, art.Area.W * art.Density, art.Area.H * art.Density);
            dc.PushClip(new RectangleGeometry(a));
            double y = a.Bottom;
            foreach (var c in art.Cards.Reverse()) { y -= c.Height; if (y + c.Height > a.Top) dc.DrawImage(Bmp(c), new Rect(a.X, y, c.Width, c.Height)); }
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }
}
