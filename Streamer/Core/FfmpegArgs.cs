using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Streamer.Core
{
    /// <summary>
    /// Builds FFmpeg argument lists. Moved as-is from MainWindow so it can be tested without a window.
    /// </summary>
    internal static class FfmpegArgs
    {
        /// <summary>Logo size limits applied to the size chosen in the UI (pixels of width).</summary>
        internal static int ClampOverlaySize(int overlaySize) => Math.Clamp(overlaySize, 48, 220);

        /// <summary>
        /// Screen capture scale ("1920x1080" -> "1920:1080"), as passed to <see cref="BuildCaptureArgs"/>.
        /// </summary>
        internal static string CaptureScaleFromResolution(string resolution) =>
            string.IsNullOrWhiteSpace(resolution) ? "" : System.Text.RegularExpressions.Regex.Replace(resolution.Trim(), @"\s*[xX×]\s*", ":");

        // Refactored helper: returns encoding/output arguments only. Does NOT include -re, -i, or hwaccel.
        internal static IEnumerable<string> BuildEncodingArguments(
            string rtmpUrl,
            string preset,
            string videoBitrate,
            string audioBitrate,
            string resolution,
            string fps,
            bool forceYuv,
            bool isFolderMode,
            string? hwEncoder = null,
            bool hasOverlay = false,
            bool overlayPreScaled = false,
            string overlayPos = "W-w-10:H-h-10",
            int overlaySize = 130)
        {
            var args = new List<string>(24);
            bool isHw = !string.IsNullOrEmpty(hwEncoder);
            var videoFilters = new List<string>();

            // video encoding - select encoder based on detected HW encoder
            args.Add("-c:v");
            if (isHw)
            {
                args.Add(hwEncoder!);
                args.Add("-preset");

                if (hwEncoder!.Contains("nvenc"))
                {
                    // NVENC presets: p1 (fastest) to p7 (slowest)
                    var nvPreset = preset switch
                    {
                        "ultrafast" or "superfast" or "veryfast" => "p1",
                        "faster" => "p3",
                        "fast" => "p4",
                        "medium" => "p5",
                        _ => "p4"
                    };
                    args.Add(nvPreset);
                }
                else if (hwEncoder.Contains("qsv"))
                {
                    // QSV presets: veryfast, faster, fast, medium, slow, veryslow
                    args.Add(string.IsNullOrWhiteSpace(preset) ? "fast" : preset);
                }
                else if (hwEncoder.Contains("amf"))
                {
                    // AMF uses -quality instead of -preset
                    args.RemoveAt(args.Count - 1); // remove "-preset" we just added
                    args.Add("-quality");
                    var amfQuality = preset switch
                    {
                        "ultrafast" or "superfast" or "veryfast" => "speed",
                        "faster" or "fast" => "balanced",
                        "medium" => "quality",
                        _ => "balanced"
                    };
                    args.Add(amfQuality);
                }
                else
                {
                    args.Add(string.IsNullOrWhiteSpace(preset) ? "fast" : preset);
                }
            }
            else
            {
                args.Add("libx264");
                args.Add("-preset");
                args.Add(string.IsNullOrWhiteSpace(preset) ? "veryfast" : preset);
                args.Add("-tune");
                args.Add("zerolatency");
            }

            if (!string.IsNullOrWhiteSpace(videoBitrate))
            {
                args.Add("-b:v");
                args.Add(videoBitrate);

                // Constrain bitrate peaks for stable RTMP delivery
                args.Add("-minrate");
                args.Add(videoBitrate);
                args.Add("-maxrate");
                args.Add(videoBitrate);

                // Use a tighter VBV buffer for live streams so the encoder stays closer to target bitrate.
                // bufsize = bitrate (accepts decimals like "2.5M"; before, the dot was lost and it came out 10x larger).
                var bitrateTrim = videoBitrate.Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(bitrateTrim, @"^\d+(\.\d+)?[kKmM]?$"))
                {
                    args.Add("-bufsize");
                    args.Add(bitrateTrim);
                }
            }

            // Build video filter: scale/FPS normalization + overlay (if logo set)

            if (!string.IsNullOrWhiteSpace(resolution))
            {
                var sep = resolution.Contains('x') ? 'x' : (resolution.Contains('X') ? 'X' : '\0');
                int w = 0, h = 0;
                if (sep != '\0')
                {
                    var parts = resolution.Split(sep);
                    if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out w) && int.TryParse(parts[1].Trim(), out h))
                        videoFilters.Add($"scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1");
                    else
                    {
                        args.Add("-s");
                        args.Add(resolution);
                    }
                }
                else
                {
                    args.Add("-s");
                    args.Add(resolution);
                }
            }

            int normalizedFps = 0;
            if (!string.IsNullOrWhiteSpace(fps) && int.TryParse(fps, out var fpsValue) && fpsValue > 0)
            {
                normalizedFps = fpsValue;
                videoFilters.Add($"fps={fpsValue}");
            }

            overlaySize = ClampOverlaySize(overlaySize);
            if (hasOverlay)
            {
                // Static overlays are pre-scaled before FFmpeg starts so the filter only composites frames.
                string overlayFilter = overlayPreScaled
                    ? "[1:v]format=rgba[_logo]"
                    : $"[1:v]format=rgba,scale={overlaySize}:-1:flags=fast_bilinear[_logo]";
                string baseFilter = videoFilters.Count > 0 ? string.Join(",", videoFilters) : "null";
                string fc = $"[0:v]{baseFilter}[_base];{overlayFilter};[_base][_logo]overlay={overlayPos}:eval=init:repeatlast=1:format=auto[_out]";

                args.Add("-filter_complex");
                args.Add(fc);
                args.Add("-map");
                args.Add("[_out]");
                args.Add("-map");
                args.Add("0:a:0?");
            }
            else if (videoFilters.Count > 0)
            {
                args.Add("-vf");
                args.Add(string.Join(",", videoFilters));
            }

            if (!hasOverlay)
            {
                args.Add("-map");
                args.Add("0:v:0");
                args.Add("-map");
                args.Add("0:a:0?");
            }

            args.Add("-fps_mode");
            args.Add("cfr");

            // Keyframe interval = 2s (required by RTMP/HLS servers)
            int gopSize = 60; // default for 30fps
            if (normalizedFps > 0)
                gopSize = normalizedFps * 2;
            args.Add("-g");
            args.Add(gopSize.ToString());
            if (!isHw)
            {
                // Keep GOP cadence deterministic so live platforms receive regular keyframes.
                var x264Params = $"keyint={gopSize}:min-keyint={gopSize}:scenecut=0:force-cfr=1";
                if (!string.IsNullOrWhiteSpace(videoBitrate))
                    x264Params += ":nal-hrd=cbr";
                args.Add("-x264-params");
                args.Add(x264Params);
            }
            else if (hwEncoder!.Contains("nvenc"))
            {
                args.Add("-tune");
                args.Add("ll");
                args.Add("-rc");
                args.Add("cbr");
                args.Add("-rc-lookahead");
                args.Add("0");
                args.Add("-forced-idr");
                args.Add("1");
            }
            else if (hwEncoder.Contains("amf"))
            {
                // AMF: enforce CBR mode explicitly (default is VBR)
                args.Add("-rc");
                args.Add("cbr");
            }
            else if (hwEncoder.Contains("qsv"))
            {
                // QSV: disable look-ahead for low-latency live streaming
                args.Add("-look_ahead");
                args.Add("0");
            }

            // Force keyframes at exact 2s intervals (critical for concat/playlist mode)
            if (isFolderMode)
            {
                args.Add("-force_key_frames");
                args.Add("expr:gte(t,n_forced*2)");
            }

            if (forceYuv)
            {
                args.Add("-pix_fmt");
                args.Add("yuv420p");
            }

            // audio encoding
            args.Add("-af");
            args.Add("aresample=async=1:first_pts=0");
            args.Add("-c:a");
            args.Add("aac");
            if (!string.IsNullOrWhiteSpace(audioBitrate))
            {
                args.Add("-b:a");
                args.Add(audioBitrate);
            }

            // In folder (concat) mode, force common audio layout/samplerate for robustness
            if (isFolderMode)
            {
                args.Add("-ac"); args.Add("2");
                args.Add("-ar"); args.Add("48000");
            }

            args.Add("-max_interleave_delta");
            args.Add("0");
            args.Add("-muxdelay");
            args.Add("0");
            args.Add("-muxpreload");
            args.Add("0");
            args.Add("-f");
            args.Add("flv");
            args.Add("-flvflags");
            args.Add("no_duration_filesize");
            args.Add("-rtmp_live");
            args.Add("live");
            args.Add(rtmpUrl);

            return args;
        }

        internal static List<string> BuildCaptureArgs(int monitorIdx, int fps, bool captureAudio, string captureAudioDevice, string scale, string rtmpUrl, string vBitrate, string aBitrate, string hwEncoder)
        {
            var args = new List<string> { "-hide_banner" };
            bool isHwEnc = hwEncoder.Contains("nvenc") || hwEncoder.Contains("amf") || hwEncoder.Contains("qsv");
            // scale filter: fit dentro del profile resolution manteniendo aspect ratio, pad con negro
            string scaleFilter = "";
            if (!string.IsNullOrWhiteSpace(scale))
            {
                var sp = scale.Split(':');
                if (sp.Length == 2 && int.TryParse(sp[0], out int sw) && int.TryParse(sp[1], out int sh))
                    scaleFilter = $",scale={sw}:{sh}:force_original_aspect_ratio=decrease,pad={sw}:{sh}:(ow-iw)/2:(oh-ih)/2,setsar=1";
                else
                    scaleFilter = $",scale={scale}";
            }

            // Init D3D11 device required by ddagrab
            args.AddRange(new[] { "-init_hw_device", "d3d11va=dda:0" });

            // Audio input via dshow (wasapi not available in this build)
            if (captureAudio)
                args.AddRange(new[] { "-f", "dshow", "-i", $"audio={captureAudioDevice}" });

            // Video: ddagrab → hwdownload → optional scale → encode
            // NVENC without scale: stay in D3D11 GPU memory (most efficient)
            // NVENC with scale + x264: download to CPU (bgra), scale, then encode
            // NVENC can encode from CPU frames; x264 always needs CPU frames
            if (isHwEnc && string.IsNullOrWhiteSpace(scale))
            {
                // Pure GPU path — no download, no scale
                args.AddRange(new[] {
                    "-filter_complex", $"ddagrab=output_idx={monitorIdx}:framerate={fps}:draw_mouse=1[cap]",
                    "-map", "[cap]"
                });
            }
            else
            {
                // CPU path: hwdownload → format → optional scale → encode (NVENC or x264)
                args.AddRange(new[] {
                    "-filter_complex", $"ddagrab=output_idx={monitorIdx}:framerate={fps}:draw_mouse=1[cap];[cap]hwdownload,format=bgra{scaleFilter}[out]",
                    "-map", "[out]"
                });
            }

            if (captureAudio)
                args.AddRange(new[] { "-map", "0:a" });

            // Video encode — encoder-specific params (preset names differ per vendor)
            if (hwEncoder.Contains("nvenc"))
                args.AddRange(new[] { "-c:v", hwEncoder, "-b:v", vBitrate, "-maxrate", vBitrate, "-preset", "p4", "-rc", "cbr" });
            else if (hwEncoder.Contains("amf"))
                args.AddRange(new[] { "-c:v", hwEncoder, "-b:v", vBitrate, "-maxrate", vBitrate, "-quality", "balanced", "-rc", "cbr" });
            else if (hwEncoder.Contains("qsv"))
                args.AddRange(new[] { "-c:v", hwEncoder, "-b:v", vBitrate, "-maxrate", vBitrate, "-preset", "fast" });
            else if (isHwEnc)
                args.AddRange(new[] { "-c:v", hwEncoder, "-b:v", vBitrate, "-maxrate", vBitrate });
            else
                args.AddRange(new[] { "-c:v", "libx264", "-b:v", vBitrate, "-preset", "veryfast", "-tune", "zerolatency" });

            // Audio encode
            if (captureAudio)
                args.AddRange(new[] { "-c:a", "aac", "-b:a", aBitrate });

            // Output
            args.AddRange(new[] { "-f", "flv", rtmpUrl });
            return args;
        }
    }
}
