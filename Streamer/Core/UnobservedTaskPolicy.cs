using System;
using System.Threading.Tasks;

namespace Streamer.Core
{
    /// <summary>
    /// What the app does with a Task exception nobody observed (TaskScheduler.UnobservedTaskException).
    /// </summary>
    internal static class UnobservedTaskPolicy
    {
        internal static void Handle(UnobservedTaskExceptionEventArgs e, Action<string> log, Action shutdownCleanup)
        {
            try
            {
                log($"UnobservedTaskException: {e.Exception}");
                try { shutdownCleanup(); } catch { }
                e.SetObserved();
            }
            catch { }
        }
    }
}
