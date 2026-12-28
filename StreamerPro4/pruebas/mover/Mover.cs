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
///
/// Sonido (comprobado en obs-audio.c y obs-scene.c de OBS 33.0.3):
/// - libobs calla unos 20 ms toda fuente con sonido recién agregada a una escena. Por eso las escenas de verdad siguen al
///   aire debajo de la temporal mientras dura el cambio.
/// - Una fuente que está en dos escenas al aire se mezcla una sola vez, directa y a volumen completo. Lo que viaja no se nota.
/// - Por lo mismo, el volumen de una escena no sirve para cruzar. Lo que entra o sale lleva un filtro de ganancia temporal
///   (el volumen que puso el usuario no se toca). El filtro solo afecta lo que llega después de ponerlo: si entra una fuente
///   con sonido propio, el cambio espera <see cref="Prewarm"/> para que no se escape un golpe a volumen completo.
/// </summary>
public sealed unsafe class Mover : IDisposable
{
    sealed class Moving { public string Key = ""; public ObsSource Src = null!; public IntPtr Item; public Box From, To, Now; }
    sealed class Slot { public Layout Of = null!; public uint Ch; }
    sealed class Fader { public ObsSource Src = null!; public IntPtr Filter, Data; public float From, To, Vol; }

    readonly ObsEngine _engine; readonly ObsCanvas? _canvas; readonly bool _audio; readonly float _w, _h; readonly float _duration;
    readonly object _lock = new();
    readonly GCHandle _self;
    IntPtr _temp; Moving[] _items = Array.Empty<Moving>(); List<Slot> _slots = new(); Fader[] _faders = Array.Empty<Fader>(); long _ask; IntPtr _black; float _t; bool _running; int _turn; bool _disposed, _audioRunning; float _at, _fade = 1; int _audioTurn;
    Layout? _current;
    public int Finished, Interrupted; public long TickTicks, Ticks, WorstTick; public int Slow; public double WorstStartMs;
    public bool Busy { get { lock (_lock) return _running || _audioRunning || _temp != IntPtr.Zero; } }

    public Mover(ObsEngine engine, ObsCanvas? canvas, int w, int h, double seconds)
    {
        _engine = engine; _canvas = canvas; _audio = canvas == null || canvas.MixesAudio; _w = w; _h = h; _duration = (float)seconds;
        _self = GCHandle.Alloc(this);
        if (_audio) _black = engine.Invoke(() => { IntPtr d = obs_data_create(); obs_data_set_int(d, "color", 0xFF000000); obs_data_set_int(d, "width", w); obs_data_set_int(d, "height", h); IntPtr s = obs_source_create_private("color_source", "sp4-mover-negro", d); obs_data_release(d); return s; });
        // Compilar antes del primer cuadro: si no, el primer cambio paga esa pausa en el hilo de gráficos.
        foreach (var n in typeof(Mover).GetMethods(Any | BindingFlags.Static | BindingFlags.DeclaredOnly)) if (!n.IsAbstract && n.GetMethodBody() != null) System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(n.MethodHandle);
        engine.Invoke(() => obs_add_tick_callback(&OnTick, GCHandle.ToIntPtr(_self)));
    }

    public void Cut(Layout to) => _engine.Invoke(() => { if (_disposed) return; _ask++; CutTo(to); });

    void CutTo(Layout to)
    {
        _current = to;
        if (_audio) { PutOnAir(to); lock (_lock) { _audioRunning = false; _audioTurn++; } TakeOffOthers(); }
        DropTemp(to.Scene);
    }

    const uint TempChannel = 50; const float Tail = 0.15f; const int Prewarm = 90; // ms
    static readonly float Quiet = 0.001f;

    /// <summary>La escena de verdad al aire, en un canal libre debajo de la temporal. Las demás se quitan al terminar.</summary>
    void PutOnAir(Layout to)
    {
        if (_slots.Any(x => x.Of == to)) return;
        if (_slots.Count >= 8) { var old = _slots.First(x => x.Of != _current); Channel(old.Ch, IntPtr.Zero); _slots.Remove(old); }
        uint ch = 40; while (_slots.Any(x => x.Ch == ch)) ch++;
        _slots.Add(new Slot { Of = to, Ch = ch }); Channel(ch, SceneSource(to.Scene));
    }

    /// <summary>Filtro temporal para una fuente que va a entrar (callada) o a salir (a volumen completo).</summary>
    Fader? AddFader(ObsSource s, float vol)
    {
        IntPtr src = SrcHandle(s); if (src == IntPtr.Zero) return null;
        IntPtr d = obs_data_create(); obs_data_set_double(d, "db", Db(vol));
        IntPtr f = obs_source_create_private("gain_filter", "sp4-cruce", d);
        if (f == IntPtr.Zero) { obs_data_release(d); return null; }
        obs_source_filter_add(src, f);
        return new Fader { Src = s, Filter = f, Data = d, From = vol, To = vol, Vol = vol };
    }

    void RemoveFader(Fader f)
    {
        IntPtr src = SrcHandle(f.Src); if (src != IntPtr.Zero) obs_source_filter_remove(src, f.Filter);
        obs_source_release(f.Filter); obs_data_release(f.Data);
    }

    IEnumerable<ObsSource> OnAir() => _slots.SelectMany(x => x.Of.Pieces).Select(p => p.Source).Where(s => s.HasAudio).Distinct();

    /// <summary>¿Entra algo con sonido que no estaba sonando? Le pone el filtro ya, callado.</summary>
    bool Hush(Layout to)
    {
        if (!_audio) return false;
        var on = OnAir().ToHashSet(); var add = new List<Fader>();
        foreach (var s in to.Pieces.Select(p => p.Source).Where(s => s.HasAudio).Distinct())
            if (!on.Contains(s) && !_faders.Any(f => f.Src == s) && AddFader(s, 0) is { } f) add.Add(f);
        if (add.Count > 0) lock (_lock) _faders = _faders.Concat(add).ToArray();
        return add.Count > 0;
    }

    void FadeTo(Layout to, float seconds)
    {
        if (!_audio) return;
        var stay = to.Pieces.Select(p => p.Source).ToHashSet(); var add = new List<Fader>();
        foreach (var s in OnAir()) if (!stay.Contains(s) && !_faders.Any(f => f.Src == s) && AddFader(s, 1) is { } f) add.Add(f);
        lock (_lock)
        {
            _faders = _faders.Concat(add).ToArray();
            foreach (var f in _faders) { f.From = f.Vol; f.To = stay.Contains(f.Src) ? 1 : 0; }
            _at = 0; _fade = seconds; _audioRunning = true; _audioTurn++;
        }
    }

    public void Go(Layout to) => _engine.Invoke(() =>
    {
        if (_disposed) return;
        long ask = ++_ask;
        if (!Hush(to)) { Start(to); return; }
        _ = Task.Delay(Prewarm).ContinueWith(_ => _engine.InvokeAsync(() => { if (!_disposed && ask == _ask) Start(to); }));
    });

    void Start(Layout to)
    {
        long t0 = Stopwatch.GetTimestamp();
        // Con _lock nunca se llama a libobs desde este hilo: así el hilo de gráficos (que sí lo hace en Tick) no se puede trabar con él.
        // De dónde sale: lo que se ve ahora mismo (a mitad de otro viaje, donde va cada pieza).
        List<Moving> from;
        lock (_lock)
        {
            if (_running) Interrupted++;
            from = _temp != IntPtr.Zero ? _items.Select(m => new Moving { Key = m.Key, Src = m.Src, Now = m.Now }).ToList() // copia: Tick sigue moviendo las de verdad
                : (_current?.Pieces ?? Array.Empty<Piece>()).Select(p => new Moving { Key = p.Key, Src = p.Source, Now = p.Box }).ToList();
        }
                IntPtr temp = NewScene();
        if (_audio && temp != IntPtr.Zero) obs_scene_add(temp, _black);
        if (temp == IntPtr.Zero) { CutTo(to); return; } // sin escena temporal: corte
        var target = to.Pieces.Select(p => p.Key).ToHashSet();
        bool covered = from.Any(m => Full(m.Now) && target.Contains(m.Key)) ; // algo a pantalla completa se queda y viaja: lo de atrás ya puede estar
        var list = new List<Moving>();
        void Put(string key, ObsSource s, Box a, Box b)
        {
            IntPtr src = SrcHandle(s), wrap = IntPtr.Zero;
            if (src == IntPtr.Zero) return;
            IntPtr item = obs_scene_add(temp, src);
            if (item == IntPtr.Zero) return;
            obs_sceneitem_addref(item);
            var m = new Moving { Key = key, Src = s, Item = item, From = a, To = b, Now = a };
            Apply(m, a); list.Add(m);
        }
        try
        {
        // Lo grande que se va queda siempre al fondo, aunque vaya a mitad de camino: si no, taparía la cámara (se vio en la prueba).
        foreach (var m in from.Where(m => !target.Contains(m.Key) && Big(m.Now))) Put(m.Key, m.Src, m.Now, Full(m.Now) ? m.Now : Outside(m.Now));
        var small = from.Where(m => !target.Contains(m.Key) && !Big(m.Now)).ToList();
        bool smallPut = false;
        void Small() { if (smallPut) return; smallPut = true; foreach (var m in small) Put(m.Key, m.Src, m.Now, Outside(m.Now)); }
        foreach (var p in to.Pieces)
        {
            var old = from.FirstOrDefault(m => m.Key == p.Key);
            bool full = Full(p.Box);
            if (!full) Small();
            if (old != null) Put(p.Key, p.Source, old.Now, p.Box);
            else Put(p.Key, p.Source, full ? (covered ? p.Box : new Box(p.Box.X, _h, p.Box.W, p.Box.H)) : Outside(p.Box), p.Box);
        }
        Small();
        }
        catch { Free(temp, list.ToArray()); CutTo(to); return; } // algo no se pudo armar: corte, sin dejar nada suelto
        IntPtr oldTemp; Moving[] oldItems;
        lock (_lock) { oldTemp = _temp; oldItems = _items; _temp = temp; _items = list.ToArray(); _t = 0; _running = true; _turn++; _current = to; }
        Channel(_audio ? TempChannel : 0, obs_scene_get_source(temp)); // primero lo que tapa…
        if (_audio) { PutOnAir(to); FadeTo(to, _duration); } // …y después la escena nueva debajo: al revés se asomaba un cuadro
        Free(oldTemp, oldItems);
        WorstStartMs = Math.Max(WorstStartMs, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
    }

    IntPtr NewScene()
    {
        if (_canvas != null) return obs_canvas_scene_create(CanvasHandle(_canvas), "sp4-mover-v");
        IntPtr main = obs_get_main_canvas(); // con referencia
        try { return obs_canvas_scene_create(main, "sp4-mover"); } finally { obs_canvas_release(main); }
    }

    bool Big(Box b) => b.W >= _w - 1 && b.H >= _h - 1;
    bool Full(Box b) => b.X <= 1 && b.Y <= 1 && b.X + b.W >= _w - 1 && b.Y + b.H >= _h - 1;

    /// <summary>La misma caja, afuera: por el lado más cercano; si ocupa casi todo el ancho, por arriba o por abajo.</summary>
    Box Outside(Box b) => b.W < _w * .8f
        ? b with { X = b.X + b.W / 2 >= _w / 2 ? _w : -b.W }
        : b with { Y = b.Y + b.H / 2 >= _h / 2 ? _h : -b.H };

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
            if (_audioRunning)
            {
                float k = Math.Min(1, _at / _fade);
                foreach (var x in _faders)
                {
                    float vol = x.From + (x.To - x.From) * k;
                    if (vol != x.Vol) { x.Vol = vol; obs_data_set_double(x.Data, "db", Db(vol)); obs_source_update(x.Filter, x.Data); }
                }
                if (_at >= _fade + Tail) { _audioRunning = false; int mine = _audioTurn; _ = _engine.InvokeAsync(() => EndAudio(mine)); }
                _at += Math.Min(seconds, 1 / 30f);
            }
            if (!_running) return;
            float e = Ease(Math.Min(1, _t / _duration));
            foreach (var m in _items)
            {
                if (m.From == m.To) continue; // quieta: sin trabajo
                m.Now = new Box(m.From.X + (m.To.X - m.From.X) * e, m.From.Y + (m.To.Y - m.From.Y) * e, m.From.W + (m.To.W - m.From.W) * e, m.From.H + (m.To.H - m.From.H) * e);
                Apply(m, m.Now);
            }
            if (_t >= _duration) { _running = false; end = true; turn = _turn; }
            _t += Math.Min(seconds, 1 / 30f); // un tropiezo no hace brincar la imagen
        }
        long d = Stopwatch.GetTimestamp() - t0; TickTicks += d; Ticks++; if (d > WorstTick) WorstTick = d; if (d > Stopwatch.Frequency / 500) Slow++; // más de 2 ms
        if (end) _ = _engine.InvokeAsync(() =>
        {
            lock (_lock) if (_disposed || turn != _turn || _running) return; // ya empezó otro
            // Con sonido, la temporal sigue tapando (ya es idéntica a la escena) hasta que salgan las otras: EndAudio.
            if (!_audio) DropTemp(_current!.Scene);
            Finished++;
        });
    }

    /// <summary>Quita del aire las escenas que ya no van y, después, los filtros temporales.</summary>
    void EndAudio(int turn)
    {
        lock (_lock) if (_disposed || turn != _audioTurn) return;
        TakeOffOthers();
        DropTemp(_current!.Scene);
    }

    void TakeOffOthers()
    {
        foreach (var x in _slots.Where(x => x.Of != _current).ToList()) { Channel(x.Ch, IntPtr.Zero); _slots.Remove(x); }
        Fader[] gone; lock (_lock) { gone = _faders; _faders = Array.Empty<Fader>(); }
        foreach (var f in gone) RemoveFader(f);
    }

    void DropTemp(ObsScene scene)
    {
        IntPtr old; Moving[] items;
        lock (_lock) { old = _temp; items = _items; _temp = IntPtr.Zero; _items = Array.Empty<Moving>(); _running = false; }
        if (_audio) Channel(TempChannel, IntPtr.Zero); else Channel(0, SceneSource(scene)); // debajo ya está la escena de verdad
        Free(old, items);
    }

    void Channel(uint ch, IntPtr source) { if (_canvas == null) obs_set_output_source(ch, source); else obs_canvas_set_channel(CanvasHandle(_canvas), ch, source); }

    static void Free(IntPtr scene, Moving[] items)
    {
        foreach (var m in items) if (m.Item != IntPtr.Zero) obs_sceneitem_release(m.Item);
        if (scene != IntPtr.Zero) FreeScene(scene);
    }

    static double Db(float v) => 20 * Math.Log10(Math.Max(v, Quiet));

    static void FreeScene(IntPtr scene) { obs_source_remove(obs_scene_get_source(scene)); obs_scene_release(scene); }

    static void Apply(Moving m, Box b)
    {
        float* pos = stackalloc float[2] { b.X, b.Y }; float* size = stackalloc float[2] { Math.Max(1, b.W), Math.Max(1, b.H) };
        obs_sceneitem_defer_update_begin(m.Item);
        obs_sceneitem_set_pos(m.Item, pos); obs_sceneitem_set_bounds_type(m.Item, 1); obs_sceneitem_set_bounds(m.Item, size);
        obs_sceneitem_defer_update_end(m.Item);
    }

    public void Dispose() { if (_disposed) return; _engine.Invoke(() => { _disposed = true; /* espera al tick en curso */ obs_remove_tick_callback(&OnTick, GCHandle.ToIntPtr(_self)); if (_current != null) DropTemp(_current.Scene); foreach (var x in _slots) Channel(x.Ch, IntPtr.Zero); _slots.Clear(); foreach (var f in _faders) RemoveFader(f); _faders = Array.Empty<Fader>(); if (_black != IntPtr.Zero) obs_source_release(_black); }); _self.Free(); }

    // La app no se toca: los punteros se leen por reflexión y las funciones se declaran aquí.
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static IntPtr SrcHandle(ObsSource s) => (IntPtr)typeof(ObsSource).GetProperty("Handle", Any)!.GetValue(s)!;
    static IntPtr CanvasHandle(ObsCanvas c) => (IntPtr)typeof(ObsCanvas).GetProperty("Handle", Any)!.GetValue(c)!;
    static readonly Func<ObsScene, IntPtr> SceneSource = typeof(ObsScene).GetProperty("SourceHandle", Any)!.GetGetMethod(true)!.CreateDelegate<Func<ObsScene, IntPtr>>();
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
    [DllImport(L)] static extern IntPtr obs_source_create_private([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings);
    [DllImport(L)] static extern void obs_source_release(IntPtr source);
    [DllImport(L)] static extern IntPtr obs_data_create();
    [DllImport(L)] static extern void obs_data_set_int(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, long v);
    [DllImport(L)] static extern void obs_data_set_double(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, double v);
    [DllImport(L)] static extern void obs_source_filter_add(IntPtr source, IntPtr filter);
    [DllImport(L)] static extern void obs_source_filter_remove(IntPtr source, IntPtr filter);
    [DllImport(L)] static extern void obs_source_update(IntPtr source, IntPtr data);
    [DllImport(L)] static extern void obs_data_release(IntPtr data);
    [DllImport(L)] static extern void obs_source_remove(IntPtr source);
    [DllImport(L)] static extern void obs_sceneitem_addref(IntPtr i);
    [DllImport(L)] static extern void obs_sceneitem_release(IntPtr i);
    [DllImport(L)] static extern void obs_sceneitem_set_pos(IntPtr i, float* v);
    [DllImport(L)] static extern void obs_sceneitem_set_bounds(IntPtr i, float* v);
    [DllImport(L)] static extern void obs_sceneitem_set_bounds_type(IntPtr i, int t);
    [DllImport(L)] static extern void obs_sceneitem_defer_update_begin(IntPtr i);
    [DllImport(L)] static extern void obs_sceneitem_defer_update_end(IntPtr i);
}
