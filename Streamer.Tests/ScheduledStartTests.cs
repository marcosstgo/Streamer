using System;
using System.Globalization;
using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    public class ScheduledStartTests
    {
        private static readonly DateTime Ahora = new DateTime(2026, 12, 17, 20, 0, 0);

        private static T EnCultura<T>(string cultura, Func<T> f)
        {
            var antes = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(cultura);
                return f();
            }
            finally
            {
                CultureInfo.CurrentCulture = antes;
            }
        }

        [Fact]
        public void SugiereDiezMinutosDespues()
        {
            Assert.Equal(new DateTime(2026, 12, 17, 20, 10, 0), ScheduledStart.Suggested(Ahora));
        }

        [Fact]
        public void LaSugerenciaCruzaMedianoche()
        {
            Assert.Equal(new DateTime(2026, 12, 18, 0, 5, 0), ScheduledStart.Suggested(new DateTime(2026, 12, 17, 23, 55, 0)));
        }

        [Theory]
        [InlineData("en-US")]
        [InlineData("es-PR")]
        [InlineData("es-ES")]
        public void LeeFechaYHoraDeLasCajas(string cultura)
        {
            var r = EnCultura(cultura, () => (ScheduledStart.TryParse("2026-12-17", "21:30", Ahora, out var c), c));
            Assert.Equal(ScheduleParseResult.Ok, r.Item1);
            Assert.Equal(new DateTime(2026, 12, 17, 21, 30, 0), r.Item2);
        }

        [Fact]
        public void IgnoraEspaciosAlrededor()
        {
            var r = EnCultura("en-US", () => (ScheduledStart.TryParse("  2026-12-18 ", " 08:00  ", Ahora, out var c), c));
            Assert.Equal(ScheduleParseResult.Ok, r.Item1);
            Assert.Equal(new DateTime(2026, 12, 18, 8, 0, 0), r.Item2);
        }

        [Theory]
        [InlineData("", "")]
        [InlineData("mañana", "20:00")]
        [InlineData("2026-12-17", "25:00")]
        [InlineData("2026-02-30", "10:00")]
        public void TextoInvalido(string fecha, string hora)
        {
            var r = EnCultura("en-US", () => ScheduledStart.TryParse(fecha, hora, Ahora, out _));
            Assert.Equal(ScheduleParseResult.Invalid, r);
        }

        [Fact]
        public void UnaHoraPasadaEsDemasiadoPronto()
        {
            var r = EnCultura("en-US", () => ScheduledStart.TryParse("2026-12-17", "19:59", Ahora, out _));
            Assert.Equal(ScheduleParseResult.TooSoon, r);
        }

        [Fact]
        public void ElMismoMinutoEsDemasiadoPronto()
        {
            var r = EnCultura("en-US", () => ScheduledStart.TryParse("2026-12-17", "20:00", Ahora, out _));
            Assert.Equal(ScheduleParseResult.TooSoon, r);
        }

        [Fact]
        public void ElLimiteEsCincoSegundos()
        {
            var r5 = EnCultura("en-US", () => ScheduledStart.TryParse("2026-12-17", "20:00:05", Ahora, out _));
            var r6 = EnCultura("en-US", () => ScheduledStart.TryParse("2026-12-17", "20:00:06", Ahora, out _));
            Assert.Equal(ScheduleParseResult.TooSoon, r5);
            Assert.Equal(ScheduleParseResult.Ok, r6);
        }

        [Fact]
        public void OtroDiaEnElFuturo()
        {
            var r = EnCultura("en-US", () => ScheduledStart.TryParse("2027-01-01", "00:00", Ahora, out _));
            Assert.Equal(ScheduleParseResult.Ok, r);
        }

        [Theory]
        [InlineData(true, false, 0, true)]    // llegó la hora
        [InlineData(true, false, 30, true)]   // ya pasó (p. ej. la PC estaba dormida)
        [InlineData(true, false, -1, false)]  // falta un segundo
        [InlineData(true, true, 0, false)]    // ya se está lanzando
        [InlineData(false, false, 0, false)]  // no hay nada programado
        public void CuandoArranca(bool hayProgramado, bool lanzando, int segundosDespues, bool arranca)
        {
            DateTime? programado = hayProgramado ? Ahora : null;
            Assert.Equal(arranca, ScheduledStart.ShouldTrigger(programado, lanzando, Ahora.AddSeconds(segundosDespues)));
        }

        // A11: si a la hora ya se está transmitiendo, igual se dispara: TriggerScheduledStartAsync lo descarta
        // con su mensaje (antes quedaba pendiente y salía al terminar el stream).
        [Fact]
        public void Transmitiendo_a_la_hora_se_dispara_para_descartarlo()
        {
            Assert.True(ScheduledStart.ShouldTrigger(Ahora, launching: false, Ahora.AddSeconds(1)));
        }

        [Theory]
        [InlineData(600, "00:00:10:00")]
        [InlineData(1, "00:00:00:01")]
        [InlineData(0, "00:00:00:00")]
        [InlineData(-30, "00:00:00:00")]
        [InlineData(93784, "01:02:03:04")]
        public void CuentaRegresiva(int segundosQueFaltan, string texto)
        {
            Assert.Equal(texto, ScheduledStart.Countdown(Ahora.AddSeconds(segundosQueFaltan), Ahora));
        }
    }
}
