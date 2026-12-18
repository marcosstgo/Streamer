using System;
using System.Linq;
using System.Threading.Tasks;
using Streamer.Core;
using Streamer.Engine;
using Xunit;

namespace Streamer.Tests
{
    /// <summary>A3: an unobserved Task exception is only logged; it never stops the stream.</summary>
    public class UnobservedTaskPolicyTests
    {
        [Fact]
        public void Solo_registra_y_marca_observada_sin_limpiar()
        {
            var e = new UnobservedTaskExceptionEventArgs(new AggregateException(new InvalidOperationException("ExitCode tras Kill")));
            string? logged = null;
            bool cleaned = false;

            UnobservedTaskPolicy.Handle(e, m => logged = m, () => cleaned = true);

            Assert.False(cleaned, "no debe apagar la transmisión");
            Assert.True(e.Observed);
            Assert.Contains("ExitCode tras Kill", logged);
        }
    }

    /// <summary>A2: the watchdog only looks at frame= advancing.</summary>
    public class ProgressWatchdogTests
    {
        private static readonly DateTime T0 = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        private static string Status(long frame, double fps, double speed) =>
            $"frame={frame,5} fps={fps:0.0} q=23.0 size=    1024kB time=00:00:10.00 bitrate=2500.0kbits/s speed={speed:0.00}x";

        [Fact]
        public void Lineas_con_speed_y_fps_pero_frame_quieto_cuentan_como_congelado()
        {
            var wd = new ProgressWatchdog(stallSeconds: 35, cooldownSeconds: 45);
            wd.OnLine(Status(100, 30, 1), T0);
            bool killed = false;
            int killedAt = -1;
            // FFmpeg keeps printing status lines (fps/speed change) but the frame counter is stuck
            for (int s = 1; s <= 60 && !killed; s++)
            {
                wd.OnLine(Status(100, 29.5 - s * 0.1, 0.9), T0.AddSeconds(s));
                if (wd.TryClaimKill(T0.AddSeconds(s))) { killed = true; killedAt = s; }
            }
            Assert.True(killed, "el watchdog nunca pidió reiniciar con frame= quieto");
            Assert.Equal(35, killedAt);
            Assert.Equal(StreamHealth.Frozen, wd.Evaluate(T0.AddSeconds(36)));
        }

        [Fact]
        public void Frames_que_avanzan_no_disparan()
        {
            var wd = new ProgressWatchdog(stallSeconds: 35, cooldownSeconds: 45);
            for (int s = 0; s <= 120; s++)
            {
                wd.OnLine(Status(100 + s * 30, 30, 1), T0.AddSeconds(s));
                Assert.False(wd.TryClaimKill(T0.AddSeconds(s)));
            }
            Assert.Equal(StreamHealth.Live, wd.Evaluate(T0.AddSeconds(120)));
        }

        [Fact]
        public void Sin_frames_todavia_no_dispara_nunca()
        {
            var wd = new ProgressWatchdog(stallSeconds: 35, cooldownSeconds: 45);
            for (int s = 0; s <= 120; s++)
            {
                wd.OnLine("frame=    0 fps=0.0 q=0.0 size=0kB time=N/A bitrate=N/A speed=N/A", T0.AddSeconds(s));
                Assert.False(wd.TryClaimKill(T0.AddSeconds(s)));
            }
            Assert.Equal(StreamHealth.Connecting, wd.Evaluate(T0.AddSeconds(120)));
        }

        [Fact]
        public void Reset_empieza_de_cero_y_respeta_el_enfriamiento()
        {
            var wd = new ProgressWatchdog(stallSeconds: 10, cooldownSeconds: 45);
            wd.OnLine(Status(50, 30, 1), T0);
            Assert.True(wd.TryClaimKill(T0.AddSeconds(10)));
            Assert.False(wd.TryClaimKill(T0.AddSeconds(20)), "dentro del enfriamiento");
            wd.Reset();
            Assert.Equal(StreamHealth.Connecting, wd.Evaluate(T0.AddSeconds(21)));
            Assert.False(wd.TryClaimKill(T0.AddSeconds(200)), "después de Reset no hay frames: no dispara");
            // the new process starts counting again from frame 1
            wd.OnLine(Status(1, 30, 1), T0.AddSeconds(200));
            Assert.True(wd.TryClaimKill(T0.AddSeconds(211)));
        }

        [Fact]
        public void Desarmado_no_dispara()
        {
            var wd = new ProgressWatchdog(stallSeconds: 5, cooldownSeconds: 5) { Armed = false };
            wd.OnLine(Status(10, 30, 1), T0);
            Assert.False(wd.TryClaimKill(T0.AddSeconds(60)));
        }
    }

    /// <summary>A8: unlimited retries, max wait 30 s, counter back to 0 after a good run.</summary>
    public class ReconnectPolicyTests
    {
        [Fact]
        public void Reintentos_sin_limite_con_espera_maxima_de_30s()
        {
            var p = new ReconnectPolicy();
            for (int i = 0; i < 200; i++)
            {
                Assert.True(p.TryNext(out var d), $"se detuvo en el intento {i + 1}");
                Assert.InRange(d, 1, 30000);
            }
            Assert.True(p.TryNext(out var last));
            Assert.Equal(30000, last);
        }

        [Fact]
        public void Vuelve_a_0_si_el_proceso_corrio_mas_de_60s()
        {
            var p = new ReconnectPolicy();
            p.TryNext(out _); p.TryNext(out _); p.TryNext(out _);
            p.OnProcessEnded(TimeSpan.FromSeconds(61), producedFrames: false);
            Assert.Equal(0, p.Attempt);
            Assert.True(p.TryNext(out var d));
            Assert.Equal(ReconnectPolicy.DefaultDelaysMs[0], d);
        }

        [Fact]
        public void Vuelve_a_0_si_el_proceso_produjo_frames()
        {
            var p = new ReconnectPolicy();
            p.TryNext(out _); p.TryNext(out _);
            p.OnProcessEnded(TimeSpan.FromSeconds(3), producedFrames: true);
            Assert.Equal(0, p.Attempt);
        }

        [Fact]
        public void No_vuelve_a_0_si_fallo_rapido_y_sin_frames()
        {
            var p = new ReconnectPolicy();
            p.TryNext(out _); p.TryNext(out _);
            p.OnProcessEnded(TimeSpan.FromSeconds(3), producedFrames: false);
            Assert.Equal(2, p.Attempt);
        }

        [Fact]
        public void Las_opciones_de_los_motores_no_traen_limite()
        {
            Assert.True(new SingleSourceOptions { FfmpegPath = "x", Args = Array.Empty<string>() }.MaxReconnectAttempts <= 0);
            Assert.True(new FolderEngineOptions
            {
                FfmpegPath = "x", FfprobePath = "x", FolderPath = "x",
                StreamerArgs = Array.Empty<string>(), InitialClips = Array.Empty<string>()
            }.MaxReconnectAttempts <= 0);
        }
    }

    /// <summary>A9: no modal dialog in the reconnect path; Windows "I/O error" is a network error.</summary>
    public class FfmpegErrorsTests
    {
        [Theory]
        [InlineData("rtmp://x/live/y: I/O error")]
        [InlineData("Error writing trailer of rtmp://x: I/O error")]
        [InlineData("av_interleaved_write_frame(): Input/output error")]
        public void Errores_de_red(string line) => Assert.True(FfmpegErrors.IsNetworkError(line));

        [Fact]
        public void La_sesion_no_ofrece_dialogos_modales()
        {
            Assert.Null(typeof(SingleSourceSession).GetEvent("ErrorDialog"));
        }
    }

    /// <summary>A6: supplier audio is always AAC 48 kHz stereo; silent clips get anullsrc; only h264/hevc are copied.</summary>
    public class SupplierArgsTests
    {
        [Fact]
        public void Clip_sin_audio_lleva_anullsrc_y_aac()
        {
            var a = FolderEngine.BuildSupplierArgs(@"C:\clips\a.mp4", new ClipInfo { Ok = true, VideoCodec = "h264", HasAudio = false });
            var s = string.Join(" ", a);
            Assert.Contains("anullsrc=channel_layout=stereo:sample_rate=48000", s);
            Assert.Contains("-c:a aac", s);
            Assert.Contains("-ar 48000", s);
            Assert.Contains("-ac 2", s);
            Assert.Contains("-c:v copy", s);
            Assert.Contains("-shortest", s);
        }

        [Fact]
        public void Clip_con_audio_se_recodifica_a_aac_48k_estereo()
        {
            var a = FolderEngine.BuildSupplierArgs(@"C:\clips\a.mp4", new ClipInfo { Ok = true, VideoCodec = "h264", HasAudio = true });
            var s = string.Join(" ", a);
            Assert.DoesNotContain("anullsrc", s);
            Assert.DoesNotContain("-c:a copy", s);
            Assert.Contains("-c:a aac", s);
            Assert.Contains("-ar 48000", s);
            Assert.Contains("-ac 2", s);
        }

        [Theory]
        [InlineData("h264", true)]
        [InlineData("hevc", true)]
        [InlineData("vp9", false)]
        [InlineData("prores", false)]
        [InlineData("av1", false)]
        public void Solo_h264_y_hevc(string codec, bool ok)
        {
            var r = MediaProbe.RejectReason(new ClipInfo { Ok = true, VideoCodec = codec, HasAudio = true });
            Assert.Equal(ok, r == null);
        }
    }
}
