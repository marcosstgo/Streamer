namespace StreamerPro4.Core;

/// <summary>Lo que salió de medir la conexión (subida, latencia, cuadros) antes de pasarlo por <see cref="ConnectionAdvisor"/>.</summary>
public sealed record ConnectionSamples
{
    /// <summary>Subida medida, en kbps, una muestra por intervalo (en orden).</summary>
    public IReadOnlyList<double> UploadKbps { get; init; } = Array.Empty<double>();
    /// <summary>Latencias en ms al servidor de entrada; null = la conexión falló o no contestó a tiempo.</summary>
    public IReadOnlyList<double?> RttMs { get; init; } = Array.Empty<double?>();
    /// <summary>Solo en la prueba RTMP: cuadros enviados y perdidos.</summary>
    public int FramesSent { get; init; }
    public int FramesDropped { get; init; }
    /// <summary>Solo en la prueba RTMP: el bitrate total al que se probó (0 = prueba HTTP, sin techo).</summary>
    public double ProbeCeilingKbps { get; init; }
}

[Flags]
public enum ConnectionIssues
{
    None = 0,
    /// <summary>La subida sube y baja mucho (desviación / promedio &gt; 0.25).</summary>
    Unstable = 1,
    /// <summary>Al final de la prueba subía menos que al principio.</summary>
    Dropping = 2,
    /// <summary>Latencia &gt; 150 ms.</summary>
    HighLatency = 4,
    /// <summary>Variación de la latencia &gt; 30 ms.</summary>
    Jitter = 8,
    /// <summary>Alguna conexión al servidor falló.</summary>
    Loss = 16,
    /// <summary>Se perdieron cuadros en la prueba RTMP.</summary>
    DroppedFrames = 32,
    /// <summary>No alcanza para 1500 kbps de video.</summary>
    TooSlow = 64,
    /// <summary>El bitrate que tiene puesto es más de lo que aguanta la conexión.</summary>
    CurrentTooHigh = 128,
    /// <summary>No hubo muestras de subida suficientes.</summary>
    NoData = 256,
}

public enum ConnectionVerdict { Good, Fair, Bad, Unknown }

public sealed record ConnectionReport
{
    public ConnectionVerdict Verdict { get; init; }
    public ConnectionIssues Issues { get; init; }
    /// <summary>Subida que se logra el 80 % del tiempo (kbps).</summary>
    public double StableKbps { get; init; }
    /// <summary>La prueba RTMP no se saturó: la subida es «al menos» <see cref="StableKbps"/>.</summary>
    public bool AtLeast { get; init; }
    public double PeakKbps { get; init; }
    /// <summary>Desviación / promedio de las muestras de subida.</summary>
    public double Variation { get; init; }
    public double? LatencyMs { get; init; }
    public double? JitterMs { get; init; }
    /// <summary>Conexiones fallidas / intentadas (0..1).</summary>
    public double LossRatio { get; init; }
    /// <summary>Cuadros perdidos / enviados (0..1), solo prueba RTMP.</summary>
    public double DroppedRatio { get; init; }
    /// <summary>Margen que se dejó (0.25 o 0.30).</summary>
    public double Margin { get; init; }
    /// <summary>Bitrate de video recomendado (kbps); 0 si no hubo datos.</summary>
    public int RecommendedKbps { get; init; }
    /// <summary>Vale la pena cambiar: lo actual pasa del recomendado, o el recomendado es ≥ 10 % más alto.</summary>
    public bool SuggestChange { get; init; }
}

/// <summary>
/// La lógica de la recomendación (docs/bitrate-dinamico.md, sección 4). Pura y sin red: se prueba con muestras inventadas.
/// </summary>
public static class ConnectionAdvisor
{
    public const double BaseMargin = 0.25, ExtraMargin = 0.30;
    public const int MinVideoKbps = 500, GoodVideoKbps = 1500;
    public const double UnstableVariation = 0.25, JitterLimitMs = 30, HighLatencyMs = 150;

    public static ConnectionReport Analyze(ConnectionSamples s, int audioKbps, int platformMaxKbps, int currentKbps)
    {
        var issues = ConnectionIssues.None;

        // Latencia, variación y pérdida.
        var ok = s.RttMs.Where(r => r.HasValue).Select(r => r!.Value).ToList();
        double loss = s.RttMs.Count == 0 ? 0 : (double)(s.RttMs.Count - ok.Count) / s.RttMs.Count;
        double? latency = ok.Count > 0 ? Percentile(ok, 0.5) : null;
        double? jitter = ok.Count > 1 ? ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b - a)).Average() : null;
        if (loss > 0) issues |= ConnectionIssues.Loss;
        if (jitter > JitterLimitMs) issues |= ConnectionIssues.Jitter;
        if (latency > HighLatencyMs) issues |= ConnectionIssues.HighLatency;

        double dropped = s.FramesSent > 0 ? (double)s.FramesDropped / s.FramesSent : 0;
        if (s.FramesDropped > 0) issues |= ConnectionIssues.DroppedFrames;

        // Subida: sin la primera muestra (arranque lento de TCP).
        var up = s.UploadKbps.Count > 1 ? s.UploadKbps.Skip(1).ToList() : s.UploadKbps.ToList();
        up = up.Where(x => x >= 0 && double.IsFinite(x)).ToList();
        if (up.Count < 3)
        {
            return new ConnectionReport
            {
                Verdict = ConnectionVerdict.Unknown, Issues = issues | ConnectionIssues.NoData,
                LatencyMs = latency, JitterMs = jitter, LossRatio = loss, DroppedRatio = dropped,
            };
        }

        // Prueba RTMP saturada (se mandó más de lo que la red da): libobs bota cuadros y vacía su cola, y lo enviado por
        // segundo sube y baja en ciclos de varios segundos aunque la red esté pareja (CI, run 50656387172: con 2500 de techo
        // las muestras iban 3465, 2449, 1426, 648, 3350…). Ahí la capacidad es el PROMEDIO, y la variación se mide en
        // tramos de 2 s; botar cuadros es lo esperado y no cuenta como red inestable.
        bool saturated = s.ProbeCeilingKbps > 0 && Percentile(up, 0.5) < 0.9 * s.ProbeCeilingKbps;
        var series = saturated ? Pairs(up) : up;
        double mean = series.Average();
        double variation = mean > 0 && series.Count > 1 ? Math.Sqrt(series.Sum(x => (x - mean) * (x - mean)) / series.Count) / mean : 0;
        double stable = saturated ? up.Average() : Percentile(up, 0.2);
        double peak = up.Max();
        if (variation > UnstableVariation) issues |= ConnectionIssues.Unstable;

        // ¿Bajando? El último tercio contra el primero.
        int third = Math.Max(1, series.Count / 3);
        double first = series.Take(third).Average(), last = series.Skip(series.Count - third).Average();
        if (series.Count >= 6 && last < 0.8 * first)
        {
            issues |= ConnectionIssues.Dropping;
            var tail = series.Skip(series.Count - third).ToList();
            stable = Math.Min(stable, saturated ? tail.Average() : Percentile(tail, 0.2));
        }

        // Prueba RTMP que no se saturó: la red da por lo menos el techo.
        bool reachedCeiling = s.ProbeCeilingKbps > 0 && !saturated && stable >= 0.9 * s.ProbeCeilingKbps;
        bool atLeast = reachedCeiling && s.FramesDropped == 0;
        if (atLeast) stable = Math.Max(stable, s.ProbeCeilingKbps);

        var roughFlags = ConnectionIssues.Unstable | ConnectionIssues.Jitter | ConnectionIssues.Loss | ConnectionIssues.Dropping;
        if (!saturated) roughFlags |= ConnectionIssues.DroppedFrames;
        // Con subida de sobra (aun con 30 % de margen da 1.5 veces el máximo de la plataforma), la variación no importa:
        // en el CI una subida de 450-1250 Mbps salía «regular» por variar 37 %.
        bool ample = platformMaxKbps > 0 && stable * (1 - ExtraMargin) - audioKbps >= 1.5 * platformMaxKbps;
        if (ample) issues &= ~ConnectionIssues.Unstable;
        bool rough = !ample && (issues & roughFlags) != 0;
        double margin = rough ? ExtraMargin : BaseMargin;

        double video = stable * (1 - margin) - Math.Max(0, audioKbps);
        int rec = (int)(Math.Floor(video / 100) * 100);
        if (platformMaxKbps > 0) rec = Math.Min(rec, platformMaxKbps);
        rec = Math.Max(MinVideoKbps, rec);

        if (video < GoodVideoKbps) issues |= ConnectionIssues.TooSlow;
        if (currentKbps > 0 && currentKbps > rec) issues |= ConnectionIssues.CurrentTooHigh;

        ConnectionVerdict verdict;
        if ((issues & ConnectionIssues.TooSlow) != 0 || loss >= 0.2 || (!saturated && dropped >= 0.05)) verdict = ConnectionVerdict.Bad;
        else if (rough || (issues & (ConnectionIssues.CurrentTooHigh | ConnectionIssues.HighLatency)) != 0) verdict = ConnectionVerdict.Fair;
        else verdict = ConnectionVerdict.Good;

        // Bajar siempre que lo actual pase de lo que aguanta; subir solo si vale la pena (≥ 10 %).
        bool change = currentKbps <= 0 || currentKbps > rec || rec - currentKbps >= 0.1 * currentKbps;

        return new ConnectionReport
        {
            Verdict = verdict, Issues = issues, StableKbps = Math.Round(stable), AtLeast = atLeast, PeakKbps = Math.Round(peak),
            Variation = Math.Round(variation, 3), LatencyMs = latency is { } l ? Math.Round(l, 1) : null,
            JitterMs = jitter is { } j ? Math.Round(j, 1) : null, LossRatio = loss, DroppedRatio = dropped,
            Margin = margin, RecommendedKbps = rec, SuggestChange = change,
        };
    }

    /// <summary>Promedios de a dos muestras seguidas (tramos de 2 s).</summary>
    static List<double> Pairs(List<double> v)
    {
        var r = new List<double>();
        for (int i = 0; i + 1 < v.Count; i += 2) r.Add((v[i] + v[i + 1]) / 2);
        if (v.Count % 2 == 1) r.Add(v[^1]);
        return r;
    }

    /// <summary>Percentil con interpolación lineal (p entre 0 y 1).</summary>
    public static double Percentile(IReadOnlyList<double> values, double p)
    {
        if (values.Count == 0) return 0;
        var v = values.OrderBy(x => x).ToArray();
        double pos = (v.Length - 1) * Math.Clamp(p, 0, 1);
        int lo = (int)Math.Floor(pos), hi = (int)Math.Ceiling(pos);
        return v[lo] + (v[hi] - v[lo]) * (pos - lo);
    }
}
