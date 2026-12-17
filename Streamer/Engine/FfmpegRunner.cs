using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Streamer.Engine
{
    internal sealed class FfmpegRunResult
    {
        public int ExitCode { get; init; } = -1;
        public bool Cancelled { get; init; }
        public TimeSpan Elapsed { get; init; }
        /// <summary>True when the frame counter went above 0 at least once.</summary>
        public bool ProducedFrames { get; init; }
        public IReadOnlyList<string> LastErrorLines { get; init; } = Array.Empty<string>();
        /// <summary>Exception thrown while starting/running the process (e.g. ffmpeg.exe missing).</summary>
        public Exception? StartError { get; init; }
    }

    /// <summary>
    /// Runs one FFmpeg process to the end (moved from MainWindow.ExecuteFFmpegAsync, without the UI).
    /// </summary>
    internal static class FfmpegRunner
    {
        private const int MaxStderrBufferLines = 200;
        private static readonly Regex RegexFrame = new(@"frame=\s*(\d+)", RegexOptions.Compiled);

        public static async Task<FfmpegRunResult> RunAsync(
            string ffmpegPath,
            IEnumerable<string> args,
            Action<string>? onStderr,
            Action<Process>? onStarted,
            Action<Process>? onEnded,
            CancellationToken ct,
            bool useJob = true)
        {
            var proc = new Process();
            ProcessJob? job = null;
            var sw = Stopwatch.StartNew();
            bool producedFrames = false;

            proc.StartInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true
            };
            foreach (var a in args ?? Enumerable.Empty<string>())
                proc.StartInfo.ArgumentList.Add(a);

            var errorBuffer = new Queue<string>(MaxStderrBufferLines + 10);
            var bufferLock = new object();
            var outputTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var errorTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            proc.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) { outputTcs.TrySetResult(true); return; }
            };
            proc.ErrorDataReceived += (s, e) =>
            {
                if (e.Data == null) { errorTcs.TrySetResult(true); return; }
                lock (bufferLock)
                {
                    errorBuffer.Enqueue(e.Data);
                    while (errorBuffer.Count > MaxStderrBufferLines) errorBuffer.Dequeue();
                }
                if (!producedFrames)
                {
                    var m = RegexFrame.Match(e.Data);
                    if (m.Success && long.TryParse(m.Groups[1].Value, out var fc) && fc > 0) producedFrames = true;
                }
                try { onStderr?.Invoke(e.Data); } catch { }
            };

            int exitCode = -1;
            bool started = false;
            try
            {
                proc.Start();
                started = true;
                if (useJob)
                {
                    try
                    {
                        job = new ProcessJob();
                        job.AddProcess(proc);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Failed to assign process to job: {ex}");
                        job?.Dispose();
                        job = null;
                    }
                }
                try { onStarted?.Invoke(proc); } catch { }
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                using (ct.Register(() =>
                {
                    try { if (!proc.HasExited) proc.StandardInput.WriteLine("q"); } catch { }
                }))
                {
                    try
                    {
                        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Graceful shutdown: give FFmpeg 300ms after 'q' was sent, then kill
                        try { if (!proc.WaitForExit(300)) proc.Kill(entireProcessTree: true); }
                        catch { try { proc.Kill(); } catch { } }
                    }
                }

                // Ensure async readers finish (bounded: a killed tree can keep the pipe open a moment)
                await Task.WhenAny(Task.WhenAll(outputTcs.Task, errorTcs.Task), Task.Delay(5000)).ConfigureAwait(false);

                try { exitCode = proc.ExitCode; } catch { }

                List<string> lines;
                lock (bufferLock) lines = errorBuffer.ToList();
                return new FfmpegRunResult
                {
                    ExitCode = exitCode,
                    Cancelled = ct.IsCancellationRequested,
                    Elapsed = sw.Elapsed,
                    ProducedFrames = producedFrames,
                    LastErrorLines = lines
                };
            }
            catch (Exception ex)
            {
                Logger.LogError($"FFmpeg error: {ex}");
                if (started) { try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { } }
                List<string> lines;
                lock (bufferLock) lines = errorBuffer.ToList();
                return new FfmpegRunResult
                {
                    ExitCode = exitCode,
                    Cancelled = ct.IsCancellationRequested,
                    Elapsed = sw.Elapsed,
                    ProducedFrames = producedFrames,
                    LastErrorLines = lines,
                    StartError = ex
                };
            }
            finally
            {
                try { onEnded?.Invoke(proc); } catch { }
                try { proc.Dispose(); } catch { }
                try { job?.Dispose(); } catch { }
            }
        }
    }
}
