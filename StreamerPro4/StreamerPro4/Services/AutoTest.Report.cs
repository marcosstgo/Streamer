using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Core.Diagnostics;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

/// <summary>
/// «Enviar informe» de punta a punta: se plantan claves con el formato de cada plataforma en sp4.log y en los ajustes,
/// se abre la ventana real, se ve, se guarda y se envía por HTTP a un receptor en la misma PC; luego se revisa que lo
/// que llegó no tenga ningún secreto (el CI lo revisa otra vez, aparte, con sus propias copias de las claves), que la
/// interfaz no se trabó mientras se armaba y que sin servidor falla rápido con un mensaje claro.
/// Al final deja la marca de una sesión «caída» para que --autotest-reopen pruebe la pregunta del cierre inesperado.
/// </summary>
public sealed partial class AutoTest
{
    // Las mismas que tiene el CI (streamer-pro-4.yml, «Informe de diagnóstico»). Inventadas, con la forma real.
    internal static readonly string[] PlantedSecrets =
    {
        "live_987654321_ZyXwVuTsRqPoNmLkJiHgFeDcBa9876",          // Twitch
        "q4zm-8kd2-x7vb-3np9-w5tc",                               // YouTube
        "sk_us-east-1_Qw3eRt6yUi9oPa2sDf5gHj8k",                  // Kick
        "FB-9876543210987654-0-ZyXwVuTsRqPoNmLk",                 // Facebook
        "Mp8Qz3Wx7Kc2Rv9Ln4Tb",                                   // ?secret= de Corillo
        "Hs7_Kq2xVm9pLt4wZr8NbY3cJd6fGa1E",                       // token del control (Stream Deck)
        "1187654321098765432/AbCdEf-GhIjKl_MnOpQrStUvWx0123456789", // webhook de Discord
        "gatito-de-la-casa-77",                                   // clave sin formato: solo la conoce la app
    };

    async Task CheckReport()
    {
        var res = new Dictionary<string, object>();
        _result["informe"] = res;
        string[] s = PlantedSecrets;
        // 1. Lo que podría colarse en el registro (sin pasar por el tachador de la app: no las conoce).
        AppLog.Info("Prueba de informe: saliendo a rtmp://live.twitch.tv/app/" + s[0]);
        AppLog.Info("Prueba de informe: rtmp://a.rtmp.youtube.com/live2/" + s[1] + " y " + s[2] + " y " + s[3]);
        AppLog.Info("Prueba de informe: rtmp://media.corillo.live/live/tea?secret=" + s[4]);
        AppLog.Info("Prueba de informe: Authorization: Bearer " + s[5]);
        AppLog.Info("Prueba de informe: aviso a https://discord.com/api/webhooks/" + s[6]);
        AppLog.Info("Prueba de informe: servidor propio dijo que gatito-de-la-casa-77 no vale");
        AppLog.Info($@"Prueba de informe: C:\Users\{Environment.UserName}\Videos\Mi boda.mp4 en {Environment.MachineName}");
        // La clave sin formato va cifrada en los ajustes, como una de verdad (no se guarda en disco).
        var settings = _vm.Settings;
        string oldUrl = settings.ReportUrl;
        bool hadCustom = settings.ProtectedKeys.TryGetValue("custom", out var oldCustom);
        if (OperatingSystem.IsWindows()) settings.ProtectedKeys["custom"] = SecretProtector.Protect(s[7]);

        // 2. Receptor HTTP en la misma PC (lo mínimo de HTTP/1.1, sin HTTP.sys ni permisos).
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new List<(string Headers, byte[] Body)>();
        var cts = new CancellationTokenSource();
        var server = Task.Run(() => Serve(listener, received, cts.Token));
        settings.ReportUrl = $"http://127.0.0.1:{port}/api/sp4/informe";

        ReportWindow? w = null;
        try
        {
            w = new ReportWindow(_vm, settings, ReportReasons.Manual) { Owner = _window };
            w.Show();
            w.SetNote("Se trabó al salir en vivo. Mi clave es " + s[0] + " y mi correo yo@ejemplo.com");
            await Task.Delay(800);
            Shot(w, "95-informe.png");

            var (json, gz) = await w.BuildAsync();
            var preview = w.ShowPreview(json, gz.Length, modal: false);
            await Task.Delay(800);
            Shot(preview, "96-informe-ver.png");
            preview.Close();
            await Task.Delay(300);

            // Mientras se arma (otra vez), se guarda y se envía: cuánto tarda la interfaz en contestar (no se puede trabar).
            var lag = new UiLag(_window.Dispatcher);

            string saved = Path.Combine(_o.OutDir, "informe-guardado.informe");
            bool savedOk = await w.SaveToAsync(saved);
            var sw = Stopwatch.StartNew();
            var r = await w.SendAsync();
            long sendMs = sw.ElapsedMilliseconds;
            double maxLag = await lag.StopAsync();
            await Task.Delay(500);
            Shot(w, "97-informe-enviado.png");

            res["codigo"] = r?.Code ?? "";
            res["enviado"] = r?.Ok ?? false;
            res["envio_ms"] = sendMs;
            res["interfaz_max_ms"] = Math.Round(maxLag);
            res["kb"] = Math.Round(json.Length / 1024.0, 1);
            res["kb_comprimido"] = Math.Round(gz.Length / 1024.0, 1);
            if (r?.Ok != true) _failures.Add($"informe: no se envió al receptor ({r?.Outcome})");
            if (!savedOk) _failures.Add("informe: no se pudo guardar en un archivo");
            if (maxLag > 500) _failures.Add($"informe: la interfaz se trabó {maxLag:0} ms mientras se armaba y enviaba");

            for (int i = 0; i < 20 && received.Count == 0; i++) await Task.Delay(100);
            res["recibidos"] = received.Count;
            if (received.Count == 1)
            {
                var (headers, body) = received[0];
                File.WriteAllBytes(Path.Combine(_o.OutDir, "informe-recibido.json.gz"), body);
                string got = DiagnosticReport.Gunzip(body);
                res["gzip"] = headers.Contains("content-encoding: gzip", StringComparison.OrdinalIgnoreCase);
                if (got != w.LastJson) _failures.Add("informe: lo que llegó no es lo mismo que «Ver lo que se envía»");
                CheckClean(got, "enviado");
                CheckClean(File.ReadAllText(saved), "guardado");
                // Lo útil sí va.
                var want = new[] { "\"codigo\": \"" + w.Code + "\"", "\"version_app\"", "\"tarjetas_de_video\"", "\"fuentes_por_tipo\"",
                    "\"eventos\"", "\"transmisiones\"", "media.corillo.live/live/tea", "Se trabó al salir en vivo", "Autotest: EN VIVO" };
                var faltan = want.Where(x => !got.Contains(x)).ToList();
                res["falta_lo_util"] = faltan;
                if (faltan.Count > 0) _failures.Add("informe: le falta " + string.Join(", ", faltan));
            }
            else _failures.Add($"informe: el receptor recibió {received.Count} envíos (esperaba 1)");

            // 3. Sin servidor (puerto cerrado): falla rápido, con mensaje y sin trabar nada.
            w.Close();
            settings.ReportUrl = "http://127.0.0.1:9/api/sp4/informe";
            w = new ReportWindow(_vm, settings, ReportReasons.Error) { Owner = _window };
            w.Show();
            lag = new UiLag(_window.Dispatcher);
            sw.Restart();
            var r2 = await w.SendAsync();
            res["sin_servidor"] = new { resultado = r2?.Outcome.ToString() ?? "", ms = sw.ElapsedMilliseconds, interfaz_max_ms = Math.Round(await lag.StopAsync()) };
            await Task.Delay(400);
            Shot(w, "98-informe-sin-servidor.png");
            if (r2 == null || r2.Ok) _failures.Add("informe: sin servidor dijo que se envió");
            if (sw.ElapsedMilliseconds > 45000) _failures.Add($"informe: sin servidor tardó {sw.ElapsedMilliseconds} ms en avisar");
        }
        finally
        {
            w?.Close();
            cts.Cancel();
            listener.Stop();
            try { await server; } catch { }
            settings.ReportUrl = oldUrl;
            if (hadCustom) settings.ProtectedKeys["custom"] = oldCustom!; else settings.ProtectedKeys.Remove("custom");
        }

        // 4. Para --autotest-reopen: una sesión «que se cayó» (su proceso ya no existe).
        ReportService.PlantUncleanForTest(_vm.Store.Directory, "4.0.0-prueba-cierre");
        AppLog.Info($"Autotest: informe {res.GetValueOrDefault("codigo")} enviado={res.GetValueOrDefault("enviado")} en {res.GetValueOrDefault("envio_ms")} ms, interfaz máx {res.GetValueOrDefault("interfaz_max_ms")} ms, {res.GetValueOrDefault("kb_comprimido")} KB comprimido");
    }

    void CheckClean(string text, string what)
    {
        var leaks = PlantedSecrets.Concat(new[] { Environment.UserName, Environment.MachineName, "yo@ejemplo.com",
            Environment.GetEnvironmentVariable("CORILLO_PRUEBAS_KEY") ?? "" })
            .Where(x => x.Length >= 4 && text.Contains(x, StringComparison.OrdinalIgnoreCase)).ToList();
        // Pedazos: que no quede ni la mitad de una clave.
        leaks.AddRange(PlantedSecrets.Select(x => x.Length > 16 ? x.Substring(x.Length / 2 - 6, 12) : null)
            .Where(x => x != null && text.Contains(x!, StringComparison.Ordinal))!);
        if (leaks.Count > 0) _failures.Add($"informe {what}: quedaron {leaks.Count} secretos sin tachar");
        ((Dictionary<string, object>)_result["informe"])["secretos_" + what] = leaks.Count;
    }

    static async Task Serve(TcpListener l, List<(string, byte[])> got, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await l.AcceptTcpClientAsync(ct); } catch { return; }
            using (c)
            {
                var st = c.GetStream();
                var buf = new MemoryStream();
                var tmp = new byte[65536];
                int headerEnd = -1, len = 0;
                while (true)
                {
                    int n = await st.ReadAsync(tmp, ct);
                    if (n <= 0) break;
                    buf.Write(tmp, 0, n);
                    var all = buf.GetBuffer();
                    if (headerEnd < 0)
                    {
                        for (int i = 3; i < buf.Length; i++)
                            if (all[i - 3] == '\r' && all[i - 2] == '\n' && all[i - 1] == '\r' && all[i] == '\n') { headerEnd = i + 1; break; }
                        if (headerEnd >= 0)
                        {
                            string h = Encoding.ASCII.GetString(all, 0, headerEnd);
                            var m = System.Text.RegularExpressions.Regex.Match(h, @"content-length:\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            len = m.Success ? int.Parse(m.Groups[1].Value) : 0;
                        }
                    }
                    if (headerEnd >= 0 && buf.Length >= headerEnd + len) break;
                }
                if (headerEnd < 0) continue;
                var bytes = buf.ToArray();
                string headers = Encoding.ASCII.GetString(bytes, 0, headerEnd);
                var body = bytes.AsSpan(headerEnd, len).ToArray();
                lock (got) got.Add((headers, body));
                var code = System.Text.RegularExpressions.Regex.Match(headers, @"x-sp4-informe:\s*(\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value;
                string json = $"{{\"ok\":true,\"codigo\":\"{code}\"}}";
                string resp = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {json.Length}\r\nConnection: close\r\n\r\n{json}";
                await st.WriteAsync(Encoding.ASCII.GetBytes(resp), ct);
            }
        }
    }

    /// <summary>Cada 50 ms le pide algo a la interfaz y anota cuánto tardó en contestar (lo peor).</summary>
    sealed class UiLag
    {
        readonly CancellationTokenSource _cts = new();
        readonly Task _loop;
        double _max;

        public UiLag(Dispatcher d)
        {
            _loop = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    var sw = Stopwatch.StartNew();
                    await d.InvokeAsync(() => { }, DispatcherPriority.Input);
                    _max = Math.Max(_max, sw.Elapsed.TotalMilliseconds);
                    try { await Task.Delay(50, _cts.Token); } catch { }
                }
            });
        }

        public async Task<double> StopAsync() { _cts.Cancel(); await Task.WhenAny(_loop, Task.Delay(2000)); return _max; }
    }
}
