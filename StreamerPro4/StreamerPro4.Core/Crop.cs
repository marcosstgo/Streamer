using System.Globalization;

namespace StreamerPro4.Core;

/// <summary>Un pedazo de una fuente, en fracciones de ella (0..1).</summary>
public readonly record struct CropRegion(double X, double Y, double W, double H);

/// <summary>
/// «Recorte del juego»: un pedazo de otra fuente de la escena (el mapa, la vida, las balas) puesto como un recuadro aparte
/// en el vertical. No captura nada: dibuja la fuente que ya existe (ver ObsMirror). En el horizontal no sale.
/// </summary>
public static class GameCrop
{
    public const string Of = "of", X = "x", Y = "y", W = "w", H = "h", Shape = "shape", Aspect = "aspect";
    public const string Wide = "rectangulo", Square = "cuadrado", Tall = "vertical", Circle = "circulo";
    public static readonly string[] Shapes = { Wide, Square, Tall, Circle };
    /// <summary>Lo menos que puede medir (fracción de la fuente).</summary>
    public const double MinSize = 0.03;

    public static bool Is(SourceConfig c) => c.Kind == SourceKind.Crop;

    /// <summary>¿De esta fuente se puede sacar un pedazo?</summary>
    public static bool CanCrop(SourceConfig c) =>
        c.Kind is SourceKind.Game or SourceKind.Monitor or SourceKind.Window or SourceKind.Media or SourceKind.Camera;

    public static string TargetOf(SourceConfig c) => c.Settings.TryGetValue(Of, out var v) ? v : "";
    public static string ShapeOf(SourceConfig c) => c.Settings.TryGetValue(Shape, out var v) && Shapes.Contains(v) ? v : Wide;
    /// <summary>Cuadrado y círculo: los lados van iguales.</summary>
    public static bool Locked(string shape) => shape is Square or Circle;

    static double Num(SourceConfig c, string key, double def) =>
        c.Settings.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d) ? d : def;

    public static CropRegion RegionOf(SourceConfig c) =>
        Clamp(new CropRegion(Num(c, X, 0), Num(c, Y, 0), Num(c, W, 0.25), Num(c, H, 0.25)));

    /// <summary>Proporción del pedazo en píxeles (ancho/alto) cuando se escogió.</summary>
    public static double AspectOf(SourceConfig c) => Num(c, Aspect, 1) is > 0 and var a ? Math.Clamp(a, 0.05, 20) : 1;

    public static void Set(SourceConfig c, string targetId, CropRegion r, string shape, double sourceAspect)
    {
        r = Clamp(r);
        static string S(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        c.Settings[Of] = targetId;
        c.Settings[X] = S(r.X); c.Settings[Y] = S(r.Y); c.Settings[W] = S(r.W); c.Settings[H] = S(r.H);
        c.Settings[Shape] = Shapes.Contains(shape) ? shape : Wide;
        c.Settings[Aspect] = S(r.W * sourceAspect / r.H);
    }

    public static CropRegion Clamp(CropRegion r)
    {
        double w = Math.Clamp(r.W, MinSize, 1), h = Math.Clamp(r.H, MinSize, 1);
        return new CropRegion(Math.Clamp(r.X, 0, 1 - w), Math.Clamp(r.Y, 0, 1 - h), w, h);
    }

    /// <summary>Mueve el marco sin salirse de la fuente.</summary>
    public static CropRegion Move(CropRegion r, double dx, double dy) => Clamp(r with { X = r.X + dx, Y = r.Y + dy });

    /// <summary>
    /// Marco entre una esquina fija (<paramref name="ax"/>, <paramref name="ay"/>) y el ratón. <paramref name="locked"/>: lados
    /// iguales en píxeles. <paramref name="sourceAspect"/> = ancho/alto de la fuente.
    /// </summary>
    public static CropRegion Draw(double ax, double ay, double bx, double by, bool locked, double sourceAspect)
    {
        ax = Math.Clamp(ax, 0, 1); ay = Math.Clamp(ay, 0, 1); bx = Math.Clamp(bx, 0, 1); by = Math.Clamp(by, 0, 1);
        bool right = bx >= ax, down = by >= ay;
        double roomX = right ? 1 - ax : ax, roomY = down ? 1 - ay : ay;
        double w = Math.Abs(bx - ax), h = Math.Abs(by - ay);
        if (locked)
        {
            // En unidades del alto de la fuente (así los dos lados se comparan en píxeles).
            double side = Math.Max(Math.Max(w * sourceAspect, h), MinSize * Math.Max(1, sourceAspect));
            side = Math.Min(side, Math.Min(roomX * sourceAspect, roomY));
            w = side / sourceAspect; h = side;
        }
        return Clamp(new CropRegion(right ? ax : ax - w, down ? ay : ay - h, w, h));
    }

    /// <summary>Cambia la forma del marco sin moverlo de su centro (el alto se queda; si no cabe, se achica).</summary>
    public static CropRegion Reshape(CropRegion r, string shape, double sourceAspect)
    {
        double ratio = shape switch { Wide => 16.0 / 9.0, Tall => 3.0 / 4.0, _ => 1 };
        double h = r.H, w = h * ratio / sourceAspect;
        if (w > 1) { h /= w; w = 1; }
        return Clamp(new CropRegion(r.X + r.W / 2 - w / 2, r.Y + r.H / 2 - h / 2, w, h));
    }

    /// <summary>Dónde empieza el marco: arriba a la izquierda, donde muchos juegos tienen el mapa.</summary>
    public static CropRegion Default(double sourceAspect) => Reshape(new CropRegion(0.015, 0.025, 0.28 / sourceAspect, 0.28), Square, sourceAspect);
}
