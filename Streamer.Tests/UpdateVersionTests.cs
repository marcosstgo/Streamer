using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    public class UpdateVersionTests
    {
        [Theory]
        [InlineData("v3.0.4", "3.0.4")]
        [InlineData("3.0.4", "3.0.4")]
        [InlineData("vv3.0.4", "3.0.4")]
        [InlineData("V3.0.4", "V3.0.4")] // solo quita la 'v' minúscula
        public void QuitaLaVDelTag(string tag, string esperado)
        {
            Assert.Equal(esperado, UpdateVersion.FromTag(tag));
        }

        [Theory]
        [InlineData("3.0.10", "3.0.9", true)]   // numérico, no alfabético
        [InlineData("3.0.9", "3.0.10", false)]
        [InlineData("3.0.4", "3.0.3", true)]
        [InlineData("3.1.0", "3.0.99", true)]
        [InlineData("4.0.0", "3.9.9", true)]
        [InlineData("3.0.3", "3.0.3", false)]   // la misma versión no es actualización
        [InlineData("3.0.2", "3.0.3", false)]   // nunca ofrecer una versión más vieja
        [InlineData("3.1", "3.0.3", true)]
        [InlineData("3.0", "3.0.0", false)]
        [InlineData("3.0.3.1", "3.0.3", true)]
        public void ComparaVersiones(string ultima, string actual, bool hayNueva)
        {
            Assert.Equal(hayNueva, UpdateVersion.IsNewer(ultima, actual));
        }

        [Theory]
        [InlineData("3.0.4-beta")]
        [InlineData("V3.0.4")]
        [InlineData("latest")]
        [InlineData("")]
        public void UnTagQueNoEsVersionNoOfreceActualizacion(string ultima)
        {
            Assert.False(UpdateVersion.IsNewer(ultima, "3.0.3"));
        }

        [Fact]
        public void TagDeGitHubDePuntaAPunta()
        {
            Assert.True(UpdateVersion.IsNewer(UpdateVersion.FromTag("v3.0.10"), "3.0.9"));
            Assert.False(UpdateVersion.IsNewer(UpdateVersion.FromTag("v3.0.3"), "3.0.3"));
        }

        [Fact]
        public void VersionActualQueNoSeLeeNoOfreceActualizacion()
        {
            Assert.False(UpdateVersion.IsNewer("9.9.9", "desconocida"));
        }
    }
}
