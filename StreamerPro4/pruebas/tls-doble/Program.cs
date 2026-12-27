// tls-doble <carpeta obs> <puerto> <segundos> <turno si|no> <hilos de carga>
// Arranca el horizontal y el vertical a la vez por RTMPS, muchas veces. El certificado tiene que ser de una raíz que
// Windows acepte (la instala el flujo en la máquina desechable de GitHub): si no, el saludo se corta a la mitad y no se prueba
// nada (sale con 2). El fallo que se busca es «TLS_Connect failed». Sale con 1 si hubo alguno con turno.
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using StreamerPro4.Obs;

string obs = args[0], port = args[1];
int seconds = int.Parse(args[2]), load = int.Parse(args[4]);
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
var h = new ObsStream(engine);
var v = new ObsStream(engine);
void WaitEnd(ObsStream s)
{
    var until = DateTime.UtcNow.AddSeconds(15);
    while (DateTime.UtcNow < until)
    {
        if (s.Events.TryDequeue(out var ev) && ev.Kind == StreamEventKind.Stopped) return;
        Thread.Sleep(2);
    }
    Count("sin respuesta");
}
int pairs = 0;
var end = DateTime.UtcNow.AddSeconds(seconds);
while (DateTime.UtcNow < end)
{
    h.Events.Clear(); v.Events.Clear();
    Task.WaitAll(Task.Run(() => h.Start(Req(""))), Task.Run(() => v.Start(Req("-v"))));
    WaitEnd(h); WaitEnd(v);
    pairs++;
}
int bad = seen.Sum(x => x.Value);
Console.WriteLine($"RESULTADO turno={args[3]} carga={load}: {pairs} salidas dobles, {bad} fallas · {string.Join(" · ", seen.OrderBy(x => x.Key).Select(x => $"{x.Key} x{x.Value}"))}");
Console.Out.Flush();
bool reached = !seen.ContainsKey("Cert verify failed");
Environment.Exit(!reached ? 2 : ObsStream.OneTlsAtATime && bad > 0 ? 1 : 0);
