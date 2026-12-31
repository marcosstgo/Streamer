using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// Efectos VST3 dentro de la app: buscar, agregar, los que se portan mal (malo.vst3 y revienta.vst3, en SP4_VST_PRUEBA), el
    /// orden, el que cerró el programa y, con SP4_VST_INSTALAR=1, instalar y ajustar los recomendados.
    /// </summary>
    async Task CheckVst()
    {
        var r = new Dictionary<string, object>();
        _result["vst"] = r;
        async Task<bool> Until(Func<bool> ok, int ms = 10000) { for (int i = 0; i < ms / 50; i++) { if (ok()) return true; await Task.Delay(50); } return ok(); }
        var ch = _vm.Mixer.FirstOrDefault(c => c.IsGlobal && c.Obs != null);
        if (ch == null) { _failures.Add("vst: no hay ningún canal"); return; }
        if (AppOptions.VstGuilty is { } guilty)
        {
            // Segunda vuelta con los mismos datos: «guilty» quedó apuntado como si el programa se hubiera cerrado con él.
            var all = ch.Effects.ToList();
            if (all.Count < 4) _failures.Add($"vst: al volver a abrir hay {all.Count} efectos");
            // También los de un video de la escena, que no es un canal fijo.
            var video = _vm.Mixer.FirstOrDefault(c => !c.IsGlobal && c.Config.Vst is { Count: > 0 });
            if (video == null || video.Effects.Count != video.Config.Vst!.Count) _failures.Add($"vst: los del video no volvieron ({video?.Effects.Count} de {video?.Config.Vst?.Count})");
            else
            {
                // Quedaron apagados solo los dos malos y, ahora, el culpable; los demás tienen que volver prendidos.
                if (video.Effects.Any(v => !v.Enabled && v.Effect.Id != guilty && !v.Name.Contains("SlowAudio") && !v.Name.Contains("Nan"))) _failures.Add("vst: se apagó uno bueno del video");
                all.AddRange(video.Effects);
            }
            var bad = all.FirstOrDefault(v => v.Effect.Id == guilty);
            if (bad is not { Enabled: false, HasProblem: true, Obs: null }) _failures.Add("vst: el que cerró el programa no entró apagado");
            foreach (var vm in all.Where(v => v.Enabled))
            {
                string state = vm.Effect.State, control = vm.Effect.Control;
                if (!await Until(() => vm.Info.Status == VstStatus.Ready, 20000)) { _failures.Add($"vst: «{vm.Name}» no volvió: {vm.Status}"); continue; }
                vm.Obs!.Capture(2000);
                if ((vm.Name.StartsWith("ZL ") && state.Length == 0) || vm.Obs.Saved() != (state, control)) _failures.Add($"vst: «{vm.Name}» volvió con otros ajustes");
            }
            if (all.Count(v => v.Enabled) < 2) _failures.Add("vst: al volver a abrir se apagaron de más");
            r["cargado"] = true;
            return;
        }
        int filters = ObsFilter.CountOn(_vm.Engine!, ch.Obs!);
        if (Environment.GetEnvironmentVariable("SP4_VST_PRUEBA") is { Length: > 0 } extra) { _vm.Vst.Folders.Clear(); _vm.Vst.Folders.AddRange(new[] { _vm.Vst.OwnFolder, extra }); } // no los de la PC
        if (!_vm.Vst.Available) { _failures.Add("vst: falta sp-vst3-lista.exe en el paquete"); return; }

        var w = new VstWindow(_vm, ch) { Owner = _window };
        w.Show();
        if (!await Until(() => w.Rows.Count >= 7 && w.BotonBuscar.IsEnabled, 60000)) { _failures.Add($"vst: la lista trae {w.Rows.Count}"); w.Close(); return; }
        if (w.Estado.Text.Length == 0) _failures.Add("vst: no avisó del archivo que revienta");
        Draw((System.Windows.FrameworkElement)w.Content, "99-vst-lista.png");
        VstWindow.Row Row(string name) => w.Rows.First(x => x.Name.Contains(name));
        async Task<VstVM> Add(string name) { await w.AddAsync(Row(name)); return ch.Effects[^1]; }

        // Uno bueno (avisa su retraso desde el hilo del sonido): queda listo y guardado.
        var good = await Add("Latency");
        if (!await Until(() => good.Info.Status == VstStatus.Ready)) _failures.Add($"vst: el bueno quedó en {good.Info.Status} ({good.Status})");
        if (!good.Enabled || good.HasProblem) _failures.Add($"vst: el bueno se apagó: {good.Problem}");
        // Uno que no carga: se apaga solo y se dice.
        var fails = await Add("Fails");
        if (!await Until(() => !fails.Enabled && fails.HasProblem)) _failures.Add("vst: el que no carga siguió prendido");
        if (ObsFilter.CountOn(_vm.Engine!, ch.Obs!) != filters + 1) _failures.Add("vst: quedó puesto el filtro que falló");
        // Uno que tarda 4 s: la ventana no espera por él.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var slow = await Add("SlowLoad");
        r["agregar_lento_ms"] = sw.ElapsedMilliseconds;
        if (sw.ElapsedMilliseconds > 1000) _failures.Add($"vst: agregar uno lento trancó la app {sw.ElapsedMilliseconds} ms");
        _vm.RemoveVst(slow);
        if (!File.Exists(_vm.Store.ScenesPath) || !File.ReadAllText(_vm.Store.ScenesPath).Contains(good.Effect.Id)) _failures.Add("vst: no se guardó");
        Draw((System.Windows.FrameworkElement)w.Content, "99-vst-puestos.png");

        // Prender y apagar.
        good.Enabled = false;
        if (ObsFilter.CountOn(_vm.Engine!, ch.Obs!) != filters || good.Status != L.T("s.vst.apagado")) _failures.Add("vst: no se apagó");
        good.Enabled = true;
        if (!await Until(() => good.Info.Status == VstStatus.Ready)) _failures.Add("vst: no volvió a prender");

        // El orden: ruido, los efectos como están en la lista, y «bajar cuando hablo» de último.
        var second = await Add("Latency");
        bool noise = ch.NoiseSuppression;
        ch.NoiseSuppression = true;
        good.Enabled = false; good.Enabled = true;
        var order = _vm.AudioFilterOrder(ch);
        r["orden"] = order;
        var expected = new List<string> { "ruido", good.Effect.Id, second.Effect.Id };
        if (order.Contains("bajar")) expected.Add("bajar");
        if (!order.SequenceEqual(expected)) _failures.Add("vst: orden equivocado");
        ch.NoiseSuppression = noise;
        _vm.RemoveVst(second);

        if (Environment.GetEnvironmentVariable("SP4_VST_INSTALAR") == "1")
            foreach (var o in VstLibrary.Offers)
            {
                sw.Restart();
                var vm = await Add(o.Name);
                r[o.Name + "_instalar_ms"] = sw.ElapsedMilliseconds;
                if (vm.Effect.PluginId != o.PluginId) { _failures.Add($"vst: «{o.Name}» no se instaló: {w.Estado.Text}"); continue; }
                if (!await Until(() => vm.CanOpen, 20000)) { _failures.Add($"vst: «{o.Name}» quedó en {vm.Status}"); continue; }
                _vm.OpenVst(vm);
                if (!await Until(() => vm.Info.Window == 1)) _failures.Add($"vst: «{o.Name}» no abrió su ventana");
                await Task.Delay(1500);
                r[o.Name + "_uso"] = vm.Info.Load / 10.0;
                vm.Obs!.OpenWindow(false);
                if (!await Until(() => vm.Info.Window == 0)) _failures.Add($"vst: «{o.Name}» no cerró su ventana");
                if (!await Until(() => vm.Effect.State.Length > 0)) _failures.Add($"vst: «{o.Name}» no guardó sus ajustes");
                r[o.Name + "_ajustes"] = vm.Effect.State.Length + vm.Effect.Control.Length;
            }
        if (_o.VideoPath != null) await CheckVstSound(w, r, Until);
        await Task.Delay(300);
        Draw((System.Windows.FrameworkElement)w.Content, "99-vst-instalados.png");
        w.Close();
        r["cargado"] = true;
    }

    /// <summary>Con sonido de verdad (el video de prueba): los buenos lo procesan y los malos se apagan solos.</summary>
    async Task CheckVstSound(VstWindow w, Dictionary<string, object> r, Func<Func<bool>, int, Task<bool>> until)
    {
        var cfg = new SourceConfig { Kind = SourceKind.Media, Name = "Video con efectos", Settings = { ["local_file"] = Path.GetFullPath(_o.VideoPath!), ["looping"] = "true" } };
        _vm.AddSource(cfg);
        var ch = _vm.Mixer.FirstOrDefault(c => c.Config == cfg);
        if (ch == null) { _failures.Add("vst: el video no salió en el mezclador"); return; }
        foreach (var row in w.Rows.Where(x => x.Plugin != null && (x.Name.StartsWith("ZL ") || x.Name.Contains("Latency"))).ToList())
        {
            var vm = _vm.AddVst(ch, row.Plugin!);
            if (!await until(() => vm.Info.Blocks > 200, 20000)) _failures.Add($"vst: «{vm.Name}» no procesó sonido ({vm.Status}, {vm.Info.Blocks})");
            if (vm.Info.Bad > 0 || vm.HasProblem) _failures.Add($"vst: «{vm.Name}» con sonido: {vm.Status}, {vm.Info.Bad} fallas");
            if (vm.Name.Contains("Latency") && !await until(() => vm.Info.Latency == 480, 5000)) _failures.Add($"vst: no se enteró del atraso nuevo ({vm.Info.Latency})");
            r[vm.Name + "_con_sonido"] = $"{vm.Info.Blocks} pedazos, {vm.Info.Load / 10.0:0.0} % del tiempo, {vm.Status}";
        }
        foreach (var (bad, why) in new[] { ("SlowAudio", "s.vst.lento"), ("Nan", "s.vst.danado") })
        {
            var vm = _vm.AddVst(ch, w.Rows.First(x => x.Name.Contains(bad)).Plugin!);
            var t = System.Diagnostics.Stopwatch.StartNew();
            if (!await until(() => vm.HasProblem, 20000) || vm.Enabled || vm.Problem != L.T(why)) _failures.Add($"vst: «{vm.Name}» no se apagó como debía ({vm.Status})");
            r[vm.Name + "_apagado_ms"] = t.ElapsedMilliseconds;
        }
        if (ch.Effects.Count(e => e.Enabled) != ch.Effects.Count - 2) _failures.Add("vst: al apagar los malos se apagó uno bueno");
        // Cambiar de escena y volver: los mismos efectos, ni perdidos ni puestos dos veces.
        var before = ch.Effects.ToList();
        int filters = ObsFilter.CountOn(_vm.Engine!, ch.Obs!);
        var order = _vm.AudioFilterOrder(ch);
        var home = _vm.SelectedScene!;
        _vm.AddScene();
        var away = _vm.SelectedScene!;
        await Task.Delay(1000);
        if (away == home || _vm.Mixer.Contains(ch)) _failures.Add("vst: no cambió de escena");
        _vm.SelectedScene = home;
        await Task.Delay(1000);
        ch = _vm.Mixer.FirstOrDefault(c => c.Config == cfg);
        if (ch == null || !ch.Effects.SequenceEqual(before)) { _failures.Add($"vst: al cambiar de escena y volver quedan {ch?.Effects.Count} efectos de {before.Count}"); return; }
        if (ObsFilter.CountOn(_vm.Engine!, ch.Obs!) != filters || !_vm.AudioFilterOrder(ch).SequenceEqual(order)) _failures.Add("vst: al volver a la escena cambiaron los filtros");
        r["volver_a_la_escena"] = ch.Effects.Count;
        var channelWindow = new VstWindow(_vm, ch) { Owner = _window };
        channelWindow.Show();
        await until(() => channelWindow.BotonBuscar.IsEnabled && channelWindow.Rows.Count > 0, 20000);
        Draw((System.Windows.FrameworkElement)channelWindow.Content, "99-vst-avisos.png");
        channelWindow.Close();
    }
}
