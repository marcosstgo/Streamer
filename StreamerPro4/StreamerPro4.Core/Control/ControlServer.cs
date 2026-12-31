using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace StreamerPro4.Core.Control;

/// <summary>Lo que hace la app con cada comando (en la app corre en el hilo de la interfaz).</summary>
public interface IControlHandler
{
    Task<ControlReply> HandleAsync(ControlRequest request, CancellationToken ct);
    string AppVersion { get; }
}

/// <summary>
/// Servidor WebSocket del control local. Escucha SOLO en 127.0.0.1 (nunca en la red), revisa cada conexión con
/// <see cref="ControlAuth.Check"/> antes de aceptarla y habla <see cref="ControlProtocol"/>. Apagado no existe:
/// la app lo crea solo si se prende la opción en Ajustes (costo cero si no se usa).
/// </summary>
public sealed class ControlServer : IAsyncDisposable
{
    public const int MaxClients = 8;
    /// <summary>Conexiones que todavía no pasaron el saludo (sin token comprobado). Las que pasen de aquí se cierran al
    /// aceptarlas, sin leer nada: un proceso que abre sockets y no manda cabeceras no acumula tareas ni búferes.</summary>
    public const int MaxPendingHandshakes = 4;
    int _pending;
    /// <summary>Comandos por segundo por cliente (una botonera manda unos pocos; más es un error o un abuso).</summary>
    public const int MaxCommandsPerSecond = 20;
    const int MaxHeaderBytes = 8 * 1024;
    static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);

    readonly string _token;
    readonly IControlHandler _handler;
    readonly Action<string>? _log;
    readonly object _lock = new();
    readonly List<Client> _clients = new();
    readonly HashSet<Task> _connections = new();
    readonly CancellationTokenSource _cts = new();
    TcpListener? _listener;
    Task? _acceptLoop;
    string? _lastState;

    public int Port { get; private set; }
    public int ClientCount { get { lock (_lock) return _clients.Count; } }
    /// <summary>Conexiones rechazadas desde que arrancó (token malo, Origin, Host...). Para las pruebas y el registro.</summary>
    public int Rejected => _rejected;
    public long CommandsHandled => Interlocked.Read(ref _commands);
    int _rejected;
    long _commands;

    /// <summary>Cambió la cantidad de clientes (desde otro hilo).</summary>
    public event Action<int>? ClientsChanged;

    /// <param name="port">Puerto en 127.0.0.1 (0 = uno libre, para pruebas).</param>
    public ControlServer(int port, string token, IControlHandler handler, Action<string>? log = null)
    {
        if (!ControlAuth.IsUsableToken(token)) throw new ArgumentException("Token no válido", nameof(token));
        Port = port; _token = token; _handler = handler; _log = log;
    }

    /// <summary>Empieza a escuchar. Lanza <see cref="SocketException"/> si el puerto está ocupado.</summary>
    public void Start()
    {
        if (_listener != null) return;
        var l = new TcpListener(IPAddress.Loopback, Port);
        l.Server.ExclusiveAddressUse = true;
        l.Start(16);
        _listener = l;
        Port = ((IPEndPoint)l.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync(_cts.Token);
        _log?.Invoke($"Control local escuchando en 127.0.0.1:{Port}");
    }

    /// <summary>Manda el estado a todos si cambió desde el último que se mandó.</summary>
    public void Publish(string stateJson)
    {
        lock (_lock)
        {
            if (stateJson == _lastState) return;
            _lastState = stateJson;
            foreach (var c in _clients) c.Enqueue(stateJson);
        }
    }

    public async Task StopAsync()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        try { _listener?.Stop(); } catch (SocketException) { }
        List<Client> all;
        Task[] pending;
        lock (_lock) { all = _clients.ToList(); pending = _connections.ToArray(); }
        await Task.WhenAll(all.Select(c => c.CloseAsync()));
        // Que cada conexión termine (y se saque de la lista) antes de decir que se apagó.
        var allDone = Task.WhenAll(pending);
        if (await Task.WhenAny(allDone, Task.Delay(3000)) != allDone)
            foreach (var c in all) c.Abort(); // la que no cerró a tiempo se corta
        if (_acceptLoop != null) await Task.WhenAny(_acceptLoop, Task.Delay(2000));
        lock (_lock) _clients.Clear();
        _log?.Invoke("Control local apagado");
    }

    // _cts no se desecha: una conexión que tardó en cerrar todavía puede mirar su token.
    public async ValueTask DisposeAsync() => await StopAsync();

    async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await _listener!.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (ct.IsCancellationRequested) break; continue; }
            if (Interlocked.Increment(ref _pending) > MaxPendingHandshakes)
            {
                Interlocked.Decrement(ref _pending);
                Interlocked.Increment(ref _rejected);
                try { tcp.Client.LingerState = new LingerOption(true, 0); } catch (SocketException) { }
                tcp.Dispose();
                continue;
            }
            var t = Task.Run(() => HandleConnectionAsync(tcp, ct));
            lock (_lock) _connections.Add(t);
            _ = t.ContinueWith(done => { lock (_lock) _connections.Remove(done); }, TaskScheduler.Default);
        }
    }

    async Task HandleConnectionAsync(TcpClient tcp, CancellationToken ct)
    {
        using var _ = tcp;
        tcp.NoDelay = true;
        var stream = tcp.GetStream();
        Client? client = null;
        bool pending = true;
        void HandshakeDone() { if (pending) { pending = false; Interlocked.Decrement(ref _pending); } }
        try
        {
            var req = await ReadRequestAsync(stream, ct);
            if (req == null) { Interlocked.Increment(ref _rejected); await RejectAsync(stream, 400, "Petición no válida"); return; }
            var (method, path, headers) = req.Value;
            var problem = ControlAuth.Check(method, path, headers, Port, _token);
            if (problem == null && ClientCount >= MaxClients) problem = (503, "Demasiados clientes");
            if (problem is { } p)
            {
                Interlocked.Increment(ref _rejected);
                if (p.Status != 401) HandshakeDone(); // el 401 ocupa su puesto también durante la espera
                _log?.Invoke($"Control local: conexión rechazada ({p.Status} {p.Reason})");
                if (p.Status == 401) await Task.Delay(250, ct); // sin prisa para quien prueba tokens
                await RejectAsync(stream, p.Status, p.Reason);
                return;
            }
            HandshakeDone();
            string accept = ControlAuth.AcceptKey(headers["sec-websocket-key"]);
            var resp = $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(resp), ct);

            var ws = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.FromSeconds(20) });
            client = new Client(ws, ct);
            int count;
            lock (_lock)
            {
                _clients.Add(client);
                client.Enqueue(ControlProtocol.Hello(_handler.AppVersion));
                if (_lastState != null) client.Enqueue(_lastState);
                count = _clients.Count;
            }
            _log?.Invoke($"Control local: cliente conectado ({count})");
            ClientsChanged?.Invoke(count);
            await ReceiveLoopAsync(client, ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or ObjectDisposedException)
        {
            _log?.Invoke($"Control local: conexión cerrada ({ex.GetType().Name})");
        }
        finally
        {
            HandshakeDone();
            if (client != null)
            {
                int count;
                lock (_lock) { _clients.Remove(client); count = _clients.Count; }
                await client.CloseAsync();
                _log?.Invoke($"Control local: cliente desconectado ({count})");
                ClientsChanged?.Invoke(count);
            }
        }
    }

    async Task ReceiveLoopAsync(Client c, CancellationToken ct)
    {
        var buf = new byte[ControlProtocol.MaxMessageBytes];
        var window = new Queue<long>();
        while (!ct.IsCancellationRequested && c.Socket.State == WebSocketState.Open)
        {
            int len = 0;
            WebSocketReceiveResult r;
            do
            {
                if (len >= buf.Length) { await c.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Mensaje muy grande"); return; }
                r = await c.Socket.ReceiveAsync(new ArraySegment<byte>(buf, len, buf.Length - len), ct);
                if (r.MessageType == WebSocketMessageType.Close) return;
                len += r.Count;
            } while (!r.EndOfMessage);
            if (r.MessageType != WebSocketMessageType.Text) { await c.CloseAsync(WebSocketCloseStatus.InvalidMessageType, "Solo texto (JSON)"); return; }

            // Cuenta todo lo que llega (también lo que viene roto); el rechazo por exceso lleva el id si se pudo leer.
            long now = Environment.TickCount64;
            while (window.Count > 0 && now - window.Peek() > 1000) window.Dequeue();
            bool limited = window.Count >= MaxCommandsPerSecond;
            if (!limited) window.Enqueue(now);

            string text;
            try { text = new UTF8Encoding(false, true).GetString(buf, 0, len); }
            catch (DecoderFallbackException) { c.Enqueue(ControlReply.Fail(null, ControlProtocol.Errors.Json, "El mensaje no es UTF-8.").ToJson()); continue; }
            var req = ControlProtocol.Parse(text, out var error);
            if (limited) { c.Enqueue(ControlReply.Fail(req?.Id ?? error?.Id, ControlProtocol.Errors.RateLimit, "Demasiados comandos por segundo.").ToJson()); continue; }
            if (req == null) { c.Enqueue(error!.ToJson()); continue; }
            ControlReply reply;
            try { reply = await _handler.HandleAsync(req, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _log?.Invoke($"Control local: error en «{req.Command}»: {ex.Message}");
                reply = ControlReply.Fail(req.Id, ControlProtocol.Errors.Internal, "Error dentro de Streamer Pro.");
            }
            reply.Id = req.Id?.DeepClone();
            Interlocked.Increment(ref _commands);
            c.Enqueue(reply.ToJson());
        }
    }

    static async Task<(string Method, string Path, Dictionary<string, string> Headers)?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        var buf = new byte[MaxHeaderBytes];
        int len = 0;
        try
        {
            while (true)
            {
                if (len >= buf.Length) return null;
                int n = await stream.ReadAsync(buf.AsMemory(len), timeout.Token);
                if (n == 0) return null;
                len += n;
                int end = IndexOfHeaderEnd(buf, len);
                if (end >= 0) return ParseRequest(Encoding.ASCII.GetString(buf, 0, end));
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    static int IndexOfHeaderEnd(byte[] b, int len)
    {
        for (int i = 3; i < len; i++)
            if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return i - 3;
        return -1;
    }

    /// <summary>Lee la línea de la petición y las cabeceras (nombres en minúsculas). Público para las pruebas.</summary>
    public static (string Method, string Path, Dictionary<string, string> Headers)? ParseRequest(string head)
    {
        var lines = head.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return null;
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) return null;
            string name = line[..colon].Trim().ToLowerInvariant();
            string value = line[(colon + 1)..].Trim();
            // Repetida: se juntan (así un segundo «Origin» o «Authorization» no esconde el primero).
            headers[name] = headers.TryGetValue(name, out var prev) ? prev + "," + value : value;
        }
        return (first[0], first[1], headers);
    }

    static async Task RejectAsync(NetworkStream stream, int status, string reason)
    {
        string phrase = status switch
        {
            400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed",
            426 => "Upgrade Required", 503 => "Service Unavailable", _ => "Error",
        };
        var body = Encoding.UTF8.GetBytes(reason);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {phrase}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        try
        {
            await stream.WriteAsync(head);
            await stream.WriteAsync(body);
            await stream.FlushAsync();
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException) { }
    }

    /// <summary>Un cliente: una cola de salida con un solo escritor (los mensajes salen en orden).</summary>
    sealed class Client
    {
        public WebSocket Socket { get; }
        readonly Channel<string> _out = Channel.CreateBounded<string>(new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        readonly Task _writer;
        readonly CancellationToken _ct;
        int _closed;

        public Client(WebSocket socket, CancellationToken ct)
        {
            Socket = socket; _ct = ct;
            _writer = Task.Run(WriteLoopAsync);
        }

        public void Enqueue(string json)
        {
            // Si el cliente no lee (cola llena) se cierra: no se guarda memoria sin límite por un cliente trabado, y nunca se
            // bota una respuesta en silencio (con «Wait», TryWrite da false cuando está llena; «DropWrite» la botaba y daba true).
            if (!_out.Writer.TryWrite(json)) _ = CloseAsync(WebSocketCloseStatus.PolicyViolation, "Cliente muy lento");
        }

        async Task WriteLoopAsync()
        {
            try
            {
                await foreach (var msg in _out.Reader.ReadAllAsync(_ct))
                {
                    if (Socket.State != WebSocketState.Open) break;
                    using var t = CancellationTokenSource.CreateLinkedTokenSource(_ct);
                    t.CancelAfter(TimeSpan.FromSeconds(5));
                    await Socket.SendAsync(Encoding.UTF8.GetBytes(msg), WebSocketMessageType.Text, true, t.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
            {
                Socket.Abort();
            }
        }

        public void Abort() { try { Socket.Abort(); } catch (ObjectDisposedException) { } }

        public async Task CloseAsync(WebSocketCloseStatus status = WebSocketCloseStatus.NormalClosure, string reason = "")
        {
            if (Interlocked.Exchange(ref _closed, 1) == 1) return;
            _out.Writer.TryComplete();
            try { await Task.WhenAny(_writer, Task.Delay(1000)); } catch { }
            try
            {
                if (Socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var t = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await Socket.CloseOutputAsync(status, reason, t.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException) { }
            finally { if (Socket.State != WebSocketState.Closed) Socket.Abort(); Socket.Dispose(); }
        }
    }
}
