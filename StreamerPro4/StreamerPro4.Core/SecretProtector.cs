using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace StreamerPro4.Core;

/// <summary>
/// Cifra la clave del canal con DPAPI (ProtectedData, CurrentUser): solo el mismo usuario de Windows en la misma PC
/// la puede descifrar. Nunca se guarda ni se escribe en el registro en texto plano.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SecretProtector
{
    // Entropía fija de la app: otra app del mismo usuario no lo descifra con una llamada «a ciegas».
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("StreamerPro4/clave-del-canal/v1");

    public static string Protect(string secret)
    {
        if (string.IsNullOrEmpty(secret)) return "";
        byte[] data = Encoding.UTF8.GetBytes(secret);
        try { return Convert.ToBase64String(ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    /// <summary>Descifra; si no se puede (otro usuario, otra PC, dato dañado) devuelve cadena vacía.</summary>
    public static string Unprotect(string protectedBase64)
    {
        if (string.IsNullOrEmpty(protectedBase64)) return "";
        try
        {
            byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return "";
        }
    }
}
