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

var res = await ControlClient.SendAsync(port, token, parsed.Request!, TimeSpan.FromSeconds(15));
// TERMINAR pide dos toques (lo exige SP4). «--seguro» es el segundo: se manda otra vez con el código que dio.
if (parsed.Request!["comando"]?.ToString() == ControlProtocol.Commands.LiveStop && res.Outcome == ControlClient.Outcome.Refused
    && res.Reply?["error"]?.ToString() == ControlProtocol.Errors.Confirm && res.Reply["confirmacion"] is { } code)
{
    var again = new System.Text.Json.Nodes.JsonObject { ["comando"] = ControlProtocol.Commands.LiveStop, ["confirmacion"] = code.ToString() };
    res = await ControlClient.SendAsync(port, token, again, TimeSpan.FromSeconds(15));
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
