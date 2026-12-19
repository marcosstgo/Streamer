using System.IO;
using System.Text.Json;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// «Escuchar» 🎧 en vivo: apagado de fábrica en todo; al prenderlo libobs queda en MONITOR_AND_OUTPUT y al apagarlo en
/// NONE; lo que sale al stream no cambia (nivel del canal igual ±1 dB y la transmisión sigue sin perder cuadros);
/// el audio del escritorio avisa del eco; la lista de «Escuchar por» responde (vacía en el runner, sin fallar).
/// Deja el video con 🎧 prendido para ver que vuelve al reabrir.
/// </summary>
public sealed partial class AutoTest
{
    public const string ReopenMonitorFile = "reabrir-escuchar.json";

    async Task CheckMonitoring()
    {
        var r = new Dictionary<string, object>();
        _result["escuchar"] = r;
        var engine = _vm.Engine!;

        // Aparatos: la llamada de libobs responde (en el runner puede no haber ninguno).
        List<(string Name, string Id)> raw;
        try { raw = await Task.Run(engine.MonitoringDevices); }
        catch (Exception ex) { _failures.Add("escuchar: la lista de aparatos falló: " + ex.Message); raw = new(); }
        var choices = _vm.MonitoringDeviceChoices();
        r["aparatos_libobs"] = raw.Select(d => $"{d.Name} [{d.Id}]").ToList();
        r["lista_escuchar_por"] = choices.Select(d => d.Name).ToList();
        var cur = engine.GetMonitoringDevice();
        r["aparato_en_libobs"] = $"{cur.Name} [{cur.Id}]";
        if (choices.Count == 0 || choices[0].Id != AudioMonitoring.DefaultId) _failures.Add("escuchar: «Predeterminado de Windows» no va primero");
        AppLog.Info($"Autotest escuchar: {raw.Count} aparatos de libobs; lista [{string.Join(" | ", choices.Select(c => c.Name))}]; libobs usa «{cur.Name}» [{cur.Id}]");

        // De fábrica: nada se escucha.
        var on = _vm.Mixer.Where(m => m.Monitor || (m.Obs?.MonitoringType ?? 0) != 0).Select(m => m.Name).ToList();
        r["prendidos_de_fabrica"] = on;
        if (on.Count > 0) _failures.Add("escuchar: vino prendido en " + string.Join(", ", on));

        var video = _vm.Mixer.FirstOrDefault(m => !m.IsGlobal && m.Name == AutoTestNames.Video);
        if (video?.Obs == null) { _failures.Add("escuchar: no está el video de prueba en el mezclador"); return; }
        bool hint = video.ShowMonitorHint;

        // Nivel que sale (el medidor de libobs mide lo que la fuente manda a la mezcla) sin y con 🎧.
        double before = await Level(video, 2.0);
        var statsBefore = await Task.Run(_vm.Engine!.GetRenderStats);
        video.Monitor = true;
        await Task.Delay(400);
        int typeOn = video.Obs.MonitoringType;
        double with = await Level(video, 2.0);
        bool stillLive = _vm.IsLive;
        r["video"] = new
        {
            tipo_prendido = typeOn, nivel_sin_db = before, nivel_con_db = with, diferencia_db = Math.Round(with - before, 1),
            sigue_en_vivo = stillLive, en_escenas_json = _vm.Store.LoadScenes()?.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Id == video.Config.Id)?.Monitor,
        };
        if (typeOn != 2) _failures.Add($"escuchar: al prender el video libobs quedó en tipo {typeOn} (esperaba 2, escuchar y transmitir)");
        if (Math.Abs(with - before) > 1.0) _failures.Add($"escuchar: el nivel que sale cambió {with - before:0.0} dB al escuchar");
        if (!stillLive) _failures.Add("escuchar: se cayó la transmisión al prenderlo");

        // Apagar y prender otra vez en el «juego» (audio global) y el aviso de eco del escritorio.
        var game = _vm.Mixer.FirstOrDefault(m => m.IsGlobal && m.Name == AutoTestNames.Game);
        if (game?.Obs != null)
        {
            double g0 = await Level(game, 1.5);
            game.Monitor = true; await Task.Delay(300);
            int gOn = game.Obs.MonitoringType;
            double g1 = await Level(game, 1.5);
            game.Monitor = false; await Task.Delay(300);
            int gOff = game.Obs.MonitoringType;
            r["juego"] = new { tipo_prendido = gOn, tipo_apagado = gOff, nivel_sin_db = g0, nivel_con_db = g1 };
            if (gOn != 2 || gOff != 0) _failures.Add($"escuchar: el juego quedó en {gOn} prendido y {gOff} apagado (esperaba 2 y 0)");
            if (Math.Abs(g1 - g0) > 1.0) _failures.Add($"escuchar: el nivel del juego cambió {g1 - g0:0.0} dB al escuchar");
        }
        var desk = _vm.Mixer.FirstOrDefault(m => m.Config.Kind == SourceKind.AudioOutput);
        if (desk != null)
        {
            desk.Monitor = true;
            r["escritorio_aviso_eco"] = desk.HasMonitorWarning;
            r["escritorio_tipo"] = desk.Obs?.MonitoringType ?? -1;
            if (!desk.HasMonitorWarning) _failures.Add("escuchar: el audio del escritorio no avisó del eco");
            desk.Monitor = false;
        }
        var statsAfter = await Task.Run(_vm.Engine!.GetRenderStats);
        r["cuadros_saltados_mientras"] = statsAfter.SkippedFrames - statsBefore.SkippedFrames;
        r["consejo_video"] = hint;

        // Captura del mezclador con 🎧 prendido en el video (la tarjeta a la vista).
        var sv = (System.Windows.Controls.ScrollViewer)_window.FindName("MezcladorScroll");
        if (sv.Content is System.Windows.Controls.ItemsControl ic && ic.ItemContainerGenerator.ContainerFromItem(video) is FrameworkElement fe) fe.BringIntoView();
        await Task.Delay(800);
        Shot("12-escuchar-mezclador.png");

        // Ajustes → Audio → «Escuchar por»: escoge el segundo aparato si hay (si no, el predeterminado) y guarda.
        var aj = _window.OpenSettings(modal: false);
        await Task.Delay(1000);
        aj.ShowAudioSection(open: false);
        await Task.Delay(500);
        Shot(aj, "13-ajustes-escuchar-por.png");
        aj.ShowAudioSection(open: true);
        await Task.Delay(700);
        var popupRoot = aj.EscucharPor.Template?.FindName("PART_Popup", aj.EscucharPor) as System.Windows.Controls.Primitives.Popup;
        ShotPopup(popupRoot?.Child, "13b-ajustes-escuchar-lista.png");
        aj.ShowAudioSection(open: false);
        string pickId = aj.MonitorDevices.Count > 1 ? aj.MonitorDevices[1].Id : AudioMonitoring.DefaultId;
        aj.SelectMonitorDevice(pickId);
        aj.SaveForTest();
        await Task.Delay(500);
        var saved = _vm.Store.LoadSettings();
        var nowDev = engine.GetMonitoringDevice();
        r["guardado"] = new { id = saved.MonitorDeviceId, nombre = saved.MonitorDeviceName, en_libobs = $"{nowDev.Name} [{nowDev.Id}]" };
        if (saved.MonitorDeviceId != pickId) _failures.Add($"escuchar: «Escuchar por» no se guardó ({saved.MonitorDeviceId} y no {pickId})");
        if (nowDev.Id != pickId) _failures.Add($"escuchar: libobs no quedó con el aparato escogido ({nowDev.Id})");
        AppLog.Info($"Autotest escuchar: video tipo {typeOn}, nivel {before} → {with} dB; Escuchar por guardado «{saved.MonitorDeviceName}» [{saved.MonitorDeviceId}], libobs [{nowDev.Id}]");

        // Para reabrir: el video con 🎧 y el juego sin él.
        File.WriteAllText(Path.Combine(_o.OutDir, ReopenMonitorFile), JsonSerializer.Serialize(new
        {
            video = video.Config.Id, juego = game?.Config.Id ?? "", aparato = pickId,
        }));
    }
}
