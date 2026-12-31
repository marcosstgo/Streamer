using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace StreamerPro4.Controls;

/// <summary>
/// «Encuadre»: una cajita con la forma de la fuente donde se arrastra un punto para escoger qué parte se ve. El rectángulo
/// naranja es lo que se ve con el zoom (la ventana); el punto, su centro. Se dibuja solo (sin plantillas), en el tema
/// oscuro de Corillo. Arrastrar fuera de lo posible se queda en la orilla (la ventana nunca sale de la fuente).
/// </summary>
public sealed class FramingPad : FrameworkElement
{
    static readonly Brush Back = Frozen(Color.FromRgb(0x15, 0x1A, 0x25));
    static readonly Brush Grid = Frozen(Color.FromArgb(0x30, 0xA9, 0xB2, 0xC5));
    static readonly Brush WindowFill = Frozen(Color.FromArgb(0x33, 0xFF, 0x6A, 0x3D));
    static readonly Pen WindowPen = FrozenPen(Color.FromRgb(0xFF, 0x84, 0x57), 1.5);
    static readonly Pen EdgePen = FrozenPen(Color.FromRgb(0x23, 0x2A, 0x3A), 1);
    static readonly Brush Dot = Frozen(Color.FromRgb(0xF3, 0xF5, 0xFA));
    static readonly Pen DotPen = FrozenPen(Color.FromRgb(0xFF, 0x6A, 0x3D), 2);

    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen FrozenPen(Color c, double w) { var p = new Pen(Frozen(c), w); p.Freeze(); return p; }

    /// <summary>Proporción de la fuente (ancho/alto).</summary>
    public double SourceAspect { get; private set; } = 16.0 / 9.0;
    /// <summary>La ventana que se ve, en fracciones de la fuente (x, y, ancho, alto).</summary>
    public Rect Window { get; private set; } = new(0, 0, 1, 1);

    /// <summary>Se arrastró el punto: el foco nuevo (fracciones de la fuente) y si se soltó.</summary>
    public event Action<double, double, bool>? FocusDragged;

    bool _dragging;

    public FramingPad()
    {
        Cursor = Cursors.Hand;
        Focusable = false;
        SnapsToDevicePixels = true;
    }

    /// <summary>Pone lo que se dibuja (sin avisar).</summary>
    public void Set(double sourceAspect, Rect window)
    {
        if (sourceAspect > 0 && !double.IsNaN(sourceAspect)) SourceAspect = sourceAspect;
        Window = window;
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? 160 : Math.Min(available.Width, 160);
        double h = Math.Clamp(w / SourceAspect, 40, 110);
        return new Size(Math.Min(w, h * SourceAspect), h);
    }

    /// <summary>La caja de la fuente dentro del control (encajada, centrada).</summary>
    Rect SourceBox()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return Rect.Empty;
        double bw = w, bh = w / SourceAspect;
        if (bh > h) { bh = h; bw = h * SourceAspect; }
        return new Rect((w - bw) / 2, (h - bh) / 2, bw, bh);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var b = SourceBox();
        if (b.IsEmpty) return;
        dc.DrawRoundedRectangle(Back, EdgePen, b, 6, 6);
        // Tercios (ayuda a encuadrar la cara)
        for (int i = 1; i < 3; i++)
        {
            dc.DrawRectangle(Grid, null, new Rect(b.X + b.Width * i / 3.0, b.Y + 4, 1, b.Height - 8));
            dc.DrawRectangle(Grid, null, new Rect(b.X + 4, b.Y + b.Height * i / 3.0, b.Width - 8, 1));
        }
        var win = new Rect(b.X + Window.X * b.Width, b.Y + Window.Y * b.Height, Window.Width * b.Width, Window.Height * b.Height);
        dc.DrawRoundedRectangle(WindowFill, WindowPen, win, 3, 3);
        var c = new Point(win.X + win.Width / 2, win.Y + win.Height / 2);
        dc.DrawEllipse(Dot, DotPen, c, 5, 5);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _dragging = CaptureMouse();
        Report(e.GetPosition(this), false);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) Report(e.GetPosition(this), false);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        Report(e.GetPosition(this), true);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _dragging = false;

    void Report(Point p, bool final)
    {
        var b = SourceBox();
        if (b.IsEmpty) return;
        double fx = Math.Clamp((p.X - b.X) / b.Width, 0, 1), fy = Math.Clamp((p.Y - b.Y) / b.Height, 0, 1);
        FocusDragged?.Invoke(fx, fy, final);
    }

    /// <summary>Para el autotest: arrastrar el punto a (fx, fy) de la fuente.</summary>
    public void SimulateFocus(double fx, double fy) => FocusDragged?.Invoke(fx, fy, true);
}
