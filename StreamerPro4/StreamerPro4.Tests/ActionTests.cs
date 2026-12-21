using System.Text.Json.Nodes;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Más acciones del Stream Deck: pausa (y los marcadores en pausa), teclas, comandos, fuentes y estado.</summary>
public class ActionTests
{
    sealed class Clock { public long Ms; public long Now() => Ms; }

    [Fact]
    public void Paused_time_does_not_count_for_recording_markers()
    {
        var c = new Clock();
        var b = new MarkerBook(c.Now, 1000);
        b.RecordingStarted("h.mp4", false);
        c.Ms = 10_000;
        b.RecordingPaused("h.mp4", true);
        c.Ms = 25_000; // 15 s en pausa: un marcador aquí queda donde se pausó
        Assert.Equal(TimeSpan.FromSeconds(10), b.Mark()!.Entries[0].At);
        b.RecordingPaused("h.mp4", true); // repetido: no cambia nada
        c.Ms = 30_000;
        b.RecordingPaused("h.mp4", false);
        c.Ms = 32_000;
        Assert.Equal(TimeSpan.FromSeconds(12), b.Mark()!.Entries[0].At);
        b.RecordingPaused("h.mp4", false); // reanudar sin pausa: nada
        c.Ms = 33_000;
        Assert.Equal(TimeSpan.FromSeconds(13), b.Mark()!.Entries[0].At);
    }

    [Fact]
    public void Pause_only_touches_that_recording_and_not_the_stream()
    {
        var c = new Clock();
        var b = new MarkerBook(c.Now, 1000);
        b.StreamStarted("t.txt");
        c.Ms = 1_000; b.Mark(); // el archivo de la transmisión ya empezó: sigue recibiendo
        b.RecordingStarted("h.mp4", false);
        b.RecordingStarted("v.mp4", true);
        c.Ms = 5_000;
        b.RecordingPaused("h.mp4", true);
        c.Ms = 9_000;
        var m = b.Mark()!;
        Assert.Equal(TimeSpan.FromSeconds(9), m.Entries.Single(e => e.Kind == MarkerTargetKind.Stream).At);
        Assert.Equal(TimeSpan.FromSeconds(4), m.Entries.Single(e => e.Kind == MarkerTargetKind.Horizontal).At);
        Assert.Equal(TimeSpan.FromSeconds(8), m.Entries.Single(e => e.Kind == MarkerTargetKind.Vertical).At);
    }

    // ---------------------------------------------------------------- teclas de las acciones

    [Fact]
    public void Action_hotkeys_are_none_by_default_and_normalize()
    {
        Assert.Empty(new AppSettings().ActionHotkeys);
        var s = new AppSettings
        {
            ActionHotkeys = new()
            {
                ["pausa"] = "alt+ctrl+p", ["clips"] = "", ["mic"] = "basura", ["captura"] = "F13", ["otra"] = "Ctrl+Alt+Q",
            },
        }.Normalize();
        Assert.Equal(new Dictionary<string, string> { ["pausa"] = "Ctrl+Alt+P", ["captura"] = "F13" }, s.ActionHotkeys);
        Assert.Empty(new AppSettings { ActionHotkeys = null! }.Normalize().ActionHotkeys);
    }

    [Fact]
    public void Hotkey_conflicts_are_found()
    {
        Assert.Null(Hotkeys.FindConflict(new[] { "Ctrl+Alt+M", "Ctrl+Alt+P", "", "F13" }, "Ctrl+Alt+C"));
        Assert.Equal("Ctrl+Alt+P", Hotkeys.FindConflict(new[] { "Ctrl+Alt+P", "alt+ctrl+p" }, "Ctrl+Alt+C"));
        Assert.Equal("Ctrl+Alt+C", Hotkeys.FindConflict(new[] { "Ctrl+Alt+C" }, "Ctrl+Alt+C"));
    }

    // ---------------------------------------------------------------- comandos

    [Theory]
    [InlineData("grabar.pausar")]
    [InlineData("grabar.reanudar")]
    [InlineData("grabar.pausa")]
    [InlineData("clips.prender")]
    [InlineData("clips.apagar")]
    [InlineData("clips.alternar")]
    [InlineData("captura")]
    public void Simple_new_commands_parse(string cmd)
    {
        var r = ControlProtocol.Parse($"{{\"id\":3,\"comando\":\"{cmd}\"}}", out var err);
        Assert.Null(err);
        Assert.Equal(cmd, r!.Command);
    }

    [Theory]
    [InlineData("{\"comando\":\"fuente.alternar\"}")]
    [InlineData("{\"comando\":\"fuente.mostrar\",\"fuente\":\"  \"}")]
    [InlineData("{\"comando\":\"fuente.ocultar\",\"fuente\":\"Cámara\",\"escena\":5}")]
    [InlineData("{\"comando\":\"lut\",\"lut\":\"incluido:calido\"}")]
    [InlineData("{\"comando\":\"lut\",\"fuente\":\"Cámara\"}")]
    [InlineData("{\"comando\":\"lut\",\"fuente\":\"Cámara\",\"lut\":3}")]
    public void Source_and_lut_commands_need_their_parameters(string json)
    {
        Assert.Null(ControlProtocol.Parse(json, out var err));
        Assert.Equal(ControlProtocol.Errors.Param, err!.Error);
    }

    [Fact]
    public void Lut_with_empty_text_means_remove_and_parses()
    {
        var r = ControlProtocol.Parse("{\"comando\":\"lut\",\"fuente\":\"Cámara\",\"lut\":\"\"}", out var err);
        Assert.Null(err);
        Assert.Equal("", r!.GetString("lut"));
        Assert.NotNull(ControlProtocol.Parse("{\"comando\":\"fuente.alternar\",\"fuente\":\"Cámara\",\"escena\":\"Juego\"}", out _));
    }

    [Fact]
    public void Sources_are_found_in_the_program_scene_first()
    {
        var all = new List<(string, bool, string, string, string)>
        {
            ("Charla", false, "a1", "id-a1", "Cámara"),
            ("Juego", true, "a2", "id-a2", "Cámara"),
            ("Juego", true, "b", "id-b", "Juego"),
        };
        Assert.Equal("a2", ControlProtocol.FindSource(all, "cámara", null));    // la que sale primero, sin importar mayúsculas
        Assert.Equal("a1", ControlProtocol.FindSource(all, "Cámara", "charla")); // en la escena pedida
        Assert.Equal("a1", ControlProtocol.FindSource(all, "id-a1", null));     // por id
        Assert.Null(ControlProtocol.FindSource(all, "Cámara", "No existe"));
        Assert.Null(ControlProtocol.FindSource(all, "Nada", null));
    }

    [Fact]
    public void State_carries_pause_clips_sources_and_luts()
    {
        var s = new ControlState(true, LiveStates.Idle, true, true, true, 0, "Juego", new[] { "Juego" }, Array.Empty<ControlChannel>(), 0, 0, 0)
        {
            Paused = true, CanPause = true, ClipsEnabled = true,
            Sources = new[] { new ControlSource("id-a", "Cámara", "Juego", false, true, "incluido:calido"), new ControlSource("id-m", "Música", "Juego", true, false, null) },
            Luts = new[] { new ControlLut("incluido:calido", "Cálido") },
        };
        var o = JsonNode.Parse(ControlProtocol.StateJson(s))!.AsObject();
        Assert.True((bool)o["pausado"]!);
        Assert.True((bool)o["pausa_posible"]!);
        Assert.True((bool)o["clips_prendidos"]!);
        var f = o["fuentes"]!.AsArray();
        Assert.Equal(2, f.Count);
        Assert.False((bool)f[0]!["visible"]!);
        Assert.Equal("incluido:calido", (string?)f[0]!["lut"]);
        Assert.False((bool)f[1]!["visual"]!);
        Assert.Null(f[1]!["lut"]);
        Assert.Equal("Cálido", (string?)o["luts"]![0]!["nombre"]);
        // Sin listas (estado viejo): arreglos vacíos, nunca null.
        var e = JsonNode.Parse(ControlProtocol.StateJson(s with { }))!.AsObject();
        Assert.Equal(2, e["fuentes"]!.AsArray().Count);
        var vacio = JsonNode.Parse(ControlProtocol.StateJson(new ControlState(true, LiveStates.Idle, false, false, false, 0, null, Array.Empty<string>(), Array.Empty<ControlChannel>(), 0, 0, 0)))!.AsObject();
        Assert.Empty(vacio["fuentes"]!.AsArray());
        Assert.Empty(vacio["luts"]!.AsArray());
        Assert.False((bool)vacio["pausado"]!);
    }
}
