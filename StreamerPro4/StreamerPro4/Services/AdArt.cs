using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>
/// Los dibujos de un anuncio para un lienzo: cada pedazo (logo, fondo, textos, código QR…) en una imagen con los colores,
/// el texto y el logo de la persona, y el <see cref="AdLayout"/> que los mueve. Lo usan la capa de libobs y la vista previa
/// de la ventana, así se ve igual en las dos.
/// </summary>
public sealed class AdArt
{
    static readonly Color Dark = Color.FromRgb(14, 18, 26), Navy = Color.FromRgb(11, 27, 79), Light = Color.FromRgb(245, 248, 255), Orange = Color.FromRgb(255, 106, 61);
    static readonly FontFamily Font = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Outfit, Segoe UI");

    public AdLayout Layout { get; }
    readonly BitmapSource?[] _images = new BitmapSource?[Enum.GetValues<AdPiece>().Length];
    /// <summary>El logo escogido no se pudo abrir: salió el de Streamer Pro.</summary>
    public bool LogoFailed { get; private set; }

    AdArt(AdLayout layout) => Layout = layout;

    public static AdArt Build(AdSettings s, string style, int width, int height)
    {
        BitmapSource? logo = null;
        bool failed = false;
        if (s.LogoPath != null) { logo = LoadLogo(s.LogoPath); failed = logo == null; }
        var art = new AdArt(new AdLayout(style, s.Place, width, height, s.Seconds, brandLogo: logo == null)) { LogoFailed = failed };
        art.Draw(s, logo);
        return art;
    }

    // ---- hacia libobs

    /// <summary>Las imágenes para la tarjeta y lo que se dibuja en cada instante.</summary>
    public (List<OverlayImage> Images, OverlayFrame Frame) ToOverlay()
    {
        var images = new List<OverlayImage>();
        var index = new int[_images.Length];
        for (int i = 0; i < index.Length; i++)
        {
            index[i] = -1;
            if (_images[i] is not { } b) continue;
            var px = new byte[b.PixelWidth * b.PixelHeight * 4];
            b.CopyPixels(px, b.PixelWidth * 4, 0);
            index[i] = images.Count;
            images.Add(new OverlayImage(b.PixelWidth, b.PixelHeight, px));
        }
        var layout = Layout;
        return (images, (t, to) =>
        {
            Span<AdDraw> draws = stackalloc AdDraw[AdLayout.MaxDraws];
            int n = layout.Build(t, draws), k = 0;
            for (int i = 0; i < n && k < to.Length; i++)
            {
                ref readonly var d = ref draws[i];
                if (index[(int)d.Piece] < 0) continue;
                to[k++] = new OverlaySprite(index[(int)d.Piece], (float)d.X, (float)d.Y, (float)d.W, (float)d.H, (float)d.Alpha,
                    (float)d.ClipX0, (float)d.ClipY0, (float)d.ClipX1, (float)d.ClipY1);
            }
            return k;
        });
    }

    /// <summary>Lo mismo con WPF (vista previa de la ventana), en píxeles del lienzo.</summary>
    public void Render(DrawingContext dc, double t)
    {
        var draws = new AdDraw[AdLayout.MaxDraws];
        int n = Layout.Build(t, draws);
        var all = new Rect(0, 0, Layout.W, Layout.H);
        for (int i = 0; i < n; i++)
        {
            var d = draws[i];
            if (_images[(int)d.Piece] is not { } img) continue;
            var clip = Rect.Intersect(all, new Rect(new Point(d.ClipX0, d.ClipY0), new Point(d.ClipX1, d.ClipY1)));
            if (clip.IsEmpty) continue;
            dc.PushClip(new RectangleGeometry(clip));
            dc.PushOpacity(d.Alpha);
            dc.DrawImage(img, new Rect(d.X, d.Y, d.W, d.H));
            dc.Pop(); dc.Pop();
        }
    }

    // ---- los dibujos

    void Draw(AdSettings s, BitmapSource? logo)
    {
        Color accent = Parse(s.Accent), back = Parse(s.Back);
        // Un fondo oscuro se va a casi negro; uno claro se queda claro. La letra, la que se lea encima.
        Color deep = Bright(back) < .55 ? Mix(back, Dark, .8) : Mix(back, Colors.White, .35);
        Color ink = InkOn(back), soft = Mix(ink, back, .28), onAccent = Bright(accent) < .72 ? Light : Dark;
        var gradient = new LinearGradientBrush(back, deep, 0);
        string link = AdSettings.ShownLink(s.Link), style = Layout.Style;
        bool brand = logo == null;

        switch (style)
        {
            case AdStyles.Card:
                Text(AdPiece.Name, s.Name, FontWeights.Bold, 46, ink);
                Text(AdPiece.Text, s.Text.Length > 0 ? s.Text : link, FontWeights.Medium, 25, soft);
                Box(AdPiece.Back, Layout.BackWidth, Layout.BackHeight, 26, new SolidColorBrush(deep) { Opacity = .95 });
                Box(AdPiece.Line, Layout.BackWidth - 160, 4, 2, new SolidColorBrush(accent));
                Logo(logo, 104);
                break;

            case AdStyles.Logo:
                Text(AdPiece.Name, s.Name, FontWeights.Bold, 60, ink);
                Box(AdPiece.Back, Layout.BackWidth, Layout.BackHeight, 60, gradient);
                if (!brand) { Logo(logo, 200); break; }
                // El de Streamer Pro, en pedazos: se arma en pantalla.
                Paint(AdPiece.Logo, 200, 200, dc => BrandTile(dc, 200));
                Box(AdPiece.Dot, 30.4, 30.4, 15.2, new SolidColorBrush(Light));
                Box(AdPiece.DotAccent, 30.4, 30.4, 15.2, new SolidColorBrush(Orange));
                Paint(AdPiece.Play, 200, 200, dc => BrandPlay(dc, 200));
                break;

            case AdStyles.Qr:
                Color code = Bright(back) < .4 ? back : Dark, linkInk = accent;
                while (Bright(linkInk) > .5) linkInk = Mix(linkInk, Colors.Black, .08); // que se lea sobre blanco
                Text(AdPiece.Name, s.QrTitle, FontWeights.Bold, 48, code);
                Text(AdPiece.QrHelp, L.T("s.anuncio.escanea"), FontWeights.Medium, 27, Mix(code, Colors.White, .28));
                Text(AdPiece.Link, link, FontWeights.SemiBold, 27, linkInk);
                Box(AdPiece.Back, Layout.BackWidth, Layout.BackHeight, 30, new SolidColorBrush(Light));
                Qr(AdSettings.FullLink(s.Link), code);
                break;

            default:
                bool tall = Layout.Portrait;
                Text(AdPiece.Name, s.Name, FontWeights.Bold, tall ? 54 : 50, ink);
                Text(AdPiece.Link, link, FontWeights.SemiBold, tall ? 36 : 30, tall ? (Math.Abs(Bright(accent) - Bright(back)) > .25 ? accent : ink) : onAccent);
                if (Layout.MaxText(AdPiece.Text) > 180) Text(AdPiece.Text, s.Text, FontWeights.Medium, tall ? 34 : 32, ink);
                Box(AdPiece.Back, Layout.BackWidth, Layout.BackHeight, 0, gradient);
                Box(AdPiece.Edge, 10, Layout.BackHeight, 0, new SolidColorBrush(accent));
                var glow = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
                foreach (var (at, a) in new[] { (0.0, 0), (.5, 46), (1.0, 0) }) glow.GradientStops.Add(new GradientStop(Color.FromArgb((byte)a, 255, 255, 255), at));
                Box(AdPiece.Shine, 260, Layout.BackHeight, 0, glow);
                if (!tall && link.Length > 0) Box(AdPiece.Pill, Layout.PillWidth, 64, 32, new SolidColorBrush(accent));
                Logo(logo, tall ? 140 : 92);
                break;
        }
    }

    /// <summary>Dibuja un pedazo de w×h (medidas de AdLayout) al tamaño exacto del lienzo.</summary>
    void Paint(AdPiece p, double w, double h, Action<DrawingContext> draw)
    {
        double u = Layout.U;
        int pw = (int)Math.Ceiling(w * u - .01), ph = (int)Math.Ceiling(h * u - .01);
        if (pw <= 0 || ph <= 0) return;
        var v = new DrawingVisual();
        TextOptions.SetTextHintingMode(v, TextHintingMode.Fixed);
        using (var dc = v.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(pw / w, ph / h));
            draw(dc);
        }
        var bmp = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        _images[(int)p] = bmp;
        Layout.SetSize(p, pw / u, ph / u);
    }

    void Box(AdPiece p, double w, double h, double radius, Brush fill) =>
        Paint(p, w, h, dc => dc.DrawRoundedRectangle(fill, null, new Rect(0, 0, w, h), radius, radius));

    /// <summary>Un texto de una línea. Si no cabe se achica (hasta 60 %) y, si tampoco, termina en «…».</summary>
    void Text(AdPiece p, string text, FontWeight weight, double size, Color color)
    {
        if (text.Length == 0) return;
        double max = Layout.MaxText(p);
        FormattedText At(double px) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Font, FontStyles.Normal, weight, FontStretches.Normal), px, new SolidColorBrush(color), 1);
        var ft = At(size);
        double full = ft.Height;
        if (ft.Width > max)
        {
            ft = At(Math.Max(size * .6, size * max / ft.Width * .99));
            if (ft.Width > max) { ft.MaxTextWidth = max; ft.MaxLineCount = 1; ft.Trimming = TextTrimming.CharacterEllipsis; }
        }
        Paint(p, Math.Ceiling(Math.Min(ft.Width, max)) + 2, full, dc => dc.DrawText(ft, new Point(0, (full - ft.Height) / 2)));
    }

    void Logo(BitmapSource? logo, double side) => Paint(AdPiece.Logo, side, side, dc =>
    {
        if (logo == null)
        {
            BrandTile(dc, side);
            foreach (var (x, y, c) in new[] { (186, 136, Light), (118, 256, Light), (186, 376, Light), (325, 376, Light), (325, 136, Orange) })
                dc.DrawEllipse(new SolidColorBrush(c), null, new Point(x * side / 512, y * side / 512), 39 * side / 512, 39 * side / 512);
            BrandPlay(dc, side);
            return;
        }
        double k = Math.Min(side / logo.PixelWidth, side / logo.PixelHeight), w = logo.PixelWidth * k, h = logo.PixelHeight * k;
        var at = new Rect((side - w) / 2, (side - h) / 2, w, h);
        // Una foto o un logo con fondo: esquinas redondas, como el resto. Uno transparente se queda como es.
        if (IsOpaque(logo)) { double r = Math.Min(w, h) * .2; dc.PushClip(new RectangleGeometry(at, r, r)); }
        dc.DrawImage(logo, at);
    });

    static void BrandTile(DrawingContext dc, double side) =>
        dc.DrawRoundedRectangle(new RadialGradientBrush(Color.FromRgb(23, 50, 132), Color.FromRgb(8, 20, 64)) { RadiusX = .68, RadiusY = .68 }, null,
            new Rect(0, 0, side, side), side * 112 / 512, side * 112 / 512);

    static void BrandPlay(DrawingContext dc, double side)
    {
        double k = side / 512;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(230.5 * k, 205.5 * k), true, true);
            c.PolyLineTo(new[] { new Point(327.5 * k, 255.8 * k), new Point(230.5 * k, 306 * k) }, true, true);
        }
        var b = new SolidColorBrush(Orange);
        dc.DrawGeometry(b, new Pen(b, 15 * k) { LineJoin = PenLineJoin.Round }, g);
    }

    /// <summary>El código QR con cuadritos de píxeles enteros (nítidos: se lee mejor en un video comprimido).</summary>
    void Qr(string text, Color color)
    {
        if (QrCode.Encode(text) is not { } m) return;
        int n = m.GetLength(0), side = (int)Math.Ceiling(200 * Layout.U - .01), px = Math.Max(1, side / n), off = (side - px * n) / 2;
        if (px * n > side) return;
        var data = new byte[side * side * 4];
        for (int y = 0; y < px * n; y++)
            for (int x = 0; x < px * n; x++)
            {
                if (!m[y / px, x / px]) continue;
                int i = ((y + off) * side + x + off) * 4;
                data[i] = color.B; data[i + 1] = color.G; data[i + 2] = color.R; data[i + 3] = 255;
            }
        var bmp = BitmapSource.Create(side, side, 96, 96, PixelFormats.Pbgra32, null, data, side * 4);
        bmp.Freeze();
        _images[(int)AdPiece.Qr] = bmp;
        Layout.SetSize(AdPiece.Qr, side / Layout.U, side / Layout.U);
    }

    // ---- ayudas

    /// <summary>Abre la imagen del logo (de hasta 512 px: es lo más grande que sale). null si no se puede.</summary>
    public static BitmapSource? LoadLogo(string path)
    {
        try
        {
            // De una copia en memoria: el archivo queda libre para cambiarlo o borrarlo.
            using var ms = new MemoryStream(File.ReadAllBytes(path));
            var f = BitmapFrame.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (f.PixelWidth <= 0 || f.PixelHeight <= 0) return null;
            double k = Math.Min(1, 512.0 / Math.Max(f.PixelWidth, f.PixelHeight));
            BitmapSource b = k < 1 ? new TransformedBitmap(f, new ScaleTransform(k, k)) : f;
            b = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
            // A una imagen suelta de 96 ppp (DrawImage usa las medidas en puntos).
            var px = new byte[b.PixelWidth * b.PixelHeight * 4];
            b.CopyPixels(px, b.PixelWidth * 4, 0);
            var r = BitmapSource.Create(b.PixelWidth, b.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, b.PixelWidth * 4);
            r.Freeze();
            return r;
        }
        catch (Exception ex) { AppLog.Warn("Anuncio: no se pudo abrir el logo: " + ex.GetType().Name); return null; }
    }

    static bool IsOpaque(BitmapSource b)
    {
        var p = new byte[4];
        foreach (var (x, y) in new[] { (0, 0), (b.PixelWidth - 1, 0), (0, b.PixelHeight - 1), (b.PixelWidth - 1, b.PixelHeight - 1) })
        {
            b.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
            if (p[3] < 250) return false;
        }
        return true;
    }

    static Color Parse(string hex) => SourceStyle.TryParseColor(hex, out byte r, out byte g, out byte b) ? Color.FromRgb(r, g, b) : Orange;
    static double Bright(Color c) => (.299 * c.R + .587 * c.G + .114 * c.B) / 255;
    static Color InkOn(Color back) => Bright(back) < .55 ? Light : Dark;
    static Color Mix(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));

    // ---- el sonido

    /// <summary>
    /// El sonido del anuncio (un soplo y dos notas), hecho aquí: sin archivos de nadie. Se escribe una vez en la carpeta de
    /// datos de la app y devuelve su ruta.
    /// </summary>
    public static string EnsureSound(string folder)
    {
        string path = Path.Combine(folder, "anuncio-v1.wav");
        if (File.Exists(path)) return path;
        const int Rate = 48000;
        int n = (int)(Rate * 1.9);
        var rnd = new Random(7);
        var pcm = new double[n];
        double low = 0, band = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate, env = t < .55 ? Math.Pow(Math.Sin(Math.PI * t / .55), 2) : 0;
            double f = 2 * Math.Sin(Math.PI * (350 + 2600 * Math.Clamp(t / .55, 0, 1)) / Rate);
            double high = rnd.NextDouble() * 2 - 1 - low - .9 * band;
            band += f * high; low += f * band;
            double x = band * env * .55;
            foreach (var (at, hz, vol) in new[] { (.42, 659.26, .2), (.55, 987.77, .24) })
            {
                double q = t - at;
                if (q > 0) x += Math.Min(1, q / .006) * vol * Math.Exp(-q * 4.2) * (Math.Sin(2 * Math.PI * hz * q) + .25 * Math.Exp(-q * 6) * Math.Sin(4 * Math.PI * hz * q));
            }
            pcm[i] = x * Math.Min(1, (n - i) / 2400.0);
        }
        double peak = pcm.Max(Math.Abs), gain = .3 / peak; // −10 dB de pico: se oye sin tapar la voz
        Directory.CreateDirectory(folder);
        string tmp = path + ".tmp";
        using (var w = new BinaryWriter(File.Create(tmp)))
        {
            w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
            foreach (double x in pcm) w.Write((short)Math.Round(Math.Clamp(x * gain, -1, 1) * 32767));
        }
        File.Move(tmp, path, true);
        return path;
    }
}
