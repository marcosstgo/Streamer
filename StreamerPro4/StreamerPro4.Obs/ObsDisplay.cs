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

    ObsDisplay(ObsEngine engine, IntPtr display) { _engine = engine; _display = display; }

    /// <param name="hwnd">Ventana hija donde se dibuja.</param>
    /// <param name="width">Ancho en píxeles físicos.</param>
    /// <param name="height">Alto en píxeles físicos.</param>
    /// <param name="background">Color del fondo en 0xRRGGBB.</param>
    public static ObsDisplay? Create(ObsEngine engine, IntPtr hwnd, int width, int height, uint background)
    {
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
        obs_display_add_draw_callback(d, &Draw, IntPtr.Zero);
        ObsEngine.Emit(ObsLogLevel.Info, $"[vista previa] creada {width}x{height}");
        return new ObsDisplay(engine, d);
    }

    public void Resize(int width, int height)
    {
        var d = _display;
        if (d == IntPtr.Zero || width <= 0 || height <= 0) return;
        if (_engine.IsStarted) obs_display_resize(d, (uint)width, (uint)height);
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
        int bw = ObsEngine.CanvasWidth, bh = ObsEngine.CanvasHeight;
        var (x, y, w, h) = Letterbox(bw, bh, (int)cx, (int)cy);
        if (w <= 0 || h <= 0) return;
        gs_viewport_push();
        gs_projection_push();
        gs_ortho(0, bw, 0, bh, -100.0f, 100.0f);
        gs_set_viewport(x, y, w, h);
        obs_render_main_texture();
        gs_projection_pop();
        gs_viewport_pop();
    }

    public void Dispose()
    {
        var d = _display;
        _display = IntPtr.Zero;
        if (d == IntPtr.Zero) return;
        if (!_engine.IsStarted) return; // libobs ya se apagó
        obs_display_remove_draw_callback(d, &Draw, IntPtr.Zero);
        obs_display_destroy(d);
    }
}
