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
    double FocusY = 0.5,
    BorderMotion? Motion = null,  // borde animado (null = quieto)
    double Aspect = 0)            // proporción de lo que se ve, recortado por los lados (0 = la de la fuente)
{
    /// <summary>Lo que la forma enseña a 1×. La misma cuenta que ZoomMath.View del núcleo (hay una prueba).</summary>
    public static (uint W, uint H) View(uint sw, uint sh, double aspect)
    {
        if (sw == 0 || sh == 0 || !(aspect > 0)) return (sw, sh);
        return (double)sw / sh > aspect
            ? ((uint)Math.Clamp(Math.Round(sh * aspect), 1, sw), sh)
            : (sw, (uint)Math.Clamp(Math.Round(sw / aspect), 1, sh));
    }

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
/// El borde animado. Kind: el índice en BorderAnims.All del núcleo (0 = quieto; hay una prueba de los que se usan aquí).
/// GlowFraction: hasta dónde sale el resplandor (fracción del lado corto; cabe en PadFraction).
/// </summary>
public sealed record BorderMotion(int Kind, double Speed, double GlowFraction, double Strength,
    (byte R, byte G, byte B) A, (byte R, byte G, byte B) B, (byte R, byte G, byte B) C)
{
    public const int Voice = 4, Neon = 6;
    public static readonly BorderMotion Still = new(0, 0, 0, 0, default, default, default);

    /// <summary>Cuánto han subido las llamas y cambiado los rayos (en celdas del ruido, que se repite cada 64).</summary>
    public static float Flow(double t) => (float)(t * 1.6 % 64);

    /// <summary>
    /// El neón: prendido con un temblor leve y, cada 6 segundos, dos bajones seguidos y uno suelto. Nunca se apaga del
    /// todo ni pasa de tres por segundo (los destellos rápidos le hacen daño a quien es sensible a la luz).
    /// </summary>
    public static double NeonLevel(double t)
    {
        double s = t / 2 % 6;
        static double Dip(double s, double at) => Math.Exp(-Math.Pow((s - at) / 0.055, 2));
        return Math.Clamp(0.96 + 0.04 * Math.Sin(t * 9) - 0.7 * Dip(s, 0.4) - 0.5 * Dip(s, 0.85) - 0.6 * Dip(s, 3.6), 0, 1);
    }

    /// <summary>
    /// Las cuatro fases del efecto, ya dentro de una vuelta: el tiempo crece en double y a la tarjeta le llega siempre un
    /// número chico (en float, a las horas de transmisión la animación iría a brincos).
    /// </summary>
    public static (float X, float Y, float Z, float Turn) Phases(double t)
    {
        const double Tau = Math.PI * 2;
        return ((float)(t * 0.6 % Tau), (float)(t % Tau), (float)(t * 1.35 % Tau), (float)(t * 0.16 % 1));
    }

    /// <summary>Nivel del micrófono (dB, pico) a 0..1: por debajo de −45 dB no se mueve, hablando normal llega arriba.</summary>
    public static double VoiceTarget(double db) => double.IsNaN(db) ? 0 : Math.Clamp((db + 45) / 33, 0, 1);

    /// <summary>Sube enseguida y baja suave, igual a 30 que a 60 cuadros por segundo.</summary>
    public static double Follow(double level, double target, double dt) =>
        level + (target - level) * (1 - Math.Exp(-dt / (target > level ? 0.04 : 0.28)));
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
        // Del borde animado; solo los toca el hilo de gráficos.
        public ulong LastFrame;
        public double Time, Voice;
    }

    /// <summary>
    /// Medidores de los micrófonos del mezclador, para «Reacciona a tu voz». La interfaz pone una lista nueva y el dibujo
    /// solo lee su último nivel (ni candados ni llamadas a libobs).
    /// </summary>
    public static volatile ObsVolMeter[] VoiceMeters = Array.Empty<ObsVolMeter>();
    /// <summary>Solo para el autotest: nivel en dB que se usa en vez del micrófono (NaN = el micrófono).</summary>
    public static double VoiceForTest = double.NaN;

    static void Advance(Instance inst, BorderMotion m)
    {
        ulong now = obs_get_video_frame_time();
        if (now == inst.LastFrame) return; // el mismo cuadro dibujado otra vez (vista previa, los dos lienzos)
        double dt = inst.LastFrame == 0 || now < inst.LastFrame ? 0 : Math.Min((now - inst.LastFrame) / 1e9, 0.25);
        inst.LastFrame = now;
        inst.Time += dt * 2 * m.Speed; // se suma: cambiar la velocidad no hace brincar la animación
        if (m.Kind != BorderMotion.Voice) return;
        double db = VoiceForTest;
        if (double.IsNaN(db))
        {
            db = ObsVolMeter.Silence;
            foreach (var meter in VoiceMeters) db = Math.Max(db, Math.Max(meter.PeakLeft, meter.PeakRight));
        }
        inst.Voice = BorderMotion.Follow(inst.Voice, BorderMotion.VoiceTarget(db), dt);
    }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    static IntPtr _idStr, _nameStr;
    static bool _registered;
    static IntPtr _effect;
    static volatile bool _effectFailed;
    static int _renders;

    // parámetros del efecto (se buscan una vez)
    static IntPtr _pOut, _pShape, _pSrc, _pCrop, _pZoomInv, _pPad, _pRadius, _pAa, _pBorderW, _pBorderCol, _pShadowA, _pSigma, _pShadowOff, _pBox,
        _pAnim, _pPhase, _pGlow, _pGlowA, _pLevel, _pFlow, _pColB, _pColC;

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
    /// Medidas: la fuente (sw×sh), lo visible (cw×ch: el círculo es el cuadrado del centro; recortada, su proporción), el margen para la sombra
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
        (cw, ch) = StyleLook.View(sw, sh, look.Circle ? 1 : look.Aspect);
        pad = StyleLook.PadPixels(look.PadFraction, Math.Min(cw, ch));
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
            // Siempre se ponen todos, también con el borde quieto: libobs los borra al terminar cada técnica y, si falta uno
            // («Not all shader parameters were set»), no dibuja nada.
            var motion = look.Border && look.Motion is { } mo ? mo : BorderMotion.Still;
            if (motion.Kind != 0) Advance(inst, motion);
            var (cr, cg, cb) = motion.Kind != 0 ? motion.A : (look.R, look.G, look.B);
            v[0] = Lin(cr); v[1] = Lin(cg); v[2] = Lin(cb); v[3] = 1f; gs_effect_set_vec4(_pBorderCol, v);
            v[0] = Lin(motion.B.R); v[1] = Lin(motion.B.G); v[2] = Lin(motion.B.B); v[3] = 1f; gs_effect_set_vec4(_pColB, v);
            v[0] = Lin(motion.C.R); v[1] = Lin(motion.C.G); v[2] = Lin(motion.C.B); v[3] = 1f; gs_effect_set_vec4(_pColC, v);
            gs_effect_set_float(_pAnim, motion.Kind);
            (v[0], v[1], v[2], v[3]) = BorderMotion.Phases(inst.Time); gs_effect_set_vec4(_pPhase, v);
            gs_effect_set_float(_pFlow, BorderMotion.Flow(inst.Time));
            gs_effect_set_float(_pGlow, (float)(motion.GlowFraction * m));
            gs_effect_set_float(_pGlowA, (float)motion.Strength);
            gs_effect_set_float(_pLevel, (float)(motion.Kind == BorderMotion.Neon ? BorderMotion.NeonLevel(inst.Time) : inst.Voice));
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
        _pAnim = P("anim"); _pPhase = P("phase"); _pGlow = P("glow"); _pGlowA = P("glow_a"); _pLevel = P("level"); _pFlow = P("flow"); _pColB = P("col_b"); _pColC = P("col_c");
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
uniform float anim;
uniform float4 phase;
uniform float glow;
uniform float glow_a;
uniform float level;
uniform float flow;
uniform float4 col_b;
uniform float4 col_c;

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

// En qué punto de la vuelta (0..1) queda p, medido por el contorno de la forma: la luz va a la misma velocidad en los
// lados y en las esquinas, sea círculo o rectángulo.
float around(float2 p, float2 hs, float r)
{
	float2 c = max(hs - float2(r, r), float2(0.0, 0.0));
	float2 a = abs(p);
	float2 e = a - c;
	float arc = r * 1.57079633;
	float quarter = max(c.x + c.y + arc, 0.001);
	float s = 0.0;
	if (e.x > 0.0 && e.y > 0.0)
		s = c.y + r * atan2(e.y, e.x);
	else if (e.x > e.y)
		s = min(a.y, c.y);
	else
		s = c.y + arc + c.x - min(a.x, c.x);
	if (p.x < 0.0) {
		if (p.y < 0.0)
			s = 2.0 * quarter + s;
		else
			s = 2.0 * quarter - s;
	} else if (p.y < 0.0) {
		s = 4.0 * quarter - s;
	}
	return s / (4.0 * quarter);
}

// Cuánto brilla la luz en este punto: la cola que se apaga por detrás y un frente corto y suave por delante.
float light_at(float u)
{
	float t = 1.0 - frac(phase.w - u + 1.0);
	float front = saturate(1.0 - t / 0.05);
	return max(t * t * t * t, front * front);
}

float hash_at(float2 i, float2 period)
{
	i = i - period * floor(i / period);
	return frac(sin(dot(i, float2(12.9898, 78.233))) * 43758.5453);
}

// Ruido suave que se repite cada «period» celdas: cierra sin costura al dar la vuelta y cuando el tiempo vuelve a cero.
float noise_at(float2 q, float2 period)
{
	float2 i = floor(q);
	float2 f = q - i;
	f = f * f * (3.0 - 2.0 * f);
	return lerp(lerp(hash_at(i, period), hash_at(i + float2(1.0, 0.0), period), f.x),
		lerp(hash_at(i + float2(0.0, 1.0), period), hash_at(i + float2(1.0, 1.0), period), f.x), f.y);
}

// Chispas: un punto redondo en algunas celdas de una rejilla que sube con el tiempo.
float ember_at(float u, float r, float cells, float t)
{
	float2 q = float2(u * cells, r * cells * 0.055 - t);
	float2 i = floor(q);
	float2 period = float2(cells, 64.0);
	float n = hash_at(i, period);
	float2 at = float2(0.3 + 0.4 * hash_at(i + float2(7.0, 3.0), period), 0.3 + 0.4 * n);
	return saturate((0.2 - length(q - i - at)) / 0.1) * step(0.62, n);
}

// Un rayo: qué tan cerca está d de una línea quebrada que cambia con el tiempo.
float bolt_at(float u, float d, float cells, float t)
{
	float off = 0.55 * noise_at(float2(u * cells, t), float2(cells, 64.0)) + 0.3 * noise_at(float2(u * cells * 3.0, t), float2(cells * 3.0, 64.0));
	float k = saturate(1.0 - abs(d / max(glow, 0.001) - off) / 0.14);
	return k * k * k * smoothstep(0.25, 0.6, noise_at(float2(u * 6.0 + 0.5, t), float2(6.0, 64.0)));
}

// Color del borde animado en el punto u de la vuelta y, en a, cuánto tapa el resplandor a la distancia d de la forma
// (d = 0 en el borde mismo). El resplandor llega a cero antes de acabarse el margen. up: 1 arriba, -1 abajo.
// corner: 1 en las esquinas (o las diagonales del círculo), 0 en medio de los lados.
float4 anim_at(float u, float d, float up, float corner)
{
	float th = u * 6.28318531;
	float3 white = float3(1.0, 1.0, 1.0);
	float3 c = border_col.rgb;
	float h = glow;
	float k = 1.0;
	if (anim < 1.5) {
		// Aurora
		float w1 = 0.5 + 0.5 * sin(th + phase.x);
		float w2 = 0.5 + 0.5 * sin(2.0 * th - phase.y);
		c = lerp(lerp(border_col.rgb, col_b.rgb, w1), col_c.rgb, w2 * 0.75);
		h = glow * (0.3 + 0.35 * (0.5 + 0.5 * sin(3.0 * th + phase.y)) + 0.35 * (0.5 + 0.5 * sin(5.0 * th - phase.z)));
		k = 0.75 + 0.25 * sin(2.0 * th - phase.x);
	} else if (anim < 2.5) {
		// Luz que da la vuelta
		k = light_at(u);
		c = lerp(border_col.rgb * (0.22 + 0.78 * k), white, k * k * 0.5);
	} else if (anim < 3.5) {
		// Dos colores
		c = lerp(border_col.rgb, col_b.rgb, 0.5 + 0.5 * sin(th - phase.y));
	} else if (anim < 4.5) {
		// Con tu voz
		c = lerp(border_col.rgb * 0.7, lerp(border_col.rgb, white, 0.06), level);
		h = glow * (0.25 + 0.75 * level);
		k = level;
	} else if (anim < 5.5) {
		// Fuego: las llamas suben (más altas arriba) y se enfrían al alejarse
		float y = d / max(glow, 0.001) * 2.0;
		float n = 0.65 * noise_at(float2(u * 26.0, y - flow), float2(26.0, 64.0)) + 0.35 * noise_at(float2(u * 52.0, 2.0 * (y - flow)), float2(52.0, 128.0));
		h = glow * (0.72 + 0.28 * up) * saturate(0.1 + 1.5 * n * n + 0.3 * n);
		float heat = saturate(1.0 - d / max(h, 0.001)) * (0.55 + 0.6 * n);
		c = lerp(lerp(border_col.rgb, col_b.rgb, saturate(heat * 1.8)), col_c.rgb, saturate(heat * 1.8 - 0.9));
		k = 1.25;
	} else if (anim < 6.5) {
		// Neón: el tubo casi blanco por dentro del color; level parpadea
		c = lerp(border_col.rgb * 0.3, lerp(border_col.rgb, white, 0.3 * (1.0 - saturate(d / max(glow * 0.3, 0.001)))), level);
		k = 0.15 + 0.85 * level;
	} else if (anim < 7.5) {
		// Arcoíris
		float3 r = saturate(abs(frac(u - phase.w + 1.0 + float3(0.0, 0.6666667, 0.3333333)) * 6.0 - 3.0) - 1.0);
		c = r * r;
	} else if (anim > 9.5) {
		// Visión nocturna: verde, un barrido de radar, marcas de brújula, esquinas de mira y grano
		float r = d / max(glow, 0.001);
		float sweep = light_at(u);
		float grain = noise_at(float2(u * 160.0, r * 14.0 + floor(flow * 8.0) * 7.0), float2(160.0, 3584.0));
		float bracket = saturate(1.0 - abs(r - 0.78) / 0.07) * smoothstep(0.62, 0.68, corner);
		float mark = saturate(1.0 - abs(frac(u * 48.0) - 0.5) / 0.09) * saturate((r - 0.18) / 0.05) * saturate((0.46 - r) / 0.05);
		float f = saturate(1.0 - r);
		c = lerp(col_b.rgb, border_col.rgb, saturate(0.35 + sweep + bracket + 0.25 * grain));
		c = lerp(c, col_c.rgb, saturate(sweep * sweep * 0.8));
		return float4(c, saturate(bracket + mark * (0.35 + sweep) + f * f * (0.18 + 0.85 * sweep) * (0.7 + 0.5 * grain)) * glow_a);
	} else if (anim > 8.5) {
		// Combate: tramos naranja que avanzan sobre acero azul, marco táctico en las esquinas, humo y chispas que suben
		float r = d / max(glow, 0.001);
		float run = frac(u * 4.0 - phase.w * 4.0 + 4.0);
		float hot = saturate(run / 0.55);
		hot = hot * hot * (1.0 - smoothstep(0.55, 0.6, run));
		float frame = saturate(1.0 - abs(r - 0.72) / 0.07) * smoothstep(0.6, 0.66, corner);
		float smoke = noise_at(float2(u * 14.0, r * 1.2 - flow * 0.5), float2(14.0, 32.0)) * noise_at(float2(u * 34.0, r * 2.4 - flow), float2(34.0, 64.0));
		smoke = smoke * saturate(1.0 - r) * saturate(r * 5.0);
		float spark = ember_at(u, r, 54.0, flow) + ember_at(u + 0.37, r, 86.0, flow * 2.0);
		spark = saturate(spark) * saturate((1.0 - r) * 2.5) * (0.7 + 0.3 * up);
		float f = saturate(1.0 - r * 1.5);
		c = lerp(col_b.rgb * 0.45, border_col.rgb, hot);
		c = lerp(c, col_c.rgb, hot * hot * hot * 0.5);
		if (d <= 0.0)
			return float4(c, f * f * (0.12 + 0.8 * hot) * glow_a);
		float a = saturate(f * f * (0.12 + 0.8 * hot) + 0.9 * smoke);
		c = lerp(c, col_b.rgb * 0.25, saturate(smoke * 2.0) * (1.0 - hot * f));
		c = lerp(c, col_b.rgb, frame);
		c = lerp(c, col_c.rgb, spark);
		return float4(c, saturate(max(max(a, frame), spark)) * glow_a);
	} else {
		// Electricidad: dos rayos que saltan alrededor y un halo bajito
		float b = saturate(bolt_at(u, d, 14.0, flow) + bolt_at(u, d, 22.0, flow * 2.0 + 17.0));
		float f = saturate(1.0 - d / max(glow, 0.001));
		float spark = noise_at(float2(u * 18.0, flow * 2.0), float2(18.0, 128.0));
		c = lerp(border_col.rgb * (0.45 + 0.55 * spark), white, max(b * 0.75, 0.5 * spark * spark * spark));
		return float4(c, saturate(b + 0.25 * f * f * f) * glow_a);
	}
	float g = saturate(1.0 - d / max(h, 0.001));
	return float4(c, saturate(g * g * k * glow_a));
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
		float3 bcol = border_col.rgb;
		if (anim > 0.5 && bcov > 0.0)
			bcol = anim_at(around(p, hs, radius), 0.0, -p.y / hs.y, 0.0).rgb;
		fg = lerp(cam, float4(bcol, 1.0), bcov) * cov;
		if (fg.a >= 0.999)
			return fg;
	}
	float sh = 0.0;
	if (shadow_a > 0.0) {
		float ds = sd_rrect(p - shadow_off, hs, radius);
		sh = shadow_a * 0.5 * (1.0 - erf_approx(ds / (shadow_sigma * 1.41421356)));
	}
	if (anim > 0.5 && glow > 0.0 && d < glow && d > -aa) {
		// El resplandor va encima de la sombra y debajo del filo de la cámara; más adentro no (se vería por lo transparente
		// de un PNG o de una cámara sin fondo).
		float4 g = anim_at(around(p, hs, radius), max(d, 0.0), clamp(-p.y / hs.y, -1.0, 1.0),
			min(abs(p.x) / hs.x, abs(p.y) / hs.y));
		float4 under = float4(g.rgb * g.a, g.a + sh * (1.0 - g.a));
		return fg + under * (1.0 - fg.a);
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
