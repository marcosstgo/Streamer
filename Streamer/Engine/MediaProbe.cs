using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.Engine
{
    internal sealed class ClipInfo
    {
        public bool Ok { get; init; }
        public string? VideoCodec { get; init; }
        public bool HasAudio { get; init; }
        /// <summary>Container duration in seconds (0 if unknown).</summary>
        public double DurationSeconds { get; init; }
        /// <summary>True when ffprobe is not available: nothing is known about the clip.</summary>
        public bool Unknown { get; init; }
        public string? Error { get; init; }
    }

    /// <summary>ffprobe of a local clip (first video stream codec and whether it has audio).</summary>
    internal static class MediaProbe
    {
        public static async Task<ClipInfo> ProbeAsync(string ffprobePath, string filePath, CancellationToken ct = default, int timeoutMs = 30000)
        {
            try
            {
                if (!File.Exists(ffprobePath))
                    return new ClipInfo { Ok = true, Unknown = true, HasAudio = true }; // ffprobe not available, skip validation
                if (!File.Exists(filePath))
                    return new ClipInfo { Ok = false, Error = "missing" };

                var psi = new ProcessStartInfo
                {
                    FileName = ffprobePath,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                foreach (var a in new[] { "-v", "error", "-show_entries", "stream=codec_type,codec_name:format=duration", "-of", "csv=p=0", filePath })
                    psi.ArgumentList.Add(a);

                using var proc = new Process { StartInfo = psi };
                proc.Start();
                var outputTask = proc.StandardOutput.ReadToEndAsync();
                var errorTask = proc.StandardError.ReadToEndAsync();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(timeoutMs);
                try { await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
                catch (OperationCanceledException)
                {
                    try { proc.Kill(entireProcessTree: true); } catch { }
                    ct.ThrowIfCancellationRequested();
                    return new ClipInfo { Ok = false, Error = "ffprobe timeout" };
                }
                var output = await outputTask.ConfigureAwait(false);
                await errorTask.ConfigureAwait(false);

                string? videoCodec = null;
                bool hasAudio = false;
                double duration = 0;
                foreach (var raw in output.Split('\n'))
                {
                    var parts = raw.Trim().Split(',');
                    if (parts.Length == 1 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dur))
                    {
                        duration = dur; // format=duration line
                        continue;
                    }
                    if (parts.Length < 2) continue;
                    // csv order follows -show_entries: codec_name,codec_type
                    var name = parts[0].Trim();
                    var type = parts[1].Trim();
                    if (type == "video" && videoCodec == null) videoCodec = name;
                    else if (type == "audio") hasAudio = true;
                }

                bool ok = proc.ExitCode == 0 && videoCodec != null;
                return new ClipInfo { Ok = ok, VideoCodec = videoCodec, HasAudio = hasAudio, DurationSeconds = duration, Error = ok ? null : "ffprobe" };
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Debug.WriteLine($"ffprobe validation error for {filePath}: {ex}");
                return new ClipInfo { Ok = false, Error = ex.Message };
            }
        }

        /// <summary>Validates several clips; returns the playable ones (same order) and history messages.</summary>
        public static async Task<(List<string> validFiles, List<string> messages, Dictionary<string, ClipInfo> info)> ValidateAsync(
            string ffprobePath, IEnumerable<string> files, CancellationToken ct = default)
        {
            var fileList = files.ToList();
            var results = await Task.WhenAll(fileList.Select(async f => (path: f, info: await ProbeAsync(ffprobePath, f, ct).ConfigureAwait(false)))).ConfigureAwait(false);
            var valid = new List<string>();
            var messages = new List<string>();
            var map = new Dictionary<string, ClipInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, info) in results)
            {
                map[path] = info;
                var reason = RejectReason(info);
                if (reason == null) valid.Add(path);
                else messages.Add($"Skipped invalid video: {Path.GetFileName(path)}{(reason.Length > 0 ? $" ({reason})" : "")}");
            }
            return (valid, messages, map);
        }

        /// <summary>Video codecs the supplier can copy into MPEG-TS as-is.</summary>
        internal static readonly string[] CopyableVideoCodecs = { "h264", "hevc" };

        /// <summary>
        /// Null when the clip can be played; otherwise the reason ("" = unreadable).
        /// A6: only h264/hevc video is accepted (VP9, ProRes, AV1... cannot be copied to MPEG-TS).
        /// </summary>
        internal static string? RejectReason(ClipInfo info)
        {
            if (!info.Ok) return "";
            if (info.Unknown || info.VideoCodec == null) return null;
            var codec = info.VideoCodec.Trim().ToLowerInvariant();
            if (Array.IndexOf(CopyableVideoCodecs, codec) >= 0) return null;
            return $"video {codec}: solo se aceptan H.264 y HEVC";
        }
    }
}
