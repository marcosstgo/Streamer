using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Streamer.Core
{
    /// <summary>The .exe of a GitHub release and its published SHA-256 (review A13).</summary>
    public sealed record UpdateAsset(string ExeName, string ExeUrl, long ExeSize, string? Sha256Url);

    /// <summary>
    /// Auto-update without a .bat (review A12, A13):
    /// the asset size is checked against assets[].size and the SHA-256 against the published "&lt;exe&gt;.sha256"
    /// (no .sha256 = no update); the running .exe is renamed to ".old", the new one moved into place, the app
    /// relaunched, and ".old" deleted on the next start.
    /// </summary>
    internal static class UpdatePackage
    {
        /// <summary>Finds the .exe asset and its ".sha256" companion in the GitHub "latest release" JSON.</summary>
        internal static UpdateAsset? FromRelease(JsonElement release)
        {
            if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
            var list = assets.EnumerateArray().Select(a => new
            {
                Name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                Url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "",
                Size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var l) ? l : -1
            }).ToList();
            var exe = list.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && a.Url.Length > 0);
            if (exe == null) return null;
            var sha = list.FirstOrDefault(a => string.Equals(a.Name, exe.Name + ".sha256", StringComparison.OrdinalIgnoreCase) && a.Url.Length > 0);
            return new UpdateAsset(exe.Name, exe.Url, exe.Size, sha?.Url);
        }

        /// <summary>The hash in a ".sha256" file ("&lt;hex&gt;" or "&lt;hex&gt;  name"), lower case; null if there is none.</summary>
        internal static string? ParseSha256(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = Regex.Match(text, @"\b[0-9a-fA-F]{64}\b");
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }

        internal static string Sha256Of(string path)
        {
            using var f = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
        }

        /// <summary>Null when the downloaded file matches size and hash; otherwise the reason.</summary>
        internal static string? Verify(string path, long expectedSize, string? expectedSha256)
        {
            if (!File.Exists(path)) return "no se bajó el archivo";
            long size = new FileInfo(path).Length;
            if (expectedSize <= 0) return "el release no dice el tamaño";
            if (size != expectedSize) return $"tamaño {size} en vez de {expectedSize}";
            if (string.IsNullOrWhiteSpace(expectedSha256)) return "falta el SHA-256";
            var actual = Sha256Of(path);
            if (!string.Equals(actual, expectedSha256.Trim().ToLowerInvariant(), StringComparison.Ordinal))
                return "el SHA-256 no coincide";
            return null;
        }

        internal static string OldPath(string currentExe) => currentExe + ".old";

        /// <summary>
        /// Puts <paramref name="newExe"/> in place of <paramref name="currentExe"/> (which may be running:
        /// Windows lets you rename a running .exe, not overwrite it). Rolls back if the move fails.
        /// </summary>
        internal static void Swap(string currentExe, string newExe)
        {
            var old = OldPath(currentExe);
            if (File.Exists(old))
            {
                try { File.Delete(old); }
                catch { old = currentExe + $".{DateTime.Now:yyyyMMddHHmmss}.old"; }
            }
            File.Move(currentExe, old);
            try
            {
                File.Move(newExe, currentExe);
            }
            catch
            {
                try { File.Move(old, currentExe); } catch { }
                throw;
            }
        }

        /// <summary>Deletes the ".old" left by the previous update (ignored if it is still in use).</summary>
        internal static int CleanupOld(string currentExe)
        {
            int deleted = 0;
            try
            {
                var dir = Path.GetDirectoryName(currentExe);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
                var name = Path.GetFileName(currentExe);
                foreach (var f in Directory.EnumerateFiles(dir, name + ".*old"))
                {
                    try { File.Delete(f); deleted++; } catch { }
                }
            }
            catch { }
            return deleted;
        }
    }
}
