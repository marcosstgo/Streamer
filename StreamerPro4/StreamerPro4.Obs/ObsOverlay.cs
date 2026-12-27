using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Una imagen ya dibujada (BGRA premultiplicado, sin espacio entre filas).</summary>
public sealed record OverlayImage(int Width, int Height, byte[] Bgra);

/// <summary>Una imagen en un cuadro: cuál, dónde (píxeles del lienzo), cuánto se ve y hasta dónde se recorta.</summary>
public readonly record struct OverlaySprite(int Image, float X, float Y, float W, float H, float Alpha, float ClipX0, float ClipY0, float ClipX1, float ClipY1);

/// <summary>Dice qué se dibuja en el segundo <paramref name="time"/> (de atrás para adelante). Corre en el hilo de gráficos: ni candados ni esperas.</summary>
public delegate int OverlayFrame(double time, Span<OverlaySprite> sprites);

/// <summary>El reloj de un anuncio: el mismo para los dos lienzos, así van iguales. Empieza en el primer cuadro que se dibuja.</summary>
public sealed class OverlayClock
{
    long _start, _skip;
    /// <summary>Segundos que lleva (0 si no se ha dibujado).</summary>
    public double Now(ulong frame)
    {
        long start = Interlocked.CompareExchange(ref _start, (long)frame, 0);
        return start == 0 ? 0 : Math.Max(0, ((long)frame - start + Interlocked.Read(ref _skip)) / 1e9);
    }
    public double Elapsed { get => Volatile.Read(ref _elapsed); internal set => Volatile.Write(ref _elapsed, value); }
    double _elapsed;
    /// <summary>Adelanta la animación (para que se despida antes).</summary>
    public void Skip(double seconds) => Interlocked.Add(ref _skip, (long)(seconds * 1e9));
}

/// <summary>
/// «sp4_anuncio»: una capa propia que se pone en un canal de salida por encima de la escena, en cada lienzo. Las imágenes se
/// suben una vez a la tarjeta y la animación solo las mueve (un dibujo por pedazo): no hay video, navegador ni archivo que
/// decodificar. Solo existe mientras el anuncio está en pantalla: el resto del tiempo cuesta cero.
/// </summary>
public sealed unsafe class ObsOverlay : IDisposable
{
    public const string TypeId = "sp4_anuncio";
    /// <summary>Canal de salida: por encima del programa (0) y de los del audio (1 a 8).</summary>
    public const int Channel = 20;
    /// <summary>Canal del sonido del anuncio.</summary>
    public const int SoundChannel = 21;
    const int MaxSprites = 32;

    sealed class Instance
    {
        public required IReadOnlyList<OverlayImage> Images;
        public required OverlayFrame Frame;
        public required OverlayClock Clock;
        public uint W, H;
        // Solo los toca el hilo de gráficos.
        public IntPtr[]? Textures;
        public bool Failed;
    }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    [ThreadStatic] static Instance? _next; // lo que se está creando (obs_source_create llama a Create en el mismo hilo)
    static IntPtr _idStr, _nameStr, _effect, _pImage, _pSize, _pClip, _pAlpha;
    static bool _registered, _effectFailed;
    static int _renders;
    /// <summary>Cuántos cuadros se han dibujado (autotest).</summary>
    public static int Renders => _renders;
    public static int Count => Instances.Count;

    readonly ObsSource _source;
    readonly ObsCanvas? _canvas;
    readonly ObsEngine _engine;
    ObsOverlay(ObsEngine engine, ObsSource source, ObsCanvas? canvas) { _engine = engine; _source = source; _canvas = canvas; }

    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: anuncio");
        var info = new obs_source_info
        {
            id = _idStr,
            type = OBS_SOURCE_TYPE_INPUT,
            // Sin OBS_SOURCE_SRGB: las imágenes ya vienen en los colores de la pantalla y se mezclan tal cual.
            output_flags = OBS_SOURCE_VIDEO | OBS_SOURCE_CUSTOM_DRAW,
            get_name = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&GetName,
            create = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&Create,
            destroy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Destroy,
            get_width = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetWidth,
            get_height = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetHeight,
            video_render = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Render,
        };
        obs_register_source_s(&info, (nuint)sizeof(obs_source_info));
        _registered = true;
    }

    /// <summary>La pone en pantalla: en el lienzo principal (<paramref name="canvas"/> = null) o en otro. null si no se pudo.</summary>
    public static ObsOverlay? Show(ObsEngine engine, ObsCanvas? canvas, int width, int height, IReadOnlyList<OverlayImage> images, OverlayFrame frame, OverlayClock clock)
    {
        if (!_registered) return null;
        var source = engine.Invoke(() =>
        {
            _next = new Instance { Images = images, Frame = frame, Clock = clock, W = (uint)width, H = (uint)height };
            try { return ObsSource.Create(engine, TypeId, "anuncio " + Guid.NewGuid().ToString("N")[..6], isPrivate: true); }
            finally { _next = null; }
        });
        if (source == null) return null;
        if (canvas != null) canvas.SetOverlay(Channel, source); else engine.SetOutputSource(Channel, source);
        return new ObsOverlay(engine, source, canvas);
    }

    public void Dispose()
    {
        if (!_source.IsAlive) return;
        if (_canvas != null) _canvas.SetOverlay(Channel, null); else _engine.SetOutputSource(Channel, null);
        _source.Dispose();
    }

    // ------------------------------------------------------------------ callbacks de libobs (nunca lanzan)

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr GetName(IntPtr typeData) => _nameStr;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr Create(IntPtr settings, IntPtr source)
    {
        try
        {
            if (_next is not { } inst) return IntPtr.Zero;
            Instances[source] = inst;
            return source;
        }
        catch { return IntPtr.Zero; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Destroy(IntPtr data)
    {
        try
        {
            if (!Instances.TryRemove(data, out var inst)) return;
            obs_enter_graphics();
            try
            {
                if (inst.Textures is { } tex) foreach (var t in tex) if (t != IntPtr.Zero) gs_texture_destroy(t);
                inst.Textures = null;
            }
            finally { obs_leave_graphics(); }
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetWidth(IntPtr data) => Instances.TryGetValue(data, out var i) ? i.W : 0;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetHeight(IntPtr data) => Instances.TryGetValue(data, out var i) ? i.H : 0;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Render(IntPtr data, IntPtr baseEffect)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst) || inst.Failed || !EnsureEffect() || !EnsureTextures(inst)) return;
            double t = inst.Clock.Now(obs_get_video_frame_time());
            inst.Clock.Elapsed = t;
            Span<OverlaySprite> sprites = stackalloc OverlaySprite[MaxSprites];
            int n = Math.Min(inst.Frame(t, sprites), MaxSprites);
            Interlocked.Increment(ref _renders);
            if (n <= 0) return;
            bool wasSrgb = gs_framebuffer_srgb_enabled();
            gs_enable_framebuffer_srgb(false);
            gs_blend_state_push();
            gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
            try
            {
                fixed (byte* tech = "Draw\0"u8)
                    for (int i = 0; i < n; i++) Draw(inst, sprites[i], tech);
            }
            finally
            {
                gs_blend_state_pop();
                gs_enable_framebuffer_srgb(wasSrgb);
            }
        }
        catch { }
    }

    static void Draw(Instance inst, in OverlaySprite s, byte* tech)
    {
        if ((uint)s.Image >= (uint)inst.Textures!.Length || s.W < 0.5f || s.H < 0.5f || s.Alpha <= 0) return;
        IntPtr tex = inst.Textures[s.Image];
        var img = inst.Images[s.Image];
        if (tex == IntPtr.Zero) return;
        float* v = stackalloc float[4];
        gs_effect_set_texture(_pImage, tex);
        v[0] = s.W; v[1] = s.H; gs_effect_set_vec2(_pSize, v);
        v[0] = s.ClipX0 - s.X; v[1] = s.ClipY0 - s.Y; v[2] = s.ClipX1 - s.X; v[3] = s.ClipY1 - s.Y; gs_effect_set_vec4(_pClip, v);
        gs_effect_set_float(_pAlpha, s.Alpha);
        gs_matrix_push();
        gs_matrix_translate3f(s.X, s.Y, 0);
        gs_matrix_scale3f(s.W / img.Width, s.H / img.Height, 1);
        while (gs_effect_loop(_effect, tech)) gs_draw_sprite(tex, 0, (uint)img.Width, (uint)img.Height);
        gs_matrix_pop();
    }

    static bool EnsureTextures(Instance inst)
    {
        if (inst.Textures != null) return true;
        var tex = new IntPtr[inst.Images.Count];
        for (int i = 0; i < tex.Length; i++)
        {
            var img = inst.Images[i];
            if (img.Width <= 0 || img.Height <= 0 || img.Bgra.Length < img.Width * img.Height * 4) continue;
            fixed (byte* p = img.Bgra)
            {
                byte* level = p;
                tex[i] = gs_texture_create((uint)img.Width, (uint)img.Height, GS_BGRA, 1, &level, 0);
            }
            if (tex[i] != IntPtr.Zero) continue;
            ObsEngine.Emit(ObsLogLevel.Error, $"[anuncio] la tarjeta no aceptó una imagen de {img.Width}x{img.Height}");
            inst.Textures = tex; // que Destroy suelte las que sí
            inst.Failed = true;
            return false;
        }
        inst.Textures = tex;
        return true;
    }

    static bool EnsureEffect()
    {
        if (_effect != IntPtr.Zero) return true;
        if (_effectFailed) return false;
        byte* err = null;
        IntPtr e;
        fixed (byte* c = Encoding.UTF8.GetBytes(EffectCode + "\0")) fixed (byte* f = "sp4-anuncio.effect\0"u8) e = gs_effect_create(c, f, &err);
        string? why = err == null ? null : Marshal.PtrToStringUTF8((IntPtr)err);
        if (err != null) bfree(err);
        if (e == IntPtr.Zero)
        {
            _effectFailed = true;
            ObsEngine.Emit(ObsLogLevel.Error, "[anuncio] el efecto no compiló: " + (why ?? "?"));
            return false;
        }
        IntPtr P(ReadOnlySpan<byte> n) { fixed (byte* p = n) return gs_effect_get_param_by_name(e, p); }
        _pImage = P("image\0"u8); _pSize = P("size\0"u8); _pClip = P("clip\0"u8); _pAlpha = P("alpha\0"u8);
        _effect = e;
        return true;
    }

    /// <summary>La imagen por su transparencia, recortada con el borde suavizado de un píxel.</summary>
    internal const string EffectCode = """
uniform float4x4 ViewProj;
uniform texture2d image;
uniform float2 size;
uniform float4 clip;
uniform float alpha;

sampler_state def_sampler {
	Filter   = Linear;
	AddressU = Clamp;
	AddressV = Clamp;
};

struct VertData {
	float4 pos : POSITION;
	float2 uv  : TEXCOORD0;
};

VertData VSMain(VertData v_in)
{
	VertData o;
	o.pos = mul(float4(v_in.pos.xyz, 1.0), ViewProj);
	o.uv  = v_in.uv;
	return o;
}

float4 PSMain(VertData v_in) : TARGET
{
	float2 p = v_in.uv * size;
	float2 a = saturate(p - clip.xy + 0.5) * saturate(clip.zw - p + 0.5);
	return image.Sample(def_sampler, v_in.uv) * (alpha * a.x * a.y);
}

technique Draw
{
	pass
	{
		vertex_shader = VSMain(v_in);
		pixel_shader  = PSMain(v_in);
	}
}
""";
}
