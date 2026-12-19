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

    // Para el autotest y el registro.
    public int TracksStarted { get; private set; }
    /// <summary>Veces que se pasó a la siguiente por el aviso «media_ended» (no por un botón).</summary>
    public int EndedAdvances { get; private set; }
    public HashSet<int> PlayedIndices { get; } = new();

    public MusicPlayer(SourceConfig cfg, Action save, Action<string, string> activity)
    {
        _cfg = cfg; _save = save; _activity = activity;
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
            Title = L.T("s.musica.vacia");
            _activity(L.F("s.act.musicavacia", _cfg.Name), "warn");
            AppLog.Warn($"Música «{_cfg.Name}»: no hay canciones ({Describe()})");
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
        if (_endedSignal == null) AppLog.Warn($"Música «{_cfg.Name}»: no se pudo enganchar la señal media_ended");
        var first = Get(MusicKeys.TrackFile);
        if (first.Length == 0) return;
        if (!paused) { Started(first); return; }
        _pending = first;
        _loaded = null;
        IsPaused = true;
        Title = MusicPlaylist.TitleOf(first);
        PositionText = $"{_list.Position + 1} / {_list.Count}";
        Raise(nameof(PlayPauseGlyph));
        AppLog.Info($"Música «{_cfg.Name}»: lista en pausa con «{Title}» ({_list.Position + 1}/{_list.Count}); no toca hasta ▶");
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
            if (!_bad.Contains(s)) Warn(s, "s.act.musicafalta", "no existe");
        if (file == null)
        {
            _finished = !_list.Repeat;
            Title = _finished && skipped.Count == 0 ? L.T("s.musica.fin") : L.T("s.musica.ninguna");
            if (skipped.Count > 0 || !_finished) _activity(L.F("s.act.musicaninguna", _cfg.Name), "warn");
            Raise(nameof(PlayPauseGlyph));
        }
        return file;
    }

    readonly HashSet<string> _bad = new(StringComparer.OrdinalIgnoreCase);

    void Warn(string file, string key, string why)
    {
        if (!_warned.Add(file)) return;
        _activity(L.F(key, MusicPlaylist.TitleOf(file)), "warn");
        AppLog.Warn($"Música «{_cfg.Name}»: salto «{Path.GetFileName(file)}» ({why})");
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
        _activity(L.F("s.act.tocando", Title), "info");
        AppLog.Info($"Tocando: {Title} ({_list.Position + 1}/{_list.Count}, «{_cfg.Name}»)");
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

    /// <summary>El aviso «media_ended» ya en el hilo de la interfaz.</summary>
    void OnEnded()
    {
        if (_disposed || _src == null || !_src.IsAlive) return;
        // Un aviso viejo (p. ej. tocaron «siguiente» justo cuando terminaba): la fuente ya está tocando otra.
        var state = _src.MediaState;
        if (state is not (MediaState.Ended or MediaState.Error)) return;
        double secs = (DateTime.UtcNow - _startedAt).TotalSeconds;
        // Terminó casi al empezar y sin duración: el archivo no se pudo abrir o decodificar.
        if (_loaded != null && secs < 1.5 && _src.MediaDurationMs <= 0) { Failed(_loaded); return; }
        _failuresInARow = 0;
        AppLog.Info($"Música «{_cfg.Name}»: terminó «{Title}» ({secs:0.0} s), paso a la siguiente");
        if (Advance(forward: true)) EndedAdvances++;
    }

    void Failed(string file)
    {
        _bad.Add(file);
        Warn(file, "s.act.musicaerror", "no se pudo abrir o decodificar");
        if (++_failuresInARow >= _list.Count) { Title = L.T("s.musica.ninguna"); _activity(L.F("s.act.musicaninguna", _cfg.Name), "warn"); return; }
        Advance(forward: true);
    }

    /// <summary>Vigilante (cada segundo, desde el tick del estudio): si un archivo dañado no arrancó nunca, saltarlo.</summary>
    public void Watch()
    {
        if (_disposed || _src == null || _loaded == null || IsPaused || _finished) return;
        if ((DateTime.UtcNow - _startedAt).TotalSeconds < 5) return;
        if (_src.MediaState == MediaState.Error) { Failed(_loaded); return; }
        if (_src.MediaState == MediaState.Playing && _src.MediaDurationMs <= 0 && (DateTime.UtcNow - _startedAt).TotalSeconds > 8)
        {
            // Sin duración después de 8 s: no abrió (libobs puede quedarse en «tocando» si falla muy rápido).
            _startedAt = DateTime.UtcNow.AddDays(1); // no repetir mientras se decide
            Failed(_loaded);
        }
    }

    bool Advance(bool forward)
    {
        bool moved = forward ? _list.Next() : _list.Previous();
        if (!moved)
        {
            if (forward && !_list.Repeat)
            {
                _finished = true;
                Title = L.T("s.musica.fin");
                Raise(nameof(PlayPauseGlyph));
                _activity(L.F("s.act.musicafin", _cfg.Name), "info");
                AppLog.Info($"Música «{_cfg.Name}»: se acabó la lista");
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

    public void Next() { if (!_list.IsEmpty) Advance(forward: true); }

    public void Previous() { if (!_list.IsEmpty) Advance(forward: false); }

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
        AppLog.Info($"Música «{_cfg.Name}»: {(pause ? "pausa" : "sigue")}");
    }

    public void Dispose()
    {
        _disposed = true;
        _endedSignal?.Dispose();
        _endedSignal = null;
    }
}
