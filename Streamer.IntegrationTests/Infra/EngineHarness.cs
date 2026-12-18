using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Streamer.Core;
using Streamer.Engine;
using Xunit.Abstractions;

namespace Streamer.IntegrationTests.Infra
{
    /// <summary>Runs the Folder engine in the background and records what it reports.</summary>
    internal sealed class FolderRun
    {
        public FolderEngine Engine { get; }
        public ConcurrentQueue<string> History { get; } = new();
        public ConcurrentQueue<string> ClipsStarted { get; } = new();
        public Task RunTask { get; private set; } = Task.CompletedTask;
        public Exception? Error { get; private set; }
        private readonly CancellationTokenSource _cts = new();
        private readonly SessionLog _log;

        private FolderRun(FolderEngine engine, SessionLog log)
        {
            Engine = engine;
            _log = log;
        }

        /// <summary>Streamer arguments for the tests: 640x360 30 fps libx264 ultrafast, same builder as the app.</summary>
        internal static List<string> StreamerArgs(string rtmpUrl)
        {
            var a = new List<string>(FolderEngine.StreamerInputArgs);
            a.AddRange(FfmpegArgs.BuildEncodingArguments(rtmpUrl, "ultrafast", "1500k", "128k", "640x360", "30",
                forceYuv: true, isFolderMode: true));
            return a;
        }

        internal static async Task<FolderRun> StartAsync(IntegrationFixture fx, string caso, string folder, IEnumerable<string> files,
            ITestOutputHelper output, bool loop = true, bool waitMode = false, ProgressWatchdog? watchdog = null)
        {
            var log = new SessionLog(fx, caso, output);
            var validated = await MediaProbe.ValidateAsync(fx.FfprobePath, files);
            foreach (var m in validated.messages) log.Write("validación: " + m);

            var engine = new FolderEngine(new FolderEngineOptions
            {
                FfmpegPath = fx.FfmpegPath,
                FfprobePath = fx.FfprobePath,
                FolderPath = folder,
                StreamerArgs = StreamerArgs(fx.Target.PublishUrl(caso)),
                InitialClips = validated.validFiles,
                Random = false,
                WaitMode = waitMode,
                ShouldLoop = () => loop,
                ReconnectDelaysMs = new[] { 1000, 2000, 4000 },
                WaitPollMs = 1000,
                Watchdog = watchdog ?? new ProgressWatchdog()
            });
            var run = new FolderRun(engine, log);
            engine.History += s => { run.History.Enqueue(s); log.Write("hist: " + s); };
            engine.StreamerOutput += s => { if (!FfmpegErrors.IsProgressLine(s)) log.Write("streamer: " + s); };
            engine.ClipStarted += c => { run.ClipsStarted.Enqueue(Path.GetFileName(c)); log.Write("CLIP " + Path.GetFileName(c)); };
            log.Write($"destino: {fx.Target.PathName(caso)}");
            run.RunTask = Task.Run(async () =>
            {
                try { await engine.RunAsync(run._cts.Token); }
                catch (Exception ex) { run.Error = ex; log.Write("EXCEPCIÓN del motor: " + ex); }
                log.Write("motor terminado");
            });
            return run;
        }

        public bool Started(string fileNameContains) => ClipsStarted.Any(c => c.Contains(fileNameContains, StringComparison.OrdinalIgnoreCase));
        public int StartedCount(string fileNameContains) => ClipsStarted.Count(c => c.Contains(fileNameContains, StringComparison.OrdinalIgnoreCase));

        public void Note(string s) => _log.Write(s);

        /// <summary>Stops the engine; true when it finished within the timeout.</summary>
        public async Task<bool> StopAsync(TimeSpan? timeout = null)
        {
            _cts.Cancel();
            var done = await Task.WhenAny(RunTask, Task.Delay(timeout ?? TimeSpan.FromSeconds(20)));
            bool ok = done == RunTask;
            _log.Write(ok ? "detenido" : "NO se detuvo a tiempo");
            return ok;
        }
    }

    /// <summary>Session log: test output + a file per test case (uploaded by the workflow). Never contains the key.</summary>
    internal sealed class SessionLog
    {
        private readonly IntegrationFixture _fx;
        private readonly ITestOutputHelper _out;
        private readonly string _path;
        private readonly object _lock = new();

        internal SessionLog(IntegrationFixture fx, string caso, ITestOutputHelper output)
        {
            _fx = fx;
            _out = output;
            _path = Path.Combine(fx.LogsDir, $"{caso}.log");
        }

        public void Write(string s)
        {
            s = _fx.Target.Redact(s);
            var line = $"{DateTime.Now:HH:mm:ss.fff} {s}";
            try { lock (_lock) File.AppendAllText(_path, line + "\n"); } catch { }
            try { _out.WriteLine(line); } catch { }
        }
    }
}
