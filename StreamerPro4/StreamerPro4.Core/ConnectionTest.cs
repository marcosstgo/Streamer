using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace StreamerPro4.Core;

/// <summary>Cómo se mide la subida con cada plataforma (docs/bitrate-dinamico.md, sección 3).</summary>
public enum UploadMethod
{
    /// <summary>Transmisión real con la app, a un destino que no sale en vivo (Twitch con «?bandwidthtest=true»).</summary>
    Rtmp,
    /// <summary>Subida HTTP a un punto neutral; no es hacia la plataforma.</summary>
    Http,
}

public sealed record ConnectionTestPlan(UploadMethod Method, string IngestHost, int IngestPort, string? RtmpServer, string? RtmpKey, int CeilingKbps)
{
    /// <summary>Twitch: la clave con «?bandwidthtest=true» recibe la transmisión pero no sale en vivo (lo mismo que hace OBS).</summary>
    public static string TwitchTestKey(string key)
    {
        key = (key ?? "").Trim();
        if (key.Length == 0) return key;
        // Siempre «bandwidthtest=true»: si la clave ya traía ese parámetro (aunque sea «=false»), se quita y se pone el bueno.
        int q = key.IndexOf('?');
        string path = q < 0 ? key : key[..q];
        var kept = (q < 0 ? "" : key[(q + 1)..]).Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.Split('=')[0].Equals("bandwidthtest", StringComparison.OrdinalIgnoreCase))
            .Append("bandwidthtest=true");
        return path + "?" + string.Join("&", kept);
    }

    /// <summary>
    /// Techo de la prueba RTMP: lo justo para que, si la red lo aguanta, el recomendado (75 % menos el audio) llegue al
    /// máximo: (max(máximo de la plataforma, bitrate actual) + 200) / 0.75, redondeado hacia arriba, entre 3000 y 10 000.
    /// </summary>
    public static int Ceiling(int platformMaxKbps, int currentKbps) =>
        (int)Math.Clamp(Math.Ceiling((Math.Max(platformMaxKbps, currentKbps) + 200) / 0.75 / 100) * 100, 3000, 10000);

    /// <summary>
    /// Escoge cómo medir. Nunca publica en el canal del usuario: solo Twitch tiene modo de prueba; las demás (Corillo incluido,
    /// hasta que tenga ruta de prueba) usan la subida HTTP neutral más la latencia al servidor de entrada.
    /// </summary>
    public static ConnectionTestPlan For(PlatformInfo platform, string server, string key, int currentKbps)
    {
        var (host, port) = HostPort(server);
        int ceiling = Ceiling(platform.MaxKbps > 0 ? platform.MaxKbps : 6000, currentKbps);
        if (platform.Id == Platforms.Twitch && !string.IsNullOrWhiteSpace(key))
            return new ConnectionTestPlan(UploadMethod.Rtmp, host, port, StreamTarget.NormalizeServer(server), TwitchTestKey(key), ceiling);
        return new ConnectionTestPlan(UploadMethod.Http, host, port, null, null, ceiling);
    }

    /// <summary>Servidor y puerto de «rtmp://host[:puerto]/app» (1935 en RTMP, 443 en RTMPS).</summary>
    public static (string Host, int Port) HostPort(string server)
    {
        if (!Uri.TryCreate(StreamTarget.NormalizeServer(server), UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return ("", 0);
        int port = u.IsDefaultPort || u.Port <= 0 ? (u.Scheme == "rtmps" ? 443 : 1935) : u.Port;
        return (u.Host, port);
    }
}

/// <summary>Latencia al servidor de entrada: abre y cierra conexiones TCP (no manda nada, no publica).</summary>
public static class LatencyProbe
{
    public static async Task<List<double?>> RunAsync(string host, int port, int count = 10, int gapMs = 200, int timeoutMs = 2000,
        Func<string, int, CancellationToken, ValueTask<Socket>>? connect = null, CancellationToken ct = default)
    {
        var list = new List<double?>();
        if (string.IsNullOrEmpty(host) || port <= 0) return list;
        // La dirección se resuelve una vez: la latencia no incluye el DNS.
        IPAddress[] addrs;
        try { addrs = await Dns.GetHostAddressesAsync(host, ct); }
        catch { return Enumerable.Repeat<double?>(null, count).ToList(); }
        for (int i = 0; i < count && !ct.IsCancellationRequested; i++)
        {
            if (i > 0) await Task.Delay(gapMs, ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            var sw = Stopwatch.StartNew();
            try
            {
                if (connect != null) { using var s = await connect(host, port, cts.Token); }
                else
                {
                    using var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    await s.ConnectAsync(addrs, port, cts.Token);
                }
                list.Add(sw.Elapsed.TotalMilliseconds);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { list.Add(null); }
        }
        return list;
    }
}

/// <summary>
/// Subida por HTTP a un punto neutral, en una sola conexión (como RTMP). Cada envío dura ~0.75 s; se le resta la ida y
/// vuelta de un envío vacío. Para antes de tiempo si ya pasó <c>stopAboveKbps</c> o si ya mandó <c>maxBytes</c>.
/// </summary>
public static class UploadProbe
{
    /// <summary>El mismo punto que usa speed.cloudflare.com para medir la subida (devuelve 200 y descarta lo recibido).</summary>
    public const string DefaultEndpoint = "https://speed.cloudflare.com/__up";

    public static async Task<List<double>> RunAsync(Uri endpoint, TimeSpan duration, double stopAboveKbps = 0, long maxBytes = 60L << 20,
        HttpMessageHandler? handler = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var samples = new List<double>();
        handler ??= new SocketsHttpHandler { MaxConnectionsPerServer = 1, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };
        // Cada envío dura ~0.75 s: si uno pasa de 6 s, el punto de medición no contesta y se falla rápido (DeepSeek).
        using var http = new HttpClient(handler, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(6) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("StreamerPro4", "1"));
        var data = new byte[16 << 20];
        Random.Shared.NextBytes(data);

        async Task<double> Post(int size)
        {
            using var content = new ByteArrayContent(data, 0, size);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var sw = Stopwatch.StartNew();
            using var resp = await http.PostAsync(endpoint, content, ct);
            resp.EnsureSuccessStatusCode();
            return sw.Elapsed.TotalSeconds;
        }

        // Ida y vuelta (y la conexión TLS ya abierta) con envíos chiquitos.
        await Post(1);
        double rtt = Math.Min(await Post(1), await Post(1));

        int size = 256 << 10;
        long sent = 0;
        var total = Stopwatch.StartNew();
        while (total.Elapsed < duration && sent < maxBytes && !ct.IsCancellationRequested)
        {
            double t = await Post(size);
            sent += size;
            double eff = Math.Max(t - rtt, t * 0.5);
            double kbps = size * 8 / eff / 1000;
            samples.Add(kbps);
            progress?.Report(kbps);
            if (stopAboveKbps > 0 && samples.Count >= 4 && ConnectionAdvisor.Percentile(samples.Skip(1).ToList(), 0.2) > stopAboveKbps) break;
            // El próximo envío dura ~0.75 s a esta velocidad.
            size = (int)Math.Clamp(kbps * 1000 / 8 * 0.75, 64 << 10, data.Length);
        }
        return samples;
    }
}
