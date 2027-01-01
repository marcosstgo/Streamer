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
        return new TitlePlan(Enumerable.Range(0, n).Select(i => new TitleLetter(110 + w * (i + .5), 320, w * .9, 0, i / 5, i)).ToArray(), new[] { new TitleLine(110, 1810, 400, 150) }, 200) { Low = 440, High = 230 };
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
            Assert.All(to, o => Assert.True(double.IsFinite(o.Dx + o.Dy + o.Sx + o.Sy + o.Rot + o.Alpha + o.Blur + o.Glow + o.Flash + o.Dim + o.Under + o.Tint) && o.As >= 0 && o.As <= n && o.Alpha is >= 0 and <= 1 && o.Sx > 0 && o.Sy > 0 && Math.Abs(o.Dy) < 320));
            if (s.Bar is { } b) Assert.True(b.X1 >= b.X0 && b.Y1 >= b.Y0 && b.Y1 <= Titles.Height);
            Assert.True(double.IsFinite(s.ShakeX + s.ShakeY));
            if (TitleMotion.Quiet(style, t)) Assert.All(to, o => Assert.True(o.Alpha > .999 && Math.Abs(o.Dx) < .5 && Math.Abs(o.Dy) < .5 && o.Blur < .001 && o.Flash < .001, $"{Titles.Styles[style].Id} a los {t:0.00} s: {o.Alpha} {o.Dx} {o.Dy}"));
        }
        TitleMotion.Poses(style, p, 0, to, still: true);
        Assert.All(to, o => Assert.Equal(TitlePose.Rest, o));
    }

    /// <summary>Cuando dice que se ve igual, tiene que verse igual: si no, el título se quedaría trabado a mitad de un movimiento.</summary>
    [Theory, MemberData(nameof(Every))]
    public void Lo_que_no_se_redibuja_se_ve_igual(int style, int n)
    {
        var p = Plan(n);
        TitlePose[] now = new TitlePose[n], drawn = new TitlePose[n];
        int saved = 0;
        for (double t = 0; t < 40; t += 1 / 60.0)
        {
            double f = TitleMotion.Frame(style, p, t);
            if (f == t) continue;
            saved++;
            TitleMotion.Poses(style, p, t, now); TitleMotion.Poses(style, p, f, drawn);
            for (int i = 0; i < n; i++)
            {
                var (a, b) = (now[i], drawn[i]);
                Assert.True(new[] { a.Dx - b.Dx, a.Dy - b.Dy, a.Sx - b.Sx, a.Sy - b.Sy, a.Alpha - b.Alpha, a.Blur - b.Blur, a.Glow - b.Glow, a.Flash - b.Flash, a.Dim - b.Dim, a.Under - b.Under, a.Tint - b.Tint, a.As - b.As, Math.Sin(a.Rot) - Math.Sin(b.Rot), Math.Cos(a.Rot) - Math.Cos(b.Rot) }.All(v => Math.Abs(v) < .02), $"{Titles.Styles[style].Id} a los {t:0.00}");
            }
            var (s, d) = (TitleMotion.Scene(style, p, t), TitleMotion.Scene(style, p, f));
            Assert.True(s.Bar.HasValue == d.Bar.HasValue && double.IsNaN(s.Shine) == double.IsNaN(d.Shine) && s.Front.HasValue == d.Front.HasValue && s.Front2.HasValue == d.Front2.HasValue && Math.Min(s.WipeX, 5000) == Math.Min(d.WipeX, 5000) && s.Edge == d.Edge && Math.Abs(s.ShakeY - d.ShakeY) < .01, $"adorno de {Titles.Styles[style].Id} a los {t:0.00}");
            if (s.Bar is { } x && d.Bar is { } y) Assert.True(Math.Abs(x.X0 - y.X0) + Math.Abs(x.X1 - y.X1) + Math.Abs(x.Y0 - y.Y0) + Math.Abs(x.Y1 - y.Y1) < .5);
        }
        if (Titles.Styles[style].Id is not (Titles.Wave or Titles.Cheerful or Titles.Ribbons)) Assert.True(saved > 1000, $"{Titles.Styles[style].Id}: {saved}");
    }

    /// <summary>Los adornos (con su inclinación) caben en el cuadro, con una línea y con tres que lo llenan de lado a lado.</summary>
    [Fact]
    public void Los_adornos_no_se_salen_del_cuadro()
    {
        var three = new TitlePlan(Enumerable.Range(0, 30).Select(i => new TitleLetter(120 + i % 10 * 186, 130 + i / 10 * 180, 150, i / 10, i / 5, i)).ToArray(),
            new[] { new TitleLine(90, 1830, 190, 120), new TitleLine(90, 1830, 370, 120), new TitleLine(90, 1830, 550, 120) }, 165) { Low = 600, High = 40 };
        foreach (var p in new[] { Plan(7), three })
            for (int style = 0; style < Titles.Styles.Length; style++)
                for (double t = 0; t < 6; t += 1 / 60.0)
                {
                    var s = TitleMotion.Scene(style, p, t);
                    foreach (var b in new[] { s.Bar, s.Front, s.Front2 }.OfType<TitleBar>())
                    {
                        double lean = Math.Abs(b.Slant) * (b.Y1 - b.Y0) / 2;
                        Assert.True(b.X0 - lean >= 0 && b.X1 + lean <= Titles.Width && b.Y0 >= 0 && b.Y1 <= Titles.Height && b.X1 >= b.X0, $"{Titles.Styles[style].Id} a los {t:0.00}: {b}");
                    }
                }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(Titles.MaxText)]
    public void La_maquina_de_escribir_va_en_orden(int n)
    {
        var p = Plan(n);
        var to = new TitlePose[n];
        for (double t = 0; t < 5; t += .004)
        {
            TitleMotion.Poses(Titles.Styles.ToList().FindIndex(s => s.Id == Titles.Typewriter), p, t, to);
            Assert.True(to.SkipWhile(o => o.Alpha > 0).All(o => o.Alpha == 0), $"a los {t:0.000}");
        }
    }

    static readonly TitleClock Five = new(new[] { 400.0, 600, 960, 1300, 1500 }, 200, 220, 540, 500, 300);
    static string Shows(double t, bool still = false) => string.Concat(Enumerable.Range(0, 5).Select(i => TitleMotion.Digit(Five, i, t, still).Now is var d && d == 10 ? ":" : d.ToString()));

    [Theory]
    [InlineData(0, "05:00")]
    [InlineData(1.9, "05:00")]
    [InlineData(2.1, "04:59")]
    [InlineData(61.5, "04:00")]
    [InlineData(300.5, "00:01")]
    [InlineData(301.5, "00:00")]
    [InlineData(9000, "00:00")]
    public void La_cuenta_baja_un_numero_por_segundo_y_se_queda_en_cero(double t, string shows)
    {
        Assert.Equal(shows, Shows(t));
        var p = Plan(7) with { Clock = Five };
        Assert.Equal(shows, Shows(TitleMotion.Frame(Array.FindIndex(Titles.Styles, s => s.Counts), p, t)));
    }

    /// <summary>Solo se dibuja mientras cae un número, y lo que no se dibuja se ve igual; en cero ya no se dibuja más.</summary>
    [Fact]
    public void La_cuenta_solo_se_dibuja_cuando_cambia()
    {
        int style = Array.FindIndex(Titles.Styles, s => s.Counts);
        var p = Plan(7) with { Clock = Five };
        var frames = new HashSet<double>();
        for (int i = 180; i < 60 * 400; i++)
        {
            double t = i / 60.0, f = TitleMotion.Frame(style, p, t);
            frames.Add(f);
            for (int s = 0; s < 5; s++)
            {
                var (a, b) = (TitleMotion.Digit(Five, s, t, false), TitleMotion.Digit(Five, s, f, false));
                Assert.True(a.Now == b.Now && Math.Abs(a.NowOff - b.NowOff) < 1 && (a.Old < 0 || b.Old >= 0 || Math.Abs(a.OldOff) >= Five.Y1 - Five.Y0 - 1), $"{t:0.000} → {f:0.000}: {a} {b}");
            }
            Assert.Equal(TitleMotion.CountLeft(Five, t), TitleMotion.CountLeft(Five, f), 4);
        }
        Assert.True(frames.Count < 300 * 26, $"{frames.Count}");
        Assert.Equal(TitleMotion.Frame(style, p, 320), TitleMotion.Frame(style, p, 390));
    }

    [Fact]
    public void Sin_animacion_la_cuenta_tambien_baja()
    {
        var p = Plan(7) with { Clock = Five };
        Assert.Equal(new[] { "05:00", "04:59", "00:00" }, new[] { .5, 1.5, 500 }.Select(t => Shows(TitleMotion.StillFrame(p, t), true)));
        Assert.Equal(TitleMotion.Still, TitleMotion.StillFrame(Plan(7), 3));
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("12", 12)]
    [InlineData("0", 1)]
    [InlineData("500", 99)]
    [InlineData("-3", 5)]
    public void Los_minutos_se_guardan_y_se_acotan(string saved, int minutes)
    {
        var c = New(Titles.Countdown);
        c.Settings[Titles.Minutes] = saved;
        Assert.Equal(minutes, Titles.MinutesOf(c));
        var to = new SourceConfig { Kind = SourceKind.Image };
        Titles.Copy(c, to);
        Assert.Equal(minutes, Titles.MinutesOf(to));
    }

    /// <summary>Las dos cintas, con su giro, caben a lo alto del cuadro y terminan cruzándolo entero.</summary>
    [Fact]
    public void Las_cintas_cruzan_el_cuadro_sin_salirse()
    {
        for (int i = 0; i < 2; i++)
        {
            var r = TitleMotion.Ribbon(i, 3, false);
            double reach = Titles.Width / 2 * Math.Abs(Math.Tan(r.Rot)) + 88 / Math.Cos(r.Rot);
            Assert.True(r.Cy - reach >= 0 && r.Cy + reach <= Titles.Height, $"{i}: {r.Cy} ± {reach}");
            Assert.True((r.To - r.From) / 2 * Math.Cos(r.Rot) > Titles.Width / 2 + 88 * Math.Abs(Math.Sin(r.Rot)));
            Assert.True(TitleMotion.Ribbon(i, 0, false) is var s && s.To - s.From < 1);
        }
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

    /// <summary>El color de la sombra se lee por cada letra y cada cuadro mientras el título se mueve: igual que antes, pero sin basura para el recolector.</summary>
    [Fact]
    public void Leer_un_color_al_dibujar_no_reserva_memoria()
    {
        var all = Titles.Styles.SelectMany(s => new[] { s.A, s.B, s.C, s.DropColor }).ToArray();
        foreach (var hex in all) Assert.Equal(Convert.ToInt32(hex[1..], 16), Titles.Rgb(hex));
        int sum = 0;
        long Bytes()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10_000; i++) sum += Titles.Rgb(all[i % all.Length]);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Bytes(); // la primera vez el JIT puede reservar algo suyo
        // Antes eran 40 bytes por llamada: 400 000 aquí.
        Assert.Equal(0, Bytes());
        Assert.NotEqual(0, sum);
    }
}
