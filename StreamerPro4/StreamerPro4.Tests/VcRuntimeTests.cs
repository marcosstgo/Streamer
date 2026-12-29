using Xunit;
using StreamerPro4.Obs;

namespace StreamerPro4.Tests;

/// <summary>Cuál Visual C++ se usa. Con copias reales de los archivos de Windows (y copias dañadas).</summary>
public sealed class VcRuntimeTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("sp4-vc-").FullName;
    // Una DLL cargada no se puede borrar hasta que cierre el proceso de pruebas.
    public void Dispose() { try { Directory.Delete(_root, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    string Dir(string name, bool copy = true)
    {
        string d = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        if (copy) foreach (string f in VcRuntime.Files) File.Copy(Path.Combine(Environment.SystemDirectory, f), Path.Combine(d, f));
        return d;
    }

    static void Break(string dir, string file) => File.WriteAllBytes(Path.Combine(dir, file), new byte[4096]);

    /// <summary>Conserva la versión pero ya no abre: dice ser de otro procesador (0xAA64, ARM64).</summary>
    static void BreakHeader(string dir, string file)
    {
        string path = Path.Combine(dir, file);
        byte[] b = File.ReadAllBytes(path);
        int machine = BitConverter.ToInt32(b, 0x3C) + 4;
        b[machine] = 0x64; b[machine + 1] = 0xAA;
        File.WriteAllBytes(path, b);
        Assert.NotNull(VcRuntime.SetVersion(dir)); // si no, ni se intenta abrir y esto no prueba nada
    }

    /// <summary>Los tres dicen ser de una versión más vieja, pero abren igual.</summary>
    static void MakeOlder(string dir)
    {
        foreach (string f in VcRuntime.Files)
        {
            string path = Path.Combine(dir, f);
            byte[] b = File.ReadAllBytes(path);
            int fixedInfo = b.AsSpan().IndexOf(new byte[] { 0xBD, 0x04, 0xEF, 0xFE }); // VS_FIXEDFILEINFO
            b[fixedInfo + 10] = 13; // la versión mayor
            File.WriteAllBytes(path, b);
        }
        Assert.Equal(13, VcRuntime.SetVersion(dir)!.Major);
    }

    [Fact]
    public void Newer_windows_is_used() { string a = Dir("a"), w = Dir("w"); MakeOlder(a); Assert.Equal(w, VcRuntime.Load(a, w)); }

    /// <summary>El de Windows va primero por ser más nuevo, pero uno de los tres no abre: hay que soltar los otros y volver al nuestro.</summary>
    [Theory]
    [InlineData("vcruntime140.dll")]
    [InlineData("msvcp140.dll")]
    public void Newer_but_damaged_windows_goes_back_to_ours(string file)
    {
        string a = Dir("a"), w = Dir("w"); MakeOlder(a); BreakHeader(w, file);
        Assert.Equal(a, VcRuntime.Load(a, w));
    }

    [Theory]
    [InlineData("14.40.1.0", "14.52.0.0", true)]   // el de Windows es más nuevo: lo puede necesitar un driver
    [InlineData("14.52.0.0", "14.52.0.0", false)]
    [InlineData("14.52.0.0", "14.30.0.0", false)]
    [InlineData("14.52.0.0", null, false)]
    [InlineData(null, "14.30.0.0", true)]
    [InlineData(null, null, false)]
    public void The_newest_goes_first(string? ours, string? system, bool systemFirst) =>
        Assert.Equal(systemFirst, VcRuntime.Order(ours == null ? null : Version.Parse(ours), system == null ? null : Version.Parse(system)));

    [Fact]
    public void Same_version_uses_ours() { string a = Dir("a"), w = Dir("w"); Assert.Equal(a, VcRuntime.Load(a, w)); }

    [Theory]
    [InlineData("vcruntime140.dll")]
    [InlineData("vcruntime140_1.dll")]
    [InlineData("msvcp140.dll")]
    public void Damaged_windows_uses_ours(string file)
    {
        string a = Dir("a"), w = Dir("w"); Break(w, file);
        Assert.Equal(a, VcRuntime.Load(a, w));
    }

    [Fact]
    public void Missing_in_windows_uses_ours() { string a = Dir("a"); Assert.Equal(a, VcRuntime.Load(a, Dir("w", copy: false))); }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Damaged_ours_uses_windows(bool header)
    {
        string a = Dir("a"), w = Dir("w");
        if (header) BreakHeader(a, "msvcp140.dll"); else Break(a, "msvcp140.dll");
        Assert.Equal(w, VcRuntime.Load(a, w));
    }

    [Fact]
    public void None_opens() { string a = Dir("a"), w = Dir("w"); Break(a, "vcruntime140.dll"); Break(w, "vcruntime140.dll"); Assert.Null(VcRuntime.Load(a, w)); }

    [Fact]
    public void Without_ours_uses_windows() { string w = Dir("w"); Assert.Equal(w, VcRuntime.Load(Dir("a", copy: false), w)); }
}
