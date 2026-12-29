using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class TitleTests
{
    static SourceConfig New(string style = Titles.Neon, string text = "Vengo ahora")
    {
        var c = new SourceConfig { Kind = SourceKind.Image };
        Titles.Set(c, style, text, "anton", "#112233");
        return c;
    }

    [Fact]
    public void Vuelve_igual_al_reabrir_la_app()
    {
        using var dir = new TempDir();
        var c = New(text: "¡Mañana,\nqué emoción!");
        new ConfigStore(dir.Path).SaveScenes(new SceneCollection { Scenes = { new SceneConfig { Name = "Espera", Sources = { c } } } });
        var back = new ConfigStore(dir.Path).LoadScenes()!.Scenes.Single(x => x.Name == "Espera").Sources.Single(x => x.Id == c.Id);
        Assert.True(Titles.Is(back));
        Assert.Equal((Titles.Neon, "anton", "¡Mañana,\nqué emoción!", true), (Titles.StyleOf(back).Id, Titles.FontOf(back).Id, Titles.TextOf(back), Titles.IsAnimated(back)));
        Assert.Equal(("#112233", Titles.Styles[2].B), (Titles.ColorOf(back, Titles.ColorA), Titles.ColorOf(back, Titles.ColorB)));
    }

    [Fact]
    public void Una_imagen_de_siempre_no_es_un_titulo() => Assert.False(Titles.Is(new SourceConfig { Kind = SourceKind.Image, Settings = { ["file"] = "a.png" } }));

    [Fact]
    public void Lo_danado_sale_de_fabrica()
    {
        var c = new SourceConfig { Kind = SourceKind.Image, Settings = { [Titles.Key] = "otro", [Titles.Font] = "nada", [Titles.ColorA] = "azul" } };
        Assert.Equal((Titles.Elegant, "playfair", "#FFFFFF", "", true), (Titles.StyleOf(c).Id, Titles.FontOf(c).Id, Titles.ColorOf(c, Titles.ColorA), Titles.TextOf(c), Titles.IsAnimated(c)));
    }

    [Theory]
    [InlineData("  hola   a \t todos ", "hola a todos")]
    [InlineData("uno\r\n\r\ndos\ntres\ncuatro", "uno\ndos\ntres cuatro")]
    [InlineData(" \n ", "")]
    public void Limpia_el_texto(string text, string clean) => Assert.Equal(clean, Titles.Clean(text));

    [Fact]
    public void Corta_lo_muy_largo_sin_partir_un_emoji()
    {
        string s = Titles.Clean(string.Concat(Enumerable.Repeat("👩‍🚀", 200)));
        Assert.Equal(Titles.MaxText, new System.Globalization.StringInfo(s).LengthInTextElements);
        Assert.EndsWith("🚀", s);
    }

    [Theory]
    [InlineData("Gracias", 1)]
    [InlineData("Empezamos en varios minutos", 2)]
    [InlineData("Uno muy largo de verdad que hay que repartir en varias líneas para leerlo", 3)]
    public void El_tamano_se_ajusta_y_cabe(string text, int most)
    {
        static double W(string s) => s.Length * .55;
        var (lines, size) = TitleFit.Fit(text, W, 250, 1.12, 1.2);
        Assert.InRange(lines.Length, 1, most);
        Assert.Equal(text, string.Join(' ', lines));
        Assert.True(lines.Max(W) * size <= Titles.Width - 2 * TitleFit.MarginX + .01);
        Assert.True((1.2 + 1.12 * (lines.Length - 1)) * size <= Titles.Height - 2 * TitleFit.MarginY + .01);
    }

    [Fact]
    public void Respeta_las_lineas_que_puso_la_persona() => Assert.Equal(new[] { "a", "b c" }, TitleFit.Fit("a\nb c", s => s.Length, 100, 1, 1).Lines);

    static TitlePlan Plan(int n)
    {
        double w = 1700.0 / n;
        return new TitlePlan(Enumerable.Range(0, n).Select(i => new TitleLetter(110 + w * (i + .5), 320, w * .9, 0, i / 5, i)).ToArray(), new[] { new TitleLine(110, 1810, 400, 150) }, 200) { Low = 440 };
    }

    public static TheoryData<int, int> Every()
    {
        var d = new TheoryData<int, int>();
        for (int s = 0; s < Titles.Styles.Length; s++) foreach (int n in new[] { 0, 1, 7, Titles.MaxText }) d.Add(s, n);
        return d;
    }

    /// <summary>Todos los estilos: números sanos en cada instante, empiezan sin verse y terminan completos y en su sitio.</summary>
    [Theory, MemberData(nameof(Every))]
    public void Cada_estilo_entra_y_termina_en_su_sitio(int style, int n)
    {
        var p = Plan(n);
        var to = new TitlePose[n];
        TitleMotion.Poses(style, p, 0, to);
        Assert.All(to, o => Assert.True(o.Alpha < .05));
        for (double t = 0; t < 30; t += 1 / 30.0)
        {
            TitleMotion.Poses(style, p, t, to);
            var s = TitleMotion.Scene(style, p, t);
            Assert.All(to, o => Assert.True(double.IsFinite(o.Dx + o.Dy + o.Sx + o.Sy + o.Rot + o.Alpha + o.Blur + o.Glow + o.Flash + o.Dim + o.Under) && o.Alpha is >= 0 and <= 1 && o.Sx > 0 && o.Sy > 0 && Math.Abs(o.Dy) < 320));
            if (s.Bar is { } b) Assert.True(b.X1 >= b.X0 && b.Y1 >= b.Y0 && b.Y1 <= Titles.Height);
            Assert.True(double.IsFinite(s.ShakeX + s.ShakeY));
            if (TitleMotion.Quiet(style, t)) Assert.All(to, o => Assert.True(o.Alpha > .999 && Math.Abs(o.Dx) < .5 && Math.Abs(o.Dy) < .5 && o.Blur < .001 && o.Flash < .001, $"{Titles.Styles[style].Id} a los {t:0.00} s: {o.Alpha} {o.Dx} {o.Dy}"));
        }
        TitleMotion.Poses(style, p, 0, to, still: true);
        Assert.All(to, o => Assert.Equal(TitlePose.Rest, o));
    }

    [Fact]
    public void Cada_letra_y_estilo_existe_una_vez()
    {
        Assert.Equal(Titles.Styles.Length, Titles.Styles.Select(s => s.Id).Distinct().Count());
        Assert.Equal(Titles.Fonts.Length, Titles.Fonts.Select(f => f.Id).Distinct().Count());
        Assert.All(Titles.Styles, s => Assert.NotNull(Titles.FontById(s.Font)));
    }

    [Fact]
    public void En_el_vertical_no_es_el_juego_ni_el_marco_de_la_camara()
    {
        var cam = new SourceConfig { Kind = SourceKind.Camera, Transform = new SourceTransform { X = 0, Y = 0, W = .5, H = .5 } };
        var t = New();
        t.Transform = cam.Transform.Clone();
        Assert.Null(VerticalMath.FindGame(new[] { t, cam }, cam));
        Assert.False(VerticalMath.LooksLikeFrame(t, cam));
    }

    /// <summary>Lo grande entra escondido en el vertical para no tapar el juego; un título no, ni aunque haya otro en el mismo sitio.</summary>
    [Fact]
    public void En_el_vertical_entra_visible_entero_y_sin_aplastarse()
    {
        var one = New(); one.Transform = new SourceTransform { X = 0, Y = .15, W = 1, H = .6 };
        var two = New(); two.Transform = one.Transform.Clone();
        var layout = VerticalMath.Build(VerticalTemplate.CameraTop, new List<SourceConfig> { one });
        Assert.True(VerticalMath.Sync(layout, new List<SourceConfig> { one, two }));
        foreach (var item in new[] { layout.Get(one.Id)!, layout.Get(two.Id)! })
        {
            var t = item.Transform!;
            Assert.True(item.Visible && t.X >= 0 && t.Y >= 0 && t.X + t.W <= 1 && t.Y + t.H <= 1);
            Assert.Equal(3.0, t.W * 1080 / (t.H * 1920), 3);
        }
    }
}
