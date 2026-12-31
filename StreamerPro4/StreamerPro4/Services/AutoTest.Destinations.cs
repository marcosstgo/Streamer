using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// Los switches de los destinos, contra receptores en esta PC (el puerto de --server, el siguiente para el otro destino
    /// y el siguiente para el vertical). Quien corre la prueba compara con lo que llegó de verdad a cada receptor.
    /// </summary>
    async Task CheckDestinationSwitches()
    {
        var r = new Dictionary<string, object?>();
        _result["switches"] = r;
        var u = new Uri(_o.Server);
        if (u.Host != "127.0.0.1") { _failures.Add("switches: solo contra 127.0.0.1"); return; }
        string At(int plus) => $"rtmp://127.0.0.1:{u.Port + plus}{u.AbsolutePath}";
        var before = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_vm.Settings))!;
        string? keyBefore = _vm.KeyOverride;
        try
        {
            _window.SelectFormat(OutputFormat.Both);
            await Task.Delay(800);
            _vm.KeyOverride = null;
            var s = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_vm.Settings))!;
            s.Platform = Platforms.Custom; s.ServerUrl = At(0); s.Channel = ""; s.RecordOnLive = false; s.ClipCanvas = Recording.Off;
            s.ExtraDestinations = new() { new ExtraDestination { Platform = Platforms.Kick, Server = At(1) } };
            s.VerticalPlatform = VerticalDestinations.Custom; s.VerticalServers = new() { [VerticalDestinations.Custom] = At(2) };
            _vm.ApplySettings(s, _o.StreamName, _o.StreamName, new Dictionary<string, string> { [Platforms.Kick] = _o.StreamName });

            await Try("los_tres", true, true, true);
            await Try("solo_el_otro", false, true, false);
            Shot("96-solo-un-destino.png");
            await Try("solo_el_de_arriba", true, false, false);

            // Todo apagado: no sale y lo dice.
            Set(false, false, true);
            bool went = await _vm.StartLiveAsync();
            r["todo_apagado"] = $"salió {went}: {_vm.Banner}";
            if (went || _vm.LiveState != LiveState.Idle || string.IsNullOrEmpty(_vm.Banner)) _failures.Add("switches: con todo apagado " + r["todo_apagado"]);
            if (went) await _vm.StopLiveAsync();

            // Ajustes: los mismos switches; guardar no los cambia ni borra las claves.
            Set(false, true, false);
            var w = _window.OpenSettings(modal: false);
            await Task.Delay(700);
            await Screenshot.SaveSettledAsync(w, Path.Combine(_o.OutDir, "96b-ajustes-destinos.png"));
            w.SaveForTest();
            await Task.Delay(400);
            var a = _vm.Settings;
            r["al_guardar_ajustes"] = $"arriba {a.PlatformEnabled}, otro {a.ExtraDestinations[0].Enabled}, vertical {a.VerticalEnabled}, claves {a.ProtectedKeys.Count}";
            if (a.PlatformEnabled || !a.ExtraDestinations[0].Enabled || a.VerticalEnabled || !a.HasKey(Platforms.Custom) || !a.HasKey(Platforms.Kick)) _failures.Add("switches: guardar Ajustes los cambió: " + r["al_guardar_ajustes"]);

            // Formato «Vertical» con el vertical apagado: tampoco sale.
            _window.SelectFormat(OutputFormat.Vertical);
            await Task.Delay(500);
            went = await _vm.StartLiveAsync();
            r["vertical_apagado"] = $"salió {went}: {_vm.Banner}";
            if (went) { _failures.Add("switches: el vertical salió apagado"); await _vm.StopLiveAsync(); }
        }
        catch (Exception ex) { AppLog.Error("Autotest switches", ex); _failures.Add("switches: excepción: " + ex.Message); }
        finally
        {
            if (_vm.LiveState != LiveState.Idle) await _vm.StopLiveAsync();
            _vm.KeyOverride = keyBefore;
            _vm.ApplySettings(before, null);
        }

        void Set(bool main, bool other, bool vertical)
        {
            _vm.SetDestinationOn(Platforms.Custom, main);
            _vm.SetDestinationOn(Platforms.Kick, other);
            _vm.VerticalOn = vertical;
        }

        async Task Try(string what, bool main, bool other, bool vertical)
        {
            Set(main, other, vertical);
            bool ok = await _vm.StartLiveAsync();
            for (int i = 0; i < 24 && ok && (!_vm.IsLive || _vm.ExtraSnapshot().Any(x => x.State == DestinationState.Connecting)
                || vertical && _vm.VerticalState == VerticalLiveState.Connecting); i++) await Task.Delay(250);
            await Task.Delay(4000);
            string Row(string id) => _vm.DestinationRows.First(x => x.Id == id).State.ToString();
            r[what] = $"en vivo {_vm.IsLive}, arriba {Row(Platforms.Custom)}, otro {Row(Platforms.Kick)}, vertical {_vm.VerticalState}, título «{_vm.PlatformText}»";
            bool Good(string state, bool on) => state == (on ? "Live" : "Off");
            if (!_vm.IsLive || !Good(Row(Platforms.Custom), main) || !Good(Row(Platforms.Kick), other) || !Good(_vm.VerticalState.ToString(), vertical))
                _failures.Add($"switches: {what}: {r[what]} {_vm.Banner}");
            // En vivo no se tocan.
            _vm.SetDestinationOn(Platforms.Kick, !other);
            if (_vm.Settings.ExtraDestinations[0].Enabled != other) _failures.Add("switches: se dejó cambiar en vivo");
            if (_vm.LiveState != LiveState.Idle) await _vm.StopLiveAsync();
            await Task.Delay(1500);
            if (_vm.DestinationRows.Any(x => x.State != DestinationState.Off)) _failures.Add($"switches: {what}: al terminar una fila siguió «{string.Join(" · ", _vm.DestinationRows.Select(x => x.StatusText))}»");
        }
    }
}
