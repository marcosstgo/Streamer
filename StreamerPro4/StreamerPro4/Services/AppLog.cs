using System.IO;
using System.Text;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>
/// Registro de la app: sp4.log en la carpeta de datos (rota a sp4.1.log al pasar de 5 MB).
/// Todo pasa por el tachador de claves; libobs escribe aquí también.
/// </summary>
public static class AppLog
{
    static readonly object Gate = new();
    static StreamWriter? _writer;
    public static LogRedactor Redactor { get; } = new();
    public static string? FilePath { get; private set; }
    public static int ErrorCount;
    public static event Action<string>? Line;

    public static void Open(string directory)
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "sp4.log");
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 5 * 1024 * 1024)
                File.Move(FilePath, Path.Combine(directory, "sp4.1.log"), overwrite: true);
        }
        catch { }
        lock (Gate)
        {
            _writer = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
        }
        ObsEngine.Log += (level, text) =>
        {
            if (level == ObsLogLevel.Error) Interlocked.Increment(ref ErrorCount);
            Write(level switch { ObsLogLevel.Error => "obs ERROR", ObsLogLevel.Warning => "obs aviso", _ => "obs" }, text);
        };
    }

    public static void Info(string text) => Write("app", text);
    public static void Warn(string text) => Write("app aviso", text);
    public static void Error(string text, Exception? ex = null)
    {
        Interlocked.Increment(ref ErrorCount);
        Write("app ERROR", ex == null ? text : $"{text}: {ex.GetType().Name}: {ex.Message}");
    }

    /// <summary>Error grave con la pila completa (errores no manejados y fallas al arrancar), para el informe.</summary>
    public static void Crash(string text, Exception? ex)
    {
        Interlocked.Increment(ref ErrorCount);
        Write("app ERROR", ex == null ? text : $"{text}:\n{ex}");
    }

    // ---- líneas con espera: un deslizador escribe una sola línea con el valor final, no una por cada paso.

    static readonly Dictionary<string, (string Text, Timer Timer)> Pending = new();

    /// <summary>
    /// Escribe <paramref name="text"/> cuando pasen <paramref name="delayMs"/> ms sin otra línea con la misma
    /// <paramref name="key"/> (la última gana). Para deslizadores: 52 pasos de arrastre = 1 línea con el valor final.
    /// </summary>
    public static void InfoDebounced(string key, string text, int delayMs = 500)
    {
        lock (Pending)
        {
            if (Pending.TryGetValue(key, out var p))
            {
                Pending[key] = (text, p.Timer);
                p.Timer.Change(delayMs, Timeout.Infinite);
                return;
            }
            var t = new Timer(_ => FlushOne(key));
            Pending[key] = (text, t);
            t.Change(delayMs, Timeout.Infinite);
        }
    }

    static void FlushOne(string key)
    {
        string? text = null;
        lock (Pending)
        {
            if (Pending.Remove(key, out var p)) { text = p.Text; p.Timer.Dispose(); }
        }
        if (text != null) Info(text);
    }

    /// <summary>Escribe ya las líneas que estaban esperando (al cerrar).</summary>
    public static void FlushDebounced()
    {
        List<string> keys;
        lock (Pending) keys = Pending.Keys.ToList();
        foreach (var k in keys) FlushOne(k);
    }

    static void Write(string tag, string text)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{tag}] {Redactor.Redact(text)}";
        lock (Gate)
        {
            try { _writer?.WriteLine(line); } catch { }
        }
        Line?.Invoke(line);
    }

    public static void Close()
    {
        FlushDebounced();
        lock (Gate) { _writer?.Dispose(); _writer = null; }
    }
}
