using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StreamerPro4.Core;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Una letra dentro de la hoja: su recuadro (píxeles de la hoja) y dónde cae su esquina en el cuadro del título.</summary>
public readonly record struct TitleGlyph(int X, int Y, int W, int H, float Left, float Top);

/// <summary>
/// Un título ya dibujado: la hoja de letras (4 bytes por píxel: azul = resplandor, verde = desenfocada, rojo = nítida), dónde va cada
/// una, el estilo y sus colores (0xRRGGBB). Density: píxeles de la hoja por píxel del cuadro. SheetKey: con qué se hizo la hoja (para
/// no repetirla si solo cambia un color). Loop: para una muestra, cada cuántos segundos vuelve a entrar. Dos son iguales solo si son el mismo.
/// </summary>
public sealed record TitleArtwork(int Style, TitlePlan Plan, TitleGlyph[] Glyphs, int Width, int Height, byte[] Sheet, float Density, int A, int B, int C, bool Animated, string SheetKey, double Loop = 0)
{
    public bool Equals(TitleArtwork? o) => ReferenceEquals(this, o);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}

/// <summary>
/// «sp4_titulo»: un título con su animación. Las letras se suben una vez a la tarjeta y la animación solo las mueve: no hay video,
/// navegador ni archivo. Se dibuja una vez por cuadro en una textura propia (de ahí sale a los dos lienzos) y, cuando ya no se
/// mueve, ni eso. La entrada empieza cada vez que el título vuelve a verse.
/// </summary>
public static unsafe class ObsTitle
{
    public const string TypeId = "sp4_titulo";

    sealed class Instance
    {
        public string Key = "";
        public volatile TitleArtwork? Art;
        // Solo los toca el hilo de gráficos.
        public TitleArtwork? Loaded;
        public IntPtr Sheet, Tex;
        public TitlePose[] Poses = Array.Empty<TitlePose>();
        public ulong LastFrame;
        public double Time;
        public (TitleArtwork Art, double Time)? Drawn;
        public bool Failed;
        public long RetryAt;
    }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    /// <summary>El dibujo más nuevo de cada título, por su clave: libobs avisa después (en su hilo) que cambió.</summary>
    static readonly ConcurrentDictionary<string, TitleArtwork> Latest = new();
    static IntPtr _idStr, _nameStr, _effect;
    static IntPtr _pImage, _pSize, _pUv, _pCenter, _pScale, _pTurn, _pLook, _pClip, _pMode, _pColA, _pColB, _pBox, _pShine, _pLastLine, _pPx, _pExtra, _pWipe, _pEdge;
    static bool _registered, _effectFailed;
    static int _renders, _version;
    /// <summary>Cuántas veces se dibujó un título (autotest: una por cuadro aunque salga en los dos lienzos; quieto, ninguna).</summary>
    public static int Renders => _renders;
    public static int Count => Instances.Count;
    public static bool Failed => _effectFailed || Instances.Values.Any(i => i.Failed);
    /// <summary>Si pasa este rato sin verse, al volver entra otra vez (segundos).</summary>
    const double Away = 0.4;

    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: título");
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

    /// <summary>Los ajustes de libobs de un título: solo su clave y un número que cambia, para que libobs avise. El dibujo va aparte.</summary>
    public static ObsSettings Settings(string key, TitleArtwork art)
    {
        Latest[key] = art;
        return new ObsSettings { ["key"] = key, ["version"] = Interlocked.Increment(ref _version) };
    }

    /// <summary>El dibujo que tiene puesto ese título (null si no hay).</summary>
    public static TitleArtwork? Current(string key) => Latest.GetValueOrDefault(key);

    static void Read(Instance inst, IntPtr settings)
    {
        if (settings == IntPtr.Zero) return;
        inst.Key = Marshal.PtrToStringUTF8(obs_data_get_string(settings, "key")) ?? "";
        if (Latest.TryGetValue(inst.Key, out var art)) inst.Art = art;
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
            if (!Instances.TryRemove(data, out var inst)) return;
            if (!Instances.Values.Any(i => i.Key == inst.Key)) if (inst.Art is { } art) Latest.TryRemove(new(inst.Key, art)); // si ya hay uno más nuevo, ese se queda
            if (inst.Tex == IntPtr.Zero && inst.Sheet == IntPtr.Zero) return;
            obs_enter_graphics();
            try
            {
                if (inst.Tex != IntPtr.Zero) gs_texrender_destroy(inst.Tex);
                if (inst.Sheet != IntPtr.Zero) gs_texture_destroy(inst.Sheet);
            }
            finally { obs_leave_graphics(); }
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetWidth(IntPtr data) => Titles.Width;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetHeight(IntPtr data) => Titles.Height;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Render(IntPtr data, IntPtr baseEffect)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst) || inst.Art is not { } art || !EnsureEffect() || !EnsureSheet(inst, art)) return;
            ulong now = obs_get_video_frame_time();
            if (now != inst.LastFrame)
            {
                double dt = inst.LastFrame == 0 || now < inst.LastFrame ? Away + 1 : (now - inst.LastFrame) / 1e9;
                inst.LastFrame = now;
                inst.Time = dt > Away || art.Loop > 0 && inst.Time > art.Loop ? 0 : inst.Time + dt;
            }
            double t = art.Animated ? TitleMotion.Frame(art.Style, art.Plan, inst.Time) : TitleMotion.Still;
            var want = (art, t);
            uint w = (uint)MathF.Round(Titles.Width * art.Density), h = (uint)MathF.Round(Titles.Height * art.Density);
            if (inst.Drawn != want)
            {
                if (inst.Tex == IntPtr.Zero) inst.Tex = gs_texrender_create(GS_RGBA, 0);
                if (inst.Tex == IntPtr.Zero) return;
                gs_texrender_reset(inst.Tex);
                if (!gs_texrender_begin(inst.Tex, w, h)) return;
                try
                {
                    float* clear = stackalloc float[4] { 0, 0, 0, 0 };
                    gs_clear(GS_CLEAR_COLOR, clear, 0, 0);
                    gs_ortho(0, Titles.Width, 0, Titles.Height, -100.0f, 100.0f);
                    Paint(inst, art, t);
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
                fixed (byte* tech = "Draw\0"u8) while (gs_effect_loop(draw, tech)) gs_draw_sprite(tex, 0, Titles.Width, Titles.Height);
            }
            finally
            {
                gs_blend_state_pop();
                gs_enable_framebuffer_srgb(wasSrgb);
            }
        }
        catch { }
    }

    const float ModeFill = 0, ModeShade = 1, ModeDrop = 2, ModeBar = 3;

    static void Paint(Instance inst, TitleArtwork art, double t)
    {
        var style = Titles.Styles[art.Style];
        var plan = art.Plan;
        int n = Math.Min(plan.Letters.Length, art.Glyphs.Length);
        if (inst.Poses.Length < plan.Letters.Length) inst.Poses = new TitlePose[plan.Letters.Length];
        TitleMotion.Poses(art.Style, plan, t, inst.Poses, !art.Animated);
        var scene = TitleMotion.Scene(art.Style, plan, t, !art.Animated);
        bool wasSrgb = gs_framebuffer_srgb_enabled();
        gs_enable_framebuffer_srgb(false);
        gs_blend_state_push();
        gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
        // Todo en una sola pasada del efecto: al terminarla, libobs olvida los valores; entre dibujos, los que no cambian se quedan.
        try
        {
            fixed (byte* tech = "Draw\0"u8) while (gs_effect_loop(_effect, tech)) Pieces(inst, art, style, plan, scene, n);
        }
        finally
        {
            gs_blend_state_pop();
            gs_enable_framebuffer_srgb(wasSrgb);
        }
    }

    static void Pieces(Instance inst, TitleArtwork art, TitleStyle style, TitlePlan plan, TitleScene scene, int n)
    {
        // Lo que no cambia de letra a letra.
        gs_effect_set_texture(_pImage, inst.Sheet);
        Rgb(_pColA, art.A); Rgb(_pColB, art.B);
        Vec4(_pBox, (float)plan.X0, (float)plan.Y0, (float)plan.X1, (float)plan.Y1);
        gs_effect_set_float(_pLastLine, plan.Lines.Length < 2 ? 1e5f : (float)((plan.Lines[^2].Base + plan.Lines[^1].Base - plan.Lines[^1].Cap) / 2));
        gs_effect_set_float(_pPx, 1 / art.Density);
        var shake = ((float)scene.ShakeX, (float)scene.ShakeY);
        Vec4(_pShine, double.IsNaN(scene.Shine) ? -1e5f : (float)scene.Shine, 130, (float)scene.Phase, (float)style.Fill);
        Vec4(_pWipe, (float)scene.WipeX, (float)scene.WipeSoft, (float)scene.WipeSlant, 0);
        Vec2(_pEdge, (float)scene.EdgeWidth, (float)scene.Edge);
        if (style.Shade > 0) for (int i = 0; i < n; i++) if (inst.Poses[i].Under > 0) Letter(art, i, inst.Poses[i], ModeShade, (float)(style.Shade * inst.Poses[i].Under), shake, art.C);
        float small = (float)Math.Min(1, plan.Size / style.Size); // en un texto que se achicó, el relieve también
        if (scene.Bar is { Dark: true } box) Bar(box, Hex(style.DropColor));
        if (style.Drop is { } d)
            for (int i = 0; i < n; i++) if (inst.Poses[i].Under > 0) Letter(art, i, inst.Poses[i], ModeDrop, (float)inst.Poses[i].Under * (d is (0, 0) ? .55f : .9f), (shake.Item1 + (float)d.X * small, shake.Item2 + (float)d.Y * small), Hex(style.DropColor));
        if (scene.Bar is { Dark: false } bar) Bar(bar, art.B);
        for (int i = 0; i < n; i++) if (inst.Poses[i].Alpha > 0) Letter(art, i, inst.Poses[i], ModeFill, (float)style.Glow, shake, art.C);
        if (scene.Front is { } front) Bar(front, art.B);
        if (scene.Front2 is { } thin) Bar(thin, art.B);
    }

    static int Hex(string s) => Convert.ToInt32(s[1..], 16);
    static void Vec4(IntPtr p, float a, float b, float c, float d) { float* v = stackalloc float[4] { a, b, c, d }; gs_effect_set_vec4(p, v); }
    static void Vec2(IntPtr p, float a, float b) { float* v = stackalloc float[2] { a, b }; gs_effect_set_vec2(p, v); }
    static void Rgb(IntPtr p, int c) => Vec4(p, (c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, 1);

    static void Letter(TitleArtwork art, int i, in TitlePose o, float mode, float amount, (float X, float Y) shift, int extra)
    {
        int from = o.As > 0 && o.As <= art.Glyphs.Length ? o.As - 1 : i;
        var g = art.Glyphs[from];
        if (g.W <= 0 || g.H <= 0) return;
        var l = art.Plan.Letters[from];
        float cx = (float)art.Plan.Letters[i].Cx, cy = (float)l.Cy;
        if (from != i) cy += (float)(art.Plan.Lines[art.Plan.Letters[i].Line].Base - art.Plan.Lines[l.Line].Base); // sobre su propia línea
        float w = g.W / art.Density, h = g.H / art.Density;
        Vec2(_pSize, w, h);
        Vec4(_pUv, g.X / (float)art.Width, g.Y / (float)art.Height, g.W / (float)art.Width, g.H / (float)art.Height);
        // El giro y el tamaño son alrededor del centro de la letra, que no es el de su recuadro.
        Vec4(_pCenter, cx + (float)o.Dx + shift.X, cy + (float)o.Dy + shift.Y, g.Left - (float)l.Cx, g.Top - (float)l.Cy);
        Vec2(_pScale, (float)o.Sx, (float)o.Sy);
        Vec2(_pTurn, MathF.Cos((float)o.Rot), MathF.Sin((float)o.Rot));
        Vec4(_pLook, (float)o.Alpha, (float)o.Blur, (float)o.Glow, (float)o.Flash);
        Vec4(_pClip, (float)o.ClipY0, (float)o.ClipY1, (float)o.Dim, (float)o.Tint);
        Vec4(_pMode, mode, amount, 0, 0);
        Rgb(_pExtra, extra);
        gs_draw_sprite(IntPtr.Zero, 0, 1, 1);
    }

    static void Bar(in TitleBar b, int color)
    {
        float w = (float)(b.X1 - b.X0), h = (float)(b.Y1 - b.Y0);
        if (w <= 0 || h <= 0) return;
        float halfW = w / 2, halfH = h / 2;
        (w, h) = (w + 4 + MathF.Abs((float)b.Slant) * h, h + 4); // dos píxeles de más por lado para el borde suave
        Vec2(_pSize, w, h);
        Vec4(_pUv, 0, 0, 0, 0);
        Vec4(_pCenter, (float)(b.X0 + b.X1) / 2, (float)(b.Y0 + b.Y1) / 2, -w / 2, -h / 2);
        Vec2(_pScale, 1, 1); Vec2(_pTurn, 1, 0);
        Vec4(_pLook, (float)b.Alpha, halfW, halfH, (float)b.Slant);
        Vec4(_pClip, -1e4f, 1e4f, 0, 0);
        Vec4(_pMode, ModeBar, 1, (float)b.Radius, b.Fade ? 1 : 0);
        Rgb(_pExtra, color);
        gs_draw_sprite(IntPtr.Zero, 0, 1, 1);
    }

    /// <summary>Pruebas: milisegundos de tarjeta de un cuadro en plena entrada (muchas veces seguidas, esperando a que termine).</summary>
    public static double GpuMs(ObsEngine engine, string key, double t, int times = 300) => engine.Invoke(() =>
    {
        if (Instances.Values.FirstOrDefault(i => i.Key == key) is not { Art: { } art } inst) return -1;
        double Run(int n)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            engine.GrabCore(() =>
            {
                if (!EnsureEffect() || !EnsureSheet(inst, art)) return;
                gs_ortho(0, Titles.Width, 0, Titles.Height, -100.0f, 100.0f);
                for (int i = 0; i < n; i++) Paint(inst, art, t + i * 1e-4);
            }, Titles.Width, Titles.Height);
            return sw.Elapsed.TotalMilliseconds;
        }
        Run(1);
        for (var warm = System.Diagnostics.Stopwatch.StartNew(); warm.ElapsedMilliseconds < 400;) Run(times);
        double one = Math.Min(Run(1), Run(1));
        return Math.Max(0, Run(times) - one) / (times - 1);
    });

    static bool EnsureSheet(Instance inst, TitleArtwork art)
    {
        if (ReferenceEquals(inst.Loaded, art) && (inst.Sheet != IntPtr.Zero || !inst.Failed || Environment.TickCount64 < inst.RetryAt)) return inst.Sheet != IntPtr.Zero;
        bool sameLetters = inst.Loaded is { } old && ReferenceEquals(old.Sheet, art.Sheet) && inst.Sheet != IntPtr.Zero;
        // Otro texto o estilo entra de nuevo; cambiarle el color a uno que ya está no lo hace brincar. Las muestras siguen por donde iban.
        if (art.Loop == 0 && inst.Loaded is { } was && (!sameLetters || was.Style != art.Style || was.Animated != art.Animated)) inst.LastFrame = 0;
        if (sameLetters) { inst.Loaded = art; return true; }
        if (inst.Sheet != IntPtr.Zero) gs_texture_destroy(inst.Sheet);
        inst.Sheet = IntPtr.Zero;
        bool again = inst.Failed && ReferenceEquals(inst.Loaded, art);
        (inst.Loaded, inst.Failed) = (art, false);
        if (art.Width <= 0 || art.Height <= 0 || art.Sheet.Length < art.Width * art.Height * 4) return false;
        fixed (byte* p = art.Sheet)
        {
            byte* level = p;
            inst.Sheet = gs_texture_create((uint)art.Width, (uint)art.Height, GS_BGRA, 1, &level, 0);
        }
        if (inst.Sheet != IntPtr.Zero) return true;
        // Sin memoria en la tarjeta en ese momento: se intenta otra vez cada dos segundos, y se avisa una sola vez.
        (inst.Failed, inst.RetryAt) = (true, Environment.TickCount64 + 2000);
        if (!again) ObsEngine.Emit(ObsLogLevel.Error, $"[titulo] la tarjeta no aceptó una hoja de {art.Width}x{art.Height}");
        return false;
    }

    static bool EnsureEffect()
    {
        if (_effect != IntPtr.Zero) return true;
        if (_effectFailed) return false;
        byte* err = null;
        IntPtr e;
        fixed (byte* c = Encoding.UTF8.GetBytes(EffectCode + "\0")) fixed (byte* f = "sp4-titulo.effect\0"u8) e = gs_effect_create(c, f, &err);
        string? why = err == null ? null : Marshal.PtrToStringUTF8((IntPtr)err);
        if (err != null) bfree(err);
        if (e == IntPtr.Zero)
        {
            _effectFailed = true;
            ObsEngine.Emit(ObsLogLevel.Error, "[titulo] el efecto no compiló: " + (why ?? "?"));
            return false;
        }
        IntPtr P(string n) { fixed (byte* p = Encoding.UTF8.GetBytes(n + "\0")) return gs_effect_get_param_by_name(e, p); }
        (_pImage, _pSize, _pUv, _pCenter, _pScale, _pTurn) = (P("image"), P("size"), P("uv_rect"), P("spot"), P("scale"), P("turn"));
        (_pLook, _pClip, _pMode, _pColA, _pColB, _pExtra) = (P("look"), P("clip"), P("mode"), P("col_a"), P("col_b"), P("extra"));
        (_pBox, _pShine, _pLastLine, _pPx) = (P("box"), P("shine"), P("last_line"), P("px"));
        (_pWipe, _pEdge) = (P("wipe"), P("edge"));
        _effect = e;
        return true;
    }

    /// <summary>
    /// Cada letra es un cuadro de 1×1 (libobs mete el tamaño del dibujo en ViewProj, y multiplicaría también la posición) que se agranda,
    /// se gira y se lleva a su sitio en el vértice; el relleno se calcula con el punto del cuadro (así el
    /// degradado y la franja de brillo cruzan todo el título). Sale con el color ya multiplicado por su transparencia; el resplandor suma.
    /// </summary>
    internal const string EffectCode = """
uniform float4x4 ViewProj;
uniform texture2d image;
uniform float2 size;
uniform float4 uv_rect;
uniform float4 spot;
uniform float2 scale;
uniform float2 turn;
uniform float4 look;
uniform float4 clip;
uniform float4 mode;
uniform float4 col_a;
uniform float4 col_b;
uniform float4 extra;
uniform float4 box;
uniform float4 shine;
uniform float4 wipe;
uniform float2 edge;
uniform float last_line;
uniform float px;

sampler_state def_sampler {
	Filter   = Linear;
	AddressU = Clamp;
	AddressV = Clamp;
};

struct VertIn {
	float4 pos : POSITION;
	float2 uv  : TEXCOORD0;
};

struct VertOut {
	float4 pos : POSITION;
	float2 uv  : TEXCOORD0;
	float2 at  : TEXCOORD1;
};

VertOut VSMain(VertIn v_in)
{
	VertOut o;
	float2 q = (v_in.pos.xy * size + spot.zw) * scale;
	float2 p = float2(q.x * turn.x - q.y * turn.y, q.x * turn.y + q.y * turn.x) + spot.xy;
	o.pos = mul(float4(p, 0.0, 1.0), ViewProj);
	o.uv  = v_in.uv;
	o.at  = p;
	return o;
}

float4 PSMain(VertOut v_in) : TARGET
{
	float2 p = v_in.at;
	if (mode.x > 2.5) {
		float2 q = (v_in.uv - 0.5) * size;
		q.x += q.y * look.w;
		float2 b = abs(q) - look.yz + mode.z;
		float d = length(max(b, 0.0)) + min(max(b.x, b.y), 0.0) - mode.z;
		float a = saturate(0.5 - d / px) * look.x;
		float x = q.x / look.y * 1.25;
		if (mode.w > 0.5)
			a *= exp(-x * x) * saturate((1.25 - abs(x)) * 4.0);
		return float4(extra.rgb * a, a);
	}
	float4 s = image.Sample(def_sampler, uv_rect.xy + v_in.uv * uv_rect.zw);
	float inside = saturate((p.y - clip.x) / px + 0.5) * saturate((clip.y - p.y) / px + 0.5);
	float left = wipe.x - p.x - (p.y - (box.y + box.w) * 0.5) * wipe.z;
	if (wipe.x < 9000.0)
		inside *= saturate(left / wipe.y);
	if (mode.x > 1.5) {
		float a = s.r * mode.y * inside;
		return float4(extra.rgb * a, a);
	}
	if (mode.x > 0.5)
		return float4(0.0, 0.0, 0.0, saturate(s.b * mode.y) * inside);
	float2 k = saturate((p - box.xy) / max(box.zw - box.xy, 1.0));
	float3 c = col_a.rgb;
	if (shine.w > 4.5)
		c = lerp(col_a.rgb, col_b.rgb, min(floor(k.y * 4.0), 3.0) / 3.0);
	else if (shine.w > 3.5) {
		// Metal: dos reflejos claros, una franja oscura y el borde levantado (la diferencia entre la letra suave y ella misma corrida).
		float v = (p.y - box.y) / max(box.w - box.y, 1.0) + 0.03 * sin(p.x / 130.0);
		float h1 = (v - 0.18) / 0.20, h2 = (v - 0.74) / 0.13, dk = (v - 0.50) / 0.07;
		c = lerp(col_b.rgb, col_a.rgb, saturate(exp(-h1 * h1) + 0.8 * exp(-h2 * h2))) * (1.0 - 0.42 * exp(-dk * dk));
		c = saturate(c + (s.g - image.Sample(def_sampler, uv_rect.xy + (v_in.uv - 5.0 / size) * uv_rect.zw).g) * 0.55);
	}
	else if (shine.w > 2.5)
		c = p.y > last_line ? col_b.rgb : col_a.rgb;
	else if (shine.w > 1.5)
		c = lerp(col_a.rgb, col_b.rgb, 0.5 + 0.5 * sin((p.x - box.x) / max(box.z - box.x, 1.0) * 4.2 - shine.z * 1.7));
	else if (shine.w > 0.5)
		c = lerp(col_a.rgb, col_b.rgb, k.y);
	float a = lerp(s.r, s.g, look.y) * look.x * inside;
	float z = (p.x + (p.y - (box.y + box.w) * 0.5) * 0.45 - shine.x) / shine.y;
	c = lerp(c, extra.rgb, exp(-z * z) * 0.9);
	c = lerp(c, extra.rgb, clip.w);
	if (edge.y > 0.0)
		c += extra.rgb * (edge.y * exp(-max(left, 0.0) / edge.x));
	c = lerp(c, float3(1.0, 1.0, 1.0), look.w) * (1.0 - clip.z);
	return float4(c * a + extra.rgb * (s.b * mode.y * look.z * look.x * inside), a);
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
