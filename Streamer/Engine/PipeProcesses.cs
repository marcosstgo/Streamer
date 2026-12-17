using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.Engine
{
    internal enum RelayEnd
    {
        /// <summary>The supplier closed its output (end of clip, or it was killed).</summary>
        SourceEnded,
        /// <summary>Writing to the streamer failed (streamer closed or dead).</summary>
        DestinationFailed,
        Cancelled
    }

    /// <summary>
    /// Supplier → relay → streamer processes of the persistent pipeline (Folder and Highlights).
    /// Moved from MainWindow.HlStartStreamer / HlStartSupplier / HlRelayAsync.
    /// </summary>
    internal static class PipeProcesses
    {
        /// <summary>Persistent streamer: reads MPEG-TS from stdin, pushes RTMP.</summary>
        public static Process StartStreamer(string ffmpegPath, IEnumerable<string> args, Action<string>? onStderr, CancellationToken ct)
        {
            var proc = new Process();
            proc.StartInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args)
                proc.StartInfo.ArgumentList.Add(a);

            proc.Start();
            StartLineReader(proc.StandardError, onStderr, "ffmpeg-streamer-stderr");

            // On stop: close stdin → FFmpeg gets EOF → exits cleanly
            ct.Register(() => { try { proc.StandardInput.Close(); } catch { } });
            return proc;
        }

        /// <summary>Supplier: reads one clip, writes MPEG-TS to stdout.</summary>
        public static Process StartSupplier(string ffmpegPath, IEnumerable<string> args, Action<string>? onStderr)
        {
            var proc = new Process();
            proc.StartInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                RedirectStandardInput = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var a in args)
                proc.StartInfo.ArgumentList.Add(a);

            proc.Start();
            // Drain stderr to avoid blocking
            StartLineReader(proc.StandardError, onStderr, "ffmpeg-supplier-stderr");
            return proc;
        }

        /// <summary>
        /// Reads lines on a dedicated thread until EOF (FFmpeg's '\r' progress lines included) and returns when the
        /// stream closes. Not on the thread pool: Process.BeginErrorReadLine and async reads of these synchronous
        /// pipes each block a pool thread, and with several FFmpeg running the pool starved — the integration test saw
        /// the relay (and so the stream) stand still for 20–45 s. A stalled stderr reader also blocks FFmpeg itself.
        /// </summary>
        public static Task StartLineReader(StreamReader reader, Action<string>? onLine, string name)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var t = new Thread(() =>
            {
                try
                {
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        try { onLine?.Invoke(line); } catch { }
                    }
                }
                catch { }
                finally { done.TrySetResult(true); }
            })
            { IsBackground = true, Name = name };
            t.Start();
            return done.Task;
        }

        /// <summary>
        /// Copies bytes from source to destination until EOF or error, on a dedicated thread with blocking reads and
        /// writes (see <see cref="StartLineReader"/>: the pool must not be able to stall the stream).
        /// Ends when the supplier closes its output (clip over, or killed) or the streamer stops accepting data.
        /// </summary>
        public static Task<RelayEnd> RelayAsync(Stream source, Stream destination, CancellationToken ct)
        {
            var done = new TaskCompletionSource<RelayEnd>(TaskCreationOptions.RunContinuationsAsynchronously);
            var t = new Thread(() =>
            {
                var buf = new byte[65536];
                var result = RelayEnd.Cancelled;
                try
                {
                    while (true)
                    {
                        if (ct.IsCancellationRequested) { result = RelayEnd.Cancelled; break; }
                        int n;
                        try { n = source.Read(buf, 0, buf.Length); }
                        catch { result = RelayEnd.SourceEnded; break; }
                        if (n == 0) { result = RelayEnd.SourceEnded; break; } // supplier finished
                        try
                        {
                            destination.Write(buf, 0, n);
                            destination.Flush();
                        }
                        catch { result = RelayEnd.DestinationFailed; break; } // streamer closed
                    }
                }
                catch { }
                finally { done.TrySetResult(result); }
            })
            { IsBackground = true, Name = "ffmpeg-relay" };
            t.Start();
            return done.Task;
        }

        public static bool HasExitedSafe(Process? p)
        {
            if (p == null) return true;
            try { return p.HasExited; } catch { return true; }
        }

        public static int ExitCodeSafe(Process? p)
        {
            try { return p?.ExitCode ?? -1; } catch { return -1; }
        }

        public static void KillSafe(Process? p)
        {
            if (p == null) return;
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { try { p.Kill(); } catch { } }
        }

        public static async Task WaitExitSafeAsync(Process? p, CancellationToken ct)
        {
            if (p == null) return;
            try { await p.WaitForExitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { }
        }
    }
}
