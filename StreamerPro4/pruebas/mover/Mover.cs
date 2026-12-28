using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using StreamerPro4.Obs;

/// <summary>Una fuente en una escena: su clave (la misma clave en dos escenas = viaja), su caja en píxeles y si tapa todo el lienzo.</summary>
public readonly record struct Box(float X, float Y, float W, float H);
public sealed record Piece(string Key, ObsSource Source, Box Box);
/// <summary>Piezas de abajo hacia arriba y la escena de verdad que queda en el programa al terminar.</summary>
public sealed record Layout(string Name, IReadOnlyList<Piece> Pieces, ObsScene Scene);

/// <summary>
/// Prototipo de la transición «Mover». Mientras dura, el programa es una escena temporal con las fuentes de las dos escenas;
/// en cada cuadro (hilo de gráficos, sin asignar memoria) se mueve cada caja. Empieza igual a lo que se ve y termina igual a
/// la escena nueva, así que poner y quitar la temporal no se nota. Si llega otro cambio a mitad, arranca desde donde va.
/// </summary>
public sealed unsafe class Mover : IDisposable
{
    sealed class Moving { public string Key = ""; public ObsSource Src = null!; public IntPtr Item; public Box From, To, Now; public bool Leaves; }

    readonly ObsEngine _engine; readonly ObsCanvas? _canvas; readonly float _w, _h; readonly float _duration;
    readonly object _lock = new();
    readonly GCHandle _self;
    IntPtr _temp; Moving[] _items = Array.Empty<Moving>(); float _t; bool _running; int _turn;
    Layout? _current;
    public int Finished, Interrupted; public long TickTicks, Ticks, WorstTick; public double WorstStartMs;
    public bool Busy { get { lock (_lock) return _running || _temp != IntPtr.Zero; } }

    public Mover(ObsEngine engine, ObsCanvas? canvas, int w, int h, double seconds)
    {
        _engine = engine; _canvas = canvas; _w = w; _h = h; _duration = (float)seconds;
        _self = GCHandle.Alloc(this);
        engine.Invoke(() => obs_add_tick_callback(&OnTick, GCHandle.ToIntPtr(_self)));
    }

    public void Cut(Layout to) => _engine.Invoke(() => { DropTemp(to.Scene); _current = to; });

    public void Go(Layout to) => _engine.Invoke(() =>
    {
        long t0 = Stopwatch.GetTimestamp();
        // De dónde sale: lo que se ve ahora mismo (a mitad de otro viaje, donde va cada pieza).
        List<Moving> from;
        lock (_lock)
        {
            if (_running) Interrupted++;
            from = _temp != IntPtr.Zero ? _items.ToList()
                : (_current?.Pieces ?? Array.Empty<Piece>()).Select(p => new Moving { Key = p.Key, Src = p.Source, Now = p.Box }).ToList();
        }
        IntPtr temp = NewScene();
        var target = to.Pieces.ToDictionary(p => p.Key);
        bool covered = from.Any(m => Full(m.Now) && target.ContainsKey(m.Key)) ; // algo a pantalla completa se queda y viaja: lo de atrás ya puede estar
        var list = new List<Moving>();
        void Put(string key, ObsSource s, Box a, Box b, bool leaves)
        {
            IntPtr item = obs_scene_add(temp, SrcHandle(s));
            if (item == IntPtr.Zero) return;
            obs_sceneitem_addref(item);
            var m = new Moving { Key = key, Src = s, Item = item, From = a, To = b, Now = a, Leaves = leaves };
            Apply(m, a); list.Add(m);
        }
        // Lo grande que se va queda siempre al fondo, aunque vaya a mitad de camino: si no, taparía la cámara (se vio en la prueba).
        foreach (var m in from.Where(m => !target.ContainsKey(m.Key) && Big(m.Now))) Put(m.Key, m.Src, m.Now, Full(m.Now) ? m.Now : Outside(m.Now), true);
        var small = from.Where(m => !target.ContainsKey(m.Key) && !Big(m.Now)).ToList();
        bool smallPut = false;
        void Small() { if (smallPut) return; smallPut = true; foreach (var m in small) Put(m.Key, m.Src, m.Now, Outside(m.Now), true); }
        foreach (var p in to.Pieces)
        {
            var old = from.FirstOrDefault(m => m.Key == p.Key);
            bool full = Full(p.Box);
            if (!full) Small();
            if (old != null) Put(p.Key, p.Source, old.Now, p.Box, false);
            else Put(p.Key, p.Source, full ? (covered ? p.Box : new Box(p.Box.X, _h, p.Box.W, p.Box.H)) : Outside(p.Box), p.Box, false);
        }
        Small();
        IntPtr oldTemp; Moving[] oldItems;
        lock (_lock) { oldTemp = _temp; oldItems = _items; _temp = temp; _items = list.ToArray(); _t = 0; _running = true; _turn++; _current = to; }
        SetProgram(obs_scene_get_source(temp));
        Free(oldTemp, oldItems);
        WorstStartMs = Math.Max(WorstStartMs, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
    });

    IntPtr NewScene()
    {
        if (_canvas != null) return obs_canvas_scene_create(CanvasHandle(_canvas), "sp4-mover-v");
        IntPtr main = obs_get_main_canvas(); // con referencia
        try { return obs_canvas_scene_create(main, "sp4-mover"); } finally { obs_canvas_release(main); }
    }

    bool Big(Box b) => b.W >= _w - 1 && b.H >= _h - 1;
    bool Full(Box b) => b.X <= 1 && b.Y <= 1 && b.X + b.W >= _w - 1 && b.Y + b.H >= _h - 1;

    /// <summary>La misma caja, afuera por el borde más cercano.</summary>
    Box Outside(Box b)
    {
        float l = b.X + b.W, r = _w - b.X, u = b.Y + b.H, d = _h - b.Y, min = Math.Min(Math.Min(l, r), Math.Min(u, d));
        return min == r ? b with { X = _w } : min == l ? b with { X = -b.W } : min == d ? b with { Y = _h } : b with { Y = -b.H };
    }

    // Arranca rápido y frena suave.
    static float Ease(float t) { float u = MathF.Pow(t, 1.5f), k = 1 - u; return 1 - k * k * k * k; }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    static void OnTick(IntPtr me, float seconds)
    {
        if (GCHandle.FromIntPtr(me).Target is Mover m) m.Tick(seconds);
    }

    void Tick(float seconds)
    {
        long t0 = Stopwatch.GetTimestamp(); bool end = false; int turn = 0;
        lock (_lock)
        {
            if (!_running) return;
            float e = Ease(Math.Min(1, _t / _duration));
            foreach (var m in _items)
            {
                m.Now = new Box(m.From.X + (m.To.X - m.From.X) * e, m.From.Y + (m.To.Y - m.From.Y) * e, m.From.W + (m.To.W - m.From.W) * e, m.From.H + (m.To.H - m.From.H) * e);
                Apply(m, m.Now);
            }
            if (_t >= _duration) { _running = false; end = true; turn = _turn; }
            _t += Math.Min(seconds, 1 / 30f); // un tropiezo no hace brincar la imagen
        }
        long d = Stopwatch.GetTimestamp() - t0; TickTicks += d; Ticks++; if (d > WorstTick) WorstTick = d;
        if (end) _ = _engine.InvokeAsync(() =>
        {
            lock (_lock) if (turn != _turn || _running) return; // ya empezó otro
            DropTemp(_current!.Scene); Finished++;
        });
    }

    void DropTemp(ObsScene scene)
    {
        IntPtr old; Moving[] items;
        lock (_lock) { old = _temp; items = _items; _temp = IntPtr.Zero; _items = Array.Empty<Moving>(); _running = false; }
        SetProgram(SceneSource(scene));
        Free(old, items);
    }

    void SetProgram(IntPtr source) { if (_canvas == null) obs_set_output_source(0, source); else obs_canvas_set_channel(CanvasHandle(_canvas), 0, source); }

    static void Free(IntPtr scene, Moving[] items)
    {
        foreach (var m in items) if (m.Item != IntPtr.Zero) obs_sceneitem_release(m.Item);
        if (scene == IntPtr.Zero) return;
        obs_source_remove(obs_scene_get_source(scene)); obs_scene_release(scene);
    }

    static void Apply(Moving m, Box b)
    {
        float* pos = stackalloc float[2] { b.X, b.Y }; float* size = stackalloc float[2] { Math.Max(1, b.W), Math.Max(1, b.H) };
        obs_sceneitem_defer_update_begin(m.Item);
        obs_sceneitem_set_pos(m.Item, pos); obs_sceneitem_set_bounds_type(m.Item, 1); obs_sceneitem_set_bounds(m.Item, size);
        obs_sceneitem_defer_update_end(m.Item);
    }

    public void Dispose() { _engine.Invoke(() => { obs_remove_tick_callback(&OnTick, GCHandle.ToIntPtr(_self)); if (_current != null) DropTemp(_current.Scene); }); _self.Free(); }

    // La app no se toca: los punteros se leen por reflexión y las funciones se declaran aquí.
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static IntPtr SrcHandle(ObsSource s) => (IntPtr)typeof(ObsSource).GetProperty("Handle", Any)!.GetValue(s)!;
    static IntPtr CanvasHandle(ObsCanvas c) => (IntPtr)typeof(ObsCanvas).GetProperty("Handle", Any)!.GetValue(c)!;
    static IntPtr SceneSource(ObsScene s) => (IntPtr)typeof(ObsScene).GetProperty("SourceHandle", Any)!.GetValue(s)!;
    const string L = "obs";
    [DllImport(L)] static extern void obs_add_tick_callback(delegate* unmanaged[Cdecl]<IntPtr, float, void> f, IntPtr p);
    [DllImport(L)] static extern void obs_remove_tick_callback(delegate* unmanaged[Cdecl]<IntPtr, float, void> f, IntPtr p);
    [DllImport(L)] static extern IntPtr obs_get_main_canvas();
    [DllImport(L)] static extern void obs_canvas_release(IntPtr canvas);
    [DllImport(L)] static extern IntPtr obs_canvas_scene_create(IntPtr canvas, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(L)] static extern void obs_canvas_set_channel(IntPtr canvas, uint ch, IntPtr source);
    [DllImport(L)] static extern void obs_set_output_source(uint ch, IntPtr source);
    [DllImport(L)] static extern IntPtr obs_scene_get_source(IntPtr scene);
    [DllImport(L)] static extern IntPtr obs_scene_add(IntPtr scene, IntPtr source);
    [DllImport(L)] static extern void obs_scene_release(IntPtr scene);
    [DllImport(L)] static extern void obs_source_remove(IntPtr source);
    [DllImport(L)] static extern void obs_sceneitem_addref(IntPtr i);
    [DllImport(L)] static extern void obs_sceneitem_release(IntPtr i);
    [DllImport(L)] static extern void obs_sceneitem_set_pos(IntPtr i, float* v);
    [DllImport(L)] static extern void obs_sceneitem_set_bounds(IntPtr i, float* v);
    [DllImport(L)] static extern void obs_sceneitem_set_bounds_type(IntPtr i, int t);
    [DllImport(L)] static extern void obs_sceneitem_defer_update_begin(IntPtr i);
    [DllImport(L)] static extern void obs_sceneitem_defer_update_end(IntPtr i);
}
