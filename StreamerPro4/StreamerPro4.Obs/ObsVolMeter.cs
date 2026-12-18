using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Medidor de nivel de una fuente de audio (obs_volmeter). libobs llama al callback desde su hilo de audio
/// (~cada 23 ms) con magnitud, pico y pico de entrada en dB por canal; aquí se guarda el último valor de los
/// canales izquierdo y derecho para que la interfaz lo lea a su ritmo (sin pasar por la cola del motor).
/// El GCHandle mantiene vivo este objeto mientras libobs tenga el puntero; el callback es un puntero estático.
/// </summary>
public sealed unsafe class ObsVolMeter : IDisposable
{
    public const float Silence = -100f;

    readonly ObsEngine _engine;
    IntPtr _meter;
    GCHandle _self;

    // Último nivel (dB). float se escribe de forma atómica; la interfaz solo lee.
    public float PeakLeft { get; private set; } = Silence;
    public float PeakRight { get; private set; } = Silence;
    public float MagnitudeLeft { get; private set; } = Silence;
    public float MagnitudeRight { get; private set; } = Silence;
    public long Updates;

    ObsVolMeter(ObsEngine engine) { _engine = engine; }

    public static ObsVolMeter? Attach(ObsEngine engine, ObsSource source)
    {
        var vm = new ObsVolMeter(engine);
        bool ok = engine.Invoke(() =>
        {
            if (!source.IsAlive) return false;
            vm._meter = obs_volmeter_create(OBS_FADER_LOG);
            if (vm._meter == IntPtr.Zero) return false;
            if (!obs_volmeter_attach_source(vm._meter, source.Handle)) { obs_volmeter_destroy(vm._meter); vm._meter = IntPtr.Zero; return false; }
            vm._self = GCHandle.Alloc(vm);
            obs_volmeter_add_callback(vm._meter, &OnLevels, GCHandle.ToIntPtr(vm._self));
            return true;
        });
        return ok ? vm : null;
    }

    static float Clean(float db) => float.IsNaN(db) || db < Silence ? Silence : Math.Min(db, 0f);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnLevels(IntPtr param, float* magnitude, float* peak, float* inputPeak)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is not ObsVolMeter vm) return;
            float pl = Clean(peak[0]), pr = Clean(peak[1]);
            float ml = Clean(magnitude[0]), mr = Clean(magnitude[1]);
            // Fuente mono (micrófono): libobs deja el canal derecho en silencio; se refleja el izquierdo.
            if (pr <= Silence && pl > Silence) { pr = pl; mr = ml; }
            vm.PeakLeft = pl; vm.PeakRight = pr; vm.MagnitudeLeft = ml; vm.MagnitudeRight = mr;
            Interlocked.Increment(ref vm.Updates);
        }
        catch { }
    }

    public void Dispose()
    {
        var m = _meter;
        _meter = IntPtr.Zero;
        if (m != IntPtr.Zero)
        {
            var handle = _self;
            _engine.InvokeIfAlive(() =>
            {
                // Tras quitar el callback libobs ya no lo llama (lo protege un mutex), y se puede soltar el GCHandle.
                obs_volmeter_remove_callback(m, &OnLevels, GCHandle.ToIntPtr(handle));
                obs_volmeter_detach_source(m);
                obs_volmeter_destroy(m);
            });
        }
        if (_self.IsAllocated) _self.Free();
    }
}
