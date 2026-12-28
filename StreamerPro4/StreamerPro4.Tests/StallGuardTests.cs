using StreamerPro4.Core.Diagnostics;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Vigilante del cierre: salta una sola vez, con el último paso, y nunca si se terminó a tiempo.</summary>
public class StallGuardTests
{
    [Fact]
    public void Terminar_a_tiempo_no_salta()
    {
        int fired = 0;
        using (var g = new StallGuard(TimeSpan.FromMilliseconds(300), _ => Interlocked.Increment(ref fired)))
        {
            g.Step("fuentes");
            g.Step("apagar libobs");
        }
        Thread.Sleep(600);
        Assert.Equal(0, fired);
    }

    [Fact]
    public void Trabado_salta_una_vez_con_el_ultimo_paso()
    {
        var steps = new List<string>();
        using var done = new ManualResetEventSlim();
        using var g = new StallGuard(TimeSpan.FromMilliseconds(100), s => { lock (steps) steps.Add(s); done.Set(); });
        g.Step("vista previa");
        g.Step("fuente «Juego»");
        Assert.True(done.Wait(5000));
        Thread.Sleep(300); // que no vuelva a saltar
        lock (steps) Assert.Equal(new[] { "fuente «Juego»" }, steps);
        Assert.True(g.Fired);
    }

    [Fact]
    public void Sin_pasos_dice_inicio()
    {
        string? step = null;
        using var done = new ManualResetEventSlim();
        using var g = new StallGuard(TimeSpan.FromMilliseconds(50), s => { step = s; done.Set(); });
        Assert.True(done.Wait(5000));
        Assert.Equal("inicio", step);
    }

    [Fact]
    public void Si_el_aviso_falla_no_tumba_nada()
    {
        using var done = new ManualResetEventSlim();
        using var g = new StallGuard(TimeSpan.FromMilliseconds(50), _ => { done.Set(); throw new InvalidOperationException("prueba"); });
        Assert.True(done.Wait(5000));
        Thread.Sleep(100);
        Assert.True(g.Fired);
    }
}
