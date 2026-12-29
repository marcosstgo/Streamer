using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Controls;

/// <summary>
/// Mover y cambiar el tamaño de las fuentes con el ratón en la vista previa. Clic escoge la fuente de más arriba en ese
/// punto; arrastrar la mueve; las esquinas cambian el tamaño sin deformar (con Shift, libre). Se pega a los bordes y al
/// centro del lienzo. Los lados recortan (la imagen no se mueve ni se deforma) y se pegan al quedar cuadrada. Los tiradores se ven cuando el ratón está en la vista previa (no estorban el resto del tiempo) y
/// nunca salen en la transmisión. Hay un editor por vista previa (horizontal y vertical): el clic en una la hace el
/// lienzo activo (a ese lienzo van los botones de plantilla y estilo). En el vertical, una fuente que llena su
/// región tiene además tiradores en los lados (cambian la forma del cuadro sin deformar la imagen), y arrastrarla mueve
/// el cuadro o la imagen de adentro según el botón de la barra (Ctrl hace lo contrario).
/// Acercar dentro de la forma: la rueda sobre la fuente escogida acerca o aleja alrededor del ratón, y Alt + arrastrar
/// mueve el encuadre (qué parte de la fuente se ve). Arrastrar sin Alt sigue moviendo la fuente y las esquinas su tamaño.
/// </summary>
public sealed class PreviewEditor
{
    readonly PreviewHost _host;
    readonly StudioViewModel _vm;
    readonly ICanvasEditor _ed;
    readonly PreviewTarget _target;

    enum Mode { None, Pending, Move, Resize, Side, Pan, Frame }
    Mode _mode;
    SourceVM? _drag;
    LayoutRect _start, _current;
    (double X, double Y) _startFocus;
    ZoomFrame _startFrame;
    bool _frameOnDrag;
    bool _panOnDrag;
    double _downX, _downY;     // donde se apretó (lienzo)
    int _downPx, _downPy;       // donde se apretó (pantalla)
    int _lastPx, _lastPy;       // dónde estaba el ratón la última vez (pantalla)
    int _corner = -1;
    int _side = -1;
    (double Min, double Max) _sideRange;
    bool _stretch;
    bool _hover;
    int _hot = -1;
    bool _guideX, _guideY;

    /// <summary>Que se vean los tiradores aunque el ratón no esté encima (autotest, capturas).</summary>
    public bool ForceShow { get; set; }
    public CanvasKind Kind => _ed.Kind;

    /// <summary>Cuántos píxeles de pantalla «pega» un borde o el centro.</summary>
    const double SnapPx = 8;
    /// <summary>Un clic que se mueve menos que esto no mueve la fuente (solo la escoge).</summary>
    const int DragStartPx = 3;

    public PreviewEditor(PreviewHost host, StudioViewModel vm) : this(host, vm, vm.HorizontalCanvas, PreviewTarget.Main) { }

    public PreviewEditor(PreviewHost host, StudioViewModel vm, ICanvasEditor editor, PreviewTarget target)
    {
        _host = host;
        _vm = vm;
        _ed = editor;
        _target = target;
        host.PointerDown += OnDown;
        host.PointerMove += OnMove;
        host.PointerUp += OnUp;
        host.PointerLeave += () => { _hover = false; _hot = -1; Refresh(); };
        host.CaptureLost += OnCaptureLost;
        host.Wheel += OnWheel;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(StudioViewModel.SelectedSource) or nameof(StudioViewModel.ActiveCanvas) or nameof(StudioViewModel.Format)) Refresh();
        };
        vm.LayoutChanged += Refresh;
    }

    (int X, int Y, int W, int H) Box()
    {
        var (cw, ch) = _ed.CanvasSize;
        var (w, h) = _host.ClientSize();
        return ObsDisplay.Letterbox(cw, ch, w, h);
    }

    (double X, double Y) ToCanvas(int px, int py)
    {
        var (cw, ch) = _ed.CanvasSize;
        return LayoutMath.PreviewToCanvas(px, py, Box(), cw, ch);
    }

    /// <summary>Píxeles del lienzo por píxel de pantalla.</summary>
    double CanvasPerPx() { var b = Box(); var (cw, _) = _ed.CanvasSize; return b.W > 0 ? (double)cw / b.W : 1; }

    bool IsActive => _vm.ActiveCanvas == _ed.Kind;

    SourceVM? Selected => _vm.SelectedSource is { } s && _ed.Shows(s) ? s : null;

    /// <summary>¿Está sobre un tirador de la fuente escogida? 0..3 esquinas, 5..8 lados, 4 adentro, -1 fuera.</summary>
    int HotAt(int px, int py)
    {
        if (Selected is not { } s || !IsActive) return -1;
        var (cw, ch) = _ed.CanvasSize;
        var b = Box();
        var r = _mode is Mode.Move or Mode.Resize or Mode.Side ? _current : _ed.VisibleRect(s);
        double grab = PreviewOverlay.HandleRadius + 4;
        for (int c = 0; c < 4; c++)
        {
            var (x, y) = LayoutMath.Corner(r, c);
            var (sx, sy) = LayoutMath.CanvasToPreview(x, y, b, cw, ch);
            if (Math.Abs(px - sx) <= grab && Math.Abs(py - sy) <= grab) return c;
        }
        var (cx, cy) = ToCanvas(px, py);
        if (_ed.ResizesSides(s))
        {
            // Los lados se agarran en su tirador o en cualquier punto de la orilla.
            double perPx = CanvasPerPx();
            bool edges = _ed.GrabsEdges(s);
            for (int side = LayoutMath.SideTop; side <= LayoutMath.SideLeft; side++)
            {
                bool horizontalEdge = side is LayoutMath.SideTop or LayoutMath.SideBottom;
                if ((horizontalEdge ? r.W : r.H) / perPx < 40) continue; // no cabe entre las esquinas
                var (mx, my) = LayoutMath.SideCenter(r, side);
                double off = Math.Abs(horizontalEdge ? cy - my : cx - mx) / perPx;
                double along = Math.Abs(horizontalEdge ? cx - mx : cy - my) / perPx;
                if (off <= grab && along <= grab) return side;
                if (edges && off <= 4 && along <= (horizontalEdge ? r.W : r.H) / perPx / 2) return side;
            }
        }
        return r.Contains(cx, cy) ? 4 : -1;
    }

    void OnDown(int px, int py, bool shift)
    {
        if (_vm.Engine == null) return;
        _hover = true;
        bool wasActive = IsActive;
        _vm.ActiveCanvas = _ed.Kind;
        int hot = wasActive ? HotAt(px, py) : -1;
        var (x, y) = ToCanvas(px, py);
        SourceVM? target;
        _side = -1;
        if (hot is >= 0 and <= 3) { target = Selected; _corner = hot; }
        else if (hot >= LayoutMath.SideTop) { target = Selected; _corner = -1; _side = hot; }
        else
        {
            // Lo de más arriba en ese punto (una fuente encima de la escogida gana el clic).
            target = _ed.HitTest(x, y) ?? (hot == 4 ? Selected : null);
            _corner = -1;
            if (target != null && target != _vm.SelectedSource) _vm.SelectedSource = target;
        }
        if (target == null) { _mode = Mode.None; Refresh(); return; }
        _drag = target;
        _start = _current = _ed.VisibleRect(target);
        _stretch = _ed.IsStretch(target);
        _startFocus = _ed.Focus(target);
        // Alt + arrastrar (no en una esquina): el encuadre dentro de la forma.
        _frameOnDrag = _corner < 0 && _side < 0 && _host.AltDown;
        if (_frameOnDrag) _startFrame = _vm.GetZoomFrame(target, _ed.Kind);
        _panOnDrag = _corner < 0 && _side < 0 && !_frameOnDrag && _ed.PansCrop(target) && _vm.VerticalDragsImage != _host.CtrlDown;
        if (_side >= 0) _sideRange = _ed.BeginSide(target, _side, link: !_host.CtrlDown);
        _downX = x; _downY = y; _downPx = _lastPx = px; _downPy = _lastPy = py;
        _mode = _corner >= 0 ? Mode.Resize : _side >= 0 ? Mode.Side : Mode.Pending;
        Refresh();
    }

    void OnMove(int px, int py, bool shift)
    {
        _hover = true;
        _lastPx = px; _lastPy = py;
        if (_mode == Mode.None || _drag == null)
        {
            int hot = HotAt(px, py);
            _hot = hot;
            var under = _ed.HitTest(ToCanvas(px, py).X, ToCanvas(px, py).Y);
            _host.PointerCursor = hot switch
            {
                0 or 3 => PreviewCursor.SizeNwse,
                1 or 2 => PreviewCursor.SizeNesw,
                4 => PreviewCursor.Move,
                LayoutMath.SideTop or LayoutMath.SideBottom => PreviewCursor.SizeNs,
                LayoutMath.SideLeft or LayoutMath.SideRight => PreviewCursor.SizeWe,
                _ => under != null ? PreviewCursor.Hand : PreviewCursor.Arrow,
            };
            Refresh();
            return;
        }
        if (_mode == Mode.Pending)
        {
            if (Math.Abs(px - _downPx) < DragStartPx && Math.Abs(py - _downPy) < DragStartPx) return;
            _mode = _frameOnDrag ? Mode.Frame : _panOnDrag ? Mode.Pan : Mode.Move;
            _host.PointerCursor = _mode is Mode.Pan or Mode.Frame ? PreviewCursor.Hand : PreviewCursor.Move;
            _host.ApplyCursor();
        }
        var (cw, ch) = _ed.CanvasSize;
        var (x, y) = ToCanvas(px, py);
        double snap = SnapPx * CanvasPerPx();
        if (_mode == Mode.Frame)
        {
            _vm.PanZoom(_drag, _ed.Kind, _startFrame, (x - _downX) / Math.Max(1, _start.W), (y - _downY) / Math.Max(1, _start.H), final: false);
            Refresh();
            return;
        }
        if (_mode == Mode.Pan)
        {
            _ed.Pan(_drag, _startFocus, x - _downX, y - _downY, final: false);
            Refresh();
            return;
        }
        if (_mode == Mode.Side)
        {
            _current = LayoutMath.ResizeFromSide(_start, _side, x, y, _ed.SideSnapAspect(_drag), cw, ch, snap, 24 * CanvasPerPx(), _sideRange.Min, _sideRange.Max);
            _ed.SetSideRect(_drag, _current, final: false);
            Refresh();
            return;
        }
        if (_mode == Mode.Move)
        {
            var moved = _start.Offset(x - _downX, y - _downY);
            var r = LayoutMath.SnapMove(moved, cw, ch, snap);
            _current = r.Rect; _guideX = r.CenterX; _guideY = r.CenterY;
        }
        else
        {
            bool circle = _ed.IsCircle(_drag);
            bool free = shift && !circle;
            double aspect = free ? 0 : _start.W / Math.Max(1, _start.H);
            _current = LayoutMath.ResizeFromCorner(_start, _corner, x, y, aspect, cw, ch, snap, minSize: 24 * CanvasPerPx());
            if (free) _stretch = true;
            _guideX = _guideY = false;
        }
        _ed.SetVisibleRect(_drag, _current, _stretch, final: false);
        Refresh();
    }

    void OnUp(int px, int py, bool shift)
    {
        if (_drag != null && _mode is Mode.Move or Mode.Resize) _ed.SetVisibleRect(_drag, _current, _stretch, final: true);
        if (_drag != null && _mode == Mode.Side) _ed.SetSideRect(_drag, _current, final: true);
        if (_drag != null && _mode == Mode.Pan)
        {
            var (x, y) = ToCanvas(px, py);
            _ed.Pan(_drag, _startFocus, x - _downX, y - _downY, final: true);
        }
        if (_drag != null && _mode == Mode.Frame)
        {
            var (x, y) = ToCanvas(px, py);
            _vm.PanZoom(_drag, _ed.Kind, _startFrame, (x - _downX) / Math.Max(1, _start.W), (y - _downY) / Math.Max(1, _start.H), final: true);
        }
        _mode = Mode.None;
        _drag = null;
        _frameOnDrag = false;
        _guideX = _guideY = false;
        _hot = HotAt(px, py);
        Refresh();
    }

    /// <summary>
    /// Windows le quitó el ratón a la vista previa a mitad de arrastre (Alt+Tab, la tecla Windows, una ventana que sale).
    /// El arrastre termina donde se ve ahora y se guarda, igual que al soltar; si no, la fuente seguiría al ratón sin
    /// apretar nada y el cambio no se guardaría.
    /// </summary>
    void OnCaptureLost()
    {
        if (_mode == Mode.None) return;
        if (_drag != null && _mode != Mode.Pending) AppLog.Info($"Vista previa: se perdió el ratón a mitad de arrastre; «{_drag.Config.Name}» se queda donde se ve");
        OnUp(_lastPx, _lastPy, false);
        _hover = false;
        _hot = -1;
        Refresh();
    }

    /// <summary>
    /// Rueda sobre la fuente escogida (en el lienzo activo): acercar o alejar alrededor del ratón. Fuera de ella, nada
    /// (la vista previa no se desplaza).
    /// </summary>
    void OnWheel(int px, int py, int delta)
    {
        if (_vm.Engine == null || delta == 0 || _mode != Mode.None) return;
        if (!IsActive || Selected is not { } s) return;
        var r = _ed.VisibleRect(s);
        var (x, y) = ToCanvas(px, py);
        if (!r.Contains(x, y) || r.W <= 0 || r.H <= 0) return;
        _wheelAcc += delta;
        int notches = _wheelAcc / 120;
        if (notches == 0) return; // ruedas finas (touchpad): se juntan hasta un paso
        _wheelAcc -= notches * 120;
        _vm.WheelZoom(s, _ed.Kind, notches, (x - r.X) / r.W, (y - r.Y) / r.H);
        Refresh();
    }

    int _wheelAcc;

    /// <summary>Pone (o quita) lo que se dibuja encima de la vista previa (solo en el lienzo activo).</summary>
    public void Refresh()
    {
        if (Selected is not { } s || !IsActive || !(_hover || ForceShow || _mode != Mode.None))
        {
            _target.Overlay = null;
            return;
        }
        var r = _mode is Mode.Move or Mode.Resize or Mode.Side ? _current : _ed.VisibleRect(s);
        _target.Overlay = new OverlayState(r.X, r.Y, r.W, r.H, _hot, _guideX, _guideY, _mode is Mode.Move or Mode.Resize or Mode.Side or Mode.Pan or Mode.Frame, _ed.ResizesSides(s));
    }

    /// <summary>Para el autotest: arrastra como lo haría el ratón (pantalla), sin mover el ratón de verdad.</summary>
    /// <param name="captureLost">En vez de soltar, Windows le quita el ratón a la vista previa (Alt+Tab).</param>
    public void SimulateDrag(int fromX, int fromY, int toX, int toY, bool shift, int steps = 12, bool ctrl = false, bool alt = false, bool captureLost = false)
    {
        _host.CtrlDown = ctrl;
        _host.AltDown = alt;
        OnDown(fromX, fromY, shift);
        for (int i = 1; i <= steps; i++)
            OnMove(fromX + (toX - fromX) * i / steps, fromY + (toY - fromY) * i / steps, shift);
        if (captureLost) OnCaptureLost();
        else OnUp(toX, toY, shift);
        _host.CtrlDown = false;
        _host.AltDown = false;
    }

    /// <summary>Para el autotest: la rueda en un punto de la pantalla (120 = un paso hacia adelante = acercar).</summary>
    public void SimulateWheel(int x, int y, int delta) => _host.SimulateWheel(x, y, delta);

    /// <summary>Para el autotest: un clic (escoge el lienzo y la fuente de ese punto).</summary>
    public void SimulateClick(int x, int y) { _host.AltDown = false; OnDown(x, y, false); OnUp(x, y, false); }

    /// <summary>Para el autotest: el ratón pasa por un punto sin apretar nada.</summary>
    public void SimulateHover(int x, int y) => OnMove(x, y, false);

    /// <summary>Hay un arrastre en curso (para el autotest).</summary>
    public bool Dragging => _mode != Mode.None;

    /// <summary>Dónde se ve un punto del lienzo en la vista previa (para el autotest).</summary>
    public (int X, int Y) CanvasToScreen(double x, double y)
    {
        var (cw, ch) = _ed.CanvasSize;
        var (sx, sy) = LayoutMath.CanvasToPreview(x, y, Box(), cw, ch);
        return ((int)Math.Round(sx), (int)Math.Round(sy));
    }
}
