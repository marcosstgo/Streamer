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

    [Fact]
    public void El_aparato_abierto_sale_del_registro_de_OBS()
    {
        Assert.Equal(("SteelSeries Sonar - Microphone (SteelSeries Sonar Virtual Audio Device)", "Micrófono [7fdb57]"),
            AudioNames.Opened("WASAPI: Device 'SteelSeries Sonar - Microphone (SteelSeries Sonar Virtual Audio Device)' [48000 Hz] initialized (source: Micrófono [7fdb57])"));
        Assert.Equal(("Ana's Mic", "a (b)"), AudioNames.Opened("WASAPI: Device 'Ana's Mic' [48000 Hz] initialized (source: a (b))"));
    }

    [Theory]
    [InlineData("WASAPI: Device 'X' Terminated")]
    [InlineData("WASAPI: Device '")]
    [InlineData("WASAPI: Device ' Hz] initialized (source: x)")]
    [InlineData("WASAPI: Device 'X' [48000 Hz] initialized (source: cortada")]
    [InlineData("WASAPI: Device '' [48000 Hz] initialized (source: x)")]
    [InlineData("otra cosa")]
    public void Otras_lineas_no_dicen_nada(string line) => Assert.Null(AudioNames.Opened(line));

    [Theory]
    [InlineData("Device 'Mic (USB)' invalidated.  Retrying (source: Micrófono [7fdb57])", "Micrófono [7fdb57]")]
    [InlineData("WASAPI: Device 'Mic' failed to start (source: a (b))", "a (b)")]
    [InlineData("WASAPI: Device 'Mic' Terminated", null)] // no dice de quién: otra fuente puede seguir con ese aparato
    [InlineData("WASAPI: Device 'Mic' [48000 Hz] initialized (source: a)", null)]
    public void Se_sabe_que_fuente_perdio_su_aparato(string line, string? source) => Assert.Equal(source, AudioNames.Lost(line));
}
