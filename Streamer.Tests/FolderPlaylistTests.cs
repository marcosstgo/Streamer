using System;
using System.Collections.Generic;
using System.Linq;
using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    public class FolderPlaylistTests
    {
        [Theory]
        [InlineData(@"C:\videos\a.mp4", true)]
        [InlineData(@"C:\videos\a.MP4", true)]
        [InlineData(@"C:\videos\a.Mkv", true)]
        [InlineData(@"C:\videos\a.mov", true)]
        [InlineData(@"C:\videos\a.avi", true)]
        [InlineData(@"C:\videos\a.webm", true)]
        [InlineData(@"C:\videos\a.mp4.part", false)]
        [InlineData(@"C:\videos\a.txt", false)]
        [InlineData(@"C:\videos\a.ts", false)]
        [InlineData(@"C:\videos\mp4", false)]
        [InlineData(@"C:\videos.mp4\leeme", false)]
        public void ReconoceLosVideos(string path, bool esVideo)
        {
            Assert.Equal(esVideo, FolderPlaylist.IsVideoFile(path));
        }

        private static readonly string[] Clips = Enumerable.Range(1, 20).Select(i => $"clip{i:00}.mp4").ToArray();

        [Fact]
        public void SinAzarRespetaElOrden()
        {
            Assert.Equal(Clips, FolderPlaylist.Order(Clips, random: false));
        }

        [Fact]
        public void SinAzarNoUsaElGenerador()
        {
            // Un generador que revienta si se usa: en orden normal no se debe tocar.
            Assert.Equal(Clips, FolderPlaylist.Order(Clips, random: false, rng: new RandomQueRevienta()));
        }

        [Fact]
        public void ConAzarTocanTodosUnaSolaVez()
        {
            var orden = FolderPlaylist.Order(Clips, random: true, rng: new Random(1234));
            Assert.Equal(Clips.Length, orden.Count);
            Assert.Equal(Clips.OrderBy(x => x), orden.OrderBy(x => x));
        }

        [Fact]
        public void ConAzarCambiaElOrden()
        {
            var orden = FolderPlaylist.Order(Clips, random: true, rng: new Random(1234));
            Assert.NotEqual(Clips, orden);
        }

        [Fact]
        public void ConLaMismaSemillaSaleElMismoOrden()
        {
            Assert.Equal(
                FolderPlaylist.Order(Clips, true, new Random(42)),
                FolderPlaylist.Order(Clips, true, new Random(42)));
        }

        [Fact]
        public void ConAzarYSinSemillaTambienEsUnaPermutacion()
        {
            var orden = FolderPlaylist.Order(Clips, random: true);
            Assert.Equal(Clips.OrderBy(x => x), orden.OrderBy(x => x));
        }

        [Fact]
        public void ElAzarSeRepartePorIgual()
        {
            // 3 clips, 6000 barajadas con semilla fija: cada clip debe salir primero ~1/3 de las veces.
            var tres = new[] { "a.mp4", "b.mp4", "c.mp4" };
            var rng = new Random(7);
            var primeros = new Dictionary<string, int> { ["a.mp4"] = 0, ["b.mp4"] = 0, ["c.mp4"] = 0 };
            for (int i = 0; i < 6000; i++)
                primeros[FolderPlaylist.Order(tres, true, rng)[0]]++;
            foreach (var n in primeros.Values)
                Assert.InRange(n, 1700, 2300);
        }

        [Fact]
        public void ListaVaciaOUnSoloClip()
        {
            Assert.Empty(FolderPlaylist.Order(Array.Empty<string>(), true));
            Assert.Equal(new[] { "solo.mp4" }, FolderPlaylist.Order(new[] { "solo.mp4" }, true));
        }

        [Fact]
        public void ClipsRepetidosSeConservan()
        {
            var lista = new[] { "a.mp4", "a.mp4", "b.mp4" };
            Assert.Equal(3, FolderPlaylist.Order(lista, true, new Random(3)).Count);
        }

        private sealed class RandomQueRevienta : Random
        {
            public override int Next() => throw new InvalidOperationException("no se debía usar el azar");
        }
    }
}
