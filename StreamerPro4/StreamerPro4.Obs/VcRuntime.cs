using System.Diagnostics;
using System.Runtime.InteropServices;

namespace StreamerPro4.Obs;

/// <summary>
/// El runtime de Visual C++ que pide libobs. La app trae el suyo junto al .exe (no instala nada en Windows) y se usa el
/// más nuevo de los dos: si el de Windows es más nuevo y abre, ese (un driver o un plugin puede necesitarlo); si falta,
/// está dañado o es igual o más viejo, el nuestro. Cargado primero por su ruta, todo lo que lo pida después por nombre
/// recibe ese mismo.
/// </summary>
public static class VcRuntime
{
    /// <summary>En orden: msvcp140 depende de los otros dos.</summary>
    public static readonly string[] Files = { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll" };

    /// <summary>Carga el que toca. Devuelve su carpeta, o null si ninguno abrió.</summary>
    public static string? Load(string appDir, string systemDir)
    {
        foreach (string dir in Order(SetVersion(appDir), SetVersion(systemDir)) ? new[] { systemDir, appDir } : new[] { appDir, systemDir })
            if (LoadSet(dir)) return dir;
        return null;
    }

    /// <summary>¿Va primero el de Windows? Solo si es más nuevo que el nuestro (o el nuestro no está).</summary>
    public static bool Order(Version? ours, Version? system) => system != null && (ours == null || system > ours);

    /// <summary>La versión más vieja de los tres archivos; null si falta uno o no se puede leer.</summary>
    public static Version? SetVersion(string dir)
    {
        Version? min = null;
        foreach (string f in Files)
        {
            string path = Path.Combine(dir, f);
            if (!File.Exists(path)) return null;
            FileVersionInfo i;
            try { i = FileVersionInfo.GetVersionInfo(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
            if (i.FileMajorPart == 0) return null;
            var v = new Version(i.FileMajorPart, i.FileMinorPart, i.FileBuildPart, i.FilePrivatePart);
            if (min == null || v < min) min = v;
        }
        return min;
    }

    /// <summary>Los tres de la misma carpeta o ninguno: mezclar versiones es lo que da problemas.</summary>
    static bool LoadSet(string dir)
    {
        var loaded = new List<IntPtr>();
        foreach (string f in Files)
        {
            string path = Path.Combine(dir, f);
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out IntPtr h)) { loaded.Add(h); continue; }
            for (int i = loaded.Count - 1; i >= 0; i--) NativeLibrary.Free(loaded[i]);
            return false;
        }
        return true;
    }
}

/// <summary>El motor no abre porque falta (o está dañado) Visual C++, y el nuestro tampoco abrió.</summary>
public sealed class VcRuntimeException : Exception
{
    public VcRuntimeException() : base("Falta o está dañado Visual C++ de Microsoft") { }
}
