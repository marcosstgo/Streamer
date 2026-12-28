namespace StreamerPro4.Core.Diagnostics;

/// <summary>
/// Vigilante del cierre: si lo que vigila no termina en <c>limit</c>, llama una vez a <c>onStall</c> con el último paso
/// anotado. Sirve para el final del apagado (soltar fuentes y apagar libobs): si un controlador se traba ahí, la ventana
/// se quedaba congelada para siempre y había que matarla con el Administrador de tareas.
/// Un solo reloj de una vez, solo mientras dura el apagado: nada mientras la app corre.
/// </summary>
public sealed class StallGuard : IDisposable
{
    readonly Timer _timer;
    readonly Action<string> _onStall;
    readonly object _gate = new();
    string _step = "inicio";
    bool _done;

    public StallGuard(TimeSpan limit, Action<string> onStall)
    {
        _onStall = onStall;
        _timer = new Timer(_ => Fire(), null, limit, Timeout.InfiniteTimeSpan);
    }

    /// <summary>En qué paso va (para decir en el registro dónde se trabó).</summary>
    public void Step(string name)
    {
        lock (_gate) _step = name;
    }

    /// <summary>¿Ya saltó?</summary>
    public bool Fired { get; private set; }

    void Fire()
    {
        string step;
        lock (_gate)
        {
            if (_done) return;
            _done = true;
            Fired = true;
            step = _step;
        }
        try { _onStall(step); } catch { /* el vigilante nunca tumba nada por su cuenta */ }
    }

    /// <summary>Terminó a tiempo: el vigilante ya no salta.</summary>
    public void Dispose()
    {
        lock (_gate) _done = true;
        _timer.Dispose();
    }
}
