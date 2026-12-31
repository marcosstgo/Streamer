using StreamerPro4.Core;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

public class BackgroundTests
{
    static SourceConfig New(string kind = AnimatedBackgrounds.Neon)
    {
        var c = new SourceConfig { Kind = SourceKind.Color };
        AnimatedBackgrounds.Set(c, kind, "#112233", "#445566", "#778899", 0.5);
        return c;
    }

    [Fact]
    public void Guarda_y_lee_lo_escogido()
    {
        var c = New();
        Assert.True(AnimatedBackgrounds.Is(c));
        Assert.Equal((3, 0x112233, 0x445566, 0x778899, 0.5), AnimatedBackgrounds.LookOf(c));
        var other = New(AnimatedBackgrounds.Aurora);
        AnimatedBackgrounds.Copy(c, other);
        Assert.Equal(AnimatedBackgrounds.LookOf(c), AnimatedBackgrounds.LookOf(other));
    }

    [Fact]
    public void Vuelve_igual_al_reabrir_la_app()
    {
        using var dir = new TempDir();
        var c = New("ondas");
        new ConfigStore(dir.Path).SaveScenes(new SceneCollection { Scenes = { new SceneConfig { Name = "Espera", Sources = { c } } } });
        var back = new ConfigStore(dir.Path).LoadScenes()!.Scenes.Single(x => x.Name == "Espera").Sources.Single(x => x.Id == c.Id);
        Assert.True(AnimatedBackgrounds.Is(back));
        Assert.Equal(AnimatedBackgrounds.LookOf(c), AnimatedBackgrounds.LookOf(back));
    }

    [Fact]
    public void Un_color_liso_no_es_un_fondo_animado() => Assert.False(AnimatedBackgrounds.Is(new SourceConfig { Kind = SourceKind.Color, Settings = { ["color"] = "1" } }));

    [Theory]
    [InlineData("otro", "azul", "NaN")]
    [InlineData("", "", "")]
    [InlineData("ondas ", "#12", "1e999")]
    public void Lo_danado_sale_de_fabrica(string kind, string color, string speed)
    {
        var c = new SourceConfig { Kind = SourceKind.Color, Settings = { [AnimatedBackgrounds.Key] = kind, [AnimatedBackgrounds.ColorA] = color, [AnimatedBackgrounds.Speed] = speed } };
        Assert.Equal((0, 0xFF5A1F, 0x2458FF, 0xFFFFFF, 1.0), AnimatedBackgrounds.LookOf(c));
    }

    [Fact]
    public void Entra_detras_de_todo_pero_encima_de_los_colores_de_abajo()
    {
        var game = new SourceConfig { Kind = SourceKind.Game };
        var plain = new SourceConfig { Kind = SourceKind.Color };
        Assert.Equal(0, AnimatedBackgrounds.NewIndex(new List<SourceConfig>()));
        Assert.Equal(1, AnimatedBackgrounds.NewIndex(new[] { game }));
        Assert.Equal(1, AnimatedBackgrounds.NewIndex(new[] { game, New(), plain }));
        Assert.Equal(2, AnimatedBackgrounds.NewIndex(new[] { plain, game }));
    }

    [Fact]
    public void En_el_vertical_llena_todo()
    {
        var bg = New();
        var item = VerticalMath.Build(VerticalTemplate.CameraTop, new[] { new SourceConfig { Kind = SourceKind.Game }, bg }).Get(bg.Id)!;
        Assert.True(item.Visible && item.Fill && item.Transform == null);
    }

    [Fact]
    public void El_tiempo_nunca_crece_y_cierra_con_un_fundido()
    {
        for (double t = 0; t < 3 * BackgroundLook.Loop; t += 0.37)
        {
            var (now, next, mix) = BackgroundLook.At(t);
            Assert.InRange(now, 0, BackgroundLook.Loop + BackgroundLook.Fade);
            Assert.InRange(mix, 0, 1);
            if (mix > 0) Assert.Equal(now - BackgroundLook.Loop, next, 2);
        }
        // Al acabar el fundido se ve solo la vuelta nueva, en el mismo segundo en que sigue.
        var end = BackgroundLook.At(BackgroundLook.Loop - 0.001);
        Assert.InRange(end.Mix, 0.999, 1);
        Assert.Equal(end.Next, BackgroundLook.At(BackgroundLook.Loop).Now, 2);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1080, 540)] // los suaves, a la mitad
    [InlineData(1, 0, 1920, 1080, 900)]
    [InlineData(2, 0, 1280, 720, 360)]
    [InlineData(3, 0, 1080, 1920, 1080)]
    [InlineData(3, 0, 3840, 2160, 1440)]
    [InlineData(4, 0, 1920, 1080, 1080)]
    [InlineData(5, 0, 1920, 1080, 900)]
    [InlineData(1, 162, 1920, 1080, 162)]
    public void La_textura_sigue_al_lienzo(int kind, int preview, int w, int h, uint expected) => Assert.Equal(expected, ObsBackground.TextureHeight(kind, preview, w, h));

    [Fact]
    public void Los_colores_listos_son_validos_y_distintos()
    {
        Assert.All(AnimatedBackgrounds.Palettes, p => Assert.All(new[] { p.A, p.B, p.C }, c => Assert.Equal(c, BorderPalette.Normalize(c))));
        Assert.Equal(AnimatedBackgrounds.Palettes.Length, AnimatedBackgrounds.Palettes.Select(p => p.Id).Distinct().Count());
    }
}
