using System.Text.Json.Nodes;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Marcadores: horas relativas a cada cosa activa, archivos, formato, tecla y protocolo.</summary>
public class MarkerTests
{
    /// <summary>Reloj falso en milisegundos.</summary>
    sealed class Clock { public long Ms; public long Now() => Ms; }

    static (MarkerBook Book, Clock Clock) New() { var c = new Clock(); return (new MarkerBook(c.Now, 1000), c); }

    const string H = @"C:\Videos\Streamer Pro\Horizontal 2026-12-20 21-30-05.mp4";
    const string V = @"C:\Videos\Streamer Pro\Vertical 2026-12-20 21-30-05.mp4";

    [Fact]
    public void Nothing_active_means_nothing_to_mark()
    {
        var (b, _) = New();
        Assert.False(b.Active);
        Assert.Null(b.Mark());
        Assert.Equal(0, b.Count);
    }

    [Fact]
    public void Recording_marks_are_relative_to_its_start()
    {
        var (b, c) = New();
        c.Ms = 5_000;
        b.RecordingStarted(H, vertical: false);
        c.Ms = 5_000 + 754_900; // 12:34.9 después
        var m = b.Mark()!;
        Assert.Equal(1, m.Number);
        var e = Assert.Single(m.Entries);
        Assert.Equal(MarkerTargetKind.Horizontal, e.Kind);
        Assert.Equal(H, e.Media);
        Assert.EndsWith("Horizontal 2026-12-20 21-30-05.marcadores.txt", e.File);
        Assert.Equal("00:12:34  Marcador 1", e.Line);
        Assert.Equal("00:12:34", b.Last);
    }

    [Fact]
    public void Horizontal_and_vertical_each_get_their_own_time()
    {
        var (b, c) = New();
        b.RecordingStarted(H, false);
        c.Ms = 10_000;
        b.RecordingStarted(V, true);
        c.Ms = 70_000;
        var m = b.Mark()!;
        Assert.Equal(2, m.Entries.Count);
        Assert.Equal(TimeSpan.FromSeconds(70), m.Entries.Single(e => e.Kind == MarkerTargetKind.Horizontal).At);
        Assert.Equal(TimeSpan.FromSeconds(60), m.Entries.Single(e => e.Kind == MarkerTargetKind.Vertical).At);
        Assert.All(m.Entries, e => Assert.EndsWith("Marcador 1", e.Line));
    }

    [Fact]
    public void Live_without_recording_goes_to_the_stream_file()
    {
        var (b, c) = New();
        c.Ms = 1_000;
        b.StreamStarted(@"C:\V\" + MarkerBook.StreamFileName(new DateTime(2026, 12, 20, 21, 0, 0)));
        c.Ms = 3_601_000;
        var m = b.Mark()!;
        var e = Assert.Single(m.Entries);
        Assert.Equal(MarkerTargetKind.Stream, e.Kind);
        Assert.Null(e.Media);
        Assert.EndsWith("Transmisión 2026-12-20 21-00-00.marcadores.txt", e.File);
        Assert.Equal("01:00:00  Marcador 1", e.Line);
    }

    [Fact]
    public void Live_and_recording_goes_to_the_recording_and_the_stream_time_is_primary()
    {
        var (b, c) = New();
        b.StreamStarted(@"C:\V\t.marcadores.txt");
        c.Ms = 30_000;
        b.RecordingStarted(H, false);
        c.Ms = 90_000;
        var m = b.Mark()!;
        var e = Assert.Single(m.Entries); // grabando: no se crea el archivo de la transmisión
        Assert.Equal(MarkerTargetKind.Horizontal, e.Kind);
        Assert.Equal(TimeSpan.FromSeconds(60), e.At);
        // …pero lo que se enseña (actividad, Stream Deck) es la hora de la transmisión (hallazgo de Codex en el PR #10).
        Assert.Equal(TimeSpan.FromSeconds(90), m.Primary);
        Assert.Equal("00:01:30", b.Last);
    }

    [Fact]
    public void Stream_file_that_already_started_keeps_going_when_a_recording_starts()
    {
        var (b, c) = New();
        b.StreamStarted(@"C:\V\t.marcadores.txt");
        c.Ms = 10_000;
        Assert.Single(b.Mark()!.Entries);
        b.RecordingStarted(H, false);
        c.Ms = 20_000;
        var m = b.Mark()!;
        Assert.Equal(2, m.Entries.Count);
        Assert.Equal(TimeSpan.FromSeconds(20), m.Primary); // la de la transmisión
        Assert.Equal("00:00:10  Marcador 2", m.Entries.Single(e => e.Kind == MarkerTargetKind.Horizontal).Line);
    }

    [Fact]
    public void Ended_recordings_are_not_marked_and_the_session_count_restarts()
    {
        var (b, c) = New();
        b.RecordingStarted(H, false);
        c.Ms = 1_000; b.Mark();
        c.Ms = 2_000; b.Mark();
        Assert.Equal(2, b.Count);
        b.RecordingEnded(H.ToUpperInvariant()); // Windows: la ruta no distingue mayúsculas
        Assert.False(b.Active);
        Assert.Null(b.Mark());
        Assert.Equal(2, b.Count); // el Stream Deck sigue enseñando cuántos hubo hasta que empiece otra sesión
        b.RecordingStarted(V, true);
        Assert.Equal(0, b.Count);
        Assert.Null(b.Last);
        c.Ms = 5_000;
        Assert.Equal(1, b.Mark()!.Number);
    }

    [Fact]
    public void The_same_recording_is_not_added_twice()
    {
        var (b, c) = New();
        b.RecordingStarted(H, false);
        c.Ms = 9_000;
        b.RecordingStarted(H, false); // no reinicia su hora
        c.Ms = 10_000;
        var e = Assert.Single(b.Mark()!.Entries);
        Assert.Equal(TimeSpan.FromSeconds(10), e.At);
    }

    [Theory]
    [InlineData(0, "00:00:00")]
    [InlineData(59.999, "00:00:59")]
    [InlineData(754.9, "00:12:34")]
    [InlineData(3600, "01:00:00")]
    [InlineData(90061, "25:01:01")]
    [InlineData(-3, "00:00:00")]
    public void Times_are_hh_mm_ss_floored(double seconds, string text) =>
        Assert.Equal(text, MarkerBook.FormatTime(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void File_names_and_parsing()
    {
        Assert.Equal(Path.Combine("dir", "Horizontal 1.marcadores.txt"), MarkerBook.FileFor(Path.Combine("dir", "Horizontal 1.mp4")));
        Assert.Equal("Transmisión 2026-12-20 09-05-01.marcadores.txt", MarkerBook.StreamFileName(new DateTime(2026, 12, 20, 9, 5, 1)));
        var t = MarkerBook.ParseFile(new[] { "00:00:05  Marcador 1", "", "basura", "01:02:03  Marcador 2" });
        Assert.Equal(new[] { TimeSpan.FromSeconds(5), new TimeSpan(1, 2, 3) }, t);
    }

    // ---------------------------------------------------------------- tecla

    [Theory]
    [InlineData("Ctrl+Alt+M", "Ctrl+Alt+M")]
    [InlineData("ctrl + alt + m", "Ctrl+Alt+M")]
    [InlineData("Alt+Control+m", "Ctrl+Alt+M")]
    [InlineData("Ctrl+Shift+7", "Ctrl+Shift+7")]
    [InlineData("Win+F5", "Win+F5")]
    [InlineData("F13", "F13")]
    [InlineData("Mayús+F24", "Shift+F24")]
    public void Hotkeys_parse_and_format(string text, string canonical)
    {
        Assert.True(Hotkeys.TryParse(text, out var c));
        Assert.Equal(canonical, Hotkeys.Format(c));
    }

    [Theory]
    [InlineData("")]
    [InlineData("M")]            // una letra suelta se la roba al juego
    [InlineData("Shift+M")]
    [InlineData("F5")]           // F1–F12 solas las usan los juegos
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Ctrl+M")]
    [InlineData("Ctrl+Alt+Espacio")]
    [InlineData("Ctrl+F25")]
    [InlineData("Hyper+M")]
    [InlineData("Ctrl++M")]
    public void Bad_hotkeys_are_rejected(string text) => Assert.False(Hotkeys.TryParse(text, out _));

    [Fact]
    public void Hotkey_virtual_codes()
    {
        Assert.True(Hotkeys.TryParse("Ctrl+Alt+M", out var m));
        Assert.Equal(HotkeyCombo.Ctrl | HotkeyCombo.Alt, m.Modifiers);
        Assert.Equal(0x4Du, m.Vk);
        Assert.True(Hotkeys.TryParse("F13", out var f));
        Assert.Equal(0x7Cu, f.Vk);
        Assert.Equal(0u, f.Modifiers);
    }

    [Fact]
    public void Marker_hotkey_setting_normalizes()
    {
        Assert.Equal("Ctrl+Alt+M", new AppSettings().MarkerHotkey);
        Assert.Equal("Ctrl+Alt+M", new AppSettings { MarkerHotkey = null! }.Normalize().MarkerHotkey);
        Assert.Equal("Ctrl+Alt+M", new AppSettings { MarkerHotkey = "basura" }.Normalize().MarkerHotkey);
        Assert.Equal("", new AppSettings { MarkerHotkey = "  " }.Normalize().MarkerHotkey);
        Assert.Equal("Ctrl+Shift+K", new AppSettings { MarkerHotkey = "shift+ctrl+k" }.Normalize().MarkerHotkey);
    }

    // ---------------------------------------------------------------- protocolo

    [Theory]
    [InlineData("{\"id\":1,\"comando\":\"marcador\"}")]
    [InlineData("{\"id\":1,\"comando\":\"marker\"}")]
    public void Marker_command_parses_and_the_english_alias_too(string json)
    {
        var r = ControlProtocol.Parse(json, out var err);
        Assert.Null(err);
        Assert.Equal(ControlProtocol.Commands.Marker, r!.Command);
    }

    [Fact]
    public void State_carries_the_marker_count()
    {
        var s = new ControlState(true, LiveStates.Idle, true, true, false, 0, null, Array.Empty<string>(), Array.Empty<ControlChannel>(), 0, 0, 0, 3, "00:12:34");
        var o = JsonNode.Parse(ControlProtocol.StateJson(s))!.AsObject();
        Assert.Equal(3, (int)o["marcadores"]!);
        Assert.Equal("00:12:34", (string?)o["ultimo_marcador"]);
        var empty = JsonNode.Parse(ControlProtocol.StateJson(s with { Markers = 0, LastMarker = null }))!.AsObject();
        Assert.Equal(0, (int)empty["marcadores"]!);
        Assert.True(empty.ContainsKey("ultimo_marcador"));
        Assert.Null(empty["ultimo_marcador"]);
    }
}
