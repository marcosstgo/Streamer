using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>La lista de fuentes: arrastrar para cambiar cuál va encima (una raya dice dónde cae) y a qué formato entra lo nuevo.</summary>
public partial class MainWindow
{
    Point _dragFrom;
    SourceVM? _dragSource;

    /// <summary>A dónde va lo que se escoja en el menú; null = la regla de siempre (un solo formato: no se pregunta).</summary>
    AddTarget? ChosenTarget => _vm.ShowsBoth ? _vm.AddTo : null;

    void MenuFuentes_Opened(object sender, RoutedEventArgs e) => _vm.AddTo = AddTarget.Both; // cada vez empieza en «Los dos»

    void ListaFuentes_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragSource = null;
        for (var d = e.OriginalSource as DependencyObject; d != null && d != ListaFuentes; d = VisualTreeHelper.GetParent(d))
        {
            if (d is ButtonBase or ScrollBar) return; // el ojo y la barra no arrastran
            if (d is ListBoxItem { DataContext: SourceVM s }) { _dragSource = s; _dragFrom = e.GetPosition(ListaFuentes); return; }
        }
    }

    void ListaFuentes_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragSource is not { } s || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(ListaFuentes) - _dragFrom;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance * 2 && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        _dragSource = null;
        try { DragDrop.DoDragDrop(ListaFuentes, new DataObject(typeof(SourceVM), s), DragDropEffects.Move); }
        finally { RayaSoltar.Visibility = Visibility.Collapsed; }
    }

    static SourceVM? Dragged(DragEventArgs e) => e.Data.GetDataPresent(typeof(SourceVM)) ? e.Data.GetData(typeof(SourceVM)) as SourceVM : null;

    void ListaFuentes_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = Dragged(e) == null ? DragDropEffects.None : DragDropEffects.Move;
        if (e.Effects == DragDropEffects.None) return;
        double y = e.GetPosition(ListaFuentes).Y;
        ScrollNearEdge(y);
        var (_, line) = GapAt(y);
        RayaSoltar.Margin = new Thickness(6, Math.Clamp(line - 1.5, 0, Math.Max(0, ListaFuentes.ActualHeight - 3)), 6, 0);
        RayaSoltar.Visibility = Visibility.Visible;
    }

    void ListaFuentes_DragLeave(object sender, DragEventArgs e) => RayaSoltar.Visibility = Visibility.Collapsed;

    void ListaFuentes_Drop(object sender, DragEventArgs e)
    {
        RayaSoltar.Visibility = Visibility.Collapsed;
        e.Handled = true;
        if (Dragged(e) is not { } s) return;
        int from = _vm.Sources.IndexOf(s);
        if (from < 0) return; // de otra escena
        _vm.MoveSourceTo(s, SourceCanvases.DropIndex(from, GapAt(e.GetPosition(ListaFuentes).Y).Gap, _vm.Sources.Count));
        _vm.SelectedSource = s;
    }

    /// <summary>Entre cuáles dos cae esa altura (0 = arriba de todo) y dónde va la raya.</summary>
    internal (int Gap, double Y) GapAt(double y)
    {
        double bottom = 0;
        int next = 0; // debajo de la última que se ve (en una lista larga, las de afuera no existen todavía)
        for (int i = 0; i < ListaFuentes.Items.Count; i++)
        {
            if (ListaFuentes.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem it) continue;
            double top = it.TranslatePoint(default, ListaFuentes).Y;
            if (y < top + it.ActualHeight / 2) return (i, top);
            bottom = top + it.ActualHeight;
            next = i + 1;
        }
        return (next, bottom);
    }

    void ScrollNearEdge(double y)
    {
        if (FindScroll(ListaFuentes) is not { ScrollableHeight: > 0 } sv) return;
        if (y < 24) sv.LineUp();
        else if (y > ListaFuentes.ActualHeight - 24) sv.LineDown();
    }

    static ScrollViewer? FindScroll(DependencyObject o)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c as ScrollViewer is { } sv) return sv;
            if (FindScroll(c) is { } inner) return inner;
        }
        return null;
    }
}
