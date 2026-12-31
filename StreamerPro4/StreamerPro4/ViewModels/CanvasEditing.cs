using StreamerPro4.Core;

namespace StreamerPro4.ViewModels;

/// <summary>Los dos lienzos que se editan en la vista previa.</summary>
public enum CanvasKind { Horizontal, Vertical }

/// <summary>
/// Lo que la vista previa necesita de un lienzo para mover y cambiar el tamaño de las fuentes con el ratón.
/// El horizontal y el vertical lo implementan con las mismas reglas (pegar, esquinas, Shift libre); el vertical además
/// deja mover lo que se ve dentro de la región (el recorte) cuando la fuente llena su región.
/// </summary>
public interface ICanvasEditor
{
    CanvasKind Kind { get; }
    (int W, int H) CanvasSize { get; }
    LayoutRect VisibleRect(SourceVM s);
    SourceVM? HitTest(double x, double y);
    void SetVisibleRect(SourceVM s, LayoutRect visible, bool stretch, bool final);
    bool IsCircle(SourceVM s);
    bool IsStretch(SourceVM s);
    /// <summary>¿Arrastrar adentro mueve el recorte (y no la fuente)? Solo en el vertical, con la fuente llenando su región.</summary>
    bool PansCrop(SourceVM s);
    /// <summary>Mueve el recorte <paramref name="dx"/>, <paramref name="dy"/> (lienzo) desde <paramref name="startFocus"/>.</summary>
    void Pan(SourceVM s, (double X, double Y) startFocus, double dx, double dy, bool final);
    (double X, double Y) Focus(SourceVM s);
    /// <summary>¿Tiene tiradores en los lados? Cambian la forma sin deformar (en el horizontal, recortan).</summary>
    bool ResizesSides(SourceVM s);
    /// <summary>¿Los lados se agarran en toda la orilla, o solo en su tirador?</summary>
    bool GrabsEdges(SourceVM s);
    /// <summary>Empieza a arrastrar un lado; devuelve hasta dónde puede llegar. Con <paramref name="link"/> las franjas pegadas a ese lado se mueven también.</summary>
    (double Min, double Max) BeginSide(SourceVM s, int side, bool link);
    void SetSideRect(SourceVM s, LayoutRect visible, bool final);
    /// <summary>Proporción a la que se pega un lado al arrastrarlo: la de la imagen entera o cuadrada (0 = ninguna).</summary>
    double SideSnapAspect(SourceVM s);
    /// <summary>¿Se ve en este lienzo? (para escogerla y dibujarle los tiradores)</summary>
    bool Shows(SourceVM s);
}

/// <summary>El lienzo horizontal (el de siempre): pasa todo al estudio.</summary>
sealed class HorizontalEditor : ICanvasEditor
{
    readonly StudioViewModel _vm;
    public HorizontalEditor(StudioViewModel vm) { _vm = vm; }
    public CanvasKind Kind => CanvasKind.Horizontal;
    public (int W, int H) CanvasSize => Obs.ObsEngine.Canvas;
    public LayoutRect VisibleRect(SourceVM s) => _vm.VisibleRect(s);
    public SourceVM? HitTest(double x, double y) => _vm.HitTest(x, y);
    public void SetVisibleRect(SourceVM s, LayoutRect visible, bool stretch, bool final) => _vm.SetVisibleRect(s, visible, stretch, final);
    public bool IsCircle(SourceVM s) => s.Config.Style?.IsActive == true && s.Config.Style.IsCircle;
    public bool IsStretch(SourceVM s) => s.Config.Transform?.Stretch == true;
    public bool PansCrop(SourceVM s) => false;
    public void Pan(SourceVM s, (double X, double Y) startFocus, double dx, double dy, bool final) { }
    public (double X, double Y) Focus(SourceVM s) => (0.5, 0.5);
    public bool ResizesSides(SourceVM s) => _vm.ResizesSides(s);
    // A pantalla completa la orilla es la del lienzo: solo el tirador, para no recortar el juego sin querer al moverlo.
    public bool GrabsEdges(SourceVM s) => s.Config.Transform != null;
    public (double Min, double Max) BeginSide(SourceVM s, int side, bool link) => _vm.BeginSide(s, side);
    public void SetSideRect(SourceVM s, LayoutRect visible, bool final) => _vm.SetSideRect(s, visible, final);
    public double SideSnapAspect(SourceVM s) => IsStretch(s) ? 0 : 1; // recortando, se pega al quedar cuadrada
    public bool Shows(SourceVM s) => s.InHorizontal && s.Obs != null && !s.Config.IsAudioOnly;
}
