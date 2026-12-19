using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Una escena de libobs. El último elemento agregado queda encima.</summary>
public sealed class ObsScene : IDisposable
{
    readonly ObsEngine _engine;
    IntPtr _scene;
    public string Name { get; }

    ObsScene(ObsEngine engine, IntPtr scene, string name) { _engine = engine; _scene = scene; Name = name; }

    public static ObsScene Create(ObsEngine engine, string name) =>
        engine.Invoke(() => new ObsScene(engine, obs_scene_create(name), name));

    internal IntPtr SourceHandle => _scene == IntPtr.Zero ? IntPtr.Zero : obs_scene_get_source(_scene);

    /// <summary>Agrega la fuente encima de las demás. Si <paramref name="fit"/>, la ajusta al lienzo sin deformarla, centrada.</summary>
    public ObsSceneItem? Add(ObsSource source, bool fit = true) => _engine.Invoke(() =>
    {
        if (_scene == IntPtr.Zero || !source.IsAlive) return null;
        IntPtr item = obs_scene_add(_scene, source.Handle);
        if (item == IntPtr.Zero) return null;
        obs_sceneitem_addref(item);
        var si = new ObsSceneItem(_engine, item);
        if (fit) si.FitToCanvasCore(ObsEngine.CanvasWidth, ObsEngine.CanvasHeight);
        return si;
    });

    /// <summary>La pone en el programa (lo que se ve y se transmite).</summary>
    public void SetAsProgram() => _engine.SetOutputSourceRaw(0, SourceHandle);

    public void Dispose()
    {
        var s = _scene;
        _scene = IntPtr.Zero;
        // El lienzo principal de libobs (OBS 31+) guarda su propia referencia a cada escena pública:
        // sin obs_source_remove la escena nunca se destruye y obs_shutdown termina en «Double destroy».
        if (s != IntPtr.Zero) _engine.InvokeIfAlive(() =>
        {
            obs_source_remove(obs_scene_get_source(s));
            obs_scene_release(s);
        });
    }
}

/// <summary>Un elemento de escena (una fuente dentro de una escena, con su posición y tamaño).</summary>
public sealed class ObsSceneItem : IDisposable
{
    readonly ObsEngine _engine;
    IntPtr _item;

    internal ObsSceneItem(ObsEngine engine, IntPtr item) { _engine = engine; _item = item; }

    public void SetVisible(bool visible) => _engine.Invoke(() => { if (_item != IntPtr.Zero) obs_sceneitem_set_visible(_item, visible); });

    /// <summary>Sube (+1) o baja (-1) un puesto en el orden de dibujo.</summary>
    public void Move(int direction) => _engine.Invoke(() =>
    {
        if (_item != IntPtr.Zero) obs_sceneitem_set_order(_item, direction > 0 ? 0 : 1);
    });

    /// <summary>Lo pone en una posición exacta (0 = fondo).</summary>
    public void SetOrderPosition(int position) => _engine.Invoke(() => { if (_item != IntPtr.Zero) obs_sceneitem_set_order_position(_item, position); });

    public void FitToCanvas() => _engine.Invoke(() => FitToCanvasCore(ObsEngine.CanvasWidth, ObsEngine.CanvasHeight));

    internal unsafe void FitToCanvasCore(int w, int h)
    {
        if (_item == IntPtr.Zero) return;
        float* pos = stackalloc float[2] { 0, 0 };
        float* bounds = stackalloc float[2] { w, h };
        obs_sceneitem_set_pos(_item, pos);
        obs_sceneitem_set_bounds_type(_item, OBS_BOUNDS_SCALE_INNER);
        obs_sceneitem_set_bounds_alignment(_item, 0); // centrado
        obs_sceneitem_set_bounds(_item, bounds);
    }

    /// <summary>
    /// Pone el elemento en una caja del lienzo (píxeles): arriba-izquierda (x, y) y tamaño (w, h). Sin deformar
    /// (SCALE_INNER, centrado) o estirado. Una caja en vez de escala fija: si la fuente cambia de tamaño (una cámara
    /// arranca en 0×0 y después da 1280×720) queda igual en pantalla. Todo junto (defer) para que ningún cuadro salga a medias.
    /// </summary>
    public void SetBox(double x, double y, double w, double h, bool stretch) => _engine.Invoke(() => SetBoxCore(x, y, w, h, stretch));

    /// <summary>Lo mismo sin esperar (para arrastrar con el ratón: el hilo de la interfaz no espera al motor).</summary>
    public Task SetBoxAsync(double x, double y, double w, double h, bool stretch) => _engine.InvokeAsync(() => SetBoxCore(x, y, w, h, stretch));

    unsafe void SetBoxCore(double x, double y, double w, double h, bool stretch)
    {
        if (_item == IntPtr.Zero) return;
        float* pos = stackalloc float[2] { (float)x, (float)y };
        float* bounds = stackalloc float[2] { (float)Math.Max(1, w), (float)Math.Max(1, h) };
        obs_sceneitem_defer_update_begin(_item);
        obs_sceneitem_set_pos(_item, pos);
        obs_sceneitem_set_bounds_type(_item, stretch ? OBS_BOUNDS_STRETCH : OBS_BOUNDS_SCALE_INNER);
        obs_sceneitem_set_bounds_alignment(_item, 0);
        obs_sceneitem_set_bounds(_item, bounds);
        obs_sceneitem_defer_update_end(_item);
    }

    /// <summary>La caja que tiene ahora en libobs (para las pruebas): x, y, ancho, alto y tipo de caja.</summary>
    public unsafe (double X, double Y, double W, double H, int BoundsType) GetBox() => _engine.Invoke(() =>
    {
        if (_item == IntPtr.Zero) return (0.0, 0.0, 0.0, 0.0, -1);
        float* pos = stackalloc float[2];
        float* b = stackalloc float[2];
        obs_sceneitem_get_pos(_item, pos);
        obs_sceneitem_get_bounds(_item, b);
        return ((double)pos[0], (double)pos[1], (double)b[0], (double)b[1], obs_sceneitem_get_bounds_type(_item));
    });

    /// <summary>Lo saca de la escena.</summary>
    public void Remove()
    {
        _engine.InvokeIfAlive(() => { if (_item != IntPtr.Zero) obs_sceneitem_remove(_item); });
        Dispose();
    }

    public void Dispose()
    {
        var i = _item;
        _item = IntPtr.Zero;
        if (i != IntPtr.Zero) _engine.InvokeIfAlive(() => obs_sceneitem_release(i));
    }
}
