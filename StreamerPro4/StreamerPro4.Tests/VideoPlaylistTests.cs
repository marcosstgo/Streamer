using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Lista de videos: «Video o archivo» con una carpeta.</summary>
public class VideoPlaylistTests
{
    [Fact]
    public void Folder_lists_only_videos_by_name()
    {
        using var dir = new TempDir();
        foreach (var f in new[] { "03 Azul.mp4", "01 Rojo.MP4", "02 Verde.mkv", "notas.txt", "cancion.mp3" })
            File.WriteAllText(Path.Combine(dir.Path, f), "x");
        var cfg = new SourceConfig { Kind = SourceKind.Media, Settings = { [VideoKeys.Playlist] = "true", [MusicKeys.Folder] = dir.Path } };
        var files = MusicPlaylist.FromConfig(cfg).Select(Path.GetFileName).ToList();
        Assert.Equal(new[] { "01 Rojo.MP4", "02 Verde.mkv", "03 Azul.mp4" }, files);
        Assert.True(VideoKeys.IsPlaylist(cfg));
        // La música de la misma carpeta sigue viendo solo audio.
        var music = new SourceConfig { Kind = SourceKind.Music, Settings = { [MusicKeys.Folder] = dir.Path } };
        Assert.Equal(new[] { "cancion.mp3" }, MusicPlaylist.FromConfig(music).Select(Path.GetFileName));
    }

    [Fact]
    public void Single_file_video_is_not_a_playlist_and_gap_defaults_to_none()
    {
        var one = new SourceConfig { Kind = SourceKind.Media, Settings = { ["local_file"] = "C:/v.mp4" } };
        Assert.False(VideoKeys.IsPlaylist(one));
        Assert.Equal(0, VideoKeys.Gap(one));
        one.Settings[VideoKeys.GapMs] = "1000";
        Assert.Equal(1000, VideoKeys.Gap(one));
        one.Settings[VideoKeys.GapMs] = "99999";
        Assert.Equal(5000, VideoKeys.Gap(one));
        Assert.False(VideoKeys.IsPlaylist(new SourceConfig { Kind = SourceKind.Music, Settings = { [VideoKeys.Playlist] = "true" } }));
    }

    [Fact]
    public void Wraps_both_ways_with_repeat_and_resumes_from_saved_index()
    {
        var files = new[] { "a.mp4", "b.mp4", "c.mp4" };
        var p = new MusicPlaylist(files, shuffle: false, repeat: true, start: 1);
        Assert.Equal(1, p.CurrentIndex);
        Assert.True(p.Next()); Assert.Equal(2, p.CurrentIndex);
        Assert.True(p.Next()); Assert.Equal(0, p.CurrentIndex);
        Assert.True(p.Previous()); Assert.Equal(2, p.CurrentIndex);
    }

    [Fact]
    public void Playlist_settings_survive_save_and_load()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var c = new SceneCollection();
        c.Scenes.Add(new SceneConfig { Name = "Recaps", Sources = { new SourceConfig { Id = "l1", Kind = SourceKind.Media, Name = "Recaps",
            Settings = { [VideoKeys.Playlist] = "true", [MusicKeys.Folder] = "D:/Recaps", [MusicKeys.Shuffle] = "true", [MusicKeys.Repeat] = "true",
                         [VideoKeys.GapMs] = "1000", [MusicKeys.Track] = "2", [MusicKeys.PlayOnLive] = "true" } } } });
        store.SaveScenes(c);
        var s = store.LoadScenes()!.Scenes[0].Sources[0];
        Assert.True(VideoKeys.IsPlaylist(s));
        Assert.Equal("D:/Recaps", s.Settings[MusicKeys.Folder]);
        Assert.Equal("2", s.Settings[MusicKeys.Track]);
        Assert.Equal(1000, VideoKeys.Gap(s));
        Assert.Equal("true", s.Settings[MusicKeys.PlayOnLive]);
    }
}
