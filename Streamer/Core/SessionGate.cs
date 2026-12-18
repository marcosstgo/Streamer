using System.Threading;

namespace Streamer.Core
{
    /// <summary>
    /// Start/stop bookkeeping of stream sessions (review M1, M2).
    /// M1: a second click on Start while the first one is still starting (validating a big folder, probing capture)
    ///     is ignored, so two sessions never publish to the same key.
    /// M2: each session gets a number; when an old session ends it only touches the UI if it is still the current one
    ///     (Stop + Start quickly: the old "finally" must not switch off the new session's timer/watchdog/UI).
    /// </summary>
    internal sealed class SessionGate
    {
        private int _starting;
        private int _current;

        public bool IsStarting => Volatile.Read(ref _starting) != 0;

        /// <summary>False if a start is already in progress.</summary>
        public bool TryBeginStart() => Interlocked.CompareExchange(ref _starting, 1, 0) == 0;

        public void EndStart() => Volatile.Write(ref _starting, 0);

        /// <summary>Number of a new session; it becomes the current one.</summary>
        public int NewSession() => Interlocked.Increment(ref _current);

        public bool IsCurrent(int session) => Volatile.Read(ref _current) == session;
    }
}
