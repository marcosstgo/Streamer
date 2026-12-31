using System.Diagnostics;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>Estado de la salida vertical cuando sale junto al horizontal (cada una por su lado).</summary>
public enum VerticalLiveState { Off, Connecting, Live, Reconnecting, Failed }

/// <summary>
/// La salida vertical (9:16, 1080×1920). Un segundo lienzo de libobs con sus propias escenas: cada fuente entra como un
/// espejo de la misma fuente (la captura es una sola) con su propio sitio, recorte y estilo. El lienzo, sus escenas y su
/// codificador solo existen si el formato los usa: en «Horizontal» no hay nada de esto (costo cero).
/// </summary>
public sealed partial class StudioViewModel
{
    ObsCanvas? _vCanvas;
    ObsStream? _vStream;
    readonly Dictionary<string, (int W, int H)> _vLaidOutSize = new();

    /// <summary>La vista previa del vertical dibuja este lienzo (o nada).</summary>
    public PreviewTarget VerticalTarget { get; } = new("vertical");
    ICanvasEditor? _hEditor, _vEditor;
    public ICanvasEditor HorizontalCanvas => _hEditor ??= new HorizontalEditor(this);
    public ICanvasEditor VerticalCanvas => _vEditor ??= new VerticalEditor(this);

    public OutputFormat Format => Settings.OutputFormat;
    public bool ShowsHorizontal => Format.HasHorizontal();
    public bool ShowsVertical => Format.HasVertical();
    public bool ShowsBoth => Format == OutputFormat.Both;
    /// <summary>¿Existe el lienzo vertical ahora? (autotest: en «Horizontal» tiene que ser no)</summary>
    public bool VerticalCanvasExists => _vCanvas != null;
    public ObsCanvas? VerticalObsCanvas => _vCanvas;

    CanvasKind _activeCanvas = CanvasKind.Horizontal;
    /// <summary>El lienzo al que van «Agregar fuente», las plantillas, el estilo y los tiradores.</summary>
    public CanvasKind ActiveCanvas
    {
        get => _activeCanvas;
        set
        {
            if (value == CanvasKind.Vertical && !ShowsVertical) value = CanvasKind.Horizontal;
            if (value == CanvasKind.Horizontal && !ShowsHorizontal) value = CanvasKind.Vertical;
            if (Set(ref _activeCanvas, value)) { Raise(nameof(VerticalActive)); Raise(nameof(HorizontalActive)); LayoutChanged?.Invoke(); }
        }
    }
    public bool VerticalActive => ActiveCanvas == CanvasKind.Vertical;
    public bool HorizontalActive => ActiveCanvas == CanvasKind.Horizontal;
    public ICanvasEditor ActiveEditor => VerticalActive ? VerticalCanvas : HorizontalCanvas;

    // ================================================================ formato

    /// <summary>Cambia el formato (solo sin transmitir). Crea o destruye el lienzo vertical según haga falta.</summary>
    public bool SetFormat(OutputFormat f)
    {
        if (Engine == null || EngineState != EngineState.Ready) return false;
        if (f == Format && (f == OutputFormat.Horizontal || _vCanvas != null)) return true;
        if (!CanEditVideo) { Banner = L.T("s.error.formatoenvivo"); return false; }
        var old = Format;
        Settings.OutputFormat = f;
        if (!ApplyFormat())
        {
            Settings.OutputFormat = old;
            ApplyFormat();
            return false;
        }
        try { Store.SaveSettings(Settings); } catch (Exception ex) { AppLog.Error("No se pudieron guardar los ajustes", ex); }
        AddActivity(L.F("s.act.formato", FormatName(f)), "info");
        return true;
    }

    public static string FormatName(OutputFormat f) => f switch
    {
        OutputFormat.Both => L.T("s.formato.ambos"),
        OutputFormat.Vertical => L.T("s.formato.vertical"),
        _ => L.T("s.formato.horizontal"),
    };

    /// <summary>Pone libobs como pide el formato: el lienzo vertical (con o sin el audio) y el programa del principal.</summary>
    bool ApplyFormat()
    {
        if (Engine == null) return false;
        var sw = Stopwatch.StartNew();
        bool needV = Format.HasVertical();
        bool mix = Format == OutputFormat.Vertical; // si los dos lienzos mezclaran el audio, saldría doble
        ClearAd(); RaiseAd(); // los lienzos cambian: el anuncio de los de antes no se queda puesto
        if (_vCanvas != null && (!needV || _vCanvas.MixesAudio != mix)) DestroyVertical();
        bool ok = true;
        if (needV && _vCanvas == null) ok = CreateVertical(mix);
        // En «Vertical» el lienzo principal no dibuja nada (solo un borrado por cuadro) y no tiene codificador.
        // Si el vertical falla en «Horizontal + Vertical», el horizontal sigue con su programa (al arrancar no hay vuelta atrás).
        if (Format.HasHorizontal()) SelectedScene?.Obs?.SetAsProgram();
        else Engine.SetOutputSource(0, null);
        ActiveCanvas = Format == OutputFormat.Vertical ? CanvasKind.Vertical : Format == OutputFormat.Horizontal ? CanvasKind.Horizontal : ActiveCanvas;
        Raise(nameof(Format)); Raise(nameof(ShowsHorizontal)); Raise(nameof(ShowsVertical)); Raise(nameof(ShowsBoth));
        Raise(nameof(VerticalCanvasExists));
        foreach (var s in Scenes.SelectMany(sc => sc.Sources)) { ApplyShown(s); s.RaiseShown(); }
        RaiseMultiTexts();
        RaiseVerticalTexts();
        AppLog.Info($"Formato: {OutputFormats.ToId(Format)} (lienzo vertical {(_vCanvas != null ? "sí" : "no")}{(_vCanvas?.MixesAudio == true ? ", mezcla el audio" : "")}) en {sw.ElapsedMilliseconds} ms");
        RefreshSdrWhite(onlyIfCapturesChanged: true); // otro formato puede cambiar qué pantallas salen al aire
        return ok;
    }

    bool CreateVertical(bool mixAudio)
    {
        var sw = Stopwatch.StartNew();
        _vCanvas = ObsCanvas.Create(Engine!, "sp4-vertical", VerticalMath.Width, VerticalMath.Height, Settings.Fps, mixAudio);
        if (_vCanvas == null)
        {
            Banner = L.T("s.error.vertical");
            AppLog.Error("No se pudo crear el lienzo vertical");
            return false;
        }
        foreach (var sc in Scenes) BuildVerticalScene(sc);
        _vCanvas.SetProgram(SelectedScene?.VObs);
        VerticalTarget.SetCanvas(_vCanvas);
        AppLog.Info($"Lienzo vertical listo: {Scenes.Count} escenas, {ObsMirror.Count} espejos, {sw.ElapsedMilliseconds} ms");
        return true;
    }

    void DestroyVertical()
    {
        var c = _vCanvas;
        if (c == null) return;
        ClearAd(); RaiseAd();
        VerticalTarget.SetCanvas(null); // la vista previa deja de dibujarlo antes de soltarlo
        VerticalTarget.Overlay = null;
        _vStream?.Dispose();
        _vStream = null;
        c.SetProgram(null);
        foreach (var sc in Scenes)
        {
            foreach (var s in sc.Sources) DisposeVertical(s);
            sc.VObs?.Dispose();
            sc.VObs = null;
        }
        _vLaidOutSize.Clear();
        _vCanvas = null;
        c.Dispose();
        AppLog.Info("Lienzo vertical destruido (formato sin vertical: costo cero)");
    }

    static void DisposeVertical(SourceVM s)
    {
        s.VStyle?.Remove();
        s.VItem?.Remove();
        s.VMirror?.Dispose();
        s.VStyle = null; s.VItem = null; s.VMirror = null; s.VConfig = null;
    }

    /// <summary>
    /// Lo guardado del vertical de una escena: si no hay (escena vieja), se arma con la plantilla de fábrica; si cambiaron
    /// las fuentes, se pone al día. Nunca se borra lo que se acomodó.
    /// </summary>
    VerticalLayout EnsureLayout(SceneVM sc)
    {
        var sources = sc.Config.Sources;
        if (sc.Config.Vertical == null)
        {
            sc.Config.Vertical = VerticalMath.Build(VerticalTemplate.CameraGamePanel, sources);
            AppLog.Info($"Vertical de «{sc.Name}»: armado con la plantilla «Cámara + juego completo + panel»");
            Save();
        }
        else if (VerticalMath.Sync(sc.Config.Vertical, sources)) Save();
        return sc.Config.Vertical;
    }

    /// <summary>
    /// (Re)arma la escena vertical: una escena nueva con un espejo por fuente, en el mismo orden que el horizontal;
    /// si era la del programa se cambia de una vez y después se suelta la vieja (no hay cuadro a medias).
    /// </summary>
    void BuildVerticalScene(SceneVM sc)
    {
        if (_vCanvas == null || Engine == null) return;
        var layout = EnsureLayout(sc);
        FitGameBand(sc);
        var old = sc.Sources.Select(s => (s, s.VItem, s.VMirror, s.VStyle)).ToList();
        var oldScene = sc.VObs;
        var vs = _vCanvas.CreateScene("vertical " + sc.Name + " " + Guid.NewGuid().ToString("N")[..6]);
        if (vs == null) return;
        foreach (var s in sc.Sources) { s.VItem = null; s.VMirror = null; s.VStyle = null; }
        // Como en el horizontal: la lista va de arriba hacia abajo y libobs pone encima lo último que se agrega.
        for (int i = sc.Sources.Count - 1; i >= 0; i--)
        {
            var s = sc.Sources[i];
            s.VConfig = layout.Get(s.Config.Id);
            if (s.Obs == null || s.Config.IsAudioOnly || s.VConfig == null) continue;
            // En «Vertical» (el lienzo vertical mezcla el audio) el espejo entrega el audio de su fuente (video, capturadora,
            // juego con audio): la escena horizontal ya no está en el programa. En «Horizontal + Vertical» no: el audio
            // sale una vez, de la escena horizontal. Una fuente sin audio no aporta nada (libobs la da por pendiente).
            bool withAudio = _vCanvas.MixesAudio && !MirrorAudioOffForTest;
            var mirror = ObsMirror.Create(Engine, s.Obs, "espejo " + s.Config.Name, withAudio);
            if (mirror == null) { AppLog.Warn($"Vertical: no se pudo poner «{s.Config.Name}»"); continue; }
            s.VMirror = mirror;
            s.VItem = vs.Add(mirror, fit: false);
            ApplyVLayout(s);
        }
        foreach (var s in sc.Sources) { ApplyShown(s); s.RaiseShown(); }
        sc.VObs = vs;
        if (sc == SelectedScene) _vCanvas.SetProgram(vs);
        foreach (var (s, item, mirror, style) in old)
        {
            style?.Remove();
            item?.Remove();
            mirror?.Dispose();
        }
        oldScene?.Dispose();
    }

    /// <summary>Lo que cambió en las fuentes de una escena (agregar, borrar, subir, bajar): el vertical se pone al día.</summary>
    /// <summary>Solo pruebas: arma los espejos sin audio (como antes del arreglo), para medir la diferencia.</summary>
    internal bool MirrorAudioOffForTest { get; set; }

    /// <summary>Solo pruebas: vuelve a armar la escena vertical del programa (p. ej. tras cambiar MirrorAudioOffForTest).</summary>
    internal void RebuildVerticalForTest() => VerticalSourcesChanged(SelectedScene);

    void VerticalSourcesChanged(SceneVM? sc)
    {
        if (sc == null || _vCanvas == null) return;
        BuildVerticalScene(sc);
        LayoutChanged?.Invoke();
    }

    // ================================================================ acomodar en el vertical

    /// <summary>La región de la fuente en el vertical (píxeles de 1080×1920).</summary>
    static LayoutRect Region(SourceVM s) => s.VConfig == null ? new LayoutRect(0, 0, VerticalMath.Width, VerticalMath.Height) : VerticalMath.RegionPx(s.VConfig);

    static SourceStyle? VStyleOf(SourceVM s) => s.VConfig?.FrameOf != null ? null : s.VConfig?.Style is { IsActive: true } st ? st : null;

    /// <summary>¿Llena su región recortando? (sin estilo y con el tamaño de la fuente ya conocido)</summary>
    static bool Fills(SourceVM s) => s.VConfig is { Fill: true, FrameOf: null } && VStyleOf(s) == null;

    /// <summary>Lo que se ve de la fuente en el vertical: la región entera si la llena, o la fuente encajada en ella.</summary>
    public LayoutRect VerticalVisibleRect(SourceVM s)
    {
        var region = Region(s);
        if (Fills(s) || s.VConfig?.FrameOf != null) return region;
        var (w, h) = SourceSize(s);
        return LayoutMath.Fit(region, LayoutMath.ContentAspect(w, h, s.VConfig?.Style));
    }

    /// <summary>Acomoda la fuente en el vertical y, si tiene marco pegado, el marco con ella.</summary>
    void ApplyVLayout(SourceVM s, bool live = false)
    {
        PlaceVertical(s, live);
        if (s.VItem == null || s.VConfig == null || s.VConfig.FrameOf != null) return;
        foreach (var f in FramesOf(s))
        {
            f.VConfig!.Transform = SourceTransform.FromCanvas(VerticalVisibleRect(s), VerticalMath.Width, VerticalMath.Height);
            PlaceVertical(f, live);
        }
    }

    /// <summary>Los marcos pegados a esta fuente (en su escena).</summary>
    List<SourceVM> FramesOf(SourceVM s) =>
        Scenes.FirstOrDefault(sc => sc.Sources.Contains(s))?.Sources.Where(f => f != s && f.VConfig?.FrameOf == s.Config.Id).ToList() ?? new();

    void PlaceVertical(SourceVM s, bool live)
    {
        if (s.VItem == null || s.VMirror == null || s.VConfig == null) return;
        var v = s.VConfig;
        var size = SourceSize(s);
        _vLaidOutSize[s.Config.Id] = size;
        var region = Region(s);
        var style = VStyleOf(s);
        if (!live) s.VItem.SetVisible(s.Config.Visible && v.Visible);
        if (style != null)
        {
            var visible = VerticalVisibleRect(s);
            var box = LayoutMath.BoundsFor(visible, LayoutMath.StylePadCanvas(style, visible, size.W, size.H));
            ApplyVStyle(s, style, box);
            Box(s.VItem, box, stretch: false, crop: (0, 0, 0, 0), live);
            return;
        }
        if (!live) RemoveVStyle(s);
        Box(s.VItem, region, stretch: (v.Fill || v.FrameOf != null) && size.W > 0 && size.H > 0, VerticalCrop(s, size), live);
    }

    /// <summary>
    /// Recorte del vertical sin estilo: llenar la región (con su punto de recorte) y, si está acercada, la ventana del zoom
    /// dentro de la fuente (centrada en el foco del zoom). Sin llenar ni acercar, nada.
    /// </summary>
    static (int L, int T, int R, int B) VerticalCrop(SourceVM s, (int W, int H) size)
    {
        var v = s.VConfig!;
        if (size.W <= 0 || size.H <= 0 || v.FrameOf != null) return (0, 0, 0, 0);
        var region = Region(s);
        var z = v.Style is { IsZoomed: true } zs ? zs : null;
        if (v.Fill)
        {
            if (z == null) return VerticalMath.FillCrop(size.W, size.H, region.W / region.H, v.FocusX, v.FocusY);
            var (vw, vh) = FillView(size, region);
            return ZoomMath.CropOf(size.W, size.H, vw, vh, z.Zoom, z.FocusX, z.FocusY);
        }
        return CleanCrop(v.Style, null, size);
    }

    /// <summary>Lo que se ve de la fuente al llenar la región a 1× (píxeles de la fuente).</summary>
    static (double W, double H) FillView((int W, int H) size, LayoutRect region)
    {
        var (l, t, r, b) = VerticalMath.FillCrop(size.W, size.H, region.W / region.H, 0.5, 0.5);
        return (size.W - l - r, size.H - t - b);
    }

    static void Box(ObsSceneItem item, LayoutRect r, bool stretch, (int L, int T, int R, int B) crop, bool live)
    {
        if (live)
        {
            _ = item.SetCropAsync(crop.L, crop.T, crop.R, crop.B);
            _ = item.SetBoxAsync(r.X, r.Y, r.W, r.H, stretch);
        }
        else
        {
            item.SetCrop(crop.L, crop.T, crop.R, crop.B);
            item.SetBox(r.X, r.Y, r.W, r.H, stretch);
        }
    }

    void ApplyVStyle(SourceVM s, SourceStyle st, LayoutRect box)
    {
        // El grosor del borde se guarda para un lado corto de 1080: en el vertical es el ancho.
        var look = MakeLook(st, box, st.BorderWidth * VerticalMath.Width / 1080.0);
        if (s.VStyle is { IsAlive: true } f) { ObsStyleFilter.Set(f, look); return; }
        if (s.VMirror == null) return;
        s.VStyle = ObsStyleFilter.Add(Engine!, s.VMirror, look);
        if (s.VStyle == null) AppLog.Warn($"Vertical: no se pudo poner el estilo en «{s.Config.Name}»");
    }

    static void RemoveVStyle(SourceVM s)
    {
        s.VStyle?.Remove();
        s.VStyle = null;
    }

    /// <summary>Lo que mide el juego de la escena (0×0 si todavía no da imagen).</summary>
    static (int W, int H) GameSize(SceneVM sc)
    {
        var game = VerticalMath.FindGame(sc.Config.Sources, VerticalMath.FindCamera(sc.Config.Sources));
        return sc.Sources.FirstOrDefault(s => s.Config == game) is { } vm ? SourceSize(vm) : (0, 0);
    }

    /// <summary>La franja del juego con la proporción de verdad (ultra ancho, 16:10…): se ve completo. true si cambió.</summary>
    bool FitGameBand(SceneVM sc)
    {
        var (w, h) = GameSize(sc);
        if (sc.Config.Vertical == null || !VerticalMath.FitGameBand(sc.Config.Vertical, sc.Config.Sources, w, h)) return false;
        AppLog.Info($"Vertical de «{sc.Name}»: la franja del juego toma su proporción ({w}x{h})");
        Save();
        return true;
    }

    void RelayoutVerticalChanged()
    {
        if (_vCanvas == null) return;
        foreach (var sc in Scenes)
        {
            if (sc.VObs == null || !FitGameBand(sc)) continue;
            foreach (var s in sc.Sources) ApplyVLayout(s);
            LayoutChanged?.Invoke();
        }
        foreach (var sc in Scenes)
            foreach (var s in sc.Sources)
            {
                if (s.VItem == null || s.Obs == null) continue;
                var size = SourceSize(s);
                if (!_vLaidOutSize.TryGetValue(s.Config.Id, out var last) || last != size) ApplyVLayout(s);
            }
    }

    SourceVM? _vLivePending;
    bool _vLiveBusy;

    /// <summary>Al arrastrar en el vertical: un cambio en vuelo hacia el motor; el último gana.</summary>
    async void QueueVerticalLive(SourceVM s)
    {
        _vLivePending = s;
        if (_vLiveBusy) return;
        _vLiveBusy = true;
        try
        {
            while (_vLivePending is { } p)
            {
                _vLivePending = null;
                ApplyVLayout(p, live: true);
                foreach (var n in _vLinked) ApplyVLayout(n.Source, live: true);
                await Task.Yield();
                if (Engine != null) await Engine.InvokeAsync(() => { }); // espera a que el motor aplique antes del siguiente
            }
        }
        catch (Exception ex) { AppLog.Warn("Mover en el vertical: " + ex.Message); }
        finally { _vLiveBusy = false; }
    }

    // ================================================================ lo que hace la interfaz en el vertical

    public void SetVerticalRect(SourceVM s, LayoutRect visible, bool final)
    {
        if (s.VConfig == null) return;
        s.VConfig.FrameOf = null; // un marco que se mueve a mano se despega de la cámara
        s.VConfig.Transform = IsFullCanvas(visible) ? null : SourceTransform.FromCanvas(visible, VerticalMath.Width, VerticalMath.Height);
        if (final)
        {
            ApplyVLayout(s);
            Save();
            AppLog.InfoDebounced("vmover-" + s.Config.Id, $"Vertical «{s.Config.Name}»: {visible.X:0},{visible.Y:0} {visible.W:0}×{visible.H:0}");
            LayoutChanged?.Invoke();
            return;
        }
        QueueVerticalLive(s);
    }

    // ---- los lados del cuadro y la línea entre franjas

    bool _vDragsImage;
    /// <summary>Al arrastrar en el vertical una fuente recortada: false = se mueve el cuadro (de fábrica); true = la imagen dentro de él.</summary>
    public bool VerticalDragsImage
    {
        get => _vDragsImage;
        set { if (Set(ref _vDragsImage, value)) LayoutChanged?.Invoke(); }
    }

    readonly List<(SourceVM Source, VerticalMath.LinkedBand Band)> _vLinked = new();
    int _vSide;

    public bool VerticalResizesSides(SourceVM s) => Fills(s);

    /// <summary>Empieza a arrastrar un lado: qué franjas pegadas van con él y hasta dónde puede llegar.</summary>
    public (double Min, double Max) BeginVerticalSide(SourceVM s, int side, bool link)
    {
        _vLinked.Clear();
        _vSide = side;
        var layout = SelectedScene?.Config.Vertical;
        if (link && layout != null)
            foreach (var b in VerticalMath.LinkedBands(layout, s.Config.Id, side))
                if (SelectedScene!.Sources.FirstOrDefault(x => x.Config.Id == b.SourceId) is { } n && VerticalShows(n)) _vLinked.Add((n, b));
        return VerticalMath.EdgeLimits(_vLinked.Select(x => x.Band).ToList(), side);
    }

    public void SetVerticalSide(SourceVM s, LayoutRect visible, bool final)
    {
        double edge = _vSide == LayoutMath.SideBottom ? visible.Bottom : visible.Y;
        foreach (var (n, band) in _vLinked)
        {
            n.VConfig!.Transform = SourceTransform.FromCanvas(VerticalMath.FollowEdge(band, _vSide, edge), VerticalMath.Width, VerticalMath.Height);
            if (final) ApplyVLayout(n);
        }
        if (final) _vLinked.Clear();
        if (s.VConfig?.Style is { ViewAspect: > 0 } st) st.ViewAspect = visible.W / visible.H; // si pasa a otra forma, sigue como se dejó
        SetVerticalRect(s, visible, final);
    }

    public double VerticalContentAspect(SourceVM s)
    {
        var (w, h) = SourceSize(s);
        return w > 0 && h > 0 ? (double)w / h : 0;
    }

    static bool IsFullCanvas(LayoutRect r) =>
        Math.Abs(r.X) < 1 && Math.Abs(r.Y) < 1 && Math.Abs(r.W - VerticalMath.Width) < 1 && Math.Abs(r.H - VerticalMath.Height) < 1;

    public void PanVertical(SourceVM s, (double X, double Y) start, double dx, double dy, bool final)
    {
        if (s.VConfig == null) return;
        if (s.VConfig.Style is { IsZoomed: true })
        {
            // Acercada: arrastrar mueve el encuadre del zoom (el foco es el centro de lo que se ve).
            var f = GetZoomFrame(s, CanvasKind.Vertical) with { FocusX = start.X, FocusY = start.Y };
            var reg = Region(s);
            PanZoom(s, CanvasKind.Vertical, f, dx / reg.W, dy / reg.H, final);
            return;
        }
        var (w, h) = SourceSize(s);
        var (fx, fy) = VerticalMath.PanFocus(start.X, start.Y, dx, dy, Region(s), w, h);
        s.VConfig.FocusX = fx; s.VConfig.FocusY = fy;
        if (final)
        {
            ApplyVLayout(s);
            Save();
            AppLog.InfoDebounced("vrecorte-" + s.Config.Id, $"Vertical «{s.Config.Name}»: recorte {fx:0.00},{fy:0.00}");
            LayoutChanged?.Invoke();
            return;
        }
        QueueVerticalLive(s);
    }

    /// <summary>«Centrar recorte»: vuelve a enseñar el centro de la fuente.</summary>
    public void CenterVerticalCrop(SourceVM s)
    {
        if (s.VConfig == null) return;
        s.VConfig.FocusX = s.VConfig.FocusY = 0.5;
        if (s.VConfig.Style is { } z) z.FocusX = z.FocusY = 0.5; // y el encuadre del zoom
        ApplyVLayout(s);
        Save();
        LayoutChanged?.Invoke();
    }

    /// <summary>Plantilla del vertical para la escena actual (el punto de recorte de cada fuente se respeta).</summary>
    public void ApplyVerticalTemplate(VerticalTemplate t)
    {
        var sc = SelectedScene;
        if (sc == null) return;
        var (gw, gh) = GameSize(sc);
        sc.Config.Vertical = VerticalMath.Build(t, sc.Config.Sources, sc.Config.Vertical, gw > 0 && gh > 0 ? (double)gw / gh : null);
        foreach (var s in sc.Sources)
        {
            s.VConfig = sc.Config.Vertical.Get(s.Config.Id);
            ApplyVLayout(s);
        }
        Save();
        AppLog.Info($"Vertical de «{sc.Name}»: plantilla {t}");
        LayoutChanged?.Invoke();
    }

    public VerticalTemplate? CurrentVerticalTemplate()
    {
        var sc = SelectedScene;
        if (sc?.Config.Vertical == null) return null;
        return VerticalMath.Match(sc.Config.Vertical, sc.Config.Sources);
    }

    /// <summary>Que se vea o no en el vertical (aparte del horizontal).</summary>
    public void SetVerticalVisible(SourceVM s, bool visible)
    {
        s.InVertical = visible;
    }

    public void SetVerticalFill(SourceVM s, bool fill)
    {
        if (s.VConfig == null || s.VConfig.Fill == fill) return;
        s.VConfig.Fill = fill;
        // Entera: se ve toda la imagen; el acercamiento volvería a cortarla.
        if (!fill && s.VConfig.Style is { IsFramed: true, IsActive: false }) s.VConfig.Style = null;
        ApplyVLayout(s);
        Save();
        LayoutChanged?.Invoke();
    }

    /// <summary>¿Se puede escoger «Llenar» o «Entero»? Con forma (círculo, redondeada…) no: nunca se recorta.</summary>
    public bool VerticalCanFill(SourceVM s) => s.Config.Kind is not (SourceKind.Color or SourceKind.Crop) && s.VConfig is { FrameOf: null } && VStyleOf(s) == null;

    /// <summary>La cámara a la que se le puede pegar esta imagen como marco (null = no aplica).</summary>
    public SourceVM? FrameHost(SourceVM s)
    {
        if (!Overlays.Is(s.Config) || Titles.Is(s.Config) || ChatPanel.Is(s.Config) || InfoBar.Is(s.Config) || s.VConfig == null || SelectedScene is not { } sc) return null;
        var cam = VerticalMath.FindCamera(sc.Config.Sources);
        return cam == null ? null : sc.Sources.FirstOrDefault(x => x.Config == cam && x != s && x.VConfig != null);
    }

    /// <summary>Pega la imagen a la cámara (mismo sitio y tamaño, y se mueve con ella) o la despega.</summary>
    public void ToggleVerticalFrame(SourceVM s)
    {
        if (s.VConfig == null) return;
        if (s.VConfig.FrameOf != null) { s.VConfig.FrameOf = null; ApplyVLayout(s); }
        else if (FrameHost(s) is { } cam)
        {
            s.VConfig.FrameOf = cam.Config.Id;
            s.VConfig.Fill = false;
            ApplyVLayout(cam);
        }
        else return;
        AppLog.Info($"Vertical «{s.Config.Name}»: {(s.VConfig.FrameOf != null ? "pegada a la cámara" : "suelta")}");
        Save();
        LayoutChanged?.Invoke();
    }

    /// <summary>«Pantalla completa» en el vertical: toda la región, llenándola.</summary>
    public void FullVertical(SourceVM s)
    {
        if (s.VConfig == null) return;
        s.VConfig.Transform = null;
        s.VConfig.Fill = VStyleOf(s) == null;
        if (s.VConfig is { Fill: true, Style: { } st }) st.ViewAspect = 0; // llena el lienzo: ya no es la cuadrada
        ApplyVLayout(s);
        Save();
        LayoutChanged?.Invoke();
    }

    public void CenterVertical(SourceVM s)
    {
        var c = LayoutMath.Center(VerticalVisibleRect(s), VerticalMath.Width, VerticalMath.Height);
        SetVerticalRect(s, c, final: true);
    }

    public void SetVerticalStyle(SourceVM s, SourceStyle style, bool final = true)
    {
        if (s.VConfig == null) return;
        var (w, h) = SourceSize(s);
        double was = LayoutMath.ContentAspect(w, h, s.VConfig.Style);
        var before = VerticalVisibleRect(s);
        s.VConfig.Style = style.Normalize();
        double aspect = LayoutMath.ContentAspect(w, h, style);
        // La que llena su región toma la forma de la región: «Cuadrado» es una región cuadrada (también desde pantalla completa).
        bool square = !style.IsCircle && style.IsSquareView;
        if (Math.Abs(was - aspect) > 1e-6 && (s.VConfig.Transform != null || square && Fills(s)))
        {
            var r = square ? LayoutMath.Fit(before, aspect) : LayoutMath.Reshape(before, aspect);
            s.VConfig.Transform = SourceTransform.FromCanvas(r, VerticalMath.Width, VerticalMath.Height);
        }
        ApplyVLayout(s);
        if (final) { Save(); AppLog.InfoDebounced("vestilo-" + s.Config.Id, $"Vertical: estilo de «{s.Config.Name}» {(style.IsActive ? style.Shape : "limpia")}"); }
        LayoutChanged?.Invoke();
    }

    public SourceVM? VerticalHitTest(double x, double y)
    {
        foreach (var s in SelectedScene?.Sources ?? new())
        {
            if (!VerticalShows(s) || GluedToVisible(s)) continue; // el clic en el marco escoge la cámara
            if (VerticalVisibleRect(s).Contains(x, y)) return s;
        }
        return null;
    }

    bool GluedToVisible(SourceVM s) =>
        s.VConfig?.FrameOf is { } id && SelectedScene?.Sources.FirstOrDefault(x => x.Config.Id == id) is { } host && VerticalShows(host);

    public bool VerticalShows(SourceVM s) =>
        s.Config.Visible && s.VItem != null && s.VConfig is { Visible: true } && s.Obs != null && !s.Config.IsAudioOnly;

    public bool VerticalPansCrop(SourceVM s)
    {
        if (!Fills(s)) return false;
        var (w, h) = SourceSize(s);
        if (w <= 0 || h <= 0) return false;
        var r = Region(s);
        var (l, t, rr, b) = VerticalMath.FillCrop(w, h, r.W / r.H, 0.5, 0.5);
        return l + t + rr + b > 0 || s.VConfig?.Style is { IsZoomed: true };
    }

    /// <summary>¿Tiene filtro de estilo en el vertical? (autotest)</summary>
    public bool HasVerticalStyleFilter(SourceVM s) => s.VStyle is { IsAlive: true };

    // ================================================================ el estilo y las plantillas del lienzo activo

    /// <summary>El estilo de la fuente en el lienzo activo.</summary>
    public SourceStyle? ActiveStyle(SourceVM s) => VerticalActive ? s.VConfig?.Style : s.Config.Style;

    public void SetActiveStyle(SourceVM s, SourceStyle style, bool final)
    {
        if (VerticalActive) SetVerticalStyle(s, style, final);
        else SetStyle(s, style, final);
    }

    // ================================================================ transmisión vertical

    VerticalLiveState _vState = VerticalLiveState.Off;
    public VerticalLiveState VerticalState
    {
        get => _vState;
        private set { if (Set(ref _vState, value)) { Raise(nameof(VerticalStatusText)); Raise(nameof(VerticalIsLive)); Raise(nameof(VerticalCanRetry)); } }
    }

    /// <summary>El punto EN VIVO de cada vista previa.</summary>
    public bool HorizontalIsLive => IsLive && Format.HasHorizontal();
    public bool VerticalIsLive => Format == OutputFormat.Vertical ? IsLive : VerticalState == VerticalLiveState.Live;
    public bool VerticalCanRetry => Format == OutputFormat.Both && IsLive
        && (VerticalState == VerticalLiveState.Failed || VerticalState == VerticalLiveState.Off && Recording.StreamsVertical(Settings, Format));
    /// <summary>Al destino del vertical le falta la clave, el canal o el servidor: se dice antes de salir, no «LISTO».</summary>
    public bool VerticalNotSetUp => Recording.StreamsVertical(Settings, Format) && BuildVerticalRequest(out _) == null;

    public string VerticalStatusText => Format == OutputFormat.Vertical ? StatusText
        : Recording.VerticalRecordsOnly(Settings) ? (_recV?.FilePath != null ? L.T(_recV.Paused ? "s.rec.pausa" : "s.v.grabando") : L.T("s.v.sintransmitir"))
        : !Settings.VerticalEnabled ? L.T("s.multi.apagado").ToUpperInvariant()
        : VerticalState switch
    {
        VerticalLiveState.Connecting => L.T("s.estado.conectando"),
        VerticalLiveState.Live => L.T("s.estado.envivo"),
        VerticalLiveState.Reconnecting => L.T("s.estado.reconectando"),
        VerticalLiveState.Failed => L.T("s.v.estado.fallo"),
        _ => L.T(VerticalNotSetUp ? "s.v.estado.falta" : "s.estado.listo"),
    };

    string _vKbpsText = "0";
    public string VerticalKbpsText { get => _vKbpsText; private set => Set(ref _vKbpsText, value); }
    string _vDroppedText = "0";
    public string VerticalDroppedText { get => _vDroppedText; private set => Set(ref _vDroppedText, value); }
    string _vEncoderText = "";
    public string VerticalEncoderText { get => _vEncoderText; private set => Set(ref _vEncoderText, value); }
    ulong _vLastBytes;
    double _vLastBytesAt;

    public string VerticalPlatformText => VerticalDestinations.Get(Settings.VerticalPlatform).Id switch
    {
        VerticalDestinations.Custom => L.T("s.destino.personalizado"),
        VerticalDestinations.Record => L.T("s.destino.grabar.corto"),
        _ => VerticalDestinations.Get(Settings.VerticalPlatform).Name,
    };
    public string VerticalDestinationShort => Recording.VerticalRecordsOnly(Settings) ? RecordFolderPath : VerticalDestinations.ShortText(Settings);
    public string VerticalDestinationText { get { var (s, c) = VerticalDestinations.Resolve(Settings); return StreamTarget.Describe(s, c); } }
    public string VerticalCanvasText => $"{VerticalMath.Width}×{VerticalMath.Height}  ·  {Settings.Fps} fps  ·  {Settings.VerticalBitrateKbps} kbps";

    /// <summary>Totales de la última transmisión vertical (autotest).</summary>
    public StreamTotals? LastVerticalTotals { get; private set; }

    void RaiseVerticalTexts()
    {
        Raise(nameof(VerticalPlatformText)); Raise(nameof(VerticalDestinationShort)); Raise(nameof(VerticalDestinationText));
        Raise(nameof(VerticalCanvasText)); Raise(nameof(VerticalStatusText)); Raise(nameof(VerticalIsLive)); Raise(nameof(HorizontalIsLive));
        Raise(nameof(VerticalCanRetry)); Raise(nameof(VerticalOn)); Raise(nameof(VerticalHasSwitch));
    }

    /// <summary>La clave del destino vertical. Corillo: la misma del canal. Nunca la de otro destino.</summary>
    string VerticalKey()
    {
        var d = VerticalDestinations.Get(Settings.VerticalPlatform);
        if (d.Id == VerticalDestinations.Corillo && KeyOverride != null) return KeyOverride;
        if (VerticalKeyOverride != null) return VerticalKeyOverride;
        return OperatingSystem.IsWindows() ? SecretProtector.Unprotect(Settings.GetVerticalProtectedKey()) : "";
    }

    /// <summary>Para el autotest (probar un destino roto sin tocar lo guardado).</summary>
    public string? VerticalKeyOverride { get; set; }
    public string? VerticalServerOverride { get; set; }

    /// <summary>Arma la salida del vertical, o dice qué falta (null + mensaje).</summary>
    StreamRequest? BuildVerticalRequest(out string? error)
    {
        error = null;
        var d = VerticalDestinations.Get(Settings.VerticalPlatform);
        var (server, channel) = VerticalDestinations.Resolve(Settings);
        if (VerticalServerOverride != null) server = VerticalServerOverride;
        string name = d.Id == VerticalDestinations.Custom ? L.T("s.destino.personalizado") : d.Name;
        if (!StreamTarget.IsValidServer(server)) { error = L.F("s.v.error.servidor", name); return null; }
        string key = VerticalKey();
        if (d.Id == VerticalDestinations.Corillo && (string.IsNullOrWhiteSpace(channel) || string.IsNullOrWhiteSpace(key))) { error = L.T("s.v.error.corillo"); return null; }
        if (string.IsNullOrWhiteSpace(key) && d.NeedsKey) { error = L.F("s.v.error.clave", name); return null; }
        AppLog.Redactor.AddSecret(key);
        var (srv, streamKey) = StreamTarget.Build(server, channel, key);
        return new StreamRequest
        {
            Server = srv,
            StreamKey = streamKey,
            VideoBitrateKbps = Settings.VerticalBitrateKbps,
            AudioBitrateKbps = Settings.AudioBitrateKbps,
            EncoderPreference = Settings.Encoder,
            Reconnect = Settings.Reconnect,
            ReconnectRetries = Settings.ReconnectRetries,
            ReconnectDelaySec = Settings.ReconnectDelaySec,
            X264Preset = Options.X264Preset ?? "veryfast",
            Canvas = _vCanvas,
            Tag = "-v",
            ForceEncoderId = TestForceVerticalEncoderId,
        };
    }

    /// <summary>Arranca la salida vertical junto al horizontal. Si falla, el horizontal sigue.</summary>
    async Task StartVerticalAlongsideAsync(StreamRequest req)
    {
        if (Engine == null) return;
        _vStream ??= new ObsStream(Engine);
        while (_vStream.Events.TryDequeue(out _)) { }
        VerticalState = VerticalLiveState.Connecting;
        AddActivity(L.F("s.v.act.conectando", VerticalDestinationText), "info");
        AppLog.Info($"Vertical: saliendo a {VerticalDestinationText}");
        var stream = _vStream;
        bool ok = await Task.Run(() => stream.Start(req));
        if (!ok && stream.Cancelled) { AppLog.Info("Vertical: se paró antes de conectar"); return; }
        if (!ok)
        {
            VerticalState = VerticalLiveState.Failed;
            string msg = L.F("s.v.error.nosalio", stream.LastError ?? "?");
            AddActivity(msg, "error");
            AppLog.Error($"Vertical: no arrancó ({stream.LastError}); el horizontal sigue");
            return;
        }
        _verticalReq = req;
        VerticalEncoderText = EncoderChoice.Friendly(stream.EncoderId);
        CheckFallback(stream, req);
        _vLastBytes = 0;
        _vLastBytesAt = _clock.Elapsed.TotalSeconds;
        LastVerticalTotals = null;
    }

    /// <summary>«Reintentar» el vertical (después de que se cayó) sin tocar el horizontal.</summary>
    public async Task RetryVerticalAsync()
    {
        if (!VerticalCanRetry) return;
        var req = BuildVerticalRequest(out var error);
        if (req == null) { Banner = error; AddActivity(error!, "warn"); return; }
        Banner = null;
        await StartVerticalAlongsideAsync(req);
    }

    /// <summary>Para solo el vertical (el horizontal sigue). Para el autotest y si el vertical se cae.</summary>
    public async Task StopVerticalAsync(string? reason = null)
    {
        var stream = _vStream;
        if (stream == null) return;
        var stats = await Task.Run(stream.GetStats);
        await Task.Run(stream.Stop);
        LastVerticalTotals = new StreamTotals(stats.TotalBytes, stats.TotalFrames, stats.DroppedFrames, TimeSpan.Zero, stream.EncoderId);
        VerticalState = reason == null ? VerticalLiveState.Off : VerticalLiveState.Failed;
        VerticalKbpsText = "0";
        ForgetQuality(vertical: true);
        AppLog.Info($"Vertical terminado{(reason == null ? "" : $" ({reason})")}: {stats.TotalBytes} bytes, {stats.TotalFrames} cuadros, {stats.DroppedFrames} perdidos");
    }

    /// <summary>Cada segundo, con la salida vertical aparte prendida.</summary>
    async Task TickVerticalAsync(double now)
    {
        var stream = _vStream;
        if (stream == null || VerticalState is VerticalLiveState.Off or VerticalLiveState.Failed) return;
        while (stream.Events.TryDequeue(out var ev))
        {
            AppLog.Info($"Salida vertical: {ev.Kind} (código {ev.Code})");
            switch (ev.Kind)
            {
                case StreamEventKind.Started:
                    if (VerticalState != VerticalLiveState.Live) AddActivity(L.F("s.v.act.envivo", VerticalDestinationText), "live");
                    VerticalState = VerticalLiveState.Live;
                    break;
                case StreamEventKind.Reconnecting:
                    VerticalState = VerticalLiveState.Reconnecting;
                    AddActivity(L.T("s.v.act.reconectando"), "warn");
                    break;
                case StreamEventKind.Reconnected:
                    VerticalState = VerticalLiveState.Live;
                    AddActivity(L.T("s.v.act.reconectado"), "ok");
                    break;
                case StreamEventKind.Stopped:
                    // El codificador de la tarjeta falló en vivo: el vertical sigue con x264 (el horizontal ni se entera).
                    if (await TryRescueVerticalAsync(ev, stream)) return;
                    if (await TryCorilloRtmpFallbackVerticalAsync(ev, stream)) return;
                    string why = StreamEvent.DescribeStopCode(ev.Code);
                    string? detail = stream.ReadLastError();
                    AddActivity(L.F("s.v.error.caida", why) + (string.IsNullOrEmpty(detail) ? "" : $" ({detail})"), "error");
                    await StopVerticalAsync(why);
                    return;
            }
        }
        var s = await Task.Run(stream.GetStats);
        if (s.Active && VerticalState == VerticalLiveState.Connecting && s.TotalBytes > 0)
        {
            VerticalState = VerticalLiveState.Live;
            AddActivity(L.F("s.v.act.envivo", VerticalDestinationText), "live");
        }
        double dt = Math.Max(0.2, now - _vLastBytesAt);
        double kbps = s.TotalBytes >= _vLastBytes ? (s.TotalBytes - _vLastBytes) * 8 / 1000.0 / dt : 0;
        _vLastBytes = s.TotalBytes; _vLastBytesAt = now;
        if (VerticalState == VerticalLiveState.Live) VerticalKbpsText = $"{kbps:0}";
        VerticalDroppedText = $"{s.DroppedFrames}";
        NoteSignal(stream, VerticalDestinationText, s, now);
        await AdaptQualityAsync(stream, s, now, vertical: true);
        VerticalSample?.Invoke(kbps);
    }

    public event Action<double>? VerticalSample;

    /// <summary>Estadísticas de la salida vertical (autotest).</summary>
    public StreamStats VerticalStats() => _vStream?.GetStats() ?? default;
    public string? VerticalEncoderId => _vStream?.EncoderId;
}

/// <summary>El lienzo vertical para la vista previa.</summary>
sealed class VerticalEditor : ICanvasEditor
{
    readonly StudioViewModel _vm;
    public VerticalEditor(StudioViewModel vm) { _vm = vm; }
    public CanvasKind Kind => CanvasKind.Vertical;
    public (int W, int H) CanvasSize => (VerticalMath.Width, VerticalMath.Height);
    public LayoutRect VisibleRect(SourceVM s) => _vm.VerticalVisibleRect(s);
    public SourceVM? HitTest(double x, double y) => _vm.VerticalHitTest(x, y);
    public void SetVisibleRect(SourceVM s, LayoutRect visible, bool stretch, bool final) => _vm.SetVerticalRect(s, visible, final);
    public bool IsCircle(SourceVM s) => s.VConfig?.Style is { IsActive: true, IsCircle: true };
    public bool IsStretch(SourceVM s) => false;
    public bool PansCrop(SourceVM s) => _vm.VerticalPansCrop(s);
    public void Pan(SourceVM s, (double X, double Y) startFocus, double dx, double dy, bool final) => _vm.PanVertical(s, startFocus, dx, dy, final);
    public (double X, double Y) Focus(SourceVM s) => s.VConfig?.Style is { IsZoomed: true }
        ? (_vm.GetZoomFrame(s, CanvasKind.Vertical).FocusX, _vm.GetZoomFrame(s, CanvasKind.Vertical).FocusY)
        : (s.VConfig?.FocusX ?? 0.5, s.VConfig?.FocusY ?? 0.5);
    public bool Shows(SourceVM s) => _vm.VerticalShows(s);
    public bool ResizesSides(SourceVM s) => _vm.VerticalResizesSides(s);
    public (double Min, double Max) BeginSide(SourceVM s, int side, bool link) => _vm.BeginVerticalSide(s, side, link);
    public void SetSideRect(SourceVM s, LayoutRect visible, bool final) => _vm.SetVerticalSide(s, visible, final);
    public bool GrabsEdges(SourceVM s) => true;
    public double SideSnapAspect(SourceVM s) => _vm.VerticalContentAspect(s);
}
