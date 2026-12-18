using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.IntegrationTests.Infra
{
    /// <summary>Test clips generated with FFmpeg (testsrc/sine, a few seconds each).</summary>
    public sealed class TestClips
    {
        public string Dir { get; private set; } = "";
        /// <summary>640x360 30 fps, h264 + aac stereo 48 kHz, 6 s.</summary>
        public string Normal1 { get; private set; } = "";
        public string Normal2 { get; private set; } = "";
        public string Normal3 { get; private set; } = "";
        /// <summary>h264, no audio stream, 6 s.</summary>
        public string SinAudio { get; private set; } = "";
        /// <summary>1280x720 25 fps, aac mono 44.1 kHz, 6 s.</summary>
        public string OtraResolucion { get; private set; } = "";
        /// <summary>Bytes cut out of the middle of a clip (no header, truncated): unreadable.</summary>
        public string Corrupto { get; private set; } = "";
        /// <summary>VP9 + Opus in .webm (cannot be copied to MPEG-TS).</summary>
        public string Vp9 { get; private set; } = "";
        /// <summary>20 s MPEG-TS for the frozen-source test (served over HTTP).</summary>
        public string FuenteTs { get; private set; } = "";

        public static async Task<TestClips> CreateAsync(string ffmpeg, string dir)
        {
            Directory.CreateDirectory(dir);
            var c = new TestClips { Dir = dir };
            c.Normal1 = Path.Combine(dir, "normal1.mp4");
            c.Normal2 = Path.Combine(dir, "normal2.mp4");
            c.Normal3 = Path.Combine(dir, "normal3.mp4");
            c.SinAudio = Path.Combine(dir, "sin_audio.mp4");
            c.OtraResolucion = Path.Combine(dir, "otra_resolucion.mp4");
            c.Corrupto = Path.Combine(dir, "corrupto.mp4");
            c.Vp9 = Path.Combine(dir, "vp9.webm");
            c.FuenteTs = Path.Combine(dir, "fuente.ts");

            var jobs = new List<Task>
            {
                Gen(ffmpeg, Normal(440, 6), c.Normal1),
                Gen(ffmpeg, Normal(660, 6), c.Normal2),
                Gen(ffmpeg, Normal(880, 6), c.Normal3),
                Gen(ffmpeg, new[] { "-f", "lavfi", "-i", "testsrc=size=640x360:rate=30", "-t", "6",
                    "-c:v", "libx264", "-preset", "ultrafast", "-g", "30", "-pix_fmt", "yuv420p", "-an" }, c.SinAudio),
                Gen(ffmpeg, new[] { "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=25", "-f", "lavfi", "-i", "sine=frequency=330:sample_rate=44100",
                    "-t", "6", "-c:v", "libx264", "-preset", "ultrafast", "-g", "25", "-pix_fmt", "yuv420p", "-c:a", "aac", "-ac", "1", "-shortest" }, c.OtraResolucion),
                Gen(ffmpeg, new[] { "-f", "lavfi", "-i", "testsrc=size=320x240:rate=30", "-f", "lavfi", "-i", "sine=frequency=500:sample_rate=48000",
                    "-t", "2", "-c:v", "libvpx-vp9", "-deadline", "realtime", "-cpu-used", "8", "-b:v", "300k", "-c:a", "libopus", "-shortest" }, c.Vp9),
                Gen(ffmpeg, Normal(550, 20, ts: true), c.FuenteTs),
            };
            await Task.WhenAll(jobs);

            // Corrupt clip: the middle third of a normal clip (no ftyp/moov header, truncated data): unreadable
            var bytes = await File.ReadAllBytesAsync(c.Normal1);
            await File.WriteAllBytesAsync(c.Corrupto, bytes.Skip(bytes.Length / 3).Take(bytes.Length / 3).ToArray());
            return c;
        }

        private static string[] Normal(int freq, int seconds, bool ts = false)
        {
            var a = new List<string>
            {
                "-f", "lavfi", "-i", "testsrc=size=640x360:rate=30",
                "-f", "lavfi", "-i", $"sine=frequency={freq}:sample_rate=48000",
                "-t", seconds.ToString(),
                "-c:v", "libx264", "-preset", "ultrafast", "-g", "30", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-ac", "2", "-ar", "48000", "-shortest"
            };
            if (ts) a.AddRange(new[] { "-f", "mpegts" });
            return a.ToArray();
        }

        private static async Task Gen(string ffmpeg, IEnumerable<string> args, string output)
        {
            var all = new List<string> { "-hide_banner", "-loglevel", "error", "-y" };
            all.AddRange(args);
            all.Add(output);
            var r = await Proc.RunAsync(ffmpeg, all, TimeSpan.FromMinutes(2));
            if (r.ExitCode != 0 || !File.Exists(output))
                throw new InvalidOperationException($"No se pudo generar {Path.GetFileName(output)}: {r.Stderr}");
        }
    }

    internal static class Proc
    {
        public sealed record Result(int ExitCode, string Stdout, string Stderr, bool TimedOut);

        public static async Task<Result> RunAsync(string exe, IEnumerable<string> args, TimeSpan timeout)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeout);
            bool timedOut = false;
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                timedOut = true;
                try { p.Kill(entireProcessTree: true); } catch { }
                try { await p.WaitForExitAsync(); } catch { }
            }
            string so = "", se = "";
            try { so = await o; } catch { }
            try { se = await e; } catch { }
            return new Result(timedOut ? -1 : p.ExitCode, so, se, timedOut);
        }
    }
}
