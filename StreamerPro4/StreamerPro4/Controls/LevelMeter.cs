using System.Windows;
using System.Windows.Media;

namespace StreamerPro4.Controls;

/// <summary>
/// Medidor estéreo horizontal (dos barras finas). Escala de -60 a 0 dB; verde hasta -20, amarillo hasta -9, rojo arriba
/// (como el mezclador de OBS). La parte apagada se ve tenue; una rayita marca el pico retenido.
/// </summary>
public sealed class LevelMeter : FrameworkElement
{
    public const double MinDb = -60;

    public static readonly DependencyProperty LeftDbProperty = Register(nameof(LeftDb));
    public static readonly DependencyProperty RightDbProperty = Register(nameof(RightDb));
    public static readonly DependencyProperty LeftPeakDbProperty = Register(nameof(LeftPeakDb));
    public static readonly DependencyProperty RightPeakDbProperty = Register(nameof(RightPeakDb));
    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(nameof(IsMuted), typeof(bool), typeof(LevelMeter),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    static DependencyProperty Register(string name) => DependencyProperty.Register(name, typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(MinDb, FrameworkPropertyMetadataOptions.AffectsRender));

    public double LeftDb { get => (double)GetValue(LeftDbProperty); set => SetValue(LeftDbProperty, value); }
    public double RightDb { get => (double)GetValue(RightDbProperty); set => SetValue(RightDbProperty, value); }
    public double LeftPeakDb { get => (double)GetValue(LeftPeakDbProperty); set => SetValue(LeftPeakDbProperty, value); }
    public double RightPeakDb { get => (double)GetValue(RightPeakDbProperty); set => SetValue(RightPeakDbProperty, value); }
    public bool IsMuted { get => (bool)GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }

    /// <summary>Rayita fija en este nivel (p. ej. el umbral de «bajar cuando hablo»). NaN = sin rayita.</summary>
    public static readonly DependencyProperty MarkerDbProperty = DependencyProperty.Register(nameof(MarkerDb), typeof(double), typeof(LevelMeter),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
    public double MarkerDb { get => (double)GetValue(MarkerDbProperty); set => SetValue(MarkerDbProperty, value); }
    static readonly Brush MarkerBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x45)));

    static readonly Brush Bright = MakeScale(1.0, false);
    static readonly Brush Dim = MakeScale(0.16, false);
    static readonly Brush MutedBright = MakeScale(1.0, true);
    static readonly Brush PeakBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF3, 0xF5, 0xFA)));

    static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    static Brush MakeScale(double opacity, bool gray)
    {
        double g = Pos(-20), y = Pos(-9);
        Color cg = gray ? Color.FromRgb(0x5A, 0x63, 0x78) : Color.FromRgb(0x34, 0xD3, 0x99);
        Color cy = gray ? Color.FromRgb(0x6A, 0x72, 0x86) : Color.FromRgb(0xFB, 0xBF, 0x24);
        Color cr = gray ? Color.FromRgb(0x7A, 0x80, 0x92) : Color.FromRgb(0xF4, 0x3F, 0x5E);
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), Opacity = opacity };
        b.GradientStops.Add(new GradientStop(cg, 0));
        b.GradientStops.Add(new GradientStop(cg, g));
        b.GradientStops.Add(new GradientStop(cy, g));
        b.GradientStops.Add(new GradientStop(cy, y));
        b.GradientStops.Add(new GradientStop(cr, y));
        b.GradientStops.Add(new GradientStop(cr, 1));
        return Freeze(b);
    }

    /// <summary>dB → posición 0..1 en la barra.</summary>
    public static double Pos(double db) => Math.Clamp((db - MinDb) / -MinDb, 0, 1);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double gap = Math.Max(2, Math.Round(h * 0.2));
        double bar = (h - gap) / 2;
        DrawBar(dc, 0, w, bar, LeftDb, LeftPeakDb);
        DrawBar(dc, bar + gap, w, bar, RightDb, RightPeakDb);
        if (!double.IsNaN(MarkerDb))
        {
            double mx = Math.Clamp(w * Pos(MarkerDb), 1, w - 2);
            dc.DrawRectangle(MarkerBrush, null, new Rect(mx - 1, -2, 2.5, h + 4));
        }
    }

    void DrawBar(DrawingContext dc, double y, double w, double h, double db, double peakDb)
    {
        var full = new Rect(0, y, w, h);
        double r = Math.Min(2, h / 2);
        dc.DrawRoundedRectangle(Dim, null, full, r, r);
        double lw = w * Pos(db);
        if (lw > 0.5)
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, y, lw, h)));
            dc.DrawRoundedRectangle(IsMuted ? MutedBright : Bright, null, full, r, r);
            dc.Pop();
        }
        double px = w * Pos(peakDb);
        if (px > 1) dc.DrawRectangle(PeakBrush, null, new Rect(Math.Min(px, w - 2), y, 2, h));
    }
}
