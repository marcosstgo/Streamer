using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamer.Core
{
    /// <summary>
    /// File selection and play order for folder mode.
    /// </summary>
    internal static class FolderPlaylist
    {
        internal static readonly string[] VideoExtensions = { ".mp4", ".mkv", ".mov", ".avi", ".webm" };

        internal static bool IsVideoFile(string path) =>
            VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        /// <summary>
        /// Play order: the same order as given, or shuffled when <paramref name="random"/> is on.
        /// <paramref name="rng"/> only exists so tests can use a seed; the app uses Random.Shared.
        /// </summary>
        internal static List<string> Order(IEnumerable<string> files, bool random, Random? rng = null)
        {
            var r = rng ?? Random.Shared;
            return random ? files.OrderBy(_ => r.Next()).ToList() : files.ToList();
        }
    }
}
