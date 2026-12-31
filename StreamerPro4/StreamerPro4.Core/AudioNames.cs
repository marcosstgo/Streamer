namespace StreamerPro4.Core;

/// <summary>Nombre corto de un aparato de audio de Windows, para reconocerlo en el mezclador.</summary>
public static class AudioNames
{
    /// <summary>
    /// «SteelSeries Sonar - Stream (SteelSeries Sonar Virtual Audio Device)» → «SteelSeries Sonar - Stream». Si lo de afuera es
    /// una sola palabra («Speakers (Streamer X Main)») no dice cuál es: se queda completo. El predeterminado de Windows y
    /// lo vacío = "" (no es un aparato fijo); el predeterminado se conoce por su id: su nombre cambia con el idioma.
    /// </summary>
    public static string Short(string? device, string? id = null)
    {
        string d = (device ?? "").Trim();
        if (d.Length == 0 || id == "default" || d.Equals("Default", StringComparison.OrdinalIgnoreCase)) return "";
        int i = d.IndexOf(" (", StringComparison.Ordinal);
        if (i <= 0 || !d.EndsWith(')')) return d;
        string head = d[..i].Trim();
        return head.Contains(' ') ? head : d;
    }

    /// <summary>
    /// El aparato que OBS abrió de verdad, de su línea «WASAPI: Device '…' [48000 Hz] initialized (source: …)». La repite
    /// cuando cambia el predeterminado de Windows, así que no hay que preguntarle a Windows. null = es otra línea.
    /// </summary>
    public static (string Device, string Source)? Opened(string line)
    {
        const string start = "WASAPI: Device '", mid = " Hz] initialized (source: ";
        if (!line.StartsWith(start, StringComparison.Ordinal)) return null;
        int m = line.IndexOf(mid, StringComparison.Ordinal);
        int q = m < 0 ? -1 : line.LastIndexOf("' [", m, StringComparison.Ordinal);
        return q <= start.Length || !line.EndsWith(')') ? null : (line[start.Length..q], line[(m + mid.Length)..^1]);
    }

    /// <summary>La fuente que se quedó sin su aparato (desconectado, o no abrió), de la línea de OBS. null = es otra línea.</summary>
    public static string? Lost(string line)
    {
        bool lost = line.StartsWith("Device '", StringComparison.Ordinal) && line.Contains("' invalidated.", StringComparison.Ordinal)
            || line.StartsWith("WASAPI: Device '", StringComparison.Ordinal) && line.Contains("' failed to start ", StringComparison.Ordinal);
        const string mid = " (source: ";
        int m = lost ? line.IndexOf(mid, StringComparison.Ordinal) : -1;
        return m < 0 || !line.EndsWith(')') ? null : line[(m + mid.Length)..^1];
    }
}
