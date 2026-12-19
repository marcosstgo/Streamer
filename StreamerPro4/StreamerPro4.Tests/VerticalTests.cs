using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Salida vertical 9:16: formato, plantillas, recorte y destinos.</summary>
public class VerticalTests
{
    static void Near(double expected, double actual, double tol = 0.002) => Assert.InRange(actual, expected - tol, expected + tol);

    static List<SourceConfig> GameAndCamera()
    {
        var game = new SourceConfig { Id = "juego", Kind = SourceKind.Game, Name = "Juego" };
        var cam = new SourceConfig { Id = "cam", Kind = SourceKind.Camera, Name = "Cámara" };
        CameraDefaults.Apply(cam, 1920, 1080);
        var fondo = new SourceConfig { Id = "fondo", Kind = SourceKind.Color, Name = "Fondo" };
        var mic = new SourceConfig { Id = "mic", Kind = SourceKind.AudioInput, Name = "Mic" };
        return new List<SourceConfig> { cam, game, fondo, mic };
    }

    [Fact]
    public void Old_settings_and_scenes_load_as_horizontal_only()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.SettingsPath, """{ "ServerUrl": "rtmp://media.corillo.live/live", "Channel": "marcos" }""");
        var s = store.LoadSettings();
        Assert.Equal(OutputFormat.Horizontal, s.OutputFormat);
        Assert.Equal(VerticalDestinations.Corillo, s.VerticalPlatform);
        Assert.Equal(4500, s.VerticalBitrateKbps);
        File.WriteAllText(store.ScenesPath, """
        { "Scenes": [ { "Name": "Juego", "Sources": [ { "Id": "a1", "Kind": 0, "Name": "Pantalla", "Visible": true, "Settings": {} } ] } ],
          "CurrentScene": "Juego", "Audio": [] }
        """);
        var c = store.LoadScenes()!;
        Assert.Null(c.Scenes[0].Vertical);
    }

    [Fact]
    public void Vertical_layout_and_format_round_trip()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var sources = GameAndCamera();
        var c = new SceneCollection { Scenes = { new SceneConfig { Name = "A", Sources = sources } }, CurrentScene = "A" };
        c.Scenes[0].Vertical = VerticalMath.Build(VerticalTemplate.Floating, sources);
        c.Scenes[0].Vertical!.Get("juego")!.FocusX = 0.2;
        store.SaveScenes(c);
        var back = store.LoadScenes()!.Scenes[0].Vertical!;
        Assert.Equal(VerticalTemplate.Floating, back.Template);
        Near(0.2, back.Get("juego")!.FocusX);
        Assert.True(back.Get("cam")!.Style!.IsCircle);
        Assert.Contains("\"Floating\"", File.ReadAllText(store.ScenesPath));

        var st = new AppSettings { OutputFormat = OutputFormat.Both, VerticalPlatform = VerticalDestinations.TikTok };
        store.SaveSettings(st);
        var s2 = store.LoadSettings();
        Assert.Equal(OutputFormat.Both, s2.OutputFormat);
        Assert.Equal("ambos", s2.Format);
        Assert.Equal(VerticalDestinations.TikTok, s2.VerticalPlatform);
    }

    [Fact]
    public void Roles_pick_camera_and_game()
    {
        var s = GameAndCamera();
        var cam = VerticalMath.FindCamera(s);
        Assert.Equal("cam", cam!.Id);
        Assert.Equal("juego", VerticalMath.FindGame(s, cam)!.Id);
        // Una cámara de video (la del CI): un video con estilo es la cámara; el otro video, el juego.
        var v1 = new SourceConfig { Id = "v1", Kind = SourceKind.Media };
        var v2 = new SourceConfig { Id = "v2", Kind = SourceKind.Media };
        CameraDefaults.Apply(v2, 1920, 1080);
        var list = new List<SourceConfig> { v2, v1 };
        Assert.Equal("v2", VerticalMath.FindCamera(list)!.Id);
        Assert.Equal("v1", VerticalMath.FindGame(list, VerticalMath.FindCamera(list))!.Id);
    }

    [Fact]
    public void Camera_top_template_is_a_third_and_two_thirds()
    {
        var l = VerticalMath.Build(VerticalTemplate.CameraTop, GameAndCamera());
        var cam = VerticalMath.RegionPx(l.Get("cam")!);
        var game = VerticalMath.RegionPx(l.Get("juego")!);
        Near(0, cam.Y, 0.5); Near(640, cam.H, 0.5); Near(1080, cam.W, 0.5);
        Near(640, game.Y, 0.5); Near(1280, game.H, 0.5);
        Assert.True(l.Get("juego")!.Fill);
        Assert.Null(l.Get("fondo")!.Transform); // el fondo llena todo
        Assert.Null(l.Get("mic"));              // el audio no va al lienzo
        Assert.Equal(VerticalTemplate.CameraTop, VerticalMath.Match(l, GameAndCamera()));
    }

    [Theory]
    [InlineData(VerticalTemplate.GameTop)]
    [InlineData(VerticalTemplate.Split)]
    [InlineData(VerticalTemplate.Floating)]
    [InlineData(VerticalTemplate.GameOnly)]
    public void Every_template_matches_itself(VerticalTemplate t)
    {
        var src = GameAndCamera();
        var l = VerticalMath.Build(t, src);
        Assert.Equal(t, VerticalMath.Match(l, src));
        if (t == VerticalTemplate.GameOnly) Assert.False(l.Get("cam")!.Visible);
        if (t == VerticalTemplate.Floating)
        {
            var b = VerticalMath.RegionPx(l.Get("cam")!);
            Near(b.W, b.H, 0.5); // burbuja redonda: cuadrada en píxeles
            Assert.False(l.Get("cam")!.Fill);
            Assert.Null(l.Get("juego")!.Transform);
        }
        // Mover a mano = ya no es la plantilla.
        l.Get("juego")!.Transform = new SourceTransform { X = 0.1, Y = 0.1, W = 0.5, H = 0.5 };
        Assert.Null(VerticalMath.Match(l, src));
    }

    [Fact]
    public void Without_camera_the_game_fills_everything()
    {
        var src = new List<SourceConfig> { new() { Id = "p", Kind = SourceKind.Monitor } };
        var l = VerticalMath.Build(VerticalTemplate.CameraTop, src);
        Assert.Null(l.Get("p")!.Transform);
    }

    [Fact]
    public void Sync_adds_new_sources_and_drops_removed_ones_keeping_focus()
    {
        var src = GameAndCamera();
        var l = VerticalMath.Build(VerticalTemplate.CameraTop, src);
        l.Get("juego")!.FocusX = 0.8;
        src.RemoveAll(s => s.Id == "fondo");
        src.Insert(0, new SourceConfig { Id = "logo", Kind = SourceKind.Image, Transform = new SourceTransform { X = 0.8, Y = 0.05, W = 0.15, H = 0.1 } });
        Assert.True(VerticalMath.Sync(l, src));
        Assert.Null(l.Get("fondo"));
        var logo = l.Get("logo")!;
        Assert.False(logo.Fill);
        Near(0.8, logo.Transform!.X);
        Near(0.8, l.Get("juego")!.FocusX);
        Assert.False(VerticalMath.Sync(l, src));
    }

    [Fact]
    public void Sync_does_not_stack_a_new_camera_on_the_existing_one()
    {
        // Revisión de Codex (PR #3): una segunda cámara nueva recibía la misma franja que la cámara que ya estaba.
        var src = GameAndCamera();
        var l = VerticalMath.Build(VerticalTemplate.CameraTop, src);
        var camRegion = l.Get("cam")!.Transform!.Clone();
        var cam2 = new SourceConfig { Id = "cam2", Kind = SourceKind.Camera, Name = "Cámara 2", Transform = new SourceTransform { X = 0.05, Y = 0.05, W = 0.2, H = 0.2 } };
        src.Insert(0, cam2);
        Assert.True(VerticalMath.Sync(l, src));
        var a = l.Get("cam")!.Transform!; var b = l.Get("cam2")!.Transform!;
        Near(camRegion.Y, a.Y); Near(camRegion.H, a.H);
        Assert.False(Math.Abs(a.X - b.X) < 1e-3 && Math.Abs(a.Y - b.Y) < 1e-3 && Math.Abs(a.W - b.W) < 1e-3 && Math.Abs(a.H - b.H) < 1e-3);
        Assert.False(l.Get("cam2")!.Fill);
    }

    [Fact]
    public void Fill_crop_keeps_aspect_and_follows_focus()
    {
        // Juego 1920×1080 en una franja de 1080×1280: se ve 911 de ancho (1080·1080/1280) del centro.
        var (l, t, r, b) = VerticalMath.FillCrop(1920, 1080, 1080.0 / 1280, 0.5, 0.5);
        Assert.Equal(0, t); Assert.Equal(0, b);
        int keep = 1920 - l - r;
        Near(1080.0 * 1080 / 1280, keep, 1);
        Assert.InRange(Math.Abs(l - r), 0, 1);
        var left = VerticalMath.FillCrop(1920, 1080, 1080.0 / 1280, 0, 0.5);
        Assert.Equal(0, left.L);
        var right = VerticalMath.FillCrop(1920, 1080, 1080.0 / 1280, 1, 0.5);
        Assert.Equal(0, right.R);
        // Cámara 1280×720 en la franja de arriba (1080×640 = 1.69, un poco más angosta que 16:9): se recortan los lados.
        var cam = VerticalMath.FillCrop(1280, 720, 1080.0 / 640, 0.5, 0.5);
        Assert.Equal(0, cam.T);
        Near(720 * (1080.0 / 640), 1280 - cam.L - cam.R, 1);
        // Una cámara 4:3 en la misma franja: se recorta arriba y abajo.
        var cam43 = VerticalMath.FillCrop(640, 480, 1080.0 / 640, 0.5, 0.5);
        Assert.Equal(0, cam43.L);
        Near(640 / (1080.0 / 640), 480 - cam43.T - cam43.B, 1);
        // Misma proporción: sin recorte (costo cero).
        Assert.Equal((0, 0, 0, 0), VerticalMath.FillCrop(1920, 1080, 16.0 / 9, 0.5, 0.5));
        Assert.Equal((0, 0, 0, 0), VerticalMath.FillCrop(0, 0, 1, 0.5, 0.5));
    }

    [Fact]
    public void Dragging_the_game_moves_the_crop_like_a_photo_behind_a_frame()
    {
        var region = new LayoutRect(0, 640, 1080, 1280);
        var (fx, fy) = VerticalMath.PanFocus(0.5, 0.5, +100, 0, region, 1920, 1080);
        Assert.True(fx < 0.5);   // arrastrar a la derecha enseña lo de la izquierda
        Near(0.5, fy);
        var (fx2, _) = VerticalMath.PanFocus(0.5, 0.5, -5000, 0, region, 1920, 1080);
        Near(1, fx2);            // no se pasa del borde
        // Un píxel de lienzo mueve el recorte el mismo trozo de imagen que se ve.
        var (l0, _, _, _) = VerticalMath.FillCrop(1920, 1080, region.W / region.H, 0.5, 0.5);
        var (l1, _, _, _) = VerticalMath.FillCrop(1920, 1080, region.W / region.H, fx, 0.5);
        Near(100 * 1080.0 / 1280, l0 - l1, 1.5);
    }

    [Fact]
    public void Corillo_vertical_uses_the_same_channel_with_v_and_the_same_key()
    {
        var s = new AppSettings { Platform = Platforms.Corillo, ServerUrl = "rtmp://media.corillo.live/pruebas", Channel = "sp4-ci-1" }.Normalize();
        s.SetProtectedKey(Platforms.Corillo, "CIFRADA");
        var (server, ch) = VerticalDestinations.Resolve(s);
        Assert.Equal("rtmp://media.corillo.live/pruebas", server);
        Assert.Equal("sp4-ci-1_v", ch);
        Assert.Equal("CIFRADA", s.GetVerticalProtectedKey());
        Assert.Equal("pruebas/sp4-ci-1_v", VerticalDestinations.ShortText(s));
        var (srv, key) = StreamTarget.Build(server, ch, "abc");
        Assert.Equal("sp4-ci-1_v?secret=abc", key);
        // Horizontal en Twitch: el vertical a Corillo va al servidor de siempre.
        var t = new AppSettings { Platform = Platforms.Twitch, ServerUrl = "rtmp://live.twitch.tv/app", Channel = "marcos" }.Normalize();
        Assert.Equal(AppSettings.CorilloServer, VerticalDestinations.Resolve(t).Server);
        Assert.Equal("marcos_v", VerticalDestinations.ShortText(t));
    }

    [Fact]
    public void Each_vertical_destination_has_its_own_key()
    {
        var s = new AppSettings().Normalize();
        s.SetProtectedKey(Platforms.YouTube, "YT-HORIZONTAL");
        s.VerticalPlatform = VerticalDestinations.YouTube;
        Assert.Equal("", s.GetVerticalProtectedKey()); // nunca la del horizontal
        s.SetProtectedKey(VerticalDestinations.KeyId(VerticalDestinations.YouTube), "YT-VERTICAL");
        Assert.Equal("YT-VERTICAL", s.GetVerticalProtectedKey());
        s.VerticalPlatform = VerticalDestinations.TikTok;
        Assert.Equal("", s.GetVerticalProtectedKey());
        s.VerticalServers[VerticalDestinations.TikTok] = "rtmp://push.tiktok.example/live/ ";
        Assert.Equal("rtmp://push.tiktok.example/live", VerticalDestinations.Resolve(s).Server);
        s.VerticalPlatform = VerticalDestinations.Instagram;
        Assert.StartsWith("rtmps://live-api-s.facebook.com:443/rtmp", VerticalDestinations.Resolve(s).Server);
        s.VerticalPlatform = "inventado";
        Assert.Equal(VerticalDestinations.Corillo, s.Normalize().VerticalPlatform);
    }

    [Fact]
    public void Bad_values_are_fixed()
    {
        var s = new AppSettings { Format = "raro", VerticalBitrateKbps = 1, VerticalServers = null! }.Normalize();
        Assert.Equal(OutputFormat.Horizontal, s.OutputFormat);
        Assert.Equal(4500, s.VerticalBitrateKbps);
        Assert.NotNull(s.VerticalServers);
        var l = new VerticalLayout { Items = { new VerticalItem { SourceId = "a", FocusX = double.NaN, FocusY = 7 }, new VerticalItem { SourceId = "a" }, new VerticalItem { SourceId = "" } } }.Normalize();
        Assert.Single(l.Items);
        Near(0.5, l.Items[0].FocusX);
        Near(1, l.Items[0].FocusY);
    }

    [Fact]
    public void Game_is_what_the_audience_sees_and_big_extras_start_hidden()
    {
        var src = new List<SourceConfig>
        {
            new() { Id = "cam", Kind = SourceKind.Camera, Transform = new SourceTransform { X = 0.7, Y = 0.7, W = 0.25, H = 0.25 } },
            new() { Id = "capa", Kind = SourceKind.Image },            // capa de pantalla completa (transparente)
            new() { Id = "video", Kind = SourceKind.Media },           // tapa a la pantalla
            new() { Id = "pantalla", Kind = SourceKind.Monitor },
            new() { Id = "oculto", Kind = SourceKind.Game, Visible = false },
            new() { Id = "fondo", Kind = SourceKind.Color },
        };
        var cam = VerticalMath.FindCamera(src);
        Assert.Equal("video", VerticalMath.FindGame(src, cam)!.Id);
        var l = VerticalMath.Build(VerticalTemplate.CameraTop, src);
        Assert.True(l.Get("video")!.Fill);
        Assert.False(l.Get("capa")!.Visible);
        Assert.False(l.Get("pantalla")!.Visible);
        Assert.True(l.Get("fondo")!.Visible);
        // Lo que se prendió a mano se queda prendido al cambiar de plantilla.
        l.Get("capa")!.Visible = true;
        var l2 = VerticalMath.Build(VerticalTemplate.Split, src, l);
        Assert.True(l2.Get("capa")!.Visible);
        Assert.False(l2.Get("pantalla")!.Visible);
    }
}
