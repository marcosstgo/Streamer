using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>Las barritas de señal, como las de OBS. Con varias plataformas se ve la que va peor, con su nombre.</summary>
public sealed partial class StudioViewModel
{
    readonly Dictionary<ObsStream, SignalWatch> _signals = new();
    readonly Dictionary<ObsStream, string> _signalNow = new(); // las que salen en esta vuelta

    SignalLevel _signalLevel;
    public SignalLevel SignalLevel { get => _signalLevel; private set => Set(ref _signalLevel, value); }
    string _signalText = "";
    public string SignalText { get => _signalText; private set => Set(ref _signalText, value); }

    void NoteSignal(ObsStream stream, string name, StreamStats s, double now)
    {
        // Sin cuadros enviados todavía no se sabe nada (igual que OBS): no se pinta verde antes de tiempo.
        if ((!s.Active && !s.Reconnecting) || s.TotalFrames == 0 || !_signalNow.TryAdd(stream, name)) return;
        if (!_signals.TryGetValue(stream, out var w)) _signals[stream] = w = new();
        if (!w.Add(s.Congestion, s.Reconnecting, now)) return;
        AppLog.Warn($"Señal mala con {name}: {s.DroppedFrames} cuadros perdidos de {s.TotalFrames}");
        AddActivity(L.F("s.act.senal", name), "warn");
    }

    /// <summary>Al final de cada vuelta del reloj; sin transmisión queda apagada.</summary>
    void ShowSignal()
    {
        foreach (var gone in _signals.Keys.Where(k => !_signalNow.ContainsKey(k)).ToList()) _signals.Remove(gone);
        if (_signals.Count == 0) { _signalNow.Clear(); SetSignal(SignalLevel.Off, null); return; }
        var (stream, worst) = _signals.MinBy(p => p.Value.Level);
        SetSignal(worst.Level, _signals.Count > 1 && worst.Level < SignalLevel.Good ? _signalNow[stream] : null);
        _signalNow.Clear();
    }

    void SetSignal(SignalLevel level, string? name)
    {
        SignalLevel = level;
        string text = level == SignalLevel.Off ? "" : L.T("s.senal." + level.ToString().ToLowerInvariant());
        SignalText = name == null ? text : $"{name}: {text}";
    }

    /// <summary>Para el autotest: cuántas conexiones se están mirando.</summary>
    public int SignalCount => _signals.Count;

    /// <summary>Para las capturas del autotest.</summary>
    public void PreviewSignal(SignalLevel level, string? name = null) => SetSignal(level, name);
}
