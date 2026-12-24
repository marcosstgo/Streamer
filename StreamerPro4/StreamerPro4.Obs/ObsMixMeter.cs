using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Mide la mezcla final de libobs (la pista 1: lo mismo que recibe el codificador de audio de las dos salidas) con
/// obs_add_raw_audio_callback. Solo para las pruebas: no existe mientras no se mida (costo cero en uso normal).
/// libobs entrega float plano (un plano por canal); se acumulan los dos primeros canales.
/// </summary>
public sealed unsafe class ObsMixMeter : IDisposable
{
    readonly ObsEngine _engine;
    GCHandle _self;
    readonly object _lock = new();
    double _sumSq;
    long _samples;
    float _peak;

    ObsMixMeter(ObsEngine engine) { _engine = engine; }

    /// <summary>Empieza a medir la pista 1 de la mezcla. null si el motor no está listo.</summary>
    public static ObsMixMeter? Start(ObsEngine engine)
    {
        var m = new ObsMixMeter(engine);
        bool ok = engine.Invoke(() =>
        {
            if (!engine.IsStarted) return false;
            m._self = GCHandle.Alloc(m);
            obs_add_raw_audio_callback(0, IntPtr.Zero, &OnAudio, GCHandle.ToIntPtr(m._self));
            return true;
        });
        if (!ok && m._self.IsAllocated) m._self.Free();
        return ok ? m : null;
    }

    /// <summary>Pone el acumulado en cero (para medir una ventana nueva).</summary>
    public void Reset() { lock (_lock) { _sumSq = 0; _samples = 0; _peak = 0; } }

    /// <summary>Nivel RMS y pico (dBFS) desde el último Reset; −100 si no hubo nada.</summary>
    public (double RmsDb, double PeakDb, long Samples) Read()
    {
        lock (_lock)
        {
            double rms = _samples == 0 ? 0 : Math.Sqrt(_sumSq / _samples);
            static double Db(double v) => v <= 1e-5 ? -100 : Math.Round(20 * Math.Log10(v), 1);
            return (Db(rms), Db(_peak), _samples);
        }
    }

    // struct audio_data { uint8_t *data[MAX_AV_PLANES = 8]; uint32_t frames; uint64_t timestamp; }
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void OnAudio(IntPtr param, nuint mixIdx, IntPtr data)
    {
        try
        {
            if (GCHandle.FromIntPtr(param).Target is not ObsMixMeter m || data == IntPtr.Zero) return;
            var planes = (float**)data;
            uint frames = *(uint*)((byte*)data + 8 * sizeof(IntPtr));
            double sum = 0; float peak = 0; long n = 0;
            for (int ch = 0; ch < 2; ch++)
            {
                float* p = planes[ch];
                if (p == null) continue;
                for (uint i = 0; i < frames; i++)
                {
                    float v = p[i];
                    sum += (double)v * v;
                    float a = Math.Abs(v);
                    if (a > peak) peak = a;
                }
                n += frames;
            }
            lock (m._lock)
            {
                m._sumSq += sum;
                m._samples += n;
                if (peak > m._peak) m._peak = peak;
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (!_self.IsAllocated) return;
        var handle = _self;
        _engine.InvokeIfAlive(() => obs_remove_raw_audio_callback(0, &OnAudio, GCHandle.ToIntPtr(handle)));
        // obs_remove_raw_audio_callback toma el mismo candado que el hilo de audio: después ya no se llama.
        handle.Free();
        _self = default;
    }
}
