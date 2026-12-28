// mover <carpeta obs> <corte|mover> <segundos> <semilla> <vertical si|no> <grabar.mkv|-> <carpeta con juego.mp4, juego2.mp4, camara.mp4, camara2.mp4|->
// Cambia de escena sin parar, a veces a mitad del cambio anterior. Con «-» las fuentes son colores planos: la cámara es magenta puro,
// para poder medir en la grabación que está en todos los cuadros y no brinca (revisar.py).
using System.Diagnostics;
using StreamerPro4.Obs;

if (args[1] == "real") { int c = await Real.Run(args[0], args[2..]); Console.Out.Flush(); Environment.Exit(c); }
if (args[1] == "audio") await Audio.Run(args[0], args[2], args[3], args[4]);
if (args[1] == "duro") { ObsEngine.Log += (l, m) => { if (l <= ObsLogLevel.Error || m.Contains("leak") || m.Contains("Double")) Console.WriteLine("  libobs: " + m); }; int bad = await Duro.Run(args[0], args[2], args.Length > 3 ? args[3] : null); Console.Out.Flush(); return bad > 0 ? 1 : 0; }
string obs = args[0], mode = args[1]; int seconds = int.Parse(args[2]); var rnd = new Random(int.Parse(args[3]));
bool vertical = args[4] == "si"; string rec = args[5], media = args[6];
int warnings = 0;
ObsEngine.Log += (l, m) => { if (l <= ObsLogLevel.Warning && Interlocked.Increment(ref warnings) <= (Environment.GetEnvironmentVariable("AVISOS") == "si" ? 9999 : 5)) Console.WriteLine($"  aviso: {m}"); };
var engine = new ObsEngine(obs);
await engine.StartAsync(new VideoSettings(1920, 1080, 60));
ObsSource Src(string name, long color, int w, int h) => (media == "-"
    ? ObsSource.Create(engine, "color_source", name, new ObsSettings { ["color"] = color, ["width"] = (long)w, ["height"] = (long)h })
    : ObsSource.Create(engine, "ffmpeg_source", name, new ObsSettings { ["local_file"] = Path.Combine(media, name + ".mp4"), ["looping"] = true, ["is_local_file"] = true, ["close_when_inactive"] = false, ["restart_on_activate"] = false, ["hw_decode"] = true }))!;
var cam = Src("camara", 0xFFFF00FF, 1280, 720); var cam2 = Src("camara2", 0xFF00FF00, 1280, 720);
var game = Src("juego", 0xFF804020, 1920, 1080); var game2 = Src("juego2", 0xFF205080, 1920, 1080);
var canvas = vertical ? ObsCanvas.Create(engine, "v", 1080, 1920, 60, false) : null;

Layout Make(string name, bool v, params (string K, ObsSource S, Box B)[] p)
{
    var scene = v ? canvas!.CreateScene(name)! : ObsScene.Create(engine, name);
    foreach (var x in p) scene.Add(x.S, false)!.SetBox(x.B.X, x.B.Y, x.B.W, x.B.H, true);
    return new Layout(name, p.Select(x => new Piece(x.K, x.S, x.B)).ToList(), scene);
}
var full = new Box(0, 0, 1920, 1080);
var H = new[]
{
    Make("sola", false, ("cam", cam, full)),
    Make("juego", false, ("juego", game, full), ("cam", cam, new Box(1400, 60, 480, 270))),
    Make("dos", false, ("cam", cam, new Box(40, 280, 900, 506)), ("cam2", cam2, new Box(980, 280, 900, 506))),
    Make("juego2", false, ("juego2", game2, full), ("cam", cam, new Box(40, 770, 480, 270))),
};
var fullV = new Box(0, 0, 1080, 1920);
var V = !vertical ? null : new[]
{
    Make("sola v", true, ("cam", cam, new Box(0, 656, 1080, 608))),
    Make("juego v", true, ("juego", game, new Box(0, 700, 1080, 608)), ("cam", cam, new Box(0, 60, 1080, 608))),
    Make("dos v", true, ("cam", cam, new Box(0, 300, 1080, 608)), ("cam2", cam2, new Box(0, 1000, 1080, 608))),
    Make("juego2 v", true, ("juego2", game2, new Box(0, 0, 1080, 608)), ("cam", cam, new Box(270, 1500, 540, 304))),
};
var mh = new Mover(engine, null, 1920, 1080, 0.55); var mv = vertical ? new Mover(engine, canvas, 1080, 1920, 0.55) : null;
mh.Cut(H[0]); mv?.Cut(V![0]);
Thread.Sleep(media == "-" ? 800 : 2500);

ObsRecorder? r = null;
if (rec != "-") { r = new ObsRecorder(engine); if (!r.Start(new RecordRequest { FilePath = rec, Quality = 14 })) Console.WriteLine("NO GRABÓ"); Thread.Sleep(500); }
var before = engine.GetRenderStats(); var cpu0 = Process.GetCurrentProcess().TotalProcessorTime; var sw = Stopwatch.StartNew();
double frameMs = 0, worstFrameMs = 0; int samples = 0, switches = 0, wrong = 0, cur = 0;
long mem0 = Process.GetCurrentProcess().PrivateMemorySize64;
while (sw.Elapsed.TotalSeconds < seconds)
{
    int next = media == "-" ? (cur + 1 + rnd.Next(3)) % 4 : (cur + 1) % 4; cur = next;
    if (mode == "mover") { mh.Go(H[next]); mv?.Go(V![next]); } else { mh.Cut(H[next]); mv?.Cut(V![next]); }
    switches++;
    Thread.Sleep(media != "-" && Environment.GetEnvironmentVariable("RAPIDO") != "si" ? 1900 : rnd.Next(10) < 4 ? rnd.Next(1, 450) : rnd.Next(620, 850));
    double f = engine.AverageFrameTimeMs(); frameMs += f; samples++; worstFrameMs = Math.Max(worstFrameMs, f);
}
double secs = sw.Elapsed.TotalSeconds; var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0; var after = engine.GetRenderStats();
Thread.Sleep(900);
if (mh.Busy || mv?.Busy == true) { Console.WriteLine("SE QUEDÓ A MITAD"); wrong++; }
r?.Stop(); Thread.Sleep(r == null ? 0 : 800);
// ¿Cada escena queda idéntica a como la deja un corte?
if (media == "-") foreach (var i in new[] { 0, 1, 2, 3 })
{
    mh.Go(H[i]); Thread.Sleep(800); var a = engine.GrabCanvas(); mh.Cut(H[i]); Thread.Sleep(80); var b = engine.GrabCanvas();
    if (a == null || b == null || !a.Value.Rgba.AsSpan().SequenceEqual(b.Value.Rgba)) { wrong++; Console.WriteLine($"DISTINTA: {H[i].Name}"); }
}
double us(long t) => t * 1e6 / Stopwatch.Frequency;
long mem = Process.GetCurrentProcess().PrivateMemorySize64;
Console.WriteLine($"RESULTADO {mode} vertical={args[4]} semilla={args[3]}: {switches} cambios en {secs:0} s, terminados {mh.Finished}, a mitad {mh.Interrupted}, mal {wrong} · " +
    $"cuadros {after.TotalRendered - before.TotalRendered}, atrasados {after.LaggedFrames - before.LaggedFrames}, saltados {after.SkippedFrames - before.SkippedFrames} · " +
    $"dibujar un cuadro {frameMs / Math.Max(1, samples):0.00} ms (peor {worstFrameMs:0.00}) · mover {us(mh.TickTicks) / Math.Max(1, mh.Ticks):0.0} us/cuadro (peor {us(mh.WorstTick):0}, de más de 2 ms: {mh.Slow} de {mh.Ticks}) · empezar peor {mh.WorstStartMs:0.0} ms · " +
    $"CPU {cpu.TotalSeconds / secs * 100:0.0} % de un núcleo · memoria {(mem - mem0) / 1048576.0:+0;-0} MB · avisos {warnings}");
Console.Out.Flush();
mv?.Dispose(); mh.Dispose();
int left = ObsEngine.LiveSourceNames().Count(n => n.StartsWith("sp4-mover"));
Console.WriteLine($"escenas temporales sin soltar: {left}");
Console.Out.Flush();
Environment.Exit(wrong + left > 0 ? 1 : 0);
return 0;
