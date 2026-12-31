using System.Collections.ObjectModel;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Mezcla: filtro de ruido (RNNoise) por micrófono y «Bajar el audio cuando hablo» (compresor de OBS con sidechain
/// en el micrófono, puesto en los canales escogidos en «Qué baja cuando hablas»). Todo cambia en vivo, sin reiniciar nada.
/// Los filtros se guardan aquí por Id de la fuente; se quitan antes de quitar la fuente y se sueltan antes de apagar libobs.
/// </summary>
public sealed partial class StudioViewModel
{
    const string NoiseFilterName = "sp4-quitar-ruido";
    const string DuckFilterName = "sp4-bajar-al-hablar";

    readonly Dictionary<string, ObsFilter> _noise = new();
    readonly Dictionary<string, ObsFilter> _duck = new();

    /// <summary>Micrófonos que pueden disparar «bajar cuando hablo».</summary>
    public ObservableCollection<AudioChannelVM> DuckingTriggers { get; } = new();

    /// <summary>«Qué baja cuando hablas»: audio global (menos micrófonos) y los videos de todas las escenas.</summary>
    public ObservableCollection<DuckTargetVM> DuckTargets { get; } = new();
    readonly Dictionary<string, DuckTargetVM> _duckTargetCache = new();

    DuckingConfig Ducking => Collection.Ducking;

    public bool DuckingEnabled
    {
        get => Ducking.Enabled;
        set
        {
            if (Ducking.Enabled == value) return;
            Ducking.Enabled = value;
            Raise(); Raise(nameof(DuckingHint));
            ApplyDucking();
            Save();
            AddActivity(value ? L.F("s.act.bajar.on", Math.Round(Ducking.ReductionDb)) : L.T("s.act.bajar.off"), "info");
        }
    }

    /// <summary>«Cuánto baja» en dB (6–20).</summary>
    public double DuckingReductionDb
    {
        get => Ducking.ReductionDb;
        set
        {
            value = Math.Round(Math.Clamp(value, DuckingConfig.MinReductionDb, DuckingConfig.MaxReductionDb));
            if (Ducking.ReductionDb == value) return;
            Ducking.ReductionDb = value;
            Raise(); Raise(nameof(DuckingReductionText)); Raise(nameof(DuckingThresholdDb));
            ApplyDucking();
            Save();
        }
    }
    public string DuckingReductionText => $"{Ducking.ReductionDb:0} dB";

    /// <summary>«Qué tan rápido vuelve» en ms (100–1500).</summary>
    public double DuckingReleaseMs
    {
        get => Ducking.ReleaseMs;
        set
        {
            int v = (int)(Math.Round(Math.Clamp(value, DuckingConfig.MinReleaseMs, DuckingConfig.MaxReleaseMs) / 50) * 50);
            if (Ducking.ReleaseMs == v) return;
            Ducking.ReleaseMs = v;
            Raise(); Raise(nameof(DuckingReleaseText));
            ApplyDucking();
            Save();
        }
    }
    public string DuckingReleaseText => $"{Ducking.ReleaseMs / 1000.0:0.0#} s";

    /// <summary>El micrófono escogido (o el primero).</summary>
    public AudioChannelVM? DuckingTrigger
    {
        get
        {
            var t = Ducking.PickTrigger(Collection.Audio);
            return t != null && _channels.TryGetValue(t.Id, out var ch) ? ch : null;
        }
        set
        {
            if (value == null || Ducking.TriggerId == value.Config.Id) return;
            Ducking.TriggerId = value.Config.Id;
            Raise();
            RefreshDuckTargets();
            ApplyDucking();
            Save();
        }
    }

    /// <summary>Aviso si está prendido y no hay micrófono.</summary>
    public string? DuckingHint => Ducking.Enabled && DuckingTrigger == null ? L.T("s.mezcla.bajar.sinmic") : null;

    /// <summary>«Sensibilidad del micrófono»: el nivel de tu voz normal en dB (−35 a −10). El umbral sale de aquí.</summary>
    public double DuckingVoiceDb
    {
        get => Ducking.VoiceDb;
        set
        {
            value = Math.Round(Math.Clamp(value, DuckingConfig.MinVoiceDb, DuckingConfig.MaxVoiceDb));
            if (Ducking.VoiceDb == value) return;
            Ducking.VoiceDb = value;
            Raise(); Raise(nameof(DuckingVoiceText)); Raise(nameof(DuckingThresholdDb));
            ApplyDucking();
            Save();
        }
    }
    public string DuckingVoiceText => FormatDb(Ducking.VoiceDb);
    /// <summary>Dónde empieza a bajar (para la rayita del medidor).</summary>
    public double DuckingThresholdDb => Ducking.ThresholdDb;

    static string FormatDb(double db) => $"{db:0} dB".Replace('-', '−');

    // ---- medidor del micrófono en el panel ⚙ (solo se calcula con el panel abierto: cerrado no cuesta nada)

    bool _duckPanelOpen;
    /// <summary>La ventana lo prende al abrir el panel ⚙ y lo apaga al cerrarlo.</summary>
    public bool DuckPanelOpen
    {
        get => _duckPanelOpen;
        set { if (Set(ref _duckPanelOpen, value) && !value) { DuckMeterDb = LevelMeterMin; DuckingActive = false; } }
    }
    const double LevelMeterMin = -60;
    double _duckMeterDb = LevelMeterMin;
    /// <summary>Nivel del micrófono que dispara (pico, dB, sin el volumen del canal: lo que ve el compresor).</summary>
    public double DuckMeterDb { get => _duckMeterDb; private set => Set(ref _duckMeterDb, value); }
    bool _duckingActive;
    /// <summary>La voz pasa del umbral ahora mismo (con «bajar» prendido): se está bajando.</summary>
    public bool DuckingActive { get => _duckingActive; private set => Set(ref _duckingActive, value); }

    /// <summary>Nivel que ve el compresor: el medidor de libobs ya trae el volumen del canal; se le quita.</summary>
    static double SidechainDb(AudioChannelVM ch)
    {
        // El pico de cada bloque (~23 ms): la envolvente del compresor (ataque 10 ms, vuelve lento) anda cerca de él.
        // (Con el tono de −15 dBFS del CI el compresor se portó como si viera −18.4, y el pico del medidor da −18.)
        double m = ch.Meter?.PeakLeft ?? -100;
        if (m <= -100) return -100;
        double vol = ch.Config.Volume;
        return vol > 0.000001 ? m - 20 * Math.Log10(vol) : -100;
    }

    void TickDuckMeter(double dt)
    {
        if (!_duckPanelOpen) return;
        var ch = DuckingTrigger;
        double now = ch == null || ch.Config.Muted ? -100 : SidechainDb(ch);
        DuckMeterDb = Math.Max(Math.Max(now, LevelMeterMin), DuckMeterDb - 26 * dt);
        DuckingActive = Ducking.Enabled && ch != null && now > Ducking.ThresholdDb;
    }

    // ---- «Calibrar»: habla normal 5 segundos

    bool _calibrating;
    public bool IsCalibrating { get => _calibrating; private set { if (Set(ref _calibrating, value)) Raise(nameof(CanCalibrate)); } }
    public bool CanCalibrate => !_calibrating;
    string _calibrationText = "";
    /// <summary>«Habla normal… 4», luego «Tu voz: −24 dB» o por qué no se pudo.</summary>
    public string CalibrationText { get => _calibrationText; private set => Set(ref _calibrationText, value); }

    /// <summary>
    /// Lee el medidor del micrófono que dispara durante <paramref name="seconds"/> s (cada 25 ms), saca el nivel
    /// típico de la voz y lo pone como «Sensibilidad». Devuelve el nivel medido (antes de limitarlo) o null.
    /// </summary>
    public async Task<double?> CalibrateAsync(double seconds = 5)
    {
        if (IsCalibrating) return null;
        var ch = DuckingTrigger;
        if (ch?.Meter == null) { CalibrationText = L.T("s.mezcla.bajar.sinmic"); return null; }
        if (ch.Config.Muted || ch.Config.Volume <= 0.000001) { CalibrationText = L.T("s.mezcla.bajar.silencio"); return null; }
        IsCalibrating = true;
        try
        {
            var samples = new List<double>();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int lastShown = -1;
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                samples.Add(SidechainDb(ch));
                int left = (int)Math.Ceiling(seconds - sw.Elapsed.TotalSeconds);
                if (left != lastShown) { CalibrationText = L.F("s.mezcla.bajar.escuchando", left); lastShown = left; }
                await Task.Delay(25);
            }
            var measured = DuckingConfig.Calibrate(samples);
            AppLog.Info($"Calibrar «bajar al hablar» con «{ch.Name}»: {samples.Count} lecturas, voz {(measured?.ToString("0.0") ?? "no se oyó")} dB");
            if (measured == null) { CalibrationText = L.T("s.mezcla.bajar.nooi"); return null; }
            double v = measured.Value;
            DuckingVoiceDb = v;
            CalibrationText = v < DuckingConfig.MinVoiceDb ? L.F("s.mezcla.bajar.tuvoz.baja", FormatDb(v))
                : v > DuckingConfig.MaxVoiceDb ? L.F("s.mezcla.bajar.tuvoz.alta", FormatDb(v))
                : L.F("s.mezcla.bajar.tuvoz", FormatDb(v));
            AddActivity(L.F("s.act.bajar.calibrado", FormatDb(Ducking.VoiceDb)), "info");
            return v;
        }
        finally { IsCalibrating = false; }
    }

    /// <summary>
    /// Arma «Qué baja cuando hablas». Solo toca la lista si cambió qué canales hay (al cambiar de escena no cambia:
    /// salen los videos de todas las escenas), así los interruptores no se reinician.
    /// </summary>
    void RefreshDuckTargets()
    {
        var trig = Ducking.PickTrigger(Collection.Audio);
        var wanted = new List<(SourceConfig Cfg, string Label)>();
        foreach (var cfg in Collection.Audio)
            if (DuckingConfig.IsEligible(cfg) && cfg.Id != trig?.Id) wanted.Add((cfg, cfg.Name));
        foreach (var sc in Scenes)
            foreach (var s in sc.Sources)
                if (DuckingConfig.IsEligible(s.Config) && s.Config.Id != trig?.Id) wanted.Add((s.Config, $"{s.Config.Name} · {sc.Name}"));

        var vms = new List<DuckTargetVM>();
        foreach (var (cfg, label) in wanted)
        {
            if (!_duckTargetCache.TryGetValue(cfg.Id, out var vm) || vm.Config != cfg)
                _duckTargetCache[cfg.Id] = vm = new DuckTargetVM(cfg, _ => { ApplyDucking(); Save(); });
            vm.Label = label;
            vms.Add(vm);
        }
        foreach (var id in _duckTargetCache.Keys.Where(k => !vms.Any(v => v.Config.Id == k)).ToList()) _duckTargetCache.Remove(id);
        if (!vms.SequenceEqual(DuckTargets))
        {
            DuckTargets.Clear();
            foreach (var vm in vms) DuckTargets.Add(vm);
        }
    }

    /// <summary>El interruptor de «Qué baja» de una fuente (para el autotest).</summary>
    public DuckTargetVM? DuckTargetFor(string id) => DuckTargets.FirstOrDefault(t => t.Config.Id == id);

    void RefreshDuckingTriggers()
    {
        var wanted = new List<AudioChannelVM>();
        foreach (var cfg in Collection.Audio)
            if (cfg.Kind == SourceKind.AudioInput && _channels.TryGetValue(cfg.Id, out var ch)) wanted.Add(ch);

        // Si la lista no cambió (p. ej. al cambiar de escena), no tocarla: vaciarla hace que el ComboBox
        // pierda la selección y el micrófono escogido «desaparece» de la pantalla.
        if (!wanted.SequenceEqual(DuckingTriggers))
        {
            DuckingTriggers.Clear();
            foreach (var ch in wanted) DuckingTriggers.Add(ch);
        }
        Raise(nameof(DuckingTrigger)); Raise(nameof(DuckingHint));
        // El ComboBox vuelve a leer la selección cuando ya terminó de rehacer su lista.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { Raise(nameof(DuckingTrigger)); Raise(nameof(DuckingHint)); },
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Lo que se le manda al compresor (nombres de compressor-filter.c de OBS 33.0.3).</summary>
    static ObsSettings DuckSettings(DuckingConfig d, string sidechain) => new()
    {
        ["ratio"] = DuckingConfig.Ratio,
        ["threshold"] = d.ThresholdDb,
        ["attack_time"] = DuckingConfig.AttackMs,
        ["release_time"] = d.ReleaseMs,
        ["output_gain"] = 0.0,
        ["sidechain_source"] = sidechain,
    };

    /// <summary>
    /// Pone, ajusta o apaga el compresor en cada canal escogido en «Qué baja cuando hablas» (audio global y videos de
    /// todas las escenas). Apagado = el filtro queda puesto pero sin efecto; con escenas viejas (apagado) no se crea ninguno.
    /// Un canal desmarcado no lleva compresor.
    /// </summary>
    public void ApplyDucking()
    {
        if (Engine == null) return;
        var d = Ducking;
        var trigCfg = d.PickTrigger(Collection.Audio);
        ObsSource? trig = trigCfg != null && _channels.TryGetValue(trigCfg.Id, out var tch) ? tch.Obs : null;
        bool on = d.Enabled && trig != null;

        var targets = new Dictionary<string, ObsSource>();
        foreach (var cfg in Collection.Audio)
            if (DuckingConfig.AppliesTo(cfg, trigCfg) && _channels.TryGetValue(cfg.Id, out var ch) && ch.Obs != null) targets[cfg.Id] = ch.Obs;
        foreach (var sc in Scenes)
            foreach (var s in sc.Sources)
                if (DuckingConfig.AppliesTo(s.Config, trigCfg) && s.Obs != null) targets[s.Config.Id] = s.Obs;

        var settings = DuckSettings(d, trig?.Name ?? "none");
        foreach (var (id, src) in targets)
        {
            if (_duck.TryGetValue(id, out var f))
            {
                if (on) { f.Update(settings); f.Enabled = true; }
                else f.Enabled = false;
            }
            else if (on)
            {
                f = ObsFilter.Add(Engine, src, FilterTypes.Compressor, DuckFilterName, settings);
                if (f == null) { AppLog.Warn($"No se pudo poner el compresor en «{src.Name}»"); AddActivity(L.F("s.act.filtrofalta", src.Name), "warn"); }
                else _duck[id] = f;
            }
        }
        // Los que ya no bajan (se desmarcaron en «Qué baja», o ahora es el que dispara): se les quita el compresor.
        // Sus fuentes siguen vivas (al quitar una fuente, RemoveFilters quita antes su filtro).
        foreach (var id in _duck.Keys.Where(k => !targets.ContainsKey(k)).ToList())
            if (_duck.Remove(id, out var gone)) gone.Remove();
        // Los deslizadores llaman aquí en cada paso del arrastre: una sola línea con lo que quedó.
        if (on || _duck.Count > 0)
            AppLog.InfoDebounced("bajar-al-hablar", $"Bajar al hablar: {(on ? "prendido" : "apagado")}, dispara «{trig?.Name ?? "ninguno"}», {targets.Count} canales, " +
                $"baja {d.ReductionDb:0} dB con voz de {d.VoiceDb:0} dB (umbral {d.ThresholdDb:0.0} dB, {DuckingConfig.Ratio}:1, ataque {DuckingConfig.AttackMs} ms, vuelve en {d.ReleaseMs} ms)");
    }

    /// <summary>Prende o apaga el filtro de ruido de un canal (lo crea la primera vez que se prende).</summary>
    void ApplyNoise(AudioChannelVM ch)
    {
        if (Engine == null || ch.Obs == null) return;
        string id = ch.Config.Id;
        if (_noise.TryGetValue(id, out var f)) { f.Enabled = ch.Config.NoiseSuppression; return; }
        if (!ch.Config.NoiseSuppression) return;
        f = ObsFilter.Add(Engine, ch.Obs, FilterTypes.NoiseSuppress, NoiseFilterName,
            new ObsSettings { ["method"] = "rnnoise", ["suppress_level"] = -30 });
        if (f == null) { AppLog.Warn($"No se pudo poner el filtro de ruido en «{ch.Name}»"); AddActivity(L.F("s.act.filtrofalta", ch.Name), "warn"); return; }
        f.MoveFirst(); // el ruido se quita antes de los efectos
        _noise[id] = f;
        AppLog.Info($"Filtro de ruido (RNNoise) en «{ch.Name}»");
    }

    /// <summary>Filtros que hay en una fuente (para el autotest).</summary>
    public bool HasNoiseFilter(string id) => _noise.TryGetValue(id, out var f) && f.IsAlive;
    public bool HasDuckFilter(string id) => _duck.TryGetValue(id, out var f) && f.IsAlive;

    /// <summary>Quita los filtros de una fuente antes de quitarla (la fuente tiene que seguir viva).</summary>
    void RemoveFilters(string id)
    {
        RemoveVstOf(id);
        if (_noise.Remove(id, out var n)) n.Remove();
        if (_duck.Remove(id, out var d)) d.Remove();
    }

    /// <summary>Al cerrar: soltar nuestras referencias (las fuentes se llevan sus filtros al destruirse).</summary>
    void ReleaseFilters()
    {
        ReleaseVst();
        foreach (var f in _noise.Values.Concat(_duck.Values)) f.Dispose();
        _noise.Clear();
        _duck.Clear();
    }
}
