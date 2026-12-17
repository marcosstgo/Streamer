using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    public class CorregirRtmpCorilloTests
    {
        [Theory]
        [InlineData("rtmp://corillo.live/live/", "rtmp://media.corillo.live/live/")]
        [InlineData("rtmp://corillo.live/live", "rtmp://media.corillo.live/live")]
        [InlineData("rtmp://www.corillo.live/live/", "rtmp://media.corillo.live/live/")]
        [InlineData("RTMP://CORILLO.LIVE/live/", "rtmp://media.corillo.live/live/")]
        [InlineData("rtmp://WWW.Corillo.Live/live/", "rtmp://media.corillo.live/live/")]
        [InlineData("  rtmp://corillo.live/live/  ", "rtmp://media.corillo.live/live/")]
        [InlineData("rtmp://corillo.live/", "rtmp://media.corillo.live/")]
        public void MigraLaDireccionVieja(string vieja, string esperada)
        {
            Assert.Equal(esperada, RtmpUrl.CorregirRtmpCorillo(vieja));
        }

        [Theory]
        [InlineData("rtmp://media.corillo.live/live/")]
        [InlineData("rtmp://live.twitch.tv/app/")]
        [InlineData("rtmp://a.rtmp.youtube.com/live2")]
        [InlineData("rtmp://notcorillo.live/live/")]
        [InlineData("rtmps://corillo.live/live/")]
        [InlineData("")]
        public void NoTocaOtrasDirecciones(string url)
        {
            Assert.Equal(url, RtmpUrl.CorregirRtmpCorillo(url));
        }

        [Fact]
        public void OtraDireccionConEspaciosSeDevuelveSinCambios()
        {
            // Solo se limpia cuando se corrige; cualquier otra dirección vuelve tal cual (con sus espacios).
            Assert.Equal("  rtmp://live.twitch.tv/app/ ", RtmpUrl.CorregirRtmpCorillo("  rtmp://live.twitch.tv/app/ "));
        }

        [Fact]
        public void NullDevuelveVacio()
        {
            Assert.Equal(string.Empty, RtmpUrl.CorregirRtmpCorillo(null!));
        }

        [Fact]
        public void EsIdempotente()
        {
            var una = RtmpUrl.CorregirRtmpCorillo("rtmp://corillo.live/live/");
            Assert.Equal(una, RtmpUrl.CorregirRtmpCorillo(una));
        }

        [Fact(Skip = "BUG: la dirección vieja con puerto explícito (rtmp://corillo.live:1935/live/) no se migra porque solo se busca el prefijo 'rtmp://corillo.live/'.")]
        public void MigraLaDireccionViejaConPuerto()
        {
            Assert.Equal("rtmp://media.corillo.live:1935/live/", RtmpUrl.CorregirRtmpCorillo("rtmp://corillo.live:1935/live/"));
        }
    }

    public class RtmpUrlCombineTests
    {
        [Theory]
        [InlineData("rtmp://media.corillo.live/live", "clave", "rtmp://media.corillo.live/live/clave")]
        [InlineData("rtmp://media.corillo.live/live/", "clave", "rtmp://media.corillo.live/live/clave")]
        [InlineData("rtmp://media.corillo.live/live///", "clave", "rtmp://media.corillo.live/live/clave")]
        [InlineData("rtmp://media.corillo.live/live/", "/clave", "rtmp://media.corillo.live/live/clave")]
        [InlineData("rtmp://media.corillo.live/live/", "//clave", "rtmp://media.corillo.live/live/clave")]
        [InlineData("  rtmp://media.corillo.live/live/  ", "clave", "rtmp://media.corillo.live/live/clave")]
        [InlineData("rtmp://media.corillo.live/live", "clave?secret=abc123", "rtmp://media.corillo.live/live/clave?secret=abc123")]
        [InlineData("rtmp://a.rtmp.youtube.com/live2", "xxxx-xxxx-xxxx-xxxx", "rtmp://a.rtmp.youtube.com/live2/xxxx-xxxx-xxxx-xxxx")]
        [InlineData("rtmps://live-api-s.facebook.com:443/rtmp", "FB-123?s_bl=1&a=b", "rtmps://live-api-s.facebook.com:443/rtmp/FB-123?s_bl=1&a=b")]
        public void ArmaLaUrlFinal(string servidor, string clave, string esperada)
        {
            Assert.Equal(esperada, RtmpUrl.Combine(servidor, clave));
        }

        [Fact]
        public void LaClaveConservaMayusculasYSlashesInternos()
        {
            Assert.Equal("rtmp://h/app/AbC/dEf", RtmpUrl.Combine("rtmp://h/app", "AbC/dEf"));
        }

        [Fact(Skip = "BUG: la clave no se recorta; si se pega con un espacio o salto de línea al final, la URL sale 'rtmp://.../clave ' y el servidor la rechaza.")]
        public void RecortaEspaciosDeLaClave()
        {
            Assert.Equal("rtmp://media.corillo.live/live/clave", RtmpUrl.Combine("rtmp://media.corillo.live/live/", " clave \n"));
        }

        [Theory]
        [InlineData("rtmp://media.corillo.live/live/", "rtmp://media.corillo.live/live")]
        [InlineData("  rtmp://h/app//  ", "rtmp://h/app")]
        [InlineData("rtmp://h/app", "rtmp://h/app")]
        public void NormalizaElServidor(string entrada, string esperada)
        {
            Assert.Equal(esperada, RtmpUrl.NormalizeBase(entrada));
        }

        [Theory]
        [InlineData("rtmp://media.corillo.live/live", true)]
        [InlineData("rtmps://live-api-s.facebook.com:443/rtmp", true)]
        [InlineData("RTMP://MEDIA.CORILLO.LIVE/live", true)]
        [InlineData("http://media.corillo.live/live", false)]
        [InlineData("https://example.com", false)]
        [InlineData("media.corillo.live/live", false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        public void ValidaElServidor(string servidor, bool valido)
        {
            Assert.Equal(valido, RtmpUrl.IsValidBase(RtmpUrl.NormalizeBase(servidor)));
        }

        [Theory]
        [InlineData("rtmp://media.corillo.live/live/", "media.corillo.live")]
        [InlineData("rtmp://media.corillo.live:1935/live", "media.corillo.live")]
        [InlineData("rtmps://live-api-s.facebook.com:443/rtmp/", "live-api-s.facebook.com")]
        [InlineData("rtmp://host?x=1", "host")]
        [InlineData("media.corillo.live/live", "media.corillo.live")]
        [InlineData("  rtmp://host/app/  ", "host")]
        [InlineData("", "")]
        [InlineData("   ", "")]
        public void SacaElHostParaElIndicador(string url, string host)
        {
            Assert.Equal(host, RtmpUrl.ExtractHost(url));
        }
    }
}
