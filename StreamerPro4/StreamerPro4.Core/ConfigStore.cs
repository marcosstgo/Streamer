using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamerPro4.Core;

/// <summary>
/// Guarda y lee ajustes y escenas en JSON. Por defecto en %APPDATA%\StreamerPro4\.
/// Escribe en un archivo temporal y lo reemplaza, así un apagón no deja el archivo a medias.
/// Si algo del archivo no se entiende (lo guardó una versión más nueva, o está mal), salta solo eso y conserva lo demás.
/// Si el archivo entero no se puede leer, empieza con valores por defecto. En los dos casos queda antes una copia
/// con fecha del archivo como estaba (.danado-AAAAMMDD-HHMMSS).
/// Las escenas guardan además la versión anterior (.anterior): si la PC se apaga de golpe, Windows puede dejar el archivo
/// nuevo en ceros, y entonces se abre la anterior en vez de lo de fábrica.
/// </summary>
public sealed class ConfigStore
{
    public const string SettingsFile = "ajustes.json";
    public const string ScenesFile = "escenas.json";

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Directory { get; }

    public ConfigStore(string? directory = null)
    {
        Directory = directory ?? DefaultDirectory();
        System.IO.Directory.CreateDirectory(Directory);
    }

    public const string OfficialFolder = "StreamerPro4";
    public const string TestFolder = "StreamerPro4-prueba";

    /// <summary>
    /// Carpeta de fábrica dentro de %APPDATA%. Las copias de PRUEBA la cambian al arrancar por <see cref="TestFolder"/>:
    /// guardan escenas que la versión publicada puede no entender, así que no comparten archivos con ella.
    /// </summary>
    public static string DefaultFolder { get; set; } = OfficialFolder;

    public static string DefaultDirectory() => InAppData(DefaultFolder);

    static string InAppData(string folder) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), folder);

    /// <summary>Copia de prueba: usa su propia carpeta y la primera vez trae los ajustes y escenas de la publicada (que no se tocan).</summary>
    public static void UseTestFolder()
    {
        DefaultFolder = TestFolder;
        try { Seed(InAppData(OfficialFolder), InAppData(TestFolder)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // sin copia: empieza de fábrica
    }

    /// <summary>Copia ajustes y escenas de una carpeta a otra: solo el que falte, sin pisar nada.</summary>
    public static void Seed(string from, string to)
    {
        System.IO.Directory.CreateDirectory(to);
        foreach (var f in new[] { SettingsFile, ScenesFile }.Where(f => File.Exists(Path.Combine(from, f)) && !File.Exists(Path.Combine(to, f))))
            File.Copy(Path.Combine(from, f), Path.Combine(to, f));
    }

    public string SettingsPath => Path.Combine(Directory, SettingsFile);
    public string ScenesPath => Path.Combine(Directory, ScenesFile);
    /// <summary>Las escenas como estaban antes del último guardado.</summary>
    public string ScenesPreviousPath => ScenesPath + ".anterior";
    public bool HasScenes => File.Exists(ScenesPath);
    /// <summary>Archivos que no se pudieron leer (dañados): se guardó una copia «.danado-fecha» y se usó lo de fábrica.</summary>
    public List<string> Damaged { get; } = new();
    /// <summary>Archivos dañados que se recuperaron con su versión anterior (también queda la copia «.danado-fecha»).</summary>
    public List<string> Recovered { get; } = new();
    /// <summary>Lo que esta versión no entendió y saltó (fuentes por su nombre, ajustes por su ruta); lo demás se conservó.</summary>
    public List<string> Skipped { get; } = new();

    public AppSettings LoadSettings() => (Read<AppSettings>(SettingsPath) ?? new AppSettings()).Normalize();
    public void SaveSettings(AppSettings s) => Write(SettingsPath, s);

    /// <summary>Las escenas guardadas, o null si no hay (primera vez).</summary>
    public SceneCollection? LoadScenes() => Read<SceneCollection>(ScenesPath, ScenesPreviousPath)?.Normalize();
    public void SaveScenes(SceneCollection c) => Write(ScenesPath, c, ScenesPreviousPath);

    /// <summary>Tope de cosas que se saltan antes de dar el archivo entero por dañado.</summary>
    const int MaxSkips = 200;

    /// <param name="previous">La versión anterior, si se guarda: se usa solo si este archivo existe y no hay forma de leerlo.</param>
    T? Read<T>(string path, string? previous = null) where T : class
    {
        if (!File.Exists(path)) return null; // sin archivo es la primera vez (o se borró a propósito): no se usa la anterior
        string text = File.ReadAllText(path);
        try
        {
            return JsonSerializer.Deserialize<T>(text, Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            SetAside(path, text);
            if (ReadSkipping<T>(text) is { } r)
            {
                lock (Skipped) Skipped.AddRange(r.Skipped);
                return r.Value;
            }
            string what = $"{Path.GetFileName(path)} ({ex.GetType().Name}: {ex.Message})";
            if (previous != null && ReadPrevious<T>(previous) is { } prev)
            {
                lock (Recovered) Recovered.Add(what);
                return prev;
            }
            lock (Damaged) Damaged.Add(what);
            return null;
        }
    }

    /// <summary>La versión anterior, o null si no hay o tampoco se puede leer.</summary>
    T? ReadPrevious<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            string text = File.ReadAllText(path);
            try { return JsonSerializer.Deserialize<T>(text, Json); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
            {
                if (ReadSkipping<T>(text) is not { } r) return null;
                lock (Skipped) Skipped.AddRange(r.Skipped);
                return r.Value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Vuelve a leer quitando, una por una, las cosas que no se entienden: el error de JSON dice la ruta exacta. Una fuente
    /// de un tipo que esta versión no conoce se va entera; un ajuste suelto queda en lo de fábrica. null = no hay arreglo.
    /// </summary>
    static (T Value, List<string> Skipped)? ReadSkipping<T>(string text) where T : class
    {
        var skipped = new List<string>();
        try
        {
            var root = JsonNode.Parse(text);
            for (int i = 0; root != null && i <= MaxSkips; i++)
            {
                try { return root.Deserialize<T>(Json) is { } v ? (v, skipped) : null; }
                catch (JsonException ex)
                {
                    if (RemoveAt(root, ex.Path) is not { } what) return null;
                    skipped.Add(what);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or InvalidOperationException) { }
        return null;
    }

    /// <summary>Quita del árbol lo que está en esa ruta («$.Scenes[0].Sources[2].Kind») y dice qué fue. null = no se pudo.</summary>
    static string? RemoveAt(JsonNode root, string? jsonPath)
    {
        if (ParsePath(jsonPath) is not { Count: > 0 } steps) return null;
        var parents = new List<JsonNode>();
        JsonNode? node = root;
        foreach (var step in steps)
        {
            if (node == null) return null;
            parents.Add(node);
            node = step switch
            {
                string key when node is JsonObject o => o[key],
                int index when node is JsonArray a && index < a.Count => a[index],
                _ => null,
            };
        }
        // Sin saber de qué tipo es, una fuente no sirve: se va completa (si no, saldría como una pantalla).
        if (steps[^1] is nameof(SourceConfig.Kind) && steps.Count >= 2 && steps[^2] is int at && parents[^2] is JsonArray list)
        {
            string name = (parents[^1] as JsonObject)?[nameof(SourceConfig.Name)]?.ToString() ?? "";
            string kind = node?.ToString() ?? "?";
            list.RemoveAt(at);
            return name.Length > 0 ? $"{name} ({kind})" : kind;
        }
        bool removed = steps[^1] switch
        {
            string key when parents[^1] is JsonObject o => o.Remove(key),
            int index when parents[^1] is JsonArray a && index < a.Count => RemoveIndex(a, index),
            _ => false,
        };
        return removed ? jsonPath : null;
    }

    static bool RemoveIndex(JsonArray a, int index) { a.RemoveAt(index); return true; }

    /// <summary>«$.A[2]['b.c']» → "A", 2, "b.c". null si no se entiende.</summary>
    static List<object>? ParsePath(string? p)
    {
        if (string.IsNullOrEmpty(p) || p[0] != '$') return null;
        var steps = new List<object>();
        int i = 1;
        while (i < p.Length)
        {
            if (p[i] == '.')
            {
                int end = p.IndexOfAny(new[] { '.', '[' }, i + 1);
                if (end < 0) end = p.Length;
                steps.Add(p[(i + 1)..end]);
                i = end;
            }
            else if (p.AsSpan(i).StartsWith("['"))
            {
                int end = p.IndexOf("']", i + 2, StringComparison.Ordinal);
                if (end < 0) return null;
                steps.Add(p[(i + 2)..end]);
                i = end + 2;
            }
            else if (p[i] == '[')
            {
                int end = p.IndexOf(']', i);
                if (end < 0 || !int.TryParse(p.AsSpan(i + 1, end - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return null;
                steps.Add(n);
                i = end + 1;
            }
            else return null;
        }
        return steps;
    }

    /// <summary>Guarda el archivo como estaba, con fecha y sin pisar copias anteriores. Si ya hay una igual, no hace otra.</summary>
    static void SetAside(string path, string text)
    {
        try
        {
            string dir = Path.GetDirectoryName(path)!, prefix = Path.GetFileName(path) + ".danado";
            foreach (var old in System.IO.Directory.EnumerateFiles(dir, prefix + "*"))
                if (File.ReadAllText(old) == text) return;
            string name = Path.Combine(dir, $"{prefix}-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");
            string free = name;
            for (int n = 2; File.Exists(free); n++) free = $"{name}-{n}";
            File.Copy(path, free);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    static void Write<T>(string path, T value, string? previous = null)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        if (previous != null && File.Exists(path))
        {
            // El que había pasa a ser la versión anterior solo con un cambio de nombre: sus datos ya están en el disco
            // y no se escribe nada de más. Si no se puede (antivirus, permisos), se guarda como siempre.
            try { File.Replace(tmp, path, previous); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
        }
        File.Move(tmp, path, overwrite: true);
    }
}
