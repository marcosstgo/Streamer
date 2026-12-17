using System.Collections.Generic;
using System.Linq;
using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    internal static class ArgsExt
    {
        /// <summary>Value that follows <paramref name="flag"/> (first occurrence), or null.</summary>
        public static string? ValueOf(this IReadOnlyList<string> args, string flag)
        {
            for (int i = 0; i < args.Count - 1; i++)
                if (args[i] == flag) return args[i + 1];
            return null;
        }

        public static List<string> ValuesOf(this IReadOnlyList<string> args, string flag)
        {
            var list = new List<string>();
            for (int i = 0; i < args.Count - 1; i++)
                if (args[i] == flag) list.Add(args[i + 1]);
            return list;
        }
    }

    public class BuildEncodingArgumentsTests
    {
        private const string Url = "rtmp://media.corillo.live/live/clave";

        private static List<string> Build(
            string preset = "veryfast",
            string videoBitrate = "2500k",
            string audioBitrate = "160k",
            string resolution = "1280x720",
            string fps = "30",
            bool forceYuv = false,
            bool isFolderMode = false,
            string? hwEncoder = null,
            bool hasOverlay = false,
            bool overlayPreScaled = false,
            string overlayPos = "W-w-10:H-h-10",
            int overlaySize = 130)
        {
            return FfmpegArgs.BuildEncodingArguments(Url, preset, videoBitrate, audioBitrate, resolution, fps,
                forceYuv, isFolderMode, hwEncoder, hasOverlay, overlayPreScaled, overlayPos, overlaySize).ToList();
        }

        [Fact]
        public void Perfil720pConX264()
        {
            var a = Build();
            Assert.Equal(new[] { "-c:v", "libx264", "-preset", "veryfast", "-tune", "zerolatency" }, a.Take(6));
            Assert.Equal("2500k", a.ValueOf("-b:v"));
            Assert.Equal("2500k", a.ValueOf("-minrate"));
            Assert.Equal("2500k", a.ValueOf("-maxrate"));
            Assert.Equal("2500k", a.ValueOf("-bufsize"));
            Assert.Equal("scale=1280:720:force_original_aspect_ratio=decrease,pad=1280:720:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30", a.ValueOf("-vf"));
            Assert.Equal("60", a.ValueOf("-g"));
            Assert.Equal("keyint=60:min-keyint=60:scenecut=0:force-cfr=1:nal-hrd=cbr", a.ValueOf("-x264-params"));
            Assert.Equal(new[] { "0:v:0", "0:a:0?" }, a.ValuesOf("-map"));
            Assert.Equal("cfr", a.ValueOf("-fps_mode"));
            Assert.Equal("aac", a.ValueOf("-c:a"));
            Assert.Equal("160k", a.ValueOf("-b:a"));
            Assert.Equal("flv", a.ValueOf("-f"));
            Assert.Equal("live", a.ValueOf("-rtmp_live"));
            Assert.Equal(Url, a.Last());
            Assert.DoesNotContain("-filter_complex", a);
            Assert.DoesNotContain("-force_key_frames", a);
            Assert.DoesNotContain("-pix_fmt", a);
            Assert.DoesNotContain("-ac", a);
        }

        [Fact]
        public void Perfil1080p60DuplicaElGop()
        {
            var a = Build(preset: "faster", videoBitrate: "5000k", resolution: "1920x1080", fps: "60");
            Assert.Equal("faster", a.ValueOf("-preset"));
            Assert.Equal("120", a.ValueOf("-g"));
            Assert.EndsWith(",fps=60", a.ValueOf("-vf"));
            Assert.StartsWith("scale=1920:1080:", a.ValueOf("-vf"));
            Assert.Equal("keyint=120:min-keyint=120:scenecut=0:force-cfr=1:nal-hrd=cbr", a.ValueOf("-x264-params"));
        }

        [Fact]
        public void Perfil480p()
        {
            var a = Build(videoBitrate: "1000k", resolution: "854x480");
            Assert.StartsWith("scale=854:480:force_original_aspect_ratio=decrease,pad=854:480:", a.ValueOf("-vf"));
            Assert.Equal("1000k", a.ValueOf("-bufsize"));
        }

        [Fact]
        public void PresetVacioUsaVeryfastEnX264()
        {
            Assert.Equal("veryfast", Build(preset: "").ValueOf("-preset"));
            Assert.Equal("veryfast", Build(preset: "   ").ValueOf("-preset"));
        }

        [Fact]
        public void ResolucionConXMayuscula()
        {
            Assert.StartsWith("scale=1280:720:", Build(resolution: "1280X720").ValueOf("-vf"));
        }

        [Fact]
        public void ResolucionConEspaciosAlrededorDeLaX()
        {
            Assert.StartsWith("scale=1280:720:", Build(resolution: "1280 x 720").ValueOf("-vf"));
        }

        [Theory]
        [InlineData("720p")]
        [InlineData("hd720")]
        [InlineData("axb")]
        public void ResolucionQueNoEsAnchoPorAltoVaComoMenosS(string res)
        {
            var a = Build(resolution: res);
            Assert.Equal(res, a.ValueOf("-s"));
            Assert.Equal("fps=30", a.ValueOf("-vf"));
        }

        [Fact]
        public void SinResolucionNiFpsNoHayFiltroYGop60()
        {
            var a = Build(resolution: "", fps: "");
            Assert.DoesNotContain("-vf", a);
            Assert.DoesNotContain("-s", a);
            Assert.Equal("60", a.ValueOf("-g"));
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("treinta")]
        public void FpsInvalidoSeIgnora(string fps)
        {
            var a = Build(resolution: "", fps: fps);
            Assert.DoesNotContain("-vf", a);
            Assert.Equal("60", a.ValueOf("-g"));
        }

        [Fact]
        public void SinBitrateNoHayControlDeTasa()
        {
            var a = Build(videoBitrate: "");
            Assert.DoesNotContain("-b:v", a);
            Assert.DoesNotContain("-minrate", a);
            Assert.DoesNotContain("-maxrate", a);
            Assert.DoesNotContain("-bufsize", a);
            Assert.Equal("keyint=60:min-keyint=60:scenecut=0:force-cfr=1", a.ValueOf("-x264-params"));
        }

        [Fact]
        public void SinBitrateDeAudioNoHayMenosBa()
        {
            Assert.DoesNotContain("-b:a", Build(audioBitrate: ""));
        }

        [Fact]
        public void BitrateEnMegas()
        {
            var a = Build(videoBitrate: "6M");
            Assert.Equal("6M", a.ValueOf("-b:v"));
            Assert.Equal("6M", a.ValueOf("-bufsize"));
        }

        [Fact(Skip = "BUG: con un bitrate decimal ('2.5M') el -bufsize sale '25.M' (10 veces más grande) porque se separan dígitos y no-dígitos y se pierde el punto.")]
        public void BitrateDecimalMantieneElBufsize()
        {
            Assert.Equal("2.5M", Build(videoBitrate: "2.5M").ValueOf("-bufsize"));
        }

        [Theory]
        [InlineData("ultrafast", "p1")]
        [InlineData("superfast", "p1")]
        [InlineData("veryfast", "p1")]
        [InlineData("faster", "p3")]
        [InlineData("fast", "p4")]
        [InlineData("medium", "p5")]
        [InlineData("slow", "p4")]
        [InlineData("", "p4")]
        public void NvencTraduceElPreset(string preset, string esperado)
        {
            var a = Build(preset: preset, hwEncoder: "h264_nvenc");
            Assert.Equal(new[] { "-c:v", "h264_nvenc", "-preset", esperado }, a.Take(4));
        }

        [Fact]
        public void NvencUsaCbrDeBajaLatenciaYNoX264Params()
        {
            var a = Build(hwEncoder: "h264_nvenc");
            Assert.Equal("ll", a.ValueOf("-tune"));
            Assert.Equal("cbr", a.ValueOf("-rc"));
            Assert.Equal("0", a.ValueOf("-rc-lookahead"));
            Assert.Equal("1", a.ValueOf("-forced-idr"));
            Assert.DoesNotContain("-x264-params", a);
            Assert.DoesNotContain("zerolatency", a);
            Assert.DoesNotContain("libx264", a);
        }

        [Theory]
        [InlineData("ultrafast", "speed")]
        [InlineData("veryfast", "speed")]
        [InlineData("faster", "balanced")]
        [InlineData("fast", "balanced")]
        [InlineData("medium", "quality")]
        [InlineData("slow", "balanced")]
        public void AmfUsaQualityEnVezDePreset(string preset, string esperado)
        {
            var a = Build(preset: preset, hwEncoder: "h264_amf");
            Assert.Equal(new[] { "-c:v", "h264_amf", "-quality", esperado }, a.Take(4));
            Assert.DoesNotContain("-preset", a);
            Assert.Equal("cbr", a.ValueOf("-rc"));
            Assert.DoesNotContain("-x264-params", a);
        }

        [Theory]
        [InlineData("veryfast", "veryfast")]
        [InlineData("medium", "medium")]
        [InlineData("", "fast")]
        public void QsvPasaElPresetTalCual(string preset, string esperado)
        {
            var a = Build(preset: preset, hwEncoder: "h264_qsv");
            Assert.Equal(new[] { "-c:v", "h264_qsv", "-preset", esperado }, a.Take(4));
            Assert.Equal("0", a.ValueOf("-look_ahead"));
            Assert.DoesNotContain("-rc", a);
        }

        [Fact]
        public void HevcNvencTambienSeReconoce()
        {
            var a = Build(hwEncoder: "hevc_nvenc", preset: "fast");
            Assert.Equal(new[] { "-c:v", "hevc_nvenc", "-preset", "p4" }, a.Take(4));
        }

        [Fact]
        public void HwEncoderVacioEsX264()
        {
            Assert.Equal("libx264", Build(hwEncoder: "").ValueOf("-c:v"));
        }

        [Fact]
        public void LogoSinPreescalar()
        {
            var a = Build(hasOverlay: true, overlaySize: 80, overlayPos: "10:10");
            Assert.DoesNotContain("-vf", a);
            Assert.Equal(
                "[0:v]scale=1280:720:force_original_aspect_ratio=decrease,pad=1280:720:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[_base];" +
                "[1:v]format=rgba,scale=80:-1:flags=fast_bilinear[_logo];" +
                "[_base][_logo]overlay=10:10:eval=init:repeatlast=1:format=auto[_out]",
                a.ValueOf("-filter_complex"));
            Assert.Equal(new[] { "[_out]", "0:a:0?" }, a.ValuesOf("-map"));
        }

        [Fact]
        public void LogoPreescaladoNoVuelveAEscalar()
        {
            var a = Build(hasOverlay: true, overlayPreScaled: true);
            Assert.Contains("[1:v]format=rgba[_logo];", a.ValueOf("-filter_complex"));
            Assert.DoesNotContain("flags=fast_bilinear", a.ValueOf("-filter_complex"));
        }

        [Fact]
        public void LogoSinFiltrosDeVideoUsaNull()
        {
            var a = Build(hasOverlay: true, resolution: "", fps: "");
            Assert.StartsWith("[0:v]null[_base];", a.ValueOf("-filter_complex"));
        }

        [Fact]
        public void PosicionPorDefectoDelLogoEsAbajoALaDerecha()
        {
            Assert.Contains("overlay=W-w-10:H-h-10:", Build(hasOverlay: true).ValueOf("-filter_complex"));
        }

        [Theory]
        [InlineData(10, 48)]
        [InlineData(48, 48)]
        [InlineData(80, 80)]
        [InlineData(128, 128)]
        [InlineData(130, 128)]
        [InlineData(500, 128)]
        public void TamanoDelLogoSeLimita(int pedido, int usado)
        {
            Assert.Equal(usado, FfmpegArgs.ClampOverlaySize(pedido));
            Assert.Contains($"scale={usado}:-1:", Build(hasOverlay: true, overlaySize: pedido).ValueOf("-filter_complex"));
        }

        [Fact(Skip = "BUG: el menú del logo ofrece Pequeño=80, Mediano=130 y Grande=200, pero el tope de 128 px deja Mediano y Grande iguales (128).")]
        public void LogoGrandeEsMasGrandeQueMediano()
        {
            Assert.True(FfmpegArgs.ClampOverlaySize(200) > FfmpegArgs.ClampOverlaySize(130));
        }

        [Fact]
        public void ModoCarpetaFuerzaKeyframesYAudioEstereo48k()
        {
            var a = Build(isFolderMode: true);
            Assert.Equal("expr:gte(t,n_forced*2)", a.ValueOf("-force_key_frames"));
            Assert.Equal("2", a.ValueOf("-ac"));
            Assert.Equal("48000", a.ValueOf("-ar"));
        }

        [Fact]
        public void ForzarYuv420p()
        {
            Assert.Equal("yuv420p", Build(forceYuv: true).ValueOf("-pix_fmt"));
        }

        [Fact]
        public void NoIncluyeEntradasNiRe()
        {
            var a = Build(hasOverlay: true, isFolderMode: true, hwEncoder: "h264_nvenc");
            Assert.DoesNotContain("-i", a);
            Assert.DoesNotContain("-re", a);
            Assert.DoesNotContain("-hwaccel", a);
        }

        [Fact]
        public void LaUrlConSecretVaIntactaAlFinal()
        {
            const string url = "rtmp://media.corillo.live/live/clave?secret=abc";
            var a = FfmpegArgs.BuildEncodingArguments(url, "veryfast", "2500k", "160k", "1280x720", "30", false, false).ToList();
            Assert.Equal(url, a.Last());
            Assert.Equal(new[] { "-rtmp_live", "live", url }, a.Skip(a.Count - 3));
        }
    }

    public class BuildCaptureArgsTests
    {
        private const string Url = "rtmp://media.corillo.live/live/clave";

        [Fact]
        public void NvencSinEscalaSeQuedaEnLaGpu()
        {
            var a = FfmpegArgs.BuildCaptureArgs(0, 60, false, "", "", Url, "6000k", "160k", "h264_nvenc");
            Assert.Equal("-hide_banner", a[0]);
            Assert.Equal("d3d11va=dda:0", a.ValueOf("-init_hw_device"));
            Assert.Equal("ddagrab=output_idx=0:framerate=60:draw_mouse=1[cap]", a.ValueOf("-filter_complex"));
            Assert.Equal(new[] { "[cap]" }, a.ValuesOf("-map"));
            Assert.Equal("h264_nvenc", a.ValueOf("-c:v"));
            Assert.Equal("p4", a.ValueOf("-preset"));
            Assert.Equal("cbr", a.ValueOf("-rc"));
            Assert.Equal("6000k", a.ValueOf("-maxrate"));
            Assert.DoesNotContain("-c:a", a);
            Assert.Equal(new[] { "-f", "flv", Url }, a.Skip(a.Count - 3));
        }

        [Fact]
        public void NvencConEscalaBajaALaCpu()
        {
            var a = FfmpegArgs.BuildCaptureArgs(1, 30, false, "", "1920:1080", Url, "4500k", "160k", "h264_nvenc");
            Assert.Equal(
                "ddagrab=output_idx=1:framerate=30:draw_mouse=1[cap];[cap]hwdownload,format=bgra," +
                "scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1[out]",
                a.ValueOf("-filter_complex"));
            Assert.Equal(new[] { "[out]" }, a.ValuesOf("-map"));
        }

        [Fact]
        public void X264SiempreBajaALaCpu()
        {
            var a = FfmpegArgs.BuildCaptureArgs(0, 30, false, "", "", Url, "2500k", "160k", "libx264");
            Assert.Equal("ddagrab=output_idx=0:framerate=30:draw_mouse=1[cap];[cap]hwdownload,format=bgra[out]", a.ValueOf("-filter_complex"));
            Assert.Equal("libx264", a.ValueOf("-c:v"));
            Assert.Equal("veryfast", a.ValueOf("-preset"));
            Assert.Equal("zerolatency", a.ValueOf("-tune"));
            Assert.DoesNotContain("-maxrate", a);
        }

        [Fact]
        public void AmfYQsv()
        {
            var amf = FfmpegArgs.BuildCaptureArgs(0, 30, false, "", "", Url, "2500k", "160k", "h264_amf");
            Assert.Equal("balanced", amf.ValueOf("-quality"));
            Assert.Equal("cbr", amf.ValueOf("-rc"));
            Assert.DoesNotContain("-preset", amf);

            var qsv = FfmpegArgs.BuildCaptureArgs(0, 30, false, "", "", Url, "2500k", "160k", "h264_qsv");
            Assert.Equal("fast", qsv.ValueOf("-preset"));
            Assert.DoesNotContain("-rc", qsv);
        }

        [Fact]
        public void ConAudioUsaDshow()
        {
            var a = FfmpegArgs.BuildCaptureArgs(0, 30, true, "Micrófono (USB)", "", Url, "2500k", "128k", "libx264");
            Assert.Equal("dshow", a.ValueOf("-f"));
            Assert.Equal("audio=Micrófono (USB)", a.ValueOf("-i"));
            Assert.Equal(new[] { "[out]", "0:a" }, a.ValuesOf("-map"));
            Assert.Equal("aac", a.ValueOf("-c:a"));
            Assert.Equal("128k", a.ValueOf("-b:a"));
        }

        [Fact]
        public void EscalaQueNoEsAnchoPorAltoSePasaTalCual()
        {
            var a = FfmpegArgs.BuildCaptureArgs(0, 30, false, "", "iw/2:ih/2", Url, "2500k", "160k", "libx264");
            Assert.EndsWith("format=bgra,scale=iw/2:ih/2[out]", a.ValueOf("-filter_complex"));
        }

        [Theory]
        [InlineData("1920x1080", "1920:1080")]
        [InlineData("1280x720", "1280:720")]
        [InlineData("", "")]
        [InlineData("   ", "")]
        public void EscalaDeCapturaDesdeLaResolucion(string res, string esperada)
        {
            Assert.Equal(esperada, FfmpegArgs.CaptureScaleFromResolution(res));
        }

        [Fact(Skip = "BUG: en modo captura, una resolución con X mayúscula ('1920X1080') no se convierte a '1920:1080' y FFmpeg recibe 'scale=1920X1080', que es inválido (el modo normal sí acepta la X mayúscula).")]
        public void EscalaDeCapturaConXMayuscula()
        {
            Assert.Equal("1920:1080", FfmpegArgs.CaptureScaleFromResolution("1920X1080"));
        }
    }
}
