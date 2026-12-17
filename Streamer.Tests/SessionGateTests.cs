using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    /// <summary>M1 (double click on Start) and M2 (old session's finally touching the new one).</summary>
    public class SessionGateTests
    {
        [Fact]
        public void Doble_clic_en_Iniciar_solo_arranca_una_vez()
        {
            var g = new SessionGate();
            Assert.True(g.TryBeginStart());
            Assert.False(g.TryBeginStart());
            Assert.True(g.IsStarting);
            g.EndStart();
            Assert.True(g.TryBeginStart());
        }

        [Fact]
        public void La_sesion_vieja_no_es_la_actual_despues_de_Stop_y_Start()
        {
            var g = new SessionGate();
            int vieja = g.NewSession();
            Assert.True(g.IsCurrent(vieja));
            int nueva = g.NewSession();
            Assert.False(g.IsCurrent(vieja));
            Assert.True(g.IsCurrent(nueva));
        }
    }
}
