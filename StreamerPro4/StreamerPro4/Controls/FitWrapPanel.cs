using System.Windows;
using System.Windows.Controls;

namespace StreamerPro4.Controls;

/// <summary>
/// Panel del mezclador: pone las tarjetas en columnas iguales que llenan el ancho. Caben tantas columnas como
/// permita <see cref="MinItemWidth"/>; si sobra espacio, cada tarjeta crece hasta <see cref="MaxItemWidth"/>.
/// Las que no caben pasan a la fila de abajo (nada de barra horizontal).
/// </summary>
public sealed class FitWrapPanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(FitWrapPanel),
        new FrameworkPropertyMetadata(180.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty MaxItemWidthProperty = DependencyProperty.Register(nameof(MaxItemWidth), typeof(double), typeof(FitWrapPanel),
        new FrameworkPropertyMetadata(292.0, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(FitWrapPanel),
        new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }
    public double MaxItemWidth { get => (double)GetValue(MaxItemWidthProperty); set => SetValue(MaxItemWidthProperty, value); }
    public double Spacing { get => (double)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    /// <summary>Columnas y ancho de cada tarjeta para un ancho disponible (público para las pruebas).</summary>
    public static (int Columns, double ItemWidth) Layout(int count, double available, double min, double max, double spacing)
    {
        if (count <= 0) return (0, 0);
        if (double.IsInfinity(available) || double.IsNaN(available)) return (count, max);
        int cols = (int)Math.Floor((available + spacing) / (min + spacing));
        cols = Math.Clamp(cols, 1, count);
        double w = (available - (cols - 1) * spacing) / cols;
        return (cols, Math.Max(0, Math.Min(max, w)));
    }

    readonly List<double> _rowHeights = new();
    int _cols;
    double _itemW;

    protected override Size MeasureOverride(Size available)
    {
        var kids = InternalChildren;
        (_cols, _itemW) = Layout(kids.Count, available.Width, MinItemWidth, MaxItemWidth, Spacing);
        _rowHeights.Clear();
        if (_cols == 0) return new Size(0, 0);
        for (int i = 0; i < kids.Count; i++)
        {
            kids[i].Measure(new Size(_itemW, double.PositiveInfinity));
            int row = i / _cols;
            if (row >= _rowHeights.Count) _rowHeights.Add(0);
            _rowHeights[row] = Math.Max(_rowHeights[row], kids[i].DesiredSize.Height);
        }
        int usedCols = Math.Min(_cols, kids.Count);
        double width = usedCols * _itemW + (usedCols - 1) * Spacing;
        double height = _rowHeights.Sum() + Math.Max(0, _rowHeights.Count - 1) * Spacing;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var kids = InternalChildren;
        double y = 0;
        for (int i = 0; i < kids.Count && _cols > 0; i++)
        {
            int row = i / _cols, col = i % _cols;
            if (col == 0 && row > 0) y += _rowHeights[row - 1] + Spacing;
            double h = row < _rowHeights.Count ? _rowHeights[row] : kids[i].DesiredSize.Height;
            kids[i].Arrange(new Rect(col * (_itemW + Spacing), y, _itemW, h));
        }
        return final;
    }
}
