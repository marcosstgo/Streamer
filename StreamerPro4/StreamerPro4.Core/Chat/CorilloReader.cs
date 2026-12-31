using System.Net.WebSockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamerPro4.Core;

/// <summary>Lee el chat de un canal de Corillo por su entrada de solo lectura (no cuenta como persona en la sala).
/// El servidor manda «ping» cada 30 s: si no llega nada en 70 s, se da por caída y se entra de nuevo.</summary>
public sealed partial class CorilloReader(string channel, ChatFeed feed, Uri? server = null)
{
    const int MaxMessage = 32 * 1024;
    readonly Uri _url = new((server ?? new Uri("wss://api.corillo.live/chat-api/ver/")).ToString().TrimEnd('/') + "/" + Uri.EscapeDataString(channel));

    public event Action<ChatState>? StateChanged;
    public ChatState State { get; private set; } = ChatState.Connecting;
    public TimeSpan Quiet { get; init; } = TimeSpan.FromSeconds(70);
    public TimeSpan OpenWait { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan FirstRetry { get; init; } = TimeSpan.FromSeconds(1);

    public static bool IsChannel(string s) => Name().IsMatch(s);

    public async Task RunAsync(CancellationToken ct)
    {
        try { await LoopAsync(ct).ConfigureAwait(false); }
        finally { Set(ChatState.Stopped); }
    }

    async Task LoopAsync(CancellationToken ct)
    {
        int fails = 0;
        while (!ct.IsCancellationRequested)
        {
            bool live = false;
            try { await SessionAsync(() => { live = true; Set(ChatState.Live); }, ct).ConfigureAwait(false); }
            catch (Exception) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) when (e is WebSocketException or IOException or OperationCanceledException or HttpRequestException or InvalidDataException) { }
            if (live)
            {
                fails = 0;
                feed.Clear("corillo");   // sin conexión no se sabe qué se borró; al volver, el servidor repite lo vigente
            }
            Set(ChatState.Retrying);
            var wait = FirstRetry * Math.Pow(2, fails) * (0.75 + Random.Shared.NextDouble() / 2);
            fails = Math.Min(fails + 1, 5);
            try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    async Task SessionAsync(Action onLive, CancellationToken ct)
    {
        using var ws = new ClientWebSocket();
        using (var opening = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            opening.CancelAfter(OpenWait);
            await ws.ConnectAsync(_url, opening.Token).ConfigureAwait(false);
        }
        var buffer = new byte[4096];
        using var whole = new MemoryStream(1024);
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bool hello = false;
        long helloBy = Environment.TickCount64 + (long)OpenWait.TotalMilliseconds;
        while (true)
        {
            if (!hello && Environment.TickCount64 >= helloBy) throw new InvalidDataException("El chat no se presentó.");
            quiet.CancelAfter(hello ? Quiet : TimeSpan.FromMilliseconds(Math.Max(1, helloBy - Environment.TickCount64)));   // cancelar una lectura aborta la conexión, que es justo lo que se quiere
            var r = await ws.ReceiveAsync(buffer.AsMemory(), quiet.Token).ConfigureAwait(false);
            if (r.MessageType == WebSocketMessageType.Close) return;
            whole.Write(buffer, 0, r.Count);
            if (whole.Length > MaxMessage) throw new InvalidDataException("Mensaje de chat demasiado largo.");
            if (!r.EndOfMessage) continue;
            Apply(whole.GetBuffer().AsMemory(0, (int)whole.Length), hello, () => { if (!hello) { hello = true; onLive(); } });
            whole.SetLength(0);
        }
    }

    void Apply(ReadOnlyMemory<byte> json, bool hello, Action onLive)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return;
            string? type = Text(o, "type");
            if (type == "hello") onLive();
            else if (hello) switch (type) // antes de presentarse no se le cree nada
            {
                case "message" when Text(o, "user") is { Length: > 0 } user && Text(o, "text") is { } text:
                    // Corillo no tiene número de usuario: el nombre hace de identidad.
                    feed.Add(new ChatMessage("corillo", Text(o, "id") ?? "", user, user, text, "", When(o), [],
                        Bot: o.TryGetProperty("bot", out var b) && b.ValueKind == JsonValueKind.True));
                    break;
                case "delete" when Text(o, "id") is { Length: > 0 } id: feed.Delete("corillo", id); break;
                case "clear": feed.Clear("corillo"); break;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }   // un mensaje dañado no tumba el chat
    }

    static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static DateTime When(JsonElement o) =>
        o.TryGetProperty("ts", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetDouble(out var s) && s is > 0 and < 32503680000
            ? DateTime.UnixEpoch.AddSeconds(s) : DateTime.UtcNow;

    void Set(ChatState s)
    {
        if (State == s) return;
        State = s;
        StateChanged?.Invoke(s);
    }

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9_-]{0,39}\z")] private static partial Regex Name();
}
