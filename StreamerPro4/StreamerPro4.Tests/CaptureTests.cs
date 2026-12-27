using System.Xml.Linq;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Método de la fuente Monitor (HDR → WGC) y la fuente Juego que no engancha (anti-trampas → Ventana).</summary>
public class CaptureTests
{
    // ================================================================ método de la fuente Monitor

    [Fact]
    public void Obs_enum_values_match_win_capture_33()
    {
        // duplicator-monitor-capture.c (33.0.3): enum display_capture_method { METHOD_AUTO, METHOD_DXGI, METHOD_WGC }
        Assert.Equal(0, MonitorCapture.ObsAuto);
        Assert.Equal(1, MonitorCapture.ObsDxgi);
        Assert.Equal(2, MonitorCapture.ObsWgc);
        // window-capture.c: { METHOD_AUTO, METHOD_BITBLT, METHOD_WGC }; window-helpers.h: { CLASS, TITLE, EXE }
        Assert.Equal(0, MonitorCapture.WindowObsAuto);
        Assert.Equal(2, MonitorCapture.WindowObsWgc);
        Assert.Equal(2, WindowCapture.PriorityExe);
    }

    [Fact]
    public void Auto_uses_wgc_when_the_screen_is_hdr_on_any_card()
    {
        foreach (uint vendor in new[] { MonitorCapture.VendorAmd, MonitorCapture.VendorNvidia, MonitorCapture.VendorIntel })
        {
            var d = MonitorCapture.Decide(MonitorCaptureMethod.Auto, new DisplayFacts(true, vendor, 10));
            Assert.Equal(MonitorCapture.ObsWgc, d.ObsMethod);
            Assert.Equal("WGC", d.Name);
            Assert.Contains("HDR", d.Reason);
        }
    }

    [Fact]
    public void Auto_leaves_obs_automatic_in_sdr_even_on_amd()
    {
        var d = MonitorCapture.Decide(MonitorCaptureMethod.Auto, new DisplayFacts(false, MonitorCapture.VendorAmd, 8));
        Assert.Equal(MonitorCapture.ObsAuto, d.ObsMethod);
        Assert.Contains("SDR", d.Reason);
        Assert.Contains("AMD", d.Reason);
    }

    [Fact]
    public void Auto_without_display_info_is_obs_automatic_as_before()
    {
        var d = MonitorCapture.Decide(MonitorCaptureMethod.Auto, null);
        Assert.Equal(MonitorCapture.ObsAuto, d.ObsMethod);
        Assert.Contains("no se pudo", d.Reason);
    }

    [Fact]
    public void Chosen_by_hand_wins_over_hdr()
    {
        var hdr = new DisplayFacts(true, MonitorCapture.VendorAmd, 10);
        Assert.Equal(MonitorCapture.ObsDxgi, MonitorCapture.Decide(MonitorCaptureMethod.Dxgi, hdr).ObsMethod);
        Assert.Equal(MonitorCapture.ObsWgc, MonitorCapture.Decide(MonitorCaptureMethod.Wgc, null).ObsMethod);
        Assert.Equal("escogido a mano", MonitorCapture.Decide(MonitorCaptureMethod.Dxgi, hdr).Reason);
    }

    [Theory]
    [InlineData(null, MonitorCaptureMethod.Auto)]
    [InlineData("auto", MonitorCaptureMethod.Auto)]
    [InlineData("dxgi", MonitorCaptureMethod.Dxgi)]
    [InlineData("WGC", MonitorCaptureMethod.Wgc)]
    [InlineData(" wgc ", MonitorCaptureMethod.Wgc)]
    [InlineData("0", MonitorCaptureMethod.Auto)]
    [InlineData("cualquier cosa", MonitorCaptureMethod.Auto)]
    public void Saved_method_reads_old_and_odd_values(string? saved, MonitorCaptureMethod expected)
    {
        var c = new SourceConfig { Kind = SourceKind.Monitor };
        if (saved != null) c.Settings[MonitorCapture.Key] = saved;
        Assert.Equal(expected, MonitorCapture.Saved(c));
    }

    [Fact]
    public void Auto_removes_the_key_and_the_choice_survives_reopen()
    {
        var c = new SourceConfig { Kind = SourceKind.Monitor, Name = "Pantalla", Settings = { ["monitor_id"] = @"\\?\DISPLAY#X#1" } };
        MonitorCapture.Set(c, MonitorCaptureMethod.Wgc);
        Assert.Equal("wgc", c.Settings[MonitorCapture.Key]);
        MonitorCapture.Set(c, MonitorCaptureMethod.Auto);
        Assert.False(c.Settings.ContainsKey(MonitorCapture.Key));

        MonitorCapture.Set(c, MonitorCaptureMethod.Dxgi);
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var col = new SceneCollection();
        col.Scenes.Add(new SceneConfig { Name = "Principal", Sources = { c } });
        store.SaveScenes(col);
        var back = store.LoadScenes()!.Scenes[0].Sources[0];
        Assert.Equal(MonitorCaptureMethod.Dxgi, MonitorCapture.Saved(back));
        Assert.Equal(@"\\?\DISPLAY#X#1", back.Settings["monitor_id"]);
    }

    [Fact]
    public void Old_scene_files_without_method_load_as_automatic()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.ScenesPath, """
        { "Scenes": [ { "Name": "Principal", "Sources": [ { "Id": "m1", "Kind": "Monitor", "Name": "Pantalla",
            "Settings": { "monitor_id": "\\\\?\\DISPLAY#X#1", "label": "Pantalla" } } ] } ], "CurrentScene": "Principal" }
        """);
        var src = store.LoadScenes()!.Scenes[0].Sources[0];
        Assert.Equal(MonitorCaptureMethod.Auto, MonitorCapture.Saved(src));
        // y con la pantalla en HDR, Automático da WGC
        Assert.Equal(MonitorCapture.ObsWgc, MonitorCapture.Decide(MonitorCapture.Saved(src), new DisplayFacts(true, 0x1002, 10)).ObsMethod);
    }

    // ================================================================ Juego que no engancha

    const string Src = "Juego [a1b2c3]";
    static string Line(string msg, string source = Src) => $"[game-capture: '{source}'] {msg}";
    static readonly DateTime T0 = new(2026, 12, 21, 20, 0, 0);

    [Fact]
    public void Parse_reads_only_game_capture_lines()
    {
        Assert.Null(GameHookWatch.Parse("[window-capture: 'X'] update settings:"));
        Assert.Null(GameHookWatch.Parse("d3d11 output 0: space=RGB_FULL_G2084_NONE_P2020"));
        Assert.Equal((Src, GameHookWatch.Event.NotLoaded, (string?)null), GameHookWatch.Parse(Line("hook not loaded yet, retrying..")));
        Assert.Equal((Src, GameHookWatch.Event.Attempt, "RobloxPlayerBeta.exe"), GameHookWatch.Parse(Line("attempting to hook process: RobloxPlayerBeta.exe")));
        Assert.Equal((Src, GameHookWatch.Event.Attempt, "Juego.exe"), GameHookWatch.Parse(Line("attempting to hook fullscreen process: Juego.exe")));
        Assert.Equal(GameHookWatch.Event.Hooked, GameHookWatch.Parse(Line("shared texture capture successful"))!.Value.What);
        Assert.Equal(GameHookWatch.Event.Hooked, GameHookWatch.Parse(Line("memory capture successful"))!.Value.What);
        Assert.Equal(GameHookWatch.Event.Stopped, GameHookWatch.Parse(Line("capture stopped"))!.Value.What);
        Assert.Equal(GameHookWatch.Event.Stopped, GameHookWatch.Parse(Line("capture window no longer exists, terminating capture"))!.Value.What);
        Assert.Equal(GameHookWatch.Event.None, GameHookWatch.Parse(Line("using helper (compatibility hook)"))!.Value.What);
        // nombres con espacios y corchetes, como los de Streamer Pro
        Assert.Equal("Roblox [x] [9f8e7d]", GameHookWatch.Parse(Line("hook not loaded yet, retrying..", "Roblox [x] [9f8e7d]"))!.Value.Source);
    }

    [Fact]
    public void Anticheat_that_keeps_retrying_warns_once_after_ten_seconds()
    {
        var w = new GameHookWatch();
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0, "RobloxPlayerBeta.exe"));
        Assert.False(w.Note(Src, GameHookWatch.Event.NotLoaded, T0.AddSeconds(1)));
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(3)));
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(7)));
        Assert.False(w.Note(Src, GameHookWatch.Event.NotLoaded, T0.AddSeconds(10.9)));
        Assert.True(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(11)));
        Assert.True(w.Warned(Src));
        // Una sola vez por fuente en la sesión, por más que repita.
        for (int i = 12; i < 120; i += 3) Assert.False(w.Note(Src, GameHookWatch.Event.NotLoaded, T0.AddSeconds(i)));
        Assert.Equal("RobloxPlayerBeta.exe", w.ExeOf(Src));
    }

    [Fact]
    public void Normal_game_that_hooks_never_warns_even_if_slow()
    {
        var w = new GameHookWatch();
        // Primer intento: el gancho todavía cargando (una vez); el segundo encuentra el gancho y deja de intentar.
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0, "Juego.exe"));
        Assert.False(w.Note(Src, GameHookWatch.Event.NotLoaded, T0));
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(2)));
        // El juego tarda 30 s en mostrar su primer cuadro: no hay más líneas hasta «capture successful».
        Assert.False(w.Note(Src, GameHookWatch.Event.Hooked, T0.AddSeconds(30)));
        Assert.False(w.Warned(Src));
        // Después se cierra y se vuelve a abrir: el reloj empieza de cero.
        Assert.False(w.Note(Src, GameHookWatch.Event.Stopped, T0.AddSeconds(60)));
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(70)));
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(90)));
    }

    [Fact]
    public void Game_taken_by_another_program_warns_once_and_recovers()
    {
        var w = new GameHookWatch();
        Assert.Equal(GameHookWatch.Event.Busy, GameHookWatch.Parse(Line("init_pipe: failed to start pipe"))!.Value.What);
        Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0, "cod.exe"));
        Assert.False(w.Note(Src, GameHookWatch.Event.Busy, T0));
        Assert.False(w.Note(Src, GameHookWatch.Event.Busy, T0.AddSeconds(4)));
        Assert.True(w.Note(Src, GameHookWatch.Event.Busy, T0.AddSeconds(6)));
        Assert.False(w.Note(Src, GameHookWatch.Event.Busy, T0.AddSeconds(8)));
        Assert.Null(w.OtherHooked(Src)); // lo tiene un programa de afuera
        w.Note("Otra [aaaaaa]", GameHookWatch.Event.Attempt, T0, "COD.exe");
        w.Note("Otra [aaaaaa]", GameHookWatch.Event.Hooked, T0);
        Assert.Equal("Otra [aaaaaa]", w.OtherHooked(Src));
        w.Note("Otra [aaaaaa]", GameHookWatch.Event.Stopped, T0);
        Assert.Null(w.OtherHooked(Src));
    }

    [Fact]
    public void Attempts_without_not_loaded_do_not_start_the_clock()
    {
        // Sin la línea «hook not loaded yet» no hay prueba de anti-trampas (p. ej. una lista negra o el juego suspendido).
        var w = new GameHookWatch();
        for (int i = 0; i < 60; i += 2) Assert.False(w.Note(Src, GameHookWatch.Event.Attempt, T0.AddSeconds(i)));
    }

    [Fact]
    public void Each_source_has_its_own_clock_and_forget_clears_it()
    {
        var w = new GameHookWatch();
        const string Otra = "Otro juego [ffffff]";
        w.Note(Src, GameHookWatch.Event.NotLoaded, T0);
        w.Note(Otra, GameHookWatch.Event.NotLoaded, T0.AddSeconds(8));
        Assert.True(w.Note(Src, GameHookWatch.Event.NotLoaded, T0.AddSeconds(12)));
        Assert.False(w.Note(Otra, GameHookWatch.Event.NotLoaded, T0.AddSeconds(12)));
        Assert.True(w.Note(Otra, GameHookWatch.Event.NotLoaded, T0.AddSeconds(18)));
        w.Forget(Src);
        Assert.Null(w.ExeOf(Src));
        Assert.True(w.Warned(Src)); // el aviso ya dado no se repite
    }

    static SourceConfig Game(string? window = "Roblox:WINDOWSCLIENT:RobloxPlayerBeta.exe") => new()
    {
        Kind = SourceKind.Game,
        Name = "Roblox",
        Visible = false,
        Transform = new SourceTransform { X = 0.1, Y = 0.2, W = 0.5, H = 0.4 },
        Style = new SourceStyle(),
        Color = new SourceColor(),
        Settings = window == null ? new() : new() { ["window"] = window, ["label"] = "Roblox" },
    };

    [Fact]
    public void Window_replacement_keeps_window_place_and_look_with_wgc()
    {
        var g = Game();
        var w = GameHookWatch.WindowReplacement(g, "RobloxPlayerBeta.exe")!;
        Assert.Equal(SourceKind.Window, w.Kind);
        Assert.Equal(g.Id, w.Id); // el Stream Deck («Fuente») y el vertical apuntan por Id
        Assert.Equal("Roblox", w.Name);
        Assert.False(w.Visible);
        Assert.Same(g.Transform, w.Transform);
        Assert.Same(g.Style, w.Style);
        Assert.Same(g.Color, w.Color);
        Assert.Equal("Roblox:WINDOWSCLIENT:RobloxPlayerBeta.exe", w.Settings["window"]);
        Assert.Equal(WindowCapture.Wgc, w.Settings[WindowCapture.MethodKey]);
        Assert.Equal(MonitorCapture.WindowObsWgc, WindowCapture.ObsMethod(w));
        Assert.Equal("false", w.Settings["cursor"]);
        Assert.Null(WindowCapture.Priority(w)); // con título y clase: la prioridad de siempre
        Assert.Equal("Roblox", w.Settings["label"]);
    }

    [Fact]
    public void Fullscreen_game_source_is_replaced_by_its_exe()
    {
        var w = GameHookWatch.WindowReplacement(Game(window: null), "Raro:Juego.exe")!;
        Assert.Equal("::Raro#3AJuego.exe", w.Settings["window"]);
        Assert.Equal(WindowCapture.PriorityExe, WindowCapture.Priority(w));
        Assert.Null(GameHookWatch.WindowReplacement(Game(window: null), null));
        Assert.Null(GameHookWatch.WindowReplacement(new SourceConfig { Kind = SourceKind.Monitor }, "x.exe"));
    }

    [Fact]
    public void Replace_in_scene_keeps_order_and_vertical_layout()
    {
        var top = new SourceConfig { Kind = SourceKind.Camera, Name = "Cámara" };
        var g = Game();
        var bottom = new SourceConfig { Kind = SourceKind.Color, Name = "Fondo" };
        var scene = new SceneConfig
        {
            Name = "Juego",
            Sources = { top, g, bottom },
            Vertical = new VerticalLayout { Items = { new VerticalItem { SourceId = g.Id, Fill = false }, new VerticalItem { SourceId = top.Id } } },
        };
        var r = GameHookWatch.ReplaceInScene(scene, g.Id, null)!.Value;
        Assert.Equal(1, r.Index);
        Assert.Equal(new[] { top, r.New, bottom }, scene.Sources);
        Assert.DoesNotContain(scene.Sources, s => s.Kind == SourceKind.Game);
        Assert.Equal(g.Id, r.New.Id);
        var v = scene.Vertical!.Get(r.New.Id)!;
        Assert.False(v.Fill);
        Assert.Equal(2, scene.Vertical.Items.Count);
        Assert.NotNull(scene.Vertical.Get(top.Id));
        Assert.Null(GameHookWatch.ReplaceInScene(scene, "no-existe", null));
    }

    [Fact]
    public void Window_sources_saved_before_stay_on_obs_automatic()
    {
        var old = new SourceConfig { Kind = SourceKind.Window, Settings = { ["window"] = "a:b:c.exe" } };
        Assert.Equal(MonitorCapture.WindowObsAuto, WindowCapture.ObsMethod(old));
        Assert.Null(WindowCapture.Priority(old));
        old.Settings[WindowCapture.PriorityKey] = "9";
        Assert.Null(WindowCapture.Priority(old));
    }

    // ================================================================ textos

    [Fact]
    public void Capture_strings_exist_in_spanish_and_english()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "StreamerPro4", "StreamerPro4", "StreamerPro4.csproj"))) d = d.Parent;
        string dir = Path.Combine(d!.FullName, "StreamerPro4", "StreamerPro4", "Strings");
        HashSet<string> Keys(string f) => XDocument.Load(Path.Combine(dir, f)).Root!.Elements()
            .Select(e => (string?)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))).Where(k => k != null).Select(k => k!).ToHashSet();
        var es = Keys("es.xaml"); var en = Keys("en.xaml");
        string[] mine =
        {
            "s.monitor.ajustes", "s.monitor.metodo", "s.monitor.metodo.auto", "s.monitor.metodo.auto.desc", "s.monitor.metodo.dxgi",
            "s.monitor.metodo.wgc", "s.monitor.metodo.cambio", "s.juego.aviso", "s.juego.aviso.corto", "s.juego.aviso.boton",
            "s.juego.cambiado", "s.juego.sinventana",
        };
        foreach (var k in mine) { Assert.Contains(k, es); Assert.Contains(k, en); }
        // s.monitor.metodo.<valor guardado> para cada método
        foreach (var m in Enum.GetValues<MonitorCaptureMethod>()) Assert.Contains("s.monitor.metodo." + MonitorCapture.ToSetting(m), es);
    }

    [Fact]
    public void Parse_handles_a_quote_bracket_inside_the_source_name()
    {
        var ev = GameHookWatch.Parse("[game-capture: 'Mi '] Juego [abc123]'] hook not loaded yet, retrying..");
        Assert.NotNull(ev);
        Assert.Equal("Mi '] Juego [abc123]", ev!.Value.Source);
        Assert.Equal(GameHookWatch.Event.NotLoaded, ev.Value.What);
    }
}
