using StreamerPro4.Core;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Acercar y encuadrar dentro de la forma (zoom y foco del estilo).</summary>
public class ZoomTests
{
    static void Near(double expected, double actual, double tol = 1e-6) => Assert.InRange(actual, expected - tol, expected + tol);

    [Fact]
    public void Old_styles_load_with_zoom_1_and_centered()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.ScenesPath, """
        { "Scenes": [ { "Name": "Juego", "Sources": [ { "Id": "c1", "Kind": 0, "Name": "Cámara", "Visible": true, "Settings": {},
          "Style": { "Shape": "circle", "Shadow": true, "Border": true, "BorderWidth": 6, "BorderColor": "#FF5A1F" } } ] } ],
          "CurrentScene": "Juego", "Audio": [] }
        """);
        var st = store.LoadScenes()!.Scenes[0].Sources[0].Style!;
        Assert.Equal(1.0, st.Zoom);
        Assert.Equal(0.5, st.FocusX);
        Assert.Equal(0.5, st.FocusY);
        Assert.False(st.IsZoomed);
    }

    [Fact]
    public void Zoom_and_focus_survive_save_and_load()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var cfg = new SourceConfig { Kind = SourceKind.Camera, Name = "Cámara", Style = SourceStyle.Preset(SourceStyle.PresetCircle) };
        cfg.Style.Zoom = 1.6; cfg.Style.FocusX = 0.5; cfg.Style.FocusY = 0.35;
        var scenes = new SceneCollection { Scenes = { new SceneConfig { Name = "A", Sources = { cfg } } }, CurrentScene = "A" };
        store.SaveScenes(scenes);
        var back = store.LoadScenes()!.Scenes[0].Sources[0].Style!;
        Assert.Equal(1.6, back.Zoom);
        Assert.Equal(0.35, back.FocusY);
        Assert.True(back.IsZoomed);
    }

    [Fact]
    public void Normalize_clamps_zoom_and_focus()
    {
        var st = new SourceStyle { Zoom = 9, FocusX = -2, FocusY = double.NaN }.Normalize();
        Assert.Equal(3.0, st.Zoom);
        Assert.Equal(0.0, st.FocusX);
        Assert.Equal(0.5, st.FocusY);
        Assert.Equal(1.0, new SourceStyle { Zoom = 0.2 }.Normalize().Zoom);
    }

    [Fact]
    public void Window_at_zoom_1_is_the_old_view()
    {
        // 16:9 redondeada: la fuente entera.
        var w = ZoomMath.Window(1280, 720, 1280, 720, 1, 0.5, 0.5);
        Assert.Equal(new LayoutRect(0, 0, 1280, 720), w);
        // Círculo: el cuadrado del centro (lo de siempre: crop (sw - m) / 2).
        var c = ZoomMath.Window(1280, 720, 720, 720, 1, 0.5, 0.5);
        Near(280, c.X); Near(0, c.Y); Near(720, c.W);
    }

    [Fact]
    public void Window_is_magnified_shifted_and_never_leaves_the_source()
    {
        // La prueba del CI: círculo, 1.6×, foco (0.5, 0.35).
        var w = ZoomMath.Window(1280, 720, 720, 720, 1.6, 0.5, 0.35);
        Near(450, w.W); Near(450, w.H);
        Near(640, w.CenterX); Near(252, w.CenterY);
        // Foco en la orilla: la ventana se queda dentro.
        var e = ZoomMath.Window(1280, 720, 1280, 720, 2, 0, 1);
        Near(0, e.X); Near(720, e.Bottom);
        var (fx, fy) = ZoomMath.EffectiveFocus(1280, 720, 1280, 720, 2, 0, 1);
        Near(0.25, fx); Near(0.75, fy);
    }

    [Fact]
    public void Shader_window_matches_core()
    {
        foreach (var (z, fx, fy) in new[] { (1.0, 0.5, 0.5), (1.6, 0.5, 0.35), (3.0, 0.0, 1.0), (2.2, 0.9, 0.1), (1.0, 0.2, 0.5) })
            foreach (var (vw, vh) in new[] { (1280.0, 720.0), (720.0, 720.0) })
            {
                var core = ZoomMath.Window(1280, 720, vw, vh, z, fx, fy);
                var (x, y, zz) = StyleLook.Window(1280, 720, vw, vh, z, fx, fy);
                Near(core.X, x, 1e-9); Near(core.Y, y, 1e-9); Near(z, zz);
            }
    }

    [Fact]
    public void Clean_crop_keeps_the_aspect_and_follows_the_focus()
    {
        Assert.Equal((0, 0, 0, 0), ZoomMath.Crop(1280, 720, 1, 0.5, 0.5));
        var (l, t, r, b) = ZoomMath.Crop(1280, 720, 1.6, 0.5, 0.35);
        Assert.Equal(1280 - 800, l + r);
        Assert.Equal(720 - 450, t + b);
        Assert.Equal(240, l); // centrado a lo ancho
        Assert.Equal(27, t);  // 252 − 225
        double aspect = (1280.0 - l - r) / (720.0 - t - b);
        Near(16.0 / 9.0, aspect, 0.01);
    }

    [Fact]
    public void Wheel_zoom_keeps_the_point_under_the_mouse()
    {
        const double sw = 1280, sh = 720;
        double u = 0.3, v = 0.4;
        var w0 = ZoomMath.Window(sw, sh, sw, sh, 1.2, 0.5, 0.5);
        double px = w0.X + u * w0.W, py = w0.Y + v * w0.H;
        var (z, fx, fy) = ZoomMath.ZoomAt(sw, sh, sw, sh, 1.2, 0.5, 0.5, 1.2 * 1.1, u, v);
        Near(1.32, z);
        var w1 = ZoomMath.Window(sw, sh, sw, sh, z, fx, fy);
        Near(px, w1.X + u * w1.W, 1e-6);
        Near(py, w1.Y + v * w1.H, 1e-6);
        // Nunca pasa de 3 ni baja de 1.
        Assert.Equal(3.0, ZoomMath.ZoomAt(sw, sh, sw, sh, 2.9, 0.5, 0.5, 5, 0.5, 0.5).Zoom);
        Assert.Equal(1.0, ZoomMath.ZoomAt(sw, sh, sw, sh, 1.05, 0.5, 0.5, 0.5, 0.5, 0.5).Zoom);
    }

    [Fact]
    public void Pan_moves_like_a_photo_behind_a_frame()
    {
        // Arrastrar a la derecha enseña lo de la izquierda (el foco baja).
        var (fx, fy) = ZoomMath.Pan(1280, 720, 1280, 720, 2, 0.5, 0.5, 0.25, 0);
        Assert.True(fx < 0.5);
        Near(0.5 - 0.25 * 640 / 1280, fx);
        Near(0.5, fy);
        // A 1× con la fuente entera no hay nada que mover.
        var (gx, gy) = ZoomMath.Pan(1280, 720, 1280, 720, 1, 0.5, 0.5, 0.3, 0.3);
        Near(0.5, gx); Near(0.5, gy);
    }

    [Fact]
    public void Presets_keep_the_framing()
    {
        var old = new SourceStyle { Zoom = 1.8, FocusX = 0.4, FocusY = 0.3 };
        var st = SourceStyle.Preset(SourceStyle.PresetCircle).WithFraming(old);
        Assert.Equal(1.8, st.Zoom); Assert.Equal(0.4, st.FocusX); Assert.Equal(0.3, st.FocusY);
        Assert.Equal(SourceStyle.PresetCircle, st.MatchingPreset()); // el zoom no cambia qué estilo es
        // «Limpia» acercada sigue sin filtro (el zoom va con el recorte).
        var clean = SourceStyle.Preset(SourceStyle.PresetClean).WithFraming(old);
        Assert.False(clean.IsActive);
        Assert.True(clean.IsZoomed);
    }

    [Fact]
    public void Vertical_templates_keep_the_zoom()
    {
        var cam = new SourceConfig { Kind = SourceKind.Camera, Name = "Cámara" };
        var game = new SourceConfig { Kind = SourceKind.Game, Name = "Juego" };
        var sources = new List<SourceConfig> { cam, game };
        var layout = VerticalMath.Build(VerticalTemplate.CameraTop, sources);
        var item = layout.Get(cam.Id)!;
        item.Style = SourceStyle.Preset(SourceStyle.PresetClean);
        item.Style.Zoom = 2; item.Style.FocusY = 0.3;
        var floating = VerticalMath.Build(VerticalTemplate.Floating, sources, layout);
        var fs = floating.Get(cam.Id)!.Style!;
        Assert.True(fs.IsCircle);
        Assert.Equal(2.0, fs.Zoom); Assert.Equal(0.3, fs.FocusY);
        var back = VerticalMath.Build(VerticalTemplate.CameraTop, sources, floating);
        Assert.Equal(2.0, back.Get(cam.Id)!.Style!.Zoom);
        Assert.Equal(VerticalTemplate.CameraTop, VerticalMath.Match(back, sources));
    }

    [Fact]
    public void Vertical_fill_crop_with_zoom_stays_inside_and_keeps_region_aspect()
    {
        // Cámara 1280×720 en la franja de arriba (1080×640): a 1× llena recortando arriba y abajo.
        double aspect = 1080.0 / 640.0;
        var (l, t, r, b) = VerticalMath.FillCrop(1280, 720, aspect, 0.5, 0.5);
        double vw = 1280 - l - r, vh = 720 - t - b;
        var (zl, zt, zr, zb) = ZoomMath.CropOf(1280, 720, vw, vh, 2, 0.5, 0.4);
        Assert.True(zl >= 0 && zt >= 0 && zr >= 0 && zb >= 0);
        double w = 1280 - zl - zr, h = 720 - zt - zb;
        Near(vw / 2, w, 1); Near(vh / 2, h, 1);
        Near(aspect, w / h, 0.01);
    }
}

/// <summary>Colores del borde: los de Corillo primero, «+» con los últimos 3.</summary>
public class BorderPaletteTests
{
    [Fact]
    public void Corillo_orange_is_first_and_live_red_is_there()
    {
        Assert.Equal("#FF5A1F", BorderPalette.Swatches[0].Hex);
        Assert.Contains(BorderPalette.Swatches, s => s.Hex == "#FF2D55");
        Assert.Equal(BorderPalette.Swatches.Count, BorderPalette.Swatches.Select(s => s.Hex).Distinct().Count());
        Assert.InRange(BorderPalette.Swatches.Count + 1, 8, 14); // + el «+»: cabe en dos filas
    }

    [Fact]
    public void Recent_custom_colors_keep_the_last_3_without_repeats()
    {
        var r = BorderPalette.AddRecent(null, "#123456");
        r = BorderPalette.AddRecent(r, "abcdef");
        r = BorderPalette.AddRecent(r, "#F80");
        r = BorderPalette.AddRecent(r, "#123456");
        Assert.Equal(new[] { "#123456", "#FF8800", "#ABCDEF" }, r);
        r = BorderPalette.AddRecent(r, "#000001");
        Assert.Equal(3, r.Count);
        Assert.Equal("#000001", r[0]);
        Assert.Equal(r, BorderPalette.AddRecent(r, "no es color").Prepend("x").Skip(1));
    }

    [Fact]
    public void Hsv_round_trips()
    {
        foreach (var hex in new[] { "#FF5A1F", "#FF2D55", "#22D3EE", "#06143F", "#FFFFFF", "#000000" })
        {
            var (h, s, v) = BorderPalette.ToHsv(hex);
            Assert.Equal(hex, BorderPalette.FromHsv(h, s, v));
        }
    }
}
