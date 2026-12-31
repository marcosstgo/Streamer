using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>Un efecto recomendado: se baja de la página de su autor, siempre la misma versión y con su huella.</summary>
public sealed record VstOffer(string PluginId, string Name, string TextKey, string Url, string Sha256, string Site);

/// <summary>
/// Los efectos VST3 de la PC. Cada archivo se mira en un programa aparte y con tiempo límite (como el buscador de OBS, pero uno
/// por uno): si uno se tranca o se cierra de golpe, los demás salen igual.
/// </summary>
public sealed class VstLibrary
{
    public static readonly VstOffer[] Offers =
    {
        new("ABCDEF019182FAEB5A6C697545717532", "ZL Equalizer 2", "s.vst.zleq",
            "https://github.com/ZL-Audio/ZLEqualizer/releases/download/1.4.2/ZL.Equalizer.2-1.4.2-Windows-x86-64.msi",
            "FD890296DB3887443D9A0DC1133DF80B0B0C504D94DC30BCD4CB85A57FFAD4A9", "https://github.com/ZL-Audio/ZLEqualizer"),
        new("ABCDEF019182FAEB5A6C6975436F6D70", "ZL Compressor", "s.vst.zlcomp",
            "https://github.com/ZL-Audio/ZLCompressor/releases/download/0.6.1/ZL.Compressor-0.6.1-Windows-x86-64.msi",
            "4E6E14DA03CBD4513D890FAC01889982E3CD96B2CDEB73678507A09B0C463F7F", "https://github.com/ZL-Audio/ZLCompressor"),
    };

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    readonly string _scanner, _cacheFile;
    /// <summary>Donde quedan los recomendados: junto a los datos de la app, sin tocar Archivos de programa.</summary>
    public string OwnFolder { get; }
    public List<string> Folders { get; }

    public VstLibrary(string obsRoot, string dataDir)
    {
        _scanner = Path.Combine(obsRoot, "core", "sp-vst3", "sp-vst3-lista.exe");
        _cacheFile = Path.Combine(dataDir, "vst3.json");
        OwnFolder = Path.Combine(dataDir, "vst3");
        Folders = new()
        {
            OwnFolder,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles), "VST3"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Common", "VST3"),
        };
    }

    public bool Available => File.Exists(_scanner);

    /// <summary>Los efectos de la PC y cuántos archivos no sirvieron. <paramref name="again"/>: vuelve a mirar los que fallaron.</summary>
    public Task<(List<VstPlugin> Plugins, int Bad)> ScanAsync(bool again = false, CancellationToken stop = default) => Task.Run(async () =>
    {
        var cache = VstCache.Load(_cacheFile);
        var files = VstFiles.Find(Folders).Where(f => { stop.ThrowIfCancellationRequested(); return VstFiles.Binary(f) != null; }).ToList();
        using var turns = new SemaphoreSlim(3);
        var entries = await Task.WhenAll(files.Select(async f =>
        {
            string stamp = VstFiles.Stamp(f);
            if (cache.Files.TryGetValue(f, out var known) && known.Stamp == stamp && !(again && known.Plugins == null)) return (f, known);
            await turns.WaitAsync(stop);
            try { return (f, new VstCache.Entry(stamp, await LookAsync(f, stop))); }
            finally { turns.Release(); }
        }));
        new VstCache { Files = entries.ToDictionary(e => e.f, e => e.Item2) }.Save(_cacheFile);
        // El mismo efecto en dos carpetas sale una vez: gana la primera.
        var plugins = entries.SelectMany(e => e.Item2.Plugins ?? new()).DistinctBy(p => p.Id).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return (plugins, entries.Count(e => e.Item2.Plugins == null));
    });

    async Task<List<VstPlugin>?> LookAsync(string file, CancellationToken stop)
    {
        var psi = new ProcessStartInfo(_scanner) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        psi.ArgumentList.Add(file);
        try
        {
            using var p = Process.Start(psi)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            var text = p.StandardOutput.ReadToEndAsync(limit.Token);
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { p.Kill(true); stop.ThrowIfCancellationRequested(); }
            var list = p.HasExited && p.ExitCode == 0 ? VstFiles.Parse(await text, file) : null;
            if (list == null) AppLog.Warn($"VST3: «{Path.GetFileName(file)}» no se pudo abrir");
            return list;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or OperationCanceledException && !stop.IsCancellationRequested)
        {
            AppLog.Warn($"VST3: «{Path.GetFileName(file)}»: {ex.Message}");
            return null;
        }
    }

    /// <summary>Baja un recomendado, comprueba su huella y saca solo el .vst3 (no instala nada en Windows). Lanza si algo falla.</summary>
    public Task InstallAsync(VstOffer o, CancellationToken stop = default) => Task.Run(async () =>
    {
        string tmp = Directory.CreateTempSubdirectory("sp4-vst3-").FullName;
        try
        {
            string msi = Path.Combine(tmp, "efecto.msi"), dir = Path.Combine(tmp, "x");
            await using (var to = File.Create(msi))
            await using (var from = await Http.GetStreamAsync(o.Url, stop)) await from.CopyToAsync(to, stop);
            await using (var f = File.OpenRead(msi))
                if (Convert.ToHexString(await SHA256.HashDataAsync(f)) != o.Sha256) throw new InvalidDataException("la huella del archivo no es la esperada");
            Directory.CreateDirectory(dir);
            using var p = Process.Start(new ProcessStartInfo("msiexec.exe", $"/a \"{msi}\" /qn TARGETDIR=\"{dir}\"") { UseShellExecute = false })!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromMinutes(2));
            try { await p.WaitForExitAsync(limit.Token); }
            catch (OperationCanceledException) { p.Kill(true); await p.WaitForExitAsync(CancellationToken.None); throw; } // que suelte los archivos antes de borrarlos
            if (p.ExitCode != 0) throw new InvalidDataException($"msiexec terminó con {p.ExitCode}");
            string bundle = Directory.GetDirectories(dir, "*.vst3", SearchOption.AllDirectories).First();
            string dest = Path.Combine(OwnFolder, Path.GetFileName(bundle));
            stop.ThrowIfCancellationRequested();
            var cache = VstCache.Load(_cacheFile); // que el buscador lo mire de nuevo, aunque antes no sirviera
            if (cache.Files.Remove(dest)) cache.Save(_cacheFile);
            foreach (var f in Directory.GetFiles(bundle, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(dest, Path.GetRelativePath(bundle, f));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(f, to, true);
            }
            AppLog.Info($"VST3: «{o.Name}» instalado desde {o.Url}");
        }
        finally { try { Directory.Delete(tmp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    });
}
