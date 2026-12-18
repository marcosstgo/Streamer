using System;

namespace Streamer.Core
{
    /// <summary>
    /// Highlights "repeat" (the last clip looped with -stream_loop -1 until a new clip arrives), review A14:
    /// if the repeat lives less than 2 s (unreadable clip, file half-written or gone), wait with a growing
    /// pause instead of launching several FFmpeg per second, and go back to the last clip that played fine.
    /// </summary>
    internal sealed class HighlightRepeatGuard
    {
        public static readonly TimeSpan MinHealthyRun = TimeSpan.FromSeconds(2);
        public static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(30);

        private int _fastFailures;

        /// <summary>Last clip that played fine (ran ≥ 2 s or ended normally).</summary>
        public string? LastGoodClip { get; private set; }

        public int FastFailures => _fastFailures;

        /// <summary>A queued clip finished playing.</summary>
        public void OnClipEnded(string clip, TimeSpan lived, int exitCode, bool killedByUs)
        {
            if (lived >= MinHealthyRun || (exitCode == 0 && !killedByUs))
                LastGoodClip = clip;
        }

        /// <summary>Clip to repeat: the last one that played fine, else the last one played.</summary>
        public string? ClipToRepeat(string? lastPlayed) => LastGoodClip ?? lastPlayed;

        /// <summary>
        /// The repeat supplier ended. Returns the pause before trying again (zero if it ran fine or we stopped it).
        /// </summary>
        public TimeSpan OnRepeatEnded(TimeSpan lived, bool interrupted)
        {
            if (interrupted || lived >= MinHealthyRun)
            {
                _fastFailures = 0;
                return TimeSpan.Zero;
            }
            _fastFailures++;
            var pause = TimeSpan.FromSeconds(Math.Pow(2, Math.Min(_fastFailures - 1, 10)));
            return pause > MaxPause ? MaxPause : pause;
        }
    }
}
