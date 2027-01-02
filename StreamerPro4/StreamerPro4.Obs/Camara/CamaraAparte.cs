namespace StreamerPro4.Camara;

/// <summary>Qué cámaras se abren en el programa aparte (sp4-camara.exe). Las demás siguen en dshow_input, dentro de la app.</summary>
internal static class CamaraAparte
{
    /// <summary>Solo pruebas: una cámara inventada que hace sus propios cuadros.</summary>
    public const string Sintetica = "sintetica";

    /// <summary>
    /// «GoPro Webcam»: su pieza corre dentro del programa que la abre, y a una persona le cerró la app entera al prenderla
    /// (HERO10). Por el nombre: es una cámara virtual sin ruta de aparato, y su id es «GoPro Webcam:».
    /// </summary>
    public static bool Va(string? id) => id != null && id.StartsWith("GoPro Webcam", StringComparison.OrdinalIgnoreCase);
}
