using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>
/// Beta 6: corillo.live muestra la clave como «canal?secret=clave» (el formato de OBS). Si se pega así en Streamer Pro,
/// antes salía «tea?secret=tea%3Fsecret%3D…» y el servidor contestaba 401 (le pasó a TEA el 19-dic).
/// </summary>
public class PastedKeyTests
{
    [Theory]
    [InlineData("tea?secret=abc123", "tea", "abc123")]
    [InlineData("  tea?secret=abc123  ", "tea", "abc123")]
    [InlineData("rtmp://media.corillo.live/live/tea?secret=abc123", "tea", "abc123")]
    [InlineData("rtmp://media.corillo.live/live/tea/?secret=abc123", "tea", "abc123")]
    [InlineData("?secret=abc123", "", "abc123")]
    [InlineData("secret=abc123", "", "abc123")]
    [InlineData("tea?SECRET=abc123", "tea", "abc123")]
    [InlineData("tea?secret=abc%2B1", "tea", "abc+1")]
    [InlineData("tea?secret=abc123&otra=1", "tea", "abc123")]
    [InlineData("abc123", "", "abc123")]
    [InlineData("live_123456_twitch", "", "live_123456_twitch")]
    [InlineData("", "", "")]
    public void Splits_what_is_pasted(string pasted, string channel, string key)
    {
        Assert.Equal((channel, key), StreamTarget.SplitPasted(pasted));
    }

    [Fact]
    public void Long_key_with_channel_set_is_not_doubled()
    {
        var (_, key) = StreamTarget.Build("rtmp://media.corillo.live/live", "tea", "tea?secret=abc123");
        Assert.Equal("tea?secret=abc123", key);
    }

    [Fact]
    public void Key_with_secret_on_a_platform_without_channel_is_untouched()
    {
        // Codex (PR #4): una clave de Twitch/YouTube/Kick que traiga «secret=» no se puede recortar.
        Assert.Equal(("rtmp://live.twitch.tv/app", "live_1?secret=abc"), StreamTarget.Build("rtmp://live.twitch.tv/app", "", "live_1?secret=abc"));
        Assert.Equal(("rtmp://live.twitch.tv/app", "secret=abc"), StreamTarget.Build("rtmp://live.twitch.tv/app", "", "secret=abc"));
    }

    [Fact]
    public void Short_key_still_works_as_before()
    {
        var (_, key) = StreamTarget.Build("rtmp://media.corillo.live/live", "tea", "abc123");
        Assert.Equal("tea?secret=abc123", key);
    }

    [Fact]
    public void Twitch_key_is_untouched()
    {
        Assert.Equal(("rtmp://live.twitch.tv/app", "live_123"), StreamTarget.Build("rtmp://live.twitch.tv/app", "", "live_123"));
    }
}
