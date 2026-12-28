// tls-doble <carpeta obs> <puerto> <segundos> <turno si|no> <hilos de carga> <salidas>
// Arranca varias salidas a la vez por RTMPS, muchas veces (2 = horizontal y vertical; con más, el choque sale más a menudo). El certificado tiene que ser de una raíz que
// Windows acepte (la instala el flujo en la máquina desechable de GitHub): si no, el saludo se corta a la mitad y no se prueba
// nada (sale con 2). El fallo que se busca es «TLS_Connect failed». Sale con 1 si hubo alguno con turno.
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using StreamerPro4.Obs;

string obs = args[0], port = args[1];
int seconds = int.Parse(args[2]), load = int.Parse(args[4]), outputs = int.Parse(args[5]);
ObsStream.OneTlsAtATime = args[3] == "si";
for (int i = 0; i < load; i++)
    new Thread(() => { double z = 1; while (true) z = Math.Sqrt(z + 1); }) { IsBackground = true }.Start();

var seen = new ConcurrentDictionary<string, int>();
void Count(string k) => seen.AddOrUpdate(k, 1, (_, n) => n + 1);
ObsEngine.Log += (_, m) =>
{
    var x = Regex.Match(m, @"TLS_Connect failed: \S+|Cert verify failed");
    if (x.Success) Count(x.Value);
};
var engine = new ObsEngine(obs);
await engine.StartAsync(new VideoSettings(640, 360, 10));
StreamRequest Req(string tag) => new()
{
    Server = $"rtmps://localhost:{port}/x", StreamKey = "prueba", EncoderPreference = "x264", X264Preset = "ultrafast", Reconnect = false, Tag = tag,
};
var streams = Enumerable.Range(0, outputs).Select(_ => new ObsStream(engine)).ToArray();
void WaitEnd(ObsStream s)
{
    var until = DateTime.UtcNow.AddSeconds(40);
    while (DateTime.UtcNow < until)
    {
        if (s.Events.TryDequeue(out var ev) && ev.Kind == StreamEventKind.Stopped) return;
        Thread.Sleep(2);
    }
    Count("sin respuesta");
}
int rounds = 0;
var end = DateTime.UtcNow.AddSeconds(seconds);
while (DateTime.UtcNow < end)
{
    foreach (var s in streams) s.Events.Clear();
    var starts = streams.Select((s, i) => new Thread(() => { if (!s.Start(Req("-" + i))) Count("no arrancó"); })).ToList();
    starts.ForEach(t => t.Start());
    starts.ForEach(t => t.Join());
    foreach (var s in streams) WaitEnd(s);
    rounds++;
}
int bad = seen.Sum(x => x.Value);
Console.WriteLine($"RESULTADO turno={args[3]} carga={load} salidas={outputs}: {rounds} tandas, {rounds * outputs} conexiones, {bad} fallas · {string.Join(" · ", seen.OrderBy(x => x.Key).Select(x => $"{x.Key} x{x.Value}"))}");
Console.Out.Flush();
bool reached = !seen.ContainsKey("Cert verify failed");
Environment.Exit(!reached ? 2 : ObsStream.OneTlsAtATime && bad > 0 ? 1 : 0);
