using System.Collections.ObjectModel;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Mezcla: filtro de ruido (RNNoise) por micrófono y «Bajar el juego cuando hablo» (compresor de OBS con sidechain
/// en el micrófono, puesto en todo lo que no es micrófono). Todo cambia en vivo, sin reiniciar nada.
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
            Raise(); Raise(nameof(DuckingReductionText));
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
            ApplyDucking();
            Save();
        }
    }

    /// <summary>Aviso si está prendido y no hay micrófono.</summary>
    public string? DuckingHint => Ducking.Enabled && DuckingTrigger == null ? L.T("s.mezcla.bajar.sinmic") : null;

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
    /// Pone, ajusta o apaga el compresor en cada canal que no es micrófono (audio global y videos de todas las escenas).
    /// Apagado = el filtro queda puesto pero sin efecto; con escenas viejas (apagado) no se crea ninguno.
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
        foreach (var (id, f) in _duck)
            if (!targets.ContainsKey(id)) f.Enabled = false; // ahora es el que dispara, o ya no suena
        if (on || _duck.Count > 0)
            AppLog.Info($"Bajar al hablar: {(on ? "prendido" : "apagado")}, dispara «{trig?.Name ?? "ninguno"}», {targets.Count} canales, " +
                $"baja {d.ReductionDb:0} dB (umbral {d.ThresholdDb:0.0} dB, {DuckingConfig.Ratio}:1, ataque {DuckingConfig.AttackMs} ms, vuelve en {d.ReleaseMs} ms)");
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
        _noise[id] = f;
        AppLog.Info($"Filtro de ruido (RNNoise) en «{ch.Name}»");
    }

    /// <summary>Filtros que hay en una fuente (para el autotest).</summary>
    public bool HasNoiseFilter(string id) => _noise.TryGetValue(id, out var f) && f.IsAlive;
    public bool HasDuckFilter(string id) => _duck.TryGetValue(id, out var f) && f.IsAlive;

    /// <summary>Quita los filtros de una fuente antes de quitarla (la fuente tiene que seguir viva).</summary>
    void RemoveFilters(string id)
    {
        if (_noise.Remove(id, out var n)) n.Remove();
        if (_duck.Remove(id, out var d)) d.Remove();
    }

    /// <summary>Al cerrar: soltar nuestras referencias (las fuentes se llevan sus filtros al destruirse).</summary>
    void ReleaseFilters()
    {
        foreach (var f in _noise.Values.Concat(_duck.Values)) f.Dispose();
        _noise.Clear();
        _duck.Clear();
    }
}
