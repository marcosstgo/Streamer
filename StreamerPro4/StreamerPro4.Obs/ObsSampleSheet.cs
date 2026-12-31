using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Las muestras que se mueven de las ventanas de fondos y de títulos: chiquitas, una debajo de la otra en una sola imagen. Cada vuelta recoge la imagen que
/// se pidió en la vuelta de antes, que ya está lista: así no se le hace esperar a la tarjeta con el dibujo de la transmisión
/// detenido. No es para usar desde dos hilos a la vez.
/// </summary>
public sealed unsafe class ObsSampleSheet : IDisposable
{
    readonly ObsEngine _engine;
    readonly ObsSource?[] _sources;
    readonly int _fullW, _fullH, _behind;
    IntPtr _render, _stage;
    bool _asked;

    public int Width { get; }
    /// <summary>Alto de cada muestra.</summary>
    public int Height { get; }
    /// <summary>La última imagen recogida: BGRA, todas las muestras seguidas.</summary>
    public byte[] Pixels { get; }

    /// <param name="fullW">Tamaño de la fuente (<paramref name="typeId"/>); cada muestra es esa misma imagen, a <paramref name="width"/> de ancho.</param>
    /// <param name="behind">Color de atrás (0xRRGGBB), para lo que tiene transparencia.</param>
    public ObsSampleSheet(ObsEngine engine, string typeId, IEnumerable<ObsSettings> samples, int fullW, int fullH, int width, int behind = 0)
    {
        (_engine, _fullW, _fullH, _behind) = (engine, fullW, fullH, behind);
        (Width, Height) = (width, width * fullH / fullW);
        _sources = samples.Select(s => ObsSource.Create(engine, typeId, "muestra " + Guid.NewGuid().ToString("N")[..6], s, isPrivate: true)).ToArray();
        Pixels = new byte[Width * Height * 4 * _sources.Length];
    }

    public void Set(int index, ObsSettings settings) => _sources[index]?.Update(settings);

    /// <summary>Recoge la imagen pedida antes (true si había) y pide la próxima.</summary>
    public bool Next() => _engine.Invoke(() =>
    {
        obs_enter_graphics();
        try
        {
            uint w = (uint)Width, h = (uint)(Height * _sources.Length);
            if (_render == IntPtr.Zero) _render = gs_texrender_create(GS_BGRA, 0);
            if (_stage == IntPtr.Zero) _stage = gs_stagesurface_create(w, h, GS_BGRA);
            if (_render == IntPtr.Zero || _stage == IntPtr.Zero) return false;
            bool got = _asked && Collect(w, h);
            _asked = false;
            gs_texrender_reset(_render);
            if (!gs_texrender_begin(_render, w, h)) return got;
            try
            {
                float* back = stackalloc float[4] { (_behind >> 16 & 255) / 255f, (_behind >> 8 & 255) / 255f, (_behind & 255) / 255f, 1 };
                gs_clear(GS_CLEAR_COLOR, back, 0, 0);
                gs_ortho(0, w, 0, h, -100.0f, 100.0f);
                for (int i = 0; i < _sources.Length; i++)
                {
                    if (_sources[i] is not { IsAlive: true } s) continue;
                    gs_matrix_push();
                    gs_matrix_translate3f(0, i * Height, 0);
                    gs_matrix_scale3f(Width / (float)_fullW, Height / (float)_fullH, 1);
                    obs_source_video_render(s.Handle);
                    gs_matrix_pop();
                }
            }
            finally { gs_texrender_end(_render); }
            IntPtr tex = gs_texrender_get_texture(_render);
            if (tex == IntPtr.Zero) return got;
            gs_stage_texture(_stage, tex);
            _asked = true;
            return got;
        }
        finally { obs_leave_graphics(); }
    });

    bool Collect(uint w, uint h)
    {
        byte* data; uint line;
        if (!gs_stagesurface_map(_stage, &data, &line)) return false;
        try
        {
            fixed (byte* dst = Pixels)
                for (uint y = 0; y < h; y++) Buffer.MemoryCopy(data + y * line, dst + y * w * 4, w * 4, w * 4);
        }
        finally { gs_stagesurface_unmap(_stage); }
        return true;
    }

    public void Dispose()
    {
        foreach (var s in _sources) s?.Dispose();
        _engine.InvokeIfAlive(() =>
        {
            obs_enter_graphics();
            try
            {
                if (_render != IntPtr.Zero) gs_texrender_destroy(_render);
                if (_stage != IntPtr.Zero) gs_stagesurface_destroy(_stage);
                _render = _stage = IntPtr.Zero;
            }
            finally { obs_leave_graphics(); }
        });
    }
}
