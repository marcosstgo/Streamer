using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Una clave por plataforma (beta 4): la clave de Corillo nunca se manda a Twitch.</summary>
public class PlatformKeyTests
{
    [Fact]
    public void Old_single_key_moves_to_the_platform_that_was_selected()
    {
        // ajustes.json de la beta 3: sin Platform ni ProtectedKeys, servidor de Corillo.
        var s = new AppSettings { ServerUrl = AppSettings.CorilloServer, Channel = "marcos", ProtectedKey = "CIFRADA-CORILLO" }.Normalize();
        Assert.Equal(Platforms.Corillo, s.Platform);
        Assert.Equal("CIFRADA-CORILLO", s.GetProtectedKey(Platforms.Corillo));
        Assert.True(s.HasKey(Platforms.Corillo));
        Assert.False(s.HasKey(Platforms.Twitch));
        Assert.Equal("", s.GetProtectedKey(Platforms.Twitch));
    }

    [Fact]
    public void Old_key_with_twitch_selected_belongs_to_twitch()
    {
        var s = new AppSettings { Platform = Platforms.Twitch, ServerUrl = "rtmp://live.twitch.tv/app", ProtectedKey = "CIFRADA-TWITCH" }.Normalize();
        Assert.Equal("CIFRADA-TWITCH", s.GetProtectedKey(Platforms.Twitch));
        Assert.False(s.HasKey(Platforms.Corillo));
    }

    [Fact]
    public void Old_key_with_custom_server_belongs_to_custom()
    {
        var s = new AppSettings { ServerUrl = "rtmp://otro.ejemplo/app", ProtectedKey = "X1" }.Normalize();
        Assert.Equal(Platforms.Custom, s.Platform);
        Assert.Equal("X1", s.GetProtectedKey(Platforms.Custom));
    }

    [Fact]
    public void Switching_platform_without_a_key_gives_no_key()
    {
        var s = new AppSettings { ProtectedKey = "CIFRADA-CORILLO" }.Normalize();
        s.Platform = Platforms.Twitch;
        s.Normalize();
        // Twitch no tiene clave: no se usa la de Corillo.
        Assert.Equal("", s.GetProtectedKey(s.Platform));
        Assert.Equal("", s.ProtectedKey);
        // La de Corillo sigue guardada para cuando se vuelva.
        Assert.Equal("CIFRADA-CORILLO", s.GetProtectedKey(Platforms.Corillo));
        s.Platform = Platforms.Corillo;
        s.Normalize();
        Assert.Equal("CIFRADA-CORILLO", s.ProtectedKey);
    }

    [Fact]
    public void Each_platform_keeps_its_own_key()
    {
        var s = new AppSettings { Platform = Platforms.Corillo }.Normalize();
        s.SetProtectedKey(Platforms.Corillo, "C");
        s.SetProtectedKey(Platforms.Twitch, "T");
        s.SetProtectedKey(Platforms.YouTube, "Y");
        Assert.Equal("C", s.GetProtectedKey(Platforms.Corillo));
        Assert.Equal("T", s.GetProtectedKey(Platforms.Twitch));
        Assert.Equal("Y", s.GetProtectedKey(Platforms.YouTube));
        Assert.Equal("", s.GetProtectedKey(Platforms.Kick));
        Assert.Equal("", s.GetProtectedKey(null));
        Assert.Equal("C", s.ProtectedKey); // copia de la escogida, para versiones viejas
        s.SetProtectedKey(Platforms.Twitch, "");
        Assert.False(s.HasKey(Platforms.Twitch));
        Assert.True(s.HasKey(Platforms.YouTube));
    }

    [Fact]
    public void Removed_key_does_not_come_back_from_the_legacy_field()
    {
        var s = new AppSettings { ProtectedKey = "C" }.Normalize();
        s.SetProtectedKey(Platforms.Corillo, "");
        s.Normalize();
        Assert.False(s.HasKey(Platforms.Corillo));
    }

    [Fact]
    public void Keys_survive_save_and_load()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var s = new AppSettings { Platform = Platforms.Twitch }.Normalize();
        s.SetProtectedKey(Platforms.Corillo, "C");
        s.SetProtectedKey(Platforms.Twitch, "T");
        store.SaveSettings(s);
        var back = new ConfigStore(dir.Path).LoadSettings();
        Assert.Equal(Platforms.Twitch, back.Platform);
        Assert.Equal("T", back.GetProtectedKey(Platforms.Twitch));
        Assert.Equal("C", back.GetProtectedKey(Platforms.Corillo));
        Assert.Equal("T", back.ProtectedKey);
    }

    [Fact]
    public void Old_json_file_is_migrated_on_load()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        File.WriteAllText(store.SettingsPath, """
            { "ServerUrl": "rtmp://media.corillo.live/live", "Channel": "marcos", "ProtectedKey": "VIEJA", "Width": 1920, "Height": 1080 }
            """);
        var s = store.LoadSettings();
        Assert.Equal(Platforms.Corillo, s.Platform);
        Assert.Equal("VIEJA", s.GetProtectedKey(Platforms.Corillo));
        Assert.False(s.HasKey(Platforms.Twitch));
        Assert.False(s.HasKey(Platforms.Kick));
    }
}
