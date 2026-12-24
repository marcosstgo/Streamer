namespace StreamerPro4.Core;

/// <summary>Qué blanco SDR usar con las pantallas en HDR (la lectura de Windows está en Services/SdrWhite).</summary>
public static class SdrLevels
{
    /// <summary>
    /// De los niveles leídos (uno por pantalla con HDR prendido), el mayor: con uno menor la captura de la pantalla más
    /// brillante saldría sobreexpuesta. Fuera de 80–480 nits (lo que permite Windows) no es creíble y se ignora.
    /// </summary>
    /// <summary>
    /// libobs tiene un solo blanco para toda la mezcla: manda el de las pantallas con HDR que se están capturando como
    /// Monitor (otra pantalla que no sale en la transmisión no debe cambiar el brillo). Si no se captura ninguna como
    /// Monitor (juego o ventana), el mayor de todas las que tienen HDR.
    /// </summary>
    public static float? Choose(IEnumerable<(bool Captured, float Nits)> displays)
    {
        var all = displays.ToList();
        return Pick(all.Where(d => d.Captured).Select(d => d.Nits)) ?? Pick(all.Select(d => d.Nits));
    }

    public static float? Pick(IEnumerable<float> nits)
    {
        float? best = null;
        foreach (var n in nits)
            if (n >= 80f && n <= 480f && (best == null || n > best)) best = n;
        return best;
    }
}
