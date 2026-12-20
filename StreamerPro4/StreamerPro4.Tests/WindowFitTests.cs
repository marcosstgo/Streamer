using System.Text.Json;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Dónde abre la ventana: el mismo monitor (también uno de lado), y la principal si ese monitor ya no está.</summary>
public class WindowFitTests
{
    // Principal 2560×1440 (barra de tareas abajo, 48 px) y, a la derecha, un monitor de lado de 1080×1920.
    static readonly PixelRect Main = new(0, 0, 2560, 1392);
    static readonly PixelRect Portrait = new(2560, 0, 1080, 1872);
    static readonly PixelRect[] Two = { Main, Portrait };

    [Fact]
    public void Portrait_monitor_keeps_the_window_where_it_was()
    {
        var saved = new WindowBounds { X = 2560, Y = 0, Width = 1080, Height = 1872 };
        Assert.Equal(new PixelRect(2560, 0, 1080, 1872), WindowFit.Fit(saved, Two, 0));
    }

    [Fact]
    public void Window_a_bit_off_the_edge_is_pulled_in_on_the_same_monitor()
    {
        // Un poco más ancha que el monitor de lado y saliéndose por la derecha: se queda en él, del ancho del monitor.
        var saved = new WindowBounds { X = 2700, Y = 100, Width = 1200, Height = 1700 };
        Assert.Equal(new PixelRect(2560, 100, 1080, 1700), WindowFit.Fit(saved, Two, 0));
    }

    [Fact]
    public void Missing_monitor_falls_back_to_the_primary_centered()
    {
        // Se desconectó el monitor de lado: la ventana iría a parar fuera de toda pantalla.
        var saved = new WindowBounds { X = 2560, Y = 0, Width = 1080, Height = 1872 };
        var r = WindowFit.Fit(saved, new[] { Main }, 0);
        Assert.Equal(new PixelRect((2560 - 1080) / 2, 0, 1080, 1392), r);
    }

    [Fact]
    public void A_sliver_on_a_monitor_is_not_enough_to_stay_there()
    {
        // Solo 40 px de la ventana tocan la principal (el resto estaba en un monitor que ya no está).
        var saved = new WindowBounds { X = 2520, Y = 200, Width = 1080, Height = 1200 };
        var r = WindowFit.Fit(saved, new[] { Main }, 0);
        Assert.Equal((2560 - 1080) / 2, r.X);
        Assert.Equal(1080, r.Width);
    }

    [Fact]
    public void Monitor_to_the_left_with_negative_coordinates()
    {
        var left = new PixelRect(-1080, -300, 1080, 1872);
        var saved = new WindowBounds { X = -1080, Y = -300, Width = 1080, Height = 1872, Maximized = true };
        Assert.Equal(new PixelRect(-1080, -300, 1080, 1872), WindowFit.Fit(saved, new[] { Main, left }, 0));
    }

    [Fact]
    public void Primary_is_used_when_saved_size_is_empty_and_minimum_is_kept()
    {
        var r = WindowFit.Fit(new WindowBounds { X = 10, Y = 10, Width = 0, Height = 0 }, Two, 1, 680, 640);
        Assert.Equal(Portrait, r);
        // Guardada más chica que el mínimo de la ventana: abre con el mínimo.
        var small = WindowFit.Fit(new WindowBounds { X = 100, Y = 100, Width = 300, Height = 200 }, Two, 0, 680, 640);
        Assert.Equal(new PixelRect(100, 100, 680, 640), small);
    }

    [Fact]
    public void Saved_in_ajustes_json_and_read_back()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var s = new AppSettings { Window = new WindowBounds { X = 2560, Y = 0, Width = 1080, Height = 1872, Maximized = true } };
        store.SaveSettings(s);
        var back = store.LoadSettings();
        Assert.Equal(s.Window, back.Window);
        Assert.Contains("\"Window\"", File.ReadAllText(store.SettingsPath));
        // Ajustes viejos (sin «Window»): nada guardado, abre como siempre.
        File.WriteAllText(store.SettingsPath, JsonSerializer.Serialize(new { Language = "es" }));
        Assert.Null(store.LoadSettings().Window);
    }
}
