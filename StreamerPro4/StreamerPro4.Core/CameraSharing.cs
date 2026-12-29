namespace StreamerPro4.Core;

/// <summary>
/// Una cámara se abre una sola vez aunque salga en varias escenas. Dos fuentes pidiendo el mismo aparato chocan al cambiar
/// rápido de escena (DShow: Run failed 0x800705AA) y la cámara se queda sin imagen.
/// Lo que es del aparato (resolución, cuadros, formato…) es igual en todas las escenas; el borde, el color, el recorte y el
/// lugar siguen siendo de cada una.
/// </summary>
public static class CameraSharing
{
    /// <summary>Los ajustes que son del aparato, no de la escena.</summary>
    public static readonly string[] DeviceKeys =
    {
        CameraKeys.Resolution, CameraKeys.Fps, CameraKeys.Format, CameraKeys.Range, CameraKeys.Space, CameraKeys.Buffering, CameraKeys.KeepActive,
    };

    /// <summary>
    /// El aparato que comparte esta fuente, o null si va sola: sin aparato escogido no hay qué compartir, y una capturadora
    /// con su audio en la mezcla se queda con su propia fuente (por el espejo, libobs mezclaría su audio dos veces).
    /// </summary>
    public static string? DeviceOf(SourceConfig c) =>
        c.Kind == SourceKind.Camera && !CameraKeys.Flag(c, CameraKeys.UseAudio) && CameraKeys.Get(c, "video_device_id") is { Length: > 0 } id ? id : null;

    /// <summary>
    /// Lo que identifica la captura que comparten varias escenas: el aparato de una cámara, o la ventana de un juego (cada
    /// fuente Juego se engancha por su cuenta, y al cambiar de escena la que entra encuentra el juego ocupado por la que
    /// sale: unos 2 s en negro). null = la fuente va sola.
    /// </summary>
    public static string? KeyOf(SourceConfig c) =>
        c.Kind == SourceKind.Game ? $"juego|{CameraKeys.Get(c, "window")}|{CameraKeys.Get(c, "cursor", "false")}" : DeviceOf(c);

    /// <summary>Cuánto sigue prendida una captura al salir de su escena, sin estar en vivo ni grabando.</summary>
    public const double WarmSeconds = 60;

    /// <summary>
    /// Lo mismo en vivo o grabando: más rato (ahí un corte en negro lo ve el público), pero con límite, porque una captura
    /// prendida que nadie ve gasta tarjeta y procesador mientras se juega.
    /// </summary>
    public const double WarmSecondsOnAir = 300;

    /// <summary>
    /// ¿Mantener prendida la captura compartida? En pantalla, sí. Al salir de su escena, un minuto más (cinco en vivo o
    /// grabando) si sale en otra; apagada con el ojo sin estar al aire, no.
    /// </summary>
    /// <param name="shownHere">Se ve en la escena actual.</param>
    /// <param name="hiddenHere">Está en la escena actual, pero apagada.</param>
    /// <param name="shownElsewhere">Se vería al cambiar a otra escena.</param>
    /// <param name="sinceSeen">Segundos desde que se vio (null = nunca).</param>
    public static bool KeepWarm(bool shownHere, bool hiddenHere, bool shownElsewhere, bool onAir, double? sinceSeen) =>
        shownHere || shownElsewhere && (onAir ? sinceSeen < WarmSecondsOnAir : !hiddenHere && sinceSeen < WarmSeconds);

    /// <summary>Copia los ajustes del aparato. Devuelve si cambió algo.</summary>
    public static bool CopyDevice(SourceConfig from, SourceConfig to)
    {
        bool changed = false;
        foreach (var k in DeviceKeys)
        {
            string v = CameraKeys.Get(from, k);
            if (CameraKeys.Get(to, k) == v) continue;
            if (v == "") to.Settings.Remove(k); else to.Settings[k] = v;
            changed = true;
        }
        return changed;
    }

    /// <summary>Todas las fuentes que comparten ese aparato, las de la escena actual primero.</summary>
    public static List<SourceConfig> Sharing(SceneCollection c, string device) =>
        c.Scenes.OrderBy(s => s.Name == c.CurrentScene ? 0 : 1).SelectMany(s => s.Sources).Where(s => DeviceOf(s) == device).ToList();

    /// <summary>
    /// Los ajustes que ganan: los que escogieron una resolución; si no, los que tocaron algo; si no, los primeros.
    /// </summary>
    public static SourceConfig Winner(IReadOnlyList<SourceConfig> sharing) =>
        sharing.FirstOrDefault(s => CameraKeys.Get(s, CameraKeys.Resolution) != "")
        ?? sharing.FirstOrDefault(s => DeviceKeys.Any(k => k != CameraKeys.KeepActive && CameraKeys.Get(s, k) != ""))
        ?? sharing[0];

    /// <summary>
    /// Escenas de antes: la misma cámara podía tener ajustes distintos en cada una. Los iguala («mantener activa» queda
    /// prendido si alguna lo tenía). Devuelve las fuentes que cambiaron.
    /// </summary>
    public static List<SourceConfig> Harmonize(SceneCollection c)
    {
        var changed = new List<SourceConfig>();
        foreach (var device in c.Scenes.SelectMany(s => s.Sources).Select(DeviceOf).OfType<string>().Distinct().ToList())
        {
            var all = Sharing(c, device);
            if (all.Count < 2) continue;
            var win = Winner(all);
            if (all.Any(s => CameraKeys.Flag(s, CameraKeys.KeepActive)) && !CameraKeys.Flag(win, CameraKeys.KeepActive))
            {
                win.Settings[CameraKeys.KeepActive] = "true";
                changed.Add(win);
            }
            foreach (var s in all) if (s != win && CopyDevice(win, s)) changed.Add(s);
        }
        return changed;
    }

    /// <summary>La cámara ya sale en otras escenas: con qué ajustes está abierta y en cuántas.</summary>
    public sealed record InUse(IReadOnlyDictionary<string, string> Settings, int Scenes);

    /// <summary>¿La usan otras escenas? (sin contar <paramref name="except"/>). null = no.</summary>
    public static InUse? UsedBy(SceneCollection c, string device, SourceConfig? except = null)
    {
        var others = Sharing(c, device).Where(s => s != except).ToList();
        if (others.Count == 0) return null;
        var settings = DeviceKeys.Where(k => CameraKeys.Get(others[0], k) != "").ToDictionary(k => k, k => CameraKeys.Get(others[0], k));
        return new(settings, c.Scenes.Count(sc => sc.Sources.Any(others.Contains)));
    }

    /// <summary>
    /// ¿Lo escogido le cambiaría la imagen a las otras escenas? «Mantener activa» no cuenta (no cambia lo que se ve), y con
    /// el audio del aparato la fuente va sola. <paramref name="joining"/>: entra ahora a compartir; en automático toma lo
    /// que ya hay (<see cref="Join"/>).
    /// </summary>
    public static bool ChangesOthers(InUse used, IReadOnlyDictionary<string, string> chosen, bool joining)
    {
        string Get(IReadOnlyDictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : "";
        if (Get(chosen, CameraKeys.UseAudio) == "true" || joining && Get(chosen, CameraKeys.Resolution) == "") return false;
        return DeviceKeys.Any(k => k != CameraKeys.KeepActive && !Same(k, Get(used.Settings, k), Get(chosen, k)));

        // 59.94 guardado y 60 en la lista es lo mismo: no es un cambio que haya hecho la persona.
        static bool Same(string k, string a, string b) => a == b || k == CameraKeys.Fps
            && double.TryParse(a, System.Globalization.CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, System.Globalization.CultureInfo.InvariantCulture, out var y) && Math.Abs(x - y) < 0.5;
    }

    /// <summary>
    /// Una fuente nueva de una cámara que ya está puesta. Si trae resolución escogida, sus ajustes valen para todas
    /// (devuelve las que cambiaron); si viene en automático, toma los que ya había.
    /// </summary>
    public static List<SourceConfig> Join(SceneCollection c, SourceConfig added)
    {
        var changed = new List<SourceConfig>();
        if (DeviceOf(added) is not { } device) return changed;
        var others = Sharing(c, device).Where(s => s != added).ToList();
        if (others.Count == 0) return changed;
        if (CameraKeys.Get(added, CameraKeys.Resolution) == "") { CopyDevice(others[0], added); return changed; }
        foreach (var s in others) if (CopyDevice(added, s)) changed.Add(s);
        return changed;
    }
}
