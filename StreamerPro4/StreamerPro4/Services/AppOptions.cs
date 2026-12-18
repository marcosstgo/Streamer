using System.IO;

namespace StreamerPro4.Services;

/// <summary>
/// Opciones de la línea de comandos.
///   --data-dir DIR       carpeta de ajustes y registro (por defecto %APPDATA%\StreamerPro4)
///   --obs DIR            carpeta del runtime de OBS (por defecto «obs» junto a la app)
///   --autotest           prueba sin manos (CI): transmite, mide, toma capturas y sale con código 0 si todo bien
///   --server URL --name CANAL --seconds N --video ARCHIVO --music CARPETA --audio CARPETA --out DIR   (para --autotest)
/// La clave del autotest va por la variable de entorno CORILLO_PRUEBAS_KEY, nunca por argumento.
/// </summary>
public sealed class AppOptions
{
    public string? DataDir { get; private set; }
    public string? ObsRoot { get; private set; }
    public bool AutoTest { get; private set; }
    public string Server { get; private set; } = "rtmp://media.corillo.live/pruebas";
    public string StreamName { get; private set; } = "sp4-prueba";
    public int Seconds { get; private set; } = 45;
    public string? VideoPath { get; private set; }
    /// <summary>Solo para pruebas: carpeta con canciones para una fuente «Música».</summary>
    public string? MusicDir { get; private set; }
    /// <summary>Solo para pruebas: carpeta con juego.wav, voz.wav y ruido.wav (bajar al hablar y filtro de ruido).</summary>
    public string? AudioTestDir { get; private set; }
    /// <summary>Solo para pruebas: preset de x264 (p. ej. superfast en el runner sin GPU).</summary>
    public string? X264Preset { get; private set; }
    public string OutDir { get; private set; } = Path.Combine(Environment.CurrentDirectory, "autotest");

    public static AppOptions Parse(string[] args)
    {
        var o = new AppOptions();
        string? Next(ref int i) => i + 1 < args.Length ? args[++i] : null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--data-dir": o.DataDir = Next(ref i); break;
                case "--obs": o.ObsRoot = Next(ref i); break;
                case "--autotest": o.AutoTest = true; break;
                case "--server": o.Server = Next(ref i) ?? o.Server; break;
                case "--name": o.StreamName = Next(ref i) ?? o.StreamName; break;
                case "--seconds": if (int.TryParse(Next(ref i), out int s)) o.Seconds = Math.Clamp(s, 10, 600); break;
                case "--video": o.VideoPath = Next(ref i); break;
                case "--music": o.MusicDir = Next(ref i); break;
                case "--audio": o.AudioTestDir = Next(ref i); break;
                case "--x264-preset": o.X264Preset = Next(ref i); break;
                case "--out": o.OutDir = Next(ref i) ?? o.OutDir; break;
            }
        }
        if (o.AutoTest && o.DataDir == null) o.DataDir = Path.Combine(o.OutDir, "datos");
        return o;
    }
}
