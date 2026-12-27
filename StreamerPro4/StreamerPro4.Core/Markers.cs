namespace StreamerPro4.Core;

/// <summary>A qué corresponde un renglón de marcadores: la transmisión o una grabación (horizontal / vertical).</summary>
public enum MarkerTargetKind { Stream, Horizontal, Vertical }

/// <summary>Un marcador en un archivo: la hora relativa al inicio de esa transmisión o grabación y el renglón que se escribe.</summary>
public sealed record MarkerEntry(MarkerTargetKind Kind, string File, string? Media, TimeSpan At, string Line);

/// <summary>
/// Un marcador hecho: su número en la sesión, un renglón por cada archivo que lo recibe y, si está en vivo, la hora de la
/// transmisión (aunque su archivo no se escriba porque se está grabando).
/// </summary>
public sealed record MarkerResult(int Number, IReadOnlyList<MarkerEntry> Entries, TimeSpan? StreamAt = null)
{
    /// <summary>La hora que se le enseña a la persona: la de la transmisión si está en vivo; si no, la de la primera grabación.</summary>
    public TimeSpan Primary => StreamAt ?? Entries[0].At;
}

/// <summary>
/// Marcadores con tecla (docs/stream-deck.md, «Marcadores»): se toca la tecla (o el botón del Stream Deck) cuando pasa
/// algo chévere y queda la hora, relativa al inicio de la transmisión y de cada grabación activa, en un .txt al lado de
/// cada archivo grabado («HH:MM:SS  Marcador N», un renglón por marcador). Sin temporizadores ni procesar video: solo
/// se guarda cuándo empezó cada cosa (un número) y se hace una resta al marcar. Lógica pura, probada en StreamerPro4.Tests;
/// la app escribe los renglones (<see cref="MarkerEntry"/>) y mete el capítulo en el MP4.
/// </summary>
public sealed class MarkerBook
{
    public const string Extension = ".marcadores.txt";

    sealed class Target
    {
        public required MarkerTargetKind Kind { get; init; }
        public required string File { get; init; }
        public string? Media { get; init; }
        public required long Start { get; init; }
        public int Lines { get; set; }
        /// <summary>Tiempo en pausa ya cerrado (en ticks) y, si está en pausa ahora, desde cuándo.</summary>
        public long Paused { get; set; }
        public long? PausedSince { get; set; }
        public long Elapsed(long now) => now - Start - Paused - (PausedSince is { } p ? now - p : 0);
    }

    readonly Func<long> _now;
    readonly double _ticksPerSecond;
    Target? _stream;
    readonly List<Target> _recordings = new();

    /// <param name="now">Reloj monotónico (Stopwatch.GetTimestamp en la app; uno falso en las pruebas).</param>
    /// <param name="ticksPerSecond">Stopwatch.Frequency en la app.</param>
    public MarkerBook(Func<long> now, double ticksPerSecond) { _now = now; _ticksPerSecond = ticksPerSecond; }

    /// <summary>Marcadores de la sesión (vuelve a 0 cuando empieza algo con nada activo).</summary>
    public int Count { get; private set; }
    /// <summary>La hora del último marcador («00:12:34»); null si no hay en esta sesión.</summary>
    public string? Last { get; private set; }
    /// <summary>Hay algo que marcar (en vivo o grabando).</summary>
    public bool Active => _stream != null || _recordings.Count > 0;
    /// <summary>La transmisión ya está anotada (para no recalcular su archivo).</summary>
    public bool StreamActive => _stream != null;

    void BeginIfIdle()
    {
        if (Active) return;
        Count = 0;
        Last = null;
    }

    /// <summary>La transmisión salió al aire. <paramref name="file"/>: el .txt de la transmisión (se escribe solo si hace falta).</summary>
    public void StreamStarted(string file)
    {
        if (_stream != null) return;
        BeginIfIdle();
        _stream = new Target { Kind = MarkerTargetKind.Stream, File = file, Start = _now() };
    }

    public void StreamEnded() => _stream = null;

    /// <summary>Empezó a grabarse <paramref name="media"/> (justo después de que arrancó la salida).</summary>
    public void RecordingStarted(string media, bool vertical)
    {
        if (_recordings.Any(r => SamePath(r.Media, media))) return;
        BeginIfIdle();
        _recordings.Add(new Target
        {
            Kind = vertical ? MarkerTargetKind.Vertical : MarkerTargetKind.Horizontal,
            File = FileFor(media), Media = media, Start = _now(),
        });
    }

    public void RecordingEnded(string media) => _recordings.RemoveAll(r => SamePath(r.Media, media));

    /// <summary>
    /// La grabación se pausó o se reanudó: el tiempo en pausa no está en el archivo, así que no cuenta (un marcador en
    /// pausa queda en el punto donde se pausó).
    /// </summary>
    public void RecordingPaused(string media, bool paused)
    {
        var r = _recordings.FirstOrDefault(x => SamePath(x.Media, media));
        if (r == null) return;
        long now = _now();
        if (paused && r.PausedSince == null) r.PausedSince = now;
        else if (!paused && r.PausedSince is { } since) { r.Paused += now - since; r.PausedSince = null; }
    }

    static bool SamePath(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Marca ahora. null = no hay nada que marcar (ni en vivo ni grabando). Va a cada grabación activa; a la transmisión
    /// cuando no se graba nada (o si su archivo ya empezó, para no dejarlo a medias si se empezó a grabar después).
    /// </summary>
    public MarkerResult? Mark()
    {
        if (!Active) return null;
        long now = _now();
        int n = ++Count;
        var entries = new List<MarkerEntry>();
        if (_stream != null && (_recordings.Count == 0 || _stream.Lines > 0)) entries.Add(Entry(_stream, now, n));
        foreach (var r in _recordings) entries.Add(Entry(r, now, n));
        TimeSpan? streamAt = _stream == null ? null : TimeSpan.FromSeconds(Math.Max(0, (now - _stream.Start) / _ticksPerSecond));
        var result = new MarkerResult(n, entries, streamAt);
        Last = FormatTime(result.Primary);
        return result;
    }

    MarkerEntry Entry(Target t, long now, int n)
    {
        var at = TimeSpan.FromSeconds(Math.Max(0, t.Elapsed(now) / _ticksPerSecond));
        t.Lines++;
        return new MarkerEntry(t.Kind, t.File, t.Media, at, Line(at, n));
    }

    // ---------------------------------------------------------------- formatos

    /// <summary>«Horizontal 2026-12-20 21-30-05.mp4» → «Horizontal 2026-12-20 21-30-05.marcadores.txt» (misma carpeta).</summary>
    public static string FileFor(string media)
    {
        string dir = Path.GetDirectoryName(media) ?? "";
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(media) + Extension);
    }

    /// <summary>En vivo sin grabar: «Transmisión 2026-12-20 21-30-05.marcadores.txt» con la hora en que salió al aire.</summary>
    public static string StreamFileName(DateTime start) => $"Transmisión {start:yyyy-MM-dd HH-mm-ss}{Extension}";

    /// <summary>«00:12:34» (horas, minutos y segundos completos; pasadas 24 h siguen las horas: «25:00:01»).</summary>
    public static string FormatTime(TimeSpan t)
    {
        long s = (long)Math.Floor(Math.Max(0, t.TotalSeconds));
        return $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}";
    }

    /// <summary>«00:12:34  Marcador 3»: lo entienden los reproductores, editores y los capítulos de YouTube.</summary>
    public static string Line(TimeSpan at, int n) => $"{FormatTime(at)}  Marcador {n}";

    /// <summary>Nombre del capítulo dentro del MP4.</summary>
    public static string ChapterName(int n) => $"Marcador {n}";

    /// <summary>Lee un .marcadores.txt (pruebas y autotest): la hora de cada renglón válido.</summary>
    public static List<TimeSpan> ParseFile(IEnumerable<string> lines)
    {
        var list = new List<TimeSpan>();
        foreach (var raw in lines)
        {
            var parts = raw.Trim().Split(' ', 2);
            var hms = parts[0].Split(':');
            if (hms.Length == 3 && int.TryParse(hms[0], out int h) && int.TryParse(hms[1], out int m) && int.TryParse(hms[2], out int s))
                list.Add(new TimeSpan(h, m, s));
        }
        return list;
    }
}

/// <summary>Una tecla global (modificadores de RegisterHotKey + código virtual de Windows).</summary>
public readonly record struct HotkeyCombo(uint Modifiers, uint Vk)
{
    public const uint Alt = 0x1, Ctrl = 0x2, Shift = 0x4, Win = 0x8;
}

/// <summary>
/// Teclas globales escritas como texto («Ctrl+Alt+M»). Se aceptan Ctrl/Control, Alt, Shift/Mayús y Win con una letra,
/// un número o F1–F24. Tiene que llevar Ctrl, Alt o Win (para no robarle una letra suelta al juego), salvo F13–F24,
/// que se pueden solas: no están en los teclados y las botoneras baratas las mandan.
/// </summary>
public static class Hotkeys
{
    /// <summary>De fábrica, la de marcar.</summary>
    public const string DefaultMarker = "Ctrl+Alt+M";

    /// <summary>Acciones con tecla global opcional (sin asignar de fábrica). La de marcar y la de clips van aparte.</summary>
    public static class Actions
    {
        public const string Pause = "pausa", Clips = "clips", Mic = "mic", Screenshot = "captura", Ad = "anuncio";
        public static readonly string[] All = { Pause, Clips, Mic, Screenshot, Ad };
    }

    /// <summary>
    /// Las teclas de las acciones como quedan guardadas: solo las acciones conocidas, cada una en su forma de siempre;
    /// las vacías o que no se entienden se quitan (sin tecla).
    /// </summary>
    public static Dictionary<string, string> NormalizeActions(Dictionary<string, string>? keys)
    {
        var r = new Dictionary<string, string>();
        if (keys == null) return r;
        foreach (var a in Actions.All)
            if (keys.TryGetValue(a, out var t) && TryParse(t, out var c)) r[a] = Format(c);
        return r;
    }

    /// <summary>
    /// Revisa que ninguna tecla se repita (contando la de clips, que es fija). Devuelve el texto de la que choca, o null.
    /// </summary>
    public static string? FindConflict(IEnumerable<string> keys, string clipKey)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { clipKey };
        foreach (var k in keys)
        {
            if (string.IsNullOrWhiteSpace(k)) continue;
            string f = TryParse(k, out var c) ? Format(c) : k.Trim();
            if (!seen.Add(f)) return f;
        }
        return null;
    }

    public static bool TryParse(string? text, out HotkeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Any(p => p.Length == 0)) return false;
        uint mods = 0;
        foreach (var p in parts[..^1])
        {
            uint m = p.ToLowerInvariant() switch
            {
                "ctrl" or "control" => HotkeyCombo.Ctrl,
                "alt" => HotkeyCombo.Alt,
                "shift" or "mayús" or "mayus" => HotkeyCombo.Shift,
                "win" or "windows" => HotkeyCombo.Win,
                _ => 0,
            };
            if (m == 0 || (mods & m) != 0) return false;
            mods |= m;
        }
        string key = parts[^1].ToUpperInvariant();
        uint vk;
        int fn = 0;
        if (key.Length == 1 && key[0] is >= 'A' and <= 'Z') vk = key[0];
        else if (key.Length == 1 && key[0] is >= '0' and <= '9') vk = key[0];
        else if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out fn) && fn is >= 1 and <= 24) vk = (uint)(0x70 + fn - 1);
        else return false;
        bool strongMod = (mods & (HotkeyCombo.Ctrl | HotkeyCombo.Alt | HotkeyCombo.Win)) != 0;
        if (!strongMod && fn < 13) return false;
        combo = new HotkeyCombo(mods, vk);
        return true;
    }

    /// <summary>El texto de siempre: «Ctrl+Alt+Shift+Win+Tecla».</summary>
    public static string Format(HotkeyCombo c)
    {
        var parts = new List<string>();
        if ((c.Modifiers & HotkeyCombo.Ctrl) != 0) parts.Add("Ctrl");
        if ((c.Modifiers & HotkeyCombo.Alt) != 0) parts.Add("Alt");
        if ((c.Modifiers & HotkeyCombo.Shift) != 0) parts.Add("Shift");
        if ((c.Modifiers & HotkeyCombo.Win) != 0) parts.Add("Win");
        parts.Add(c.Vk is >= 0x70 and <= 0x87 ? $"F{c.Vk - 0x70 + 1}" : ((char)c.Vk).ToString());
        return string.Join("+", parts);
    }

    /// <summary>
    /// La tecla de marcar como queda guardada: "" = sin tecla; la escrita, en su forma de siempre; si no se entiende,
    /// la de fábrica.
    /// </summary>
    public static string NormalizeMarker(string? text)
    {
        if (text == null) return DefaultMarker;
        if (text.Trim().Length == 0) return "";
        return TryParse(text, out var c) ? Format(c) : DefaultMarker;
    }
}
