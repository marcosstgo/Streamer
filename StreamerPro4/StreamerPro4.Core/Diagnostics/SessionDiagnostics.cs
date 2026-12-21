using System.Text.Json.Nodes;

namespace StreamerPro4.Core.Diagnostics;

/// <summary>Un evento importante de la sesión (error, aviso, reconexión, pico de cuadros…).</summary>
public sealed record DiagEvent(DateTime Time, string Kind, string Text);

/// <summary>
/// Resumen de la sesión para el informe: contadores y los últimos eventos importantes. Vive en memoria (unos cientos
/// de bytes) y se llena desde lo que la app ya hace (Actividad, el reloj de 1 s que ya existe); no agrega relojes ni
/// hilos. Solo sale de la PC si la persona manda un informe.
/// </summary>
public sealed class SessionDiagnostics
{
    public const int MaxEvents = 40;

    readonly object _gate = new();
    readonly LinkedList<DiagEvent> _events = new();
    readonly DateTime _started;

    public SessionDiagnostics(DateTime? now = null) { _started = now ?? DateTime.Now; }

    public int StreamsStarted { get; private set; }
    public int Reconnects { get; private set; }
    public int Disconnects { get; private set; }
    public int Errors { get; private set; }
    public int Warnings { get; private set; }
    public int RecordingFailures { get; private set; }
    public double LiveSeconds { get; private set; }
    public ulong BytesSent { get; private set; }
    public long FramesSent { get; private set; }
    public long FramesDropped { get; private set; }
    /// <summary>Peor pico (en 10 s) de cada tipo: red (perdidos), render (con retraso), codificación (saltados).</summary>
    public int WorstDroppedSpike { get; private set; }
    public int WorstLaggedSpike { get; private set; }
    public int WorstSkippedSpike { get; private set; }

    /// <summary>error, aviso, en-vivo, reconexion, caida, pico, grabacion, codificador, inicio…</summary>
    public void Add(string kind, string text, DateTime? now = null)
    {
        lock (_gate)
        {
            if (kind == "error") Errors++;
            else if (kind is "aviso" or "pico") Warnings++;
            _events.AddLast(new DiagEvent(now ?? DateTime.Now, kind, text.Length > 500 ? text[..500] : text));
            while (_events.Count > MaxEvents) _events.RemoveFirst();
        }
    }

    public void StreamStarted() { lock (_gate) StreamsStarted++; }
    public void Reconnecting() { lock (_gate) Reconnects++; }
    public void Disconnected() { lock (_gate) Disconnects++; }
    public void RecordingFailed() { lock (_gate) RecordingFailures++; }

    public void StreamEnded(ulong bytes, long frames, long dropped, TimeSpan duration)
    {
        lock (_gate)
        {
            BytesSent += bytes; FramesSent += frames; FramesDropped += dropped;
            LiveSeconds += Math.Max(0, duration.TotalSeconds);
        }
    }

    public void Spike(string what, int count)
    {
        lock (_gate)
        {
            switch (what)
            {
                case SpikeWatch.Dropped: WorstDroppedSpike = Math.Max(WorstDroppedSpike, count); break;
                case SpikeWatch.Lagged: WorstLaggedSpike = Math.Max(WorstLaggedSpike, count); break;
                case SpikeWatch.Skipped: WorstSkippedSpike = Math.Max(WorstSkippedSpike, count); break;
            }
        }
    }

    public IReadOnlyList<DiagEvent> Events { get { lock (_gate) return _events.ToList(); } }

    public JsonObject ToJson(DateTime? now = null)
    {
        lock (_gate)
        {
            var ev = new JsonArray();
            foreach (var e in _events)
                ev.Add(new JsonObject { ["hora"] = e.Time.ToString("yyyy-MM-dd HH:mm:ss"), ["tipo"] = e.Kind, ["texto"] = e.Text });
            return new JsonObject
            {
                ["abierta_minutos"] = Math.Round(((now ?? DateTime.Now) - _started).TotalMinutes, 1),
                ["transmisiones"] = StreamsStarted,
                ["minutos_en_vivo"] = Math.Round(LiveSeconds / 60, 1),
                ["mb_enviados"] = Math.Round(BytesSent / 1048576.0, 1),
                ["cuadros_enviados"] = FramesSent,
                ["cuadros_perdidos"] = FramesDropped,
                ["perdidos_pct"] = FramesSent > 0 ? Math.Round(100.0 * FramesDropped / FramesSent, 2) : 0,
                ["reconexiones"] = Reconnects,
                ["caidas"] = Disconnects,
                ["fallas_grabacion"] = RecordingFailures,
                ["errores"] = Errors,
                ["avisos"] = Warnings,
                ["peor_pico_10s"] = new JsonObject
                {
                    ["perdidos_red"] = WorstDroppedSpike,
                    ["retraso_render"] = WorstLaggedSpike,
                    ["saltados_codificacion"] = WorstSkippedSpike,
                },
                ["eventos"] = ev,
            };
        }
    }
}

/// <summary>
/// Picos de cuadros perdidos (red), con retraso (render) o saltados (codificación): suma lo de cada segundo (del reloj
/// que ya existe) en ventanas de 10 s y avisa si una pasa del límite. Un aviso por tipo por minuto como mucho.
/// </summary>
public sealed class SpikeWatch
{
    public const string Dropped = "perdidos", Lagged = "retraso", Skipped = "saltados";
    public const double WindowSeconds = 10;
    public const double CooldownSeconds = 60;

    sealed class Bucket { public double Start = double.NaN; public long Bad; public long Total; public double LastAlert = double.NegativeInfinity; }
    readonly Dictionary<string, Bucket> _b = new() { [Dropped] = new(), [Lagged] = new(), [Skipped] = new() };

    /// <summary>Una ventana de 10 s que se cerró con un pico. <see cref="Alert"/> = avisar (no se avisó de este tipo en el último minuto).</summary>
    public readonly record struct Result(string What, long Bad, long Total, bool Alert);

    /// <summary>
    /// Suma lo de este segundo. Devuelve el pico si la ventana que se cerró pasó del límite: al menos 5 cuadros y 2 %
    /// de los de la ventana. null si no hubo pico o la ventana no se ha cerrado.
    /// </summary>
    public Result? Add(string what, long bad, long total, double nowSeconds)
    {
        var b = _b[what];
        if (double.IsNaN(b.Start)) b.Start = nowSeconds;
        if (bad > 0) b.Bad += bad;
        if (total > 0) b.Total += total;
        if (nowSeconds - b.Start < WindowSeconds) return null;
        long bb = b.Bad, tt = b.Total;
        b.Start = nowSeconds; b.Bad = 0; b.Total = 0;
        if (bb < 5 || bb < 0.02 * Math.Max(tt, 1)) return null;
        bool alert = nowSeconds - b.LastAlert >= CooldownSeconds;
        if (alert) b.LastAlert = nowSeconds;
        return new Result(what, bb, tt, alert);
    }

    public void Reset()
    {
        foreach (var b in _b.Values) { b.Start = double.NaN; b.Bad = 0; b.Total = 0; }
    }
}
