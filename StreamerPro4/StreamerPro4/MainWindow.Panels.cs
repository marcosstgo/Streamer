using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using StreamerPro4.Controls;
using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4;

/// <summary>«Estilo» y «Color» se abren a un lado de la fuente que se está arreglando, no encima.</summary>
public partial class MainWindow
{
    const double PanelGap = 6;
    /// <summary>Dónde quedó el menú abierto (píxeles de pantalla): si crece no brinca al otro lado, solo sube lo necesario.</summary>
    Point? _panelAt;

    void InitPanelPlacement()
    {
        foreach (var (p, button) in new[] { (PanelEstilo, BotonEstilo), (PanelColor, BotonColor) })
        {
            p.Placement = PlacementMode.Custom;
            p.VerticalOffset = 0;
            p.CustomPopupPlacementCallback = (popup, target, _) => new[] { new CustomPopupPlacement(PlacePanel(p, popup, target), PopupPrimaryAxis.None) };
            button.Unchecked += (_, _) => _panelAt = null; // «Closed» llega tarde (espera la animación): podía abrir otro con el sitio viejo
        }
    }

    /// <summary>Desde la esquina del botón, en píxeles de pantalla (así lo pide WPF).</summary>
    Point PlacePanel(Popup p, Size popup, Size target)
    {
        var below = new Point(0, target.Height + PanelGap);
        try
        {
            if (p.PlacementTarget is not FrameworkElement b || PresentationSource.FromVisual(b) == null) return below;
            var o = b.PointToScreen(new Point(0, 0));
            var area = ScreenAreas.WorkAreaAt((int)o.X, (int)o.Y);
            var from = _panelAt ?? new Point(o.X, o.Y + below.Y);
            var (x, y) = PanelPlacement.Choose(new LayoutRect(from.X, from.Y, popup.Width, popup.Height), _panelAt == null ? SelectedOnScreen() : null, area);
            if (p.IsOpen) _panelAt = new Point(x, y);
            return new Point(x - o.X, y - o.Y);
        }
        catch (Exception ex) { AppLog.Warn("Abrir el menú a un lado: " + ex.Message); return below; }
    }

    /// <summary>Dónde se ve la fuente escogida en la pantalla (píxeles), en la vista previa del lienzo activo.</summary>
    internal LayoutRect? SelectedOnScreen()
    {
        bool vertical = _vm.VerticalActive;
        PreviewHost host = vertical ? VistaVertical : Vista;
        var editor = vertical ? _vEditorUi : _editor;
        if (VisualSelected is not { } s || editor == null || !host.IsVisible) return null;
        var r = vertical ? _vm.VerticalVisibleRect(s) : _vm.VisibleRect(s);
        var (l, t) = editor.CanvasToScreen(r.X, r.Y);
        var (rr, b) = editor.CanvasToScreen(r.Right, r.Bottom);
        var (w, h) = host.ClientSize();
        // Solo lo que cabe en la vista previa.
        (l, rr, t, b) = (Math.Clamp(l, 0, w), Math.Clamp(rr, 0, w), Math.Clamp(t, 0, h), Math.Clamp(b, 0, h));
        var o = host.PointToScreen(new Point(0, 0));
        return new LayoutRect(o.X + l, o.Y + t, rr - l, b - t);
    }
}
