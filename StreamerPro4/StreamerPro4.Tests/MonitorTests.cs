using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>«Escuchar» 🎧: apagado de fábrica, se guarda por fuente y el aparato en ajustes.json.</summary>
public class MonitorTests
{
    [Fact]
    public void Off_by_default_and_old_files_load_off()
    {
        Assert.False(new SourceConfig().Monitor);
        Assert.False(AudioDefaults.ApplyFactory(new SourceConfig { Kind = SourceKind.Media }).Monitor);
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.ScenesPath, """
        { "Scenes": [ { "Name": "Juego", "Sources": [ { "Id": "v1", "Kind": "Media", "Name": "Recap", "Settings": {} } ] } ],
          "CurrentScene": "Juego", "Audio": [ { "Id": "a1", "Kind": "AudioOutput", "Name": "Escritorio", "Settings": {} } ] }
        """);
        var c = store.LoadScenes()!;
        Assert.False(c.Scenes[0].Sources[0].Monitor);
        Assert.False(c.Audio[0].Monitor);
        File.WriteAllText(store.SettingsPath, """{ "ServerUrl": "rtmp://media.corillo.live/live" }""");
        var s = store.LoadSettings();
        Assert.Equal(AudioMonitoring.DefaultId, s.MonitorDeviceId);
        Assert.False(s.MonitorHintShown);
    }

    [Fact]
    public void Monitor_and_device_survive_reopen()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var c = new SceneCollection();
        c.Scenes.Add(new SceneConfig { Name = "Juego", Sources = { new SourceConfig { Id = "v1", Kind = SourceKind.Media, Name = "Recap", Monitor = true } } });
        c.Audio.Add(new SourceConfig { Id = "m1", Kind = SourceKind.Music, Name = "Música" });
        store.SaveScenes(c);
        var back = store.LoadScenes()!;
        Assert.True(back.Scenes[0].Sources[0].Monitor);
        Assert.False(back.Audio[0].Monitor);

        var s = new AppSettings { MonitorDeviceId = "{0.0.0.00000000}.{abc}", MonitorDeviceName = "SteelSeries Sonar - Media", MonitorHintShown = true };
        store.SaveSettings(s);
        var s2 = store.LoadSettings();
        Assert.Equal("{0.0.0.00000000}.{abc}", s2.MonitorDeviceId);
        Assert.Equal("SteelSeries Sonar - Media", s2.MonitorDeviceName);
        Assert.True(s2.MonitorHintShown);
    }

    [Fact]
    public void Device_list_puts_windows_default_first_and_keeps_full_names()
    {
        var found = new[] { ("SteelSeries Sonar - Media", "id-media"), ("SteelSeries Sonar - Gaming", "id-gaming"), ("Default", "default"), ("SteelSeries Sonar - Media", "id-media") };
        var list = AudioMonitoring.DeviceList(found, "Predeterminado de Windows");
        Assert.Equal(new[] { "Predeterminado de Windows", "SteelSeries Sonar - Media", "SteelSeries Sonar - Gaming" }, list.Select(d => d.Name));
        Assert.Equal("default", list[0].Id);
        // Sin aparatos (runner del CI): solo el predeterminado.
        Assert.Single(AudioMonitoring.DeviceList(Array.Empty<(string, string)>(), "Predeterminado de Windows"));
        // El guardado desconectado sigue en la lista con su nombre.
        var off = AudioMonitoring.DeviceList(Array.Empty<(string, string)>(), "Predeterminado", "id-aux", "SteelSeries Sonar - Aux");
        Assert.Equal(("SteelSeries Sonar - Aux", "id-aux"), off[1]);
    }

    [Theory]
    [InlineData(SourceKind.Media, true, false)]
    [InlineData(SourceKind.Music, true, false)]
    [InlineData(SourceKind.AudioOutput, false, true)]
    [InlineData(SourceKind.AudioInput, false, false)]
    public void Hint_and_echo_by_kind(SourceKind k, bool hint, bool echo)
    {
        Assert.Equal(hint, AudioMonitoring.SuggestFor(k));
        Assert.Equal(echo, AudioMonitoring.EchoRisk(k));
    }
}
