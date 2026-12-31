using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Un filtro de libobs puesto en una fuente (compresor, supresor de ruido...). Se crea privado, se agrega a la fuente
/// (la fuente toma su propia referencia) y esta clase guarda la nuestra. Remove lo quita de la fuente y suelta la nuestra;
/// si la fuente ya se destruyó, Dispose solo suelta la nuestra.
/// </summary>
public sealed class ObsFilter : IDisposable
{
    readonly ObsEngine _engine;
    IntPtr _handle;
    IntPtr _parent;
    public string TypeId { get; }
    public string Name { get; }

    ObsFilter(ObsEngine engine, IntPtr handle, IntPtr parent, string typeId, string name)
    {
        _engine = engine; _handle = handle; _parent = parent; TypeId = typeId; Name = name;
    }

    public bool IsAlive => _handle != IntPtr.Zero;
    internal IntPtr Handle => _handle;

    /// <summary>Crea el filtro y lo agrega al final de la cadena de la fuente. null si libobs no conoce el tipo (falta obs-filters).</summary>
    public static ObsFilter? Add(ObsEngine engine, ObsSource parent, string typeId, string name, ObsSettings settings, bool enabled = true,
        Action<IntPtr>? beforeAdd = null)
    {
        return engine.Invoke(() =>
        {
            if (!parent.IsAlive) return null;
            IntPtr data = settings.ToData();
            try
            {
                IntPtr h = obs_source_create_private(typeId, name, data);
                if (h == IntPtr.Zero) return null;
                obs_source_set_enabled(h, enabled);
                beforeAdd?.Invoke(h);
                obs_source_filter_add(parent.Handle, h);
                return new ObsFilter(engine, h, parent.Handle, typeId, name);
            }
            finally { obs_data_release(data); }
        });
    }

    public void Update(ObsSettings settings) => _engine.Invoke(() =>
    {
        if (_handle == IntPtr.Zero) return;
        IntPtr d = settings.ToData();
        try { obs_source_update(_handle, d); } finally { obs_data_release(d); }
    });

    /// <summary>Prender o apagar el filtro sin quitarlo (efecto inmediato, sin reiniciar nada).</summary>
    public bool Enabled
    {
        get => _handle != IntPtr.Zero && _engine.Invoke(() => _handle != IntPtr.Zero && obs_source_enabled(_handle));
        set => _engine.Invoke(() => { if (_handle != IntPtr.Zero) obs_source_set_enabled(_handle, value); });
    }

    /// <summary>Que toque el sonido antes o después que los demás filtros de la fuente.</summary>
    public void MoveFirst() => Move(OBS_ORDER_MOVE_TOP);
    public void MoveLast() => Move(OBS_ORDER_MOVE_BOTTOM);
    void Move(int where) => _engine.Invoke(() => { if (_handle != IntPtr.Zero && _parent != IntPtr.Zero) obs_source_filter_set_order(_parent, _handle, where); });

    /// <summary>Cuántos filtros tiene la fuente (para el autotest).</summary>
    public static int CountOn(ObsEngine engine, ObsSource source) =>
        engine.Invoke(() => source.IsAlive ? (int)obs_source_filter_count(source.Handle) : 0);

    /// <summary>Su puesto: el de número más alto toca el sonido primero y el 0, de último. -1 = no está.</summary>
    public int Index => _engine.Invoke(() => _handle != IntPtr.Zero && _parent != IntPtr.Zero ? obs_source_filter_get_index(_parent, _handle) : -1);

    /// <summary>Lo quita de la fuente y lo suelta. La fuente tiene que seguir viva.</summary>
    public void Remove()
    {
        var h = _handle; var p = _parent;
        _handle = IntPtr.Zero; _parent = IntPtr.Zero;
        if (h == IntPtr.Zero) return;
        _engine.InvokeIfAlive(() =>
        {
            if (p != IntPtr.Zero) obs_source_filter_remove(p, h);
            obs_source_release(h);
        });
    }

    /// <summary>Suelta nuestra referencia sin tocar la fuente (que se lleva el filtro al destruirse).</summary>
    public void Dispose()
    {
        var h = _handle;
        _handle = IntPtr.Zero; _parent = IntPtr.Zero;
        if (h != IntPtr.Zero) _engine.InvokeIfAlive(() => obs_source_release(h));
    }

    public override string ToString() => $"{Name} ({TypeId})";
}
