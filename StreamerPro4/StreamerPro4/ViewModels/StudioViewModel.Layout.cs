using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Posición, tamaño y estilo de las fuentes en el lienzo. Lo guardado (Transform) es la caja donde va la fuente; lo que
/// se ve es la fuente encajada en esa caja sin deformar (o estirada, con Shift). Sin Transform ni estilo, la fuente va a
/// pantalla completa igual que siempre (FitToCanvas), sin un paso de más.
/// </summary>
public sealed partial class StudioViewModel
{
    /// <summary>Filtros de estilo (forma, sombra, borde) por Id de fuente. Solo existen mientras el estilo esté prendido.</summary>
    readonly Dictionary<string, ObsFilter> _style = new();
    /// <summary>Tamaño de la fuente con el que se acomodó por última vez (si cambia, p. ej. la cámara arranca, se reacomoda).</summary>
    readonly Dictionary<string, (int W, int H)> _laidOutSize = new();

    /// <summary>
    /// Tamaño propio de la fuente (sin el margen del filtro de estilo). 0×0 si todavía no ha dado imagen. Si la dio y se
    /// apagó, el último: acomodarla con 0×0 la dejaba de otro tamaño al volver, hasta la próxima revisión.
    /// </summary>
    static (int W, int H) SourceSize(SourceVM s)
    {
        if (s.Obs == null) return (0, 0);
        int w = s.Obs.BaseWidth, h = s.Obs.BaseHeight;
        if (w > 0 && h > 0) s.KnownSize = (w, h);
        return s.KnownSize;
    }

    int _settle;

    /// <summary>
    /// Al entrar a una escena, 5 s mirando cada 100 ms (no cada segundo): lo que empieza a dar imagen, o vuelve con otra
    /// medida, se acomoda enseguida. Solo mide las fuentes de esa escena; si nada cambió no toca nada.
    /// </summary>
    async void SettleSizes()
    {
        int turn = ++_settle;
        long last = long.MinValue;
        try
        {
            for (int i = 0; i < 50; i++)
            {
                await Task.Delay(100);
                if (Engine == null || turn != _settle || SelectedScene is not { } scene) return; // otra escena, o se está cerrando
                long sizes = 17;
                foreach (var s in scene.Sources)
                    if (IsVisual(s.Config)) { var (w, h) = SourceSize(s); sizes = unchecked((sizes * 31 + w) * 31 + h); }
                if (sizes == last) continue;
                last = sizes;
                RelayoutChanged();
                RelayoutVerticalChanged();
            }
        }
        catch (Exception ex) { AppLog.Error("acomodar al entrar a la escena", ex); }
    }

    static bool IsVisual(SourceConfig c) => !c.IsAudioOnly;

    /// <summary>Lo que se ve de la fuente en el lienzo (píxeles): para los tiradores y para pegar.</summary>
    public LayoutRect VisibleRect(SourceVM s)
    {
        var (cw, ch) = ObsEngine.Canvas;
        var (w, h) = SourceSize(s);
        bool circle = s.Config.Style?.IsCircle == true;
        double aspect = LayoutMath.ContentAspect(w, h, s.Config.Style);
        var box = s.Config.Transform?.ToCanvas(cw, ch) ?? new LayoutRect(0, 0, cw, ch);
        return LayoutMath.Visible(box, aspect, s.Config.Transform?.Stretch == true && !circle);
    }

    /// <summary>Acomoda la fuente en libobs según lo guardado (caja, recorte de «Limpia» y filtro de estilo).</summary>
    void ApplyLayout(SourceVM s)
    {
        if (Engine == null || s.Obs == null || s.Item == null || !IsVisual(s.Config)) return;
        var (cw, ch) = ObsEngine.Canvas;
        var size = SourceSize(s);
        _laidOutSize[s.Config.Id] = size;
        if (s.Parked)
        {
            RemoveStyle(s.Config.Id); // no se ve: que tampoco gaste
            s.Item.SetBox(-64, -64, 16, 16, stretch: false);
            return;
        }
        var style = s.Config.Style is { IsActive: true } st ? st : null;
        // «Limpia» acercada o recortada: el recorte del elemento (sin filtro). Con forma, va en el filtro: sin recorte.
        var crop = CleanCrop(s.Config.Style, style, size);
        if (s.Config.Transform == null && style == null)
        {
            RemoveStyle(s.Config.Id);
            SetCropIfNeeded(s, crop);
            s.Item.FitToCanvas(); // como siempre
            return;
        }
        var visible = VisibleRect(s);
        bool stretch = s.Config.Transform?.Stretch == true && style?.IsCircle != true;
        var box = LayoutMath.BoundsFor(visible, style == null ? 0 : LayoutMath.StylePadCanvas(style, visible, size.W, size.H));
        if (style != null) ApplyStyle(s, style, box, cw, ch);
        else RemoveStyle(s.Config.Id);
        SetCropIfNeeded(s, crop);
        s.Item.SetBox(box.X, box.Y, box.W, box.H, stretch);
    }

    /// <summary>El recorte de «Limpia» (sin forma, y acercada o recortada por los lados); si no, nada.</summary>
    static (int L, int T, int R, int B) CleanCrop(SourceStyle? st, SourceStyle? active, (int W, int H) size) =>
        active == null && st is { IsFramed: true } && size.W > 0 && size.H > 0 && ZoomMath.View(size.W, size.H, st) is var (vw, vh)
            ? ZoomMath.CropOf(size.W, size.H, vw, vh, st.Zoom, st.FocusX, st.FocusY) : (0, 0, 0, 0);

    /// <summary>Recortes puestos por el zoom (para no llamar al motor si nunca hubo recorte).</summary>
    readonly HashSet<string> _cropped = new();

    void SetCropIfNeeded(SourceVM s, (int L, int T, int R, int B) crop, bool live = false)
    {
        bool any = crop.L + crop.T + crop.R + crop.B > 0;
        if (!any && !_cropped.Contains(s.Config.Id)) return; // nunca se recortó: nada que quitar (ni una llamada de más)
        if (any) _cropped.Add(s.Config.Id); else _cropped.Remove(s.Config.Id);
        if (live) _ = s.Item!.SetCropAsync(crop.L, crop.T, crop.R, crop.B);
        else s.Item!.SetCrop(crop.L, crop.T, crop.R, crop.B);
    }

    /// <summary>Lo que dibuja el filtro: forma, sombra, borde (grosor ya en píxeles del lienzo), caja y zoom.</summary>
    static StyleLook MakeLook(SourceStyle st, LayoutRect box, double borderPx)
    {
        SourceStyle.TryParseColor(st.BorderColor, out byte r, out byte g, out byte b);
        return new StyleLook(st.IsCircle, st.Radius, st.Shadow, st.Softness, st.Border, borderPx, r, g, b, box.W, box.H, st.PadFraction,
            st.Zoom, st.FocusX, st.FocusY, st.IsAnimated ? MakeMotion(st) : null, st.ViewAspect);
    }

    static BorderMotion MakeMotion(SourceStyle st)
    {
        static (byte, byte, byte) C(string hex) { SourceStyle.TryParseColor(hex, out byte r, out byte g, out byte b); return (r, g, b); }
        var (a, b, c) = st.AnimPalette();
        return new BorderMotion(Array.IndexOf(BorderAnims.All, st.BorderAnim), st.AnimSpeed, st.GlowFraction, 0.55 + 0.4 * st.AnimGlow, C(a), C(b), C(c));
    }

    void ApplyStyle(SourceVM s, SourceStyle st, LayoutRect box, int canvasW, int canvasH)
    {
        // El grosor se guarda pensando en un lienzo de 1080 de alto: en 720p sale proporcional.
        var look = MakeLook(st, box, st.BorderWidth * canvasH / 1080.0);
        if (_style.TryGetValue(s.Config.Id, out var f) && f.IsAlive) { ObsStyleFilter.Set(f, look); return; }
        f = ObsStyleFilter.Add(Engine!, s.Obs!, look);
        if (f == null)
        {
            AppLog.Warn($"No se pudo poner el estilo en «{s.Config.Name}» (filtro {ObsStyleFilter.TypeId} {(ObsStyleFilter.IsRegistered ? "registrado" : "sin registrar")})");
            return;
        }
        _style[s.Config.Id] = f;
        AppLog.Info($"Estilo en «{s.Config.Name}»: {st.Shape}, sombra {(st.Shadow ? "sí" : "no")}, borde {(st.Border ? $"{st.BorderWidth:0} px {st.BorderColor}, animación {st.BorderAnim}" : "no")}");
    }

    void RemoveStyle(string id)
    {
        if (_style.Remove(id, out var f)) f.Remove();
    }

    /// <summary>Cada segundo: si una fuente con caja o estilo cambió de tamaño (la cámara arrancó, otra resolución), se reacomoda.</summary>
    void RelayoutChanged()
    {
        foreach (var sc in Scenes)
            foreach (var s in sc.Sources)
            {
                if (s.Config.Transform == null && s.Config.Style?.IsActive != true && s.Config.Style?.IsFramed != true) continue;
                if (s.Obs == null || s.Item == null) continue;
                var size = SourceSize(s);
                if (!_laidOutSize.TryGetValue(s.Config.Id, out var last) || last != size) ApplyLayout(s);
            }
    }

    /// <summary>El lienzo cambió de tamaño: todo se reacomoda (lo guardado está en fracciones del lienzo).</summary>
    void RelayoutAll()
    {
        foreach (var sc in Scenes)
            foreach (var s in sc.Sources) ApplyLayout(s);
    }

    // ================================================================ lo que hace la interfaz

    /// <summary>Se avisa cuando cambia la posición, el tamaño o el estilo de la fuente escogida (para los botones).</summary>
    public event Action? LayoutChanged;
    internal void NotifyLayout() => LayoutChanged?.Invoke();

    /// <summary>
    /// Pone en libobs dónde se ve la fuente. El audio es uno solo para los dos formatos y sale de la escena horizontal: si
    /// una fuente con sonido queda solo en el vertical, en el horizontal sigue puesta pero fuera del cuadro; escondida,
    /// libobs la callaría en los dos.
    /// </summary>
    internal void ApplyShown(SourceVM s)
    {
        bool park = Format == OutputFormat.Both && !s.InHorizontal && s.InVertical && s.CanHorizontal && s.Obs?.HasAudio == true;
        if (park != s.Parked) { s.Parked = park; ApplyLayout(s); }
        s.Item?.SetVisible(s.InHorizontal || park);
        s.VItem?.SetVisible(s.InVertical);
    }

    /// <summary>
    /// Mueve o cambia el tamaño de una fuente a <paramref name="visible"/> (lo que se ve, píxeles del lienzo).
    /// <paramref name="final"/> = se soltó el ratón: se guarda y se anota. Mientras se arrastra no se espera al motor
    /// (cada movimiento pisa al anterior) y no se escribe el disco.
    /// </summary>
    public void SetVisibleRect(SourceVM s, LayoutRect visible, bool stretch, bool final)
    {
        if (Engine == null) return;
        var (cw, ch) = ObsEngine.Canvas;
        s.Config.Transform = SourceTransform.FromCanvas(visible, cw, ch, stretch);
        if (final)
        {
            ApplyLayout(s);
            Save();
            AppLog.InfoDebounced("mover-" + s.Config.Id, $"Fuente «{s.Config.Name}»: {visible.X:0},{visible.Y:0} {visible.W:0}×{visible.H:0}{(stretch ? " (libre)" : "")}");
            LayoutChanged?.Invoke();
            return;
        }
        QueueLiveLayout(s);
    }

    SourceVM? _livePending;
    bool _liveBusy;

    /// <summary>Al arrastrar: un solo cambio en vuelo hacia el motor; el último gana (nada se encola de más).</summary>
    async void QueueLiveLayout(SourceVM s)
    {
        _livePending = s;
        if (_liveBusy) return;
        _liveBusy = true;
        try
        {
            while (_livePending is { } p)
            {
                _livePending = null;
                if (p.Item == null || p.Obs == null) continue;
                var (cw, ch) = ObsEngine.Canvas;
                var style = p.Config.Style is { IsActive: true } st ? st : null;
                var visible = VisibleRect(p);
                var (sw, sh) = SourceSize(p);
                var box = LayoutMath.BoundsFor(visible, style == null ? 0 : LayoutMath.StylePadCanvas(style, visible, sw, sh));
                if (style != null && _style.TryGetValue(p.Config.Id, out var f))
                    ObsStyleFilter.Set(f, MakeLook(style, box, style.BorderWidth * ch / 1080.0));
                bool stretch = p.Config.Transform?.Stretch == true && style?.IsCircle != true;
                var crop = CleanCrop(p.Config.Style, style, (sw, sh));
                if (crop == default && !_cropped.Contains(p.Config.Id)) await p.Item.SetBoxAsync(box.X, box.Y, box.W, box.H, stretch);
                else
                {
                    if (crop == default) _cropped.Remove(p.Config.Id); else _cropped.Add(p.Config.Id);
                    await p.Item.SetBoxAsync(box.X, box.Y, box.W, box.H, stretch, crop);
                }
            }
        }
        catch (Exception ex) { AppLog.Warn("Mover fuente: " + ex.Message); }
        finally { _liveBusy = false; }
    }

    /// <summary>«Pantalla completa»: como siempre, ajustada al lienzo sin deformar.</summary>
    public void FullScreen(SourceVM s)
    {
        s.Config.Transform = null;
        ApplyLayout(s);
        Save();
        AppLog.Info($"Fuente «{s.Config.Name}»: pantalla completa");
        LayoutChanged?.Invoke();
    }

    /// <summary>«Centrar»: el mismo tamaño, en el medio del lienzo.</summary>
    public void CenterSource(SourceVM s)
    {
        var (cw, ch) = ObsEngine.Canvas;
        var c = LayoutMath.Center(VisibleRect(s), cw, ch);
        SetVisibleRect(s, c, s.Config.Transform?.Stretch == true, final: true);
    }

    /// <summary>Plantillas de un clic: las cuatro esquinas (25 % del ancho, con margen) o pantalla completa.</summary>
    public void ApplyTemplate(SourceVM s, LayoutTemplate t)
    {
        if (t == LayoutTemplate.Full) { FullScreen(s); return; }
        var (cw, ch) = ObsEngine.Canvas;
        var (w, h) = SourceSize(s);
        var r = LayoutMath.Template(t, cw, ch, LayoutMath.ContentAspect(w, h, s.Config.Style), LayoutMath.Compact(s.Config.Style))!.Value;
        SetVisibleRect(s, r, false, final: true);
    }

    /// <summary>Qué plantilla tiene ahora (para marcar el botón).</summary>
    public LayoutTemplate? CurrentTemplate(SourceVM s)
    {
        if (s.Config.Transform == null) return LayoutTemplate.Full;
        var (cw, ch) = ObsEngine.Canvas;
        var (w, h) = SourceSize(s);
        return LayoutMath.MatchTemplate(VisibleRect(s), cw, ch, LayoutMath.ContentAspect(w, h, s.Config.Style), LayoutMath.Compact(s.Config.Style));
    }

    /// <summary>
    /// Cambia el estilo (forma, sombra, borde). Al pasar a círculo o a cuadrado, o salir de ellos, la caja se ajusta a la nueva forma
    /// con el mismo centro y alto, para que no brinque. <paramref name="final"/> = guardar (los deslizadores guardan al soltar).
    /// </summary>
    public void SetStyle(SourceVM s, SourceStyle style, bool final = true)
    {
        var (w, h) = SourceSize(s);
        double was = LayoutMath.ContentAspect(w, h, s.Config.Style);
        var before = VisibleRect(s);
        var corner = CurrentTemplate(s);
        s.Config.Style = style.Normalize();
        double aspect = LayoutMath.ContentAspect(w, h, s.Config.Style);
        if (Math.Abs(was - aspect) > 1e-6 && s.Config.Transform != null)
        {
            var (cw, ch) = ObsEngine.Canvas;
            // En una esquina de plantilla se queda en esa esquina (con el tamaño de plantilla de la forma nueva);
            // si no, mismo centro y mismo alto, para que no brinque.
            var r = corner is { } c && c != LayoutTemplate.Full
                ? LayoutMath.Template(c, cw, ch, aspect, LayoutMath.Compact(s.Config.Style))!.Value
                : LayoutMath.Reshape(before, aspect);
            s.Config.Transform = SourceTransform.FromCanvas(r, cw, ch);
        }
        ApplyLayout(s);
        if (final)
        {
            Save();
            AppLog.InfoDebounced("estilo-" + s.Config.Id, $"Estilo de «{s.Config.Name}»: {(style.IsActive ? $"{style.Shape}, radio {style.Radius:0.00}, sombra {(style.Shadow ? $"sí ({style.Softness:0.00})" : "no")}, borde {(style.Border ? $"{style.BorderWidth:0} px {style.BorderColor}, animación {style.BorderAnim}" : "no")}" : "limpia")}");
        }
        LayoutChanged?.Invoke();
    }

    // ================================================================ recortar por los lados

    /// <summary>¿Tiene tiradores en los lados? El círculo no (es siempre redondo) y sin imagen no se sabe qué recortar.</summary>
    public bool ResizesSides(SourceVM s) => s.Config.Style?.IsCircle != true && SourceSize(s) is { W: > 0, H: > 0 };

    (LayoutRect Window, LayoutRect Rect) _sideStart;

    /// <summary>Empieza a arrastrar un lado: hasta dónde puede llegar (no hay más imagen que enseñar).</summary>
    public (double Min, double Max) BeginSide(SourceVM s, int side)
    {
        var f = GetZoomFrame(s, CanvasKind.Horizontal);
        _sideStart = (f.Window, VisibleRect(s));
        return f.Valid ? ZoomMath.SideLimits(f.SourceW, f.SourceH, f.Window, _sideStart.Rect, side) : (0, -1);
    }

    /// <summary>Recorta por un lado: la imagen no se mueve ni se deforma; solo cambia cuánto se ve.</summary>
    public void SetSideRect(SourceVM s, LayoutRect visible, bool final)
    {
        var (sw, sh) = SourceSize(s);
        if (Engine == null || sw <= 0 || sh <= 0 || _sideStart.Window.W <= 0) return;
        PutWindow(s, ZoomMath.CropTo(sw, sh, _sideStart.Window, _sideStart.Rect, visible), sw, sh);
        SetVisibleRect(s, visible, s.Config.Transform?.Stretch == true, final);
        if (final) AppLog.InfoDebounced("recorte-" + s.Config.Id, $"Recorte de «{s.Config.Name}»: proporción {s.Config.Style!.ViewAspect:0.00}, {s.Config.Style.Zoom * 100:0} %");
    }

    static void PutWindow(SourceVM s, LayoutRect window, int sw, int sh)
    {
        var st = s.Config.Style ?? SourceStyle.Preset(SourceStyle.PresetClean);
        (st.ViewAspect, st.Zoom, st.FocusX, st.FocusY) = ZoomMath.FromWindow(sw, sh, window);
        s.Config.Style = st.Normalize();
    }

    /// <summary>
    /// ¿Se está viendo menos que la imagen entera en el lienzo activo? Recortar a lo ancho y a lo alto por igual queda guardado
    /// solo como acercamiento, así que también cuenta.
    /// </summary>
    public bool CanUncrop(SourceVM s) => ActiveStyle(s) is { IsCircle: false, IsFramed: true } && !(VerticalActive && Fills(s));

    /// <summary>«Quitar recorte»: vuelve la imagen entera; lo que ya se veía se queda en su sitio y de su tamaño.</summary>
    public void Uncrop(SourceVM s)
    {
        if (Engine == null || !CanUncrop(s)) return;
        var f = ActiveZoomFrame(s);
        if (VerticalActive || !f.Valid)
        {
            var st = ActiveStyle(s)!.Clone();
            (st.ViewAspect, st.Zoom, st.FocusX, st.FocusY) = (0, 1, 0.5, 0.5);
            var all = f.Valid ? ZoomMath.Whole(f.SourceW, f.SourceH, f.Window, VerticalVisibleRect(s)) : default;
            SetActiveStyle(s, st, final: true);
            // En el vertical, donde estaba solo si cabe; si no, entera dentro del mismo cuadro.
            if (VerticalActive && all.W > 0 && all.X > -1 && all.Y > -1 && all.Right < VerticalMath.Width + 1 && all.Bottom < VerticalMath.Height + 1)
                SetVerticalRect(s, all, final: true);
            return;
        }
        var whole = ZoomMath.Whole(f.SourceW, f.SourceH, f.Window, VisibleRect(s));
        PutWindow(s, new LayoutRect(0, 0, f.SourceW, f.SourceH), (int)f.SourceW, (int)f.SourceH);
        if (s.Config.Transform == null) FullScreen(s);
        else SetVisibleRect(s, whole, s.Config.Transform.Stretch, final: true);
    }

    /// <summary>La fuente de imagen que está encima en ese punto del lienzo (la de más arriba en la lista), o null.</summary>
    public SourceVM? HitTest(double x, double y)
    {
        foreach (var s in SelectedScene?.Sources ?? new())
        {
            if (!s.InHorizontal || s.Obs == null || !IsVisual(s.Config)) continue;
            if (s.Obs.BaseWidth <= 0 || s.Obs.BaseHeight <= 0) continue; // ahora mismo no tiene imagen
            if (VisibleRect(s).Contains(x, y)) return s;
        }
        return null;
    }

    /// <summary>¿Tiene filtro de estilo puesto? (autotest)</summary>
    public bool HasStyleFilter(string id) => _style.TryGetValue(id, out var f) && f.IsAlive;

    void ReleaseStyles()
    {
        _cropped.Clear();
        foreach (var f in _style.Values) f.Dispose();
        _style.Clear();
    }
}
