using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Streamer.Core;

namespace Streamer.Engine
{
    internal enum FolderEngineState
    {
        Waiting,
        Playing
    }

    internal sealed class FolderEngineOptions
    {
        public required string FfmpegPath { get; init; }
        public required string FfprobePath { get; init; }
        public required string FolderPath { get; init; }
        /// <summary>Full argument list of the persistent streamer (input pipe:0 + overlay + encoding + RTMP).</summary>
        public required IReadOnlyList<string> StreamerArgs { get; init; }
        /// <summary>Clips already validated by the caller, in the order given (shuffled here if Random).</summary>
        public required IReadOnlyList<string> InitialClips { get; init; }
        public bool Random { get; init; }
        public bool WaitMode { get; init; }
        /// <summary>Asked when the queue runs out (Loop checkbox).</summary>
        public Func<bool> ShouldLoop { get; init; } = () => false;
        public int[]? ReconnectDelaysMs { get; init; }
        public int MaxReconnectAttempts { get; init; } = 5;
        public int WaitPollMs { get; init; } = 5000;
        public ProgressWatchdog Watchdog { get; init; } = new ProgressWatchdog();
    }

    /// <summary>
    /// Folder mode: the Persistent Streamer Pipeline (supplier → relay → streamer), the queue and the retries.
    /// See docs/FOLDER_MODE.md. Moved from MainWindow.StartStream_Click; MainWindow only paints the UI from the events.
    /// </summary>
    internal sealed class FolderEngine
    {
        /// <summary>
        /// Input part of the streamer arguments (MPEG-TS from stdin).
        /// No "-thread_queue_size" here: FFmpeg 9 made it a muxer (output) option and rejects it before an input
        /// ("Error parsing options for input file pipe:0"), which killed the streamer at start with the current
        /// gyan.dev build. Older builds don't need it either.
        /// </summary>
        public static readonly string[] StreamerInputArgs =
        {
            "-hide_banner",
            "-fflags", "+genpts+discardcorrupt",
            "-avoid_negative_ts", "make_zero",
            "-f", "mpegts", "-i", "pipe:0"
        };

        private readonly FolderEngineOptions _o;
        private Process? _streamer;

        public FolderEngine(FolderEngineOptions options) { _o = options; }

        public event Action<string>? History;
        /// <summary>Every stderr line of the streamer (progress included).</summary>
        public event Action<string>? StreamerOutput;
        public event Action<Process>? StreamerStarted;
        public event Action<FolderEngineState>? StateChanged;
        public event Action<string>? ClipStarted;
        /// <summary>Supplier arguments of the first clip (for "show FFmpeg command").</summary>
        public event Action<IReadOnlyList<string>>? FirstSupplierCommand;

        public int StreamerStarts { get; private set; }

        private void Hist(string s) { try { History?.Invoke(s); } catch { } }
        private void State(FolderEngineState s) { try { StateChanged?.Invoke(s); } catch { } }

        internal static List<string> BuildSupplierArgs(string clipPath, ClipInfo? info)
        {
            return new List<string>
            {
                "-hide_banner", "-fflags", "+genpts+discardcorrupt", "-avoid_negative_ts", "make_zero",
                "-dn", "-sn", "-ignore_unknown", "-re", "-i", clipPath,
                "-map", "0:v:0", "-map", "0:a:0?",
                "-map_metadata", "-1", "-map_chapters", "-1",
                "-c:v", "copy", "-c:a", "copy",
                "-muxpreload", "0", "-muxdelay", "0",
                "-f", "mpegts", "pipe:1"
            };
        }

        private Process StartStreamer(CancellationToken ct)
        {
            var p = PipeProcesses.StartStreamer(_o.FfmpegPath, _o.StreamerArgs, line =>
            {
                _o.Watchdog.OnLine(line, DateTime.UtcNow);
                try { StreamerOutput?.Invoke(line); } catch { }
            }, ct);
            StreamerStarts++;
            try { StreamerStarted?.Invoke(p); } catch { }
            return p;
        }

        public async Task RunAsync(CancellationToken sessionToken)
        {
            var wd = _o.Watchdog;
            var policy = new ReconnectPolicy(_o.ReconnectDelaysMs, _o.MaxReconnectAttempts);
            State(FolderEngineState.Waiting);

            using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
            var monitor = WatchdogMonitor.RunAsync(wd, () => _streamer,
                stale => Hist("⚠ Watchdog: stream congelado — reiniciando FFmpeg..."), monitorCts.Token);

            Process? supplierProc = null;
            Stream? streamerStdin = null;
            bool streamerStarted = false;
            bool commandShown = false;
            var pendingClips = new Queue<string>(FolderPlaylist.Order(_o.InitialClips, _o.Random));

            try
            {
                while (!sessionToken.IsCancellationRequested)
                {
                    if (streamerStarted && PipeProcesses.HasExitedSafe(_streamer))
                    {
                        int exitCode = PipeProcesses.ExitCodeSafe(_streamer);
                        Hist($"⚠ Folder streamer exited ({exitCode}) — restarting...");
                        PipeProcesses.KillSafe(supplierProc);
                        supplierProc = null;
                        _streamer = null;
                        streamerStdin = null;
                        streamerStarted = false;
                        wd.Reset();
                        if (!policy.TryNext(out var d)) break;
                        await Task.Delay(d, sessionToken).ConfigureAwait(false);
                        continue;
                    }

                    if (pendingClips.Count == 0)
                    {
                        bool done = false;
                        while (true)
                        {
                            var freshCandidates = Directory.EnumerateFiles(_o.FolderPath)
                                .Where(FolderPlaylist.IsVideoFile)
                                .ToList();

                            if (_o.Random && freshCandidates.Count > 0)
                                freshCandidates = FolderPlaylist.Order(freshCandidates, random: true);

                            if (freshCandidates.Count > 0)
                            {
                                var validated = await MediaProbe.ValidateAsync(_o.FfprobePath, freshCandidates, sessionToken).ConfigureAwait(false);
                                foreach (var m in validated.messages) Hist(m);
                                if (validated.validFiles.Count > 0)
                                {
                                    pendingClips = new Queue<string>(validated.validFiles);
                                    break;
                                }
                            }

                            if (!_o.WaitMode && !_o.ShouldLoop())
                            {
                                done = true;
                                break;
                            }

                            State(FolderEngineState.Waiting);
                            await Task.Delay(_o.WaitPollMs, sessionToken).ConfigureAwait(false);
                        }
                        if (done) break;
                    }

                    if (pendingClips.Count == 0)
                        continue;

                    var clipPath = pendingClips.Dequeue();
                    var clipName = Path.GetFileName(clipPath);
                    Hist($"▶ Playing clip: {clipName}");
                    try { ClipStarted?.Invoke(clipPath); } catch { }

                    var supArgs = BuildSupplierArgs(clipPath, null);
                    if (!commandShown)
                    {
                        commandShown = true;
                        try { FirstSupplierCommand?.Invoke(supArgs); } catch { }
                    }

                    PipeProcesses.KillSafe(supplierProc);
                    supplierProc = PipeProcesses.StartSupplier(_o.FfmpegPath, supArgs, line =>
                    {
                        if (!FfmpegErrors.IsProgressLine(line)) Hist($"[supply] {line}");
                    });

                    if (!streamerStarted)
                    {
                        _streamer = StartStreamer(sessionToken);
                        streamerStdin = _streamer.StandardInput.BaseStream;
                        streamerStarted = true;
                    }

                    wd.Reset();
                    _ = PipeProcesses.RelayAsync(supplierProc.StandardOutput.BaseStream, streamerStdin!, sessionToken);
                    State(FolderEngineState.Playing);

                    bool supplierKilled = false;
                    try { await supplierProc.WaitForExitAsync(sessionToken).ConfigureAwait(false); }
                    catch (OperationCanceledException) { supplierKilled = true; PipeProcesses.KillSafe(supplierProc); }

                    int supplierExit = PipeProcesses.ExitCodeSafe(supplierProc);

                    if (sessionToken.IsCancellationRequested) break;

                    if (!supplierKilled && supplierExit == 0)
                    {
                        policy.Reset();
                        if (pendingClips.Count == 0)
                        {
                            if (!_o.ShouldLoop() && !_o.WaitMode)
                                break;
                        }
                    }
                    else
                    {
                        if (!policy.TryNext(out var delayMs)) break;
                        pendingClips = new Queue<string>(new[] { clipPath }.Concat(pendingClips));
                        Hist($"Clip failed. Reconnecting in {delayMs / 1000.0:0.#}s (attempt {policy.Attempt}/{policy.MaxAttempts})...");
                        await Task.Delay(delayMs, sessionToken).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { }

            PipeProcesses.KillSafe(supplierProc);
            try { streamerStdin?.Close(); } catch { }
            if (_streamer != null && !PipeProcesses.HasExitedSafe(_streamer))
            {
                try { await _streamer.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            }
            try { monitorCts.Cancel(); } catch { }
            try { await monitor.ConfigureAwait(false); } catch { }
        }
    }
}
