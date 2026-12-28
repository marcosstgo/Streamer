using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Una sola cámara para todas las escenas. El aparato se abre una vez (una fuente que no está en ninguna escena) y cada
/// escena lleva un espejo (<see cref="ObsMirror"/>) con su propio estilo, color, recorte y lugar. El espejo le avisa a
/// libobs que la cámara se está viendo, así que sigue soltándose cuando ninguna escena al aire la usa.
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
    }

    readonly Dictionary<string, SharedCamera> _cameras = new();

    /// <summary>Cámaras abiertas para compartir (para el autotest).</summary>
    internal int SharedCameraCount => _cameras.Count;
    internal ObsSource? SharedCameraOf(SourceVM s) => CameraSharing.DeviceOf(s.Config) is { } d && _cameras.TryGetValue(d, out var c) ? c.Source : null;

    static string SettingsText(SourceConfig c) =>
        string.Join("|", SourceFactory.SettingsFor(c).OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"));

    /// <summary>La fuente de esta escena: el espejo de la cámara compartida, o la fuente sola si no se comparte.</summary>
    ObsSource? CreateCamera(SourceConfig cfg)
    {
        if (CameraSharing.DeviceOf(cfg) is not { } device || !ObsMirror.IsRegistered) return SourceFactory.Create(Engine!, cfg);
        if (!_cameras.TryGetValue(device, out var cam))
        {
            var src = SourceFactory.Create(Engine!, cfg, "aparato " + SourceFactory.InternalName(cfg));
            if (src == null) return null;
            src.Muted = true; // su audio no se usa (si se usara, no se compartiría)
            cam = new SharedCamera { Source = src, Applied = SettingsText(cfg) };
            _cameras[device] = cam;
        }
        var mirror = ObsMirror.Create(Engine!, cam.Source, SourceFactory.InternalName(cfg));
        if (mirror != null) cam.Users.Add(cfg.Id);
        else CloseIfUnused(device, cam);
        AppLog.Info($"Cámara compartida «{cfg.Name}»: {cam.Users.Count} fuente(s) con el mismo aparato{(mirror == null ? " (espejo NO creado)" : "")}");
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
