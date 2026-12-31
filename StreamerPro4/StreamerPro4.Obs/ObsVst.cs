using System.Text;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Cómo va un efecto (filtro.cpp, «Estado»). Slow y Damaged: el filtro lo apagó solo.</summary>
public enum VstStatus { Loading, Ready, Failed, Slow, Damaged }

/// <summary>Window: 0 cerrada, 1 abierta, -1 no tiene. Latency en muestras; Load en milésimas del tiempo disponible.</summary>
public readonly record struct VstInfo(VstStatus Status, int Window, int Latency, long Blocks, long Bad, int Load, long Version);

/// <summary>Un efecto VST3 en una fuente (módulo sp-vst3, nativo\vst3). Crear, abrir la ventana y quitar no esperan por el efecto.</summary>
public sealed unsafe class ObsVst
{
    public const string TypeId = "sp_vst3";
    readonly ObsEngine _engine;
    readonly ObsFilter _filter;

    ObsVst(ObsEngine engine, ObsFilter filter) { _engine = engine; _filter = filter; }

    public static ObsVst? Add(ObsEngine engine, ObsSource parent, string pluginId, string path, string title, string state, string control)
    {
        if (!engine.LoadVstModule()) return null;
        var f = ObsFilter.Add(engine, parent, TypeId, "sp4-vst", new ObsSettings
        {
            ["id"] = pluginId, ["ruta"] = path, ["titulo"] = title, ["ajustes"] = state, ["control"] = control,
        });
        return f == null ? null : new(engine, f);
    }

    public VstInfo Read() => Call("leer", null, (ref calldata_t cd) => new VstInfo((VstStatus)Int(ref cd, "estado"), (int)Int(ref cd, "ventana"),
        (int)Int(ref cd, "latencia"), Int(ref cd, "pedazos"), Int(ref cd, "fallas"), (int)Int(ref cd, "uso"), Int(ref cd, "version")));

    /// <summary>Los últimos ajustes que guardó.</summary>
    public (string State, string Control) Saved() => Call("guardado", null, (ref calldata_t cd) => (Text(ref cd, "ajustes"), Text(ref cd, "control")));

    public void OpenWindow(bool open = true) => Call("ventana", (ref calldata_t cd) => { byte b = open ? (byte)1 : (byte)0; calldata_set_data(ref cd, "abrir", &b, 1); }, (ref calldata_t _) => true);

    /// <summary>Guarda ya, esperando como mucho ese tiempo.</summary>
    public void Capture(int ms) => Call("capturar", (ref calldata_t cd) => { long v = ms; calldata_set_data(ref cd, "ms", &v, 8); }, (ref calldata_t _) => true);

    public int Index => _filter.Index;
    /// <summary>Que sea el último en tocar el sonido.</summary>
    public void MoveLast() => _filter.MoveLast();
    public void Remove() => _filter.Remove();
    public void Dispose() => _filter.Dispose();

    delegate void Fill(ref calldata_t cd);
    delegate T Take<T>(ref calldata_t cd);

    T? Call<T>(string proc, Fill? fill, Take<T> take) => _engine.Invoke(() =>
    {
        if (!_filter.IsAlive) return default;
        var cd = new calldata_t();
        try
        {
            fill?.Invoke(ref cd);
            return proc_handler_call(obs_source_get_proc_handler(_filter.Handle), proc, ref cd) ? take(ref cd) : default;
        }
        finally { if (!cd.@fixed && cd.stack != IntPtr.Zero) bfree((void*)cd.stack); }
    });

    static long Int(ref calldata_t cd, string name)
    {
        long v = 0;
        fixed (calldata_t* p = &cd) return calldata_get_data((IntPtr)p, name, &v, 8) ? v : 0;
    }

    static string Text(ref calldata_t cd, string name) => calldata_get_string(ref cd, name, out IntPtr p) ? System.Runtime.InteropServices.Marshal.PtrToStringUTF8(p) ?? "" : "";
}
