using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// «Varias plataformas a la vez» de punta a punta, solo al canal de pruebas de Corillo: la principal y un destino extra
/// («Personalizado», mismo servidor, canal «…-b», misma clave de pruebas guardada con DPAPI por el camino de Ajustes).
/// Los dos tienen que llegar a EN VIVO, mandar bytes, compartir el MISMO codificador y no perder cuadros; al terminar
/// se paran los dos. Luego se quita el destino y todo vuelve a ser como con uno solo.
/// </summary>
public sealed partial class AutoTest
{
    async Task CheckMultiDestination()
    {
        string key = Environment.GetEnvironmentVariable("CORILLO_PRUEBAS_KEY") ?? "";
        var r = new Dictionary<string, object?>();
        _result["varios_destinos"] = r;
        if (key.Length == 0) { _failures.Add("varios destinos: falta CORILLO_PRUEBAS_KEY"); return; }
        // Se vuelve al formato de antes al final (la prueba de reabrir espera el que dejaron las anteriores).
        var formatBefore = _vm.Format;
        if (formatBefore != OutputFormat.Horizontal) _window.SelectFormat(OutputFormat.Horizontal);
        var before = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_vm.Settings))!;
        try
        {
            // Sin destinos extra no hay filas: la tarjeta se ve como siempre.
            r["filas_con_uno"] = _vm.DestinationRows.Count;
            if (_vm.HasExtraDestinations || _vm.DestinationRows.Count != 0) _failures.Add("varios destinos: con un solo destino salen filas");

            var s = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_vm.Settings))!;
            s.ExtraDestinations = new() { new ExtraDestination { Platform = Platforms.Custom, Server = _o.Server, Channel = $"{_o.StreamName}-b" } };
            _vm.ApplySettings(s, null, null, new Dictionary<string, string> { [Platforms.Custom] = key });
            r["destinos_guardados"] = _vm.Settings.ExtraDestinations.Select(d => d.Platform).ToList();
            r["clave_extra_cifrada"] = _vm.Settings.HasKey(Platforms.Custom);
            if (!_vm.Settings.HasKey(Platforms.Custom)) _failures.Add("varios destinos: la clave del destino extra no se guardó");
            if (_vm.DestinationRows.Count != 2) _failures.Add($"varios destinos: {_vm.DestinationRows.Count} filas antes de salir (tenían que ser 2)");

            // Ajustes con la tarjeta «Más destinos» (captura).
            var w = _window.OpenSettings(modal: false);
            await Task.Delay(800);
            w.Show();
            await Screenshot.SaveSettledAsync(w, Path.Combine(_o.OutDir, "varios-02-ajustes.png"));
            w.Close();

            var t0 = DateTime.Now;
            bool started = await _vm.StartLiveAsync();
            for (int i = 0; i < 60 && started && (!_vm.IsLive || _vm.ExtraSnapshot().Any(x => x.State == DestinationState.Connecting)); i++) await Task.Delay(500);
            r["en_vivo"] = _vm.IsLive;
            r["segundos_hasta_todos"] = Math.Round((DateTime.Now - t0).TotalSeconds, 1);
            if (!_vm.IsLive) { _failures.Add("varios destinos: no llegó a EN VIVO: " + (_vm.Banner ?? "?")); return; }

            await Task.Delay(12000);
            var snap = _vm.ExtraSnapshot();
            var main = _vm.DestinationRows.FirstOrDefault(x => x.IsMain);
            r["principal"] = new { estado = main?.State.ToString(), kbps = main?.Kbps, codificador = _vm.EncoderText };
            r["extras"] = snap.Select(x => new { nombre = x.Name, estado = x.State.ToString(), bytes = x.Bytes, codificador = x.Encoder }).ToList();
            r["subida"] = _vm.UploadText;
            r["senal"] = new { nivel = _vm.SignalLevel.ToString(), conexiones = _vm.SignalCount };
            if (_vm.SignalCount != 2 || _vm.SignalLevel == SignalLevel.Off) _failures.Add($"varios destinos: la señal mira {_vm.SignalCount} conexiones y dice {_vm.SignalLevel}");
            AppLog.Info($"Autotest varios destinos: {JsonSerializer.Serialize(r)}");
            await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "varios-01-en-vivo.png"));

            if (snap.Count != 1) _failures.Add($"varios destinos: {snap.Count} destinos extra en vivo (tenía que ser 1)");
            foreach (var x in snap)
            {
                if (x.State != DestinationState.Live) _failures.Add($"varios destinos: el extra quedó en {x.State}");
                if (x.Bytes == 0) _failures.Add("varios destinos: el extra no mandó bytes");
            }
            if (main?.State != DestinationState.Live) _failures.Add($"varios destinos: la principal quedó en {main?.State}");
            if (string.IsNullOrEmpty(_vm.UploadText)) _failures.Add("varios destinos: no dice la subida total");

            await _vm.StopLiveAsync();
            var t = _vm.LastTotals;
            r["bytes_principal"] = t?.Bytes ?? 0;
            r["perdidos_principal"] = t?.Dropped ?? -1;
            r["codificador_principal"] = t?.Encoder ?? "";
            if (t == null || t.Bytes == 0) _failures.Add("varios destinos: la principal no mandó bytes");
            // Un solo codificado: el extra usa el MISMO codificador que la principal.
            if (t != null && snap.Any(x => x.Encoder != t.Encoder)) _failures.Add($"varios destinos: el extra no compartió el codificador ({string.Join(", ", snap.Select(x => x.Encoder))} vs {t.Encoder})");
            if (t != null && t.Dropped > 0) _failures.Add($"varios destinos: {t.Dropped} cuadros perdidos");
            await Task.Delay(2500);
            if (_vm.SignalLevel != SignalLevel.Off) _failures.Add($"varios destinos: la señal no se apagó al terminar ({_vm.SignalLevel})");
            var after = _vm.ExtraSnapshot();
            r["extras_al_terminar"] = after.Count;
            if (after.Count != 0) _failures.Add("varios destinos: quedaron destinos extra después de TERMINAR");
            if (_vm.DestinationRows.Any(x => x.State != DestinationState.Off)) _failures.Add("varios destinos: las filas no volvieron a «Listo»");
        }
        finally
        {
            if (_vm.LiveState != LiveState.Idle) await _vm.StopLiveAsync();
            before.ExtraDestinations = new();
            _vm.ApplySettings(before, null);
            if (_vm.DestinationRows.Count != 0) _failures.Add("varios destinos: al quitarlos siguen las filas");
            if (_vm.Format != formatBefore) _window.SelectFormat(formatBefore);
        }
    }
}
