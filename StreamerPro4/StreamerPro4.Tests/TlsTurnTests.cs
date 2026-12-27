using System.Diagnostics;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

public class TlsTurnTests
{
    static readonly Func<bool> Never = () => false;

    [Fact]
    public async Task Second_waits_until_first_releases()
    {
        var t = new TlsTurn(TimeSpan.FromSeconds(20));
        long a = t.Take(Never);
        var second = Task.Run(() => t.Take(Never));
        await Task.Delay(150);
        Assert.False(second.IsCompleted);
        t.Release(a);
        Assert.NotEqual(0, await second.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void A_stuck_holder_does_not_block_forever_and_its_late_release_is_ignored()
    {
        var t = new TlsTurn(TimeSpan.FromMilliseconds(200));
        long stuck = t.Take(Never);
        long b = t.Take(Never);
        Assert.NotEqual(0, b);
        t.Release(stuck);                    // tarde: el turno ya es de b
        var sw = Stopwatch.StartNew();
        t.Take(Never);
        Assert.True(sw.ElapsedMilliseconds >= 150, $"no esperó a b ({sw.ElapsedMilliseconds} ms)");
    }

    [Fact]
    public async Task When_the_holder_is_stuck_only_one_waiter_takes_over_at_a_time()
    {
        var t = new TlsTurn(TimeSpan.FromMilliseconds(400));
        t.Take(Never);                       // nunca lo suelta
        var at = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => { t.Take(Never); return Environment.TickCount64; })));
        Assert.True(Math.Abs(at[0] - at[1]) >= 300, $"las dos salieron casi juntas ({Math.Abs(at[0] - at[1])} ms)");
    }

    [Fact]
    public async Task Cancelled_wait_returns_zero_and_does_not_take_the_turn()
    {
        var t = new TlsTurn(TimeSpan.FromSeconds(20));
        long a = t.Take(Never);
        bool cancel = false;
        var w = Task.Run(() => t.Take(() => Volatile.Read(ref cancel)));
        Volatile.Write(ref cancel, true);
        Assert.Equal(0, await w.WaitAsync(TimeSpan.FromSeconds(10)));
        t.Release(a);
        Assert.NotEqual(0, t.Take(Never));
    }

    [Fact]
    public async Task Never_two_at_once()
    {
        var t = new TlsTurn(TimeSpan.FromSeconds(30));
        int inside = 0, max = 0;
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 50; i++)
            {
                long id = t.Take(Never);
                int n = Interlocked.Increment(ref inside);
                lock (t) max = Math.Max(max, n);
                Thread.Yield();
                Interlocked.Decrement(ref inside);
                t.Release(id);
            }
        })));
        Assert.Equal(1, max);
    }
}
