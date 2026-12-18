using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StreamerPro4.Core;

/// <summary>
/// Versión semántica con prerelease: 4.0.0-beta.1 &lt; 4.0.0-beta.2 &lt; 4.0.0-beta.10 &lt; 4.0.0 &lt; 4.0.1.
/// Acepta «v» delante y descarta los metadatos «+...» (el SDK le pega el commit a InformationalVersion).
/// </summary>
public sealed class SemVersion : IComparable<SemVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    /// <summary>Identificadores del prerelease («beta», «2»); vacío si es una versión final.</summary>
    public IReadOnlyList<string> Pre { get; }

    SemVersion(int major, int minor, int patch, IReadOnlyList<string> pre)
    {
        Major = major; Minor = minor; Patch = patch; Pre = pre;
    }

    static readonly Regex Pattern = new(@"^[vV]?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z\-\.]+))?(?:\+.*)?$", RegexOptions.CultureInvariant);

    public static SemVersion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Pattern.Match(text.Trim());
        if (!m.Success) return null;
        if (!int.TryParse(m.Groups[1].Value, out int major)) return null;
        int minor = m.Groups[2].Success && int.TryParse(m.Groups[2].Value, out int mi) ? mi : 0;
        int patch = m.Groups[3].Success && int.TryParse(m.Groups[3].Value, out int pa) ? pa : 0;
        var pre = m.Groups[4].Success ? m.Groups[4].Value.Split('.') : Array.Empty<string>();
        if (pre.Any(p => p.Length == 0)) return null;
        return new SemVersion(major, minor, patch, pre);
    }

    public bool IsPrerelease => Pre.Count > 0;

    public int CompareTo(SemVersion? other)
    {
        if (other is null) return 1;
        int c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        // Una versión final va después de cualquier prerelease de los mismos números.
        if (Pre.Count == 0 || other.Pre.Count == 0) return Math.Sign(other.Pre.Count.CompareTo(Pre.Count));
        for (int i = 0; i < Math.Min(Pre.Count, other.Pre.Count); i++)
        {
            string a = Pre[i], b = other.Pre[i];
            bool an = long.TryParse(a, out long na) && a.All(char.IsAsciiDigit);
            bool bn = long.TryParse(b, out long nb) && b.All(char.IsAsciiDigit);
            if (an && bn) c = na.CompareTo(nb);
            else if (an) c = -1;          // los números van antes que el texto
            else if (bn) c = 1;
            else c = string.CompareOrdinal(a, b);
            if (c != 0) return Math.Sign(c);
        }
        return Math.Sign(Pre.Count.CompareTo(other.Pre.Count));
    }

    public static bool IsNewer(string? candidate, string? current)
    {
        var a = Parse(candidate);
        if (a == null) return false;
        var b = Parse(current);
        return b == null || a.CompareTo(b) > 0;
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}{(Pre.Count > 0 ? "-" + string.Join('.', Pre) : "")}";
}

/// <summary>Una versión publicada de Streamer Pro 4 con su zip para Windows y el .sha256.</summary>
public sealed record ReleaseInfo(
    string Tag, string Version, string? Notes, string? PageUrl,
    string ZipName, string ZipUrl, long ZipSize, string? Sha256Url);

/// <summary>
/// Lee la lista de versiones (la API de GitHub /releases o un JSON de prueba con el mismo formato) y escoge la
/// más nueva de Streamer Pro 4: no borrador, etiqueta v4…, con el asset «-win-x64.zip».
/// </summary>
public static class UpdateFeed
{
    public const string GitHubFeed = "https://api.github.com/repos/marcosstgo/Streamer/releases?per_page=30";
    public const string ZipSuffix = "-win-x64.zip";

    public static ReleaseInfo? SelectLatest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        ReleaseInfo? best = null;
        SemVersion? bestV = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            var info = FromRelease(r);
            if (info == null) continue;
            var v = SemVersion.Parse(info.Version)!;
            if (bestV == null || v.CompareTo(bestV) > 0) { best = info; bestV = v; }
        }
        return best;
    }

    /// <summary>La versión de SP4 en un release, o null si no sirve (borrador, otra etiqueta o sin zip).</summary>
    public static ReleaseInfo? FromRelease(JsonElement r)
    {
        if (r.ValueKind != JsonValueKind.Object) return null;
        if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        string tag = Str(r, "tag_name") ?? "";
        if (!tag.StartsWith("v4", StringComparison.OrdinalIgnoreCase)) return null;
        var v = SemVersion.Parse(tag);
        if (v == null || v.Major != 4) return null;
        if (!r.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var list = assets.EnumerateArray().Select(a => (
            Name: Str(a, "name") ?? "",
            Url: Str(a, "browser_download_url") ?? "",
            Size: a.TryGetProperty("size", out var s) && s.TryGetInt64(out long l) ? l : -1)).ToList();
        var zip = list.FirstOrDefault(a => a.Name.StartsWith("StreamerPro4-", StringComparison.OrdinalIgnoreCase)
                                           && a.Name.EndsWith(ZipSuffix, StringComparison.OrdinalIgnoreCase) && a.Url.Length > 0);
        if (zip.Name == null) return null;
        var sha = list.FirstOrDefault(a => string.Equals(a.Name, zip.Name + ".sha256", StringComparison.OrdinalIgnoreCase) && a.Url.Length > 0);
        return new ReleaseInfo(tag, v.ToString(), Str(r, "body"), Str(r, "html_url"),
            zip.Name, zip.Url, zip.Size, sha.Name == null ? null : sha.Url);
    }

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    /// <summary>Notas del release en texto simple (sin ** ni #; «- » se vuelve «• »).</summary>
    public static string PlainNotes(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var lines = markdown.Replace("\r\n", "\n").Split('\n').Select(l =>
        {
            string t = l.TrimEnd();
            string trimmed = t.TrimStart();
            if (trimmed.StartsWith("- ") || trimmed.StartsWith("* ")) t = "• " + trimmed[2..];
            t = Regex.Replace(t, @"^#+\s*", "");
            t = t.Replace("**", "").Replace("`", "");
            return t;
        });
        return string.Join('\n', lines).Trim();
    }

    /// <summary>El hash de un archivo .sha256 («hex» o «hex  nombre»), en minúsculas; null si no hay.</summary>
    public static string? ParseSha256(string? text, string? expectedFileName = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (var line in text.Replace("\r", "").Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*([0-9a-fA-F]{64})(?:\s+\*?(.+?))?\s*$");
            if (!m.Success) continue;
            if (expectedFileName != null && m.Groups[2].Success &&
                !string.Equals(Path.GetFileName(m.Groups[2].Value.Trim()), expectedFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    /// <summary>Abre una dirección http(s) o un archivo local (para las pruebas con --update-feed).</summary>
    public static async Task<(Stream Stream, long Length)> OpenAsync(HttpClient http, string url, CancellationToken ct)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.UserAgent.ParseAdd("StreamerPro4-actualizador");
            if (uri.Host == "api.github.com") req.Headers.Accept.ParseAdd("application/vnd.github+json");
            var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            try
            {
                resp.EnsureSuccessStatusCode();
                var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return (new OwnedStream(s, resp, req), resp.Content.Headers.ContentLength ?? -1);
            }
            catch { resp.Dispose(); req.Dispose(); throw; }
        }
        string path = uri is { IsFile: true } ? uri.LocalPath : url;
        var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true);
        return (f, f.Length);
    }

    public static async Task<string> ReadTextAsync(HttpClient http, string url, CancellationToken ct)
    {
        var (s, _) = await OpenAsync(http, url, ct).ConfigureAwait(false);
        await using (s)
        using (var r = new StreamReader(s))
            return await r.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Baja el zip a <paramref name="dest"/> calculando el SHA-256 mientras baja (sin una segunda pasada).
    /// Devuelve el hash en minúsculas y los bytes bajados. Si se cancela o falla, borra el archivo a medias.
    /// </summary>
    public static async Task<(string Sha256, long Size)> DownloadAsync(HttpClient http, string url, string dest, long expectedSize,
        IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        try
        {
            var (src, length) = await OpenAsync(http, url, ct).ConfigureAwait(false);
            long total = length > 0 ? length : expectedSize;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (src)
            await using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buf = new byte[1 << 16];
                long lastReport = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    hash.AppendData(buf, 0, n);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    done += n;
                    if (done - lastReport >= 512 * 1024) { lastReport = done; progress?.Report((done, total)); }
                }
                progress?.Report((done, total));
            }
            return (Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(), done);
        }
        catch
        {
            try { File.Delete(dest); } catch { }
            throw;
        }
    }

    /// <summary>Null si el archivo bajado cuadra con el tamaño y el hash publicados; si no, el motivo.</summary>
    public static string? Verify(long actualSize, string actualSha, long expectedSize, string? expectedSha)
    {
        if (string.IsNullOrWhiteSpace(expectedSha)) return "falta el SHA-256";
        if (expectedSize > 0 && actualSize != expectedSize) return $"tamaño {actualSize} en vez de {expectedSize}";
        if (!string.Equals(actualSha, expectedSha.Trim().ToLowerInvariant(), StringComparison.Ordinal)) return "el SHA-256 no coincide";
        return null;
    }

    sealed class OwnedStream(Stream inner, IDisposable resp, IDisposable req) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); resp.Dispose(); req.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// El cambio de carpeta, sin la parte de procesos (eso lo hace la app): se usa desde la copia nueva en %TEMP%
/// cuando la app vieja ya cerró.
///
/// Solo se mueven las entradas de primer nivel que son del paquete: las que trae la versión nueva más las que
/// anotó la instalación anterior en <see cref="ManifestFile"/>. Lo demás que haya en la carpeta (por ejemplo, si
/// se descomprimió en Descargas) no se toca. Los datos del usuario viven en %APPDATA%\StreamerPro4 y nunca se tocan.
///
/// 1) mueve lo viejo a «sp4-anterior.old» dentro de la misma carpeta (es un renombre: mismo disco, instantáneo);
/// 2) copia lo nuevo; 3) si algo falla, borra lo copiado y devuelve lo viejo a su sitio.
/// El respaldo lo borra la versión nueva cuando ya arrancó bien (<see cref="CleanupBackups"/>).
/// </summary>
public static class UpdateSwap
{
    public const string ManifestFile = "sp4-paquete.txt";
    public const string BackupPrefix = "sp4-anterior";
    public const string ExeName = "StreamerPro4.exe";

    /// <summary>Dónde está StreamerPro4.exe en lo que se descomprimió (en la raíz o en una sola carpeta adentro).</summary>
    public static string? FindPackageRoot(string extracted)
    {
        if (File.Exists(Path.Combine(extracted, ExeName))) return extracted;
        var dirs = Directory.GetDirectories(extracted);
        var files = Directory.GetFiles(extracted);
        if (dirs.Length == 1 && files.Length == 0 && File.Exists(Path.Combine(dirs[0], ExeName))) return dirs[0];
        return null;
    }

    /// <summary>¿Se puede escribir en la carpeta? (Archivos de programa sin permisos de administrador: no.)</summary>
    public static bool IsWritable(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, $".sp4-prueba-{Guid.NewGuid():N}.tmp");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch { return false; }
    }

    public static IReadOnlyList<string> ReadManifest(string installDir)
    {
        try
        {
            string p = Path.Combine(installDir, ManifestFile);
            if (!File.Exists(p)) return Array.Empty<string>();
            return File.ReadAllLines(p).Select(l => l.Trim()).Where(IsSafeName).ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    static bool IsSafeName(string name) =>
        name.Length > 0 && name != "." && name != ".." && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !name.StartsWith(BackupPrefix, StringComparison.OrdinalIgnoreCase);

    static string NewBackupDir(string installDir)
    {
        string b = Path.Combine(installDir, BackupPrefix + ".old");
        if (!Directory.Exists(b) && !File.Exists(b)) return b;
        return Path.Combine(installDir, $"{BackupPrefix}-{DateTime.Now:yyyyMMddHHmmss}.old");
    }

    public sealed record Result(bool Ok, string? Error, string? BackupDir, IReadOnlyList<string> Moved, IReadOnlyList<string> Installed);

    /// <summary>
    /// Reemplaza el paquete en <paramref name="installDir"/> por el de <paramref name="packageRoot"/>.
    /// Si falla, deja la carpeta como estaba. <paramref name="copyFile"/> es para las pruebas (simular fallas).
    /// </summary>
    public static Result Apply(string installDir, string packageRoot, Action<string> log, Action<string, string>? copyFile = null)
    {
        copyFile ??= (s, d) => File.Copy(s, d, overwrite: true);
        var newEntries = Directory.EnumerateFileSystemEntries(packageRoot).Select(Path.GetFileName).OfType<string>()
            .Where(IsSafeName).Where(n => !string.Equals(n, ManifestFile, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!newEntries.Contains(ExeName, StringComparer.OrdinalIgnoreCase))
            return new Result(false, $"el paquete no trae {ExeName}", null, [], []);

        var oldManifest = ReadManifest(installDir);
        var toMove = newEntries.Concat(oldManifest).Append(ManifestFile)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => File.Exists(Path.Combine(installDir, n)) || Directory.Exists(Path.Combine(installDir, n)))
            .ToList();
        string backup = NewBackupDir(installDir);
        log($"Actualización: {toMove.Count} entradas del paquete viejo van a {backup} (manifiesto anterior: {(oldManifest.Count > 0 ? oldManifest.Count + " entradas" : "no había")})");

        var moved = new List<string>();
        var installed = new List<string>();
        try
        {
            Directory.CreateDirectory(backup);
            foreach (var n in toMove)
            {
                Retry(() => MoveEntry(Path.Combine(installDir, n), Path.Combine(backup, n)), log);
                moved.Add(n);
            }
            log($"Actualización: respaldo listo ({moved.Count} entradas movidas)");

            foreach (var n in newEntries)
            {
                installed.Add(n); // antes de copiar: si falla a medias, se borra igual
                string src = Path.Combine(packageRoot, n), dst = Path.Combine(installDir, n);
                if (Directory.Exists(src)) CopyDir(src, dst, copyFile, log);
                else Retry(() => copyFile(src, dst), log);
            }
            File.WriteAllLines(Path.Combine(installDir, ManifestFile), newEntries.Append(ManifestFile));
            log($"Actualización: {installed.Count} entradas nuevas copiadas");
            return new Result(true, null, backup, moved, installed);
        }
        catch (Exception ex)
        {
            log($"Actualización: falló ({ex.GetType().Name}: {ex.Message}); se vuelve a la versión anterior");
            string? rb = Rollback(installDir, backup, installed, moved, log);
            return new Result(false, ex.Message + (rb == null ? "" : $" (y al volver atrás: {rb})"), backup, moved, installed);
        }
    }

    /// <summary>Quita lo nuevo y devuelve lo viejo. Devuelve null si quedó todo como antes; si no, el problema.</summary>
    public static string? Rollback(string installDir, string backup, IEnumerable<string> installed, IEnumerable<string> moved, Action<string> log)
    {
        string? problem = null;
        foreach (var n in installed.Append(ManifestFile).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string p = Path.Combine(installDir, n);
            try { Retry(() => DeleteEntry(p), log); }
            catch (Exception ex) { problem ??= $"no se pudo borrar {n}: {ex.Message}"; log($"Volver atrás: no se pudo borrar {n}: {ex.Message}"); }
        }
        foreach (var n in moved)
        {
            try { Retry(() => MoveEntry(Path.Combine(backup, n), Path.Combine(installDir, n)), log); }
            catch (Exception ex) { problem ??= $"no se pudo devolver {n}: {ex.Message}"; log($"Volver atrás: no se pudo devolver {n}: {ex.Message}"); }
        }
        if (problem == null)
        {
            try { Directory.Delete(backup, recursive: true); } catch { }
            log("Volver atrás: la versión anterior quedó como estaba");
        }
        return problem;
    }

    /// <summary>
    /// Vuelve atrás una actualización ya copiada (la versión nueva no arrancó): lo de la carpeta de respaldo vuelve
    /// a su sitio y lo que trajo la nueva se borra.
    /// </summary>
    public static string? RollbackFromBackup(string installDir, string backup, IReadOnlyList<string> installed, Action<string> log)
    {
        var moved = Directory.EnumerateFileSystemEntries(backup).Select(Path.GetFileName).OfType<string>().ToList();
        return Rollback(installDir, backup, installed, moved, log);
    }

    /// <summary>Borra los respaldos «sp4-anterior*.old» que dejó una actualización. Devuelve cuántos borró.</summary>
    public static int CleanupBackups(string installDir, Action<string>? log = null)
    {
        int n = 0;
        try
        {
            foreach (var d in Directory.EnumerateDirectories(installDir, BackupPrefix + "*.old"))
            {
                try { Directory.Delete(d, recursive: true); n++; log?.Invoke($"Respaldo de la versión anterior borrado: {Path.GetFileName(d)}"); }
                catch (Exception ex) { log?.Invoke($"No se pudo borrar el respaldo {Path.GetFileName(d)} todavía: {ex.Message}"); }
            }
        }
        catch { }
        return n;
    }

    public static bool HasBackups(string installDir)
    {
        try { return Directory.EnumerateDirectories(installDir, BackupPrefix + "*.old").Any(); } catch { return false; }
    }

    static void MoveEntry(string src, string dst)
    {
        if (Directory.Exists(src)) Directory.Move(src, dst);
        else File.Move(src, dst);
    }

    static void DeleteEntry(string p)
    {
        if (Directory.Exists(p)) Directory.Delete(p, recursive: true);
        else if (File.Exists(p)) File.Delete(p);
    }

    static void CopyDir(string src, string dst, Action<string, string> copyFile, Action<string> log)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.EnumerateFiles(src))
        {
            string to = Path.Combine(dst, Path.GetFileName(f));
            Retry(() => copyFile(f, to), log);
        }
        foreach (var d in Directory.EnumerateDirectories(src))
            CopyDir(d, Path.Combine(dst, Path.GetFileName(d)), copyFile, log);
    }

    /// <summary>Reintenta lo que choca con un bloqueo pasajero (antivirus, el .exe que Windows tarda en soltar).</summary>
    static void Retry(Action action, Action<string> log, int attempts = 10)
    {
        for (int i = 1; ; i++)
        {
            try { action(); return; }
            catch (Exception ex) when (i < attempts && ex is IOException or UnauthorizedAccessException)
            {
                if (i == 1 || i == attempts - 1) log($"  reintento ({ex.Message})");
                Thread.Sleep(300 * i);
            }
        }
    }
}
