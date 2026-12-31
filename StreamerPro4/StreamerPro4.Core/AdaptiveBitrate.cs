namespace StreamerPro4.Core;

/// <summary>
/// «Bajar la calidad si el internet se traba»: decide el bitrate del codificador mirando la cola de envío una vez por
/// segundo. No usa el de libobs (dyn_bitrate) porque ese deja de botar cuadros y el directo se atrasa sin límite
/// (docs/bitrate-dinamico.md, sección 5). Aquí el bote de cuadros sigue como red de seguridad.
/// Solo hace cuentas: quien lo usa le pasa los números y aplica lo que devuelve.
/// </summary>
public sealed class AdaptiveBitrate
{
    /// <summary>Cola (ms) desde la que se baja, y cola por debajo de la cual se cuenta como vacía.</summary>
    public const double HighQueueMs = 400, LowQueueMs = 100;
    /// <summary>Entre bajadas se espera a ver el efecto; para subir, la cola tiene que llevar un rato vacía.</summary>
    public const double DownEverySec = 2, FirstUpSec = 8, UpEverySec = 4;
    /// <summary>Un nivel que ya se trabó no se vuelve a probar antes de esto; cada vez que falla, el doble, con tope: si el internet mejora, no se queda
    /// abajo minutos enteros (probar de más cuesta menos de un segundo de cola, sin botar cuadros).</summary>
    public const double RetrySec = 10, MaxRetrySec = 30;

    readonly int _audio;
    double _lastDown = double.NegativeInfinity, _lastUp = double.NegativeInfinity, _calmSince = double.NaN, _lastQueue;
    double _blockedUntil = double.NegativeInfinity, _retry = RetrySec;
    int _blocked = int.MaxValue;

    public AdaptiveBitrate(int videoKbps, int audioKbps)
    {
        Original = Current = videoKbps;
        _audio = audioKbps;
        Floor = Math.Min(videoKbps, Math.Max(500, RoundDown(videoKbps * 0.25)));
    }

    public int Original { get; }
    public int Current { get; private set; }
    /// <summary>De aquí no baja: si la red no da ni para esto, se botan cuadros como siempre.</summary>
    public int Floor { get; }
    public bool Lowered => Current < Original;

    static int RoundDown(double kbps) => (int)(kbps / 100) * 100;

    /// <summary>
    /// Un segundo más. <paramref name="sentKbps"/> = lo que salió de verdad (video y audio) en ese segundo;
    /// <paramref name="dropped"/> = cuadros botados en ese segundo. Devuelve el bitrate nuevo, o null si se queda igual.
    /// </summary>
    public int? Step(double now, double queueMs, double sentKbps, int dropped)
    {
        bool draining = queueMs < _lastQueue * 0.95 && dropped == 0;
        _lastQueue = queueMs;
        if (queueMs >= HighQueueMs || dropped > 0)
        {
            _calmSince = double.NaN;
            if (Current <= Floor || draining || now - _lastDown < DownEverySec) return null;
            // La última subida fue la que lo trabó (si apenas no cabe, la cola tarda en crecer): ese nivel se deja quieto un rato.
            if (_lastUp > _lastDown && now - _lastUp < 60)
            {
                _retry = _blocked == Current ? Math.Min(MaxRetrySec, _retry * 2) : RetrySec;
                _blocked = Current;
                _blockedUntil = now + _retry;
            }
            _lastDown = now;
            // Por debajo de lo que pasa, para que la cola se vacíe; al estimado justo no se vacía nunca.
            Current = Math.Max(Floor, RoundDown(Math.Min(Current * 0.8, sentKbps * 0.75 - _audio)));
            return Current;
        }
        if (queueMs > LowQueueMs) { _calmSince = double.NaN; return null; }
        if (double.IsNaN(_calmSince)) _calmSince = now;
        if (!Lowered || now - _calmSince < FirstUpSec || now - _lastUp < UpEverySec) return null;
        // Ya pasó el nivel que se trababa: el internet mejoró de verdad y se sube con pasos dobles.
        double part = Current >= _blocked ? 0.2 : 0.1;
        int next = Math.Min(Original, Current + Math.Max(100, RoundDown(Original * part)));
        if (next >= _blocked && now < _blockedUntil) return null;
        _lastUp = now;
        Current = next;
        return Current;
    }

    /// <summary>La conexión se cayó o volvió: lo medido hasta aquí ya no dice nada (el bitrate se queda como estaba).</summary>
    public void Interrupted() { _calmSince = double.NaN; _lastQueue = 0; }
}
