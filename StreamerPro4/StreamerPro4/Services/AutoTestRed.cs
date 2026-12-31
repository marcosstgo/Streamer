using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Prueba de red sin manos para el CI (--autotest --red). Usa el motor real de la app.
/// A) Prueba de conexión contra el canal de pruebas de Corillo, libre y con la subida limitada por <see cref="ThrottledProxy"/>,
///    más la subida HTTP neutral (libre y limitada).
/// B) «Bajar la calidad si el internet se traba»: el mismo guion de congestión contra un RTMP local, sin y con la opción; cada segundo
///    se guarda lo enviado, el bitrate del codificador, la cola y los cuadros perdidos. Escribe red.json en --out.
/// La clave va por CORILLO_PRUEBAS_KEY; MediaMTX local en rtmp://127.0.0.1:1935 (lo arranca el workflow).
/// </summary>
public sealed class AutoTestRed
{
    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly AppOptions _o;
    readonly Dictionary<string, object?> _result = new();
    readonly List<string> _failures = new();

    public AutoTestRed(MainWindow window, StudioViewModel vm, AppOptions options) { _window = window; _vm = vm; _o = options; }

    /// <summary>Guion de congestión: (desde el segundo, límite en kbps; 0 = libre).</summary>
    public static readonly (int At, double Kbps)[] Script = { (0, 0), (20, 1500), (60, 0), (90, 700), (110, 0) };
    public const int ScriptSeconds = 140, ScriptVideoKbps = 4000;

    public async Task RunAsync()
    {
        int code = 1;
        _ = Task.Delay(TimeSpan.FromMinutes(20)).ContinueWith(_ => { AppLog.Error("Autotest de red: se acabó el tiempo"); Environment.Exit(21); });
        try { code = await RunCore(); }
        catch (Exception ex) { AppLog.Error("Autotest de red falló", ex); _failures.Add("excepción: " + ex.Message); }
        _result["ok"] = code == 0 && _failures.Count == 0;
        _result["fallas"] = _failures;
        Directory.CreateDirectory(_o.OutDir);
        File.WriteAllText(Path.Combine(_o.OutDir, "red.json"), JsonSerializer.Serialize(_result, new JsonSerializerOptions { WriteIndented = true }));
        AppLog.Info($"Autotest de red terminado: {(_failures.Count == 0 && code == 0 ? "BIEN" : "FALLÓ: " + string.Join("; ", _failures))}");
        App.ExitCode = _failures.Count == 0 ? code : 1;
        _window.Close();
        await Task.Delay(30000);
        Environment.Exit(App.ExitCode == 0 ? 22 : App.ExitCode);
    }

    async Task<int> RunCore()
    {
        for (int i = 0; i < 60 && _vm.EngineState == EngineState.Starting; i++) await Task.Delay(500);
        if (_vm.EngineState != EngineState.Ready || _vm.Engine == null) { _failures.Add("el motor no arrancó"); return 2; }
        var engine = _vm.Engine;
        _result["libobs"] = engine.Version;
        await Task.Delay(3000);
        string preset = _o.X264Preset ?? "veryfast";

        if (_o.RedLocal)
        {
            // En una PC con tarjeta: solo el guion de congestión, las dos corridas a la vez, contra dos receptores RTMP
            // locales (el de --server y el del puerto siguiente). No sale nada a internet.
            int port = ConnectionTestPlan.HostPort(_o.Server).Port;
            var both = await Task.WhenAll(RunScript(engine, false, preset, port), RunScript(engine, true, preset, port + 1));
            SaveScript(both[0], both[1]);
            return _failures.Count == 0 ? 0 : 1;
        }

        // ---------------- Interfaz: botón en Ajustes, ventana con resultado y sugerencia antes de salir ----------------
        await Screens();
        await StatsWhileRestarting(engine);

        // ---------------- A) prueba de conexión ----------------
        string key = Environment.GetEnvironmentVariable("CORILLO_PRUEBAS_KEY") ?? "";
        var corillo = Platforms.Get(Platforms.Corillo)!;
        if (key.Length > 0)
        {
            AppLog.Redactor.AddSecret(key);
            // El proxy limitado es TCP crudo: va por el RTMP normal de Corillo aunque --server sea el RTMPS (el TLS
            // validaría el nombre contra 127.0.0.1 y fallaría).
            string rtmpServer = StreamTarget.CorilloRtmpFallback(_o.Server) ?? _o.Server;
            var (srvHost, srvPort) = ConnectionTestPlan.HostPort(rtmpServer);
            foreach (var (name, limit) in new[] { ("rtmp_libre", 0.0), ("rtmp_2500", 2500.0), ("rtmp_inestable", -1.0) })
            {
                using var proxy = new ThrottledProxy(srvHost, srvPort) { LimitKbps = Math.Max(0, limit) };
                using var cts = new CancellationTokenSource();
                Task? wobble = limit < 0 ? Wobble(proxy, cts.Token) : null; // alterna 6000 y 1800 kbps cada 3 s
                string path = new Uri(StreamTarget.NormalizeServer(rtmpServer)).AbsolutePath; // «/pruebas»
                var (server, streamKey) = StreamTarget.Build($"rtmp://127.0.0.1:{proxy.Port}{path}", $"{_o.StreamName}-red", key);
                var plan = new ConnectionTestPlan(UploadMethod.Rtmp, srvHost, srvPort, server, streamKey, ConnectionTestPlan.Ceiling(corillo.MaxKbps, 4000));
                var r = await ConnectionTester.RunAsync(engine, plan, 160, corillo.MaxKbps, 4000, "auto", preset, rtmpSeconds: 15);
                cts.Cancel();
                _result["conexion_" + name] = Describe(r);
                AppLog.Info($"Red A {name}: {JsonSerializer.Serialize(Describe(r))}");
                if (r.Report.Verdict == ConnectionVerdict.Unknown) _failures.Add($"conexión {name}: sin datos ({r.Error})");
                if (limit > 0 && r.Report.RecommendedKbps > limit * 0.8) _failures.Add($"conexión {name}: recomendó {r.Report.RecommendedKbps} con la subida limitada a {limit}");
                if (limit == 0 && r.Report.RecommendedKbps < 2000) _failures.Add($"conexión {name}: recomendó {r.Report.RecommendedKbps} sin límite");
                await Task.Delay(2000);
            }
        }
        else _failures.Add("falta CORILLO_PRUEBAS_KEY (prueba de conexión RTMP)");

        // Subida HTTP neutral: libre y por el proxy limitado a 3000 kbps (TLS sigue validando speed.cloudflare.com).
        foreach (var (name, limit) in new[] { ("http_libre", 0.0), ("http_3000", 3000.0) })
        {
            using var proxy = new ThrottledProxy("speed.cloudflare.com", 443) { LimitKbps = limit };
            var handler = new SocketsHttpHandler
            {
                MaxConnectionsPerServer = 1,
                ConnectCallback = async (_, ct) =>
                {
                    var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    await s.ConnectAsync("127.0.0.1", proxy.Port, ct);
                    return new NetworkStream(s, ownsSocket: true);
                },
            };
            var plan = ConnectionTestPlan.For(corillo, AppSettings.CorilloServer, "", 4000);
            var r = await ConnectionTester.RunAsync(engine, plan, 160, corillo.MaxKbps, 4000, "auto", preset, httpHandler: handler);
            _result["conexion_" + name] = Describe(r);
            AppLog.Info($"Red A {name}: {JsonSerializer.Serialize(Describe(r))}");
            if (r.Report.Verdict == ConnectionVerdict.Unknown) _failures.Add($"conexión {name}: sin datos ({r.Error})");
            if (limit > 0 && r.Report.StableKbps > limit * 1.2) _failures.Add($"conexión {name}: midió {r.Report.StableKbps} con el límite en {limit}");
        }

        // ---------------- B) bitrate dinámico ----------------
        if (await PortOpen("127.0.0.1", 1935))
        {
            SaveScript(await RunScript(engine, false, preset, 1935), await RunScript(engine, true, preset, 1935));
        }
        else _failures.Add("no hay MediaMTX local en 127.0.0.1:1935 (prueba del bitrate dinámico)");

        // ---------------- C) respaldo RTMPS → RTMP (el workflow bloquea el 1936 de salida para esta app) ----------------
        await RtmpsFallback(key);
        return 0;
    }

    /// <summary>
    /// Leer estadísticas mientras una salida se rearma (el respaldo RTMPS → RTMP, el de x264). Hasta la beta 11 la lectura
    /// podía usar la salida ya soltada y la app se cerraba de golpe: si vuelve a pasar, esta prueba no llega al final.
    /// </summary>
    async Task StatsWhileRestarting(ObsEngine engine)
    {
        using var stream = new ObsStream(engine);
        var req = new StreamRequest { Server = "rtmp://127.0.0.1:9/x", StreamKey = "prueba", EncoderPreference = EncoderChoice.PrefX264, X264Preset = "ultrafast", Reconnect = false, Tag = "-r" };
        using var cts = new CancellationTokenSource();
        long reads = 0;
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(() =>
        {
            while (!cts.IsCancellationRequested) { stream.GetStats(); Interlocked.Increment(ref reads); }
        }, TaskCreationOptions.LongRunning)).ToList();
        int restarts = 0;
        try { for (; restarts < 8; restarts++) await Task.Run(() => stream.Start(req)); }
        finally { cts.Cancel(); await Task.WhenAll(readers); }
        await Task.Run(stream.Stop);
        _result["reintentos_con_lecturas"] = new { reintentos = restarts, lecturas = Interlocked.Read(ref reads) };
        AppLog.Info($"Autotest reintentos: {restarts} con {reads} lecturas a la vez, sin cerrarse");
    }

    /// <summary>
    /// Con el 1936 bloqueado (firewall del runner), SALIR EN VIVO a Corillo por RTMPS tiene que reintentar UNA vez por RTMP
    /// (1935), avisar y llegar a EN VIVO. Va por el mismo camino que el botón (StartLiveAsync), al canal de pruebas.
    /// </summary>
    async Task RtmpsFallback(string key)
    {
        if (key.Length == 0) { _failures.Add("falta CORILLO_PRUEBAS_KEY (respaldo RTMPS)"); return; }
        var r = new Dictionary<string, object?>();
        _result["respaldo_rtmps"] = r;
        bool open1936 = await PortOpen(StreamTarget.CorilloMediaHost, StreamTarget.CorilloRtmpsPort);
        bool open1935 = await PortOpen(StreamTarget.CorilloMediaHost, 1935);
        r["puerto_1936_abierto"] = open1936;
        r["puerto_1935_abierto"] = open1935;
        if (open1936) { _failures.Add("respaldo RTMPS: el 1936 no está bloqueado (la prueba no vale)"); return; }
        if (!open1935) { _failures.Add("respaldo RTMPS: el 1935 tampoco abre"); return; }

        string path = new Uri(StreamTarget.NormalizeServer(StreamTarget.CorilloRtmpFallback(_o.Server) ?? _o.Server)).AbsolutePath.TrimEnd('/');
        string rtmps = $"rtmps://{StreamTarget.CorilloMediaHost}:{StreamTarget.CorilloRtmpsPort}{path}";
        var s = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_vm.Settings))!;
        s.Platform = Platforms.Corillo;
        s.ServerUrl = rtmps;
        s.Channel = $"{_o.StreamName}-respaldo";
        _vm.ApplySettings(s, key);
        int before = _vm.CorilloRtmpFallbacks.Count;
        var t0 = DateTime.Now;
        bool started = await _vm.StartLiveAsync();
        for (int i = 0; i < 120 && started && !_vm.IsLive && _vm.LiveState != LiveState.Idle; i++) await Task.Delay(500);
        r["servidor_pedido"] = rtmps;
        r["servidor_usado"] = _vm.PrimaryServer;
        r["en_vivo"] = _vm.IsLive;
        r["segundos_hasta_envivo"] = Math.Round((DateTime.Now - t0).TotalSeconds, 1);
        r["respaldos"] = _vm.CorilloRtmpFallbacks.Skip(before).ToList();
        r["aviso"] = _vm.Banner;
        AppLog.Info($"Red C respaldo RTMPS: {JsonSerializer.Serialize(r)}");
        if (_vm.CorilloRtmpFallbacks.Count - before != 1) _failures.Add($"respaldo RTMPS: {_vm.CorilloRtmpFallbacks.Count - before} respaldos (tenía que ser 1)");
        if (!_vm.IsLive) _failures.Add("respaldo RTMPS: no llegó a EN VIVO por RTMP: " + (_vm.Banner ?? "?"));
        if (_vm.PrimaryServer?.StartsWith("rtmp://", StringComparison.OrdinalIgnoreCase) != true) _failures.Add("respaldo RTMPS: no salió por RTMP");
        if (string.IsNullOrEmpty(_vm.Banner) || !_vm.Banner.Contains("1936")) _failures.Add("respaldo RTMPS: no avisó arriba");
        if (_vm.IsLive)
        {
            await Task.Delay(5000);
            var st = _vm.LiveNumbers;
            r["kbps"] = st.Kbps;
            await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "red-04-respaldo-rtmp.png"));
        }
        await _vm.StopLiveAsync();
    }

    async Task Screens()
    {
        try
        {
            var settings = new Windows.SettingsWindow(_vm) { Owner = _window };
            settings.Show();
            await Task.Delay(800);
            settings.ProbarConexion.BringIntoView();
            await Screenshot.SaveSettledAsync(settings, Path.Combine(_o.OutDir, "red-01-ajustes.png"));
            var w = settings.OpenConnectionTest(modal: false);
            if (await Task.WhenAny(w.Finished, Task.Delay(90000)) != w.Finished) _failures.Add("la ventana de la prueba no terminó en 90 s");
            await Task.Delay(500);
            await Screenshot.SaveSettledAsync(w, Path.Combine(_o.OutDir, "red-02-resultado.png"));
            var r = w.Result;
            _result["ventana"] = r == null ? null : Describe(r);
            if (r == null || r.Report.Verdict == ConnectionVerdict.Unknown) _failures.Add("la ventana no mostró resultado");
            _result["probado_el"] = _vm.Store.LoadSettings().ConnectionTestedOn;
            if (_vm.Store.LoadSettings().ConnectionTestedOn == null) _failures.Add("no se anotó la fecha de la prueba");
            w.Close();
            settings.Close();
            var ask = new Windows.PromptWindow(L.T("s.red.sugerir"), null) { Owner = _window };
            ask.Si.Content = L.T("s.red.sugerir.si");
            ask.No.Content = L.T("s.red.sugerir.no");
            ask.Show();
            await Screenshot.SaveSettledAsync(ask, Path.Combine(_o.OutDir, "red-03-sugerencia.png"));
            ask.Close();
        }
        catch (Exception ex) { AppLog.Error("Autotest de red: capturas", ex); _failures.Add("capturas: " + ex.Message); }
    }

    static async Task Wobble(ThrottledProxy p, CancellationToken ct)
    {
        try { while (!ct.IsCancellationRequested) { p.LimitKbps = 6000; await Task.Delay(3000, ct); p.LimitKbps = 1800; await Task.Delay(3000, ct); } }
        catch (OperationCanceledException) { }
    }

    static object Describe(ConnectionTestResult r) => new
    {
        metodo = r.Plan.Method.ToString(), veredicto = r.Report.Verdict.ToString(), problemas = r.Report.Issues.ToString(),
        estable = r.Report.StableKbps, al_menos = r.Report.AtLeast, pico = r.Report.PeakKbps, variacion = r.Report.Variation,
        latencia_ms = r.Report.LatencyMs, jitter_ms = r.Report.JitterMs, perdida = r.Report.LossRatio,
        cuadros = r.Samples.FramesSent, perdidos = r.Samples.FramesDropped, techo = r.Samples.ProbeCeilingKbps,
        margen = r.Report.Margin, recomendado = r.Report.RecommendedKbps, sugerir = r.Report.SuggestChange,
        muestras = r.Samples.UploadKbps.Select(x => Math.Round(x)).ToList(), error = r.Error, segundos = Math.Round(r.Seconds, 1),
    };

    public sealed record Row(int T, double Limite, double Enviado, int Codificador, double ColaMs, int Perdidos, int Cuadros, SignalLevel Senal);

    /// <summary>Guarda las dos corridas y comprueba lo que promete la opción: con subida floja no corta, y nunca se atrasa más que hoy.</summary>
    void SaveScript(List<Row> off, List<Row> on)
    {
        _result["dbr_apagado"] = new { resumen = Summarize(off), segundos = off };
        _result["dbr_prendido"] = new { resumen = Summarize(on), segundos = on };
        if (off.Count == 0 || on.Count == 0) return; // no arrancó: ya está anotado
        // Las barritas: rojas con la subida floja y verdes al volver.
        int slow = Script.First(x => x.Kbps > 0).At, free = Script.First(x => x.At > slow && x.Kbps == 0).At;
        void Signal(string what, int from, int to, Func<List<Row>, bool> ok)
        {
            var part = off.Where(r => r.T > from && r.T <= to).ToList();
            if (part.Count == 0 || !ok(part)) _failures.Add($"señal: {what} ({part.Count} medidas)");
        }
        Signal("salió floja con la conexión buena", 5, slow, p => p.All(r => r.Senal >= SignalLevel.Good));
        Signal("no se puso mala con la subida floja", slow, free, p => p.Any(r => r.Senal == SignalLevel.Bad));
        Signal("no volvió a buena", free + 12, free + 20, p => p.All(r => r.Senal >= SignalLevel.Good));
        if (off[^1].T < 100 || on[^1].T < 100) { _failures.Add($"calidad: el guion se cortó (a los {off[^1].T:0} y {on[^1].T:0} s)"); return; }
        foreach (var r in new[] { off, on })
            if (r[^1].Cuadros < r[^11].Cuadros + 100) { _failures.Add("calidad: la transmisión se cayó antes del final"); return; }
        int Lost(List<Row> r, int from, int to) => r.Last(x => x.T <= to).Perdidos - (r.LastOrDefault(x => x.T <= from)?.Perdidos ?? 0);
        int weakOff = Lost(off, 20, 60), weakOn = Lost(on, 20, 60);
        if (weakOff < 100) _failures.Add($"calidad: la subida floja no se notó sin la opción ({weakOff} perdidos)");
        if (weakOn > weakOff / 4) _failures.Add($"calidad: con la opción se perdieron {weakOn} cuadros (sin ella {weakOff})");
        // La cola que dice libobs se topa en 2 s. El atraso de verdad se ve al soltar el límite: si había mucho guardado, sale de
        // golpe por encima de lo que da el codificador.
        foreach (var (name, r) in new[] { ("sin la opción", off), ("con la opción", on) })
        {
            double late = r.Where(x => x.T is > 60 and <= 70).Sum(x => Math.Max(0, x.Enviado - ScriptVideoKbps * 1.05 - 160)) / ScriptVideoKbps;
            if (late > 4) _failures.Add($"calidad: {name} el directo iba {late:0} s atrasado");
        }
        if (on.Any(r => r.T <= 20 && r.Codificador != ScriptVideoKbps)) _failures.Add("calidad: bajó con la subida libre");
        if (on.Where(r => r.T is > 60 and <= 90).Max(r => r.Codificador) < 2 * on.Where(r => r.T is > 30 and <= 60).Min(r => r.Codificador)) _failures.Add("calidad: no volvió a subir cuando la subida mejoró");
        // Lo que sale de verdad, no el ajuste: libobs guarda el ajuste aunque el codificador no le haga caso.
        if (on.Where(r => r.T is > 80 and <= 90).Average(r => r.Enviado) < 1.5 * on.Where(r => r.T is > 45 and <= 60).Average(r => r.Enviado)) _failures.Add("calidad: el codificador no subió de verdad");
    }

    async Task<List<Row>> RunScript(ObsEngine engine, bool adapt, string preset, int port)
    {
        var rows = new List<Row>(); var signal = new SignalWatch();
        using var proxy = new ThrottledProxy("127.0.0.1", port);
        using var stream = new ObsStream(engine);
        var req = new StreamRequest
        {
            Server = $"rtmp://127.0.0.1:{proxy.Port}/live", StreamKey = $"dbr-{(adapt ? "si" : "no")}",
            VideoBitrateKbps = ScriptVideoKbps, AudioBitrateKbps = 160, EncoderPreference = "auto", X264Preset = preset,
            Reconnect = true, ReconnectRetries = 5, ReconnectDelaySec = 2, Tag = adapt ? "-dbr" : "-sin",
        };
        AppLog.Info($"Red B: guion de congestión {(adapt ? "CON" : "SIN")} calidad automática");
        if (!await Task.Run(() => stream.Start(req))) { _failures.Add($"red B ({adapt}): no arrancó ({stream.LastError})"); return rows; }
        for (int i = 0; i < 50; i++) { var st = await Task.Run(stream.GetStats); if (st.Active && st.TotalBytes > 0) break; await Task.Delay(200); }
        var clock = Stopwatch.StartNew();
        ulong last = (await Task.Run(stream.GetStats)).TotalBytes;
        double lastT = 0;
        for (int t = 1; t <= ScriptSeconds; t++)
        {
            double limit = Script.Last(s => s.At <= t - 1).Kbps;
            proxy.LimitKbps = limit;
            await Task.Delay(Math.Max(0, (int)(t * 1000 - clock.Elapsed.TotalMilliseconds)));
            var s = await Task.Run(stream.GetStats);
            double now = clock.Elapsed.TotalSeconds;
            if (adapt) await Task.Run(() => stream.Adapt(true, now, s));
            var n = stream.GetNetStats();
            double sent = s.TotalBytes >= last ? (s.TotalBytes - last) * 8 / 1000.0 / Math.Max(0.2, now - lastT) : 0;
            last = s.TotalBytes; lastT = now;
            if ((s.Active || s.Reconnecting) && s.TotalFrames > 0) signal.Add(s.Congestion, s.Reconnecting, now);
            rows.Add(new Row(t, limit, Math.Round(sent), n.VideoKbps, Math.Round(n.QueueMs), s.DroppedFrames, s.TotalFrames, signal.Level));
        }
        await Task.Run(stream.Stop);
        AppLog.Info($"Red B {(adapt ? "CON" : "SIN")}: {JsonSerializer.Serialize(Summarize(rows))}");
        return rows;
    }

    /// <summary>Resumen por fase del guion: cola máxima y al final, bitrate mínimo/final del codificador, perdidos, segundos hasta cola &lt; 1 s.</summary>
    static object Summarize(List<Row> rows)
    {
        var phases = new List<object>();
        for (int i = 0; i < Script.Length; i++)
        {
            int from = Script[i].At, to = i + 1 < Script.Length ? Script[i + 1].At : ScriptSeconds;
            var p = rows.Where(r => r.T > from && r.T <= to).ToList();
            if (p.Count == 0) continue;
            int before = rows.Where(r => r.T <= from).Select(r => r.Perdidos).DefaultIfEmpty(0).Last();
            // Primer segundo desde el cual la cola se queda < 1 s hasta el final de la fase.
            int? settle = null;
            for (int k = 0; k < p.Count; k++) if (p.Skip(k).All(r => r.ColaMs < 1000)) { settle = k; break; }
            phases.Add(new
            {
                senal_peor = p.Min(r => r.Senal).ToString(), senal_final = p.Last().Senal.ToString(),
                desde = from, hasta = to, limite = Script[i].Kbps,
                enviado_prom = Math.Round(p.Average(r => r.Enviado)), cola_max_ms = p.Max(r => r.ColaMs), cola_final_ms = p.Last().ColaMs,
                codificador_min = p.Min(r => r.Codificador), codificador_final = p.Last().Codificador,
                perdidos = p.Last().Perdidos - before, segundos_hasta_cola_baja = settle,
                cambios_de_bitrate = p.Zip(p.Skip(1), (a, b) => a.Codificador != b.Codificador ? 1 : 0).Sum(),
            });
        }
        return new { fases = phases, perdidos_total = rows.LastOrDefault()?.Perdidos ?? 0, cuadros_total = rows.LastOrDefault()?.Cuadros ?? 0 };
    }

    static async Task<bool> PortOpen(string host, int port)
    {
        try { using var s = new Socket(SocketType.Stream, ProtocolType.Tcp); using var cts = new CancellationTokenSource(2000); await s.ConnectAsync(host, port, cts.Token); return true; }
        catch { return false; }
    }
}
