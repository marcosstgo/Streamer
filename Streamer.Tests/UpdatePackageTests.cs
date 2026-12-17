using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Streamer.Core;
using Xunit;

namespace Streamer.Tests
{
    /// <summary>A12 (replace the .exe without a .bat) and A13 (size + SHA-256 before installing).</summary>
    public class UpdatePackageTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "streamer-update-" + Guid.NewGuid().ToString("N")[..8]);

        public UpdatePackageTests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

        private static JsonElement Release(string json) => JsonDocument.Parse(json).RootElement;

        [Fact]
        public void Encuentra_el_exe_su_tamano_y_su_sha256()
        {
            var a = UpdatePackage.FromRelease(Release(@"{""assets"":[
                {""name"":""Streamer.Pro.exe.sha256"",""size"":82,""browser_download_url"":""https://x/sha""},
                {""name"":""Streamer.Pro.exe"",""size"":123456,""browser_download_url"":""https://x/exe""}]}"));
            Assert.NotNull(a);
            Assert.Equal("https://x/exe", a!.ExeUrl);
            Assert.Equal(123456, a.ExeSize);
            Assert.Equal("https://x/sha", a.Sha256Url);
        }

        [Fact]
        public void Sin_sha256_lo_dice()
        {
            var a = UpdatePackage.FromRelease(Release(@"{""assets"":[{""name"":""Streamer.Pro.exe"",""size"":10,""browser_download_url"":""https://x/exe""}]}"));
            Assert.NotNull(a);
            Assert.Null(a!.Sha256Url);
        }

        [Theory]
        [InlineData("E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855  Streamer.Pro.exe\n")]
        [InlineData("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
        public void Lee_el_archivo_sha256(string text) =>
            Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", UpdatePackage.ParseSha256(text));

        [Fact]
        public void Verifica_tamano_y_hash()
        {
            var f = Path.Combine(_dir, "nuevo.exe");
            File.WriteAllBytes(f, Encoding.ASCII.GetBytes("hola"));
            var sha = UpdatePackage.Sha256Of(f);
            Assert.Null(UpdatePackage.Verify(f, 4, sha));
            Assert.NotNull(UpdatePackage.Verify(f, 5, sha));          // tamaño distinto
            Assert.NotNull(UpdatePackage.Verify(f, 4, new string('0', 64))); // hash distinto
            Assert.NotNull(UpdatePackage.Verify(f, 4, null));         // sin hash: no se instala
        }

        [Fact]
        public void Swap_deja_el_nuevo_y_el_viejo_como_old_y_se_limpia_al_arrancar()
        {
            var actual = Path.Combine(_dir, "Streamer Pro.exe");
            var nuevo = Path.Combine(_dir, "Streamer Pro.exe.new");
            File.WriteAllText(actual, "v1");
            File.WriteAllText(nuevo, "v2");

            UpdatePackage.Swap(actual, nuevo);

            Assert.Equal("v2", File.ReadAllText(actual));
            Assert.Equal("v1", File.ReadAllText(UpdatePackage.OldPath(actual)));
            Assert.False(File.Exists(nuevo));

            Assert.Equal(1, UpdatePackage.CleanupOld(actual));
            Assert.False(File.Exists(UpdatePackage.OldPath(actual)));
            Assert.True(File.Exists(actual));
        }

        [Fact]
        public void Swap_con_rutas_con_acentos_y_enie()
        {
            var sub = Path.Combine(_dir, "José Muñoz", "Streamer Pro");
            Directory.CreateDirectory(sub);
            var actual = Path.Combine(sub, "Streamer Pro.exe");
            var nuevo = actual + ".new";
            File.WriteAllText(actual, "v1");
            File.WriteAllText(nuevo, "v2");
            UpdatePackage.Swap(actual, nuevo);
            Assert.Equal("v2", File.ReadAllText(actual));
        }

        [Fact]
        public void Swap_que_falla_vuelve_a_dejar_el_actual()
        {
            var actual = Path.Combine(_dir, "Streamer Pro.exe");
            File.WriteAllText(actual, "v1");
            Assert.ThrowsAny<Exception>(() => UpdatePackage.Swap(actual, Path.Combine(_dir, "no-existe.exe")));
            Assert.Equal("v1", File.ReadAllText(actual));
        }
    }
}
