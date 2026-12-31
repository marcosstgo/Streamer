namespace StreamerPro4.Core;

/// <summary>Dónde entra una fuente nueva con «Horizontal + Vertical».</summary>
public enum AddTarget { Both, Horizontal, Vertical }

/// <summary>
/// En qué lienzos se ve una fuente. Se guardan tres cosas: si está prendida (el ojo) y en cuál de los dos sale. Las tres
/// aparte para que al apagarla y volverla a prender salga donde estaba. Lógica pura, probada en StreamerPro4.Tests.
/// </summary>
public static class SourceCanvases
{
    /// <summary>Prende o apaga la fuente en un lienzo. El otro queda como se ve ahora.</summary>
    public static (bool On, bool H, bool V) Set(bool on, bool h, bool v, bool horizontal, bool show)
    {
        bool nowH = on && h, nowV = on && v;
        if (horizontal) nowH = show; else nowV = show;
        // Se apagó en el último que quedaba: se apaga entera y se recuerda dónde salía.
        return nowH || nowV ? (true, nowH, nowV) : (false, h, v);
    }

    /// <summary>
    /// Sitio en el vertical para lo grande que se pidió a propósito (una capa, otro video): entero y chico, abajo al
    /// centro, para que se vea sin tapar el juego. De ahí la persona lo mueve.
    /// </summary>
    public static SourceTransform SmallSpot() => new() { X = 0.2, Y = 0.78, W = 0.6, H = 0.16 };

    /// <summary>
    /// Arrastrar en la lista: el puesto final de <paramref name="from"/> si se suelta en la raya
    /// <paramref name="gap"/> (0 = arriba de todo, <paramref name="count"/> = debajo de todo).
    /// </summary>
    public static int DropIndex(int from, int gap, int count)
    {
        gap = Math.Clamp(gap, 0, count);
        return Math.Clamp(gap > from ? gap - 1 : gap, 0, Math.Max(0, count - 1));
    }
}
