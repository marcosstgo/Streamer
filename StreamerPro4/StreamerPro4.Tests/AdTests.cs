using System.Security.Cryptography;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>El anuncio en pantalla: el código QR, la animación de los cuatro estilos y los ajustes.</summary>
public class AdTests
{
    static AdLayout Layout(string style, string place = AdPlaces.BottomLeft, int w = 1920, int h = 1080, double seconds = 8, bool brand = true)
    {
        var l = new AdLayout(style, place, w, h, seconds, brand);
        l.SetSize(AdPiece.Logo, style == AdStyles.Logo ? 200 : 100, style == AdStyles.Logo ? 200 : 100);
        l.SetSize(AdPiece.Name, 300, 60); l.SetSize(AdPiece.Link, 340, 38); l.SetSize(AdPiece.Text, 420, 40);
        l.SetSize(AdPiece.QrHelp, 330, 34); l.SetSize(AdPiece.Qr, 200, 200); l.SetSize(AdPiece.Line, l.BackWidth - 160, 4);
        l.SetSize(AdPiece.Back, l.BackWidth, l.BackHeight); l.SetSize(AdPiece.Edge, 10, l.StripHeight); l.SetSize(AdPiece.Shine, 260, l.StripHeight);
        l.SetSize(AdPiece.Pill, l.PillWidth, 64); l.SetSize(AdPiece.Dot, 30, 30); l.SetSize(AdPiece.DotAccent, 30, 30); l.SetSize(AdPiece.Play, 200, 200);
        return l;
    }

    static List<AdDraw> At(AdLayout l, double t)
    {
        var to = new AdDraw[AdLayout.MaxDraws];
        return to[..l.Build(t, to)].ToList();
    }

    /// <summary>Lo que de verdad se ve de un pedazo: su caja, metida en su recorte y en el lienzo.</summary>
    static (double X0, double Y0, double X1, double Y1) Seen(AdDraw d, AdLayout l) =>
        (Math.Max(Math.Max(d.X, d.ClipX0), 0), Math.Max(Math.Max(d.Y, d.ClipY0), 0), Math.Min(Math.Min(d.X + d.W, d.ClipX1), l.W), Math.Min(Math.Min(d.Y + d.H, d.ClipY1), l.H));

    public static IEnumerable<object[]> Every() =>
        from s in AdStyles.All from p in AdPlaces.All from size in new[] { (1920, 1080), (1280, 720), (1080, 1920), (3440, 1440) }
        select new object[] { s, p, size.Item1, size.Item2 };

    [Theory, MemberData(nameof(Every))]
    public void Every_style_comes_in_stays_inside_and_leaves(string style, string place, int w, int h)
    {
        var l = Layout(style, place, w, h);
        Assert.Empty(At(l, -0.1));
        Assert.Empty(At(l, 8));
        var still = At(l, 3);
        Assert.Contains(still, d => d.Piece == AdPiece.Back);
        foreach (var d in still)
        {
            if (d.Piece == AdPiece.Shine) continue;
            Assert.InRange(d.X, -1, w - d.W + 1);
            Assert.InRange(d.Y, -1, h - d.H + 1);
            Assert.InRange(d.Alpha, 0.99, 1);
        }
        // Arriba o abajo, según lo escogido.
        double cy = still.First(d => d.Piece == AdPiece.Back) is var b ? b.Y + b.H / 2 : 0;
        Assert.Equal(AdPlaces.Top(place), cy < h / 2.0);
        // Empieza y termina sin nada (o casi) en pantalla: ni sale ni se va de golpe.
        foreach (double t in new[] { 0.0, 7.999 })
        {
            double area = At(l, t).Sum(d => { var s = Seen(d, l); return Math.Max(0, s.X1 - s.X0) * Math.Max(0, s.Y1 - s.Y0) * d.Alpha; });
            Assert.True(area < w * h * 0.0015, $"{style} en {t}: {area}");
        }
    }

    [Theory, MemberData(nameof(Every))]
    public void The_animation_never_jumps(string style, string place, int w, int h)
    {
        var l = Layout(style, place, w, h);
        Dictionary<AdPiece, AdDraw>? last = null;
        for (double t = 0; t < 8; t += 1 / 60.0)
        {
            var now = new Dictionary<AdPiece, AdDraw>();
            foreach (var d in At(l, t)) if (d.Piece is not (AdPiece.Dot or AdPiece.Shine or AdPiece.Back)) now[d.Piece] = d;
            if (last != null)
                foreach (var (p, d) in now)
                    if (last.TryGetValue(p, out var o)) Assert.True(Math.Abs(d.X - o.X) < w * .1 && Math.Abs(d.Y - o.Y) < h * .08, $"{style} {p} brincó en {t:0.00}");
            last = now;
        }
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1280, 720)]
    public void Strip_pieces_do_not_overlap(int w, int h)
    {
        var l = Layout(AdStyles.Strip, w: w, h: h);
        var d = At(l, 4).ToDictionary(x => x.Piece);
        Assert.True(d[AdPiece.Name].X + d[AdPiece.Name].W < d[AdPiece.Text].X);
        Assert.True(d[AdPiece.Text].X + d[AdPiece.Text].W < d[AdPiece.Pill].X);
        Assert.Equal(h, d[AdPiece.Back].Y + d[AdPiece.Back].H, 1); // pegada abajo: cae en la banda negra de un juego ultra ancho
    }

    [Fact]
    public void Own_logo_does_not_draw_the_Streamer_Pro_pieces()
    {
        for (double t = 0; t < 8; t += .1)
            Assert.DoesNotContain(At(Layout(AdStyles.Logo, brand: false), t), d => d.Piece is AdPiece.Dot or AdPiece.DotAccent or AdPiece.Play);
        Assert.Contains(At(Layout(AdStyles.Logo), 3), d => d.Piece == AdPiece.Play);
    }

    [Fact]
    public void Drawing_fits_in_the_buffer()
    {
        foreach (var s in AdStyles.All)
            for (double t = 0; t < 8; t += .05) Assert.True(At(Layout(s), t).Count < AdLayout.MaxDraws);
    }

    // ---- código QR

    [Theory]
    [InlineData("https://corillo.live/streamer-pro", 29)]
    [InlineData("A", 21)]
    public void Qr_size_follows_the_text(string text, int side)
    {
        var m = QrCode.Encode(text)!;
        Assert.Equal(side, m.GetLength(0));
        // Los tres cuadros de las esquinas y la línea de puntos.
        foreach (var (y, x) in new[] { (0, 0), (0, side - 7), (side - 7, 0) })
            for (int i = 0; i < 7; i++) Assert.True(m[y + i, x] && m[y + i, x + 6] && m[y, x + i] && m[y + 6, x + i]);
        for (int i = 8; i < side - 8; i++) Assert.Equal(i % 2 == 0, m[6, i]);
    }

    [Fact]
    public void Qr_limits()
    {
        Assert.NotNull(QrCode.Encode(new string('a', 213)));
        Assert.Null(QrCode.Encode(new string('a', 214)));
        for (int n = 1; n <= 213; n++) Assert.NotNull(QrCode.Encode(new string('x', n)));
    }

    /// <summary>Estas matrices se leyeron bien con otro programa (OpenCV) el día que se escribieron; si cambian, hay que volver a leerlas.</summary>
    [Theory]
    [InlineData(18, "E17D57A27D8B5A6E")]
    [InlineData(120, "4A24E5672F7D52BB")]
    [InlineData(213, "94ED27FDD4305057")]
    public void Qr_matrices_that_were_read_do_not_change(int length, string hash)
    {
        var m = QrCode.Encode(Sample(length))!;
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(m.Cast<bool>().Select(b => b ? (byte)1 : (byte)0).ToArray()))[..16]);
    }

    public static string Sample(int length) => ("https://corillo.live/" + string.Concat(Enumerable.Range(0, 60).Select(i => $"p{i}/")))[..length];

    // ---- ajustes

    [Fact]
    public void Defaults_never_show_by_themselves_and_old_settings_load()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("{}")!.Normalize();
        Assert.False(s.Ad.Auto);
        Assert.Equal(AdStyles.Strip, s.Ad.Style);
        Assert.All(AdStyles.All, x => Assert.True(s.Ad.CanShow(x)));
        Assert.NotNull(JsonSerializer.Deserialize<AppSettings>("{\"Ad\":null}")!.Normalize().Ad);
    }

    [Fact]
    public void Bad_values_are_fixed()
    {
        var a = new AdSettings { Style = "x", Place = null!, Name = "  Mi \n estudio  ", Text = new string('z', 300), Link = null!, Accent = "rojo", Back = null!, Seconds = 900, EveryMinutes = 0, LogoPath = " " }.Normalize();
        Assert.Equal((AdStyles.Strip, AdPlaces.BottomLeft, "Mi estudio", AdSettings.MaxText, ""), (a.Style, a.Place, a.Name, a.Text.Length, a.Link));
        Assert.Equal((AdSettings.DefaultAccent, AdSettings.DefaultBack, 30, 1), (a.Accent, a.Back, a.Seconds, a.EveryMinutes));
        Assert.Null(a.LogoPath);
        Assert.False(a.CanShow(AdStyles.Qr));
    }

    [Theory]
    [InlineData("https://www.corillo.live/", "corillo.live", "https://www.corillo.live/")]
    [InlineData("corillo.live/streamer-pro", "corillo.live/streamer-pro", "https://corillo.live/streamer-pro")]
    [InlineData("mailto:hola@ejemplo.com", "mailto:hola@ejemplo.com", "mailto:hola@ejemplo.com")]
    public void Links_read_short_and_scan_whole(string link, string shown, string full)
    {
        Assert.Equal(shown, AdSettings.ShownLink(link));
        Assert.Equal(full, AdSettings.FullLink(link));
    }

    [Fact]
    public void Remote_commands()
    {
        Assert.NotNull(ControlProtocol.Parse("""{"comando":"anuncio.alternar"}""", out _));
        Assert.Equal("qr", ControlProtocol.Parse("""{"comando":"anuncio.mostrar","estilo":"qr"}""", out _)!.GetString("estilo"));
        Assert.Null(ControlProtocol.Parse("""{"comando":"anuncio.mostrar","estilo":"otro"}""", out var e));
        Assert.Equal(ControlProtocol.Errors.Param, e!.Error);
        Assert.Null(ControlProtocol.Parse("""{"comando":"anuncio.mostrar","estilo":3}""", out _));
    }
}
