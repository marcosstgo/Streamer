using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// «Escuchar» 🎧 (monitoreo de audio de OBS): cada fuente puede oírse en los audífonos sin cambiar lo que sale al stream
/// (OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT). Apagado de fábrica en todo. El aparato («Escuchar por») va en Ajustes.
/// El volumen al escuchar es el del deslizador de la fuente (así lo hace OBS), y el silencio también la calla.
/// Sincronía: el monitoreo de OBS en Windows cuadra el audio de un video (ffmpeg_source, video asíncrono) con el cuadro
/// que se está mostrando (process_audio_delay, ±75 ms) y suma el retraso (sync_offset) de la fuente; no se agrega
/// ningún búfer aparte ni se toca el búfer de audio de libobs (lo que sale a la transmisión queda igual).
/// </summary>
public sealed partial class StudioViewModel
{
    /// <summary>Prende o apaga «Escuchar» en libobs para un canal del mezclador.</summary>
    void ApplyMonitor(AudioChannelVM ch)
    {
        if (ch.Obs == null) return;
        ch.Obs.Monitoring = ch.Config.Monitor;
        AppLog.Info($"Escuchar «{ch.Name}»: {(ch.Config.Monitor ? "sí" : "no")} (tipo {ch.Obs.MonitoringType}, por «{Settings.MonitorDeviceName}»)");
        if (ch.Config.Monitor && AudioMonitoring.EchoRisk(ch.Config.Kind)) AddActivity(L.F("s.act.escuchar.eco", ch.Name), "warn");
        else if (ch.Config.Monitor) AddActivity(L.F("s.act.escuchar.on", ch.Name), "info");
    }

    /// <summary>Al crear una fuente: si se guardó con «Escuchar», se vuelve a prender (falta = apagado, no se toca).</summary>
    static void ApplySavedMonitor(ObsSource? src, SourceConfig cfg)
    {
        if (src != null && cfg.Monitor) src.Monitoring = true;
    }

    /// <summary>Pone en libobs el aparato de «Escuchar por» guardado (al arrancar y al guardar Ajustes).</summary>
    void ApplyMonitoringDevice()
    {
        if (Engine == null) return;
        string id = Settings.MonitorDeviceId, name = Settings.MonitorDeviceName;
        bool ok = Engine.SetMonitoringDevice(name, id);
        AppLog.Info($"Escuchar por: «{name}» ({(id == AudioMonitoring.DefaultId ? "predeterminado de Windows" : id)}) → {(ok ? "listo" : "libobs no lo aceptó")}");
        if (!ok && id != AudioMonitoring.DefaultId) Engine.SetMonitoringDevice(AudioMonitoring.DefaultName, AudioMonitoring.DefaultId);
    }

    /// <summary>La lista de «Escuchar por»: «Predeterminado de Windows» primero y los aparatos de salida con su nombre completo.</summary>
    public List<(string Name, string Id)> MonitoringDeviceChoices()
    {
        List<(string Name, string Id)> found;
        try { found = Engine?.MonitoringDevices() ?? new(); }
        catch (Exception ex) { AppLog.Error("No se pudo leer la lista de aparatos para escuchar", ex); found = new(); }
        return AudioMonitoring.DeviceList(found, L.T("s.aj.escuchar.predeterminado"), Settings.MonitorDeviceId, Settings.MonitorDeviceName);
    }

    /// <summary>Video o música nuevos: una sola vez, el consejo «¿Quieres escucharlo? Toca 🎧» en su tarjeta (no lo prende).</summary>
    void MaybeShowMonitorHint(SourceConfig cfg)
    {
        if (Settings.MonitorHintShown || cfg.Monitor || !AudioMonitoring.SuggestFor(cfg.Kind)) return;
        if (!_channels.TryGetValue(cfg.Id, out var ch)) return;
        ch.ShowMonitorHint = true;
        Settings.MonitorHintShown = true;
        try { Store?.SaveSettings(Settings); } catch (Exception ex) { AppLog.Error("No se pudieron guardar los ajustes", ex); }
        AppLog.Info($"Consejo de «Escuchar» en «{cfg.Name}» (una sola vez)");
    }

    /// <summary>Canal del mezclador por Id (para el autotest).</summary>
    public AudioChannelVM? ChannelFor(string id) => _channels.TryGetValue(id, out var ch) ? ch : null;
}
