using System;
using System.Collections.Generic;
using System.Linq;

namespace Streamer.Engine
{
    /// <summary>Classifies FFmpeg stderr output (moved as-is from MainWindow.ExecuteFFmpegAsync).</summary>
    internal static class FfmpegErrors
    {
        /// <summary>Texts that mean a transient network problem: the reconnect loop handles them.</summary>
        internal static readonly string[] NetworkErrorMarkers =
        {
            "-10053", "-10054", "-10061",
            "Connection reset",
            "Broken pipe",
            "Connection refused",
            "Network unreachable",
            "connection was aborted",
            "AcquireNextFrame",   // ddagrab: fullscreen exclusive game took over display
            "887a0026",           // DXGI_ERROR_ACCESS_LOST
            "connection was forcibly closed",
            "An existing connection was forcibly",
            "established connection was aborted",
            "WSAECONN",
            "Error writing interleaved packet",
            "Failed to write packet",
            "Error submitting a packet to the muxer",
            "Error writing trailer: End of file",
            "Error closing file: End of file",
            "End of file",
            "Input/output error",
            "I/O error",          // Windows text of the same error (A9)
        };

        internal static bool IsProgressLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            var trimmed = line.TrimStart();
            return trimmed.StartsWith("frame=", StringComparison.Ordinal)
                || trimmed.StartsWith("size=", StringComparison.Ordinal)
                || (trimmed.Contains("bitrate=") && trimmed.Contains("speed="));
        }

        internal static bool IsBenignWarning(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return true;

            return line.Contains("Resumed reading at pts", StringComparison.OrdinalIgnoreCase)
                || line.Contains("after a lag of", StringComparison.OrdinalIgnoreCase)
                || line.Contains("non monotonically increasing dts", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Past duration", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Thread message queue blocking", StringComparison.OrdinalIgnoreCase)
                || line.Contains("deprecated pixel format used", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsNetworkError(string errorText) =>
            NetworkErrorMarkers.Any(m => errorText.Contains(m));

        internal static bool IsUserQuit(string errorText) =>
            errorText.Contains("[q] command received") || errorText.Contains("Exiting normally");

        /// <summary>Relevant error text from the last stderr lines (no progress lines, no benign warnings).</summary>
        internal static string ErrorText(IEnumerable<string> lastLines) =>
            string.Join("\n", lastLines.TakeLast(30).Where(l => !IsProgressLine(l) && !IsBenignWarning(l)));
    }
}
