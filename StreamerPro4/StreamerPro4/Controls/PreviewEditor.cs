using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Controls;

/// <summary>
/// Mover y cambiar el tamaño de las fuentes con el ratón en la vista previa. Clic escoge la fuente de más arriba en ese
/// punto; arrastrar la mueve; las esquinas cambian el tamaño sin deformar (con Shift, libre). Se pega a los bordes y al
/// centro del lienzo. Los tiradores se ven cuando el ratón está en la vista previa (no estorban el resto del tiempo) y
/// nunca salen en la transmisión.
/// </summary>
public sealed class PreviewEditor
{
    readonly PreviewHost _host;
    readonly StudioViewModel _vm;

    enum Mode { None, Pending, Move, Resize }
    Mode _mode;
    SourceVM? _target;
    LayoutRect _start, _current;
    double _downX, _downY;     // donde se apretó (lienzo)
    int _downPx, _downPy;       // donde se apretó (pantalla)
    int _corner = -1;
    bool _stretch;
    bool _hover;
    int _hot = -1;
    bool _guideX, _guideY;

    /// <summary>Que se vean los tiradores aunque el ratón no esté encima (autotest, capturas).</summary>
    public bool ForceShow { get; set; }

    /// <summary>Cuántos píxeles de pantalla «pega» un borde o el centro.</summary>
    const double SnapPx = 8;
    /// <summary>Un clic que se mueve menos que esto no mueve la fuente (solo la escoge).</summary>
    const int DragStartPx = 3;

    public PreviewEditor(PreviewHost host, StudioViewModel vm)
    {
        _host = host;
        _vm = vm;
        host.PointerDown += OnDown;
        host.PointerMove += OnMove;
        host.PointerUp += OnUp;
        host.PointerLeave += () => { _hover = false; _hot = -1; Refresh(); };
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StudioViewModel.SelectedSource)) Refresh(); };
        vm.LayoutChanged += Refresh;
    }

    (int X, int Y, int W, int H) Box()
    {
        var (cw, ch) = ObsEngine.Canvas;
        var (w, h) = _host.ClientSize();
        return ObsDisplay.Letterbox(cw, ch, w, h);
    }

    (double X, double Y) ToCanvas(int px, int py)
    {
        var (cw, ch) = ObsEngine.Canvas;
        return LayoutMath.PreviewToCanvas(px, py, Box(), cw, ch);
    }

    /// <summary>Píxeles del lienzo por píxel de pantalla.</summary>
    double CanvasPerPx() { var b = Box(); var (cw, _) = ObsEngine.Canvas; return b.W > 0 ? (double)cw / b.W : 1; }

    SourceVM? Selected => _vm.SelectedSource is { } s && !s.Config.IsAudioOnly && s.Obs != null ? s : null;

    /// <summary>¿Está sobre un tirador de la fuente escogida? 0..3 esquinas, 4 adentro, -1 fuera.</summary>
    int HotAt(int px, int py)
    {
        if (Selected is not { } s) return -1;
        var (cw, ch) = ObsEngine.Canvas;
        var b = Box();
        var r = _mode is Mode.Move or Mode.Resize ? _current : _vm.VisibleRect(s);
        double grab = PreviewOverlay.HandleRadius + 4;
        for (int c = 0; c < 4; c++)
        {
            var (x, y) = LayoutMath.Corner(r, c);
            var (sx, sy) = LayoutMath.CanvasToPreview(x, y, b, cw, ch);
            if (Math.Abs(px - sx) <= grab && Math.Abs(py - sy) <= grab) return c;
        }
        var (cx, cy) = ToCanvas(px, py);
        return r.Contains(cx, cy) ? 4 : -1;
    }

    void OnDown(int px, int py, bool shift)
    {
        if (_vm.Engine == null) return;
        _hover = true;
        int hot = HotAt(px, py);
        var (x, y) = ToCanvas(px, py);
        SourceVM? target;
        if (hot is >= 0 and <= 3) { target = Selected; _corner = hot; }
        else
        {
            // Lo de más arriba en ese punto (una fuente encima de la escogida gana el clic).
            target = _vm.HitTest(x, y) ?? (hot == 4 ? Selected : null);
            _corner = -1;
            if (target != null && target != _vm.SelectedSource) _vm.SelectedSource = target;
        }
        if (target == null) { _mode = Mode.None; Refresh(); return; }
        _target = target;
        _start = _current = _vm.VisibleRect(target);
        _stretch = target.Config.Transform?.Stretch == true;
        _downX = x; _downY = y; _downPx = px; _downPy = py;
        _mode = _corner >= 0 ? Mode.Resize : Mode.Pending;
        Refresh();
    }

    void OnMove(int px, int py, bool shift)
    {
        _hover = true;
        if (_mode == Mode.None || _target == null)
        {
            int hot = HotAt(px, py);
            _hot = hot;
            _host.PointerCursor = hot switch
            {
                0 or 3 => PreviewCursor.SizeNwse,
                1 or 2 => PreviewCursor.SizeNesw,
                4 => PreviewCursor.Move,
                _ => _vm.HitTest(ToCanvas(px, py).X, ToCanvas(px, py).Y) != null ? PreviewCursor.Hand : PreviewCursor.Arrow,
            };
            Refresh();
            return;
        }
        if (_mode == Mode.Pending)
        {
            if (Math.Abs(px - _downPx) < DragStartPx && Math.Abs(py - _downPy) < DragStartPx) return;
            _mode = Mode.Move;
            _host.PointerCursor = PreviewCursor.Move;
            _host.ApplyCursor();
        }
        var (cw, ch) = ObsEngine.Canvas;
        var (x, y) = ToCanvas(px, py);
        double snap = SnapPx * CanvasPerPx();
        if (_mode == Mode.Move)
        {
            var moved = _start.Offset(x - _downX, y - _downY);
            var r = LayoutMath.SnapMove(moved, cw, ch, snap);
            _current = r.Rect; _guideX = r.CenterX; _guideY = r.CenterY;
        }
        else
        {
            bool circle = _target.Config.Style?.IsActive == true && _target.Config.Style.IsCircle;
            bool free = shift && !circle;
            double aspect = free ? 0 : _start.W / Math.Max(1, _start.H);
            _current = LayoutMath.ResizeFromCorner(_start, _corner, x, y, aspect, cw, ch, snap, minSize: 24 * CanvasPerPx());
            if (free) _stretch = true;
            _guideX = _guideY = false;
        }
        _vm.SetVisibleRect(_target, _current, _stretch, final: false);
        Refresh();
    }

    void OnUp(int px, int py, bool shift)
    {
        if (_target != null && _mode is Mode.Move or Mode.Resize) _vm.SetVisibleRect(_target, _current, _stretch, final: true);
        _mode = Mode.None;
        _target = null;
        _guideX = _guideY = false;
        _hot = HotAt(px, py);
        Refresh();
    }

    /// <summary>Pone (o quita) lo que se dibuja encima de la vista previa.</summary>
    public void Refresh()
    {
        if (Selected is not { } s || !(_hover || ForceShow || _mode != Mode.None) || !s.Config.Visible)
        {
            PreviewOverlay.State = null;
            return;
        }
        var r = _mode is Mode.Move or Mode.Resize ? _current : _vm.VisibleRect(s);
        PreviewOverlay.State = new OverlayState(r.X, r.Y, r.W, r.H, _hot, _guideX, _guideY, _mode is Mode.Move or Mode.Resize);
    }

    /// <summary>Para el autotest: arrastra como lo haría el ratón (pantalla), sin mover el ratón de verdad.</summary>
    public void SimulateDrag(int fromX, int fromY, int toX, int toY, bool shift, int steps = 12)
    {
        OnDown(fromX, fromY, shift);
        for (int i = 1; i <= steps; i++)
            OnMove(fromX + (toX - fromX) * i / steps, fromY + (toY - fromY) * i / steps, shift);
        OnUp(toX, toY, shift);
    }

    /// <summary>Dónde se ve un punto del lienzo en la vista previa (para el autotest).</summary>
    public (int X, int Y) CanvasToScreen(double x, double y)
    {
        var (cw, ch) = ObsEngine.Canvas;
        var (sx, sy) = LayoutMath.CanvasToPreview(x, y, Box(), cw, ch);
        return ((int)Math.Round(sx), (int)Math.Round(sy));
    }
}
