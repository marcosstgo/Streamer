using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>La lista de la fuente «Música»: qué archivos entran, orden, aleatorio, siguiente/anterior y archivos que faltan.</summary>
public class MusicPlaylistTests
{
    static string Touch(string dir, string rel)
    {
        string p = Path.Combine(dir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, new byte[] { 0 });
        return p;
    }

    static List<string> Names(IEnumerable<string> paths) => paths.Select(Path.GetFileName).ToList()!;

    [Fact]
    public void Scan_keeps_only_audio_and_sorts()
    {
        using var dir = new TempDir();
        Touch(dir.Path, "c.flac");
        Touch(dir.Path, "A.MP3");
        Touch(dir.Path, "b.wav");
        Touch(dir.Path, "d.m4a");
        Touch(dir.Path, "e.aac");
        Touch(dir.Path, "f.ogg");
        Touch(dir.Path, "g.opus");
        Touch(dir.Path, "portada.jpg");
        Touch(dir.Path, "letras.txt");
        Touch(dir.Path, "video.mp4");
        Touch(dir.Path, "sub/h.mp3");
        var list = MusicPlaylist.Scan(dir.Path, recursive: false);
        Assert.Equal(new[] { "A.MP3", "b.wav", "c.flac", "d.m4a", "e.aac", "f.ogg", "g.opus" }, Names(list));
    }

    [Fact]
    public void Scan_with_subfolders()
    {
        using var dir = new TempDir();
        Touch(dir.Path, "1.mp3");
        Touch(dir.Path, Path.Combine("rock", "2.mp3"));
        Touch(dir.Path, Path.Combine("rock", "viejo", "3.ogg"));
        Touch(dir.Path, Path.Combine("rock", "nota.txt"));
        Assert.Single(MusicPlaylist.Scan(dir.Path, recursive: false));
        Assert.Equal(new[] { "1.mp3", "2.mp3", "3.ogg" }, Names(MusicPlaylist.Scan(dir.Path, recursive: true)));
    }

    [Fact]
    public void Scan_of_empty_or_missing_folder_is_empty()
    {
        using var dir = new TempDir();
        Touch(dir.Path, "nada.txt");
        Assert.Empty(MusicPlaylist.Scan(dir.Path, true));
        Assert.Empty(MusicPlaylist.Scan(Path.Combine(dir.Path, "no-existe"), true));
        Assert.Empty(MusicPlaylist.Scan("", true));
        var p = new MusicPlaylist(new List<string>(), shuffle: true, repeat: true);
        Assert.True(p.IsEmpty);
        Assert.Null(p.Current);
        Assert.False(p.Next());
        Assert.False(p.Previous());
        Assert.Null(p.SkipToPlayable(_ => true));
    }

    [Fact]
    public void FromConfig_uses_folder_or_loose_files()
    {
        using var dir = new TempDir();
        Touch(dir.Path, "a.mp3");
        Touch(dir.Path, Path.Combine("x", "b.mp3"));
        var folder = new SourceConfig { Kind = SourceKind.Music, Settings = { [MusicKeys.Folder] = dir.Path, [MusicKeys.Recursive] = "true" } };
        Assert.Equal(2, MusicPlaylist.FromConfig(folder).Count);
        var loose = new SourceConfig { Kind = SourceKind.Music, Settings = { [MusicKeys.Files] = "C:\\m\\uno.mp3\nC:\\m\\dos.wav\nC:\\m\\foto.png\n" } };
        Assert.Equal(new[] { "C:\\m\\uno.mp3", "C:\\m\\dos.wav" }, MusicPlaylist.FromConfig(loose));
        Assert.True(new SourceConfig { Kind = SourceKind.Music }.IsAudioOnly);
    }

    static readonly List<string> Five = new() { "a", "b", "c", "d", "e" };

    [Fact]
    public void In_order_next_and_previous_wrap_with_repeat()
    {
        var p = new MusicPlaylist(Five, shuffle: false, repeat: true);
        Assert.Equal("a", p.Current);
        var seen = new List<string>();
        for (int i = 0; i < 7; i++) { Assert.True(p.Next()); seen.Add(p.Current!); }
        Assert.Equal(new[] { "b", "c", "d", "e", "a", "b", "c" }, seen);
        p = new MusicPlaylist(Five, false, true);
        Assert.True(p.Previous());
        Assert.Equal("e", p.Current);
    }

    [Fact]
    public void In_order_without_repeat_stops_at_the_ends()
    {
        var p = new MusicPlaylist(Five, shuffle: false, repeat: false, start: 3);
        Assert.Equal("d", p.Current);
        Assert.True(p.Next());
        Assert.Equal("e", p.Current);
        Assert.False(p.Next());
        Assert.Equal("e", p.Current);
        p = new MusicPlaylist(Five, false, false);
        Assert.False(p.Previous());
        Assert.Equal("a", p.Current);
    }

    [Fact]
    public void Resumes_from_saved_track()
    {
        var p = new MusicPlaylist(Five, shuffle: false, repeat: true, start: 2);
        Assert.Equal("c", p.Current);
        Assert.Equal(2, p.CurrentIndex);
        // Índice guardado fuera de rango (la carpeta se achicó): se ajusta.
        Assert.Equal("e", new MusicPlaylist(Five, false, true, start: 99).Current);
        // Aleatorio: la guardada suena primero.
        Assert.Equal("d", new MusicPlaylist(Five, true, true, start: 3, random: new Random(1)).Current);
    }

    [Fact]
    public void Shuffle_plays_all_before_repeating_and_does_not_repeat_across_rounds()
    {
        var files = Enumerable.Range(0, 20).Select(i => $"cancion{i}.mp3").ToList();
        for (int seed = 0; seed < 50; seed++)
        {
            var p = new MusicPlaylist(files, shuffle: true, repeat: true, random: new Random(seed));
            var round = new List<string> { p.Current! };
            for (int i = 1; i < files.Count; i++) { Assert.True(p.Next()); round.Add(p.Current!); }
            Assert.Equal(files.Count, round.Distinct().Count());
            string last = p.Current!;
            Assert.True(p.Next()); // otra vuelta, barajada otra vez
            Assert.NotEqual(last, p.Current);
            var round2 = new List<string> { p.Current! };
            for (int i = 1; i < files.Count; i++) { p.Next(); round2.Add(p.Current!); }
            Assert.Equal(files.Count, round2.Distinct().Count());
        }
    }

    [Fact]
    public void Shuffle_is_not_just_the_folder_order()
    {
        var files = Enumerable.Range(0, 20).Select(i => $"{i}").ToList();
        var p = new MusicPlaylist(files, shuffle: true, repeat: false, random: new Random(7));
        var order = new List<string> { p.Current! };
        while (p.Next()) order.Add(p.Current!);
        Assert.Equal(20, order.Count);
        Assert.NotEqual(files, order);
        Assert.Equal(files.OrderBy(x => x), order.OrderBy(x => x));
    }

    [Fact]
    public void Fresh_shuffle_does_not_always_start_on_the_first_file()
    {
        var firsts = Enumerable.Range(0, 30).Select(seed => new MusicPlaylist(Five, true, true, random: new Random(seed)).Current).Distinct().Count();
        Assert.True(firsts > 1);
        Assert.Equal("a", new MusicPlaylist(Five, false, true).Current);
    }

    [Fact]
    public void Shuffle_previous_goes_back_through_what_played()
    {
        var p = new MusicPlaylist(Five, shuffle: true, repeat: true, random: new Random(3));
        var a = p.Current; p.Next(); var b = p.Current; p.Next();
        p.Previous(); Assert.Equal(b, p.Current);
        p.Previous(); Assert.Equal(a, p.Current);
    }

    [Fact]
    public void Skips_missing_files()
    {
        var missing = new HashSet<string> { "a", "c", "d" };
        var p = new MusicPlaylist(Five, shuffle: false, repeat: true);
        var skipped = new List<string>();
        Assert.Equal("b", p.SkipToPlayable(f => !missing.Contains(f), skipped));
        Assert.Equal(new[] { "a" }, skipped);
        p.Next();
        skipped.Clear();
        Assert.Equal("e", p.SkipToPlayable(f => !missing.Contains(f), skipped));
        Assert.Equal(new[] { "c", "d" }, skipped);
        // Hacia atrás también.
        skipped.Clear();
        p.Previous();
        Assert.Equal("b", p.SkipToPlayable(f => !missing.Contains(f), skipped, forward: false));
        Assert.Equal(new[] { "d", "c" }, skipped);
    }

    [Fact]
    public void All_missing_gives_null_instead_of_looping_forever()
    {
        var skipped = new List<string>();
        Assert.Null(new MusicPlaylist(Five, false, true).SkipToPlayable(_ => false, skipped));
        Assert.Equal(5, skipped.Count);
        skipped.Clear();
        Assert.Null(new MusicPlaylist(Five, true, true, random: new Random(2)).SkipToPlayable(_ => false, skipped));
        Assert.Equal(5, skipped.Distinct().Count());
        // Sin repetir: las que faltan al final terminan la lista.
        var p = new MusicPlaylist(Five, false, false, start: 3);
        Assert.Null(p.SkipToPlayable(f => f is "a" or "b"));
    }

    [Fact]
    public void Title_is_file_name_without_extension()
    {
        Assert.Equal("Mi canción", MusicPlaylist.TitleOf(Path.Combine("x", "Mi canción.mp3")));
        Assert.True(MusicPlaylist.IsAudioFile("X.OPUS"));
        Assert.False(MusicPlaylist.IsAudioFile("x.mp4"));
    }
}
