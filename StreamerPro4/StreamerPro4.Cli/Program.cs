using System.Text;
using StreamerPro4.Core.Control;

// sp4: un comando al control local de Streamer Pro 4 y su respuesta. Códigos de salida en CliCommands.HelpText.
Console.OutputEncoding = Encoding.UTF8;
var parsed = CliCommands.Parse(args);
if (parsed.Help != null) { Console.WriteLine(parsed.Help); return 0; }
if (parsed.UsageError != null) { Console.Error.WriteLine(parsed.UsageError); return 2; }

var o = parsed.Options;
var saved = ControlClient.FromSettings();
string? envToken = Environment.GetEnvironmentVariable("SP4_TOKEN");
string? token = o.Token ?? (string.IsNullOrEmpty(envToken) ? saved?.Token : envToken);
if (string.IsNullOrEmpty(token))
{
    if (!o.Quiet) Console.Error.WriteLine(saved is { Enabled: false }
        ? "El control local está apagado: prende «Control local» en Streamer Pro → Ajustes → Stream Deck y botoneras."
        : "No encuentro el token. Prende «Control local» en Streamer Pro → Ajustes → Stream Deck y botoneras, o usa --token.");
    return 4;
}
int port = o.Port ?? saved?.Port ?? ControlProtocol.DefaultPort;

bool stop = parsed.Request!["comando"]?.ToString() == ControlProtocol.Commands.LiveStop;
var gate = new StopConfirmFile(port);
// TERMINAR: el segundo «sp4 terminar» lleva el código que SP4 le dio al primero (si no venció).
if (stop && gate.Take(DateTimeOffset.UtcNow) is { } pending) parsed.Request["confirmacion"] = pending;
var res = await ControlClient.SendAsync(port, token, parsed.Request, TimeSpan.FromSeconds(15));
if (stop && res.Outcome == ControlClient.Outcome.Refused && res.Reply?["error"]?.ToString() == ControlProtocol.Errors.Confirm
    && res.Reply["confirmacion"]?.ToString() is { Length: > 0 } code)
{
    int secs = res.Reply["segundos"] is System.Text.Json.Nodes.JsonValue sv && sv.TryGetValue(out int n) && n > 0 ? n : 5;
    gate.Save(code, DateTimeOffset.UtcNow.AddSeconds(secs));
    if (!o.Quiet && !o.Json) { Console.Error.WriteLine($"¿Terminar la transmisión? Para terminar, corre «sp4 terminar» otra vez antes de {secs} s."); return 1; }
}
if (o.Json && res.Reply != null) Console.WriteLine(res.Reply.ToJsonString());
else if (!o.Quiet)
{
    if (res.Reply != null) (res.Outcome == ControlClient.Outcome.Ok ? Console.Out : Console.Error).WriteLine(CliCommands.Describe(parsed.Request!, res.Reply));
    else Console.Error.WriteLine(res.Error);
}
return res.Outcome switch
{
    ControlClient.Outcome.Ok => 0,
    ControlClient.Outcome.Refused => 1,
    ControlClient.Outcome.BadToken => 4,
    _ => 3,
};
