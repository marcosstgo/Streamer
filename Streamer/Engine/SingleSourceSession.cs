using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.Engine
{
    internal enum SingleSourceKind
    {
        Online,
        File,
        Capture
    }

    internal sealed class SingleSourceOptions
    {
        public required string FfmpegPath { get; init; }
        public required IReadOnlyList<string> Args { get; init; }
        public SingleSourceKind Kind { get; init; } = SingleSourceKind.Online;
        /// <summary>Asked after each normal end ("Loop infinito").</summary>
        public Func<bool> ShouldLoop { get; init; } = () => false;
        public int[]? ReconnectDelaysMs { get; init; }
        /// <summary>0 = no limit (A8).</summary>
        public int MaxReconnectAttempts { get; init; } = 0;
        public ProgressWatchdog Watchdog { get; init; } = new ProgressWatchdog();
    }

    /// <summary>
    /// Online / File / Capture session: one FFmpeg process, reconnect loop and watchdog.
    /// Moved from MainWindow.StartStream_Click; MainWindow only paints the UI from the events.
    /// </summary>
    internal sealed class SingleSourceSession
    {
        private readonly SingleSourceOptions _o;
        private Process? _current;

        public SingleSourceSession(SingleSourceOptions options) { _o = options; }

        /// <summary>Line for the history panel.</summary>
        public event Action<string>? History;
        /// <summary>Every stderr line of FFmpeg (progress included).</summary>
        public event Action<string>? Output;
        public event Action<Process>? ProcessStarted;
        public event Action<Process>? ProcessEnded;

        public int LastExitCode { get; private set; } = -1;
        public int ProcessesStarted { get; private set; }

        private void Hist(string s) { try { History?.Invoke(s); } catch { } }

        public async Task RunAsync(CancellationToken ct)
        {
            var wd = _o.Watchdog;
            var policy = new ReconnectPolicy(_o.ReconnectDelaysMs ?? (_o.Kind == SingleSourceKind.Capture ? ReconnectPolicy.CaptureDelaysMs : ReconnectPolicy.DefaultDelaysMs), _o.MaxReconnectAttempts);
            using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var monitor = WatchdogMonitor.RunAsync(wd, () => _current,
                stale => Hist("⚠ Watchdog: stream congelado — reiniciando FFmpeg..."), monitorCts.Token);
            wd.Armed = true;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    // A7: every (re)attempt starts with a clean watchdog, otherwise the stale state of the
                    // previous process makes the watchdog kill the new one as soon as it starts
                    wd.Reset();
                    LastExitCode = -1;
                    var r = await FfmpegRunner.RunAsync(_o.FfmpegPath, _o.Args,
                        line =>
                        {
                            wd.OnLine(line, DateTime.UtcNow);
                            try { Output?.Invoke(line); } catch { }
                        },
                        p => { _current = p; ProcessesStarted++; try { ProcessStarted?.Invoke(p); } catch { } },
                        p => { _current = null; try { ProcessEnded?.Invoke(p); } catch { } },
                        ct).ConfigureAwait(false);
                    LastExitCode = r.ExitCode;
                    ReportExit(r, ct);

                    if (ct.IsCancellationRequested) break;
                    // A8: a process that ran > 60 s or produced frames resets the attempt counter
                    policy.OnProcessEnded(r.Elapsed, r.ProducedFrames);

                    if (_o.Kind == SingleSourceKind.Online)
                    {
                        if (_o.ShouldLoop())
                        {
                            Hist("Loop: restarting source...");
                            policy.Reset();
                            continue;
                        }
                        if (!policy.TryNext(out var d))
                        {
                            Hist($"Max reconnect attempts ({policy.MaxAttempts}) reached. Stopping.");
                            break;
                        }
                        Hist($"Stream ended unexpectedly. Reconnecting in {d / 1000.0:0.#}s (attempt {policy.Attempt})...");
                        await Task.Delay(d, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        if (r.ExitCode == 0)
                        {
                            policy.Reset();
                            if (_o.Kind == SingleSourceKind.File && _o.ShouldLoop())
                            {
                                Hist("Loop: restarting file...");
                                continue;
                            }
                            break;
                        }
                        if (!policy.TryNext(out var d))
                        {
                            Hist($"Max reconnect attempts ({policy.MaxAttempts}) reached. Stopping.");
                            break;
                        }
                        Hist($"Reconectando en {d / 1000.0:0.#}s... intento {policy.Attempt}");
                        await Task.Delay(d, ct).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                try { monitorCts.Cancel(); } catch { }
                try { await monitor.ConfigureAwait(false); } catch { }
            }
        }

        /// <summary>
        /// A9: errors only go to the history and the log. Never a modal dialog here: this is the reconnect path and
        /// the stream would stay down until someone clicks OK.
        /// </summary>
        private void ReportExit(FfmpegRunResult r, CancellationToken ct)
        {
            Hist($"FFmpeg exited (code {r.ExitCode})");
            if (r.StartError != null)
            {
                Hist($"Error en FFmpeg: {r.StartError.Message}");
                return;
            }
            if (r.ExitCode == 0 || ct.IsCancellationRequested) return;

            var errorText = FfmpegErrors.ErrorText(r.LastErrorLines);
            if (string.IsNullOrWhiteSpace(errorText)) return;
            if (FfmpegErrors.IsUserQuit(errorText)) return;
            if (FfmpegErrors.IsNetworkError(errorText))
            {
                Hist($"Network error (code {r.ExitCode}) — reconnecting...");
                return;
            }
            var lastLine = errorText.Split('\n').LastOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? errorText;
            Hist($"FFmpeg error (code {r.ExitCode}): {lastLine}");
            Logger.LogError($"FFmpeg error (code {r.ExitCode}):\n{errorText}");
        }
    }
}
