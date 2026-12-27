using System.IO;
using System.Text.RegularExpressions;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Codificador: «Automático» en el runner (sin tarjeta) cae a x264 sin errores; el respaldo por salida (el vertical pide
/// AMF, que el runner no tiene, y sigue con x264 sin tocar el horizontal); y el archivo del diagnóstico.
/// </summary>
public sealed partial class AutoTest
{
    static readonly Regex EncoderError = new(@"\[(obs|app) ERROR\].*(amf|qsv|nvenc|x264|encoder|codificador)", RegexOptions.IgnoreCase);
    int _encoderErrors;
    Action<string>? _encoderErrorWatch;
    readonly List<string> _encoderErrorLines = new();

    /// <summary>Lo que registró libobs y lo que escoge «Automático». Empieza a contar errores de codificadores.</summary>
    void CheckEncoderDetection()
    {
        var types = _vm.Engine?.EncoderTypes ?? (IReadOnlyList<string>)Array.Empty<string>();
        string auto = EncoderChoice.Pick(types, EncoderChoice.Auto);
        bool anyHw = types.Any(EncoderChoice.IsHardware);
        _result["codificador_auto"] = new
        {
            escogido = auto,
            hay_tarjeta = anyHw,
            opciones_en_ajustes = EncoderChoice.AvailablePreferences(types),
            cadena = EncoderChoice.Chain(types, EncoderChoice.Auto),
        };
        AppLog.Info($"Autotest codificador: «Automático» escoge {auto} (tarjeta: {(anyHw ? "sí" : "no")}); opciones {string.Join(", ", EncoderChoice.AvailablePreferences(types))}");
        if (!anyHw && auto != EncoderChoice.X264) _failures.Add($"codificador: sin tarjeta «Automático» escogió {auto} y no obs_x264");
        _encoderErrorWatch = line =>
        {
            if (!EncoderError.IsMatch(line)) return;
            Interlocked.Increment(ref _encoderErrors);
            lock (_encoderErrorLines) if (_encoderErrorLines.Count < 10) _encoderErrorLines.Add(line);
        };
        AppLog.Line += _encoderErrorWatch;
    }

    /// <summary>Después de la primera transmisión («Automático»): usó lo escogido, sin respaldo ni errores de codificador.</summary>
    void CheckAutoEncoderResult(string? used)
    {
        if (_encoderErrorWatch != null) AppLog.Line -= _encoderErrorWatch;
        var types = _vm.Engine?.EncoderTypes ?? (IReadOnlyList<string>)Array.Empty<string>();
        string auto = EncoderChoice.Pick(types, EncoderChoice.Auto);
        _result["codificador_auto_resultado"] = new { usado = used ?? "", esperado = auto, respaldos = _vm.EncoderFallbacks.ToList(), errores_de_codificador = _encoderErrors, lineas = _encoderErrorLines.ToList() };
        AppLog.Info($"Autotest codificador: transmitió con {used} (esperado {auto}), respaldos {_vm.EncoderFallbacks.Count}, errores de codificador {_encoderErrors}");
        if (used != auto) _failures.Add($"codificador: «Automático» transmitió con {used} y no con {auto}");
        if (_vm.EncoderFallbacks.Count > 0) _failures.Add("codificador: hubo respaldo con «Automático»: " + string.Join("; ", _vm.EncoderFallbacks));
        if (_encoderErrors > 0) _failures.Add($"codificador: {_encoderErrors} errores de codificador en el registro con «Automático»");
    }

    /// <summary>
    /// «Horizontal + Vertical» con el vertical pidiendo AMF (el runner no lo tiene, como una tarjeta que no abre): el
    /// vertical tiene que seguir con x264 y avisar; el horizontal, con lo suyo y sin aviso.
    /// </summary>
    Dictionary<string, object> CheckVerticalFallback()
    {
        var types = _vm.Engine?.EncoderTypes ?? (IReadOnlyList<string>)Array.Empty<string>();
        var fall = _vm.EncoderFallbacks.ToList();
        var r = new Dictionary<string, object>
        {
            ["pidio"] = _vm.TestForceVerticalEncoderId ?? "",
            ["vertical_usa"] = _vm.VerticalEncoderId ?? "",
            ["horizontal_usa"] = _vm.LastTotals?.Encoder ?? _vm.EncoderText,
            ["avisos"] = fall,
            ["aviso_arriba"] = _vm.Banner ?? "",
            ["actividad"] = _vm.Activity.Select(a => a.Text).Where(t => t.Contains("x264")).Take(3).ToList(),
        };
        // El respaldo queda también en el informe (evento «codificador» con lo que se pidió y el contexto).
        var inReport = ReportService.Session.Events.Where(e => e.Kind == "codificador").Select(e => e.Text).ToList();
        r["en_informe"] = inReport;
        AppLog.Info($"Autotest respaldo: vertical pidió {_vm.TestForceVerticalEncoderId} y usa {_vm.VerticalEncoderId}; avisos: {string.Join("; ", fall)}");
        if (types.Contains("h264_texture_amf")) return r; // con AMD de verdad la prueba no aplica
        if (_vm.VerticalEncoderId != EncoderChoice.X264) _failures.Add($"respaldo: el vertical pidió AMF (no está) y quedó con {_vm.VerticalEncoderId}, no con obs_x264");
        if (!fall.Any(f => f.Contains("h264_texture_amf"))) _failures.Add("respaldo: no avisó que el vertical pasó a x264");
        // Si además el RTMPS no conectó a la primera, el aviso de arriba es el de la red (llegó después): no es una falla.
        bool netNotice = _vm.CorilloRtmpFallbacks.Count > 0 && _vm.Banner?.Contains("RTMPS") == true;
        if (!netNotice && (_vm.Banner == null || !_vm.Banner.Contains("x264"))) _failures.Add($"respaldo: el aviso de arriba no dice x264 ({_vm.Banner})");
        if (fall.Count != 1) _failures.Add($"respaldo: se esperaba un solo aviso (el del vertical) y hubo {fall.Count}");
        if (!inReport.Any(t => t.Contains("h264_texture_amf") && t.Contains("obs_x264"))) _failures.Add("respaldo: el informe no tiene el evento «codificador» del vertical");
        return r;
    }

    /// <summary>El archivo del diagnóstico tiene lo que tiene que tener (lo que mandaría quien prueba).</summary>
    async Task<Dictionary<string, object>> CheckDiagnosticsFile(EncoderDiagnostics? d, double frameOff, double frameOn)
    {
        var r = new Dictionary<string, object>();
        if (d == null) { _failures.Add("diagnóstico: no se creó el archivo"); return r; }
        await d.HardwareTests;
        string text = File.Exists(d.FilePath) ? await File.ReadAllTextAsync(d.FilePath) : "";
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int samples = lines.Count(l => Regex.IsMatch(l, @"^\d\d:\d\d:\d\d \| "));
        string Need(string what) => text.Contains(what, StringComparison.OrdinalIgnoreCase) ? "sí" : "FALTA";
        r["archivo"] = Path.GetFileName(d.FilePath);
        r["bytes"] = text.Length;
        r["muestras"] = samples;
        r["costo"] = new { cuadro_ms_sin = frameOff, cuadro_ms_con = frameOn, muestra_tarjeta_ms = Math.Round(d.LastGpuSampleMs, 2) };
        var checks = new Dictionary<string, string>
        {
            ["automatico"] = Need("«Automático» escogería:"),
            ["prueba_nvenc"] = Need("obs-nvenc-test.exe:"),
            ["prueba_amf"] = Need("obs-amf-test.exe:"),
            ["prueba_qsv"] = Need("obs-qsv-test.exe:"),
            ["horizontal"] = Need("transmisión horizontal: "),
            ["vertical"] = Need("transmisión vertical: "),
            ["respaldo"] = Need("[respaldo]"),   // el vertical va con x264 de respaldo en las muestras
            ["resumen"] = Need("== Resumen =="),
            ["tarjetas"] = Need("Tarjeta: "),
        };
        r["tiene"] = checks;
        r["primeras"] = lines.Take(40).ToList();
        File.Copy(d.FilePath, Path.Combine(_o.OutDir, "diagnostico-codificador.txt"), overwrite: true);
        AppLog.Info($"Autotest diagnóstico: {samples} muestras, {text.Length} bytes; {string.Join(", ", checks.Select(c => $"{c.Key} {c.Value}"))}");
        foreach (var (k, v) in checks)
            if (v != "sí" && k != "tarjetas") _failures.Add($"diagnóstico: falta «{k}» en el archivo");
        if (samples < 3) _failures.Add($"diagnóstico: solo {samples} muestras en un minuto");
        return r;
    }
}
