using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using StreamerPro4.Core.Control;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Protocolo del control local (Stream Deck): lectura de comandos, respuestas y estado.</summary>
public class ControlProtocolTests
{
    static ControlRequest? P(string json, out ControlReply? err) => ControlProtocol.Parse(json, out err);

    [Theory]
    [InlineData("{")]
    [InlineData("no es json")]
    [InlineData("[1,2]")]
    [InlineData("\"texto\"")]
    [InlineData("")]
    public void Broken_json_is_rejected_with_json_error(string text)
    {
        Assert.Null(P(text, out var err));
        Assert.Equal(ControlProtocol.Errors.Json, err!.Error);
        Assert.False(err.Ok);
        var o = JsonNode.Parse(err.ToJson())!.AsObject();
        Assert.Equal("respuesta", (string?)o["tipo"]);
        Assert.False((bool)o["ok"]!);
    }

    [Fact]
    public void Too_deep_json_is_rejected()
    {
        string deep = "{\"comando\":\"estado\",\"x\":" + new string('[', 40) + new string(']', 40) + "}";
        Assert.Null(P(deep, out var err));
        Assert.Equal(ControlProtocol.Errors.Json, err!.Error);
    }

    [Fact]
    public void Unknown_command_is_rejected_and_keeps_the_id()
    {
        Assert.Null(P("{\"id\":42,\"comando\":\"borrar.todo\"}", out var err));
        Assert.Equal(ControlProtocol.Errors.Unknown, err!.Error);
        Assert.Equal(42, (int)JsonNode.Parse(err.ToJson())!["id"]!);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"comando\":5}")]
    [InlineData("{\"comando\":\"\"}")]
    [InlineData("{\"id\":{\"a\":1},\"comando\":\"estado\"}")]
    public void Missing_or_bad_fields_are_param_errors(string text)
    {
        Assert.Null(P(text, out var err));
        Assert.Equal(ControlProtocol.Errors.Param, err!.Error);
    }

    [Fact]
    public void Commands_are_case_sensitive()
    {
        Assert.Null(P("{\"comando\":\"ESTADO\"}", out var err));
        Assert.Equal(ControlProtocol.Errors.Unknown, err!.Error);
    }

    [Theory]
    [InlineData("{\"comando\":\"escena\"}")]
    [InlineData("{\"comando\":\"escena\",\"escena\":\"  \"}")]
    [InlineData("{\"comando\":\"escena\",\"escena\":3}")]
    [InlineData("{\"comando\":\"volumen\",\"paso_db\":2}")]
    [InlineData("{\"comando\":\"volumen\",\"canal\":\"mic\"}")]
    [InlineData("{\"comando\":\"volumen\",\"canal\":\"mic\",\"paso_db\":\"2\"}")]
    [InlineData("{\"comando\":\"volumen\",\"canal\":\"mic\",\"paso_db\":0}")]
    [InlineData("{\"comando\":\"volumen\",\"canal\":\"mic\",\"paso_db\":50}")]
    [InlineData("{\"comando\":\"mic.alternar\",\"canal\":1}")]
    [InlineData("{\"comando\":\"vivo.terminar\",\"confirmacion\":123}")]
    public void Command_parameters_are_checked(string text)
    {
        Assert.Null(P(text, out var err));
        Assert.Equal(ControlProtocol.Errors.Param, err!.Error);
    }

    [Fact]
    public void Valid_commands_parse()
    {
        foreach (var c in ControlProtocol.Commands.All)
        {
            string extra = c switch
            {
                ControlProtocol.Commands.Scene => ",\"escena\":\"Juego\"",
                ControlProtocol.Commands.Volume => ",\"canal\":\"Micrófono\",\"paso_db\":-2.5",
                ControlProtocol.Commands.SourceShow or ControlProtocol.Commands.SourceHide or ControlProtocol.Commands.SourceToggle => ",\"fuente\":\"Cámara\"",
                ControlProtocol.Commands.Lut => ",\"fuente\":\"Cámara\",\"lut\":\"\"",
                ControlProtocol.Commands.DestinationOn or ControlProtocol.Commands.DestinationOff or ControlProtocol.Commands.DestinationToggle => ",\"destino\":\"twitch\"",
                _ => "",
            };
            var r = P($"{{\"id\":\"a1\",\"comando\":\"{c}\"{extra}}}", out var err);
            Assert.Null(err);
            Assert.Equal(c == ControlProtocol.Commands.MarkerAlias ? ControlProtocol.Commands.Marker : c, r!.Command);
            Assert.Equal("a1", (string?)r.Id);
        }
        var v = P("{\"comando\":\"volumen\",\"canal\":\"Micrófono\",\"paso_db\":-2.5}", out _)!;
        Assert.Equal(-2.5, v.GetDouble("paso_db"));
        Assert.Equal("Micrófono", v.GetString("canal"));
        Assert.Null(v.Id);
    }

    [Fact]
    public void Reply_json_has_the_documented_shape()
    {
        var ok = JsonNode.Parse(ControlReply.Success(JsonValue.Create(3), new JsonObject { ["escena"] = "Juego" }).ToJson())!.AsObject();
        Assert.Equal("respuesta", (string?)ok["tipo"]);
        Assert.Equal(3, (int)ok["id"]!);
        Assert.True((bool)ok["ok"]!);
        Assert.Equal("Juego", (string?)ok["escena"]);
        Assert.False(ok.ContainsKey("error"));

        var bad = JsonNode.Parse(ControlReply.Fail(null, ControlProtocol.Errors.Confirm, "¿Seguro?", new JsonObject { ["confirmacion"] = "abc" }).ToJson())!.AsObject();
        Assert.False((bool)bad["ok"]!);
        Assert.Equal("confirmar", (string?)bad["error"]);
        Assert.Equal("¿Seguro?", (string?)bad["mensaje"]);
        Assert.Equal("abc", (string?)bad["confirmacion"]);
    }

    [Fact]
    public void State_json_has_every_field()
    {
        var s = new ControlState(true, LiveStates.Live, true, true, false, 2, "Juego", new[] { "Principal", "Juego" },
            new[] { new ControlChannel("a", "Escritorio", -6.04, false, false), new ControlChannel("m", "Micrófono", null, true, true) },
            5980, 3, 0.123);
        var o = JsonNode.Parse(ControlProtocol.StateJson(s))!.AsObject();
        Assert.Equal("estado", (string?)o["tipo"]);
        Assert.True((bool)o["en_vivo"]!);
        Assert.Equal("en_vivo", (string?)o["vivo"]);
        Assert.True((bool)o["grabando"]!);
        Assert.Equal("Juego", (string?)o["escena"]);
        Assert.Equal(2, o["escenas"]!.AsArray().Count);
        Assert.True((bool)o["mic_silenciado"]!);
        Assert.Equal(5980, (int)o["kbps"]!);
        Assert.Equal(3, (int)o["perdidos"]!);
        Assert.Equal(0.1, (double)o["perdidos_pct"]!);
        Assert.Equal(-6.0, (double)o["canales"]![0]!["db"]!);
        Assert.Null(o["canales"]![1]!["db"]);
        Assert.Equal(2, (int)o["clips_guardados"]!);
    }

    [Fact]
    public void State_without_mic_says_null()
    {
        var s = new ControlState(true, LiveStates.Idle, false, false, false, 0, null, Array.Empty<string>(), Array.Empty<ControlChannel>(), 0, 0, 0);
        var o = JsonNode.Parse(ControlProtocol.StateJson(s))!.AsObject();
        Assert.True(o.ContainsKey("mic_silenciado"));
        Assert.Null(o["mic_silenciado"]);
        Assert.False((bool)o["en_vivo"]!);
    }

    [Fact]
    public void Replay_y_destinos()
    {
        foreach (var c in new[] { "replay.prender", "replay.apagar", "replay.alternar" })
            Assert.NotNull(ControlProtocol.Parse($"{{\"comando\":\"{c}\"}}", out _));
        foreach (var c in new[] { "destino.prender", "destino.apagar", "destino.alternar" })
        {
            Assert.Null(ControlProtocol.Parse($"{{\"comando\":\"{c}\"}}", out var e));
            Assert.Equal("parametro", e!.Error);
            Assert.Equal("twitch", ControlProtocol.Parse($"{{\"comando\":\"{c}\",\"destino\":\"twitch\"}}", out _)!.GetString("destino"));
        }
        var s = new ControlState(true, LiveStates.Idle, false, false, false, 0, null, Array.Empty<string>(), Array.Empty<ControlChannel>(), 0, 0, 0)
        { Destinations = new[] { new ControlDestination("twitch", "Twitch", true), new ControlDestination("vertical", "Vertical", false) } };
        var d = JsonNode.Parse(ControlProtocol.StateJson(s))!["destinos"]!.AsArray();
        Assert.Equal(2, d.Count);
        Assert.Equal("twitch", (string?)d[0]!["id"]);
        Assert.True((bool)d[0]!["prendido"]!);
        Assert.False((bool)d[1]!["prendido"]!);
    }

    [Fact]
    public void Volume_steps_in_db()
    {
        double f = Math.Pow(10, -10.0 / 60); // −10 dB
        Assert.Equal(-8.0, ControlProtocol.FaderToDb(ControlProtocol.StepFader(f, 2))!.Value, 6);
        Assert.Equal(-12.0, ControlProtocol.FaderToDb(ControlProtocol.StepFader(f, -2))!.Value, 6);
        Assert.Equal(1.0, ControlProtocol.StepFader(1.0, 5)); // tope en 0 dB
        Assert.Equal(-40.0, ControlProtocol.FaderToDb(ControlProtocol.StepFader(0, 2))!.Value, 6); // desde −∞ sube a −40
        Assert.Equal(0, ControlProtocol.StepFader(0, -2));
        Assert.Equal(0, ControlProtocol.StepFader(Math.Pow(10, -59.0 / 60), -2)); // por debajo de −60 queda en −∞
        Assert.Null(ControlProtocol.FaderToDb(0));
    }
}

/// <summary>Seguridad del control local: token, Origin, Host y la confirmación de TERMINAR.</summary>
public class ControlAuthTests
{
    const int Port = 4466;
    static readonly string Token = ControlAuth.NewToken();

    static Dictionary<string, string> Headers(string? token = null, string? origin = null, string host = "127.0.0.1:4466")
    {
        var h = new Dictionary<string, string>
        {
            ["host"] = host, ["upgrade"] = "websocket", ["connection"] = "Upgrade", ["sec-websocket-version"] = "13",
            ["sec-websocket-key"] = Convert.ToBase64String(new byte[16]),
        };
        if (token != null) h["authorization"] = "Bearer " + token;
        if (origin != null) h["origin"] = origin;
        return h;
    }

    [Fact]
    public void New_tokens_are_long_random_and_url_safe()
    {
        var a = ControlAuth.NewToken();
        var b = ControlAuth.NewToken();
        Assert.NotEqual(a, b);
        Assert.Equal(32, a.Length);
        Assert.True(ControlAuth.IsUsableToken(a));
        Assert.DoesNotContain('+', a); Assert.DoesNotContain('/', a); Assert.DoesNotContain('=', a);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("corto")]
    [InlineData("con espacios con espacios con espacios")]
    public void Weak_tokens_are_not_usable(string? t) => Assert.False(ControlAuth.IsUsableToken(t));

    [Fact]
    public void Good_request_passes() => Assert.Null(ControlAuth.Check("GET", "/", Headers(Token), Port, Token));

    [Fact]
    public void Missing_token_is_401() => Assert.Equal(401, ControlAuth.Check("GET", "/", Headers(), Port, Token)!.Value.Status);

    [Theory]
    [InlineData("x")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Wrong_token_is_401(string t) => Assert.Equal(401, ControlAuth.Check("GET", "/", Headers(t), Port, Token)!.Value.Status);

    [Fact]
    public void Token_with_one_char_changed_is_401()
    {
        string bad = (Token[0] == 'A' ? 'B' : 'A') + Token[1..];
        Assert.Equal(401, ControlAuth.Check("GET", "/", Headers(bad), Port, Token)!.Value.Status);
    }

    [Theory]
    [InlineData("https://ejemplo.com")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("http://127.0.0.1:4466")]
    public void Any_origin_is_403_even_with_the_right_token(string origin) =>
        Assert.Equal(403, ControlAuth.Check("GET", "/", Headers(Token, origin), Port, Token)!.Value.Status);

    [Theory]
    [InlineData("evil.example:4466")]
    [InlineData("192.168.1.5:4466")]
    [InlineData("127.0.0.1:9999")]
    public void Foreign_host_is_403(string host) =>
        Assert.Equal(403, ControlAuth.Check("GET", "/", Headers(Token, host: host), Port, Token)!.Value.Status);

    [Fact]
    public void Localhost_host_is_fine() => Assert.Null(ControlAuth.Check("GET", "/", Headers(Token, host: "localhost:4466"), Port, Token));

    [Fact]
    public void Not_a_websocket_request_is_rejected()
    {
        var h = Headers(Token); h.Remove("upgrade");
        Assert.Equal(426, ControlAuth.Check("GET", "/", h, Port, Token)!.Value.Status);
        Assert.Equal(405, ControlAuth.Check("POST", "/", Headers(Token), Port, Token)!.Value.Status);
        Assert.Equal(404, ControlAuth.Check("GET", "/otra", Headers(Token), Port, Token)!.Value.Status);
        var k = Headers(Token); k["sec-websocket-key"] = "no-es-base64";
        Assert.Equal(400, ControlAuth.Check("GET", "/", k, Port, Token)!.Value.Status);
    }

    [Fact]
    public void Repeated_headers_are_joined_so_a_second_origin_cannot_hide()
    {
        var r = ControlServer.ParseRequest("GET / HTTP/1.1\r\nHost: 127.0.0.1:4466\r\nOrigin: a\r\norigin: b")!.Value;
        Assert.Equal("a,b", r.Headers["origin"]);
        Assert.Null(ControlServer.ParseRequest("GET /\r\nHost: x"));
        Assert.Null(ControlServer.ParseRequest("GET / HTTP/1.1\r\nsin dos puntos"));
    }

    [Fact]
    public void Accept_key_matches_rfc6455_example() =>
        Assert.Equal("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", ControlAuth.AcceptKey("dGhlIHNhbXBsZSBub25jZQ=="));

    [Fact]
    public void Stop_confirmation_is_single_use_and_expires()
    {
        var gate = new ConfirmGate();
        var t0 = new DateTime(2026, 12, 20, 20, 0, 0);
        Assert.False(gate.TryConsume(null, t0));
        string code = gate.Issue(t0);
        Assert.False(gate.TryConsume("otro", t0));
        Assert.True(gate.TryConsume(code, t0.AddSeconds(4)));
        Assert.False(gate.TryConsume(code, t0.AddSeconds(4))); // ya se usó

        string late = gate.Issue(t0);
        Assert.False(gate.TryConsume(late, t0 + ConfirmGate.Window + TimeSpan.FromMilliseconds(1)));

        string first = gate.Issue(t0);
        string second = gate.Issue(t0.AddSeconds(1));
        Assert.False(gate.TryConsume(first, t0.AddSeconds(1))); // solo vale el último
        Assert.True(gate.TryConsume(second, t0.AddSeconds(1)));
    }

    [Fact]
    public void Stop_confirmation_belongs_to_the_broadcast_it_was_asked_for()
    {
        var gate = new ConfirmGate();
        var t0 = new DateTime(2026, 12, 20, 20, 0, 0);
        // Pidió terminar la transmisión 1; esa terminó y empezó la 3 (cada inicio y cada fin cambia el número).
        string code = gate.Issue(t0, scope: 1);
        Assert.False(gate.TryConsume(code, t0.AddSeconds(2), scope: 3));
        Assert.False(gate.TryConsume(code, t0.AddSeconds(2), scope: 1)); // y quedó anulado: no revive

        string again = gate.Issue(t0, scope: 3);
        Assert.True(gate.TryConsume(again, t0.AddSeconds(2), scope: 3));
    }
}

/// <summary>El servidor de verdad en 127.0.0.1 con un cliente WebSocket (sin la app).</summary>
public class ControlServerTests
{
    sealed class FakeHandler : IControlHandler
    {
        public List<string> Seen { get; } = new();
        public string AppVersion => "4.0.0-prueba";
        public Task<ControlReply> HandleAsync(ControlRequest request, CancellationToken ct)
        {
            lock (Seen) Seen.Add(request.Command);
            if (request.Command == "escena") return Task.FromResult(ControlReply.Success(request.Id, new JsonObject { ["escena"] = request.GetString("escena") }));
            if (request.Command == "clip") throw new InvalidOperationException("falla adentro");
            return Task.FromResult(ControlReply.Success(request.Id));
        }
    }

    static async Task<(ControlServer Server, FakeHandler Handler, string Token)> StartAsync()
    {
        var h = new FakeHandler();
        string token = ControlAuth.NewToken();
        var s = new ControlServer(0, token, h);
        s.Start();
        await Task.Yield();
        return (s, h, token);
    }

    static async Task<ClientWebSocket> ConnectAsync(int port, string? token, string? origin = null)
    {
        var ws = new ClientWebSocket();
        ws.Options.CollectHttpResponseDetails = true;
        if (token != null) ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
        if (origin != null) ws.Options.SetRequestHeader("Origin", origin);
        using var t = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), t.Token);
        return ws;
    }

    static async Task<JsonObject> ReadAsync(ClientWebSocket ws)
    {
        var buf = new byte[64 * 1024];
        using var t = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int len = 0;
        WebSocketReceiveResult r;
        do { r = await ws.ReceiveAsync(new ArraySegment<byte>(buf, len, buf.Length - len), t.Token); len += r.Count; } while (!r.EndOfMessage);
        Assert.Equal(WebSocketMessageType.Text, r.MessageType);
        return JsonNode.Parse(Encoding.UTF8.GetString(buf, 0, len))!.AsObject();
    }

    static Task SendAsync(ClientWebSocket ws, string text) =>
        ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Lee hasta encontrar una respuesta (se salta los «estado» que lleguen en medio).</summary>
    static async Task<JsonObject> ReplyAsync(ClientWebSocket ws)
    {
        while (true) { var m = await ReadAsync(ws); if ((string?)m["tipo"] == "respuesta") return m; }
    }

    [Fact]
    public async Task Listens_only_on_loopback()
    {
        var (s, _, _) = await StartAsync();
        await using var _s = s;
        // La dirección de la red de esta máquina (si tiene una) no conecta.
        var lan = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan != null)
        {
            using var tcp = new TcpClient();
            await Assert.ThrowsAnyAsync<SocketException>(() => tcp.ConnectAsync(lan, s.Port));
        }
    }

    [Fact]
    public async Task No_token_wrong_token_and_origin_are_refused()
    {
        var (s, h, token) = await StartAsync();
        await using var _s = s;
        foreach (var (tok, origin, status) in new (string?, string?, int)[]
        {
            (null, null, 401), (ControlAuth.NewToken(), null, 401), (token, "https://pagina-mala.example", 403), (token, "null", 403),
        })
        {
            var ws = new ClientWebSocket();
            ws.Options.CollectHttpResponseDetails = true;
            if (tok != null) ws.Options.SetRequestHeader("Authorization", "Bearer " + tok);
            if (origin != null) ws.Options.SetRequestHeader("Origin", origin);
            await Assert.ThrowsAsync<WebSocketException>(() => ws.ConnectAsync(new Uri($"ws://127.0.0.1:{s.Port}/"), CancellationToken.None));
            Assert.Equal((HttpStatusCode)status, ws.HttpStatusCode);
        }
        Assert.Equal(4, s.Rejected);
        Assert.Equal(0, s.ClientCount);
        Assert.Empty(h.Seen);
    }

    [Fact]
    public async Task Hello_then_state_then_commands()
    {
        var (s, h, token) = await StartAsync();
        await using var _s = s;
        s.Publish("{\"tipo\":\"estado\",\"escena\":\"Principal\"}");
        using var ws = await ConnectAsync(s.Port, token);
        var hello = await ReadAsync(ws);
        Assert.Equal("hola", (string?)hello["tipo"]);
        Assert.Equal(ControlProtocol.Version, (int)hello["protocolo"]!);
        Assert.Equal("Principal", (string?)(await ReadAsync(ws))["escena"]); // el último estado al conectar

        await SendAsync(ws, "{");
        Assert.Equal("json", (string?)(await ReplyAsync(ws))["error"]);

        await SendAsync(ws, "{\"id\":1,\"comando\":\"formatear\"}");
        var unk = await ReplyAsync(ws);
        Assert.Equal("comando_desconocido", (string?)unk["error"]);
        Assert.Equal(1, (int)unk["id"]!);

        await SendAsync(ws, "{\"id\":\"e\",\"comando\":\"escena\",\"escena\":\"Juego\"}");
        var ok = await ReplyAsync(ws);
        Assert.True((bool)ok["ok"]!);
        Assert.Equal("e", (string?)ok["id"]);
        Assert.Equal("Juego", (string?)ok["escena"]);

        // Una excepción dentro de la app vuelve como error, sin tumbar la conexión.
        await SendAsync(ws, "{\"id\":9,\"comando\":\"clip\"}");
        var boom = await ReplyAsync(ws);
        Assert.Equal("interno", (string?)boom["error"]);
        Assert.Equal(9, (int)boom["id"]!);
        Assert.Equal(WebSocketState.Open, ws.State);

        // Publicar: llega; repetir el mismo estado no manda nada nuevo.
        s.Publish("{\"tipo\":\"estado\",\"escena\":\"Juego\"}");
        s.Publish("{\"tipo\":\"estado\",\"escena\":\"Juego\"}");
        await SendAsync(ws, "{\"id\":2,\"comando\":\"estado\"}");
        var next = await ReadAsync(ws);
        Assert.Equal("Juego", (string?)next["escena"]);
        var after = await ReadAsync(ws);
        Assert.Equal("respuesta", (string?)after["tipo"]); // no hubo un segundo «estado» repetido
        Assert.Equal(new[] { "escena", "clip", "estado" }, h.Seen);
        Assert.Equal(1, s.ClientCount);
    }

    [Fact]
    public async Task Binary_and_huge_messages_close_the_connection()
    {
        var (s, _, token) = await StartAsync();
        await using var _s = s;
        using var ws = await ConnectAsync(s.Port, token);
        await ReadAsync(ws); // hola
        await ws.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, true, CancellationToken.None);
        var buf = new byte[1024];
        var r = await ws.ReceiveAsync(buf, new CancellationTokenSource(5000).Token);
        Assert.Equal(WebSocketMessageType.Close, r.MessageType);
        Assert.Equal(WebSocketCloseStatus.InvalidMessageType, r.CloseStatus);

        using var ws2 = await ConnectAsync(s.Port, token);
        await ReadAsync(ws2);
        await SendAsync(ws2, "{\"comando\":\"estado\",\"x\":\"" + new string('a', ControlProtocol.MaxMessageBytes + 10) + "\"}");
        var r2 = await ws2.ReceiveAsync(buf, new CancellationTokenSource(5000).Token);
        Assert.Equal(WebSocketMessageType.Close, r2.MessageType);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, r2.CloseStatus);
    }

    [Fact]
    public async Task Too_many_commands_per_second_get_limit_errors()
    {
        var (s, h, token) = await StartAsync();
        await using var _s = s;
        using var ws = await ConnectAsync(s.Port, token);
        await ReadAsync(ws);
        for (int i = 0; i < ControlServer.MaxCommandsPerSecond + 5; i++) await SendAsync(ws, $"{{\"id\":{i},\"comando\":\"estado\"}}");
        var limitedIds = new List<int>();
        for (int i = 0; i < ControlServer.MaxCommandsPerSecond + 5; i++)
        {
            var r = await ReplyAsync(ws);
            if ((string?)r["error"] == "limite") limitedIds.Add((int)r["id"]!); // el rechazo trae su id
        }
        Assert.Equal(5, limitedIds.Count);
        Assert.Equal(Enumerable.Range(ControlServer.MaxCommandsPerSecond, 5), limitedIds);
        Assert.Equal(ControlServer.MaxCommandsPerSecond, h.Seen.Count);
    }

    [Fact]
    public async Task A_client_that_never_reads_is_closed_not_silently_dropped()
    {
        var (s, _, token) = await StartAsync();
        await using var _s = s;
        using var ws = await ConnectAsync(s.Port, token);
        // No lee nada: estados grandes hasta llenar el socket y la cola de salida.
        string big = "{\"tipo\":\"estado\",\"x\":\"" + new string('x', 60_000) + "\",\"n\":";
        for (int i = 0; i < 2000 && s.ClientCount > 0; i++) { s.Publish(big + i + "}"); if (i % 50 == 0) await Task.Delay(10); }
        for (int i = 0; i < 100 && s.ClientCount > 0; i++) await Task.Delay(100);
        Assert.Equal(0, s.ClientCount);
    }

    [Fact]
    public async Task Silent_sockets_cannot_pile_up_before_the_handshake()
    {
        var (s, _, token) = await StartAsync();
        await using var _s = s;
        // Un proceso local abre sockets y no manda nada.
        var silent = new List<TcpClient>();
        for (int i = 0; i < ControlServer.MaxPendingHandshakes; i++)
        {
            var t = new TcpClient(); await t.ConnectAsync(IPAddress.Loopback, s.Port); silent.Add(t);
        }
        await Task.Delay(300);
        int before = s.Rejected;
        // El siguiente se cierra enseguida (mucho antes de los 5 s de espera del saludo).
        using var extra = new TcpClient();
        await extra.ConnectAsync(IPAddress.Loopback, s.Port);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int n;
        try { n = await extra.GetStream().ReadAsync(new byte[16]).AsTask().WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (IOException) { n = 0; }
        Assert.Equal(0, n);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"tardó {sw.ElapsedMilliseconds} ms");
        Assert.True(s.Rejected > before);
        // Sueltos esos, el plugin entra.
        foreach (var t in silent) t.Dispose();
        // El servidor los suelta cuando los lee cerrados; en una máquina cargada tarda más de 300 ms (pasó en GitHub).
        // Menos que los 5 s del saludo: si no los suelta al cerrarse, falla.
        ClientWebSocket? entered = null;
        for (var wait = System.Diagnostics.Stopwatch.StartNew(); entered == null;)
        {
            await Task.Delay(100);
            try { entered = await ConnectAsync(s.Port, token); }
            catch (WebSocketException) when (wait.ElapsedMilliseconds < 3500) { }
        }
        using var ws = entered;
        Assert.Equal(WebSocketState.Open, ws.State);
    }

    [Fact]
    public async Task Port_in_use_throws_and_stop_frees_it()
    {
        var (s, _, token) = await StartAsync();
        var other = new ControlServer(s.Port, token, new FakeHandler());
        Assert.ThrowsAny<SocketException>(() => other.Start());
        using var ws = await ConnectAsync(s.Port, token);
        await ReadAsync(ws);
        await s.StopAsync();
        Assert.Equal(0, s.ClientCount);
        var again = new ControlServer(s.Port, token, new FakeHandler());
        again.Start();
        await again.StopAsync();
    }
}
