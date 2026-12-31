namespace StreamerPro4.Core;

/// <summary>Tacha claves en cualquier texto antes de escribirlo en el registro.</summary>
public sealed class LogRedactor
{
    readonly object _gate = new();
    string[] _secrets = Array.Empty<string>();

    public void AddSecret(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length < 4) return;
        lock (_gate)
        {
            if (_secrets.Contains(secret)) return;
            // También la forma escapada (va así en «?secret=»).
            var escaped = Uri.EscapeDataString(secret);
            _secrets = _secrets.Append(secret).Append(escaped).Distinct().OrderByDescending(s => s.Length).ToArray();
        }
    }

    /// <summary>Las claves que la app ya conoce (para tacharlas también en los informes de diagnóstico).</summary>
    public IReadOnlyList<string> Secrets => _secrets;

    public string Redact(string text)
    {
        var list = _secrets;
        foreach (var s in list)
            if (text.Contains(s, StringComparison.Ordinal)) text = text.Replace(s, "***", StringComparison.Ordinal);
        return text;
    }
}
