using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>«Bajar la calidad si el internet se traba» (apagado de fábrica): una vez por segundo, cada salida por su lado.</summary>
public sealed partial class StudioViewModel
{
    string _qualityText = "";
    /// <summary>Al lado de los fps mientras la calidad está bajada; vacío = va a la de siempre.</summary>
    public string QualityText { get => _qualityText; private set => Set(ref _qualityText, value); }

    int _loweredH, _loweredV, _qualityRunH, _qualityRunV;

    /// <summary>
    /// Con varios destinos el codificador es de todos y uno lento bajaría a los demás: ahí no se usa. Si se apaga en vivo,
    /// el bitrate vuelve al de siempre.
    /// </summary>
    async Task AdaptQualityAsync(ObsStream stream, StreamStats stats, double now, bool vertical)
    {
        bool on = Settings.AutoQuality && (vertical || (!_primaryDown && MultiDestinations.DynamicBitrateAllowed(1 + _extras.Count + _pendingExtras.Count)));
        int run = vertical ? _qualityRunV : _qualityRunH;
        int kbps = await Task.Run(() => stream.Adapt(on, now, stats)); // 0 = va a la calidad de siempre
        if (run != (vertical ? _qualityRunV : _qualityRunH)) return; // paró mientras tanto
        int before = vertical ? _loweredV : _loweredH;
        if (kbps == before) return;
        if (vertical) _loweredV = kbps; else _loweredH = kbps;
        string name = vertical ? L.T("s.calidad.vertical") : "";
        if (before == 0) AddActivity(L.F("s.calidad.bajo", kbps) + name, "warn");
        else if (kbps == 0 && on) AddActivity(L.T("s.calidad.volvio") + name, "ok");
        ShowQuality();
    }

    void ShowQuality()
    {
        int kbps = _loweredH > 0 ? _loweredH : _loweredV;
        QualityText = kbps > 0 ? L.F("s.calidad.ahora", kbps) : "";
    }

    void ForgetQuality(bool vertical)
    {
        if (vertical) { _loweredV = 0; _qualityRunV++; } else { _loweredH = 0; _qualityRunH++; }
        ShowQuality();
    }
}
