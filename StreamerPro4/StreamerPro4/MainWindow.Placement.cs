using System.Windows;
using System.Windows.Interop;
using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4;

/// <summary>
/// La ventana abre donde se cerró: el mismo monitor (también uno de lado), el mismo tamaño y maximizada o no. Si ese
/// monitor ya no está, en la principal. La primera vez, en una pantalla más chica que 1600×900 (o de lado), cabe en ella.
/// </summary>
public partial class MainWindow
{
    WindowBounds? _savedBounds;
    PixelRect? _normalRect;
    bool _maximized;

    /// <summary>Lo que se pidió al abrir y dónde quedó (para el autotest de reabrir).</summary>
    public WindowBounds? SavedBounds => _savedBounds;
    public PixelRect? RestoredRect { get; private set; }

    /// <summary>Antes de Show: dónde estaba la ventana la última vez (null = la primera vez).</summary>
    public void UseBounds(WindowBounds? saved)
    {
        _savedBounds = saved is { Width: > 0, Height: > 0 } ? saved : null;
        if (_savedBounds != null) { WindowStartupLocation = WindowStartupLocation.Manual; return; }
        if (_vm.Options.StudioAutoTest) return;
        // Primera vez: que quepa en la pantalla principal; de lado (p. ej. 1080×1920), que la llene.
        var wa = SystemParameters.WorkArea;
        if (wa.Height > wa.Width)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = wa.Left; Top = wa.Top; Width = wa.Width; Height = wa.Height;
        }
        else
        {
            Width = Math.Min(Width, wa.Width);
            Height = Math.Min(Height, wa.Height);
        }
    }

    void InitPlacement()
    {
        SourceInitialized += (_, _) => ApplySavedBounds();
        LocationChanged += (_, _) => TrackNormalRect();
        SizeChanged += (_, _) => TrackNormalRect();
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) _maximized = WindowState == WindowState.Maximized; };
    }

    void ApplySavedBounds()
    {
        if (_savedBounds == null) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        var (areas, primary) = ScreenAreas.WorkAreas();
        var r = WindowFit.Fit(_savedBounds, areas, primary);
        // Dos veces: si el monitor tiene otra escala, la primera lo cambia de monitor (y WPF reescala) y la segunda deja
        // el tamaño exacto en píxeles.
        ScreenAreas.Move(hwnd, r);
        ScreenAreas.Move(hwnd, r);
        _normalRect = r;
        RestoredRect = r;
        if (_savedBounds.Maximized) WindowState = WindowState.Maximized;
        AppLog.Info($"Ventana: {r}{(_savedBounds.Maximized ? ", maximizada" : "")} (guardada {_savedBounds.Rect}; {areas.Count} monitor(es))");
    }

    /// <summary>El rectángulo «normal» (sin maximizar) en píxeles físicos: lo que se guarda al cerrar.</summary>
    void TrackNormalRect()
    {
        if (WindowState != WindowState.Normal) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && ScreenAreas.WindowRect(hwnd) is { Width: > 0, Height: > 0 } r) _normalRect = r;
    }

    void SaveBounds()
    {
        if (WindowState == WindowState.Normal) TrackNormalRect();
        if (_normalRect is not { } r) return;
        _vm.SaveWindowBounds(new WindowBounds { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height, Maximized = _maximized });
    }
}
