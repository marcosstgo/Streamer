using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Posición, tamaño y estilo de las fuentes (beta 4).</summary>
public class LayoutTests
{
    const double W = 1920, H = 1080;

    static void Near(double expected, double actual, double tol = 0.01) => Assert.InRange(actual, expected - tol, expected + tol);

    [Fact]
    public void Old_scenes_without_transform_load_as_full_screen()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        // escenas.json de la beta 3: sin Transform ni Style.
        File.WriteAllText(store.ScenesPath, """
        { "Scenes": [ { "Name": "Juego", "Sources": [ { "Id": "a1", "Kind": 0, "Name": "Pantalla", "Visible": true, "Settings": {} } ] } ],
          "CurrentScene": "Juego", "Audio": [] }
        """);
        var c = store.LoadScenes()!;
        var src = c.Scenes[0].Sources[0];
        Assert.Null(src.Transform);
        Assert.Null(src.Style);
        Assert.Equal(SourceKind.Monitor, src.Kind);
    }

    [Fact]
    public void Transform_and_style_survive_save_and_load()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var cfg = new SourceConfig
        {
            Kind = SourceKind.Camera, Name = "Cámara",
            Transform = new SourceTransform { X = 0.7, Y = 0.68, W = 0.25, H = 0.2, Stretch = true },
            Style = new SourceStyle { Shape = StyleShapes.Circle, Shadow = true, Softness = 0.3, Border = true, BorderWidth = 8, BorderColor = "#FFFFFF" },
        };
        var c = new SceneCollection();
        c.Scenes.Add(new SceneConfig { Name = "Juego", Sources = { cfg } });
        store.SaveScenes(c);
        var back = store.LoadScenes()!.Scenes[0].Sources[0];
        Assert.Equal(SourceKind.Camera, back.Kind);
        Assert.Equal(0.7, back.Transform!.X);
        Assert.Equal(0.68, back.Transform.Y);
        Assert.Equal(0.25, back.Transform.W);
        Assert.True(back.Transform.Stretch);
        Assert.Equal(StyleShapes.Circle, back.Style!.Shape);
        Assert.Equal(0.3, back.Style.Softness);
        Assert.True(back.Style.Border);
        Assert.Equal(8, back.Style.BorderWidth);
        Assert.Equal("#FFFFFF", back.Style.BorderColor);
    }

    [Fact]
    public void Broken_values_are_fixed_on_load()
    {
        var c = new SceneCollection();
        c.Scenes.Add(new SceneConfig
        {
            Name = "X",
            Sources =
            {
                new SourceConfig { Transform = new SourceTransform { X = double.NaN, W = 0.2, H = 0.2 }, Style = new SourceStyle { Shape = "estrella", Radius = 9, BorderColor = "naranja", BorderWidth = -3 } },
            },
        });
        c.Normalize();
        var s = c.Scenes[0].Sources[0];
        Assert.Null(s.Transform); // vuelve a pantalla completa
        Assert.Equal(StyleShapes.Rounded, s.Style!.Shape);
        Assert.Equal(SourceStyle.MaxRadius, s.Style.Radius);
        Assert.Equal(SourceStyle.CorilloOrange, s.Style.BorderColor);
        Assert.Equal(SourceStyle.MinBorder, s.Style.BorderWidth);
    }

    [Fact]
    public void Clean_style_needs_no_filter()
    {
        Assert.False(SourceStyle.Preset(SourceStyle.PresetClean).IsActive);
        Assert.True(SourceStyle.Preset(SourceStyle.PresetRounded).IsActive);
        Assert.True(SourceStyle.Preset(SourceStyle.PresetCircle).IsCircle);
        var b = SourceStyle.Preset(SourceStyle.PresetCorillo);
        Assert.True(b.Border);
        Assert.Equal("#FF5A1F", b.BorderColor);
    }

    [Fact]
    public void New_camera_defaults_are_rounded_with_shadow_and_no_border()
    {
        var s = new SourceStyle();
        Assert.Equal(StyleShapes.Rounded, s.Shape);
        Assert.True(s.Shadow);
        Assert.False(s.Border);
        Assert.Equal(SourceStyle.PresetRounded, s.MatchingPreset());
    }

    [Theory]
    [InlineData(SourceStyle.PresetClean)]
    [InlineData(SourceStyle.PresetRounded)]
    [InlineData(SourceStyle.PresetCircle)]
    [InlineData(SourceStyle.PresetCorillo)]
    public void Each_preset_is_recognized(string id) => Assert.Equal(id, SourceStyle.Preset(id).MatchingPreset());

    [Fact]
    public void Corner_templates_are_a_quarter_wide_with_margin()
    {
        var br = LayoutMath.Template(LayoutTemplate.BottomRight, W, H, 16.0 / 9, false)!.Value;
        Near(480, br.W);
        Near(270, br.H);
        double m = LayoutMath.TemplateMargin * H;
        Near(W - m, br.Right);
        Near(H - m, br.Bottom);
        var tl = LayoutMath.Template(LayoutTemplate.TopLeft, W, H, 16.0 / 9, false)!.Value;
        Near(m, tl.X);
        Near(m, tl.Y);
        var circle = LayoutMath.Template(LayoutTemplate.BottomLeft, W, H, 1, true)!.Value;
        Near(circle.W, circle.H);
        Assert.Null(LayoutMath.Template(LayoutTemplate.Full, W, H, 16.0 / 9, false));
    }

    [Fact]
    public void Template_is_recognized_back()
    {
        foreach (var t in new[] { LayoutTemplate.TopLeft, LayoutTemplate.TopRight, LayoutTemplate.BottomLeft, LayoutTemplate.BottomRight })
        {
            var r = LayoutMath.Template(t, W, H, 16.0 / 9, false);
            Assert.Equal(t, LayoutMath.MatchTemplate(r, W, H, 16.0 / 9, false));
        }
        Assert.Equal(LayoutTemplate.Full, LayoutMath.MatchTemplate(null, W, H, 16.0 / 9, false));
        Assert.Null(LayoutMath.MatchTemplate(new LayoutRect(100, 100, 300, 200), W, H, 16.0 / 9, false));
    }

    [Fact]
    public void Fit_keeps_aspect_and_centers()
    {
        var r = LayoutMath.Fit(new LayoutRect(0, 0, 1920, 1080), 4.0 / 3);
        Near(1440, r.W);
        Near(1080, r.H);
        Near(240, r.X);
        var tall = LayoutMath.Fit(new LayoutRect(0, 0, 400, 400), 16.0 / 9);
        Near(400, tall.W);
        Near(225, tall.H);
        Near(87.5, tall.Y);
    }

    [Fact]
    public void Styled_bounds_grow_by_the_shadow_pad()
    {
        var v = new LayoutRect(100, 100, 400, 225);
        Assert.Equal(v, LayoutMath.BoundsFor(v, 0));
        var st = new SourceStyle(); // redondeada con sombra
        // Cámara 1280×720 vista a 400×225: el margen del filtro en píxeles de la fuente, por la escala.
        double pad = LayoutMath.StylePadCanvas(st, v, 1280, 720);
        Near(LayoutMath.PadPixels(st.PadFraction, 720) * 400.0 / 1280, pad);
        var b = LayoutMath.BoundsFor(v, pad);
        Near(100 - pad, b.X);
        Near(400 + 2 * pad, b.W);
        Near(225 + 2 * pad, b.H);
        // El centro no se mueve.
        Near(v.CenterX, b.CenterX);
        Near(v.CenterY, b.CenterY);
    }

    [Fact]
    public void Move_snaps_to_edges_and_center()
    {
        var near = new LayoutRect(5, 3, 400, 225);
        var r = LayoutMath.SnapMove(near, W, H, 10);
        Assert.Equal(0, r.Rect.X);
        Assert.Equal(0, r.Rect.Y);
        Assert.True(r.Snapped);
        var center = new LayoutRect(W / 2 - 200 + 6, 300, 400, 225);
        var c = LayoutMath.SnapMove(center, W, H, 10);
        Near(W / 2, c.Rect.CenterX);
        Assert.True(c.CenterX);
        Assert.False(c.CenterY);
        var free = LayoutMath.SnapMove(new LayoutRect(300, 300, 400, 225), W, H, 10);
        Assert.False(free.Snapped);
        Assert.Equal(300, free.Rect.X);
    }

    [Fact]
    public void Corner_resize_keeps_aspect_and_anchors_the_opposite_corner()
    {
        var start = new LayoutRect(1000, 600, 480, 270);
        // Arrastrar la esquina de abajo a la derecha más allá en x: el alto sigue la proporción.
        var r = LayoutMath.ResizeFromCorner(start, 3, 1000 + 640, 600 + 100, 16.0 / 9, W, H, 0);
        Near(1000, r.X);
        Near(600, r.Y);
        Near(640, r.W);
        Near(360, r.H);
        // Esquina de arriba a la izquierda: la de abajo a la derecha se queda fija.
        var r2 = LayoutMath.ResizeFromCorner(start, 0, 1300, 700, 16.0 / 9, W, H, 0);
        Near(start.Right, r2.Right);
        Near(start.Bottom, r2.Bottom);
        Near(r2.W / r2.H, 16.0 / 9, 0.001);
    }

    [Fact]
    public void Free_resize_with_shift_does_not_keep_aspect()
    {
        var start = new LayoutRect(100, 100, 480, 270);
        var r = LayoutMath.ResizeFromCorner(start, 3, 700, 300, 0, W, H, 0);
        Near(600, r.W);
        Near(200, r.H);
    }

    [Fact]
    public void Resize_never_goes_below_minimum()
    {
        var start = new LayoutRect(100, 100, 480, 270);
        var r = LayoutMath.ResizeFromCorner(start, 3, 100, 100, 16.0 / 9, W, H, 0, minSize: 24);
        Assert.True(r.W >= 24 && r.H >= 24);
    }

    [Fact]
    public void Preview_mapping_accounts_for_letterbox()
    {
        // Vista previa de 1000×700: el lienzo 16:9 ocupa 1000×563, con barras arriba y abajo.
        var box = (0, 68, 1000, 563);
        var (x, y) = LayoutMath.PreviewToCanvas(500, 68 + 281.5, box, 1920, 1080);
        Near(960, x, 0.5);
        Near(540, y, 0.5);
        var (px, py) = LayoutMath.CanvasToPreview(1920, 1080, box, 1920, 1080);
        Near(1000, px);
        Near(631, py);
    }

    [Fact]
    public void Transform_fractions_follow_canvas_changes()
    {
        var t = SourceTransform.FromCanvas(new LayoutRect(1408, 778, 480, 270), 1920, 1080);
        var at720 = t.ToCanvas(1280, 720);
        Near(1408 * 2.0 / 3, at720.X);
        Near(270 * 2.0 / 3, at720.H);
    }

    [Fact]
    public void Reshape_to_circle_keeps_center_and_height()
    {
        var r = new LayoutRect(1000, 600, 480, 270);
        var c = LayoutMath.Reshape(r, 1);
        Near(270, c.W);
        Near(r.CenterX, c.CenterX);
        Near(r.CenterY, c.CenterY);
    }

    [Fact]
    public void Color_parsing()
    {
        Assert.True(SourceStyle.TryParseColor("#FF5A1F", out var r, out var g, out var b));
        Assert.Equal(0xFF, r); Assert.Equal(0x5A, g); Assert.Equal(0x1F, b);
        Assert.False(SourceStyle.TryParseColor("rojo", out _, out _, out _));
        Assert.False(SourceStyle.TryParseColor("#FFF", out _, out _, out _));
    }

    [Theory]
    [InlineData(0.0, 720)]
    [InlineData(0.205, 720)]
    [InlineData(0.34, 1080)]
    [InlineData(0.07, 243)]
    public void Pad_matches_the_filter(double fraction, int minSide) =>
        Assert.Equal((uint)LayoutMath.PadPixels(fraction, minSide), StreamerPro4.Obs.StyleLook.PadPixels(fraction, (uint)minSide));

    [Fact]
    public void No_shadow_means_almost_no_pad()
    {
        var st = SourceStyle.Preset(SourceStyle.PresetCorillo);
        st.Shadow = false;
        Assert.Equal(0, st.PadFraction);
        Assert.Equal(2, LayoutMath.PadPixels(st.PadFraction, 720));
        Assert.True(new SourceStyle { Softness = 1 }.PadFraction > new SourceStyle { Softness = 0 }.PadFraction);
    }
}
