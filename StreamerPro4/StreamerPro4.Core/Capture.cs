namespace StreamerPro4.Core;

/// <summary>Cómo captura la fuente Monitor: lo que se escoge en su ⚙ («method» en escenas.json).</summary>
public enum MonitorCaptureMethod { Auto, Dxgi, Wgc }

/// <summary>Lo que se sabe de una pantalla (DXGI: IDXGIOutput6::GetDesc1 y el adaptador que la maneja).</summary>
/// <param name="Hdr">ColorSpace == DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020 (HDR prendido en Windows).</param>
/// <param name="VendorId">PCI del adaptador (0x1002 AMD, 0x10DE NVIDIA, 0x8086 Intel); solo para el registro.</param>
/// <param name="BitsPerColor">Bits por color de la salida (10 en HDR).</param>
public sealed record DisplayFacts(bool Hdr, uint VendorId, int BitsPerColor);

/// <summary>Qué método se le pasa a monitor_capture y por qué (para el registro).</summary>
public sealed record MonitorCaptureDecision(int ObsMethod, string Name, string Reason);

/// <summary>
/// Método de captura de la fuente Monitor (monitor_capture de win-capture, OBS 33.0.3).
/// <para>
/// «Automático» de OBS (choose_method en duplicator-monitor-capture.c) usa DXGI salvo en portátiles con dos tarjetas o si
/// DXGI no encuentra la pantalla. Con la pantalla en HDR, DXGI puede dar la vista NEGRA y sin error en el registro (visto
/// en una tarjeta AMD con Windows 11 y la pantalla en HDR). Por eso «Automático» de Streamer Pro usa WGC cuando la pantalla está
/// en HDR, con cualquier tarjeta: la falla sigue al HDR, no a la marca, y WGC (Windows 10 1903+; OBS vuelve a DXGI si no
/// lo hay) captura HDR bien. En SDR se deja lo de OBS, que es lo que ya funciona en las demás PC.
/// </para>
/// </summary>
public static class MonitorCapture
{
    /// <summary>Clave en SourceConfig.Settings. Falta (escenas viejas) = Automático.</summary>
    public const string Key = "method";

    // enum display_capture_method de duplicator-monitor-capture.c (OBS 33.0.3): METHOD_AUTO, METHOD_DXGI, METHOD_WGC.
    public const int ObsAuto = 0, ObsDxgi = 1, ObsWgc = 2;

    /// <summary>enum window_capture_method de window-capture.c (OBS 33.0.3): METHOD_AUTO, METHOD_BITBLT, METHOD_WGC.</summary>
    public const int WindowObsAuto = 0, WindowObsWgc = 2;

    /// <summary>DXGI_VENDOR de AMD (solo para el registro).</summary>
    public const uint VendorAmd = 0x1002, VendorNvidia = 0x10DE, VendorIntel = 0x8086;

    public static string ToSetting(MonitorCaptureMethod m) => m switch
    {
        MonitorCaptureMethod.Dxgi => "dxgi",
        MonitorCaptureMethod.Wgc => "wgc",
        _ => "auto",
    };

    /// <summary>Lo guardado; falta o un valor raro = Automático.</summary>
    public static MonitorCaptureMethod Saved(SourceConfig c) =>
        c.Settings.TryGetValue(Key, out var v) ? v?.Trim().ToLowerInvariant() switch
        {
            "dxgi" => MonitorCaptureMethod.Dxgi,
            "wgc" => MonitorCaptureMethod.Wgc,
            _ => MonitorCaptureMethod.Auto,
        } : MonitorCaptureMethod.Auto;

    /// <summary>Guarda el método escogido (Automático borra la clave: igual que una escena vieja).</summary>
    public static void Set(SourceConfig c, MonitorCaptureMethod m)
    {
        if (m == MonitorCaptureMethod.Auto) c.Settings.Remove(Key);
        else c.Settings[Key] = ToSetting(m);
    }

    /// <summary>
    /// Qué método usar. <paramref name="facts"/> null = no se pudo saber cómo está la pantalla (sin monitor escogido,
    /// DXGI no respondió…): Automático deja que OBS decida, como antes.
    /// </summary>
    public static MonitorCaptureDecision Decide(MonitorCaptureMethod saved, DisplayFacts? facts)
    {
        switch (saved)
        {
            case MonitorCaptureMethod.Dxgi: return new(ObsDxgi, "DXGI", "escogido a mano");
            case MonitorCaptureMethod.Wgc: return new(ObsWgc, "WGC", "escogido a mano");
        }
        if (facts == null) return new(ObsAuto, "automático de OBS", "no se pudo saber si la pantalla está en HDR");
        string card = VendorName(facts.VendorId);
        if (facts.Hdr) return new(ObsWgc, "WGC", $"automático: la pantalla está en HDR ({facts.BitsPerColor} bits, tarjeta {card}); DXGI puede quedar en negro");
        return new(ObsAuto, "automático de OBS", $"automático: pantalla en SDR ({facts.BitsPerColor} bits, tarjeta {card})");
    }

    public static string VendorName(uint vendor) => vendor switch
    {
        VendorAmd => "AMD",
        VendorNvidia => "NVIDIA",
        VendorIntel => "Intel",
        0 => "?",
        _ => $"0x{vendor:X4}",
    };
}

/// <summary>
/// La fuente Juego que no engancha (game_capture contra un anti-trampas como el de Roblox): libobs repite
/// «hook not loaded yet, retrying..» (game-capture.c, init_texture_mutexes: se inyectó pero el gancho nunca cargó) y la
/// vista queda negra sin error. No cuesta nada en el camino normal: solo lee las líneas de registro que libobs ya manda,
/// sin temporizador ni sondeo.
/// <para>
/// Regla: si la misma fuente sigue intentando («attempting to hook» o «hook not loaded yet») 10 s o más después del
/// primer «hook not loaded yet», sin «capture successful» ni «capture stopped» de por medio, se avisa UNA vez por fuente
/// y sesión. Un juego normal carga el gancho al primer o segundo intento y deja de intentar (init_hook queda activo),
/// aunque tarde en mostrar su primer cuadro: no hay aviso falso.
/// </para>
/// </summary>
public sealed class GameHookWatch
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    /// <summary>
    /// «init_pipe: failed to start pipe»: el canal del gancho es único por juego (ipc-util, CreateNamedPipe con 1 instancia) y
    /// ya lo tiene otro programa con el gancho de OBS, u otra fuente. libobs reintenta solo cada 2 s: al soltarlo, entra.
    /// </summary>
    public static readonly TimeSpan BusyPatience = TimeSpan.FromSeconds(5);

    /// <summary>Programas conocidos que capturan juegos con el gancho de OBS (nombre del proceso → nombre para la gente).</summary>
    public static readonly IReadOnlyDictionary<string, string> KnownCapturers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["obs64"] = "OBS Studio", ["obs32"] = "OBS Studio",
        ["Streamlabs OBS"] = "Streamlabs", ["Streamlabs Desktop"] = "Streamlabs",
        ["TikTok LIVE Studio"] = "TikTok LIVE Studio",
        ["StreamerPro4"] = "Streamer Pro",
    };

    const string Prefix = "[game-capture: '";

    /// <summary>Qué dijo game_capture (lo que importa aquí).</summary>
    public enum Event { None, Attempt, NotLoaded, Hooked, Stopped, Busy }

    sealed class State { public DateTime? FirstNotLoaded, FirstBusy; public string? Exe; public bool Hooked; }

    readonly Dictionary<string, State> _bySource = new();
    readonly HashSet<string> _warned = new(), _warnedBusy = new();
    readonly object _gate = new();

    /// <summary>
    /// Lee una línea de libobs. Devuelve el nombre interno de la fuente, qué pasó y el .exe (si la línea lo trae).
    /// Las que no son de game_capture salen enseguida (una comparación de prefijo).
    /// </summary>
    public static (string Source, Event What, string? Exe)? Parse(string line)
    {
        if (line == null || !line.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        // El nombre interno siempre termina en «[id6]»: se busca «]'] » para que un «'] » dentro del nombre no corte mal
        // (hallazgo de DeepSeek en la beta 8); si no aparece, el corte de siempre.
        int end = line.IndexOf("]'] ", Prefix.Length, StringComparison.Ordinal);
        end = end >= 0 ? end + 1 : line.IndexOf("'] ", Prefix.Length, StringComparison.Ordinal);
        if (end < 0) return null;
        string source = line[Prefix.Length..end];
        string msg = line[(end + 3)..];
        if (msg.StartsWith("hook not loaded yet", StringComparison.Ordinal)) return (source, Event.NotLoaded, null);
        if (msg.StartsWith("init_pipe: failed to start pipe", StringComparison.Ordinal)) return (source, Event.Busy, null);
        const string attempt = "attempting to hook process: ", attemptFull = "attempting to hook fullscreen process: ";
        if (msg.StartsWith(attempt, StringComparison.Ordinal)) return (source, Event.Attempt, msg[attempt.Length..].Trim());
        if (msg.StartsWith(attemptFull, StringComparison.Ordinal)) return (source, Event.Attempt, msg[attemptFull.Length..].Trim());
        if (msg.EndsWith("capture successful", StringComparison.Ordinal)) return (source, Event.Hooked, null);
        if (msg.StartsWith("capture stopped", StringComparison.Ordinal) || msg.StartsWith("capture window no longer exists", StringComparison.Ordinal))
            return (source, Event.Stopped, null);
        return (source, Event.None, null);
    }

    /// <summary>
    /// Anota lo que dijo una fuente. Devuelve true cuando hay que avisar (una sola vez por fuente en la sesión).
    /// </summary>
    public bool Note(string source, Event what, DateTime now, string? exe = null)
    {
        lock (_gate)
        {
            if (!_bySource.TryGetValue(source, out var st)) _bySource[source] = st = new State();
            if (!string.IsNullOrWhiteSpace(exe)) st.Exe = exe;
            switch (what)
            {
                case Event.Hooked:
                case Event.Stopped:
                    st.FirstNotLoaded = st.FirstBusy = null;
                    st.Hooked = what == Event.Hooked;
                    return false;
                case Event.Busy:
                    st.FirstNotLoaded = null;
                    st.FirstBusy ??= now;
                    return now - st.FirstBusy.Value >= BusyPatience && _warnedBusy.Add(source);
                case Event.NotLoaded:
                case Event.Attempt:
                    // El reloj arranca SOLO con el primer «hook not loaded yet»; después, cada intento nuevo (cada 2–4 s) sin haber
                    // enganchado sirve para volver a mirar la hora (la línea «not loaded» sale solo cada 3 intentos).
                    if (st.FirstNotLoaded == null) { if (what == Event.NotLoaded) st.FirstNotLoaded = now; return false; }
                    if (now - st.FirstNotLoaded.Value < Patience || _warned.Contains(source)) return false;
                    _warned.Add(source);
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>El .exe que game_capture dijo que intentaba enganchar (para la fuente Ventana de reemplazo).</summary>
    public string? ExeOf(string source) { lock (_gate) return _bySource.TryGetValue(source, out var st) ? st.Exe : null; }

    /// <summary>Otra fuente de aquí que ya tiene enganchado ese juego (null = lo tiene un programa de afuera).</summary>
    public string? OtherHooked(string source)
    {
        lock (_gate)
        {
            string? exe = _bySource.TryGetValue(source, out var st) ? st.Exe : null;
            return exe == null ? null : _bySource.FirstOrDefault(p => p.Key != source && p.Value.Hooked && string.Equals(p.Value.Exe, exe, StringComparison.OrdinalIgnoreCase)).Key;
        }
    }

    public bool Warned(string source) { lock (_gate) return _warned.Contains(source); }

    /// <summary>La fuente se quitó o se reemplazó: se olvida (el aviso ya dado no se repite con otro nombre).</summary>
    public void Forget(string source) { lock (_gate) _bySource.Remove(source); }

    /// <summary>
    /// «Título:Clase:exe» de win-capture (window-helpers.c: los «:» de cada parte van como «#3A»). Para una fuente Juego
    /// en «cualquier pantalla completa» (sin ventana guardada) se arma con solo el .exe que dijo game_capture.
    /// </summary>
    public static string? WindowFor(SourceConfig game, string? exe)
    {
        if (game.Settings.TryGetValue("window", out var w) && !string.IsNullOrWhiteSpace(w)) return w;
        if (string.IsNullOrWhiteSpace(exe)) return null;
        return "::" + exe.Trim().Replace(":", "#3A");
    }

    /// <summary>
    /// La fuente Ventana que reemplaza a la Juego: la misma ventana (o .exe), con WGC (BitBlt da negro en juegos DirectX),
    /// mismo Id, nombre, ojo, posición, tamaño, estilo y color. Sin cursor, como la Juego. null si no se sabe qué ventana.
    /// </summary>
    public static SourceConfig? WindowReplacement(SourceConfig game, string? exe)
    {
        if (game.Kind != SourceKind.Game) return null;
        string? window = WindowFor(game, exe);
        if (window == null) return null;
        bool onlyExe = !(game.Settings.TryGetValue("window", out var w) && !string.IsNullOrWhiteSpace(w));
        var c = new SourceConfig
        {
            // El mismo Id: lo que apunta a la fuente por Id (acción «Fuente» del Stream Deck, acomodo vertical) sigue sirviendo.
            Id = game.Id,
            Kind = SourceKind.Window,
            Name = game.Name,
            Visible = game.Visible,
            HorizontalVisible = game.HorizontalVisible,
            Volume = game.Volume,
            Muted = game.Muted,
            Transform = game.Transform,
            Style = game.Style,
            Color = game.Color,
            Settings =
            {
                ["window"] = window,
                [WindowCapture.MethodKey] = WindowCapture.Wgc,
                ["cursor"] = game.Settings.TryGetValue("cursor", out var cur) && cur == "true" ? "true" : "false",
            },
        };
        // Sin título ni clase: buscar por el .exe (window_priority WINDOW_PRIORITY_EXE = 2 en window-helpers.h).
        if (onlyExe) c.Settings[WindowCapture.PriorityKey] = WindowCapture.PriorityExe.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (game.Settings.TryGetValue("label", out var label)) c.Settings["label"] = label;
        return c;
    }

    /// <summary>
    /// Cambia la fuente Juego por la Ventana en la escena: el mismo lugar en la lista (mismo orden arriba/abajo) y su
    /// acomodo en el vertical. Devuelve la nueva y dónde quedó; null si no estaba o no se puede.
    /// </summary>
    public static (SourceConfig New, int Index)? ReplaceInScene(SceneConfig scene, string gameId, string? exe)
    {
        int i = scene.Sources.FindIndex(s => s.Id == gameId);
        if (i < 0) return null;
        var repl = WindowReplacement(scene.Sources[i], exe);
        if (repl == null) return null;
        scene.Sources[i] = repl; // mismo Id: el acomodo vertical (VerticalItem.SourceId) sigue apuntando a ella
        return (repl, i);
    }
}

/// <summary>Ajustes de window_capture que Streamer Pro guarda (window-capture.c, OBS 33.0.3).</summary>
public static class WindowCapture
{
    public const string MethodKey = "method", PriorityKey = "priority";
    /// <summary>Valor guardado para forzar WGC (METHOD_WGC = 2); falta = automático de OBS (METHOD_AUTO = 0).</summary>
    public const string Wgc = "wgc";
    public const int PriorityExe = 2;

    public static int ObsMethod(SourceConfig c) =>
        c.Settings.TryGetValue(MethodKey, out var m) && m == Wgc ? MonitorCapture.WindowObsWgc : MonitorCapture.WindowObsAuto;

    public static int? Priority(SourceConfig c) =>
        c.Settings.TryGetValue(PriorityKey, out var p) && int.TryParse(p, out int v) && v is >= 0 and <= 2 ? v : null;
}
