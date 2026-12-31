using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Lo que dibuja un fondo animado: cuál (su puesto en AnimatedBackgrounds.All), sus tres colores (0xRRGGBB) y la velocidad (1 = normal, 0 = quieto).</summary>
public sealed record BackgroundLook(int Kind, int A, int B, int C, double Speed)
{
    /// <summary>Lo que dura una vuelta de la animación y el fundido con que cierra (segundos a velocidad normal).</summary>
    public const double Loop = 3600, Fade = 4;

    /// <summary>
    /// El segundo que se dibuja para el tiempo acumulado <paramref name="t"/>. A la tarjeta le llega siempre un número chico (en
    /// float, tras muchas horas al aire iría a brincos): cada hora vuelve al principio con un fundido de cuatro segundos.
    /// Mix es cuánto se ve ya la vuelta nueva (Next); 0 = se dibuja una sola vez.
    /// </summary>
    public static (float Now, float Next, float Mix) At(double t)
    {
        double s = Fade + (t % Loop + Loop) % Loop; // de Fade a Loop + Fade
        return s <= Loop ? ((float)s, 0, 0) : ((float)s, (float)(s - Loop), (float)((s - Loop) / Fade));
    }
}

/// <summary>
/// «sp4_fondo»: los fondos animados. Los calcula la tarjeta de video píxel por píxel: no hay video que decodificar ni archivos.
/// Cada fondo se dibuja una vez por cuadro en una textura propia y de ahí sale a los dos lienzos; los suaves (aurora y
/// partículas) van a la mitad del tamaño y las ondas a cinco sextos, que no se nota y cuesta menos. Si no se ve, no se dibuja.
/// </summary>
public static unsafe class ObsBackground
{
    public const string TypeId = "sp4_fondo";
    /// <summary>Lo que mide la fuente. La textura sigue al lienzo (menos en 720p, más en 1440p).</summary>
    public const int Width = 1920, Height = 1080;

    sealed class Instance
    {
        public volatile BackgroundLook Look = new(0, 0, 0, 0, 1);
        /// <summary>Alto de la textura para las muestras de la ventana de ajustes (0 = según el lienzo).</summary>
        public volatile int PreviewHeight;
        // Solo los toca el hilo de gráficos.
        public ulong LastFrame;
        public double Time;
        public IntPtr Tex;
        public (BackgroundLook Look, double Time, uint H)? Drawn;
    }

    sealed class Effect { public IntPtr Handle, Time, Alpha, Px, Size, A, B, C; public bool Failed; }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    static readonly Effect[] Effects = { new(), new(), new(), new(), new(), new() };
    /// <summary>Solo para el registro; el orden es el de AnimatedBackgrounds.All.</summary>
    static readonly string[] Names = { "aurora", "ondas", "particulas", "neon", "streamerpro", "streamerpro_libre" };
    static readonly string[] Bodies = { AuroraCode, WavesCode, ParticlesCode, NeonCode, SignalCode + SignalLogo, SignalCode + SignalOpen };
    static IntPtr _idStr, _nameStr;
    static bool _registered;
    static int _renders;
    /// <summary>Cuántas veces se calculó un fondo (autotest: una por cuadro aunque salga en los dos lienzos).</summary>
    public static int Renders => _renders;
    public static int Count => Instances.Count;
    public static bool AnyFailed => Effects.Any(e => e.Failed);

    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: fondo animado");
        var info = new obs_source_info
        {
            id = _idStr,
            type = OBS_SOURCE_TYPE_INPUT,
            output_flags = OBS_SOURCE_VIDEO | OBS_SOURCE_CUSTOM_DRAW, // sin SRGB: ya sale en los colores de la pantalla
            get_name = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&GetName,
            create = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&Create,
            destroy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Destroy,
            get_width = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetWidth,
            get_height = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetHeight,
            update = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Update,
            video_render = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Render,
        };
        obs_register_source_s(&info, (nuint)sizeof(obs_source_info));
        _registered = true;
    }

    /// <summary>Los ajustes de libobs de un fondo. <paramref name="previewHeight"/>: para una muestra chica.</summary>
    public static ObsSettings Settings(BackgroundLook look, int previewHeight = 0) => new()
    {
        ["kind"] = look.Kind, ["a"] = look.A, ["b"] = look.B, ["c"] = look.C,
        ["speed"] = (int)Math.Round(look.Speed * 1000), ["preview"] = previewHeight,
    };

    static void Read(Instance inst, IntPtr settings)
    {
        if (settings == IntPtr.Zero) return;
        int I(string k) => (int)obs_data_get_int(settings, k);
        inst.PreviewHeight = Math.Clamp(I("preview"), 0, 1080);
        inst.Look = new BackgroundLook(Math.Clamp(I("kind"), 0, Effects.Length - 1), I("a"), I("b"), I("c"), Math.Clamp(I("speed"), 0, 4000) / 1000.0);
    }

    // ------------------------------------------------------------------ callbacks de libobs (nunca lanzan)

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr GetName(IntPtr typeData) => _nameStr;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr Create(IntPtr settings, IntPtr source)
    {
        try
        {
            var inst = new Instance();
            Read(inst, settings);
            Instances[source] = inst;
            return source;
        }
        catch { return IntPtr.Zero; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Update(IntPtr data, IntPtr settings)
    {
        try { if (Instances.TryGetValue(data, out var inst)) Read(inst, settings); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Destroy(IntPtr data)
    {
        try
        {
            if (!Instances.TryRemove(data, out var inst) || inst.Tex == IntPtr.Zero) return;
            obs_enter_graphics();
            try { gs_texrender_destroy(inst.Tex); }
            finally { obs_leave_graphics(); }
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetWidth(IntPtr data) => Width;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetHeight(IntPtr data) => Height;

    /// <summary>Alto de la textura: el lado corto del lienzo; la mitad para los fondos suaves y cinco sextos para las ondas y la señal sin logo.</summary>
    public static uint TextureHeight(int kind, int previewHeight, int canvasW, int canvasH)
    {
        if (previewHeight > 0) return (uint)Math.Max(36, previewHeight);
        int h = Math.Clamp(Math.Min(canvasW, canvasH), 480, 1440);
        return (uint)(kind switch { 0 or 2 => h / 2, 1 or 5 => h * 5 / 6, _ => h });
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Render(IntPtr data, IntPtr baseEffect)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst)) return;
            var look = inst.Look;
            var fx = Effects[look.Kind];
            bool ready = Ensure(look.Kind);
            ulong now = obs_get_video_frame_time();
            if (now != inst.LastFrame)
            {
                double dt = inst.LastFrame == 0 || now < inst.LastFrame ? 0 : Math.Min((now - inst.LastFrame) / 1e9, 0.25);
                inst.LastFrame = now;
                inst.Time += dt * look.Speed; // se suma: cambiar la velocidad no hace brincar la animación
            }
            uint h = TextureHeight(look.Kind, inst.PreviewHeight, ObsEngine.CanvasWidth, ObsEngine.CanvasHeight), w = h * 16 / 9;
            var want = (look, inst.Time, h);
            if (inst.Drawn != want) // el mismo cuadro en el otro lienzo, o la velocidad en cero: ya está dibujado
            {
                if (inst.Tex == IntPtr.Zero) inst.Tex = gs_texrender_create(GS_RGBA, 0);
                if (inst.Tex == IntPtr.Zero) return;
                gs_texrender_reset(inst.Tex);
                if (!gs_texrender_begin(inst.Tex, w, h)) return;
                try
                {
                    if (ready) Paint(fx, look, BackgroundLook.At(inst.Time), w, h);
                    else // esta tarjeta no aceptó el efecto: un color liso, nunca un hueco
                    {
                        float* plain = stackalloc float[4] { (look.B >> 16 & 255) / 765f, (look.B >> 8 & 255) / 765f, (look.B & 255) / 765f, 1 };
                        gs_clear(GS_CLEAR_COLOR, plain, 0, 0);
                    }
                }
                finally { gs_texrender_end(inst.Tex); }
                inst.Drawn = want;
                Interlocked.Increment(ref _renders);
            }
            IntPtr tex = gs_texrender_get_texture(inst.Tex), draw = obs_get_base_effect(OBS_EFFECT_DEFAULT);
            if (tex == IntPtr.Zero || draw == IntPtr.Zero) return;
            bool wasSrgb = gs_framebuffer_srgb_enabled();
            gs_enable_framebuffer_srgb(false);
            gs_blend_state_push();
            gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
            try
            {
                fixed (byte* image = "image\0"u8) gs_effect_set_texture(gs_effect_get_param_by_name(draw, image), tex);
                fixed (byte* tech = "Draw\0"u8) while (gs_effect_loop(draw, tech)) gs_draw_sprite(tex, 0, Width, Height);
            }
            finally
            {
                gs_blend_state_pop();
                gs_enable_framebuffer_srgb(wasSrgb);
            }
        }
        catch { }
    }

    /// <summary>Calcula el fondo en la textura que esté puesta. Durante el fundido de cada hora se dibujan las dos vueltas.</summary>
    static void Paint(Effect fx, BackgroundLook look, (float Now, float Next, float Mix) at, uint w, uint h)
    {
        gs_ortho(0, w, 0, h, -100.0f, 100.0f);
        bool wasSrgb = gs_framebuffer_srgb_enabled();
        gs_enable_framebuffer_srgb(false);
        gs_blend_state_push();
        gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
        try
        {
            Pass(fx, look, at.Now, 1, w, h);
            if (at.Mix > 0) Pass(fx, look, at.Next, at.Mix, w, h);
        }
        finally
        {
            gs_blend_state_pop();
            gs_enable_framebuffer_srgb(wasSrgb);
        }
    }

    static void Pass(Effect fx, BackgroundLook look, float t, float alpha, uint w, uint h)
    {
        float* v = stackalloc float[4];
        // Siempre todos: si falta uno, libobs no dibuja nada.
        gs_effect_set_float(fx.Time, t);
        gs_effect_set_float(fx.Alpha, alpha);
        gs_effect_set_float(fx.Px, 1f / h);
        v[0] = w; v[1] = h; gs_effect_set_vec2(fx.Size, v);
        void Color(IntPtr p, int rgb)
        {
            float* c = stackalloc float[4] { Lin(rgb >> 16), Lin(rgb >> 8), Lin(rgb), 1 };
            gs_effect_set_vec4(p, c);
        }
        Color(fx.A, look.A); Color(fx.B, look.B); Color(fx.C, look.C);
        fixed (byte* tech = "Draw\0"u8) while (gs_effect_loop(fx.Handle, tech)) gs_draw_sprite(IntPtr.Zero, 0, w, h);
    }

    static float Lin(int c) => MathF.Pow((c & 255) / 255f, 2.2f);

    /// <summary>Compila el efecto de ese fondo la primera vez que se usa (los otros no gastan nada).</summary>
    static bool Ensure(int kind)
    {
        var fx = Effects[kind];
        if (fx.Handle != IntPtr.Zero) return true;
        if (fx.Failed) return false;
        string name = Names[kind];
        var sw = Stopwatch.StartNew();
        byte* err = null;
        IntPtr e;
        fixed (byte* c = Encoding.UTF8.GetBytes(Common + Bodies[kind] + Technique + "\0")) fixed (byte* f = Encoding.UTF8.GetBytes($"sp4-fondo-{name}.effect\0"))
            e = gs_effect_create(c, f, &err);
        string? why = err == null ? null : Marshal.PtrToStringUTF8((IntPtr)err);
        if (err != null) bfree(err);
        if (e == IntPtr.Zero)
        {
            fx.Failed = true;
            ObsEngine.Emit(ObsLogLevel.Error, $"[fondo] «{name}» no compiló: {why ?? "?"}");
            return false;
        }
        IntPtr P(ReadOnlySpan<byte> n) { fixed (byte* p = n) return gs_effect_get_param_by_name(e, p); }
        (fx.Time, fx.Alpha, fx.Px, fx.Size) = (P("time\0"u8), P("alpha\0"u8), P("px\0"u8), P("size\0"u8));
        (fx.A, fx.B, fx.C) = (P("col_a\0"u8), P("col_b\0"u8), P("col_c\0"u8));
        fx.Handle = e;
        ObsEngine.Emit(ObsLogLevel.Info, $"[fondo] «{name}» listo en {sw.ElapsedMilliseconds} ms");
        return true;
    }

    /// <summary>
    /// Pruebas: cuántos milisegundos de tarjeta cuesta un cuadro de ese fondo. Lo calcula muchas veces y espera a que la tarjeta
    /// termine (el tiempo de cuadro que da libobs es del procesador y no lo ve).
    /// </summary>
    public static double GpuMs(ObsEngine engine, BackgroundLook look, int canvasW, int canvasH, int times = 400) => engine.Invoke(() =>
    {
        uint h = TextureHeight(look.Kind, 0, canvasW, canvasH), w = h * 16 / 9;
        double Run(int n)
        {
            var sw = Stopwatch.StartNew();
            engine.GrabCore(() => { if (Ensure(look.Kind)) for (int i = 0; i < n; i++) Paint(Effects[look.Kind], look, (5 + i * 0.5f, 0, 0), w, h); }, (int)w, (int)h);
            return sw.Elapsed.TotalMilliseconds;
        }
        Run(1); // compila
        for (var warm = Stopwatch.StartNew(); warm.ElapsedMilliseconds < 700;) Run(times); // que la tarjeta salga del ahorro de energía
        double one = Math.Min(Run(1), Run(1));
        return Math.Max(0, Run(times) - one) / (times - 1);
    });

    // ------------------------------------------------------------------ los efectos

    /// <summary>
    /// p: x hacia la derecha e y hacia abajo, con el alto = 1 y el centro en 0. Los colores van en luz lineal y al final se
    /// comprimen (así los brillos no se queman). El ruido no usa seno: en todas las tarjetas sale igual.
    /// </summary>
    const string Common = """
uniform float4x4 ViewProj;
uniform float time;
uniform float alpha;
uniform float px;
uniform float2 size;
uniform float4 col_a;
uniform float4 col_b;
uniform float4 col_c;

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

float hash_at(float2 v)
{
	float3 q = frac(v.xyx * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return frac((q.x + q.y) * q.z);
}

float noise_at(float2 q)
{
	float2 i = floor(q);
	float2 f = q - i;
	f = f * f * (3.0 - 2.0 * f);
	return lerp(lerp(hash_at(i), hash_at(i + float2(1.0, 0.0)), f.x),
		lerp(hash_at(i + float2(0.0, 1.0)), hash_at(i + float2(1.0, 1.0)), f.x), f.y);
}

float2 turn(float2 q)
{
	return float2(1.6 * q.x + 1.2 * q.y + 3.1, 1.6 * q.y - 1.2 * q.x + 7.7);
}

float fbm3(float2 q)
{
	float2 r = turn(q);
	return 0.5 * noise_at(q) + 0.25 * noise_at(r) + 0.125 * noise_at(turn(r));
}

float3 base_col()
{
	return float3(0.0004, 0.0004, 0.0004) + col_b.rgb * 0.0042;
}


""";

    const string Technique = """


float4 PSMain(VertData v_in) : TARGET
{
	float2 p = float2((v_in.uv.x - 0.5) * 1.7777778, v_in.uv.y - 0.5);
	float3 c = paint(p, v_in.uv);
	c *= 1.0 - 0.30 * smoothstep(0.45, 1.25, sqrt(p.x * p.x * 0.8 + p.y * p.y * 1.6));
	c = pow(saturate(1.0 - exp(c * -1.55)), 0.4545455);
	c += (hash_at(floor(v_in.uv * size) + frac(time * 7.13) * 97.0) - 0.5) * 0.0063;
	return float4(saturate(c) * alpha, alpha);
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

    /// <summary>Tres cortinas de luz. El color va por zonas: los dos casi no se suman (juntos se ensucian).</summary>
    const string AuroraCode = """
float3 curtain(float2 p, float zone, float s, float y0, float amp, float vel, float power, float len)
{
	float t = time;
	float d = y0 + amp * (sin(p.x * 1.5 + t * vel * 4.0 + s) + 0.6 * sin(p.x * 2.9 - t * vel * 3.0 + s * 2.0))
		+ 0.16 * (noise_at(float2(p.x * 1.4 + s, t * 0.16)) - 0.5) - p.y;
	float3 c = lerp(col_b.rgb, col_a.rgb, zone);
	float glow = exp(-11.56 * d * d) * 0.05;
	if (d < -0.05)
		return c * glow;
	float force = (0.18 + 1.25 * smoothstep(0.18, 0.80, fbm3(float2(p.x * 6.0 + s + t * vel * 2.0, p.y * 0.35 + t * 0.10 + s))))
		* (0.35 + 0.65 * noise_at(float2(p.x * 1.3 - t * 0.07 + s * 3.0, t * 0.05 + 9.0))) * power;
	float e = (d - 0.012) * 46.0;
	return c * (smoothstep(-0.030, 0.012, d) * exp(-max(d, 0.0) * len) * force * 1.15 + glow) + col_c.rgb * (exp(-e * e) * force * 0.15);
}

float3 paint(float2 p, float2 uv)
{
	float zone = smoothstep(0.30, 0.70, uv.x + 0.20 * sin(time * 0.13) + 0.22 * (noise_at(float2(p.x * 1.1 + time * 0.05, p.y * 1.2 + 3.0)) - 0.5));
	return base_col() * (0.95 - 0.5 * uv.y)
		+ curtain(p, zone, 0.0, 0.20, 0.12, 0.10, 0.95, 5.2)
		+ curtain(p, 1.0 - zone, 13.7, 0.03, 0.13, -0.075, 0.62, 5.8)
		+ curtain(p, zone, 27.4, -0.12, 0.10, 0.12, 0.34, 7.0);
}
""";

    /// <summary>
    /// 26 líneas que bailan juntas. Los senos se sacan una vez por píxel y cada línea solo gira el resultado (suma de ángulos);
    /// donde ninguna línea llega, no se calculan.
    /// </summary>
    const string WavesCode = """
float3 paint(float2 p, float2 uv)
{
	float3 col = base_col() * (1.05 - 0.45 * uv.y);
	float t = time;
	float sa; float ca; float sb; float cb; float sw; float cw; float se; float ce;
	sincos(p.x * 1.9 + t * 0.45, sa, ca);
	sincos(p.x * 4.1 - t * 0.33, sb, cb);
	sincos(p.x * 1.1 + t * 0.22, sw, cw);
	sincos((uv.x * 0.9 + 0.05) * 3.14159265, se, ce);
	float env = 0.35 + 0.65 * se;
	float denv = 1.0338 * ce;
	float wide = 0.30 * (0.55 + 0.9 * sw * sw);
	float dwide = 0.594 * sw * cw;
	if (abs(p.y) > wide * 0.5 + env * 0.24 + 0.07)
		return col;
	float2 ra = float2(1.0, 0.0);
	float2 rb = float2(1.0, 0.0);
	float w1 = max(0.0021, px * 1.8);
	float bright = 0.75 * 0.0021 / w1;
	float tone = uv.x + 0.12 * sin(t * 0.3) - 0.25;
	float3 sum = float3(0.0, 0.0, 0.0);
	for (int i = 0; i < 26; i++) {
		float k = float(i) * 0.04 - 0.5;
		float wa = sa * ra.x + ca * ra.y;
		float wb = sb * rb.x + cb * rb.y;
		float wave = 0.17 * wa + 0.07 * wb;
		float slope = k * dwide + denv * wave + env * (0.323 * (ca * ra.x - sa * ra.y) + 0.287 * (cb * rb.x - sb * rb.y));
		float d = abs(p.y - k * wide - env * wave) * rsqrt(1.0 + slope * slope);
		float e = saturate((d - 0.0006) / (w1 - 0.0006));
		float l = (1.0 - e * e * (3.0 - 2.0 * e)) * bright + exp(d * -70.0) * 0.055;
		l *= 0.30 + 0.70 * exp(-6.76 * k * k);
		float white = 0.75 * exp(-25.0 * k * k);
		float q = smoothstep(0.15, 0.85, tone + (k + 0.5) * 0.5);
		sum += float3(q * (1.0 - white), (1.0 - q) * (1.0 - white), white) * l;
		ra = float2(ra.x * 0.9976889 - ra.y * 0.0679476, ra.y * 0.9976889 + ra.x * 0.0679476);
		rb = float2(rb.x * 0.9923218 - rb.y * 0.1236826, rb.y * 0.9923218 + rb.x * 0.1236826);
	}
	return col + col_a.rgb * sum.x + col_b.rgb * sum.y + col_c.rgb * sum.z;
}
""";

    /// <summary>Luces desenfocadas en cinco planos sobre dos neblinas. Ninguna llega al borde de su celda: no se ven cortadas.</summary>
    const string ParticlesCode = """
float3 paint(float2 p, float2 uv)
{
	float t = time;
	float2 g = float2(p.x * 0.75, p.y + 0.05);
	float3 col = base_col() * (0.9 + 0.5 * exp(-3.0 * dot(g, g)));
	col += col_b.rgb * (smoothstep(0.45, 0.80, fbm3(float2(p.x * 1.1 + t * 0.035, p.y * 1.3 - t * 0.02))) * 0.34);
	col += col_a.rgb * (smoothstep(0.48, 0.83, fbm3(float2(p.x - t * 0.03 + 9.0, p.y * 1.2 + t * 0.025 + 4.0))) * 0.26);
	for (int i = 0; i < 5; i++) {
		float n = float(i);
		float z = n * 0.25;
		float2 q = (p + float2(t * (0.010 + 0.022 * z) + n * 3.17, t * (0.018 + 0.042 * z) + n * 1.93)) * (11.0 - 7.8 * z);
		float2 cell = floor(q);
		float h3 = hash_at(cell + float2(23.0, 11.0 + n));
		if (h3 > 0.58) {
			float h1 = hash_at(cell + float2(n * 17.0, 0.0));
			float h2 = hash_at(cell + float2(0.0, 41.0 + n * 7.0));
			float rad = (0.030 + 0.075 * h3 * h3) * (1.0 + 0.8 * z);
			float2 o = float2((h1 - 0.5) * 0.5 + 0.10 * sin(t * (0.4 + h2 * 0.5) + h1 * 6.28), (h2 - 0.5) * 0.5 + 0.10 * cos(t * (0.35 + h1 * 0.5) + h2 * 6.28));
			float lim = 0.5 - max(abs(o.x), abs(o.y));
			float d = length(q - cell - 0.5 - o);
			float blur = 0.25 + 0.45 * abs(z - 0.45);
			float dot_l = (1.0 - smoothstep(rad * (1.0 - blur), rad * (1.0 + blur), d)) * (1.0 - smoothstep(0.75, 1.0, d / lim));
			float r = d / (rad * 1.7);
			float halo = exp(-r * r) * 0.22 * (1.0 - smoothstep(0.45, 1.0, d / lim));
			float blink = 0.55 + 0.45 * sin(t * (0.6 + h3 * 1.1) + h2 * 6.28);
			float3 c = lerp(lerp(col_b.rgb, col_a.rgb, step(0.5, h1)), col_c.rgb, 0.15 + 0.55 * step(0.72, h2));
			col += c * ((dot_l + halo) * blink * (0.90 - 0.55 * z) * 0.95);
		}
	}
	return col;
}
""";

    /// <summary>Atardecer de neón: sol a rayas, dos sierras y el piso de cuadros que viene hacia uno.</summary>
    const string NeonCode = """
float2 ruled(float v, float w)
{
	float d = abs(frac(v + 0.5) - 0.5);
	float e = 0.016 + w * 0.8;
	return float2((1.0 - smoothstep(e * 0.35, e * 1.25, d)) * (0.0256 / (0.0256 + w)), exp(d * -9.0) / (1.0 + w * 6.0));
}

float3 ridge(float3 sky, float2 p, float tall, float f, float j, float3 c)
{
	float crest = 0.06 - tall * (0.15 + 1.1 * smoothstep(0.10, 0.95, abs(p.x)))
		* (0.35 + noise_at(float2(p.x * f + j * 9.0 + 40.0, 0.5)) * 0.75 + 0.22 * noise_at(float2(p.x * f * 3.0 + 5.0, j + 0.5)));
	float d = p.y - crest;
	sky = lerp(sky, base_col() * 0.35, smoothstep(-px, px, d));
	return sky + c * (exp(abs(d) * -420.0) * 0.55 + exp(abs(d) * -55.0) * 0.10);
}

float3 paint(float2 p, float2 uv)
{
	float t = time;
	float dh = p.y - 0.06;
	if (dh > 0.0) {
		float q = max(dh, 0.0012);
		float z = 0.19 / q;
		float2 a = ruled(p.x / q * 0.494 + 0.5, 0.494 / q * px);
		float2 b = ruled((z + t * 0.85) * 2.2, 0.418 / (q * q) * px);
		float far = exp(z * -0.13);
		float l = max(a.x, b.x);
		float3 c = lerp(col_b.rgb, col_a.rgb, smoothstep(0.0, 0.16, 0.17 - dh) * 0.85);
		float x = p.x * 2.4;
		return base_col() * 0.45 + c * (l * (0.25 + far) * 1.15 + max(a.y, b.y) * 0.13 * far) + col_c.rgb * (l * far * 0.22)
			+ col_a.rgb * (exp(dh * -26.0) * 0.30 + exp(dh * -9.0 - x * x) * 0.22);
	}
	float3 sky = base_col() * 0.8 + col_b.rgb * (exp(dh * 6.5) * 0.30) + col_a.rgb * (exp(dh * 15.0) * 0.32);
	float2 s = p * 90.0;
	float star = hash_at(floor(s));
	if (star > 0.985) {
		float2 e = frac(s) - 0.5;
		sky += col_c.rgb * (exp(dot(e, e) * -28.0) * (0.35 + 0.35 * sin(t * (1.0 + star * 2.0) + star * 400.0)) * smoothstep(0.0, 0.25, -dh));
	}
	float sy = p.y + 0.115;
	float r = length(float2(p.x, sy)) - 0.235;
	float k = saturate(sy * 2.1276596 + 0.5);
	float3 sun = lerp(lerp(col_c.rgb, col_a.rgb, smoothstep(-0.15, 0.55, k)), col_b.rgb, smoothstep(0.62, 1.05, k) * 0.85);
	float disc = 1.0 - smoothstep(-px * 1.5, px * 1.5, r);
	float band = 1.0;
	if (k > 0.40) {
		float f = frac((k - t * 0.035) * 9.0);
		band = smoothstep(0.0, 0.05, f - 0.62 * smoothstep(0.38, 1.0, k)) * smoothstep(0.0, 0.05, 1.0 - f);
	}
	sky = lerp(sky, sun, disc * band) + col_a.rgb * (exp(max(r, 0.0) * -9.0) * (1.0 - disc) * 0.20);
	sky = ridge(sky, p, 0.105, 3.2, 0.0, col_b.rgb);
	return ridge(sky, p, 0.060, 5.5, 1.0, col_a.rgb);
}
""";

    /// <summary>
    /// Streamer Pro: del «play» del logo salen ondas que nacen con su forma y llegan redondas a la orilla, del color cálido al
    /// frío, con una chispa que corre por cada una. LOGO: medida de un píxel del dibujo del logo (512) en alto de cuadro.
    /// </summary>
    const string SignalCode = """
#define LOGO 0.00118

float play(float2 p, float k)
{
	float2 q = float2(p.x, abs(p.y)) / (LOGO * k);
	float2 a = q - float2(8.0, 0.0);
	float side = length(a - float2(0.0, clamp(a.y, 0.0, 50.0)));
	float2 b = q - float2(8.0, 50.0);
	float2 e = float2(98.0, -50.0);
	float tip = length(b - e * saturate(dot(b, e) / 12104.0));
	float d = min(side, tip);
	if (a.x > 0.0 && e.x * b.y - e.y * b.x < 0.0)
		d = -d;
	return (d - 8.0) * LOGO * k;
}

float haze(float2 q)
{
	return 0.0625 + 0.5 * noise_at(q) + 0.25 * noise_at(turn(q));
}

float3 waves(float2 p, float2 uv, float reach)
{
	float t = time;
	float r = length(p);
	float2 dir = p / max(r, 0.00001);
	float s1; float c1; float s2; float c2;
	float3 col = lerp(base_col() * 0.55, col_b.rgb * 0.028 + 0.0002, exp(r * r * -2.25));
	col += col_b.rgb * (smoothstep(0.42, 0.80, haze(float2(p.x * 1.2 + t * 0.03, p.y * 1.4 - t * 0.02))) * 0.26);
	col += col_a.rgb * (smoothstep(0.50, 0.85, haze(float2(p.x * 1.1 - t * 0.025 + 9.0, p.y * 1.3 + t * 0.02 + 4.0))) * 0.16);
	float k = smoothstep(0.02, 0.55, r);
	sincos(t * 0.5, s1, c1);
	float d = r - 0.06 + 0.010 * k * (dir.y * (3.0 - 4.0 * dir.y * dir.y) * c1 + dir.x * (4.0 * dir.x * dir.x - 3.0) * s1);
	if (k < 1.0)
		d += (play(p, 1.0) - r + 0.06) * (1.0 - k);
	if (d < 0.10)
		return col;
	float f = d * 7.0 - t * 0.42;
	float n = floor(f);
	float q = abs(f - n - 0.5) / 7.0;
	float h = hash_at(float2(n, 3.0));
	sincos(h * 6.28 + t * (0.25 + 0.3 * h), s1, c1);
	float side = 0.5 + 0.5 * (dir.y * c1 + dir.x * s1);
	float born = smoothstep(0.10, 0.22, d);
	float force = born * exp(d * -reach) * (0.25 + 0.75 * side * side);
	float w1 = max(0.0026, px * 1.8);
	float l = (1.0 - smoothstep(0.0007, w1, q)) * 0.95 * 0.0026 / w1 + exp(q * -60.0) * 0.16;
	col += lerp(col_a.rgb, col_b.rgb, smoothstep(0.10, 0.62, d + 0.10 * (side - 0.5))) * (l * force);
	float run = h > 0.5 ? 1.0 : -1.0;
	sincos(h * 6.28 + t * (0.35 + 0.35 * h) * run, s2, c2);
	float spark = smoothstep(0.93, 1.0, 0.5 + 0.5 * (dir.x * c2 + dir.y * s2));
	float s = q / max(0.0035, px * 1.5);
	return col + col_c.rgb * (exp(-s * s) * spark * born * exp(d * -1.2) * 1.3);
}

""";

    /// <summary>Con el logo: los puntos se prenden uno tras otro y el «play» respira.</summary>
    const string SignalLogo = """
float3 dot_at(float3 col, float2 p, float2 at, float n, float3 c, float4 halo)
{
	float t = time;
	float d = length(p - (at - float2(222.0, 256.0)) * LOGO) - 39.0 * LOGO * (1.0 + 0.03 * sin(t * 1.4 - n));
	float on = 0.5 + 0.5 * cos(t * 1.25 - n * 1.2566371);
	on = on * on * on;
	on = on * on;
	float in_dot = 1.0 - smoothstep(-px, px, d);
	return lerp(col, c * (0.62 + 0.55 * on), in_dot) + halo.rgb * (halo.a * exp(max(d, 0.0) * -30.0) * (1.0 - in_dot) * (0.05 + 0.30 * on));
}

float3 paint(float2 p, float2 uv)
{
	float3 col = waves(p, uv, 1.7);
	if (dot(p, p) > 0.13)
		return col;
	float soft = 1.0 - smoothstep(0.05, 0.13, dot(p, p)); // los brillos llegan a cero antes de la orilla de esta zona
	float4 cool = float4(lerp(col_c.rgb, col_b.rgb, 0.55), soft);
	col = dot_at(col, p, float2(325.0, 136.0), 0.0, col_a.rgb, float4(col_a.rgb, soft));
	col = dot_at(col, p, float2(187.0, 136.0), 1.0, col_c.rgb, cool);
	col = dot_at(col, p, float2(118.0, 256.0), 2.0, col_c.rgb, cool);
	col = dot_at(col, p, float2(187.0, 376.0), 3.0, col_c.rgb, cool);
	col = dot_at(col, p, float2(325.0, 376.0), 4.0, col_c.rgb, cool);
	float beat = 0.5 + 0.5 * sin(time * 1.25);
	float d = play(p, 1.0 + 0.025 * beat);
	float in_play = 1.0 - smoothstep(-px, px, d);
	return lerp(col, col_a.rgb * 1.15, in_play) + col_a.rgb * (exp(max(d, 0.0) * -17.0) * (1.0 - in_play) * (0.20 + 0.22 * beat) * soft);
}
""";

    /// <summary>Con el centro libre: solo un resplandor suave donde iría el logo, y las ondas llegan con más fuerza a la orilla.</summary>
    const string SignalOpen = """
float3 paint(float2 p, float2 uv)
{
	return waves(p, uv, 1.05) + col_a.rgb * (exp(dot(p, p) * -22.0) * (0.045 + 0.02 * sin(time * 1.25)));
}
""";
}
