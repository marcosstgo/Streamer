using System.Text.Json;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public sealed class VstTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("sp4-vst-test-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    const string Id = "ABCDEF019182FAEB5A6C697545717532";

    [Fact]
    public void Lo_que_dice_el_buscador()
    {
        var l = VstFiles.Parse($"EFECTO\t{Id}\tEcualizador ñ\tZL\tFx|EQ\r\nbasura\r\nFIN\r\n", "x.vst3");
        Assert.Equal(new VstPlugin(Id, "Ecualizador ñ", "ZL", "Fx|EQ", "x.vst3"), Assert.Single(l!));
        Assert.Empty(VstFiles.Parse("FIN\n", "x")!);
        Assert.Null(VstFiles.Parse($"EFECTO\t{Id}\tA\tB\tC\n", "x")); // se cerró antes de terminar
        Assert.Null(VstFiles.Parse("", "x"));
    }

    [Fact]
    public void Busca_archivos_y_paquetes_sin_entrar_en_ellos()
    {
        string suelto = Path.Combine(_dir, "marca", "uno.vst3"), paquete = Path.Combine(_dir, "dos.vst3");
        string adentro = Path.Combine(paquete, "Contents", "x86_64-win", "dos.vst3");
        Directory.CreateDirectory(Path.GetDirectoryName(suelto)!); File.WriteAllText(suelto, "a");
        Directory.CreateDirectory(Path.GetDirectoryName(adentro)!); File.WriteAllText(adentro, "bb");
        Assert.Equal(new[] { paquete, suelto }, VstFiles.Find(new[] { _dir, _dir, Path.Combine(_dir, "no-existe") }));
        Assert.Equal(adentro, VstFiles.Binary(paquete));
        Assert.Null(VstFiles.Binary(Path.Combine(_dir, "nada.vst3")));
        string antes = VstFiles.Stamp(paquete);
        File.WriteAllText(adentro, "ccc");
        Assert.NotEqual(antes, VstFiles.Stamp(paquete));
    }

    [Fact]
    public void Apunta_al_que_estaba_cargando_cuando_se_cerro()
    {
        string f = Path.Combine(_dir, "en-uso.txt");
        var g = new VstGuard(f);
        g.Set("a", true); g.Set("b", true); g.Set("a", false);
        g = new VstGuard(f); // se cayó aquí
        Assert.Equal(new[] { "b" }, g.Suspects);
        g.Set("c", true); // y otra vez, antes de atender a «b»: no se pierde
        g = new VstGuard(f);
        Assert.Equal(new[] { "b", "c" }, g.Suspects.Order());
        g.Forget("b"); g.Forget("c");
        Assert.False(File.Exists(f));
    }

    [Fact]
    public void Se_guardan_con_la_fuente_y_sin_efectos_no_cambia_nada()
    {
        var s = new SourceConfig { Vst = new() { new VstEffect { PluginId = Id, State = "00FF", Enabled = false } } };
        var back = JsonSerializer.Deserialize<SourceConfig>(JsonSerializer.Serialize(s))!;
        Assert.Equal(("00FF", false, s.Vst[0].Id), (back.Vst![0].State, back.Vst[0].Enabled, back.Vst[0].Id));
        Assert.Null(JsonSerializer.Deserialize<SourceConfig>("{}")!.Vst);
    }

    [Fact]
    public void Un_cache_danado_no_estorba()
    {
        string f = Path.Combine(_dir, "vst3.json");
        File.WriteAllText(f, "{no");
        Assert.Empty(VstCache.Load(f).Files);
        var c = new VstCache(); c.Files["x"] = new("1", null); c.Save(f);
        Assert.Null(VstCache.Load(f).Files["x"].Plugins);
    }
}
