using System.Text.Json;

namespace StreamerPro4.Core;

/// <summary>Un efecto VST3 puesto en un canal de audio. State y Control son sus ajustes, como los guarda él.</summary>
public sealed class VstEffect
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PluginId { get; set; } = "";
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public string State { get; set; } = "";
    public string Control { get; set; } = "";
}

/// <summary>Un efecto que hay en la PC (un archivo puede traer varios).</summary>
public sealed record VstPlugin(string Id, string Name, string Vendor, string Kinds, string Path);

/// <summary>Buscar los .vst3 de la PC y entender lo que dice sp-vst3-lista.exe de cada uno.</summary>
public static class VstFiles
{
    /// <summary>Lo que imprime el buscador; null si no terminó («FIN»): ese archivo no sirve.</summary>
    public static List<VstPlugin>? Parse(string output, string path)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count == 0 || lines[^1] != "FIN") return null;
        var list = new List<VstPlugin>();
        foreach (var l in lines)
        {
            var p = l.Split('\t');
            if (p.Length == 5 && p[0] == "EFECTO" && p[1].Length == 32 && p[2].Length > 0) list.Add(new(p[1], p[2], p[3], p[4], path));
        }
        return list;
    }

    /// <summary>Los .vst3 de esas carpetas: archivos sueltos o carpetas-paquete (no se mira adentro de ellas).</summary>
    public static List<string> Find(IEnumerable<string> folders)
    {
        var found = new List<string>();
        void Look(string dir, int depth)
        {
            try
            {
                foreach (var e in Directory.EnumerateFileSystemEntries(dir))
                {
                    if (e.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase)) found.Add(e);
                    else if (depth < 4 && Directory.Exists(e)) Look(e, depth + 1);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var f in folders.Distinct(StringComparer.OrdinalIgnoreCase)) if (Directory.Exists(f)) Look(f, 0);
        return found.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>El archivo de verdad (en una carpeta-paquete está adentro); null si no es para Windows de 64 bits.</summary>
    public static string? Binary(string path)
    {
        if (File.Exists(path)) return path;
        string inner = System.IO.Path.Combine(path, "Contents", "x86_64-win", System.IO.Path.GetFileName(path.TrimEnd('\\', '/')));
        return File.Exists(inner) ? inner : null;
    }

    /// <summary>Cambia cuando cambia el archivo: así solo se vuelve a mirar lo nuevo.</summary>
    public static string Stamp(string path)
    {
        try { return Binary(path) is { } b && new FileInfo(b) is { } f ? $"{f.Length}-{f.LastWriteTimeUtc.Ticks}" : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}

/// <summary>Lo que ya se sabe de cada archivo, para no volver a abrirlo. Plugins = null: no sirve.</summary>
public sealed class VstCache
{
    public sealed record Entry(string Stamp, List<VstPlugin>? Plugins);
    public Dictionary<string, Entry> Files { get; set; } = new();

    public static VstCache Load(string file)
    {
        try { return JsonSerializer.Deserialize<VstCache>(File.ReadAllText(file)) is { Files: not null } c ? c : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string file)
    {
        try { File.WriteAllText(file, JsonSerializer.Serialize(this)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Apunta en disco qué efecto se está cargando o tiene la ventana abierta. Si el programa se cierra de golpe, al volver a abrir
/// ese efecto entra apagado y los demás siguen (el modo seguro de OBS los apaga todos).
/// </summary>
public sealed class VstGuard
{
    readonly string _file;
    readonly HashSet<string> _open = new();
    /// <summary>Los que estaban apuntados cuando el programa se cerró la última vez. Siguen en el disco hasta <see cref="Forget"/>.</summary>
    public HashSet<string> Suspects { get; } = new();

    public VstGuard(string file)
    {
        _file = file;
        try { if (File.Exists(file)) { foreach (var l in File.ReadAllLines(file)) if (l.Length > 0) Suspects.Add(l); } }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Set(string id, bool risky)
    {
        if (risky ? _open.Add(id) : _open.Remove(id)) Write();
    }

    /// <summary>Ya quedó apagado y guardado: no hace falta recordarlo.</summary>
    public void Forget(string id) { if (Suspects.Remove(id)) Write(); }

    void Write()
    {
        try
        {
            if (_open.Count + Suspects.Count == 0) { File.Delete(_file); return; }
            string tmp = _file + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                f.Write(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", _open.Union(Suspects))));
                f.Flush(true); // que quede escrito aunque el programa se caiga ahora mismo
            }
            File.Move(tmp, _file, true); // nunca a medias
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
