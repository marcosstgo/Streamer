using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace StreamerPro4.Services;

/// <summary>¿Hay en esta PC un programa que abra este tipo de archivo? Sin él, Windows no da error: pregunta con qué abrirlo.</summary>
public static class FileAssociation
{
    const uint IgnoreUnknown = 0x400; // ASSOCF_INIT_IGNOREUNKNOWN: «Abrir con…» no cuenta
    const int Executable = 2;         // ASSOCSTR_EXECUTABLE

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int AssocQueryStringW(uint flags, int str, string assoc, string? extra, StringBuilder? output, ref uint length);

    public static bool HasProgram(string extension)
    {
        uint length = 1024;
        var exe = new StringBuilder((int)length);
        // El programa pudo desinstalarse y dejar el registro: tiene que existir.
        return AssocQueryStringW(IgnoreUnknown, Executable, extension, null, exe, ref length) == 0 && File.Exists(exe.ToString());
    }
}
