using System.Windows;
using System.Windows.Media;

namespace StreamerPro4.Controls;

/// <summary>Gráfica pequeña del bitrate de los últimos segundos (línea con relleno degradado).</summary>
public sealed class Sparkline : FrameworkElement
{
    readonly List<double> _values = new();
    public int Capacity { get; set; } = 90;

    static readonly Pen LinePen = MakePen();
    static readonly Brush Fill = MakeFill();
    static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF)), 1));

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
    static Pen MakePen() => Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x6A, 0x3D)), 1.6) { LineJoin = PenLineJoin.Round });
    static Brush MakeFill()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, 0xFF, 0x6A, 0x3D), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0x6A, 0x3D), 1));
        return Freeze(b);
    }

    /// <summary>Valor de referencia para la escala (p. ej. el bitrate configurado).</summary>
    public double Reference { get; set; } = 6000;

    public void Push(double v)
    {
        _values.Add(v);
        if (_values.Count > Capacity) _values.RemoveAt(0);
        InvalidateVisual();
    }

    public void Clear() { _values.Clear(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        for (int i = 1; i < 4; i++) dc.DrawLine(GridPen, new Point(0, Math.Round(h * i / 4) + 0.5), new Point(w, Math.Round(h * i / 4) + 0.5));
        if (_values.Count < 2 || w <= 0 || h <= 0) return;
        double max = Math.Max(Reference * 1.25, _values.Max() * 1.1);
        double step = w / (Capacity - 1);
        double x0 = w - step * (_values.Count - 1);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var c = line.Open())
        using (var a = area.Open())
        {
            for (int i = 0; i < _values.Count; i++)
            {
                var p = new Point(x0 + i * step, h - 2 - (h - 4) * Math.Clamp(_values[i] / max, 0, 1));
                if (i == 0) { c.BeginFigure(p, false, false); a.BeginFigure(new Point(p.X, h), true, true); a.LineTo(p, false, false); }
                else { c.LineTo(p, true, true); a.LineTo(p, false, false); }
            }
            a.LineTo(new Point(w, h), false, false);
        }
        line.Freeze(); area.Freeze();
        dc.DrawGeometry(Fill, null, area);
        dc.DrawGeometry(null, LinePen, line);
    }
}
