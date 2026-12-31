using System.Text.Json;
using System.Xml.Linq;
using StreamerPro4.Core;
using Xunit;
using Xunit.Abstractions;

namespace StreamerPro4.Tests;

/// <summary>
/// Color: las fórmulas Log de cada fabricante, los LUT incluidos (validados con números: cartulina gris del 18 %, negro,
/// blanco y una rampa), los looks de Corillo, el formato .cube/.png y que lo guardado de antes abre igual.
/// </summary>
public class ColorTests
{
    readonly ITestOutputHelper _out;
    public ColorTests(ITestOutputHelper output) { _out = output; }

    static string RepoDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "StreamerPro4", "StreamerPro4", "StreamerPro4.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("no encuentro la raíz del repo");
    }

    static string LutDir() => Path.Combine(RepoDir(), "StreamerPro4", "StreamerPro4", "luts");

    public static IEnumerable<object[]> Curves() => Enum.GetValues<LogCurve>().Select(c => new object[] { c });

    static BuiltInLut LutOf(LogCurve c) => BuiltInLuts.All.Single(l => l.Key == c switch
    {
        LogCurve.SLog3 => "slog3", LogCurve.VLog => "vlog", LogCurve.CLog3 => "clog3",
        LogCurve.FLog => "flog", LogCurve.NLog => "nlog", _ => "dlog",
    });

    // ================================================================ fórmulas

    [Theory, MemberData(nameof(Curves))]
    public void Curve_roundtrips(LogCurve c)
    {
        foreach (var lin in new[] { 0.0, 0.001, 0.005, 0.01, 0.02, 0.09, 0.18, 0.36, 0.9, 2.0, 8.0 })
        {
            double v = LogCurves.FromLinear(c, lin);
            Assert.InRange(LogCurves.ToLinear(c, v), lin - 1e-6 - lin * 1e-6, lin + 1e-6 + lin * 1e-6);
        }
        // Sube siempre (más luz = más nivel).
        double prev = double.MinValue;
        for (double v = 0; v <= 1.0001; v += 0.01) { double l = LogCurves.ToLinear(c, v); Assert.True(l > prev, $"{c} no sube en {v}"); prev = l; }
    }

    [Fact]
    public void Curves_match_the_published_gray_points()
    {
        // Lo que dicen los fabricantes del 18 %: S-Log3 código 420, V-Log código 433, F-Log código 470 (10 bits),
        // C-Log3 34.3 % IRE.
        Assert.Equal(420, LogCurves.LinToSLog3(0.18) * 1023, 1);
        Assert.Equal(433, LogCurves.LinToVLog(0.18) * 1023, 0);
        Assert.Equal(470, LogCurves.LinToFLog(0.18) * 1023, 0);
        Assert.Equal(0.343, LogCurves.LinToCLog3(0.18), 3);
        // Negro de cada curva (lo que escribe la cámara con la tapa puesta): S-Log3 código 95, V-Log 128, F-Log 95.
        Assert.Equal(95, LogCurves.LinToSLog3(0) * 1023, 1);
        Assert.Equal(128, LogCurves.LinToVLog(0) * 1023, 0);
        Assert.Equal(95, LogCurves.LinToFLog(0) * 1023, 0);
    }

    [Fact]
    public void Gamut_matrices_keep_white_and_invert()
    {
        foreach (var g in new[] { LogCurves.SGamut3Cine, LogCurves.VGamut, LogCurves.CinemaGamut, LogCurves.Rec2020, LogCurves.DGamut })
        {
            var m = LogCurves.ToRec709(g);
            for (int i = 0; i < 3; i++) Assert.Equal(1.0, m[i, 0] + m[i, 1] + m[i, 2], 6); // el blanco sigue blanco
            var id = LogCurves.Mul(m, LogCurves.Inv(m));
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) Assert.Equal(i == j ? 1 : 0, id[i, j], 9);
            // Una gama más ancha que 709: su rojo puro tiene que salir con el rojo por encima de 1 o el verde/azul negativos.
            var red = LogCurves.Mul(m, new[] { 1.0, 0, 0 });
            Assert.True(red[0] > 1 || red[1] < 0 || red[2] < 0, $"{g.Name} no es más ancha que 709");
        }
        // 709 → 709 es la identidad.
        var same = LogCurves.ToRec709(LogCurves.Rec709);
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) Assert.Equal(i == j ? 1 : 0, same[i, j], 9);
        // S-Gamut3.Cine → 709, primera fila, como la publica Sony en su documento (1.6269 −0.5401 −0.0868), con 3 decimales.
        var s = LogCurves.ToRec709(LogCurves.SGamut3Cine);
        Assert.Equal(1.6269, s[0, 0], 2);
        Assert.Equal(-0.5401, s[0, 1], 2);
    }

    // ================================================================ LUT incluidos: validación con números

    /// <summary>
    /// Por cada Log: la cámara «graba» (fórmula del fabricante) una cartulina gris del 18 %, negro, blanco del 90 %,
    /// un alto de 4× y una rampa de −8 a +6 pasos; se le aplica el .cube tal como va en el paquete (leído del texto, con
    /// interpolación trilineal como la tarjeta). 18 % tiene que quedar en 0.40–0.45 de 709, el negro abajo, el blanco
    /// claro sin quemarse, y la rampa siempre subiendo sin cambiar de color.
    /// </summary>
    [Theory, MemberData(nameof(Curves))]
    public void Log_lut_lands_gray_black_and_white(LogCurve c)
    {
        var lut = CubeLut.Parse(new StringReader(LutFactory.CubeText(LutOf(c))));
        Assert.Equal(33, lut.Size);
        double Out(double lin) { double v = LogCurves.FromLinear(c, lin); return lut.Apply(v, v, v).R; }
        double gray = Out(0.18), black = Out(0), white = Out(0.90), bright = Out(4.0), log18 = LogCurves.FromLinear(c, 0.18);
        _out.WriteLine($"{c}: 18 % en Log {log18:0.000} → 709 {gray:0.000}; negro {LogCurves.FromLinear(c, 0):0.000} → {black:0.000}; blanco 90 % → {white:0.000}; 4× → {bright:0.000}");
        Assert.InRange(gray, 0.40, 0.45);
        Assert.InRange(black, 0.0, 0.04);
        Assert.InRange(white, 0.75, 0.90);
        Assert.InRange(bright, 0.95, 1.0);
        // La rampa: siempre sube, y el gris se queda gris. Entre los puntos del cubo (33³) la interpolación mezcla
        // vecinos que no son grises; eso da un tinte pequeño (C-Log3, con la gama más ancha, es el peor: ~3/255 en las
        // sombras). Más de 3.5/255 en cualquier punto, falla.
        double prev = -1, worst = 0, worstStop = 0;
        for (double stop = -8; stop <= 6; stop += 0.25)
        {
            double lin = 0.18 * Math.Pow(2, stop), v = LogCurves.FromLinear(c, lin);
            var (r, g, b) = lut.Apply(v, v, v);
            double y = (r + g + b) / 3;
            Assert.True(y >= prev - 1e-4, $"{c}: la rampa baja en {stop} pasos");
            double tint = Math.Max(Math.Abs(r - g), Math.Max(Math.Abs(r - b), Math.Abs(g - b)));
            if (tint > worst) { worst = tint; worstStop = stop; }
            Assert.True(tint <= 3.5 / 255, $"{c}: el gris cambia de color en {stop} pasos ({r:0.000},{g:0.000},{b:0.000})");
            prev = y;
        }
        _out.WriteLine($"{c}: tinte máximo en la rampa {worst * 255:0.0}/255 (en {worstStop} pasos)");
    }

    [Theory, MemberData(nameof(Curves))]
    public void Log_lut_brings_back_color(LogCurve c)
    {
        // Un rojo medio de 709 «grabado» en Log se ve lavado; con el LUT vuelve a ser rojo (más saturado que en Log).
        var to = LogCurves.Inv(LogCurves.ToRec709(LogCurves.GamutOf(c)));
        var cam = LogCurves.Mul(to, new[] { 0.30, 0.06, 0.04 });
        double[] v = cam.Select(x => LogCurves.FromLinear(c, x)).ToArray();
        var lut = LutFactory.Build(LutOf(c));
        var (r, g, b) = lut.Apply(v[0], v[1], v[2]);
        double satLog = v.Max() - v.Min(), sat709 = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
        _out.WriteLine($"{c}: rojo en Log ({v[0]:0.000},{v[1]:0.000},{v[2]:0.000}) → 709 ({r:0.000},{g:0.000},{b:0.000})");
        Assert.True(r > g && r > b);
        Assert.True(sat709 > satLog * 1.25, $"{c}: el color no vuelve ({satLog:0.000} → {sat709:0.000})");
    }

    [Fact]
    public void Lut_files_in_the_package_are_exactly_the_generator_output()
    {
        string dir = LutDir();
        bool regen = Environment.GetEnvironmentVariable("SP4_REGENERAR_LUTS") == "1";
        if (regen) Directory.CreateDirectory(dir);
        foreach (var l in BuiltInLuts.All)
        {
            string path = Path.Combine(dir, l.File), text = LutFactory.CubeText(l);
            if (regen) File.WriteAllText(path, text);
            Assert.True(File.Exists(path), $"falta {l.File} (SP4_REGENERAR_LUTS=1 dotnet test lo crea)");
            Assert.Equal(text, File.ReadAllText(path).Replace("\r\n", "\n"));
        }
        // Nada más en la carpeta (un .cube copiado de un fabricante no se cuela).
        var extra = Directory.GetFiles(dir, "*.cube").Select(Path.GetFileName).Except(BuiltInLuts.All.Select(l => l.File)).ToList();
        Assert.Empty(extra);
    }

    // ================================================================ looks de Corillo

    [Fact]
    public void Corillo_looks_do_what_they_say()
    {
        var warm = LutFactory.Warm(0.5, 0.5, 0.5);
        Assert.True(warm.Item1 > warm.Item3 + 0.03, "Cálido: el gris no se calienta");
        var cool = LutFactory.Cool(0.5, 0.5, 0.5);
        Assert.True(cool.Item3 > cool.Item1 + 0.03, "Frío: el gris no se enfría");
        // Los blancos casi blancos (no amarillos ni azules).
        var ww = LutFactory.Warm(1, 1, 1);
        Assert.True(ww.Item1 - ww.Item3 < 0.08);

        var soft0 = LutFactory.SoftContrast(0, 0, 0); var soft1 = LutFactory.SoftContrast(1, 1, 1);
        Assert.InRange(soft0.Item1, 0.02, 0.06); // negro un poco levantado
        Assert.InRange(soft1.Item1, 0.94, 0.98); // blanco un poco bajado
        Assert.Equal(0.5, LutFactory.SoftContrast(0.5, 0.5, 0.5).Item1, 2);

        var n0 = LutFactory.GamerNight(0.1, 0.1, 0.1);
        Assert.True(n0.Item1 > 0.14, "Noche gamer: no levanta las sombras");
        // Un morado LED puro y brillante se calma mucho más que un tono de piel.
        static double Sat((double, double, double) c) => Math.Max(c.Item1, Math.Max(c.Item2, c.Item3)) - Math.Min(c.Item1, Math.Min(c.Item2, c.Item3));
        var purple = LutFactory.GamerNight(0.85, 0.05, 1.0);
        var skin = LutFactory.GamerNight(0.80, 0.60, 0.50);
        double purpleKept = Sat(purple) / 0.95, skinKept = Sat(skin) / 0.30;
        _out.WriteLine($"Noche gamer: morado conserva {purpleKept:P0} de su color, piel {skinKept:P0}");
        Assert.True(purpleKept < 0.75 && skinKept > 0.85);

        foreach (var l in BuiltInLuts.All.Where(l => l.Group == BuiltInLut.GroupLook))
        {
            var lut = LutFactory.Build(l);
            double prev = -1;
            for (double x = 0; x <= 1.0001; x += 0.05) { double y = lut.Apply(x, x, x).R; Assert.True(y >= prev - 1e-4, $"{l.Name} baja en {x}"); prev = y; }
        }
    }

    // ================================================================ formato

    [Fact]
    public void Cube_parses_writes_and_interpolates()
    {
        var id = CubeLut.Generate(17, (r, g, b) => (r, g, b), "identidad");
        var back = CubeLut.Parse(new StringReader(id.ToCubeText(new[] { "una nota" })));
        Assert.Equal(17, back.Size);
        Assert.Equal("identidad", back.Title);
        var (R, G, B) = back.Apply(0.123, 0.456, 0.789);
        Assert.Equal(0.123, R, 3); Assert.Equal(0.456, G, 3); Assert.Equal(0.789, B, 3);
        // Un 1D también.
        var one = CubeLut.Parse(new StringReader("LUT_1D_SIZE 2\n0 0 0\n1 1 1\n"));
        Assert.True(one.Is1D);
        Assert.Equal(0.25, one.Apply(0.25, 0.5, 0.75).R, 6);
        // Con dominio.
        var dom = CubeLut.Parse(new StringReader("LUT_3D_SIZE 2\nDOMAIN_MIN 0 0 0\nDOMAIN_MAX 2 2 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n"));
        Assert.Equal(0.5, dom.Apply(1, 1, 1).R, 6);
        Assert.Throws<FormatException>(() => CubeLut.Parse(new StringReader("LUT_3D_SIZE 33\n0 0 0\n")));
    }

    [Fact]
    public void Png_lut_uses_the_obs_layout()
    {
        // Un PNG identidad de 512×512: cuadro z en (z%8, z/8), rojo = x, verde = y.
        var px = new byte[512 * 512 * 4];
        for (int z = 0; z < 64; z++)
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    int i = (((z / 8) * 64 + y) * 512 + (z % 8) * 64 + x) * 4;
                    px[i] = (byte)Math.Round(x * 255 / 63.0); px[i + 1] = (byte)Math.Round(y * 255 / 63.0); px[i + 2] = (byte)Math.Round(z * 255 / 63.0); px[i + 3] = 255;
                }
        var lut = CubeLut.FromPng(512, 512, px);
        var (r, g, b) = lut.Apply(0.2, 0.6, 0.9);
        Assert.Equal(0.2, r, 2); Assert.Equal(0.6, g, 2); Assert.Equal(0.9, b, 2);
        Assert.Throws<FormatException>(() => CubeLut.FromPng(256, 256, new byte[256 * 256 * 4]));
    }

    [Fact]
    public void Rgba_thumbnail_applies_with_amount()
    {
        var lut = CubeLut.Generate(9, (r, g, b) => (1 - r, 1 - g, 1 - b), "negativo");
        var px = new byte[] { 255, 0, 128, 255 };
        var half = (byte[])px.Clone();
        lut.ApplyRgba(px);
        Assert.Equal(new byte[] { 0, 255, 127, 255 }, px);
        lut.ApplyRgba(half, 0.5);
        Assert.InRange(half[0], 126, 129);
    }

    // ================================================================ guardar

    [Fact]
    public void Old_scenes_open_without_color_and_new_ones_keep_it()
    {
        // escenas.json de la beta 4: sin «Color».
        const string old = """{"Scenes":[{"Name":"Principal","Sources":[{"Id":"abc","Kind":"Camera","Name":"Cámara","Settings":{"video_device_id":"x"},"Style":{"Shape":"rounded"}}]}],"CurrentScene":"Principal"}""";
        var c = JsonSerializer.Deserialize<SceneCollection>(old)!.Normalize();
        var cam = c.Scenes[0].Sources[0];
        Assert.Null(cam.Color);
        Assert.Equal("x", cam.Settings["video_device_id"]);
        Assert.False(cam.Settings.ContainsKey(CameraKeys.KeepActive));

        cam.Color = new SourceColor { Lut = BuiltInLuts.All[0].Id, Amount = 0.7, Exposure = 0.2 };
        var json = JsonSerializer.Serialize(c);
        Assert.DoesNotContain("HasLut", json);
        var again = JsonSerializer.Deserialize<SceneCollection>(json)!.Normalize().Scenes[0].Sources[0].Color!;
        Assert.Equal("incluido:slog3", again.Lut);
        Assert.Equal(0.7, again.Amount, 6);
        Assert.Equal(0.2, again.Exposure, 6);

        // Todo neutro = no se guarda nada (sin filtros).
        var neutral = new SceneCollection { Scenes = { new SceneConfig { Name = "a", Sources = { new SourceConfig { Color = new SourceColor() } } } } }.Normalize();
        Assert.Null(neutral.Scenes[0].Sources[0].Color);
    }

    [Fact]
    public void Color_values_clamp_and_map_to_obs()
    {
        var c = new SourceColor { Amount = 3, Exposure = double.NaN, Contrast = -9, Lut = "  " }.Normalize();
        Assert.Equal(1, c.Amount);
        Assert.Equal(0, c.Exposure);
        Assert.Equal(-1, c.Contrast);
        Assert.Null(c.Lut);
        Assert.True(c.HasAdjustments);

        var n = new SourceColor().FilterValues();
        Assert.Equal((0.0, 0.0, 0.0, 0xFFFFFFL), n);
        var warm = new SourceColor { Temperature = 1 }.FilterValues();
        Assert.True((warm.ColorMultiply & 0xFF) == 0xFF && ((warm.ColorMultiply >> 16) & 0xFF) < 0xE0, "cálido baja el azul");
        var cool = new SourceColor { Temperature = -1 }.FilterValues();
        Assert.True((cool.ColorMultiply & 0xFF) < 0xE0 && ((cool.ColorMultiply >> 16) & 0xFF) == 0xFF, "frío baja el rojo");
    }

    [Fact]
    public void Settings_keep_lut_folder_and_favorites()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("""{"ServerUrl":"rtmp://media.corillo.live/live"}""")!.Normalize();
        Assert.Null(s.LutFolder);
        Assert.Empty(s.LutFavorites);
        s.LutFavorites.AddRange(new[] { "incluido:slog3", "incluido:slog3", " ", @"C:\LUTs\mi.cube" });
        s.LutFolder = " ";
        s.Normalize();
        Assert.Equal(new[] { "incluido:slog3", @"C:\LUTs\mi.cube" }, s.LutFavorites);
        Assert.Null(s.LutFolder);
    }

    [Fact]
    public void Built_in_ids_and_paths()
    {
        Assert.Equal(10, BuiltInLuts.All.Count);
        Assert.Equal(6, BuiltInLuts.All.Count(l => l.Group == BuiltInLut.GroupCamera));
        Assert.Equal(Path.Combine("luts", "sp4-sony-slog3-sgamut3cine-a-709.cube"), BuiltInLuts.PathFor("incluido:slog3", "luts"));
        Assert.Null(BuiltInLuts.PathFor("incluido:no-existe", "luts"));
        Assert.Equal(@"D:\mis luts\a.cube", BuiltInLuts.PathFor(@"D:\mis luts\a.cube", "luts"));
        Assert.Equal("Noche gamer", BuiltInLuts.DisplayName("incluido:noche-gamer"));
        Assert.True(BuiltInLuts.IsLutFile("x.CUBE") && BuiltInLuts.IsLutFile("y.png") && !BuiltInLuts.IsLutFile("z.3dl"));
    }

    // ================================================================ capturadoras

    [Theory]
    [InlineData("Cam Link 4K", true)]
    [InlineData("Elgato HD60 X", true)]
    [InlineData("RØDE Streamer X", true)]
    [InlineData("AVerMedia Live Gamer ULTRA 2.1", true)]
    [InlineData("USB Video", true)]
    [InlineData("HDMI Capture", true)]
    [InlineData("Elgato Facecam MK.2", false)]
    [InlineData("Logitech BRIO", false)]
    [InlineData("OBSBOT Tiny 3", false)]
    [InlineData("NVIDIA Broadcast", false)]
    [InlineData("", false)]
    public void Detects_capture_cards_by_name(string name, bool expected) =>
        Assert.Equal(expected, CaptureDevices.LooksLikeCaptureCard(name));

    [Fact]
    public void Picks_up_to_1080p_at_30_or_60()
    {
        var modes = new List<CameraMode>
        {
            new(3840, 2160, new[] { 30.0, 25 }, new long[] { 301 }),
            new(1920, 1080, new[] { 60.0, 30, 59.94 }, new long[] { 400, 301 }),
            new(1280, 720, new[] { 60.0, 30 }, new long[] { 301 }),
        };
        Assert.Equal(("1920x1080", 30.0), (CaptureDevices.PickDefault(modes, 30)!.Value.Mode.Resolution, CaptureDevices.PickDefault(modes, 30)!.Value.Fps));
        Assert.Equal(60.0, CaptureDevices.PickDefault(modes, 60)!.Value.Fps);
        // Si 1080p no da 60, a 60 se prefiere 720p a 60.
        var no60 = new List<CameraMode> { new(1920, 1080, new[] { 30.0 }, new long[0]), new(1280, 720, new[] { 60.0 }, new long[0]) };
        Assert.Equal("1280x720", CaptureDevices.PickDefault(no60, 60)!.Value.Mode.Resolution);
        // Solo 4K: 4K.
        Assert.Equal("3840x2160", CaptureDevices.PickDefault(new[] { new CameraMode(3840, 2160, new[] { 30.0 }, new long[0]) }, 30)!.Value.Mode.Resolution);
        Assert.Null(CaptureDevices.PickDefault(Array.Empty<CameraMode>(), 30));
        Assert.Equal(333333, CaptureDevices.Interval(30));
        Assert.Equal(166833, CaptureDevices.Interval(60000 / 1001.0));
        Assert.Equal("59.94", CaptureDevices.FpsText(CaptureDevices.FpsFromInterval(166833)));
        Assert.True(new CameraMode(1920, 1080, new[] { 30.0 }, new[] { CameraKeys.DshowP010 }).HasP010);
    }

    [Fact]
    public void Camera_keys_map_to_dshow()
    {
        Assert.Equal(201, CameraKeys.DshowFormat("nv12"));
        Assert.Equal(301, CameraKeys.DshowFormat("yuy2"));
        Assert.Equal(400, CameraKeys.DshowFormat("mjpeg"));
        Assert.Equal(0, CameraKeys.DshowFormat(null));
        Assert.Equal(2, CameraKeys.DshowBuffering("off"));
        Assert.Equal("default", CameraKeys.DshowRange("auto"));
        Assert.Equal("full", CameraKeys.DshowRange("full"));
        Assert.Equal("601", CameraKeys.DshowSpace("601"));
        var c = new SourceConfig { Settings = { [CameraKeys.AudioDelayMs] = "5000" } };
        Assert.Equal(2000, CameraKeys.AudioDelay(c));
        Assert.Equal(0, CameraKeys.AudioDelay(new SourceConfig()));
    }

    // ================================================================ textos

    [Fact]
    public void Color_strings_exist_in_spanish_and_english()
    {
        string dir = Path.Combine(RepoDir(), "StreamerPro4", "StreamerPro4", "Strings");
        HashSet<string> Keys(string f) => XDocument.Load(Path.Combine(dir, f)).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).Where(k => k != null).Select(k => k!).ToHashSet();
        var es = Keys("color.es.xaml"); var en = Keys("color.en.xaml");
        Assert.NotEmpty(es);
        Assert.Empty(es.Except(en));
        Assert.Empty(en.Except(es));
    }
}
