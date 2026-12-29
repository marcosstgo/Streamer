namespace StreamerPro4.Core;

/// <summary>Dónde abrir un menú para que no tape lo que se está arreglando (la cámara). Solo cuentas: se prueba solo.</summary>
public static class PanelPlacement
{
    /// <summary>
    /// Escoge entre donde iría siempre (<paramref name="usual"/>), al lado de <paramref name="keep"/>, encima o debajo, todo
    /// dentro de <paramref name="area"/> (la pantalla). Gana el que menos lo tape y, a igualdad, el más cercano al sitio de siempre.
    /// </summary>
    public static (double X, double Y) Choose(LayoutRect usual, LayoutRect? keep, LayoutRect area, double gap = 12)
    {
        double w = usual.W, h = usual.H;
        LayoutRect In(double x, double y) => new(
            Math.Max(area.X, Math.Min(x, area.Right - w)), Math.Max(area.Y, Math.Min(y, area.Bottom - h)), w, h);
        var home = In(usual.X, usual.Y);
        if (keep is not { W: > 0, H: > 0 } k || Overlap(home, k) <= 0) return (home.X, home.Y);
        var best = home;
        foreach (var c in new[] { In(k.X - gap - w, usual.Y), In(k.Right + gap, usual.Y), In(usual.X, k.Bottom + gap), In(usual.X, k.Y - gap - h) })
        {
            double d = Overlap(c, k) - Overlap(best, k);
            if (d < -1 || d <= 1 && Far(c, home) < Far(best, home) && best != home) best = c;
        }
        return (best.X, best.Y);
    }

    static double Far(LayoutRect a, LayoutRect b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>Cuánto de uno queda encima del otro (área).</summary>
    public static double Overlap(LayoutRect a, LayoutRect b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));
}
