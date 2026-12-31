using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace StreamerPro4.Core;

/// <summary>
/// Proxy TCP local que limita la SUBIDA (cliente → destino) para simular un internet malo en el CI (Windows no tiene tc/netem).
/// Búferes chicos a propósito: así la congestión llega a quien manda (libobs ve su cola crecer como en una casa).
/// El límite se lee en cada pedazo (<see cref="LimitKbps"/>; 0 = sin límite), o sea que se puede cambiar en vivo.
/// Solo para pruebas; la app no lo usa al transmitir.
/// </summary>
public sealed class ThrottledProxy : IDisposable
{
    readonly TcpListener _listener;
    readonly Func<CancellationToken, ValueTask<Socket>> _connectTarget;
    readonly CancellationTokenSource _cts = new();
    const int Chunk = 4096, SocketBuffer = 16 * 1024;
    long _bytesUp;

    /// <summary>Límite de subida en kbps (0 = sin límite).</summary>
    public double LimitKbps { get; set; }
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public long BytesUp => Interlocked.Read(ref _bytesUp);

    public ThrottledProxy(string targetHost, int targetPort)
        : this(async ct =>
        {
            // Hacia el destino, búfer normal (Windows lo ajusta): uno chico limitaba a ~16 KB por ida y vuelta (≈ 1.8 Mbps
            // a 70 ms) y la prueba «libre» contra Corillo salía floja (run 50654497550).
            var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            await s.ConnectAsync(targetHost, targetPort, ct);
            return s;
        }) { }

    public ThrottledProxy(Func<CancellationToken, ValueTask<Socket>> connectTarget)
    {
        _connectTarget = connectTarget;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Server.ReceiveBufferSize = SocketBuffer;
        _listener.Start();
        _ = AcceptLoop();
    }

    async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket client;
            try { client = await _listener.AcceptSocketAsync(_cts.Token); }
            catch { return; }
            _ = Handle(client);
        }
    }

    async Task Handle(Socket client)
    {
        client.NoDelay = true;
        client.ReceiveBufferSize = SocketBuffer;
        Socket? target = null;
        try
        {
            target = await _connectTarget(_cts.Token);
            using var done = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            var up = Pump(client, target, true, done.Token);
            var down = Pump(target, client, false, done.Token);
            await Task.WhenAny(up, down);
            done.Cancel();
        }
        catch { }
        finally
        {
            try { client.Shutdown(SocketShutdown.Both); } catch { }
            client.Dispose();
            target?.Dispose();
        }
    }

    async Task Pump(Socket from, Socket to, bool limited, CancellationToken ct)
    {
        var buf = new byte[Chunk];
        var clock = Stopwatch.StartNew();
        double allowance = 0; // bytes que se pueden mandar ya
        double last = 0;
        while (!ct.IsCancellationRequested)
        {
            int n = await from.ReceiveAsync(buf, SocketFlags.None, ct);
            if (n <= 0) return;
            if (limited)
            {
                Interlocked.Add(ref _bytesUp, n);
                while (true)
                {
                    double limit = LimitKbps;
                    double now = clock.Elapsed.TotalSeconds;
                    if (limit <= 0) { allowance = 0; last = now; break; }
                    double rate = limit * 1000 / 8; // bytes por segundo
                    allowance = Math.Min(allowance + (now - last) * rate, Math.Max(Chunk, rate * 0.05)); // ráfaga de 50 ms
                    last = now;
                    if (allowance >= n) { allowance -= n; break; }
                    await Task.Delay(Math.Max(1, (int)Math.Ceiling((n - allowance) / rate * 1000)), ct);
                }
            }
            int off = 0;
            while (off < n) off += await to.SendAsync(buf.AsMemory(off, n - off), SocketFlags.None, ct);
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }
}
