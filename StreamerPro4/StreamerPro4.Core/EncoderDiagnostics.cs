using System.Globalization;
using System.Text;

namespace StreamerPro4.Core;

/// <summary>
/// Lógica sin Windows del diagnóstico del codificador (el archivo que manda quien prueba con AMD o Intel): sumar el uso
/// de la tarjeta como el Administrador de tareas, leer lo que dicen las pruebas de OBS y llevar los totales.
/// </summary>
public static class GpuEngineUsage
{
    /// <summary>
    /// Uso de un tipo de motor de la tarjeta (3D, VideoEncode) a partir de las instancias del contador «GPU Engine»
    /// («pid_1234_luid_0x0_0x1_phys_0_eng_2_engtype_VideoEncode»): suma los procesos de cada motor y devuelve el motor más
    /// ocupado (lo mismo que hace el Administrador de tareas). 0–100; null si no hay instancias.
    /// </summary>
    public static double? Aggregate(IEnumerable<(string Instance, double Value)> items)
    {
        var perEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        bool any = false;
        foreach (var (inst, v) in items)
        {
            any = true;
            if (double.IsNaN(v) || v <= 0) continue;
            string key = inst;
            int l = inst.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            int e = inst.IndexOf("_engtype", StringComparison.OrdinalIgnoreCase);
            if (l >= 0 && e > l) key = inst[l..e];
            perEngine[key] = perEngine.TryGetValue(key, out var acc) ? acc + v : v;
        }
        if (!any) return null;
        return perEngine.Count == 0 ? 0 : Math.Clamp(perEngine.Values.Max(), 0, 100);
    }
}

/// <summary>Lo que dijo una prueba de OBS (obs-nvenc-test, obs-amf-test, obs-qsv-test).</summary>
public sealed record HwTestVerdict(string Test, bool Supported, string Detail)
{
    /// <summary>
    /// Lee la salida (formato ini) de la prueba. AMF: algún adaptador con is_amd=true y supports_avc=true. QSV: algún
    /// adaptador con is_intel=true. NVENC: nvenc_devices mayor que 0 y sin «reason=». «[error] string=…» = no.
    /// </summary>
    public static HwTestVerdict Parse(string test, string? output, string? launchError = null)
    {
        if (launchError != null) return new(test, false, launchError);
        if (string.IsNullOrWhiteSpace(output)) return new(test, false, "no dijo nada (¿se cayó?)");
        var sections = new List<(string Name, Dictionary<string, string> Kv)>();
        Dictionary<string, string>? cur = null;
        foreach (var raw in output.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections.Add((line[1..^1], cur));
                continue;
            }
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            if (cur == null) { cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); sections.Add(("", cur)); }
            cur[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        var err = sections.FirstOrDefault(s => s.Name.Equals("error", StringComparison.OrdinalIgnoreCase));
        if (err.Kv != null) return new(test, false, err.Kv.TryGetValue("string", out var m) ? m : "error");

        bool True(Dictionary<string, string> kv, string k) => kv.TryGetValue(k, out var v) && v.Equals("true", StringComparison.OrdinalIgnoreCase);
        var adapters = sections.Where(s => int.TryParse(s.Name, out _)).ToList();
        switch (test)
        {
            case "amf":
            {
                var ok = adapters.Where(a => True(a.Kv, "is_amd") && True(a.Kv, "supports_avc")).Select(a => a.Name).ToList();
                return ok.Count > 0
                    ? new(test, true, $"adaptador {string.Join(", ", ok)}: AMD con H.264")
                    : new(test, false, adapters.Count == 0 ? "ningún adaptador" : $"{adapters.Count} adaptador(es), ninguno AMD con H.264");
            }
            case "qsv":
            {
                var ok = adapters.Where(a => True(a.Kv, "is_intel")).Select(a => a.Name + (True(a.Kv, "is_dgpu") ? " (Arc)" : "")).ToList();
                return ok.Count > 0
                    ? new(test, true, $"adaptador {string.Join(", ", ok)}: Intel")
                    : new(test, false, adapters.Count == 0 ? "ningún adaptador" : $"{adapters.Count} adaptador(es), ninguno Intel");
            }
            default:
            {
                var all = sections.SelectMany(s => s.Kv).GroupBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);
                int n = all.TryGetValue("nvenc_devices", out var d) && int.TryParse(d, out var x) ? x : 0;
                bool ok = all.TryGetValue("nvenc_supported", out var sup) ? sup.Equals("true", StringComparison.OrdinalIgnoreCase) : n > 0 && !all.ContainsKey("reason");
                if (ok) return new(test, true, $"{Math.Max(n, 1)} tarjeta(s) con NVENC");
                return new(test, false, all.TryGetValue("reason", out var reason) ? reason : "sin tarjetas con NVENC");
            }
        }
    }
}

/// <summary>Una muestra del diagnóstico (cada pocos segundos).</summary>
public sealed record DiagSample(
    DateTime At,
    string State,
    double? AppCpuPct,
    double? TotalCpuPct,
    double? Gpu3dPct,
    double? GpuEncodePct,
    double RenderFps,
    uint LaggedFrames,
    uint SkippedFrames,
    uint EncodedFrames,
    IReadOnlyList<DiagOutput> Outputs);

/// <summary>Una salida en la muestra: «transmisión horizontal», con qué codificador, a cuánto y cuántos cuadros perdió.</summary>
public sealed record DiagOutput(string Name, string Encoder, double Kbps, int Dropped, int Frames, uint? Skipped = null);

/// <summary>Formato del archivo y los totales del final.</summary>
public sealed class DiagTotals
{
    int _n, _cpuN;
    double _cpuSum, _cpuTotalSum;
    public int Samples => _n;
    public double? MaxGpu3d { get; private set; }
    public double? MaxGpuEncode { get; private set; }
    public double? MaxAppCpu { get; private set; }
    public double? AvgAppCpu => _cpuN == 0 ? null : _cpuSum / _cpuN;
    public double? AvgTotalCpu => _cpuN == 0 ? null : _cpuTotalSum / _cpuN;
    public double MinFps { get; private set; } = double.MaxValue;
    public uint LastLagged { get; private set; }
    public uint LastSkipped { get; private set; }
    public uint LastEncoded { get; private set; }
    /// <summary>Lo último de cada salida (para el resumen).</summary>
    public Dictionary<string, DiagOutput> LastOutputs { get; } = new();

    static double? Max(double? a, double? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);

    public void Add(DiagSample s)
    {
        _n++;
        MaxGpu3d = Max(MaxGpu3d, s.Gpu3dPct);
        MaxGpuEncode = Max(MaxGpuEncode, s.GpuEncodePct);
        MaxAppCpu = Max(MaxAppCpu, s.AppCpuPct);
        if (s.AppCpuPct is { } c && s.TotalCpuPct is { } t) { _cpuN++; _cpuSum += c; _cpuTotalSum += t; }
        if (s.RenderFps > 0) MinFps = Math.Min(MinFps, s.RenderFps);
        LastLagged = s.LaggedFrames; LastSkipped = s.SkippedFrames; LastEncoded = s.EncodedFrames;
        foreach (var o in s.Outputs) LastOutputs[o.Name] = o;
    }

    static string P(double? v) => v == null ? "—" : v.Value.ToString("0.0", CultureInfo.InvariantCulture) + " %";

    public static string FormatSample(DiagSample s)
    {
        var sb = new StringBuilder();
        sb.Append(s.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append(" | ").Append(s.State);
        sb.Append(" | CPU app ").Append(P(s.AppCpuPct)).Append(", total ").Append(P(s.TotalCpuPct));
        sb.Append(" | GPU 3D ").Append(P(s.Gpu3dPct)).Append(", codificador ").Append(P(s.GpuEncodePct));
        sb.Append(" | lienzo ").Append(s.RenderFps.ToString("0.0", CultureInfo.InvariantCulture)).Append(" fps, retrasados ").Append(s.LaggedFrames)
          .Append(", saltados por el codificador ").Append(s.SkippedFrames).Append('/').Append(s.EncodedFrames);
        foreach (var o in s.Outputs)
        {
            sb.Append(" | ").Append(o.Name).Append(": ").Append(o.Encoder).Append(", ")
              .Append(o.Kbps.ToString("0", CultureInfo.InvariantCulture)).Append(" kbps, perdidos ").Append(o.Dropped).Append('/').Append(o.Frames);
            if (o.Skipped is { } sk) sb.Append(", saltados ").Append(sk);
        }
        return sb.ToString();
    }

    public string Summary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Muestras: {Samples}");
        sb.AppendLine($"CPU de la app: promedio {P(AvgAppCpu)}, máximo {P(MaxAppCpu)}; CPU de toda la PC: promedio {P(AvgTotalCpu)}");
        sb.AppendLine($"Tarjeta: 3D máximo {P(MaxGpu3d)}, codificador de video máximo {P(MaxGpuEncode)}");
        sb.AppendLine($"Lienzo: fps mínimo {(MinFps == double.MaxValue ? "—" : MinFps.ToString("0.0", CultureInfo.InvariantCulture))}, cuadros retrasados {LastLagged}, saltados por el codificador {LastSkipped} de {LastEncoded}");
        foreach (var o in LastOutputs.Values)
            sb.AppendLine($"{o.Name}: {o.Encoder}, perdidos {o.Dropped} de {o.Frames}{(o.Skipped is { } s ? $", saltados {s}" : "")}");
        return sb.ToString();
    }
}
