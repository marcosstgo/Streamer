using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace StreamerPro4.Chat;

/// <summary>Lee el chat público de un canal de Twitch sin cuenta ni clave (entrada anónima de solo lectura).
/// Vuelve solo si se corta. No guarda nada en disco.</summary>
public sealed class TwitchReader(string channel, ChatFeed feed, Func<CancellationToken, Task<Stream>>? connect = null)
{
    const int MaxLine = 16 * 1024;
    readonly Func<CancellationToken, Task<Stream>> _connect = connect ?? ConnectTwitch;

    public event Action<ChatState>? StateChanged;
    public ChatState State { get; private set; } = ChatState.Connecting;
    /// <summary>Sin recibir nada por este tiempo se pregunta «¿sigues ahí?»; si tampoco contesta, se reconecta.</summary>
    public TimeSpan Quiet { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>Twitch no dice que un canal no existe: simplemente no contesta al entrar.</summary>
    public TimeSpan JoinWait { get; init; } = TimeSpan.FromSeconds(12);
    public TimeSpan OpenWait { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(1);

    public async Task RunAsync(CancellationToken ct)
    {
        int fails = 0;
        while (!ct.IsCancellationRequested)
        {
            Set(fails == 0 && State == ChatState.Connecting ? ChatState.Connecting : State == ChatState.NotFound ? ChatState.NotFound : ChatState.Retrying);
            var end = ChatState.Retrying;
            try { end = await SessionAsync(ct).ConfigureAwait(false); }
            catch (Exception) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or AuthenticationException or InvalidDataException) { }
            fails = State == ChatState.Live ? 0 : Math.Min(fails + 1, 5);
            Set(end == ChatState.NotFound ? ChatState.NotFound : ChatState.Retrying);
            // 1, 2, 4… hasta 32 s, con algo de azar para que no entren todos a la vez cuando Twitch vuelve.
            var wait = FirstRetry * Math.Pow(2, fails) * (0.75 + Random.Shared.NextDouble() / 2);
            try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    async Task<ChatState> SessionAsync(CancellationToken ct)
    {
        using var opening = CancellationTokenSource.CreateLinkedTokenSource(ct);
        opening.CancelAfter(OpenWait);
        await using var stream = await _connect(opening.Token).ConfigureAwait(false);
        await SendAsync(stream, "CAP REQ :twitch.tv/tags twitch.tv/commands\r\n"
            + $"NICK justinfan{Random.Shared.Next(10000, 99999)}\r\nJOIN #{channel}\r\n", ct).ConfigureAwait(false);

        var buffer = new byte[16 * 1024];
        var line = new MemoryStream(1024);
        bool joined = false, asked = false;
        long joinBy = Environment.TickCount64 + (long)JoinWait.TotalMilliseconds;
        var reading = stream.ReadAsync(buffer, ct).AsTask();
        while (true)
        {
            var left = joined ? Quiet : TimeSpan.FromMilliseconds(Math.Max(0, joinBy - Environment.TickCount64));
            // La lectura no se cancela al vencer: una lectura TLS a medias no se puede retomar.
            using (var alarm = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var first = await Task.WhenAny(reading, Task.Delay(left, alarm.Token)).ConfigureAwait(false);
                alarm.Cancel();
                ct.ThrowIfCancellationRequested();
                if (first != reading)
                {
                    // Al salir se cierra la conexión y esa lectura termina en error: que nadie la espere no es una falla.
                    if (!joined || asked) { _ = reading.ContinueWith(t => t.Exception, TaskScheduler.Default); return joined ? ChatState.Retrying : ChatState.NotFound; }
                    asked = true;
                    await SendAsync(stream, "PING :sp4\r\n", ct).ConfigureAwait(false);
                    continue;
                }
            }
            int n = await reading.ConfigureAwait(false);
            if (n == 0) return ChatState.Retrying;
            asked = false;
            for (int from = 0; from < n;)
            {
                int nl = Array.IndexOf(buffer, (byte)'\n', from, n - from);
                int to = nl < 0 ? n : nl;
                line.Write(buffer, from, to - from);
                if (line.Length > MaxLine) throw new InvalidDataException("Línea de chat demasiado larga.");
                from = to + 1;
                if (nl < 0) break;
                var text = Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length).TrimEnd('\r');
                line.SetLength(0);
                if (TwitchIrc.Parse(text) is not { } l) continue;
                if (l.Command == "PING") await SendAsync(stream, $"PONG :{l.Last}\r\n", ct).ConfigureAwait(false);
                else if (l.Command == "RECONNECT") return ChatState.Retrying;
                else if (l.Command == "ROOMSTATE" && !joined) { joined = true; Set(ChatState.Live); }
                else if (l.Command == "NOTICE" && l.Tag("msg-id") is "msg_channel_suspended" or "tos_ban") return ChatState.NotFound;
                else Apply(l);
            }
            reading = stream.ReadAsync(buffer, ct).AsTask();
        }
    }

    void Apply(IrcLine l)
    {
        switch (l.Command)
        {
            case "PRIVMSG":
                if (TwitchIrc.Message(l) is { } m) feed.Add(m);
                break;
            case "CLEARMSG":
                feed.Delete("twitch", l.Tag("target-msg-id"));
                break;
            case "CLEARCHAT":   // con usuario: expulsado o callado; sin usuario: se limpió todo el chat
                if (l.Tag("target-user-id") is { Length: > 0 } id) feed.DeleteUser("twitch", id);
                else if (l.Args.Count < 2) feed.Clear("twitch");
                break;
        }
    }

    static Task SendAsync(Stream s, string text, CancellationToken ct) => s.WriteAsync(Encoding.UTF8.GetBytes(text), ct).AsTask();

    void Set(ChatState s)
    {
        if (State == s) return;
        State = s;
        StateChanged?.Invoke(s);
    }

    static async Task<Stream> ConnectTwitch(CancellationToken ct)
    {
        const string host = "irc.chat.twitch.tv";
        var tcp = new TcpClient { NoDelay = true };
        try
        {
            await tcp.ConnectAsync(host, 6697, ct).ConfigureAwait(false);
            var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct).ConfigureAwait(false);
            return tls;   // al cerrarlo se cierra también la conexión
        }
        catch { tcp.Dispose(); throw; }
    }
}
