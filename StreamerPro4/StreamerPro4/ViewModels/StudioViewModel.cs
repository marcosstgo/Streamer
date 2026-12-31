using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

public enum EngineState { Starting, Ready, Failed }
public enum LiveState { Idle, Connecting, Live, Reconnecting, Stopping }

public sealed record ActivityItem(string Time, string Text, string Kind);

/// <summary>Totales de la última transmisión (para el resumen y el autotest).</summary>
public sealed record StreamTotals(ulong Bytes, int Frames, int Dropped, TimeSpan Duration, string Encoder);

/// <summary>
/// El estudio: arranca el motor, arma escenas y fuentes en libobs desde lo guardado, maneja el mezclador
/// y la transmisión, y expone todo lo que la ventana principal muestra.
/// </summary>
public sealed partial class StudioViewModel : ObservableObject, IDisposable
{
    public AppOptions Options { get; }
    public ConfigStore Store { get; private set; } = null!;
    public AppSettings Settings { get; private set; } = new();
    public SceneCollection Collection { get; private set; } = new();
    public ObsEngine? Engine { get; private set; }

    public ObservableCollection<SceneVM> Scenes { get; } = new();
    public ObservableCollection<AudioChannelVM> Mixer { get; } = new();
    public ObservableCollection<ActivityItem> Activity { get; } = new();

    /// <summary>Clave para el autotest (variable de entorno); nunca se guarda en disco en texto plano.</summary>
    public string? KeyOverride { get; set; }

    ObsStream? _stream;
    ObsDisplay? _display;
    readonly Dictionary<string, AudioChannelVM> _channels = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    DateTime? _liveSince;
    ulong _lastBytes;
    double _lastBytesAt;
    TimeSpan _lastCpu;
    double _lastCpuAt;
    bool _ticking;

    public event Action<double>? BitrateSample;

    public StudioViewModel(AppOptions options)
    {
        Options = options;
        ChatHub.Offline = options.AutoTest;
        ChatHub.Changed += ChatChanged;
        _timer.Tick += async (_, _) => await TickAsync();
    }

    // ================================================================ estado para la interfaz

    EngineState _engineState = EngineState.Starting;
    public EngineState EngineState { get => _engineState; private set { if (Set(ref _engineState, value)) Raise(nameof(EngineText)); } }

    LiveState _liveState = LiveState.Idle;
    /// <summary>Cambia cada vez que una transmisión empieza o termina: la confirmación de TERMINAR desde una botonera
    /// queda amarrada a la transmisión que estaba al aire cuando se pidió.</summary>
    public long LiveSession { get; private set; }
    public LiveState LiveState
    {
        get => _liveState;
        private set
        {
            bool wasIdle = _liveState == LiveState.Idle;
            if (!Set(ref _liveState, value)) return;
            if (wasIdle != (value == LiveState.Idle)) LiveSession++;
            if (value == LiveState.Idle) UpdateMarkers();
            Raise(nameof(IsLive)); Raise(nameof(IsBusy)); Raise(nameof(CanEditVideo)); Raise(nameof(StatusText)); Raise(nameof(LiveButtonText));
            Raise(nameof(HorizontalIsLive)); Raise(nameof(VerticalIsLive)); Raise(nameof(VerticalStatusText)); Raise(nameof(VerticalCanRetry));
            Raise(nameof(CanSwitchDestinations));
        }
    }
    public bool IsLive => LiveState is LiveState.Live or LiveState.Reconnecting;
    public bool IsBusy => LiveState is LiveState.Connecting or LiveState.Stopping;
    /// <summary>Formato y lienzo se cambian sin transmitir ni grabar (la grabación usa los lienzos).</summary>
    public bool CanEditVideo => LiveState == LiveState.Idle && !RecordingOn && !ClipsOn;

    public string StatusText => LiveState switch
    {
        LiveState.Connecting => L.T("s.estado.conectando"),
        LiveState.Live => L.T("s.estado.envivo"),
        LiveState.Reconnecting => L.T("s.estado.reconectando"),
        LiveState.Stopping => L.T("s.estado.terminando"),
        _ when RecordingOn => L.T(RecordingPaused ? "s.rec.pausa" : "s.v.grabando"),
        _ => EngineState == EngineState.Ready ? L.T("s.estado.listo") : EngineState == EngineState.Failed ? L.T("s.estado.sinmotor") : L.T("s.estado.arrancando"),
    };

    public string LiveButtonText => LiveState switch
    {
        LiveState.Connecting => L.T("s.vivo.conectando"),
        LiveState.Stopping => L.T("s.vivo.terminando"),
        LiveState.Live or LiveState.Reconnecting => L.T("s.vivo.terminar"),
        _ => L.T("s.vivo.salir"),
    };

    string _timeText = "00:00:00";
    public string TimeText { get => _timeText; private set => Set(ref _timeText, value); }
    string _kbpsText = "0";
    public string KbpsText { get => _kbpsText; private set => Set(ref _kbpsText, value); }
    string _droppedText = "0";
    public string DroppedText { get => _droppedText; private set => Set(ref _droppedText, value); }
    string _droppedPctText = "0.0 %";
    public string DroppedPctText { get => _droppedPctText; private set => Set(ref _droppedPctText, value); }
    string _cpuText = "—";
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    string _fpsText = "—";
    public string FpsText { get => _fpsText; private set => Set(ref _fpsText, value); }
    string _encoderText = "—";
    public string EncoderText { get => _encoderText; private set => Set(ref _encoderText, value); }
    string _lagText = "";
    readonly LagNotice _lag = new();
    /// <summary>Cuadros atrasados desde que abrió el motor (para el informe; en la ventana solo sale el aviso).</summary>
    public uint LaggedTotal { get; private set; }
    public string LagText { get => _lagText; private set => Set(ref _lagText, value); }
    string? _banner;
    /// <summary>Mensaje de error visible (null = oculto).</summary>
    public string? Banner { get => _banner; set => Set(ref _banner, value); }

    /// <summary>Dirección completa sin la clave («rtmp://media.corillo.live/live/marcos»): registro y tooltip.</summary>
    public string DestinationText
    {
        get
        {
            if (HorizontalMain is not { } m) return L.T("s.multi.ninguno");
            var (server, channel) = Platforms.Resolve(m);
            return StreamTarget.Describe(server, channel);
        }
    }
    /// <summary>Lo que cabe en la tarjeta: el canal en Corillo («katatonia»), el servidor corto en las demás.</summary>
    public string DestinationShort => HorizontalMain is { } m ? Platforms.ShortText(m) : L.T("s.multi.ninguno");
    public string PlatformText => HorizontalMain is not { } m ? L.T("s.multi.apagado")
        : Platforms.Get(m.Platform) is { } p && p.Id != Platforms.Custom ? p.Name : L.T("s.destino.personalizado");
    public string CanvasText => $"{Settings.Width}×{Settings.Height}  ·  {Settings.Fps} fps  ·  {Settings.BitrateKbps} kbps";
    public string EngineText => EngineState switch
    {
        EngineState.Ready => $"libobs {Engine?.Version} · Direct3D 11 · {EncoderChoice.Friendly(EncoderChoice.Pick(Engine?.EncoderTypes ?? Array.Empty<string>(), Settings.Encoder))}",
        EngineState.Failed => L.T("s.estado.sinmotor"),
        _ => L.T("s.estado.arrancando"),
    };

    public StreamTotals? LastTotals { get; private set; }

    /// <summary>Últimos números de la transmisión (kbps enviados, cuadros perdidos y su %), para el control local.</summary>
    public (int Kbps, int Dropped, double DroppedPct) LiveNumbers { get; private set; }

    /// <summary>Estado del control local (Stream Deck) para Ajustes: «Escuchando en 127.0.0.1:4466 · 1 conectado».</summary>
    string _remoteStatus = "";
    public string RemoteControlStatus { get => _remoteStatus; set => Set(ref _remoteStatus, value); }

    /// <summary>Se guardaron los Ajustes (el control local se prende, se apaga o cambia de puerto).</summary>
    public event Action? SettingsApplied;
    public bool PreviewCreated => _display != null;

    SceneVM? _selectedScene;
    public SceneVM? SelectedScene
    {
        get => _selectedScene;
        set
        {
            if (value == null || value == _selectedScene) return;
            _selectedScene = value;
            Raise();
            Raise(nameof(Sources));
            ActivateScene(value);
        }
    }

    /// <summary>Fuentes «Música» del mezclador (para el autotest).</summary>
    public IEnumerable<AudioChannelVM> MusicChannels => _channels.Values.Where(c => c.Music != null && c.IsMusic);

    /// <summary>Todos los reproductores: música (global) y listas de videos de todas las escenas (con su configuración).</summary>
    IEnumerable<(SourceConfig Cfg, MusicPlayer Player)> AllPlayers =>
        _channels.Values.Where(c => c.IsGlobal && c.Music != null).Select(c => (c.Config, c.Music!))
            .Concat(Scenes.SelectMany(sc => sc.Sources).Where(s => s.Player != null).Select(s => (s.Config, s.Player!)));

    /// <summary>Fuentes «Video o archivo» que tocan una carpeta en lista (para el autotest).</summary>
    public IEnumerable<SourceVM> VideoPlaylists => Scenes.SelectMany(sc => sc.Sources).Where(s => s.Player != null);

    public ObservableCollection<SourceVM> Sources => _selectedScene?.Sources ?? new();

    SourceVM? _selectedSource;
    public SourceVM? SelectedSource { get => _selectedSource; set => Set(ref _selectedSource, value); }

    // ================================================================ arranque

    (ConfigStore Store, AppSettings Settings, string? Root, ObsEngine? Engine, Task? Start)? _early;

    /// <summary>
    /// El motor empieza a prenderse en su hilo mientras se arma la ventana (unos 0.3 s que antes esperaba). Si falla, el error
    /// sale donde siempre, en InitializeAsync.
    /// </summary>
    public void StartEngineEarly()
    {
        if (_early != null) return;
        var store = new ConfigStore(Options.DataDir);
        var settings = store.LoadSettings();
        string? root = Options.ObsRoot ?? ObsEngine.FindObsRoot(AppContext.BaseDirectory);
        if (root == null) { _early = (store, settings, null, null, null); return; }
        if (Options.AutoTest && Options.WindowsRuntimeDir != null) ObsEngine.WindowsRuntimeDir = Options.WindowsRuntimeDir;
        var engine = new ObsEngine(root);
        _early = (store, settings, root, engine, engine.StartAsync(new VideoSettings(settings.Width, settings.Height, settings.Fps)));
    }

    volatile bool _stopStarting;
    /// <summary>Se está cerrando con la app todavía abriendo: que no cree las escenas.</summary>
    public void StopStarting() => _stopStarting = true;

    public async Task InitializeAsync()
    {
        StartEngineEarly();
        var early = _early!.Value;
        Store = early.Store;
        Settings = early.Settings;
        RaiseSettingsTexts();
        AddActivity(L.T("s.act.iniciando"), "info");

        if (early.Engine == null)
        {
            EngineState = EngineState.Failed;
            Banner = L.T("s.error.sinobs");
            AppLog.Error("No encuentro el runtime de OBS (carpeta «obs» junto a la app)");
            AddActivity(Banner, "error");
            CheckStartupHealth();
            return;
        }

        try
        {
            Engine = early.Engine;
            var sw = Stopwatch.StartNew();
            await early.Start!;
            AppLog.Info($"Motor listo ({sw.ElapsedMilliseconds} ms de espera); módulos: {string.Join(", ", Engine.LoadedModules)}");
        }
        catch (Exception ex)
        {
            EngineState = EngineState.Failed;
            if (ex is VcRuntimeException) VcRuntimeNotice = L.T("s.error.vc");
            Banner = VcRuntimeNotice ?? L.F("s.error.motor", ex.Message);
            AppLog.Crash("El motor no arrancó", ex);
            AddActivity(Banner, "error");
            CheckStartupHealth();
            return;
        }

        if (_stopStarting) return;
        var engine = Engine;
        StartHookWatch(); // antes de crear las fuentes: la fuente Juego empieza a intentar enseguida
        ApplyMonitoringDevice(); // «Escuchar por» antes de crear las fuentes
        var loaded = Options.AutoTest && !Options.FirstRunOnly && AppOptions.VstGuilty == null ? null : Store.LoadScenes();
        if (loaded == null)
        {
            loaded = SceneCollection.CreateDefault(L.T("s.tipo.fondo"));
            if (Options.AutoTest && !Options.FirstRunOnly) AddAutoTestSources(loaded, await Task.Run(() => ObsCatalog.Monitors(engine)));
            Store.SaveScenes(loaded);
            AppLog.Info("Primera vez: escena «Principal» con el fondo animado de Streamer Pro, audio del escritorio y micrófono");
        }
        Collection = loaded;
        HarmonizeCameras();

        // Crear todo en libobs fuera del hilo de la interfaz; luego llenar las listas.
        var built = await Task.Run(() => Collection.Scenes.Select(BuildScene).ToList());
        var audio = await Task.Run(() => Collection.Audio.Select(c => BuildChannel(c, true)).ToList());
        await Task.Run(() => ApplySceneVst(built));
        foreach (var s in built) Scenes.Add(s);
        foreach (var a in audio) _channels[a.Config.Id] = a;
        AssignAudioChannels();
        RefreshDuckingTriggers();
        RefreshDuckTargets();
        ApplyDucking();

        EngineState = EngineState.Ready;
        RaiseMultiTexts();
        RefreshSdrWhite();
        UpdateActionKeys();
        Raise(nameof(StatusText));
        Raise(nameof(EngineText));
        SelectedScene = Scenes.FirstOrDefault(s => s.Name == Collection.CurrentScene) ?? Scenes.FirstOrDefault();
        if (Format != OutputFormat.Horizontal) ApplyFormat(); // el lienzo vertical solo se crea si el formato lo usa
        AddActivity(L.F("s.act.listo", Engine.Version), "ok");
        CheckStartupHealth();
        _timer.Start();
    }

    void AddAutoTestSources(SceneCollection c, IReadOnlyList<MonitorInfo> monitors)
    {
        var principal = c.Scenes[0];
        // El autotest mide con la pantalla, no con el fondo de la primera vez (ese tiene su prueba: --solo-primera).
        foreach (var m in monitors) AppLog.Info($"Monitor: {m.Label}{(m.IsPrimary ? " (principal)" : "")}");
        var screen = new SourceConfig { Kind = SourceKind.Monitor, Name = "Pantalla" };
        if (MonitorInfo.PickPrimary(monitors) is { } primary)
        {
            screen.Settings["monitor_id"] = primary.Id;
            screen.Settings["label"] = primary.FriendlyName;
        }
        principal.Sources.Clear();
        principal.Sources.Add(screen);
        principal.Sources.Add(new SourceConfig { Kind = SourceKind.Color, Name = "Fondo", Settings = { ["color"] = "4280687124" } });
        if (!string.IsNullOrEmpty(Options.VideoPath))
            principal.Sources.Insert(0, new SourceConfig { Kind = SourceKind.Media, Name = "Video de prueba", Settings = { ["local_file"] = Path.GetFullPath(Options.VideoPath) } });
        if (!string.IsNullOrEmpty(Options.MusicDir))
            c.Audio.Add(AudioDefaults.ApplyFactory(new SourceConfig
            {
                Kind = SourceKind.Music, Name = "Música de prueba",
                Settings = { [MusicKeys.Folder] = Path.GetFullPath(Options.MusicDir), [MusicKeys.Repeat] = "true", [MusicKeys.Shuffle] = "false" },
            }));
        if (!string.IsNullOrEmpty(Options.AudioTestDir))
        {
            // Mezcla: un «juego» con un tono seguido, una «voz» (tono de 4 s que el autotest vuelve a tocar cuando quiere)
            // y ruido blanco con el filtro de ruido. El runner no tiene micrófono: la voz es un archivo y es la que dispara.
            string dir = Path.GetFullPath(Options.AudioTestDir);
            SourceConfig File(string name, string file, bool loop) => AudioDefaults.ApplyFactory(new SourceConfig
            {
                Kind = SourceKind.Media, Name = name,
                Settings = { ["local_file"] = Path.Combine(dir, file), ["looping"] = loop ? "true" : "false" },
            });
            var juego = File(AutoTestNames.Game, "juego.wav", true);
            var voz = File(AutoTestNames.Voice, "voz.wav", false);
            var ruido = File(AutoTestNames.Noise, "ruido.wav", true);
            ruido.NoiseSuppression = true;
            c.Audio.Add(juego); c.Audio.Add(voz); c.Audio.Add(ruido);
            // Una voz más bajita (−25 dBFS de pico) para probar «Calibrar».
            if (System.IO.File.Exists(Path.Combine(dir, "voz-baja.wav"))) c.Audio.Add(File(AutoTestNames.QuietVoice, "voz-baja.wav", false));
            c.Ducking = new DuckingConfig { Enabled = false, TriggerId = voz.Id };
        }
    }

    SceneVM BuildScene(SceneConfig cfg)
    {
        var vm = new SceneVM(cfg) { Obs = ObsScene.Create(Engine!, cfg.Name) };
        // La lista va de arriba hacia abajo; libobs pone encima lo último que se agrega: se agrega al revés.
        var items = cfg.Sources.Select(c => new SourceVM(c, Save, this)).ToList();
        foreach (var it in items) vm.Sources.Add(it);
        for (int i = items.Count - 1; i >= 0; i--) if (!GameCrop.Is(items[i].Config)) CreateInScene(vm, items[i]);
        CreateCrops(vm, items.Where(s => GameCrop.Is(s.Config))); // después: necesitan la fuente de donde salen
        vm.Sources.CollectionChanged += (_, _) => vm.RefreshSummary();
        return vm;
    }

    void CreateInScene(SceneVM scene, SourceVM src)
    {
        if (VideoKeys.IsPlaylist(src.Config))
        {
            // Lista de videos: como la música, nunca toca sola. Se escoge el video (el último que sonó) y la fuente se
            // crea sin archivo (no lee nada) hasta ▶ o, si se escogió, hasta salir en vivo.
            src.Player = new MusicPlayer(src.Config, Save, AddActivity);
            src.Player.Prepare();
            var obsCfg = new SourceConfig { Id = src.Config.Id, Kind = src.Config.Kind, Name = src.Config.Name, Settings = new(src.Config.Settings) { [MusicKeys.TrackFile] = "" } };
            src.Obs = SourceFactory.Create(Engine!, obsCfg);
            src.Player.Attach(src.Obs, paused: true);
            var player = src.Player;
            player.HwDecodeChanged = () => { if (_channels.TryGetValue(src.Config.Id, out var c)) c.RaiseHwDecode(); };
        }
        else src.Obs = GameCrop.Is(src.Config) ? CreateCrop(scene, src.Config)
            : src.Config.Kind is SourceKind.Camera or SourceKind.Game ? CreateShared(src.Config) : SourceFactory.Create(Engine!, src.Config);
        if (src.Obs == null) { AppLog.Warn($"No se pudo crear la fuente «{src.Config.Name}» ({src.Config.Kind})"); return; }
        src.Item = scene.Obs?.Add(src.Obs, fit: true);
        if (!src.InHorizontal) src.Item?.SetVisible(false);
        if (src.Config.Color?.IsActive == true) ApplyColor(src); // antes que el estilo: LUT → ajustes → estilo
        if (src.Config.Transform != null || src.Config.Style?.IsActive == true) ApplyLayout(src);
        // El audio de la cámara (si trae micrófono) no entra a la mezcla: el micrófono va por «Micrófono» en el mezclador.
        // Una capturadora con «usar el audio del HDMI» sí entra, con su tarjeta en el mezclador.
        if (src.Config.Kind == SourceKind.Camera) ApplyCameraAudio(src);
        ApplySavedMonitor(src.Obs, src.Config);
        if (src.Config.Kind == SourceKind.Monitor && !src.Config.Settings.ContainsKey("monitor_id"))
        {
            // Sin monitor escogido la captura queda negra: usar el principal.
            var primary = MonitorInfo.PickPrimary(MonitorInfo.Parse(src.Obs.GetListItems("monitor_id")));
            if (primary != null)
            {
                src.Config.Settings["monitor_id"] = primary.Id;
                src.Config.Settings["label"] = primary.FriendlyName;
                src.Obs.Update(SourceFactory.SettingsFor(src.Config)); // con el monitor ya escogido: decide el método (HDR → WGC)
            }
        }
    }

    AudioChannelVM BuildChannel(SourceConfig cfg, bool global)
    {
        var ch = new AudioChannelVM(cfg, global, Save) { NoiseChanged = ApplyNoise, HwDecodeChanged = ApplyHwDecode, DelayChanged = ApplyAudioDelay, MonitorChanged = ApplyMonitor };
        var obsCfg = cfg;
        if (cfg.Kind == SourceKind.Music)
        {
            // Escoge la canción (la última que sonó, saltando las que faltan) antes de crear la fuente.
            ch.Music = new MusicPlayer(cfg, Save, AddActivity);
            ch.Music.Prepare();
            // Nunca toca sola: la fuente se crea sin archivo (no lee nada) y la canción queda en pausa hasta ▶
            // o, si se escogió, hasta salir en vivo.
            obsCfg = new SourceConfig { Id = cfg.Id, Kind = cfg.Kind, Name = cfg.Name, Settings = new(cfg.Settings) { [MusicKeys.TrackFile] = "" } };
        }
        ch.Obs = SourceFactory.Create(Engine!, obsCfg);
        ch.Music?.Attach(ch.Obs, paused: true);
        if (ch.Obs != null)
        {
            ch.Obs.Volume = (float)cfg.Volume;
            ch.Obs.Muted = cfg.Muted;
            if (CameraKeys.AudioDelay(cfg) != 0) ch.Obs.SyncOffsetMs = CameraKeys.AudioDelay(cfg);
            ch.Meter = ObsVolMeter.Attach(Engine!, ch.Obs);
            ApplyNoise(ch);
            ApplyVst(ch);
            ApplySavedMonitor(ch.Obs, cfg);
        }
        return ch;
    }

    /// <summary>Audio global en los canales de salida 1, 2, 3... (el 0 es el programa).</summary>
    void AssignAudioChannels()
    {
        if (Engine == null) return;
        for (int i = 1; i <= 8; i++) Engine.SetOutputSource(i, null);
        int n = 1;
        foreach (var cfg in Collection.Audio)
            if (_channels.TryGetValue(cfg.Id, out var ch) && ch.Obs != null && n <= 8)
                Engine.SetOutputSource(n++, ch.Obs);
    }

    // ================================================================ escenas

    void ActivateScene(SceneVM scene)
    {
        if (Engine == null || scene.Obs == null) return;
        // Las dos salidas cambian juntas de escena.
        if (Format.HasHorizontal()) scene.Obs.SetAsProgram();
        _vCanvas?.SetProgram(scene.VObs);
        foreach (var s in Scenes) s.IsProgram = s == scene;
        Collection.CurrentScene = scene.Name;
        SelectedSource = scene.Sources.FirstOrDefault();
        RebuildMixer();
        RefreshDetails();
        Save();
        KeepCapturesWarm();
        SettleSizes();
        AppLog.Info($"Escena en programa: {scene.Name}");
    }

    public void AddScene()
    {
        if (Engine == null) return;
        var cfg = new SceneConfig { Name = Collection.NextSceneName(L.T("s.escena")) };
        Collection.Scenes.Add(cfg);
        var vm = BuildScene(cfg);
        Scenes.Add(vm);
        BuildVerticalScene(vm);
        SelectedScene = vm;
        AddActivity(L.F("s.act.escenanueva", cfg.Name), "info");
    }

    /// <summary>La portada de espera, lista: fondo, bienvenida, cuenta regresiva, chat y barra de datos. En vivo no se cambia sola a ella.</summary>
    public SceneVM? AddCover(SourceConfig chat, SourceConfig bar, int minutes)
    {
        if (Engine == null) return null;
        var cfg = Covers.Build(L.T("s.portada.escena"), chat, bar, minutes, L.T("s.portada.bienvenida"), L.T("s.portada.empezamos"),
            L.T("s.tipo.fondo"), L.T("s.tipo.titulo"), L.T("s.titulo.cuenta"), L.T("s.tipo.chat"), L.T("s.tipo.barra"));
        for (int n = 2; Collection.Scenes.Any(s => s.Name == cfg.Name); n++) cfg.Name = $"{L.T("s.portada.escena")} {n}";
        Collection.Scenes.Add(cfg);
        var vm = BuildScene(cfg);
        Scenes.Add(vm);
        BuildVerticalScene(vm);
        if (!IsLive && !RecordingOn) SelectedScene = vm;
        Save();
        AddActivity(L.F("s.act.escenanueva", cfg.Name), "info");
        return vm;
    }

    public bool RemoveScene(SceneVM scene)
    {
        if (Scenes.Count <= 1) { Banner = L.T("s.error.ultimaescena"); return false; }
        int idx = Scenes.IndexOf(scene);
        var next = Scenes[idx == 0 ? 1 : idx - 1];
        if (SelectedScene == scene) SelectedScene = next;
        foreach (var s in scene.Sources) DisposeSource(s);
        scene.Obs?.Dispose();
        scene.VObs?.Dispose();
        scene.VObs = null;
        Scenes.Remove(scene);
        Collection.Scenes.Remove(scene.Config);
        RefreshDuckTargets();
        ApplyDucking();
        Save();
        return true;
    }

    public void RenameScene(SceneVM scene, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || Scenes.Any(s => s != scene && s.Name == name)) return;
        bool current = Collection.CurrentScene == scene.Name;
        scene.Name = name;
        if (current) Collection.CurrentScene = name;
        RefreshDuckTargets();
        Save();
    }

    public void MoveScene(SceneVM scene, int delta) => MoveSceneTo(scene, Scenes.IndexOf(scene) + delta);

    /// <summary>Cambia el orden de la lista; la escena que está al aire sigue siendo la misma.</summary>
    public void MoveSceneTo(SceneVM scene, int j)
    {
        int i = Scenes.IndexOf(scene);
        if (i < 0 || j < 0 || j >= Scenes.Count || i == j) return;
        Scenes.Move(i, j);
        Collection.Scenes.RemoveAt(i);
        Collection.Scenes.Insert(j, scene.Config);
        Save();
    }

    // ================================================================ fuentes

    /// <summary>Agrega una fuente: las de audio van al mezclador global; las de imagen, encima en la escena actual.</summary>
    /// <param name="into">La escena donde se pidió (si tardó en prepararse y ya se está en otra). null = la escogida.</param>
    AddTarget _addTo;
    /// <summary>«Sale en» del menú Agregar fuente: a qué formato entra lo próximo que se añada.</summary>
    public AddTarget AddTo
    {
        get => _addTo;
        set { _addTo = value; Raise(); Raise(nameof(AddToBoth)); Raise(nameof(AddToHorizontal)); Raise(nameof(AddToVertical)); }
    }
    public bool AddToBoth { get => AddTo == AddTarget.Both; set { if (value) AddTo = AddTarget.Both; } }
    public bool AddToHorizontal { get => AddTo == AddTarget.Horizontal; set { if (value) AddTo = AddTarget.Horizontal; } }
    public bool AddToVertical { get => AddTo == AddTarget.Vertical; set { if (value) AddTo = AddTarget.Vertical; } }

    /// <summary>Lo que se escogió en «Sale en», puesto antes de armar la escena vertical (que no salga ni un cuadro donde no va).</summary>
    void PlaceNewIn(SceneVM scene, SourceConfig cfg, AddTarget to)
    {
        if (_vCanvas == null || GameCrop.Is(cfg) || EnsureLayout(scene).Get(cfg.Id) is not { } item) return;
        if (to == AddTarget.Horizontal) { item.Visible = false; return; }
        if (item.Visible) return;
        // Lo grande que taparía el juego: se pidió en el vertical, así que sale, pero chico.
        item.Visible = true;
        item.Fill = false;
        item.Transform = SourceCanvases.SmallSpot();
    }

    /// <param name="to">Con «Horizontal + Vertical», a cuál entra. null = sin escoger: lo grande empieza escondido en el vertical.</param>
    public void AddSource(SourceConfig cfg, SceneVM? into = null, AddTarget? to = null)
    {
        if (Engine == null) return;
        AudioDefaults.ApplyFactory(cfg); // fuente nueva: niveles de fábrica (las guardadas no se tocan)
        if (cfg.IsAudioOnly)
        {
            // Dos fuentes del mismo tipo y el mismo dispositivo = el audio sale doble: avisar.
            string dev(SourceConfig c) => c.Settings.TryGetValue("device_id", out var d) && d != "" ? d : "default";
            if (cfg.Kind != SourceKind.Music && Collection.Audio.Any(a => a.Kind == cfg.Kind && dev(a) == dev(cfg)))
                AddActivity(L.F("s.act.audiodoble", cfg.Name), "warn");
            Collection.Audio.Add(cfg);
            var ch = BuildChannel(cfg, true);
            _channels[cfg.Id] = ch;
            AssignAudioChannels();
            RebuildMixer();
            ApplyDucking();
            Save();
            AddActivity(L.F("s.act.audionuevo", cfg.Name), "info");
            MaybeShowMonitorHint(cfg);
            CheckVoiceTwice(cfg);
            return;
        }
        var scene = into ?? SelectedScene;
        if (scene == null || !Scenes.Contains(scene)) return; // la borraron mientras tanto
        var vm = new SourceVM(cfg, Save, this);
        int at = AnimatedBackgrounds.Is(cfg) ? AnimatedBackgrounds.NewIndex(scene.Config.Sources) : 0; // un fondo entra detrás de todo
        scene.Config.Sources.Insert(at, cfg);
        if (to == AddTarget.Vertical && _vCanvas != null && !GameCrop.Is(cfg)) cfg.HorizontalVisible = false;
        foreach (var c in CameraSharing.Join(Collection, cfg)) AppLog.Info($"Cámara «{c.Name}»: toma los ajustes de la nueva ({CameraSummary(c)})");
        CreateInScene(scene, vm);
        ApplyCameraDevice(cfg); // la cámara ya estaba abierta con otros ajustes
        scene.Sources.Insert(at, vm);
        if (at > 0) vm.Item?.SetOrderPosition(scene.Sources.Skip(at + 1).Count(s => s.Item != null));
        if (to is { } target) PlaceNewIn(scene, cfg, target);
        VerticalSourcesChanged(scene);
        if (to == AddTarget.Vertical && ShowsBoth) ActiveCanvas = CanvasKind.Vertical;
        if (scene == SelectedScene) SelectedSource = vm;
        // Video nuevo: cuando FFmpeg lo abra se sabe su tamaño; si pasa de 1080p se lee con la tarjeta.
        if (cfg.Kind == SourceKind.Media && !VideoKeys.IsPlaylist(cfg) && !cfg.Settings.ContainsKey("hw_decode")) _hwProbe[cfg.Id] = 0;
        RebuildMixer();
        ApplyDucking();
        RefreshDetails();
        Save();
        AddActivity(L.F("s.act.fuentenueva", cfg.Name), "info");
        // Lo grande que entra con el sitio del juego ya ocupado empieza escondido en el vertical (no tapa lo que había):
        // decirlo, porque si no parece que el video no abrió en el vertical.
        if (to == null && _vCanvas != null && vm.VConfig is { Visible: false }) AddActivity(L.F("s.act.vescondida", cfg.Name), "warn");
        MaybeShowMonitorHint(cfg);
    }

    public void RemoveSource(SourceVM src)
    {
        var scene = SelectedScene;
        if (scene == null) return;
        // Sus recortes se van con ella (no hay de dónde sacarlos).
        foreach (var c in CropsOf(scene, src.Config.Id))
        {
            DisposeSource(c);
            scene.Sources.Remove(c);
            scene.Config.Sources.Remove(c.Config);
        }
        int idx = scene.Sources.IndexOf(src);
        DisposeSource(src);
        scene.Sources.Remove(src);
        scene.Config.Sources.Remove(src.Config);
        VerticalSourcesChanged(scene);
        SelectedSource = scene.Sources.Count == 0 ? null : scene.Sources[Math.Clamp(idx, 0, scene.Sources.Count - 1)];
        RebuildMixer();
        Save();
    }

    /// <summary>Cambia un fondo animado que ya está en la escena (se ve en el próximo cuadro).</summary>
    public void UpdateBackground(SourceVM s, SourceConfig from)
    {
        if (!AnimatedBackgrounds.Is(s.Config)) return;
        AnimatedBackgrounds.Copy(from, s.Config);
        s.Obs?.Update(SourceFactory.SettingsFor(s.Config));
        Save();
    }

    /// <summary>Cambia un título que ya está en la escena: otro texto o estilo vuelve a entrar; un color cambia sin brincar.</summary>
    public void UpdateTitle(SourceVM s, SourceConfig from)
    {
        if (!Titles.Is(s.Config)) return;
        Titles.Copy(from, s.Config);
        s.Obs?.Update(SourceFactory.SettingsFor(s.Config));
        Save();
    }

    /// <summary>Cambia un chat o una barra de datos que ya está en la escena.</summary>
    public void UpdatePanel(SourceVM s, SourceConfig from)
    {
        if (ChatPanel.Is(s.Config) && ChatPanel.Is(from)) ChatPanel.Copy(from, s.Config);
        else if (InfoBar.Is(s.Config) && InfoBar.Is(from)) InfoBar.Copy(from, s.Config);
        else return;
        s.Obs?.Update(SourceFactory.SettingsFor(s.Config));
        Save();
    }

    /// <summary>El último chat que se puso, para no volver a escribir el canal.</summary>
    public SourceConfig? AnyChat => Collection.Scenes.SelectMany(s => s.Sources).LastOrDefault(ChatPanel.Is);

    void ChatChanged(string platform, string channel, ChatState state)
    {
        if (state == ChatState.NotFound) AddActivity(L.F("s.act.chatnoesta", channel, platform), "warn");
    }

    void DisposeSource(SourceVM s)
    {
        if (ReferenceEquals(_hookNoticeSource, s)) CloseGameHookNotice();
        DisposeVertical(s);
        if (ChatPanel.Is(s.Config)) ChatHub.Forget(s.Config.Id);
        _vLaidOutSize.Remove(s.Config.Id);
        if (_channels.Remove(s.Config.Id, out var ch)) ch.Meter?.Dispose();
        s.Player?.Dispose();
        s.Player = null;
        RemoveFilters(s.Config.Id);
        RemoveColor(s.Config.Id);
        RemoveStyle(s.Config.Id);
        _laidOutSize.Remove(s.Config.Id);
        _cropped.Remove(s.Config.Id);
        _hwProbe.Remove(s.Config.Id);
        s.Item?.Remove();
        s.Obs?.Remove();
        ReleaseCamera(s.Config.Id); // después del espejo
        s.Item = null; s.Obs = null;
    }

    /// <summary>-1 sube (queda encima), +1 baja.</summary>
    public void MoveSource(SourceVM src, int delta) => MoveSourceTo(src, (SelectedScene?.Sources.IndexOf(src) ?? -1) + delta);

    /// <summary>La pone en ese puesto de la lista (0 = encima de todo).</summary>
    public void MoveSourceTo(SourceVM src, int j)
    {
        var scene = SelectedScene;
        if (scene == null) return;
        int i = scene.Sources.IndexOf(src);
        if (i < 0 || i == j || j < 0 || j >= scene.Sources.Count) return;
        scene.Sources.Move(i, j);
        scene.Config.Sources.RemoveAt(i);
        scene.Config.Sources.Insert(j, src.Config);
        // libobs cuenta desde el fondo, y solo las que se pudieron crear.
        src.Item?.SetOrderPosition(scene.Sources.Skip(j + 1).Count(s => s.Item != null));
        VerticalSourcesChanged(scene);
        Save();
    }

    public void RemoveAudio(AudioChannelVM ch)
    {
        if (!ch.IsGlobal) return;
        if (ch == _voiceMix || ch == _voiceMic) CloseVoiceNotice();
        _channels.Remove(ch.Config.Id);
        Collection.Audio.Remove(ch.Config);
        ch.Music?.Dispose();
        ch.Meter?.Dispose();
        RemoveFilters(ch.Config.Id);
        ch.Obs?.Remove();
        AssignAudioChannels();
        RebuildMixer();
        ApplyDucking(); // si era el micrófono que disparaba, pasa al siguiente
        Save();
    }

    /// <summary>Mezclador = audio global + fuentes de la escena actual que tienen audio (videos).</summary>
    void RebuildMixer()
    {
        var wanted = new List<AudioChannelVM>();
        foreach (var cfg in Collection.Audio)
            if (_channels.TryGetValue(cfg.Id, out var ch)) wanted.Add(ch);
        foreach (var s in SelectedScene?.Sources ?? new())
        {
            if (s.Obs == null || !HasSceneAudio(s)) continue;
            if (!_channels.TryGetValue(s.Config.Id, out var ch))
            {
                ch = new AudioChannelVM(s.Config, false, Save) { Music = s.Player, Obs = s.Obs, Meter = ObsVolMeter.Attach(Engine!, s.Obs), HwDecodeChanged = ApplyHwDecode, DelayChanged = ApplyAudioDelay, MonitorChanged = ApplyMonitor };
                s.Obs.Volume = (float)s.Config.Volume;
                s.Obs.Muted = s.Config.Muted;
                if (CameraKeys.AudioDelay(s.Config) != 0) s.Obs.SyncOffsetMs = CameraKeys.AudioDelay(s.Config);
                ApplyVst(ch);
                _channels[s.Config.Id] = ch;
            }
            wanted.Add(ch);
        }
        // Soltar medidores de videos que ya no están en la escena actual.
        foreach (var (id, ch) in _channels.ToList())
            if (!ch.IsGlobal && !wanted.Contains(ch)) { ch.Meter?.Dispose(); _channels.Remove(id); }
        // El borde que reacciona a la voz oye los micrófonos del mezclador.
        ObsStyleFilter.VoiceMeters = wanted.Where(c => c.IsMic && c.Meter != null).Select(c => c.Meter!).ToArray();
        // Solo se rehace si cambió (rehacerla de gusto hace que la interfaz pierda lo que estaba escogido).
        if (!wanted.SequenceEqual(Mixer))
        {
            Mixer.Clear();
            foreach (var ch in wanted) Mixer.Add(ch);
        }
        RefreshDuckingTriggers();
        RefreshDuckTargets();
    }

    /// <summary>Animación del mezclador: se llama en cada cuadro de la interfaz.</summary>
    public void TickMeters(double dt)
    {
        foreach (var ch in Mixer) ch.Tick(dt);
        TickDuckMeter(dt);
    }

    void RefreshDetails()
    {
        foreach (var s in SelectedScene?.Sources ?? new()) s.RefreshDetail();
    }

    // ================================================================ videos: leer con la tarjeta

    /// <summary>Videos recién agregados esperando a que FFmpeg diga su tamaño (Id → segundos esperando).</summary>
    readonly Dictionary<string, int> _hwProbe = new();

    /// <summary>
    /// Video nuevo: más grande que 1920×1080 → se lee con la tarjeta (hw_decode); hasta 1080p se queda con el CPU,
    /// como siempre. Solo para videos que se agregan (los guardados no se tocan); si en 10 s no abre, se deja como está.
    /// </summary>
    void ProbeNewVideos()
    {
        foreach (var id in _hwProbe.Keys.ToList())
        {
            var src = Scenes.SelectMany(sc => sc.Sources).FirstOrDefault(s => s.Config.Id == id);
            if (src?.Obs == null || src.Config.Settings.ContainsKey("hw_decode")) { _hwProbe.Remove(id); continue; }
            int w = src.Obs.BaseWidth, h = src.Obs.BaseHeight; // el tamaño del video, sin el margen del estilo
            if (w <= 0 || h <= 0)
            {
                if (++_hwProbe[id] >= 10) _hwProbe.Remove(id);
                continue;
            }
            _hwProbe.Remove(id);
            bool big = HwDecodeAuto.ShouldUse(w, h);
            src.Config.Settings["hw_decode"] = big ? "true" : "false";
            AppLog.Info($"Video nuevo «{src.Config.Name}»: {w}x{h}, leer con la tarjeta: {(big ? "sí" : "no")}");
            if (big)
            {
                src.Obs.Update(new ObsSettings { ["hw_decode"] = true });
                AddActivity(L.F("s.act.gpu.auto", src.Config.Name, w, h), "info");
            }
            if (_channels.TryGetValue(id, out var ch)) ch.RaiseHwDecode();
            Save();
        }
    }

    /// <summary>Cambia hw_decode en la fuente: FFmpeg vuelve a abrir el archivo (si la tarjeta no puede, lee con el CPU).</summary>
    void ApplyHwDecode(AudioChannelVM ch)
    {
        _hwProbe.Remove(ch.Config.Id);
        if (ch.Obs == null) return;
        ch.Obs.Update(new ObsSettings { ["hw_decode"] = ch.HwDecode });
        AppLog.Info($"«{ch.Name}»: leer con la tarjeta {(ch.HwDecode ? "sí" : "no")}");
    }

    // ================================================================ vista previa

    public void AttachPreview(IntPtr hwnd, int width, int height)
    {
        if (Engine == null || EngineState != EngineState.Ready || _display != null) return;
        _display = ObsDisplay.Create(Engine, hwnd, width, height, Controls.PreviewHost.BackgroundRgb);
        if (_display != null) AppLog.Info($"Vista previa conectada ({width}x{height} px)");
        UpdateDisplayEnabled();
    }

    /// <summary>«Apagar vista previa» (como «Disable preview» de OBS): no se dibuja; la transmisión sigue igual.</summary>
    public bool PreviewOn
    {
        get => Settings.PreviewEnabled;
        set
        {
            if (Settings.PreviewEnabled == value) return;
            Settings.PreviewEnabled = value;
            Raise();
            UpdateDisplayEnabled();
            try { Store?.SaveSettings(Settings); } catch (Exception ex) { AppLog.Error("No se pudieron guardar los ajustes", ex); }
            AppLog.Info($"Vista previa {(value ? "prendida" : "apagada")}");
        }
    }

    /// <summary>Dónde estaba la ventana al cerrar (monitor, tamaño, maximizada): se guarda en ajustes.json.</summary>
    public void SaveWindowBounds(WindowBounds b)
    {
        if (Store == null || Settings == null || Equals(Settings.Window, b)) return;
        Settings.Window = b;
        try { Store.SaveSettings(Settings); } catch (Exception ex) { AppLog.Error("No se pudieron guardar los ajustes", ex); }
    }

    bool _minimized;
    /// <summary>Ventana minimizada: tampoco se dibuja la vista previa.</summary>
    public void SetMinimized(bool minimized)
    {
        if (_minimized == minimized) return;
        _minimized = minimized;
        UpdateDisplayEnabled();
    }

    /// <summary>Si libobs está dibujando la vista previa ahora mismo (para el autotest).</summary>
    public bool PreviewDrawing { get; private set; }

    bool _hShown = true, _vShown = true;

    /// <summary>Qué vistas previas se ven ahora (en una ventana angosta solo una, en pestañas).</summary>
    public void SetPreviewShown(bool horizontal, bool vertical)
    {
        if (_hShown == horizontal && _vShown == vertical) return;
        _hShown = horizontal; _vShown = vertical;
        UpdateDisplayEnabled();
    }

    void UpdateDisplayEnabled()
    {
        bool on = Settings.PreviewEnabled && !_minimized;
        // Cada vista previa solo dibuja si su lienzo se ve (el ojo apaga las dos).
        _display?.SetEnabled(on && ShowsHorizontal && _hShown);
        _vDisplay?.SetEnabled(on && ShowsVertical && _vShown);
        PreviewDrawing = _display != null && on;
    }

    ObsDisplay? _vDisplay;
    public bool VerticalPreviewCreated => _vDisplay != null;

    public void AttachVerticalPreview(IntPtr hwnd, int width, int height)
    {
        if (Engine == null || EngineState != EngineState.Ready || _vDisplay != null) return;
        _vDisplay = ObsDisplay.Create(Engine, hwnd, width, height, Controls.PreviewHost.BackgroundRgb, VerticalTarget);
        if (_vDisplay != null) AppLog.Info($"Vista previa vertical conectada ({width}x{height} px)");
        UpdateDisplayEnabled();
    }

    public void ResizeVerticalPreview(int width, int height) => _vDisplay?.Resize(width, height);

    public void DetachVerticalPreview()
    {
        _vDisplay?.Dispose();
        _vDisplay = null;
    }

    public void ResizePreview(int width, int height) => _display?.Resize(width, height);

    /// <summary>Monitor distinto o pantallas cambiadas (HDR): las dos vistas previas vuelven a mirar el espacio de color.</summary>
    /// <summary>Vuelve a leer el «Brillo del contenido SDR» de Windows (solo importa con una pantalla en HDR).</summary>
    /// <param name="onlyIfCapturesChanged">true = solo si cambiaron las pantallas que salen al aire (lo llama Save en
    /// cada cambio; así no se le pregunta a Windows por mover un deslizador).</param>
    public void RefreshSdrWhite(bool onlyIfCapturesChanged = false)
    {
        if (Engine == null || EngineState != EngineState.Ready) return;
        // Solo las capturas de Monitor que salen al aire: la escena en programa y visibles (hallazgo de Codex en #18:
        // una escena guardada o una fuente oculta no debe cambiar el brillo).
        // Cada lienzo con su visibilidad: en «Vertical» solo cuenta lo visible en el vertical, y al revés.
        bool h = Format.HasHorizontal(), v = Format.HasVertical();
        var captured = Scenes.Where(s => s.IsProgram).SelectMany(s => s.Sources)
            .Where(x => (h && x.InHorizontal) || (v && x.Config.Visible && (x.VConfig?.Visible ?? true)))
            .Select(x => x.Config)
            .Where(c => c.Kind == SourceKind.Monitor && c.Settings.TryGetValue("monitor_id", out var id) && id != "")
            .Select(c => c.Settings["monitor_id"]).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        string key = string.Join("|", captured);
        if (onlyIfCapturesChanged && key == _sdrCapturesKey) return;
        _sdrCapturesKey = key;
        if (Services.SdrWhite.Read(captured) is float nits) Engine.SetSdrWhiteLevel(nits);
    }
    string? _sdrCapturesKey;

    public void RefreshPreviewColorSpace()
    {
        _display?.UpdateColorSpace();
        _vDisplay?.UpdateColorSpace();
    }

    public void DetachPreview()
    {
        _display?.Dispose();
        _display = null;
    }

    // ================================================================ ajustes

    /// <summary>La clave de la plataforma que hace de principal (nunca la de otra).</summary>
    public string CurrentKey() => HorizontalMain is { } m && m.Platform != Settings.Platform ? ExtraKey(m.Platform!) : KeyOverride ?? (OperatingSystem.IsWindows() ? SecretProtector.Unprotect(Settings.GetProtectedKey(Settings.Platform)) : "");

    /// <summary>Guarda los ajustes nuevos. Si cambió el lienzo o los fps, reinicia el video de libobs y reajusta las fuentes.</summary>
    public void ApplySettings(AppSettings updated, string? newKey, string? newVerticalKey = null, IReadOnlyDictionary<string, string>? newExtraKeys = null)
    {
        bool videoChanged = updated.Width != Settings.Width || updated.Height != Settings.Height || updated.Fps != Settings.Fps;
        // Una clave por plataforma: lo que se escribe (o «Borrar») es solo para la plataforma escogida; las demás se quedan.
        updated.ProtectedKeys = new(Settings.ProtectedKeys ?? new());
        updated.ProtectedKey = "";
        string platformId = Platforms.Get(updated.Platform)?.Id ?? Platforms.Detect(updated.ServerUrl).Id;
        if (newKey == "") updated.ProtectedKeys.Remove(platformId); // «Borrar» en Ajustes
        else if (newKey != null && OperatingSystem.IsWindows())
        {
            updated.ProtectedKeys[platformId] = SecretProtector.Protect(newKey);
            AppLog.Redactor.AddSecret(newKey);
        }
        // La clave del destino vertical (TikTok, YouTube...): la suya, aparte de la del horizontal. Corillo usa la del canal.
        string vDest = VerticalDestinations.Get(updated.VerticalPlatform).Id;
        if (vDest != VerticalDestinations.Corillo)
        {
            if (newVerticalKey == "") updated.ProtectedKeys.Remove(VerticalDestinations.KeyId(vDest));
            else if (newVerticalKey != null && OperatingSystem.IsWindows())
            {
                updated.ProtectedKeys[VerticalDestinations.KeyId(vDest)] = SecretProtector.Protect(newVerticalKey);
                AppLog.Redactor.AddSecret(newVerticalKey);
            }
        }
        // Claves de los destinos extra (varias plataformas): cada una en su plataforma, nunca en la principal.
        // Si la plataforma de un extra pasó a ser la principal, su clave escrita se guarda igual (es el mismo sitio),
        // salvo que en la principal se haya escrito otra o se haya tocado «Borrar»: eso manda (hallazgo de Codex en #22).
        foreach (var (pid, k) in newExtraKeys ?? new Dictionary<string, string>())
        {
            if (string.IsNullOrEmpty(k) || !OperatingSystem.IsWindows()) continue;
            if (pid == platformId && newKey != null) continue;
            updated.ProtectedKeys[pid] = SecretProtector.Protect(k);
            AppLog.Redactor.AddSecret(k);
        }
        string oldLang = Settings.Language;
        // Lo que se guarda fuera de Ajustes (vista previa, formato, galería de LUTs, colores de borde, consejo de
        // «Escuchar») no se pierde al guardar Ajustes: la lista está en AppSettings.KeptOutsideSettings.
        updated.KeepOutsideSettingsFrom(Settings);
        bool monitorChanged = updated.MonitorDeviceId != Settings.MonitorDeviceId;
        Settings = updated.Normalize();
        Store.SaveSettings(Settings);
        if (monitorChanged) ApplyMonitoringDevice();
        if (Settings.Language != oldLang) L.Apply(Settings.Language);
        if (videoChanged && Engine != null && CanEditVideo)
        {
            if (_vCanvas != null) DestroyVertical(); // el vertical va a los mismos fps: se rehace después
            ClearAd(); RaiseAd();
            if (Engine.ResetVideo(new VideoSettings(Settings.Width, Settings.Height, Settings.Fps)))
            {
                RelayoutAll(); // lo guardado está en fracciones del lienzo: cada fuente queda en su sitio
                if (Format.HasVertical()) ApplyFormat();
                AddActivity(L.F("s.act.lienzo", Settings.Width, Settings.Height, Settings.Fps), "info");
            }
            else Banner = L.T("s.error.lienzo");
        }
        if (Format.HasVertical() && _vCanvas == null && Engine != null) ApplyFormat();
        RaiseSettingsTexts();
        RaiseVerticalTexts();
        RaiseMultiTexts();
        ApplyMarkerSettings();
        ApplyClipKeySettings();
        ApplyActionKeySettings();
        SettingsApplied?.Invoke();
        AppLog.Info($"Ajustes guardados: vertical a {Settings.VerticalPlatform} ({VerticalDestinationText}) {Settings.VerticalBitrateKbps} kbps, clave del vertical {(Settings.GetVerticalProtectedKey().Length > 0 ? "sí (cifrada)" : "no")}; plataforma {Settings.Platform}, {Settings.Width}x{Settings.Height}@{Settings.Fps}, {Settings.BitrateKbps} kbps, codificador {Settings.Encoder}, destino {DestinationText}, clave de {Settings.Platform} {(Settings.HasKey(Settings.Platform) ? "sí (cifrada)" : "no")}, plataformas con clave: {string.Join(", ", Settings.ProtectedKeys.Keys.OrderBy(k => k))}; destinos extra: {(Settings.ExtraDestinations.Count == 0 ? "ninguno" : string.Join(", ", Settings.ExtraDestinations.Select(d => d.Platform + (d.Enabled ? "" : " (apagado)"))))}{(Settings.PlatformEnabled ? "" : "; la de arriba apagada")}{(Settings.VerticalEnabled ? "" : "; vertical apagado")}");
    }

    void RaiseSettingsTexts()
    {
        Raise(nameof(DestinationText)); Raise(nameof(DestinationShort)); Raise(nameof(PlatformText)); Raise(nameof(CanvasText)); Raise(nameof(EngineText));
        Raise(nameof(StatusText)); Raise(nameof(LiveButtonText)); Raise(nameof(PreviewOn));
    }

    public void Save()
    {
        try { Store?.SaveScenes(Collection); }
        catch (Exception ex) { AppLog.Error("No se pudieron guardar las escenas", ex); }
        // Cambió la escena o sus fuentes: si cambiaron las pantallas que salen al aire, el brillo SDR se vuelve a escoger.
        RefreshSdrWhite(onlyIfCapturesChanged: true);
    }

    // ================================================================ transmisión

    public async Task ToggleLiveAsync()
    {
        if (LiveState == LiveState.Idle) await StartLiveAsync();
        else if (LiveState is LiveState.Live or LiveState.Reconnecting or LiveState.Connecting) await StopLiveAsync();
    }

    public async Task<bool> StartLiveAsync()
    {
        if (Engine == null || EngineState != EngineState.Ready || LiveState != LiveState.Idle) return false;
        Banner = null;
        _pendingExtras.Clear();
        // El vertical se revisa antes de salir. En «Horizontal + Vertical», si le falta algo sale el horizontal y se avisa
        // (quien solo configuró Twitch no se queda sin transmitir por el vertical); en «Vertical» no hay otra cosa que salga.
        StreamRequest? vreq = null;
        string? verror = null;
        if (Format == OutputFormat.Vertical && Recording.VerticalRecordsOnly(Settings))
        {
            Banner = L.T("s.v.error.solograbar");
            AddActivity(Banner, "warn");
            return false;
        }
        if (Format == OutputFormat.Vertical && !Settings.VerticalEnabled)
        {
            Banner = L.T("s.multi.vapagado");
            AddActivity(Banner, "warn");
            return false;
        }
        if (Format.HasVertical() && _vCanvas == null && !ApplyFormat()) return false;
        if (Recording.StreamsVertical(Settings, Format))
        {
            vreq = BuildVerticalRequest(out verror);
            if (vreq == null && Format == OutputFormat.Vertical)
            {
                Banner = verror;
                AddActivity(verror!, "warn");
                AppLog.Warn($"No se sale en vivo: al vertical le falta algo ({Settings.VerticalPlatform})");
                return false;
            }
        }
        if (Format == OutputFormat.Vertical) return await StartPrimaryAsync(vreq!, VerticalDestinationText, null);
        // Los switches: lo apagado no sale. Con todo apagado no se transmite nada (nunca se prende algo por su cuenta).
        if (HorizontalMain is not { } main)
        {
            Banner = L.T(Format == OutputFormat.Both ? "s.multi.todoapagado.ambos" : "s.multi.todoapagado");
            AddActivity(Banner, "warn");
            AppLog.Warn("No se sale en vivo: todos los destinos del horizontal están apagados");
            return false;
        }
        string key = CurrentKey();
        var (target, channel) = Platforms.Resolve(main);
        if (!StreamTarget.IsValidServer(target)) { Banner = L.T("s.error.servidor"); return false; }
        var platform = Platforms.Get(main.Platform) ?? Platforms.Detect(main.ServerUrl);
        if (platform.Id == Platforms.Corillo && string.IsNullOrWhiteSpace(channel)) { Banner = L.T("s.error.faltaclave"); return false; }
        // Sin clave para esta plataforma no se sale (nunca se usa la de otra). Personalizado con canal puede no llevarla.
        if (string.IsNullOrWhiteSpace(key) && !(platform.Id == Platforms.Custom && !string.IsNullOrWhiteSpace(channel)))
        {
            Banner = L.F("s.error.faltaclave.de", platform.Id == Platforms.Custom ? L.T("s.destino.personalizado") : platform.Name);
            AddActivity(Banner, "warn");
            AppLog.Warn($"No se sale en vivo: falta la clave de {platform.Id}");
            return false;
        }
        AppLog.Redactor.AddSecret(key);
        var (server, streamKey) = StreamTarget.Build(target, channel, key);
        var req = new StreamRequest
        {
            Server = server,
            StreamKey = streamKey,
            VideoBitrateKbps = Settings.BitrateKbps,
            AudioBitrateKbps = Settings.AudioBitrateKbps,
            EncoderPreference = Settings.Encoder,
            Reconnect = Settings.Reconnect,
            ReconnectRetries = Settings.ReconnectRetries,
            ReconnectDelaySec = Settings.ReconnectDelaySec,
            X264Preset = Options.X264Preset ?? "veryfast",
        };
        // Varias plataformas: cada destino extra con la clave de su plataforma; si a uno le falta algo, no se sale.
        if (!PrepareExtras(req, out string? xerr))
        {
            Banner = xerr;
            AddActivity(xerr!, "warn");
            return false;
        }
        BuildIdleRows();
        if (_mainRow != null) _mainRow.State = DestinationState.Connecting;
        bool started = await StartPrimaryAsync(req, DestinationText, vreq);
        if (!started) { _pendingExtras.Clear(); BuildIdleRows(); }
        else if (verror != null)
        {
            Banner = L.F("s.v.error.sinconfigurar", verror);
            AddActivity(Banner, "warn");
            AppLog.Warn($"Sale solo el horizontal: al vertical le falta algo ({Settings.VerticalPlatform})");
        }
        return started;
    }

    /// <summary>
    /// Arranca la salida principal (la horizontal, o la vertical en el formato «Vertical») y, si hay, la vertical aparte.
    /// Si la vertical aparte no sale, la principal sigue.
    /// </summary>
    async Task<bool> StartPrimaryAsync(StreamRequest req, string destination, StreamRequest? alongside)
    {
        if (Engine == null) return false;
        _stream ??= new ObsStream(Engine);
        while (_stream.Events.TryDequeue(out _)) { }
        _fallbackNotices.Clear();
        LiveState = LiveState.Connecting;
        AddActivity(L.F("s.act.conectando", destination), "info");
        AppLog.Info($"Saliendo en vivo a {destination} ({(req.Canvas == null ? $"{Settings.Width}x{Settings.Height}" : $"vertical {req.Canvas.Width}x{req.Canvas.Height}")}, clave {(req.StreamKey.Contains("secret=") || req.StreamKey.Length > 0 ? "sí" : "no")})");
        var stream = _stream;
        bool ok = await Task.Run(() => stream.Start(req));
        if (!ok && stream.Cancelled) { AppLog.Info("Se paró antes de conectar"); return false; } // la parada pone el estado
        if (!ok)
        {
            LiveState = LiveState.Idle;
            Banner = L.F("s.error.nosalio", stream.LastError ?? "?");
            AddActivity(Banner, "error");
            AppLog.Error($"No arrancó la salida: {stream.LastError}");
            return false;
        }
        _primaryReq = req;
        EncoderText = EncoderChoice.Friendly(stream.EncoderId);
        if (req.Canvas != null) VerticalEncoderText = EncoderText;
        CheckFallback(stream, req);
        _lastBytes = 0;
        _lastBytesAt = _clock.Elapsed.TotalSeconds;
        LastTotals = null;
        if (alongside != null)
        {
            int session = _liveSession;
            await StartVerticalAlongsideAsync(alongside);
            // Se terminó mientras el vertical esperaba su turno: la parada ya se encarga de la grabación.
            if (session != _liveSession || LiveState is LiveState.Idle or LiveState.Stopping) return true;
        }
        // Grabar al salir en vivo / el vertical «solo grabar» / clips: después de la transmisión, para reusar su
        // codificador. Si la grabación falla, la transmisión sigue.
        await ApplyRecordPlanAsync();
        return true;
    }

    Task _stopTask = Task.CompletedTask;

    /// <summary>La parada en curso (TERMINAR): al cerrar la app se espera a que acabe antes de apagar el motor.</summary>
    public Task CurrentStop => _stopTask;

    public Task StopLiveAsync()
    {
        if (_stream is not { } stream || LiveState is LiveState.Idle or LiveState.Stopping) return Task.CompletedTask;
        return _stopTask = StopLiveCoreAsync(stream);
    }

    async Task StopLiveCoreAsync(ObsStream stream)
    {
        LiveState = LiveState.Stopping;
        _liveSession++;
        _primaryRescueBusy = false;
        var statsFrom = StatsStream(stream);
        var stats = await Task.Run(statsFrom.GetStats);
        var duration = _liveSince.HasValue ? DateTime.Now - _liveSince.Value : TimeSpan.Zero;
        // Las dos a la vez (TERMINAR para las dos), y los destinos extra.
        var vstop = _vStream != null && VerticalState != VerticalLiveState.Off ? StopVerticalAsync() : Task.CompletedTask;
        var xstop = _extras.Count > 0 || _pendingExtras.Count > 0 || DestinationRows.Count > 0 ? StopExtrasAsync() : Task.CompletedTask;
        await Task.Run(stream.Stop);
        await vstop;
        await xstop;
        VerticalState = VerticalLiveState.Off;
        LastTotals = new StreamTotals(stats.TotalBytes, stats.TotalFrames, stats.DroppedFrames, duration, stream.EncoderId);
        ReportService.Session.StreamEnded(stats.TotalBytes, stats.TotalFrames, stats.DroppedFrames, duration);
        _liveSince = null;
        LiveState = LiveState.Idle;
        TimeText = "00:00:00";
        KbpsText = "0";
        ForgetQuality(vertical: false);
        LiveNumbers = (0, LiveNumbers.Dropped, LiveNumbers.DroppedPct);
        MusicOnLive(false);
        await ApplyRecordPlanAsync();
        string summary = L.F("s.act.terminada", FormatDuration(duration), stats.TotalBytes / 1048576.0, stats.DroppedFrames);
        AddActivity(summary, "ok");
        AppLog.Info($"Transmisión terminada: {duration.TotalSeconds:0} s, {stats.TotalBytes} bytes, {stats.TotalFrames} cuadros, {stats.DroppedFrames} perdidos, {stream.EncoderId}");
    }

    static string FormatDuration(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    async Task TickAsync()
    {
        if (EngineState == EngineState.Ready) KeepCapturesWarm();
        if (_ticking || Engine == null || EngineState != EngineState.Ready) return;
        _ticking = true;
        try
        {
            TickVst();
            double now = _clock.Elapsed.TotalSeconds;
            // CPU del proceso (todos los núcleos = 100 %).
            var cpu = Process.GetCurrentProcess().TotalProcessorTime;
            if (_lastCpuAt > 0)
            {
                double pct = (cpu - _lastCpu).TotalSeconds / Math.Max(0.001, now - _lastCpuAt) / Environment.ProcessorCount * 100;
                CpuText = $"{pct:0.0} %";
                _appCpuPct = pct;
            }
            _lastCpu = cpu; _lastCpuAt = now;

            var render = await Task.Run(Engine.GetRenderStats);
            if (_stream == null || LiveState == LiveState.Idle) WatchSpikes(render, now, null);
            FpsText = $"{render.ActiveFps:0.0}";
            LaggedTotal = render.LaggedFrames;
            LagText = _lag.Add(render.LaggedFrames, render.TotalRendered, now) is { } late ? L.F("s.stats.retraso", late) : "";

            if (Diagnostics?.Due(now) == true) await SampleDiagnosticsAsync(render);
            RefreshDetails();
            RelayoutChanged();
            RelayoutVerticalChanged();
            if (_vStream != null && LiveState != LiveState.Idle) await TickVerticalAsync(now);
            if (_extras.Count > 0 && LiveState != LiveState.Idle) await TickExtrasAsync(now);
            if (_recH != null || _recV != null) await TickRecordingAsync();
            if (_hwProbe.Count > 0) ProbeNewVideos();
            ExpireClipsOffNotice();
            ExpireClipSaved();
            TickAd(now);
            foreach (var (_, p) in AllPlayers.ToList()) p.Watch();

            if (_stream == null || LiveState == LiveState.Idle) { ShowSignal(); return; }
            var stream = _stream;
            while (stream.Events.TryDequeue(out var ev)) HandleStreamEvent(ev, stream);
            if (LiveState is LiveState.Idle or LiveState.Stopping) { _signalNow.Clear(); ShowSignal(); return; }

            // Si la principal se cayó y otro destino sigue en vivo, los números salen de ese.
            var src = StatsStream(stream);
            var s = await Task.Run(src.GetStats);
            if (!ReferenceEquals(src, _statsStream)) { if (_statsStream != null) _lastBytes = s.TotalBytes; _statsStream = src; }
            if (s.Active && LiveState == LiveState.Connecting && s.TotalBytes > 0) MarkLive();
            double dt = Math.Max(0.2, now - _lastBytesAt);
            double kbps = s.TotalBytes >= _lastBytes ? (s.TotalBytes - _lastBytes) * 8 / 1000.0 / dt : 0;
            _lastBytes = s.TotalBytes; _lastBytesAt = now;
            if (IsLive)
            {
                KbpsText = $"{kbps:0}";
                BitrateSample?.Invoke(kbps);
                if (_mainRow != null && !_primaryDown) _mainRow.Kbps = (int)Math.Round(kbps);
            }
            LiveNumbers = (IsLive ? (int)Math.Round(kbps) : 0, s.DroppedFrames, s.TotalFrames > 0 ? 100.0 * s.DroppedFrames / s.TotalFrames : 0);
            WatchSpikes(render, now, (s.DroppedFrames, s.TotalFrames));
            if (ReferenceEquals(src, stream)) NoteSignal(stream, PlatformText, s, now);
            ShowSignal();
            if (ReferenceEquals(src, stream)) await AdaptQualityAsync(stream, s, now, vertical: false);
            DroppedText = $"{s.DroppedFrames}";
            DroppedPctText = $"{(s.TotalFrames > 0 ? 100.0 * s.DroppedFrames / s.TotalFrames : 0):0.0} %";
            if (_liveSince.HasValue) TimeText = (DateTime.Now - _liveSince.Value).ToString(@"hh\:mm\:ss");
        }
        catch (Exception ex) { AppLog.Error("tick", ex); }
        finally { _ticking = false; }
    }

    void MarkLive()
    {
        if (LiveState == LiveState.Live) return;
        bool first = !_liveSince.HasValue;
        LiveState = LiveState.Live;
        _liveSince ??= DateTime.Now;
        UpdateMarkers();
        if (first) ReportService.Session.StreamStarted();
        AddActivity(L.F("s.act.envivo", Format == OutputFormat.Vertical ? VerticalDestinationText : DestinationText), "live");
        if (first) MusicOnLive(true);
        OnMainLive();
        // Varias plataformas: los extra salen cuando la principal ya está en vivo, con su mismo codificador.
        if (first) StartExtras();
    }

    /// <summary>«Empezar a tocar al salir en vivo» (apagado de fábrica): toca al salir en vivo y pausa al terminar.</summary>
    void MusicOnLive(bool live)
    {
        foreach (var (cfg, p) in AllPlayers.ToList())
        {
            if (!(cfg.Settings.TryGetValue(MusicKeys.PlayOnLive, out var v) && v == "true")) continue;
            string what = cfg.Kind == SourceKind.Music ? "Música" : "Video";
            if (live && !p.IsPlaying) { p.Play(); AppLog.Info($"{what} «{cfg.Name}»: toca al salir en vivo"); }
            else if (!live && p.IsPlaying) { p.Pause(); AppLog.Info($"{what} «{cfg.Name}»: pausa al terminar la transmisión"); }
        }
    }

    void HandleStreamEvent(StreamEvent ev, ObsStream stream)
    {
        AppLog.Info($"Salida: {ev.Kind} (código {ev.Code})");
        switch (ev.Kind)
        {
            case StreamEventKind.Started:
                _primaryDown = false; // «Reintentar» de la principal: volvió
                MarkLive();
                OnMainLive();
                break;
            case StreamEventKind.Reconnecting:
                if (_mainRow != null && !_primaryDown) _mainRow.State = DestinationState.Reconnecting;
                if (_primaryDown) break; // la sesión sigue por los otros destinos
                LiveState = LiveState.Reconnecting;
                ReportService.Session.Reconnecting();
                AddActivity(L.T("s.act.reconectando"), "warn");
                break;
            case StreamEventKind.Reconnected:
                if (_mainRow != null) _mainRow.State = DestinationState.Live;
                if (_primaryDown) break;
                LiveState = LiveState.Live;
                AddActivity(L.T("s.act.reconectado"), "ok");
                break;
            case StreamEventKind.Stopped when LiveState != LiveState.Stopping:
                // El codificador de la tarjeta falló en vivo: sigue con x264 en vez de caerse.
                if (TryRescuePrimary(ev, stream)) break;
                // Corillo por RTMPS no conectó al arrancar (¿red que bloquea el 1936?): una vez por RTMP.
                if (TryCorilloRtmpFallback(ev, stream)) break;
                // Varias plataformas: si otro destino sigue en vivo, la transmisión sigue.
                if (KeepLiveOnExtras(ev, stream)) break;
                OnPrimaryDropped(ev, stream);
                break;
        }
    }

    /// <summary>La salida principal se cayó sola (no la paramos nosotros): se termina la sesión y se dice por qué.</summary>
    void OnPrimaryDropped(StreamEvent ev, ObsStream stream)
    {
        var stats = stream.GetStats();
        LastTotals = new StreamTotals(stats.TotalBytes, stats.TotalFrames, stats.DroppedFrames,
            _liveSince.HasValue ? DateTime.Now - _liveSince.Value : TimeSpan.Zero, stream.EncoderId);
        string why = StreamEvent.DescribeStopCode(ev.Code);
        string? detail = stream.ReadLastError();
        ReportService.Session.Disconnected();
        ReportService.Session.StreamEnded(stats.TotalBytes, stats.TotalFrames, stats.DroppedFrames, LastTotals.Duration);
        Banner = L.F("s.error.caida", why) + (string.IsNullOrEmpty(detail) ? "" : $" ({detail})");
        AddActivity(Banner, "error");
        stream.Stop();
        // Sin la principal se termina la sesión: el vertical aparte también para.
        if (_vStream != null && VerticalState != VerticalLiveState.Off) { _ = StopVerticalAsync(); VerticalState = VerticalLiveState.Off; }
        if (_extras.Count > 0 || _pendingExtras.Count > 0 || DestinationRows.Count > 0) _ = StopExtrasAsync();
        _liveSince = null;
        LiveState = LiveState.Idle;
        MusicOnLive(false);
        TimeText = "00:00:00";
        KbpsText = "0";
        ForgetQuality(vertical: false);
        LiveNumbers = (0, LiveNumbers.Dropped, LiveNumbers.DroppedPct);
        _ = ApplyRecordPlanAsync();
    }

    public void AddActivity(string text, string kind)
    {
        void Add()
        {
            NoteActivity(text, kind);
            Activity.Insert(0, new ActivityItem(DateTime.Now.ToString("HH:mm:ss"), text, kind));
            while (Activity.Count > 40) Activity.RemoveAt(Activity.Count - 1);
        }
        if (Application.Current?.Dispatcher.CheckAccess() == false) Application.Current.Dispatcher.BeginInvoke(Add);
        else Add();
    }

    // ================================================================ apagado

    public void Dispose()
    {
        _timer.Stop();
        _settle++; // que no siga acomodando
        StopHookWatch();
        try
        {
            DisposeMarkers();
            DisposeActionKeys();
            ClearAd();
            StopDiagnostics(closing: true);
            DisposeRecording();
            _stream?.Dispose();
            _vStream?.Dispose();
            foreach (var ex in _extras) ex.Stream.Dispose();
            DetachPreview();
            DetachVerticalPreview();
            DestroyVertical();
            ReleaseFilters();
            ReleaseColors();
            ReleaseStyles();
            foreach (var ch in _channels.Values)
            {
                ch.Music?.Dispose();
                ch.Meter?.Dispose();
                if (ch.IsGlobal) ch.Obs?.Dispose(); // las de escena se sueltan abajo con su fuente
            }
            _channels.Clear();
            foreach (var sc in Scenes)
            {
                foreach (var s in sc.Sources) { s.Player?.Dispose(); s.Item?.Dispose(); s.Obs?.Dispose(); }
                sc.Obs?.Dispose();
            }
            DisposeCameras();
            ChatHub.Changed -= ChatChanged;
            ChatHub.StopAll();
            (Engine ?? _early?.Engine)?.Shutdown();
        }
        catch (Exception ex) { AppLog.Error("al cerrar", ex); }
    }
}
