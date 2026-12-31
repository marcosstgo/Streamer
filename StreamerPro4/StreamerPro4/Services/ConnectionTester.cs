using System.Diagnostics;
using System.Net.Http;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>Resultado completo de la prueba de conexión (lo medido + la recomendación).</summary>
public sealed record ConnectionTestResult(ConnectionTestPlan Plan, ConnectionSamples Samples, ConnectionReport Report, string? Error, double Seconds);

/// <summary>
/// La prueba de conexión (docs/bitrate-dinamico.md, sección 3): latencia al servidor de entrada + subida (RTMP real si la
/// plataforma tiene modo de prueba, si no HTTP neutral). No publica en el canal del usuario. Solo cuando no está en vivo.
/// </summary>
public static class ConnectionTester
{
    public static async Task<ConnectionTestResult> RunAsync(ObsEngine engine, ConnectionTestPlan plan, int audioKbps, int platformMaxKbps,
        int currentKbps, string encoderPreference, string x264Preset, IProgress<string>? progress = null, CancellationToken ct = default,
        Uri? httpEndpoint = null, HttpMessageHandler? httpHandler = null, int rtmpSeconds = 15)
    {
        var sw = Stopwatch.StartNew();
        string? error = null;
        progress?.Report(L.T("s.red.progreso.latencia"));
        List<double?> rtt;
        try { rtt = await LatencyProbe.RunAsync(plan.IngestHost, plan.IngestPort, ct: ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { rtt = new(); error = ex.Message; }

        var samples = new ConnectionSamples { RttMs = rtt };
        if (plan.Method == UploadMethod.Rtmp && plan.RtmpServer != null && plan.RtmpKey != null)
        {
            progress?.Report(L.T("s.red.progreso.rtmp"));
            var (up, sent, dropped, err) = await RtmpProbeAsync(engine, plan.RtmpServer, plan.RtmpKey, plan.CeilingKbps - audioKbps, audioKbps,
                encoderPreference, x264Preset, rtmpSeconds, ct);
            error ??= err;
            samples = samples with { UploadKbps = up, FramesSent = sent, FramesDropped = dropped, ProbeCeilingKbps = plan.CeilingKbps };
        }
        else
        {
            progress?.Report(L.T("s.red.progreso.http"));
            try
            {
                var up = await UploadProbe.RunAsync(httpEndpoint ?? new Uri(UploadProbe.DefaultEndpoint), TimeSpan.FromSeconds(8),
                    stopAboveKbps: plan.CeilingKbps * 1.5, handler: httpHandler, ct: ct);
                samples = samples with { UploadKbps = up };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { error ??= ex.Message; }
        }
        var report = ConnectionAdvisor.Analyze(samples, audioKbps, platformMaxKbps, currentKbps);
        AppLog.Info($"Prueba de conexión ({plan.Method}, {plan.IngestHost}:{plan.IngestPort}): {report.Verdict}, estable {report.StableKbps}{(report.AtLeast ? "+" : "")} kbps, " +
                    $"latencia {report.LatencyMs?.ToString("0") ?? "?"} ms, jitter {report.JitterMs?.ToString("0") ?? "?"} ms, pérdida {report.LossRatio:P0}, " +
                    $"cuadros perdidos {samples.FramesDropped}/{samples.FramesSent}, recomendado {report.RecommendedKbps} kbps ({report.Issues}){(error != null ? $" — error: {error}" : "")}");
        return new ConnectionTestResult(plan, samples, report, error, sw.Elapsed.TotalSeconds);
    }

    /// <summary>Transmite con el lienzo y el codificador reales a un destino de prueba y mide cada segundo lo enviado.</summary>
    public static async Task<(List<double> Up, int Sent, int Dropped, string? Error)> RtmpProbeAsync(ObsEngine engine, string server, string key,
        int videoKbps, int audioKbps, string encoderPreference, string x264Preset, int seconds, CancellationToken ct)
    {
        var up = new List<double>();
        using var stream = new ObsStream(engine);
        var req = new StreamRequest
        {
            Server = server, StreamKey = key, VideoBitrateKbps = Math.Max(500, videoKbps), AudioBitrateKbps = audioKbps,
            EncoderPreference = encoderPreference, X264Preset = x264Preset, Reconnect = false, Tag = "-prueba",
            // El mismo umbral que en vivo (2 s): con 700 ms libobs vaciaba la cola en cada bote y lo enviado no llenaba la
            // red (CI, run 50656387172); con 2 s la red se mantiene llena y lo enviado es la capacidad.
            DropThresholdMs = 2000,
        };
        if (!await Task.Run(() => stream.Start(req), ct)) return (up, 0, 0, stream.LastError ?? "no arrancó");
        try
        {
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed.TotalSeconds < 10)
            {
                var st = await Task.Run(stream.GetStats, ct);
                if (st.Active && st.TotalBytes > 0) break;
                if (stream.Events.TryPeek(out var ev) && ev.Kind == StreamEventKind.Stopped)
                    return (up, 0, 0, StreamEvent.DescribeStopCode(ev.Code));
                await Task.Delay(200, ct);
            }
            var first = await Task.Run(stream.GetStats, ct);
            ulong last = first.TotalBytes;
            var clock = Stopwatch.StartNew();
            double lastT = 0;
            for (int i = 0; i < seconds; i++)
            {
                await Task.Delay(1000, ct);
                var s = await Task.Run(stream.GetStats, ct);
                if (!s.Active) return (up, s.TotalFrames - first.TotalFrames, s.DroppedFrames - first.DroppedFrames, stream.ReadLastError() ?? "se cortó");
                double t = clock.Elapsed.TotalSeconds;
                up.Add((s.TotalBytes - last) * 8 / 1000.0 / Math.Max(0.2, t - lastT));
                last = s.TotalBytes; lastT = t;
            }
            var end = await Task.Run(stream.GetStats, ct);
            return (up, end.TotalFrames - first.TotalFrames, end.DroppedFrames - first.DroppedFrames, null);
        }
        finally { await Task.Run(stream.Stop); }
    }
}
