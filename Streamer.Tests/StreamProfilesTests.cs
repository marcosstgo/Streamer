using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    public class StreamProfilesTests
    {
        [Theory]
        [InlineData("480p", "1000k", "160k", "854x480", "30", "veryfast")]
        [InlineData("720p", "2500k", "160k", "1280x720", "30", "veryfast")]
        [InlineData("1080p", "4500k", "160k", "1920x1080", "30", "fast")]
        [InlineData("1080p60", "5000k", "160k", "1920x1080", "60", "faster")]
        public void CadaPerfilLlenaSusValores(string perfil, string vb, string ab, string res, string fps, string preset)
        {
            Assert.True(StreamProfiles.TryGet(perfil, out var p));
            Assert.Equal(new StreamProfile(vb, ab, res, fps, preset), p);
        }

        [Theory]
        [InlineData("custom")]
        [InlineData("720P")]
        [InlineData("4k")]
        [InlineData("")]
        public void CustomYDesconocidosNoTocanLosCampos(string perfil)
        {
            Assert.False(StreamProfiles.TryGet(perfil, out _));
        }
    }
}
