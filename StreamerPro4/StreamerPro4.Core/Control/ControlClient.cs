using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace StreamerPro4.Core.Control;

/// <summary>
/// Cliente del control local para el comando <c>sp4</c>: conecta a 127.0.0.1, manda UN comando y espera su respuesta.
/// <see cref="ClientWebSocket"/> no manda la cabecera Origin (que SP4 rechaza), así que sirve tal cual.
/// </summary>
public static class ControlClient
{
    public enum Outcome { Ok, Refused, NoConnection, BadToken }

    const int MaxIncomingBytes = 1024 * 1024;

    public sealed record Result(Outcome Outcome, JsonObject? Reply, string? Error);

    public static async Task<Result> SendAsync(int port, string token, JsonObject request, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
        ws.Options.CollectHttpResponseDetails = true;
        try
        {
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token);
        }
        catch (WebSocketException) when (ws.HttpStatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            return new(Outcome.BadToken, null, "El token no es el de Streamer Pro (Ajustes → Stream Deck y botoneras).");
        }
        catch (Exception ex) when (ex is WebSocketException or System.Net.Http.HttpRequestException or OperationCanceledException)
        {
            string why = ws.HttpStatusCode is var c && c != 0 ? $" (respondió {(int)c})" : "";
            return new(Outcome.NoConnection, null,
                $"No conecta con Streamer Pro en el puerto {port}{why}. ¿Está abierto, con «Control local» prendido en Ajustes?");
        }

        string id = "sp4-" + Guid.NewGuid().ToString("N")[..8];
        request["id"] = id;
        try
        {
            await ws.SendAsync(Encoding.UTF8.GetBytes(request.ToJsonString()), WebSocketMessageType.Text, true, cts.Token);
            var buf = new byte[ControlProtocol.MaxMessageBytes * 4];
            while (true)
            {
                // SP4 manda «hola» y el estado al conectar: se saltan hasta la respuesta con nuestro id.
                using var ms = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf, cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close)
                        return new(Outcome.NoConnection, null, "Streamer Pro cerró la conexión antes de responder.");
                    ms.Write(buf, 0, r.Count);
                    // El estado de SP4 cabe de sobra en 1 MB; más que eso no es SP4 (hallazgo de DeepSeek en #25).
                    if (ms.Length > MaxIncomingBytes)
                        return new(Outcome.NoConnection, null, "Llegó un mensaje demasiado grande: eso no parece Streamer Pro.");
                } while (!r.EndOfMessage);
                JsonObject? msg;
                try { msg = JsonNode.Parse(ms.ToArray()) as JsonObject; }
                catch (System.Text.Json.JsonException) { continue; }   // un mensaje roto no tumba el comando
                if (msg == null) continue;
                if (msg["tipo"]?.ToString() != "respuesta" || msg["id"]?.ToString() != id) continue;
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None); } catch (WebSocketException) { }
                return new(msg["ok"]?.GetValue<bool>() == true ? Outcome.Ok : Outcome.Refused, msg, null);
            }
        }
        catch (OperationCanceledException)
        {
            return new(Outcome.NoConnection, null, $"Streamer Pro no respondió en {timeout.TotalSeconds:0} s.");
        }
        catch (WebSocketException ex)
        {
            return new(Outcome.NoConnection, null, "Se cortó la conexión: " + ex.Message);
        }
    }

    /// <summary>
    /// Puerto y token de Ajustes de ESTA PC (el mismo usuario de Windows: el token va cifrado con DPAPI). Solo lee el
    /// archivo, nunca lo escribe. Null si no hay ajustes, el control local está apagado o el token no se puede leer.
    /// </summary>
    public static (int Port, string Token, bool Enabled)? FromSettings(string? directory = null)
    {
        string path = Path.Combine(directory ?? ConfigStore.DefaultDirectory(), ConfigStore.SettingsFile);
        try
        {
            if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path)) is not JsonObject s) return null;
            int port = s[nameof(AppSettings.RemoteControlPort)] is JsonValue pv && pv.TryGetValue(out int p)
                && p >= ControlProtocol.MinPort && p <= ControlProtocol.MaxPort ? p : ControlProtocol.DefaultPort;
            bool on = s[nameof(AppSettings.RemoteControl)] is JsonValue ev && ev.TryGetValue(out bool b) && b;
            string prot = s[nameof(AppSettings.ProtectedRemoteToken)]?.ToString() ?? "";
            string token = prot.Length > 0 && OperatingSystem.IsWindows() ? SecretProtector.Unprotect(prot) : "";
            return (port, token, on);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
