using System.IO;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Reproductor de la fuente «Música»: una sola ffmpeg_source (sin VLC) que toca un archivo a la vez, sin bucle.
/// Cuando libobs avisa «media_ended» se pasa el aviso al hilo de la interfaz y desde ahí se cambia local_file
/// (obs_source_update reinicia la fuente con el archivo nuevo). Nunca se llama a libobs desde el aviso mismo:
/// llega desde el hilo de FFmpeg y cambiar el archivo destruye ese hilo.
/// Todo lo demás (botones, vigilante) corre en el hilo de la interfaz.
/// También toca las listas de videos («Video o archivo» con una carpeta): la misma fuente de FFmpeg en la escena, con
/// su caja, estilo y color; cambia el archivo y nada más. Ahí además puede haber una pausa en negro entre videos y
/// «Leer con la tarjeta» se decide solo por cada video (más de 1080p), a menos que se haya escogido a mano.
/// </summary>
public sealed class MusicPlayer : ObservableObject, IDisposable
{
    readonly SourceConfig _cfg;
    readonly Action _save;
    readonly Action<string, string> _activity;
    MusicPlaylist _list;
    ObsSource? _src;
    IDisposable? _endedSignal;
    string? _loaded;               // archivo que tiene la fuente ahora
    DateTime _startedAt;
    int _failuresInARow;
    bool _finished;                // se acabó la lista (sin «repetir»)
    bool _disposed;
    readonly HashSet<string> _warned = new(StringComparer.OrdinalIgnoreCase);
    readonly bool _video;
    string What => _video ? "Video" : "Música";
    /// <summary>Textos de la interfaz: los de video dicen «videos» donde la música dice «canciones».</summary>
    string K(string key) => _video ? key.Replace("musica", "video") : key;
    /// <summary>Lista de videos: avisa cuando «Leer con la tarjeta» cambió solo (para el interruptor de la tarjeta).</summary>
    public Action? HwDecodeChanged { get; set; }

    // Para el autotest y el registro.
    public int TracksStarted { get; private set; }
    /// <summary>Veces que se pasó a la siguiente por el aviso «media_ended» (no por un botón).</summary>
    public int EndedAdvances { get; private set; }
    public HashSet<int> PlayedIndices { get; } = new();

    public MusicPlayer(SourceConfig cfg, Action save, Action<string, string> activity)
    {
        _cfg = cfg; _save = save; _activity = activity;
        _video = cfg.Kind == SourceKind.Media;
        _list = BuildList();
    }

    string Get(string k, string def = "") => _cfg.Settings.TryGetValue(k, out var v) ? v : def;

    /// <summary>Arma la lista desde lo guardado y sigue por la última canción que sonó.</summary>
    MusicPlaylist BuildList(bool fromStart = false)
    {
        var files = MusicPlaylist.FromConfig(_cfg);
        int? start = null;
        if (!fromStart)
        {
            int byPath = files.FindIndex(f => string.Equals(f, Get(MusicKeys.TrackFile), StringComparison.OrdinalIgnoreCase));
            start = byPath >= 0 ? byPath : int.TryParse(Get(MusicKeys.Track), out int t) ? t : null;
        }
        return new MusicPlaylist(files, Get(MusicKeys.Shuffle) == "true", Get(MusicKeys.Repeat, "true") != "false", start);
    }

    public int Count => _list.Count;
    public bool IsEmpty => _list.IsEmpty;

    string _title = "";
    /// <summary>La canción que suena (nombre del archivo sin extensión) o un aviso.</summary>
    public string Title { get => _title; private set => Set(ref _title, value); }

    string _position = "";
    /// <summary>«3 / 12».</summary>
    public string PositionText { get => _position; private set => Set(ref _position, value); }

    bool _paused;
    public bool IsPaused { get => _paused; private set { if (Set(ref _paused, value)) Raise(nameof(PlayPauseGlyph)); } }
    public string PlayPauseGlyph => IsPaused || _finished ? "" : ""; // Play / Pause

    /// <summary>
    /// Antes de crear la fuente: escoge la primera canción que exista y la deja en la configuración
    /// (SourceFactory la usa como local_file). Devuelve false si no hay nada que tocar.
    /// </summary>
    public bool Prepare()
    {
        if (_list.IsEmpty)
        {
            Title = L.T(K("s.musica.vacia"));
            _activity(L.F(K("s.act.musicavacia"), _cfg.Name), "warn");
            AppLog.Warn($"{What} «{_cfg.Name}»: no hay canciones ({Describe()})");
            _cfg.Settings[MusicKeys.TrackFile] = "";
            return false;
        }
        var file = PickPlayable(forward: true);
        _cfg.Settings[MusicKeys.TrackFile] = file ?? "";
        return file != null;
    }

    /// <summary>Canción escogida que todavía no se ha cargado en la fuente (se abrió en pausa).</summary>
    string? _pending;

    /// <summary>
    /// Después de crear la fuente: engancha el aviso de fin de canción. Con <paramref name="paused"/> (lo normal desde
    /// la beta 4) la fuente se creó sin archivo: la canción queda escogida y en pausa, sin leer nada, hasta ▶.
    /// Sin <paramref name="paused"/>, la primera canción ya está sonando.
    /// </summary>
    public void Attach(ObsSource? src, bool paused = false)
    {
        _src = src;
        if (src == null) { Title = L.T("s.fuente.nocreada"); return; }
        _endedSignal = src.OnMediaEnded(() =>
        {
            // Hilo de FFmpeg: solo pasar el aviso. BeginInvoke no espera.
            Application.Current?.Dispatcher.BeginInvoke(OnEnded);
        });
        if (_endedSignal == null) AppLog.Warn($"{What} «{_cfg.Name}»: no se pudo enganchar la señal media_ended");
        var first = Get(MusicKeys.TrackFile);
        if (first.Length == 0) return;
        if (!paused) { Started(first); return; }
        _pending = first;
        _loaded = null;
        IsPaused = true;
        Title = MusicPlaylist.TitleOf(first);
        PositionText = $"{_list.Position + 1} / {_list.Count}";
        Raise(nameof(PlayPauseGlyph));
        AppLog.Info($"{What} «{_cfg.Name}»: lista en pausa con «{Title}» ({_list.Position + 1}/{_list.Count}); no toca hasta ▶");
    }

    /// <summary>Hay algo que tocar ahora mismo (no en pausa ni terminada).</summary>
    public bool IsPlaying => _src != null && _loaded != null && !IsPaused && !_finished;

    /// <summary>Toca (si estaba en pausa o sin cargar). No hace nada si ya suena.</summary>
    public void Play()
    {
        if (_src == null || _list.IsEmpty || IsPlaying) return;
        TogglePause();
    }

    /// <summary>Pausa (si sonaba). No hace nada si ya está en pausa.</summary>
    public void Pause()
    {
        if (!IsPlaying) return;
        TogglePause();
    }

    string Describe() => Get(MusicKeys.Folder) is { Length: > 0 } f
        ? $"carpeta {f}{(Get(MusicKeys.Recursive) == "true" ? " con subcarpetas" : "")}"
        : $"{Get(MusicKeys.Files).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length} archivos sueltos";

    /// <summary>La actual si existe, si no la siguiente (o anterior) que exista. Avisa una vez por cada archivo que falta.</summary>
    string? PickPlayable(bool forward)
    {
        var skipped = new List<string>();
        var file = _list.SkipToPlayable(f => File.Exists(f) && !_bad.Contains(f), skipped, forward);
        foreach (var s in skipped)
            if (!_bad.Contains(s)) Warn(s, K("s.act.musicafalta"), "no existe");
        if (file == null)
        {
            _finished = !_list.Repeat;
            Title = _finished && skipped.Count == 0 ? L.T(K("s.musica.fin")) : L.T(K("s.musica.ninguna"));
            if (skipped.Count > 0 || !_finished) _activity(L.F(K("s.act.musicaninguna"), _cfg.Name), "warn");
            Raise(nameof(PlayPauseGlyph));
        }
        return file;
    }

    readonly HashSet<string> _bad = new(StringComparer.OrdinalIgnoreCase);

    void Warn(string file, string key, string why)
    {
        if (!_warned.Add(file)) return;
        _activity(L.F(key, MusicPlaylist.TitleOf(file)), "warn");
        AppLog.Warn($"{What} «{_cfg.Name}»: salto «{Path.GetFileName(file)}» ({why})");
    }

    void Started(string file)
    {
        _loaded = file;
        _startedAt = DateTime.UtcNow;
        _finished = false;
        IsPaused = false;
        TracksStarted++;
        PlayedIndices.Add(_list.CurrentIndex);
        Title = MusicPlaylist.TitleOf(file);
        PositionText = $"{_list.Position + 1} / {_list.Count}";
        Raise(nameof(PlayPauseGlyph));
        _cfg.Settings[MusicKeys.Track] = _list.CurrentIndex.ToString();
        _cfg.Settings[MusicKeys.TrackFile] = file;
        _save();
        _activity(L.F(K("s.act.tocando"), Title), "info");
        AppLog.Info($"{(_video ? "Video: " : "Tocando: ")}{Title} ({_list.Position + 1}/{_list.Count}, «{_cfg.Name}»)");
        _hwChecked = false;
    }

    /// <summary>Pone el archivo en la fuente. Si es el mismo que ya tenía, la reinicia (cambiar local_file al mismo no hace nada).</summary>
    void Load(string file)
    {
        if (_src == null) return;
        _pending = null;
        if (string.Equals(file, _loaded, StringComparison.OrdinalIgnoreCase)) _src.MediaRestart();
        else _src.Update(new ObsSettings { ["local_file"] = file });
        Started(file);
    }

    /// <summary>El archivo cargado ahora (null si no hay ninguno, p. ej. recién abierta en pausa).</summary>
    public string? CurrentFile => _loaded;
    /// <summary>Índice (en la lista en orden) del que suena o está escogido.</summary>
    public int CurrentIndex => _list.CurrentIndex;
    /// <summary>Veces que se cambió de archivo con ⏮ / ⏭ (para el autotest).</summary>
    public int ButtonMoves { get; private set; }
    /// <summary>Vueltas completas de la lista (pasó de la última a la primera).</summary>
    public int Wraps { get; private set; }

    int _gapToken;

    DateTime _recheckFor;

    /// <summary>El aviso «media_ended» ya en el hilo de la interfaz.</summary>
    void OnEnded()
    {
        if (_disposed || _src == null || !_src.IsAlive) return;
        // Un aviso viejo (p. ej. tocaron «siguiente» justo cuando terminaba): la fuente ya está tocando otra.
        var state = _src.MediaState;
        if (state is not (MediaState.Ended or MediaState.Error)) return;
        double secs = (DateTime.UtcNow - _startedAt).TotalSeconds;
        if (secs is >= 0 and < 0.5)
        {
            // Recién puesto: el aviso y el estado pueden ser todavía del anterior (tocaron «siguiente» justo cuando
            // terminaba, y se saltaba dos). Se vuelve a mirar en un momento, si nadie puso otro.
            if (_recheckFor == _startedAt) return; // ya se va a mirar
            var started = _recheckFor = _startedAt;
            _ = Task.Delay(600).ContinueWith(_ => Application.Current?.Dispatcher.BeginInvoke(() => { if (started == _startedAt) OnEnded(); }));
            return;
        }
        // Terminó casi al empezar y sin duración: el archivo no se pudo abrir o decodificar.
        if (_loaded != null && secs < 1.5 && _src.MediaDurationMs <= 0) { Failed(_loaded); return; }
        _failuresInARow = 0;
        int gap = _video ? VideoKeys.Gap(_cfg) : 0;
        AppLog.Info($"{What} «{_cfg.Name}»: terminó «{Title}» ({secs:0.0} s), paso {(_video ? "al siguiente" : "a la siguiente")}{(gap > 0 ? $" después de {gap} ms en negro" : "")}");
        if (gap <= 0) { if (Advance(forward: true)) EndedAdvances++; return; }
        // Pausa en negro (la fuente ya se limpió con clear_on_media_end). Si en la pausa tocan un botón, gana el botón.
        int token = ++_gapToken;
        _ = Task.Delay(gap).ContinueWith(_ => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed || token != _gapToken || _src == null || _src.MediaState is not (MediaState.Ended or MediaState.Error)) return;
            if (Advance(forward: true)) EndedAdvances++;
        }));
    }

    void Failed(string file)
    {
        _bad.Add(file);
        Warn(file, K("s.act.musicaerror"), "no se pudo abrir o decodificar");
        if (++_failuresInARow >= _list.Count) { Title = L.T(K("s.musica.ninguna")); _activity(L.F(K("s.act.musicaninguna"), _cfg.Name), "warn"); return; }
        Advance(forward: true);
    }

    /// <summary>Vigilante (cada segundo, desde el tick del estudio): si un archivo dañado no arrancó nunca, saltarlo.</summary>
    public void Watch()
    {
        if (_disposed || _src == null || _loaded == null || IsPaused || _finished) return;
        if (_video && !_hwChecked) CheckHwDecode();
        if ((DateTime.UtcNow - _startedAt).TotalSeconds < 5) return;
        if (_src.MediaState == MediaState.Error) { Failed(_loaded); return; }
        if (_src.MediaState == MediaState.Playing && _src.MediaDurationMs <= 0 && (DateTime.UtcNow - _startedAt).TotalSeconds > 8)
        {
            // Sin duración después de 8 s: no abrió (libobs puede quedarse en «tocando» si falla muy rápido).
            _startedAt = DateTime.UtcNow.AddDays(1); // no repetir mientras se decide
            Failed(_loaded);
        }
    }

    bool _hwChecked;

    /// <summary>
    /// Lista de videos: cuando FFmpeg ya dice el tamaño del video que suena, «Leer con la tarjeta» se pone solo
    /// (más de 1920×1080 → tarjeta; si no, CPU), como con un video suelto nuevo. Si cambia, la fuente vuelve a abrir el
    /// archivo (en el primer segundo, casi no se nota). Escogido a mano = no se toca.
    /// </summary>
    void CheckHwDecode()
    {
        if (_cfg.Settings.TryGetValue(VideoKeys.HwManual, out var m) && m == "true") { _hwChecked = true; return; }
        int w = _src!.BaseWidth, h = _src.BaseHeight;
        if (w <= 0 || h <= 0)
        {
            if ((DateTime.UtcNow - _startedAt).TotalSeconds > 10) _hwChecked = true;
            return;
        }
        _hwChecked = true;
        bool big = HwDecodeAuto.ShouldUse(w, h);
        bool now = _cfg.Settings.TryGetValue("hw_decode", out var v) && v == "true";
        if (big == now) return;
        _cfg.Settings["hw_decode"] = big ? "true" : "false";
        AppLog.Info($"Video «{_cfg.Name}»: «{Title}» es {w}x{h}, leer con la tarjeta: {(big ? "sí" : "no")}");
        _src.Update(new ObsSettings { ["hw_decode"] = big });
        _startedAt = DateTime.UtcNow;
        HwDecodeChanged?.Invoke();
        _save();
    }

    bool Advance(bool forward)
    {
        int posBefore = _list.Position;
        bool moved = forward ? _list.Next() : _list.Previous();
        if (moved && forward && _list.Position == 0 && posBefore == _list.Count - 1) Wraps++;
        if (!moved)
        {
            if (forward && !_list.Repeat)
            {
                _finished = true;
                Title = L.T(K("s.musica.fin"));
                Raise(nameof(PlayPauseGlyph));
                _activity(L.F(K("s.act.musicafin"), _cfg.Name), "info");
                AppLog.Info($"{What} «{_cfg.Name}»: se acabó la lista");
            }
            else if (!forward && _loaded != null) Load(_loaded); // en la primera sin repetir: empezarla de nuevo
            return false;
        }
        var file = PickPlayable(forward);
        if (file == null) return false;
        Load(file);
        return true;
    }

    // ---- botones del mezclador ----

    public void Next() { if (!_list.IsEmpty) { _gapToken++; if (Advance(forward: true)) ButtonMoves++; } }

    public void Previous() { if (!_list.IsEmpty) { _gapToken++; if (Advance(forward: false)) ButtonMoves++; } }

    public void TogglePause()
    {
        if (_src == null || _list.IsEmpty) return;
        if (_loaded == null && _pending != null)
        {
            // Se abrió en pausa sin cargar nada: ▶ carga la canción escogida y empieza.
            Load(_pending);
            return;
        }
        if (_finished)
        {
            // Terminó la lista: otra vez desde el principio.
            _list = BuildList(fromStart: true);
            var file = PickPlayable(forward: true);
            if (file != null) Load(file);
            return;
        }
        bool pause = !IsPaused;
        _src.MediaPlayPause(pause);
        IsPaused = pause;
        if (!pause) _startedAt = DateTime.UtcNow; // el vigilante cuenta desde que sigue
        AppLog.Info($"{What} «{_cfg.Name}»: {(pause ? "pausa" : "sigue")}");
    }

    public void Dispose()
    {
        _disposed = true;
        _endedSignal?.Dispose();
        _endedSignal = null;
    }
}
