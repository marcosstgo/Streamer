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
        /// <summary>0 = no limit (streamer restarts never end the session).</summary>
        public int MaxReconnectAttempts { get; init; } = 0;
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

        /// <summary>
        /// Supplier arguments for one clip (A6): video copied (h264/hevc only, checked in validation), audio always
        /// re-encoded to AAC 48 kHz stereo, and a silent track (anullsrc) when the clip has no audio, so the streamer
        /// always sees the same audio format and a silent clip never leaves the whole session mute.
        /// </summary>
        internal static List<string> BuildSupplierArgs(string clipPath, ClipInfo? info)
        {
            bool silent = info != null && !info.Unknown && !info.HasAudio;
            var a = new List<string>
            {
                "-hide_banner", "-fflags", "+genpts+discardcorrupt", "-avoid_negative_ts", "make_zero",
                "-dn", "-sn", "-ignore_unknown", "-re", "-i", clipPath
            };
            if (silent)
            {
                a.AddRange(new[] { "-f", "lavfi" });
                if (info!.DurationSeconds > 0)
                    a.AddRange(new[] { "-t", info.DurationSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) });
                a.AddRange(new[] { "-i", "anullsrc=channel_layout=stereo:sample_rate=48000" });
            }
            a.AddRange(new[] { "-map", "0:v:0", "-map", silent ? "1:a:0" : "0:a:0?" });
            a.AddRange(new[]
            {
                "-map_metadata", "-1", "-map_chapters", "-1",
                "-c:v", "copy",
                "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-ac", "2"
            });
            if (silent) a.Add("-shortest");
            a.AddRange(new[] { "-muxpreload", "0", "-muxdelay", "0", "-f", "mpegts", "pipe:1" });
            return a;
        }

        private volatile bool _streamerProducedFrames;

        private Process StartStreamer(CancellationToken ct)
        {
            _streamerProducedFrames = false;
            var p = PipeProcesses.StartStreamer(_o.FfmpegPath, _o.StreamerArgs, line =>
            {
                _o.Watchdog.OnLine(line, DateTime.UtcNow);
                if (!_streamerProducedFrames && line.Contains("frame=") && !line.Contains("frame=    0") && System.Text.RegularExpressions.Regex.IsMatch(line, @"frame=\s*[1-9]"))
                    _streamerProducedFrames = true;
                try { StreamerOutput?.Invoke(line); } catch { }
            }, ct);
            StreamerStarts++;
            try { StreamerStarted?.Invoke(p); } catch { }
            return p;
        }

        /// <summary>Video files of the folder (empty if the folder is gone: USB/network unplugged, renamed).</summary>
        private List<string> ScanFolder()
        {
            try
            {
                return Directory.EnumerateFiles(_o.FolderPath).Where(FolderPlaylist.IsVideoFile).ToList();
            }
            catch (Exception ex)
            {
                Hist($"⚠ No se puede leer la carpeta ({ex.Message}); se vuelve a intentar.");
                return new List<string>();
            }
        }

        private static async Task<bool> WaitBoundedAsync(Task t, int ms)
        {
            var done = await Task.WhenAny(t, Task.Delay(ms)).ConfigureAwait(false);
            return done == t;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            var wd = _o.Watchdog;
            var policy = new ReconnectPolicy(_o.ReconnectDelaysMs, _o.MaxReconnectAttempts);
            var blacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var infos = new Dictionary<string, ClipInfo>(StringComparer.OrdinalIgnoreCase);
            State(FolderEngineState.Waiting);

            using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var monitor = WatchdogMonitor.RunAsync(wd, () => _streamer,
                stale => Hist($"⚠ Watchdog: stream congelado ({stale:0}s sin frames) — reiniciando FFmpeg..."), monitorCts.Token);

            Process? supplier = null;
            Task<RelayEnd>? relay = null;
            Stream? stdin = null;
            DateTime streamerStartedUtc = DateTime.UtcNow;
            bool commandShown = false;
            string? retryClip = null;
            var pending = new Queue<string>(FolderPlaylist.Order(_o.InitialClips, _o.Random));

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    // ── 1. Next clip ──
                    string clip;
                    if (retryClip != null)
                    {
                        clip = retryClip;
                        retryClip = null;
                    }
                    else
                    {
                        if (pending.Count == 0)
                        {
                            bool done = false;
                            while (true)
                            {
                                var fresh = ScanFolder().Where(f => !blacklist.Contains(f)).ToList();
                                if (_o.Random && fresh.Count > 0)
                                    fresh = FolderPlaylist.Order(fresh, random: true);
                                if (fresh.Count > 0)
                                {
                                    var validated = await MediaProbe.ValidateAsync(_o.FfprobePath, fresh, ct).ConfigureAwait(false);
                                    foreach (var m in validated.messages) Hist(m);
                                    foreach (var kv in validated.info) infos[kv.Key] = kv.Value;
                                    foreach (var f in fresh.Except(validated.validFiles, StringComparer.OrdinalIgnoreCase)) blacklist.Add(f);
                                    if (validated.validFiles.Count > 0)
                                    {
                                        pending = new Queue<string>(validated.validFiles);
                                        break;
                                    }
                                }

                                if (!_o.WaitMode && !_o.ShouldLoop())
                                {
                                    done = true;
                                    break;
                                }

                                // Nothing to play: the streamer is idle, so the watchdog must not count it as frozen
                                wd.Armed = false;
                                State(FolderEngineState.Waiting);
                                await Task.Delay(_o.WaitPollMs, ct).ConfigureAwait(false);
                            }
                            if (done) break;
                        }
                        clip = pending.Dequeue();
                    }

                    var clipName = Path.GetFileName(clip);
                    if (blacklist.Contains(clip)) continue;
                    if (!File.Exists(clip))
                    {
                        Hist($"⚠ Clip no encontrado, se salta: {clipName}");
                        continue;
                    }
                    if (!infos.TryGetValue(clip, out var info))
                    {
                        info = await MediaProbe.ProbeAsync(_o.FfprobePath, clip, ct).ConfigureAwait(false);
                        infos[clip] = info;
                    }
                    var reject = MediaProbe.RejectReason(info);
                    if (reject != null)
                    {
                        blacklist.Add(clip);
                        Hist($"Skipped invalid video: {clipName}{(reject.Length > 0 ? $" ({reject})" : "")}");
                        continue;
                    }

                    // ── 2. Streamer alive ──
                    if (_streamer == null || PipeProcesses.HasExitedSafe(_streamer))
                    {
                        if (relay != null) await WaitBoundedAsync(relay, 5000).ConfigureAwait(false);
                        relay = null;
                        _streamer = StartStreamer(ct);
                        stdin = _streamer.StandardInput.BaseStream;
                        streamerStartedUtc = DateTime.UtcNow;
                    }

                    // ── 3. The previous relay has to be finished (M19: never two writers on the streamer's stdin) ──
                    if (relay != null && !await WaitBoundedAsync(relay, 10000).ConfigureAwait(false))
                    {
                        Hist("⚠ El relay anterior no termina — reiniciando el streamer...");
                        PipeProcesses.KillSafe(_streamer);
                        await WaitBoundedAsync(relay, 5000).ConfigureAwait(false);
                        relay = null;
                        _streamer = null;
                        retryClip = clip;
                        continue;
                    }
                    relay = null;

                    // ── 4. Supplier + relay ──
                    var supArgs = BuildSupplierArgs(clip, info);
                    if (!commandShown)
                    {
                        commandShown = true;
                        try { FirstSupplierCommand?.Invoke(supArgs); } catch { }
                    }
                    Hist($"▶ Playing clip: {clipName}");
                    try { ClipStarted?.Invoke(clip); } catch { }

                    supplier = PipeProcesses.StartSupplier(_o.FfmpegPath, supArgs, line =>
                    {
                        if (!FfmpegErrors.IsProgressLine(line)) Hist($"[supply] {line}");
                    });
                    wd.Reset();
                    wd.Armed = true;
                    relay = PipeProcesses.RelayAsync(supplier.StandardOutput.BaseStream, stdin!, ct);
                    State(FolderEngineState.Playing);

                    // ── 5. Wait for whichever ends first: supplier, streamer or relay (A1) ──
                    var supplierExit = supplier.WaitForExitAsync(ct);
                    var streamerExit = _streamer.WaitForExitAsync(ct);
                    var first = await Task.WhenAny(supplierExit, streamerExit, relay).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) break;

                    bool streamerDied;
                    if (first == supplierExit)
                    {
                        // Clip finished: let the relay flush what is left
                        await WaitBoundedAsync(relay, 10000).ConfigureAwait(false);
                        streamerDied = PipeProcesses.HasExitedSafe(_streamer)
                            || (relay.IsCompleted && relay.Result == RelayEnd.DestinationFailed);
                    }
                    else if (first == streamerExit)
                    {
                        streamerDied = true;
                    }
                    else
                    {
                        // Relay ended first: either it could not write (streamer dead) or the supplier is closing
                        if (relay.Result == RelayEnd.DestinationFailed) streamerDied = true;
                        else
                        {
                            await WaitBoundedAsync(supplierExit, 5000).ConfigureAwait(false);
                            streamerDied = PipeProcesses.HasExitedSafe(_streamer);
                        }
                    }
                    if (ct.IsCancellationRequested) break;

                    if (streamerDied)
                    {
                        // ── Streamer died: kill the supplier, restart the streamer and put the clip back ──
                        int code = PipeProcesses.ExitCodeSafe(_streamer);
                        PipeProcesses.KillSafe(supplier);
                        await WaitBoundedAsync(relay, 5000).ConfigureAwait(false);
                        PipeProcesses.KillSafe(_streamer);
                        policy.OnProcessEnded(DateTime.UtcNow - streamerStartedUtc, _streamerProducedFrames);
                        _streamer = null;
                        stdin = null;
                        relay = null;
                        supplier = null;
                        wd.Reset();
                        retryClip = clip;
                        policy.TryNext(out var d);
                        Hist($"⚠ Streamer caído (código {code}) — reiniciando en {d / 1000.0:0.#}s (intento {policy.Attempt}); vuelve a poner {clipName}");
                        State(FolderEngineState.Waiting);
                        await Task.Delay(d, ct).ConfigureAwait(false);
                        continue;
                    }

                    // ── Streamer alive: the clip ended. A failed clip is skipped for the rest of the session (A4) ──
                    int supplierCode = PipeProcesses.ExitCodeSafe(supplier);
                    if (supplierCode != 0)
                    {
                        blacklist.Add(clip);
                        Hist($"⚠ El clip falló (código {supplierCode}) y se salta en esta sesión: {clipName}");
                    }
                    try { supplier?.Dispose(); } catch { }
                    supplier = null;

                    if (pending.Count == 0 && retryClip == null && !_o.ShouldLoop() && !_o.WaitMode)
                        break;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // A5: any other error still goes through the cleanup below
                Logger.LogError($"FolderEngine error: {ex}");
                Hist($"⚠ Error en el modo Carpeta: {ex.Message}");
            }
            finally
            {
                PipeProcesses.KillSafe(supplier);
                try { stdin?.Close(); } catch { }
                if (_streamer != null && !PipeProcesses.HasExitedSafe(_streamer))
                {
                    using var exitTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    try { await _streamer.WaitForExitAsync(exitTimeout.Token).ConfigureAwait(false); }
                    catch { PipeProcesses.KillSafe(_streamer); }
                }
                if (relay != null) await WaitBoundedAsync(relay, 2000).ConfigureAwait(false);
                try { monitorCts.Cancel(); } catch { }
                try { await monitor.ConfigureAwait(false); } catch { }
                wd.Armed = true;
            }
        }
    }
}
