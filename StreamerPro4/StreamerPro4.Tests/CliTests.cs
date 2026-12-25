using System.Text.Json.Nodes;
using StreamerPro4.Core.Control;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>El comando «sp4»: lo que se escribe → el comando del protocolo, y de punta a punta con el servidor real.</summary>
public class CliTests
{
    static JsonObject Req(params string[] a)
    {
        var p = CliCommands.Parse(a);
        Assert.Null(p.UsageError);
        Assert.NotNull(p.Request);
        return p.Request!;
    }

    static string Bad(params string[] a)
    {
        var p = CliCommands.Parse(a);
        Assert.Null(p.Request);
        Assert.NotNull(p.UsageError);
        return p.UsageError!;
    }

    [Fact]
    public void Sin_nada_o_ayuda_enseña_la_ayuda()
    {
        Assert.Equal(CliCommands.HelpText, CliCommands.Parse(Array.Empty<string>()).Help);
        Assert.Equal(CliCommands.HelpText, CliCommands.Parse(new[] { "ayuda" }).Help);
        Assert.Equal(CliCommands.HelpText, CliCommands.Parse(new[] { "--help" }).Help);
    }

    [Theory]
    [InlineData("estado", "estado")]
    [InlineData("marcador", "marcador")]
    [InlineData("clip", "clip")]
    [InlineData("captura", "captura")]
    [InlineData("pausa", "grabar.pausa")]
    [InlineData("vivo", "vivo.iniciar")]
    [InlineData("grabar", "grabar.alternar")]
    [InlineData("mic", "mic.alternar")]
    [InlineData("clips", "clips.alternar")]
    public void Palabras_simples(string word, string command)
    {
        var r = Req(word);
        Assert.Equal(command, r["comando"]!.ToString());
        Assert.True(ControlProtocol.Commands.All.Contains(command));
    }

    [Fact]
    public void Escena_con_espacios_sin_comillas()
    {
        Assert.Equal("Solo cámara", Req("escena", "Solo", "cámara")["escena"]!.ToString());
        Assert.Contains("Falta", Bad("escena"));
    }

    [Fact]
    public void Mic_grabar_y_clips_con_su_acción()
    {
        Assert.Equal("mic.silenciar", Req("mic", "silenciar")["comando"]!.ToString());
        Assert.Equal("mic.activar", Req("mic", "activar")["comando"]!.ToString());
        var m = Req("mic", "--canal", "Discord");
        Assert.Equal("Discord", m["canal"]!.ToString());
        Assert.Equal("grabar.iniciar", Req("grabar", "iniciar")["comando"]!.ToString());
        Assert.Equal("grabar.parar", Req("grabar", "parar")["comando"]!.ToString());
        Assert.Equal("clips.apagar", Req("clips", "apagar")["comando"]!.ToString());
        Bad("mic", "subir");
        Bad("grabar", "mañana");
    }

    [Fact]
    public void Volumen_revisa_los_dB()
    {
        var v = Req("volumen", "Juego", "-3");
        Assert.Equal("Juego", v["canal"]!.ToString());
        Assert.Equal(-3.0, v["paso_db"]!.GetValue<double>());
        Assert.Equal(2.5, Req("volumen", "Juego", "2,5")["paso_db"]!.GetValue<double>());
        Bad("volumen", "Juego", "0");
        Bad("volumen", "Juego", "25");
        Bad("volumen", "Juego", "mucho");
        Bad("volumen", "Juego");
    }

    [Fact]
    public void Fuente_con_nombre_de_varias_palabras_y_acción_al_final()
    {
        var f = Req("fuente", "Cámara", "de", "Loan", "ocultar", "--escena", "Juego");
        Assert.Equal("fuente.ocultar", f["comando"]!.ToString());
        Assert.Equal("Cámara de Loan", f["fuente"]!.ToString());
        Assert.Equal("Juego", f["escena"]!.ToString());
        Assert.Equal("fuente.alternar", Req("fuente", "Cámara")["comando"]!.ToString());
        Bad("fuente");
        Bad("fuente", "ocultar");
    }

    [Fact]
    public void Terminar_es_el_comando_de_terminar_y_no_acepta_seguro()
    {
        Assert.Equal("vivo.terminar", Req("terminar")["comando"]!.ToString());
        Assert.Contains("No conozco", Bad("terminar", "--seguro"));
    }

    [Fact]
    public void El_código_del_primer_toque_vale_una_vez_y_hasta_que_vence()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sp4-stop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var g = new StopConfirmFile(4466, dir);
            var t0 = DateTimeOffset.UtcNow;
            Assert.Null(g.Take(t0));
            g.Save("abc", t0.AddSeconds(5));
            Assert.Equal("abc", g.Take(t0.AddSeconds(2)));
            Assert.Null(g.Take(t0.AddSeconds(3)));            // de un solo uso
            g.Save("def", t0.AddSeconds(5));
            Assert.Null(g.Take(t0.AddSeconds(6)));            // vencido
            Assert.Null(new StopConfirmFile(5000, dir).Take(t0)); // otro puerto, otro archivo
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Enviar_JSON_crudo_sin_su_id()
    {
        var r = Req("enviar", """{"id":5,"comando":"escena","escena":"Juego"}""");
        Assert.Equal("escena", r["comando"]!.ToString());
        Assert.Null(r["id"]);
        Bad("enviar", "no es json");
        Bad("enviar", """{"escena":"x"}""");
    }

    [Fact]
    public void Lo_que_sobra_o_no_existe_es_error()
    {
        Assert.Contains("Sobra", Bad("clip", "ahora"));
        Assert.Contains("No conozco", Bad("bailar"));
        Assert.Contains("No conozco", Bad("clip", "--rapido"));
        Bad("estado", "--puerto", "80");
    }

    [Fact]
    public void Opciones()
    {
        var p = CliCommands.Parse(new[] { "--puerto", "5000", "--token", "abc", "--json", "--silencio", "estado" });
        Assert.Equal(5000, p.Options.Port);
        Assert.Equal("abc", p.Options.Token);
        Assert.True(p.Options.Json);
        Assert.True(p.Options.Quiet);
    }

    [Fact]
    public void Describe_dice_lo_importante()
    {
        var bad = new JsonObject { ["ok"] = false, ["error"] = "no_encontrado", ["mensaje"] = "No hay una escena «X».", ["escenas"] = new JsonArray("Principal", "Juego") };
        Assert.Equal("No: No hay una escena «X». Escenas: Principal, Juego", CliCommands.Describe(Req("escena", "X"), bad));
        var mark = new JsonObject { ["ok"] = true, ["marcador"] = 3, ["hora"] = "00:12:34" };
        Assert.Equal("Marcador 3 · 00:12:34", CliCommands.Describe(Req("marcador"), mark));
        var st = new JsonObject { ["ok"] = true, ["estado"] = new JsonObject { ["vivo"] = "en_vivo", ["en_vivo"] = true, ["grabando"] = true, ["escena"] = "Juego", ["mic_silenciado"] = false, ["kbps"] = 6000, ["perdidos"] = 0 } };
        Assert.Equal("EN VIVO · grabando · escena Juego · mic abierto · 6000 kbps, 0 perdidos", CliCommands.Describe(Req("estado"), st));
        Assert.Equal("Listo (ya estaba así)", CliCommands.Describe(Req("grabar", "iniciar"), new JsonObject { ["ok"] = true, ["ya"] = true }));
    }

    sealed class Handler : IControlHandler
    {
        public string AppVersion => "4.0.0-prueba";
        public bool Stopped;
        public Task<ControlReply> HandleAsync(ControlRequest r, CancellationToken ct) => Task.FromResult(r.Command switch
        {
            "vivo.terminar" when r.GetString("confirmacion") == "c0d1g0" => Stop(r),
            "vivo.terminar" => ControlReply.Fail(r.Id, ControlProtocol.Errors.Confirm, "¿Terminar?", new JsonObject { ["confirmacion"] = "c0d1g0", ["segundos"] = 5 }),
            "escena" when r.GetString("escena") == "Juego" => ControlReply.Success(r.Id, new JsonObject { ["escena"] = "Juego" }),
            "escena" => ControlReply.Fail(r.Id, ControlProtocol.Errors.NotFound, "No hay esa escena."),
            _ => ControlReply.Success(r.Id),
        });
        ControlReply Stop(ControlRequest r) { Stopped = true; return ControlReply.Success(r.Id); }
    }

    [Fact]
    public async Task De_punta_a_punta_con_el_servidor_real()
    {
        string token = ControlAuth.NewToken();
        await using var s = new ControlServer(0, token, new Handler());
        s.Start();
        s.Publish("""{"tipo":"estado","listo":true}""");   // SP4 manda el estado al conectar: el cliente lo salta

        var ok = await ControlClient.SendAsync(s.Port, token, Req("escena", "Juego"), TimeSpan.FromSeconds(10));
        Assert.Equal(ControlClient.Outcome.Ok, ok.Outcome);
        Assert.Equal("Juego", ok.Reply!["escena"]!.ToString());

        var no = await ControlClient.SendAsync(s.Port, token, Req("escena", "Otra"), TimeSpan.FromSeconds(10));
        Assert.Equal(ControlClient.Outcome.Refused, no.Outcome);

        var badToken = await ControlClient.SendAsync(s.Port, "malo", Req("clip"), TimeSpan.FromSeconds(10));
        Assert.Equal(ControlClient.Outcome.BadToken, badToken.Outcome);

        // TERMINAR: el primer envío no termina (SP4 da el código); el segundo con el código sí.
        var h = new Handler();
        await using (var s2 = new ControlServer(0, token, h))
        {
            s2.Start();
            var first = await ControlClient.SendAsync(s2.Port, token, Req("terminar"), TimeSpan.FromSeconds(10));
            Assert.Equal(ControlProtocol.Errors.Confirm, first.Reply!["error"]!.ToString());
            Assert.False(h.Stopped);
            var second = Req("terminar"); second["confirmacion"] = first.Reply["confirmacion"]!.ToString();
            Assert.Equal(ControlClient.Outcome.Ok, (await ControlClient.SendAsync(s2.Port, token, second, TimeSpan.FromSeconds(10))).Outcome);
            Assert.True(h.Stopped);
        }

        int closed = s.Port;
        await s.StopAsync();
        var off = await ControlClient.SendAsync(closed, token, Req("clip"), TimeSpan.FromSeconds(10));
        Assert.Equal(ControlClient.Outcome.NoConnection, off.Outcome);
    }

    [Fact]
    public void Lee_puerto_y_control_de_los_ajustes_sin_escribirlos()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sp4-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Null(ControlClient.FromSettings(dir));
            string f = Path.Combine(dir, "ajustes.json");
            File.WriteAllText(f, """{"RemoteControl":true,"RemoteControlPort":5123,"ProtectedRemoteToken":""}""");
            var before = File.GetLastWriteTimeUtc(f);
            var r = ControlClient.FromSettings(dir);
            Assert.Equal((5123, "", true), r);
            File.WriteAllText(f, """{"RemoteControlPort":80}""");
            Assert.Equal((ControlProtocol.DefaultPort, "", false), ControlClient.FromSettings(dir));
            File.WriteAllText(f, "{dañado");
            Assert.Null(ControlClient.FromSettings(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}
