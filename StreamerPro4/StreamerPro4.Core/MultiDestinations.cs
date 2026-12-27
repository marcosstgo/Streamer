namespace StreamerPro4.Core;

/// <summary>
/// Otro destino para el MISMO horizontal (p. ej. Twitch además de Corillo). La clave es la de su plataforma en
/// <see cref="AppSettings.ProtectedKeys"/> (cifrada con DPAPI); aquí nunca hay clave.
/// </summary>
public sealed class ExtraDestination
{
    /// <summary>Id de <see cref="Platforms"/>. Nunca el de la plataforma principal ni repetido (así las claves no chocan).</summary>
    public string Platform { get; set; } = "";
    /// <summary>Servidor escrito (Kick y Personalizado; en Corillo, uno de corillo.live como el de pruebas). Falta = el de la plataforma.</summary>
    public string? Server { get; set; }
    /// <summary>Canal (Corillo y Personalizado arman «canal?secret=clave»).</summary>
    public string? Channel { get; set; }

    /// <summary>Su switch: apagado no sale, pero se queda en la lista con su clave.</summary>
    public bool Enabled { get; set; } = true;

    public ExtraDestination Clone() => new() { Platform = Platform, Server = Server, Channel = Channel, Enabled = Enabled };
}

/// <summary>Cómo va un destino en vivo (la tarjeta de cada uno en Transmisión).</summary>
public enum DestinationState { Off, Connecting, Live, Reconnecting, Failed }

/// <summary>Qué hacer cuando una salida extra se para sola.</summary>
public enum ExtraStopAction
{
    /// <summary>No conectó por RTMPS a Corillo al arrancar: una vez por RTMP (igual que la principal).</summary>
    RtmpFallback,
    /// <summary>Falló el codificador compartido: se vuelve a enganchar al que tenga la principal (x264 de respaldo del grupo).</summary>
    Reattach,
    /// <summary>Se queda caída con su motivo y «Reintentar»; los demás destinos siguen.</summary>
    Fail,
}

/// <summary>
/// «Varias plataformas a la vez» (22-dic-2026): el horizontal sale a la principal y hasta 2 destinos más con UN solo
/// codificado (las salidas comparten el codificador de video y el de audio). Solo el horizontal: el vertical sigue con su
/// propio destino. Los destinos se agregan o quitan antes de salir; en vivo solo se reintenta uno que falló.
/// </summary>
public static class MultiDestinations
{
    /// <summary>Destinos a la vez contando la principal.</summary>
    public const int MaxTotal = 3;
    public const int MaxExtras = MaxTotal - 1;

    /// <summary>Plataformas que se pueden agregar (todas las de la lista: con su propia clave).</summary>
    public static IEnumerable<PlatformInfo> Addable(string? mainPlatform, IEnumerable<ExtraDestination>? extras)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mainPlatform ?? "" };
        foreach (var e in extras ?? Enumerable.Empty<ExtraDestination>()) used.Add(e.Platform);
        return Platforms.All.Where(p => !used.Contains(p.Id));
    }

    /// <summary>
    /// Limpia la lista guardada: plataforma conocida, distinta de la principal, sin repetir, máximo <see cref="MaxExtras"/>.
    /// Ajustes viejos (sin la lista) = ninguna: todo sale igual que antes.
    /// </summary>
    public static List<ExtraDestination> Normalize(IEnumerable<ExtraDestination?>? list, string? mainPlatform)
    {
        var result = new List<ExtraDestination>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mainPlatform ?? "" };
        foreach (var d in list ?? Enumerable.Empty<ExtraDestination?>())
        {
            if (d == null || Platforms.Get(d.Platform) is not { } p || !seen.Add(p.Id)) continue;
            string? server = string.IsNullOrWhiteSpace(d.Server) ? null : d.Server.Trim();
            string? channel = string.IsNullOrWhiteSpace(d.Channel) ? null : d.Channel.Trim().Trim('/');
            result.Add(new ExtraDestination
            {
                Platform = p.Id,
                // Corillo solo acepta servidores de corillo.live (y el RTMP de siempre pasa a RTMPS).
                Server = p.Id == Platforms.Corillo && server != null ? StreamTarget.UpgradeCorillo(server) : server,
                Channel = p.UsesChannel ? channel : null,
                Enabled = d.Enabled,
            });
            if (result.Count == MaxExtras) break;
        }
        return result;
    }

    /// <summary>
    /// A dónde sale el horizontal con los switches como están: la que hace de principal (la de arriba si está prendida; si no, la
    /// primera prendida de la lista, que pone el codificador) y las demás. null = todo apagado: no se sale.
    /// </summary>
    public static (AppSettings Main, List<ExtraDestination> Extras)? Live(AppSettings s)
    {
        var on = s.ExtraDestinations.Where(d => d.Enabled).ToList();
        if (s.PlatformEnabled) return (new AppSettings { Platform = s.Platform, ServerUrl = s.ServerUrl, Channel = s.Channel }, on);
        if (on.Count == 0) return null;
        var (server, channel) = Resolve(on[0]);
        return (new AppSettings { Platform = on[0].Platform, ServerUrl = server, Channel = channel }, on.Skip(1).ToList());
    }

    /// <summary>Servidor y canal de un destino extra (las mismas reglas que la principal: <see cref="Platforms.ServerFor"/>).</summary>
    public static (string Server, string Channel) Resolve(ExtraDestination d)
    {
        var p = Platforms.Get(d.Platform) ?? Platforms.Get(Platforms.Custom)!;
        return (Platforms.ServerFor(p, d.Server), p.UsesChannel ? (d.Channel ?? "").Trim().Trim('/') : "");
    }

    /// <summary>Nombre que se ve («Twitch», «Personalizado»…).</summary>
    public static string Name(ExtraDestination d) => Platforms.Get(d.Platform)?.Name ?? d.Platform;

    /// <summary>
    /// Qué le falta para salir: null = nada; "servidor" (Kick/Personalizado sin uno válido), "canal" (Corillo sin canal),
    /// "clave" (sin clave guardada; Personalizado con canal puede ir sin ella, igual que la principal).
    /// </summary>
    public static string? Missing(ExtraDestination d, bool hasKey)
    {
        var (server, channel) = Resolve(d);
        if (!StreamTarget.IsValidServer(server)) return "servidor";
        if (d.Platform == Platforms.Corillo && channel.Length == 0) return "canal";
        if (!hasKey && !(d.Platform == Platforms.Custom && channel.Length > 0)) return "clave";
        return null;
    }

    /// <summary>
    /// Bitrate dinámico de libobs: cambia el bitrate del CODIFICADOR, y con varios destinos ese codificador es de todos
    /// (rtmp-stream.c: dbr_set_bitrate → obs_encoder_update). Un destino lento le bajaría la calidad a los demás: con más
    /// de un destino se apaga.
    /// </summary>
    public static bool DynamicBitrateAllowed(int destinations) => destinations <= 1;

    /// <summary>
    /// Subida aproximada (kbps) de N destinos: video + audio de cada uno y ~3 % de lo que pone RTMP encima.
    /// </summary>
    public static int UploadKbps(int videoKbps, int audioKbps, int destinations) =>
        (int)Math.Round(Math.Max(0, videoKbps + audioKbps) * Math.Max(1, destinations) * 1.03);

    /// <summary>
    /// ¿Aguanta la subida medida? true = sí con margen (≤ 75 % de lo medido), false = no o justo; null = no se ha medido.
    /// </summary>
    public static bool? FitsUpload(int needKbps, int? measuredKbps) =>
        measuredKbps is > 0 ? needKbps <= measuredKbps.Value * 0.75 : null;

    /// <summary>
    /// Una salida extra se paró sola (código de parada de libobs: −2 no conectó, −8 falló el codificador…).
    /// </summary>
    /// <param name="everLive">Llegó a estar en vivo en esta sesión (el respaldo RTMP es solo al arrancar).</param>
    /// <param name="rtmpFallbackAvailable">Es el RTMPS de Corillo y hay un RTMP de respaldo que no se ha usado.</param>
    public static ExtraStopAction OnStopped(int code, bool everLive, bool rtmpFallbackAvailable) => code switch
    {
        -2 when !everLive && rtmpFallbackAvailable => ExtraStopAction.RtmpFallback,
        -8 => ExtraStopAction.Reattach,
        _ => ExtraStopAction.Fail,
    };

    /// <summary>Estado nuevo de un destino tras un aviso de su salida (Started/Reconnecting/Reconnected).</summary>
    public static DestinationState OnSignal(DestinationState current, string signal) => signal switch
    {
        "start" => DestinationState.Live,
        "reconnect" => current == DestinationState.Off ? current : DestinationState.Reconnecting,
        "reconnect_success" => current == DestinationState.Off ? current : DestinationState.Live,
        _ => current,
    };
}
