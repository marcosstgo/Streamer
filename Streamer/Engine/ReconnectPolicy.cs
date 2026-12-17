using System;

namespace Streamer.Engine
{
    /// <summary>
    /// Reconnect attempts and the wait before each one.
    /// </summary>
    internal sealed class ReconnectPolicy
    {
        public static readonly int[] DefaultDelaysMs = { 2000, 4000, 8000, 16000, 30000 };
        public static readonly int[] CaptureDelaysMs = { 500, 1000, 2000, 4000, 8000 };

        private readonly int[] _delaysMs;

        /// <summary>Attempts allowed in a row; 0 or less = no limit.</summary>
        public int MaxAttempts { get; }

        /// <summary>Failed attempts in a row.</summary>
        public int Attempt { get; private set; }

        public ReconnectPolicy(int[]? delaysMs = null, int maxAttempts = 5)
        {
            _delaysMs = delaysMs is { Length: > 0 } ? delaysMs : DefaultDelaysMs;
            MaxAttempts = maxAttempts;
        }

        public void Reset() => Attempt = 0;

        /// <summary>Called when a process ends, before asking for the next attempt.</summary>
        public void OnProcessEnded(TimeSpan ran, bool producedFrames)
        {
        }

        /// <summary>Counts one more attempt. False when the limit was reached (stop the session).</summary>
        public bool TryNext(out int delayMs)
        {
            Attempt++;
            delayMs = _delaysMs[Math.Min(Attempt - 1, _delaysMs.Length - 1)];
            return MaxAttempts <= 0 || Attempt <= MaxAttempts;
        }
    }
}
