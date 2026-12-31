using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;


/// <summary>Contra un Corillo de mentira en esta PC, con el formato acordado con el servidor.</summary>
public class ChatCorilloTests
{
    sealed class Fake : IDisposable
    {
        readonly HttpListener _l = new();
        public Uri Url { get; }
        public int Connections;
        public string Path = "";
        public Fake(Func<int, WebSocket, Task> script)
        {
            var free = new TcpListener(IPAddress.Loopback, 0); free.Start();
            int port = ((IPEndPoint)free.LocalEndpoint).Port; free.Stop();
            _l.Prefixes.Add($"http://127.0.0.1:{port}/"); _l.Start();
            Url = new Uri($"ws://127.0.0.1:{port}/chat-api/ver/");
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    HttpListenerContext c;
                    try { c = await _l.GetContextAsync(); } catch { return; }
                    Path = c.Request.Url!.AbsolutePath;
                    int n = Interlocked.Increment(ref Connections);
                    _ = Task.Run(async () => { try { using var ws = (await c.AcceptWebSocketAsync(null)).WebSocket; await script(n, ws); } catch { } });
                }
            });
        }
        public static Task Send(WebSocket ws, string s, bool end = true) => ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, end, default);
        public void Dispose() => _l.Close();
    }

    const string Hello = """{"type":"hello","channel":"c","readonly":true}""";
    static string Say(string id, string text, string extra = "") => $$"""{"type":"message","id":"{{id}}","user":"Ana","text":"{{text}}","ts":1798673358.147,"bot":false{{extra}}}""";
    static async Task Wait(Func<bool> ok, string what)
    {
        for (int i = 0; i < 500 && !ok(); i++) await Task.Delay(10);
        Assert.True(ok(), what);
    }
    static CorilloReader Make(Fake f, ChatFeed feed) => new("c", feed, f.Url) { Quiet = TimeSpan.FromMilliseconds(400), FirstRetry = TimeSpan.FromMilliseconds(20) };

    [Fact]
    public async Task ReadsHistoryDeletesAndSurvivesGarbage()
    {
        using var f = new Fake(async (_, ws) =>
        {
            await Fake.Send(ws, Hello);
            foreach (var s in new[] { Say("1", "hola", ",\"badge\":\"streamer\""), Say("1", "hola"), "{mal", "[]", "7", """{"type":5}""", """{"type":"message","user":null,"text":3}""",
                """{"type":"message","id":"b","user":"CORILLO BOT","text":"soy el bot","ts":1,"bot":true}""", Say("2", "se borra"), """{"type":"delete","id":"2"}""" }) await Fake.Send(ws, s);
            var last = Say("3", "en dos partes"); await Fake.Send(ws, last[..40], false); await Fake.Send(ws, last[40..]);
            while (true) { await Task.Delay(100); await Fake.Send(ws, """{"type":"ping","ts":1}"""); }
        });
        var feed = new ChatFeed(new ChatFilter());
        using var stop = new CancellationTokenSource(); var reader = Make(f, feed); var run = reader.RunAsync(stop.Token);
        await Wait(() => feed.Snapshot().Any(m => m.Id == "3"), "llegó el último");
        Assert.Equal(["hola", "en dos partes"], feed.Snapshot().Select(m => m.Text));
        Assert.Equal((2026, "/chat-api/ver/c"), (feed.Snapshot()[0].AtUtc.Year, f.Path));
        await Task.Delay(900);
        Assert.Equal((1, ChatState.Live), (f.Connections, reader.State));
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Theory] [InlineData("corta")] [InlineData("muda")] [InlineData("gigante")]
    public async Task ComesBackWithoutRepeating(string how)
    {
        using var f = new Fake(async (n, ws) =>
        {
            await Fake.Send(ws, Hello); await Fake.Send(ws, Say("1", "primero")); await Fake.Send(ws, Say("1", "primero"));
            if (n == 1) await Fake.Send(ws, Say("x", "borrado durante el corte"));
            if (n > 1) { await Fake.Send(ws, Say("2", "segundo")); while (true) { await Task.Delay(100); await Fake.Send(ws, """{"type":"ping"}"""); } }
            if (how == "gigante") await Fake.Send(ws, new string('x', 50000));
            if (how != "corta") await Task.Delay(3000);
        });
        var feed = new ChatFeed(new ChatFilter());
        using var stop = new CancellationTokenSource(); var reader = Make(f, feed); var run = reader.RunAsync(stop.Token);
        await Wait(() => feed.Snapshot().Any(m => m.Id == "2") && reader.State == ChatState.Live, "volvió");
        Assert.Equal(["primero", "segundo"], feed.Snapshot().Select(m => m.Text));
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task OutageEmptiesTheScreenAndSecondHelloDoesNot()
    {
        var drop = new TaskCompletionSource();
        using var f = new Fake(async (n, ws) =>
        {
            if (n > 1) { await Task.Delay(3000); return; }   // vuelve a contestar, pero no se presenta
            await Fake.Send(ws, Hello); await Fake.Send(ws, Say("1", "uno")); await Fake.Send(ws, Hello); await Fake.Send(ws, Say("2", "dos"));
            await drop.Task;
        });
        var feed = new ChatFeed(new ChatFilter());
        using var stop = new CancellationTokenSource(); var reader = new CorilloReader("c", feed, f.Url) { FirstRetry = TimeSpan.FromMilliseconds(20) }; var run = reader.RunAsync(stop.Token);
        await Wait(() => feed.Snapshot().Count == 2, "siguen los dos");
        drop.SetResult();
        await Wait(() => feed.Snapshot().Count == 0 && reader.State == ChatState.Retrying, "se vació al cortarse");
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task WithoutHelloItLeavesAndRetries()
    {
        using var f = new Fake(async (_, ws) => { while (true) { await Task.Delay(50); await Fake.Send(ws, """{"type":"ping"}"""); } });
        var reader = new CorilloReader("c", new ChatFeed(new ChatFilter()), f.Url) { OpenWait = TimeSpan.FromMilliseconds(400), FirstRetry = TimeSpan.FromMilliseconds(20) };
        using var stop = new CancellationTokenSource(); var run = reader.RunAsync(stop.Token);
        await Wait(() => f.Connections >= 2, "volvió a intentar");
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ChatState.Stopped, reader.State);
    }

    [Theory] [InlineData("marcos", true)] [InlineData("marcos_v", true)] [InlineData("Marcos", false)] [InlineData("a/b", false)] [InlineData("a\n", false)] [InlineData("", false)]
    public void Channel(string s, bool ok) => Assert.Equal(ok, CorilloReader.IsChannel(s));
}
