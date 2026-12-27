using System.Text.Json;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class SourceCanvasesTests
{
    [Theory]
    // prendida, h, v | lienzo, mostrar | queda
    [InlineData(true, true, true, true, false, true, false, true)]     // quitar del horizontal: solo vertical
    [InlineData(true, true, true, false, false, true, true, false)]    // quitar del vertical: solo horizontal
    [InlineData(true, false, true, true, true, true, true, true)]      // volver a ponerla en el horizontal
    [InlineData(true, false, true, false, false, false, false, true)]  // la última: apagada, recuerda el vertical
    [InlineData(false, true, true, false, true, true, false, true)]    // apagada: se prende solo donde se tocó
    [InlineData(false, true, false, false, false, false, true, false)] // ya estaba apagada
    public void CadaLienzoAparte(bool on, bool h, bool v, bool horizontal, bool show, bool on2, bool h2, bool v2) =>
        Assert.Equal((on2, h2, v2), SourceCanvases.Set(on, h, v, horizontal, show));

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 1, 0)] // soltarla justo debajo de sí misma no la mueve
    [InlineData(0, 3, 2)]
    [InlineData(0, 4, 3)]
    [InlineData(3, 0, 0)]
    [InlineData(2, 1, 1)]
    [InlineData(1, 99, 3)]
    [InlineData(1, -5, 0)]
    public void SoltarEnLaLista(int from, int gap, int expected) => Assert.Equal(expected, SourceCanvases.DropIndex(from, gap, 4));

    [Fact]
    public void EscenasViejasSalenEnElHorizontalYElCambioDeCapturaLoConserva()
    {
        Assert.True(JsonSerializer.Deserialize<SourceConfig>("{\"Name\":\"x\"}")!.HorizontalVisible);
        var game = new SourceConfig { Kind = SourceKind.Game, HorizontalVisible = false, Settings = { ["window"] = "Juego:Clase:juego.exe" } };
        Assert.False(GameHookWatch.WindowReplacement(game, null)!.HorizontalVisible);
    }

    [Fact]
    public void ElSitioChicoNoTapaElJuego()
    {
        var t = SourceCanvases.SmallSpot();
        Assert.True(t.W * t.H < 0.25 && t.X >= 0 && t.Y >= 0 && t.X + t.W <= 1 && t.Y + t.H <= 1);
    }
}
