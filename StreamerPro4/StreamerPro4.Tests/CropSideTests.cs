using StreamerPro4.Core;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Recortar por los lados, «Cuadrado» y el menú que no tapa la cámara.</summary>
public class CropSideTests
{
    static void Near(double a, double b, double tol = 0.01) => Assert.True(Math.Abs(a - b) <= tol, $"{a} ≠ {b}");

    [Theory]
    [InlineData(1920, 1080, 0)] [InlineData(1920, 1080, 1)] [InlineData(1280, 720, 0.7)] [InlineData(1080, 1920, 1)]
    [InlineData(640, 480, 3)] [InlineData(1920, 1080, 150)] [InlineData(3, 2, 0.005)] [InlineData(0, 0, 1)] [InlineData(1920, 1080, double.NaN)]
    public void The_filter_and_the_core_see_the_same_view(int w, int h, double aspect)
    {
        var a = ZoomMath.View(w, h, aspect);
        var b = StyleLook.View((uint)w, (uint)h, aspect);
        Assert.Equal(((uint)a.W, (uint)a.H), b);
        Assert.True(a.W <= w && a.H <= h);
    }

    [Fact]
    public void Old_scenes_have_no_crop_and_odd_values_are_dropped()
    {
        var old = System.Text.Json.JsonSerializer.Deserialize<SourceStyle>("{\"Shape\":\"rounded\"}")!;
        Assert.False(old.IsFramed);
        foreach (var bad in new[] { double.NaN, double.PositiveInfinity, -1, 0.0001, 5000 })
            Assert.Equal(0, new SourceStyle { ViewAspect = bad }.Normalize().ViewAspect);
        var back = System.Text.Json.JsonSerializer.Deserialize<SourceStyle>(System.Text.Json.JsonSerializer.Serialize(new SourceStyle { ViewAspect = 0.8 }))!;
        Assert.Equal(0.8, back.Normalize().ViewAspect);
    }

    // Una cámara 1920×1080 vista a 480×270: cada píxel del lienzo son 4 de la fuente.
    static readonly LayoutRect Full = new(0, 0, 1920, 1080), Rect = new(100, 100, 480, 270);

    [Fact]
    public void Cropping_the_right_side_leaves_the_picture_where_it_was()
    {
        var w = ZoomMath.CropTo(1920, 1080, Full, Rect, Rect with { W = 300 });
        Near(0, w.X); Near(1200, w.W); Near(1080, w.H);
        var (a, z, fx, fy) = ZoomMath.FromWindow(1920, 1080, w);
        Near(300 / 270.0, a); Near(1, z); Near(600 / 1920.0, fx, 0.001); Near(0.5, fy);
        // Lo guardado vuelve a dar la misma ventana.
        var (vw, vh) = ZoomMath.View(1920, 1080, a);
        var again = ZoomMath.Window(1920, 1080, vw, vh, z, fx, fy);
        Near(w.X, again.X, 1); Near(w.W, again.W, 1); Near(w.H, again.H, 1);
    }

    [Fact]
    public void Cropping_two_sides_becomes_zoom_and_the_whole_comes_back()
    {
        var r1 = Rect with { W = 240 };
        var w1 = ZoomMath.CropTo(1920, 1080, Full, Rect, r1);
        var r2 = new LayoutRect(r1.X, r1.Y + 135, 240, 135);
        var w2 = ZoomMath.CropTo(1920, 1080, w1, r1, r2);
        var (a, z, _, _) = ZoomMath.FromWindow(1920, 1080, w2);
        Assert.Equal(0, a); // media y media: la proporción de la fuente otra vez, acercada al doble
        Near(2, z);
        Near(540, w2.Y);
        var whole = ZoomMath.Whole(1920, 1080, w2, r2);
        Near(Rect.X, whole.X); Near(Rect.Y, whole.Y); Near(Rect.W, whole.W); Near(Rect.H, whole.H);
    }

    [Fact]
    public void A_side_stops_where_the_picture_ends()
    {
        var win = new LayoutRect(400, 0, 1000, 1080);
        var at = new LayoutRect(200, 100, 250, 270);
        Near(100, ZoomMath.SideLimits(1920, 1080, win, at, LayoutMath.SideLeft).Min);
        Near(580, ZoomMath.SideLimits(1920, 1080, win, at, LayoutMath.SideRight).Max);
        Near(100, ZoomMath.SideLimits(1920, 1080, win, at, LayoutMath.SideTop).Min);
        Near(370, ZoomMath.SideLimits(1920, 1080, win, at, LayoutMath.SideBottom).Max);
        // Con el alto a la cuarta parte, el ancho no puede bajar de un tercio (el acercamiento llega hasta 3×).
        var thin = new LayoutRect(0, 0, 1920, 270);
        var limits = ZoomMath.SideLimits(1920, 1080, thin, new LayoutRect(0, 0, 480, 67.5), LayoutMath.SideRight);
        Near(160, limits.Min); Near(480, limits.Max);
    }

    [Theory]
    [InlineData(LayoutMath.SideLeft)] [InlineData(LayoutMath.SideRight)] [InlineData(LayoutMath.SideTop)] [InlineData(LayoutMath.SideBottom)]
    public void Cropping_all_the_way_in_is_still_a_crop_that_can_be_saved(int side)
    {
        var (min, max) = ZoomMath.SideLimits(1920, 1080, Full, Rect, side);
        var to = side switch
        {
            LayoutMath.SideLeft => Rect with { X = max, W = Rect.Right - max },
            LayoutMath.SideTop => Rect with { Y = max, H = Rect.Bottom - max },
            LayoutMath.SideRight => Rect with { W = min - Rect.X },
            _ => Rect with { H = min - Rect.Y },
        };
        Assert.True(to.W > 0 && to.H > 0);
        double a = ZoomMath.FromWindow(1920, 1080, ZoomMath.CropTo(1920, 1080, Full, Rect, to)).Aspect;
        Assert.True(new SourceStyle { ViewAspect = a }.Normalize().ViewAspect > 0, $"se perdió: {a}");
    }

    [Fact]
    public void Square_is_one_click_and_the_crop_survives_the_other_styles()
    {
        var sq = SourceStyle.Preset(SourceStyle.PresetSquare);
        Assert.False(sq.IsActive); // sin filtro
        Assert.Equal(SourceStyle.PresetSquare, sq.MatchingPreset());
        Near(1, LayoutMath.ContentAspect(1920, 1080, sq));
        Assert.Equal(1, SourceStyle.Preset(SourceStyle.PresetRounded).WithViewOf(sq).ViewAspect);
        Assert.Equal(0, SourceStyle.Preset(SourceStyle.PresetClean).WithViewOf(sq).ViewAspect); // «Limpia» nunca es la cuadrada
        var byHand = new SourceStyle { ViewAspect = 1.4 };
        Assert.Equal(1.4, SourceStyle.Preset(SourceStyle.PresetClean).WithViewOf(byHand).ViewAspect);
        Assert.Equal(1, SourceStyle.Preset(SourceStyle.PresetSquare).WithViewOf(byHand).ViewAspect);
        var circle = SourceStyle.Preset(SourceStyle.PresetCircle).WithViewOf(byHand);
        Near(1, LayoutMath.ContentAspect(1920, 1080, circle)); // el círculo es redondo, y guarda el recorte
        Assert.Equal(1.4, circle.ViewAspect);
    }

    [Fact]
    public void Corner_templates_keep_a_square_the_size_of_a_circle()
    {
        var sq = LayoutMath.Template(LayoutTemplate.TopLeft, 1920, 1080, 1, true)!.Value;
        Near(LayoutMath.TemplateCircle * 1920, sq.W); Near(sq.W, sq.H);
        var tall = LayoutMath.Template(LayoutTemplate.TopLeft, 1920, 1080, 0.5, true)!.Value;
        Near(LayoutMath.TemplateCircle * 1920, tall.H);
        Near(LayoutMath.TemplateWidth * 1920, LayoutMath.Template(LayoutTemplate.TopLeft, 1920, 1080, 2, true)!.Value.W);
    }

    [Theory]
    [InlineData(1500, 100, 380, 214)]  // cámara arriba a la derecha, debajo del botón
    [InlineData(700, 90, 700, 400)]
    [InlineData(20, 700, 380, 214)]    // lejos: se queda donde siempre
    [InlineData(1300, 500, 600, 340)]
    public void The_menu_opens_beside_the_camera(double x, double y, double w, double h)
    {
        var area = new LayoutRect(0, 0, 1920, 1040);
        var usual = new LayoutRect(1300, 80, 420, 900);
        var cam = new LayoutRect(x, y, w, h);
        var p = PanelPlacement.Choose(usual, cam, area);
        var at = usual with { X = p.X, Y = p.Y };
        Assert.Equal(0, PanelPlacement.Overlap(at, cam));
        Assert.True(at.X >= 0 && at.Right <= 1920 && at.Y >= 0 && at.Bottom <= 1040);
        if (PanelPlacement.Overlap(usual, cam) == 0) Assert.Equal((1300.0, 80.0), p);
    }

    [Fact]
    public void With_a_picture_as_big_as_the_screen_the_menu_stays_inside()
    {
        var area = new LayoutRect(-1920, 0, 1920, 1040); // otra pantalla, a la izquierda
        var p = PanelPlacement.Choose(new LayoutRect(-300, 80, 420, 1200), area, area);
        Assert.InRange(p.X, -1920, -420); Assert.Equal(0, p.Y);
    }
}
