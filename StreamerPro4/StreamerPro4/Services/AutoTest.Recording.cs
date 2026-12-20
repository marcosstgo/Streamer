using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// «Grabar en esta PC» y clips, de punta a punta con libobs:
///  A. Sin grabar nada no existe ningún codificador ni salida de grabación (costo cero).
///  B. El caso de Marcos: jugar y solo grabar. GRABAR sin clave, sin canal y sin transmitir + un clip con la tecla.
///  C. Transmitir los dos (horizontal y vertical a Corillo) y grabar los dos a la vez reusando sus codificadores + clip vertical.
///  D. Transmitir el horizontal y grabar el vertical sin transmitirlo (destino «No transmitir»), con su codificador propio.
/// Los archivos quedan en «grabaciones» y la lista en grabaciones.json: el CI les pasa ffprobe (tamaño, duración, AAC).
/// </summary>
public sealed partial class AutoTest
{
    public const string RecordingsFile = "grabaciones.json";

    async Task CheckRecording()
    {
        var r = new Dictionary<string, object>();
        _result["grabar"] = r;
        var eng = _vm.Engine!;
        var s = _vm.Settings;
        var keep = new { s.RecordWhat, s.RecordOnLive, s.ClipCanvas, s.ClipSeconds, s.RecordFolder, s.VerticalPlatform, s.Channel, Keys = new Dictionary<string, string>(s.ProtectedKeys) };
        var expected = new List<object>();
        string folder = Path.Combine(_o.OutDir, "grabaciones");
        try
        {
            s.RecordFolder = folder;
            s.ClipSeconds = 15;
            s.RecordOnLive = false;
            s.ClipCanvas = Recording.Off;
            _vm.RefreshTextsForTest();

            // ---- A. Costo cero sin grabar
            var enc0 = await Task.Run(eng.LiveEncoderNames);
            r["codificadores_sin_grabar"] = enc0;
            if (enc0.Any(e => e.Contains("grabar"))) _failures.Add("grabar: sin grabar existe un codificador de grabación");
            r["salidas_libobs"] = eng.OutputTypes;
            if (!eng.OutputTypes.Contains("replay_buffer")) _failures.Add("grabar: libobs no tiene replay_buffer (clips)");

            // Ajustes → Grabar en esta PC (captura).
            var aj = _window.OpenSettings(modal: false);
            await Task.Delay(800);
            aj.SelectRecordingForTest(Recording.Both, Recording.Vertical);
            aj.ScrollToRecording();
            await Task.Delay(700);
            Shot(aj, "69-ajustes-grabar.png");
            aj.SelectVerticalDestination(VerticalDestinations.Record);
            aj.ScrollToVertical();
            await Task.Delay(700);
            Shot(aj, "69b-ajustes-vertical-solo-grabar.png");
            aj.Close(); // sin guardar

            // ---- B. Jugar y solo grabar: sin clave, sin canal, sin transmitir
            _window.SelectFormat(OutputFormat.Horizontal);
            await Task.Delay(1200);
            s.ProtectedKeys = new();
            s.Channel = "";
            s.RecordWhat = Recording.Both;
            s.ClipCanvas = Recording.Horizontal;
            _vm.RefreshTextsForTest();
            var render0 = await Task.Run(eng.GetRenderStats);
            await _vm.ToggleRecordAsync();
            if (!_vm.RecordingOn) { _failures.Add("grabar: GRABAR sin clave no grabó: " + (_vm.Banner ?? "?")); }
            else
            {
                AppLog.Info("Autotest: GRABANDO SIN TRANSMITIR");
                var encB = await Task.Run(eng.LiveEncoderNames);
                r["codificadores_solo_grabar"] = encB;
                if (encB.Contains("sp4-video") || encB.Contains("sp4-video-v")) _failures.Add("grabar: grabando sin transmitir existe un codificador de transmisión");
                if (!encB.Contains("sp4-video-grabar-gh")) _failures.Add("grabar: no está el codificador propio de la grabación horizontal");
                if (_vm.LiveState != LiveState.Idle) _failures.Add("grabar: GRABAR salió en vivo");
                var cpu = new List<double>();
                for (int i = 0; i < 6; i++)
                {
                    await Task.Delay(5000);
                    cpu.Add(Cpu());
                    AppLog.Info($"Autotest grabar: t={(i + 1) * 5}s {_vm.RecordText} cpu {_vm.CpuText} fps {_vm.FpsText}");
                    if (i == 1) Shot("70-grabando-sin-transmitir.png");
                    if (i == 3) await SaveClipAndWait(false, r, "clip_solo_grabar");
                }
                var render1 = await Task.Run(eng.GetRenderStats);
                r["costo_solo_grabar"] = new
                {
                    codificador = _vm.RecordEncoderInfo(false),
                    cuadro_ms = await FrameMedianMs(10),
                    cuadros_con_retraso = render1.LaggedFrames - render0.LaggedFrames,
                    saltados = render1.SkippedFrames - render0.SkippedFrames,
                    cpu_promedio = cpu.Count == 0 ? 0 : Math.Round(cpu.Average(), 1),
                };
                AppLog.Info("Autotest costo solo grabar: " + JsonSerializer.Serialize(r["costo_solo_grabar"]));
                await _vm.ToggleRecordAsync();
                await Task.Delay(1500);
                AddExpected(expected, r, "solo_grabar", false, 25);
                var encB2 = await Task.Run(eng.LiveEncoderNames);
                if (encB2.Any(e => e.Contains("grabar"))) _failures.Add("grabar: al parar quedó un codificador de grabación");
                if (_vm.ClipsOn || _vm.RecordingOn) _failures.Add("grabar: al parar quedaron clips o grabación prendidos");
            }
            s.ProtectedKeys = new Dictionary<string, string>(keep.Keys);
            s.Channel = keep.Channel;

            // ---- C. Transmitir los dos y grabar los dos (reusa los codificadores del stream) + clip vertical
            _window.SelectFormat(OutputFormat.Both);
            await Task.Delay(1500);
            s.VerticalPlatform = VerticalDestinations.Corillo;
            s.RecordOnLive = true;
            s.RecordWhat = Recording.Both;
            s.ClipCanvas = Recording.Vertical;
            _vm.RefreshTextsForTest();
            _vm.LastRecordedFiles.Clear();
            await _vm.StartLiveAsync();
            for (int i = 0; i < 40 && (_vm.LiveState == LiveState.Connecting || _vm.VerticalState == VerticalLiveState.Connecting); i++) await Task.Delay(500);
            if (!_vm.IsLive || !_vm.RecordingOn) _failures.Add($"grabar: en vivo con «Grabar al salir en vivo» no grabó (en vivo {_vm.IsLive}, grabando {_vm.RecordingOn}; {_vm.Banner})");
            else
            {
                AppLog.Info("Autotest: GRABANDO LOS DOS EN VIVO");
                var encC = await Task.Run(eng.LiveEncoderNames);
                r["codificadores_en_vivo_grabando"] = encC;
                r["grabar_reusa"] = new { horizontal = _vm.RecordEncoderInfo(false), vertical = _vm.RecordEncoderInfo(true) };
                if (encC.Any(e => e.Contains("grabar"))) _failures.Add("grabar: con los dos en vivo la grabación creó otro codificador (debía reusar el del stream)");
                await LiveWhileRecording(eng, r, "costo_vivo_grabando_los_dos", "71-en-vivo-grabando-los-dos.png", true);
                await _vm.StopLiveAsync();
                await Task.Delay(1500);
                CheckTotals(r, "vivo_grabando_los_dos");
                AddExpected(expected, r, "vivo_horizontal", false, 25);
                AddExpected(expected, r, "vivo_vertical", true, 25);
                if (_vm.RecordingOn) _failures.Add("grabar: al terminar la transmisión siguió grabando (sin GRABAR prendido)");
            }

            // ---- D. Horizontal en vivo + vertical solo grabado (la idea de Marcos)
            s.VerticalPlatform = VerticalDestinations.Record;
            s.RecordOnLive = false;
            s.ClipCanvas = Recording.Vertical;
            _vm.RefreshTextsForTest();
            _vm.LastRecordedFiles.Clear();
            await _vm.StartLiveAsync();
            for (int i = 0; i < 40 && _vm.LiveState == LiveState.Connecting; i++) await Task.Delay(500);
            if (!_vm.IsLive || !_vm.RecordingOn) _failures.Add($"grabar: horizontal en vivo + vertical «solo grabar» no grabó (en vivo {_vm.IsLive}, grabando {_vm.RecordingOn}; {_vm.Banner})");
            else
            {
                AppLog.Info("Autotest: HORIZONTAL EN VIVO + VERTICAL GRABANDO");
                var encD = await Task.Run(eng.LiveEncoderNames);
                r["codificadores_h_vivo_v_grabando"] = encD;
                if (encD.Contains("sp4-video-v")) _failures.Add("grabar: con «No transmitir» el vertical se transmitió");
                if (!encD.Contains("sp4-video-grabar-gv")) _failures.Add("grabar: el vertical «solo grabar» no tiene su codificador");
                r["vertical_estado_texto"] = _vm.VerticalStatusText;
                await LiveWhileRecording(eng, r, "costo_h_vivo_v_grabando", "72-horizontal-en-vivo-vertical-grabando.png", false);
                await _vm.StopLiveAsync();
                await Task.Delay(1500);
                CheckTotals(r, "h_vivo_v_grabando");
                AddExpected(expected, r, "solo_grabar_vertical", true, 25);
            }
            r["clips"] = _vm.LastClipFiles.Select(Path.GetFileName).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Error("Autotest grabar", ex);
            _failures.Add("grabar: excepción: " + ex.Message);
        }
        finally
        {
            if (_vm.RecordButtonOn) await _vm.ToggleRecordAsync();
            s.RecordWhat = keep.RecordWhat; s.RecordOnLive = keep.RecordOnLive; s.ClipCanvas = keep.ClipCanvas; s.ClipSeconds = keep.ClipSeconds;
            s.RecordFolder = keep.RecordFolder; s.VerticalPlatform = keep.VerticalPlatform; s.Channel = keep.Channel;
            s.ProtectedKeys = new Dictionary<string, string>(keep.Keys);
            _vm.RefreshTextsForTest();
            // Para el CI: qué archivos hay y qué tamaño deben tener (ffprobe afuera).
            foreach (var c in _vm.LastClipFiles)
                expected.Add(new { archivo = c, vertical = Path.GetFileName(c).Contains("vertical"), minimo_s = 8, tipo = "clip", ancho = s.Width, alto = s.Height });
            File.WriteAllText(Path.Combine(_o.OutDir, RecordingsFile), JsonSerializer.Serialize(expected, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    double Cpu() => double.TryParse(_vm.CpuText.Replace("%", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double c) ? c : 0;

    /// <summary>~30 s en vivo grabando: clip a los 15 s, costo y que el horizontal no pierda cuadros.</summary>
    async Task LiveWhileRecording(ObsEngine eng, Dictionary<string, object> r, string key, string shot, bool verticalLive)
    {
        var vc = _vm.VerticalObsCanvas;
        var render0 = await Task.Run(eng.GetRenderStats);
        var vf0 = vc?.GetVideoFrames() ?? default;
        var cpu = new List<double>();
        double frame = 0;
        for (int i = 0; i < 6; i++)
        {
            await Task.Delay(5000);
            cpu.Add(Cpu());
            AppLog.Info($"Autotest {key}: t={(i + 1) * 5}s horizontal {_vm.KbpsText} kbps ({_vm.DroppedText} perdidos), vertical {_vm.VerticalStatusText}, {_vm.RecordText}, cpu {_vm.CpuText}, fps {_vm.FpsText}");
            if (!_vm.IsLive) { _failures.Add($"grabar ({key}): se cayó la transmisión"); return; }
            if (verticalLive && _vm.VerticalState != VerticalLiveState.Live) _failures.Add($"grabar ({key}): el vertical se cayó ({_vm.VerticalState})");
            if (i == 1) { Shot(shot); frame = await FrameMedianMs(10); }
            if (i == 2) await SaveClipAndWait(true, r, "clip_" + key);
        }
        var render1 = await Task.Run(eng.GetRenderStats);
        var vf1 = vc?.GetVideoFrames() ?? default;
        r[key] = new
        {
            grabacion_h = _vm.RecordEncoderInfo(false),
            grabacion_v = _vm.RecordEncoderInfo(true),
            cuadro_ms = frame,
            cuadros_con_retraso = render1.LaggedFrames - render0.LaggedFrames,
            horizontal_saltados = render1.SkippedFrames - render0.SkippedFrames,
            vertical_saltados = vf1.Skipped - vf0.Skipped,
            cpu_promedio = cpu.Count == 0 ? 0 : Math.Round(cpu.Average(), 1),
            perdidos_horizontal = _vm.DroppedText,
        };
        AppLog.Info($"Autotest {key}: " + JsonSerializer.Serialize(r[key]));
    }

    async Task SaveClipAndWait(bool vertical, Dictionary<string, object> r, string key)
    {
        int before = _vm.LastClipFiles.Count;
        if (!_vm.ClipsOn) { _failures.Add($"grabar ({key}): los clips no estaban prendidos"); return; }
        await _vm.SaveClipAsync();
        for (int i = 0; i < 40 && _vm.LastClipFiles.Count == before; i++)
        {
            await Task.Delay(500);
            // Los avisos de libobs se leen en el tick de cada segundo.
        }
        string? clip = _vm.LastClipFiles.Count > before ? _vm.LastClipFiles[^1] : null;
        r[key] = clip == null ? "no llegó" : Path.GetFileName(clip);
        AppLog.Info($"Autotest: clip {(vertical ? "vertical" : "horizontal")} → {(clip == null ? "no llegó" : Path.GetFileName(clip))}");
        if (clip == null || !File.Exists(clip)) _failures.Add($"grabar ({key}): el clip no se guardó");
        else if (Path.GetFileName(clip).Contains("vertical") != vertical) _failures.Add($"grabar ({key}): el clip salió del lienzo equivocado ({Path.GetFileName(clip)})");
    }

    void AddExpected(List<object> expected, Dictionary<string, object> r, string label, bool vertical, int minSeconds)
    {
        string prefix = vertical ? "Vertical " : "Horizontal ";
        var file = _vm.LastRecordedFiles.LastOrDefault(f => Path.GetFileName(f).StartsWith(prefix));
        long size = file != null && File.Exists(file) ? new FileInfo(file).Length : 0;
        r["archivo_" + label] = new { archivo = file == null ? "" : Path.GetFileName(file), bytes = size };
        if (file == null || size < 100_000) { _failures.Add($"grabar ({label}): no quedó el archivo {prefix.Trim()} ({size} bytes)"); return; }
        expected.Add(new { archivo = file, vertical, minimo_s = minSeconds, tipo = label, ancho = _vm.Settings.Width, alto = _vm.Settings.Height });
    }

    void CheckTotals(Dictionary<string, object> r, string label)
    {
        var t = _vm.LastTotals;
        r["totales_" + label] = new { bytes = t?.Bytes ?? 0, perdidos = t?.Dropped ?? -1, codificador = t?.Encoder ?? "" };
        if (t == null || t.Bytes == 0 || t.Dropped != 0) _failures.Add($"grabar ({label}): el horizontal terminó con {t?.Dropped} perdidos / {t?.Bytes} bytes");
    }
}
