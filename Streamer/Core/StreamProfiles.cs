using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamer.Core
{
    internal sealed record StreamProfile(string VideoBitrate, string AudioBitrate, string Resolution, string Fps, string Preset);

    /// <summary>
    /// Values the profile cards (480p / 720p / 1080p / 1080p60) put in the manual fields.
    /// "custom" (or anything else) leaves the fields as they are.
    /// </summary>
    internal static class StreamProfiles
    {
        internal static bool TryGet(string profile, out StreamProfile settings)
        {
            switch (profile)
            {
                case "480p":
                    settings = new StreamProfile("1000k", "160k", "854x480", "30", "veryfast");
                    return true;
                case "720p":
                    settings = new StreamProfile("2500k", "160k", "1280x720", "30", "veryfast");
                    return true;
                case "1080p":
                    settings = new StreamProfile("4500k", "160k", "1920x1080", "30", "fast");
                    return true;
                case "1080p60":
                    settings = new StreamProfile("5000k", "160k", "1920x1080", "60", "faster");
                    return true;
                default:
                    settings = null!;
                    return false;
            }
        }
    }
}
