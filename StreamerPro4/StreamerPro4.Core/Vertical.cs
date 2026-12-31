using System.Text.Json.Serialization;

namespace StreamerPro4.Core;

/// <summary>
/// Qué lienzos salen: solo el horizontal (de fábrica, como siempre), los dos a la vez, o solo el vertical (9:16).
/// En «Horizontal» el lienzo vertical y su codificador no existen (costo cero); en «Vertical» no hay codificador horizontal.
/// </summary>
public enum OutputFormat { Horizontal, Both, Vertical }

public static class OutputFormats
{
    public const string Horizontal = "horizontal", Both = "ambos", Vertical = "vertical";

    public static OutputFormat Parse(string? s) => s switch
    {
        Both => OutputFormat.Both,
        Vertical => OutputFormat.Vertical,
        _ => OutputFormat.Horizontal,
    };

    public static string ToId(OutputFormat f) => f switch
    {
        OutputFormat.Both => Both,
        OutputFormat.Vertical => Vertical,
        _ => Horizontal,
    };

    public static bool HasHorizontal(this OutputFormat f) => f != OutputFormat.Vertical;
    public static bool HasVertical(this OutputFormat f) => f != OutputFormat.Horizontal;
}

/// <summary>Plantillas del vertical (el lienzo de 1080×1920).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VerticalTemplate
{
    /// <summary>Cámara arriba (un tercio) y el juego abajo (dos tercios). La de fábrica.</summary>
    CameraTop,
    /// <summary>El juego arriba (dos tercios) y la cámara abajo (un tercio).</summary>
    GameTop,
    /// <summary>Mitad y mitad: el juego arriba, la cámara abajo.</summary>
    Split,
    /// <summary>El juego llena todo y la cámara flota en una burbuja.</summary>
    Floating,
    /// <summary>Solo el juego, lleno.</summary>
    GameOnly,
    /// <summary>Cámara arriba (un tercio), el juego completo en el medio (16:9 a todo el ancho, sin cortar) y abajo un
    /// espacio libre para un panel, una imagen o el chat del teléfono. La de fábrica en las escenas nuevas.</summary>
    CameraGamePanel,
}

/// <summary>
/// Dónde va una fuente en el vertical. Es aparte de su sitio en el horizontal (cada lienzo tiene el suyo) y apunta a la
/// misma fuente: la captura es una sola.
/// </summary>
public sealed class VerticalItem
{
    public string SourceId { get; set; } = "";
    /// <summary>Se ve en el vertical (la fuente además tiene que estar prendida en la lista).</summary>
    public bool Visible { get; set; } = true;
    /// <summary>La región que ocupa (fracciones del lienzo vertical). Falta = todo el lienzo.</summary>
    public SourceTransform? Transform { get; set; }
    /// <summary>
    /// Llenar la región recortando lo que sobra (el juego de 16:9 en una franja ancha o en todo el 9:16).
    /// Apagado = cabe entero sin deformar (con barras). Con estilo no se recorta (el recorte cortaría la forma y la sombra).
    /// </summary>
    public bool Fill { get; set; } = true;
    /// <summary>Qué parte se ve al recortar: 0 = izquierda/arriba, 0.5 = el centro (de fábrica), 1 = derecha/abajo.</summary>
    public double FocusX { get; set; } = 0.5;
    public double FocusY { get; set; } = 0.5;
    /// <summary>Forma, sombra y borde en el vertical (aparte del horizontal). Falta = sin estilo.</summary>
    public SourceStyle? Style { get; set; }
    /// <summary>
    /// Marco de otra fuente (el id de la cámara): ocupa siempre lo mismo que ella, estirado, y se mueve con ella.
    /// null = una fuente normal.
    /// </summary>
    public string? FrameOf { get; set; }

    public VerticalItem Clone() => new()
    {
        FrameOf = FrameOf, SourceId = SourceId, Visible = Visible, Transform = Transform?.Clone(), Fill = Fill, FocusX = FocusX, FocusY = FocusY, Style = Style?.Clone(),
    };
}

/// <summary>El vertical de una escena: la plantilla escogida (null = acomodado a mano) y dónde va cada fuente.</summary>
public sealed class VerticalLayout
{
    public VerticalTemplate? Template { get; set; } = VerticalTemplate.CameraTop;
    /// <summary>Proporción (ancho/alto) del juego con que se midió su franja en «Cámara + juego completo + panel». null = 16:9.</summary>
    public double? GameAspect { get; set; }
    public List<VerticalItem> Items { get; set; } = new();

    public VerticalItem? Get(string sourceId) => Items.FirstOrDefault(i => i.SourceId == sourceId);

    public VerticalLayout Normalize()
    {
        Items ??= new();
        if (GameAspect is { } a && !(double.IsFinite(a) && a > 0)) GameAspect = null;
        Items.RemoveAll(i => i == null || string.IsNullOrEmpty(i.SourceId));
        foreach (var i in Items)
        {
            i.Transform = i.Transform?.Normalized();
            i.Style = i.Style?.Normalize();
            i.FocusX = Clamp01(i.FocusX);
            i.FocusY = Clamp01(i.FocusY);
        }
        // Una sola entrada por fuente.
        Items = Items.GroupBy(i => i.SourceId).Select(g => g.First()).ToList();
        return this;
    }

    static double Clamp01(double v) => double.IsNaN(v) || double.IsInfinity(v) ? 0.5 : Math.Clamp(v, 0, 1);
}

/// <summary>Cuentas del vertical (sin libobs ni interfaz: se prueban solas).</summary>
public static class VerticalMath
{
    public const int Width = 1080, Height = 1920;
    /// <summary>Alto de la franja del juego completo: 16:9 a todo el ancho (608 de 1920).</summary>
    public const double GameBand = Width * 9.0 / 16.0 / Height;
    /// <summary>Lo más alto que puede ser la franja del juego: hasta el borde de abajo.</summary>
    const double MaxGameBand = 2.0 / 3.0;

    /// <summary>Alto de la franja (fracción del lienzo) para que un juego de esa proporción se vea completo a todo el ancho.</summary>
    public static double BandFor(double? gameAspect) =>
        gameAspect is { } a && double.IsFinite(a) && a > 0 ? Math.Clamp(Width / a / Height, MinBand / Height, MaxGameBand) : GameBand;

    /// <summary>¿El juego es tan alto que ni así cabe a todo el ancho? Entonces va entero dentro de la franja, sin recortar.</summary>
    static bool TallerThanBand(double? gameAspect) => gameAspect is { } a && a > 0 && Width / a / Height > MaxGameBand + 1e-6;

    /// <summary>
    /// Ya se sabe cuánto mide el juego (la captura tarda en dar imagen, o cambió de resolución): su franja toma su proporción,
    /// solo si la plantilla sigue como salió (lo acomodado a mano no se toca). true si cambió algo.
    /// </summary>
    public static bool FitGameBand(VerticalLayout layout, IList<SourceConfig> sources, int sw, int sh)
    {
        if (sw <= 0 || sh <= 0 || layout.Template != VerticalTemplate.CameraGamePanel) return false;
        double aspect = (double)sw / sh;
        if (Math.Abs(aspect - (layout.GameAspect ?? 16.0 / 9.0)) < 0.005 || Match(layout, sources) == null) return false;
        var camera = FindCamera(sources);
        if (FindGame(sources, camera) is not { } game || layout.Get(game.Id) is not { } item) return false;
        layout.GameAspect = aspect;
        item.Transform = T(Regions(VerticalTemplate.CameraGamePanel, camera != null, aspect).Game!.Value);
        if (TallerThanBand(aspect)) item.Fill = false;
        return true;
    }

    /// <summary>Lo menos que puede medir una franja al arrastrar la línea entre dos (píxeles del lienzo).</summary>
    public const double MinBand = 96;

    /// <summary>Burbuja de la cámara en «Juego completo + cámara flotante»: 42 % del ancho, arriba a la izquierda
    /// (lejos de los botones de TikTok, que van a la derecha, y del texto, que va abajo).</summary>
    public const double BubbleSize = 0.42, BubbleMarginX = 0.045, BubbleTop = 0.11;

    /// <summary>La cámara de la escena: la primera fuente «Cámara»; si no hay, la primera con estilo (una cámara de video).</summary>
    public static SourceConfig? FindCamera(IEnumerable<SourceConfig> sources)
    {
        var visual = sources.Where(s => !s.IsAudioOnly).ToList();
        return visual.FirstOrDefault(s => s.Kind == SourceKind.Camera)
            ?? visual.FirstOrDefault(s => s.Style?.IsActive == true && s.Kind is SourceKind.Media);
    }

    /// <summary>El juego: lo que va a pantalla completa en el horizontal (juego, pantalla, ventana o video), el de más abajo
    /// con más área si hay varios.</summary>
    public static SourceConfig? FindGame(IEnumerable<SourceConfig> sources, SourceConfig? camera)
    {
        var candidates = sources.Where(s => !s.IsAudioOnly && s != camera && !Titles.Is(s) && !ChatPanel.Is(s) && !InfoBar.Is(s)
            && s.Kind is SourceKind.Game or SourceKind.Monitor or SourceKind.Window or SourceKind.Media or SourceKind.Image).ToList();
        if (candidates.Count == 0) return null;
        // Lo que el público ve de fondo en el horizontal: la más grande que se ve; entre las casi igual de grandes, la de
        // más arriba en la lista (la que tapa a las otras). Las imágenes (capas con transparencia) solo si no hay otra.
        var visible = candidates.Where(s => s.Visible).ToList();
        if (visible.Count > 0) candidates = visible;
        var real = candidates.Where(s => !Overlays.Is(s)).ToList();
        if (real.Count > 0) candidates = real;
        static double Area(SourceConfig s) => s.Transform == null ? 1.0 : s.Transform.W * s.Transform.H;
        double best = candidates.Max(Area);
        return candidates.First(s => Area(s) >= best * 0.9 - 1e-6); // la lista va de arriba hacia abajo
    }

    /// <summary>Regiones (fracciones del lienzo vertical) de la cámara y del juego en una plantilla. null = no sale.</summary>
    public static (LayoutRect? Camera, LayoutRect? Game) Regions(VerticalTemplate t, bool hasCamera, double? gameAspect = null)
    {
        const double third = 1.0 / 3.0;
        // El juego se queda en su franja aunque todavía no haya cámara (así su sitio de arriba la espera).
        if (t == VerticalTemplate.CameraGamePanel)
            return (hasCamera ? new LayoutRect(0, 0, 1, third) : null, new LayoutRect(0, third, 1, BandFor(gameAspect)));
        if (!hasCamera) return (null, new LayoutRect(0, 0, 1, 1));
        return t switch
        {
            VerticalTemplate.CameraTop => (new LayoutRect(0, 0, 1, third), new LayoutRect(0, third, 1, 1 - third)),
            VerticalTemplate.GameTop => (new LayoutRect(0, 1 - third, 1, third), new LayoutRect(0, 0, 1, 1 - third)),
            VerticalTemplate.Split => (new LayoutRect(0, 0.5, 1, 0.5), new LayoutRect(0, 0, 1, 0.5)),
            VerticalTemplate.Floating => (Bubble(), new LayoutRect(0, 0, 1, 1)),
            _ => (null, new LayoutRect(0, 0, 1, 1)),
        };
    }

    /// <summary>La burbuja de la cámara, en fracciones (cuadrada en píxeles: alto = ancho × 1080/1920).</summary>
    public static LayoutRect Bubble()
    {
        double w = BubbleSize, h = BubbleSize * Width / Height;
        return new LayoutRect(BubbleMarginX, BubbleTop, w, h);
    }

    /// <summary>
    /// ¿Esta imagen es el marco de la cámara? En el horizontal ocupa casi lo mismo que ella (al menos 60 % en común).
    /// </summary>
    public static bool LooksLikeFrame(SourceConfig s, SourceConfig? camera)
    {
        if (s.Kind != SourceKind.Image || Titles.Is(s) || ChatPanel.Is(s) || InfoBar.Is(s) || s.Transform is not { } a || camera?.Transform is not { } b) return false;
        double w = Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X), h = Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y);
        if (w <= 0 || h <= 0) return false;
        double common = w * h, all = a.W * a.H + b.W * b.H - common;
        return all > 0 && common / all >= 0.6;
    }

    /// <summary>Dónde entra un recorte del juego nuevo: en el panel de abajo si la plantilla lo tiene; si no, donde menos tapa.</summary>
    public static SourceTransform CropSpot(VerticalTemplate t, double aspect, double? gameAspect = null)
    {
        double panel = 1.0 / 3.0 + BandFor(gameAspect) + 0.02, free = 0.98 - panel; // el espacio libre debajo del juego
        var box = t switch
        {
            VerticalTemplate.CameraGamePanel when free >= 0.1 => new LayoutRect(0.04 * Width, panel * Height, 0.92 * Width, Math.Min(0.27, free) * Height),
            VerticalTemplate.CameraTop => new LayoutRect(0.04 * Width, (1.0 / 3.0 + 0.015) * Height, 0.4 * Width, 0.2 * Height),
            VerticalTemplate.Floating => new LayoutRect(0.55 * Width, BubbleTop * Height, 0.4 * Width, 0.2 * Height),
            _ => new LayoutRect(0.04 * Width, 0.08 * Height, 0.4 * Width, 0.2 * Height),
        };
        return SourceTransform.FromCanvas(LayoutMath.Fit(box, aspect), Width, Height);
    }

    /// <summary>El recuadro con otra proporción: mismo centro y más o menos el mismo tamaño, sin crecer a lo alto (taparía la franja de arriba) ni salirse del lienzo.</summary>
    public static SourceTransform Reaspect(LayoutRect r, double aspect)
    {
        double area = Math.Max(1, r.W * r.H), w = Math.Sqrt(area * aspect), h = w / aspect;
        double k = Math.Min(1, Math.Min(Width / w, Math.Min(Height, Math.Max(1, r.H)) / h));
        w *= k; h *= k;
        double x = Math.Clamp(r.CenterX - w / 2, 0, Width - w), y = Math.Clamp(r.CenterY - h / 2, 0, Height - h);
        return SourceTransform.FromCanvas(new LayoutRect(x, y, w, h), Width, Height);
    }

    /// <summary>El círculo es el estilo «Círculo» de siempre; las demás formas van limpias.</summary>
    public static SourceStyle? CropStyle(string shape) => shape == GameCrop.Circle ? SourceStyle.Preset(SourceStyle.PresetCircle) : null;

    static SourceTransform T(LayoutRect r) => new() { X = r.X, Y = r.Y, W = r.W, H = r.H };

    /// <summary>
    /// Arma el vertical de una escena con una plantilla. Lo que no es cámara ni juego: el fondo de color llena todo;
    /// lo demás (logos, imágenes) queda en el mismo sitio proporcional que en el horizontal, sin recortar.
    /// Del vertical anterior se guarda el punto de recorte de cada fuente (no se pierde lo que se afinó).
    /// </summary>
    public static VerticalLayout Build(VerticalTemplate t, IList<SourceConfig> sources, VerticalLayout? previous = null, double? gameAspect = null)
    {
        var camera = FindCamera(sources);
        var game = FindGame(sources, camera);
        var (camR, gameR) = Regions(t, camera != null, gameAspect ??= previous?.GameAspect);
        var layout = new VerticalLayout { Template = t, GameAspect = gameAspect };
        foreach (var s in sources.Where(s => !s.IsAudioOnly))
        {
            var old = previous?.Get(s.Id);
            var item = new VerticalItem { SourceId = s.Id, FocusX = old?.FocusX ?? 0.5, FocusY = old?.FocusY ?? 0.5 };
            // El acercamiento del vertical tampoco se pierde al cambiar de plantilla (sin forma: «Limpia» acercada).
            if (old?.Style is { IsZoomed: true } oz) item.Style = SourceStyle.Preset(SourceStyle.PresetClean).WithFraming(oz);
            if (s.Kind == SourceKind.Crop)
            {
                // El mapa: donde se dejó; nuevo, en el espacio libre de la plantilla.
                item = old?.Clone() ?? new VerticalItem
                {
                    SourceId = s.Id, Fill = false, Style = CropStyle(GameCrop.ShapeOf(s)), Transform = CropSpot(t, GameCrop.AspectOf(s), gameAspect),
                };
            }
            else if (s == camera)
            {
                if (camR == null) { item.Visible = false; item.Transform = T(new LayoutRect(0, 0, 1, 1.0 / 3.0)); }
                else item.Transform = T(camR.Value);
                if (t == VerticalTemplate.Floating)
                {
                    item.Fill = false;
                    item.Style = new SourceStyle { Shape = StyleShapes.Circle, Shadow = true, Border = true, BorderColor = SourceStyle.CorilloOrange }.WithFraming(old?.Style);
                }
            }
            else if (s == game)
            {
                item.Transform = gameR is { } g && !(g.X == 0 && g.Y == 0 && g.W == 1 && g.H == 1) ? T(g) : null;
                if (t == VerticalTemplate.CameraGamePanel && TallerThanBand(gameAspect)) item.Fill = false;
            }
            else if (s.Kind == SourceKind.Color)
            {
                item.Transform = null;
            }
            else if (camera != null && (old != null ? old.FrameOf == camera.Id : LooksLikeFrame(s, camera)))
            {
                // El marco de la cámara va con ella; si la plantilla no tiene cámara, se esconde.
                item.FrameOf = camera.Id;
                item.Fill = false;
                item.Style = null;
                item.Transform = T(camR ?? new LayoutRect(0, 0, 1, 1.0 / 3.0));
                item.Visible = camR != null && (old == null || old.Visible || previous?.Get(camera.Id)?.Visible == false);
            }
            else if (old != null)
            {
                // Lo demás que ya se acomodó en el vertical se queda como estaba al cambiar de plantilla.
                item = old.Clone();
            }
            else if (Titles.Is(s))
            {
                // Un título se pone para leerse: entra visible y casi a todo el ancho, a la misma altura que en la escena.
                const double w = .94, h = w * 9 / 16 * Titles.Height / Titles.Width;
                double middle = s.Transform is { } st ? st.Y + st.H / 2 : .5;
                if (sources.Any(ChatPanel.Is)) middle *= .45; // el chat ocupa de la mitad para abajo: los títulos, encima
                item.Fill = false;
                item.Transform = new SourceTransform { X = (1 - w) / 2, Y = Math.Clamp(middle - h / 2, 0, 1 - h), W = w, H = h };
            }
            else if (ChatPanel.Is(s))
            {
                // El chat entra visible, centrado y en la mitad de abajo.
                const double w = .8, h = w * 9 / 16 * ChatPanel.Height / ChatPanel.Width;
                item.Fill = false;
                item.Transform = new SourceTransform { X = (1 - w) / 2, Y = .42, W = w, H = h };
            }
            else if (InfoBar.Is(s))
            {
                // A lo ancho del teléfono sus letras no se leerían: empieza escondida.
                const double w = .94;
                item.Fill = false;
                item.Visible = false;
                item.Transform = new SourceTransform { X = (1 - w) / 2, Y = .9, W = w, H = w * 9 / 16 * InfoBar.Height / InfoBar.Width };
            }
            else
            {
                // Logos y cosas chicas: en el mismo sitio proporcional. Lo grande que no es ni la cámara ni el juego (otro
                // video, una capa de pantalla completa) empieza escondido: en 9:16 taparía el juego. Se prende con el ojo
                // de la barra del vertical.
                item.Fill = false;
                item.Transform = s.Transform?.Clone();
                if (item.Transform != null) item.Transform.Stretch = false;
                double area = s.Transform == null ? 1.0 : s.Transform.W * s.Transform.H;
                if (area >= 0.25) item.Visible = false;
            }
            layout.Items.Add(item);
        }
        return layout;
    }

    /// <summary>
    /// Pone al día el vertical con las fuentes de la escena: las nuevas entran (la cámara o el juego según la plantilla;
    /// lo demás como en <see cref="Build"/>) y las que se borraron salen. true si cambió algo.
    /// </summary>
    public static bool Sync(VerticalLayout layout, IList<SourceConfig> sources)
    {
        bool changed = false;
        var ids = sources.Where(s => !s.IsAudioOnly).Select(s => s.Id).ToHashSet();
        if (layout.Items.RemoveAll(i => !ids.Contains(i.SourceId)) > 0) changed = true;
        // Se borró la cámara: su marco queda como una imagen normal, donde estaba.
        foreach (var i in layout.Items.Where(i => i.FrameOf != null && !ids.Contains(i.FrameOf))) { i.FrameOf = null; changed = true; }
        var missing = sources.Where(s => !s.IsAudioOnly && layout.Get(s.Id) == null).ToList();
        if (missing.Count == 0) return changed;
        var fresh = Build(layout.Template ?? VerticalTemplate.CameraTop, sources, layout);
        foreach (var s in missing)
        {
            var item = fresh.Get(s.Id)!;
            if (item.FrameOf != null && (layout.Get(item.FrameOf) ?? fresh.Get(item.FrameOf)) is { } host)
            {
                // El marco nuevo entra donde está la cámara ahora (no donde la pondría la plantilla).
                item.Transform = host.Transform?.Clone();
                item.Visible = host.Visible;
                layout.Items.Add(item);
                continue;
            }
            // Si la plantilla le daría a la fuente nueva el sitio del juego o de la cámara y ese sitio ya está ocupado
            // por otra, entra como las demás (proporcional, sin recortar) para no tapar lo que ya estaba.
            if (!Titles.Is(s) && !ChatPanel.Is(s) && !InfoBar.Is(s) && layout.Items.Any(i => i.Visible && SameRegion(i.Transform, item.Transform)))
            {
                item.Fill = false;
                item.Style = null;
                item.Transform = s.Transform?.Clone();
                if (item.Transform != null) item.Transform.Stretch = false;
                double area = s.Transform == null ? 1.0 : s.Transform.W * s.Transform.H;
                if (area >= 0.25) item.Visible = false;
            }
            layout.Items.Add(item);
        }
        return true;
    }

    static bool SameRegion(SourceTransform? a, SourceTransform? b)
    {
        if (a == null || b == null) return a == null && b == null;
        const double e = 1e-3;
        return Math.Abs(a.X - b.X) < e && Math.Abs(a.Y - b.Y) < e && Math.Abs(a.W - b.W) < e && Math.Abs(a.H - b.H) < e;
    }

    /// <summary>Una franja vecina que se mueve con la línea que se arrastra.</summary>
    /// <param name="Slides">Tiene espacio libre del otro lado: se corre sin cambiar de tamaño (hasta que lo llena).</param>
    public readonly record struct LinkedBand(string SourceId, LayoutRect Start, bool Slides);

    /// <summary>
    /// Las franjas pegadas a la orilla de arriba o de abajo (<see cref="LayoutMath.SideTop"/>, <see cref="LayoutMath.SideBottom"/>)
    /// de una fuente. Franja = va de lado a lado del lienzo y llena su región. Así la línea entre la cámara y el juego se
    /// arrastra como una sola, sin dejar huecos ni encimar.
    /// </summary>
    public static List<LinkedBand> LinkedBands(VerticalLayout layout, string sourceId, int side)
    {
        var found = new List<LinkedBand>();
        if (side is not (LayoutMath.SideTop or LayoutMath.SideBottom)) return found;
        if (layout.Get(sourceId) is not { } self || !IsBand(self)) return found;
        var r = RegionPx(self);
        double edge = side == LayoutMath.SideBottom ? r.Bottom : r.Y;
        foreach (var i in layout.Items)
        {
            if (i == self || !i.Visible || !IsBand(i)) continue;
            var n = RegionPx(i);
            if (Math.Abs((side == LayoutMath.SideBottom ? n.Y : n.Bottom) - edge) > BandTolerance) continue;
            double far = side == LayoutMath.SideBottom ? n.Bottom : n.Y;
            bool atBorder = side == LayoutMath.SideBottom ? far >= Height - BandTolerance : far <= BandTolerance;
            bool touched = layout.Items.Any(o => o != i && o != self && o.Visible && IsBand(o)
                && Math.Abs((side == LayoutMath.SideBottom ? RegionPx(o).Y : RegionPx(o).Bottom) - far) <= BandTolerance);
            found.Add(new LinkedBand(i.SourceId, n, !atBorder && !touched));
        }
        return found;
    }

    const double BandTolerance = 4;

    static bool IsBand(VerticalItem i)
    {
        if (!i.Fill || i.FrameOf != null || i.Style is { IsActive: true }) return false;
        var r = RegionPx(i);
        return Math.Abs(r.X) <= BandTolerance && Math.Abs(r.W - Width) <= BandTolerance && r.H < Height - BandTolerance;
    }

    /// <summary>Hasta dónde puede llegar la línea (píxeles del lienzo) sin aplastar a las vecinas.</summary>
    public static (double Min, double Max) EdgeLimits(IReadOnlyList<LinkedBand> linked, int side)
    {
        double min = double.NegativeInfinity, max = double.PositiveInfinity;
        foreach (var b in linked)
        {
            if (side == LayoutMath.SideBottom) max = Math.Min(max, (b.Slides ? Height : b.Start.Bottom) - MinBand);
            else min = Math.Max(min, (b.Slides ? 0 : b.Start.Y) + MinBand);
        }
        return (min, max);
    }

    /// <summary>Dónde queda la franja vecina cuando la línea está en <paramref name="edge"/>.</summary>
    public static LayoutRect FollowEdge(LinkedBand b, int side, double edge)
    {
        if (side == LayoutMath.SideBottom)
        {
            double bottom = b.Slides ? Math.Min(Height, edge + b.Start.H) : b.Start.Bottom;
            return new LayoutRect(b.Start.X, edge, b.Start.W, bottom - edge);
        }
        double top = b.Slides ? Math.Max(0, edge - b.Start.H) : b.Start.Y;
        return new LayoutRect(b.Start.X, top, b.Start.W, edge - top);
    }

    /// <summary>La región de una fuente en píxeles del lienzo vertical.</summary>
    public static LayoutRect RegionPx(VerticalItem item) =>
        item.Transform?.ToCanvas(Width, Height) ?? new LayoutRect(0, 0, Width, Height);

    /// <summary>
    /// Recorte (píxeles de la fuente) para que una fuente de <paramref name="sw"/>×<paramref name="sh"/> llene una región de
    /// proporción <paramref name="regionAspect"/> (ancho/alto) sin deformarse. El foco escoge qué parte se ve.
    /// </summary>
    public static (int L, int T, int R, int B) FillCrop(int sw, int sh, double regionAspect, double focusX, double focusY)
    {
        if (sw <= 0 || sh <= 0 || regionAspect <= 0 || double.IsNaN(regionAspect)) return (0, 0, 0, 0);
        double sa = (double)sw / sh;
        if (Math.Abs(sa - regionAspect) < 1e-4) return (0, 0, 0, 0);
        if (sa > regionAspect)
        {
            int keep = Math.Max(1, (int)Math.Round(sh * regionAspect));
            int total = sw - keep;
            int l = (int)Math.Round(total * Math.Clamp(focusX, 0, 1));
            return (l, 0, total - l, 0);
        }
        else
        {
            int keep = Math.Max(1, (int)Math.Round(sw / regionAspect));
            int total = sh - keep;
            int t = (int)Math.Round(total * Math.Clamp(focusY, 0, 1));
            return (0, t, 0, total - t);
        }
    }

    /// <summary>
    /// Mover lo que se ve dentro de la región (arrastrar el juego): <paramref name="dx"/>, <paramref name="dy"/> en píxeles
    /// del lienzo. Arrastrar a la derecha enseña lo que estaba a la izquierda (como mover una foto detrás de un marco).
    /// </summary>
    public static (double FocusX, double FocusY) PanFocus(double focusX, double focusY, double dx, double dy, LayoutRect region, int sw, int sh)
    {
        if (sw <= 0 || sh <= 0 || region.W <= 0 || region.H <= 0) return (focusX, focusY);
        var (l, t, r, b) = FillCrop(sw, sh, region.W / region.H, 0.5, 0.5);
        int totalX = l + r, totalY = t + b;
        // Píxeles de la fuente por píxel del lienzo (lo que queda visible llena la región).
        double scale = totalX > 0 ? sh / region.H : sw / region.W;
        double fx = totalX > 0 ? Math.Clamp(focusX - dx * scale / totalX, 0, 1) : focusX;
        double fy = totalY > 0 ? Math.Clamp(focusY - dy * scale / totalY, 0, 1) : focusY;
        return (fx, fy);
    }

    /// <summary>Qué plantilla es el vertical ahora (para marcar el botón); null si se acomodó a mano.</summary>
    public static VerticalTemplate? Match(VerticalLayout layout, IList<SourceConfig> sources)
    {
        if (layout.Template is not { } t) return null;
        var built = Build(t, sources, layout);
        foreach (var b in built.Items)
        {
            var cur = layout.Get(b.SourceId);
            if (cur == null) return null;
            if (cur.FrameOf != null) continue; // el marco va donde vaya la cámara
            if (!SameRect(cur.Transform, b.Transform) || cur.Visible != b.Visible) return null;
        }
        return t;
    }

    static bool SameRect(SourceTransform? a, SourceTransform? b)
    {
        var ra = a == null ? new LayoutRect(0, 0, 1, 1) : new LayoutRect(a.X, a.Y, a.W, a.H);
        var rb = b == null ? new LayoutRect(0, 0, 1, 1) : new LayoutRect(b.X, b.Y, b.W, b.H);
        const double tol = 0.004;
        return Math.Abs(ra.X - rb.X) < tol && Math.Abs(ra.Y - rb.Y) < tol && Math.Abs(ra.W - rb.W) < tol && Math.Abs(ra.H - rb.H) < tol;
    }
}

/// <summary>Un destino del vertical (uno a la vez).</summary>
public sealed record VerticalDestinationInfo(string Id, string Name, string Server, bool ServerEditable, bool NeedsKey)
{
    public override string ToString() => Name;
}

/// <summary>Destinos del vertical. Las claves van en AppSettings.ProtectedKeys con el id «vertical-…» (cifradas con DPAPI).</summary>
public static class VerticalDestinations
{
    public const string Corillo = "corillo", TikTok = "tiktok", YouTube = "youtube", Instagram = "instagram", Custom = "custom";
    /// <summary>«No transmitir (solo grabar)»: el vertical no sale a ninguna plataforma; se graba en la PC (<see cref="Recording"/>).</summary>
    public const string Record = "grabar";
    public const string KeyPrefix = "vertical-";

    /// <summary>
    /// Corillo: el mismo canal con «_v» y la misma clave (automático). TikTok: servidor y clave de LIVE Studio o del
    /// panel de creador (cambian en cada transmisión). YouTube: la clave de una transmisión vertical (Shorts).
    /// Instagram: Live Producer de Meta (RTMPS).
    /// </summary>
    public static readonly IReadOnlyList<VerticalDestinationInfo> All = new[]
    {
        new VerticalDestinationInfo(Corillo, "Corillo", AppSettings.CorilloServer, false, false),
        new VerticalDestinationInfo(TikTok, "TikTok", "", true, true),
        new VerticalDestinationInfo(YouTube, "YouTube", "rtmp://a.rtmp.youtube.com/live2", false, true),
        new VerticalDestinationInfo(Instagram, "Instagram / Facebook", "rtmps://live-api-s.facebook.com:443/rtmp", false, true),
        new VerticalDestinationInfo(Custom, "Personalizado", "", true, true),
        new VerticalDestinationInfo(Record, "No transmitir (solo grabar)", "", false, false),
    };

    public static VerticalDestinationInfo Get(string? id) =>
        All.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static string KeyId(string destinationId) => KeyPrefix + Get(destinationId).Id;

    /// <summary>
    /// Servidor y canal del vertical. Corillo: el servidor del horizontal si es de corillo.live (así el canal de pruebas
    /// manda a «pruebas/…_v») y el canal con «_v». Los demás: el servidor fijo o el que se pegó, sin canal.
    /// </summary>
    public static (string Server, string Channel) Resolve(AppSettings s)
    {
        var d = Get(s.VerticalPlatform);
        if (d.Id == Record) return ("", "");
        if (d.Id == Corillo)
        {
            string server = Platforms.IsCorillo(s.ServerUrl) ? StreamTarget.NormalizeServer(StreamTarget.UpgradeCorillo(s.ServerUrl)) : AppSettings.CorilloServer;
            string ch = (s.Channel ?? "").Trim().Trim('/');
            return (server, ch.Length == 0 ? "" : ch + "_v");
        }
        string srv = d.ServerEditable ? StreamTarget.NormalizeServer(s.VerticalServers?.GetValueOrDefault(d.Id) ?? "") : StreamTarget.NormalizeServer(d.Server);
        return (srv, "");
    }

    /// <summary>Lo que se muestra en el panel (sin clave): «katatonia_v» en Corillo, el servidor corto en los demás.</summary>
    public static string ShortText(AppSettings s)
    {
        var d = Get(s.VerticalPlatform);
        if (d.Id == Record) return "sin transmitir";
        var (server, channel) = Resolve(s);
        if (d.Id == Corillo)
        {
            string app = Uri.TryCreate(server, UriKind.Absolute, out var u) ? u.AbsolutePath.Trim('/') : "live";
            string ch = channel.Length > 0 ? channel : "—";
            return app is "" or "live" ? ch : $"{app}/{ch}";
        }
        if (server.Length == 0) return "—";
        int i = server.IndexOf("://", StringComparison.Ordinal);
        return i >= 0 ? server[(i + 3)..] : server;
    }
}
