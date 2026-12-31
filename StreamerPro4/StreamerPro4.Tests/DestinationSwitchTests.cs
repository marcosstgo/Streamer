using System.Text.Json;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class DestinationSwitchTests
{
    static AppSettings S(bool main, params (string Id, bool On)[] extras) => new AppSettings
    {
        Platform = Platforms.Corillo, Channel = "canal", PlatformEnabled = main,
        ExtraDestinations = extras.Select(e => new ExtraDestination { Platform = e.Id, Enabled = e.On }).ToList(),
    }.Normalize();

    static string Plan(AppSettings s) => MultiDestinations.Live(s) is { } p ? string.Join("+", p.Extras.Select(e => e.Platform).Prepend(p.Main.Platform)) : "nada";

    [Fact]
    public void SoloSaleLoPrendido()
    {
        Assert.Equal("corillo+twitch", Plan(S(true, ("twitch", true))));
        Assert.Equal("twitch", Plan(S(false, ("twitch", true))));
        Assert.Equal("corillo", Plan(S(true, ("twitch", false))));
        Assert.Equal("youtube", Plan(S(false, ("twitch", false), ("youtube", true))));
        Assert.Equal("twitch+youtube", Plan(S(false, ("twitch", true), ("youtube", true))));
        Assert.Equal("nada", Plan(S(false, ("twitch", false))));
        Assert.Equal("nada", Plan(S(false))); // quitar la otra no vuelve a prender la de arriba
    }

    [Fact]
    public void LaQueSubeAPrincipalLlevaSuServidorYNoElCanalDeCorillo()
    {
        var (server, channel) = Platforms.Resolve(MultiDestinations.Live(S(false, ("twitch", true)))!.Value.Main);
        Assert.Contains("twitch.tv", server);
        Assert.Equal("", channel);
    }

    [Fact]
    public void AjustesViejosQuedanPrendidosYElSwitchSeGuarda()
    {
        var old = JsonSerializer.Deserialize<AppSettings>("{\"Platform\":\"corillo\",\"ExtraDestinations\":[{\"Platform\":\"twitch\"}]}")!.Normalize();
        Assert.True(old.PlatformEnabled && old.VerticalEnabled && old.ExtraDestinations[0].Enabled);
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(S(false, ("twitch", false))))!.Normalize();
        Assert.False(back.PlatformEnabled || back.ExtraDestinations[0].Enabled);
    }

    [Fact]
    public void VerticalApagadoNoTransmitePeroSeGraba()
    {
        var s = new AppSettings { VerticalEnabled = false, RecordWhat = Recording.Vertical }.Normalize();
        Assert.False(Recording.StreamsVertical(s, OutputFormat.Both));
        Assert.True(Recording.Plan(s, OutputFormat.Both, live: false, recordButton: true).RecordVertical);
    }
}
