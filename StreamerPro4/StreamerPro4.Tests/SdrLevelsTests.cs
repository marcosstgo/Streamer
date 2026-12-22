using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class SdrLevelsTests
{
    [Fact] public void SinPantallasHdr_NoHayValor() => Assert.Null(SdrLevels.Pick(Array.Empty<float>()));
    [Fact] public void UnaPantalla_SuValor() => Assert.Equal(240f, SdrLevels.Pick(new[] { 240f }));
    [Fact] public void VariasPantallas_ElMayor() => Assert.Equal(400f, SdrLevels.Pick(new[] { 200f, 400f, 280f }));
    [Fact] public void ValoresImposibles_SeIgnoran() => Assert.Equal(160f, SdrLevels.Pick(new[] { 0f, 79f, 5000f, 160f }));
    [Fact] public void BordesDeWindows_Valen() { Assert.Equal(80f, SdrLevels.Pick(new[] { 80f })); Assert.Equal(480f, SdrLevels.Pick(new[] { 480f })); }
}

public class SdrLevelsChooseTests
{
    [Fact] public void ManDaLaPantallaCapturada_AunqueOtraSeaMasBrillante() =>
        Assert.Equal(160f, SdrLevels.Choose(new[] { (true, 160f), (false, 400f) }));
    [Fact] public void SinCapturaDeMonitor_ElMayor() =>
        Assert.Equal(400f, SdrLevels.Choose(new[] { (false, 160f), (false, 400f) }));
    [Fact] public void DosCapturadas_ElMayorDeEllas() =>
        Assert.Equal(240f, SdrLevels.Choose(new[] { (true, 200f), (true, 240f), (false, 480f) }));
    [Fact] public void Nada_Null() => Assert.Null(SdrLevels.Choose(Array.Empty<(bool, float)>()));
}
