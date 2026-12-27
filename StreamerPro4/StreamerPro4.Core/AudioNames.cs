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
}
