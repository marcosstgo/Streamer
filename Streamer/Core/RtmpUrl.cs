using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamer.Core
{
    /// <summary>
    /// Pure helpers for the RTMP server address and the final URL sent to FFmpeg.
    /// </summary>
    internal static class RtmpUrl
    {
        /// <summary>
        /// Corillo moved its RTMP ingest from corillo.live (now behind Cloudflare, port 1935 closed) to media.corillo.live.
        /// Rewrites the old address saved in settings or favorites so existing users keep streaming.
        /// </summary>
        internal static string CorregirRtmpCorillo(string url)
        {
            var limpio = (url ?? string.Empty).Trim();
            // rtmp://corillo.live/..., rtmp://www.corillo.live/... and the same with an explicit port (":1935").
            var m = System.Text.RegularExpressions.Regex.Match(limpio, @"^rtmp://(www\.)?corillo\.live(?=[:/]|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success)
                return "rtmp://media.corillo.live" + limpio.Substring(m.Length);
            return url ?? string.Empty;
        }

        /// <summary>Server address as typed by the user, without surrounding spaces or trailing slashes.</summary>
        internal static string NormalizeBase(string rtmpBase) => rtmpBase.Trim().TrimEnd('/');

        /// <summary>True when the (normalized) base is an absolute rtmp:// or rtmps:// URL.</summary>
        internal static bool IsValidBase(string normalizedBase)
        {
            return !string.IsNullOrWhiteSpace(normalizedBase) &&
                   Uri.TryCreate(normalizedBase, UriKind.Absolute, out var rtmpBaseUri) &&
                   (string.Equals(rtmpBaseUri.Scheme, "rtmp", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(rtmpBaseUri.Scheme, "rtmps", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Final URL: base (normalized) + "/" + stream key without leading slashes.</summary>
        internal static string Combine(string rtmpBase, string streamKey)
        {
            string normalizedBase = NormalizeBase(rtmpBase);
            string key = (streamKey ?? string.Empty).Trim().TrimStart('/');
            return $"{normalizedBase}/{key}";
        }

        /// <summary>Host name used by the server status pill (ping / TCP 1935). Empty when it cannot be found.</summary>
        internal static string ExtractHost(string rtmpUrl)
        {
            string host = string.Empty;
            if (!string.IsNullOrWhiteSpace(rtmpUrl))
            {
                var cleaned = rtmpUrl.Trim().TrimEnd('/');
                // Extract hostname from rtmp://host/path or similar
                if (cleaned.Contains("://"))
                {
                    var afterScheme = cleaned.Substring(cleaned.IndexOf("://") + 3);
                    host = afterScheme.Split('/', ':', '?')[0];
                }
                else
                {
                    host = cleaned.Split('/', ':', '?')[0];
                }
            }
            return host;
        }
    }
}
