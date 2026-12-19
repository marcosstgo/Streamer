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
        SaveElement(sv, "12b-mezclador-tarjetas.png");
        r["nombres_mezclador"] = MixerNameWidths(sv);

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

    /// <summary>
    /// ¿Cabe el nombre en cada tarjeta del mezclador? ⏱ y 🎧 van junto al nivel, así el nombre tiene casi todo el ancho:
    /// tiene que caber por lo menos 14 letras («Voz baja de pr») a este ancho de ventana.
    /// </summary>
    object MixerNameWidths(System.Windows.Controls.ScrollViewer sv)
    {
        var list = new List<object>();
        if (sv.Content is not System.Windows.Controls.ItemsControl ic) return list;
        foreach (var ch in _vm.Mixer)
        {
            if (ic.ItemContainerGenerator.ContainerFromItem(ch) is not FrameworkElement fe) continue;
            var tb = FindText(fe, ch.Name);
            if (tb == null) continue;
            var typeface = new System.Windows.Media.Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
            double Need(string t) => new System.Windows.Media.FormattedText(t, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, tb.FontSize, System.Windows.Media.Brushes.White, 1.0).WidthIncludingTrailingWhitespace;
            double need14 = Need("Voz baja de pr"), full = Need(ch.Name);
            list.Add(new { nombre = ch.Name, ancho_tarjeta = Math.Round(fe.ActualWidth), ancho_nombre = Math.Round(tb.ActualWidth), cabe_entero = tb.ActualWidth + 0.5 >= full, catorce_letras = Math.Round(need14) });
            if (tb.ActualWidth + 0.5 < need14) _failures.Add($"mezclador: el nombre «{ch.Name}» tiene {tb.ActualWidth:0} px (no caben 14 letras: {need14:0} px)");
        }
        AppLog.Info("Autotest mezclador nombres: " + JsonSerializer.Serialize(list));
        return list;
    }

    static System.Windows.Controls.TextBlock? FindText(DependencyObject root, string text)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is System.Windows.Controls.TextBlock tb && tb.Text == text) return tb;
            if (FindText(c, text) is { } hit) return hit;
        }
        return null;
    }
}
