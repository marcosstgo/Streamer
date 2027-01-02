using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using StreamerPro4.Core;
using StreamerPro4.Core.Diagnostics;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Informes de diagnóstico del lado de la app: la marca de «sesión abierta», el resumen de la sesión y lo que se junta
/// para el informe. Nada de esto corre mientras no se abre «Enviar informe» (salvo escribir y borrar la marca al abrir
/// y cerrar la app).
/// </summary>
public static class ReportService
{
    public static SessionDiagnostics Session { get; } = new();
    /// <summary>La sesión anterior que no cerró bien (se encontró su marca al abrir), o null.</summary>
    public static SessionInfo? UncleanSession { get; private set; }
    public static AppOptions? Options { get; private set; }
    static string? _dataDir;

    /// <summary>Al abrir: mira si la vez anterior se cerró sola y deja la marca de esta sesión.</summary>
    public static void BeginSession(string dataDir, AppOptions options)
    {
        Options = options;
        _dataDir = dataDir;
        UncleanSession = SessionMarker.FindUnclean(dataDir, IsRunning);
        if (UncleanSession != null)
        {
            var u = UncleanSession;
            AppLog.Warn($"La sesión anterior no cerró bien: versión {u.Version}, abierta {u.StartedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} (proceso {u.Pid})");
            Session.Add("cierre-anterior", $"La sesión anterior (versión {u.Version}, abierta {u.StartedUtc.ToLocalTime():yyyy-MM-dd HH:mm}) no cerró bien");
            // Qué anotó Windows: fuera del hilo de la interfaz, y solo cuando hubo un cierre así.
            _ = Task.Run(() =>
            {
                foreach (var c in WindowsNotes(u).Notes)
                {
                    AppLog.Warn($"Windows anotó de ese cierre: {c.Line}");
                    Session.Add("cierre-anterior", $"Windows anotó: {c.Line}");
                }
            });
        }
        using var me = Process.GetCurrentProcess();
        SessionMarker.Write(dataDir, new SessionInfo(me.Id, me.StartTime.ToUniversalTime(), Updater.CurrentVersion));
        Obs.ObsCameraAside.Faulted += OnCameraFault;
    }

    /// <summary>
    /// La cámara aparte falló (la app sigue): queda en el informe y, si se cayó, también lo que Windows anotó: qué archivo fue.
    /// Windows tarda un momento en anotarlo.
    /// </summary>
    static void OnCameraFault(Obs.CameraAsideFault f)
    {
        Session.Add("camara", f.Text);
        if (!f.Crashed) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(3000);
            var (notes, _) = WindowsNotes(new SessionInfo(f.Pid, f.StartedUtc, ""), Obs.ObsCameraAside.HelperName, DateTime.UtcNow);
            foreach (var c in notes)
            {
                AppLog.Warn($"Windows anotó del programa de la cámara (proceso {f.Pid}): {c.Line}");
                Session.Add("camara", $"Windows anotó: {c.Line}");
            }
            if (notes.Count == 0) AppLog.Info($"Windows no anotó nada del programa de la cámara (proceso {f.Pid})");
        });
    }

    /// <summary>Al cerrar bien (OnExit).</summary>
    public static void EndSession()
    {
        if (_dataDir == null) return;
        SessionMarker.Clear(_dataDir, Environment.ProcessId);
    }

    /// <summary>Para el autotest: deja una marca de una sesión que «se cayó» (proceso que ya no existe).</summary>
    public static void PlantUncleanForTest(string dataDir, string version) =>
        SessionMarker.Write(dataDir, new SessionInfo(int.MaxValue - 7, DateTime.UtcNow.AddMinutes(-5), version));

    static bool IsRunning(SessionInfo s)
    {
        if (s.Pid <= 0 || s.Pid == Environment.ProcessId) return false;
        try
        {
            using var p = Process.GetProcessById(s.Pid);
            using var me = Process.GetCurrentProcess();
            // El mismo programa y empezó cuando dice la marca (si no, Windows reusó el número de proceso).
            return p.ProcessName.Equals(me.ProcessName, StringComparison.OrdinalIgnoreCase)
                && Math.Abs((p.StartTime.ToUniversalTime() - s.StartedUtc).TotalSeconds) < 10;
        }
        catch { return false; }
    }

    public static string ReportUrl(AppSettings? s) => Options?.ReportUrl ?? s?.ReportUrl ?? AppSettings.DefaultReportUrl;

    public static string LogPath => AppLog.FilePath ?? Path.Combine(ConfigStore.DefaultDirectory(), "sp4.log");

    // ================================================================ lo que se junta

    /// <summary>Formato, lienzo, plataforma (sin canal ni clave) y fuentes por tipo. En el hilo de la interfaz.</summary>
    public static JsonObject Setup(StudioViewModel? vm, AppSettings s)
    {
        var o = new JsonObject
        {
            ["idioma"] = s.Language,
            ["formato"] = s.Format,
            ["plataforma"] = s.Platform ?? "(de ajustes viejos)",
            ["destino_vertical"] = s.VerticalPlatform,
            ["lienzo"] = $"{s.Width}x{s.Height}@{s.Fps}",
            ["bitrate_kbps"] = s.BitrateKbps,
            ["bitrate_vertical_kbps"] = s.VerticalBitrateKbps,
            ["audio_kbps"] = s.AudioBitrateKbps,
            ["codificador"] = s.Encoder,
            ["reconectar"] = s.Reconnect,
            ["calidad_automatica"] = s.AutoQuality,
            ["vista_previa"] = s.PreviewEnabled,
            ["grabar"] = new JsonObject { ["que"] = s.RecordWhat, ["al_salir_en_vivo"] = s.RecordOnLive, ["clips"] = s.ClipCanvas, ["clip_segundos"] = s.ClipSeconds },
            ["plataformas_con_clave"] = s.ProtectedKeys.Count,
        };
        if (vm == null) return o;
        o["motor"] = vm.EngineState.ToString();
        if (vm.Engine != null)
        {
            o["libobs"] = vm.Engine.Version;
            o["codificadores_disponibles"] = new JsonArray(vm.Engine.EncoderTypes.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray());
            o["modulos"] = new JsonArray(vm.Engine.LoadedModules.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray());
        }
        o["escenas"] = vm.Scenes.Count;
        var kinds = new JsonObject();
        foreach (var g in vm.Scenes.SelectMany(sc => sc.Sources).GroupBy(x => x.Config.Kind.ToString()).OrderBy(g => g.Key))
            kinds[g.Key] = g.Count();
        o["fuentes_por_tipo"] = kinds;
        o["fuentes_con_estilo"] = vm.Scenes.SelectMany(sc => sc.Sources).Count(x => x.Config.Style != null);
        o["canales_de_audio"] = vm.Mixer.Count;
        return o;
    }

    /// <summary>Estado y números de la transmisión ahora, la última, y el resumen de la sesión con sus eventos.</summary>
    public static JsonObject Stats(StudioViewModel? vm)
    {
        var o = new JsonObject();
        if (vm != null)
        {
            o["estado"] = vm.LiveState.ToString();
            o["vertical"] = vm.VerticalState.ToString();
            o["ahora"] = new JsonObject
            {
                ["kbps"] = vm.KbpsText, ["perdidos"] = vm.DroppedText, ["perdidos_pct"] = vm.DroppedPctText,
                ["fps"] = vm.FpsText, ["cpu"] = vm.CpuText, ["retraso"] = vm.LaggedTotal > 0 ? $"{vm.LaggedTotal} con retraso" : "", ["aviso_retraso"] = vm.LagText, ["codificador"] = vm.EncoderText,
            };
            if (vm.LastTotals is { } t)
                o["ultima"] = new JsonObject
                {
                    ["segundos"] = Math.Round(t.Duration.TotalSeconds),
                    ["mb"] = Math.Round(t.Bytes / 1048576.0, 1),
                    ["cuadros"] = t.Frames,
                    ["perdidos"] = t.Dropped,
                    ["codificador"] = t.Encoder,
                };
            o["contexto"] = vm.ContextLine();
        }
        o["errores_en_registro"] = AppLog.ErrorCount;
        o["sesion"] = Session.ToJson();
        return o;
    }

    /// <summary>Windows, procesador, memoria, tarjetas de video y su driver (del registro de Windows: rápido, sin WMI).</summary>
    public static JsonObject SystemInfo()
    {
        var o = new JsonObject
        {
            ["windows"] = WindowsName(),
            ["arquitectura"] = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture.ToString(),
            ["dotnet"] = Environment.Version.ToString(),
            ["nucleos"] = Environment.ProcessorCount,
            ["memoria_gb"] = Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0, 1),
            ["memoria_app_mb"] = Math.Round(Environment.WorkingSet / 1048576.0),
        };
        if (!OperatingSystem.IsWindows()) return o;
        try
        {
            using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (cpu?.GetValue("ProcessorNameString") is string name) o["procesador"] = name.Trim();
        }
        catch { }
        var gpus = new JsonArray();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var sub in cls?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                if (sub.Length != 4 || !sub.All(char.IsDigit)) continue;
                try
                {
                    using var k = cls!.OpenSubKey(sub);
                    if (k?.GetValue("DriverDesc") is not string desc) continue;
                    gpus.Add(new JsonObject
                    {
                        ["nombre"] = desc,
                        ["driver"] = k.GetValue("DriverVersion") as string ?? "?",
                        ["fecha_driver"] = k.GetValue("DriverDate") as string ?? "?",
                        ["fabricante"] = k.GetValue("ProviderName") as string ?? "?",
                    });
                }
                catch { }
            }
        }
        catch { }
        o["tarjetas_de_video"] = gpus;
        try
        {
            var (areas, _) = ScreenAreas.WorkAreas();
            o["pantallas"] = new JsonArray(areas.Select(a => (JsonNode?)JsonValue.Create($"{a.Width}x{a.Height}")).ToArray());
        }
        catch { }
        return o;
    }

    static string WindowsName()
    {
        var v = Environment.OSVersion.Version;
        if (!OperatingSystem.IsWindows()) return Environment.OSVersion.ToString();
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string product = k?.GetValue("ProductName") as string ?? "Windows";
            // Windows 11 sigue diciendo «Windows 10» en ProductName: se sabe por el número de compilación.
            if (v.Build >= 22000) product = product.Replace("Windows 10", "Windows 11");
            string display = k?.GetValue("DisplayVersion") as string ?? "";
            object? ubr = k?.GetValue("UBR");
            return $"{product} {display} ({v.Major}.{v.Minor}.{v.Build}{(ubr != null ? "." + ubr : "")})".Replace("  ", " ");
        }
        catch { return $"Windows {v}"; }
    }

    /// <summary>
    /// Las claves que hay en esta PC, para tacharlas tal cual: las de cada plataforma (descifradas aquí, solo en
    /// memoria), cualquier otra cifrada («Protected…») o con «Token», «Secret» o «Password» en el nombre (p. ej. el
    /// token del control del Stream Deck), y las que la app ya registró.
    /// </summary>
    public static List<string> KnownSecrets(AppSettings s)
    {
        var list = new List<string>(AppLog.Redactor.Secrets);
        foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            string n = p.Name;
            bool isProtected = n.StartsWith("Protected", StringComparison.Ordinal);
            bool isSecretName = n.Contains("Token", StringComparison.OrdinalIgnoreCase) || n.Contains("Secret", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Password", StringComparison.OrdinalIgnoreCase);
            if (!isProtected && !isSecretName) continue;
            object? v;
            try { v = p.GetValue(s); } catch { continue; }
            IEnumerable<string> values = v switch
            {
                string str => new[] { str },
                IDictionary<string, string> d => d.Values,
                _ => Array.Empty<string>(),
            };
            foreach (var raw in values)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                list.Add(raw); // el texto cifrado también (no dice nada, pero no hace falta mandarlo)
                if (OperatingSystem.IsWindows())
                {
                    string plain = SecretProtector.Unprotect(raw);
                    if (plain.Length > 0) list.Add(plain);
                }
            }
        }
        return list;
    }

    public static ReportRedactor Redactor(AppSettings s) =>
        new(KnownSecrets(s), Environment.UserName, Environment.MachineName);

    /// <summary>La sesión que se cayó y lo que Windows anotó de ella. Lee el registro de Windows: fuera del hilo de la interfaz.</summary>
    public static JsonObject? CrashInfo(SessionInfo? u)
    {
        if (u == null) return null;
        var (notes, error) = WindowsNotes(u);
        var o = new JsonObject
        {
            ["version"] = u.Version,
            ["abierta"] = u.StartedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            // Vacío = Windows no anotó nada: la cerraron desde afuera (Administrador de tareas), se apagó la PC…
            ["windows"] = new JsonArray(notes.Select(c => (JsonNode?)c.ToJson()).ToArray()),
        };
        if (error != null) o["windows_error"] = error; // no se pudo saber: no es lo mismo que «nada»
        return o;
    }

    /// <summary>Lo que Windows anotó de esa sesión. Se lee cada vez: Windows puede tardar unos segundos en anotarlo.</summary>
    static (List<WindowsCrash> Notes, string? Error) WindowsNotes(SessionInfo u)
    {
        using var me = Process.GetCurrentProcess();
        return WindowsNotes(u, Path.GetFileName(Environment.ProcessPath) ?? "StreamerPro4.exe", me.StartTime.ToUniversalTime().AddMinutes(1));
    }

    static (List<WindowsCrash> Notes, string? Error) WindowsNotes(SessionInfo u, string exe, DateTime until)
    {
        if (u.Pid <= 0) return (new(), "marca de sesión dañada");
        try
        {
            using var log = new EventLogReader(new EventLogQuery("Application", PathType.LogName, WindowsCrash.Query(u.StartedUtc.AddSeconds(-5), until)) { ReverseDirection = true });
            var found = new List<WindowsCrash>();
            for (int i = 0; i < 500 && log.ReadEvent() is { } e; i++)
                using (e) if (WindowsCrash.Parse(e.ToXml()) is { } c) found.Add(c);
            return (WindowsCrash.Of(u, exe, found, until), null);
        }
        catch (Exception ex)
        {
            AppLog.Info($"No se pudo leer lo que Windows anotó del cierre ({ex.GetType().Name})");
            return (new(), ex.GetType().Name);
        }
    }

    /// <summary>Hora en que abrió la sesión que se cayó, igual en cualquier idioma y región.</summary>
    public static string When(SessionInfo s) => s.StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
}
