using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>
/// Diagnóstico del codificador: un solo archivo de texto (en el Escritorio) para que quien prueba con AMD o Intel lo
/// mande. Dice qué tarjetas hay, qué contestaron las pruebas de OBS, qué escogería «Automático», qué codificador usa cada
/// salida y, cada 5 s, el CPU, la tarjeta (3D y codificador de video) y los cuadros perdidos o saltados. También copia
/// las líneas del registro que tienen que ver con los codificadores (avisos de respaldo, errores de AMF o QSV).
/// <para>Apagado de fábrica: mientras no se prende no existe nada de esto (costo cero). Se escribe y se guarda línea por
/// línea, así que si la app se cae el archivo tiene todo hasta ese momento.</para>
/// </summary>
public sealed class EncoderDiagnostics : IDisposable
{
    public const int SampleSeconds = 5;
    // Lo que se copia del registro: codificadores, salidas, respaldos y cualquier error o aviso.
    static readonly Regex Interesting = new(@"amf|qsv|nvenc|x264|codificador|encoder|\[salida|\[grabaci|respaldo|ERROR|aviso\]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    readonly object _gate = new();
    StreamWriter? _w;
    readonly DiagTotals _totals = new();
    readonly GpuCounters? _gpu;
    readonly CpuTotal _cpu = new();
    readonly Action<string> _onLine;
    double _nextAt;

    public string FilePath { get; }
    public bool IsRunning { get; private set; }
    public int Samples => _totals.Samples;
    /// <summary>Lo que tardó la última muestra de la tarjeta (ms), para medir el costo del diagnóstico.</summary>
    public double LastGpuSampleMs { get; private set; }
    /// <summary>Las pruebas de OBS ya terminaron (autotest).</summary>
    public Task HardwareTests { get; private set; } = Task.CompletedTask;

    EncoderDiagnostics(string path, StreamWriter w)
    {
        FilePath = path;
        _w = w;
        IsRunning = true;
        _gpu = OperatingSystem.IsWindows() ? GpuCounters.TryCreate() : null;
        _onLine = line => { if (Interesting.IsMatch(line) && !line.Contains("[diag]")) Write("  registro: " + line); };
        AppLog.Line += _onLine;
    }

    /// <summary>Crea el archivo (null + error si no se puede).</summary>
    public static EncoderDiagnostics? Create(string folder, out string? error)
    {
        error = null;
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"StreamerPro4-diagnostico-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt");
            var w = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
            return new EncoderDiagnostics(path, w);
        }
        catch (Exception ex) { error = ex.Message; return null; }
    }

    /// <summary>El Escritorio (lo más fácil de encontrar para mandarlo); si no hay, Documentos.</summary>
    public static string DefaultFolder()
    {
        string d = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return string.IsNullOrEmpty(d) ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : d;
    }

    public void Write(string line)
    {
        lock (_gate)
        {
            try { _w?.WriteLine(AppLog.Redactor.Redact(line)); } catch { }
        }
    }

    public void Section(string title) { Write(""); Write("== " + title + " =="); }

    /// <summary>¿Toca otra muestra? (cada <see cref="SampleSeconds"/> s; la primera enseguida).</summary>
    public bool Due(double nowSeconds)
    {
        if (!IsRunning || nowSeconds < _nextAt) return false;
        _nextAt = nowSeconds + SampleSeconds;
        return true;
    }

    /// <summary>CPU de toda la PC y uso de la tarjeta (3D, codificador de video). Lento a veces: llamar fuera de la interfaz.</summary>
    public (double? TotalCpu, double? Gpu3d, double? GpuEncode) Measure()
    {
        double? cpu = _cpu.Sample();
        var sw = Stopwatch.StartNew();
        var (g3, ge) = _gpu?.Sample() ?? (null, null);
        LastGpuSampleMs = sw.Elapsed.TotalMilliseconds;
        return (cpu, g3, ge);
    }

    public void Add(DiagSample s)
    {
        if (!IsRunning) return;
        _totals.Add(s);
        Write(DiagTotals.FormatSample(s));
    }

    /// <summary>
    /// Corre las pruebas de OBS (obs-nvenc-test, obs-amf-test, obs-qsv-test: las mismas que corre libobs al cargar sus
    /// módulos) y escribe lo que dijeron. En segundo plano: cada una tiene 10 s como máximo.
    /// </summary>
    public Task RunHardwareTestsAsync(IEnumerable<string> folders)
    {
        var dirs = folders.Where(d => !string.IsNullOrEmpty(d)).Distinct().ToList();
        // Las tres a la vez (cada una 10 s como máximo): así terminan en 10 s aunque una se cuelgue.
        var tests = new[] { ("nvenc", "obs-nvenc-test.exe"), ("amf", "obs-amf-test.exe"), ("qsv", "obs-qsv-test.exe") }
            .Select(t => Task.Run(() => RunOne(dirs, t.Item1, t.Item2))).ToArray();
        HardwareTests = Task.WhenAll(tests).ContinueWith(t =>
        {
            Section("Pruebas de OBS (las mismas que corre libobs al arrancar)");
            if (t.Status == TaskStatus.RanToCompletion)
                foreach (var l in t.Result.SelectMany(x => x)) Write(l);
            Write("");
        });
        return HardwareTests;
    }

    static List<string> RunOne(List<string> dirs, string test, string exe)
    {
        var lines = new List<string>();
        string? path = dirs.Select(d => Path.Combine(d, exe)).FirstOrDefault(File.Exists);
        var sw = Stopwatch.StartNew();
        string? output = null, launchError = null;
        if (path == null) launchError = $"no está {exe} junto a la app";
        else
        {
            try { output = RunTest(path); }
            catch (Exception ex) { launchError = ex.Message; }
        }
        var v = HwTestVerdict.Parse(test, output, launchError);
        lines.Add($"{exe}: {(v.Supported ? "SÍ" : "no")} — {v.Detail} ({sw.ElapsedMilliseconds} ms)");
        if (!string.IsNullOrWhiteSpace(output))
            foreach (var l in output.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).Take(60))
                lines.Add("    " + l.Trim());
        return lines;
    }

    static string RunTest(string path)
    {
        var psi = new ProcessStartInfo(path)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(path)!,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("no arrancó");
        var outTask = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(10000))
        {
            try { p.Kill(true); } catch { }
            return "[error]\nstring=no terminó en 10 s\n";
        }
        return outTask.Wait(2000) ? outTask.Result : "";
    }

    /// <summary>Lo de la máquina: Windows, procesador, tarjetas y drivers.</summary>
    public static IEnumerable<string> MachineLines()
    {
        string v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        yield return $"Streamer Pro {v}";
        yield return $"Fecha: {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
        yield return $"Windows: {Environment.OSVersion.VersionString}{(Environment.Is64BitOperatingSystem ? " (64 bits)" : "")}";
        if (!OperatingSystem.IsWindows()) yield break;
        string cpu = "?";
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            cpu = (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "?";
        }
        catch { }
        yield return $"Procesador: {cpu} ({Environment.ProcessorCount} hilos)";
        foreach (var g in Gpus()) yield return "Tarjeta: " + g;
    }

    /// <summary>Las tarjetas de video que Windows tiene instaladas (nombre y versión del driver).</summary>
    static List<string> Gpus()
    {
        var list = new List<string>();
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            using var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return list;
            foreach (var name in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(name);
                if (k?.GetValue("DriverDesc") is not string desc) continue;
                string ver = k.GetValue("DriverVersion") as string ?? "?";
                string date = k.GetValue("DriverDate") as string ?? "";
                list.Add($"{desc} · driver {ver}{(date.Length > 0 ? $" ({date})" : "")}");
            }
        }
        catch (Exception ex) { list.Add($"(no se pudo leer: {ex.GetType().Name})"); }
        return list.Distinct().ToList();
    }

    /// <summary>Cierra el archivo con los totales.</summary>
    /// <param name="waitTestsMs">Cuánto esperar las pruebas de OBS si todavía corren (al cerrar la app, poco: no congelar la ventana).</param>
    public void Stop(IEnumerable<string>? extra = null, int waitTestsMs = 12000)
    {
        if (!IsRunning) return;
        IsRunning = false;
        AppLog.Line -= _onLine;
        // Las pruebas de OBS tardan 10 s como máximo (van a la vez): se esperan para no perder lo que digan.
        bool testsDone = false;
        try { testsDone = HardwareTests.Wait(waitTestsMs); } catch { testsDone = true; }
        if (!testsDone) Write("(las pruebas de OBS no terminaron a tiempo)");
        Section("Resumen");
        foreach (var l in _totals.Summary().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0)) Write(l);
        if (extra != null) foreach (var l in extra) Write(l);
        Write($"Fin: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        lock (_gate) { _w?.Dispose(); _w = null; }
        _gpu?.Dispose();
    }

    /// <summary>Abre el Explorador con el archivo marcado.</summary>
    public void Reveal()
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{FilePath}\"") { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Error("abrir diagnóstico", ex); }
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ CPU de toda la PC

    sealed class CpuTotal
    {
        long _idle, _kernel, _user;
        bool _has;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        public double? Sample()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                if (!GetSystemTimes(out long i, out long k, out long u)) return null;
                double? r = null;
                if (_has)
                {
                    long di = i - _idle, dk = k - _kernel, du = u - _user;   // kernel incluye el tiempo sin hacer nada
                    long total = dk + du;
                    if (total > 0) r = Math.Clamp(100.0 * (total - di) / total, 0, 100);
                }
                _idle = i; _kernel = k; _user = u; _has = true;
                return r;
            }
            catch { return null; }
        }
    }

    // ------------------------------------------------------------------ tarjeta (contadores «GPU Engine» de Windows)

    /// <summary>
    /// Uso de la tarjeta con los mismos contadores que el Administrador de tareas (PDH, «GPU Engine»): 3D y VideoEncode
    /// (el codificador de NVIDIA, AMD o Intel). Sin contadores (el runner del CI, Windows viejo) devuelve null.
    /// </summary>
    sealed class GpuCounters : IDisposable
    {
        IntPtr _query, _c3d, _cEnc;
        bool _primed;

        const uint PDH_FMT_DOUBLE = 0x00000200, PDH_FMT_NOCAP100 = 0x00008000;
        const uint PDH_MORE_DATA = 0x800007D2;

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string? source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);

        public static GpuCounters? TryCreate()
        {
            try
            {
                var g = new GpuCounters();
                if (PdhOpenQueryW(null, IntPtr.Zero, out g._query) != 0) return null;
                PdhAddEnglishCounterW(g._query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", IntPtr.Zero, out g._c3d);
                PdhAddEnglishCounterW(g._query, @"\GPU Engine(*engtype_VideoEncode)\Utilization Percentage", IntPtr.Zero, out g._cEnc);
                if (g._c3d == IntPtr.Zero && g._cEnc == IntPtr.Zero) { g.Dispose(); return null; }
                return g;
            }
            catch { return null; }
        }

        public (double? Gpu3d, double? GpuEncode) Sample()
        {
            try
            {
                if (_query == IntPtr.Zero || PdhCollectQueryData(_query) != 0) return (null, null);
                // Los contadores de uso son por intervalo: la primera lectura no vale.
                if (!_primed) { _primed = true; return (null, null); }
                return (Read(_c3d), Read(_cEnc));
            }
            catch { return (null, null); }
        }

        static double? Read(IntPtr counter)
        {
            if (counter == IntPtr.Zero) return null;
            uint size = 0;
            uint rc = PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out uint count, IntPtr.Zero);
            if (rc != PDH_MORE_DATA || size == 0) return GpuEngineUsage.Aggregate(Array.Empty<(string, double)>());
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, ref size, out count, buf) != 0) return null;
                // PDH_FMT_COUNTERVALUE_ITEM_W (x64): puntero al nombre (8) + { CStatus (4) + relleno (4) + double (8) } = 24 bytes.
                var items = new List<(string, double)>((int)count);
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = buf + i * 24;
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) ?? "";
                    uint status = (uint)Marshal.ReadInt32(item, 8);
                    double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                    if (status <= 1) items.Add((name, v)); // VALID_DATA o NEW_DATA
                }
                return GpuEngineUsage.Aggregate(items);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public void Dispose()
        {
            if (_query != IntPtr.Zero) { try { PdhCloseQuery(_query); } catch { } _query = IntPtr.Zero; }
        }
    }
}
