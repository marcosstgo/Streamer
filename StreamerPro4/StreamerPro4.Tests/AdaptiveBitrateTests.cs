using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class AdaptiveBitrateTests
{
    sealed record Run(List<(int T, int Kbps, double Queue)> Rows, int Dropped, int Changes);

    /// <summary>Una casa de mentira: lo que no cabe por la subida se queda en la cola; pasando de 2 s se bota, como libobs.</summary>
    static Run Simulate(AdaptiveBitrate a, int seconds, Func<int, double> limit)
    {
        var rows = new List<(int, int, double)>();
        double bits = 0; int dropped = 0, changes = 0;
        for (int t = 1; t <= seconds; t++)
        {
            double rate = a.Current + 160, cap = limit(t);
            double sent = Math.Min(cap, rate + bits);
            bits = bits + rate - sent;
            int lost = 0;
            if (bits / rate * 1000 > 2000) { bits = 0; lost = 50; }
            dropped += lost;
            double queue = bits / rate * 1000;
            if (a.Step(t, queue, sent, lost) != null) changes++;
            rows.Add((t, a.Current, queue));
        }
        return new(rows, dropped, changes);
    }

    [Fact]
    public void A_good_connection_never_changes_anything()
    {
        var a = new AdaptiveBitrate(6000, 160);
        var r = Simulate(a, 600, _ => 20000);
        Assert.Equal(0, r.Changes);
        Assert.False(a.Lowered);
    }

    [Fact]
    public void A_weak_connection_lowers_without_cuts_and_comes_back()
    {
        var a = new AdaptiveBitrate(4000, 160);
        var r = Simulate(a, 140, t => t is > 20 and <= 60 ? 1500 : 20000);
        Assert.Equal(0, r.Dropped);
        Assert.All(r.Rows.Where(x => x.T is > 30 and <= 60), x => Assert.True(x.Queue < 1000, $"{x}"));
        Assert.Equal(4000, r.Rows.Last().Kbps);
        Assert.True(r.Rows.First(x => x.T > 60 && x.Kbps == 4000).T <= 120);
    }

    [Fact]
    public void It_does_not_keep_poking_a_level_that_already_failed()
    {
        var a = new AdaptiveBitrate(4000, 160);
        var r = Simulate(a, 620, t => t > 20 ? 1500 : 20000);
        Assert.Equal(0, r.Dropped);
        Assert.True(r.Changes < 60, $"{r.Changes} cambios en 10 minutos");
    }

    [Fact]
    public void The_original_level_is_also_remembered_when_it_fails()
    {
        var a = new AdaptiveBitrate(4000, 160);
        var r = Simulate(a, 300, t => t > 20 ? (t <= 30 ? 2000 : 4100) : 20000);
        Assert.Equal(0, r.Dropped);
        // Con 4100 de subida los 4000 (y 160 de audio) no caben nunca: después de aprenderlo, se prueban de vez en cuando y no cada pocos segundos.
        int tries = r.Rows.Skip(1).Zip(r.Rows).Count(x => x.First.T > 100 && x.First.Kbps == 4000 && x.Second.Kbps < 4000);
        Assert.InRange(tries, 1, 7);
    }

    [Fact]
    public void Below_the_floor_it_stops_and_frames_are_dropped_as_always()
    {
        var a = new AdaptiveBitrate(4000, 160);
        var r = Simulate(a, 60, _ => 700);
        Assert.Equal(1000, a.Floor);
        Assert.Equal(1000, r.Rows.Last().Kbps);
        Assert.True(r.Dropped > 0);
        Assert.All(r.Rows, x => Assert.True(x.Queue <= 2000));
    }

    [Fact]
    public void A_dead_connection_goes_to_the_floor_not_below()
    {
        var a = new AdaptiveBitrate(3000, 160);
        a.Step(1, 900, 0, 0);
        Assert.Equal(a.Floor, a.Current);
        Assert.Null(a.Step(10, 1500, 0, 20));
    }

    [Theory]
    [InlineData(500, 500)]
    [InlineData(800, 500)]
    [InlineData(6000, 1500)]
    public void Floor(int kbps, int floor) => Assert.Equal(floor, new AdaptiveBitrate(kbps, 160).Floor);

    [Fact]
    public void An_interruption_restarts_the_calm_time()
    {
        var a = new AdaptiveBitrate(4000, 160);
        a.Step(1, 1000, 1500, 0);
        int low = a.Current;
        for (int t = 2; t < 9; t++) a.Step(t, 0, 1200, 0);
        a.Interrupted();
        for (int t = 9; t < 16; t++) Assert.Null(a.Step(t, 0, 1200, 0));
        Assert.Equal(low, a.Current);
    }
}
