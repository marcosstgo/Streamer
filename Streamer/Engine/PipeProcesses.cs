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

            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                try { onStderr?.Invoke(e.Data); } catch { }
            };

            proc.Start();
            proc.BeginErrorReadLine();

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

            // Drain stderr to avoid blocking
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null) return;
                try { onStderr?.Invoke(e.Data); } catch { }
            };

            proc.Start();
            proc.BeginErrorReadLine();
            return proc;
        }

        /// <summary>Copies bytes from source to destination until EOF, cancellation or error.</summary>
        public static async Task<RelayEnd> RelayAsync(Stream source, Stream destination, CancellationToken ct)
        {
            var buf = new byte[65536];
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    int n;
                    try { n = await source.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return RelayEnd.Cancelled; }
                    catch { return RelayEnd.SourceEnded; }
                    if (n == 0) return RelayEnd.SourceEnded; // supplier finished
                    try
                    {
                        await destination.WriteAsync(buf, 0, n, CancellationToken.None).ConfigureAwait(false);
                        await destination.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch { return RelayEnd.DestinationFailed; } // streamer closed
                }
            }
            catch { }
            return RelayEnd.Cancelled;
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
