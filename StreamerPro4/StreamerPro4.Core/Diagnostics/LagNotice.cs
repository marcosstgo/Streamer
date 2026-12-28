namespace StreamerPro4.Core;

/// <summary>
/// El aviso «con retraso» junto a los fps: sale solo si el dibujo se atrasa SEGUIDO, no por un tirón suelto (abrir un
/// juego, prender la cámara). Mira los últimos 10 s; una vez sale, se queda hasta que pasan 5 s sin atrasos.
/// </summary>
public sealed class LagNotice
{
    public const double WindowSeconds = 10, ClearSeconds = 5;
    /// <summary>Para avisar: atrasos en al menos 3 medidas distintas (una por segundo) y el 2 % de los cuadros o más.</summary>
    public const int MinMeasures = 3;
    public const double MinPercent = 2;

    readonly Queue<(double At, long Lagged, long Total)> _window = new();
    uint _lastLagged, _lastTotal;
    bool _started, _on;
    double _lastBad = double.NegativeInfinity;

    /// <summary>Los contadores del motor en este momento. Devuelve el % de cuadros atrasados si hay que avisar; si no, null.</summary>
    public double? Add(uint lagged, uint total, double now)
    {
        // El motor se volvió a prender (cambio de fps o de tamaño): cuenta desde cero.
        if (!_started || lagged < _lastLagged || total < _lastTotal)
        {
            _started = true; _on = false; _window.Clear();
            (_lastLagged, _lastTotal) = (lagged, total);
            return null;
        }
        long bad = lagged - _lastLagged, all = total - _lastTotal;
        (_lastLagged, _lastTotal) = (lagged, total);
        _window.Enqueue((now, bad, all));
        while (_window.Count > 0 && now - _window.Peek().At >= WindowSeconds) _window.Dequeue();
        if (bad > 0) _lastBad = now;

        long badSum = 0, allSum = 0;
        int measures = 0;
        foreach (var w in _window) { badSum += w.Lagged; allSum += w.Total; if (w.Lagged > 0) measures++; }
        double pct = 100.0 * badSum / Math.Max(1, allSum);
        if (!_on) _on = measures >= MinMeasures && pct >= MinPercent;
        else if (now - _lastBad >= ClearSeconds) { _on = false; _window.Clear(); }
        return _on ? Math.Min(100, pct) : null;
    }
}
