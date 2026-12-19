using System.Diagnostics;
using System.Globalization;

namespace StreamerPro4.Core;

/// <summary>Para qué señal de entrada parece hecho un LUT (por su nombre y sus carpetas).</summary>
public enum LutInput { Unknown, SLog3, Rec709, VLog }

/// <summary>Filtro de la galería: «Todos», «Para S-Log3», «Para Rec.709», «Para V-Log».</summary>
public enum LutChip { All, SLog3, Rec709, VLog }

/// <summary>Un LUT de «Mi carpeta». <see cref="RelativeDir"/> es la subcarpeta respecto a la raíz ("" = la raíz).</summary>
public sealed record LutEntry(string Path, string RelativeDir, string Name, LutInput Input, DateTime Stamp, long Size);

public sealed class LutScanResult
{
    public string Root { get; init; } = "";
    public List<LutEntry> Entries { get; } = new();
    /// <summary>Carpetas que tienen al menos un LUT (los grupos de la galería).</summary>
    public int Groups => Entries.Select(e => e.RelativeDir).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    public int FoldersVisited { get; set; }
    public int FoldersSkipped { get; set; }
    public int Errors { get; set; }
    /// <summary>Se llegó al tope: hay más LUTs que los que se muestran.</summary>
    public bool Capped { get; set; }
    public double Ms { get; set; }
}

/// <summary>
/// La biblioteca de LUTs del usuario (p. ej. D:\Luts con 330 .cube en 60 subcarpetas): búsqueda recursiva con tope,
/// sin carpetas ocultas o del sistema y sin seguir enlaces (junctions / symlinks, que pueden dar vueltas), y la
/// clasificación por entrada (S-Log3, Rec.709, V-Log) que usan los filtros de la galería.
/// </summary>
public static class LutLibrary
{
    public const int DefaultCap = 2000;
    public const int MaxDepth = 16;

    /// <summary>
    /// Busca los .cube y .png debajo de <paramref name="root"/>. No lanza: lo que no se puede leer se cuenta en Errors.
    /// </summary>
    public static LutScanResult Scan(string root, int cap = DefaultCap, CancellationToken token = default)
    {
        var sw = Stopwatch.StartNew();
        root = System.IO.Path.GetFullPath(root);
        var res = new LutScanResult { Root = root };
        var opts = new EnumerationOptions
        {
            IgnoreInaccessible = true, RecurseSubdirectories = false, ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<(string Dir, int Depth)>();
        stack.Push((root, 0));
        while (stack.Count > 0 && !res.Capped)
        {
            token.ThrowIfCancellationRequested();
            var (dir, depth) = stack.Pop();
            if (!seen.Add(dir)) continue;
            res.FoldersVisited++;
            string rel = System.IO.Path.GetRelativePath(root, dir);
            if (rel == ".") rel = "";
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", opts).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if (!BuiltInLuts.IsLutFile(f.Name)) continue;
                    if (res.Entries.Count >= cap) { res.Capped = true; break; }
                    string name = System.IO.Path.GetFileNameWithoutExtension(f.Name);
                    res.Entries.Add(new LutEntry(f.FullName, rel, name, Classify(System.IO.Path.Combine(rel, f.Name)), f.LastWriteTimeUtc, f.Length));
                }
                if (depth >= MaxDepth) continue;
                var subs = new DirectoryInfo(dir).EnumerateDirectories("*", opts)
                    .OrderByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList(); // la pila los saca en orden
                foreach (var d in subs)
                {
                    if ((d.Attributes & FileAttributes.ReparsePoint) != 0) { res.FoldersSkipped++; continue; }
                    stack.Push((d.FullName, depth + 1));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { res.Errors++; }
        }
        res.Entries.Sort((a, b) =>
        {
            int c = CompareDirs(a.RelativeDir, b.RelativeDir);
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        });
        res.Ms = sw.Elapsed.TotalMilliseconds;
        return res;
    }

    /// <summary>La raíz primero; después las subcarpetas por nombre (cada parte de la ruta por su cuenta).</summary>
    public static int CompareDirs(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return a.Length.CompareTo(b.Length);
        var pa = Split(a); var pb = Split(b);
        for (int i = 0; i < Math.Min(pa.Length, pb.Length); i++)
        {
            int c = string.Compare(pa[i], pb[i], StringComparison.CurrentCultureIgnoreCase);
            if (c != 0) return c;
        }
        return pa.Length.CompareTo(pb.Length);
    }

    static string[] Split(string path) => path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Título del grupo: «PGS Slog3 Contemporary › Slog3»; la raíz lleva el nombre de la carpeta escogida.</summary>
    public static string GroupTitle(string relativeDir, string root)
    {
        if (relativeDir.Length == 0) return System.IO.Path.GetFileName(root.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : root;
        return string.Join(" › ", Split(relativeDir));
    }

    /// <summary>
    /// Para qué entrada parece hecho, mirando del nombre del archivo hacia afuera (la parte más cercana manda):
    /// «PGS Slog3 Contemporary\Rec 709\X.cube» es para Rec.709; «…\Slog3\X.cube» para S-Log3. Dentro de una misma parte,
    /// lo Log gana a «709» («Slog3 to Rec709» es para S-Log3: 709 es lo que sale).
    /// </summary>
    public static LutInput Classify(string relativePath)
    {
        var parts = Split(relativePath);
        for (int i = parts.Length - 1; i >= 0; i--)
        {
            string p = i == parts.Length - 1 ? System.IO.Path.GetFileNameWithoutExtension(parts[i]) : parts[i];
            var t = ClassifyPart(p);
            if (t != LutInput.Unknown) return t;
        }
        return LutInput.Unknown;
    }

    static LutInput ClassifyPart(string part)
    {
        var n = new System.Text.StringBuilder(part.Length);
        foreach (char ch in part.ToLowerInvariant()) if (ch is not (' ' or '-' or '_' or '.')) n.Append(ch);
        string s = n.ToString();
        if (s.Contains("slog") || s.Contains("sgamut")) return LutInput.SLog3;
        if (s.Contains("vlog") || s.Contains("vgamut")) return LutInput.VLog;
        if (s.Contains("709")) return LutInput.Rec709;
        return LutInput.Unknown;
    }

    public static bool Matches(LutEntry e, LutChip chip) => chip switch
    {
        LutChip.SLog3 => e.Input == LutInput.SLog3,
        LutChip.Rec709 => e.Input == LutInput.Rec709,
        LutChip.VLog => e.Input == LutInput.VLog,
        _ => true,
    };

    /// <summary>Cada palabra tiene que salir en el nombre o en la carpeta (sin mayúsculas ni acentos).</summary>
    public static bool MatchesSearch(string name, string relativeDir, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        var ci = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions o = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        foreach (var w in query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            if (ci.IndexOf(name, w, o) < 0 && ci.IndexOf(relativeDir, w, o) < 0) return false;
        return true;
    }

    /// <summary>
    /// El filtro con que abre la galería. Lo normal es sin LUT: la cámara entra en Rec.709 y un LUT es un look creativo,
    /// así que se abre en «Para Rec.709». Solo si la fuente ya tiene una conversión de Log (el S-Log3 o V-Log incluido,
    /// o un LUT de una carpeta de Log) se abre en esa entrada; con otra Log incluida (C-Log3, F-Log…), en «Todos».
    /// </summary>
    public static LutChip DefaultChip(string? currentLut, string? root)
    {
        if (string.IsNullOrWhiteSpace(currentLut)) return LutChip.Rec709;
        if (BuiltInLuts.Find(currentLut) is { } b)
            return b.Key switch
            {
                "slog3" => LutChip.SLog3,
                "vlog" => LutChip.VLog,
                _ => b.Group == BuiltInLut.GroupCamera ? LutChip.All : LutChip.Rec709,
            };
        string rel;
        try
        {
            string full = System.IO.Path.GetFullPath(currentLut);
            if (!string.IsNullOrEmpty(root) && full.StartsWith(System.IO.Path.GetFullPath(root).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                rel = System.IO.Path.GetRelativePath(root, full);
            else
            {
                var parent = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(full) ?? "");
                rel = System.IO.Path.Combine(parent, System.IO.Path.GetFileName(full));
            }
        }
        catch { rel = currentLut; }
        return Classify(rel) switch
        {
            LutInput.SLog3 => LutChip.SLog3,
            LutInput.VLog => LutChip.VLog,
            _ => LutChip.Rec709,
        };
    }
}
