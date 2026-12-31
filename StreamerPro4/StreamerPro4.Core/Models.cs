using System.Text.Json.Serialization;

namespace StreamerPro4.Core;

/// <summary>Ajustes de la app (se guardan en %APPDATA%\StreamerPro4\ajustes.json). La clave va cifrada con DPAPI.</summary>
public sealed class AppSettings
{
    /// <summary>
    /// Corillo por RTMPS (TLS, puerto 1936) desde el 21-dic-2026: la clave no viaja en claro. El RTMP normal
    /// (<see cref="StreamTarget.CorilloRtmpServer"/>, puerto 1935) queda solo de respaldo si la red bloquea el 1936.
    /// </summary>
    public const string CorilloServer = "rtmps://media.corillo.live:1936/live";

    /// <summary>
    /// Plataforma (corillo, twitch, youtube, kick, facebook, custom). Falta en ajustes viejos = se deduce del servidor
    /// (corillo.live → Corillo; otro → Personalizado), así todo sigue saliendo igual que antes.
    /// </summary>
    public string? Platform { get; set; }
    /// <summary>El switch de la plataforma de arriba: apagada no sale (su clave se queda). Falta en ajustes viejos = prendida.</summary>
    public bool PlatformEnabled { get; set; } = true;
    public string ServerUrl { get; set; } = CorilloServer;
    public string Channel { get; set; } = "";
    /// <summary>
    /// Clave de la plataforma escogida, cifrada con DPAPI (CurrentUser), en base64. Nunca en texto plano.
    /// Desde la beta 4 la fuente de verdad es <see cref="ProtectedKeys"/>; este campo es una copia de la clave de la
    /// plataforma escogida (así una versión vieja que solo lee este campo sigue funcionando). En ajustes viejos es la
    /// única clave y al leerlos pasa a la plataforma escogida (casi siempre Corillo).
    /// </summary>
    public string ProtectedKey { get; set; } = "";
    /// <summary>Una clave por plataforma (id de <see cref="Platforms"/> → clave cifrada con DPAPI en base64). Falta = ninguna.</summary>
    public Dictionary<string, string> ProtectedKeys { get; set; } = new();
    /// <summary>
    /// «Varias plataformas a la vez»: hasta 2 destinos más para el mismo horizontal (<see cref="MultiDestinations"/>). Cada uno
    /// usa la clave de su plataforma en <see cref="ProtectedKeys"/>. Falta en ajustes viejos = ninguno (sale como siempre).
    /// </summary>
    public List<ExtraDestination> ExtraDestinations { get; set; } = new();
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int Fps { get; set; } = 30;
    public int BitrateKbps { get; set; } = 6000;
    public int AudioBitrateKbps { get; set; } = 160;
    /// <summary>
    /// auto (la tarjeta que haya: NVIDIA, AMD o Intel; si no, x264), nvenc, amf, qsv o x264. Lo guardado de antes
    /// (auto, nvenc, x264) sigue igual.
    /// </summary>
    public string Encoder { get; set; } = "auto";
    public bool Reconnect { get; set; } = true;
    public int ReconnectRetries { get; set; } = 20;
    public int ReconnectDelaySec { get; set; } = 3;
    /// <summary>«Bajar la calidad si el internet se traba» (<see cref="AdaptiveBitrate"/>). Apagado de fábrica, como en OBS.</summary>
    public bool AutoQuality { get; set; }
    /// <summary>es o en.</summary>
    public string Language { get; set; } = "es";
    /// <summary>Vista previa prendida. Apagada no se dibuja (ahorra GPU); la transmisión sigue igual. Falta = prendida.</summary>
    public bool PreviewEnabled { get; set; } = true;

    // ---- «Escuchar» (monitoreo de audio). Falta en ajustes viejos = el predeterminado de Windows.

    /// <summary>«Escuchar por»: id WASAPI del aparato («default» = Predeterminado de Windows).</summary>
    public string MonitorDeviceId { get; set; } = AudioMonitoring.DefaultId;
    /// <summary>Nombre completo del aparato (p. ej. «SteelSeries Sonar - Media»), para mostrarlo aunque no esté conectado.</summary>
    public string MonitorDeviceName { get; set; } = AudioMonitoring.DefaultName;
    /// <summary>Ya se mostró una vez «¿Quieres escucharlo? Toca 🎧» (videos y música).</summary>
    public bool MonitorHintShown { get; set; }

    // ---- Color (LUT). Falta en ajustes viejos = sin carpeta ni favoritos.

    /// <summary>«Mi carpeta» de LUTs (.cube y .png) que se escoge una vez en la galería.</summary>
    public string? LutFolder { get; set; }
    /// <summary>LUTs con estrella (id «incluido:…» o ruta del archivo).</summary>
    public List<string> LutFavorites { get; set; } = new();
    /// <summary>El último LUT que se escogió (la galería lo marca).</summary>
    public string? LastLut { get; set; }

    /// <summary>Los últimos 3 colores de borde escogidos con «+» (#RRGGBB, el más nuevo primero).</summary>
    public List<string> RecentBorderColors { get; set; } = new();

    // ---- Vertical (9:16). Todo falta en ajustes viejos = solo horizontal, como siempre.

    /// <summary>horizontal (de fábrica), ambos o vertical (<see cref="OutputFormats"/>).</summary>
    public string Format { get; set; } = OutputFormats.Horizontal;
    /// <summary>Destino del vertical (<see cref="VerticalDestinations"/>): uno a la vez. De fábrica, Corillo (el canal con «_v»).</summary>
    public string VerticalPlatform { get; set; } = VerticalDestinations.Corillo;
    /// <summary>El switch del destino vertical: apagado, el vertical no se transmite (se puede grabar igual).</summary>
    public bool VerticalEnabled { get; set; } = true;
    /// <summary>Servidor pegado por destino (TikTok y Personalizado), para no tener que pegarlo otra vez.</summary>
    public Dictionary<string, string> VerticalServers { get; set; } = new();
    /// <summary>Bitrate del vertical (1080×1920): 4500 kbps de fábrica (lo que piden TikTok y Corillo).</summary>
    public int VerticalBitrateKbps { get; set; } = 4500;

    /// <summary>Dónde estaba la ventana al cerrar (monitor, tamaño, maximizada). Falta = centrada en la principal.</summary>
    public WindowBounds? Window { get; set; }

    // ---- Grabar en esta PC y clips (<see cref="Recording"/>). Falta en ajustes viejos = no se graba nada.

    /// <summary>Qué grabar: horizontal, vertical o ambos (de los lienzos que tenga el formato).</summary>
    public string RecordWhat { get; set; } = Recording.Both;
    /// <summary>Empezar a grabar solo al salir en vivo (apagado de fábrica; GRABAR siempre funciona).</summary>
    public bool RecordOnLive { get; set; }
    /// <summary>Clips con tecla: «no» (de fábrica), horizontal, vertical o ambos.</summary>
    public string ClipCanvas { get; set; } = Recording.Off;
    public int ClipSeconds { get; set; } = Recording.DefaultClipSeconds;
    /// <summary>Tecla global para guardar el clip.</summary>
    public string ClipHotkey { get; set; } = Recording.HotkeyText;
    /// <summary>El lienzo de los clips antes de apagarlos con el botón «Clips» (para volver a él al prenderlos).</summary>
    public string? LastClipCanvas { get; set; }
    /// <summary>Carpeta de las grabaciones y clips; null = «Videos\Streamer Pro».</summary>
    public string? RecordFolder { get; set; }

    // ---- Informes de diagnóstico. Solo se usa si la persona manda un informe (nada se envía solo).

    public const string DefaultReportUrl = "https://api.corillo.live/api/sp4/informe";
    /// <summary>Adónde van los informes de «Enviar informe». Falta en ajustes viejos = el de Corillo.</summary>
    public string ReportUrl { get; set; } = DefaultReportUrl;

    // ---- Prueba de conexión (docs/bitrate-dinamico.md)

    /// <summary>Fecha (yyyy-MM-dd) de la última prueba de conexión; null = nunca.</summary>
    public string? ConnectionTestedOn { get; set; }
    /// <summary>Día (yyyy-MM-dd) en que se sugirió la prueba antes de salir en vivo (una vez al día, solo si nunca se probó).</summary>
    public string? ConnectionHintDay { get; set; }

    // ---- Control local: Stream Deck y otras botoneras (docs/stream-deck.md). Falta en ajustes viejos = apagado.

    /// <summary>«Permitir control desde Stream Deck y otras botoneras». Apagado de fábrica: sin esto no se abre ningún puerto.</summary>
    public bool RemoteControl { get; set; }
    /// <summary>Puerto en 127.0.0.1 (solo esta PC).</summary>
    public int RemoteControlPort { get; set; } = Control.ControlProtocol.DefaultPort;
    /// <summary>Token del control local, cifrado con DPAPI como las claves. Lo genera SP4; Ajustes lo muestra y lo regenera.</summary>
    public string ProtectedRemoteToken { get; set; } = "";

    // ---- Marcadores (docs/stream-deck.md, «Marcadores»). Falta en ajustes viejos = la de fábrica.

    /// <summary>Tecla global para marcar un momento («Ctrl+Alt+M» de fábrica; "" = sin tecla). Solo se registra en vivo o grabando.</summary>
    public string MarkerHotkey { get; set; } = Hotkeys.DefaultMarker;
    /// <summary>Teclas globales de otras acciones (<see cref="Hotkeys.Actions"/>): ninguna de fábrica.</summary>
    public Dictionary<string, string> ActionHotkeys { get; set; } = new();

    /// <summary>El anuncio en pantalla. Falta en ajustes viejos = el de fábrica, que nunca sale solo.</summary>
    public AdBook Ads { get; set; } = new();
    /// <summary>Solo para leer los ajustes de cuando había un anuncio nada más: pasa a <see cref="Ads"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public AdSettings? Ad { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public OutputFormat OutputFormat { get => OutputFormats.Parse(Format); set => Format = OutputFormats.ToId(value); }

    /// <summary>La clave cifrada del destino vertical: Corillo usa la misma del canal; los demás la suya («vertical-…»).</summary>
    public string GetVerticalProtectedKey() =>
        VerticalDestinations.Get(VerticalPlatform).Id == VerticalDestinations.Corillo
            ? GetProtectedKey(Platforms.Corillo)
            : GetProtectedKey(VerticalDestinations.KeyId(VerticalPlatform));

    /// <summary>
    /// Lo que se escoge en la ventana Ajustes (SettingsWindow arma un AppSettings nuevo solo con esto). Las claves cifradas
    /// (ProtectedKey/ProtectedKeys) las pone ApplySettings aparte. Todo lo demás vive fuera de Ajustes y está en
    /// <see cref="KeptOutsideSettings"/>: una prueba exige que cada ajuste nuevo esté en una de las dos listas.
    /// </summary>
    public static readonly string[] OwnedBySettingsWindow =
    {
        nameof(Platform), nameof(ServerUrl), nameof(Channel), nameof(Width), nameof(Height), nameof(Fps), nameof(BitrateKbps),
        nameof(AudioBitrateKbps), nameof(Encoder), nameof(Reconnect), nameof(ReconnectRetries), nameof(ReconnectDelaySec),
        nameof(AutoQuality),
        nameof(Language), nameof(MonitorDeviceId), nameof(MonitorDeviceName), nameof(VerticalPlatform), nameof(VerticalServers),
        nameof(VerticalBitrateKbps), nameof(RecordWhat), nameof(RecordOnLive), nameof(ClipCanvas), nameof(ClipSeconds), nameof(ClipHotkey), nameof(RecordFolder),
        nameof(ProtectedKey), nameof(ProtectedKeys), nameof(RemoteControl), nameof(RemoteControlPort), nameof(ProtectedRemoteToken),
        nameof(MarkerHotkey), nameof(ActionHotkeys), nameof(ExtraDestinations),
        nameof(PlatformEnabled), nameof(VerticalEnabled),
    };

    /// <summary>Lo que se cambia fuera de Ajustes (vista previa, formato, galería de LUTs, colores de borde, consejos, ventana).</summary>
    public static readonly string[] KeptOutsideSettings =
    {
        nameof(PreviewEnabled), nameof(Format), nameof(MonitorHintShown), nameof(LutFolder), nameof(LutFavorites), nameof(LastLut),
        nameof(RecentBorderColors), nameof(Window), nameof(ConnectionTestedOn), nameof(ConnectionHintDay), nameof(LastClipCanvas),
        nameof(ReportUrl), nameof(Ads),
    };

    /// <summary>
    /// Copia de <paramref name="current"/> todo lo que no se edita en Ajustes (<see cref="KeptOutsideSettings"/>), para que
    /// guardar Ajustes no lo borre. Las listas se copian (no se comparten).
    /// </summary>
    public AppSettings KeepOutsideSettingsFrom(AppSettings current)
    {
        foreach (var name in KeptOutsideSettings)
        {
            var prop = typeof(AppSettings).GetProperty(name)!;
            object? v = prop.GetValue(current);
            if (prop.PropertyType == typeof(List<string>)) v = v is List<string> list ? new List<string>(list) : new List<string>();
            prop.SetValue(this, v);
        }
        return this;
    }

    /// <summary>Corrige valores fuera de rango (archivo editado a mano o de una versión vieja).</summary>
    public AppSettings Normalize()
    {
        if (string.IsNullOrWhiteSpace(ReportUrl)) ReportUrl = DefaultReportUrl;
        if (Width < 320 || Width > 7680) Width = 1920;
        if (Height < 240 || Height > 4320) Height = 1080;
        Width -= Width % 2; Height -= Height % 2;
        if (Fps is not (24 or 25 or 30 or 48 or 50 or 60)) Fps = 30;
        if (BitrateKbps < 500 || BitrateKbps > 50000) BitrateKbps = 6000;
        if (AudioBitrateKbps is < 64 or > 320) AudioBitrateKbps = 160;
        if (Encoder is not ("auto" or "nvenc" or "amf" or "qsv" or "x264")) Encoder = "auto";
        if (ReconnectRetries is < 0 or > 100) ReconnectRetries = 20;
        if (ReconnectDelaySec is < 1 or > 60) ReconnectDelaySec = 3;
        if (string.IsNullOrWhiteSpace(ServerUrl)) ServerUrl = CorilloServer;
        if (Language is not ("es" or "en")) Language = "es";
        Format = OutputFormats.ToId(OutputFormats.Parse(Format));
        VerticalPlatform = VerticalDestinations.Get(VerticalPlatform).Id;
        VerticalServers ??= new();
        LutFavorites = (LutFavorites ?? new()).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct().ToList();
        if (string.IsNullOrWhiteSpace(LutFolder)) LutFolder = null;
        if (string.IsNullOrWhiteSpace(MonitorDeviceId)) { MonitorDeviceId = AudioMonitoring.DefaultId; MonitorDeviceName = AudioMonitoring.DefaultName; }
        if (string.IsNullOrWhiteSpace(MonitorDeviceName)) MonitorDeviceName = MonitorDeviceId == AudioMonitoring.DefaultId ? AudioMonitoring.DefaultName : MonitorDeviceId;
        if (VerticalBitrateKbps < 500 || VerticalBitrateKbps > 20000) VerticalBitrateKbps = 4500;
        RecordWhat = Recording.NormalizeWhat(RecordWhat);
        ClipCanvas = Recording.NormalizeClipCanvas(ClipCanvas);
        ClipHotkey = Recording.NormalizeClipHotkey(ClipHotkey);
        ClipSeconds = Recording.NormalizeClipSeconds(ClipSeconds);
        if (string.IsNullOrWhiteSpace(RecordFolder)) RecordFolder = null;
        if (RemoteControlPort is < Control.ControlProtocol.MinPort or > Control.ControlProtocol.MaxPort) RemoteControlPort = Control.ControlProtocol.DefaultPort;
        ProtectedRemoteToken ??= "";
        MarkerHotkey = Hotkeys.NormalizeMarker(MarkerHotkey);
        ActionHotkeys = Hotkeys.NormalizeActions(ActionHotkeys);
        if (Ad is { } one && Ads is not { Items.Count: > 0 }) Ads = AdBook.From(one);
        Ad = null;
        Ads = (Ads ?? new()).Normalize();
        Platform = Platforms.Get(Platform)?.Id ?? Platforms.Detect(ServerUrl).Id;
        // Corillo guardado con su RTMP de siempre («rtmp://media.corillo.live/live», «/» al final, el viejo corillo.live):
        // pasa al RTMPS. Otro servidor de Corillo (pruebas) y las demás plataformas (Personalizado incluido) no cambian.
        if (Platform == Platforms.Corillo) ServerUrl = StreamTarget.UpgradeCorillo(ServerUrl);
        ProtectedKeys ??= new();
        foreach (var k in ProtectedKeys.Where(kv => string.IsNullOrEmpty(kv.Value)).Select(kv => kv.Key).ToList()) ProtectedKeys.Remove(k);
        // Ajustes viejos (una sola clave, sin la lista): la clave es de la plataforma que estaba escogida.
        // Con la lista ya armada, ProtectedKey es solo una copia y nunca se pasa a otra plataforma.
        if (!string.IsNullOrEmpty(ProtectedKey) && ProtectedKeys.Count == 0) ProtectedKeys[Platform] = ProtectedKey;
        ProtectedKey = GetProtectedKey(Platform);
        ExtraDestinations = MultiDestinations.Normalize(ExtraDestinations, Platform);
        return this;
    }

    /// <summary>La clave cifrada de una plataforma ("" si no tiene). Nunca devuelve la de otra plataforma.</summary>
    public string GetProtectedKey(string? platformId) =>
        platformId != null && ProtectedKeys != null && ProtectedKeys.TryGetValue(platformId, out var k) && k != null ? k : "";

    public bool HasKey(string? platformId) => GetProtectedKey(platformId).Length > 0;

    /// <summary>Guarda (o borra, con "") la clave cifrada de una plataforma.</summary>
    public void SetProtectedKey(string platformId, string protectedValue)
    {
        ProtectedKeys ??= new();
        if (string.IsNullOrEmpty(protectedValue)) ProtectedKeys.Remove(platformId);
        else ProtectedKeys[platformId] = protectedValue;
        if (platformId == Platform) ProtectedKey = protectedValue ?? "";
    }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceKind { Monitor, Window, Game, AudioOutput, AudioInput, Media, Color, Image, Music, Camera, Crop }

/// <summary>Una fuente guardada. Settings son los ajustes de libobs que importan (monitor_id, window, device_id...).</summary>
public sealed class SourceConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public SourceKind Kind { get; set; }
    public string Name { get; set; } = "";
    public bool Visible { get; set; } = true;
    /// <summary>Sale en el horizontal (además tiene que estar prendida). Falta en escenas viejas = sí. El vertical: <see cref="VerticalItem.Visible"/>.</summary>
    public bool HorizontalVisible { get; set; } = true;
    /// <summary>Volumen lineal (1 = 0 dB).</summary>
    public double Volume { get; set; } = 1.0;
    public bool Muted { get; set; }
    /// <summary>Filtro de ruido RNNoise (micrófonos). Falta en escenas viejas = apagado.</summary>
    public bool NoiseSuppression { get; set; }
    /// <summary>«Qué baja cuando hablas»: si «bajar cuando hablo» le baja el volumen. Falta en escenas viejas = sí (como antes).</summary>
    public bool Duck { get; set; } = true;
    /// <summary>
    /// «Escuchar» 🎧: se oye en los audífonos (monitoreo de OBS «escuchar y transmitir»). Falta = no: nunca se prende
    /// solo, para que no haga eco.
    /// </summary>
    public bool Monitor { get; set; }
    public Dictionary<string, string> Settings { get; set; } = new();
    /// <summary>Posición y tamaño en el lienzo. Falta = pantalla completa, ajustada sin deformar (como siempre).</summary>
    public SourceTransform? Transform { get; set; }
    /// <summary>Forma, sombra y borde (la cámara). Falta = sin estilo, como siempre.</summary>
    public SourceStyle? Style { get; set; }
    /// <summary>Color: LUT, intensidad y ajustes rápidos (cámara, video, imagen). Falta = sin filtros de color, como siempre.</summary>
    public SourceColor? Color { get; set; }

    /// <summary>Efectos VST3, en el orden en que tocan el sonido. Falta = ninguno.</summary>
    public List<VstEffect>? Vst { get; set; }

    /// <summary>Solo audio: va al mezclador (suena en todas las escenas), no a la escena.</summary>
    public bool IsAudioOnly => Kind is SourceKind.AudioOutput or SourceKind.AudioInput or SourceKind.Music;
}

public sealed class SceneConfig
{
    public string Name { get; set; } = "";
    /// <summary>Fuentes de arriba (se ve encima) hacia abajo, como en la lista de la interfaz.</summary>
    public List<SourceConfig> Sources { get; set; } = new();
    /// <summary>Dónde va cada fuente en el vertical. Falta (escenas viejas) = se arma con la plantilla la primera vez que se usa.</summary>
    public VerticalLayout? Vertical { get; set; }
}

/// <summary>Escenas y audio global (se guarda en %APPDATA%\StreamerPro4\escenas.json).</summary>
public sealed class SceneCollection
{
    public List<SceneConfig> Scenes { get; set; } = new();
    public string CurrentScene { get; set; } = "";
    /// <summary>Audio global (escritorio, micrófono): suena en todas las escenas.</summary>
    public List<SourceConfig> Audio { get; set; } = new();
    /// <summary>«Bajar el juego cuando hablo». Falta en escenas viejas = apagado.</summary>
    public DuckingConfig Ducking { get; set; } = new();

    /// <summary>
    /// Primera vez: una escena «Principal» con el fondo animado de Streamer Pro (el del logo), el audio del escritorio y el
    /// micrófono. La pantalla no se enseña hasta que la persona la agregue.
    /// </summary>
    public static SceneCollection CreateDefault(string backgroundName = "Fondo animado")
    {
        var background = new SourceConfig { Kind = SourceKind.Color, Name = backgroundName };
        var p = AnimatedBackgrounds.Palettes[0];
        AnimatedBackgrounds.Set(background, AnimatedBackgrounds.Signal, p.A, p.B, p.C, 1);
        return new SceneCollection
        {
            Scenes = { new SceneConfig { Name = "Principal", Sources = { background } } },
            CurrentScene = "Principal",
            Audio =
            {
                AudioDefaults.ApplyFactory(new SourceConfig { Kind = SourceKind.AudioOutput, Name = "Audio del escritorio", Settings = { ["device_id"] = "default" } }),
                AudioDefaults.ApplyFactory(new SourceConfig { Kind = SourceKind.AudioInput, Name = "Micrófono", Settings = { ["device_id"] = "default" } }),
            },
        };
    }

    /// <summary>Arregla una colección vacía o incoherente para que siempre haya al menos una escena y una escogida.</summary>
    public SceneCollection Normalize()
    {
        Scenes ??= new();
        Audio ??= new();
        Ducking = (Ducking ?? new()).Normalize();
        if (Scenes.Count == 0) Scenes.Add(new SceneConfig { Name = "Principal" });
        foreach (var s in Scenes)
        {
            s.Sources ??= new();
            foreach (var src in s.Sources)
            {
                src.Transform = src.Transform?.Normalized();
                src.Style = src.Style?.Normalize();
                src.Color = src.Color?.Normalize().OrNull();
            }
            s.Vertical = s.Vertical?.Normalize();
        }
        if (!Scenes.Any(s => s.Name == CurrentScene)) CurrentScene = Scenes[0].Name;
        return this;
    }

    /// <summary>Nombre libre: «Escena 2», «Escena 3»...</summary>
    public string NextSceneName(string prefix = "Escena")
    {
        for (int i = Scenes.Count + 1; ; i++)
        {
            string n = $"{prefix} {i}";
            if (!Scenes.Any(s => s.Name == n)) return n;
        }
    }
}

/// <summary>
/// «Usar la tarjeta para leer el video» (hw_decode de la fuente de FFmpeg): un video nuevo más grande que 1920×1080
/// se lee con la tarjeta; hasta 1080p, con el CPU como siempre. Si la tarjeta no puede, FFmpeg/OBS lee con el CPU.
/// </summary>
public static class HwDecodeAuto
{
    public static bool ShouldUse(int width, int height) => width > 0 && height > 0 && (long)width * height > 1920L * 1080;
}

/// <summary>«Escuchar» (monitoreo de audio de OBS): qué fuentes reciben el consejo y cuáles pueden hacer eco.</summary>
public static class AudioMonitoring
{
    /// <summary>El id que libobs entiende como «el aparato predeterminado de Windows».</summary>
    public const string DefaultId = "default";
    public const string DefaultName = "Default";

    /// <summary>Videos y música: lo que uno normalmente quiere oír para comentarlo. Solo se sugiere, nunca se prende solo.</summary>
    public static bool SuggestFor(SourceKind k) => k is SourceKind.Media or SourceKind.Music;

    /// <summary>Audio del escritorio: ya se oye en la PC; escucharlo otra vez puede hacer eco.</summary>
    public static bool EchoRisk(SourceKind k) => k == SourceKind.AudioOutput;

    /// <summary>
    /// La lista de «Escuchar por»: «Predeterminado de Windows» primero y luego los aparatos que da libobs, sin repetir.
    /// Si el aparato guardado ya no está (desconectado), se agrega al final con su nombre para no perder la selección.
    /// </summary>
    public static List<(string Name, string Id)> DeviceList(IEnumerable<(string Name, string Id)> found, string defaultLabel, string? savedId = null, string? savedName = null)
    {
        var list = new List<(string, string)> { (defaultLabel, DefaultId) };
        foreach (var (n, id) in found)
            if (!string.IsNullOrEmpty(id) && id != DefaultId && !list.Any(x => x.Item2 == id)) list.Add((n, id));
        if (!string.IsNullOrEmpty(savedId) && !list.Any(x => x.Item2 == savedId)) list.Add((string.IsNullOrEmpty(savedName) ? savedId : savedName, savedId));
        return list;
    }
}
