using System.Text.Json;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>«Varias plataformas a la vez»: lista guardada, límites, claves, bitrate dinámico y qué hacer si uno se cae.</summary>
public class MultiDestinationsTests
{
    static ExtraDestination D(string p, string? server = null, string? channel = null) => new() { Platform = p, Server = server, Channel = channel };

    [Fact]
    public void Old_settings_without_the_list_have_no_extra_destinations()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("{\"Platform\":\"corillo\",\"Channel\":\"tea\"}")!.Normalize();
        Assert.Empty(s.ExtraDestinations);
    }

    [Fact]
    public void Null_list_from_json_normalizes_to_empty()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("{\"Platform\":\"corillo\",\"ExtraDestinations\":null}")!.Normalize();
        Assert.NotNull(s.ExtraDestinations);
        Assert.Empty(s.ExtraDestinations);
    }

    [Fact]
    public void At_most_two_extras_three_destinations_in_total()
    {
        var list = MultiDestinations.Normalize(new[] { D("twitch"), D("youtube"), D("kick"), D("facebook") }, "corillo");
        Assert.Equal(2, list.Count);
        Assert.Equal(3, MultiDestinations.MaxTotal);
        Assert.Equal(new[] { "twitch", "youtube" }, list.Select(d => d.Platform));
    }

    [Fact]
    public void The_main_platform_and_repeats_are_dropped_so_keys_never_collide()
    {
        var list = MultiDestinations.Normalize(new[] { D("corillo", channel: "tea"), D("twitch"), D("TWITCH"), null, D("nada") }, "corillo");
        Assert.Equal(new[] { "twitch" }, list.Select(d => d.Platform));
    }

    [Fact]
    public void Settings_normalize_drops_an_extra_that_became_the_main()
    {
        var s = new AppSettings { Platform = "twitch", ExtraDestinations = new() { D("twitch"), D("corillo", channel: "tea") } }.Normalize();
        Assert.Equal(new[] { "corillo" }, s.ExtraDestinations.Select(d => d.Platform));
    }

    [Fact]
    public void Addable_excludes_main_and_existing()
    {
        var ids = MultiDestinations.Addable("corillo", new[] { D("twitch") }).Select(p => p.Id).ToList();
        Assert.DoesNotContain("corillo", ids);
        Assert.DoesNotContain("twitch", ids);
        Assert.Contains("youtube", ids);
    }

    [Fact]
    public void Resolve_uses_the_same_server_rules_as_the_main()
    {
        Assert.Equal("rtmp://live.twitch.tv/app", MultiDestinations.Resolve(D("twitch", server: "rtmp://otro.example/app")).Server);
        var (cs, cc) = MultiDestinations.Resolve(D("corillo", channel: "/tea/"));
        Assert.Equal(AppSettings.CorilloServer, cs);
        Assert.Equal("tea", cc);
        // Corillo de pruebas (corillo.live) se respeta; otro servidor no.
        Assert.Equal("rtmps://media.corillo.live:1936/pruebas", MultiDestinations.Resolve(D("corillo", server: "rtmps://media.corillo.live:1936/pruebas", channel: "x")).Server);
        Assert.Equal(AppSettings.CorilloServer, MultiDestinations.Resolve(D("corillo", server: "rtmp://malo.example/live", channel: "x")).Server);
        Assert.Equal("", MultiDestinations.Resolve(D("twitch", channel: "no-va")).Channel);
    }

    [Fact]
    public void Corillo_extra_on_plain_rtmp_is_upgraded_to_rtmps()
    {
        var list = MultiDestinations.Normalize(new[] { D("corillo", server: "rtmp://media.corillo.live/live", channel: "tea") }, "twitch");
        Assert.StartsWith("rtmps://", list[0].Server);
    }

    [Fact]
    public void Missing_says_what_is_missing()
    {
        Assert.Equal("clave", MultiDestinations.Missing(D("twitch"), hasKey: false));
        Assert.Null(MultiDestinations.Missing(D("twitch"), hasKey: true));
        Assert.Equal("canal", MultiDestinations.Missing(D("corillo"), hasKey: true));
        Assert.Equal("servidor", MultiDestinations.Missing(D("custom", channel: "x"), hasKey: true));
        // Personalizado con canal puede ir sin clave (igual que la principal).
        Assert.Null(MultiDestinations.Missing(D("custom", server: "rtmp://mi.servidor/app", channel: "x"), hasKey: false));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void Dynamic_bitrate_only_with_a_single_destination(int n, bool allowed) =>
        Assert.Equal(allowed, MultiDestinations.DynamicBitrateAllowed(n));

    [Fact]
    public void Upload_adds_up_per_destination()
    {
        int one = MultiDestinations.UploadKbps(6000, 160, 1);
        int two = MultiDestinations.UploadKbps(6000, 160, 2);
        Assert.Equal(2 * one, two, tolerance: 1);
        Assert.InRange(two, 12300, 12800);
        Assert.Equal(MultiDestinations.UploadKbps(6000, 160, 1), MultiDestinations.UploadKbps(6000, 160, 0));
    }

    [Fact]
    public void Fits_upload_needs_margin_and_unknown_is_null()
    {
        Assert.True(MultiDestinations.FitsUpload(12000, 20000));
        Assert.False(MultiDestinations.FitsUpload(12000, 14000));
        Assert.Null(MultiDestinations.FitsUpload(12000, null));
        Assert.Null(MultiDestinations.FitsUpload(12000, 0));
    }

    [Fact]
    public void Stop_codes_decide_fallback_reattach_or_fail()
    {
        // No conectó por RTMPS de Corillo al arrancar → una vez por RTMP.
        Assert.Equal(ExtraStopAction.RtmpFallback, MultiDestinations.OnStopped(-2, everLive: false, rtmpFallbackAvailable: true));
        // Ya estuvo en vivo, o no es Corillo, o ya se usó el respaldo → se queda caído con Reintentar.
        Assert.Equal(ExtraStopAction.Fail, MultiDestinations.OnStopped(-2, everLive: true, rtmpFallbackAvailable: true));
        Assert.Equal(ExtraStopAction.Fail, MultiDestinations.OnStopped(-2, everLive: false, rtmpFallbackAvailable: false));
        // Falló el codificador compartido → se engancha al nuevo de la principal.
        Assert.Equal(ExtraStopAction.Reattach, MultiDestinations.OnStopped(-8, everLive: true, rtmpFallbackAvailable: false));
        Assert.Equal(ExtraStopAction.Fail, MultiDestinations.OnStopped(-3, everLive: false, rtmpFallbackAvailable: true));
        Assert.Equal(ExtraStopAction.Fail, MultiDestinations.OnStopped(-5, everLive: true, rtmpFallbackAvailable: false));
    }

    [Fact]
    public void Signals_move_the_state()
    {
        Assert.Equal(DestinationState.Live, MultiDestinations.OnSignal(DestinationState.Connecting, "start"));
        Assert.Equal(DestinationState.Reconnecting, MultiDestinations.OnSignal(DestinationState.Live, "reconnect"));
        Assert.Equal(DestinationState.Live, MultiDestinations.OnSignal(DestinationState.Reconnecting, "reconnect_success"));
        Assert.Equal(DestinationState.Off, MultiDestinations.OnSignal(DestinationState.Off, "reconnect"));
    }

    [Fact]
    public void Extra_destinations_never_carry_a_key_in_json()
    {
        var s = new AppSettings { Platform = "corillo", ExtraDestinations = new() { D("twitch") } }.Normalize();
        string json = JsonSerializer.Serialize(s.ExtraDestinations);
        Assert.DoesNotContain("key", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Extra_destinations_round_trip_through_json()
    {
        var s = new AppSettings { Platform = "corillo", Channel = "tea", ExtraDestinations = new() { D("twitch"), D("kick", server: "rtmps://k.example:443/app") } }.Normalize();
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!.Normalize();
        Assert.Equal(new[] { "twitch", "kick" }, back.ExtraDestinations.Select(d => d.Platform));
        Assert.Equal("rtmps://k.example:443/app", back.ExtraDestinations[1].Server);
    }
}
