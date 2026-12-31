namespace StreamerPro4.Core;

/// <summary>
/// Dónde va una fuente en el lienzo: el rectángulo que se ve (lo que encierran los tiradores), en fracciones del lienzo
/// (0..1), así sigue en su sitio si se cambia el lienzo de 1080p a 720p. Falta (null) = pantalla completa, ajustada al
/// lienzo sin deformar (como siempre).
/// </summary>
public sealed class SourceTransform
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 1;
    public double H { get; set; } = 1;
    /// <summary>Tamaño libre (con Shift): se estira sin guardar la proporción.</summary>
    public bool Stretch { get; set; }

    public LayoutRect ToCanvas(double canvasW, double canvasH) => new(X * canvasW, Y * canvasH, W * canvasW, H * canvasH);

    public static SourceTransform FromCanvas(LayoutRect r, double canvasW, double canvasH, bool stretch = false) => new()
    {
        X = r.X / canvasW, Y = r.Y / canvasH, W = r.W / canvasW, H = r.H / canvasH, Stretch = stretch,
    };

    public SourceTransform Clone() => new() { X = X, Y = Y, W = W, H = H, Stretch = Stretch };

    /// <summary>Valores raros (archivo editado a mano): null = pantalla completa.</summary>
    public SourceTransform? Normalized()
    {
        bool ok(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
        if (!ok(X) || !ok(Y) || !ok(W) || !ok(H) || W < 0.005 || H < 0.005 || W > 20 || H > 20 || Math.Abs(X) > 20 || Math.Abs(Y) > 20) return null;
        return this;
    }
}

/// <summary>Formas de la cámara.</summary>
public static class StyleShapes
{
    public const string Square = "square", Rounded = "rounded", Circle = "circle";
}

/// <summary>Cómo se mueve el borde.</summary>
public static class BorderAnims
{
    public const string None = "no", Aurora = "aurora", Light = "luz", TwoColors = "colores", Voice = "voz",
        Fire = "fuego", Neon = "neon", Rainbow = "arcoiris", Electric = "electrico",
        Combat = "combate", Night = "nocturno";
    /// <summary>En orden: el índice es el número que recibe el efecto de la tarjeta de video.</summary>
    public static readonly string[] All = { None, Aurora, Light, TwoColors, Voice, Fire, Neon, Rainbow, Electric, Combat, Night };
    /// <summary>Los que traen sus propios colores: el color del borde no los cambia.</summary>
    public static bool UsesColor(string anim) => anim is not (Fire or Rainbow or Combat or Night);
}

public static class AuroraPalettes
{
    public const string Classic = "clasica", Corillo = "corillo", StreamerPro = "streamerpro", Own = "propia";
}

/// <summary>
/// Estilo de una fuente (la cámara): forma, sombra y borde. Lo dibuja un solo efecto de la tarjeta de video
/// (filtro «sp4_estilo»). Falta (null) o «Limpia» (cuadrada, sin sombra ni borde) = sin filtro: no cuesta nada.
/// </summary>
public sealed class SourceStyle
{
    public const string CorilloOrange = "#FF5A1F";
    public const double MinRadius = 0.02, MaxRadius = 0.5, DefaultRadius = 0.12;
    public const double MinBorder = 1, MaxBorder = 24, DefaultBorder = 6;

    public string Shape { get; set; } = StyleShapes.Rounded;
    /// <summary>Esquinas: fracción del lado más corto (0.5 = lados redondos).</summary>
    public double Radius { get; set; } = DefaultRadius;
    public bool Shadow { get; set; } = true;
    /// <summary>Suavidad de la sombra, 0..1.</summary>
    public double Softness { get; set; } = 0.5;
    public bool Border { get; set; }
    /// <summary>Grosor del borde en píxeles de un lienzo de 1080 de alto (en 720p sale proporcional).</summary>
    public double BorderWidth { get; set; } = DefaultBorder;
    /// <summary>#RRGGBB.</summary>
    public string BorderColor { get; set; } = CorilloOrange;

    // ---- borde animado (falta en un escenas.json viejo = quieto, como siempre)

    public const string SecondDefault = "#A855F7";
    public const double MinSpeed = 0.2, MaxSpeed = 3, DefaultGlow = 0.6;
    /// <summary>Hasta dónde llega el resplandor al 100 %, en fracción del lado corto.</summary>
    public const double MaxGlowFraction = 0.14;

    /// <summary>Uno de <see cref="BorderAnims"/>.</summary>
    public string BorderAnim { get; set; } = BorderAnims.None;
    /// <summary>Colores de la aurora: uno de <see cref="AuroraPalettes"/>.</summary>
    public string AuroraColors { get; set; } = AuroraPalettes.Classic;
    /// <summary>Segundo color (#RRGGBB) de «Dos colores» y de la aurora con colores propios.</summary>
    public string BorderColor2 { get; set; } = SecondDefault;
    /// <summary>1 = normal.</summary>
    public double AnimSpeed { get; set; } = 1;
    /// <summary>Intensidad del resplandor hacia afuera, 0..1 (0 = solo el borde).</summary>
    public double AnimGlow { get; set; } = DefaultGlow;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsAnimated => Border && BorderAnim != BorderAnims.None;

    /// <summary>Cuánto sale el resplandor por fuera de la forma, en fracción del lado corto.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double GlowFraction => IsAnimated ? MaxGlowFraction * Math.Clamp(AnimGlow, 0, 1) : 0;

    /// <summary>Los tres colores que usa la animación escogida.</summary>
    public (string A, string B, string C) AnimPalette() => BorderAnim == BorderAnims.Fire ? ("#D61A00", "#FF7A00", "#FFE48A")
        : BorderAnim == BorderAnims.Combat ? ("#FF6A1A", "#8CC4E8", "#FFC46B")
        : BorderAnim == BorderAnims.Night ? ("#43FF64", "#0B6B2C", "#DDFFD6")
        : BorderAnim != BorderAnims.Aurora ? (BorderColor, BorderColor2, BorderColor)
        : AuroraColors switch
        {
            AuroraPalettes.Corillo => (CorilloOrange, "#FF2D8A", "#8B3DFF"),
            AuroraPalettes.StreamerPro => ("#FF5A1F", "#2458FF", "#FFFFFF"), // los del logo
            AuroraPalettes.Own => (BorderColor, BorderColor2, BorderColor),
            _ => ("#2FF29B", "#22C8F5", "#9B5CFF"),
        };

    /// <summary>Lleva el borde de <paramref name="from"/> (color, grosor y animación): escoger otra forma no lo pierde.</summary>
    public SourceStyle WithBorderOf(SourceStyle? from)
    {
        if (from == null) return this;
        BorderColor = from.BorderColor; BorderWidth = from.BorderWidth; BorderAnim = from.BorderAnim; AuroraColors = from.AuroraColors;
        BorderColor2 = from.BorderColor2; AnimSpeed = from.AnimSpeed; AnimGlow = from.AnimGlow;
        return this;
    }

    /// <summary>
    /// Acercar dentro de la forma (1 = como siempre, hasta 3). Falta en un escenas.json viejo = 1. Con «Limpia» se hace
    /// con el recorte (crop) del elemento de la escena, gratis; con forma, en el mismo paso del filtro de estilo.
    /// </summary>
    public double Zoom { get; set; } = 1;
    /// <summary>Qué parte de la fuente queda en el centro de lo que se ve (fracciones de la fuente; 0.5, 0.5 = el centro).</summary>
    public double FocusX { get; set; } = 0.5;
    public double FocusY { get; set; } = 0.5;

    /// <summary>
    /// Proporción (ancho/alto) de lo que se ve: recortar por los lados sin deformar; 1 = «Cuadrado». 0 = la fuente entera (falta
    /// en un escenas.json viejo). El círculo no la mira (siempre es 1), pero la guarda por si se vuelve a otra forma. Con
    /// «Limpia» también es el recorte del elemento: sin filtro.
    /// </summary>
    public double ViewAspect { get; set; }
    public const double MinView = 1 / 200.0, MaxView = 200;

    /// <summary>¿Enseña solo una parte de la fuente? (acercada o recortada por los lados)</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsFramed => IsZoomed || ViewAspect > 0;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsSquareView => Math.Abs(ViewAspect - 1) < 0.005;

    /// <summary>¿Está acercada? (un poquito más de 1: lo que no se nota no cuesta nada)</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsZoomed => Zoom > ZoomMath.Min + 1e-4;

    /// <summary>Necesita el filtro (si no, la fuente se dibuja como siempre, sin pasos de más).</summary>
    public bool IsActive => Shape is StyleShapes.Rounded or StyleShapes.Circle || Shadow || Border;
    public bool IsCircle => Shape == StyleShapes.Circle;

    /// <summary>
    /// Espacio alrededor para que quepa la sombra, en fracción del lado corto: su corrimiento más tres veces su
    /// desenfoque (más allá es invisible). Sin sombra, nada. Menos espacio = menos píxeles que dibujar. El resplandor
    /// del borde animado también tiene que caber.
    /// </summary>
    public double PadFraction => Math.Max(Shadow ? 0.08 + 0.28 * Math.Clamp(Softness, 0, 1) : 0.0, GlowFraction);

    public SourceStyle Clone() => (SourceStyle)MemberwiseClone();

    public SourceStyle Normalize()
    {
        if (Shape is not (StyleShapes.Square or StyleShapes.Rounded or StyleShapes.Circle)) Shape = StyleShapes.Rounded;
        Radius = Clamp(Radius, MinRadius, MaxRadius, DefaultRadius);
        Softness = Clamp(Softness, 0, 1, 0.5);
        BorderWidth = Clamp(BorderWidth, MinBorder, MaxBorder, DefaultBorder);
        if (!TryParseColor(BorderColor, out _, out _, out _)) BorderColor = CorilloOrange;
        if (!TryParseColor(BorderColor2, out _, out _, out _)) BorderColor2 = SecondDefault;
        if (!BorderAnims.All.Contains(BorderAnim)) BorderAnim = BorderAnims.None;
        if (AuroraColors is not (AuroraPalettes.Classic or AuroraPalettes.Corillo or AuroraPalettes.StreamerPro or AuroraPalettes.Own)) AuroraColors = AuroraPalettes.Classic;
        AnimSpeed = Clamp(AnimSpeed, MinSpeed, MaxSpeed, 1);
        AnimGlow = Clamp(AnimGlow, 0, 1, DefaultGlow);
        Zoom = Clamp(Zoom, ZoomMath.Min, ZoomMath.Max, ZoomMath.Min);
        FocusX = Clamp(FocusX, 0, 1, 0.5);
        FocusY = Clamp(FocusY, 0, 1, 0.5);
        if (!(ViewAspect >= MinView && ViewAspect <= MaxView)) ViewAspect = 0;
        return this;
    }

    static double Clamp(double v, double lo, double hi, double def) => double.IsNaN(v) || double.IsInfinity(v) ? def : Math.Clamp(v, lo, hi);

    public static bool TryParseColor(string? hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string h = hex.Trim().TrimStart('#');
        if (h.Length != 6 || !uint.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out uint v)) return false;
        r = (byte)(v >> 16); g = (byte)(v >> 8); b = (byte)v;
        return true;
    }

    // ---- estilos de un clic

    public const string PresetClean = "limpia", PresetRounded = "redondeada", PresetCircle = "circulo", PresetCorillo = "borde", PresetSquare = "cuadrado";

    public static SourceStyle Preset(string id) => id switch
    {
        PresetClean => new SourceStyle { Shape = StyleShapes.Square, Shadow = false, Border = false },
        PresetSquare => new SourceStyle { Shape = StyleShapes.Square, Shadow = false, Border = false, ViewAspect = 1 },
        PresetCircle => new SourceStyle { Shape = StyleShapes.Circle, Shadow = true, Border = false },
        PresetCorillo => new SourceStyle { Shape = StyleShapes.Rounded, Shadow = true, Border = true, BorderWidth = DefaultBorder, BorderColor = CorilloOrange },
        _ => new SourceStyle(), // redondeada con sombra: lo de fábrica de una cámara nueva
    };

    /// <summary>Lleva el acercamiento y el encuadre de <paramref name="from"/> (escoger otro estilo no los pierde).</summary>
    public SourceStyle WithFraming(SourceStyle? from)
    {
        if (from != null) { Zoom = from.Zoom; FocusX = from.FocusX; FocusY = from.FocusY; }
        return this;
    }

    /// <summary>
    /// El recorte de los lados al escoger este estilo en vez de <paramref name="from"/>: se respeta, menos en «Cuadrado» (trae el
    /// suyo) y al pasar de una cuadrada a «Limpia» (que es la imagen con su forma).
    /// </summary>
    public SourceStyle WithViewOf(SourceStyle? from)
    {
        if (from == null || ViewAspect > 0 || !IsActive && from.IsSquareView) return this;
        ViewAspect = from.ViewAspect;
        return this;
    }

    /// <summary>Qué estilo de un clic es (o null si se afinó a mano).</summary>
    public string? MatchingPreset()
    {
        foreach (var id in new[] { PresetSquare, PresetClean, PresetRounded, PresetCircle, PresetCorillo })
        {
            var p = Preset(id);
            if (id == PresetSquare && !IsSquareView) continue;
            if (p.Shape == Shape && p.Shadow == Shadow && p.Border == Border && !IsAnimated
                && (Shape != StyleShapes.Rounded || Math.Abs(p.Radius - Radius) < 0.005)
                && (!Border || string.Equals(p.BorderColor, BorderColor, StringComparison.OrdinalIgnoreCase))) return id;
        }
        return null;
    }
}

/// <summary>
/// Acercar y encuadrar dentro de la forma. Todo en píxeles de la fuente: «vista» = lo que la forma enseña a 1× (la fuente
/// entera, o el cuadrado del centro en el círculo, o la franja del vertical); «ventana» = lo que se ve con el acercamiento
/// (la vista dividida por el zoom), con su centro en el foco y sin salirse nunca de la fuente.
/// </summary>
public static class ZoomMath
{
    public const double Min = 1.0, Max = 3.0;
    /// <summary>Cada paso de la rueda del ratón multiplica (o divide) el zoom por esto.</summary>
    public const double WheelStep = 1.1;

    /// <summary>
    /// Lo que la forma enseña a 1× (píxeles de la fuente): entera, el cuadrado del centro en el círculo, o lo más grande que
    /// quepa con la proporción del recorte. El filtro (StyleLook.View) usa la misma cuenta; una prueba lo comprueba.
    /// </summary>
    public static (int W, int H) View(int sw, int sh, SourceStyle? st) =>
        View(sw, sh, st?.IsCircle == true ? 1 : st?.ViewAspect ?? 0);

    public static (int W, int H) View(int sw, int sh, double aspect)
    {
        if (sw <= 0 || sh <= 0 || !(aspect > 0)) return (sw, sh);
        return (double)sw / sh > aspect
            ? (Math.Clamp((int)Math.Round(sh * aspect), 1, sw), sh)
            : (sw, Math.Clamp((int)Math.Round(sw / aspect), 1, sh));
    }

    /// <summary>
    /// De una ventana de la fuente (píxeles) a cómo se guarda: proporción (0 = la de la fuente), acercamiento y foco. El
    /// acercamiento es cuánto más grande se ve que lo más que cabe con esa proporción.
    /// </summary>
    public static (double Aspect, double Zoom, double X, double Y) FromWindow(double sw, double sh, LayoutRect w)
    {
        double aspect = w.W / w.H;
        // A menos de un píxel de la proporción de la fuente es la fuente entera (o acercada sin recorte).
        if (Math.Abs(w.W - w.H * sw / sh) < 1) aspect = 0;
        return (aspect, ClampZoom(Math.Min(sw / w.W, sh / w.H)), w.CenterX / sw, w.CenterY / sh);
    }

    /// <summary>
    /// Hasta dónde llega un lado al recortar (lienzo): hacia afuera, donde se acaba la fuente; hacia adentro, donde el
    /// acercamiento pasaría del máximo. <paramref name="rect"/> = dónde se ve ahora la ventana <paramref name="win"/>.
    /// </summary>
    public static (double Min, double Max) SideLimits(double sw, double sh, LayoutRect win, LayoutRect rect, int side)
    {
        bool vertical = side is LayoutMath.SideTop or LayoutMath.SideBottom;
        double k = vertical ? rect.H / win.H : rect.W / win.W; // píxeles del lienzo por píxel de la fuente
        double size = vertical ? sh : sw, other = vertical ? win.W / sw : win.H / sh;
        double px = other * Max >= 1 - 1e-6 ? 0 : size / Max;
        // Ni una raya: más fina que MinView (o MaxView) no se guarda y el recorte se perdería.
        px = Math.Max(px, Math.Max(2, (vertical ? win.W / SourceStyle.MaxView : win.H * SourceStyle.MinView) * 1.02));
        double least = Math.Min(px * k, vertical ? rect.H : rect.W);
        return side switch
        {
            LayoutMath.SideLeft => (rect.X - win.X * k, rect.Right - least),
            LayoutMath.SideTop => (rect.Y - win.Y * k, rect.Bottom - least),
            LayoutMath.SideRight => (rect.X + least, rect.X + (sw - win.X) * k),
            _ => (rect.Y + least, rect.Y + (sh - win.Y) * k),
        };
    }

    /// <summary>La ventana de la fuente cuando lo que se ve pasa de <paramref name="from"/> a <paramref name="to"/> y la imagen no se mueve.</summary>
    public static LayoutRect CropTo(double sw, double sh, LayoutRect win, LayoutRect from, LayoutRect to)
    {
        double kx = from.W / win.W, ky = from.H / win.H;
        double l = Math.Clamp(win.X + (to.X - from.X) / kx, 0, sw - 1), t = Math.Clamp(win.Y + (to.Y - from.Y) / ky, 0, sh - 1);
        double r = Math.Clamp(win.Right + (to.Right - from.Right) / kx, l + 1, sw), b = Math.Clamp(win.Bottom + (to.Bottom - from.Bottom) / ky, t + 1, sh);
        return new LayoutRect(l, t, r - l, b - t);
    }

    /// <summary>Dónde se vería la fuente entera sin mover ni agrandar lo que se ve ahora («Quitar recorte»).</summary>
    public static LayoutRect Whole(double sw, double sh, LayoutRect win, LayoutRect rect)
    {
        double kx = rect.W / win.W, ky = rect.H / win.H;
        return new LayoutRect(rect.X - win.X * kx, rect.Y - win.Y * ky, sw * kx, sh * ky);
    }

    public static double ClampZoom(double z) => double.IsNaN(z) || double.IsInfinity(z) ? Min : Math.Clamp(z, Min, Max);

    /// <summary>
    /// La ventana (x, y, ancho, alto en píxeles de la fuente) de una vista de <paramref name="vw"/>×<paramref name="vh"/>
    /// acercada <paramref name="zoom"/> veces, centrada en el foco (fracciones de la fuente) y metida en la fuente.
    /// </summary>
    public static LayoutRect Window(double sw, double sh, double vw, double vh, double zoom, double fx, double fy)
    {
        if (sw <= 0 || sh <= 0) return new LayoutRect(0, 0, 0, 0);
        double z = ClampZoom(zoom);
        double w = Math.Min(sw, Math.Max(1e-6, vw / z)), h = Math.Min(sh, Math.Max(1e-6, vh / z));
        double cx = Math.Clamp(Safe(fx) * sw, w / 2, sw - w / 2);
        double cy = Math.Clamp(Safe(fy) * sh, h / 2, sh - h / 2);
        return new LayoutRect(cx - w / 2, cy - h / 2, w, h);
    }

    static double Safe(double f) => double.IsNaN(f) || double.IsInfinity(f) ? 0.5 : f;

    /// <summary>El foco de verdad (el centro de la ventana, ya metido en la fuente).</summary>
    public static (double X, double Y) EffectiveFocus(double sw, double sh, double vw, double vh, double zoom, double fx, double fy)
    {
        if (sw <= 0 || sh <= 0) return (Safe(fx), Safe(fy));
        var r = Window(sw, sh, vw, vh, zoom, fx, fy);
        return (r.CenterX / sw, r.CenterY / sh);
    }

    /// <summary>
    /// Recorte (crop de OBS, píxeles enteros) para «Limpia»: la fuente entera acercada. Guarda la proporción de la fuente
    /// (la caja SCALE_INNER la encaja igual que sin recorte). Sin acercar, nada.
    /// </summary>
    public static (int L, int T, int R, int B) Crop(int sw, int sh, double zoom, double fx, double fy) =>
        CropOf(sw, sh, sw, sh, zoom, fx, fy);

    /// <summary>Recorte de una vista de <paramref name="vw"/>×<paramref name="vh"/> acercada (el vertical que llena su franja).</summary>
    public static (int L, int T, int R, int B) CropOf(int sw, int sh, double vw, double vh, double zoom, double fx, double fy)
    {
        if (sw <= 0 || sh <= 0) return (0, 0, 0, 0);
        var r = Window(sw, sh, vw, vh, zoom, fx, fy);
        int w = Math.Clamp((int)Math.Round(r.W), 1, sw), h = Math.Clamp((int)Math.Round(r.H), 1, sh);
        int l = Math.Clamp((int)Math.Round(r.X), 0, sw - w), t = Math.Clamp((int)Math.Round(r.Y), 0, sh - h);
        return (l, t, sw - l - w, sh - t - h);
    }

    /// <summary>
    /// Acercar con la rueda alrededor del ratón: el punto de la fuente que está debajo del ratón (<paramref name="u"/>,
    /// <paramref name="v"/> = dónde está el ratón dentro de lo que se ve, 0..1) se queda debajo del ratón.
    /// Devuelve el zoom y el foco nuevos (el foco ya metido en la fuente).
    /// </summary>
    public static (double Zoom, double X, double Y) ZoomAt(double sw, double sh, double vw, double vh, double zoom, double fx, double fy,
        double newZoom, double u, double v)
    {
        double z1 = ClampZoom(newZoom);
        if (sw <= 0 || sh <= 0) return (z1, Safe(fx), Safe(fy));
        u = Math.Clamp(u, 0, 1); v = Math.Clamp(v, 0, 1);
        var w0 = Window(sw, sh, vw, vh, zoom, fx, fy);
        double px = w0.X + u * w0.W, py = w0.Y + v * w0.H; // el punto de la fuente debajo del ratón
        double w1 = Math.Min(sw, vw / z1), h1 = Math.Min(sh, vh / z1);
        double cx = px + (0.5 - u) * w1, cy = py + (0.5 - v) * h1;
        var (ex, ey) = EffectiveFocus(sw, sh, vw, vh, z1, cx / sw, cy / sh);
        return (z1, ex, ey);
    }

    /// <summary>
    /// Mover el encuadre arrastrando: <paramref name="du"/>, <paramref name="dv"/> = cuánto se movió el ratón en
    /// fracciones de lo que se ve. Como mover una foto detrás de un marco: arrastrar a la derecha enseña lo de la izquierda.
    /// </summary>
    public static (double X, double Y) Pan(double sw, double sh, double vw, double vh, double zoom, double fx, double fy, double du, double dv)
    {
        if (sw <= 0 || sh <= 0) return (Safe(fx), Safe(fy));
        var w = Window(sw, sh, vw, vh, zoom, fx, fy);
        double cx = w.CenterX - du * w.W, cy = w.CenterY - dv * w.H;
        return EffectiveFocus(sw, sh, vw, vh, zoom, cx / sw, cy / sh);
    }
}

/// <summary>
/// Colores del borde. Primero los de Corillo (de la web: <c>public/assets/player2.css</c> y el logo La Ronda,
/// <c>scripts/marca/hacer_marca.py</c>), después los de siempre. El último botón del panel es «+» (color propio).
/// </summary>
public static class BorderPalette
{
    public const int MaxRecent = 3;

    public static readonly IReadOnlyList<(string Hex, string Name)> Swatches = new[]
    {
        (SourceStyle.CorilloOrange, "Naranja Corillo"),
        ("#FF2D55", "Corillo en vivo"),           // --p2-live
        ("#FF6A3D", "Naranja La Ronda"),          // --p2-accent, el logo
        ("#FFD23F", "Amarillo Corillo"),          // --p2-accent2
        ("#06143F", "Noche Corillo"),             // --p2-ink, la tinta del logo
        ("#FFFFFF", "Blanco"),
        ("#22D3EE", "Cian"),
        ("#FF4FD8", "Rosa"),
        ("#14B8A6", "Verde azulado"),
        ("#0B0E14", "Negro"),
        ("#2FD39A", "Verde"),
        ("#3B82F6", "Azul"),
        ("#A855F7", "Morado"),
    };

    /// <summary>#RRGGBB en mayúsculas, o null si no es un color.</summary>
    public static string? Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        string h = hex.Trim();
        if (!h.StartsWith('#')) h = "#" + h;
        if (h.Length == 4) h = $"#{h[1]}{h[1]}{h[2]}{h[2]}{h[3]}{h[3]}"; // #F80 → #FF8800
        return SourceStyle.TryParseColor(h, out byte r, out byte g, out byte b) ? $"#{r:X2}{g:X2}{b:X2}" : null;
    }

    /// <summary>Pone un color propio al frente de los recientes (sin repetir, máximo 3).</summary>
    public static List<string> AddRecent(IEnumerable<string>? recent, string hex)
    {
        var n = Normalize(hex);
        var list = (recent ?? Enumerable.Empty<string>()).Select(Normalize).Where(x => x != null).Select(x => x!).Distinct().ToList();
        if (n == null) return list.Take(MaxRecent).ToList();
        list.Remove(n);
        list.Insert(0, n);
        return list.Take(MaxRecent).ToList();
    }

    /// <summary>Tono (0..360), saturación y brillo (0..1) a #RRGGBB.</summary>
    public static string FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360; s = Math.Clamp(s, 0, 1); v = Math.Clamp(v, 0, 1);
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        static byte B(double d) => (byte)Math.Clamp(Math.Round(d * 255), 0, 255);
        return $"#{B(r + m):X2}{B(g + m):X2}{B(b + m):X2}";
    }

    public static (double H, double S, double V) ToHsv(string hex)
    {
        if (!SourceStyle.TryParseColor(hex, out byte rb, out byte gb, out byte bb)) return (0, 0, 1);
        double r = rb / 255.0, g = gb / 255.0, b = bb / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }
}

/// <summary>Plantillas de posición de un clic.</summary>
public enum LayoutTemplate { TopLeft, TopRight, BottomLeft, BottomRight, Full }

public readonly record struct LayoutRect(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;
    public LayoutRect Offset(double dx, double dy) => new(X + dx, Y + dy, W, H);
    public LayoutRect Inflate(double dx, double dy) => new(X - dx, Y - dy, W + 2 * dx, H + 2 * dy);
}

/// <summary>Cuentas de la posición y el tamaño (sin libobs ni interfaz: se prueban solas).</summary>
public static class LayoutMath
{
    /// <summary>Ancho de una cámara en las plantillas de esquina: 25 % del lienzo.</summary>
    public const double TemplateWidth = 0.25;
    /// <summary>Un círculo de diámetro ≈ 19 % del ancho ocupa más o menos lo mismo que un 16:9 del 25 %.</summary>
    public const double TemplateCircle = 0.19;
    /// <summary>Margen de las plantillas: 3 % del alto del lienzo (32 px en 1080p).</summary>
    public const double TemplateMargin = 0.03;
    /// <summary>
    /// Píxeles de la fuente que el filtro de estilo agrega por cada lado (la sombra más 2 para el filo suavizado).
    /// El filtro (ObsStyleFilter) usa la misma cuenta; una prueba lo comprueba.
    /// </summary>
    public static int PadPixels(double fraction, int minSide) => (int)Math.Ceiling(fraction * minSide) + 2;

    /// <summary>Encaja algo de proporción <paramref name="aspect"/> (ancho/alto) dentro de <paramref name="box"/>, centrado.</summary>
    public static LayoutRect Fit(LayoutRect box, double aspect)
    {
        if (aspect <= 0 || double.IsNaN(aspect) || box.W <= 0 || box.H <= 0) return box;
        double w = box.W, h = w / aspect;
        if (h > box.H) { h = box.H; w = h * aspect; }
        return new LayoutRect(box.X + (box.W - w) / 2, box.Y + (box.H - h) / 2, w, h);
    }

    /// <summary>El rectángulo que se ve: estirado tal cual o encajado sin deformar.</summary>
    public static LayoutRect Visible(LayoutRect r, double aspect, bool stretch) => stretch ? r : Fit(r, aspect);

    /// <summary>Proporción de lo que se ve de una fuente (el círculo es cuadrado). 16:9 si todavía no se sabe su tamaño.</summary>
    public static double ContentAspect(int sourceW, int sourceH, bool circle) =>
        circle ? 1.0 : sourceW > 0 && sourceH > 0 ? (double)sourceW / sourceH : 16.0 / 9.0;

    /// <summary>Lo mismo según el estilo: círculo, recortada por los lados o la fuente entera.</summary>
    public static double ContentAspect(int sourceW, int sourceH, SourceStyle? st) =>
        st is { IsCircle: false, ViewAspect: > 0 } ? st.ViewAspect : ContentAspect(sourceW, sourceH, st?.IsCircle == true);

    /// <summary>¿Va en las plantillas con el tamaño del círculo? (una cuadrada o vertical al 25 % del ancho sería enorme)</summary>
    public static bool Compact(SourceStyle? st) => st != null && (st.IsCircle || st.ViewAspect > 0);

    /// <summary>
    /// La caja (bounds) que se le da a OBS para que lo visible quede en <paramref name="visible"/>: igual, o agrandada
    /// por el espacio de la sombra si la fuente tiene estilo.
    /// </summary>
    public static LayoutRect BoundsFor(LayoutRect visible, double padCanvas) =>
        padCanvas <= 0 ? visible : visible.Inflate(padCanvas, padCanvas);

    /// <summary>
    /// El margen del estilo en píxeles del lienzo: el del filtro (en píxeles de la fuente) por la escala a la que se ve.
    /// Sin tamaño todavía (la cámara no ha dado imagen), una aproximación con el tamaño visible.
    /// </summary>
    public static double StylePadCanvas(SourceStyle style, LayoutRect visible, int sourceW, int sourceH)
    {
        if (sourceW <= 0 || sourceH <= 0) return style.PadFraction * Math.Min(visible.W, visible.H) + 2;
        var (vw, vh) = ZoomMath.View(sourceW, sourceH, style);
        return PadPixels(style.PadFraction, Math.Min(vw, vh)) * (visible.W / vw);
    }

    /// <summary>Plantilla de posición: esquina con margen (25 % del ancho; el círculo y lo recortado, un poco más chicos) o pantalla completa (null).</summary>
    public static LayoutRect? Template(LayoutTemplate t, double canvasW, double canvasH, double aspect, bool compact)
    {
        if (t == LayoutTemplate.Full) return null;
        if (!(aspect > 0)) aspect = 16.0 / 9.0;
        double w = (compact ? Math.Min(TemplateWidth, TemplateCircle * aspect) : TemplateWidth) * canvasW;
        double h = w / aspect;
        double m = TemplateMargin * canvasH;
        double x = t is LayoutTemplate.TopLeft or LayoutTemplate.BottomLeft ? m : canvasW - m - w;
        double y = t is LayoutTemplate.TopLeft or LayoutTemplate.TopRight ? m : canvasH - m - h;
        return new LayoutRect(x, y, w, h);
    }

    /// <summary>Qué plantilla es (o null). Para marcar el botón escogido.</summary>
    public static LayoutTemplate? MatchTemplate(LayoutRect? r, double canvasW, double canvasH, double aspect, bool compact)
    {
        if (r == null) return LayoutTemplate.Full;
        foreach (var t in new[] { LayoutTemplate.TopLeft, LayoutTemplate.TopRight, LayoutTemplate.BottomLeft, LayoutTemplate.BottomRight })
        {
            var p = Template(t, canvasW, canvasH, aspect, compact)!.Value;
            double tol = canvasH * 0.004;
            if (Math.Abs(p.X - r.Value.X) < tol && Math.Abs(p.Y - r.Value.Y) < tol && Math.Abs(p.W - r.Value.W) < tol && Math.Abs(p.H - r.Value.H) < tol) return t;
        }
        return null;
    }

    /// <summary>Lo mismo de tamaño, centrado en el lienzo.</summary>
    public static LayoutRect Center(LayoutRect r, double canvasW, double canvasH) =>
        new((canvasW - r.W) / 2, (canvasH - r.H) / 2, r.W, r.H);

    /// <summary>Otra proporción (p. ej. de redondeada a círculo) con el mismo centro y el mismo alto.</summary>
    public static LayoutRect Reshape(LayoutRect r, double aspect)
    {
        double h = r.H, w = h * aspect;
        return new LayoutRect(r.CenterX - w / 2, r.CenterY - h / 2, w, h);
    }

    /// <summary>Guías a las que se pegó (para dibujarlas): centro vertical y horizontal del lienzo.</summary>
    public readonly record struct SnapResult(LayoutRect Rect, bool CenterX, bool CenterY, bool Snapped);

    /// <summary>
    /// Pega al mover: bordes del lienzo y centro. <paramref name="threshold"/> en píxeles del lienzo
    /// (la interfaz le pasa unos 8 px de pantalla convertidos).
    /// </summary>
    public static SnapResult SnapMove(LayoutRect r, double canvasW, double canvasH, double threshold)
    {
        double dx = Best(new[] { (0 - r.X), (canvasW - r.Right), (canvasW / 2 - r.CenterX) }, threshold, out int ix);
        double dy = Best(new[] { (0 - r.Y), (canvasH - r.Bottom), (canvasH / 2 - r.CenterY) }, threshold, out int iy);
        var moved = r.Offset(dx, dy);
        return new SnapResult(moved, ix == 2, iy == 2, ix >= 0 || iy >= 0);
    }

    static double Best(double[] deltas, double threshold, out int index)
    {
        index = -1;
        double best = threshold;
        for (int i = 0; i < deltas.Length; i++)
            if (Math.Abs(deltas[i]) <= best) { best = Math.Abs(deltas[i]); index = i; }
        return index < 0 ? 0 : deltas[index];
    }

    /// <summary>Esquinas: 0 arriba-izquierda, 1 arriba-derecha, 2 abajo-izquierda, 3 abajo-derecha.</summary>
    public static (double X, double Y) Corner(LayoutRect r, int corner) => corner switch
    {
        0 => (r.X, r.Y),
        1 => (r.Right, r.Y),
        2 => (r.X, r.Bottom),
        _ => (r.Right, r.Bottom),
    };

    /// <summary>
    /// Cambiar el tamaño arrastrando una esquina hasta (<paramref name="px"/>, <paramref name="py"/>): la esquina opuesta
    /// se queda quieta. Con <paramref name="aspect"/> &gt; 0 guarda la proporción (manda el lado que más se movió);
    /// con 0 es libre (Shift). Se pega a los bordes y al centro del lienzo. Nunca más chico que <paramref name="minSize"/>.
    /// </summary>
    public static LayoutRect ResizeFromCorner(LayoutRect start, int corner, double px, double py, double aspect,
        double canvasW, double canvasH, double threshold, double minSize = 16)
    {
        var (ax, ay) = Corner(start, 3 - corner); // la opuesta, fija
        // Pegar la esquina que se arrastra a bordes y centro.
        px = SnapValue(px, new[] { 0, canvasW / 2, canvasW }, threshold);
        py = SnapValue(py, new[] { 0, canvasH / 2, canvasH }, threshold);
        double w = Math.Max(minSize, Math.Abs(px - ax));
        double h = Math.Max(minSize, Math.Abs(py - ay));
        if (aspect > 0)
        {
            // El lado que más creció (en proporción) manda.
            if (w / aspect >= h) h = w / aspect; else w = h * aspect;
        }
        bool left = corner is 0 or 2, top = corner is 0 or 1;
        double x = left ? ax - w : ax;
        double y = top ? ay - h : ay;
        return new LayoutRect(x, y, w, h);
    }

    /// <summary>Lados que se arrastran (después de las esquinas 0..3 y de «adentro», 4).</summary>
    public const int SideTop = 5, SideRight = 6, SideBottom = 7, SideLeft = 8;

    /// <summary>El medio de un lado (donde va su tirador).</summary>
    public static (double X, double Y) SideCenter(LayoutRect r, int side) => side switch
    {
        SideTop => (r.CenterX, r.Y),
        SideRight => (r.Right, r.CenterY),
        SideBottom => (r.CenterX, r.Bottom),
        _ => (r.X, r.CenterY),
    };

    /// <summary>
    /// Cambiar solo el ancho o solo el alto arrastrando un lado: el lado opuesto se queda quieto. Se pega a los bordes y al
    /// centro del lienzo, y al tamaño donde la fuente se ve entera (<paramref name="contentAspect"/>, ancho/alto; 0 = no se
    /// sabe). <paramref name="min"/> y <paramref name="max"/> limitan hasta dónde llega el lado.
    /// </summary>
    public static LayoutRect ResizeFromSide(LayoutRect start, int side, double px, double py, double contentAspect,
        double canvasW, double canvasH, double threshold, double minSize = 16,
        double min = double.NegativeInfinity, double max = double.PositiveInfinity)
    {
        bool vertical = side is SideTop or SideBottom;           // cambia el alto
        double size = vertical ? canvasH : canvasW;
        double whole = contentAspect > 0 ? (vertical ? start.W / contentAspect : start.H * contentAspect) : 0;
        bool far = side is SideBottom or SideRight;              // se arrastra la orilla de abajo o de la derecha
        double anchor = vertical ? (far ? start.Y : start.Bottom) : (far ? start.X : start.Right);
        double v = vertical ? py : px;
        double whereWhole = far ? anchor + whole : anchor - whole;
        v = SnapValue(v, whole > 0 ? new[] { whereWhole, 0, size, size / 2 } : new[] { 0, size, size / 2 }, threshold);
        if (min <= max) v = Math.Clamp(v, min, max);
        v = far ? Math.Max(v, anchor + minSize) : Math.Min(v, anchor - minSize);
        double lo = Math.Min(v, anchor), len = Math.Abs(v - anchor);
        return vertical ? new LayoutRect(start.X, lo, start.W, len) : new LayoutRect(lo, start.Y, len, start.H);
    }

    static double SnapValue(double v, double[] targets, double threshold)
    {
        foreach (var t in targets) if (Math.Abs(v - t) <= threshold) return t;
        return v;
    }

    /// <summary>De un punto de la vista previa (píxeles) al lienzo, con las barras del encaje (letterbox).</summary>
    public static (double X, double Y) PreviewToCanvas(double px, double py, (int X, int Y, int W, int H) letterbox, int canvasW, int canvasH)
    {
        if (letterbox.W <= 0 || letterbox.H <= 0) return (0, 0);
        return ((px - letterbox.X) * canvasW / letterbox.W, (py - letterbox.Y) * canvasH / letterbox.H);
    }

    public static (double X, double Y) CanvasToPreview(double cx, double cy, (int X, int Y, int W, int H) letterbox, int canvasW, int canvasH) =>
        (letterbox.X + cx * letterbox.W / canvasW, letterbox.Y + cy * letterbox.H / canvasH);
}

/// <summary>Cómo llega una cámara nueva: abajo a la derecha (25 % del ancho), redondeada y con sombra, sin borde.</summary>
public static class CameraDefaults
{
    public static void Apply(SourceConfig cfg, double canvasW, double canvasH)
    {
        cfg.Style = new SourceStyle();
        var r = LayoutMath.Template(LayoutTemplate.BottomRight, canvasW, canvasH, 16.0 / 9.0, false)!.Value;
        cfg.Transform = SourceTransform.FromCanvas(r, canvasW, canvasH);
    }
}
