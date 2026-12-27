namespace StreamerPro4.Obs;

/// <summary>
/// Un turno para conectar por RTMPS. Cuando dos salidas (el horizontal y el vertical) hacían el saludo TLS a la vez dentro
/// de libobs, a veces una o las dos fallaban («TLS_Connect failed: -0x6e») y se caía a RTMP sin cifrar.
/// Quien tiene el turno lo suelta al conectar, al fallar o al parar. Nadie espera más de <paramref name="maxWait"/>: pasado
/// ese tiempo se le quita al anterior (un servidor que no contesta no puede dejar a las demás sin salir).
/// </summary>
public sealed class TlsTurn(TimeSpan maxWait)
{
    readonly object _lock = new();
    long _holder, _last;

    /// <summary>Espera el turno y devuelve su número; 0 si <paramref name="cancelled"/> dijo que ya no hace falta.</summary>
    public long Take(Func<bool> cancelled)
    {
        long deadline = Environment.TickCount64 + (long)maxWait.TotalMilliseconds;
        lock (_lock)
        {
            while (_holder != 0 && !cancelled())
            {
                long left = deadline - Environment.TickCount64;
                if (left <= 0) break;
                Monitor.Wait(_lock, (int)Math.Min(left, 50));
            }
            return cancelled() ? 0 : _holder = ++_last;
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
