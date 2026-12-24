using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>«Mi carpeta» de la galería: búsqueda recursiva, grupos, clasificación por entrada y filtro de fábrica.</summary>
public class LutLibraryTests
{
    [Theory]
    [InlineData(@"PGS Slog3 Contemporary\Slog3\PGS 01.cube", LutInput.SLog3)]
    [InlineData(@"PGS Slog3 Contemporary\Rec 709\PGS 01.cube", LutInput.Rec709)]   // la carpeta más cercana manda
    [InlineData(@"Cinesol 35mm\Sony S-Log3\Kodak.cube", LutInput.SLog3)]
    [InlineData(@"FILMIC\Panasonic VLOG\Pro 01.cube", LutInput.VLog)]
    [InlineData(@"Panasonic S9 BaseLUTs\V-Log to V709.cube", LutInput.VLog)]      // lo Log gana a 709 en la misma parte
    [InlineData(@"Packs\Slog3 to Rec709.cube", LutInput.SLog3)]
    [InlineData(@"Sony\SGamut3Cine_to_709.cube", LutInput.SLog3)]
    [InlineData(@"EV.Film LUTs\EV Film 01.cube", LutInput.Unknown)]
    [InlineData(@"Tom Noske iPhone\Noske 01.cube", LutInput.Unknown)]
    [InlineData("rec_709_teal.cube", LutInput.Rec709)]
    [InlineData("Coleccion/S-Log3/Look.cube", LutInput.SLog3)]
    public void Clasifica_por_nombre_y_carpeta(string rel, LutInput want) => Assert.Equal(want, LutLibrary.Classify(rel));

    [Fact]
    public void Filtro_de_fabrica_es_Rec709_salvo_con_Log()
    {
        // Lo normal: sin LUT, la cámara entra en Rec.709.
        Assert.Equal(LutChip.Rec709, LutLibrary.DefaultChip(null, null));
        Assert.Equal(LutChip.Rec709, LutLibrary.DefaultChip(BuiltInLut.Prefix + "calido", null));
        Assert.Equal(LutChip.SLog3, LutLibrary.DefaultChip(BuiltInLut.Prefix + "slog3", null));
        Assert.Equal(LutChip.VLog, LutLibrary.DefaultChip(BuiltInLut.Prefix + "vlog", null));
        Assert.Equal(LutChip.All, LutLibrary.DefaultChip(BuiltInLut.Prefix + "clog3", null));
        string root = Path.Combine(Path.GetTempPath(), "Luts");
        Assert.Equal(LutChip.SLog3, LutLibrary.DefaultChip(Path.Combine(root, "PGS Slog3 Contemporary", "Slog3", "X.cube"), root));
        Assert.Equal(LutChip.Rec709, LutLibrary.DefaultChip(Path.Combine(root, "PGS Slog3 Contemporary", "Rec 709", "X.cube"), root));
        Assert.Equal(LutChip.Rec709, LutLibrary.DefaultChip(Path.Combine(root, "EV.Film LUTs", "X.cube"), root));
        // Fuera de la carpeta: mira el archivo y su carpeta.
        Assert.Equal(LutChip.VLog, LutLibrary.DefaultChip(Path.Combine(Path.GetTempPath(), "otra", "VLOG", "X.cube"), root));
    }

    [Fact]
    public void Buscar_por_nombre_o_carpeta_sin_acentos()
    {
        Assert.True(LutLibrary.MatchesSearch("Noske 01", "Tom Noske iPhone", "noske"));
        Assert.True(LutLibrary.MatchesSearch("Extra 1", @"Tom Noske iPhone\Extras", "NOSKE"));
        Assert.True(LutLibrary.MatchesSearch("Vincent Noche 1", @"Vincent PowerGrade\Slog3\Noche", "powergrade noche"));
        Assert.True(LutLibrary.MatchesSearch("Cálido", "", "calido"));
        Assert.False(LutLibrary.MatchesSearch("EV Film 01", "EV.Film LUTs", "noske"));
        Assert.True(LutLibrary.MatchesSearch("lo que sea", "", "  "));
    }

    [Fact]
    public void Titulo_del_grupo()
    {
        Assert.Equal("PGS Slog3 Contemporary › Slog3", LutLibrary.GroupTitle(@"PGS Slog3 Contemporary\Slog3", @"D:\Luts"));
        Assert.Equal("Luts", LutLibrary.GroupTitle("", Path.Combine(Path.GetTempPath(), "Luts")));
    }

    static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "sp4-lutlib-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    static void Cube(string root, string rel)
    {
        string p = Path.Combine(root, rel.Replace('\\', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "LUT_3D_SIZE 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n");
    }

    [Fact]
    public void Busca_en_subcarpetas_y_agrupa()
    {
        string root = NewRoot();
        try
        {
            Cube(root, "raiz.cube");
            Cube(root, @"PGS Slog3 Contemporary\Slog3\a.cube");
            Cube(root, @"PGS Slog3 Contemporary\Slog3\b.CUBE");
            Cube(root, @"PGS Slog3 Contemporary\Rec 709\a.cube");
            Cube(root, @"Vincent PowerGrade\Slog3\Noche\c.cube");
            File.WriteAllText(Path.Combine(root, "notas.txt"), "no");
            // Oculta (punto en Linux, atributo en Windows): no cuenta.
            Cube(root, @".oculta\x.cube");
            File.SetAttributes(Path.Combine(root, ".oculta"), FileAttributes.Directory | FileAttributes.Hidden);
            var res = LutLibrary.Scan(root);
            Assert.Equal(5, res.Entries.Count);
            Assert.Equal(4, res.Groups);
            Assert.False(res.Capped);
            Assert.Equal("", res.Entries[0].RelativeDir); // la raíz primero
            Assert.DoesNotContain(res.Entries, e => e.Path.Contains(".oculta"));
            Assert.Equal(3, res.Entries.Count(e => e.Input == LutInput.SLog3));
            Assert.Equal(1, res.Entries.Count(e => e.Input == LutInput.Rec709));
            Assert.Equal(Path.Combine("Vincent PowerGrade", "Slog3", "Noche"), res.Entries.Last().RelativeDir);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Respeta_el_tope()
    {
        string root = NewRoot();
        try
        {
            for (int i = 0; i < 30; i++) Cube(root, $@"d{i % 3}\l{i:00}.cube");
            var res = LutLibrary.Scan(root, cap: 20);
            Assert.Equal(20, res.Entries.Count);
            Assert.True(res.Capped);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void No_sigue_enlaces_que_dan_vueltas()
    {
        string root = NewRoot();
        try
        {
            Cube(root, @"a\x.cube");
            try { Directory.CreateSymbolicLink(Path.Combine(root, "a", "vuelta"), root); }
            catch (Exception) { return; } // Windows sin permiso para enlaces: el autotest lo prueba con un junction
            var res = LutLibrary.Scan(root);
            Assert.Single(res.Entries);
            Assert.True(res.FoldersSkipped >= 1);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Cubo_roto_lanza_FormatException()
    {
        Assert.Throws<FormatException>(() => CubeLut.Parse(new StringReader("LUT_3D_SIZE 33\n0.1 0.2\nesto no\n")));
        Assert.Throws<FormatException>(() => CubeLut.Parse(new StringReader("LUT_3D_SIZE 2\n0 0 x\n")));
        var ok = CubeLut.Parse(new StringReader("LUT_3D_SIZE 2\n0 0 0\n1\t0 0\n 0 1 0 \n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n"));
        Assert.Equal(2, ok.Size);
        Assert.Equal(1f, ok.Data[3]);
    }

    [Fact]
    public void Cubo_binario_no_echa_sus_bytes_al_mensaje()
    {
        // Un archivo binario con nombre .cube (como trae alguna cámara): se dice que es binario, sin copiar los \0.
        var bin = Assert.Throws<FormatException>(() => CubeLut.Parse(new StringReader("  \0\0\0\0\u0001\0\u0010?QL^9w\u0011\uFFFD:\n0 0 0\n")));
        Assert.Contains("binario", bin.Message);
        Assert.False(bin.Message.Contains('\0'));

        // Un número roto muy largo: el mensaje lo corta y sin caracteres de control.
        string basura = "9" + new string('\u0007', 10) + new string('a', 5000);   // empieza con número: no es palabra clave
        var largo = Assert.Throws<FormatException>(() => CubeLut.Parse(new StringReader("LUT_3D_SIZE 2\n" + basura + " 0 0\n")));
        Assert.True(largo.Message.Length < 120, $"mensaje de {largo.Message.Length} caracteres");
        Assert.False(largo.Message.Any(char.IsControl));
        Assert.Contains("«9??????????" + new string('a', 13) + "…»", largo.Message);
    }
}
