namespace StreamerPro4.Core;

/// <summary>
/// Claves de la fuente «Música» en SourceConfig.Settings (se guardan en escenas.json).
/// </summary>
public static class MusicKeys
{
    /// <summary>Carpeta escogida (vacío si se escogieron archivos sueltos).</summary>
    public const string Folder = "folder";
    /// <summary>"true" = incluir subcarpetas.</summary>
    public const string Recursive = "recursive";
    /// <summary>Archivos sueltos, uno por línea (solo si no hay carpeta).</summary>
    public const string Files = "files";
    /// <summary>"true" = aleatorio.</summary>
    public const string Shuffle = "shuffle";
    /// <summary>"true" = repetir la lista al terminar (por defecto sí).</summary>
    public const string Repeat = "repeat";
    /// <summary>"true" = «Empezar a tocar al salir en vivo»: toca al salir en vivo y pausa al terminar. Falta = no.</summary>
    public const string PlayOnLive = "play_on_live";
    /// <summary>Índice (en la lista en orden) de la última canción que sonó, para seguir al reabrir.</summary>
    public const string Track = "track";
    /// <summary>Ruta de la última canción que sonó (más segura que el índice si la carpeta cambió).</summary>
    public const string TrackFile = "track_file";
}

/// <summary>
/// Claves de un «Video o archivo» que toca una carpeta en lista (además de las de <see cref="MusicKeys"/>: carpeta,
/// aleatorio, repetir, canción actual y «empezar al salir en vivo», que se usan igual).
/// </summary>
public static class VideoKeys
{
    /// <summary>"true" = toca la carpeta en lista (falta = un solo archivo en «local_file», como siempre).</summary>
    public const string Playlist = "playlist";
    /// <summary>Pausa en negro entre videos, en ms (falta o 0 = cambio rápido: el siguiente entra en cuanto termina, con un posible instante de negro).</summary>
    public const string GapMs = "gap_ms";
    /// <summary>"true" = la persona escogió «Leer con la tarjeta» a mano: ya no se decide solo por cada video.</summary>
    public const string HwManual = "hw_decode_manual";
    /// <summary>La pausa en negro que se ofrece (1 s).</summary>
    public const int ShortGapMs = 1000;

    public static bool IsPlaylist(SourceConfig c) => c.Kind == SourceKind.Media && c.Settings.TryGetValue(Playlist, out var v) && v == "true";
    public static int Gap(SourceConfig c) => c.Settings.TryGetValue(GapMs, out var v) && int.TryParse(v, out int ms) ? Math.Clamp(ms, 0, 5000) : 0;
}

/// <summary>
/// La lista de una fuente «Música»: qué archivos hay, en qué orden suenan, siguiente y anterior.
/// Lógica pura (sin libobs) para poder probarla; el reproductor de la app la usa para escoger el archivo.
/// </summary>
public sealed class MusicPlaylist
{
    /// <summary>Formatos que toca la fuente de medios de OBS (FFmpeg) y que se buscan en la carpeta.</summary>
    public static readonly string[] Extensions = { ".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus" };

    public static bool IsAudioFile(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Videos que lee la fuente de medios de OBS (FFmpeg) en una lista de videos.</summary>
    public static readonly string[] VideoExtensions = { ".mp4", ".mkv", ".mov", ".webm", ".flv", ".ts", ".m4v", ".avi" };

    public static bool IsVideoFile(string path) =>
        VideoExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Filtro para el diálogo de abrir archivos de Windows.</summary>
    public static string DialogPattern => string.Join(";", Extensions.Select(e => "*" + e));

    /// <summary>
    /// Canciones de una carpeta (y sus subcarpetas si se pide), ordenadas por ruta sin importar mayúsculas.
    /// Una carpeta que no existe o no se puede leer da una lista vacía; las subcarpetas sin permiso se saltan.
    /// </summary>
    public static List<string> Scan(string folder, bool recursive) => Scan(folder, recursive, IsAudioFile);

    /// <summary>Videos de una carpeta (lista de videos), por nombre.</summary>
    public static List<string> ScanVideos(string folder, bool recursive = false) => Scan(folder, recursive, IsVideoFile);

    static List<string> Scan(string folder, bool recursive, Func<string, bool> wanted)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return list;
        var opts = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*", opts))
                if (wanted(f)) list.Add(f);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>Lista de una fuente guardada: la carpeta si hay, si no los archivos sueltos (solo los de audio).</summary>
    public static List<string> FromConfig(SourceConfig c)
    {
        string Get(string k) => c.Settings.TryGetValue(k, out var v) ? v : "";
        string folder = Get(MusicKeys.Folder);
        Func<string, bool> wanted = c.Kind == SourceKind.Media ? IsVideoFile : IsAudioFile;
        if (folder.Length > 0) return Scan(folder, Get(MusicKeys.Recursive) == "true", wanted);
        return Get(MusicKeys.Files).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(wanted).ToList();
    }

    /// <summary>Nombre para mostrar: el nombre del archivo sin la extensión.</summary>
    public static string TitleOf(string path) => Path.GetFileNameWithoutExtension(path);

    readonly Random _random;
    int[] _order;
    int _pos;

    /// <summary>Archivos en orden (el de la carpeta o el escogido).</summary>
    public IReadOnlyList<string> Files { get; }
    public bool Shuffle { get; }
    public bool Repeat { get; }
    public int Count => Files.Count;
    public bool IsEmpty => Files.Count == 0;

    /// <summary>Índice en <see cref="Files"/> de la canción actual (-1 si la lista está vacía).</summary>
    public int CurrentIndex => IsEmpty ? -1 : _order[_pos];
    public string? Current => IsEmpty ? null : Files[_order[_pos]];
    /// <summary>Posición dentro del orden de esta vuelta (0 = la primera que suena).</summary>
    public int Position => _pos;

    /// <param name="start">Índice en <paramref name="files"/> por donde empezar (la última que sonó); con aleatorio va primero.
    /// null = desde el principio (o una al azar si es aleatorio).</param>
    /// <param name="random">Para las pruebas (semilla fija).</param>
    public MusicPlaylist(IReadOnlyList<string> files, bool shuffle, bool repeat, int? start = null, Random? random = null)
    {
        Files = files;
        Shuffle = shuffle;
        Repeat = repeat;
        _random = random ?? new Random();
        int first = files.Count == 0 || start == null ? -1 : Math.Clamp(start.Value, 0, files.Count - 1);
        _order = BuildOrder(first: first, avoidFirst: -1);
        _pos = shuffle || first < 0 ? 0 : first;
    }

    /// <summary>
    /// Orden de una vuelta. En orden: 0..n-1. Aleatorio: una permutación (cada canción una vez por vuelta);
    /// <paramref name="first"/> va primero si se da, y <paramref name="avoidFirst"/> no va primero (para que al
    /// empezar otra vuelta no se repita la que acaba de sonar).
    /// </summary>
    int[] BuildOrder(int first, int avoidFirst)
    {
        int n = Files.Count;
        var order = Enumerable.Range(0, n).ToArray();
        if (!Shuffle || n == 0) return order;
        for (int i = n - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        if (first >= 0)
        {
            int k = Array.IndexOf(order, first);
            (order[0], order[k]) = (order[k], order[0]);
        }
        else if (avoidFirst >= 0 && n > 1 && order[0] == avoidFirst)
        {
            int k = 1 + _random.Next(n - 1);
            (order[0], order[k]) = (order[k], order[0]);
        }
        return order;
    }

    /// <summary>Pasa a la siguiente. Al final de la vuelta: con «repetir» empieza otra (barajada otra vez si es aleatorio); sin «repetir» devuelve false y se queda en la última.</summary>
    public bool Next()
    {
        if (IsEmpty) return false;
        if (_pos + 1 < _order.Length) { _pos++; return true; }
        if (!Repeat) return false;
        int last = _order[_pos];
        _order = BuildOrder(first: -1, avoidFirst: last);
        _pos = 0;
        return true;
    }

    /// <summary>Vuelve a la anterior. En la primera: con «repetir» va a la última de la vuelta; sin «repetir» se queda (false).</summary>
    public bool Previous()
    {
        if (IsEmpty) return false;
        if (_pos > 0) { _pos--; return true; }
        if (!Repeat) return false;
        _pos = _order.Length - 1;
        return true;
    }

    /// <summary>
    /// La canción actual si se puede tocar, si no la siguiente que sí (saltando las que <paramref name="playable"/> rechace,
    /// p. ej. archivos borrados). Devuelve las saltadas. null si ninguna se puede tocar (o se acabó la lista sin «repetir»).
    /// </summary>
    public string? SkipToPlayable(Func<string, bool> playable, List<string>? skipped = null, bool forward = true)
    {
        if (IsEmpty) return null;
        var bad = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int tries = 0; tries <= Files.Count * 2; tries++)
        {
            var cur = Current!;
            if (!bad.Contains(cur) && playable(cur)) return cur;
            if (bad.Add(cur)) skipped?.Add(cur);
            // Todas probadas y ninguna sirve.
            if (bad.Count >= Files.Count) return null;
            if (!(forward ? Next() : Previous())) return null;
        }
        return null;
    }
}
