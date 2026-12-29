using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>
/// Mueve las muestras de una ventana (fondos, títulos): pide la hoja a la tarjeta fuera de la interfaz y la pinta en sus tarjetitas.
/// Va con la pantalla, no con un reloj aparte: así el movimiento sale parejo. Quietas y ya pintadas, no pide nada.
/// </summary>
public sealed class SamplePlayer
{
    /// <summary>Fuera de la interfaz, una a la vez: crea la hoja (la primera vez es null) o le pasa los cambios, y dice si algo se mueve. Null: todavía no hay qué enseñar (avisar con <see cref="Wake"/>).</summary>
    public delegate (ObsSampleSheet? Sheet, bool Moves) Prepare(ObsSampleSheet? sheet);

    readonly Window _window;
    readonly IReadOnlyList<WriteableBitmap> _cards;
    readonly Prepare _prepare;
    ObsSampleSheet? _sheet;
    int _stillFor;
    /// <summary>Tiempo entre cuadros (ms): fluidas (60 por segundo), o 30 si se está al aire.</summary>
    readonly double _pace;
    /// <summary>Hasta dónde puede bajar en una computadora apretada: 15 por segundo, o 5 si se está al aire.</summary>
    readonly double _slowest;
    double _next;
    /// <summary>Tarjetitas que se quedaron con el cuadro anterior porque la pantalla las estaba copiando, y cuántas veces se pintó cada una.</summary>
    readonly bool[] _stale;
    readonly int[] _written;
    readonly double[] _recent = new double[5];
    int _paints;
    bool _busy, _closed, _idle, _stopped;
    int _changes;
    Task _last = Task.CompletedTask;

    /// <summary>Cuántas veces se pintó la que menos (autotest).</summary>
    public int Painted => _written.Min();
    /// <summary>Lo que costó cada uno de los primeros cuadros (autotest).</summary>
    public List<double> Costs { get; } = new();
    /// <summary>Lo que cuesta un cuadro de todas (pedirlo y pintarlo), en ms (el del medio de los últimos).</summary>
    public double CostMs { get; private set; }

    /// <param name="onAir">Transmitiendo o grabando: van a la mitad de los cuadros.</param>
    public SamplePlayer(Window window, IReadOnlyList<WriteableBitmap> cards, bool onAir, Prepare prepare)
    {
        (_window, _cards, _prepare) = (window, cards, prepare);
        (_stale, _written) = (new bool[cards.Count], new int[cards.Count]);
        (_pace, _slowest) = onAir ? (1000 / 30.0, 1000 / 5.0) : (1000 / 60.0, 1000 / 15.0);
        window.Loaded += (_, _) => { if (!_closed) CompositionTarget.Rendering += Tick; };
        window.Closed += async (_, _) =>
        {
            _closed = true;
            CompositionTarget.Rendering -= Tick;
            await _last; // Paint nunca lanza
            if (_sheet is { } s) await Task.Run(s.Dispose);
        };
    }

    /// <summary>Cambió algo: que se vuelvan a pintar.</summary>
    public void Wake()
    {
        _changes++; _idle = false;
        if (_stopped && !_closed) { _stopped = false; CompositionTarget.Rendering += Tick; } // falló antes: con el cambio se intenta otra vez
    }

    /// <summary>Pide el próximo cuadro si el anterior ya llegó, y si a esta computadora le cuesta, baja solo el paso (nunca más de la cuarta parte del tiempo).</summary>
    void Tick(object? sender, EventArgs e)
    {
        if (_busy || _closed || _idle || _window.WindowState == WindowState.Minimized) return;
        double now = Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency, pace = Math.Clamp(CostMs * 4, _pace, _slowest);
        if (now < _next - 3) return; // las pantallas no caen exacto en 60
        _next = Math.Max(_next + pace, now);
        _busy = true;
        _last = Paint();
    }

    async Task Paint()
    {
        int changes = _changes;
        try
        {
            var (got, ms, still) = await Task.Run(Next);
            // Quietas: no se para hasta que todas tengan el último cuadro (las que falten se copian sin volver a pedirlo).
            bool pending = still && _sheet != null && _stale.Contains(true);
            _idle = still && !pending && changes == _changes;
            if (!got && !pending || _closed || _sheet is not { } s) return;
            long t = Stopwatch.GetTimestamp();
            for (int i = 0; i < _cards.Count; i++)
            {
                if (!got && !_stale[i]) continue;
                // Si la pantalla todavía está copiando esa tarjetita, WritePixels se quedaría esperando (~0.2 s) y trancaría la interfaz: queda para el próximo cuadro.
                if (_stale[i] = !_cards[i].TryLock(new Duration(TimeSpan.Zero))) continue;
                try { _cards[i].WritePixels(new Int32Rect(0, 0, s.Width, s.Height), s.Pixels, s.Width * 4, i * s.Height * s.Width * 4); _written[i]++; }
                finally { _cards[i].Unlock(); }
            }
            if (!got) return;
            double cost = ms + Ms(t);
            // El del medio de los últimos cinco: un cuadro suelto que se tardó no cuenta, y una computadora lenta de verdad baja el paso a los tres cuadros.
            _recent[_paints++ % _recent.Length] = cost;
            CostMs = _recent.Take(_paints).Order().ElementAt(Math.Min(_paints, _recent.Length) / 2);
            if (Costs.Count < 400) Costs.Add(cost);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"[muestras] no se pudieron dibujar: {ex.Message}");
            if (changes == _changes) { CompositionTarget.Rendering -= Tick; _stopped = true; } // si cambió algo mientras tanto, se intenta otra vez
        }
        finally { _busy = false; }
    }

    (bool got, double ms, bool still) Next()
    {
        (_sheet, bool moves) = _prepare(_sheet);
        if (_sheet == null) return (false, 0, true);
        if (moves) _stillFor = 0;
        if (_stillFor >= 4) return (false, 0, true);
        long t = Stopwatch.GetTimestamp();
        bool got = _sheet.Next();
        if (got) _stillFor++;
        return (got, Ms(t), false);
    }

    static double Ms(long since) => (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;
}
