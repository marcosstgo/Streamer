using System;
using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    /// <summary>A14: Highlights repeat of an unreadable clip waits with a growing pause and goes back to the last good clip.</summary>
    public class HighlightRepeatGuardTests
    {
        private static readonly TimeSpan Rapido = TimeSpan.FromMilliseconds(300);

        [Fact]
        public void Repeticion_que_muere_rapido_espera_cada_vez_mas_hasta_30s()
        {
            var g = new HighlightRepeatGuard();
            var pausas = new[] { 1, 2, 4, 8, 16, 30, 30, 30 };
            foreach (var esperado in pausas)
                Assert.Equal(TimeSpan.FromSeconds(esperado), g.OnRepeatEnded(Rapido, interrupted: false));
        }

        [Fact]
        public void Repeticion_sana_o_interrumpida_no_espera_y_reinicia_la_cuenta()
        {
            var g = new HighlightRepeatGuard();
            g.OnRepeatEnded(Rapido, false);
            g.OnRepeatEnded(Rapido, false);
            Assert.Equal(TimeSpan.Zero, g.OnRepeatEnded(TimeSpan.FromSeconds(40), false));
            Assert.Equal(TimeSpan.FromSeconds(1), g.OnRepeatEnded(Rapido, false));
            Assert.Equal(TimeSpan.Zero, g.OnRepeatEnded(Rapido, interrupted: true));
            Assert.Equal(0, g.FastFailures);
        }

        [Fact]
        public void Vuelve_al_ultimo_clip_que_sirvio()
        {
            var g = new HighlightRepeatGuard();
            g.OnClipEnded("bueno.mp4", TimeSpan.FromSeconds(20), exitCode: 0, killedByUs: false);
            g.OnClipEnded("roto.mp4", Rapido, exitCode: 1, killedByUs: false);
            Assert.Equal("bueno.mp4", g.ClipToRepeat("roto.mp4"));
        }

        [Fact]
        public void Clip_corto_que_termina_bien_cuenta_como_bueno()
        {
            var g = new HighlightRepeatGuard();
            g.OnClipEnded("corto.mp4", TimeSpan.FromSeconds(1), exitCode: 0, killedByUs: false);
            Assert.Equal("corto.mp4", g.ClipToRepeat("otro.mp4"));
        }

        [Fact]
        public void Sin_clip_bueno_repite_el_ultimo()
        {
            var g = new HighlightRepeatGuard();
            Assert.Equal("ultimo.mp4", g.ClipToRepeat("ultimo.mp4"));
        }
    }
}
