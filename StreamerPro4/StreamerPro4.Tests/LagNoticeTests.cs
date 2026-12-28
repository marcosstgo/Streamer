using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class LagNoticeTests
{
    /// <summary>Un segundo por valor, a 60 fps: cuántos cuadros se atrasaron en cada uno.</summary>
    static List<double?> Run(params int[] lagged)
    {
        var n = new LagNotice();
        uint bad = 40, total = 1000; // lo de antes de abrir la ventana no cuenta
        var o = new List<double?> { n.Add(bad, total, 0) };
        for (int i = 0; i < lagged.Length; i++) o.Add(n.Add(bad += (uint)lagged[i], total += 60, i + 1));
        return o;
    }

    [Fact]
    public void UnTironSueltoNoAvisa() => Assert.All(Run(7, 0, 0, 0, 0, 45, 0, 0, 0, 0, 0, 0), x => Assert.Null(x));

    [Fact]
    public void UnoQueOtroCuadroNoAvisa() => Assert.All(Run(1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1), x => Assert.Null(x));

    [Fact]
    public void AtrasarseSeguidoAvisaYSeQuitaALosCincoSegundos()
    {
        var o = Run(6, 6, 6, 0, 0, 0, 0, 0, 0);
        Assert.Null(o[2]);
        Assert.Equal(10, o[3]!.Value, 3);
        Assert.NotNull(o[7]);
        Assert.Null(o[8]);
        Assert.Null(o[9]);
    }

    [Fact]
    public void ReiniciarElMotorEmpiezaDeCero()
    {
        var n = new LagNotice();
        n.Add(0, 0, 0); n.Add(10, 60, 1); n.Add(20, 120, 2);
        Assert.NotNull(n.Add(30, 180, 3));
        Assert.Null(n.Add(5, 30, 4));
        Assert.Null(n.Add(5, 90, 5));
    }
}
