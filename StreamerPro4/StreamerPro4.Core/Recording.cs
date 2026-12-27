namespace StreamerPro4.Core;

/// <summary>Qué se graba y de qué lienzo salen los clips en un momento.</summary>
public readonly record struct RecordPlan(bool RecordHorizontal, bool RecordVertical, bool ClipsHorizontal, bool ClipsVertical)
{
    public static readonly RecordPlan None = default;
    /// <summary>Hace falta algo del lienzo horizontal / vertical en la PC (codificador propio o compartido).</summary>
    public bool NeedsHorizontal => RecordHorizontal || ClipsHorizontal;
    public bool NeedsVertical => RecordVertical || ClipsVertical;
    public bool Any => NeedsHorizontal || NeedsVertical;
}

/// <summary>
/// Al pedir un clip: Save = hay búfer, se guarda; Off = los clips están apagados (aviso con «Prender clips»);
/// Failed = prendidos y en vivo o grabando, pero el búfer no arrancó o se cayó; NotActive = prendidos, pero sin
/// transmitir ni grabar (el búfer solo existe entonces).
/// </summary>
public enum ClipAsk { Save, Off, Failed, NotActive }

/// <summary>Problemas de la carpeta antes de grabar (se dicen antes de empezar, no a mitad).</summary>
public enum RecordFolderProblem { None, Empty, CannotCreate, NoPermission, LowSpace }

/// <summary>
/// «Grabar en esta PC»: el horizontal, el vertical o los dos a archivos MP4, con o sin transmitir, y clips (los últimos
/// N segundos) con una tecla. Todo apagado de fábrica: sin grabar ni clips no existe ningún codificador ni salida extra.
/// Lógica pura, probada en StreamerPro4.Tests.
/// </summary>
public static class Recording
{
    // Qué grabar (RecordWhat) y de dónde los clips (ClipCanvas).
    public const string Horizontal = "horizontal", Vertical = "vertical", Both = "ambos", Off = "no";
    public const string FolderName = "Streamer Pro";
    public static readonly int[] ClipChoices = { 15, 30, 60, 90, 120, 180, 300 };
    public const int DefaultClipSeconds = 30;
    /// <summary>
    /// Tecla global de fábrica para guardar un clip (se cambia en Ajustes: <see cref="AppSettings.ClipHotkey"/>). Se registra con el búfer de clips prendido y también en vivo o grabando con los
    /// clips apagados (para avisar «Los clips están apagados» en vez de no hacer nada). Sin transmitir ni grabar no se
    /// roba la tecla. Ver <see cref="WantsClipKey"/>.
    /// </summary>
    public const string HotkeyText = "Ctrl+Alt+C";
    /// <summary>Menos de esto libre en el disco: no se graba (una hora de 1080p a ~12 Mbps son ~5 GB).</summary>
    public const long MinFreeBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// Qué pasa al pedir un clip (tecla, botón «Guardar clip» o Stream Deck). clipsEnabled = «Clips con tecla» prendido en
    /// Ajustes; bufferOn = el búfer de clips existe ahora; active = en vivo (o conectando) o grabando un archivo.
    /// </summary>
    public static ClipAsk WhenClipAsked(bool clipsEnabled, bool bufferOn, bool active) =>
        bufferOn ? ClipAsk.Save
        : !clipsEnabled ? ClipAsk.Off
        : active ? ClipAsk.Failed
        : ClipAsk.NotActive;

    /// <summary>
    /// La tecla <see cref="HotkeyText"/> se registra con el búfer prendido, o en vivo/grabando con los clips apagados (para
    /// el aviso con «Prender clips»). Sin transmitir ni grabar no se registra: no se le quita la tecla a otro programa.
    /// </summary>
    public static bool WantsClipKey(bool clipsEnabled, bool bufferOn, bool active) => bufferOn || (!clipsEnabled && active);

    /// <summary>El botón «Guardar clip» se ve donde la tecla funciona (o avisa).</summary>
    public static bool ShowClipButton(bool clipsEnabled, bool bufferOn, bool active) => WantsClipKey(clipsEnabled, bufferOn, active);

    public static string NormalizeWhat(string? s) => s is Horizontal or Vertical or Both ? s : Both;
    public static string NormalizeClipCanvas(string? s) => s is Horizontal or Vertical or Both ? s : Off;
    /// <summary>La tecla de los clips; vacía o que no se entiende = la de fábrica.</summary>
    public static string NormalizeClipHotkey(string? s) => Hotkeys.TryParse(s ?? "", out var c) ? Hotkeys.Format(c) : HotkeyText;
    /// <summary>«30 s», «90 s», «2 min», «5 min».</summary>
    public static string LengthText(int seconds) => seconds >= 120 && seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds} s";
    public static int NormalizeClipSeconds(int s) => ClipChoices.Contains(s) ? s : DefaultClipSeconds;

    public static string DefaultFolder(string myVideos) => Path.Combine(myVideos, FolderName);

    /// <summary>La carpeta escogida, o «Videos\Streamer Pro».</summary>
    public static string Folder(AppSettings s, string myVideos) =>
        string.IsNullOrWhiteSpace(s.RecordFolder) ? DefaultFolder(myVideos) : s.RecordFolder.Trim();

    /// <summary>«Horizontal 2026-12-20 21-30-05.mp4» / «Vertical …».</summary>
    public static string FileName(bool vertical, DateTime t) => $"{(vertical ? "Vertical" : "Horizontal")} {t:yyyy-MM-dd HH-mm-ss}.mp4";

    /// <summary>Formato de nombre de los clips para el replay_buffer de libobs (os_generate_formatted_filename).</summary>
    public static string ClipNameFormat(bool vertical) => $"Clip {(vertical ? "vertical" : "horizontal")} %CCYY-%MM-%DD %hh-%mm-%ss";

    /// <summary>El nombre que queda (mismo formato que <see cref="ClipNameFormat"/>).</summary>
    public static string ClipFileName(bool vertical, DateTime t) => $"Clip {(vertical ? "vertical" : "horizontal")} {t:yyyy-MM-dd HH-mm-ss}.mp4";

    /// <summary>Si ya existe, «… (2).mp4», «… (3).mp4»: nunca se pisa una grabación.</summary>
    public static string UniquePath(string folder, string fileName, Func<string, bool> exists)
    {
        string path = Path.Combine(folder, fileName);
        if (!exists(path)) return path;
        string stem = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
        for (int i = 2; i < 1000; i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!exists(path)) return path;
        }
        return Path.Combine(folder, $"{stem} {Guid.NewGuid():N}{ext}");
    }

    /// <summary>El destino del vertical es «No transmitir (solo grabar)».</summary>
    public static bool VerticalRecordsOnly(AppSettings s) => VerticalDestinations.Get(s.VerticalPlatform).Id == VerticalDestinations.Record;

    /// <summary>El vertical sale a una plataforma con este formato.</summary>
    public static bool StreamsVertical(AppSettings s, OutputFormat f) => f.HasVertical() && !VerticalRecordsOnly(s) && s.VerticalEnabled;

    /// <summary>
    /// Qué se graba. Solo se graba un lienzo que existe en el formato (en «Horizontal» no hay vertical: costo cero).
    /// <paramref name="live"/>: hay transmisión. <paramref name="recordButton"/>: se tocó GRABAR.
    /// Grabar = GRABAR, o «Grabar al salir en vivo», o el vertical con destino «No transmitir (solo grabar)».
    /// Los clips están mientras haya transmisión o grabación, o con REPLAY prendido (<paramref name="replay"/>: sin transmitir
    /// ni grabar), del lienzo escogido o de los dos.
    /// </summary>
    public static RecordPlan Plan(AppSettings s, OutputFormat f, bool live, bool recordButton, bool replay = false)
    {
        bool h = f.HasHorizontal(), v = f.HasVertical();
        string what = NormalizeWhat(s.RecordWhat);
        bool rec = recordButton || (live && s.RecordOnLive);
        bool recH = rec && h && what is Horizontal or Both;
        bool recV = (rec && v && what is Vertical or Both) || (live && v && VerticalRecordsOnly(s));
        bool session = live || recordButton || replay;
        string clips = ClipsFrom(s, f);
        return new RecordPlan(recH, recV, session && h && (clips is Horizontal or Both), session && v && (clips is Vertical or Both));
    }

    /// <summary>
    /// De dónde salen los clips con este formato: el lienzo escogido y, si el formato no lo tiene, el que haya en pantalla
    /// (el replay nunca se niega por eso). El ajuste no cambia: al volver a «Horizontal + Vertical» sale lo escogido.
    /// </summary>
    public static string ClipsFrom(AppSettings s, OutputFormat f) => NormalizeClipCanvas(s.ClipCanvas) switch
    {
        Off => Off,
        _ when !f.HasVertical() => Horizontal,
        _ when !f.HasHorizontal() => Vertical,
        var c => c,
    };

    /// <summary>Lo que se pidió grabar y este formato no tiene (para avisarlo): «vertical» en «Horizontal», etc.</summary>
    public static string? MissingCanvas(AppSettings s, OutputFormat f)
    {
        string what = NormalizeWhat(s.RecordWhat);
        if (what == Vertical && !f.HasVertical()) return Vertical;
        if (what == Horizontal && !f.HasHorizontal()) return Horizontal;
        return null;
    }

    /// <summary>
    /// Revisa la carpeta con lo que dice el sistema (inyectado para probarlo). <paramref name="canWrite"/> crea la carpeta
    /// si falta y prueba escribir: null = no se pudo crear, false = sin permiso.
    /// </summary>
    public static RecordFolderProblem Check(string folder, Func<string, bool?> canWrite, Func<string, long?> freeBytes)
    {
        if (string.IsNullOrWhiteSpace(folder)) return RecordFolderProblem.Empty;
        bool? w = canWrite(folder);
        if (w == null) return RecordFolderProblem.CannotCreate;
        if (w == false) return RecordFolderProblem.NoPermission;
        if (freeBytes(folder) is { } free && free < MinFreeBytes) return RecordFolderProblem.LowSpace;
        return RecordFolderProblem.None;
    }
}
