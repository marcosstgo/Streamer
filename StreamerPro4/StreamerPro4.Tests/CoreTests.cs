using StreamerPro4.Core;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Prueba que solo corre en Windows (DPAPI no existe en Linux).</summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Solo en Windows (DPAPI)";
    }
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp4-pruebas-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
}

public class SettingsTests
{
    [Fact]
    public void Defaults_are_Marcos_decisions()
    {
        var s = new AppSettings();
        Assert.Equal("rtmps://media.corillo.live:1936/live", s.ServerUrl);
        Assert.Equal(1920, s.Width);
        Assert.Equal(1080, s.Height);
        Assert.Equal(30, s.Fps);
        Assert.Equal(6000, s.BitrateKbps);
        Assert.Equal("auto", s.Encoder);
    }

    [Fact]
    public void Settings_round_trip_through_json()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var s = new AppSettings { Channel = "marcos", Width = 1280, Height = 720, Fps = 60, BitrateKbps = 4500, Encoder = "x264", ProtectedKey = "QUJD" };
        store.SaveSettings(s);
        var back = new ConfigStore(dir.Path).LoadSettings();
        Assert.Equal("marcos", back.Channel);
        Assert.Equal(1280, back.Width);
        Assert.Equal(720, back.Height);
        Assert.Equal(60, back.Fps);
        Assert.Equal(4500, back.BitrateKbps);
        Assert.Equal("x264", back.Encoder);
        Assert.Equal("QUJD", back.ProtectedKey);
        Assert.False(File.Exists(store.SettingsPath + ".tmp"));
    }

    [Fact]
    public void Missing_settings_file_gives_defaults()
    {
        using var dir = new TempDir();
        var s = new ConfigStore(dir.Path).LoadSettings();
        Assert.Equal(6000, s.BitrateKbps);
    }

    [Fact]
    public void Corrupt_settings_file_is_set_aside_and_defaults_used()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.SettingsPath, "{ esto no es json");
        var s = store.LoadSettings();
        Assert.Equal(1920, s.Width);
        Assert.Single(Directory.GetFiles(dir.Path, "ajustes.json.danado-*"));
        Assert.Single(store.Damaged);
    }

    /// <summary>27-dic-2026: la beta 10 abrió escenas de una versión más nueva (con «Crop») y las cambió todas por las de fábrica.</summary>
    [Fact]
    public void Scenes_from_a_newer_version_lose_only_the_unknown_source()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        string original = """
            {"Scenes":[{"Name":"Juego","Sources":[
              {"Kind":"Camera","Name":"Cámara","Volume":0.5},
              {"Kind":"Holograma","Name":"Algo nuevo"},
              {"Kind":"Game","Name":"Juego","Volume":"mucho"}]},
             {"Name":"Pausa","Sources":[{"Kind":"Image","Name":"Fondo"}]}],
             "CurrentScene":"Pausa","Audio":[{"Kind":"Telepatía","Name":"Otro"},{"Kind":"AudioInput","Name":"Micrófono"}]}
            """;
        File.WriteAllText(store.ScenesPath, original);
        var c = store.LoadScenes()!;
        Assert.Equal(new[] { "Cámara", "Juego" }, c.Scenes[0].Sources.Select(s => s.Name));
        Assert.Equal(0.5, c.Scenes[0].Sources[0].Volume);
        Assert.Equal(1.0, c.Scenes[0].Sources[1].Volume); // el valor malo queda en lo de fábrica; la fuente sigue
        Assert.Equal(SourceKind.Image, c.Scenes[1].Sources.Single().Kind);
        Assert.Equal("Pausa", c.CurrentScene);
        Assert.Equal("Micrófono", c.Audio.Single().Name);
        Assert.Contains("Algo nuevo (Holograma)", store.Skipped);
        Assert.Contains("Otro (Telepatía)", store.Skipped);
        Assert.Equal(3, store.Skipped.Count);
        Assert.Empty(store.Damaged);
        Assert.Equal(original, File.ReadAllText(Directory.GetFiles(dir.Path, "escenas.json.danado-*").Single()));
    }

    [Fact]
    public void Settings_from_a_newer_version_keep_the_rest_even_with_odd_dictionary_keys()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.SettingsPath, """{"Width":1280,"Height":720,"Fps":{"nuevo":1},"ProtectedKeys":{"mi.sitio":5,"twitch":"abc"}}""");
        var s = store.LoadSettings();
        Assert.Equal(1280, s.Width);
        Assert.Equal("abc", s.ProtectedKeys["twitch"]);
        Assert.Equal(2, store.Skipped.Count);
        Assert.Empty(store.Damaged);
    }

    [Fact]
    public void Set_aside_copies_never_overwrite_each_other_nor_repeat()
    {
        using var dir = new TempDir();
        foreach (var text in new[] { "{ malo 1", "{ malo 1", "{ malo 2" })
        {
            var store = new ConfigStore(dir.Path);
            File.WriteAllText(store.ScenesPath, text);
            Assert.Null(store.LoadScenes());
        }
        Assert.Equal(new[] { "{ malo 1", "{ malo 2" }, Directory.GetFiles(dir.Path, "escenas.json.danado-*").Select(File.ReadAllText).Order());
    }

    static SceneCollection Scenes(string current) => new() { Scenes = { new SceneConfig { Name = "A" }, new SceneConfig { Name = "B" } }, CurrentScene = current };

    [Fact]
    public void Saving_scenes_keeps_the_previous_version_and_settings_do_not()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        store.SaveScenes(Scenes("A"));
        Assert.False(File.Exists(store.ScenesPreviousPath)); // la primera vez no hay anterior
        store.SaveScenes(Scenes("B"));
        Assert.Contains("\"B\"", File.ReadAllText(store.ScenesPath));
        Assert.Contains("\"CurrentScene\": \"A\"", File.ReadAllText(store.ScenesPreviousPath));
        Assert.False(File.Exists(store.ScenesPath + ".tmp"));
        store.SaveSettings(new AppSettings());
        store.SaveSettings(new AppSettings());
        Assert.Equal(new[] { "ajustes.json", "escenas.json", "escenas.json.anterior" }, Directory.GetFiles(dir.Path).Select(Path.GetFileName).Order());
    }

    /// <summary>31-dic-2026: tras apagarse la PC de golpe, escenas.json quedó lleno de ceros y se perdieron todas las escenas.</summary>
    [Fact]
    public void Scenes_zeroed_by_a_sudden_shutdown_open_the_previous_version()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        store.SaveScenes(Scenes("A"));
        store.SaveScenes(Scenes("B"));
        File.WriteAllBytes(store.ScenesPath, new byte[File.ReadAllBytes(store.ScenesPath).Length]); // en ceros
        var back = new ConfigStore(dir.Path);
        var c = back.LoadScenes()!;
        Assert.Equal("A", c.CurrentScene);
        Assert.Equal(new[] { "A", "B" }, c.Scenes.Select(s => s.Name));
        Assert.Single(back.Recovered);
        Assert.Empty(back.Damaged);
        Assert.Single(Directory.GetFiles(dir.Path, "escenas.json.danado-*")); // el dañado también se guarda
    }

    [Fact]
    public void Previous_scenes_are_not_used_if_the_file_was_deleted_or_both_are_damaged()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        store.SaveScenes(Scenes("A"));
        store.SaveScenes(Scenes("B"));
        File.Delete(store.ScenesPath); // quien borra sus escenas quiere empezar de cero
        Assert.Null(new ConfigStore(dir.Path).LoadScenes());
        File.WriteAllText(store.ScenesPath, "\0\0\0");
        File.WriteAllText(store.ScenesPreviousPath, "{ mala");
        var both = new ConfigStore(dir.Path);
        Assert.Null(both.LoadScenes());
        Assert.Single(both.Damaged);
        Assert.Empty(both.Recovered);
    }

    [Fact]
    public void Test_copy_starts_with_a_copy_and_never_overwrites_its_own()
    {
        using var real = new TempDir();
        using var test = new TempDir();
        File.WriteAllText(Path.Combine(real.Path, ConfigStore.ScenesFile), "escenas 1");
        ConfigStore.Seed(real.Path, test.Path);
        Assert.Equal("escenas 1", File.ReadAllText(Path.Combine(test.Path, ConfigStore.ScenesFile)));
        File.WriteAllText(Path.Combine(real.Path, ConfigStore.ScenesFile), "escenas 2");
        File.WriteAllText(Path.Combine(real.Path, ConfigStore.SettingsFile), "ajustes"); // el que falta sí se trae
        ConfigStore.Seed(real.Path, test.Path);
        Assert.Equal("escenas 1", File.ReadAllText(Path.Combine(test.Path, ConfigStore.ScenesFile)));
        Assert.Equal("ajustes", File.ReadAllText(Path.Combine(test.Path, ConfigStore.SettingsFile)));
        Assert.Equal("escenas 2", File.ReadAllText(Path.Combine(real.Path, ConfigStore.ScenesFile)));
    }

    [Fact]
    public void Normalize_fixes_out_of_range_values()
    {
        var s = new AppSettings { Width = 5, Height = 99999, Fps = 31, BitrateKbps = 1, Encoder = "raro", Language = "fr" }.Normalize();
        Assert.Equal(1920, s.Width);
        Assert.Equal(1080, s.Height);
        Assert.Equal(30, s.Fps);
        Assert.Equal(6000, s.BitrateKbps);
        Assert.Equal("auto", s.Encoder);
        Assert.Equal("es", s.Language);
    }

    [Fact]
    public void Settings_file_never_contains_plain_key()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        store.SaveSettings(new AppSettings { ProtectedKey = "cifrado-en-base64" });
        string json = File.ReadAllText(store.SettingsPath);
        Assert.DoesNotContain("\"Key\"", json);
        Assert.Contains("ProtectedKey", json);
    }
}

public class SceneTests
{
    [Fact]
    public void Default_collection_has_principal_with_logo_background_desktop_audio_and_mic()
    {
        var c = SceneCollection.CreateDefault("Animated background");
        var scene = Assert.Single(c.Scenes);
        Assert.Equal("Principal", scene.Name);
        Assert.Equal("Principal", c.CurrentScene);
        var background = Assert.Single(scene.Sources);
        Assert.Equal("Animated background", background.Name);
        Assert.True(AnimatedBackgrounds.Is(background));
        Assert.Equal(AnimatedBackgrounds.Signal, AnimatedBackgrounds.KindOf(background)); // el del logo
        Assert.Equal((4, 0xFF5A1F, 0x2458FF, 0xFFFFFF, 1.0), AnimatedBackgrounds.LookOf(background));
        Assert.Collection(c.Audio,
            a => Assert.Equal(SourceKind.AudioOutput, a.Kind),
            a => Assert.Equal(SourceKind.AudioInput, a.Kind));
    }

    [Fact]
    public void Scenes_round_trip_with_order_and_audio_state()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        Assert.Null(store.LoadScenes());
        var c = SceneCollection.CreateDefault();
        c.Scenes[0].Sources.Insert(0, new SourceConfig { Kind = SourceKind.Game, Name = "Juego", Settings = { ["window"] = "BF6:Clase:bf6.exe" } });
        c.Audio[1].Muted = true;
        c.Audio[1].Volume = 0.5;
        store.SaveScenes(c);
        var back = store.LoadScenes()!;
        Assert.Equal(new[] { "Juego", "Fondo animado" }, back.Scenes[0].Sources.Select(s => s.Name));
        Assert.Equal(SourceKind.Game, back.Scenes[0].Sources[0].Kind);
        Assert.True(back.Audio[1].Muted);
        Assert.Equal(0.5, back.Audio[1].Volume);
        Assert.Contains("\"Game\"", File.ReadAllText(store.ScenesPath)); // el tipo se guarda como texto, legible
    }

    [Fact]
    public void Normalize_always_leaves_a_current_scene()
    {
        var c = new SceneCollection { CurrentScene = "no existe" }.Normalize();
        Assert.Single(c.Scenes);
        Assert.Equal(c.Scenes[0].Name, c.CurrentScene);
    }

    [Fact]
    public void Next_scene_name_skips_taken_names()
    {
        var c = SceneCollection.CreateDefault();
        c.Scenes.Add(new SceneConfig { Name = "Escena 2" });
        Assert.Equal("Escena 3", c.NextSceneName());
    }
}

public class SecretTests
{
    [WindowsFact]
    public void Key_round_trips_with_dpapi_and_is_not_plain()
    {
        if (!OperatingSystem.IsWindows()) return;
        const string key = "clave-de-prueba-ñ-123";
        string prot = SecretProtector.Protect(key);
        Assert.NotEqual(key, prot);
        Assert.DoesNotContain(key, prot);
        Assert.Equal(key, SecretProtector.Unprotect(prot));
    }

    [WindowsFact]
    public void Garbage_or_empty_unprotects_to_empty()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal("", SecretProtector.Unprotect(""));
        Assert.Equal("", SecretProtector.Unprotect("no-es-base64!!"));
        Assert.Equal("", SecretProtector.Unprotect(Convert.ToBase64String(new byte[] { 1, 2, 3 })));
        Assert.Equal("", SecretProtector.Protect(""));
    }

    [Fact]
    public void Redactor_hides_key_plain_and_escaped()
    {
        var r = new LogRedactor();
        r.AddSecret("a b+c/123");
        Assert.Equal("url live/marcos?secret=*** y ***", r.Redact("url live/marcos?secret=a%20b%2Bc%2F123 y a b+c/123"));
    }
}

public class StreamTargetTests
{
    [Fact]
    public void Corillo_channel_and_key_become_secret_query()
    {
        var (server, key) = StreamTarget.Build("rtmp://media.corillo.live/live/", "marcos", "abc123");
        Assert.Equal("rtmp://media.corillo.live/live", server);
        Assert.Equal("marcos?secret=abc123", key);
    }

    [Fact]
    public void Without_channel_the_key_goes_alone()
    {
        Assert.Equal(("rtmp://live.twitch.tv/app", "live_123"), StreamTarget.Build("rtmp://live.twitch.tv/app", "", "live_123"));
    }

    [Fact]
    public void Old_corillo_address_is_corrected()
    {
        Assert.Equal("rtmp://media.corillo.live/live", StreamTarget.NormalizeServer("rtmp://corillo.live/live/"));
    }

    [Fact]
    public void Describe_never_includes_the_key()
    {
        Assert.Equal("rtmp://media.corillo.live/live/marcos", StreamTarget.Describe("rtmp://media.corillo.live/live", "marcos"));
    }

    [Theory]
    [InlineData("rtmp://media.corillo.live/live", true)]
    [InlineData("rtmps://a.rtmp.youtube.com/live2", true)]
    [InlineData("http://x", false)]
    [InlineData("", false)]
    public void Server_validation(string url, bool ok) => Assert.Equal(ok, StreamTarget.IsValidServer(url));
}

public class PlatformTests
{
    [Theory]
    [InlineData("rtmp://media.corillo.live/live", "corillo")]
    [InlineData("rtmp://media.corillo.live/pruebas", "corillo")]
    [InlineData("rtmp://corillo.live/live", "corillo")]
    [InlineData("rtmp://live.twitch.tv/app", "custom")]
    [InlineData("rtmp://mi.servidor.com/live", "custom")]
    [InlineData("", "corillo")]
    public void Old_settings_map_to_Corillo_or_Custom(string server, string expected)
    {
        // Ajustes viejos (sin «Platform»): sale igual que antes.
        var s = new AppSettings { ServerUrl = server, Platform = null }.Normalize();
        Assert.Equal(expected, s.Platform);
        // El RTMP de siempre de Corillo («live») pasa al RTMPS; lo demás sale igual que antes.
        if (server != "") Assert.Equal(StreamTarget.UpgradeCorillo(StreamTarget.NormalizeServer(server)), Platforms.Resolve(s).Server);
    }

    [Fact]
    public void Old_settings_file_without_platform_loads_as_before()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, ConfigStore.SettingsFile), """{ "ServerUrl": "rtmp://media.corillo.live/live", "Channel": "katatonia" }""");
        var s = new ConfigStore(dir.Path).LoadSettings();
        Assert.Equal(Platforms.Corillo, s.Platform);
        Assert.Equal(("rtmps://media.corillo.live:1936/live", "katatonia"), Platforms.Resolve(s));
        Assert.Equal("rtmps://media.corillo.live:1936/live", s.ServerUrl);
        Assert.Equal("katatonia", Platforms.ShortText(s));
    }

    [Theory]
    [InlineData("twitch", "rtmp://live.twitch.tv/app")]
    [InlineData("youtube", "rtmp://a.rtmp.youtube.com/live2")]
    [InlineData("facebook", "rtmps://live-api-s.facebook.com:443/rtmp")]
    [InlineData("kick", "rtmps://fa723fc1b171.global-contribute.live-video.net:443/app")]
    public void Fixed_platforms_use_their_ingest_and_the_key_alone(string id, string server)
    {
        // Aunque quede un canal y un servidor de Corillo guardados de antes, no se usan.
        var s = new AppSettings { Platform = id, ServerUrl = "rtmp://media.corillo.live/live", Channel = "katatonia" }.Normalize();
        var (srv, ch) = Platforms.Resolve(s);
        Assert.Equal(server, srv);
        Assert.Equal("", ch);
        Assert.Equal((server, "clave_123"), StreamTarget.Build(srv, ch, "clave_123"));
        Assert.True(StreamTarget.IsValidServer(srv));
    }

    [Fact]
    public void Kick_accepts_the_server_pasted_from_its_panel()
    {
        var s = new AppSettings { Platform = "kick", ServerUrl = "rtmps://otro.global-contribute.live-video.net:443/app/" }.Normalize();
        Assert.Equal("rtmps://otro.global-contribute.live-video.net:443/app", Platforms.Resolve(s).Server);
    }

    [Fact]
    public void Corillo_keeps_its_channel_format_and_test_app()
    {
        var s = new AppSettings { Platform = "corillo", ServerUrl = "rtmp://media.corillo.live/pruebas", Channel = "sp4-ci" }.Normalize();
        var (srv, ch) = Platforms.Resolve(s);
        Assert.Equal(("rtmp://media.corillo.live/pruebas", "sp4-ci"), (srv, ch));
        Assert.Equal(("rtmp://media.corillo.live/pruebas", "sp4-ci?secret=k%26y"), StreamTarget.Build(srv, ch, "k&y"));
        Assert.Equal("pruebas/sp4-ci", Platforms.ShortText(s));
        // Corillo con un servidor que no es de Corillo (cambió de plataforma) vuelve al de siempre.
        s.ServerUrl = "rtmp://live.twitch.tv/app";
        Assert.Equal(AppSettings.CorilloServer, Platforms.Resolve(s).Server);
    }

    [Fact]
    public void Custom_is_the_server_as_typed()
    {
        var s = new AppSettings { Platform = "custom", ServerUrl = "rtmp://mi.servidor.com/live/", Channel = "" }.Normalize();
        Assert.Equal(("rtmp://mi.servidor.com/live", ""), Platforms.Resolve(s));
        Assert.Equal("mi.servidor.com/live", Platforms.ShortText(s));
        var t = new AppSettings { Platform = "twitch" }.Normalize();
        Assert.Equal("live.twitch.tv/app", Platforms.ShortText(t));
    }

    [Fact]
    public void Unknown_platform_falls_back_by_server_and_bitrate_advice_exists()
    {
        Assert.Equal("custom", new AppSettings { Platform = "myspace", ServerUrl = "rtmp://x.y/live" }.Normalize().Platform);
        Assert.Equal(6000, Platforms.Get("twitch")!.MaxKbps);
        Assert.Equal(0, Platforms.Get("custom")!.MaxKbps);
        Assert.Equal(6, Platforms.All.Count);
    }
}

public class HwDecodeTests
{
    [Theory]
    [InlineData(1280, 720, false)]
    [InlineData(1920, 1080, false)]
    [InlineData(1080, 1920, false)]
    [InlineData(2560, 1440, true)]
    [InlineData(3840, 2160, true)]
    [InlineData(2560, 1080, true)]
    [InlineData(0, 0, false)]
    public void Only_videos_bigger_than_1080p_use_the_card(int w, int h, bool expected) => Assert.Equal(expected, HwDecodeAuto.ShouldUse(w, h));
}

public class ObsParsingTests
{
    // Así llega la lista «monitor_id» de monitor_capture en la PC de Marcos (nombres reales, ids inventados).
    static readonly PropertyItem[] MarcosMonitors =
    {
        new("[Seleccionar pantalla…]", ""),
        new("XENEON EDGE: 2560x720 @ 3440,360", @"\\?\DISPLAY#CRS#2"),
        new("MSI MAG341CQ: 3440x1440 @ 0,0", @"\\?\DISPLAY#MSI#1"),
    };

    [Fact]
    public void Monitor_list_skips_the_placeholder()
    {
        var list = MonitorInfo.Parse(MarcosMonitors);
        Assert.Equal(2, list.Count);
        Assert.DoesNotContain(list, m => m.Id == "");
        Assert.Equal("XENEON EDGE", list[0].FriendlyName);
        Assert.Equal(2560, list[0].Width);
        Assert.Equal(720, list[0].Height);
    }

    [Fact]
    public void Primary_monitor_is_the_one_at_origin()
    {
        var list = MonitorInfo.Parse(MarcosMonitors);
        var p = MonitorInfo.PickPrimary(list)!;
        Assert.Equal(@"\\?\DISPLAY#MSI#1", p.Id);
        Assert.True(p.IsPrimary);
        Assert.Equal("MSI MAG341CQ · 3440×1440 · principal", p.Display);
    }

    [Fact]
    public void Dummy_and_empty_lists_give_no_monitor()
    {
        var list = MonitorInfo.Parse(new[] { new PropertyItem("[Select]", ""), new PropertyItem("x", "DUMMY") });
        Assert.Empty(list);
        Assert.Null(MonitorInfo.PickPrimary(list));
    }

    [Fact]
    public void Without_geometry_first_monitor_is_used()
    {
        var list = MonitorInfo.Parse(new[] { new PropertyItem("Monitor raro", "id-a"), new PropertyItem("Otro", "id-b") });
        Assert.Equal("id-a", MonitorInfo.PickPrimary(list)!.Id);
    }

    [Fact]
    public void Window_list_parses_exe_and_title()
    {
        var list = WindowInfo.Parse(new[]
        {
            new PropertyItem("", ""),
            new PropertyItem("[bf6.exe]: Battlefield™ 6", "Battlefield™ 6:BF6Class:bf6.exe"),
            new PropertyItem("Algo sin formato", "Título#3A con dos puntos:Clase:app.exe"),
        });
        Assert.Equal(2, list.Count);
        Assert.Equal("bf6.exe", list[0].Executable);
        Assert.Equal("Battlefield™ 6", list[0].Title);
        Assert.Equal("Título: con dos puntos", list[1].Title);
        Assert.Equal("app.exe", list[1].Executable);
    }

    [Fact]
    public void Audio_devices_keep_default()
    {
        var list = AudioDeviceInfo.Parse(new[] { new PropertyItem("Predeterminado", "default"), new PropertyItem("Micro USB", "{0.0.1}.{abc}") });
        Assert.True(list[0].IsDefault);
        Assert.Equal(2, list.Count);
    }

    [Theory]
    [InlineData(new[] { "obs_x264", "obs_nvenc_h264_tex", "ffmpeg_aac" }, "auto", "obs_nvenc_h264_tex")]
    [InlineData(new[] { "obs_x264", "ffmpeg_aac" }, "auto", "obs_x264")]
    [InlineData(new[] { "obs_x264", "ffmpeg_aac" }, "nvenc", "obs_x264")]
    [InlineData(new[] { "obs_x264", "jim_nvenc" }, "nvenc", "jim_nvenc")]
    [InlineData(new[] { "obs_x264", "obs_nvenc_h264_tex" }, "x264", "obs_x264")]
    public void Encoder_choice(string[] available, string pref, string expected) =>
        Assert.Equal(expected, EncoderChoice.Pick(available, pref));

    [Theory]
    [InlineData(1920, 1080, 1600, 900, 0, 0, 1600, 900)]
    [InlineData(1920, 1080, 1000, 1000, 0, 219, 1000, 562)]
    [InlineData(1920, 1080, 2000, 500, 555, 0, 889, 500)]
    [InlineData(0, 1080, 100, 100, 0, 0, 0, 0)]
    public void Preview_letterbox(int cw, int ch, int ww, int wh, int x, int y, int w, int h) =>
        Assert.Equal((x, y, w, h), ObsDisplay.Letterbox(cw, ch, ww, wh));
}
