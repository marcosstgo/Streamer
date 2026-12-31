namespace StreamerPro4.Core;

/// <summary>
/// La importancia (nal_ref_idc) de los cuadros H.264. libobs solo bota los de menos de 3 cuando la subida no da, y NVENC sin
/// cuadros B los marca TODOS con 3: no botaba ninguno y el directo se atrasaba sin límite (medido con una RTX 4090:
/// 40 s con la subida a 1500 kbps = más de 20 s de atraso y «0 perdidos»).
/// </summary>
public static class H264Priority
{
    /// <summary>
    /// Baja de 3 a 2 la importancia de los trozos de imagen que no son clave (formato Annex B). Para quien lo ve es lo mismo:
    /// en H.264 solo importa que no sea 0. Los cuadros clave y sus encabezados no se tocan. Devuelve true si el paquete es
    /// un cuadro normal, que se puede botar.
    /// </summary>
    public static bool Relax(Span<byte> packet)
    {
        ReadOnlySpan<byte> start = stackalloc byte[] { 0, 0, 1 };
        bool normal = false;
        for (int at = 0, i; (i = packet[at..].IndexOf(start)) >= 0;)
        {
            at += i + 3;
            if (at >= packet.Length) break;
            int type = packet[at] & 0x1F;
            if (type == 5) return false;
            if (type != 1) continue;
            normal = true;
            if ((packet[at] & 0x60) == 0x60) packet[at] = (byte)(packet[at] & ~0x60 | 0x40);
        }
        return normal;
    }
}
