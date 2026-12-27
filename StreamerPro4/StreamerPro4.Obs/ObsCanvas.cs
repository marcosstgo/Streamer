using System.Diagnostics;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// Un segundo lienzo de libobs (API de lienzos de OBS 31+, presente en 33.0.3): su propia mezcla de video del tamaño que se
/// le pida (el vertical: 1080×1920), sus propias escenas y su propio programa (canal 0), con las mismas fuentes del lienzo
/// principal. libobs lo dibuja en cada cuadro mientras exista; por eso solo se crea cuando el formato lo usa y se destruye
/// al volver a «Horizontal» (costo cero). Las fuentes no se capturan dos veces: una captura es una sola fuente, y cada lienzo
/// tiene sus elementos de escena que la apuntan con su propia posición y recorte.
/// </summary>
public sealed unsafe class ObsCanvas : IDisposable
{
    readonly ObsEngine _engine;
    IntPtr _canvas;
    public string Name { get; }
    public int Width { get; }
    public int Height { get; }
    public int Fps { get; }
    /// <summary>¿Este lienzo mezcla el audio? Solo cuando es el único que sale (formato «Vertical»): si los dos lo mezclaran, el audio saldría doble.</summary>
    public bool MixesAudio { get; }

    ObsCanvas(ObsEngine engine, IntPtr canvas, string name, int w, int h, int fps, bool mixAudio)
    {
        _engine = engine; _canvas = canvas; Name = name; Width = w; Height = h; Fps = fps; MixesAudio = mixAudio;
    }

    internal IntPtr Handle => _canvas;
    public bool IsAlive => _canvas != IntPtr.Zero;

    /// <summary>Lo crea (privado: no sale en las listas de libobs). ACTIVATE para que las fuentes que dibuja se activen y se muestren.</summary>
    public static ObsCanvas? Create(ObsEngine engine, string name, int width, int height, int fps, bool mixAudio) => engine.Invoke(() =>
    {
        if (!engine.IsStarted) return null;
        var ovi = engine.VideoInfo(width, height, width, height, fps);
        var sw = Stopwatch.StartNew();
        uint flags = CANVAS_ACTIVATE | (mixAudio ? CANVAS_MIX_AUDIO : 0);
        IntPtr c = obs_canvas_create_private(name, ref ovi, flags);
        if (c == IntPtr.Zero || obs_canvas_get_video(c) == IntPtr.Zero)
        {
            if (c != IntPtr.Zero) { obs_canvas_remove(c); obs_canvas_release(c); }
            ObsEngine.Emit(ObsLogLevel.Error, $"[lienzo] no se pudo crear «{name}» {width}x{height}");
            return null;
        }
        ObsEngine.Emit(ObsLogLevel.Info, $"[lienzo] «{name}» {width}x{height} @ {fps} creado{(mixAudio ? " (mezcla el audio)" : "")} ({sw.ElapsedMilliseconds} ms)");
        return new ObsCanvas(engine, c, name, width, height, fps, mixAudio);
    });

    /// <summary>Una escena de este lienzo (sus coordenadas son las de este lienzo).</summary>
    public ObsScene? CreateScene(string name) => _engine.Invoke(() =>
    {
        if (_canvas == IntPtr.Zero) return null;
        IntPtr s = obs_canvas_scene_create(_canvas, name);
        return s == IntPtr.Zero ? null : ObsScene.Wrap(_engine, s, name, Width, Height);
    });

    /// <summary>Lo que sale de este lienzo (null = nada: negro).</summary>
    public void SetProgram(ObsScene? scene) => _engine.Invoke(() =>
    {
        if (_canvas != IntPtr.Zero) obs_canvas_set_channel(_canvas, 0, scene?.SourceHandle ?? IntPtr.Zero);
    });

    /// <summary>Pone (o quita con null) una fuente por encima de la escena, en ese canal de este lienzo.</summary>
    public void SetOverlay(int channel, ObsSource? source) => _engine.Invoke(() =>
    {
        if (_canvas != IntPtr.Zero) obs_canvas_set_channel(_canvas, (uint)channel, source?.Handle ?? IntPtr.Zero);
    });

    /// <summary>El video de este lienzo (para el codificador). Cero si ya no existe.</summary>
    internal IntPtr Video => _canvas == IntPtr.Zero ? IntPtr.Zero : obs_canvas_get_video(_canvas);

    /// <summary>Cuadros que el codificador de este lienzo se saltó y cuadros que salieron.</summary>
    public (uint Skipped, uint Total) GetVideoFrames() => _engine.Invoke(() =>
    {
        IntPtr v = Video;
        return v == IntPtr.Zero ? (0u, 0u) : (video_output_get_skipped_frames(v), video_output_get_total_frames(v));
    });

    /// <summary>Copia el último cuadro de este lienzo (RGBA). Solo para pruebas.</summary>
    public (int W, int H, byte[] Rgba)? Grab() => _engine.Invoke(() =>
    {
        if (_canvas == IntPtr.Zero) return ((int, int, byte[])?)null;
        return _engine.GrabCore(() => obs_render_canvas_texture(_canvas), Width, Height);
    });

    public void Dispose()
    {
        var c = _canvas;
        _canvas = IntPtr.Zero;
        if (c == IntPtr.Zero) return;
        _engine.InvokeIfAlive(() =>
        {
            obs_canvas_set_channel(c, 0, IntPtr.Zero);
            obs_canvas_set_channel(c, ObsOverlay.Channel, IntPtr.Zero);
            obs_canvas_remove(c);
            obs_canvas_release(c);
            ObsEngine.Emit(ObsLogLevel.Info, $"[lienzo] «{Name}» destruido");
        });
    }
}
