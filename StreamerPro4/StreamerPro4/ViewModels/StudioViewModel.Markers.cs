using System.Diagnostics;
using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Marcadores (docs/stream-deck.md, «Marcadores»): una tecla global (Ctrl+Alt+M de fábrica) o el botón «Marcador» del
/// Stream Deck guardan la hora del momento, relativa al inicio de la transmisión y de cada grabación activa, en un .txt
/// al lado de cada archivo («HH:MM:SS  Marcador N»), y como capítulo dentro del MP4 (mp4_output). Sin temporizadores y
/// sin procesar video: al empezar algo se guarda un número (Stopwatch) y al marcar se resta y se escribe un renglón.
/// La tecla solo se registra en vivo o grabando (sin sesión no se le roba ninguna tecla a nadie).
/// </summary>
public partial class StudioViewModel
{
    readonly MarkerBook _markers = new(Stopwatch.GetTimestamp, Stopwatch.Frequency);
    GlobalHotkey? _markerKey;
    string? _markerKeyText;
    bool _markerKeyFailed;
    /// <summary>Los renglones se escriben en orden, fuera del hilo de la interfaz (un disco dormido no la traba).</summary>
    Task _markerWrites = Task.CompletedTask;

    /// <summary>Marcadores de la sesión (para el Stream Deck).</summary>
    public int MarkerCount => _markers.Count;
    /// <summary>Hora del último marcador («00:12:34»).</summary>
    public string? LastMarker => _markers.Last;
    /// <summary>Hay algo que marcar (en vivo o grabando un archivo).</summary>
    public bool CanMark => _markers.Active;
    /// <summary>La tecla de marcar como está en Ajustes («» = sin tecla).</summary>
    public string MarkerHotkeyText => Settings.MarkerHotkey;
    /// <summary>Para el autotest: los .txt escritos en esta corrida.</summary>
    public List<string> MarkerFiles { get; } = new();

    /// <summary>
    /// Marca ahora. null = no hay nada que marcar (lo dice en la actividad). Escribe un renglón en el .txt de cada cosa
    /// activa y mete el capítulo en cada MP4 que se graba.
    /// </summary>
    public async Task<MarkerResult?> MarkAsync()
    {
        var m = _markers.Mark();
        if (m == null)
        {
            AddActivity(L.T("s.mk.nada"), "warn");
            return null;
        }
        string time = MarkerBook.FormatTime(m.Primary);
        AddActivity(L.F("s.mk.hecho", m.Number, time), "ok");
        AppLog.Info($"Marcador {m.Number}: {string.Join(", ", m.Entries.Select(e => $"{e.Kind} {MarkerBook.FormatTime(e.At)}"))}");

        var recorders = new[] { _recH, _recV }.Where(r => r?.FilePath != null && m.Entries.Any(e => e.Media == r.FilePath)).Cast<ObsRecorder>().ToList();
        string chapter = MarkerBook.ChapterName(m.Number);
        var work = _markerWrites.ContinueWith(_ =>
        {
            // Primero el capítulo: libobs le pone la hora en que se llama, y escribir los .txt puede tardar (disco
            // dormido o de red) (hallazgo de Codex en #10).
            int chapters = 0;
            foreach (var r in recorders)
                try { if (r.AddChapter(chapter)) chapters++; }
                catch (Exception ex) { AppLog.Warn($"Marcador: capítulo en el MP4 ({ex.GetType().Name})"); }
            var failed = new List<string>();
            foreach (var e in m.Entries)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(e.File)!);
                    File.AppendAllText(e.File, e.Line + Environment.NewLine);
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"Marcador: no se pudo escribir {Path.GetFileName(e.File)} ({ex.GetType().Name})");
                    failed.Add($"{Path.GetFileName(e.File)} ({ex.Message})");
                }
            }
            return (failed, chapters);
        }, TaskScheduler.Default);
        _markerWrites = work;
        var (fails, chaptersAdded) = await work;
        foreach (var e in m.Entries) if (!MarkerFiles.Contains(e.File)) MarkerFiles.Add(e.File);
        // Un capítulo que libobs no aceptó (p. ej. el archivo se estaba cerrando) se dice como aviso: el .txt sí quedó.
        if (chaptersAdded < recorders.Count) AppLog.Warn($"Marcador {m.Number}: libobs aceptó el capítulo en {chaptersAdded} de {recorders.Count} MP4");
        else if (recorders.Count > 0) AppLog.Info($"Marcador {m.Number}: capítulo en {chaptersAdded} de {recorders.Count} MP4");
        foreach (var f in fails) AddActivity(L.F("s.mk.error.escribir", f), "error");
        return m;
    }

    /// <summary>
    /// Después de que cambie la transmisión o la grabación: quién se marca y si la tecla tiene que estar registrada.
    /// </summary>
    void UpdateMarkers()
    {
        // La transmisión cuenta desde que salió al aire (como el reloj de la app y el VOD), no desde «conectando».
        if (_liveSince.HasValue && LiveState != LiveState.Idle)
        {
            if (!_markers.StreamActive) _markers.StreamStarted(Recording.UniquePath(RecordFolderPath, MarkerBook.StreamFileName(_liveSince.Value), File.Exists));
        }
        else if (LiveState == LiveState.Idle) _markers.StreamEnded();
        UpdateMarkerKey();
    }

    void MarkerRecordingStarted(ObsRecorder r, bool vertical)
    {
        if (r.FilePath != null) _markers.RecordingStarted(r.FilePath, vertical);
    }

    void MarkerRecordingEnded(string? file)
    {
        if (file != null) _markers.RecordingEnded(file);
    }

    void UpdateMarkerKey()
    {
        string want = Settings.MarkerHotkey;
        bool needed = _markers.Active && want.Length > 0 && OperatingSystem.IsWindows();
        if (_markerKey != null && (!needed || _markerKeyText != want))
        {
            _markerKey.Dispose();
            _markerKey = null;
            AppLog.Info($"Tecla de marcar {_markerKeyText} soltada");
            _markerKeyText = null;
        }
        if (!needed) { if (!_markers.Active) _markerKeyFailed = false; return; }
        if (_markerKey != null || _markerKeyFailed) return;
        if (!Hotkeys.TryParse(want, out var combo)) return;
        _markerKey = GlobalHotkey.Register(combo.Modifiers, combo.Vk, () => _ = MarkAsync(), "sp4-tecla-marcar");
        if (_markerKey == null)
        {
            _markerKeyFailed = true; // se dice una vez por sesión
            AddActivity(L.F("s.mk.error.tecla", want), "warn");
            return;
        }
        _markerKeyText = want;
        AppLog.Info($"Tecla de marcar {want} registrada");
        AddActivity(L.F("s.mk.listo", want), "info");
    }

    /// <summary>Se guardaron los Ajustes: si cambió la tecla, se suelta la vieja y se registra la nueva.</summary>
    void ApplyMarkerSettings()
    {
        _markerKeyFailed = false;
        UpdateMarkerKey();
    }

    void DisposeMarkers()
    {
        _markerKey?.Dispose();
        _markerKey = null;
    }
}
