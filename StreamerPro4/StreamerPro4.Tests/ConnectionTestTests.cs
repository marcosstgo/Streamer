using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>La recomendación de la prueba de conexión (docs/bitrate-dinamico.md, sección 4) con conexiones inventadas.</summary>
public class ConnectionAdvisorTests
{
    static readonly double?[] GoodRtt = { 20, 21, 19, 22, 20, 21, 20, 19, 22, 20 };

    static ConnectionReport Run(double[] up, double?[]? rtt = null, int current = 6000, int max = 6000, int sent = 0, int dropped = 0, double ceiling = 0) =>
        ConnectionAdvisor.Analyze(new ConnectionSamples { UploadKbps = up, RttMs = rtt ?? GoodRtt, FramesSent = sent, FramesDropped = dropped, ProbeCeilingKbps = ceiling },
            audioKbps: 160, platformMaxKbps: max, currentKbps: current);

    [Fact]
    public void Stable_fast_connection_keeps_the_platform_maximum()
    {
        var r = Run(new double[] { 3000, 20000, 20100, 19900, 20050, 19950, 20000, 20020, 19980 });
        Assert.Equal(ConnectionVerdict.Good, r.Verdict);
        Assert.Equal(0.25, r.Margin);
        Assert.Equal(6000, r.RecommendedKbps); // tope de la plataforma
        Assert.False(r.SuggestChange);
        Assert.Equal(ConnectionIssues.None, r.Issues);
    }

    [Fact]
    public void Stable_8_mbps_recommends_75_percent_minus_audio()
    {
        var r = Run(new double[] { 2000, 8000, 8000, 8000, 8000, 8000, 8000, 8000 }, max: 9000);
        // 8000 × 0.75 − 160 = 5840 → 5800
        Assert.Equal(5800, r.RecommendedKbps);
        Assert.Equal(ConnectionVerdict.Fair, r.Verdict); // 6000 actual es más de lo que aguanta
        Assert.True(r.Issues.HasFlag(ConnectionIssues.CurrentTooHigh));
        Assert.True(r.SuggestChange);
    }

    [Fact]
    public void First_sample_is_ignored_tcp_slow_start()
    {
        var a = Run(new double[] { 500, 8000, 8000, 8000, 8000 }, max: 9000);
        var b = Run(new double[] { 8000, 8000, 8000, 8000, 8000 }, max: 9000);
        Assert.Equal(b.RecommendedKbps, a.RecommendedKbps);
    }

    [Fact]
    public void Spiky_connection_uses_the_low_part_and_a_bigger_margin()
    {
        // Promedio ~7000 pero con bajones a 3000: se usa el percentil 20, no el promedio ni el pico.
        var up = new double[] { 1000, 10000, 3000, 9000, 3200, 10000, 8000, 3100, 9500, 9000, 3000, 10000 };
        var r = Run(up, max: 9000);
        Assert.True(r.Issues.HasFlag(ConnectionIssues.Unstable));
        Assert.Equal(0.30, r.Margin);
        Assert.True(r.StableKbps < 3600, $"estable {r.StableKbps}");
        Assert.Equal(10000, r.PeakKbps);
        Assert.True(r.RecommendedKbps <= 2400, $"recomendado {r.RecommendedKbps}");
        Assert.NotEqual(ConnectionVerdict.Good, r.Verdict);
    }

    [Fact]
    public void Connection_that_is_dropping_uses_the_end_of_the_test()
    {
        var up = new double[] { 9000, 9000, 9000, 8800, 7000, 6000, 4500, 4000, 3800, 3900 };
        var r = Run(up, max: 9000);
        Assert.True(r.Issues.HasFlag(ConnectionIssues.Dropping));
        Assert.True(r.StableKbps <= 4000, $"estable {r.StableKbps}");
        Assert.Equal(0.30, r.Margin);
        // ≤ 4000 × 0.7 − 160
        Assert.True(r.RecommendedKbps <= 2600, $"recomendado {r.RecommendedKbps}");
    }

    [Fact]
    public void Jitter_and_failed_connections_raise_the_margin()
    {
        var up = new double[] { 2000, 8000, 8000, 8000, 8000, 8000, 8000 };
        var jitter = Run(up, rtt: new double?[] { 20, 90, 25, 110, 30, 95, 20, 100 }, max: 9000);
        Assert.True(jitter.Issues.HasFlag(ConnectionIssues.Jitter));
        Assert.Equal(0.30, jitter.Margin);
        Assert.Equal(5400, jitter.RecommendedKbps); // 8000 × 0.7 − 160 = 5440

        var loss = Run(up, rtt: new double?[] { 20, null, 21, 20, 22, 20, 21, 20, 19, 20 }, max: 9000);
        Assert.True(loss.Issues.HasFlag(ConnectionIssues.Loss));
        Assert.Equal(0.1, loss.LossRatio, 3);
        Assert.Equal(0.30, loss.Margin);
    }

    [Fact]
    public void Slow_connection_is_bad_and_never_below_500()
    {
        var r = Run(new double[] { 500, 900, 950, 1000, 980, 900 });
        Assert.Equal(ConnectionVerdict.Bad, r.Verdict);
        Assert.True(r.Issues.HasFlag(ConnectionIssues.TooSlow));
        Assert.Equal(500, r.RecommendedKbps);
    }

    [Fact]
    public void Rtmp_probe_that_did_not_saturate_means_at_least_the_ceiling()
    {
        var up = new double[] { 4000, 8250, 8300, 8280, 8300, 8290, 8300 };
        var r = Run(up, ceiling: 8300, sent: 450, dropped: 0);
        Assert.True(r.AtLeast);
        Assert.Equal(6000, r.RecommendedKbps);
        Assert.Equal(ConnectionVerdict.Good, r.Verdict);
    }

    [Fact]
    public void Saturated_rtmp_probe_uses_what_was_sent_without_punishing_the_drops()
    {
        // Lo que midió el CI (run 50654497550) con la subida limitada a 2500: estable 2256, 304 de 451 cuadros perdidos.
        var up = new double[] { 3075, 2558, 2152, 2347, 2562, 2128, 2462, 2449, 2325, 2110, 2426, 2426, 2360, 2327, 2399 };
        var r = Run(up, ceiling: 8300, sent: 451, dropped: 304);
        Assert.False(r.AtLeast);
        Assert.True(r.Issues.HasFlag(ConnectionIssues.DroppedFrames));
        Assert.Equal(0.25, r.Margin); // la red es pareja: botar cuadros es por saturar la prueba
        Assert.Equal(ConnectionVerdict.Fair, r.Verdict); // 6000 es mucho; no «floja»
        Assert.InRange(r.RecommendedKbps, 1400, 1700); // ≈ 2256 × 0.75 − 160
    }

    [Fact]
    public void Saturated_probe_with_drop_cycles_uses_the_average()
    {
        // Run 50656387172, subida limitada a 2500: libobs bota y vacía la cola, lo enviado va en ciclos de ~4 s.
        var up = new double[] { 3465, 2449, 1426, 648, 3350, 2811, 1130, 1158, 3157, 2292, 1176, 903, 3452, 2246, 1455 };
        var r = Run(up, ceiling: 8300, sent: 452, dropped: 347);
        Assert.InRange(r.StableKbps, 1900, 2050); // el promedio, no el percentil 20 (~1150)
        Assert.False(r.Issues.HasFlag(ConnectionIssues.Unstable));
        Assert.Equal(0.25, r.Margin);
        Assert.InRange(r.RecommendedKbps, 1200, 1400);
    }

    [Fact]
    public void Huge_uplink_that_varies_is_still_good()
    {
        // Subida HTTP del runner: 450-1250 Mbps, variación 37 %; de sobra para cualquier plataforma.
        var r = Run(new double[] { 6392, 451789, 962557, 1251282 });
        Assert.Equal(ConnectionVerdict.Good, r.Verdict);
        Assert.False(r.Issues.HasFlag(ConnectionIssues.Unstable));
        Assert.Equal(6000, r.RecommendedKbps);
    }

    [Fact]
    public void Drops_below_the_ceiling_count_when_the_probe_was_not_saturated()
    {
        // Prueba que llegó al techo pero botó cuadros: eso sí es mala señal.
        var up = new double[] { 4000, 8250, 8300, 8280, 8300, 8290, 8300 };
        var r = Run(up, ceiling: 8300, sent: 450, dropped: 40);
        Assert.False(r.AtLeast);
        Assert.Equal(0.30, r.Margin);
        Assert.Equal(ConnectionVerdict.Bad, r.Verdict);
    }

    [Fact]
    public void Too_few_samples_gives_no_recommendation()
    {
        var r = Run(new double[] { 5000, 5000 });
        Assert.Equal(ConnectionVerdict.Unknown, r.Verdict);
        Assert.Equal(0, r.RecommendedKbps);
        Assert.True(r.Issues.HasFlag(ConnectionIssues.NoData));
    }

    [Fact]
    public void Suggests_raising_when_the_connection_has_room()
    {
        var r = Run(new double[] { 3000, 20000, 20000, 20000, 20000 }, current: 2500);
        Assert.Equal(6000, r.RecommendedKbps);
        Assert.True(r.SuggestChange);
        Assert.Equal(ConnectionVerdict.Good, r.Verdict);
    }

    [Fact]
    public void Percentile_interpolates()
    {
        Assert.Equal(2.0, ConnectionAdvisor.Percentile(new double[] { 3, 1, 2 }, 0.5));
        Assert.Equal(1.4, ConnectionAdvisor.Percentile(new double[] { 1, 2, 3 }, 0.2), 6);
    }
}

public class ConnectionPlanTests
{
    [Theory]
    [InlineData("live_123_abc", "live_123_abc?bandwidthtest=true")]
    [InlineData("live_123_abc?x=1", "live_123_abc?x=1&bandwidthtest=true")]
    [InlineData("live_123?bandwidthtest=true", "live_123?bandwidthtest=true")]
    [InlineData("live_123?bandwidthtest=false", "live_123?bandwidthtest=true")]
    [InlineData("live_123?BandwidthTest=0&x=1", "live_123?x=1&bandwidthtest=true")]
    [InlineData("live_123?x=nobandwidthtest=false", "live_123?x=nobandwidthtest=false&bandwidthtest=true")]
    [InlineData("", "")]
    public void Twitch_test_key(string key, string expected) => Assert.Equal(expected, ConnectionTestPlan.TwitchTestKey(key));

    [Fact]
    public void Only_twitch_uses_rtmp_and_corillo_never_publishes()
    {
        var tw = ConnectionTestPlan.For(Platforms.Get(Platforms.Twitch)!, "rtmp://live.twitch.tv/app", "live_1", 6000);
        Assert.Equal(UploadMethod.Rtmp, tw.Method);
        Assert.EndsWith("?bandwidthtest=true", tw.RtmpKey);
        Assert.Equal(8300, tw.CeilingKbps);

        var co = ConnectionTestPlan.For(Platforms.Get(Platforms.Corillo)!, AppSettings.CorilloServer, "secreto", 6000);
        Assert.Equal(UploadMethod.Http, co.Method);
        Assert.Null(co.RtmpKey);
        Assert.Equal(("media.corillo.live", 1936), (co.IngestHost, co.IngestPort));

        foreach (var id in new[] { Platforms.YouTube, Platforms.Kick, Platforms.Facebook })
            Assert.Equal(UploadMethod.Http, ConnectionTestPlan.For(Platforms.Get(id)!, Platforms.Get(id)!.Server, "k", 6000).Method);

        // Twitch sin clave: no hay prueba RTMP.
        Assert.Equal(UploadMethod.Http, ConnectionTestPlan.For(Platforms.Get(Platforms.Twitch)!, "rtmp://live.twitch.tv/app", "", 6000).Method);
    }

    [Theory]
    [InlineData("rtmp://media.corillo.live/live", "media.corillo.live", 1935)]
    [InlineData("rtmps://media.corillo.live:1936/live", "media.corillo.live", 1936)]
    [InlineData("rtmps://live-api-s.facebook.com:443/rtmp", "live-api-s.facebook.com", 443)]
    [InlineData("rtmps://x.global-contribute.live-video.net/app", "x.global-contribute.live-video.net", 443)]
    [InlineData("rtmp://host:1936/app", "host", 1936)]
    [InlineData("nada", "", 0)]
    public void Host_and_port(string server, string host, int port) => Assert.Equal((host, port), ConnectionTestPlan.HostPort(server));

    [Fact]
    public void Ceiling_is_bounded()
    {
        Assert.Equal(3000, ConnectionTestPlan.Ceiling(1000, 1000));
        Assert.Equal(10000, ConnectionTestPlan.Ceiling(9000, 9000));
        Assert.Equal(8300, ConnectionTestPlan.Ceiling(6000, 4000));
    }
}

public class NetProbeTests
{
    [Fact]
    public async Task Latency_probe_counts_successes_and_failures()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        _ = Task.Run(async () => { while (true) { try { (await l.AcceptSocketAsync()).Dispose(); } catch { return; } } });
        var ok = await LatencyProbe.RunAsync("127.0.0.1", port, count: 4, gapMs: 10);
        Assert.Equal(4, ok.Count);
        Assert.All(ok, r => Assert.True(r is >= 0 and < 1000));
        l.Stop();
        var bad = await LatencyProbe.RunAsync("127.0.0.1", port, count: 3, gapMs: 10, timeoutMs: 500);
        Assert.All(bad, r => Assert.Null(r));
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(800)]
    public async Task Throttled_proxy_limits_upload(double kbps)
    {
        // Se mide con reloj: en una máquina ocupada puede salir baja, y entonces se repite. Pasarse del límite es falla siempre.
        double measured = 0;
        for (int i = 0; i < 3 && measured < kbps * 0.8; i++)
        {
            measured = await MeasureThrottled(kbps);
            Assert.True(measured <= kbps * 1.3, $"pasó del límite: {measured:0} de {kbps:0} kbps");
        }
        Assert.InRange(measured, kbps * 0.8, kbps * 1.3);
    }

    static async Task<double> MeasureThrottled(double kbps)
    {
        // Servidor que se traga todo.
        var sink = new TcpListener(IPAddress.Loopback, 0);
        sink.Start();
        int sinkPort = ((IPEndPoint)sink.LocalEndpoint).Port;
        _ = Task.Run(async () =>
        {
            using var s = await sink.AcceptSocketAsync();
            var b = new byte[65536];
            while (await s.ReceiveAsync(b, SocketFlags.None) > 0) { }
        });
        using var proxy = new ThrottledProxy("127.0.0.1", sinkPort) { LimitKbps = kbps };
        using var c = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await c.ConnectAsync(IPAddress.Loopback, proxy.Port);
        var data = new byte[8192];
        var sw = Stopwatch.StartNew();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try { while (true) await c.SendAsync(data, SocketFlags.None, cts.Token); } catch (OperationCanceledException) { }
        // Lo que pasó por el proxy (no lo que quedó en los búferes del cliente).
        double measured = proxy.BytesUp * 8 / 1000.0 / sw.Elapsed.TotalSeconds;
        sink.Stop();
        return measured;
    }
}
