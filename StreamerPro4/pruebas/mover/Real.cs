using System.Diagnostics;
using StreamerPro4.Obs;

/// <summary>Con la cámara y un juego de verdad. El juego se captura por su ventana (WGC): sin meterse en el juego y sin grabar el escritorio.</summary>
static class Real
{
    /// <summary>real lista · real &lt;corte|mover&gt; &lt;segundos&gt; &lt;parte del nombre de la cámara&gt; &lt;exe del juego&gt; &lt;grabar.mkv&gt;</summary>
    public static async Task<int> Run(string obs, string[] a)
    {
        var engine = new ObsEngine(obs); await engine.StartAsync(new VideoSettings(1920, 1080, 60));
        var probe = ObsSource.Create(engine, "window_capture", "ventanas", new ObsSettings { ["method"] = 2L })!;
        var windows = probe.GetListItems("window");
        if (a[0] == "lista") { foreach (var w in windows) Console.WriteLine($"ventana: {w.Name}"); Console.Out.Flush(); return 0; } // no prende la cámara
        if (a[0] == "foto") // un solo cuadro de la ventana, para saber en qué pantalla está el juego
        {
            var w0 = windows.FirstOrDefault(w => $"{w.Value}".Contains(a[1], StringComparison.OrdinalIgnoreCase)); if (w0 == null) { Console.WriteLine("NO ESTÁ"); return 2; }
            var shot = ObsSource.Create(engine, "window_capture", "foto", new ObsSettings { ["window"] = w0.Value, ["method"] = 2L, ["cursor"] = false, ["priority"] = 2L })!;
            using var sc = ObsScene.Create(engine, "foto")!; using var it = sc.Add(shot, true); sc.SetAsProgram(); Thread.Sleep(2500);
            if (engine.GrabCanvas() is { } g) { File.WriteAllBytes(a[2], g.Rgba); Console.WriteLine($"FOTO {g.W} {g.H} juego {shot.Width}x{shot.Height}"); }
            shot.Dispose(); probe.Dispose(); return 0;
        }
        string mode = a[0]; int secs = int.Parse(a[1]);
        var win = windows.FirstOrDefault(w => $"{w.Value}".Contains(a[3], StringComparison.OrdinalIgnoreCase));
        bool clip = File.Exists(a[3]); // un video de fondo en vez del juego: no captura ninguna ventana
        if (win == null && !clip) { Console.WriteLine("NO ENCONTRÉ EL JUEGO"); return 2; }
        var cp = ObsSource.Create(engine, "dshow_input", "cámaras", new ObsSettings { ["active"] = false })!;
        var dev = cp.GetListItems("video_device_id").FirstOrDefault(d => d.Name.Contains(a[2], StringComparison.OrdinalIgnoreCase)); cp.Dispose();
        if (dev == null) { Console.WriteLine("NO ENCONTRÉ LA CÁMARA"); return 2; }
        var cam = ObsSource.Create(engine, "dshow_input", "cámara", new ObsSettings { ["video_device_id"] = $"{dev.Value}", ["deactivate_when_not_showing"] = false })!;
        var game = clip ? ObsSource.Create(engine, "ffmpeg_source", "fondo", new ObsSettings { ["local_file"] = a[3], ["looping"] = true })! : ObsSource.Create(engine, "window_capture", "juego", new ObsSettings { ["window"] = $"{win!.Value}", ["method"] = 2L, ["cursor"] = false, ["priority"] = 2L })!;
        var full = new Box(0, 0, 1920, 1080);
        Layout Make(string n, params Piece[] p) { var s = ObsScene.Create(engine, n); foreach (var x in p) { using var it = s.Add(x.Source, false)!; it.SetBox(x.Box.X, x.Box.Y, x.Box.W, x.Box.H, true); } return new Layout(n, p, s); }
        var S = new[] { Make("sola", new Piece("cam", cam, full)), Make("juego", new Piece("j", game, full), new Piece("cam", cam, new Box(1400, 60, 480, 270))), Make("abajo", new Piece("j", game, full), new Piece("cam", cam, new Box(40, 770, 480, 270))) };
        var m = new Mover(engine, null, 1920, 1080, 0.55); m.Cut(S[0]); Thread.Sleep(4000);
        Console.WriteLine($"cámara {cam.Width}x{cam.Height}, juego {game.Width}x{game.Height}");
        var r = new ObsRecorder(engine); if (!r.Start(new RecordRequest { FilePath = a[4], Quality = 18 })) Console.WriteLine("NO GRABÓ"); Thread.Sleep(700);
        var s0 = engine.GetRenderStats(); double f = 0, worst = 0; int n = 0, i = 0; var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < secs) { var to = S[++i % 3]; if (mode == "mover") m.Go(to); else m.Cut(to); Thread.Sleep(i % 7 == 6 ? 300 : 1700); double x = engine.AverageFrameTimeMs(); f += x; n++; worst = Math.Max(worst, x); }
        var s1 = engine.GetRenderStats(); Thread.Sleep(800); r.Stop(); Thread.Sleep(600); r.Dispose();
        Console.WriteLine($"REAL {mode}: {i} cambios, cuadros {s1.TotalRendered - s0.TotalRendered}, atrasados {s1.LaggedFrames - s0.LaggedFrames}, saltados {s1.SkippedFrames - s0.SkippedFrames}, dibujar {f / n:0.00} ms (peor {worst:0.00}), mover {m.TickTicks * 1e6 / Stopwatch.Frequency / Math.Max(1, m.Ticks):0.0} us/cuadro, de más de 2 ms: {m.Slow}");
        m.Dispose(); foreach (var x in S) x.Scene.Dispose(); cam.Dispose(); game.Dispose(); probe.Dispose(); Thread.Sleep(400); engine.Shutdown(); // suelta la cámara
        return 0;
    }
}
