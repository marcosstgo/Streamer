using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Streamer.IntegrationTests.Infra
{
    [CollectionDefinition("Transmision")]
    public sealed class TransmisionCollection : ICollectionFixture<IntegrationFixture> { }

    /// <summary>
    /// Shared state of the integration run: FFmpeg, test clips and the RTMP destination
    /// (local MediaMTX by default; the Corillo test channel when STREAMER_TARGET=corillo).
    ///
    /// Environment:
    ///   STREAMER_FFMPEG_DIR   folder with ffmpeg.exe and ffprobe.exe (required)
    ///   STREAMER_MEDIAMTX     path to mediamtx.exe (required for the local target)
    ///   STREAMER_TARGET       local (default) | corillo
    ///   CORILLO_PRUEBAS_KEY   publish key of the Corillo test channel (corillo target only)
    ///   STREAMER_TEST_LOGS    folder where MediaMTX and session logs are written (optional)
    /// </summary>
    public sealed class IntegrationFixture : IAsyncLifetime
    {
        public string FfmpegPath { get; private set; } = "";
        public string FfprobePath { get; private set; } = "";
        public string WorkDir { get; private set; } = "";
        public string LogsDir { get; private set; } = "";
        public TestClips Clips { get; private set; } = null!;
        public IStreamTarget Target { get; private set; } = null!;
        public MediaMtxServer? Mtx { get; private set; }

        public async Task InitializeAsync()
        {
            var ffDir = Environment.GetEnvironmentVariable("STREAMER_FFMPEG_DIR");
            if (string.IsNullOrWhiteSpace(ffDir))
                throw new InvalidOperationException("Falta STREAMER_FFMPEG_DIR (carpeta con ffmpeg.exe y ffprobe.exe).");
            FfmpegPath = Path.Combine(ffDir, "ffmpeg.exe");
            FfprobePath = Path.Combine(ffDir, "ffprobe.exe");
            if (!File.Exists(FfmpegPath) || !File.Exists(FfprobePath))
                throw new InvalidOperationException($"No está ffmpeg.exe/ffprobe.exe en {ffDir}.");

            WorkDir = Path.Combine(Path.GetTempPath(), "streamer-integracion-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(WorkDir);
            LogsDir = Environment.GetEnvironmentVariable("STREAMER_TEST_LOGS") is { Length: > 0 } l ? l : Path.Combine(WorkDir, "logs");
            Directory.CreateDirectory(LogsDir);

            Clips = await TestClips.CreateAsync(FfmpegPath, Path.Combine(WorkDir, "clips"));

            var target = (Environment.GetEnvironmentVariable("STREAMER_TARGET") ?? "local").Trim().ToLowerInvariant();
            if (target == "corillo")
            {
                var key = Environment.GetEnvironmentVariable("CORILLO_PRUEBAS_KEY");
                if (string.IsNullOrWhiteSpace(key))
                    throw new InvalidOperationException("STREAMER_TARGET=corillo sin CORILLO_PRUEBAS_KEY.");
                Target = new CorilloTarget(FfprobePath, key);
            }
            else
            {
                var mtxPath = Environment.GetEnvironmentVariable("STREAMER_MEDIAMTX");
                if (string.IsNullOrWhiteSpace(mtxPath) || !File.Exists(mtxPath))
                    throw new InvalidOperationException("Falta STREAMER_MEDIAMTX (ruta de mediamtx.exe).");
                Mtx = new MediaMtxServer(mtxPath, Path.Combine(LogsDir, "mediamtx.log"));
                await Mtx.StartAsync();
                Target = new LocalTarget(Mtx, FfprobePath);
            }
        }

        public Task DisposeAsync()
        {
            try { Mtx?.Stop(); } catch { }
            try { Directory.Delete(Path.Combine(WorkDir, "clips"), recursive: true); } catch { }
            return Task.CompletedTask;
        }

        /// <summary>New empty folder for one test, with copies of the given clips (in that order: 01_, 02_, ...).</summary>
        public (string folder, List<string> files) MakeFolder(string caso, params string[] clips)
        {
            var folder = Path.Combine(WorkDir, "carpetas", caso + "-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(folder);
            var files = new List<string>();
            int i = 1;
            foreach (var c in clips)
            {
                var dest = Path.Combine(folder, $"{i:00}_{Path.GetFileName(c)}");
                File.Copy(c, dest);
                files.Add(dest);
                i++;
            }
            return (folder, files);
        }
    }

    internal static class Wait
    {
        public static async Task<bool> UntilAsync(Func<Task<bool>> cond, TimeSpan timeout, int pollMs = 1000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < timeout)
            {
                try { if (await cond()) return true; } catch { }
                await Task.Delay(pollMs);
            }
            try { return await cond(); } catch { return false; }
        }

        public static Task<bool> UntilAsync(Func<bool> cond, TimeSpan timeout, int pollMs = 500) =>
            UntilAsync(() => Task.FromResult(cond()), timeout, pollMs);
    }
}
