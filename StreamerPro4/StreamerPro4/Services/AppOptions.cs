using System.IO;

namespace StreamerPro4.Services;

/// <summary>
/// Opciones de la línea de comandos.
///   --data-dir DIR       carpeta de ajustes y registro (por defecto %APPDATA%\StreamerPro4)
///   --obs DIR            carpeta del runtime de OBS (por defecto «obs» junto a la app)
///   --autotest           prueba sin manos (CI): transmite, mide, toma capturas y sale con código 0 si todo bien
///   --server URL --name CANAL --seconds N --video ARCHIVO --music CARPETA --audio CARPETA --out DIR   (para --autotest)
/// La clave del autotest va por la variable de entorno CORILLO_PRUEBAS_KEY, nunca por argumento.
///
/// Actualizaciones:
///   --update-feed URL|ARCHIVO   otra lista de versiones en vez de la API de GitHub (pruebas sin publicar nada)
///   --autotest-update           prueba sin manos: busca, acepta sola, baja, verifica y actualiza; escribe actualizacion.json en --out
///   --autotest-update-done      (la pone el actualizador al reabrir en la prueba) escribe actualizacion-nueva.json y sale
/// Contrato entre versiones (la versión vieja abre el StreamerPro4.exe de la nueva, ya descomprimida en %TEMP%):
///   --apply-update --pid N --target CARPETA --marker ARCHIVO --log-dir CARPETA [--relaunch-arg X]...
/// y el actualizador abre la app instalada con --update-started ARCHIVO (o --update-failed MOTIVO si volvió atrás).
/// No cambiar estos nombres: una versión publicada usa los de la siguiente.
/// </summary>
public sealed class AppOptions
{
    public string? DataDir { get; private set; }
    public string? ObsRoot { get; private set; }
    public bool AutoTest { get; private set; }
    /// <summary>--autotest-reopen: abre con los datos que dejó --autotest (sin borrarlos) y revisa que la posición y el estilo se guardaron.</summary>
    public bool AutoTestReopen { get; private set; }
    /// <summary>--red (con --autotest): en vez del autotest de siempre, la prueba de red (conexión y bitrate dinámico; ver AutoTestRed).</summary>
    public bool Red { get; private set; }
    /// <summary>--red-local: solo la calidad automática, contra dos receptores RTMP de esta PC (no sale a internet).</summary>
    public bool RedLocal { get; private set; }
    /// <summary>--control (con --autotest): la prueba del control local de Stream Deck (ver AutoTestControl).</summary>
    public bool Control { get; private set; }
    /// <summary>--capas (con --autotest --solo-vertical): carpeta con imágenes y animaciones con transparencia; todas se tienen que ver.</summary>
    public string? OverlayDir { get; private set; }
    /// <summary>--juego-real juego.exe (con --autotest --solo-vertical): solo captura ese juego abierto durante --seconds y anota qué pasó.</summary>
    public string? RealGame { get; private set; }
    /// <summary>--solo-vertical (con --autotest): el lienzo vertical, el cuadro a mano y el mapa del juego, sin transmitir ni pedir clave.</summary>
    public bool VerticalOnly { get; private set; }
    /// <summary>Solo pruebas: nada más los switches de los destinos.</summary>
    public bool DestinationsOnly { get; set; }
    /// <summary>Solo pruebas: nada más en qué formato sale cada fuente y el orden.</summary>
    public bool SourcesOnly { get; set; }
    /// <summary>Solo pruebas: nada más REPLAY.</summary>
    public bool ReplayOnly { get; set; }
    /// <summary>--solo-repetir: poner y quitar cámaras muchas veces mientras cambia la música.</summary>
    public bool RepeatOnly { get; set; }
    /// <summary>--solo-bordes: solo los bordes animados de la cámara.</summary>
    public bool BordersOnly { get; set; }
    /// <summary>--solo-fondos: solo los fondos animados.</summary>
    public bool BackgroundsOnly { get; set; }
    /// <summary>--solo-primera (con --autotest): abrir sin nada guardado, como quien la usa por primera vez.</summary>
    public bool FirstRunOnly { get; set; }
    /// <summary>--solo-chat: solo el chat en pantalla y la portada.</summary>
    public bool ChatOnly { get; set; }
    /// <summary>--solo-camara-aparte: solo la cámara que se abre en su propio programa.</summary>
    public bool AsideOnly { get; set; }
    /// <summary>--solo-vst: solo los efectos VST3.</summary>
    public bool VstOnly { get; set; }
    /// <summary>SP4_VST_CULPABLE: segunda vuelta de esa prueba, con las escenas que guardó la primera.</summary>
    public static string? VstGuilty => Environment.GetEnvironmentVariable("SP4_VST_CULPABLE") is { Length: > 0 } id ? id : null;
    /// <summary>--solo-titulos: solo los títulos animados.</summary>
    public bool TitlesOnly { get; set; }
    /// <summary>--a-un-lado (con --autotest): la ventana queda fuera de la pantalla y no toma el foco. Para medir fluidez en una PC en uso.</summary>
    public bool Aside { get; set; }
    public bool AdOnly { get; set; }
    /// <summary>--solo-camara: solo la cámara compartida entre escenas.</summary>
    public bool SharedCameraOnly { get; set; }
    /// <summary>--solo-recorte: recortar por los lados, «Cuadrado» y que el menú no tape la cámara.</summary>
    public bool CropOnly { get; set; }
    /// <summary>--windows-vc (solo con --autotest): otra carpeta en lugar de System32, para probar un Visual C++ dañado o ausente.</summary>
    public string? WindowsRuntimeDir { get; private set; }
    /// <summary>--solo-escenas: solo ordenar las escenas arrastrando (y el clic que las escoge).</summary>
    public bool ScenesOnly { get; set; }
    /// <summary>Cualquiera de las dos pruebas con la interfaz del estudio (sin preguntar nada, sin buscar actualizaciones).</summary>
    public bool StudioAutoTest => AutoTest || AutoTestReopen;
    /// <summary>Canal de pruebas de Corillo por RTMPS (como sale la app de fábrica); «rtmp://media.corillo.live/pruebas» también sirve.</summary>
    public string Server { get; private set; } = "rtmps://media.corillo.live:1936/pruebas";
    public string StreamName { get; private set; } = "sp4-prueba";
    public int Seconds { get; private set; } = 45;
    public string? VideoPath { get; private set; }
    /// <summary>Solo para pruebas: carpeta con canciones para una fuente «Música».</summary>
    public string? MusicDir { get; private set; }
    /// <summary>--video-list CARPETA: tres videos cortos para probar la lista de videos.</summary>
    public string? VideoListDir { get; private set; }
    /// <summary>--camera-video: video que hace de cámara en el autotest (si falta, se usa --video).</summary>
    public string? CameraVideoPath { get; private set; }
    /// <summary>--color-video: video de prueba grabado «en S-Log3» (barras y grises) para probar los LUT en el lienzo real.</summary>
    public string? ColorVideoPath { get; private set; }
    /// <summary>Solo para pruebas: carpeta con juego.wav, voz.wav y ruido.wav (bajar al hablar y filtro de ruido).</summary>
    public string? AudioTestDir { get; private set; }
    /// <summary>Solo para pruebas: preset de x264 (p. ej. superfast en el runner sin GPU).</summary>
    public string? X264Preset { get; private set; }
    public string OutDir { get; private set; } = Path.Combine(Environment.CurrentDirectory, "autotest");

    public string? UpdateFeed { get; private set; }
    /// <summary>--report-url URL: adónde mandar los informes en vez de ajustes.json (pruebas: un receptor en la misma PC).</summary>
    public string? ReportUrl { get; private set; }
    public bool AutoTestUpdate { get; private set; }
    public bool AutoTestUpdateDone { get; private set; }
    public bool ApplyUpdate { get; private set; }
    public int UpdatePid { get; private set; }
    public string? UpdateTarget { get; private set; }
    public string? UpdateMarker { get; private set; }
    public string? LogDir { get; private set; }
    public List<string> RelaunchArgs { get; } = new();
    /// <summary>La puso el actualizador: escribir aquí cuando la app ya arrancó (si no, vuelve a la versión anterior).</summary>
    public string? UpdateStarted { get; private set; }
    /// <summary>La puso el actualizador al volver atrás: por qué no se pudo.</summary>
    public string? UpdateFailed { get; private set; }

    /// <summary>Corre una de las pruebas sin manos (el registro va a --out, no a %APPDATA%).</summary>
    public bool AnyAutoTest => AutoTest || AutoTestReopen || AutoTestUpdate || AutoTestUpdateDone;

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
                case "--autotest-reopen": o.AutoTestReopen = true; break;
                case "--red": o.Red = true; break;
                case "--red-local": o.Red = o.RedLocal = true; break;
                case "--control": o.Control = true; break;
                case "--capas": o.OverlayDir = Next(ref i); break;
                case "--juego-real": o.RealGame = Next(ref i); break;
                case "--solo-vertical": o.VerticalOnly = true; break;
                case "--solo-destinos": o.VerticalOnly = o.DestinationsOnly = true; break;
                case "--solo-fuentes": o.VerticalOnly = o.SourcesOnly = true; break;
                case "--solo-anuncio": o.VerticalOnly = o.AdOnly = true; break;
                case "--solo-camara-aparte": o.VerticalOnly = o.AsideOnly = true; break;
                case "--solo-vst": o.VerticalOnly = o.VstOnly = true; break;
                case "--solo-chat": o.VerticalOnly = o.ChatOnly = true; break;
                case "--solo-titulos": o.VerticalOnly = o.TitlesOnly = true; break;
                case "--solo-primera": o.FirstRunOnly = true; break;
                case "--solo-fondos": o.VerticalOnly = o.BackgroundsOnly = true; break;
                case "--a-un-lado": o.Aside = true; break;
                case "--solo-bordes": o.VerticalOnly = o.BordersOnly = true; break;
                case "--windows-vc": o.WindowsRuntimeDir = Next(ref i); break;
                case "--solo-escenas": o.VerticalOnly = o.ScenesOnly = true; break;
                case "--solo-recorte": o.VerticalOnly = o.CropOnly = true; break;
                case "--solo-camara": o.VerticalOnly = o.SharedCameraOnly = true; break;
                case "--solo-repetir": o.VerticalOnly = o.RepeatOnly = true; break;
                case "--solo-replay": o.VerticalOnly = o.ReplayOnly = true; break;
                case "--server": o.Server = Next(ref i) ?? o.Server; break;
                case "--name": o.StreamName = Next(ref i) ?? o.StreamName; break;
                case "--seconds": if (int.TryParse(Next(ref i), out int s)) o.Seconds = Math.Clamp(s, 10, 600); break;
                case "--video": o.VideoPath = Next(ref i); break;
                case "--music": o.MusicDir = Next(ref i); break;
                case "--video-list": o.VideoListDir = Next(ref i); break;
                case "--camera-video": o.CameraVideoPath = Next(ref i); break;
                case "--color-video": o.ColorVideoPath = Next(ref i); break;
                case "--audio": o.AudioTestDir = Next(ref i); break;
                case "--x264-preset": o.X264Preset = Next(ref i); break;
                case "--out": o.OutDir = Next(ref i) ?? o.OutDir; break;
                case "--update-feed": o.UpdateFeed = Next(ref i); break;
                case "--report-url": o.ReportUrl = Next(ref i); break;
                case "--autotest-update": o.AutoTestUpdate = true; break;
                case "--autotest-update-done": o.AutoTestUpdateDone = true; break;
                case "--apply-update": o.ApplyUpdate = true; break;
                case "--pid": if (int.TryParse(Next(ref i), out int pid)) o.UpdatePid = pid; break;
                case "--target": o.UpdateTarget = Next(ref i); break;
                case "--marker": o.UpdateMarker = Next(ref i); break;
                case "--log-dir": o.LogDir = Next(ref i); break;
                case "--relaunch-arg": if (Next(ref i) is { } ra) o.RelaunchArgs.Add(ra); break;
                case "--update-started": o.UpdateStarted = Next(ref i); break;
                case "--update-failed": o.UpdateFailed = Next(ref i); break;
            }
        }
        if (o.StudioAutoTest && o.DataDir == null) o.DataDir = Path.Combine(o.OutDir, "datos");
        return o;
    }
}
