namespace StreamerPro4.Core;

/// <summary>Arma el destino RTMP: servidor + lo que va después (canal y clave).</summary>
public static class StreamTarget
{
    /// <summary>
    /// Corillo: servidor «rtmp://media.corillo.live/live», canal «marcos» y clave → «marcos?secret=clave».
    /// Otras plataformas (Twitch, YouTube...): canal vacío y la clave sola.
    /// </summary>
    public static (string Server, string StreamKey) Build(string server, string channel, string key)
    {
        server = NormalizeServer(server);
        channel = (channel ?? "").Trim().Trim('/');
        key = (key ?? "").Trim();
        if (channel.Length == 0) return (server, key);
        if (key.Length == 0) return (server, channel);
        return (server, $"{channel}?secret={Uri.EscapeDataString(key)}");
    }

    /// <summary>Sin espacios ni «/» al final; la dirección vieja de Corillo (sin «media.») se corrige.</summary>
    public static string NormalizeServer(string server)
    {
        server = (server ?? "").Trim().TrimEnd('/');
        foreach (var old in new[] { "rtmp://corillo.live/", "rtmp://www.corillo.live/" })
            if (server.StartsWith(old, StringComparison.OrdinalIgnoreCase))
                server = "rtmp://media.corillo.live/" + server[old.Length..];
        return server;
    }

    /// <summary>Dirección para mostrar sin la clave: «rtmp://media.corillo.live/live/marcos».</summary>
    public static string Describe(string server, string channel) =>
        string.IsNullOrWhiteSpace(channel) ? NormalizeServer(server) : $"{NormalizeServer(server)}/{channel.Trim().Trim('/')}";

    public static bool IsValidServer(string server)
    {
        server = NormalizeServer(server);
        return Uri.TryCreate(server, UriKind.Absolute, out var u) && (u.Scheme is "rtmp" or "rtmps") && !string.IsNullOrEmpty(u.Host);
    }
}
