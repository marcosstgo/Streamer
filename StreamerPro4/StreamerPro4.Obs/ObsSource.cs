using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Ajustes de una fuente u objeto de libobs, armados en .NET y convertidos a obs_data en el hilo del motor.</summary>
public sealed class ObsSettings : Dictionary<string, object>
{
    internal IntPtr ToData()
    {
        IntPtr d = obs_data_create();
        foreach (var (k, v) in this)
        {
            switch (v)
            {
                case string s: obs_data_set_string(d, k, s); break;
                case bool b: obs_data_set_bool(d, k, b); break;
                case int i: obs_data_set_int(d, k, i); break;
                case long l: obs_data_set_int(d, k, l); break;
                case uint u: obs_data_set_int(d, k, u); break;
                case double x: obs_data_set_double(d, k, x); break;
                case float f: obs_data_set_double(d, k, f); break;
                default: obs_data_set_string(d, k, v?.ToString() ?? ""); break;
            }
        }
        return d;
    }
}

/// <summary>Una fuente de libobs (captura, audio, color, archivo). Se suelta con Dispose; Remove la quita del todo.</summary>
public sealed class ObsSource : IDisposable
{
    readonly ObsEngine _engine;
    internal IntPtr Handle { get; private set; }
    public string TypeId { get; }
    public string Name { get; }

    ObsSource(ObsEngine engine, IntPtr handle, string typeId, string name)
    {
        _engine = engine; Handle = handle; TypeId = typeId; Name = name;
    }

    /// <summary>Crea la fuente. Las privadas no salen en la lista global de libobs (se usan para leer propiedades).</summary>
    public static ObsSource? Create(ObsEngine engine, string typeId, string name, ObsSettings? settings = null, bool isPrivate = false)
    {
        return engine.Invoke(() =>
        {
            IntPtr data = settings?.ToData() ?? IntPtr.Zero;
            try
            {
                IntPtr h = isPrivate ? obs_source_create_private(typeId, name, data) : obs_source_create(typeId, name, data, IntPtr.Zero);
                return h == IntPtr.Zero ? null : new ObsSource(engine, h, typeId, name);
            }
            finally { if (data != IntPtr.Zero) obs_data_release(data); }
        });
    }

    public bool IsAlive => Handle != IntPtr.Zero;

    public void Update(ObsSettings settings) => _engine.Invoke(() =>
    {
        if (Handle == IntPtr.Zero) return;
        IntPtr d = settings.ToData();
        try { obs_source_update(Handle, d); } finally { obs_data_release(d); }
    });

    // Lecturas sencillas: libobs las protege por dentro, se pueden llamar desde la interfaz.
    public int Width => Handle == IntPtr.Zero ? 0 : (int)obs_source_get_width(Handle);
    public int Height => Handle == IntPtr.Zero ? 0 : (int)obs_source_get_height(Handle);
    public bool HasAudio => Handle != IntPtr.Zero && (obs_source_get_output_flags(Handle) & OBS_SOURCE_AUDIO) != 0;
    public bool HasVideo => Handle != IntPtr.Zero && (obs_source_get_output_flags(Handle) & OBS_SOURCE_VIDEO) != 0;

    /// <summary>Volumen lineal (1 = 0 dB).</summary>
    public float Volume
    {
        get => Handle == IntPtr.Zero ? 0 : obs_source_get_volume(Handle);
        set { var h = Handle; if (h != IntPtr.Zero) _engine.Invoke(() => obs_source_set_volume(h, value)); }
    }

    public bool Muted
    {
        get => Handle != IntPtr.Zero && obs_source_muted(Handle);
        set { var h = Handle; if (h != IntPtr.Zero) _engine.Invoke(() => obs_source_set_muted(h, value)); }
    }

    /// <summary>Lee una propiedad de tipo lista (monitor_id, window, device_id...) tal como la da libobs.</summary>
    public IReadOnlyList<PropertyItem> GetListItems(string property) => _engine.Invoke(() =>
    {
        var items = new List<PropertyItem>();
        if (Handle == IntPtr.Zero) return (IReadOnlyList<PropertyItem>)items;
        IntPtr props = obs_source_properties(Handle);
        if (props == IntPtr.Zero) return items;
        try
        {
            IntPtr p = obs_properties_get(props, property);
            if (p == IntPtr.Zero) return items;
            int count = (int)obs_property_list_item_count(p);
            for (int i = 0; i < count; i++)
                items.Add(new PropertyItem(Str(obs_property_list_item_name(p, (nuint)i)) ?? "", Str(obs_property_list_item_string(p, (nuint)i)) ?? ""));
        }
        finally { obs_properties_destroy(props); }
        return items;
    });

    /// <summary>Quita la fuente de libobs (deja de capturar) y la suelta.</summary>
    public void Remove()
    {
        _engine.InvokeIfAlive(() => { if (Handle != IntPtr.Zero) obs_source_remove(Handle); });
        Dispose();
    }

    public void Dispose()
    {
        var h = Handle;
        Handle = IntPtr.Zero;
        if (h != IntPtr.Zero) _engine.InvokeIfAlive(() => obs_source_release(h));
    }

    public override string ToString() => $"{Name} ({TypeId})";
}
