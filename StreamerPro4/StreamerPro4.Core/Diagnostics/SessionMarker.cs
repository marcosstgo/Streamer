using System.Text.Json;

namespace StreamerPro4.Core.Diagnostics;

/// <summary>La sesión que está abierta: se escribe al arrancar y se borra al cerrar bien.</summary>
public sealed record SessionInfo(int Pid, DateTime StartedUtc, string Version);

/// <summary>
/// Marca de «sesión abierta» (sesion-abierta.json en la carpeta de datos) para saber si la app se cerró sola.
/// Cuesta un archivo al abrir y otro al cerrar: nada de relojes ni hilos mientras corre.
/// Si al abrir la marca sigue ahí y su proceso ya no existe, la vez anterior no cerró bien (se cayó, la mataron
/// o se apagó la PC de golpe).
/// </summary>
public static class SessionMarker
{
    public const string FileName = "sesion-abierta.json";

    /// <summary>
    /// La sesión anterior que no cerró bien, o null. <paramref name="isRunning"/> dice si ese proceso sigue vivo
    /// (otra copia de la app abierta a la vez): entonces no es un cierre inesperado.
    /// </summary>
    public static SessionInfo? FindUnclean(string dataDir, Func<SessionInfo, bool> isRunning)
    {
        string path = Path.Combine(dataDir, FileName);
        try
        {
            if (!File.Exists(path)) return null;
            var info = JsonSerializer.Deserialize<SessionInfo>(File.ReadAllText(path));
            // Marca dañada (p. ej. la PC se apagó al escribirla): igual cuenta como cierre inesperado.
            if (info == null) return new SessionInfo(0, File.GetLastWriteTimeUtc(path), "?");
            return isRunning(info) ? null : info;
        }
        catch (JsonException) { return new SessionInfo(0, SafeTime(path), "?"); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static DateTime SafeTime(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); } catch { return DateTime.UtcNow; }
    }

    public static void Write(string dataDir, SessionInfo info)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(Path.Combine(dataDir, FileName), JsonSerializer.Serialize(info));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Al cerrar bien. Solo borra la marca si es de esta sesión (otra copia abierta pudo escribir la suya).</summary>
    public static void Clear(string dataDir, int pid)
    {
        string path = Path.Combine(dataDir, FileName);
        try
        {
            if (!File.Exists(path)) return;
            var info = JsonSerializer.Deserialize<SessionInfo>(File.ReadAllText(path));
            if (info != null && info.Pid != pid) return;
            File.Delete(path);
        }
        catch (JsonException) { try { File.Delete(path); } catch { } }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
