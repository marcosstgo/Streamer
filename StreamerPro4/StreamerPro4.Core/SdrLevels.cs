namespace StreamerPro4.Core;

/// <summary>Qué blanco SDR usar con las pantallas en HDR (la lectura de Windows está en Services/SdrWhite).</summary>
public static class SdrLevels
{
    /// <summary>
    /// De los niveles leídos (uno por pantalla con HDR prendido), el mayor: con uno menor la captura de la pantalla más
    /// brillante saldría sobreexpuesta. Fuera de 80–480 nits (lo que permite Windows) no es creíble y se ignora.
    /// </summary>
    public static float? Pick(IEnumerable<float> nits)
    {
        float? best = null;
        foreach (var n in nits)
            if (n >= 80f && n <= 480f && (best == null || n > best)) best = n;
        return best;
    }
}
