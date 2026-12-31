using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>Un problema de la actualización con un mensaje para Marcos (ya traducido).</summary>
public sealed class UpdateException(string message) : Exception(message);

/// <summary>
/// Buscar, bajar, verificar y preparar una versión nueva (lo hace la app que está corriendo),
/// y abrir el actualizador: el StreamerPro4.exe de la versión nueva, ya descomprimido en %TEMP%.
/// </summary>
public static class Updater
{
    static readonly HttpClient CheckHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
    static readonly HttpClient DownloadHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>La versión de esta app (InformationalVersion sin el «+commit»).</summary>
    public static string CurrentVersion { get; } = ReadVersion();

    /// <summary>
    /// Copia de prueba (no salió de una etiqueta v4*): «PRUEBA · rama sp4-acciones · befe9ea». null en las publicadas.
    /// La pone StreamerPro4.csproj (AssemblyMetadata «SP4Prueba» con la rama).
    /// </summary>
    public static string? TestBuildLabel => TestBranch == null ? null : L.F("s.prueba.marca", TestBranch) + (TestCommit.Length > 0 ? " · " + TestCommit : "");

    /// <summary>La rama de una copia de prueba; null en las publicadas.</summary>
    public static string? TestBranch { get; } = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "SP4Prueba")?.Value;

    static string TestCommit
    {
        get
        {
            string full = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            int plus = full.IndexOf('+');
            string sha = plus > 0 ? full[(plus + 1)..] : "";
            return sha.Length > 7 ? sha[..7] : sha;
        }
    }

    static string ReadVersion()
    {
        string v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "4.0.0";
        int plus = v.IndexOf('+');
        return plus > 0 ? v[..plus] : v;
    }

    /// <summary>La carpeta donde está instalada la app (la de StreamerPro4.exe).</summary>
    public static string InstallDir => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory.TrimEnd('\\', '/');

    public static string WorkRoot => Path.Combine(Path.GetTempPath(), "StreamerPro4-actualizacion");

    /// <summary>La versión nueva, o null si ya está al día. Lanza si no hay red (quien llama decide si calla).</summary>
    public static async Task<ReleaseInfo?> CheckAsync(string? feed, CancellationToken ct)
    {
        string json = await UpdateFeed.ReadTextAsync(CheckHttp, feed ?? UpdateFeed.GitHubFeed, ct).ConfigureAwait(false);
        var r = UpdateFeed.SelectLatest(json);
        return r != null && SemVersion.IsNewer(r.Version, CurrentVersion) ? r : null;
    }

    /// <summary>
    /// Baja el zip a %TEMP%, lo verifica con el .sha256 publicado y lo descomprime. Devuelve la carpeta con la
    /// versión nueva lista. No toca la instalación: si algo falla aquí, todo sigue igual.
    /// </summary>
    public static async Task<string> PrepareAsync(ReleaseInfo r, IProgress<(long Done, long Total)> progress, Action<string> status, CancellationToken ct)
    {
        if (r.Sha256Url == null) throw new UpdateException(L.T("s.upd.sinsha"));
        string work = Path.Combine(WorkRoot, $"{Safe(r.Version)}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(work);
        _activeWork = work; // la limpieza de %TEMP% no la toca
        AppLog.Info($"Actualización a {r.Version}: bajando {r.ZipName} a {work}");

        string shaText = await UpdateFeed.ReadTextAsync(CheckHttp, r.Sha256Url, ct);
        string? expected = UpdateFeed.ParseSha256(shaText, r.ZipName);
        if (expected == null) throw new UpdateException(L.T("s.upd.sinsha"));

        string zip = Path.Combine(work, r.ZipName);
        var sw = Stopwatch.StartNew();
        var (sha, size) = await UpdateFeed.DownloadAsync(DownloadHttp, r.ZipUrl, zip, r.ZipSize, progress, ct);
        AppLog.Info($"Actualización: bajados {size / 1048576.0:0.0} MB en {sw.Elapsed.TotalSeconds:0.0} s; SHA-256 {sha}");

        status(L.T("s.upd.verificando"));
        string? problem = UpdateFeed.Verify(size, sha, r.ZipSize, expected);
        if (problem != null)
        {
            AppLog.Error($"Actualización: la descarga no pasó la verificación ({problem}; esperado {expected}). No se cambia nada.");
            TryDelete(work);
            throw new UpdateException(L.F("s.upd.verificacion", problem));
        }
        AppLog.Info("Actualización: SHA-256 correcto");

        status(L.T("s.upd.descomprimiendo"));
        string staging = Path.Combine(work, "nueva");
        sw.Restart();
        await Task.Run(() => ZipFile.ExtractToDirectory(zip, staging), ct);
        try { File.Delete(zip); } catch { }
        string? root = UpdateSwap.FindPackageRoot(staging);
        if (root == null)
        {
            AppLog.Error($"Actualización: el zip no trae {UpdateSwap.ExeName}");
            TryDelete(work);
            throw new UpdateException(L.F("s.upd.error", $"el paquete no trae {UpdateSwap.ExeName}"));
        }
        AppLog.Info($"Actualización: descomprimida en {sw.Elapsed.TotalSeconds:0.0} s en {root}");
        return root;
    }

    /// <summary>Abre el actualizador (la versión nueva) para que espere a que esta app cierre y cambie los archivos.</summary>
    public static void LaunchApplier(string packageRoot, AppOptions o)
    {
        string exe = Path.Combine(packageRoot, UpdateSwap.ExeName);
        string marker = Path.Combine(Path.GetDirectoryName(packageRoot.TrimEnd('\\', '/'))!, "arranco.txt");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = packageRoot };
        foreach (var a in new[] { "--apply-update", "--pid", Environment.ProcessId.ToString(), "--target", InstallDir, "--marker", marker,
                                  "--log-dir", Path.GetDirectoryName(AppLog.FilePath) ?? ConfigStore.DefaultDirectory() })
            psi.ArgumentList.Add(a);
        foreach (var a in RelaunchArgs(o)) { psi.ArgumentList.Add("--relaunch-arg"); psi.ArgumentList.Add(a); }
        using var p = Process.Start(psi) ?? throw new UpdateException(L.F("s.upd.error", "no abrió el actualizador"));
        AppLog.Info($"Actualización: actualizador abierto (PID {p.Id}); esta versión ({CurrentVersion}) cierra ahora");
    }

    /// <summary>Lo que la app instalada debe recibir al volver a abrir (las opciones que no son de un solo uso).</summary>
    static IEnumerable<string> RelaunchArgs(AppOptions o)
    {
        if (o.AutoTestUpdate) { yield return "--autotest-update-done"; yield return "--out"; yield return o.OutDir; }
        if (o.DataDir != null && !o.AutoTest) { yield return "--data-dir"; yield return o.DataDir; }
        if (o.ObsRoot != null) { yield return "--obs"; yield return o.ObsRoot; }
    }

    static volatile string? _activeWork;

    /// <summary>Borra las carpetas de trabajo viejas de %TEMP% (no la de una descarga en curso).</summary>
    public static void CleanupWork()
    {
        try
        {
            if (!Directory.Exists(WorkRoot)) return;
            foreach (var d in Directory.EnumerateDirectories(WorkRoot))
            {
                if (_activeWork != null && string.Equals(Path.GetFullPath(d), Path.GetFullPath(_activeWork), StringComparison.OrdinalIgnoreCase)) continue;
                // Una carpeta de menos de 10 minutos puede ser de otra ventana de la app que está actualizando.
                if (DateTime.UtcNow - Directory.GetCreationTimeUtc(d) < TimeSpan.FromMinutes(10) && !_afterUpdate) continue;
                TryDelete(d);
            }
        }
        catch { }
    }

    static bool _afterUpdate;
    /// <summary>Esta app vino de una actualización: su carpeta de trabajo (de hace segundos) ya se puede borrar.</summary>
    public static void MarkAfterUpdate() => _afterUpdate = true;

    static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    static string Safe(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_'));
}

/// <summary>
/// El actualizador (--apply-update): corre desde la versión nueva en %TEMP%, sin ventana.
/// Espera a que cierre la vieja, cambia los archivos (<see cref="UpdateSwap"/>), abre la nueva y espera su señal
/// de «arranqué». Si algo falla, vuelve a la versión anterior y la abre con --update-failed.
/// </summary>
public static class UpdateApplier
{
    public static int Run(AppOptions o)
    {
        AppLog.Open(o.LogDir ?? ConfigStore.DefaultDirectory());
        string me = Environment.ProcessPath ?? "";
        string package = Path.GetDirectoryName(me) ?? "";
        string? target = o.UpdateTarget?.TrimEnd('\\', '/');
        void Log(string s) => AppLog.Info(s);
        Log($"Actualizador {Updater.CurrentVersion}: de «{package}» a «{target}»");

        if (string.IsNullOrEmpty(target) || !File.Exists(Path.Combine(target, UpdateSwap.ExeName)))
        {
            AppLog.Error($"Actualizador: «{target}» no tiene {UpdateSwap.ExeName}; no se cambia nada");
            return 4;
        }
        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(package), StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Error("Actualizador: la carpeta nueva y la instalada son la misma; no se cambia nada");
            return 4;
        }
        string exe = Path.Combine(target, UpdateSwap.ExeName);

        // 1. Esperar a que la versión vieja cierre (suelta sus DLL).
        if (o.UpdatePid > 0)
        {
            try
            {
                using var old = Process.GetProcessById(o.UpdatePid);
                Log($"Actualizador: esperando a que cierre la versión anterior (PID {o.UpdatePid})");
                if (!old.WaitForExit(90_000))
                {
                    AppLog.Error("Actualizador: la versión anterior no cerró en 90 s; no se cambia nada");
                    return 5;
                }
            }
            catch (ArgumentException) { /* ya cerró */ }
        }
        Log("Actualizador: la versión anterior cerró");
        Thread.Sleep(700);

        // 2. Cambiar los archivos (con vuelta atrás si falla a medias).
        var r = UpdateSwap.Apply(target, package, Log);
        if (!r.Ok)
        {
            AppLog.Error($"Actualizador: no se pudo cambiar ({r.Error}); se abre la versión anterior");
            TryLaunch(exe, o.RelaunchArgs.Concat(["--update-failed", r.Error ?? "?"]));
            return 6;
        }

        // 3. Abrir la nueva y esperar su señal.
        string? marker = o.UpdateMarker;
        if (marker != null) try { File.Delete(marker); } catch { }
        Process? fresh = marker == null
            ? TryLaunch(exe, o.RelaunchArgs)
            : TryLaunch(exe, new[] { "--update-started", marker }.Concat(o.RelaunchArgs));
        if (fresh == null)
            return BackOut(target, exe, r, o, "Windows no dejó abrir la versión nueva");
        if (marker == null) { Log("Actualizador: listo (sin señal de arranque)"); return 0; }

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < TimeSpan.FromSeconds(150))
        {
            if (File.Exists(marker))
            {
                Log($"Actualizador: la versión nueva arrancó en {sw.Elapsed.TotalSeconds:0.0} s ({SafeRead(marker)}); listo");
                return 0;
            }
            if (fresh.HasExited)
            {
                if (File.Exists(marker)) continue; // escribió la señal justo antes de cerrar
                return BackOut(target, exe, r, o, $"la versión nueva se cerró al arrancar (código {fresh.ExitCode})");
            }
            Thread.Sleep(250);
        }
        Log("Actualizador: la versión nueva no avisó en 150 s pero sigue abierta; se deja así (el respaldo se borra cuando arranque bien)");
        return 0;
    }

    static int BackOut(string target, string exe, UpdateSwap.Result r, AppOptions o, string why)
    {
        AppLog.Error($"Actualizador: {why}; se vuelve a la versión anterior");
        string? problem = UpdateSwap.RollbackFromBackup(target, r.BackupDir!, r.Installed, s => AppLog.Info(s));
        if (problem != null) AppLog.Error($"Actualizador: al volver atrás: {problem}. El respaldo sigue en {r.BackupDir}");
        TryLaunch(exe, o.RelaunchArgs.Concat(["--update-failed", why]));
        return 8;
    }

    static Process? TryLaunch(string exe, IEnumerable<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" };
            foreach (var a in args) psi.ArgumentList.Add(a);
            var p = Process.Start(psi);
            AppLog.Info($"Actualizador: abierta {exe} (PID {p?.Id})");
            return p;
        }
        catch (Exception ex)
        {
            AppLog.Error($"Actualizador: no se pudo abrir {exe}", ex);
            return null;
        }
    }

    static string SafeRead(string p)
    {
        try { return File.ReadAllText(p).Trim(); } catch { return "?"; }
    }
}
