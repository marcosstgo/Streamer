using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamer.Core
{
    internal enum ScheduleParseResult
    {
        Ok,
        Invalid,
        TooSoon
    }

    /// <summary>
    /// Scheduled start: default suggestion, parsing the date/time boxes, when to fire, and the countdown text.
    /// </summary>
    internal static class ScheduledStart
    {
        /// <summary>Value pre-filled in the date/time boxes: now + 10 minutes.</summary>
        internal static DateTime Suggested(DateTime now) => now.AddMinutes(10);

        /// <summary>
        /// Parses "date time" with the current culture (as DateTime.TryParse does).
        /// A time at or before now + 5 s is rejected as <see cref="ScheduleParseResult.TooSoon"/>.
        /// </summary>
        internal static ScheduleParseResult TryParse(string dateText, string timeText, DateTime now, out DateTime scheduledLocal)
        {
            scheduledLocal = default;
            var datePart = dateText.Trim();
            var timePart = timeText.Trim();

            if (!DateTime.TryParse($"{datePart} {timePart}", out scheduledLocal))
                return ScheduleParseResult.Invalid;

            if (scheduledLocal <= now.AddSeconds(5))
                return ScheduleParseResult.TooSoon;

            return ScheduleParseResult.Ok;
        }

        /// <summary>
        /// True when the timer tick has to act on the scheduled start. It does not look at whether a stream is
        /// running (A11): if one is, the trigger discards the schedule with its message instead of leaving it
        /// pending until the stream ends.
        /// </summary>
        internal static bool ShouldTrigger(DateTime? scheduledLocal, bool launching, DateTime now) =>
            scheduledLocal.HasValue && !launching && now >= scheduledLocal.Value;

        /// <summary>Countdown value (dd:hh:mm:ss), never negative.</summary>
        internal static string Countdown(DateTime scheduledLocal, DateTime now)
        {
            var remaining = scheduledLocal - now;
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            return $"{remaining:dd\\:hh\\:mm\\:ss}";
        }
    }
}
