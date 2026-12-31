using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class SignalWatchTests
{
    static int Feed(SignalWatch w, float c, int seconds, ref double now)
    {
        int notices = 0;
        for (int i = 0; i < seconds; i++) if (w.Add(c, false, now++)) notices++;
        return notices;
    }

    [Theory]
    [InlineData(0f, SignalLevel.Excellent)]
    [InlineData(0.2f, SignalLevel.Good)]
    [InlineData(0.5f, SignalLevel.Mediocre)]
    [InlineData(0.9f, SignalLevel.Bad)]
    [InlineData(5f, SignalLevel.Bad)]
    public void Los_mismos_niveles_que_OBS(float congestion, SignalLevel level)
    {
        var w = new SignalWatch(); double now = 0;
        Feed(w, congestion, 1, ref now);
        Assert.Equal(level, w.Level); // la primera medida se ve enseguida
        Feed(w, congestion, 10, ref now);
        Assert.Equal(level, w.Level);
    }

    [Fact]
    public void Un_brinco_suelto_no_la_pone_mala()
    {
        var w = new SignalWatch(); double now = 0;
        Feed(w, 0, 6, ref now);
        Assert.Equal(0, Feed(w, 1, 1, ref now) + Feed(w, 0, 10, ref now));
        Assert.Equal(SignalLevel.Excellent, w.Level);
    }

    [Fact]
    public void Avisa_una_vez_por_minuto_y_vuelve()
    {
        var w = new SignalWatch(); double now = 0;
        Feed(w, 0, 5, ref now);
        Assert.Equal(1, Feed(w, 1, 30, ref now));
        Assert.Equal(0, Feed(w, 0, 10, ref now));
        Assert.Equal(SignalLevel.Excellent, w.Level);
        Assert.Equal(0, Feed(w, 1, 10, ref now)); // todavía no ha pasado un minuto
        Feed(w, 0, 40, ref now);
        Assert.Equal(1, Feed(w, 1, 10, ref now));
    }

    [Fact]
    public void Reconectando_se_ve_y_al_volver_empieza_de_cero()
    {
        var w = new SignalWatch(); double now = 0;
        Feed(w, 1, 5, ref now);
        Assert.False(w.Add(1, true, now++));
        Assert.Equal(SignalLevel.Disconnected, w.Level);
        w.Add(0, false, now);
        Assert.Equal(SignalLevel.Excellent, w.Level);
    }
}
