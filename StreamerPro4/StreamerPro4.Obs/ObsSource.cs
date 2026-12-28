using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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

/// <summary>Estado de una fuente de medios (enum obs_media_state de libobs).</summary>
public enum MediaState { None, Playing, Opening, Buffering, Paused, Stopped, Ended, Error }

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

    /// <summary>Envuelve una fuente ya creada (la referencia pasa a este objeto).</summary>
    internal static ObsSource Wrap(ObsEngine engine, IntPtr handle, string typeId, string name) => new(engine, handle, typeId, name);

    public bool IsAlive => Handle != IntPtr.Zero;

    /// <summary>La deja sin imagen (0×0), como una cámara que se apaga. Solo pruebas.</summary>
    public void ClearImage() => _engine.Invoke(() => { if (Handle != IntPtr.Zero) obs_source_output_video(Handle, IntPtr.Zero); });

    bool _held;

    /// <summary>¿libobs cree que se está viendo en algún sitio?</summary>
    public bool Showing => Handle != IntPtr.Zero && obs_source_showing(Handle);

    /// <summary>
    /// Mantenerla prendida aunque no esté en pantalla (obs_source_inc_showing): una cámara no se suelta y un juego no se
    /// desengancha, así vuelven al instante. Se suelta sola al quitarla.
    /// </summary>
    public bool Held
    {
        get => _held;
        set
        {
            if (Handle == IntPtr.Zero || _held == value) return;
            _held = value;
            _engine.Invoke(() => { if (Handle == IntPtr.Zero) return; if (value) obs_source_inc_showing(Handle); else obs_source_dec_showing(Handle); });
        }
    }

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

    // ---- control de medios (ffmpeg_source) ----

    /// <summary>Estado del archivo que toca la fuente (Playing, Paused, Ended...).</summary>
    public MediaState MediaState => Handle == IntPtr.Zero ? MediaState.None : _engine.Invoke(() => Handle == IntPtr.Zero ? MediaState.None : (MediaState)obs_source_media_get_state(Handle));

    /// <summary>Duración del archivo actual en ms (0 si no abrió).</summary>
    public long MediaDurationMs => Handle == IntPtr.Zero ? 0 : _engine.Invoke(() => Handle == IntPtr.Zero ? 0 : obs_source_media_get_duration(Handle));

    /// <summary>Pausa (true) o sigue (false).</summary>
    public void MediaPlayPause(bool pause) => _engine.Invoke(() => { if (Handle != IntPtr.Zero) obs_source_media_play_pause(Handle, pause); });

    public void MediaRestart() => _engine.Invoke(() => { if (Handle != IntPtr.Zero) obs_source_media_restart(Handle); });

    /// <summary>
    /// Avisa cuando la fuente termina de tocar su archivo (señal «media_ended»). OJO: el aviso llega desde el hilo
    /// de FFmpeg de libobs, con el mutex de las señales tomado; <paramref name="callback"/> no puede llamar a libobs
    /// ahí mismo (cambiar el archivo destruye ese hilo y se trancaría): solo debe pasar el aviso a otro hilo.
    /// Se suelta con Dispose antes de soltar la fuente.
    /// </summary>
    public IDisposable? OnMediaEnded(Action callback) => ObsSourceSignal.Connect(_engine, this, "media_ended", callback);

    /// <summary>Lee una propiedad de tipo lista (monitor_id, window, device_id...) tal como la da libobs.</summary>
    public IReadOnlyList<PropertyItem> GetListItems(string property) => _engine.Invoke(() =>
        Handle == IntPtr.Zero ? Array.Empty<PropertyItem>() : ReadList(obs_source_properties(Handle), property));

    /// <summary>
    /// La lista de un tipo de fuente sin crear ninguna. Obligado para el audio del sistema: libobs apunta esa fuente si usa
    /// el mismo aparato que «Escuchar por» (monitoring_duplicating_source) y, si se borra antes de la próxima vuelta del
    /// audio, se queda leyendo memoria liberada: la app se cerraba de golpe minutos después de abrir la lista.
    /// </summary>
    internal static IReadOnlyList<PropertyItem> ListItemsOfType(ObsEngine engine, string typeId, string property) =>
        engine.Invoke(() => ReadList(obs_get_source_properties(typeId), property));

    /// <summary>Lee la lista y suelta las propiedades. En el hilo del motor.</summary>
    static IReadOnlyList<PropertyItem> ReadList(IntPtr props, string property)
    {
        var items = new List<PropertyItem>();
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
    }

    /// <summary>
    /// Lee una lista que depende de otro campo: pone <paramref name="trigger"/> = <paramref name="value"/> en unos ajustes
    /// aparte (la fuente no cambia), avisa a la propiedad (obs_property_modified) y lee <paramref name="property"/>.
    /// </summary>
    public IReadOnlyList<PropertyItem> GetListItemsAfter(string trigger, string value, string property) => _engine.Invoke(() =>
    {
        var items = new List<PropertyItem>();
        if (Handle == IntPtr.Zero) return (IReadOnlyList<PropertyItem>)items;
        IntPtr props = obs_source_properties(Handle);
        if (props == IntPtr.Zero) return items;
        IntPtr data = new ObsSettings { [trigger] = value }.ToData();
        try
        {
            IntPtr t = obs_properties_get(props, trigger);
            if (t != IntPtr.Zero) obs_property_modified(t, data);
            IntPtr p = obs_properties_get(props, property);
            if (p == IntPtr.Zero) return items;
            int count = (int)obs_property_list_item_count(p);
            for (int i = 0; i < count; i++)
                items.Add(new PropertyItem(Str(obs_property_list_item_name(p, (nuint)i)) ?? "", Str(obs_property_list_item_string(p, (nuint)i)) ?? ""));
        }
        finally { obs_data_release(data); obs_properties_destroy(props); }
        return items;
    });

    /// <summary>
    /// Modos de una cámara (dshow_input): se pone el aparato en unos ajustes aparte, se avisa a «video_device_id» (llena
    /// las resoluciones) y, por cada resolución, a «resolution» (llena «frame_interval» y «video_format» con lo que el
    /// aparato acepta en esa resolución). Los deshabilitados no cuentan. La fuente no cambia.
    /// </summary>
    public IReadOnlyList<DeviceMode> ReadCameraModes(string deviceId) => _engine.Invoke(() =>
    {
        var modes = new List<DeviceMode>();
        if (Handle == IntPtr.Zero) return (IReadOnlyList<DeviceMode>)modes;
        IntPtr props = obs_source_properties(Handle);
        if (props == IntPtr.Zero) return modes;
        IntPtr data = new ObsSettings
        {
            ["video_device_id"] = deviceId, ["last_video_device_id"] = deviceId, ["res_type"] = 1,
            ["frame_interval"] = 0L, ["video_format"] = 0L,
        }.ToData();
        try
        {
            IntPtr pDev = obs_properties_get(props, "video_device_id"), pRes = obs_properties_get(props, "resolution");
            IntPtr pFps = obs_properties_get(props, "frame_interval"), pFmt = obs_properties_get(props, "video_format");
            if (pDev == IntPtr.Zero || pRes == IntPtr.Zero) return modes;
            obs_property_modified(pDev, data);
            var resolutions = new List<string>();
            int n = (int)obs_property_list_item_count(pRes);
            for (int i = 0; i < n; i++) if (Str(obs_property_list_item_string(pRes, (nuint)i)) is { Length: > 0 } r) resolutions.Add(r);
            foreach (var res in resolutions.Distinct())
            {
                var wh = res.Split('x');
                if (wh.Length != 2 || !int.TryParse(wh[0], out int w) || !int.TryParse(wh[1], out int h)) continue;
                obs_data_set_string(data, "resolution", res);
                obs_data_set_string(data, "last_resolution", res);
                obs_property_modified(pRes, data);
                var fps = new List<double>();
                if (pFps != IntPtr.Zero)
                    for (int i = 0, c = (int)obs_property_list_item_count(pFps); i < c; i++)
                    {
                        long iv = obs_property_list_item_int(pFps, (nuint)i);
                        if (iv > 0 && !obs_property_list_item_disabled(pFps, (nuint)i)) fps.Add(Math.Round(10_000_000.0 / iv, 2));
                    }
                var formats = new List<long>();
                if (pFmt != IntPtr.Zero)
                    for (int i = 0, c = (int)obs_property_list_item_count(pFmt); i < c; i++)
                    {
                        long f = obs_property_list_item_int(pFmt, (nuint)i);
                        if (f > 1 && !obs_property_list_item_disabled(pFmt, (nuint)i)) formats.Add(f);
                    }
                modes.Add(new DeviceMode(w, h, fps.Distinct().OrderByDescending(x => x).ToList(), formats.Distinct().ToList()));
            }
        }
        finally { obs_data_release(data); obs_properties_destroy(props); }
        return modes;
    });

    /// <summary>
    /// «Escuchar» (monitoreo de OBS): true = se oye en el aparato de «Escuchar por» y sigue saliendo a la transmisión
    /// igual (lo que antes era OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT); false = nada. Usa obs_source_set/get_monitoring_enabled:
    /// en libobs 33 las de «monitoring_type» son obsoletas y escriben un aviso en el registro cada vez que se llaman.
    /// </summary>
    public bool Monitoring
    {
        get => Handle != IntPtr.Zero && obs_source_get_monitoring_enabled(Handle);
        set
        {
            var h = Handle;
            if (h != IntPtr.Zero) _engine.Invoke(() => obs_source_set_monitoring_enabled(h, value));
        }
    }

    /// <summary>El tipo de monitoreo con los números de antes (0 nada, 2 escuchar y transmitir), para el autotest.</summary>
    public int MonitoringType => Handle != IntPtr.Zero && obs_source_get_monitoring_enabled(Handle) ? OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT : OBS_MONITORING_TYPE_NONE;

    /// <summary>Retraso del audio en milisegundos (sync_offset; positivo = el audio sale más tarde, para cuadrar con una imagen atrasada).</summary>
    public int SyncOffsetMs
    {
        get => Handle == IntPtr.Zero ? 0 : (int)(obs_source_get_sync_offset(Handle) / 1_000_000);
        set { var h = Handle; if (h != IntPtr.Zero) _engine.Invoke(() => obs_source_set_sync_offset(h, value * 1_000_000L)); }
    }

    /// <summary>Tamaño propio de la fuente, sin sus filtros (el filtro de estilo agranda la fuente para la sombra).</summary>
    public int BaseWidth => Handle == IntPtr.Zero ? 0 : (int)obs_source_get_base_width(Handle);
    public int BaseHeight => Handle == IntPtr.Zero ? 0 : (int)obs_source_get_base_height(Handle);

    /// <summary>Quita la fuente de libobs (deja de capturar) y la suelta.</summary>
    public void Remove()
    {
        _engine.InvokeIfAlive(() => { if (Handle != IntPtr.Zero) obs_source_remove(Handle); });
        Dispose();
    }

    public void Dispose()
    {
        var h = Handle;
        bool held = _held;
        Handle = IntPtr.Zero;
        _held = false;
        if (h != IntPtr.Zero) _engine.InvokeIfAlive(() =>
        {
            if (TypeId == SourceTypes.AudioOutput) ForgetInAudioThread(h);
            if (held) obs_source_dec_showing(h);
            obs_source_release(h);
        });
    }

    /// <summary>
    /// Antes de soltar un «Audio del sistema», el hilo del audio lo olvida (monitoring_duplicating_source). libobs lo hace
    /// al destruirlo, pero en la próxima vuelta del audio, cuando la fuente ya no existe. Espera esa vuelta (~20 ms).
    /// </summary>
    static unsafe void ForgetInAudioThread(IntPtr h) => obs_queue_task(OBS_TASK_AUDIO, &Forget, h, true);

    // Dentro del hilo del audio el cambio es inmediato (obs_queue_task lo corre ahí mismo) y va detrás de los pendientes.
    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) })]
    static void Forget(IntPtr h) => obs_source_audio_output_capture_device_changed(h, IntPtr.Zero);

    public override string ToString() => $"{Name} ({TypeId})";
}

/// <summary>
/// Una señal de una fuente (signal_handler_connect sobre obs_source_get_signal_handler). El callback nativo es un
/// puntero estático (UnmanagedCallersOnly, no lo recoge el GC) y un GCHandle mantiene vivo este objeto mientras
/// libobs tenga el puntero.
/// </summary>
internal sealed unsafe class ObsSourceSignal : IDisposable
{
    readonly ObsEngine _engine;
    readonly string _signal;
    readonly Action _callback;
    IntPtr _handler;
    GCHandle _self;

    ObsSourceSignal(ObsEngine engine, string signal, Action callback) { _engine = engine; _signal = signal; _callback = callback; }

    public static ObsSourceSignal? Connect(ObsEngine engine, ObsSource source, string signal, Action callback)
    {
        var sig = new ObsSourceSignal(engine, signal, callback);
        bool ok = engine.Invoke(() =>
        {
            if (!source.IsAlive) return false;
            sig._handler = obs_source_get_signal_handler(source.Handle);
            if (sig._handler == IntPtr.Zero) return false;
            sig._self = GCHandle.Alloc(sig);
            signal_handler_connect(sig._handler, signal, &OnSignal, GCHandle.ToIntPtr(sig._self));
            return true;
        });
        return ok ? sig : null;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnSignal(IntPtr param, IntPtr cd)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is ObsSourceSignal s) s._callback();
        }
        catch (Exception ex) { ObsEngine.Emit(ObsLogLevel.Warning, $"[señal] {ex.Message}"); }
    }

    public void Dispose()
    {
        var h = _handler;
        _handler = IntPtr.Zero;
        if (h != IntPtr.Zero && _self.IsAllocated)
        {
            IntPtr me = GCHandle.ToIntPtr(_self);
            // Desconectar toma el mutex de las señales: si el aviso está corriendo, espera a que termine.
            _engine.InvokeIfAlive(() => signal_handler_disconnect(h, _signal, &OnSignal, me));
        }
        if (_self.IsAllocated) _self.Free();
    }
}
