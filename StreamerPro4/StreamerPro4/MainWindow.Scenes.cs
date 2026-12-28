using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>
/// La lista de escenas: arrastrar para ordenarlas. La escena se escoge al SOLTAR el clic (no al bajarlo): así arrastrar
/// una que no está al aire no la saca al aire.
/// </summary>
public partial class MainWindow
{
    Point _sceneDragFrom;
    SceneVM? _scenePressed;

    static SceneVM? SceneAt(object source, ListBox list)
    {
        for (var d = source as DependencyObject; d != null && d != list; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ScrollBar) return null;
            if (d is ListBoxItem { DataContext: SceneVM s }) return s;
        }
        return null;
    }

    void ListaEscenas_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _scenePressed = SceneAt(e.OriginalSource, ListaEscenas);
        if (_scenePressed == null) return;
        _sceneDragFrom = e.GetPosition(ListaEscenas);
        e.Handled = true; // que la lista no la escoja todavía (el doble clic para renombrar llega igual)
    }

    void ListaEscenas_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _scenePressed;
        _scenePressed = null;
        if (pressed == null || SceneAt(e.OriginalSource, ListaEscenas) != pressed) return;
        _vm.SelectedScene = pressed;
        (ListaEscenas.ItemContainerGenerator.ContainerFromItem(pressed) as ListBoxItem)?.Focus(); // las flechas del teclado siguen desde aquí
    }

    /// <summary>Doble clic para renombrar: solo si los dos cayeron en la escena escogida (no en la de al lado ni en lo vacío).</summary>
    internal bool RenamesAt(object source) => SceneAt(source, ListaEscenas) is { } s && s == _vm.SelectedScene;

    void ListaEscenas_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!RenamesAt(e.OriginalSource)) return;
        _scenePressed = null; // la ventana de renombrar se queda con el «soltar»
        EscenaRenombrar_Click(sender, e);
    }

    void ListaEscenas_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_scenePressed is not { } s) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _scenePressed = null; return; } // se soltó fuera de la lista
        var d = e.GetPosition(ListaEscenas) - _sceneDragFrom;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance * 2 && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        _scenePressed = null;
        try { DragDrop.DoDragDrop(ListaEscenas, new DataObject(typeof(SceneVM), s), DragDropEffects.Move); }
        finally { RayaEscenas.Visibility = Visibility.Collapsed; }
    }

    static SceneVM? DraggedScene(DragEventArgs e) => e.Data.GetDataPresent(typeof(SceneVM)) ? e.Data.GetData(typeof(SceneVM)) as SceneVM : null;

    void ListaEscenas_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DraggedScene(e) == null ? DragDropEffects.None : DragDropEffects.Move;
        if (e.Effects != DragDropEffects.None) ShowDropLine(ListaEscenas, RayaEscenas, e.GetPosition(ListaEscenas).Y);
    }

    void ListaEscenas_DragLeave(object sender, DragEventArgs e) => RayaEscenas.Visibility = Visibility.Collapsed;

    void ListaEscenas_Drop(object sender, DragEventArgs e)
    {
        RayaEscenas.Visibility = Visibility.Collapsed;
        e.Handled = true;
        if (DraggedScene(e) is not { } s) return;
        int from = _vm.Scenes.IndexOf(s);
        if (from < 0) return; // se quitó mientras se arrastraba
        _vm.MoveSceneTo(s, SourceCanvases.DropIndex(from, GapAt(ListaEscenas, e.GetPosition(ListaEscenas).Y).Gap, _vm.Scenes.Count));
    }
}
