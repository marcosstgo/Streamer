using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

public class BorderTests
{
    static SourceStyle St(string anim, bool border = true) => new() { Border = border, BorderAnim = anim, Shadow = false };

    [Fact]
    public void Un_estilo_viejo_queda_quieto_y_ocupa_lo_mismo()
    {
        var s = JsonSerializer.Deserialize<SourceStyle>("""{ "Shape": "circle", "Shadow": true, "Border": true }""")!.Normalize();
        Assert.False(s.IsAnimated);
        Assert.Equal(0.08 + 0.28 * 0.5, s.PadFraction, 9);
    }

    [Fact]
    public void El_resplandor_cabe_en_el_margen()
    {
        foreach (var anim in BorderAnims.All.Skip(1))
        {
            var s = St(anim);
            Assert.True(s.GlowFraction > 0);
            Assert.True(s.PadFraction >= s.GlowFraction);
            Assert.Equal(0, St(anim, border: false).PadFraction); // sin borde no hay animación ni margen
        }
        Assert.Equal(0, St(BorderAnims.None).PadFraction);
        var both = new SourceStyle { Border = true, BorderAnim = BorderAnims.Aurora, Shadow = true, Softness = 0, AnimGlow = 1 };
        Assert.Equal(SourceStyle.MaxGlowFraction, both.PadFraction, 9);
    }

    [Fact]
    public void Lo_dañado_se_arregla()
    {
        var s = new SourceStyle { BorderAnim = "humo", AuroraColors = "x", BorderColor2 = "nada", AnimSpeed = double.NaN, AnimGlow = 7 }.Normalize();
        Assert.Equal((BorderAnims.None, AuroraPalettes.Classic, SourceStyle.SecondDefault, 1.0, 1.0), (s.BorderAnim, s.AuroraColors, s.BorderColor2, s.AnimSpeed, s.AnimGlow));
    }

    [Fact]
    public void Guardar_y_abrir_conserva_la_animacion_y_escoger_otra_forma_tambien()
    {
        var s = new SourceStyle { Border = true, BorderAnim = BorderAnims.TwoColors, AuroraColors = AuroraPalettes.Own, BorderColor2 = "#22D3EE", AnimSpeed = 2, AnimGlow = 0.3 };
        var back = JsonSerializer.Deserialize<SourceStyle>(JsonSerializer.Serialize(s))!.Normalize();
        foreach (var x in new[] { back, SourceStyle.Preset(SourceStyle.PresetCircle).WithBorderOf(s) })
            Assert.Equal((s.BorderAnim, s.AuroraColors, s.BorderColor2, s.AnimSpeed, s.AnimGlow), (x.BorderAnim, x.AuroraColors, x.BorderColor2, x.AnimSpeed, x.AnimGlow));
        var corillo = SourceStyle.Preset(SourceStyle.PresetCorillo);
        Assert.Equal(SourceStyle.PresetCorillo, corillo.MatchingPreset());
        corillo.BorderAnim = BorderAnims.Aurora;
        Assert.Null(corillo.MatchingPreset());
    }

    [Fact]
    public void Los_numeros_del_efecto_son_los_del_nucleo()
    {
        Assert.Equal(BorderAnims.Voice, BorderAnims.All[BorderMotion.Voice]);
        Assert.Equal(BorderAnims.Neon, BorderAnims.All[BorderMotion.Neon]);
        Assert.Equal(BorderAnims.None, BorderAnims.All[BorderMotion.Still.Kind]);
        Assert.Equal(11, BorderAnims.All.Distinct().Count());
    }

    [Fact]
    public void El_neon_parpadea_poco_y_nunca_se_apaga()
    {
        int dips = 0; bool low = false;
        for (double t = 0; t < 12; t += 0.01) // 6 s a velocidad normal (el tiempo corre a 2 por segundo)
        {
            double l = BorderMotion.NeonLevel(t);
            Assert.InRange(l, 0.15, 1);
            if (l < 0.6 && !low) dips++;
            low = l < 0.6;
        }
        Assert.Equal(3, dips);
    }

    [Fact]
    public void Las_paletas_son_colores_de_verdad()
    {
        foreach (var p in new[] { AuroraPalettes.Classic, AuroraPalettes.Corillo, AuroraPalettes.StreamerPro, AuroraPalettes.Own })
        {
            var (a, b, c) = new SourceStyle { BorderAnim = BorderAnims.Aurora, AuroraColors = p }.AnimPalette();
            foreach (var hex in new[] { a, b, c }) Assert.True(SourceStyle.TryParseColor(hex, out _, out _, out _));
        }
    }

    [Fact]
    public void A_las_diez_horas_la_animacion_sigue_fina()
    {
        double t = 10 * 3600 * 6; // 10 horas a la velocidad máxima
        var (x, y, z, w) = BorderMotion.Phases(t);
        var (x2, y2, _, w2) = BorderMotion.Phases(t + 1 / 60.0);
        Assert.InRange(x, 0, 6.2832f); Assert.InRange(y, 0, 6.2832f); Assert.InRange(z, 0, 6.2832f); Assert.InRange(w, 0, 1f);
        Assert.True(x != x2 && y != y2 && w != w2);
    }

    [Fact]
    public void La_voz_sube_rapido_baja_suave_y_no_depende_de_los_cuadros()
    {
        Assert.Equal(0, BorderMotion.VoiceTarget(-100));
        Assert.Equal(0, BorderMotion.VoiceTarget(double.NaN));
        Assert.Equal(1, BorderMotion.VoiceTarget(-6));
        double Run(double from, double to, int fps, double secs) { double l = from; for (int i = 0; i < fps * secs; i++) l = BorderMotion.Follow(l, to, 1.0 / fps); return l; }
        Assert.True(Run(0, 1, 60, 0.1) > 0.9);
        Assert.InRange(Run(1, 0, 60, 0.1), 0.6, 0.8);
        Assert.Equal(Run(1, 0, 30, 0.2), Run(1, 0, 60, 0.2), 6);
    }
}
