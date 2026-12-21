using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>
/// Corillo por RTMPS de fábrica (21-dic-2026): rtmps://media.corillo.live:1936/live con la misma clave «canal?secret=…».
/// Los ajustes guardados con el RTMP de siempre pasan solos al RTMPS; si el 1936 no conecta, una vez por RTMP (1935).
/// Twitch, YouTube, Kick, Facebook y Personalizado no cambian.
/// </summary>
public class CorilloRtmpsTests
{
    const string Rtmps = "rtmps://media.corillo.live:1936/live";

    [Fact]
    public void Default_server_is_RTMPS_and_valid()
    {
        Assert.Equal(Rtmps, AppSettings.CorilloServer);
        Assert.Equal(Rtmps, new AppSettings().ServerUrl);
        Assert.Equal(Rtmps, Platforms.Get(Platforms.Corillo)!.Server);
        Assert.Equal(Rtmps, VerticalDestinations.Get(VerticalDestinations.Corillo).Server);
        Assert.True(StreamTarget.IsValidServer(Rtmps));
        Assert.True(Platforms.IsCorillo(Rtmps));
        Assert.Equal(Platforms.Corillo, Platforms.Detect(Rtmps).Id);
    }

    [Theory]
    [InlineData("rtmp://media.corillo.live/live")]
    [InlineData("rtmp://media.corillo.live/live/")]
    [InlineData("rtmp://media.corillo.live/live//")]
    [InlineData("  rtmp://media.corillo.live/live  ")]
    [InlineData("rtmp://media.corillo.live:1935/live")]
    [InlineData("rtmp://MEDIA.Corillo.Live/live/")]
    [InlineData("RTMP://media.corillo.live/live")]
    [InlineData("rtmp://corillo.live/live")]
    [InlineData("rtmp://corillo.live/live/")]
    [InlineData("rtmp://www.corillo.live/live/")]
    public void Corillo_live_upgrades_to_RTMPS(string server) => Assert.Equal(Rtmps, StreamTarget.UpgradeCorillo(server));

    [Theory]
    [InlineData("rtmp://media.corillo.live/pruebas")]            // canal de pruebas: se queda como está
    [InlineData("rtmp://media.corillo.live:1937/live")]          // otro puerto: alguien lo escogió a propósito
    [InlineData("rtmp://media.corillo.live/live?x=1")]
    [InlineData("rtmp://media.corillo.live/LIVE")]               // MediaMTX distingue mayúsculas: otra ruta
    [InlineData("rtmp://otro.corillo.live/live")]
    [InlineData("rtmp://live.twitch.tv/app")]
    [InlineData("rtmp://a.rtmp.youtube.com/live2")]
    [InlineData("rtmps://live-api-s.facebook.com:443/rtmp")]
    [InlineData("rtmp://mi.servidor.com/live")]
    [InlineData("")]
    [InlineData("nada")]
    public void Anything_else_is_left_untouched(string server) =>
        Assert.Equal(server, StreamTarget.UpgradeCorillo(server));

    [Theory]
    [InlineData("rtmp://media.corillo.live/live")]
    [InlineData("rtmp://media.corillo.live/live/")]
    [InlineData("rtmp://media.corillo.live:1935/live")]
    [InlineData("rtmp://corillo.live/live/")]
    [InlineData("rtmp://www.corillo.live/live")]
    public void Saved_Corillo_settings_migrate_to_RTMPS(string saved)
    {
        // Con plataforma (beta 4+) y sin ella (ajustes viejos): los dos pasan.
        foreach (var platform in new[] { Platforms.Corillo, null })
        {
            var s = new AppSettings { Platform = platform, ServerUrl = saved, Channel = "katatonia" }.Normalize();
            Assert.Equal(Platforms.Corillo, s.Platform);
            Assert.Equal(Rtmps, s.ServerUrl);
            Assert.Equal((Rtmps, "katatonia"), Platforms.Resolve(s));
            Assert.Equal("katatonia", Platforms.ShortText(s));
        }
    }

    [Fact]
    public void Saved_settings_file_migrates_and_keeps_the_key()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, ConfigStore.SettingsFile),
            """{ "Platform": "corillo", "ServerUrl": "rtmp://media.corillo.live/live/", "Channel": "tea", "ProtectedKeys": { "corillo": "CIFRADA" } }""");
        var store = new ConfigStore(dir.Path);
        var s = store.LoadSettings();
        Assert.Equal(Rtmps, s.ServerUrl);
        Assert.Equal("CIFRADA", s.GetProtectedKey(Platforms.Corillo));
        // Guardado y leído otra vez: sigue en RTMPS.
        store.SaveSettings(s);
        Assert.Equal(Rtmps, store.LoadSettings().ServerUrl);
    }

    [Fact]
    public void Test_channel_stays_as_saved_in_both_protocols()
    {
        var a = new AppSettings { Platform = Platforms.Corillo, ServerUrl = "rtmp://media.corillo.live/pruebas", Channel = "sp4-ci" }.Normalize();
        Assert.Equal("rtmp://media.corillo.live/pruebas", Platforms.Resolve(a).Server);
        var b = new AppSettings { Platform = Platforms.Corillo, ServerUrl = "rtmps://media.corillo.live:1936/pruebas/", Channel = "sp4-ci" }.Normalize();
        Assert.Equal("rtmps://media.corillo.live:1936/pruebas", Platforms.Resolve(b).Server);
        Assert.Equal("pruebas/sp4-ci", Platforms.ShortText(b));
        Assert.Equal(("rtmps://media.corillo.live:1936/pruebas", "sp4-ci_v"), VerticalDestinations.Resolve(b));
    }

    [Theory]
    [InlineData("custom")]
    [InlineData("kick")]
    public void Editable_platforms_pointing_at_Corillo_RTMP_are_not_changed(string id)
    {
        // Personalizado no cambia: si alguien escribió el RTMP de Corillo ahí, se respeta.
        var s = new AppSettings { Platform = id, ServerUrl = "rtmp://media.corillo.live/live" }.Normalize();
        Assert.Equal("rtmp://media.corillo.live/live", s.ServerUrl);
        if (id == "custom") Assert.Equal("rtmp://media.corillo.live/live", Platforms.Resolve(s).Server);
    }

    [Theory]
    [InlineData("twitch", "rtmp://live.twitch.tv/app")]
    [InlineData("youtube", "rtmp://a.rtmp.youtube.com/live2")]
    [InlineData("facebook", "rtmps://live-api-s.facebook.com:443/rtmp")]
    [InlineData("kick", "rtmps://fa723fc1b171.global-contribute.live-video.net:443/app")]
    public void Other_platforms_keep_their_ingest(string id, string server)
    {
        var s = new AppSettings { Platform = id }.Normalize();
        Assert.Equal(server, Platforms.Resolve(s).Server);
        Assert.Null(StreamTarget.CorilloRtmpFallback(server));
    }

    [Theory]
    [InlineData("tea?secret=abc123")]
    [InlineData("rtmp://media.corillo.live/live/tea?secret=abc123")]
    [InlineData("rtmps://media.corillo.live:1936/live/tea?secret=abc123")]
    [InlineData("rtmp://corillo.live/live/tea/?secret=abc123")]
    public void What_is_pasted_from_the_Corillo_panel_ends_in_RTMPS(string pasted)
    {
        // Ajustes: lo pegado en la clave se separa en canal y secreto; el servidor de Corillo es fijo (RTMPS).
        var (channel, key) = StreamTarget.SplitPasted(pasted);
        Assert.Equal(("tea", "abc123"), (channel, key));
        var s = new AppSettings { Platform = Platforms.Corillo, Channel = channel }.Normalize();
        var (srv, ch) = Platforms.Resolve(s);
        Assert.Equal((Rtmps, "tea?secret=abc123"), StreamTarget.Build(srv, ch, key));
        // Y si se pegó todo junto en la clave con el canal ya puesto, igual.
        Assert.Equal((Rtmps, "tea?secret=abc123"), StreamTarget.Build(srv, "tea", pasted));
    }

    [Theory]
    [InlineData("rtmps://media.corillo.live:1936/live", "rtmp://media.corillo.live/live")]
    [InlineData("rtmps://media.corillo.live:1936/live/", "rtmp://media.corillo.live/live")]
    [InlineData("rtmps://MEDIA.corillo.live:1936/pruebas", "rtmp://media.corillo.live/pruebas")]
    public void RTMPS_of_Corillo_falls_back_to_RTMP(string server, string expected)
    {
        Assert.Equal(expected, StreamTarget.CorilloRtmpFallback(server));
        // El respaldo es RTMP: no tiene otro respaldo (solo UNA vez).
        Assert.Null(StreamTarget.CorilloRtmpFallback(expected));
        Assert.Equal(StreamTarget.CorilloRtmpServer, StreamTarget.CorilloRtmpFallback(AppSettings.CorilloServer));
    }

    [Theory]
    [InlineData("rtmp://media.corillo.live/live")]
    [InlineData("rtmps://media.corillo.live/live")]              // 443: no es el nuestro
    [InlineData("rtmps://media.corillo.live:443/live")]
    [InlineData("rtmps://otro.corillo.live:1936/live")]
    [InlineData("rtmps://media.corillo.live:1936")]
    [InlineData("rtmps://live-api-s.facebook.com:443/rtmp")]
    [InlineData("")]
    [InlineData(null)]
    public void No_fallback_for_anything_else(string? server) => Assert.Null(StreamTarget.CorilloRtmpFallback(server));

    [Fact]
    public void Connection_test_measures_latency_to_the_RTMPS_port()
    {
        var plan = ConnectionTestPlan.For(Platforms.Get(Platforms.Corillo)!, AppSettings.CorilloServer, "secreto", 6000);
        Assert.Equal(("media.corillo.live", 1936), (plan.IngestHost, plan.IngestPort));
    }

    [Fact]
    public void Describe_shows_RTMPS_without_the_key()
    {
        var (srv, key) = StreamTarget.Build(AppSettings.CorilloServer, "tea", "abc123");
        string shown = StreamTarget.Describe(srv, "tea");
        Assert.Equal("rtmps://media.corillo.live:1936/live/tea", shown);
        Assert.DoesNotContain("abc123", shown);
        Assert.Equal("tea?secret=abc123", key);
    }
}
