using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamerPro4.Core.Diagnostics;

/// <summary>Lo que la persona escogió mandar (todo marcado de fábrica) y los datos ya recogidos por la app.</summary>
public sealed class ReportInput
{
    /// <summary>manual (Créditos), error (desde un aviso) o cierre (al reabrir tras un cierre inesperado).</summary>
    public string Reason { get; init; } = ReportReasons.Manual;
    /// <summary>«¿Qué pasó?» (opcional). También se tacha: alguien puede pegar su clave ahí.</summary>
    public string? Note { get; init; }
    public string AppVersion { get; init; } = "";

    public bool IncludeLog { get; init; } = true;
    public bool IncludeSystem { get; init; } = true;
    public bool IncludeSetup { get; init; } = true;
    public bool IncludeStats { get; init; } = true;

    /// <summary>Texto de sp4.log (el final; ver <see cref="LogTail"/>).</summary>
    public string? Log { get; init; }
    /// <summary>Windows, CPU, memoria, GPU y driver.</summary>
    public JsonObject? System { get; init; }
    /// <summary>Formato, lienzo, plataforma (sin canal ni clave), fuentes por tipo.</summary>
    public JsonObject? Setup { get; init; }
    /// <summary>Estado y números de la transmisión.</summary>
    public JsonObject? Stats { get; init; }
    /// <summary>La sesión que se cerró sola (si es un informe tras un cierre inesperado).</summary>
    public JsonObject? Crash { get; init; }
}

public static class ReportReasons
{
    public const string Manual = "manual", Error = "error", Crash = "cierre";
    public static bool IsValid(string? r) => r is Manual or Error or Crash;
}

/// <summary>
/// El informe de diagnóstico: un JSON con lo que la persona marcó, todo pasado por <see cref="ReportRedactor"/>.
/// Va comprimido (gzip) al servidor; «Ver lo que se envía» y «Guardar en un archivo» muestran el mismo JSON sin comprimir.
/// </summary>
public static class DiagnosticReport
{
    public const string Format = "sp4-informe";
    public const int FormatVersion = 1;
    public const int MaxNoteChars = 2000;
    /// <summary>El servidor no acepta más de 2 MB comprimido; el registro se recorta antes para no llegar nunca.</summary>
    public const int MaxCompressedBytes = 2 * 1024 * 1024;

    static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        // Acentos y «ñ» legibles en «Ver lo que se envía» (sigue siendo JSON válido).
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static JsonObject Build(string code, ReportInput input, ReportRedactor redactor, DateTime? nowUtc = null)
    {
        var o = new JsonObject
        {
            ["formato"] = Format,
            ["version_formato"] = FormatVersion,
            ["codigo"] = code,
            ["creado"] = (nowUtc ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["motivo"] = ReportReasons.IsValid(input.Reason) ? input.Reason : ReportReasons.Manual,
            ["version_app"] = input.AppVersion,
        };
        string note = (input.Note ?? "").Trim();
        if (note.Length > MaxNoteChars) note = note[..MaxNoteChars];
        if (note.Length > 0) o["que_paso"] = note;
        if (input.Crash != null) o["cierre_anterior"] = input.Crash.DeepClone();
        if (input.IncludeSystem && input.System != null) o["equipo"] = input.System.DeepClone();
        if (input.IncludeSetup && input.Setup != null) o["configuracion"] = input.Setup.DeepClone();
        if (input.IncludeStats && input.Stats != null) o["transmision"] = input.Stats.DeepClone();
        if (input.IncludeLog && input.Log != null) o["registro"] = input.Log;
        o["incluye"] = new JsonObject
        {
            ["registro"] = input.IncludeLog && input.Log != null,
            ["equipo"] = input.IncludeSystem && input.System != null,
            ["configuracion"] = input.IncludeSetup && input.Setup != null,
            ["transmision"] = input.IncludeStats && input.Stats != null,
        };
        RedactAll(o, redactor);
        // Lo nuestro no se toca: el código, el formato y la fecha los pone la app.
        o["codigo"] = code;
        return o;
    }

    /// <summary>Pasa cada texto del JSON (a cualquier profundidad) por el tachador.</summary>
    public static void RedactAll(JsonNode? node, ReportRedactor redactor)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(kv => kv.Key).ToList())
                {
                    var child = obj[key];
                    if (child is JsonValue v && v.TryGetValue<string>(out var s)) obj[key] = redactor.Redact(s);
                    else RedactAll(child, redactor);
                    // Los nombres también (p. ej. los tipos de fuente vienen de la escena): si cambian, se renombra.
                    string clean = redactor.Redact(key);
                    if (clean != key)
                    {
                        var moved = obj[key];
                        obj.Remove(key);
                        string k2 = clean;
                        for (int n = 2; obj.ContainsKey(k2); n++) k2 = $"{clean} ({n})";
                        obj[k2] = moved;
                    }
                }
                break;
            case JsonArray arr:
                for (int i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is JsonValue v && v.TryGetValue<string>(out var s)) arr[i] = redactor.Redact(s);
                    else RedactAll(arr[i], redactor);
                }
                break;
        }
    }

    public static string ToJson(JsonObject report) => report.ToJsonString(Pretty);

    public static byte[] Gzip(string json)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            gz.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }

    public static string Gunzip(byte[] data)
    {
        using var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        return r.ReadToEnd();
    }
}

/// <summary>Código corto del informe (SP4-7K2Q): sin 0/O, 1/I/L ni U, para decirlo por Discord sin confusiones.</summary>
public static class ReportCode
{
    public const string Alphabet = "23456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int Length = 4;

    public static string New()
    {
        Span<char> c = stackalloc char[Length];
        for (int i = 0; i < Length; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return "SP4-" + new string(c);
    }

    public static bool IsValid(string? code) =>
        code is { Length: 4 + Length } && code.StartsWith("SP4-", StringComparison.Ordinal) && code[4..].All(ch => Alphabet.Contains(ch));
}

/// <summary>
/// El final de sp4.log (y de sp4.1.log si el actual es corto, p. ej. justo después de rotar). Se lee compartido: la app
/// lo tiene abierto escribiendo. Empieza en una línea entera.
/// </summary>
public static class LogTail
{
    public const int DefaultMaxBytes = 1_500_000;

    public static string? Read(string? logPath, int maxBytes = DefaultMaxBytes)
    {
        if (string.IsNullOrEmpty(logPath)) return null;
        var parts = new List<string>();
        int budget = maxBytes;
        string? dir = Path.GetDirectoryName(logPath);
        string current = ReadEnd(logPath, budget, out int used);
        budget -= used;
        if (budget > 64 * 1024 && dir != null)
        {
            string older = Path.Combine(dir, Path.GetFileNameWithoutExtension(logPath) + ".1" + Path.GetExtension(logPath));
            string prev = ReadEnd(older, budget, out _);
            if (prev.Length > 0) parts.Add(prev.TrimEnd('\r', '\n') + "\n----- (sigue en " + Path.GetFileName(logPath) + ") -----\n");
        }
        parts.Add(current);
        string all = string.Concat(parts);
        return all.Length == 0 && !File.Exists(logPath) ? null : all;
    }

    static string ReadEnd(string path, int maxBytes, out int used)
    {
        used = 0;
        try
        {
            if (!File.Exists(path)) return "";
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            long start = Math.Max(0, len - maxBytes);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[len - start];
            int read = 0;
            while (read < buf.Length)
            {
                int n = fs.Read(buf, read, buf.Length - read);
                if (n <= 0) break;
                read += n;
            }
            used = read;
            int from = 0;
            if (start > 0)
            {
                // Saltar la línea cortada (y no partir una letra de UTF-8 por la mitad).
                int nl = Array.IndexOf(buf, (byte)'\n', 0, read);
                from = nl >= 0 ? nl + 1 : read;
            }
            string text = Encoding.UTF8.GetString(buf, from, read - from);
            return start > 0 ? "----- (" + (start + from) / 1024 + " KB anteriores no se incluyen) -----\n" + text : text;
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
}
