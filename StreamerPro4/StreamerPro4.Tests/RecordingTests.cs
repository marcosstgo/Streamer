using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>«Grabar en esta PC» y clips: qué se graba según formato y botones, nombres, carpeta y ajustes.</summary>
public class RecordingTests
{
    static AppSettings S(Action<AppSettings>? f = null)
    {
        var s = new AppSettings();
        f?.Invoke(s);
        return s.Normalize();
    }

    [Fact]
    public void DeFabricaNoSeGrabaNada()
    {
        var s = new AppSettings();
        Assert.Equal(Recording.Both, s.RecordWhat);
        Assert.False(s.RecordOnLive);
        Assert.Equal(Recording.Off, s.ClipCanvas);
        Assert.Equal(30, s.ClipSeconds);
        Assert.Null(s.RecordFolder);
        Assert.Equal(OutputFormats.Horizontal, s.Format);
        // Salir en vivo con lo de fábrica: ni grabación ni clips (costo cero).
        foreach (var f in new[] { OutputFormat.Horizontal, OutputFormat.Both, OutputFormat.Vertical })
            Assert.Equal(RecordPlan.None, Recording.Plan(s, f, live: true, recordButton: false));
        Assert.Equal(RecordPlan.None, Recording.Plan(s, OutputFormat.Horizontal, live: false, recordButton: false));
    }

    [Fact]
    public void GrabarSinTransmitir_SinClaveNiPlataforma()
    {
        // El caso de Marcos: jugar una partida y solo grabarla. Nada de clave: el plan no mira claves ni servidor.
        var s = S(x => { x.ServerUrl = ""; x.Channel = ""; x.ProtectedKeys = new(); x.ClipCanvas = Recording.Horizontal; });
        var p = Recording.Plan(s, OutputFormat.Horizontal, live: false, recordButton: true);
        Assert.True(p.RecordHorizontal);
        Assert.False(p.RecordVertical);   // en «Horizontal» no hay vertical
        Assert.True(p.ClipsHorizontal);   // los clips funcionan sin transmitir
        Assert.False(p.NeedsVertical);
    }

    [Fact]
    public void LosDosEnAmbos_YSoloLoQueTieneElFormato()
    {
        var s = S();
        var both = Recording.Plan(s, OutputFormat.Both, live: false, recordButton: true);
        Assert.True(both.RecordHorizontal && both.RecordVertical);
        var onlyV = Recording.Plan(s, OutputFormat.Vertical, live: false, recordButton: true);
        Assert.False(onlyV.RecordHorizontal);
        Assert.True(onlyV.RecordVertical);
        var h = Recording.Plan(S(x => x.RecordWhat = Recording.Horizontal), OutputFormat.Both, false, true);
        Assert.True(h.RecordHorizontal);
        Assert.False(h.RecordVertical);
    }

    [Fact]
    public void LoQueFaltaEnElFormatoSeAvisa()
    {
        Assert.Equal(Recording.Vertical, Recording.MissingCanvas(S(x => x.RecordWhat = Recording.Vertical), OutputFormat.Horizontal));
        Assert.Equal(Recording.Horizontal, Recording.MissingCanvas(S(x => x.RecordWhat = Recording.Horizontal), OutputFormat.Vertical));
        Assert.Null(Recording.MissingCanvas(S(), OutputFormat.Horizontal)); // «los dos» graba lo que haya
        Assert.Null(Recording.MissingCanvas(S(x => x.RecordWhat = Recording.Vertical), OutputFormat.Both));
    }

    [Fact]
    public void GrabarAlSalirEnVivo()
    {
        var s = S(x => x.RecordOnLive = true);
        Assert.True(Recording.Plan(s, OutputFormat.Both, live: true, recordButton: false).RecordHorizontal);
        Assert.True(Recording.Plan(s, OutputFormat.Both, live: true, recordButton: false).RecordVertical);
        // Al terminar la transmisión (sin GRABAR) se para.
        Assert.Equal(RecordPlan.None, Recording.Plan(s, OutputFormat.Both, live: false, recordButton: false));
    }

    [Fact]
    public void VerticalSoloGrabar_MientrasElHorizontalSale()
    {
        // La idea de Marcos: transmitir horizontal a Twitch y grabar el vertical para reels.
        var s = S(x => x.VerticalPlatform = VerticalDestinations.Record);
        Assert.True(Recording.VerticalRecordsOnly(s));
        Assert.False(Recording.StreamsVertical(s, OutputFormat.Both));
        var p = Recording.Plan(s, OutputFormat.Both, live: true, recordButton: false);
        Assert.True(p.RecordVertical);
        Assert.False(p.RecordHorizontal);
        // En «Horizontal» no hay vertical aunque el destino sea «solo grabar».
        Assert.Equal(RecordPlan.None, Recording.Plan(s, OutputFormat.Horizontal, live: true, recordButton: false));
        // Con otro destino el vertical se transmite y no se graba solo.
        var t = S(x => x.VerticalPlatform = VerticalDestinations.TikTok);
        Assert.True(Recording.StreamsVertical(t, OutputFormat.Both));
        Assert.False(Recording.Plan(t, OutputFormat.Both, live: true, recordButton: false).RecordVertical);
    }

    [Fact]
    public void DestinoSoloGrabar_NoPideClaveNiServidor()
    {
        var d = VerticalDestinations.Get(VerticalDestinations.Record);
        Assert.Equal(VerticalDestinations.Record, d.Id);
        Assert.False(d.NeedsKey);
        Assert.False(d.ServerEditable);
        var s = S(x => x.VerticalPlatform = VerticalDestinations.Record);
        Assert.Equal(("", ""), VerticalDestinations.Resolve(s));
        Assert.Equal(VerticalDestinations.Record, s.VerticalPlatform); // Normalize lo conserva
    }

    [Fact]
    public void ClipsDelLienzoEscogido_SoloConSesion()
    {
        var s = S(x => x.ClipCanvas = Recording.Vertical);
        Assert.Equal(RecordPlan.None, Recording.Plan(s, OutputFormat.Both, live: false, recordButton: false));
        var live = Recording.Plan(s, OutputFormat.Both, live: true, recordButton: false);
        Assert.True(live.ClipsVertical);
        Assert.False(live.ClipsHorizontal);
        Assert.False(live.RecordVertical); // clips sin grabación larga
        Assert.True(live.NeedsVertical);
        // El formato no tiene vertical: los clips salen del que hay.
        Assert.Equal(new RecordPlan(false, false, true, false), Recording.Plan(s, OutputFormat.Horizontal, true, false));
    }

    [Theory]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(90, 90)]
    [InlineData(300, 300)]
    [InlineData(600, 30)]
    [InlineData(0, 30)]
    [InlineData(45, 30)]
    [InlineData(-5, 30)]
    public void SegundosDelClip(int given, int expected)
    {
        Assert.Equal(expected, S(x => x.ClipSeconds = given).ClipSeconds);
    }

    [Theory]
    [InlineData(Recording.Vertical, OutputFormat.Horizontal, Recording.Horizontal)]
    [InlineData(Recording.Horizontal, OutputFormat.Vertical, Recording.Vertical)]
    [InlineData(Recording.Both, OutputFormat.Horizontal, Recording.Horizontal)]
    [InlineData(Recording.Both, OutputFormat.Vertical, Recording.Vertical)]
    [InlineData(Recording.Vertical, OutputFormat.Both, Recording.Vertical)]
    [InlineData(Recording.Horizontal, OutputFormat.Both, Recording.Horizontal)]
    [InlineData(Recording.Both, OutputFormat.Both, Recording.Both)]
    [InlineData(Recording.Off, OutputFormat.Horizontal, Recording.Off)]
    [InlineData(Recording.Off, OutputFormat.Vertical, Recording.Off)]
    public void Replay_UsaElLienzoQueHaya(string chosen, OutputFormat f, string from)
    {
        var s = S(x => x.ClipCanvas = chosen);
        Assert.Equal(from, Recording.ClipsFrom(s, f));
        Assert.Equal(new RecordPlan(false, false, from is Recording.Horizontal or Recording.Both, from is Recording.Vertical or Recording.Both),
            Recording.Plan(s, f, false, false, replay: true));
        Assert.Equal(chosen, s.ClipCanvas);
    }

    [Fact]
    public void Replay_SinTransmitirNiGrabar_LosDosLienzos()
    {
        var s = S(x => x.ClipCanvas = Recording.Both);
        Assert.Equal(RecordPlan.None, Recording.Plan(s, OutputFormat.Both, false, false));
        Assert.Equal(new RecordPlan(false, false, true, true), Recording.Plan(s, OutputFormat.Both, false, false, replay: true));
        Assert.Equal(new RecordPlan(false, false, true, false), Recording.Plan(s, OutputFormat.Horizontal, false, false, replay: true));
        // Con los clips apagados el botón no graba nada por su cuenta.
        Assert.Equal(RecordPlan.None, Recording.Plan(S(), OutputFormat.Both, false, false, replay: true));
        Assert.Equal("90 s", Recording.LengthText(90));
        Assert.Equal("5 min", Recording.LengthText(300));
    }

    [Fact]
    public void AjustesRarosSeCorrigen()
    {
        var s = S(x => { x.RecordWhat = "???"; x.ClipCanvas = "otro"; x.ClipHotkey = "basura"; x.RecordFolder = "   "; });
        Assert.Equal(Recording.Both, s.RecordWhat);
        Assert.Equal(Recording.Off, s.ClipCanvas);
        Assert.Equal("Ctrl+Alt+C", s.ClipHotkey);
        Assert.Equal("Ctrl+Alt+F9", S(x => x.ClipHotkey = "alt+ctrl+f9").ClipHotkey);
        Assert.Null(s.RecordFolder);
    }

    [Fact]
    public void NombresConFechaYHora()
    {
        var t = new DateTime(2026, 12, 20, 21, 30, 5);
        Assert.Equal("Vertical 2026-12-20 21-30-05.mp4", Recording.FileName(true, t));
        Assert.Equal("Horizontal 2026-12-20 21-30-05.mp4", Recording.FileName(false, t));
        Assert.Equal("Clip vertical 2026-12-20 21-30-05.mp4", Recording.ClipFileName(true, t));
        Assert.Equal("Clip vertical %CCYY-%MM-%DD %hh-%mm-%ss", Recording.ClipNameFormat(true));
        Assert.Equal("Clip horizontal %CCYY-%MM-%DD %hh-%mm-%ss", Recording.ClipNameFormat(false));
        // Sin caracteres que Windows no acepta en nombres de archivo.
        foreach (var n in new[] { Recording.FileName(true, t), Recording.ClipFileName(false, t) })
            Assert.DoesNotContain(n, c => "<>:\"/\\|?*".Contains(c));
    }

    [Fact]
    public void NuncaSePisaUnaGrabacion()
    {
        var existing = new HashSet<string> { Path.Combine("C", "Vertical 1.mp4"), Path.Combine("C", "Vertical 1 (2).mp4") };
        Assert.Equal(Path.Combine("C", "Vertical 1 (3).mp4"), Recording.UniquePath("C", "Vertical 1.mp4", existing.Contains));
        Assert.Equal(Path.Combine("C", "Otro.mp4"), Recording.UniquePath("C", "Otro.mp4", existing.Contains));
    }

    [Fact]
    public void CarpetaDeFabrica_VideosStreamerPro()
    {
        string videos = Path.Combine("U", "Videos");
        Assert.Equal(Path.Combine(videos, "Streamer Pro"), Recording.Folder(S(), videos));
        Assert.Equal("D:\\Clips", Recording.Folder(S(x => x.RecordFolder = " D:\\Clips "), videos));
    }

    [Fact]
    public void RevisarLaCarpeta()
    {
        long big = 50L << 30;
        Assert.Equal(RecordFolderProblem.None, Recording.Check("x", _ => true, _ => big));
        Assert.Equal(RecordFolderProblem.Empty, Recording.Check(" ", _ => true, _ => big));
        Assert.Equal(RecordFolderProblem.CannotCreate, Recording.Check("x", _ => null, _ => big));
        Assert.Equal(RecordFolderProblem.NoPermission, Recording.Check("x", _ => false, _ => big));
        Assert.Equal(RecordFolderProblem.LowSpace, Recording.Check("x", _ => true, _ => 100L << 20));
        Assert.Equal(RecordFolderProblem.None, Recording.Check("x", _ => true, _ => null)); // no se sabe: no se bloquea
    }

    [Fact]
    public void LosAjustesDeGrabarSonDeLaVentanaAjustes()
    {
        foreach (var n in new[] { nameof(AppSettings.RecordWhat), nameof(AppSettings.RecordOnLive), nameof(AppSettings.ClipCanvas),
                                  nameof(AppSettings.ClipSeconds), nameof(AppSettings.ClipHotkey), nameof(AppSettings.RecordFolder) })
            Assert.Contains(n, AppSettings.OwnedBySettingsWindow);
    }

    // ---- Pedir un clip con los clips apagados: aviso con «Prender clips» en vez de no hacer nada

    [Theory]
    [InlineData(true, true, true, ClipAsk.Save)]
    [InlineData(true, true, false, ClipAsk.Save)]
    [InlineData(false, false, true, ClipAsk.Off)]
    [InlineData(false, false, false, ClipAsk.Off)]
    [InlineData(true, false, true, ClipAsk.Failed)]
    [InlineData(true, false, false, ClipAsk.NotActive)]
    public void PedirClipDiceQuePasa(bool enabled, bool buffer, bool active, ClipAsk expected) =>
        Assert.Equal(expected, Recording.WhenClipAsked(enabled, buffer, active));

    [Fact]
    public void LaTeclaDeClipSoloSeTomaCuandoSirve()
    {
        // Con el búfer prendido, siempre.
        Assert.True(Recording.WantsClipKey(clipsEnabled: true, bufferOn: true, active: true));
        // Clips apagados en vivo o grabando: se toma para avisar «Los clips están apagados».
        Assert.True(Recording.WantsClipKey(clipsEnabled: false, bufferOn: false, active: true));
        // Sin transmitir ni grabar no se le quita la tecla a nadie (de fábrica: clips apagados y en reposo).
        Assert.False(Recording.WantsClipKey(clipsEnabled: false, bufferOn: false, active: false));
        Assert.False(Recording.WantsClipKey(clipsEnabled: true, bufferOn: false, active: false));
        // Prendidos pero el búfer se cayó: la tecla se suelta (ya se avisó el fallo).
        Assert.False(Recording.WantsClipKey(clipsEnabled: true, bufferOn: false, active: true));
    }

    [Fact]
    public void ElBotonDeClipSeVeEnVivoAunqueLosClipsEstenApagados()
    {
        var s = S();
        Assert.Equal(Recording.Off, s.ClipCanvas);
        bool enabled = Recording.NormalizeClipCanvas(s.ClipCanvas) != Recording.Off;
        Assert.True(Recording.ShowClipButton(enabled, bufferOn: false, active: true));
        Assert.False(Recording.ShowClipButton(enabled, bufferOn: false, active: false));
    }
}
