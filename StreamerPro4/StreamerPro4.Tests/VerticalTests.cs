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
    [InlineData(VerticalTemplate.CameraGamePanel)]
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

    static readonly LayoutRect Full = new(0, 0, 1080, 1920);

    [Fact]
    public void Three_bands_show_the_whole_game_and_leave_room_below()
    {
        var src = GameAndCamera();
        var l = VerticalMath.Build(VerticalTemplate.CameraGamePanel, src);
        var cam = VerticalMath.RegionPx(l.Get("cam")!);
        var game = VerticalMath.RegionPx(l.Get("juego")!);
        Near(640, cam.H, 0.5);
        Near(cam.Bottom, game.Y, 0.5);   // sin hueco entre la cámara y el juego
        Near(1080, game.W, 0.5); Near(607.5, game.H, 0.5);
        Assert.True(1920 - game.Bottom > 600);
        // Un juego de 16:9 no pierde nada (a lo más un píxel de redondeo).
        var (a, t, r, b) = VerticalMath.FillCrop(1920, 1080, game.W / game.H, 0.5, 0.5);
        Assert.InRange(a + t + r + b, 0, 1);
        // Sin cámara el juego espera en su franja.
        var solo = VerticalMath.Build(VerticalTemplate.CameraGamePanel, new List<SourceConfig> { src[1] });
        Near(640, VerticalMath.RegionPx(solo.Get("juego")!).Y, 0.5);
    }

    [Theory]
    [InlineData(2560, 1080)]
    [InlineData(3440, 1440)]
    [InlineData(1920, 1200)]
    [InlineData(1024, 768)]
    [InlineData(1080, 1920)]
    public void Three_bands_fit_the_whole_game_whatever_its_shape(int w, int h)
    {
        var src = GameAndCamera();
        var l = VerticalMath.Build(VerticalTemplate.CameraGamePanel, src);
        Assert.True(VerticalMath.FitGameBand(l, src, w, h));      // la captura dio imagen
        Assert.False(VerticalMath.FitGameBand(l, src, w, h));
        var item = l.Get("juego")!;
        var r = VerticalMath.RegionPx(item);
        Near(640, r.Y, 0.5); Assert.True(r.Bottom <= 1920.5);
        if (item.Fill)
        {
            var (a, t, b, c) = VerticalMath.FillCrop(w, h, r.W / r.H, 0.5, 0.5);
            Assert.InRange(a + t + b + c, 0, 2);
            Assert.Single(VerticalMath.LinkedBands(l, "cam", LayoutMath.SideBottom)); // la línea sigue moviendo las dos
        }
        else Assert.True(w < h);
        Assert.Equal(VerticalTemplate.CameraGamePanel, VerticalMath.Match(l, src));
        // Escoger la plantilla con el tamaño ya sabido da lo mismo.
        var again = VerticalMath.RegionPx(VerticalMath.Build(VerticalTemplate.CameraGamePanel, src, null, (double)w / h).Get("juego")!);
        Near(r.H, again.H, 0.5);
        // El mapa nuevo no se sale del lienzo.
        src.Insert(0, MapCrop());
        VerticalMath.Sync(l, src);
        Assert.True(VerticalMath.RegionPx(l.Get("mapa")!).Bottom <= 1920);
    }

    [Fact]
    public void Game_moved_by_hand_keeps_its_place_when_its_size_arrives()
    {
        var src = GameAndCamera();
        var l = VerticalMath.Build(VerticalTemplate.CameraGamePanel, src);
        Assert.False(VerticalMath.FitGameBand(l, src, 1920, 1080));
        Assert.False(VerticalMath.FitGameBand(l, src, 0, 0));
        l.Get("juego")!.Transform = new SourceTransform { X = 0, Y = 0.4, W = 1, H = 0.5 };
        Assert.False(VerticalMath.FitGameBand(l, src, 3440, 1440));
        Near(0.5, l.Get("juego")!.Transform!.H);
    }

    [Fact]
    public void Line_between_bands_moves_both_and_the_game_slides_while_there_is_room()
    {
        var l = VerticalMath.Build(VerticalTemplate.CameraGamePanel, GameAndCamera());
        var linked = VerticalMath.LinkedBands(l, "cam", LayoutMath.SideBottom);
        var game = Assert.Single(linked);           // el fondo de color no es una franja
        Assert.Equal("juego", game.SourceId);
        Assert.True(game.Slides);
        var down = VerticalMath.FollowEdge(game, LayoutMath.SideBottom, 900);
        Near(900, down.Y); Near(607.5, down.H, 0.5); // se corre, sigue completo
        var limit = VerticalMath.FollowEdge(game, LayoutMath.SideBottom, 1500);
        Near(1500, limit.Y); Near(1920, limit.Bottom); // ya no cabe: se achica contra el borde
        Near(1920 - VerticalMath.MinBand, VerticalMath.EdgeLimits(linked, LayoutMath.SideBottom).Max);
        // Dos franjas que llenan el lienzo: la de abajo se achica, no se sale.
        var two = VerticalMath.Build(VerticalTemplate.CameraTop, GameAndCamera());
        var below = Assert.Single(VerticalMath.LinkedBands(two, "cam", LayoutMath.SideBottom));
        Assert.False(below.Slides);
        Near(1920, VerticalMath.FollowEdge(below, LayoutMath.SideBottom, 900).Bottom);
        // La misma línea, agarrada desde el juego: la cámara crece.
        var above = Assert.Single(VerticalMath.LinkedBands(two, "juego", LayoutMath.SideTop));
        var cam = VerticalMath.FollowEdge(above, LayoutMath.SideTop, 900);
        Near(0, cam.Y); Near(900, cam.H);
        // Una fuente que no va de lado a lado se mueve sola.
        two.Get("cam")!.Transform!.W = 0.5;
        Assert.Empty(VerticalMath.LinkedBands(two, "cam", LayoutMath.SideBottom));
        Assert.Empty(VerticalMath.LinkedBands(two, "juego", LayoutMath.SideTop));
        Assert.Empty(VerticalMath.LinkedBands(two, "juego", LayoutMath.SideRight));
    }

    [Fact]
    public void Dragging_a_side_changes_only_that_side_and_snaps_to_the_whole_picture()
    {
        var start = new LayoutRect(0, 640, 1080, 1280);
        var r = LayoutMath.ResizeFromSide(start, LayoutMath.SideBottom, 0, 1500, 16.0 / 9, Full.W, Full.H, 10);
        Near(640, r.Y); Near(1500, r.Bottom); Near(1080, r.W);
        var whole = LayoutMath.ResizeFromSide(start, LayoutMath.SideBottom, 0, 1243, 16.0 / 9, Full.W, Full.H, 10);
        Near(607.5, whole.H); // cerca de 16:9 se pega: el juego completo
        var top = LayoutMath.ResizeFromSide(start, LayoutMath.SideTop, 0, 800, 0, Full.W, Full.H, 0);
        Near(800, top.Y); Near(1920, top.Bottom);
        var left = LayoutMath.ResizeFromSide(start, LayoutMath.SideLeft, 300, 0, 0, Full.W, Full.H, 0);
        Near(300, left.X); Near(1080, left.Right); Near(1280, left.H);
        var tiny = LayoutMath.ResizeFromSide(start, LayoutMath.SideRight, -500, 0, 0, Full.W, Full.H, 0, minSize: 24);
        Near(24, tiny.W); Near(0, tiny.X);
        var limited = LayoutMath.ResizeFromSide(start, LayoutMath.SideBottom, 0, 1900, 0, Full.W, Full.H, 0, max: 1700);
        Near(1700, limited.Bottom);
    }

    [Fact]
    public void Camera_frame_follows_the_camera_and_hides_without_it()
    {
        var src = GameAndCamera();
        var marco = new SourceConfig { Id = "marco", Kind = SourceKind.Image, Transform = src[0].Transform!.Clone() };
        var logo = new SourceConfig { Id = "logo", Kind = SourceKind.Image, Transform = new SourceTransform { X = 0.02, Y = 0.02, W = 0.1, H = 0.1 } };
        src.Insert(0, marco); src.Insert(0, logo);
        var l = VerticalMath.Build(VerticalTemplate.CameraGamePanel, src);
        Assert.Equal("cam", l.Get("marco")!.FrameOf);
        Assert.Null(l.Get("logo")!.FrameOf);
        Near(640, VerticalMath.RegionPx(l.Get("marco")!).H, 0.5);
        Assert.Equal(VerticalTemplate.CameraGamePanel, VerticalMath.Match(l, src));
        var only = VerticalMath.Build(VerticalTemplate.GameOnly, src, l);
        Assert.False(only.Get("marco")!.Visible);
        Assert.True(VerticalMath.Build(VerticalTemplate.CameraTop, src, only).Get("marco")!.Visible);
        // Un marco que se agrega después entra donde está la cámara, no encima de otra cosa ni escondido.
        var later = GameAndCamera();
        var l2 = VerticalMath.Build(VerticalTemplate.CameraGamePanel, later);
        l2.Get("cam")!.Transform = new SourceTransform { X = 0.1, Y = 0.1, W = 0.5, H = 0.2 };
        later.Insert(0, marco);
        Assert.True(VerticalMath.Sync(l2, later));
        Near(0.1, l2.Get("marco")!.Transform!.X);
        Assert.True(l2.Get("marco")!.Visible);
        // Sin la cámara queda como una imagen normal.
        later.RemoveAll(s => s.Id == "cam");
        VerticalMath.Sync(l2, later);
        Assert.Null(l2.Get("marco")!.FrameOf);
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

    static SourceConfig MapCrop(string shape = GameCrop.Square)
    {
        var c = new SourceConfig { Id = "mapa", Kind = SourceKind.Crop, Name = "Mapa" };
        GameCrop.Set(c, "juego", new CropRegion(0.01, 0.02, 0.2, 0.2 * 16 / 9), shape, 16.0 / 9.0);
        return c;
    }

    [Fact]
    public void Game_map_goes_in_the_free_panel_and_stays_where_it_was_left()
    {
        var src = GameAndCamera();
        var l = VerticalMath.Build(VerticalTemplate.CameraGamePanel, src);
        src.Insert(0, MapCrop());
        Assert.True(VerticalMath.Sync(l, src));
        var map = l.Get("mapa")!;
        var r = VerticalMath.RegionPx(map);
        Assert.True(map.Visible);
        Assert.False(map.Fill);
        Near(1, r.W / r.H, 0.01);
        Assert.True(r.Y >= VerticalMath.RegionPx(l.Get("juego")!).Bottom && r.Bottom <= 1920);
        // El mapa nunca pasa por el juego ni por la cámara.
        Assert.Equal("juego", VerticalMath.FindGame(src, VerticalMath.FindCamera(src))!.Id);
        // Se deja en otro sitio: cambiar de plantilla no lo mueve.
        map.Transform = SourceTransform.FromCanvas(new LayoutRect(700, 100, 300, 300), 1080, 1920);
        var other = VerticalMath.RegionPx(VerticalMath.Build(VerticalTemplate.Split, src, l).Get("mapa")!);
        Near(700, other.X, 0.5); Near(300, other.W, 0.5);
        // Círculo = el estilo «Círculo».
        Assert.True(VerticalMath.Build(VerticalTemplate.CameraTop, new List<SourceConfig> { MapCrop(GameCrop.Circle), src[1], src[2] }).Get("mapa")!.Style!.IsCircle);
    }

    [Fact]
    public void Crop_frame_stays_inside_the_game_and_square_means_square_in_pixels()
    {
        const double a = 16.0 / 9.0;
        var sq = GameCrop.Draw(0.1, 0.1, 0.3, 0.2, locked: true, a);
        Near(sq.W * 1920, sq.H * 1080, 0.5);
        Near(0.1, sq.X);
        // Hacia arriba y a la izquierda, pegado a la orilla: se queda adentro y cuadrado.
        var corner = GameCrop.Draw(0.1, 0.1, -1, -1, locked: true, a);
        Assert.True(corner.X >= 0 && corner.Y >= 0);
        Near(corner.W * 1920, corner.H * 1080, 0.5);
        var free = GameCrop.Draw(0.5, 0.5, 0.2, 0.9, locked: false, a);
        Near(0.2, free.X); Near(0.3, free.W); Near(0.5, free.Y); Near(0.4, free.H);
        var moved = GameCrop.Move(free, 5, -5);
        Near(1, moved.X + moved.W); Near(0, moved.Y); Near(0.3, moved.W);
        var tall = GameCrop.Reshape(sq, GameCrop.Tall, a);
        Near(0.75, tall.W * 1920 / (tall.H * 1080), 0.01);
        // Ida y vuelta por lo guardado.
        var c = MapCrop(GameCrop.Circle);
        Assert.Equal(GameCrop.Circle, GameCrop.ShapeOf(c));
        Assert.Equal("juego", GameCrop.TargetOf(c));
        Near(0.2, GameCrop.RegionOf(c).W);
        Near(1, GameCrop.AspectOf(c), 0.01);
        // Otra proporción: mismo centro y sin salirse.
        var re = SourceTransformPx(VerticalMath.Reaspect(new LayoutRect(400, 800, 200, 200), 4));
        Near(500, re.CenterX, 0.5); Near(900, re.CenterY, 0.5); Near(4, re.W / re.H, 0.01);
        // De ancho a cuadrado no crece a lo alto.
        var sqr = SourceTransformPx(VerticalMath.Reaspect(new LayoutRect(80, 1286, 922, 518), 1));
        Near(518, sqr.H, 0.5); Near(518, sqr.W, 0.5);
    }

    static LayoutRect SourceTransformPx(SourceTransform t) => t.ToCanvas(1080, 1920);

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
