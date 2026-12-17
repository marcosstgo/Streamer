using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamer.Core
{
    /// <summary>
    /// Version comparison used by the auto-update check (GitHub "latest release" tag vs. running version).
    /// </summary>
    internal static class UpdateVersion
    {
        /// <summary>Strips the leading 'v' of a release tag ("v3.0.4" -> "3.0.4").</summary>
        internal static string FromTag(string tagName) => tagName.TrimStart('v');

        /// <summary>
        /// True when <paramref name="latestVersion"/> parses and is strictly greater than <paramref name="currentVersion"/>.
        /// Anything that does not parse as System.Version (e.g. "3.0.4-beta") means "no update".
        /// </summary>
        internal static bool IsNewer(string latestVersion, string currentVersion)
        {
            return Version.TryParse(latestVersion, out var latest) &&
                   Version.TryParse(currentVersion, out var current) &&
                   latest > current;
        }
    }
}
