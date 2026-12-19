using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Lo que el filtro de estilo dibuja. Inmutable: la interfaz pone uno nuevo y el hilo de gráficos lee el último
/// (asignar una referencia es atómico; no hay candados en el dibujo).
/// </summary>
public sealed record StyleLook(
    bool Circle,
    double Radius,          // fracción del lado corto (0.5 = lados redondos); se ignora en el círculo
    bool Shadow,
    double Softness,        // 0..1
    bool Border,
    double BorderPx,        // grosor en píxeles del lienzo
    byte R, byte G, byte B, // color del borde (sRGB)
    double BoxW, double BoxH,  // tamaño de la caja de la escena (píxeles del lienzo): de ahí sale la escala
    double PadFraction,        // espacio para la sombra, fracción del lado corto (SourceStyle.PadFraction)
    double Zoom = 1,           // acercar dentro de la forma (1..3)
    double FocusX = 0.5,       // qué parte de la fuente va al centro (fracciones de la fuente)
    double FocusY = 0.5)
{
    /// <summary>Píxeles de la fuente por cada lado. La misma cuenta que LayoutMath.PadPixels (hay una prueba).</summary>
    public static uint PadPixels(double fraction, uint minSide) => (uint)Math.Ceiling(fraction * minSide) + 2;

    /// <summary>
    /// Esquina de arriba a la izquierda (píxeles de la fuente) de lo que se ve con el acercamiento, y el zoom ya metido en
    /// 1..3. La misma cuenta que ZoomMath.Window del núcleo (hay una prueba).
    /// </summary>
    public static (double X, double Y, double Zoom) Window(double sw, double sh, double vw, double vh, double zoom, double fx, double fy)
    {
        double z = double.IsNaN(zoom) || double.IsInfinity(zoom) ? 1 : Math.Clamp(zoom, 1, 3);
        if (double.IsNaN(fx) || double.IsInfinity(fx)) fx = 0.5;
        if (double.IsNaN(fy) || double.IsInfinity(fy)) fy = 0.5;
        double w = Math.Min(sw, Math.Max(1e-6, vw / z)), h = Math.Min(sh, Math.Max(1e-6, vh / z));
        double cx = Math.Clamp(fx * sw, w / 2, sw - w / 2), cy = Math.Clamp(fy * sh, h / 2, sh - h / 2);
        return (cx - w / 2, cy - h / 2, z);
    }
}

/// <summary>
/// «sp4_estilo»: un filtro de video propio, registrado desde la app en libobs (obs_register_source_s), que dibuja en un
/// solo paso de la tarjeta de video la forma (esquinas redondeadas o círculo, con borde suavizado de un píxel), el borde
/// (sigue la forma exacta) y la sombra (gaussiana de verdad, con erf sobre la distancia a la forma: suave, sin escalones).
/// Agranda la fuente un margen (<see cref="StyleLook.Pad"/>) para que la sombra quepa fuera de la imagen.
///
/// Por qué así y no con máscaras PNG: con image_mask hacía falta un PNG por tamaño, una fuente de color para el borde y
/// otra para la sombra, agrupadas; el borde de la máscara se ve escalonado al achicarla y la sombra no sigue la forma.
/// Un efecto (HLSL de OBS) calcula todo por píxel con la distancia a un rectángulo redondeado (SDF): borde nítido a
/// cualquier tamaño y nada de archivos. Costo: un render a textura de la cámara (lo que hace cualquier filtro de OBS) y
/// un dibujo del tamaño de la cámara en pantalla. Sin estilo («Limpia») no se pone el filtro: costo cero.
/// </summary>
public static unsafe class ObsStyleFilter
{
    public const string TypeId = "sp4_estilo";

    sealed class Instance
    {
        public IntPtr Source;
        public volatile StyleLook? Look;
    }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    static IntPtr _idStr, _nameStr;
    static bool _registered;
    static IntPtr _effect;
    static volatile bool _effectFailed;
    static int _renders;

    // parámetros del efecto (se buscan una vez)
    static IntPtr _pOut, _pShape, _pSrc, _pCrop, _pZoomInv, _pPad, _pRadius, _pAa, _pBorderW, _pBorderCol, _pShadowA, _pSigma, _pShadowOff, _pBox;

    /// <summary>Cuántas veces se dibujó el filtro (para el autotest: prueba de que de verdad corre en la tarjeta).</summary>
    public static int Renders => _renders;
    /// <summary>El efecto no compiló (se dibuja la fuente sin estilo y se avisa en el registro).</summary>
    public static bool EffectFailed => _effectFailed;
    public static bool IsRegistered => _registered;

    /// <summary>Lo registra en libobs. Una vez, en el hilo del motor, después de obs_startup.</summary>
    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: estilo");
        var info = new obs_source_info
        {
            id = _idStr,
            type = OBS_SOURCE_TYPE_FILTER,
            output_flags = OBS_SOURCE_VIDEO | OBS_SOURCE_SRGB,
            get_name = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&GetName,
            create = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&Create,
            destroy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Destroy,
            get_width = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetWidth,
            get_height = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetHeight,
            video_render = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Render,
        };
        obs_register_source_s(&info, (nuint)sizeof(obs_source_info));
        _registered = true;
        ObsEngine.Emit(ObsLogLevel.Info, $"[estilo] filtro «{TypeId}» registrado (obs_source_info de {sizeof(obs_source_info)} bytes)");
    }

    /// <summary>Pone el filtro en la fuente (al final de su cadena) con este aspecto. null si no se pudo.</summary>
    public static ObsFilter? Add(ObsEngine engine, ObsSource source, StyleLook look)
    {
        if (!_registered) return null;
        return ObsFilter.Add(engine, source, TypeId, "sp4-estilo", new ObsSettings(), beforeAdd: h =>
        {
            if (Instances.TryGetValue(h, out var inst)) inst.Look = look;
        });
    }

    /// <summary>Cambia lo que dibuja (instantáneo: el próximo cuadro ya sale así).</summary>
    public static void Set(ObsFilter filter, StyleLook look)
    {
        if (Instances.TryGetValue(filter.Handle, out var inst)) inst.Look = look;
    }

    // ------------------------------------------------------------------ callbacks de libobs

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr GetName(IntPtr typeData) => _nameStr;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr Create(IntPtr settings, IntPtr source)
    {
        try
        {
            var inst = new Instance { Source = source };
            Instances[source] = inst;
            return source; // «data» de libobs = la fuente misma; con ella se busca la instancia
        }
        catch { return IntPtr.Zero; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Destroy(IntPtr data)
    {
        try { Instances.TryRemove(data, out _); } catch { }
    }

    /// <summary>
    /// Medidas: la fuente (sw×sh), lo visible (cw×ch: el círculo es el cuadrado del centro), el margen para la sombra
    /// y lo que sale (cw+2·pad × ch+2·pad).
    /// </summary>
    static bool Geometry(Instance inst, StyleLook look, out uint sw, out uint sh, out uint cw, out uint ch, out uint pad)
    {
        sw = sh = cw = ch = pad = 0;
        IntPtr target = obs_filter_get_target(inst.Source);
        if (target == IntPtr.Zero) return false;
        sw = obs_source_get_base_width(target);
        sh = obs_source_get_base_height(target);
        if (sw == 0 || sh == 0) return false;
        uint m = Math.Min(sw, sh);
        cw = look.Circle ? m : sw;
        ch = look.Circle ? m : sh;
        pad = StyleLook.PadPixels(look.PadFraction, m);
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetWidth(IntPtr data)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst) || inst.Look is not { } look) return PassWidth(data);
            return Geometry(inst, look, out _, out _, out uint cw, out _, out uint pad) ? cw + 2 * pad : 0;
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetHeight(IntPtr data)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst) || inst.Look is not { } look) return PassHeight(data);
            return Geometry(inst, look, out _, out _, out _, out uint ch, out uint pad) ? ch + 2 * pad : 0;
        }
        catch { return 0; }
    }

    static uint PassWidth(IntPtr source) { IntPtr t = obs_filter_get_target(source); return t == IntPtr.Zero ? 0 : obs_source_get_base_width(t); }
    static uint PassHeight(IntPtr source) { IntPtr t = obs_filter_get_target(source); return t == IntPtr.Zero ? 0 : obs_source_get_base_height(t); }

    static float Lin(byte c)
    {
        double v = c / 255.0;
        return (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Render(IntPtr data, IntPtr baseEffect)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst)) return;
            IntPtr src = inst.Source;
            var look = inst.Look;
            if (ObsMirror.Bypassing || look == null || _effectFailed || !EnsureEffect() || !Geometry(inst, look, out uint sw, out uint sh, out uint cw, out uint ch, out uint pad))
            {
                obs_source_skip_video_filter(src);
                return;
            }
            uint ow = cw + 2 * pad, oh = ch + 2 * pad;
            // Escala de la escena (píxeles del lienzo por píxel de la fuente), como la caja SCALE_INNER de OBS.
            double scale = look.BoxW > 0 && look.BoxH > 0 ? Math.Min(look.BoxW / ow, look.BoxH / oh) : 1.0;
            if (scale <= 0.0001) scale = 1.0;
            double m = Math.Min(cw, ch);

            // OBS_NO_DIRECT_RENDERING: la cámara va a una textura de su tamaño y el efecto dibuja el tamaño con margen.
            if (!obs_source_process_filter_begin(src, GS_RGBA, OBS_NO_DIRECT_RENDERING)) return;

            float* v = stackalloc float[4];
            v[0] = ow; v[1] = oh; gs_effect_set_vec2(_pOut, v);
            v[0] = cw; v[1] = ch; gs_effect_set_vec2(_pShape, v);
            v[0] = sw; v[1] = sh; gs_effect_set_vec2(_pSrc, v);
            // Acercar: la forma enseña una ventana de la fuente (cw/zoom × ch/zoom) centrada en el foco y metida en la
            // fuente. A 1× y en el centro es lo de siempre (el círculo, el cuadrado del medio). Mismo paso, una
            // multiplicación más por píxel.
            var (wx, wy, zoom) = StyleLook.Window(sw, sh, cw, ch, look.Zoom, look.FocusX, look.FocusY);
            v[0] = (float)wx; v[1] = (float)wy; gs_effect_set_vec2(_pCrop, v);
            gs_effect_set_float(_pZoomInv, (float)(1.0 / zoom));
            gs_effect_set_float(_pPad, pad);
            double radius = look.Circle ? m / 2 : Math.Clamp(look.Radius, 0, 0.5) * m;
            gs_effect_set_float(_pRadius, (float)radius);
            // Un píxel de pantalla de suavizado, sea cual sea la escala: borde liso sin verse borroso.
            gs_effect_set_float(_pAa, (float)(1.0 / scale));
            gs_effect_set_float(_pBorderW, look.Border ? (float)(look.BorderPx / scale) : 0f);
            v[0] = Lin(look.R); v[1] = Lin(look.G); v[2] = Lin(look.B); v[3] = 1f; gs_effect_set_vec4(_pBorderCol, v);
            gs_effect_set_float(_pShadowA, look.Shadow ? 0.6f : 0f);
            double soft = Math.Clamp(look.Softness, 0, 1);
            gs_effect_set_float(_pSigma, (float)Math.Max(0.5, (0.02 + 0.08 * soft) * m));
            // Corrimiento hacia abajo (luz de arriba). Corrimiento + 3 desenfoques = SourceStyle.PadFraction.
            v[0] = 0; v[1] = (float)((0.02 + 0.04 * soft) * m); gs_effect_set_vec2(_pShadowOff, v);
            // Achicada mucho (p. ej. 1080p a un 25 %): 4 muestras por píxel para que la imagen no titile.
            // Con zoom cada píxel de la fuente se ve más grande: cuenta la escala de verdad.
            double eff = scale * zoom;
            gs_effect_set_float(_pBox, eff < 0.75 ? (float)(0.25 / eff) : 0f);

            gs_blend_state_push();
            gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA); // el efecto da alfa premultiplicado
            obs_source_process_filter_end(src, _effect, ow, oh);
            gs_blend_state_pop();
            Interlocked.Increment(ref _renders);
        }
        catch { /* nunca lanzar hacia libobs */ }
    }

    static bool EnsureEffect()
    {
        if (_effect != IntPtr.Zero) return true;
        if (_effectFailed) return false;
        byte[] code = Encoding.UTF8.GetBytes(EffectCode + "\0");
        byte[] file = Encoding.UTF8.GetBytes("sp4-estilo.effect\0");
        byte* err = null;
        IntPtr e;
        fixed (byte* c = code) fixed (byte* f = file) e = gs_effect_create(c, f, &err);
        if (e == IntPtr.Zero)
        {
            string why = err == null ? "?" : Marshal.PtrToStringUTF8((IntPtr)err) ?? "?";
            if (err != null) bfree(err);
            _effectFailed = true;
            ObsEngine.Emit(ObsLogLevel.Error, "[estilo] el efecto no compiló: " + why);
            return false;
        }
        if (err != null) bfree(err);
        IntPtr P(string n) { byte[] b = Encoding.UTF8.GetBytes(n + "\0"); fixed (byte* p = b) return gs_effect_get_param_by_name(e, p); }
        _pOut = P("out_size"); _pShape = P("shape_size"); _pSrc = P("src_size"); _pCrop = P("crop_off"); _pZoomInv = P("zoom_inv"); _pPad = P("pad");
        _pRadius = P("radius"); _pAa = P("aa"); _pBorderW = P("border_w"); _pBorderCol = P("border_col");
        _pShadowA = P("shadow_a"); _pSigma = P("shadow_sigma"); _pShadowOff = P("shadow_off"); _pBox = P("box_tap");
        _effect = e;
        ObsEngine.Emit(ObsLogLevel.Info, "[estilo] efecto compilado");
        return true;
    }

    /// <summary>
    /// El efecto (lenguaje de efectos de OBS, se traduce a HLSL en D3D11). La imagen llega premultiplicada (así la deja
    /// el render a textura de libobs) y sale premultiplicada. Todo en píxeles de la fuente.
    /// </summary>
    internal const string EffectCode = """
uniform float4x4 ViewProj;
uniform texture2d image;
uniform float2 out_size;
uniform float2 shape_size;
uniform float2 src_size;
uniform float2 crop_off;
uniform float zoom_inv;
uniform float pad;
uniform float radius;
uniform float aa;
uniform float border_w;
uniform float4 border_col;
uniform float shadow_a;
uniform float shadow_sigma;
uniform float2 shadow_off;
uniform float box_tap;

sampler_state textureSampler {
	Filter    = Linear;
	AddressU  = Clamp;
	AddressV  = Clamp;
};

struct VertData {
	float4 pos : POSITION;
	float2 uv  : TEXCOORD0;
};

VertData VSDefault(VertData v_in)
{
	VertData v;
	v.pos = mul(float4(v_in.pos.xyz, 1.0), ViewProj);
	v.uv = v_in.uv;
	return v;
}

float sd_rrect(float2 p, float2 hs, float r)
{
	float2 q = abs(p) - hs + float2(r, r);
	return length(max(q, float2(0.0, 0.0))) + min(max(q.x, q.y), 0.0) - r;
}

float erf_approx(float x)
{
	float s = x < 0.0 ? -1.0 : 1.0;
	float a = abs(x);
	float t = 1.0 / (1.0 + 0.3275911 * a);
	float y = 1.0 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * exp(-a * a);
	return s * y;
}

float4 sample_cam(float2 px)
{
	float2 uv = px / src_size;
	if (box_tap > 0.0) {
		float2 o = float2(box_tap, box_tap) / src_size;
		return (image.SampleLevel(textureSampler, uv + float2(-o.x, -o.y), 0.0) +
			image.SampleLevel(textureSampler, uv + float2( o.x, -o.y), 0.0) +
			image.SampleLevel(textureSampler, uv + float2(-o.x,  o.y), 0.0) +
			image.SampleLevel(textureSampler, uv + float2( o.x,  o.y), 0.0)) * 0.25;
	}
	return image.SampleLevel(textureSampler, uv, 0.0);
}

float4 PSStyle(VertData v_in) : TARGET
{
	float2 px = v_in.uv * out_size;
	float2 hs = shape_size * 0.5;
	float2 p = px - float2(pad, pad) - hs;
	float d = sd_rrect(p, hs, radius);
	float cov = saturate(0.5 - d / aa);

	// Solo se lee la cámara donde se ve (afuera, en el margen, solo hay sombra), y donde la cámara tapa todo no se
	// calcula la sombra: menos trabajo por píxel (SampleLevel deja saltar de verdad; no hay mipmaps).
	float4 fg = float4(0.0, 0.0, 0.0, 0.0);
	if (cov > 0.0) {
		float4 cam = sample_cam(crop_off + (px - float2(pad, pad)) * zoom_inv);
		float bcov = border_w > 0.0 ? saturate(0.5 + (d + border_w) / aa) : 0.0;
		fg = lerp(cam, float4(border_col.rgb, 1.0), bcov) * cov;
		if (fg.a >= 0.999)
			return fg;
	}
	float sh = 0.0;
	if (shadow_a > 0.0) {
		float ds = sd_rrect(p - shadow_off, hs, radius);
		sh = shadow_a * 0.5 * (1.0 - erf_approx(ds / (shadow_sigma * 1.41421356)));
	}
	return float4(fg.rgb, fg.a + sh * (1.0 - fg.a));
}

technique Draw
{
	pass
	{
		vertex_shader = VSDefault(v_in);
		pixel_shader  = PSStyle(v_in);
	}
}
""";
}
