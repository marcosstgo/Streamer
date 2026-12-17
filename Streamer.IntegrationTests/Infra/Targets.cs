using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.IntegrationTests.Infra
{
    public sealed record StreamCheck(bool Ready, bool HasVideo, bool HasAudio, string Detail);

    /// <summary>Where the tests publish and how the server side is measured.</summary>
    public interface IStreamTarget
    {
        bool IsLocal { get; }
        /// <summary>Path name on the server (shown in the test log; never includes the key).</summary>
        string PathName(string caso);
        string PublishUrl(string caso);
        Task<StreamCheck> CheckAsync(string caso);
        /// <summary>Hides the key in any text that may be logged.</summary>
        string Redact(string text);
    }

    /// <summary>Reads a live RTMP stream with ffprobe and lists its streams.</summary>
    internal static class RtmpProbe
    {
        public static async Task<StreamCheck> ProbeAsync(string ffprobe, string readUrl)
        {
            var r = await Proc.RunAsync(ffprobe, new[]
            {
                "-v", "error", "-rw_timeout", "10000000",
                "-show_entries", "stream=codec_type,codec_name,width,height",
                "-of", "csv=p=0", readUrl
            }, TimeSpan.FromSeconds(20));
            var lines = r.Stdout.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            bool video = lines.Any(l => l.Contains("video"));
            bool audio = lines.Any(l => l.Contains("audio"));
            return new StreamCheck(r.ExitCode == 0 && video, video, audio, "ffprobe: " + string.Join(" | ", lines));
        }
    }

    public sealed class LocalTarget : IStreamTarget
    {
        private readonly MediaMtxServer _mtx;
        private readonly string _ffprobe;
        public LocalTarget(MediaMtxServer mtx, string ffprobe) { _mtx = mtx; _ffprobe = ffprobe; }
        public bool IsLocal => true;
        public string PathName(string caso) => $"live/prueba-{caso}";
        public string PublishUrl(string caso) => $"rtmp://localhost:1935/{PathName(caso)}";
        public string Redact(string text) => text;

        public async Task<StreamCheck> CheckAsync(string caso)
        {
            var (ready, raw) = await _mtx.GetPathAsync(PathName(caso));
            bool video = raw.Contains("H264", StringComparison.OrdinalIgnoreCase) || raw.Contains("H265", StringComparison.OrdinalIgnoreCase);
            bool audio = raw.Contains("MPEG-4 Audio", StringComparison.OrdinalIgnoreCase) || raw.Contains("AAC", StringComparison.OrdinalIgnoreCase);
            return new StreamCheck(ready, video, audio, "mediamtx: " + raw);
        }

        /// <summary>Second opinion from the player side (ffprobe of the RTMP stream).</summary>
        public Task<StreamCheck> ProbeAsync(string caso) => RtmpProbe.ProbeAsync(_ffprobe, PublishUrl(caso));
    }

    /// <summary>Corillo test channel: rtmp://media.corillo.live/pruebas/&lt;name&gt;?secret=&lt;key&gt; (read without key).</summary>
    public sealed class CorilloTarget : IStreamTarget
    {
        private readonly string _ffprobe;
        private readonly string _key;
        private readonly string _run;
        public CorilloTarget(string ffprobe, string key)
        {
            _ffprobe = ffprobe;
            _key = key;
            var run = Environment.GetEnvironmentVariable("GITHUB_RUN_ID");
            _run = string.IsNullOrWhiteSpace(run) ? "local" : run;
        }
        public bool IsLocal => false;
        public string PathName(string caso) => $"pruebas/ci-{_run}-{caso}";
        public string PublishUrl(string caso) => $"rtmp://media.corillo.live/{PathName(caso)}?secret={Uri.EscapeDataString(_key)}";
        public string Redact(string text) => string.IsNullOrEmpty(_key) ? text : text.Replace(_key, "***").Replace(Uri.EscapeDataString(_key), "***");
        public Task<StreamCheck> CheckAsync(string caso) => RtmpProbe.ProbeAsync(_ffprobe, $"rtmp://media.corillo.live/{PathName(caso)}");
    }

    /// <summary>Local MediaMTX (RTMP on localhost:1935, API on 127.0.0.1:9997). Can be killed and restarted.</summary>
    public sealed class MediaMtxServer
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
        private readonly string _exe;
        private readonly string _logPath;
        private Process? _proc;
        private readonly object _logLock = new();

        public MediaMtxServer(string exe, string logPath) { _exe = exe; _logPath = logPath; }

        public async Task StartAsync()
        {
            var dir = Path.GetDirectoryName(_exe)!;
            var psi = new ProcessStartInfo
            {
                FileName = _exe,
                WorkingDirectory = dir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var yml = Path.Combine(dir, "mediamtx.yml");
            if (File.Exists(yml)) psi.ArgumentList.Add(yml);
            psi.Environment["MTX_API"] = "yes";
            psi.Environment["MTX_APIADDRESS"] = "127.0.0.1:9997";
            psi.Environment["MTX_RTMPADDRESS"] = ":1935";
            var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => Log(e.Data);
            p.ErrorDataReceived += (_, e) => Log(e.Data);
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            _proc = p;
            Log("=== MediaMTX arrancado ===");

            bool up = await Wait.UntilAsync(async () =>
            {
                using var r = await Http.GetAsync("http://127.0.0.1:9997/v3/paths/list");
                return r.IsSuccessStatusCode;
            }, TimeSpan.FromSeconds(20), 300);
            if (!up) throw new InvalidOperationException("MediaMTX no contestó en la API (127.0.0.1:9997).");
        }

        public void Stop()
        {
            var p = _proc;
            _proc = null;
            if (p == null) return;
            Log("=== MediaMTX detenido ===");
            try { p.Kill(entireProcessTree: true); } catch { }
            try { p.WaitForExit(10000); } catch { }
            try { p.Dispose(); } catch { }
        }

        /// <summary>Kills the server (all publishers drop) and starts it again after <paramref name="down"/>.</summary>
        public async Task RestartAsync(TimeSpan down)
        {
            Stop();
            await Task.Delay(down);
            await StartAsync();
        }

        public async Task<(bool ready, string raw)> GetPathAsync(string name)
        {
            try
            {
                using var r = await Http.GetAsync("http://127.0.0.1:9997/v3/paths/list");
                if (!r.IsSuccessStatusCode) return (false, $"http {(int)r.StatusCode}");
                var json = await r.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("items", out var items)) return (false, "sin items");
                foreach (var it in items.EnumerateArray())
                {
                    if (it.TryGetProperty("name", out var n) && n.GetString() == name)
                    {
                        bool ready = it.TryGetProperty("ready", out var rd) && rd.ValueKind == JsonValueKind.True;
                        return (ready, it.GetRawText());
                    }
                }
                return (false, "path no existe");
            }
            catch (Exception ex)
            {
                return (false, "api: " + ex.Message);
            }
        }

        private void Log(string? line)
        {
            if (line == null) return;
            try { lock (_logLock) File.AppendAllText(_logPath, $"{DateTime.Now:HH:mm:ss.fff} {line}\n"); } catch { }
        }
    }
}
