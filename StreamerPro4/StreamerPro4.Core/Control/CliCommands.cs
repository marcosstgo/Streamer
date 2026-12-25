using System.Text.Json.Nodes;

namespace StreamerPro4.Core.Control;

/// <summary>
/// El comando <c>sp4</c> (StreamerPro4.Cli): convierte lo que se escribe en la terminal en un comando del control
/// local (docs/stream-deck.md). Sin red ni disco aquí, para poder probarlo. Las palabras son en español y cortas, para
/// que se puedan poner en AutoHotkey, Streamer.bot, los botones del ratón o el Programador de tareas.
/// </summary>
public static class CliCommands
{
    /// <summary>Lo que se va a hacer: un comando para SP4, la ayuda, o un error de uso (con el texto para la persona).</summary>
    public sealed record Parsed(JsonObject? Request, CliOptions Options, string? Help = null, string? UsageError = null);

    public sealed record CliOptions(int? Port, string? Token, bool Json, bool Quiet);

    public const string HelpText =
"""
sp4: controla Streamer Pro 4 desde la terminal, scripts, AutoHotkey, Streamer.bot o lo que pueda abrir un programa.
Necesita Streamer Pro 4 abierto con Ajustes → Stream Deck y botoneras → «Control local» prendido.

  sp4 estado                      cómo está todo (en vivo, grabando, escena, micrófono…)
  sp4 marcador                    marca el momento (en vivo o grabando)
  sp4 clip                        guarda un clip (con «Clips con tecla» prendido)
  sp4 escena <nombre>             cambia de escena
  sp4 mic [silenciar|activar]     el micrófono (sin nada: alterna). --canal <nombre> para otro canal
  sp4 volumen <canal> <dB>        sube o baja un canal, p. ej.  sp4 volumen Juego -3
  sp4 grabar [iniciar|parar]      el botón GRABAR (sin nada: alterna)
  sp4 pausa                       pausa o sigue la grabación
  sp4 clips [prender|apagar]      «Clips con tecla» (sin nada: alterna)
  sp4 fuente <nombre> [mostrar|ocultar]   el ojo de una fuente (sin nada: alterna). --escena <nombre>
  sp4 lut <fuente> <lut>          pone un LUT de la lista del estado ("" lo quita)
  sp4 captura                     PNG del lienzo en la carpeta de grabaciones
  sp4 vivo                        SALIR EN VIVO (con las mismas revisiones del botón)
  sp4 terminar                    TERMINAR, con dos toques como el botón: la primera vez pregunta y solo
                                  otro «sp4 terminar» en los 5 s siguientes termina
  sp4 enviar '<json>'             un comando del protocolo tal cual, p. ej.  sp4 enviar '{"comando":"estado"}'

Opciones: --puerto <n> (si no, el de Ajustes), --token <t> o la variable SP4_TOKEN (si no, lo lee de Ajustes en esta
PC; casi nunca hace falta, y con --token cualquier programa de la PC lo ve en la lista de procesos), --json (la respuesta completa), --silencio (sin texto; solo el código de salida).
Código de salida: 0 bien · 1 Streamer Pro dijo que no · 2 se escribió mal · 3 no conecta · 4 token malo.
Guía para hacer tus propios controles: https://github.com/marcosstgo/Streamer/blob/streamer-pro-4/StreamerPro4/docs/hacer-controles.md
""";

    public static Parsed Parse(IReadOnlyList<string> args)
    {
        int? port = null; string? token = null; bool json = false, quiet = false;
        string? channel = null, scene = null;
        var words = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Count ? args[++i] : null;
            switch (a)
            {
                case "--puerto" or "--port":
                    if (!int.TryParse(Next(), out int p) || p < ControlProtocol.MinPort || p > ControlProtocol.MaxPort)
                        return Bad($"--puerto lleva un número de {ControlProtocol.MinPort} a {ControlProtocol.MaxPort}.");
                    port = p; break;
                case "--token": token = Next(); if (string.IsNullOrEmpty(token)) return Bad("--token lleva el token."); break;
                case "--json": json = true; break;
                case "--silencio" or "--quiet": quiet = true; break;
                case "--canal": channel = Next(); if (string.IsNullOrEmpty(channel)) return Bad("--canal lleva el nombre del canal."); break;
                case "--escena": scene = Next(); if (string.IsNullOrEmpty(scene)) return Bad("--escena lleva el nombre de la escena."); break;
                case "-h" or "--help" or "--ayuda" or "ayuda" or "help" or "/?":
                    return new Parsed(null, new CliOptions(port, token, json, quiet), HelpText);
                default:
                    if (a.StartsWith("--", StringComparison.Ordinal)) return Bad($"No conozco la opción {a}. Mira: sp4 ayuda");
                    words.Add(a); break;
            }
        }
        var opts = new CliOptions(port, token, json, quiet);
        if (words.Count == 0) return new Parsed(null, opts, HelpText);

        string verb = words[0].ToLowerInvariant();
        string? Arg(int n) => n < words.Count ? words[n] : null;
        JsonObject Cmd(string c) => new() { ["comando"] = c };
        Parsed Ok(JsonObject r) => new(r, opts);
        Parsed Bad(string msg) => new(null, new CliOptions(port, token, json, quiet), UsageError: msg);
        // Lo que sobra al final (p. ej. «sp4 clip ahora») es un error: mejor decirlo que hacer otra cosa.
        Parsed? Extra(int expected) => words.Count > expected ? Bad($"Sobra «{words[expected]}». Mira: sp4 ayuda") : null;

        switch (verb)
        {
            case "estado" or "status": return Extra(1) ?? Ok(Cmd(ControlProtocol.Commands.State));
            case "marcador" or "marca" or "marker": return Extra(1) ?? Ok(Cmd(ControlProtocol.Commands.Marker));
            case "clip": return Extra(1) ?? Ok(Cmd(ControlProtocol.Commands.Clip));
            case "captura" or "screenshot": return Extra(1) ?? Ok(Cmd("captura"));
            case "pausa" or "pausar": return Extra(1) ?? Ok(Cmd("grabar.pausa"));
            case "vivo" or "live": return Extra(1) ?? Ok(Cmd(ControlProtocol.Commands.LiveStart));
            // Dos toques (los exige SP4): el programa guarda el código del primero (StopConfirmFile).
            case "terminar" or "stop": return Extra(1) ?? Ok(Cmd(ControlProtocol.Commands.LiveStop));
            case "escena" or "scene":
                if (Arg(1) is not { Length: > 0 } sc) return Bad("Falta el nombre de la escena:  sp4 escena Juego");
                // Un nombre con espacios puede venir sin comillas: «sp4 escena Solo cámara».
                var o = Cmd(ControlProtocol.Commands.Scene); o["escena"] = string.Join(' ', words.Skip(1)); return Ok(o);
            case "mic":
            {
                string c = (Arg(1)?.ToLowerInvariant()) switch
                {
                    null => ControlProtocol.Commands.MicToggle,
                    "silenciar" or "mute" or "apagar" => ControlProtocol.Commands.MicMute,
                    "activar" or "unmute" or "prender" => ControlProtocol.Commands.MicUnmute,
                    "alternar" or "toggle" => ControlProtocol.Commands.MicToggle,
                    _ => "",
                };
                if (c == "") return Bad($"«{Arg(1)}» no es silenciar, activar ni alternar.");
                if (Extra(2) is { } e) return e;
                var m = Cmd(c); if (channel != null) m["canal"] = channel; return Ok(m);
            }
            case "volumen" or "volume":
            {
                if (Arg(1) is not { Length: > 0 } ch || Arg(2) is not { } st) return Bad("Escribe el canal y cuántos dB:  sp4 volumen Juego -3");
                if (!double.TryParse(st.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double db)
                    || db == 0 || Math.Abs(db) > ControlProtocol.MaxStepDb)
                    return Bad($"Los dB van de -{ControlProtocol.MaxStepDb} a {ControlProtocol.MaxStepDb}, sin 0 (p. ej. 3 o -3).");
                if (Extra(3) is { } e) return e;
                var v = Cmd(ControlProtocol.Commands.Volume); v["canal"] = ch; v["paso_db"] = db; return Ok(v);
            }
            case "grabar" or "record":
            {
                string c = (Arg(1)?.ToLowerInvariant()) switch
                {
                    null or "alternar" => ControlProtocol.Commands.RecordToggle,
                    "iniciar" or "empezar" or "start" => ControlProtocol.Commands.RecordStart,
                    "parar" or "stop" => ControlProtocol.Commands.RecordStop,
                    _ => "",
                };
                if (c == "") return Bad($"«{Arg(1)}» no es iniciar, parar ni alternar.");
                return Extra(2) ?? Ok(Cmd(c));
            }
            case "clips":
            {
                string c = (Arg(1)?.ToLowerInvariant()) switch
                {
                    null or "alternar" => "clips.alternar",
                    "prender" or "on" => "clips.prender",
                    "apagar" or "off" => "clips.apagar",
                    _ => "",
                };
                if (c == "") return Bad($"«{Arg(1)}» no es prender, apagar ni alternar.");
                return Extra(2) ?? Ok(Cmd(c));
            }
            case "fuente" or "source":
            {
                if (Arg(1) is not { Length: > 0 }) return Bad("Falta el nombre de la fuente:  sp4 fuente Cámara ocultar");
                // La última palabra puede ser la acción; lo demás es el nombre (puede tener espacios).
                string last = words[^1].ToLowerInvariant();
                string? c = last switch { "mostrar" or "show" => "fuente.mostrar", "ocultar" or "hide" => "fuente.ocultar", "alternar" or "toggle" => "fuente.alternar", _ => null };
                var nameWords = c != null ? words.Skip(1).Take(words.Count - 2) : words.Skip(1);
                string name = string.Join(' ', nameWords);
                if (name.Length == 0) return Bad("Falta el nombre de la fuente:  sp4 fuente Cámara ocultar");
                var f = Cmd(c ?? "fuente.alternar"); f["fuente"] = name; if (scene != null) f["escena"] = scene; return Ok(f);
            }
            case "lut":
            {
                if (Arg(1) is not { Length: > 0 } src || Arg(2) is not { } lut) return Bad("Escribe la fuente y el LUT:  sp4 lut Juego incluido:calido   (\"\" lo quita)");
                if (Extra(3) is { } e) return e;
                var l = Cmd("lut"); l["fuente"] = src; l["lut"] = lut; if (scene != null) l["escena"] = scene; return Ok(l);
            }
            case "enviar" or "send":
            {
                if (Arg(1) is not { } raw || words.Count > 2) return Bad("Pon el JSON entre comillas simples:  sp4 enviar '{\"comando\":\"estado\"}'");
                try
                {
                    if (JsonNode.Parse(raw) is JsonObject r && r["comando"] is JsonValue) { r.Remove("id"); return Ok(r); }
                }
                catch (System.Text.Json.JsonException) { }
                return Bad("Eso no es un objeto JSON con \"comando\".");
            }
            default: return Bad($"No conozco «{words[0]}». Mira: sp4 ayuda");
        }
    }

    /// <summary>Una línea corta para la persona con la respuesta de SP4 (lo que importa de cada comando).</summary>
    public static string Describe(JsonObject request, JsonObject reply)
    {
        string cmd = request["comando"]?.GetValue<string>() ?? "";
        if (reply["ok"]?.GetValue<bool>() != true)
        {
            string err = reply["error"]?.ToString() ?? "error";
            string msg = reply["mensaje"]?.ToString() ?? "";
            string list = reply["escenas"] is JsonArray esc ? " Escenas: " + string.Join(", ", esc.Select(x => x?.ToString())) : "";
            return $"No: {(msg.Length > 0 ? msg : err)}{list}";
        }
        bool already = reply["ya"]?.GetValue<bool>() == true;
        string s = cmd switch
        {
            "estado" => DescribeState(reply["estado"] as JsonObject),
            "marcador" => reply["marcador"] is { } n ? $"Marcador {n}" + (reply["hora"] is { } h ? $" · {h}" : "") : "Marcador puesto",
            "escena" => $"Escena: {reply["escena"] ?? request["escena"]}",
            "captura" => reply["archivos"] is JsonArray fa ? "Captura: " + string.Join(" · ", fa.Select(x => x?["archivo"]?.ToString())) : "Captura lista",
            _ => "Listo",
        };
        return already ? s + " (ya estaba así)" : s;
    }

    static string DescribeState(JsonObject? st)
    {
        if (st == null) return "Listo";
        var parts = new List<string>
        {
            st["vivo"]?.ToString() switch { "en_vivo" => "EN VIVO", "conectando" => "conectando", "reconectando" => "reconectando", "terminando" => "terminando", _ => "sin transmitir" },
        };
        if (st["grabando"]?.GetValue<bool>() == true) parts.Add(st["pausado"]?.GetValue<bool>() == true ? "grabación en pausa" : "grabando");
        if (st["escena"] is { } e) parts.Add($"escena {e}");
        if (st["mic_silenciado"] is { } m) parts.Add(m.GetValue<bool>() ? "mic silenciado" : "mic abierto");
        if (st["en_vivo"]?.GetValue<bool>() == true && st["kbps"] is { } k) parts.Add($"{k} kbps, {st["perdidos"] ?? 0} perdidos");
        return string.Join(" · ", parts);
    }
}
