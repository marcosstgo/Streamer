using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using StreamerPro4.Core.Diagnostics;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>
/// Informes de diagnóstico: lo que sale de la PC no puede llevar ninguna clave, el usuario de Windows ni rutas personales.
/// Claves con el formato real de cada plataforma (inventadas, pero del mismo largo y forma).
/// </summary>
public class ReportRedactorTests
{
    // Formatos reales (valores inventados):
    const string TwitchKey = "live_123456789_AbCdEfGhIjKlMnOpQrStUvWxYz0123";
    const string YouTubeKey = "x7kq-9m2p-4vtz-8hj3-wq5n";
    const string KickKey = "sk_us-west-2_Ab3dEf6hIj9kLm2nOp5qRs8t";
    const string FacebookKey = "FB-1234567890123456-0-AbCdEfGhIjKlMnOp";
    const string CorilloSecret = "Zq7Xw2Lm9Pk4Rt6Yh3Nb";
    const string StreamDeckToken = "pQ3x_Rk8ZtW2mN5vLb7Yc9Hd4Fs6Gj1A"; // 32 de base64url, como ControlAuth.NewToken
    const string Webhook = "https://discord.com/api/webhooks/1187654321098765432/AbCdEf-GhIjKl_MnOpQrStUvWxYz0123456789abcdefGHIJKLmnopqr";

    static ReportRedactor R(params string[] secrets) => new(secrets, userName: "Marcos Santiago", machineName: "PC-DE-MARCOS");

    static void Clean(string output, params string[] forbidden)
    {
        foreach (var f in forbidden)
            Assert.False(output.Contains(f, StringComparison.OrdinalIgnoreCase), $"quedó «{f}» en: {output}");
    }

    // ------------------------------------------------------------------ plataformas, sin conocer la clave

    [Theory]
    [InlineData("Saliendo en vivo a rtmp://live.twitch.tv/app/" + TwitchKey)]
    [InlineData("clave pegada: " + TwitchKey)]
    [InlineData("rtmp://jfk.contribute.live-video.net/app/" + TwitchKey + "?bandwidthtest=true")]
    [InlineData("{\"key\":\"" + TwitchKey + "\"}")]
    public void Twitch(string text) => Clean(R().Redact(text), TwitchKey, "AbCdEfGhIjKl");

    [Theory]
    [InlineData("rtmp://a.rtmp.youtube.com/live2/" + YouTubeKey)]
    [InlineData("la clave de YouTube es " + YouTubeKey + ".")]
    [InlineData("rtmps://a.rtmps.youtube.com:443/live2/" + YouTubeKey)]
    public void YouTube(string text) => Clean(R().Redact(text), YouTubeKey, "x7kq-9m2p");

    [Theory]
    [InlineData("rtmps://fa723fc1b171.global-contribute.live-video.net:443/app/" + KickKey)]
    [InlineData("Kick: " + KickKey)]
    public void Kick(string text) => Clean(R().Redact(text), KickKey, "Ab3dEf6h");

    [Theory]
    [InlineData("rtmps://live-api-s.facebook.com:443/rtmp/" + FacebookKey)]
    [InlineData("clave " + FacebookKey)]
    public void Facebook(string text) => Clean(R().Redact(text), FacebookKey, "AbCdEfGh");

    [Theory]
    [InlineData("rtmp://media.corillo.live/live/tea?secret=" + CorilloSecret)]
    [InlineData("rtmp://media.corillo.live/live/tea_v?secret=" + CorilloSecret + "&otra=1")]
    [InlineData("pegó tea?secret=" + CorilloSecret + " en la clave")]
    public void Corillo_secret(string text)
    {
        string o = R().Redact(text);
        Clean(o, CorilloSecret);
        Assert.Contains("tea", o); // el canal es público y sirve para buscar en el servidor
    }

    [Fact]
    public void Srt_con_passphrase_y_streamid()
    {
        // En SRT el streamid puede llevar usuario y clave (publish:ruta:usuario:clave): se tacha entero.
        string o = R().Redact("srt://media.corillo.live:8890?streamid=publish:live/tea:yo:" + CorilloSecret + "&passphrase=" + CorilloSecret);
        Clean(o, CorilloSecret);
        Assert.Contains("media.corillo.live:8890", o);
    }

    [Fact]
    public void Corillo_secret_escapado_en_la_url()
    {
        const string raw = "ab+c/d=e?f&g";
        string escaped = Uri.EscapeDataString(raw);
        Clean(R(raw).Redact("rtmp://media.corillo.live/live/tea?secret=" + escaped), raw, escaped);
        // Sin conocerla también: es un ?secret=.
        Clean(R().Redact("rtmp://media.corillo.live/live/tea?secret=" + escaped), escaped);
    }

    [Fact]
    public void Servidor_personalizado_con_la_clave_en_la_ruta()
    {
        string o = R().Redact("destino rtmp://mi-servidor.net:1935/live/miclave-de-casa, clave de custom sí");
        Clean(o, "miclave-de-casa");
        Assert.Contains("mi-servidor.net", o);
        Assert.Contains(", clave de custom sí", o);
    }

    [Theory]
    [InlineData("Authorization: Bearer " + StreamDeckToken)]
    [InlineData("control local: token " + StreamDeckToken + " guardado")]
    [InlineData("{\"token\":\"" + StreamDeckToken + "\"}")]
    [InlineData("ws://127.0.0.1:4455/?token=" + StreamDeckToken)]
    [InlineData(StreamDeckToken)]
    public void Token_del_control_del_Stream_Deck(string text) => Clean(R().Redact(text), StreamDeckToken, "pQ3x_Rk8");

    [Fact]
    public void Claves_al_azar_sin_formato_se_tachan_casi_siempre()
    {
        // Como ControlAuth.NewToken: 24 bytes al azar en base64url. Semilla fija: la prueba es la misma siempre.
        var rnd = new Random(20261220);
        int missed = 0, n = 2000;
        for (int i = 0; i < n; i++)
        {
            var b = new byte[24]; rnd.NextBytes(b);
            string tok = Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            if (R().Redact("token suelto " + tok + " fin").Contains(tok)) missed++;
        }
        // La última capa (claves sin formato ni nombre al lado): medido 99.6 % con 40 000; aquí se exige 99 %.
        Assert.True(missed <= n / 100, $"se escaparon {missed} de {n}");
    }

    [Theory]
    [InlineData(Webhook)]
    [InlineData("https://discordapp.com/api/webhooks/123456789012345678/abcDEF123-ghiJKL456_mnoPQR789")]
    [InlineData("https://hooks.slack.com/" + "services/T0123ABCD/" + "B0456EFGH/abcdefghij1234567890ABCD")]
    [InlineData("webhook_url=https://example.com/webhooks/s3cr3tT0k3n")]
    public void Webhooks(string text)
    {
        string o = R().Redact(text);
        Clean(o, "AbCdEf-GhIjKl", "abcDEF123", "abcdefghij1234567890ABCD", "s3cr3tT0k3n");
    }

    [Theory]
    [InlineData("{\"password\":\"hunter2\"}", "hunter2")]
    [InlineData("password=hunter2&x=1", "hunter2")]
    [InlineData("contraseña: Gato123", "Gato123")]
    [InlineData("api_key=AKIAIOSFODNN7EXAMPLE", "AKIAIOSFODNN7EXAMPLE")]
    [InlineData("stream_key: abc123def", "abc123def")]
    [InlineData("rtmp://usuario:Secreta99@servidor.com/live/canal", "Secreta99")]
    [InlineData("jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", "dozjgNryP4J3")]
    [InlineData("clave de transmisión: Pk92-Lm", "Pk92-Lm")]
    public void Claves_con_nombre(string text, string secret) => Clean(R().Redact(text), secret);

    // ------------------------------------------------------------------ las que se conocen (las de la PC)

    [Fact]
    public void Clave_conocida_aunque_no_tenga_formato()
    {
        // Una clave de servidor propio «normal» que ningún patrón reconoce: va tachada porque la app la conoce.
        const string mine = "gatito";
        string o = R(mine).Redact("el servidor dijo: gatito no es válida; gatito%20 y \"gatito\"");
        Clean(o, "gatito");
    }

    [Fact]
    public void Clave_conocida_escapada_en_json()
    {
        const string mine = @"ga\to99";
        Clean(R(mine).Redact("{\"x\":\"ga\\\\to99\"}"), @"ga\\to99", "to99");
    }

    // ------------------------------------------------------------------ la persona

    [Theory]
    [InlineData(@"C:\Users\Marcos Santiago\Videos\Mi boda.mp4")]
    [InlineData(@"C:/Users/Marcos Santiago/Videos/Mi boda.mp4")]
    [InlineData(@"{""archivo"":""C:\\Users\\Marcos Santiago\\Videos\\Mi boda.mp4""}")]
    [InlineData(@"\\?\C:\Users\Marcos Santiago\AppData\Roaming\StreamerPro4\sp4.log")]
    [InlineData(@"file:///C:%5CUsers%5CMarcos%20Santiago%5CVideos")]
    [InlineData(@"D:\Usuarios\Marcos Santiago\OneDrive\Escritorio\fondo.png")]
    public void Ruta_personal(string text)
    {
        string o = R().Redact(text);
        Clean(o, "Marcos", "Santiago");
        Assert.Contains("<usuario>", o);
    }

    [Fact]
    public void Ruta_de_otro_usuario_que_no_es_el_de_windows()
    {
        // El usuario de la carpeta no tiene que ser el mismo nombre (cuenta Microsoft: «juan9»).
        string o = R().Redact(@"C:\Users\juan9\Videos\clip.mp4 y C:\Users\Ana\Documents");
        Clean(o, "juan9", @"\Ana\");
        Assert.Contains(@"\Videos\clip.mp4", o); // lo de después sí se ve (qué archivo falló)
    }

    [Fact]
    public void Usuario_y_equipo_sueltos()
    {
        string o = R().Redact("Hola Marcos Santiago, tu PC-DE-MARCOS está lista; marcos santiago otra vez");
        Clean(o, "Marcos Santiago", "PC-DE-MARCOS");
        Assert.Contains("<equipo>", o);
    }

    [Fact]
    public void Carpeta_de_red()
    {
        string o = R().Redact(@"video en \\SERVIDOR-CASA\Videos de Marcos\x.mp4");
        Clean(o, "SERVIDOR-CASA");
    }

    [Theory]
    [InlineData("escríbeme a marcos@ejemplo.com", "marcos@ejemplo.com")]
    [InlineData("conectado a 203.0.113.77:1935", "203.0.113.77")]
    [InlineData("IP 192.168.1.50", "192.168.1.50")]
    [InlineData("v6 2001:db8:3d40:1b0:8d2e:66ff:fe12:a3b4", "2001:db8")]
    [InlineData("v6 corta fe80::1ff:fe23:4567:890a", "fe23:4567")]
    public void Correo_e_IP(string text, string secret) => Clean(R().Redact(text), secret);

    // ------------------------------------------------------------------ lo que NO se toca (sirve para diagnosticar)

    [Theory]
    [InlineData("2026-12-20 18:47:37.099 [obs aviso] [WASAPISource::TryInitialize]:[default] Failed GetDefaultAudioEndpoint: 80070490")]
    [InlineData("obs: Loading up D3D11 on adapter NVIDIA GeForce RTX 4070 SUPER (0)")]
    [InlineData("obs: 	Driver Version: 32.0.15.6094")]
    [InlineData("GPU: Intel(R) Arc(TM) A770 Graphics, driver 31.0.101.5594")]
    [InlineData("Streamer Pro 4 4.0.0-beta.6 arrancando (Windows 10.0.26100.0, 16 núcleos)")]
    [InlineData("Salida: Started (código 0)")]
    [InlineData("Bajando a %TEMP%\\StreamerPro4-actualizacion\\StreamerPro4-4.0.0-beta.7-win-x64.zip")]
    [InlineData("SHA-256 9f2c4e1b7a0d3c58e6f1a2b4c7d9e0f1a3b5c7d9e1f2a4b6c8d0e2f4a6b8c0d2 cuadra")]
    [InlineData("fuente 3f2504e04f8911d39a0c0305e82c3301 (cámara)")]
    [InlineData("\tis_clear_on_media_end:   yes")]
    [InlineData("Vertical: saliendo a rtmp://media.corillo.live/pruebas/sp4-ci-50665070069_v")]
    [InlineData("Ajustes guardados: plataforma twitch, 1280x720@30, 3000 kbps, codificador auto, destino rtmp://live.twitch.tv/app, clave de twitch no, plataformas con clave: corillo")]
    [InlineData("Control local: conexión rechazada (401 Token incorrecto o ausente)")]
    [InlineData("Autotest costo_h_vivo_v_grabando: t=5s horizontal 1936 kbps (0 perdidos)")]
    [InlineData("[D3D11CreateDeviceAndSwapChain] DXGIOutputDuplicationFrameInfo GetProcAddressNvEncodeAPICreateInstance")]
    [InlineData("local 127.0.0.1:4455")]
    public void Lineas_normales_no_cambian(string line) => Assert.Equal(line, R().Redact(line));

    [Fact]
    public void El_registro_entero_no_se_come_la_linea_siguiente()
    {
        // Se tacha el registro entero de una vez: «clave: » al final de una línea no puede llevarse la fecha de la otra.
        const string log = "2026-12-20 22:52:03.519 [app] Ajustes guardados: plataforma custom, plataformas con clave: \n" +
                           "2026-12-20 22:52:06.209 [obs] Device '' invalidated.\n" +
                           "2026-12-20 22:52:07.000 [app] token:\n2026-12-20 22:52:08.000 [app] x\n";
        Assert.Equal(log, R().Redact(log));
        Assert.Equal("Authorization: Bearer ***", R().Redact("Authorization: Bearer " + StreamDeckToken));
    }

    [Fact]
    public void Los_nombres_del_json_tambien_se_tachan()
    {
        var o = new JsonObject { ["fuentes"] = new JsonObject { ["Camera"] = 1, [TwitchKey] = 2, [@"C:\Users\Ana\x"] = "y" } };
        DiagnosticReport.RedactAll(o, R());
        string t = o.ToJsonString();
        Assert.DoesNotContain(TwitchKey[6..], t);
        Assert.DoesNotContain("Ana", t);
        Assert.Contains("Camera", t);
        Assert.Equal(3, o["fuentes"]!.AsObject().Count);
    }

    [Fact]
    public void Vacio_y_null() { Assert.Equal("", R().Redact(null)); Assert.Equal("", R().Redact("")); }

    // ------------------------------------------------------------------ el informe completo

    static ReportInput Input(string log, string? note = null, string reason = ReportReasons.Manual) => new()
    {
        Reason = reason,
        Note = note,
        AppVersion = "4.0.0-beta.6",
        Log = log,
        System = new JsonObject { ["windows"] = "Windows 11 Pro 24H2 (10.0.26100)", ["gpus"] = new JsonArray(new JsonObject { ["nombre"] = "NVIDIA GeForce RTX 4070", ["driver"] = "32.0.15.6094" }) },
        Setup = new JsonObject { ["formato"] = "ambos", ["carpeta_videos"] = @"C:\Users\Marcos Santiago\Videos\Streamer Pro" },
        Stats = new JsonObject { ["estado"] = "Idle", ["ultima"] = new JsonObject { ["perdidos"] = 0 } },
    };

    const string NastyLog =
        "2026-12-20 21:30:05.000 [app] Saliendo en vivo a rtmp://live.twitch.tv/app/" + TwitchKey + "\n" +
        "2026-12-20 21:30:06.000 [obs] rtmp://a.rtmp.youtube.com/live2/" + YouTubeKey + "\n" +
        "2026-12-20 21:30:07.000 [obs] " + KickKey + " / " + FacebookKey + "\n" +
        "2026-12-20 21:30:08.000 [app] rtmp://media.corillo.live/live/tea?secret=" + CorilloSecret + "\n" +
        "2026-12-20 21:30:09.000 [app] Authorization: Bearer " + StreamDeckToken + "\n" +
        "2026-12-20 21:30:10.000 [app] aviso a " + Webhook + "\n" +
        "2026-12-20 21:30:11.000 [app] Miniatura de C:\\Users\\Marcos Santiago\\Videos\\x.cube en PC-DE-MARCOS\n";

    [Fact]
    public void Informe_completo_sin_ningun_secreto()
    {
        var report = DiagnosticReport.Build("SP4-7K2Q", Input(NastyLog, "se cayó; mi clave es " + TwitchKey + " y mi correo marcos@ejemplo.com"), R("gatito"));
        string json = DiagnosticReport.ToJson(report);
        Clean(json, TwitchKey, YouTubeKey, KickKey, FacebookKey, CorilloSecret, StreamDeckToken, "AbCdEf-GhIjKl", "Marcos", "Santiago", "PC-DE-MARCOS", "marcos@ejemplo.com");
        // Y lo útil sigue ahí.
        Assert.Contains("\"codigo\": \"SP4-7K2Q\"", json);
        Assert.Contains("NVIDIA GeForce RTX 4070", json);
        Assert.Contains("32.0.15.6094", json);
        Assert.Contains("media.corillo.live/live/tea", json);
        Assert.Contains("se cayó", json);
        // Comprimido y vuelta: lo mismo.
        Assert.Equal(json, DiagnosticReport.Gunzip(DiagnosticReport.Gzip(json)));
    }

    [Fact]
    public void Solo_va_lo_que_se_marca()
    {
        var full = Input(NastyLog);
        var only = new ReportInput { AppVersion = full.AppVersion, Log = full.Log, System = full.System, Setup = full.Setup, Stats = full.Stats, IncludeLog = false, IncludeSetup = false };
        var o = DiagnosticReport.Build("SP4-AAAA", only, R());
        Assert.Null(o["registro"]);
        Assert.Null(o["configuracion"]);
        Assert.NotNull(o["equipo"]);
        Assert.NotNull(o["transmision"]);
        Assert.False(o["incluye"]!["registro"]!.GetValue<bool>());
    }

    [Fact]
    public void Nota_larga_se_recorta()
    {
        var o = DiagnosticReport.Build("SP4-AAAA", Input("x", new string('a', 5000)), R());
        Assert.Equal(DiagnosticReport.MaxNoteChars, o["que_paso"]!.GetValue<string>().Length);
    }

    [Fact]
    public void Codigo_corto_y_sin_letras_confusas()
    {
        for (int i = 0; i < 500; i++)
        {
            string c = ReportCode.New();
            Assert.Matches("^SP4-[2-9A-HJKMNP-TV-Z]{4}$", c);
            Assert.True(ReportCode.IsValid(c));
        }
        Assert.False(ReportCode.IsValid("SP4-0OIL"));
        Assert.False(ReportCode.IsValid("SP4-7K2"));
        Assert.False(ReportCode.IsValid(null));
    }

    [Fact]
    public void El_registro_grande_se_recorta_y_cabe()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sp4-informe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string log = Path.Combine(dir, "sp4.log");
            var sb = new StringBuilder();
            int i = 0;
            while (sb.Length < 5_200_000) sb.Append($"2026-12-20 21:30:{i % 60:00}.000 [obs] línea {i++} con acentos: ñandú\n");
            File.WriteAllText(log, sb.ToString());
            File.WriteAllText(Path.Combine(dir, "sp4.1.log"), "vieja\n");
            string tail = LogTail.Read(log)!;
            Assert.True(Encoding.UTF8.GetByteCount(tail) <= LogTail.DefaultMaxBytes + 200);
            Assert.EndsWith($"línea {i - 1} con acentos: ñandú\n", tail);
            Assert.DoesNotContain("vieja", tail); // el actual ya llenó el espacio
            Assert.DoesNotContain("\uFFFD", tail); // no partió una letra por la mitad
            var gz = DiagnosticReport.Gzip(DiagnosticReport.ToJson(DiagnosticReport.Build("SP4-AAAA", Input(tail), R())));
            Assert.True(gz.Length < DiagnosticReport.MaxCompressedBytes, $"{gz.Length} bytes comprimido");

            // Recién rotado: el actual es corto y se completa con el anterior.
            File.WriteAllText(log, "nueva\n");
            File.WriteAllText(Path.Combine(dir, "sp4.1.log"), "vieja\n");
            Assert.Equal("vieja\n----- (sigue en sp4.log) -----\nnueva\n", LogTail.Read(log));
            Assert.Null(LogTail.Read(Path.Combine(dir, "no-existe.log")));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class SessionMarkerTests
{
    static string NewDir() { string d = Path.Combine(Path.GetTempPath(), "sp4-marca-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    [Fact]
    public void Cerro_bien_no_hay_aviso()
    {
        string d = NewDir();
        SessionMarker.Write(d, new SessionInfo(100, DateTime.UtcNow, "4.0.0-beta.6"));
        SessionMarker.Clear(d, 100);
        Assert.Null(SessionMarker.FindUnclean(d, _ => false));
        Directory.Delete(d, true);
    }

    [Fact]
    public void Se_cayo_hay_aviso_con_la_version()
    {
        string d = NewDir();
        var t = new DateTime(2026, 12, 20, 21, 0, 0, DateTimeKind.Utc);
        SessionMarker.Write(d, new SessionInfo(100, t, "4.0.0-beta.6"));
        var found = SessionMarker.FindUnclean(d, _ => false);
        Assert.NotNull(found);
        Assert.Equal("4.0.0-beta.6", found!.Version);
        Assert.Equal(t, found.StartedUtc);
        Directory.Delete(d, true);
    }

    [Fact]
    public void Otra_copia_abierta_no_es_un_cierre()
    {
        string d = NewDir();
        SessionMarker.Write(d, new SessionInfo(100, DateTime.UtcNow, "x"));
        Assert.Null(SessionMarker.FindUnclean(d, s => s.Pid == 100));
        // Y al cerrar otra copia (pid 200) no se borra la marca de la que sigue abierta.
        SessionMarker.Clear(d, 200);
        Assert.True(File.Exists(Path.Combine(d, SessionMarker.FileName)));
        Directory.Delete(d, true);
    }

    [Fact]
    public void Marca_danada_cuenta_como_cierre()
    {
        string d = NewDir();
        File.WriteAllText(Path.Combine(d, SessionMarker.FileName), "{no es json");
        Assert.NotNull(SessionMarker.FindUnclean(d, _ => false));
        SessionMarker.Clear(d, 1);
        Assert.False(File.Exists(Path.Combine(d, SessionMarker.FileName)));
        Directory.Delete(d, true);
    }
}

public class ReportSenderTests
{
    sealed class Fake(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Calls;
        public byte[]? LastBody;
        public string? LastEncoding;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastBody = await request.Content!.ReadAsByteArrayAsync(ct);
            LastEncoding = string.Join(",", request.Content.Headers.ContentEncoding);
            return respond(request, Calls);
        }
    }

    static HttpResponseMessage Json(HttpStatusCode s, string body) => new(s) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    static readonly byte[] Body = DiagnosticReport.Gzip("{}");
    static Task<SendResult> Send(HttpMessageHandler h, string url = "https://api.corillo.live/api/sp4/informe") =>
        ReportSender.SendAsync(url, Body, "SP4-7K2Q", "StreamerPro4/prueba", h, TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(10));

    [Fact]
    public async Task Bien_a_la_primera()
    {
        var h = new Fake((_, _) => Json(HttpStatusCode.OK, "{\"ok\":true,\"codigo\":\"SP4-7K2Q\"}"));
        var r = await Send(h);
        Assert.True(r.Ok);
        Assert.Equal("SP4-7K2Q", r.Code);
        Assert.Equal(1, h.Calls);
        Assert.Equal("gzip", h.LastEncoding);
        Assert.Equal("{}", DiagnosticReport.Gunzip(h.LastBody!));
    }

    [Fact]
    public async Task El_servidor_puede_cambiar_el_codigo()
    {
        var h = new Fake((_, _) => Json(HttpStatusCode.OK, "{\"ok\":true,\"codigo\":\"SP4-9ZZZ\"}"));
        Assert.Equal("SP4-9ZZZ", (await Send(h)).Code);
    }

    [Fact]
    public async Task Reintenta_una_vez_si_falla_la_red()
    {
        var h = new Fake((_, n) => n == 1 ? throw new HttpRequestException("sin red") : Json(HttpStatusCode.OK, "{\"ok\":true,\"codigo\":\"SP4-7K2Q\"}"));
        var r = await Send(h);
        Assert.True(r.Ok);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task Solo_un_reintento()
    {
        var h = new Fake((_, _) => Json(HttpStatusCode.ServiceUnavailable, "caído"));
        var r = await Send(h);
        Assert.Equal(SendOutcome.ServerError, r.Outcome);
        Assert.Equal(503, r.Status);
        Assert.Equal(2, h.Calls);
    }

    [Fact]
    public async Task No_sigue_redirecciones_a_otro_servidor()
    {
        // Servidor real en la PC (el manejador de verdad, no uno de prueba): responde 307 hacia otro puerto.
        var otro = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); otro.Start();
        var srv = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); srv.Start();
        int otroPort = ((IPEndPoint)otro.LocalEndpoint).Port, port = ((IPEndPoint)srv.LocalEndpoint).Port;
        int llegaronAlOtro = 0;
        var aceptarOtro = Task.Run(async () => { try { using var c = await otro.AcceptTcpClientAsync(); Interlocked.Increment(ref llegaronAlOtro); } catch { } });
        var atender = Task.Run(async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                using var c = await srv.AcceptTcpClientAsync();
                var st = c.GetStream(); var buf = new byte[65536];
                await Task.Delay(100); _ = await st.ReadAsync(buf);
                var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:{otroPort}/robado\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                await st.WriteAsync(resp); await st.FlushAsync();
            }
        });
        var r = await ReportSender.SendAsync($"http://127.0.0.1:{port}/api/sp4/informe", new byte[] { 1, 2, 3 }, "SP4-7K2Q", "prueba",
            attemptTimeout: TimeSpan.FromSeconds(5), retryDelay: TimeSpan.Zero);
        await Task.Delay(300);
        otro.Stop(); srv.Stop();
        Assert.False(r.Ok);
        Assert.Equal(307, r.Status);
        Assert.Equal(0, llegaronAlOtro);
    }

    [Fact]
    public async Task Sin_reintento_si_ya_mando_muchos_o_es_grande()
    {
        var h = new Fake((_, _) => Json(HttpStatusCode.TooManyRequests, "{\"detail\":\"espera\"}"));
        Assert.Equal(SendOutcome.TooMany, (await Send(h)).Outcome);
        Assert.Equal(1, h.Calls);
        var h2 = new Fake((_, _) => Json(HttpStatusCode.RequestEntityTooLarge, ""));
        Assert.Equal(SendOutcome.TooBig, (await Send(h2)).Outcome);
        Assert.Equal(1, h2.Calls);
    }

    sealed class Slow : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task Se_acaba_el_tiempo_y_no_se_queda_colgado()
    {
        var h = new Slow();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = await Send(h);
        Assert.Equal(SendOutcome.Timeout, r.Outcome);
        Assert.Equal(2, h.Calls);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Respuesta_rara_no_es_exito()
    {
        var h = new Fake((_, _) => Json(HttpStatusCode.OK, "<html>portal del hotel</html>"));
        Assert.Equal(SendOutcome.ServerError, (await Send(h)).Outcome);
    }

    [Theory]
    [InlineData("http://api.corillo.live/api/sp4/informe")] // sin cifrar: no
    [InlineData("ftp://x")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Url_mala(string? url)
    {
        var h = new Fake((_, _) => Json(HttpStatusCode.OK, "{}"));
        Assert.Equal(SendOutcome.BadUrl, (await ReportSender.SendAsync(url, Body, "SP4-7K2Q", "x", h)).Outcome);
        Assert.Equal(0, h.Calls);
    }

    [Fact]
    public void Http_solo_a_la_misma_pc() => Assert.True(ReportSender.IsUsableUrl("http://127.0.0.1:8765/informe"));
}

public class SessionDiagnosticsTests
{
    [Fact]
    public void Pico_de_cuadros_perdidos_avisa_una_vez_por_minuto()
    {
        var w = new SpikeWatch();
        SpikeWatch.Result? last = null;
        // 10 s a 30 fps sin pérdidas: nada.
        for (int t = 0; t <= 10; t++) last = w.Add(SpikeWatch.Dropped, 0, 30, t) ?? last;
        Assert.Null(last);
        // 10 s perdiendo 3 por segundo (10 %): pico y aviso.
        SpikeWatch.Result? spike = null;
        for (int t = 11; t <= 21; t++) spike = w.Add(SpikeWatch.Dropped, 3, 30, t) ?? spike;
        Assert.NotNull(spike);
        Assert.True(spike!.Value.Alert);
        Assert.True(spike.Value.Bad >= 27);
        // Otro pico enseguida: cuenta, pero sin aviso (un aviso por minuto).
        SpikeWatch.Result? again = null;
        for (int t = 22; t <= 32; t++) again = w.Add(SpikeWatch.Dropped, 3, 30, t) ?? again;
        Assert.NotNull(again);
        Assert.False(again!.Value.Alert);
    }

    [Fact]
    public void Poquitos_cuadros_no_son_pico()
    {
        var w = new SpikeWatch();
        for (int t = 0; t <= 30; t++) Assert.Null(w.Add(SpikeWatch.Lagged, t % 10 == 0 ? 1 : 0, 60, t));
    }

    [Fact]
    public void Resumen_con_los_ultimos_eventos()
    {
        var d = new SessionDiagnostics(new DateTime(2026, 12, 20, 20, 0, 0));
        d.StreamStarted();
        d.Reconnecting();
        d.StreamEnded(10 * 1048576UL, 1000, 25, TimeSpan.FromMinutes(3));
        d.Spike(SpikeWatch.Dropped, 40);
        for (int i = 0; i < 60; i++) d.Add(i % 2 == 0 ? "error" : "aviso", $"evento {i}");
        var j = d.ToJson(new DateTime(2026, 12, 20, 20, 30, 0));
        Assert.Equal(1, j["transmisiones"]!.GetValue<int>());
        Assert.Equal(1, j["reconexiones"]!.GetValue<int>());
        Assert.Equal(2.5, j["perdidos_pct"]!.GetValue<double>());
        Assert.Equal(40, j["peor_pico_10s"]!["perdidos_red"]!.GetValue<int>());
        Assert.Equal(30, j["errores"]!.GetValue<int>());
        var ev = j["eventos"]!.AsArray();
        Assert.Equal(SessionDiagnostics.MaxEvents, ev.Count);
        Assert.Equal("evento 59", ev[^1]!["texto"]!.GetValue<string>()); // los más nuevos se quedan
    }
}
