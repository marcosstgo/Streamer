using System.Windows;
using System.Windows.Media;
using StreamerPro4.Core;

namespace StreamerPro4.Controls;

/// <summary>Las cuatro barritas de señal: verdes, amarillas o rojas; apagadas si no se está transmitiendo.</summary>
public sealed class SignalBars : FrameworkElement
{
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(nameof(Level), typeof(SignalLevel), typeof(SignalBars),
        new FrameworkPropertyMetadata(SignalLevel.Off, FrameworkPropertyMetadataOptions.AffectsRender));
    public SignalLevel Level { get => (SignalLevel)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    protected override Size MeasureOverride(Size available) => new(18, 14);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // para el texto de ayuda
        int lit = Math.Max(0, (int)Level - 1);
        var on = (Brush)FindResource(Level >= SignalLevel.Good ? "B.Bien" : Level == SignalLevel.Mediocre ? "B.Aviso" : "B.Vivo");
        var off = (Brush)FindResource(Level == SignalLevel.Disconnected ? "B.Vivo" : "B.Texto3");
        for (int i = 0; i < 4; i++)
        {
            double h = 5 + i * 3;
            if (i >= lit) dc.PushOpacity(Level == SignalLevel.Off ? 0.6 : 0.35);
            dc.DrawRoundedRectangle(i < lit ? on : off, null, new Rect(i * 5, 14 - h, 3, h), 1, 1);
            if (i >= lit) dc.Pop();
        }
    }
}
