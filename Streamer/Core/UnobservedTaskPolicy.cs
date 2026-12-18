using System;
using System.Threading.Tasks;

namespace Streamer.Core
{
    /// <summary>
    /// What the app does with a Task exception nobody observed (TaskScheduler.UnobservedTaskException).
    /// Only logs it and marks it observed: it never cleans up or stops the stream (review A3). These exceptions come
    /// from fire-and-forget tasks (ExitCode after Kill, HasExited after Dispose, a folder that went away) and say
    /// nothing about the state of the running stream.
    /// </summary>
    internal static class UnobservedTaskPolicy
    {
        /// <param name="shutdownCleanup">Kept so callers can pass it; it is never called (see A3).</param>
        internal static void Handle(UnobservedTaskExceptionEventArgs e, Action<string> log, Action? shutdownCleanup = null)
        {
            try { e.SetObserved(); } catch { }
            try { log($"UnobservedTaskException (registrada, la transmisión sigue): {e.Exception}"); } catch { }
        }
    }
}
