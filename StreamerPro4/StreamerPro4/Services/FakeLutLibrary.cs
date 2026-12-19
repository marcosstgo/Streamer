using System.Diagnostics;
using System.IO;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>
/// Una biblioteca de LUTs de mentira como la de Marcos (D:\Luts: ~330 .cube en ~60 subcarpetas, hasta 3–4 niveles),
/// para el autotest de la galería. Lo que se espera (cuántos, cuántos grupos, cuántos para S-Log3…) sale de cómo se
/// arma, no del clasificador de la app. Trae un 65³, uno roto, una carpeta oculta, una del sistema y un enlace que da
/// la vuelta a la raíz (no se deben contar).
/// </summary>
public sealed class FakeLutLibrary
{
    public string Root { get; init; } = "";
    public int Total { get; set; }
    public int Groups => GroupDirs.Count;
    public HashSet<string> GroupDirs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int SLog3 { get; set; }
    public int Rec709 { get; set; }
    public int VLog { get; set; }
    public int Size17 { get; set; }
    public int Size33 { get; set; }
    /// <summary>Lo que debe encontrar la búsqueda «noske».</summary>
    public int Noske { get; set; }
    /// <summary>Lo que debe encontrar la búsqueda «powergrade noche» (una palabra en la carpeta de arriba, otra en la de abajo).</summary>
    public int PowerGradeNoche { get; set; }
    public string RedPath { get; set; } = "";
    public string Creative709Path { get; set; } = "";
    public string BigPath { get; set; } = "";
    public string BrokenPath { get; set; } = "";
    public string PngPath { get; set; } = "";
    public bool JunctionMade { get; set; }
    public long Bytes { get; set; }
    public double Ms { get; set; }

    enum Kind { U, S, R, V }

    public static FakeLutLibrary Build(string root, string coolCube, Action<string> writePng)
    {
        var sw = Stopwatch.StartNew();
        if (Directory.Exists(root))
        {
            // Un enlace de una corrida anterior: se borra solo el enlace (no lo que apunta).
            foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories).ToList())
                try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) Directory.Delete(d); } catch { }
            foreach (var d in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)) try { File.SetAttributes(d, FileAttributes.Directory); } catch { }
            Directory.Delete(root, true);
        }
        Directory.CreateDirectory(root);
        var lib = new FakeLutLibrary { Root = root };
        int n = 0;

        void Add(string dir, string name, Kind k, int size = 0, Func<double, double, double, (double, double, double)>? f = null, bool count = true)
        {
            string full = Path.Combine(root, dir);
            Directory.CreateDirectory(full);
            size = size > 0 ? size : n % 3 == 0 ? 33 : 17;
            f ??= Look(n, k);
            var lut = CubeLut.Generate(size, f, name);
            string path = Path.Combine(full, name + ".cube");
            using (var w = new StreamWriter(path)) lut.Write(w);
            n++;
            if (!count) return;
            lib.Total++;
            lib.GroupDirs.Add(dir);
            if (size == 17) lib.Size17++; else if (size == 33) lib.Size33++;
            if (k == Kind.S) lib.SLog3++; else if (k == Kind.R) lib.Rec709++; else if (k == Kind.V) lib.VLog++;
            if ((dir + "\\" + name).Contains("noske", StringComparison.OrdinalIgnoreCase)) lib.Noske++;
            if (dir.Contains("PowerGrade", StringComparison.OrdinalIgnoreCase) && dir.Contains("Noche", StringComparison.OrdinalIgnoreCase)) lib.PowerGradeNoche++;
        }

        // Paquetes como los de verdad
        for (int i = 1; i <= 14; i++) Add(@"PGS Slog3 Contemporary\Slog3", $"PGS Contemporary {i:00}", Kind.S);
        Add(@"PGS Slog3 Contemporary\Slog3", "PGS Rojo de prueba", Kind.S, 33, (r, g, b) => (r, g * 0.55, b * 0.55));
        lib.RedPath = Path.Combine(root, @"PGS Slog3 Contemporary\Slog3", "PGS Rojo de prueba.cube");
        for (int i = 1; i <= 14; i++) Add(@"PGS Slog3 Contemporary\Rec 709", $"PGS Contemporary {i:00}", Kind.R);
        for (int i = 1; i <= 30; i++) Add("EV.Film LUTs", $"EV Film {i:00}", Kind.U);
        string[] stocks = { "Kodak 2383", "Fuji 3513", "Kodak 250D", "Fuji Eterna", "Kodak 500T", "Agfa", "Ektachrome", "Portra" };
        foreach (var s in stocks) Add(@"Cinesol 35mm\Sony S-Log3", "Cinesol " + s, Kind.S);
        foreach (var s in stocks) Add(@"Cinesol 35mm\Rec709", "Cinesol " + s, Kind.R);
        lib.Creative709Path = Path.Combine(root, @"Cinesol 35mm\Rec709", "Cinesol Kodak 2383.cube");
        Add(@"Cinesol 35mm\Rec709", "Cinesol Grande 65", Kind.R, 65);
        lib.BigPath = Path.Combine(root, @"Cinesol 35mm\Rec709", "Cinesol Grande 65.cube");
        for (int i = 1; i <= 12; i++) Add(@"FILMIC\Panasonic VLOG", $"FILMIC Pro {i:00}", Kind.V);
        for (int i = 1; i <= 12; i++) Add(@"FILMIC\Sony SLOG3", $"FILMIC Pro {i:00}", Kind.S);
        for (int i = 1; i <= 12; i++) Add("Tom Noske iPhone", $"Noske iPhone {i:00}", Kind.U);
        for (int i = 1; i <= 4; i++) Add(@"Tom Noske iPhone\Extras", $"Extra {i}", Kind.U);
        for (int i = 1; i <= 8; i++) Add("Panasonic S9 BaseLUTs", $"V-Log to V709 S9 {i}", Kind.V);
        for (int i = 1; i <= 6; i++) Add(@"Vincent PowerGrade\Slog3\Dia", $"Vincent Dia {i}", Kind.S);
        for (int i = 1; i <= 6; i++) Add(@"Vincent PowerGrade\Slog3\Noche", $"Vincent Noche {i}", Kind.S);
        for (int i = 1; i <= 6; i++) Add(@"Vincent PowerGrade\Rec 709", $"Vincent {i}", Kind.R);
        // Más colecciones, hasta 3 niveles
        for (int c = 1; c <= 23; c++)
        {
            for (int i = 1; i <= 5; i++) Add($@"Coleccion {c:00}\S-Log3", $"Col{c:00} Look {i}", Kind.S);
            for (int i = 1; i <= 4; i++) Add($@"Coleccion {c:00}\Rec 709\Creativos", $"Col{c:00} Creativo {i}", Kind.R);
        }
        // En la raíz: una copia de un look incluido y un PNG (sepia)
        File.Copy(coolCube, Path.Combine(root, "Mi frio.cube"), true);
        lib.Total++; lib.Size33++; lib.GroupDirs.Add("");
        lib.PngPath = Path.Combine(root, "Sepia de prueba.png");
        writePng(lib.PngPath);
        lib.Total++; lib.GroupDirs.Add("");
        // Uno roto: dice 33³ y no trae los colores
        lib.BrokenPath = Path.Combine(root, "EV.Film LUTs", "EV Roto.cube");
        File.WriteAllText(lib.BrokenPath, "TITLE \"roto\"\nLUT_3D_SIZE 33\n0.1 0.2\nesto no es un cubo\n");
        lib.Total++;

        // Lo que no se cuenta: carpeta oculta, del sistema y un enlace que vuelve a la raíz (daría vueltas sin fin).
        for (int i = 1; i <= 3; i++) Add("_oculta", $"Oculto {i}", Kind.S, 17, count: false);
        File.SetAttributes(Path.Combine(root, "_oculta"), FileAttributes.Directory | FileAttributes.Hidden);
        for (int i = 1; i <= 3; i++) Add("_sistema", $"Sistema {i}", Kind.S, 17, count: false);
        File.SetAttributes(Path.Combine(root, "_sistema"), FileAttributes.Directory | FileAttributes.System);
        string link = Path.Combine(root, "Vincent PowerGrade", "Atajo a la raiz");
        try
        {
            var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{root}\"") { CreateNoWindow = true, UseShellExecute = false });
            p?.WaitForExit(10000);
        }
        catch (Exception ex) { AppLog.Warn("Biblioteca de prueba: no se pudo hacer el enlace: " + ex.Message); }
        lib.JunctionMade = Directory.Exists(link) && (File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0;

        lib.Bytes = new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(f => f.Length);
        lib.Ms = sw.Elapsed.TotalMilliseconds;
        return lib;
    }

    /// <summary>Un look distinto por archivo (para que las miniaturas se distingan): ganancia por canal y contraste.</summary>
    static Func<double, double, double, (double, double, double)> Look(int i, Kind k)
    {
        var rnd = new Random(i * 7919 + 17);
        double gr = 0.85 + rnd.NextDouble() * 0.3, gg = 0.85 + rnd.NextDouble() * 0.3, gb = 0.85 + rnd.NextDouble() * 0.3;
        double con = k == Kind.S || k == Kind.V ? 1.5 + rnd.NextDouble() * 0.4 : 0.9 + rnd.NextDouble() * 0.4;
        double C(double v) => Math.Clamp(0.5 + (v - 0.5) * con, 0, 1);
        return (r, g, b) => (C(r * gr), C(g * gg), C(b * gb));
    }
}
