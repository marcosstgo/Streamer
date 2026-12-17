using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Streamer.Engine;
using Streamer.IntegrationTests.Infra;
using Xunit;
using Xunit.Abstractions;

namespace Streamer.IntegrationTests
{
    /// <summary>
    /// Folder mode (Persistent Streamer Pipeline) against a real RTMP server, measured from the server side.
    /// Destino=ambos: also run against the Corillo test channel (corillo.yml). Destino=local: local MediaMTX only.
    /// </summary>
    [Collection("Transmision")]
    public sealed class CarpetaTests
    {
        private static readonly TimeSpan Publica = TimeSpan.FromSeconds(45);
        private readonly IntegrationFixture _fx;
        private readonly ITestOutputHelper _out;

        public CarpetaTests(IntegrationFixture fx, ITestOutputHelper output) { _fx = fx; _out = output; }

        private Task<bool> EsperarListoAsync(string caso, TimeSpan timeout) =>
            Wait.UntilAsync(async () => (await _fx.Target.CheckAsync(caso)).Ready, timeout, 2000);

        private async Task<StreamCheck> MedirAsync(FolderRun run, string caso)
        {
            var c = await _fx.Target.CheckAsync(caso);
            run.Note($"servidor: ready={c.Ready} video={c.HasVideo} audio={c.HasAudio} {c.Detail}");
            return c;
        }

        [Fact]
        [Trait("Destino", "ambos")]
        public async Task Carpeta_con_varios_clips_publica_video_y_audio_sin_cortar()
        {
            const string caso = "carpeta";
            var (folder, files) = _fx.MakeFolder(caso, _fx.Clips.Normal1, _fx.Clips.Normal2, _fx.Clips.OtraResolucion);
            var run = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await EsperarListoAsync(caso, Publica), "el servidor nunca vio el stream publicado");
                var c = await MedirAsync(run, caso);
                Assert.True(c.HasVideo, "sin video: " + c.Detail);
                Assert.True(c.HasAudio, "sin audio: " + c.Detail);

                Assert.True(await Wait.UntilAsync(() => run.Started("otra_resolucion"), TimeSpan.FromSeconds(40)), "no llegó al tercer clip");
                await Task.Delay(3000);
                c = await MedirAsync(run, caso);
                Assert.True(c.Ready, "se cayó en el cambio de clip / resolución: " + c.Detail);
                Assert.Equal(1, run.Engine.StreamerStarts);
            }
            finally { Assert.True(await run.StopAsync(), "el motor no se detuvo"); }
        }

        [Fact]
        [Trait("Destino", "ambos")]
        public async Task Primer_clip_sin_audio_el_stream_tiene_audio()
        {
            const string caso = "sinaudio";
            var (folder, files) = _fx.MakeFolder(caso, _fx.Clips.SinAudio, _fx.Clips.Normal1);
            var run = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await EsperarListoAsync(caso, Publica), "el servidor nunca vio el stream publicado");
                var c = await MedirAsync(run, caso);
                Assert.True(c.HasAudio, "el stream salió sin pista de audio: " + c.Detail);
                if (_fx.Target is LocalTarget local)
                {
                    var p = await local.ProbeAsync(caso);
                    run.Note("ffprobe: " + p.Detail);
                    Assert.True(p.HasAudio, "ffprobe no ve audio: " + p.Detail);
                }
            }
            finally { Assert.True(await run.StopAsync(), "el motor no se detuvo"); }
        }

        [Fact]
        [Trait("Destino", "ambos")]
        public async Task Clip_corrupto_en_medio_se_salta_y_sigue()
        {
            const string caso = "corrupto";
            // The middle clip is valid when the session starts and gets corrupted while the first one plays
            var (folder, files) = _fx.MakeFolder(caso, _fx.Clips.Normal1, _fx.Clips.Normal2, _fx.Clips.Normal3);
            var run = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await Wait.UntilAsync(() => run.Started("normal1"), TimeSpan.FromSeconds(20)), "no empezó el primer clip");
                File.Copy(_fx.Clips.Corrupto, files[1], overwrite: true);
                run.Note("clip 2 corrompido");

                Assert.True(await Wait.UntilAsync(() => run.Started("normal3"), TimeSpan.FromSeconds(40)), "no pasó al clip siguiente al corrupto");
                Assert.False(run.RunTask.IsCompleted, "la sesión terminó por el clip corrupto");
                Assert.True(await EsperarListoAsync(caso, TimeSpan.FromSeconds(20)), "el stream no está publicado después del clip corrupto");
            }
            finally { Assert.True(await run.StopAsync(), "el motor no se detuvo"); }
        }

        [Fact]
        [Trait("Destino", "ambos")]
        public async Task Stop_y_Start_vuelve_a_publicar()
        {
            const string caso = "stopstart";
            var (folder, files) = _fx.MakeFolder(caso, _fx.Clips.Normal1, _fx.Clips.Normal2);
            var run = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await EsperarListoAsync(caso, Publica), "primer Start: no publicó");
            }
            finally { Assert.True(await run.StopAsync(), "Stop: el motor no se detuvo"); }

            Assert.True(await Wait.UntilAsync(async () => !(await _fx.Target.CheckAsync(caso)).Ready, TimeSpan.FromSeconds(30), 2000),
                "después de Stop el servidor sigue viendo el stream");

            var run2 = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await EsperarListoAsync(caso, Publica), "segundo Start: no publicó");
                var c = await MedirAsync(run2, caso);
                Assert.True(c.HasAudio, "segundo Start sin audio: " + c.Detail);
            }
            finally { Assert.True(await run2.StopAsync(), "Stop 2: el motor no se detuvo"); }
        }

        [Fact]
        [Trait("Destino", "local")]
        public async Task Clip_borrado_de_la_cola_sigue()
        {
            const string caso = "borrado";
            var (folder, files) = _fx.MakeFolder(caso, _fx.Clips.Normal1, _fx.Clips.Normal2, _fx.Clips.Normal3);
            var run = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await Wait.UntilAsync(() => run.Started("normal1"), TimeSpan.FromSeconds(20)), "no empezó el primer clip");
                File.Delete(files[1]);
                run.Note("clip 2 borrado");

                Assert.True(await Wait.UntilAsync(() => run.Started("normal3"), TimeSpan.FromSeconds(40)), "no pasó al clip siguiente al borrado");
                Assert.False(run.RunTask.IsCompleted, "la sesión terminó por el clip borrado");
                Assert.True(await EsperarListoAsync(caso, TimeSpan.FromSeconds(20)), "el stream no está publicado después del clip borrado");
            }
            finally { Assert.True(await run.StopAsync(), "el motor no se detuvo"); }
        }

        [Fact]
        [Trait("Destino", "local")]
        public async Task Reinicio_del_servidor_a_mitad_de_clip_el_stream_vuelve_solo()
        {
            Assert.True(_fx.Mtx != null, "esta prueba es solo con MediaMTX local");
            const string caso = "reinicio";
            var (folder, files) = _fx.MakeFolder(caso, _fx.Clips.Normal1, _fx.Clips.Normal2, _fx.Clips.Normal3);
            var run = await FolderRun.StartAsync(_fx, caso, folder, files, _out);
            try
            {
                Assert.True(await EsperarListoAsync(caso, Publica), "no publicó");
                await Task.Delay(2500); // mid-clip
                run.Note("reiniciando MediaMTX");
                await _fx.Mtx!.RestartAsync(TimeSpan.FromSeconds(3));
                run.Note("MediaMTX arriba otra vez");

                Assert.True(await EsperarListoAsync(caso, TimeSpan.FromSeconds(60)), "el stream no volvió después de reiniciar el servidor");
                var c = await MedirAsync(run, caso);
                Assert.True(c.HasVideo && c.HasAudio, "volvió incompleto: " + c.Detail);
                Assert.False(run.RunTask.IsCompleted, "la sesión terminó");
                Assert.True(run.Engine.StreamerStarts >= 2, "el streamer no se reinició");
            }
            finally { Assert.True(await run.StopAsync(), "el motor no se detuvo"); }
        }

        [Fact]
        [Trait("Destino", "local")]
        public async Task Validacion_rechaza_corruptos_y_codecs_que_no_van_en_MPEG_TS()
        {
            var v = await MediaProbe.ValidateAsync(_fx.FfprobePath, new[] { _fx.Clips.Normal1, _fx.Clips.Corrupto, _fx.Clips.Vp9, _fx.Clips.SinAudio });
            foreach (var m in v.messages) _out.WriteLine(m);
            Assert.Contains(_fx.Clips.Normal1, v.validFiles);
            Assert.Contains(_fx.Clips.SinAudio, v.validFiles);
            Assert.DoesNotContain(_fx.Clips.Corrupto, v.validFiles);
            Assert.DoesNotContain(_fx.Clips.Vp9, v.validFiles);
            Assert.False(v.info[_fx.Clips.SinAudio].HasAudio);
            Assert.True(v.info[_fx.Clips.Normal1].HasAudio);
        }
    }
}
