using System.Security.Cryptography;
using System.Text;

namespace StreamerPro4.Core.Control;

/// <summary>
/// Seguridad del control local (docs/stream-deck.md):
/// - solo 127.0.0.1 (lo pone <see cref="ControlServer"/>);
/// - token que genera SP4 (Ajustes lo muestra y lo regenera), en la cabecera <c>Authorization: Bearer …</c>;
/// - cualquier cabecera <c>Origin</c> se rechaza: los navegadores siempre la mandan en un WebSocket, así que una página
///   web no puede controlar SP4 aunque adivine el puerto (el plugin de Stream Deck corre en Node y no la manda);
/// - <c>Host</c> tiene que ser 127.0.0.1 o localhost (contra DNS rebinding).
/// </summary>
public static class ControlAuth
{
    /// <summary>Token nuevo: 24 bytes al azar en base64url (32 caracteres, sin «+», «/» ni «=»).</summary>
    public static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    /// <summary>Un token guardado que se puede usar (el de <see cref="NewToken"/> u otro igual de largo).</summary>
    public static bool IsUsableToken(string? token) =>
        token is { Length: >= 24 and <= 128 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Compara sin delatar por el tiempo cuántos caracteres coinciden.</summary>
    public static bool TokenMatches(string expected, string? given)
    {
        if (given == null || !IsUsableToken(expected)) return false;
        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(given);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>
    /// Revisa la petición de WebSocket. Devuelve null si se acepta, o el código HTTP y el motivo para rechazarla.
    /// Las cabeceras llegan con el nombre en minúsculas.
    /// </summary>
    public static (int Status, string Reason)? Check(string method, string path, IReadOnlyDictionary<string, string> headers, int port, string token)
    {
        if (method != "GET") return (405, "Solo GET");
        if (path != "/" && !path.StartsWith("/?", StringComparison.Ordinal)) return (404, "Ruta desconocida");
        // Primero Origin: una página web no pasa de aquí aunque tenga el token.
        if (headers.ContainsKey("origin")) return (403, "Conexiones desde un navegador no se aceptan");
        if (!headers.TryGetValue("host", out var host) || !IsLocalHost(host, port)) return (403, "Host no permitido");
        if (!headers.TryGetValue("upgrade", out var up) || !up.Equals("websocket", StringComparison.OrdinalIgnoreCase)) return (426, "Hace falta WebSocket");
        if (!headers.TryGetValue("connection", out var conn) || !conn.Split(',').Any(p => p.Trim().Equals("upgrade", StringComparison.OrdinalIgnoreCase))) return (400, "Falta Connection: Upgrade");
        if (!headers.TryGetValue("sec-websocket-version", out var ver) || ver.Trim() != "13") return (426, "WebSocket versión 13");
        if (!headers.TryGetValue("sec-websocket-key", out var key) || !IsValidKey(key)) return (400, "Falta Sec-WebSocket-Key");
        if (!TokenMatches(token, BearerToken(headers))) return (401, "Token incorrecto o ausente");
        return null;
    }

    /// <summary>El token de <c>Authorization: Bearer …</c> (null si no hay).</summary>
    public static string? BearerToken(IReadOnlyDictionary<string, string> headers)
    {
        if (!headers.TryGetValue("authorization", out var auth)) return null;
        auth = auth.Trim();
        return auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : null;
    }

    static bool IsLocalHost(string host, int port)
    {
        host = host.Trim().ToLowerInvariant();
        return host == $"127.0.0.1:{port}" || host == $"localhost:{port}" || host == "127.0.0.1" || host == "localhost";
    }

    static bool IsValidKey(string key)
    {
        try { return Convert.FromBase64String(key.Trim()).Length == 16; }
        catch (FormatException) { return false; }
    }

    /// <summary>Sec-WebSocket-Accept para la clave del cliente (RFC 6455).</summary>
    public static string AcceptKey(string key)
    {
        var hash = SHA1.HashData(Encoding.ASCII.GetBytes(key.Trim() + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"));
        return Convert.ToBase64String(hash);
    }
}

/// <summary>
/// TERMINAR desde una botonera pide confirmación, igual que el botón de la app (que abre «¿Terminar la transmisión?»).
/// El primer «vivo.terminar» no termina: devuelve un código de un solo uso que vale <see cref="Window"/>; el plugin lo
/// manda con la segunda pulsación. Lo exige SP4 (no el plugin), así que ningún cliente se lo puede saltar.
/// </summary>
public sealed class ConfirmGate
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    readonly object _lock = new();
    string? _code;
    DateTime _until;
    long _scope;

    /// <param name="scope">A qué se amarra el código (p. ej. la transmisión que estaba al aire): si al usarlo es otro, no vale.</param>
    public string Issue(DateTime now, long scope = 0)
    {
        lock (_lock)
        {
            _code = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            _until = now + Window;
            _scope = scope;
            return _code;
        }
    }

    /// <summary>true si el código es el último que se dio, no ha vencido y es del mismo <paramref name="scope"/>.
    /// Se gasta (sirve una sola vez); con otro scope además se anula.</summary>
    public bool TryConsume(string? code, DateTime now, long scope = 0)
    {
        lock (_lock)
        {
            if (code == null || _code == null) return false;
            if (scope != _scope) { _code = null; return false; }
            bool ok = now <= _until && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(_code), Encoding.ASCII.GetBytes(code));
            if (ok) _code = null;
            return ok;
        }
    }

    public void Reset() { lock (_lock) _code = null; }
}
