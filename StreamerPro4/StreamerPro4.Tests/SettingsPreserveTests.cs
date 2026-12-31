using System.Reflection;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>
/// Guardar Ajustes no borra lo que se cambia fuera de Ajustes (revisión de Copilot, PR #3: se perdían los colores de borde
/// recientes). Cada ajuste tiene que estar clasificado: o lo arma la ventana Ajustes, o se conserva.
/// </summary>
public class SettingsPreserveTests
{
    static IEnumerable<PropertyInfo> Persisted() =>
        typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>() == null);

    [Fact]
    public void Every_setting_is_owned_by_Ajustes_or_kept()
    {
        var known = AppSettings.OwnedBySettingsWindow.Concat(AppSettings.KeptOutsideSettings).ToHashSet();
        var missing = Persisted().Select(p => p.Name).Where(n => !known.Contains(n)).ToList();
        Assert.True(missing.Count == 0, "Ajustes sin clasificar (agregarlos a OwnedBySettingsWindow o KeptOutsideSettings): " + string.Join(", ", missing));
        Assert.Empty(AppSettings.OwnedBySettingsWindow.Intersect(AppSettings.KeptOutsideSettings));
    }

    [Fact]
    public void Saving_Ajustes_keeps_everything_set_outside_it()
    {
        var current = new AppSettings
        {
            PreviewEnabled = false,
            Format = OutputFormats.Vertical,
            MonitorHintShown = true,
            LutFolder = @"C:\LUTs",
            LutFavorites = new() { "incluido:slog3", @"C:\LUTs\mio.cube" },
            LastLut = "incluido:slog3",
            RecentBorderColors = new() { "#FF0000", "#00FF00", "#0000FF" },
            Window = new WindowBounds { X = 1920, Y = 0, Width = 1080, Height = 1880, Maximized = true },
            ConnectionTestedOn = "2026-12-20", ConnectionHintDay = "2026-12-19",
            LastClipCanvas = Recording.Vertical,
            ReportUrl = "https://informes.ejemplo.com/sp4",
            Ads = new() { Auto = true, Items = { new() { Id = "uno", Name = "Mi estudio" } } },
        };
        // Lo que arma SettingsWindow: un AppSettings nuevo con solo sus campos.
        var updated = new AppSettings { Platform = "twitch", Width = 1280, Height = 720 }.KeepOutsideSettingsFrom(current).Normalize();

        foreach (var name in AppSettings.KeptOutsideSettings)
        {
            var p = typeof(AppSettings).GetProperty(name)!;
            object? a = p.GetValue(current), b = p.GetValue(updated);
            if (a is List<string> la) { Assert.Equal(la, (List<string>)b!); Assert.NotSame(la, b); }
            else Assert.Equal(a, b);
        }
        Assert.Equal(new[] { "#FF0000", "#00FF00", "#0000FF" }, updated.RecentBorderColors);
        // Y lo de Ajustes sí cambia.
        Assert.Equal("twitch", updated.Platform);
        Assert.Equal(1280, updated.Width);
    }

    [Fact]
    public void Kept_values_differ_from_defaults_in_the_test()
    {
        // Si un ajuste nuevo se agrega a KeptOutsideSettings, la prueba de arriba tiene que darle un valor no de fábrica.
        var d = new AppSettings();
        var current = new AppSettings
        {
            PreviewEnabled = false, Format = OutputFormats.Vertical, MonitorHintShown = true, LutFolder = "x",
            LutFavorites = new() { "a" }, LastLut = "a", RecentBorderColors = new() { "#123456" },
            Window = new WindowBounds { Width = 1080, Height = 1920 },
            ConnectionTestedOn = "2026-12-20", ConnectionHintDay = "2026-12-19",
            LastClipCanvas = Recording.Vertical,
            ReportUrl = "https://informes.ejemplo.com/sp4",
            Ads = new() { Auto = true, Items = { new() { Id = "uno", Name = "Mi estudio" } } },
        };
        foreach (var name in AppSettings.KeptOutsideSettings)
        {
            var p = typeof(AppSettings).GetProperty(name)!;
            object? a = p.GetValue(current), b = p.GetValue(d);
            bool same = a is List<string> la && b is List<string> lb ? la.SequenceEqual(lb) : Equals(a, b);
            Assert.False(same, $"{name}: la prueba no lo cubre con un valor distinto del de fábrica");
        }
    }
}
