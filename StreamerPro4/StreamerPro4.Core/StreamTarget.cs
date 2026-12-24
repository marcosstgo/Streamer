namespace StreamerPro4.Core;

/// <summary>Arma el destino RTMP: servidor + lo que va después (canal y clave).</summary>
public static class StreamTarget
{
    /// <summary>
    /// Corillo: servidor «rtmps://media.corillo.live:1936/live», canal «marcos» y clave → «marcos?secret=clave».
    /// Otras plataformas (Twitch, YouTube...): canal vacío y la clave sola.
    /// </summary>
    public static (string Server, string StreamKey) Build(string server, string channel, string key)
    {
        server = NormalizeServer(server);
        channel = (channel ?? "").Trim().Trim('/');
        key = (key ?? "").Trim();
        // Plataformas sin canal (Twitch, YouTube, Kick, Facebook): la clave va tal cual, aunque traiga «secret=».
        if (channel.Length == 0) return (server, key);
        // Corillo y Personalizado: si se guardó la clave como la muestra corillo.live («tea?secret=abc»), solo el secreto.
        if (key.Contains("secret=", StringComparison.OrdinalIgnoreCase))
            key = SplitPasted(key).Key;
        if (key.Length == 0) return (server, channel);
        return (server, $"{channel}?secret={Uri.EscapeDataString(key)}");
    }

    /// <summary>
    /// Separa lo que se pega del panel de Corillo: «tea?secret=abc», «rtmp://media.corillo.live/live/tea?secret=abc»,
    /// «?secret=abc» o «secret=abc» → («tea», «abc»). Sin «secret=» devuelve el texto tal cual como clave y canal vacío.
    /// </summary>
    public static (string Channel, string Key) SplitPasted(string? pasted)
    {
        string s = (pasted ?? "").Trim();
        int i = s.IndexOf("secret=", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return ("", s);
        string key = s[(i + "secret=".Length)..];
        int amp = key.IndexOf('&');
        if (amp >= 0) key = key[..amp];
        try { key = Uri.UnescapeDataString(key); } catch (UriFormatException) { }
        string before = s[..i].TrimEnd('?', '&').Trim().TrimEnd('/');
        int slash = before.LastIndexOf('/');
        string channel = slash >= 0 ? before[(slash + 1)..] : before;
        if (channel.Contains(':')) channel = "";   // «rtmp:» sin canal
        return (channel.Trim(), key.Trim());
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

    /// <summary>Servidor de medios de Corillo y su puerto RTMPS (el 1935 sigue con RTMP normal).</summary>
    public const string CorilloMediaHost = "media.corillo.live";
    public const int CorilloRtmpsPort = 1936;
    /// <summary>RTMP normal de Corillo: solo para el respaldo si el RTMPS no conecta (<see cref="CorilloRtmpFallback"/>).</summary>
    public const string CorilloRtmpServer = "rtmp://media.corillo.live/live";

    /// <summary>
    /// El RTMP de siempre de Corillo («rtmp://media.corillo.live/live», con o sin «:1935» y «/» al final, o el viejo
    /// «rtmp://corillo.live/live») pasa al RTMPS («rtmps://media.corillo.live:1936/live»): la clave ya no viaja en claro.
    /// Solo la aplicación «live»; cualquier otro servidor (otra app de Corillo como «pruebas», otro puerto, otra
    /// plataforma) se devuelve tal cual, sin tocar.
    /// </summary>
    public static string UpgradeCorillo(string? server)
    {
        string original = server ?? "";
        string s = NormalizeServer(original);
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return original;
        bool rtmp = u.Scheme == "rtmp" && (u.IsDefaultPort || u.Port is -1 or 1935);
        if (rtmp && u.Host.Equals(CorilloMediaHost, StringComparison.OrdinalIgnoreCase)
            && u.AbsolutePath.Trim('/').Equals("live", StringComparison.Ordinal)
            && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.UserInfo))
            return AppSettings.CorilloServer;
        return original;
    }

    /// <summary>
    /// El mismo servidor de Corillo por RTMP normal (puerto 1935) si <paramref name="server"/> es el RTMPS de Corillo
    /// («rtmps://media.corillo.live:1936/&lt;app&gt;»); null si no lo es. Para reintentar UNA vez cuando la red bloquea el 1936
    /// (el respaldo es RTMP, así que nunca se encadena otro).
    /// </summary>
    public static string? CorilloRtmpFallback(string? server)
    {
        string s = NormalizeServer(server ?? "");
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return null;
        if (u.Scheme != "rtmps" || u.Port != CorilloRtmpsPort || !u.Host.Equals(CorilloMediaHost, StringComparison.OrdinalIgnoreCase)) return null;
        string path = u.AbsolutePath.Trim('/');
        if (path.Length == 0 || !string.IsNullOrEmpty(u.Query)) return null;
        return $"rtmp://{CorilloMediaHost}/{path}";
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

/// <summary>
/// Una plataforma de la lista de Ajustes. <see cref="Server"/> vacío = el usuario pega el suyo.
/// <see cref="UsesChannel"/>: Corillo (y Personalizado) arman «canal?secret=clave»; las demás usan la clave sola.
/// <see cref="MaxKbps"/> es solo un consejo (0 = sin consejo); no se impone.
/// </summary>
public sealed record PlatformInfo(string Id, string Name, string Server, bool UsesChannel, bool ServerEditable, int MaxKbps)
{
    public override string ToString() => Name;
}

/// <summary>Plataformas con su servidor de entrada (ingest) oficial.</summary>
public static class Platforms
{
    public const string Corillo = "corillo", Twitch = "twitch", YouTube = "youtube", Kick = "kick", Facebook = "facebook", Custom = "custom";

    /// <summary>
    /// Servidores (revisados el 19-dic-2026):
    /// Twitch: «rtmp://live.twitch.tv/app» escoge solo el servidor más cercano.
    /// YouTube: RTMP principal «rtmp://a.rtmp.youtube.com/live2».
    /// Kick: Kick da el servidor en su panel (Channel → Stream URL and Key); casi siempre es este de RTMPS, pero
    ///       se puede pegar otro, por eso el campo queda a la vista.
    /// Facebook: «rtmps://live-api-s.facebook.com:443/rtmp/» (solo acepta RTMPS).
    /// </summary>
    public static readonly IReadOnlyList<PlatformInfo> All = new[]
    {
        new PlatformInfo(Corillo, "Corillo", AppSettings.CorilloServer, UsesChannel: true, ServerEditable: false, MaxKbps: 6000),
        new PlatformInfo(Twitch, "Twitch", "rtmp://live.twitch.tv/app", false, false, 6000),
        new PlatformInfo(YouTube, "YouTube", "rtmp://a.rtmp.youtube.com/live2", false, false, 9000),
        new PlatformInfo(Kick, "Kick", "rtmps://fa723fc1b171.global-contribute.live-video.net:443/app", false, true, 8000),
        new PlatformInfo(Facebook, "Facebook", "rtmps://live-api-s.facebook.com:443/rtmp", false, false, 6000),
        new PlatformInfo(Custom, "Personalizado", "", true, true, 0),
    };

    public static PlatformInfo? Get(string? id) => All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Ajustes viejos (sin plataforma): corillo.live → Corillo; cualquier otro → Personalizado (como antes).</summary>
    public static PlatformInfo Detect(string? server) =>
        IsCorillo(server) ? All[0] : Get(Custom)!;

    public static bool IsCorillo(string? server) =>
        Uri.TryCreate(StreamTarget.NormalizeServer(server ?? ""), UriKind.Absolute, out var u)
        && (u.Host.Equals("corillo.live", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".corillo.live", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Servidor que se usa con esta plataforma: el fijo (Twitch, YouTube, Facebook); en Corillo el guardado si es de
    /// corillo.live (p. ej. el canal de pruebas; el RTMP de siempre pasa a RTMPS) y si no el de siempre; en Kick y Personalizado el que se escribió
    /// (Kick sin nada escrito = el de Kick).
    /// </summary>
    public static string ServerFor(PlatformInfo p, string? stored)
    {
        string s = StreamTarget.NormalizeServer(stored ?? "");
        return p.Id switch
        {
            Corillo => IsCorillo(s) ? StreamTarget.UpgradeCorillo(s) : AppSettings.CorilloServer,
            Kick => s.Length > 0 && !IsCorillo(s) ? s : StreamTarget.NormalizeServer(p.Server),
            Custom => s,
            _ => StreamTarget.NormalizeServer(p.Server),
        };
    }

    /// <summary>Servidor y canal que se usan al salir en vivo (el canal solo en Corillo y Personalizado).</summary>
    public static (string Server, string Channel) Resolve(AppSettings s)
    {
        var p = Get(s.Platform) ?? Detect(s.ServerUrl);
        return (ServerFor(p, s.ServerUrl), p.UsesChannel ? (s.Channel ?? "").Trim().Trim('/') : "");
    }

    /// <summary>
    /// Lo que se muestra en la tarjeta de transmisión (sin la clave): Corillo → el canal («katatonia», o
    /// «pruebas/katatonia» si no es la aplicación «live»); las otras → el servidor sin «rtmp://».
    /// </summary>
    public static string ShortText(AppSettings s)
    {
        var p = Get(s.Platform) ?? Detect(s.ServerUrl);
        var (server, channel) = Resolve(s);
        if (p.Id == Corillo)
        {
            string app = Uri.TryCreate(server, UriKind.Absolute, out var u) ? u.AbsolutePath.Trim('/') : "live";
            string ch = channel.Length > 0 ? channel : "—";
            return app is "" or "live" ? ch : $"{app}/{ch}";
        }
        string shown = server;
        int i = shown.IndexOf("://", StringComparison.Ordinal);
        if (i >= 0) shown = shown[(i + 3)..];
        return channel.Length > 0 ? $"{shown}/{channel}" : shown;
    }
}
