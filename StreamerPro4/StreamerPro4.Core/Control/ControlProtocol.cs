using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamerPro4.Core.Control;

/// <summary>
/// Protocolo del control local (Stream Deck y otras botoneras), versión 1. Mensajes JSON de texto por WebSocket
/// (docs/stream-deck.md). Todo lo de aquí es lógica pura: se prueba sin la app ni libobs.
///
/// Cliente → SP4: <c>{"id": 7, "comando": "escena", "escena": "Juego"}</c> (el id es opcional y vuelve igual).
/// SP4 → cliente: <c>{"tipo":"respuesta","id":7,"ok":true}</c>, <c>{"tipo":"respuesta","id":7,"ok":false,"error":"…","mensaje":"…"}</c>,
/// <c>{"tipo":"hola",…}</c> al conectar y <c>{"tipo":"estado",…}</c> cada vez que algo cambia.
/// </summary>
public static class ControlProtocol
{
    public const int Version = 1;
    /// <summary>Puerto de fábrica (se cambia en Ajustes). Solo escucha en 127.0.0.1.</summary>
    public const int DefaultPort = 4466;
    public const int MinPort = 1024, MaxPort = 65535;
    /// <summary>Un mensaje más grande que esto se rechaza (los comandos caben en menos de 1 KB).</summary>
    public const int MaxMessageBytes = 16 * 1024;
    /// <summary>Paso de volumen permitido por comando (dB).</summary>
    public const double MaxStepDb = 20;

    public static class Commands
    {
        public const string State = "estado";
        public const string LiveStart = "vivo.iniciar";
        public const string LiveStop = "vivo.terminar";
        public const string RecordStart = "grabar.iniciar";
        public const string RecordStop = "grabar.parar";
        public const string RecordToggle = "grabar.alternar";
        public const string Clip = "clip";
        public const string Scene = "escena";
        public const string MicMute = "mic.silenciar";
        public const string MicUnmute = "mic.activar";
        public const string MicToggle = "mic.alternar";
        public const string Volume = "volumen";
        /// <summary>Marca el momento (la hora en la transmisión y en cada grabación). «marker» se acepta igual.</summary>
        public const string Marker = "marcador";
        public const string MarkerAlias = "marker";
        public const string PauseOn = "grabar.pausar", PauseOff = "grabar.reanudar", PauseToggle = "grabar.pausa";
        public const string ClipsOn = "clips.prender", ClipsOff = "clips.apagar", ClipsToggle = "clips.alternar";
        /// <summary>El botón REPLAY: el búfer corre aunque no se transmita ni se grabe (clips.* solo cambia el ajuste).</summary>
        public const string ReplayOn = "replay.prender", ReplayOff = "replay.apagar", ReplayToggle = "replay.alternar";
        /// <summary>El switch de un destino: <c>destino</c> (id de la plataforma, o «vertical»). En vivo no se tocan.</summary>
        public const string DestinationOn = "destino.prender", DestinationOff = "destino.apagar", DestinationToggle = "destino.alternar";
        /// <summary>Mostrar u ocultar una fuente: <c>fuente</c> (id o nombre) y <c>escena</c> (opcional; si no, la que sale).</summary>
        public const string SourceShow = "fuente.mostrar", SourceHide = "fuente.ocultar", SourceToggle = "fuente.alternar";
        /// <summary>Foto del lienzo de programa (horizontal y vertical si hay) en PNG.</summary>
        public const string Screenshot = "captura";
        /// <summary>El anuncio en pantalla: sale una vez y se va solo; «quitar» lo adelanta. <c>anuncio</c> (id; sin él, el que toca) y <c>estilo</c> (AdStyles) son opcionales.</summary>
        public const string AdShow = "anuncio.mostrar", AdHide = "anuncio.quitar", AdToggle = "anuncio.alternar";
        /// <summary>Pone un LUT en una fuente (<c>fuente</c>, <c>lut</c>: id; "" = quitarlo).</summary>
        public const string Lut = "lut";

        public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
        {
            State, LiveStart, LiveStop, RecordStart, RecordStop, RecordToggle, Clip, Scene, MicMute, MicUnmute, MicToggle, Volume,
            Marker, MarkerAlias, PauseOn, PauseOff, PauseToggle, ClipsOn, ClipsOff, ClipsToggle,
            SourceShow, SourceHide, SourceToggle, Screenshot, Lut, ReplayOn, ReplayOff, ReplayToggle, DestinationOn, DestinationOff, DestinationToggle,
            AdShow, AdHide, AdToggle,
        };
    }

    /// <summary>Códigos de error (estables: el plugin los usa para decidir qué mostrar).</summary>
    public static class Errors
    {
        public const string Json = "json";
        public const string Unknown = "comando_desconocido";
        public const string Param = "parametro";
        public const string NotReady = "no_listo";
        public const string Busy = "ocupado";
        public const string Confirm = "confirmar";
        public const string Failed = "no_salio";
        public const string NotFound = "no_encontrado";
        public const string ClipsOff = "clips_apagados";
        /// <summary>«marcador» sin estar en vivo ni grabando.</summary>
        public const string NothingToMark = "nada_que_marcar";
        /// <summary>Pausar sin estar grabando un archivo.</summary>
        public const string NotRecording = "sin_grabacion";
        /// <summary>libobs no deja pausar esa grabación (p. ej. usa el codificador de la transmisión).</summary>
        public const string CannotPause = "no_pausa";
        public const string RateLimit = "limite";
        public const string Internal = "interno";
    }

    // ---------------------------------------------------------------- entrada

    /// <summary>Lee un mensaje del cliente. Si no sirve, <paramref name="error"/> trae la respuesta de error lista.</summary>
    public static ControlRequest? Parse(string text, out ControlReply? error)
    {
        error = null;
        JsonObject? obj;
        try { obj = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { MaxDepth = 8 }) as JsonObject; }
        catch (JsonException) { obj = null; }
        catch (ArgumentException) { obj = null; }
        if (obj == null) { error = ControlReply.Fail(null, Errors.Json, "El mensaje no es un objeto JSON."); return null; }

        JsonNode? id = obj["id"];
        if (id != null && id.GetValueKind() is not (JsonValueKind.Number or JsonValueKind.String))
        {
            error = ControlReply.Fail(null, Errors.Param, "«id» tiene que ser número o texto.");
            return null;
        }
        id = id?.DeepClone();
        string? cmd = obj["comando"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (string.IsNullOrEmpty(cmd)) { error = ControlReply.Fail(id, Errors.Param, "Falta «comando»."); return null; }
        if (!Commands.All.Contains(cmd)) { error = ControlReply.Fail(id, Errors.Unknown, $"No conozco el comando «{Trim(cmd)}»."); return null; }

        if (cmd == Commands.MarkerAlias) cmd = Commands.Marker;
        var req = new ControlRequest(cmd, id, obj);
        // Parámetros: se revisan aquí para que la app reciba solo comandos bien formados.
        switch (cmd)
        {
            case Commands.Scene:
                if (string.IsNullOrWhiteSpace(req.GetString("escena"))) { error = ControlReply.Fail(id, Errors.Param, "Falta «escena» (el nombre)."); return null; }
                break;
            case Commands.Volume:
                if (string.IsNullOrWhiteSpace(req.GetString("canal"))) { error = ControlReply.Fail(id, Errors.Param, "Falta «canal» (id o nombre del mezclador)."); return null; }
                if (req.GetDouble("paso_db") is not { } step || double.IsNaN(step) || Math.Abs(step) > MaxStepDb || step == 0)
                {
                    error = ControlReply.Fail(id, Errors.Param, $"«paso_db» tiene que ser un número entre −{MaxStepDb} y {MaxStepDb} (sin 0).");
                    return null;
                }
                break;
            case Commands.MicMute or Commands.MicUnmute or Commands.MicToggle:
                if (obj["canal"] is { } c && c.GetValueKind() != JsonValueKind.String) { error = ControlReply.Fail(id, Errors.Param, "«canal» tiene que ser texto."); return null; }
                break;
            case Commands.SourceShow or Commands.SourceHide or Commands.SourceToggle:
                if (string.IsNullOrWhiteSpace(req.GetString("fuente"))) { error = ControlReply.Fail(id, Errors.Param, "Falta «fuente» (id o nombre)."); return null; }
                if (obj["escena"] is { } e && e.GetValueKind() != JsonValueKind.String) { error = ControlReply.Fail(id, Errors.Param, "«escena» tiene que ser texto."); return null; }
                break;
            case Commands.Lut:
                if (string.IsNullOrWhiteSpace(req.GetString("fuente"))) { error = ControlReply.Fail(id, Errors.Param, "Falta «fuente» (id o nombre)."); return null; }
                if (req.GetString("lut") == null) { error = ControlReply.Fail(id, Errors.Param, "Falta «lut» (el id de un LUT, o \"\" para quitarlo)."); return null; }
                break;
            case Commands.DestinationOn or Commands.DestinationOff or Commands.DestinationToggle:
                if (string.IsNullOrWhiteSpace(req.GetString("destino"))) { error = ControlReply.Fail(id, Errors.Param, "Falta «destino» (la plataforma, o «vertical»)."); return null; }
                break;
            case Commands.AdShow or Commands.AdToggle:
                if (obj["estilo"] is { } st && !(req.GetString("estilo") is { } sty && (sty.Length == 0 || AdStyles.All.Contains(sty))))
                {
                    error = ControlReply.Fail(id, Errors.Param, $"«estilo» tiene que ser uno de: {string.Join(", ", AdStyles.All)}.");
                    return null;
                }
                if (obj["anuncio"] is { } which && which.GetValueKind() != JsonValueKind.String) { error = ControlReply.Fail(id, Errors.Param, "«anuncio» tiene que ser texto (el id de uno de la lista «anuncios»)."); return null; }
                break;
            case Commands.LiveStop:
                if (obj["confirmacion"] is { } k && k.GetValueKind() != JsonValueKind.String) { error = ControlReply.Fail(id, Errors.Param, "«confirmacion» tiene que ser texto."); return null; }
                break;
        }
        return req;
    }

    static string Trim(string s) => s.Length <= 40 ? s : s[..40] + "…";

    // ---------------------------------------------------------------- salida

    public static string Hello(string appVersion) => new JsonObject
    {
        ["tipo"] = "hola",
        ["app"] = "Streamer Pro 4",
        ["version"] = appVersion,
        ["protocolo"] = Version,
    }.ToJsonString();

    public static string StateJson(ControlState s)
    {
        var scenes = new JsonArray();
        foreach (var n in s.Scenes) scenes.Add(n);
        var channels = new JsonArray();
        foreach (var c in s.Channels)
            channels.Add(new JsonObject
            {
                ["id"] = c.Id, ["nombre"] = c.Name, ["db"] = c.Db is { } db ? Math.Round(db, 1) : null,
                ["silenciado"] = c.Muted, ["mic"] = c.IsMic,
            });
        var mic = s.Channels.FirstOrDefault(c => c.IsMic);
        return new JsonObject
        {
            ["tipo"] = "estado",
            ["listo"] = s.Ready,
            ["vivo"] = s.Live,
            ["en_vivo"] = s.Live is LiveStates.Live or LiveStates.Reconnecting,
            ["grabando"] = s.Recording,
            ["boton_grabar"] = s.RecordButton,
            ["clips"] = s.Clips,
            ["clips_guardados"] = s.ClipsSaved,
            ["escena"] = s.Scene,
            ["escenas"] = scenes,
            ["mic_silenciado"] = mic?.Muted,
            ["canales"] = channels,
            ["kbps"] = s.Kbps,
            ["perdidos"] = s.Dropped,
            ["perdidos_pct"] = Math.Round(s.DroppedPct, 1),
            ["marcadores"] = s.Markers,
            ["ultimo_marcador"] = s.LastMarker,
            ["pausado"] = s.Paused,
            ["pausa_posible"] = s.CanPause,
            ["clips_prendidos"] = s.ClipsEnabled,
            ["fuentes"] = Sources(s.Sources),
            ["luts"] = Luts(s.Luts),
            ["destinos"] = Destinations(s.Destinations),
            ["anuncio"] = s.AdShowing,
            ["anuncio_id"] = s.AdId,
            ["anuncios"] = Ads(s.Ads),
        }.ToJsonString();
    }

    static JsonArray Sources(IReadOnlyList<ControlSource>? list)
    {
        var a = new JsonArray();
        foreach (var f in list ?? Array.Empty<ControlSource>())
            a.Add(new JsonObject { ["id"] = f.Id, ["nombre"] = f.Name, ["escena"] = f.Scene, ["visible"] = f.Visible, ["visual"] = f.Visual, ["lut"] = f.Lut });
        return a;
    }

    static JsonArray Ads(IReadOnlyList<ControlAd>? list)
    {
        var a = new JsonArray();
        foreach (var d in list ?? Array.Empty<ControlAd>()) a.Add(new JsonObject { ["id"] = d.Id, ["nombre"] = d.Name, ["estilo"] = d.Style });
        return a;
    }

    static JsonArray Destinations(IReadOnlyList<ControlDestination>? list)
    {
        var a = new JsonArray();
        foreach (var d in list ?? Array.Empty<ControlDestination>()) a.Add(new JsonObject { ["id"] = d.Id, ["nombre"] = d.Name, ["prendido"] = d.On });
        return a;
    }

    static JsonArray Luts(IReadOnlyList<ControlLut>? list)
    {
        var a = new JsonArray();
        foreach (var l in list ?? Array.Empty<ControlLut>()) a.Add(new JsonObject { ["id"] = l.Id, ["nombre"] = l.Name });
        return a;
    }

    /// <summary>
    /// Busca una fuente: en la escena pedida (por nombre), o si no se dice, primero en la que sale y luego en las demás.
    /// Por id exacto, o por nombre (sin importar mayúsculas). null si no está.
    /// </summary>
    public static T? FindSource<T>(IEnumerable<(string Scene, bool IsProgram, T Item, string Id, string Name)> all, string source, string? scene) where T : class
    {
        var list = all.ToList();
        if (!string.IsNullOrWhiteSpace(scene))
        {
            var inScene = list.Where(x => x.Scene == scene).ToList();
            if (inScene.Count == 0) inScene = list.Where(x => string.Equals(x.Scene, scene.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
            list = inScene;
        }
        var ordered = list.OrderByDescending(x => x.IsProgram).ToList();
        return ordered.FirstOrDefault(x => x.Id == source).Item
            ?? ordered.FirstOrDefault(x => string.Equals(x.Name, source.Trim(), StringComparison.CurrentCultureIgnoreCase)).Item;
    }

    /// <summary>Volumen de un deslizador (posición 0..1, volumen = posición³) en dB; null = −∞.</summary>
    public static double? FaderToDb(double fader) => fader <= 0.0001 ? null : 60 * Math.Log10(fader);

    /// <summary>
    /// Sube o baja el deslizador <paramref name="stepDb"/> dB. Desde −∞ sube a −40 dB; por debajo de −60 dB queda en −∞.
    /// </summary>
    public static double StepFader(double fader, double stepDb)
    {
        fader = Math.Clamp(fader, 0, 1);
        double db = FaderToDb(fader) ?? double.NegativeInfinity;
        double next = double.IsNegativeInfinity(db) ? (stepDb > 0 ? -40 : double.NegativeInfinity) : db + stepDb;
        if (next < -60) return 0;
        return Math.Clamp(Math.Pow(10, next / 60), 0, 1);
    }

}

/// <summary>Estados de la transmisión como los ve el cliente.</summary>
public static class LiveStates
{
    public const string Idle = "inactivo", Connecting = "conectando", Live = "en_vivo", Reconnecting = "reconectando", Stopping = "terminando";
}

/// <summary>Un comando ya leído y revisado.</summary>
public sealed class ControlRequest
{
    public string Command { get; }
    public JsonNode? Id { get; }
    readonly JsonObject _args;

    public ControlRequest(string command, JsonNode? id, JsonObject args) { Command = command; Id = id; _args = args; }

    public string? GetString(string name) => _args[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public double? GetDouble(string name)
    {
        if (_args[name] is not JsonValue v) return null;
        if (v.GetValueKind() != JsonValueKind.Number) return null;
        return v.TryGetValue<double>(out var d) ? d : null;
    }
}

/// <summary>Respuesta a un comando.</summary>
public sealed class ControlReply
{
    public bool Ok { get; private init; }
    public string? Error { get; private init; }
    public string? Message { get; private init; }
    public JsonNode? Id { get; set; }
    public JsonObject? Data { get; init; }

    public static ControlReply Success(JsonNode? id, JsonObject? data = null) => new() { Ok = true, Id = id?.DeepClone(), Data = data };
    public static ControlReply Fail(JsonNode? id, string error, string message, JsonObject? data = null) =>
        new() { Ok = false, Id = id?.DeepClone(), Error = error, Message = message, Data = data };

    public string ToJson()
    {
        var o = new JsonObject { ["tipo"] = "respuesta", ["id"] = Id?.DeepClone(), ["ok"] = Ok };
        if (!Ok) { o["error"] = Error; o["mensaje"] = Message; }
        if (Data != null) foreach (var (k, v) in Data) o[k] = v?.DeepClone();
        return o.ToJsonString();
    }
}

/// <summary>Lo que se le cuenta al cliente (se manda entero cada vez que cambia algo; es pequeño).</summary>
public sealed record ControlState(
    bool Ready, string Live, bool Recording, bool RecordButton, bool Clips, int ClipsSaved,
    string? Scene, IReadOnlyList<string> Scenes, IReadOnlyList<ControlChannel> Channels,
    int Kbps, int Dropped, double DroppedPct, int Markers = 0, string? LastMarker = null)
{
    public bool Paused { get; init; }
    public bool CanPause { get; init; }
    public bool ClipsEnabled { get; init; }
    public IReadOnlyList<ControlSource>? Sources { get; init; }
    public IReadOnlyList<ControlLut>? Luts { get; init; }
    public IReadOnlyList<ControlDestination>? Destinations { get; init; }
    /// <summary>El anuncio está en pantalla ahora.</summary>
    public bool AdShowing { get; init; }
    /// <summary>Cuál (null si no hay o si es una prueba sin guardar).</summary>
    public string? AdId { get; init; }
    public IReadOnlyList<ControlAd>? Ads { get; init; }
}

/// <summary>Un anuncio guardado, para escogerlo en la tecla «Anuncio».</summary>
public sealed record ControlAd(string Id, string Name, string Style);

/// <summary>Una fuente de una escena, para el botón «Fuente» (visible) y «LUT» (visual = tiene imagen).</summary>
public sealed record ControlSource(string Id, string Name, string Scene, bool Visible, bool Visual, string? Lut);

/// <summary>Un LUT que se puede escoger desde la botonera (los incluidos y los favoritos de la galería).</summary>
public sealed record ControlLut(string Id, string Name);

/// <summary>Un destino con su switch: la plataforma (id) o «vertical».</summary>
public sealed record ControlDestination(string Id, string Name, bool On)
{
    public const string Vertical = "vertical";
}

public sealed record ControlChannel(string Id, string Name, double? Db, bool Muted, bool IsMic);
