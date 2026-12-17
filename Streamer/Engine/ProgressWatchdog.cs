using System;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.Engine
{
    internal enum StreamHealth
    {
        Connecting,
        Live,
        Unstable,
        Frozen
    }

    /// <summary>
    /// Watchdog state, fed with FFmpeg's stderr status lines. Pure logic (the clock is passed in),
    /// so it can be tested with a sequence of simulated lines.
    /// Thread-safe: lines arrive on the stderr reader thread and the check runs on a timer.
    /// </summary>
    internal sealed class ProgressWatchdog
    {
        private static readonly Regex RegexFrame = new(@"frame=\s*(\d+)", RegexOptions.Compiled);
        private static readonly Regex RegexSpeed = new(@"speed=\s*([\d.]+)x", RegexOptions.Compiled);
        private static readonly Regex RegexFps = new(@"fps=\s*([\d.]+)", RegexOptions.Compiled);

        private readonly object _lock = new();
        private long _lastFrameCount = -1;
        private DateTime _lastFrameAdvancedUtc = DateTime.MinValue;
        private DateTime _lastProgressUtc = DateTime.MinValue;
        private DateTime _killedAtUtc = DateTime.MinValue;
        private volatile bool _armed = true;

        /// <summary>Seconds without a new frame before the watchdog kills and restarts FFmpeg.</summary>
        public int StallSeconds { get; }

        /// <summary>Minimum seconds between two kills.</summary>
        public int CooldownSeconds { get; }

        public ProgressWatchdog(int stallSeconds = 35, int cooldownSeconds = 45)
        {
            StallSeconds = stallSeconds;
            CooldownSeconds = cooldownSeconds;
        }

        public long LastFrame { get { lock (_lock) return _lastFrameCount; } }

        /// <summary>
        /// When disarmed (e.g. Folder mode waiting for clips with the streamer idle) the watchdog never asks for a kill.
        /// </summary>
        public bool Armed { get => _armed; set => _armed = value; }

        public void Reset()
        {
            lock (_lock)
            {
                _lastFrameCount = -1;
                _lastFrameAdvancedUtc = DateTime.MinValue;
                _lastProgressUtc = DateTime.MinValue;
                _killedAtUtc = DateTime.MinValue;
            }
        }

        public void OnLine(string? line, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(line)) return;
            lock (_lock)
            {
                if (RegexSpeed.IsMatch(line)) _lastProgressUtc = nowUtc;
                if (RegexFps.IsMatch(line)) _lastProgressUtc = nowUtc;

                var m = RegexFrame.Match(line);
                if (m.Success && long.TryParse(m.Groups[1].Value, out var fc) && fc > _lastFrameCount)
                {
                    _lastFrameCount = fc;
                    _lastFrameAdvancedUtc = nowUtc;
                    _lastProgressUtc = nowUtc;
                }
            }
        }

        /// <summary>Seconds since the frame counter last advanced (MaxValue if no frame was seen yet).</summary>
        public double StaleSeconds(DateTime nowUtc)
        {
            lock (_lock)
                return _lastFrameAdvancedUtc == DateTime.MinValue ? double.MaxValue : (nowUtc - _lastFrameAdvancedUtc).TotalSeconds;
        }

        public StreamHealth Evaluate(DateTime nowUtc)
        {
            lock (_lock)
            {
                bool everSeenFrames = _lastFrameAdvancedUtc != DateTime.MinValue;
                if (!everSeenFrames) return StreamHealth.Connecting;
                double staleSec = (nowUtc - _lastFrameAdvancedUtc).TotalSeconds;
                bool recentProgress = _lastProgressUtc != DateTime.MinValue && (nowUtc - _lastProgressUtc).TotalSeconds < 12;
                if (staleSec < 5) return StreamHealth.Live;
                if (staleSec < StallSeconds || recentProgress) return StreamHealth.Unstable;
                return StreamHealth.Frozen;
            }
        }

        /// <summary>
        /// True when the stream is frozen and the process has to be killed. Marks the kill time (cooldown).
        /// Only fires once real frames were seen and then stalled (never during startup/connecting).
        /// </summary>
        public bool TryClaimKill(DateTime nowUtc)
        {
            if (!_armed) return false;
            lock (_lock)
            {
                bool everSeenFrames = _lastFrameAdvancedUtc != DateTime.MinValue;
                if (!everSeenFrames) return false;
                double staleSec = (nowUtc - _lastFrameAdvancedUtc).TotalSeconds;
                bool recentProgress = _lastProgressUtc != DateTime.MinValue && (nowUtc - _lastProgressUtc).TotalSeconds < 12;
                if (staleSec >= StallSeconds && !recentProgress && (nowUtc - _killedAtUtc).TotalSeconds > CooldownSeconds)
                {
                    _killedAtUtc = nowUtc;
                    return true;
                }
                return false;
            }
        }
    }

    /// <summary>Checks the watchdog once per second and kills the current process when it is frozen.</summary>
    internal static class WatchdogMonitor
    {
        public static async Task RunAsync(ProgressWatchdog watchdog, Func<Process?> currentProcess, Action<double> onKill, CancellationToken ct, int intervalMs = 1000)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(intervalMs, ct).ConfigureAwait(false);
                    var now = DateTime.UtcNow;
                    Process? proc = null;
                    try { proc = currentProcess(); } catch { }
                    bool alive = false;
                    try { alive = proc != null && !proc.HasExited; } catch { }
                    if (!alive) continue;
                    double stale = watchdog.StaleSeconds(now);
                    if (watchdog.TryClaimKill(now))
                    {
                        try { onKill(stale); } catch { }
                        try { proc!.Kill(entireProcessTree: true); } catch { try { proc!.Kill(); } catch { } }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Logger.LogError($"WatchdogMonitor: {ex}"); }
        }
    }
}
