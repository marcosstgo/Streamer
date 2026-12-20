namespace StreamerPro4.Core;

/// <summary>
/// Dónde estaba la ventana principal al cerrarla (en ajustes.json): el rectángulo «normal» (sin maximizar) en píxeles
/// físicos de la pantalla, y si estaba maximizada. Así abre otra vez en el mismo monitor, también uno de lado (1080×1920).
/// </summary>
public sealed record WindowBounds
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }

    public PixelRect Rect => new(X, Y, Width, Height);
}

/// <summary>Un rectángulo en píxeles físicos de la pantalla virtual (puede empezar en negativo: monitor a la izquierda).</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public override string ToString() => $"{Width}×{Height} en ({X}, {Y})";
}

/// <summary>Dónde poner la ventana al abrir, según lo guardado y los monitores que hay ahora.</summary>
public static class WindowFit
{
    /// <summary>
    /// Lo que se ve como mínimo de la ventana guardada en un monitor para quedarse en él (si no, el monitor se fue o
    /// cambió de sitio y la ventana va a la pantalla principal).
    /// </summary>
    public const int MinVisible = 120;

    /// <summary>
    /// El rectángulo donde abrir: en el área de trabajo (sin la barra de tareas) del monitor que más tapa la ventana
    /// guardada, del mismo tamaño si cabe y movida lo justo para que quede toda adentro. Si ningún monitor muestra al
    /// menos <see cref="MinVisible"/> píxeles de ancho y alto de ella, en la principal: centrada y achicada si no cabe.
    /// </summary>
    /// <param name="workAreas">El área de trabajo de cada monitor (píxeles físicos).</param>
    /// <param name="primary">Cuál de ellas es la principal.</param>
    /// <param name="minWidth">Ancho mínimo de la ventana en píxeles (no se achica de ahí si el monitor da para tanto).</param>
    /// <param name="minHeight">Alto mínimo de la ventana en píxeles.</param>
    public static PixelRect Fit(WindowBounds saved, IReadOnlyList<PixelRect> workAreas, int primary, int minWidth = 0, int minHeight = 0)
    {
        if (workAreas.Count == 0) return saved.Rect;
        primary = Math.Clamp(primary, 0, workAreas.Count - 1);
        var want = saved.Rect;
        int best = -1;
        long bestArea = 0;
        for (int i = 0; i < workAreas.Count; i++)
        {
            var wa = workAreas[i];
            int w = Math.Min(want.Right, wa.Right) - Math.Max(want.X, wa.X), h = Math.Min(want.Bottom, wa.Bottom) - Math.Max(want.Y, wa.Y);
            if (w < Math.Min(MinVisible, want.Width) || h < Math.Min(MinVisible, want.Height)) continue;
            long area = (long)w * h;
            if (area > bestArea) { bestArea = area; best = i; }
        }
        bool center = best < 0 || want.Width <= 0 || want.Height <= 0;
        var area0 = workAreas[center ? primary : best];
        int width = Size(want.Width, area0.Width, minWidth);
        int height = Size(want.Height, area0.Height, minHeight);
        int x = center ? area0.X + (area0.Width - width) / 2 : Math.Clamp(want.X, area0.X, area0.Right - width);
        int y = center ? area0.Y + (area0.Height - height) / 2 : Math.Clamp(want.Y, area0.Y, area0.Bottom - height);
        return new PixelRect(x, y, width, height);
    }

    static int Size(int saved, int available, int min)
    {
        int s = saved > 0 ? saved : available;
        s = Math.Max(s, Math.Min(min, available));
        return Math.Min(s, available);
    }
}
