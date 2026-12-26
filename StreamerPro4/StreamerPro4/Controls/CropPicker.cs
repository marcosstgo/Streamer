using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using StreamerPro4.Core;

namespace StreamerPro4.Controls;

/// <summary>
/// La imagen del juego con un marco encima para escoger un pedazo (el mapa): arrastrar adentro lo mueve, una esquina lo
/// agranda o achica, y arrastrar afuera dibuja uno nuevo. Lo de afuera se ve oscuro.
/// </summary>
public sealed class CropPicker : FrameworkElement
{
    static readonly Brush Back = Frozen(Color.FromRgb(0x0B, 0x0E, 0x15));
    static readonly Brush Dim = Frozen(Color.FromArgb(0x99, 0, 0, 0));
    static readonly Brush HandleFill = Frozen(Color.FromRgb(0xF3, 0xF5, 0xFA));
    static readonly Pen FramePen = FrozenPen(Color.FromRgb(0xFF, 0x6A, 0x3D), 2);

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen FrozenPen(Color c, double w) { var p = new Pen(Frozen(c), w); p.Freeze(); return p; }

    ImageSource? _image;
    double _aspect = 16.0 / 9.0;
    string _shape = GameCrop.Square;

    /// <summary>Proporción de la fuente (ancho/alto).</summary>
    public double SourceAspect => _aspect;
    public CropRegion Region { get; private set; } = GameCrop.Default(16.0 / 9.0);
    public string Shape => _shape;

    enum Drag { None, Move, Corner }
    Drag _drag;
    double _ax, _ay;       // esquina fija (Corner) o punto donde se agarró (Move)
    CropRegion _start;

    public CropPicker()
    {
        Focusable = false;
        ClipToBounds = true;
    }

    public void SetImage(ImageSource? image, double aspect)
    {
        _image = image;
        if (aspect > 0 && double.IsFinite(aspect) && Math.Abs(aspect - _aspect) > 0.001)
        {
            _aspect = aspect;
            if (GameCrop.Locked(_shape)) Region = GameCrop.Reshape(Region, _shape, _aspect); // que siga siendo cuadrado
        }
        InvalidateVisual();
    }

    public void Set(CropRegion r, string shape)
    {
        Region = GameCrop.Clamp(r);
        _shape = shape;
        InvalidateVisual();
    }

    /// <summary>Otra forma: el marco cambia alrededor de su centro.</summary>
    public void Reshape(string shape)
    {
        _shape = shape;
        Region = GameCrop.Reshape(Region, shape, _aspect);
        InvalidateVisual();
    }

    Rect Box()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return Rect.Empty;
        double bw = w, bh = w / _aspect;
        if (bh > h) { bh = h; bw = h * _aspect; }
        return new Rect((w - bw) / 2, (h - bh) / 2, bw, bh);
    }

    static Rect ToScreen(CropRegion r, Rect b) => new(b.X + r.X * b.Width, b.Y + r.Y * b.Height, r.W * b.Width, r.H * b.Height);

    protected override void OnRender(DrawingContext dc)
    {
        var b = Box();
        dc.DrawRectangle(Back, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (b.IsEmpty) return;
        if (_image != null) dc.DrawImage(_image, b);
        var r = ToScreen(Region, b);
        Geometry hole = _shape == GameCrop.Circle ? new EllipseGeometry(r) : new RectangleGeometry(r);
        dc.DrawGeometry(Dim, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(b), hole));
        dc.DrawGeometry(null, FramePen, hole);
        foreach (var p in Corners(r)) dc.DrawRectangle(HandleFill, FramePen, new Rect(p.X - 5, p.Y - 5, 10, 10));
    }

    /// <summary>Esquinas en orden: arriba izquierda, arriba derecha, abajo derecha, abajo izquierda.</summary>
    static Point[] Corners(Rect r) => new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft };

    int CornerAt(Point p, Rect r)
    {
        var c = Corners(r);
        for (int i = 0; i < 4; i++) if (Math.Abs(p.X - c[i].X) <= 11 && Math.Abs(p.Y - c[i].Y) <= 11) return i;
        return -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var b = Box();
        if (b.IsEmpty || !CaptureMouse()) return;
        var p = e.GetPosition(this);
        var r = ToScreen(Region, b);
        double fx = (p.X - b.X) / b.Width, fy = (p.Y - b.Y) / b.Height;
        int corner = CornerAt(p, r);
        _start = Region;
        if (corner >= 0)
        {
            // Fija la esquina contraria.
            _drag = Drag.Corner;
            _ax = corner is 0 or 3 ? Region.X + Region.W : Region.X;
            _ay = corner is 0 or 1 ? Region.Y + Region.H : Region.Y;
        }
        else
        {
            _drag = r.Contains(p) ? Drag.Move : Drag.Corner;
            _ax = fx; _ay = fy;
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var b = Box();
        if (b.IsEmpty) return;
        var p = e.GetPosition(this);
        if (_drag == Drag.None)
        {
            var r = ToScreen(Region, b);
            Cursor = CornerAt(p, r) switch { 0 or 2 => Cursors.SizeNWSE, 1 or 3 => Cursors.SizeNESW, _ => r.Contains(p) ? Cursors.SizeAll : Cursors.Cross };
            return;
        }
        double fx = (p.X - b.X) / b.Width, fy = (p.Y - b.Y) / b.Height;
        // Un clic afuera sin arrastrar no borra el marco que había.
        if (_drag == Drag.Corner && Math.Abs(fx - _ax) < 0.004 && Math.Abs(fy - _ay) < 0.004) return;
        Region = _drag == Drag.Move
            ? GameCrop.Move(_start, fx - _ax, fy - _ay)
            : GameCrop.Draw(_ax, _ay, fx, fy, GameCrop.Locked(_shape), _aspect);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        _drag = Drag.None;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = Drag.None;
}
