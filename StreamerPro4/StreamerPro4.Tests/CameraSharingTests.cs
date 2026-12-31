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

    [Fact]
    public void Un_juego_se_comparte_por_su_ventana()
    {
        static SourceConfig Game(string w, string? cursor = null)
        {
            var c = new SourceConfig { Kind = SourceKind.Game, Name = "Juego", Settings = { ["window"] = w } };
            if (cursor != null) c.Settings["cursor"] = cursor;
            return c;
        }
        Assert.Equal(CameraSharing.KeyOf(Game("a:b:bf6.exe")), CameraSharing.KeyOf(Game("a:b:bf6.exe", "false")));
        Assert.NotEqual(CameraSharing.KeyOf(Game("a:b:bf6.exe")), CameraSharing.KeyOf(Game("a:b:cod.exe")));
        Assert.NotEqual(CameraSharing.KeyOf(Game("a:b:bf6.exe")), CameraSharing.KeyOf(Game("a:b:bf6.exe", "true")));
        Assert.Null(CameraSharing.DeviceOf(Game("a:b:bf6.exe"))); // los ajustes de cámara no le aplican
        Assert.Null(CameraSharing.KeyOf(new SourceConfig { Kind = SourceKind.Window, Settings = { ["window"] = "a:b:bf6.exe" } }));
    }

    [Theory]
    [InlineData(true, false, false, false, null, true)]  // se ve
    [InlineData(false, false, true, false, 5.0, true)]   // acaba de salir de su escena
    [InlineData(false, false, true, false, 61.0, false)] // ya pasó el minuto
    [InlineData(false, false, true, false, null, false)] // sin transmitir no se prende antes de usarla
    [InlineData(false, false, true, true, null, false)]  // nunca vista: la cuenta la empieza la app al salir al aire
    [InlineData(false, false, true, true, 299.0, true)]
    [InlineData(false, false, true, true, 301.0, false)] // al aire también se cansa de esperar
    [InlineData(false, true, true, false, 1.0, false)]   // la apagaron con el ojo
    [InlineData(false, true, false, true, 1.0, false)]   // apagada en todas
    public void Cuando_se_mantiene_prendida(bool here, bool hidden, bool elsewhere, bool onAir, double? since, bool on) =>
        Assert.Equal(on, CameraSharing.KeepWarm(here, hidden, elsewhere, onAir, since));

    [Fact]
    public void Se_sabe_si_la_camara_ya_sale_en_otras_escenas()
    {
        var a = Cam("a", "cam", (CameraKeys.Resolution, "1920x1080"), (CameraKeys.Fps, "60"));
        var b = Cam("b", "cam", (CameraKeys.Resolution, "1920x1080"), (CameraKeys.Fps, "60"));
        var c = Scenes("E0", a, b, Cam("otra", "otra"));
        Assert.Equal(2, CameraSharing.UsedBy(c, "cam")!.Scenes);
        Assert.Equal(1, CameraSharing.UsedBy(c, "cam", a)!.Scenes);
        Assert.Equal("1920x1080", CameraSharing.UsedBy(c, "cam", a)!.Settings[CameraKeys.Resolution]);
        Assert.Null(CameraSharing.UsedBy(c, "nueva"));
        Assert.Null(CameraSharing.UsedBy(c, "otra", c.Scenes[2].Sources[0]));
    }

    [Theory]
    [InlineData("1920x1080", "60", "", "", false, false)]
    [InlineData("1920x1080", "59.94", "", "", false, false)]  // 60 guardado = 59.94 del aparato
    [InlineData("3840x2160", "30", "", "", true, true)]       // el caso de Marcos
    [InlineData("1920x1080", "30", "", "", true, true)]
    [InlineData("1920x1080", "60", "nv12", "", true, true)]
    [InlineData("", "", "", "", true, false)]                 // automático: la que ya compartía cambia; la nueva toma lo que hay
    [InlineData("3840x2160", "30", "", "true", false, false)] // con su audio va sola
    public void Avisa_antes_de_cambiarle_la_camara_a_las_otras(string res, string fps, string format, string audio, bool sharing, bool joining)
    {
        var used = new CameraSharing.InUse(new Dictionary<string, string> { [CameraKeys.Resolution] = "1920x1080", [CameraKeys.Fps] = "60", [CameraKeys.KeepActive] = "true" }, 3);
        var d = new Dictionary<string, string> { [CameraKeys.Resolution] = res, [CameraKeys.Fps] = fps, [CameraKeys.Format] = format, [CameraKeys.UseAudio] = audio };
        Assert.Equal(sharing, CameraSharing.ChangesOthers(used, d, joining: false));
        Assert.Equal(joining, CameraSharing.ChangesOthers(used, d, joining: true));
    }
}
