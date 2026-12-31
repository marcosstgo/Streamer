using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Vista previa: libobs dibuja con D3D11 directo en una ventana (HWND) nuestra.
/// El callback corre en el hilo de gráficos de libobs y pinta la textura principal (el programa) ajustada a la ventana,
/// sin deformar y centrada (barras a los lados o arriba y abajo con el color de fondo).
/// Ojo: crear, cambiar de tamaño y destruir se llama directo desde el hilo dueño de la ventana (la interfaz), no por la
/// cola del motor: DXGI puede mandarle mensajes a la ventana mientras crea la cadena de intercambio, y si la interfaz
/// estuviera esperando a la cola eso sería un bloqueo mutuo. libobs protege estas llamadas con sus propios mutex
/// (igual que hace la interfaz Qt de OBS).
/// </summary>
public sealed unsafe class ObsDisplay : IDisposable
{
    readonly ObsEngine _engine;
    IntPtr _display;
    readonly PreviewTarget _target;
    GCHandle _handle;

    ObsDisplay(ObsEngine engine, IntPtr display, PreviewTarget target, GCHandle handle) { _engine = engine; _display = display; _target = target; _handle = handle; }

    public PreviewTarget Target => _target;

    /// <param name="hwnd">Ventana hija donde se dibuja.</param>
    /// <param name="width">Ancho en píxeles físicos.</param>
    /// <param name="height">Alto en píxeles físicos.</param>
    /// <param name="background">Color del fondo en 0xRRGGBB.</param>
    /// <param name="target">Qué lienzo dibuja (null = el principal).</param>
    public static ObsDisplay? Create(ObsEngine engine, IntPtr hwnd, int width, int height, uint background, PreviewTarget? target = null)
    {
        target ??= PreviewTarget.Main;
        if (!engine.IsStarted) return null;
        var init = new gs_init_data
        {
            hwnd = hwnd,
            cx = (uint)Math.Max(1, width),
            cy = (uint)Math.Max(1, height),
            num_backbuffers = 0,
            format = GS_BGRA,
            zsformat = 0,
            adapter = 0,
        };
        // libobs guarda el color como 0xAABBGGRR (vec4_from_rgba): se invierte rojo y azul.
        uint r = (background >> 16) & 0xFF, g = (background >> 8) & 0xFF, b = background & 0xFF;
        IntPtr d = obs_display_create(ref init, 0xFF000000 | (b << 16) | (g << 8) | r);
        if (d == IntPtr.Zero) { ObsEngine.Emit(ObsLogLevel.Error, "[vista previa] obs_display_create falló"); return null; }
        var h = GCHandle.Alloc(target);
        obs_display_add_draw_callback(d, &Draw, GCHandle.ToIntPtr(h));
        ObsEngine.Emit(ObsLogLevel.Info, $"[vista previa{(target.IsMain ? "" : " " + target.Name)}] creada {width}x{height}");
        return new ObsDisplay(engine, d, target, h);
    }

    public void Resize(int width, int height)
    {
        var d = _display;
        if (d == IntPtr.Zero || width <= 0 || height <= 0) return;
        if (_engine.IsStarted) obs_display_resize(d, (uint)width, (uint)height);
    }

    /// <summary>
    /// La ventana pasó a otro monitor o Windows cambió las pantallas (prender/apagar HDR): que libobs vuelva a escoger
    /// SDR o HDR para esta vista previa. Solo levanta una bandera; el trabajo lo hace libobs una vez en el próximo cuadro.
    /// Lo mismo que hace OBS Studio en OBSQTDisplay::OnMove / OnDisplayChange.
    /// </summary>
    public void UpdateColorSpace()
    {
        var d = _display;
        if (d != IntPtr.Zero && _engine.IsStarted) obs_display_update_color_space(d);
    }

    public void SetEnabled(bool enabled)
    {
        var d = _display;
        if (d != IntPtr.Zero && _engine.IsStarted) obs_display_set_enabled(d, enabled);
    }

    /// <summary>Calcula el rectángulo donde cabe el lienzo dentro de la ventana (público para las pruebas).</summary>
    public static (int X, int Y, int W, int H) Letterbox(int canvasW, int canvasH, int windowW, int windowH)
    {
        if (canvasW <= 0 || canvasH <= 0 || windowW <= 0 || windowH <= 0) return (0, 0, 0, 0);
        double scale = Math.Min((double)windowW / canvasW, (double)windowH / canvasH);
        int w = (int)Math.Round(canvasW * scale), h = (int)Math.Round(canvasH * scale);
        return ((windowW - w) / 2, (windowH - h) / 2, w, h);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Draw(IntPtr param, uint cx, uint cy)
    {
        try
        {
            if (param == IntPtr.Zero || GCHandle.FromIntPtr(param).Target is not PreviewTarget t) return;
            // El candado solo lo toma también quien suelta el lienzo (por un instante): así nunca se dibuja un lienzo destruido.
            lock (t.Gate)
            {
                IntPtr canvas = t.CanvasHandle;
                if (!t.IsMain && canvas == IntPtr.Zero) return;
                int bw = t.IsMain ? ObsEngine.CanvasWidth : t.Width, bh = t.IsMain ? ObsEngine.CanvasHeight : t.Height;
                var (x, y, w, h) = Letterbox(bw, bh, (int)cx, (int)cy);
                if (w <= 0 || h <= 0) return;
                gs_viewport_push();
                gs_projection_push();
                gs_ortho(0, bw, 0, bh, -100.0f, 100.0f);
                gs_set_viewport(x, y, w, h);
                // Igual que OBS Studio (RenderMain): el lienzo reemplaza el fondo, no se mezcla con él.
                if (t.IsMain) obs_render_main_texture_src_color_only();
                else obs_render_canvas_texture_src_color_only(canvas);
                gs_projection_pop();
                gs_viewport_pop();
                if (t.Overlay is { } ov) PreviewOverlay.Draw(ov, (int)cx, (int)cy, x, y, w, h, bw, bh);
            }
        }
        catch { /* nunca lanzar hacia libobs */ }
    }

    public void Dispose()
    {
        var d = _display;
        _display = IntPtr.Zero;
        if (d == IntPtr.Zero) return;
        if (!_engine.IsStarted) return; // libobs ya se apagó
        obs_display_remove_draw_callback(d, &Draw, GCHandle.ToIntPtr(_handle));
        obs_display_destroy(d);
        if (_handle.IsAllocated) _handle.Free();
    }
}

/// <summary>
/// Qué dibuja una vista previa: el lienzo principal o otro (el vertical), y lo que va encima (tiradores). Lo cambia la
/// interfaz y lo lee el hilo de gráficos.
/// </summary>
public sealed class PreviewTarget
{
    /// <summary>La vista previa del lienzo principal (la de siempre).</summary>
    public static readonly PreviewTarget Main = new("horizontal", true);

    internal readonly object Gate = new();
    volatile IntPtr _canvas;
    volatile OverlayState? _overlay;

    public string Name { get; }
    public bool IsMain { get; }
    public int Width { get; private set; } = 1080;
    public int Height { get; private set; } = 1920;

    public PreviewTarget(string name, bool isMain = false) { Name = name; IsMain = isMain; }

    internal IntPtr CanvasHandle => _canvas;
    /// <summary>Tamaño del lienzo que dibuja.</summary>
    public (int W, int H) CanvasSize => IsMain ? (ObsEngine.CanvasWidth, ObsEngine.CanvasHeight) : (Width, Height);
    public bool HasCanvas => IsMain || _canvas != IntPtr.Zero;

    /// <summary>Lo que se dibuja encima (null = nada: costo cero).</summary>
    public OverlayState? Overlay { get => _overlay; set => _overlay = value; }

    /// <summary>
    /// Cambia el lienzo que dibuja (null = nada). Antes de destruir un lienzo hay que quitarlo de aquí: el candado garantiza
    /// que al volver ningún dibujo lo está usando.
    /// </summary>
    public void SetCanvas(ObsCanvas? canvas)
    {
        if (IsMain) return;
        lock (Gate)
        {
            _canvas = canvas?.Handle ?? IntPtr.Zero;
            if (canvas != null) { Width = canvas.Width; Height = canvas.Height; }
        }
    }
}

/// <summary>
/// Lo que se dibuja encima de la vista previa para mover y cambiar el tamaño de una fuente: el contorno, los cuatro
/// tiradores redondos y las guías del centro cuando se pega. Se dibuja con libobs dentro de la misma ventana de la vista
/// previa (no con WPF encima: una ventana Win32 con D3D no deja dibujar a WPF encima, el «airspace»), así va siempre a la
/// par con la imagen. Solo en la vista previa: nunca sale en la transmisión. null = nada que dibujar (costo cero).
/// </summary>
public sealed record OverlayState(double X, double Y, double W, double H, int Hot, bool GuideX, bool GuideY, bool Dragging, bool Sides = false);

public static unsafe class PreviewOverlay
{
    /// <summary>Lo que se dibuja ahora en la vista previa principal (lo cambia la interfaz; lo lee el hilo de gráficos).</summary>
    public static OverlayState? State { get => PreviewTarget.Main.Overlay; set => PreviewTarget.Main.Overlay = value; }

    /// <summary>Naranja de Corillo (sRGB 0..1).</summary>
    static readonly float[] Accent = { 1.0f, 0x5A / 255f, 0x1F / 255f };
    /// <summary>Radio de los tiradores en píxeles de pantalla (para dibujar y para agarrarlos).</summary>
    public const double HandleRadius = 6.5;

    static IntPtr _effect;
    static bool _failed;
    static IntPtr _pRegion, _pSel, _pAccent, _pHot, _pGuides, _pCanvas, _pSides;

    /// <summary>
    /// Se dibujan solo tiras finas (el contorno y las guías) y cuadritos (los tiradores), no un cuadro del tamaño de la
    /// vista previa: así cuesta casi nada aunque el ratón se quede encima (en el runner del CI, sin tarjeta, cada píxel
    /// lo pinta el CPU).
    /// </summary>
    internal static void Draw(OverlayState ov, int cx, int cy, int lx, int ly, int lw, int lh, int bw, int bh)
    {
        if (!Ensure() || bw <= 0 || bh <= 0) return;
        double sx = (double)lw / bw, sy = (double)lh / bh;
        float x = (float)(lx + ov.X * sx), y = (float)(ly + ov.Y * sy), w = (float)(ov.W * sx), h = (float)(ov.H * sy);
        gs_viewport_push();
        gs_projection_push();
        gs_matrix_push();
        gs_matrix_identity();
        gs_set_viewport(0, 0, cx, cy);
        gs_ortho(0, cx, 0, cy, -100.0f, 100.0f);
        // libobs borra los valores de un efecto al terminar cada técnica (gs_technique_end): se ponen todos en cada dibujo.
        float* v = stackalloc float[20];
        v[0] = x; v[1] = y; v[2] = w; v[3] = h;                                       // sel
        v[4] = Accent[0]; v[5] = Accent[1]; v[6] = Accent[2]; v[7] = 1;              // accent
        float gxPos = (float)(lx + lw / 2.0), gyPos = (float)(ly + lh / 2.0);
        v[8] = ov.GuideX ? 1 : 0; v[9] = gxPos; v[10] = ov.GuideY ? 1 : 0; v[11] = gyPos; // guides
        v[12] = lx; v[13] = ly; v[14] = lw; v[15] = lh;                               // canvas
        v[16] = ov.Hot;
        // Los tiradores de los lados, solo si caben entre las esquinas.
        bool sidesX = ov.Sides && w >= 40, sidesY = ov.Sides && h >= 40;
        v[17] = sidesX || sidesY ? 1 : 0;
        gs_blend_state_push();
        gs_blend_function(GS_BLEND_ONE, GS_BLEND_INVSRCALPHA);
        byte* edge = stackalloc byte[] { (byte)'E', (byte)'d', (byte)'g', (byte)'e', 0 };
        byte* handle = stackalloc byte[] { (byte)'H', (byte)'a', (byte)'n', (byte)'d', (byte)'l', (byte)'e', 0 };
        // Guías del centro (solo mientras se pega).
        if (ov.GuideX) Region(edge, gxPos - 2, ly, 4, lh, v);
        if (ov.GuideY) Region(edge, lx, gyPos - 2, lw, 4, v);
        // Contorno: cuatro tiras de 8 px que no se pisan.
        const float t = 4;
        Region(edge, x - t, y - t, w + 2 * t, 2 * t, v);
        Region(edge, x - t, y + h - t, w + 2 * t, 2 * t, v);
        Region(edge, x - t, y + t, 2 * t, h - 2 * t, v);
        Region(edge, x + w - t, y + t, 2 * t, h - 2 * t, v);
        // Tiradores.
        const float r = 13;
        Region(handle, x - r, y - r, 2 * r, 2 * r, v);
        Region(handle, x + w - r, y - r, 2 * r, 2 * r, v);
        Region(handle, x - r, y + h - r, 2 * r, 2 * r, v);
        Region(handle, x + w - r, y + h - r, 2 * r, 2 * r, v);
        if (sidesX)
        {
            Region(handle, x + w / 2 - r, y - r, 2 * r, 2 * r, v);
            Region(handle, x + w / 2 - r, y + h - r, 2 * r, 2 * r, v);
        }
        if (sidesY)
        {
            Region(handle, x + w - r, y + h / 2 - r, 2 * r, 2 * r, v);
            Region(handle, x - r, y + h / 2 - r, 2 * r, 2 * r, v);
        }
        gs_blend_state_pop();
        gs_matrix_pop();
        gs_projection_pop();
        gs_viewport_pop();
    }

    static void Region(byte* tech, float x, float y, float w, float h, float* v)
    {
        if (w <= 0 || h <= 0) return;
        gs_effect_set_vec4(_pSel, v);
        gs_effect_set_vec4(_pAccent, v + 4);
        gs_effect_set_vec4(_pGuides, v + 8);
        gs_effect_set_vec4(_pCanvas, v + 12);
        gs_effect_set_float(_pHot, v[16]);
        gs_effect_set_float(_pSides, v[17]);
        float* r = stackalloc float[4] { x, y, w, h };
        gs_effect_set_vec4(_pRegion, r);
        gs_matrix_push();
        gs_matrix_translate3f(x, y, 0);
        while (gs_effect_loop(_effect, tech)) gs_draw_sprite(IntPtr.Zero, 0, (uint)Math.Ceiling(w), (uint)Math.Ceiling(h));
        gs_matrix_pop();
    }

    static bool Ensure()
    {
        if (_effect != IntPtr.Zero) return true;
        if (_failed) return false;
        byte[] code = System.Text.Encoding.UTF8.GetBytes(Code + "\0");
        byte[] file = System.Text.Encoding.UTF8.GetBytes("sp4-tiradores.effect\0");
        byte* err = null;
        IntPtr e;
        fixed (byte* c = code) fixed (byte* f = file) e = gs_effect_create(c, f, &err);
        if (e == IntPtr.Zero)
        {
            _failed = true;
            ObsEngine.Emit(ObsLogLevel.Error, "[vista previa] los tiradores no compilaron: " + (err == null ? "?" : Marshal.PtrToStringUTF8((IntPtr)err)));
            if (err != null) bfree(err);
            return false;
        }
        if (err != null) bfree(err);
        IntPtr P(string n) { byte[] b = System.Text.Encoding.UTF8.GetBytes(n + "\0"); fixed (byte* p = b) return gs_effect_get_param_by_name(e, p); }
        _pRegion = P("region"); _pSel = P("sel"); _pAccent = P("accent"); _pHot = P("hot"); _pGuides = P("guides"); _pCanvas = P("canvas"); _pSides = P("sides");
        _effect = e;
        return true;
    }

    // Premultiplicado. Todo en píxeles de la ventana: el contorno mide 1.5 px y los tiradores 6.5 px de radio a cualquier tamaño.
    const string Code = """
uniform float4x4 ViewProj;
uniform float4 region;
uniform float4 sel;
uniform float4 accent;
uniform float hot;
uniform float sides;
uniform float4 guides;
uniform float4 canvas;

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

float sd_box(float2 p, float2 b)
{
	float2 d = abs(p) - b;
	return length(max(d, float2(0.0, 0.0))) + min(max(d.x, d.y), 0.0);
}

float4 over(float4 top, float4 bottom)
{
	return top + bottom * (1.0 - top.a);
}

float4 one_handle(float2 p, float2 c, float big, float4 col)
{
	float r = 6.5 + big * 1.5;
	float d = length(p - c) - r;
	float shadow = saturate(1.0 - (d - 0.5) / 3.0) * 0.45;
	float ring = saturate(0.5 - d);
	float fill = saturate(0.5 - (d + 2.0));
	float4 o = float4(0.0, 0.0, 0.0, shadow);
	o = over(float4(accent.rgb, 1.0) * ring, o);
	o = over(float4(1.0, 1.0, 1.0, 1.0) * fill, o);
	return over(o, col);
}

float4 PSEdge(VertData v_in) : TARGET
{
	float2 p = region.xy + v_in.uv * region.zw;
	float4 col = float4(0.0, 0.0, 0.0, 0.0);
	float inCanvas = step(canvas.x, p.x) * step(p.x, canvas.x + canvas.z) * step(canvas.y, p.y) * step(p.y, canvas.y + canvas.w);
	float gx = guides.x * saturate(1.0 - abs(p.x - guides.y)) * step(fmod(p.y, 12.0), 7.0) * inCanvas;
	float gy = guides.z * saturate(1.0 - abs(p.y - guides.w)) * step(fmod(p.x, 12.0), 7.0) * inCanvas;
	col = over(float4(accent.rgb, 1.0) * max(gx, gy) * 0.9, col);
	float2 c = sel.xy + sel.zw * 0.5;
	float d = sd_box(p - c, sel.zw * 0.5);
	float halo = saturate(2.75 - abs(d)) * 0.35;
	col = over(float4(0.0, 0.0, 0.0, halo), col);
	float edge = saturate(1.25 - abs(d));
	return over(float4(accent.rgb, 1.0) * edge, col);
}

float4 PSHandle(VertData v_in) : TARGET
{
	float2 p = region.xy + v_in.uv * region.zw;
	float4 col = float4(0.0, 0.0, 0.0, 0.0);
	col = one_handle(p, sel.xy, hot == 0.0 ? 1.0 : 0.0, col);
	col = one_handle(p, sel.xy + float2(sel.z, 0.0), hot == 1.0 ? 1.0 : 0.0, col);
	col = one_handle(p, sel.xy + float2(0.0, sel.w), hot == 2.0 ? 1.0 : 0.0, col);
	col = one_handle(p, sel.xy + sel.zw, hot == 3.0 ? 1.0 : 0.0, col);
	if (sides > 0.5)
	{
		col = one_handle(p, sel.xy + float2(sel.z * 0.5, 0.0), hot == 5.0 ? 0.0 : -1.0, col);
		col = one_handle(p, sel.xy + float2(sel.z, sel.w * 0.5), hot == 6.0 ? 0.0 : -1.0, col);
		col = one_handle(p, sel.xy + float2(sel.z * 0.5, sel.w), hot == 7.0 ? 0.0 : -1.0, col);
		col = one_handle(p, sel.xy + float2(0.0, sel.w * 0.5), hot == 8.0 ? 0.0 : -1.0, col);
	}
	return col;
}

technique Edge
{
	pass
	{
		vertex_shader = VSDefault(v_in);
		pixel_shader  = PSEdge(v_in);
	}
}

technique Handle
{
	pass
	{
		vertex_shader = VSDefault(v_in);
		pixel_shader  = PSHandle(v_in);
	}
}
""";
}
