using System.Collections.ObjectModel;
using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>Un efecto en la lista «Efectos de audio» de un canal.</summary>
public sealed class VstVM : ObservableObject
{
    public VstVM(VstEffect effect, AudioChannelVM channel) { Effect = effect; Channel = channel; }
    public VstEffect Effect { get; }
    public AudioChannelVM Channel { get; }
    public ObsVst? Obs { get; set; }
    public VstInfo Info { get; set; }
    public DateTime Started { get; set; }
    public Action<VstVM>? Toggled { get; set; }
    public string Name => Effect.Name;

    public bool Enabled
    {
        get => Effect.Enabled;
        set { if (Effect.Enabled == value) return; Effect.Enabled = value; Toggled?.Invoke(this); Refresh(); }
    }

    string _problem = "";
    /// <summary>Por qué está apagado, si no lo apagó la persona.</summary>
    public string Problem { get => _problem; set { _problem = value; Refresh(); } }
    public bool HasProblem => _problem.Length > 0;
    public bool CanOpen => Obs != null && Info.Status == VstStatus.Ready && Info.Window != -1;

    public string Status
    {
        get
        {
            if (HasProblem) return _problem;
            if (Obs == null) return L.T("s.vst.apagado");
            if (Info.Status == VstStatus.Loading) return L.T("s.vst.cargando");
            int ms = (int)Math.Round(Info.Latency / 48.0);
            string s = Info.Window == -1 ? L.T("s.vst.sinventana") : L.T("s.vst.listo");
            return ms > 0 ? s + " · " + L.F("s.vst.atraso", ms) : s;
        }
    }

    public void Refresh() { Raise(nameof(Enabled)); Raise(nameof(Status)); Raise(nameof(HasProblem)); Raise(nameof(CanOpen)); }
}

/// <summary>
/// Efectos VST3 por canal: se crean después del filtro de ruido y antes de «bajar cuando hablo». El módulo se carga solo si hay
/// alguno. Uno que falla, daña el sonido o cerró el programa queda apagado y se avisa; los demás siguen.
/// </summary>
public sealed partial class StudioViewModel
{
    readonly List<VstVM> _vst = new(); // los prendidos
    VstGuard? _vstGuard;
    VstLibrary? _vstLibrary;
    VstGuard Guard => _vstGuard ??= new(Path.Combine(Store.Directory, "vst3-en-uso.txt"));
    public VstLibrary Vst => _vstLibrary ??= new(Engine!.ObsRoot, Store.Directory);

    void ApplyVst(AudioChannelVM ch)
    {
        foreach (var e in ch.Config.Vst ?? new())
        {
            var vm = new VstVM(e, ch) { Toggled = VstToggled };
            ch.Effects.Add(vm);
            if (e.Enabled && Guard.Suspects.Remove(e.Id)) StopVst(vm, L.T("s.vst.cerro"));
            else if (e.Enabled) StartVst(vm);
        }
    }

    public VstVM AddVst(AudioChannelVM ch, VstPlugin p)
    {
        var e = new VstEffect { PluginId = p.Id, Path = p.Path, Name = p.Name };
        (ch.Config.Vst ??= new()).Add(e);
        var vm = new VstVM(e, ch) { Toggled = VstToggled };
        ch.Effects.Add(vm);
        StartVst(vm);
        AppLog.Info($"VST3: «{p.Name}» en «{ch.Name}»");
        Save();
        return vm;
    }

    public void RemoveVst(VstVM vm)
    {
        Unload(vm, keepSettings: false);
        vm.Channel.Effects.Remove(vm);
        vm.Channel.Config.Vst?.Remove(vm.Effect);
        AppLog.Info($"VST3: «{vm.Name}» fuera de «{vm.Channel.Name}»");
        Save();
    }

    public void OpenVst(VstVM vm)
    {
        if (!vm.CanOpen) return;
        Guard.Set(vm.Effect.Id, true);
        vm.Obs!.OpenWindow();
    }

    void VstToggled(VstVM vm)
    {
        if (vm.Effect.Enabled) StartVst(vm);
        else { Unload(vm, keepSettings: true); vm.Problem = ""; }
        Save();
    }

    void StartVst(VstVM vm)
    {
        vm.Problem = "";
        var e = vm.Effect;
        if (Engine == null || vm.Channel.Obs == null || vm.Obs != null) return;
        if (VstFiles.Binary(e.Path) == null) { StopVst(vm, L.T("s.vst.falta")); return; }
        Guard.Set(e.Id, true);
        vm.Info = default;
        vm.Started = DateTime.UtcNow;
        vm.Obs = ObsVst.Add(Engine, vm.Channel.Obs, e.PluginId, e.Path, vm.Channel.Name, e.State, e.Control);
        if (vm.Obs == null) { StopVst(vm, L.T("s.vst.nocarga")); return; }
        _vst.Add(vm);
        // El orden de la lista, y «bajar cuando hablo» siempre al final.
        foreach (var other in vm.Channel.Effects) other.Obs?.MoveLast();
        if (_duck.TryGetValue(vm.Channel.Config.Id, out var duck)) duck.MoveLast();
        vm.Refresh();
    }

    /// <summary>Lo apaga la app: queda en la lista, con el porqué.</summary>
    void StopVst(VstVM vm, string why)
    {
        Unload(vm, keepSettings: true);
        vm.Effect.Enabled = false;
        vm.Problem = why;
        AppLog.Warn($"VST3: «{vm.Name}» apagado en «{vm.Channel.Name}»: {why}");
        AddActivity(L.F("s.act.vst", vm.Name, why), "warn");
        Save();
    }

    void Unload(VstVM vm, bool keepSettings)
    {
        if (vm.Obs is { } obs)
        {
            if (keepSettings && vm.Info.Status != VstStatus.Failed) { obs.Capture(300); KeepSettings(vm); }
            obs.Remove();
            vm.Obs = null;
        }
        _vst.Remove(vm);
        Guard.Set(vm.Effect.Id, false);
        vm.Info = default;
    }

    static bool KeepSettings(VstVM vm)
    {
        var (state, control) = vm.Obs!.Saved();
        if (string.IsNullOrEmpty(state) || (state == vm.Effect.State && control == vm.Effect.Control)) return false;
        vm.Effect.State = state;
        vm.Effect.Control = control ?? "";
        return true;
    }

    /// <summary>Una vez por segundo; sin efectos no hace nada.</summary>
    void TickVst()
    {
        bool save = false;
        foreach (var vm in _vst.ToList())
        {
            var was = vm.Info;
            vm.Info = vm.Obs!.Read();
            if (vm.Info.Status >= VstStatus.Failed)
            {
                StopVst(vm, L.T(vm.Info.Status switch { VstStatus.Slow => "s.vst.lento", VstStatus.Damaged => "s.vst.danado", _ => "s.vst.nocarga" }));
                continue;
            }
            // Ya sonó unos segundos y no tiene la ventana abierta: si el programa se cierra ahora, no se le echa la culpa.
            Guard.Set(vm.Effect.Id, vm.Info.Window == 1 || vm.Info.Status != VstStatus.Ready || DateTime.UtcNow - vm.Started < TimeSpan.FromSeconds(5));
            if (vm.Info.Version != was.Version) save |= KeepSettings(vm);
            if (vm.Info.Status != was.Status || vm.Info.Window != was.Window || vm.Info.Latency != was.Latency) vm.Refresh();
        }
        if (save) Save();
    }

    void RemoveVstOf(string id)
    {
        foreach (var vm in _vst.Where(v => v.Channel.Config.Id == id).ToList()) Unload(vm, keepSettings: false);
    }

    /// <summary>Al cerrar: los últimos ajustes, con un tope para todos juntos.</summary>
    void ReleaseVst()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool save = false;
        foreach (var vm in _vst)
        {
            if (vm.Info.Status == VstStatus.Ready) vm.Obs!.Capture((int)Math.Max(0, 1000 - clock.ElapsedMilliseconds));
            save |= KeepSettings(vm);
            vm.Obs!.Dispose();
            vm.Obs = null;
            Guard.Set(vm.Effect.Id, false);
        }
        _vst.Clear();
        if (save) Save();
    }
}
