using System.Diagnostics;
using System.Text.Json;
using StreamerPro4.Chat;

// ChatLector <canal o enlace> <segundos> [salida.json] [canal de Corillo]: lee el chat y cuenta; guarda los últimos mensajes visibles.
if (args.Length < 2 || TwitchIrc.Channel(args[0]) is not { } channel || !int.TryParse(args[1], out int seconds) || seconds is < 1 or > 3600)
{
    Console.Error.WriteLine("Uso: ChatLector <canal de Twitch> <segundos> [salida.json]");
    return 2;
}
var feed = new ChatFeed(new ChatFilter());
var reader = new TwitchReader(channel, feed);
var clock = Stopwatch.StartNew();
reader.StateChanged += s => Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s  {s}");
using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
var corillo = args.Length > 3 && CorilloReader.IsChannel(args[3]) ? new CorilloReader(args[3], feed) : null;
if (corillo != null) corillo.StateChanged += s => Console.WriteLine($"{clock.Elapsed.TotalSeconds:0.0} s  Corillo {s}");
await Task.WhenAll(reader.RunAsync(stop.Token), corillo?.RunAsync(stop.Token) ?? Task.CompletedTask);
using var me = Process.GetCurrentProcess();
Console.WriteLine($"{channel}: estado {reader.State}, cambios {feed.Version}, escondidos {feed.Hidden}, visibles {feed.Snapshot().Count}, "
    + $"CPU {me.TotalProcessorTime.TotalMilliseconds:0} ms, memoria {me.WorkingSet64 / 1048576} MB");
if (args.Length > 2) File.WriteAllText(args[2], JsonSerializer.Serialize(feed.Snapshot(), new JsonSerializerOptions { WriteIndented = true }));
return 0;
