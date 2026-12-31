using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;


public class ChatIrcTests
{
    [Theory]
    [InlineData("ibai", "ibai")]
    [InlineData(" @Ibai ", "ibai")]
    [InlineData("https://www.twitch.tv/Ibai?x=1", "ibai")]
    [InlineData("twitch.tv/ibai/videos", "ibai")]
    [InlineData("", null)]
    [InlineData("dos palabras", null)]
    [InlineData("a\r\nJOIN #otro", null)]
    [InlineData("a\n", "a")]
    [InlineData("https://youtube.com/ibai", null)]
    public void Channel(string typed, string? expected) => Assert.Equal(expected, TwitchIrc.Channel(typed));

    static ChatMessage Msg(string line) => TwitchIrc.Message(TwitchIrc.Parse(line)!)!;

    [Fact]
    public void ReadsMessage()
    {
        var m = Msg("@color=#FF0000;display-name=Ana\\sP;id=x1;tmi-sent-ts=1700000000000;user-id=9 :ana!ana@ana.tmi.twitch.tv PRIVMSG #c :hola : mundo");
        Assert.Equal(("x1", "9", "Ana P", "hola : mundo", "#FF0000"), (m.Id, m.UserId, m.User, m.Text, m.Color));
        Assert.Equal(2023, m.AtUtc.Year);
    }

    [Fact]
    public void EmotesCountWholeEmojiAndSkipMe()
    {
        var m = Msg("@emotes=25:3-7 :a!a PRIVMSG #c :\u0001ACTION 🔥🔥 Kappa ya\u0001");
        Assert.Equal("🔥🔥 Kappa ya", m.Text);
        var e = Assert.Single(m.Emotes);
        Assert.Equal("Kappa", m.Text.Substring(e.Start, e.Length));
    }

    [Theory]
    [InlineData("25:0-99")] [InlineData("25:5-2")] [InlineData("..:0-1")] [InlineData("25:")] [InlineData(":0-1")] [InlineData("25:a-b")]
    public void BadEmotesAreIgnored(string tag) => Assert.Empty(Msg($"@emotes={tag} :a!a PRIVMSG #c :hola").Emotes);

    [Theory]
    [InlineData("")] [InlineData("@")] [InlineData("@a=b")] [InlineData(":solo")] [InlineData("   ")] [InlineData("@a=b :x ")]
    public void BrokenLinesDoNotFail(string line) { var l = TwitchIrc.Parse(line); if (l != null) Assert.Null(TwitchIrc.Message(l)); }
}

public class ChatFilterTests
{
    static ChatMessage M(string text, string user = "ana", string id = "1", string uid = "u") => new("twitch", id, uid, user, text, "", DateTime.UtcNow, []);

    [Theory]
    [InlineData("hola a todos", true)]
    [InlineData("P4LÁBRAAA", false)]
    [InlineData("eso es palabra, ok", false)]
    [InlineData("palabrería", true)]
    [InlineData("entra a bit.ly/x", false)]
    [InlineData("https://x.y", false)]
    [InlineData("GG.vamos", true)]
    [InlineData("!discord", false)]
    [InlineData("  ", false)]
    public void Allows(string text, bool ok) => Assert.Equal(ok, new ChatFilter(["palabra"]).Allows(M(text)));

    [Fact]
    public void BadNameAndBotsAreHidden()
    {
        var f = new ChatFilter(["palabra"]);
        Assert.False(f.Allows(M("hola", "xx_palabra_xx")));
        Assert.False(f.Allows(M("hola", "Nightbot")));
        Assert.False(f.Allows(M("hola", "Night\u200Bbot")));
    }

    [Fact]
    public void CleanKeepsLengthAndEmoji()
    {
        var bad = "a\u202Eb" + new string('\u0301', 20) + "👨‍👩‍👧";
        var clean = ChatFilter.Clean(bad);
        Assert.Equal(bad.Length, clean.Length);
        Assert.DoesNotContain('\u202E', clean);
        Assert.Equal(2, clean.Count(c => c == '\u0301'));
        Assert.EndsWith("👨‍👩‍👧", clean);
        Assert.Equal("kek      ", ChatFilter.Clean("kek \u034F\u200B\U000E0000 "));
    }

    [Theory]
    [InlineData("ht\u200Btps://ejemplo.invalid")] [InlineData("pala\u200Bbra")] [InlineData("pa\u061Clabra")] [InlineData("pal\U000E0000abra")]
    [InlineData("\u200B")] [InlineData("\u3164\u2800")] [InlineData("\u200B!orden")] [InlineData("pala\u3164bra")] [InlineData("pala\u0001bra")] [InlineData("ejem\u3164plo.com")]
    public void InvisibleTricksDoNotPass(string text) => Assert.False(new ChatFeed(new ChatFilter(["palabra"])).Add(M(text)));

    [Fact]
    public void LoneSurrogateAndFlagsAreSafe()
    {
        var f = new ChatFeed(new ChatFilter(["palabra"]));
        Assert.True(f.Add(M("hola \uD800 ya")));
        Assert.Equal("hola   ya", f.Snapshot()[0].Text);
        const string scotland = "🏴\U000E0067\U000E0062\U000E0073\U000E0063\U000E0074\U000E007F";
        Assert.Equal(scotland, ChatFilter.Clean(scotland));
    }

    [Fact]
    public void HugeChatIsCheap()
    {
        var f = new ChatFeed(new ChatFilter(["palabra", "otra"]));
        var line = "@badge-info=subscriber/79;badges=subscriber/78;color=#00FF7F;display-name=Ana;emotes=25:0-4;id=ID;tmi-sent-ts=1700000000000;user-id=9 :ana!ana@ana PRIVMSG #c :Kappa qué buena jugada mano, vamos a darle otra vuelta 🔥🔥";
        var evil = string.Concat(Enumerable.Repeat("a-", 8000));
        var t = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20000; i++) f.Add(TwitchIrc.Message(TwitchIrc.Parse(line.Replace("ID", "" + i))!)!);
        double each = t.Elapsed.TotalMicroseconds / 20000; t.Restart();
        f.Add(M(evil));
        Console.WriteLine($"MEDIDA {each:0.0} us por mensaje; el malicioso {t.Elapsed.TotalMilliseconds:0.0} ms");
        Assert.True(each < 200 && t.ElapsedMilliseconds < 200);
    }

    [Fact]
    public void FeedIsBoundedAndDeletes()
    {
        var f = new ChatFeed(new ChatFilter(), 3);
        for (int i = 0; i < 10; i++) f.Add(M("m" + i, id: "" + i, uid: i % 2 == 0 ? "par" : "non"));
        Assert.Equal(["m7", "m8", "m9"], f.Snapshot().Select(m => m.Text));
        Assert.False(f.Add(M("otra vez", id: "9")));
        long v = f.Version;
        f.Delete("corillo", "9"); Assert.Equal(v, f.Version);
        f.Delete("twitch", "9"); f.DeleteUser("twitch", "non");
        Assert.Equal(["m8"], f.Snapshot().Select(m => m.Text));
        f.Clear("twitch"); Assert.Empty(f.Snapshot());
    }
}

/// <summary>Contra un Twitch de mentira en esta PC: cortes, silencio, canal que no existe.</summary>
public class ChatReaderTests
{
    sealed class Fake : IDisposable
    {
        readonly TcpListener _l = new(IPAddress.Loopback, 0);
        public int Connections;
        public readonly ConcurrentQueue<string> Got = new();
        public Fake(Func<int, StreamWriter, StreamReader, Task> script)
        {
            _l.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await _l.AcceptTcpClientAsync(); } catch { return; }
                    int n = Interlocked.Increment(ref Connections);
                    _ = Task.Run(async () =>
                    {
                        using (c)
                            try
                            {
                                var w = new StreamWriter(c.GetStream(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\r\n" };
                                await script(n, w, new StreamReader(c.GetStream()));
                            }
                            catch (IOException) { }
                    });
                }
            });
        }
        public async Task<Stream> Connect(CancellationToken ct)
        {
            var c = new TcpClient();
            await c.ConnectAsync((IPEndPoint)_l.LocalEndpoint, ct);
            return c.GetStream();
        }
        public async Task<string?> Until(StreamReader r, string what)
        {
            while (await r.ReadLineAsync() is { } l) { Got.Enqueue(l); if (l.StartsWith(what)) return l; }
            return null;
        }
        public void Dispose() => _l.Stop();
    }

    const string Room = "@room-id=1 :tmi.twitch.tv ROOMSTATE #c";
    static string Say(string id, string text, string uid = "7") => $"@id={id};user-id={uid};display-name=Ana :ana!ana PRIVMSG #c :{text}";
    static async Task Wait(Func<bool> ok, string what)
    {
        for (int i = 0; i < 500 && !ok(); i++) await Task.Delay(10);
        Assert.True(ok(), what);
    }
    static TwitchReader Make(Fake f, ChatFeed feed) => new("c", feed, f.Connect)
        { Quiet = TimeSpan.FromMilliseconds(250), JoinWait = TimeSpan.FromMilliseconds(400), FirstRetry = TimeSpan.FromMilliseconds(20) };

    [Fact]
    public async Task ReadsAnswersPingAndDeletes()
    {
        Fake f = null!;
        f = new Fake(async (_, w, r) =>
        {
            await f.Until(r, "JOIN"); await w.WriteLineAsync(Room);
            // Un emoji partido en dos envíos debe llegar entero.
            var bytes = Encoding.UTF8.GetBytes(Say("1", "hola 🔥") + "\r\n" + Say("2", "feo", "8") + "\r\n" + Say("3", "borrado") + "\r\n");
            int cut = Array.IndexOf(bytes, (byte)0xF0) + 2;
            await w.BaseStream.WriteAsync(bytes.AsMemory(0, cut)); await Task.Delay(30); await w.BaseStream.WriteAsync(bytes.AsMemory(cut));
            await w.WriteLineAsync("PING :abc"); await f.Until(r, "PONG");
            await w.WriteLineAsync("@target-user-id=8 :tmi.twitch.tv CLEARCHAT #c :malo");
            await w.WriteLineAsync("@target-msg-id=3 :tmi.twitch.tv CLEARMSG #c :borrado");
            while (await r.ReadLineAsync() is { } l) if (l.StartsWith("PING")) await w.WriteLineAsync(":tmi.twitch.tv PONG tmi.twitch.tv :sp4");
        });
        using var _ = f; using var stop = new CancellationTokenSource();
        var feed = new ChatFeed(new ChatFilter());
        var reader = Make(f, feed); var run = reader.RunAsync(stop.Token);
        await Wait(() => feed.Version >= 5, "llegaron y se borraron");
        Assert.Equal(["hola 🔥"], feed.Snapshot().Select(m => m.Text));
        Assert.Contains("PONG :abc", f.Got);
        await Task.Delay(900);   // chat callado, pero vivo: no debe reconectar
        Assert.Equal((1, ChatState.Live), (f.Connections, reader.State));
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [InlineData("corta")] [InlineData("reconnect")] [InlineData("muda")] [InlineData("gigante")]
    public async Task ComesBack(string how)
    {
        Fake f = null!;
        f = new Fake(async (n, w, r) =>
        {
            await f.Until(r, "JOIN"); await w.WriteLineAsync(Room); await w.WriteLineAsync(Say("m" + n, "vuelta " + n));
            if (n > 1) { while (await r.ReadLineAsync() is { } l) if (l.StartsWith("PING")) await w.WriteLineAsync("PONG :sp4"); return; }
            if (how == "reconnect") await w.WriteLineAsync(":tmi.twitch.tv RECONNECT");
            if (how == "gigante") await w.WriteLineAsync(new string('x', 40000));
            if (how != "corta") await Task.Delay(3000);
        });
        using var _ = f; using var stop = new CancellationTokenSource();
        var feed = new ChatFeed(new ChatFilter());
        var reader = Make(f, feed); var run = reader.RunAsync(stop.Token);
        await Wait(() => feed.Snapshot().Any(m => m.Text == "vuelta 2") && reader.State == ChatState.Live, "volvió");
        Assert.Single(feed.Snapshot());   // lo de antes del corte no se queda: pudo haberlo borrado un moderador
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task MissingChannelIsReportedAndKeepsTrying()
    {
        Fake f = null!;
        f = new Fake(async (n, w, r) => { await f.Until(r, "JOIN"); await w.WriteLineAsync(":tmi.twitch.tv 001 x :hola"); if (n > 2) await w.WriteLineAsync(Room); await Task.Delay(3000); });
        using var _ = f; using var stop = new CancellationTokenSource();
        var seen = new ConcurrentQueue<ChatState>();
        var reader = Make(f, new ChatFeed(new ChatFilter())); reader.StateChanged += seen.Enqueue; var run = reader.RunAsync(stop.Token);
        await Wait(() => reader.State == ChatState.Live, "entró cuando apareció");
        Assert.Equal([ChatState.NotFound, ChatState.Live], seen.Take(2));
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task TalkingWithoutLettingInDoesNotHang()
    {
        Fake f = null!;
        f = new Fake(async (_, w, r) => { await f.Until(r, "JOIN"); while (true) { await w.WriteLineAsync(":tmi.twitch.tv 372 x :hola"); await Task.Delay(20); } });
        using var _ = f; using var stop = new CancellationTokenSource();
        var reader = Make(f, new ChatFeed(new ChatFilter())); var run = reader.RunAsync(stop.Token);
        await Wait(() => reader.State == ChatState.NotFound && f.Connections >= 2, "se rindió y volvió a intentar");
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(ChatState.Stopped, reader.State);
    }

    [Fact]
    public async Task NoInternetKeepsTrying()
    {
        int tries = 0;
        var reader = new TwitchReader("c", new ChatFeed(new ChatFilter()), _ => { tries++; throw new SocketException(11001); }) { FirstRetry = TimeSpan.FromMilliseconds(5) };
        using var stop = new CancellationTokenSource(); var run = reader.RunAsync(stop.Token);
        await Wait(() => tries >= 3, "reintenta");
        Assert.Equal(ChatState.Retrying, reader.State);
        stop.Cancel(); await run.WaitAsync(TimeSpan.FromSeconds(2));
    }
}

public class ChatPanelTests
{
    [Theory]
    [InlineData("marcos", "marcos")] [InlineData("https://corillo.live/Marcos/", "marcos")] [InlineData("@marcos", "marcos")]
    [InlineData("marcos?secret=abc", "marcos")] [InlineData("corillo.live/", null)] [InlineData("dos palabras", null)] [InlineData("", null)]
    public void CorilloChannel(string typed, string? expected) => Assert.Equal(expected, ChatPanel.CorilloChannel(typed));

    [Fact]
    public void SavesCleanAndHidesWords()
    {
        var c = new SourceConfig { Kind = SourceKind.Image };
        ChatPanel.Set(c, "https://twitch.tv/Ibai", "mal canal", "uno, dos\r\ntres;  ");
        Assert.True(ChatPanel.Is(c));
        Assert.False(Titles.Is(c));
        Assert.Equal(("ibai", ""), (ChatPanel.TwitchOf(c), ChatPanel.CorilloOf(c)));
        var f = new ChatFeed(new ChatFilter());
        ChatMessage M(string t) => new("twitch", t, "1", "ana", t, "", DateTime.UtcNow, []);
        f.Add(M("dos")); f.Add(M("bien"));
        f.Use(ChatPanel.FilterOf(c));
        Assert.Equal("bien", Assert.Single(f.Snapshot()).Text);
        Assert.False(f.Add(M("TRES!")));
    }

    [Fact]
    public void BarIsCut()
    {
        var c = new SourceConfig { Kind = SourceKind.Image };
        InfoBar.Set(c, new[] { ("  Hoy \n jugamos ", new string('x', 90)) });
        Assert.Equal(("Hoy jugamos", new string('x', InfoBar.MaxValue)), InfoBar.Of(c)[0]);
        Assert.Equal(("", ""), InfoBar.Of(c)[2]);
    }

    [Fact]
    public void PanelsAreNotTheGame()
    {
        var chat = new SourceConfig { Kind = SourceKind.Image, Transform = ChatPanel.Spot() }; ChatPanel.Set(chat, "ibai", "", "");
        var bar = new SourceConfig { Kind = SourceKind.Image, Transform = InfoBar.Spot() }; InfoBar.Set(bar, new[] { ("a", "b") });
        Assert.Null(VerticalMath.FindGame(new[] { chat, bar }, null));
    }

    [Fact]
    public void CoverFitsInVertical()
    {
        var chat = new SourceConfig { Kind = SourceKind.Image }; ChatPanel.Set(chat, "ibai", "", "");
        var bar = new SourceConfig { Kind = SourceKind.Image }; InfoBar.Set(bar, new[] { ("a", "b") });
        var s = Covers.Build("p", chat, bar, 5, "hola", "ya", "1", "2", "3", "4", "5").Sources;
        Assert.Equal(5, s.Count);
        var v = VerticalMath.Build(VerticalTemplate.CameraTop, s);
        var t = s.Take(3).Select(x => v.Get(x.Id)!).ToArray();
        Assert.All(t, i => Assert.True(i.Visible));
        Assert.True(t[0].Transform!.Y >= 0 && t[1].Transform!.Y + t[1].Transform!.H <= t[2].Transform!.Y);
        Assert.False(v.Get(s[3].Id)!.Visible);
        Assert.True(v.Get(s[4].Id)!.Visible);
    }

    [Fact]
    public void StackMovesUpSettlesAndDropsAtOnce()
    {
        var s = new ChatStack();
        object a = "a", b = "b", c = "c";
        s.Step(new[] { (a, 100.0), (b, 100.0) }, 500, 0, still: true);
        Assert.Equal(new[] { 300.0, 400.0 }, s.Slots.Select(x => x.Y)); Assert.False(s.Moving);
        s.Step(new[] { (a, 100.0), (b, 100.0), (c, 50.0) }, 500, 1 / 60.0);
        Assert.True(s.Moving); Assert.InRange(s.Slots[0].Y, 251, 299); Assert.True(s.Slots[2].Y > 480);
        for (int i = 0; i < 120; i++) s.Step(new[] { (a, 100.0), (b, 100.0), (c, 50.0) }, 500, 1 / 60.0);
        Assert.False(s.Moving); Assert.Equal(new[] { 250.0, 350.0, 450.0 }, s.Slots.Select(x => x.Y));
        s.Step(new[] { (a, 100.0), (c, 50.0) }, 500, 1 / 60.0);
        Assert.Equal(2, s.Slots.Count); // la borrada ya no se dibuja en ese mismo cuadro
    }
}

public class ChatFeedGuardTests
{
    [Fact]
    public void NoNameNoMessage() => Assert.False(new ChatFeed(new ChatFilter()).Add(new("twitch", "1", "1", "", "hola", "", DateTime.UtcNow, [])));

    [Fact]
    public void NewWordsNeverLeaveOneBehind()
    {
        for (int r = 0; r < 200; r++)
        {
            var f = new ChatFeed(new ChatFilter());
            var add = Task.Run(() => { for (int i = 0; i < 50; i++) f.Add(new("twitch", i.ToString(), "1", "ana", "feo", "", DateTime.UtcNow, [])); });
            f.Use(new ChatFilter(new[] { "feo" }));
            add.Wait();
            Assert.Empty(f.Snapshot());
        }
    }
}
