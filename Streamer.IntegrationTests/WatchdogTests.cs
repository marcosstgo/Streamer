using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Streamer.Core;
using Streamer.Engine;
using Streamer.IntegrationTests.Infra;
using Xunit;
using Xunit.Abstractions;

namespace Streamer.IntegrationTests
{
    /// <summary>Source that freezes (keeps the connection open and stops sending): the watchdog has to restart FFmpeg.</summary>
    [Collection("Transmision")]
    public sealed class WatchdogTests
    {
        private readonly IntegrationFixture _fx;
        private readonly ITestOutputHelper _out;
        public WatchdogTests(IntegrationFixture fx, ITestOutputHelper output) { _fx = fx; _out = output; }

        [Fact]
        [Trait("Destino", "local")]
        public async Task Fuente_que_se_congela_el_watchdog_reinicia_y_el_stream_vuelve()
        {
            const string caso = "congelada";
            using var server = new StallingHttpServer(await File.ReadAllBytesAsync(_fx.Clips.FuenteTs), stallFraction: 0.4);
            var log = new SessionLog(_fx, caso, _out);
            var history = new ConcurrentQueue<string>();

            var args = new List<string> { "-hide_banner", "-re", "-i", server.Url };
            args.AddRange(FfmpegArgs.BuildEncodingArguments(_fx.Target.PublishUrl(caso), "ultrafast", "1500k", "128k", "640x360", "30",
                forceYuv: true, isFolderMode: false));

            var session = new SingleSourceSession(new SingleSourceOptions
            {
                FfmpegPath = _fx.FfmpegPath,
                Args = args,
                Kind = SingleSourceKind.Online,
                ShouldLoop = () => false,
                ReconnectDelaysMs = new[] { 1000, 2000 },
                Watchdog = new ProgressWatchdog(stallSeconds: 6, cooldownSeconds: 10)
            });
            session.History += s => { history.Enqueue(s); log.Write("hist: " + s); };
            session.Output += s => { if (!FfmpegErrors.IsProgressLine(s)) log.Write("ffmpeg: " + s); };
            session.ErrorDialog += (t, s) => log.Write($"DIÁLOGO {t}: {s}");

            using var cts = new CancellationTokenSource();
            var runTask = Task.Run(() => session.RunAsync(cts.Token));
            try
            {
                Assert.True(await Wait.UntilAsync(async () => (await _fx.Target.CheckAsync(caso)).Ready, TimeSpan.FromSeconds(30), 1000), "no publicó");
                log.Write("publicado; la fuente se congela a los ~8 s");

                // 8 s of media + 6 s stall + margin
                Assert.True(await Wait.UntilAsync(() => server.Connections >= 2, TimeSpan.FromSeconds(45)),
                    "el watchdog no reinició FFmpeg con la fuente congelada");
                Assert.Contains(history, h => h.Contains("Watchdog"));

                Assert.True(await Wait.UntilAsync(async () => (await _fx.Target.CheckAsync(caso)).Ready, TimeSpan.FromSeconds(30), 1000),
                    "el stream no volvió después del reinicio del watchdog");
            }
            finally
            {
                cts.Cancel();
                await Task.WhenAny(runTask, Task.Delay(15000));
            }
        }
    }

    /// <summary>
    /// Minimal HTTP server: the first connection gets the first part of the file and then nothing (socket left open);
    /// later connections get the whole file.
    /// </summary>
    internal sealed class StallingHttpServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly byte[] _data;
        private readonly double _stallFraction;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<TcpClient> _clients = new();
        private int _connections;

        public string Url { get; }
        public int Connections => Volatile.Read(ref _connections);

        public StallingHttpServer(byte[] data, double stallFraction)
        {
            _data = data;
            _stallFraction = stallFraction;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/fuente.ts";
            _ = AcceptLoop();
        }

        private async Task AcceptLoop()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    lock (_clients) _clients.Add(client);
                    int n = Interlocked.Increment(ref _connections);
                    _ = Serve(client, stall: n == 1);
                }
            }
            catch { }
        }

        private async Task Serve(TcpClient client, bool stall)
        {
            try
            {
                var s = client.GetStream();
                var buf = new byte[4096];
                var req = new StringBuilder();
                while (!req.ToString().Contains("\r\n\r\n"))
                {
                    int r = await s.ReadAsync(buf, 0, buf.Length, _cts.Token);
                    if (r == 0) return;
                    req.Append(Encoding.ASCII.GetString(buf, 0, r));
                }
                var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n");
                await s.WriteAsync(header, 0, header.Length, _cts.Token);
                int len = stall ? (int)(_data.Length * _stallFraction) : _data.Length;
                await s.WriteAsync(_data, 0, len, _cts.Token);
                await s.FlushAsync(_cts.Token);
                if (stall)
                {
                    await Task.Delay(Timeout.Infinite, _cts.Token); // frozen: connection open, nothing more
                }
                client.Close();
            }
            catch { }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            lock (_clients) foreach (var c in _clients) { try { c.Close(); } catch { } }
        }
    }
}
