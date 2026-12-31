using System.Text;
using System.Security.Cryptography;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class SemVersionTests
{
    [Theory]
    [InlineData("4.0.0-beta.2", "4.0.0-beta.1")]
    [InlineData("4.0.0-beta.10", "4.0.0-beta.9")]
    [InlineData("4.0.0", "4.0.0-beta.9")]
    [InlineData("4.0.0", "4.0.0-rc.1")]
    [InlineData("4.0.0-rc.1", "4.0.0-beta.12")]
    [InlineData("4.0.1-beta.1", "4.0.0")]
    [InlineData("4.1.0", "4.0.9")]
    [InlineData("4.10.0", "4.9.0")]
    [InlineData("5.0.0-alpha", "4.99.99")]
    [InlineData("4.0.0-beta.1.1", "4.0.0-beta.1")]  // más campos gana si el resto es igual
    [InlineData("4.0.0-beta.a", "4.0.0-beta.9")]    // texto va después de números
    [InlineData("v4.0.0-beta.2", "4.0.0-beta.1+abc123")]
    [InlineData("4.99.0-ci.7", "4.0.0-beta.1+7f3c2d1e")]
    public void Newer(string newer, string older)
    {
        Assert.True(SemVersion.IsNewer(newer, older));
        Assert.False(SemVersion.IsNewer(older, newer));
        Assert.True(SemVersion.Parse(newer)!.CompareTo(SemVersion.Parse(older)) > 0);
    }

    [Theory]
    [InlineData("4.0.0-beta.1", "4.0.0-beta.1")]
    [InlineData("v4.0.0-beta.1", "4.0.0-beta.1+deadbeef")]
    [InlineData("4.0", "4.0.0")]
    public void Same_is_not_newer(string a, string b)
    {
        Assert.False(SemVersion.IsNewer(a, b));
        Assert.False(SemVersion.IsNewer(b, a));
        Assert.Equal(0, SemVersion.Parse(a)!.CompareTo(SemVersion.Parse(b)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("beta")]
    [InlineData("v")]
    [InlineData("4.0.0-")]
    [InlineData("4.0.0-beta..1")]
    [InlineData("cuatro")]
    public void Garbage_is_not_a_version(string s)
    {
        Assert.Null(SemVersion.Parse(s));
        Assert.False(SemVersion.IsNewer(s, "4.0.0-beta.1"));
    }

    /// <summary>
    /// Copias de prueba (StreamerPro4.csproj): «4.0.0-beta.6.prueba.N+sha» va después de la beta 6 publicada y antes de
    /// la 7, con el mismo comparador que usa el actualizador. «beta.7-prueba» no serviría: «7-prueba» es texto y en semver
    /// va DESPUÉS de «7», así que la beta 7 nunca se le ofrecería.
    /// </summary>
    [Fact]
    public void Test_builds_sit_between_the_published_beta_and_the_next()
    {
        const string prueba = "4.0.0-beta.6.prueba.212+befe9ea70cbf9a473b56586f65fcad8c4eddeded";
        Assert.True(SemVersion.IsNewer(prueba, "4.0.0-beta.6"));        // la beta publicada no «actualiza» la prueba hacia atrás
        Assert.False(SemVersion.IsNewer("v4.0.0-beta.6", prueba));
        Assert.True(SemVersion.IsNewer("v4.0.0-beta.7", prueba));       // al salir la beta 7 se le ofrece
        Assert.True(SemVersion.IsNewer("v4.0.0", prueba));
        Assert.True(SemVersion.IsNewer("4.0.0-beta.6.prueba.213", prueba)); // una corrida más nueva es más nueva
        Assert.True(SemVersion.IsNewer("4.0.0-beta.6.prueba.1000", "4.0.0-beta.6.prueba.999"));
        Assert.False(SemVersion.IsNewer(prueba, "4.0.0-beta.6.prueba.212")); // el +commit no cuenta
        // Lo que NO se usa: «beta.7-prueba» quedaría por encima de la beta 7.
        Assert.True(SemVersion.IsNewer("4.0.0-beta.7-prueba.1", "4.0.0-beta.7"));
        // Y la «versión nueva» de la prueba de actualización del CI sigue siendo más nueva que una copia de prueba.
        Assert.True(SemVersion.IsNewer("4.99.0-ci.55", prueba));
    }

    [Fact]
    public void Prints_without_v_and_build_metadata()
    {
        Assert.Equal("4.0.0-beta.1", SemVersion.Parse("v4.0.0-beta.1+abc")!.ToString());
        Assert.Equal("4.2.0", SemVersion.Parse("4.2")!.ToString());
    }

    [Fact]
    public void Sorts_a_shuffled_list()
    {
        var expected = new[] { "4.0.0-alpha", "4.0.0-beta.1", "4.0.0-beta.2", "4.0.0-beta.9", "4.0.0-beta.10", "4.0.0-rc.1", "4.0.0", "4.0.1", "4.1.0" };
        var shuffled = expected.Reverse().ToList();
        shuffled.Sort((a, b) => SemVersion.Parse(a)!.CompareTo(SemVersion.Parse(b)));
        Assert.Equal(expected, shuffled);
    }
}

public class UpdateFeedTests
{
    static string Asset(string name, long size = 1000) =>
        $$"""{"name":"{{name}}","browser_download_url":"https://example.test/{{name}}","size":{{size}}}""";

    static string Release(string tag, bool draft = false, bool pre = true, params string[] assets) =>
        $$"""{"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(pre ? "true" : "false")}},"body":"- **Arreglo** de algo","html_url":"https://github.com/x/{{tag}}","assets":[{{string.Join(",", assets)}}]}""";

    static string Zip(string v) => $"StreamerPro4-{v}-win-x64.zip";
    static string[] Full(string v) => [Asset(Zip(v), 90_000_000), Asset(Zip(v) + ".sha256", 100)];

    [Fact]
    public void Picks_newest_v4_with_zip_skipping_drafts_other_majors_and_missing_zip()
    {
        string json = "[" + string.Join(",",
            Release("v3.1.0", pre: false, assets: Asset("Streamer.Pro.exe")),           // la 3.x: no
            Release("v4.0.0-beta.9", draft: true, assets: Full("4.0.0-beta.9")),         // borrador: no
            Release("v4.0.0-beta.5", assets: Asset("otra-cosa.zip")),                    // sin el zip: no
            Release("v4.0.0-beta.3", assets: Full("4.0.0-beta.3")),
            Release("v4.0.0-beta.10", assets: Full("4.0.0-beta.10")),                   // la buena (10 > 3, > 2)
            Release("v4.0.0-beta.2", assets: Full("4.0.0-beta.2")),
            Release("v5.0.0", assets: Full("5.0.0")),                                    // no empieza con v4
            Release("v4-algo", assets: Full("4")),                                       // etiqueta inválida
            Release("sp4-v4.9.9", assets: Full("4.9.9"))) + "]";
        var r = UpdateFeed.SelectLatest(json);
        Assert.NotNull(r);
        Assert.Equal("v4.0.0-beta.10", r!.Tag);
        Assert.Equal("4.0.0-beta.10", r.Version);
        Assert.Equal(Zip("4.0.0-beta.10"), r.ZipName);
        Assert.Equal(90_000_000, r.ZipSize);
        Assert.EndsWith(".zip.sha256", r.Sha256Url);
        Assert.Equal("https://github.com/x/v4.0.0-beta.10", r.PageUrl);
    }

    [Fact]
    public void Final_beats_its_betas()
    {
        string json = $"[{Release("v4.0.0-beta.12", assets: Full("4.0.0-beta.12"))},{Release("v4.0.0", pre: false, assets: Full("4.0.0"))}]";
        Assert.Equal("4.0.0", UpdateFeed.SelectLatest(json)!.Version);
    }

    [Fact]
    public void Release_without_sha_is_found_but_has_no_sha_url()
    {
        string json = $"[{Release("v4.0.0-beta.2", assets: Asset(Zip("4.0.0-beta.2")))}]";
        var r = UpdateFeed.SelectLatest(json);
        Assert.NotNull(r);
        Assert.Null(r!.Sha256Url);
    }

    [Fact]
    public void Empty_or_odd_json_gives_nothing()
    {
        Assert.Null(UpdateFeed.SelectLatest("[]"));
        Assert.Null(UpdateFeed.SelectLatest("{\"message\":\"API rate limit exceeded\"}"));
        Assert.Null(UpdateFeed.SelectLatest("[1, \"x\", null]"));
    }

    [Fact]
    public void Matches_the_real_beta1_shape()
    {
        // Lo que publica .github/workflows/streamer-pro-4.yml con la etiqueta v4.0.0-beta.1.
        string json = """
        [{"url":"https://api.github.com/repos/marcosstgo/Streamer/releases/1","html_url":"https://github.com/marcosstgo/Streamer/releases/tag/v4.0.0-beta.1",
          "tag_name":"v4.0.0-beta.1","name":"Streamer Pro 4 — beta (v4.0.0-beta.1)","draft":false,"prerelease":true,"body":"Beta de **Streamer Pro 4**",
          "assets":[{"name":"StreamerPro4-4.0.0-beta.1-win-x64.zip","size":91234567,"browser_download_url":"https://github.com/marcosstgo/Streamer/releases/download/v4.0.0-beta.1/StreamerPro4-4.0.0-beta.1-win-x64.zip"},
                    {"name":"StreamerPro4-4.0.0-beta.1-win-x64.zip.sha256","size":104,"browser_download_url":"https://github.com/marcosstgo/Streamer/releases/download/v4.0.0-beta.1/StreamerPro4-4.0.0-beta.1-win-x64.zip.sha256"}]},
         {"tag_name":"v3.1.0","draft":false,"prerelease":false,"assets":[{"name":"Streamer.Pro.exe","size":1,"browser_download_url":"https://x/y"}]}]
        """;
        var r = UpdateFeed.SelectLatest(json)!;
        Assert.Equal("4.0.0-beta.1", r.Version);
        Assert.False(SemVersion.IsNewer(r.Version, "4.0.0-beta.1+0123abc"));
        Assert.True(SemVersion.IsNewer("4.0.0-beta.2", r.Version));
    }

    [Fact]
    public void Plain_notes_strip_markdown()
    {
        Assert.Equal("Título\n• Arreglo de algo\n• código", UpdateFeed.PlainNotes("## Título\r\n- **Arreglo** de algo\n  * `código`"));
        Assert.Equal("", UpdateFeed.PlainNotes(null));
    }
}

public class Sha256FileTests
{
    const string H = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData(H)]
    [InlineData(H + "  StreamerPro4-4.0.0-beta.1-win-x64.zip")]
    [InlineData(H + " *StreamerPro4-4.0.0-beta.1-win-x64.zip\r\n")]
    [InlineData("\n  " + H + "\n")]
    public void Parses_hash_and_name_forms(string text) =>
        Assert.Equal(H, UpdateFeed.ParseSha256(text, "StreamerPro4-4.0.0-beta.1-win-x64.zip"));

    [Fact]
    public void Upper_case_is_normalized() => Assert.Equal(H, UpdateFeed.ParseSha256(H.ToUpperInvariant()));

    [Theory]
    [InlineData("")]
    [InlineData("no hay hash aquí")]
    [InlineData("0123456789abcdef")]                         // corto
    [InlineData(H + "0")]                                     // largo
    [InlineData("zz23456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Rejects_bad_files(string text) => Assert.Null(UpdateFeed.ParseSha256(text));

    [Fact]
    public void Rejects_hash_for_another_file() =>
        Assert.Null(UpdateFeed.ParseSha256(H + "  OtroArchivo.zip", "StreamerPro4-4.0.0-beta.1-win-x64.zip"));

    [Fact]
    public void Verify_checks_size_and_hash()
    {
        Assert.Null(UpdateFeed.Verify(10, H, 10, H.ToUpperInvariant()));
        Assert.Null(UpdateFeed.Verify(10, H, -1, H));
        Assert.NotNull(UpdateFeed.Verify(9, H, 10, H));
        Assert.NotNull(UpdateFeed.Verify(10, H, 10, H.Replace('0', '1')));
        Assert.NotNull(UpdateFeed.Verify(10, H, 10, null));
    }

    [Fact]
    public async Task Download_from_a_file_hashes_while_copying()
    {
        using var dir = new TempDir();
        string src = Path.Combine(dir.Path, "origen.zip");
        var data = new byte[3_000_000];
        new Random(4).NextBytes(data);
        File.WriteAllBytes(src, data);
        string expected = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var reports = new List<(long, long)>();
        using var http = new HttpClient();
        var (sha, size) = await UpdateFeed.DownloadAsync(http, new Uri(src).AbsoluteUri, Path.Combine(dir.Path, "baja", "x.zip"), data.Length,
            new SyncProgress(reports), CancellationToken.None);
        Assert.Equal(expected, sha);
        Assert.Equal(data.Length, size);
        Assert.Equal(data, File.ReadAllBytes(Path.Combine(dir.Path, "baja", "x.zip")));
        Assert.Equal((long)data.Length, reports[^1].Item1);
    }

    [Fact]
    public async Task Cancelled_download_leaves_no_file()
    {
        using var dir = new TempDir();
        string src = Path.Combine(dir.Path, "origen.zip");
        File.WriteAllBytes(src, new byte[2_000_000]);
        string dest = Path.Combine(dir.Path, "x.zip");
        using var cts = new CancellationTokenSource();
        using var http = new HttpClient();
        var p = new SyncProgress(new List<(long, long)>(), () => cts.Cancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UpdateFeed.DownloadAsync(http, src, dest, -1, p, cts.Token));
        Assert.False(File.Exists(dest));
    }

    sealed class SyncProgress(List<(long, long)> list, Action? onReport = null) : IProgress<(long Done, long Total)>
    {
        public void Report((long Done, long Total) v) { list.Add(v); onReport?.Invoke(); }
    }
}

public class UpdateSwapTests
{
    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, Encoding.UTF8);
    }

    /// <summary>Una «instalación» vieja con un archivo del usuario al lado y un paquete nuevo en otra carpeta.</summary>
    static (string Install, string Package) Setup(TempDir dir, bool withManifest)
    {
        string install = Path.Combine(dir.Path, "Streamer Pro 4");   // con espacio, como en la PC
        Write(Path.Combine(install, "StreamerPro4.exe"), "viejo exe");
        Write(Path.Combine(install, "StreamerPro4.dll"), "viejo dll");
        Write(Path.Combine(install, "viejo-que-ya-no-va.dll"), "quitado en la nueva");
        Write(Path.Combine(install, "obs", "bin", "64bit", "obs.dll"), "obs viejo");
        Write(Path.Combine(install, "obs", "plugin-quitado.dll"), "se va con obs");
        Write(Path.Combine(install, "mis notas.txt"), "del usuario");          // no es del paquete
        if (withManifest)
            File.WriteAllLines(Path.Combine(install, UpdateSwap.ManifestFile), ["StreamerPro4.exe", "StreamerPro4.dll", "viejo-que-ya-no-va.dll", "obs", UpdateSwap.ManifestFile]);

        string pkg = Path.Combine(dir.Path, "nueva");
        Write(Path.Combine(pkg, "StreamerPro4.exe"), "nuevo exe");
        Write(Path.Combine(pkg, "StreamerPro4.dll"), "nuevo dll");
        Write(Path.Combine(pkg, "nuevo.dll"), "nuevo");
        Write(Path.Combine(pkg, "obs", "bin", "64bit", "obs.dll"), "obs nuevo");
        return (install, pkg);
    }

    static string Read(string p) => File.ReadAllText(p);

    [Fact]
    public void Apply_replaces_package_keeps_user_files_and_backup_then_cleanup()
    {
        using var dir = new TempDir();
        var (install, pkg) = Setup(dir, withManifest: true);
        var log = new List<string>();
        var r = UpdateSwap.Apply(install, pkg, log.Add);
        Assert.True(r.Ok, r.Error);
        Assert.Equal("nuevo exe", Read(Path.Combine(install, "StreamerPro4.exe")));
        Assert.Equal("nuevo", Read(Path.Combine(install, "nuevo.dll")));
        Assert.Equal("obs nuevo", Read(Path.Combine(install, "obs", "bin", "64bit", "obs.dll")));
        Assert.False(File.Exists(Path.Combine(install, "obs", "plugin-quitado.dll")));
        Assert.False(File.Exists(Path.Combine(install, "viejo-que-ya-no-va.dll")));   // estaba en el manifiesto viejo
        Assert.Equal("del usuario", Read(Path.Combine(install, "mis notas.txt")));
        Assert.Equal("viejo exe", Read(Path.Combine(r.BackupDir!, "StreamerPro4.exe")));
        var manifest = File.ReadAllLines(Path.Combine(install, UpdateSwap.ManifestFile));
        Assert.Contains("nuevo.dll", manifest);
        Assert.Contains(UpdateSwap.ManifestFile, manifest);
        Assert.DoesNotContain("mis notas.txt", manifest);

        Assert.True(UpdateSwap.HasBackups(install));
        Assert.Equal(1, UpdateSwap.CleanupBackups(install));
        Assert.False(UpdateSwap.HasBackups(install));
        Assert.Equal("del usuario", Read(Path.Combine(install, "mis notas.txt")));
    }

    [Fact]
    public void Without_old_manifest_only_package_names_move()
    {
        using var dir = new TempDir();
        var (install, pkg) = Setup(dir, withManifest: false);
        var r = UpdateSwap.Apply(install, pkg, _ => { });
        Assert.True(r.Ok, r.Error);
        Assert.Equal("nuevo dll", Read(Path.Combine(install, "StreamerPro4.dll")));
        // Sin manifiesto viejo no se sabe si era del paquete: se deja (mejor un archivo de más que borrar algo del usuario).
        Assert.True(File.Exists(Path.Combine(install, "viejo-que-ya-no-va.dll")));
        Assert.Equal("del usuario", Read(Path.Combine(install, "mis notas.txt")));
    }

    [Fact]
    public void Copy_failure_rolls_back_to_the_old_version()
    {
        using var dir = new TempDir();
        var (install, pkg) = Setup(dir, withManifest: true);
        var before = Snapshot(install);
        int copies = 0;
        var log = new List<string>();
        var r = UpdateSwap.Apply(install, pkg, log.Add, (s, d) =>
        {
            if (++copies == 3) throw new InvalidOperationException("disco lleno (simulado)");
            File.Copy(s, d, true);
        });
        Assert.False(r.Ok);
        Assert.Contains("disco lleno", r.Error);
        Assert.Equal(before, Snapshot(install));
        Assert.False(UpdateSwap.HasBackups(install));
        Assert.Contains(log, l => l.Contains("quedó como estaba"));
    }

    [Fact]
    public void Rollback_after_a_failed_start_restores_old_files()
    {
        using var dir = new TempDir();
        var (install, pkg) = Setup(dir, withManifest: true);
        var before = Snapshot(install);
        var r = UpdateSwap.Apply(install, pkg, _ => { });
        Assert.True(r.Ok);
        Assert.Null(UpdateSwap.RollbackFromBackup(install, r.BackupDir!, r.Installed, _ => { }));
        Assert.Equal(before, Snapshot(install));
        Assert.False(UpdateSwap.HasBackups(install));
    }

    [Fact]
    public void Second_update_while_an_old_backup_is_stuck_uses_a_new_backup_name()
    {
        using var dir = new TempDir();
        var (install, pkg) = Setup(dir, withManifest: true);
        Write(Path.Combine(install, "sp4-anterior.old", "pegado.dll"), "de antes");
        var r = UpdateSwap.Apply(install, pkg, _ => { });
        Assert.True(r.Ok, r.Error);
        Assert.NotEqual(Path.Combine(install, "sp4-anterior.old"), r.BackupDir);
        Assert.Equal(2, UpdateSwap.CleanupBackups(install));
    }

    [Fact]
    public void Package_without_exe_is_refused_and_nothing_moves()
    {
        using var dir = new TempDir();
        var (install, pkg) = Setup(dir, withManifest: true);
        File.Delete(Path.Combine(pkg, "StreamerPro4.exe"));
        var before = Snapshot(install);
        var r = UpdateSwap.Apply(install, pkg, _ => { });
        Assert.False(r.Ok);
        Assert.Equal(before, Snapshot(install));
    }

    [Fact]
    public void Finds_package_root_at_top_or_one_folder_down()
    {
        using var dir = new TempDir();
        string a = Path.Combine(dir.Path, "a");
        Write(Path.Combine(a, "StreamerPro4.exe"), "x");
        Assert.Equal(a, UpdateSwap.FindPackageRoot(a));
        string b = Path.Combine(dir.Path, "b");
        Write(Path.Combine(b, "StreamerPro4", "StreamerPro4.exe"), "x");
        Assert.Equal(Path.Combine(b, "StreamerPro4"), UpdateSwap.FindPackageRoot(b));
        string c = Path.Combine(dir.Path, "c");
        Write(Path.Combine(c, "otra.exe"), "x");
        Assert.Null(UpdateSwap.FindPackageRoot(c));
    }

    [Fact]
    public void Writable_probe()
    {
        using var dir = new TempDir();
        Assert.True(UpdateSwap.IsWritable(dir.Path));
        Assert.Empty(Directory.GetFiles(dir.Path));
        Assert.False(UpdateSwap.IsWritable(Path.Combine(dir.Path, "no-existe")));
    }

    static string Snapshot(string dir) => string.Join("\n",
        Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/') + "=" + File.ReadAllText(f))
            .OrderBy(x => x, StringComparer.Ordinal));
}
