using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using StreamerPro4.Core;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Una tarjeta ya pintada (BGRA con el color multiplicado por su transparencia). Es la misma mientras sea el mismo objeto.</summary>
public sealed class PanelCard(string key, int width, int height, byte[] pixels)
{
    public string Key { get; } = key;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Pixels { get; } = pixels;
}

/// <summary>Un panel: su fondo y, si lleva, las tarjetas que suben dentro de un recuadro. Width/Height: su tamaño en la escena;
/// Density: píxeles de los dibujos por punto. Area: el recuadro de las tarjetas (en puntos).</summary>
public sealed record PanelArtwork(int Width, int Height, double Density, PanelCard Back, IReadOnlyList<PanelCard> Cards, LayoutRect Area)
{
    public bool Equals(PanelArtwork? o) => ReferenceEquals(this, o);
    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
}

/// <summary>
/// «sp4_panel»: el chat en vivo y la barra de datos. Cada tarjeta se sube una vez a la tarjeta de video y después solo se mueve.
/// Se dibuja en una textura propia (de ahí sale a los dos lienzos) solo cuando algo cambia o se mueve; quieto, no gasta.
/// </summary>
public static unsafe class ObsPanel
{
    public const string TypeId = "sp4_panel";
    /// <summary>Lo que se desvanece arriba, en puntos.</summary>
    const float Fade = 90;
    /// <summary>Tarjetas que se suben por cuadro: que una ráfaga no haga brincar el juego.</summary>
    const int UploadsPerFrame = 2, UploadsAtStart = 3;

    sealed class Instance
    {
        public string Key = "";
        public volatile PanelArtwork? Art;
        // Solo los toca el hilo de gráficos.
        public PanelArtwork? Drawn;
        public IntPtr Tex, Back;
        public PanelCard? BackLoaded;
        public readonly Dictionary<PanelCard, IntPtr> Loaded = new();
        public readonly ChatStack Stack = new();
        public ulong LastFrame;
        public readonly List<(object, double)> Ready = new();
        /// <summary>Recién aparecido: todo va a su sitio, sin animación, hasta que estén todas.</summary>
        public bool Settling;
        /// <summary>Lo dibujado tiene algo que ya se quitó.</summary>
        public bool Stale;
        /// <summary>Falta por dibujar (o no se pudo: se intenta otra vez).</summary>
        public bool Dirty;
        public bool Failed;
        public long RetryAt;
    }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    static readonly ConcurrentDictionary<string, PanelArtwork> Latest = new();
    static readonly ConcurrentDictionary<string, long> SeenAt = new(), ShownAt = new();
    static IntPtr _idStr, _nameStr, _effect, _pImage, _pSpot, _pSize, _pRange, _pAlpha;
    static bool _registered, _effectFailed;
    static int _renders, _uploads;
    /// <summary>Cuántas veces se dibujó y cuántas tarjetas se subieron (autotest: quieto, ninguna).</summary>
    public static int Renders => _renders;
    public static int Uploads => _uploads;
    public static int Count => Instances.Count;
    public static bool Failed => _effectFailed || Instances.Values.Any(i => i.Failed);

    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: panel");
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

    /// <summary>Los ajustes de libobs: solo la clave. El dibujo va aparte, con <see cref="Show"/>.</summary>
    public static ObsSettings Settings(string key, PanelArtwork art)
    {
        Show(key, art);
        return new ObsSettings { ["key"] = key };
    }

    /// <summary>Otro dibujo para ese panel; sale en el próximo cuadro.</summary>
    public static void Show(string key, PanelArtwork art)
    {
        ShownAt[key] = Environment.TickCount64;
        Latest[key] = art;
        foreach (var i in Instances.Values) if (i.Key == key) i.Art = art;
    }

    public static bool Has(string key) => Instances.Values.Any(i => i.Key == key);
    /// <summary>¿Se está viendo? (Se dibujó en el último segundo.)</summary>
    public static bool Seen(string key) => SeenAt.TryGetValue(key, out long at) && Environment.TickCount64 - at < 1000;

    /// <summary>Con calma: la misma clave puede volver enseguida (otra fuente igual, o la escena que se rehace).</summary>
    static void Forget(string key)
    {
        if (key != "" && !Has(key)) _ = Task.Delay(3000).ContinueWith(done =>
        {
            if (Has(key)) return;
            if (ShownAt.TryGetValue(key, out long at) && Environment.TickCount64 - at < 2500) { Forget(key); return; } // la fuente nueva se está creando
            Latest.TryRemove(key, out _);
            SeenAt.TryRemove(key, out _);
            ShownAt.TryRemove(key, out _);
        }, TaskScheduler.Default);
    }

    static void Read(Instance inst, IntPtr settings)
    {
        if (settings == IntPtr.Zero) return;
        string old = inst.Key;
        inst.Key = Marshal.PtrToStringUTF8(obs_data_get_string(settings, "key")) ?? "";
        if (old != inst.Key) Forget(old);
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
            Read(inst, settings); // por si el dibujo cambió justo antes de quedar en la lista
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
            obs_enter_graphics();
            try
            {
                if (inst.Tex != IntPtr.Zero) gs_texrender_destroy(inst.Tex);
                if (inst.Back != IntPtr.Zero) gs_texture_destroy(inst.Back);
                foreach (var t in inst.Loaded.Values) gs_texture_destroy(t);
                inst.Loaded.Clear();
            }
            finally { obs_leave_graphics(); }
            Forget(inst.Key);
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetWidth(IntPtr data) { try { return Instances.TryGetValue(data, out var i) && i.Art is { } a ? (uint)a.Width : 0; } catch { return 0; } }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetHeight(IntPtr data) { try { return Instances.TryGetValue(data, out var i) && i.Art is { } a ? (uint)a.Height : 0; } catch { return 0; } }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Render(IntPtr data, IntPtr baseEffect)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst) || inst.Art is not { } art || !EnsureEffect()) return;
            ulong now = obs_get_video_frame_time();
            if (now != inst.LastFrame) // una vez por cuadro aunque salga en los dos lienzos
            {
                double dt = inst.LastFrame == 0 || now < inst.LastFrame ? 1 : (now - inst.LastFrame) / 1e9;
                inst.LastFrame = now;
                SeenAt[inst.Key] = Environment.TickCount64;
                Advance(inst, art, dt);
            }
            IntPtr tex = inst.Tex == IntPtr.Zero ? IntPtr.Zero : gs_texrender_get_texture(inst.Tex), draw = obs_get_base_effect(OBS_EFFECT_DEFAULT);
            if (tex == IntPtr.Zero || draw == IntPtr.Zero) return;
            bool wasSrgb = gs_framebuffer_srgb_enabled();
            gs_enable_framebuffer_srgb(false);
            gs_blend_state_push();
            gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
            try
            {
                fixed (byte* image = "image\0"u8) gs_effect_set_texture(gs_effect_get_param_by_name(draw, image), tex);
                fixed (byte* tech = "Draw\0"u8) while (gs_effect_loop(draw, tech)) gs_draw_sprite(tex, 0, (uint)art.Width, (uint)art.Height);
            }
            finally
            {
                gs_blend_state_pop();
                gs_enable_framebuffer_srgb(wasSrgb);
            }
        }
        catch { }
    }

    /// <summary>Sube lo que falte, mueve las tarjetas y vuelve a dibujar si hace falta.</summary>
    static void Advance(Instance inst, PanelArtwork art, double dt)
    {
        bool changed = !ReferenceEquals(inst.Drawn, art);
        if (!changed && !inst.Stack.Moving && !inst.Dirty) return;
        inst.Dirty = true;
        // Las que ya no están en la lista se sueltan antes que nada: una borrada no sale ni un cuadro más.
        if (changed && inst.Loaded.Count > 0)
            foreach (var gone in inst.Loaded.Keys.Where(k => !art.Cards.Contains(k)).ToArray())
                if (inst.Loaded.Remove(gone, out var old)) { gs_texture_destroy(old); inst.Stale = true; }
        if (!Draw(inst, art, dt, changed) && inst.Stale && inst.Tex != IntPtr.Zero)
        {
            // No se pudo volver a dibujar: mejor nada que enseñar algo que se borró.
            gs_texrender_destroy(inst.Tex);
            inst.Tex = IntPtr.Zero;
        }
    }

    static bool Draw(Instance inst, PanelArtwork art, double dt, bool changed)
    {
        if (inst.Failed && Environment.TickCount64 < inst.RetryAt) return false;
        // Recién aparecido (o después de no verse un rato): todo en su sitio, sin una lluvia de tarjetas.
        if (dt > .4) inst.Settling = true;
        bool still = inst.Settling;
        if (!ReferenceEquals(inst.BackLoaded, art.Back))
        {
            var t = Upload(inst, art.Back);
            if (t == IntPtr.Zero) return false;
            if (inst.Back != IntPtr.Zero) gs_texture_destroy(inst.Back);
            (inst.Back, inst.BackLoaded) = (t, art.Back);
        }
        int left = still ? UploadsAtStart : UploadsPerFrame;
        bool all = true;
        var ready = inst.Ready;
        if (changed) ready.Clear();
        if (changed) foreach (var card in art.Cards)
        {
            if (!inst.Loaded.ContainsKey(card))
            {
                if (left-- <= 0) { all = false; break; }
                var t = Upload(inst, card);
                if (t == IntPtr.Zero) { all = false; break; }
                inst.Loaded[card] = t;
            }
            ready.Add((card, card.Height / art.Density));
        }
        inst.Stack.Step(ready, art.Area.H, dt, still);
        if (all) inst.Settling = false;

        uint w = (uint)Math.Round(art.Width * art.Density), h = (uint)Math.Round(art.Height * art.Density);
        if (inst.Tex == IntPtr.Zero) inst.Tex = gs_texrender_create(GS_RGBA, 0);
        if (inst.Tex == IntPtr.Zero) return false;
        gs_texrender_reset(inst.Tex);
        if (!gs_texrender_begin(inst.Tex, w, h)) return false;
        try
        {
            float* clear = stackalloc float[4] { 0, 0, 0, 0 };
            gs_clear(GS_CLEAR_COLOR, clear, 0, 0);
            gs_ortho(0, art.Width, 0, art.Height, -100.0f, 100.0f);
            Paint(inst, art);
        }
        finally { gs_texrender_end(inst.Tex); }
        Interlocked.Increment(ref _renders);
        inst.Stale = inst.Dirty = false;
        if (all) inst.Drawn = art;
        return true;
    }

    static void Paint(Instance inst, PanelArtwork art)
    {
        bool wasSrgb = gs_framebuffer_srgb_enabled();
        gs_enable_framebuffer_srgb(false);
        gs_blend_state_push();
        gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
        try
        {
            fixed (byte* tech = "Draw\0"u8)
                while (gs_effect_loop(_effect, tech))
                {
                    Quad(inst.Back, 0, 0, art.Width, art.Height, 1, -1e4f, 1e4f, 1);
                    float top = (float)art.Area.Y, bottom = (float)(art.Area.Y + art.Area.H);
                    foreach (var s in inst.Stack.Slots)
                    {
                        var card = (PanelCard)s.Card;
                        float y = top + (float)s.Y, height = (float)(card.Height / art.Density);
                        if (!s.Y.Equals(s.Y) || y + height <= top || y >= bottom || !inst.Loaded.TryGetValue(card, out var t)) continue;
                        Quad(t, (float)art.Area.X, y, (float)(card.Width / art.Density), height, (float)s.Alpha, top, bottom, Fade);
                    }
                }
        }
        finally
        {
            gs_blend_state_pop();
            gs_enable_framebuffer_srgb(wasSrgb);
        }
    }

    static void Quad(IntPtr tex, float x, float y, float w, float h, float alpha, float top, float bottom, float fade)
    {
        gs_effect_set_texture(_pImage, tex);
        float* spot = stackalloc float[2] { x, y }; gs_effect_set_vec2(_pSpot, spot);
        float* size = stackalloc float[2] { w, h }; gs_effect_set_vec2(_pSize, size);
        float* range = stackalloc float[4] { top, bottom, fade, 0 }; gs_effect_set_vec4(_pRange, range);
        gs_effect_set_float(_pAlpha, alpha);
        gs_draw_sprite(IntPtr.Zero, 0, 1, 1);
    }

    static IntPtr Upload(Instance inst, PanelCard c)
    {
        IntPtr t = IntPtr.Zero;
        if (c.Width > 0 && c.Height > 0 && c.Pixels.Length >= c.Width * c.Height * 4)
            fixed (byte* p = c.Pixels)
            {
                byte* level = p;
                t = gs_texture_create((uint)c.Width, (uint)c.Height, GS_BGRA, 1, &level, 0);
            }
        if (t != IntPtr.Zero) { inst.Failed = false; Interlocked.Increment(ref _uploads); return t; }
        // Sin memoria en la tarjeta en ese momento: se intenta otra vez cada dos segundos, y se avisa una sola vez.
        if (!inst.Failed) ObsEngine.Emit(ObsLogLevel.Error, $"[panel] la tarjeta no aceptó un dibujo de {c.Width}x{c.Height}");
        (inst.Failed, inst.RetryAt) = (true, Environment.TickCount64 + 2000);
        return t;
    }

    static bool EnsureEffect()
    {
        if (_effect != IntPtr.Zero) return true;
        if (_effectFailed) return false;
        byte* err = null;
        IntPtr e;
        fixed (byte* c = Encoding.UTF8.GetBytes(EffectCode + "\0")) fixed (byte* f = "sp4-panel.effect\0"u8) e = gs_effect_create(c, f, &err);
        string? why = err == null ? null : Marshal.PtrToStringUTF8((IntPtr)err);
        if (err != null) bfree(err);
        if (e == IntPtr.Zero)
        {
            _effectFailed = true;
            ObsEngine.Emit(ObsLogLevel.Error, "[panel] el efecto no compiló: " + (why ?? "?"));
            return false;
        }
        IntPtr P(string n) { fixed (byte* p = Encoding.UTF8.GetBytes(n + "\0")) return gs_effect_get_param_by_name(e, p); }
        (_pImage, _pSpot, _pSize, _pRange, _pAlpha) = (P("image"), P("spot"), P("size"), P("range"), P("alpha"));
        _effect = e;
        return true;
    }

    /// <summary>Un cuadro de 1×1 que se agranda y se lleva a su sitio en el vértice; fuera del recuadro no sale y arriba se desvanece.</summary>
    internal const string EffectCode = """
uniform float4x4 ViewProj;
uniform texture2d image;
uniform float2 spot;
uniform float2 size;
uniform float4 range;
uniform float alpha;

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
	float  y   : TEXCOORD1;
};

VertOut VSMain(VertIn v_in)
{
	VertOut o;
	float2 p = v_in.pos.xy * size + spot;
	o.pos = mul(float4(p, 0.0, 1.0), ViewProj);
	o.uv  = v_in.uv;
	o.y   = p.y;
	return o;
}

float4 PSMain(VertOut v_in) : TARGET
{
	float a = alpha * saturate((v_in.y - range.x) / range.z) * saturate(range.y - v_in.y);
	return image.Sample(def_sampler, v_in.uv) * a;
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
