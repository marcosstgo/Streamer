using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class CameraSharingTests
{
    static SourceConfig Cam(string name, string device = "cam", params (string K, string V)[] s)
    {
        var c = new SourceConfig { Kind = SourceKind.Camera, Name = name, Settings = { ["video_device_id"] = device } };
        foreach (var (k, v) in s) c.Settings[k] = v;
        return c;
    }

    static SceneCollection Scenes(string current, params SourceConfig[] one)
    {
        var c = new SceneCollection { CurrentScene = current };
        c.Scenes.Clear();
        for (int i = 0; i < one.Length; i++) c.Scenes.Add(new SceneConfig { Name = "E" + i, Sources = { one[i] } });
        return c;
    }

    [Fact]
    public void SoloSeCompartenCamarasConAparatoYSinSuAudio()
    {
        Assert.Equal("cam", CameraSharing.DeviceOf(Cam("a")));
        Assert.Null(CameraSharing.DeviceOf(Cam("a", "")));
        Assert.Null(CameraSharing.DeviceOf(Cam("a", "cam", (CameraKeys.UseAudio, "true"))));
        Assert.Null(CameraSharing.DeviceOf(new SourceConfig { Kind = SourceKind.Media, Settings = { ["video_device_id"] = "cam" } }));
    }

    [Fact]
    public void AlAbrirGanaLaQueTieneResolucionAunqueNoSeaLaEscenaActual()
    {
        var auto = Cam("auto");
        var set = Cam("puesta", "cam", (CameraKeys.Resolution, "1920x1080"), (CameraKeys.Fps, "30"));
        auto.Style = SourceStyle.Preset(SourceStyle.PresetCircle);
        var changed = CameraSharing.Harmonize(Scenes("E0", auto, set));
        Assert.Equal(new[] { auto }, changed);
        Assert.Equal("1920x1080", auto.Settings[CameraKeys.Resolution]);
        Assert.Equal("30", auto.Settings[CameraKeys.Fps]);
        Assert.NotNull(auto.Style); // lo de la escena no se toca
        Assert.Empty(CameraSharing.Harmonize(Scenes("E0", auto, set))); // la segunda vez no hay nada que cambiar
    }

    [Fact]
    public void EntreDosConResolucionGanaLaDeLaEscenaActual()
    {
        var a = Cam("a", "cam", (CameraKeys.Resolution, "1280x720"), (CameraKeys.Format, "mjpeg"));
        var b = Cam("b", "cam", (CameraKeys.Resolution, "1920x1080"));
        CameraSharing.Harmonize(Scenes("E1", a, b));
        Assert.Equal("1920x1080", a.Settings[CameraKeys.Resolution]);
        Assert.False(a.Settings.ContainsKey(CameraKeys.Format));
    }

    [Fact]
    public void MantenerActivaQuedaSiAlgunaLaTenia()
    {
        var a = Cam("a", "cam", (CameraKeys.Resolution, "1920x1080"));
        var b = Cam("b", "cam", (CameraKeys.KeepActive, "true"));
        CameraSharing.Harmonize(Scenes("E0", a, b));
        Assert.True(CameraKeys.Flag(a, CameraKeys.KeepActive));
        Assert.True(CameraKeys.Flag(b, CameraKeys.KeepActive));
        Assert.Equal("1920x1080", b.Settings[CameraKeys.Resolution]);
    }

    [Fact]
    public void OtroAparatoYLaQueLlevaAudioNoSeTocan()
    {
        var a = Cam("a", "cam", (CameraKeys.Resolution, "1920x1080"));
        var other = Cam("otra", "cam2");
        var audio = Cam("audio", "cam", (CameraKeys.UseAudio, "true"));
        Assert.Empty(CameraSharing.Harmonize(Scenes("E0", a, other, audio)));
        Assert.False(other.Settings.ContainsKey(CameraKeys.Resolution));
        Assert.False(audio.Settings.ContainsKey(CameraKeys.Resolution));
    }

    [Fact]
    public void UnaNuevaEnAutomaticoTomaLoQueHabiaYConResolucionLaCambiaEnTodas()
    {
        var a = Cam("a", "cam", (CameraKeys.Resolution, "1920x1080"), (CameraKeys.Fps, "60"));
        var auto = Cam("auto");
        Assert.Empty(CameraSharing.Join(Scenes("E0", a, auto), auto));
        Assert.Equal("60", auto.Settings[CameraKeys.Fps]);
        var set = Cam("nueva", "cam", (CameraKeys.Resolution, "1280x720"));
        Assert.Equal(new[] { a }, CameraSharing.Join(Scenes("E0", a, set), set));
        Assert.Equal("1280x720", a.Settings[CameraKeys.Resolution]);
        Assert.False(a.Settings.ContainsKey(CameraKeys.Fps));
    }
}
