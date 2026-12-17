using System;

namespace Streamer.Engine
{
    /// <summary>
    /// Reconnect attempts and the wait before each one (A8): no limit by default, the wait grows up to 30 s,
    /// and the counter goes back to 0 when the last process ran more than 60 s or produced frames
    /// (a stream that reconnected fine does not spend the "attempts" of the next outage).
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

        public const int MaxDelayMs = 30000;
        public static readonly TimeSpan GoodRun = TimeSpan.FromSeconds(60);

        public ReconnectPolicy(int[]? delaysMs = null, int maxAttempts = 0)
        {
            _delaysMs = delaysMs is { Length: > 0 } ? delaysMs : DefaultDelaysMs;
            MaxAttempts = maxAttempts;
        }

        public void Reset() => Attempt = 0;

        /// <summary>Called when a process ends, before asking for the next attempt.</summary>
        public void OnProcessEnded(TimeSpan ran, bool producedFrames)
        {
            if (producedFrames || ran > GoodRun) Attempt = 0;
        }

        /// <summary>Counts one more attempt. False when the limit was reached (stop the session).</summary>
        public bool TryNext(out int delayMs)
        {
            Attempt++;
            delayMs = Math.Min(MaxDelayMs, _delaysMs[Math.Min(Attempt - 1, _delaysMs.Length - 1)]);
            return MaxAttempts <= 0 || Attempt <= MaxAttempts;
        }
    }
}
