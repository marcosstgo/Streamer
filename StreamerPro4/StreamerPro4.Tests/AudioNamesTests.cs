using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class AudioNamesTests
{
    [Theory]
    [InlineData("SteelSeries Sonar - Stream (SteelSeries Sonar Virtual Audio Device)", "SteelSeries Sonar - Stream")]
    [InlineData("MEG 342C OLED (NVIDIA High Definition Audio)", "MEG 342C OLED")]
    [InlineData("Speakers (Streamer X Main)", "Speakers (Streamer X Main)")]
    [InlineData("Default", "")]
    [InlineData(null, "")]
    [InlineData("Mezclador", "Mezclador")]
    public void SeReconoceElAparato(string? device, string expected) => Assert.Equal(expected, AudioNames.Short(device));

    [Fact]
    public void ElPredeterminadoSeConocePorSuId() => Assert.Equal("", AudioNames.Short("Predeterminado", "default"));
}
