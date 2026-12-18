using System.Text.Json;

namespace StreamerPro4.Core;

/// <summary>
/// Guarda y lee ajustes y escenas en JSON. Por defecto en %APPDATA%\StreamerPro4\.
/// Escribe en un archivo temporal y lo reemplaza, así un apagón no deja el archivo a medias.
/// Si un archivo está dañado, lo aparta (.danado) y empieza con valores por defecto.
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

    public static string DefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StreamerPro4");

    public string SettingsPath => Path.Combine(Directory, SettingsFile);
    public string ScenesPath => Path.Combine(Directory, ScenesFile);
    public bool HasScenes => File.Exists(ScenesPath);

    public AppSettings LoadSettings() => (Read<AppSettings>(SettingsPath) ?? new AppSettings()).Normalize();
    public void SaveSettings(AppSettings s) => Write(SettingsPath, s);

    /// <summary>Las escenas guardadas, o null si no hay (primera vez).</summary>
    public SceneCollection? LoadScenes() => Read<SceneCollection>(ScenesPath)?.Normalize();
    public void SaveScenes(SceneCollection c) => Write(ScenesPath, c);

    T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException)
        {
            try { File.Copy(path, path + ".danado", overwrite: true); } catch { }
            return null;
        }
    }

    static void Write<T>(string path, T value)
    {
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
