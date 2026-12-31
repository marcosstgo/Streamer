using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Una sola cámara para todas las escenas. El aparato se abre una vez (una fuente que no está en ninguna escena) y cada
/// escena lleva un espejo (<see cref="ObsMirror"/>) con su propio estilo, color, recorte y lugar. El espejo le avisa a
/// libobs que la cámara se está viendo. Los juegos van igual: un solo enganche para todas las escenas.
/// Al salir de su escena siguen prendidos un rato (<see cref="KeepCapturesWarm"/>), así al volver no tardan en cargar.
/// Qué se comparte y qué no: <see cref="CameraSharing"/>.
/// </summary>
public sealed partial class StudioViewModel
{
    sealed class SharedCamera
    {
        public required ObsSource Source { get; init; }
        /// <summary>Los ajustes con que está abierta: si no cambian no se toca (cada Update la reinicia).</summary>
        public string Applied = "";
        /// <summary>Id de las fuentes (una por escena) que la usan.</summary>
        public readonly HashSet<string> Users = new();
        /// <summary>Cuándo se vio por última vez (reloj de la app).</summary>
        public double? SeenAt;
    }

    readonly Dictionary<string, SharedCamera> _cameras = new();
    bool _warmOnAir;

    /// <summary>Cámaras abiertas para compartir (para el autotest).</summary>
    internal int SharedCameraCount => _cameras.Count;
    internal ObsSource? SharedCameraOf(SourceVM s) => CameraSharing.KeyOf(s.Config) is { } d && _cameras.TryGetValue(d, out var c) ? c.Source : null;

    static string SettingsText(SourceConfig c) =>
        string.Join("|", SourceFactory.SettingsFor(c).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));

    /// <summary>La fuente de esta escena: el espejo de la cámara o el juego compartido, o la fuente sola si no se comparte.</summary>
    ObsSource? CreateShared(SourceConfig cfg)
    {
        if (CameraSharing.KeyOf(cfg) is not { } device || !ObsMirror.IsRegistered) return SourceFactory.Create(Engine!, cfg);
        if (!_cameras.TryGetValue(device, out var cam))
        {
            // El nombre del juego va primero: por él se reconocen las líneas del gancho en el registro.
            string own = SourceFactory.InternalName(cfg);
            var src = SourceFactory.Create(Engine!, cfg, cfg.Kind == SourceKind.Game ? own + " compartido" : "aparato " + own);
            if (src == null) return null;
            src.Muted = true; // su audio no se usa (si se usara, no se compartiría)
            cam = new SharedCamera { Source = src, Applied = SettingsText(cfg) };
            _cameras[device] = cam;
        }
        var mirror = ObsMirror.Create(Engine!, cam.Source, SourceFactory.InternalName(cfg));
        if (mirror != null) cam.Users.Add(cfg.Id);
        else CloseIfUnused(device, cam);
        AppLog.Info($"{(cfg.Kind == SourceKind.Game ? "Juego compartido" : "Cámara compartida")} «{cfg.Name}»: {cam.Users.Count} fuente(s) con {(cfg.Kind == SourceKind.Game ? "el mismo juego" : "el mismo aparato")}{(mirror == null ? " (espejo NO creado)" : "")}");
        return mirror;
    }

    /// <summary>La fuente se quitó de su escena: si era la última que usaba la cámara, el aparato se cierra.</summary>
    void ReleaseCamera(string sourceId)
    {
        foreach (var (device, cam) in _cameras.ToList())
            if (cam.Users.Remove(sourceId)) CloseIfUnused(device, cam);
    }

    void CloseIfUnused(string device, SharedCamera cam)
    {
        if (cam.Users.Count > 0) return;
        _cameras.Remove(device);
        cam.Source.Remove();
    }

    /// <summary>
    /// La cámara y el juego siguen prendidos al salir de su escena para volver al instante: cinco minutos en vivo o
    /// grabando, uno si no. Al salir al aire se prenden los de las demás escenas y empieza la cuenta. Se llama al cambiar de escena, al prender o apagar una fuente y cada segundo.
    /// </summary>
    internal void KeepCapturesWarm()
    {
        if (_cameras.Count == 0 || Engine == null) return;
        double now = _clock.Elapsed.TotalSeconds;
        bool onAir = LiveState != LiveState.Idle || _recH != null || _recV != null;
        bool airStarts = onAir && !_warmOnAir;
        _warmOnAir = onAir;
        bool Shown(SourceVM s) => s.InHorizontal || _vCanvas != null && s.InVertical;
        foreach (var cam in _cameras.Values)
        {
            var here = (SelectedScene?.Sources ?? new()).Where(s => cam.Users.Contains(s.Config.Id)).ToList();
            bool shown = here.Any(Shown);
            if (shown || airStarts) cam.SeenAt = now;
            bool elsewhere = Scenes.Where(sc => sc != SelectedScene).SelectMany(sc => sc.Sources).Any(s => cam.Users.Contains(s.Config.Id) && Shown(s));
            cam.Source.Held = CameraSharing.KeepWarm(shown, here.Count > 0, elsewhere, onAir, now - cam.SeenAt);
        }
    }

    /// <summary>¿La captura compartida de esta fuente está prendida? (autotest)</summary>
    internal bool IsCaptureOn(SourceVM s) => SharedCameraOf(s)?.Showing == true;

    /// <summary>Al cerrar la app (después de las escenas y sus espejos).</summary>
    void DisposeCameras()
    {
        foreach (var cam in _cameras.Values) cam.Source.Dispose();
        _cameras.Clear();
    }

    /// <summary>Le pasa al aparato los ajustes de esta fuente, solo si cambiaron.</summary>
    void ApplyCameraDevice(SourceConfig cfg)
    {
        if (CameraSharing.DeviceOf(cfg) is not { } device || !_cameras.TryGetValue(device, out var cam)) return;
        string now = SettingsText(cfg);
        if (now == cam.Applied) return;
        cam.Applied = now;
        cam.Source.Update(SourceFactory.CameraSettings(cfg));
    }

    /// <summary>Escenas guardadas con ajustes distintos para la misma cámara: quedan iguales antes de abrirla.</summary>
    void HarmonizeCameras()
    {
        var changed = CameraSharing.Harmonize(Collection);
        foreach (var c in changed) AppLog.Info($"Cámara «{c.Name}»: mismos ajustes que en las otras escenas ({CameraSummary(c)})");
    }

    /// <summary>
    /// Vuelve a crear una fuente en el mismo puesto de su escena (al prender o apagar el audio de la cámara cambia entre
    /// compartida y sola). Se quedan su lugar, estilo, color y recortes.
    /// </summary>
    void RecreateInPlace(SourceVM s)
    {
        var scene = Scenes.FirstOrDefault(sc => sc.Sources.Contains(s));
        if (scene == null) return;
        var crops = CropsOf(scene, s.Config.Id);
        foreach (var c in crops) DisposeSource(c);
        DisposeSource(s);
        CreateInScene(scene, s);
        // libobs cuenta desde el fondo, y solo las que se pudieron crear (los recortes de esta entran después).
        s.Item?.SetOrderPosition(scene.Sources.Skip(scene.Sources.IndexOf(s) + 1).Count(x => x.Item != null));
        CreateCrops(scene, crops);
        VerticalSourcesChanged(scene);
    }
}
