using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Cómo está acercada una fuente en un lienzo. Todo en píxeles de la fuente: la vista es lo que la forma enseña a 1×
/// (la fuente entera, el cuadrado del centro en el círculo o la franja del vertical); el foco ya está metido en la fuente.
/// </summary>
public readonly record struct ZoomFrame(double SourceW, double SourceH, double ViewW, double ViewH, double Zoom, double FocusX, double FocusY)
{
    public bool Valid => SourceW > 0 && SourceH > 0 && ViewW > 0 && ViewH > 0;
    /// <summary>Lo que se ve (píxeles de la fuente).</summary>
    public LayoutRect Window => ZoomMath.Window(SourceW, SourceH, ViewW, ViewH, Zoom, FocusX, FocusY);
}

/// <summary>
/// Acercar y encuadrar dentro de la forma («Acercar» y «Encuadre» en el panel Estilo; rueda y Alt + arrastrar en la vista
/// previa). Se guarda en el estilo de cada lienzo (Zoom, FocusX, FocusY): el horizontal y el vertical van por su lado.
/// «Limpia» se acerca con el recorte del elemento (gratis, sin filtro); con forma, en el mismo paso del filtro de estilo.
/// </summary>
public sealed partial class StudioViewModel
{
    /// <summary>Cambió el zoom o el encuadre de una fuente (para el panel).</summary>
    public event Action<SourceVM>? ZoomChanged;

    SourceStyle? StyleOn(SourceVM s, CanvasKind k) => k == CanvasKind.Vertical ? s.VConfig?.Style : s.Config.Style;

    /// <summary>El zoom y el encuadre de la fuente en ese lienzo, con la vista que enseña su forma.</summary>
    public ZoomFrame GetZoomFrame(SourceVM s, CanvasKind k)
    {
        var (w, h) = SourceSize(s);
        var st = StyleOn(s, k);
        double zoom = st?.Zoom ?? 1, fx = st?.FocusX ?? 0.5, fy = st?.FocusY ?? 0.5;
        if (w <= 0 || h <= 0) return new ZoomFrame(w, h, 0, 0, zoom, fx, fy);
        double m = Math.Min(w, h);
        double vw = w, vh = h;
        if (k == CanvasKind.Vertical)
        {
            var vst = VStyleOf(s);
            if (vst != null) { if (vst.IsCircle) vw = vh = m; }
            else if (s.VConfig is { Fill: true })
            {
                (vw, vh) = FillView((w, h), Region(s));
                if (st?.IsZoomed != true)
                {
                    // A 1× manda el punto de recorte del vertical: el foco es el centro de lo que enseña.
                    var (l, t, _, _) = VerticalMath.FillCrop(w, h, Region(s).W / Region(s).H, s.VConfig.FocusX, s.VConfig.FocusY);
                    fx = (l + vw / 2) / w; fy = (t + vh / 2) / h;
                }
            }
        }
        else if (s.Config.Style is { IsActive: true, IsCircle: true }) vw = vh = m;
        var (ex, ey) = ZoomMath.EffectiveFocus(w, h, vw, vh, zoom, fx, fy);
        return new ZoomFrame(w, h, vw, vh, ZoomMath.ClampZoom(zoom), ex, ey);
    }

    /// <summary>El zoom y el encuadre en el lienzo activo (el panel Estilo).</summary>
    public ZoomFrame ActiveZoomFrame(SourceVM s) => GetZoomFrame(s, ActiveCanvas);

    /// <summary>
    /// Pone el zoom y el foco. <paramref name="final"/> = guardar ya (soltar Alt + arrastrar); si no, se ve al momento y
    /// se guarda medio segundo después del último cambio (la rueda y los deslizadores no escriben el disco cada vez).
    /// </summary>
    public void SetZoom(SourceVM s, CanvasKind k, double zoom, double fx, double fy, bool final)
    {
        if (Engine == null || s.Config.IsAudioOnly) return;
        bool vertical = k == CanvasKind.Vertical;
        if (vertical && s.VConfig == null) return;
        var cur = StyleOn(s, k);
        // El foco se guarda ya metido en lo posible para ese zoom (arrastrar más allá de la orilla se queda en la orilla).
        var view = GetZoomFrame(s, k);
        if (view.Valid) (fx, fy) = ZoomMath.EffectiveFocus(view.SourceW, view.SourceH, view.ViewW, view.ViewH, zoom, fx, fy);
        var st = cur?.Clone() ?? SourceStyle.Preset(SourceStyle.PresetClean);
        st.Zoom = ZoomMath.ClampZoom(zoom);
        st.FocusX = fx; st.FocusY = fy;
        st.Normalize();
        if (vertical)
        {
            s.VConfig!.Style = st;
            // De vuelta a 1× en una franja que se llena: el foco vuelve a ser el punto de recorte de siempre.
            if (!st.IsZoomed && Fills(s)) ToFillFocus(s, st.FocusX, st.FocusY);
        }
        else s.Config.Style = st;

        if (final)
        {
            _zoomSave?.Stop();
            if (vertical) ApplyVLayout(s); else ApplyLayout(s);
            Save();
            AppLog.InfoDebounced((vertical ? "vzoom-" : "zoom-") + s.Config.Id,
                $"{(vertical ? "Vertical: a" : "A")}cercar «{s.Config.Name}»: {st.Zoom * 100:0} %, encuadre {st.FocusX:0.00},{st.FocusY:0.00}");
        }
        else
        {
            if (vertical) QueueVerticalLive(s); else ApplyZoomLive(s);
            ScheduleZoomSave(s, k);
        }
        ZoomChanged?.Invoke(s);
    }

    /// <summary>«Centrar» del encuadre: el centro de la fuente, sin cambiar el zoom.</summary>
    public void CenterZoom(SourceVM s, CanvasKind k)
    {
        var f = GetZoomFrame(s, k);
        SetZoom(s, k, f.Zoom, 0.5, 0.5, final: true);
    }

    /// <summary>Del foco (centro de lo que se ve) al punto de recorte del vertical (0 = izquierda/arriba … 1).</summary>
    void ToFillFocus(SourceVM s, double fx, double fy)
    {
        var (w, h) = SourceSize(s);
        if (w <= 0 || h <= 0 || s.VConfig == null) return;
        var (l, t, r, b) = VerticalMath.FillCrop(w, h, Region(s).W / Region(s).H, 0.5, 0.5);
        double keepW = w - l - r, keepH = h - t - b;
        if (l + r > 0) s.VConfig.FocusX = Math.Clamp((fx * w - keepW / 2) / (l + r), 0, 1);
        if (t + b > 0) s.VConfig.FocusY = Math.Clamp((fy * h - keepH / 2) / (t + b), 0, 1);
    }

    /// <summary>Al momento en el horizontal: el filtro lee el aspecto nuevo en el próximo cuadro; «Limpia», el recorte.</summary>
    void ApplyZoomLive(SourceVM s)
    {
        if (s.Item == null || s.Obs == null) return;
        var style = s.Config.Style is { IsActive: true } st ? st : null;
        if (style != null)
        {
            if (!_style.TryGetValue(s.Config.Id, out var f) || !f.IsAlive) { ApplyLayout(s); return; }
            var (sw, sh) = SourceSize(s);
            var visible = VisibleRect(s);
            var box = LayoutMath.BoundsFor(visible, LayoutMath.StylePadCanvas(style, visible, sw, sh));
            ObsStyleFilter.Set(f, MakeLook(style, box, style.BorderWidth * ObsEngine.Canvas.H / 1080.0));
            return;
        }
        SetCropIfNeeded(s, CleanZoomCrop(s.Config.Style, null, SourceSize(s)), live: true);
    }

    DispatcherTimer? _zoomSave;
    (SourceVM S, CanvasKind K)? _zoomPending;

    void ScheduleZoomSave(SourceVM s, CanvasKind k)
    {
        if (_zoomPending is { } p && (p.S != s || p.K != k)) FlushZoomSave();
        _zoomPending = (s, k);
        if (_zoomSave == null)
        {
            _zoomSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _zoomSave.Tick += (_, _) => FlushZoomSave();
        }
        _zoomSave.Stop();
        _zoomSave.Start();
    }

    /// <summary>Guarda ya el último acercamiento (si hay uno esperando). También al cerrar la app.</summary>
    public void FlushZoomSave()
    {
        _zoomSave?.Stop();
        if (_zoomPending is not { } p) return;
        _zoomPending = null;
        if (StyleOn(p.S, p.K) is { } st) SetZoom(p.S, p.K, st.Zoom, st.FocusX, st.FocusY, final: true);
    }

    /// <summary>Rueda del ratón sobre la fuente: acercar o alejar alrededor del ratón (u, v = dónde está, 0..1 de lo que se ve).</summary>
    public void WheelZoom(SourceVM s, CanvasKind k, int notches, double u, double v)
    {
        var f = GetZoomFrame(s, k);
        if (!f.Valid || notches == 0) return;
        double target = f.Zoom * Math.Pow(ZoomMath.WheelStep, notches);
        var (z, fx, fy) = ZoomMath.ZoomAt(f.SourceW, f.SourceH, f.ViewW, f.ViewH, f.Zoom, f.FocusX, f.FocusY, target, u, v);
        if (Math.Abs(z - f.Zoom) < 1e-6 && Math.Abs(fx - f.FocusX) < 1e-6 && Math.Abs(fy - f.FocusY) < 1e-6) return;
        SetZoom(s, k, z, fx, fy, final: false);
    }

    /// <summary>Alt + arrastrar: mueve el encuadre desde <paramref name="start"/>; du, dv = fracciones de lo que se ve.</summary>
    public void PanZoom(SourceVM s, CanvasKind k, ZoomFrame start, double du, double dv, bool final)
    {
        if (!start.Valid) return;
        var (fx, fy) = ZoomMath.Pan(start.SourceW, start.SourceH, start.ViewW, start.ViewH, start.Zoom, start.FocusX, start.FocusY, du, dv);
        SetZoom(s, k, start.Zoom, fx, fy, final);
    }

    /// <summary>¿Tiene recorte de zoom puesto en el horizontal? (autotest: «Limpia» acercada = recorte, 0 filtros)</summary>
    public (int L, int T, int R, int B) ItemCrop(SourceVM s) => s.Item?.GetCrop() ?? (0, 0, 0, 0);
}
