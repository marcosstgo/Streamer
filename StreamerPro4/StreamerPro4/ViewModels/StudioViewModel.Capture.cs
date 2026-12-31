using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Captura de pantalla y de juegos:
/// - el método de la fuente Monitor (Automático / DXGI / WGC) desde su ⚙;
/// - el aviso «Este juego no deja que se capture como Juego» con «Cambiar a Ventana» cuando game_capture no engancha
///   (anti-trampas). Se entera por las líneas de registro que libobs ya manda: nada de temporizadores ni sondeos.
/// </summary>
public partial class StudioViewModel
{
    // ================================================================ método de la fuente Monitor

    public MonitorCaptureMethod MonitorMethodOf(SourceVM s) => MonitorCapture.Saved(s.Config);

    /// <summary>Cambia el método de una fuente Monitor y se lo pasa a libobs enseguida (monitor_capture lo aplica en vivo).</summary>
    public void SetMonitorMethod(SourceVM s, MonitorCaptureMethod m)
    {
        if (s.Config.Kind != SourceKind.Monitor || MonitorCapture.Saved(s.Config) == m) return;
        MonitorCapture.Set(s.Config, m);
        s.Obs?.Update(SourceFactory.SettingsFor(s.Config)); // escribe en sp4.log qué método quedó y por qué
        Save();
        AddActivity(L.F("s.monitor.metodo.cambio", s.Config.Name, L.T("s.monitor.metodo." + MonitorCapture.ToSetting(m))), "info");
    }

    // ================================================================ Juego que no engancha

    readonly GameHookWatch _hookWatch = new();
    bool _hookWatchOn;

    /// <summary>Se llama una vez al arrancar el motor: escucha las líneas de game_capture.</summary>
    void StartHookWatch()
    {
        if (_hookWatchOn) return;
        _hookWatchOn = true;
        ObsEngine.Log += OnObsLogForHooks;
    }

    void StopHookWatch()
    {
        if (!_hookWatchOn) return;
        _hookWatchOn = false;
        ObsEngine.Log -= OnObsLogForHooks;
    }

    /// <summary>
    /// Llega desde el hilo de libobs: solo compara el prefijo «[game-capture: '» (las demás líneas salen enseguida) y,
    /// si hay que avisar, pasa el aviso a la interfaz.
    /// </summary>
    void OnObsLogForHooks(ObsLogLevel level, string text)
    {
        (string? Device, string Source)? audio = AudioNames.Opened(text) is { } o ? (o.Device, o.Source) : AudioNames.Lost(text) is { } lost ? (null, lost) : null;
        if (audio is { } a)
        {
            if (System.Windows.Application.Current?.Dispatcher is { } ui) ui.BeginInvoke(() => NoteOpenedDevice(a.Device, a.Source));
            return;
        }
        if (GameHookWatch.Parse(text) is not { } ev || ev.What == GameHookWatch.Event.None) return;
        bool warn = _hookWatch.Note(ev.Source, ev.What, DateTime.Now, ev.Exe);
        if (!warn && ev.What != GameHookWatch.Event.Hooked) return;
        void Show()
        {
            if (warn) ShowGameHookNotice(ev.Source, ev.What == GameHookWatch.Event.Busy);
            else if (_hookNoticeSource != null && LibobsName(_hookNoticeSource) == ev.Source) CloseGameHookNotice(); // ya entró
        }
        if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(Show); else Show();
    }

    SourceVM? _hookNoticeSource;
    bool _hookNotice;
    string? _hookBusyText; // el juego lo tiene otro programa (o fuente); null = no engancha (anti-trampas)

    /// <summary>El aviso de arriba con «Cambiar a Ventana» (no es una ventana: no roba el foco del juego).</summary>
    public bool GameHookNoticeVisible { get => _hookNotice; private set { if (Set(ref _hookNotice, value)) Raise(nameof(GameHookNoticeText)); } }
    public string GameHookNoticeText => _hookBusyText ?? L.F("s.juego.aviso", _hookNoticeSource?.Config.Name ?? "");
    /// <summary>«Cambiar a Ventana» solo si se sabe qué ventana (o .exe) capturar.</summary>
    public bool GameHookCanReplace => _hookNoticeSource != null &&
        GameHookWatch.WindowFor(_hookNoticeSource.Config, _hookWatch.ExeOf(LibobsName(_hookNoticeSource))) != null;

    /// <summary>
    /// El nombre con que libobs conoce la fuente (el de sus líneas de registro). Es el de cuando se creó: cambiarle el
    /// nombre en la lista no se lo cambia en libobs. Un juego en varias escenas es una sola captura, con un solo nombre.
    /// </summary>
    string LibobsName(SourceVM s) => SharedCameraOf(s)?.Name ?? s.Obs?.Name ?? SourceFactory.InternalName(s.Config);

    /// <summary>Fuentes Juego avisadas en esta sesión (para el autotest).</summary>
    public List<string> GameHookWarnings { get; } = new();

    /// <summary>Quién puede tener el juego: otra fuente de aquí o los programas conocidos que estén abiertos.</summary>
    string BusyText(string internalName, string name)
    {
        if (_hookWatch.OtherHooked(internalName) is { } mine)
        {
            string other = Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => LibobsName(s) == mine)?.Config.Name ?? mine;
            return L.F("s.juego.ocupado.fuente", name, other);
        }
        var open = new List<string>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
            using (p)
                if (p.Id != Environment.ProcessId && GameHookWatch.KnownCapturers.TryGetValue(p.ProcessName, out var app) && !open.Contains(app)) open.Add(app);
        return open.Count > 0 ? L.F("s.juego.ocupado.programa", name, string.Join(", ", open)) : L.F("s.juego.ocupado", name);
    }

    void ShowGameHookNotice(string internalName, bool busy)
    {
        var src = Scenes.OrderBy(sc => sc == SelectedScene ? 0 : 1).SelectMany(s => s.Sources).FirstOrDefault(s => s.Config.Kind == SourceKind.Game && LibobsName(s) == internalName);
        if (src == null) return; // se quitó mientras tanto
        _hookNoticeSource = src;
        GameHookWarnings.Add(src.Config.Name);
        _hookBusyText = busy ? BusyText(internalName, src.Config.Name) : null;
        if (busy) AppLog.Warn($"Juego ocupado (exe: {_hookWatch.ExeOf(internalName) ?? "?"}): {_hookBusyText}");
        else AppLog.Warn($"Juego «{src.Config.Name}»: el gancho no cargó en {GameHookWatch.Patience.TotalSeconds:0} s (libobs repite «hook not loaded yet»; " +
                    $"suele ser el anti-trampas). Aviso con «Cambiar a Ventana» (exe: {_hookWatch.ExeOf(internalName) ?? "?"})");
        AddActivity(_hookBusyText ?? L.F("s.juego.aviso.corto", src.Config.Name), "warn");
        Raise(nameof(GameHookNoticeText));
        Raise(nameof(GameHookCanReplace));
        GameHookNoticeVisible = true;
    }

    public void CloseGameHookNotice() { GameHookNoticeVisible = false; _hookNoticeSource = null; _hookBusyText = null; }

    /// <summary>«Cambiar a Ventana» del aviso.</summary>
    public bool ReplaceGameFromNotice()
    {
        var src = _hookNoticeSource;
        bool ok = false;
        if (src != null)
        {
            // El mismo juego en otras escenas tampoco va a enganchar: se cambian todas.
            string name = LibobsName(src);
            foreach (var g in Scenes.SelectMany(s => s.Sources).Where(s => s.Config.Kind == SourceKind.Game && LibobsName(s) == name).ToList())
                ok |= ReplaceGameWithWindow(g);
        }
        if (ok) CloseGameHookNotice();
        return ok;
    }

    /// <summary>
    /// Cambia una fuente Juego por una Ventana de la misma ventana (o .exe), con WGC, en el mismo lugar de la lista y con
    /// la misma posición, tamaño, estilo y color (también en el vertical).
    /// </summary>
    public bool ReplaceGameWithWindow(SourceVM game)
    {
        if (Engine == null || game.Config.Kind != SourceKind.Game) return false;
        var scene = Scenes.FirstOrDefault(sc => sc.Sources.Contains(game));
        if (scene == null) return false;
        string internalName = LibobsName(game);
        int idx = scene.Sources.IndexOf(game);
        var r = GameHookWatch.ReplaceInScene(scene.Config, game.Config.Id, _hookWatch.ExeOf(internalName));
        if (r == null) { AddActivity(L.T("s.juego.sinventana"), "warn"); return false; }
        bool selected = SelectedSource == game;
        var crops = CropsOf(scene, game.Config.Id);
        foreach (var c in crops) DisposeSource(c);
        DisposeSource(game);
        if (!Scenes.SelectMany(s => s.Sources).Any(s => s != game && s.Config.Kind == SourceKind.Game && LibobsName(s) == internalName)) _hookWatch.Forget(internalName);
        var vm = new SourceVM(r.Value.New, Save, this);
        CreateInScene(scene, vm);
        scene.Sources[idx] = vm;
        // libobs: lo nuevo entra encima; se baja a su lugar (0 = fondo, la lista va de arriba hacia abajo).
        vm.Item?.SetOrderPosition(scene.Sources.Count - 1 - crops.Count(c => scene.Sources.IndexOf(c) > idx) - idx);
        CreateCrops(scene, crops); // los recortes del juego siguen, ahora de la ventana
        VerticalSourcesChanged(scene);
        if (selected || SelectedSource == null) SelectedSource = vm;
        RebuildMixer();
        RefreshDetails();
        Save();
        string w = r.Value.New.Settings["window"];
        AppLog.Info($"Juego «{vm.Config.Name}» cambiado a Ventana (WGC), exe {w[(w.LastIndexOf(':') + 1)..].Replace("#3A", ":")}");
        AddActivity(L.F("s.juego.cambiado", vm.Config.Name), "ok");
        return true;
    }
}
