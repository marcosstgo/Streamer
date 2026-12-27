namespace StreamerPro4.Obs;

/// <summary>
/// Un turno para conectar por RTMPS. Cuando dos salidas (el horizontal y el vertical) hacían el saludo TLS a la vez dentro
/// de libobs, a veces una o las dos fallaban («TLS_Connect failed: -0x6e») y se caía a RTMP sin cifrar.
/// Quien tiene el turno lo suelta al conectar, al fallar o al parar. Nadie lo tiene más de <paramref name="maxWait"/>: pasado
/// ese tiempo se lo lleva UNA de las que esperan, y las demás cuentan de nuevo (un servidor que no contesta no puede dejar a las demás sin salir).
/// </summary>
public sealed class TlsTurn(TimeSpan maxWait)
{
    readonly object _lock = new();
    long _holder, _last, _since;

    /// <summary>Espera el turno y devuelve su número; 0 si <paramref name="cancelled"/> dijo que ya no hace falta.</summary>
    public long Take(Func<bool> cancelled)
    {
        lock (_lock)
        {
            while (_holder != 0 && !cancelled())
            {
                long left = _since + (long)maxWait.TotalMilliseconds - Environment.TickCount64;
                if (left <= 0) break;
                Monitor.Wait(_lock, (int)Math.Min(left, 50));
            }
            if (cancelled()) return 0;
            _since = Environment.TickCount64;
            return _holder = ++_last;
        }
    }

    /// <summary>Lo suelta. Si ya era de otro (o es 0), no hace nada.</summary>
    public void Release(long turn)
    {
        if (turn == 0) return;
        lock (_lock)
        {
            if (_holder != turn) return;
            _holder = 0;
            Monitor.PulseAll(_lock);
        }
    }
}
