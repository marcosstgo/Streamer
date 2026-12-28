using System.Diagnostics;
using StreamerPro4.Obs;

/// <summary>Pruebas duras: tonos que se cruzan, 24 fuentes, cambios desde varios hilos y cerrar a mitad de un cambio.</summary>
static class Duro
{
    public static async Task<int> Run(string obs, string media, string? rec)
    {
        int bad = 0; void Fail(string m) { bad++; Console.WriteLine("FALLA " + m); }
        var engine = new ObsEngine(obs); await engine.StartAsync(new VideoSettings(1920, 1080, 60));
        ObsSource Tone(string f) => ObsSource.Create(engine, "ffmpeg_source", f, new ObsSettings { ["local_file"] = Path.Combine(media, f + ".mp4"), ["looping"] = true, ["is_local_file"] = true, ["close_when_inactive"] = false, ["restart_on_activate"] = false })!;
        var a = Tone("a440"); var b = Tone("b1000");
        var many = Enumerable.Range(0, 24).Select(i => ObsSource.Create(engine, "color_source", "m" + i, new ObsSettings { ["color"] = 0xFF000000L | (uint)(i * 700001), ["width"] = 320L, ["height"] = 180L })!).ToArray();
        Layout Make(string n, params Piece[] p) { var s = ObsScene.Create(engine, n); foreach (var x in p) { using var it = s.Add(x.Source, false)!; it.SetBox(x.Box.X, x.Box.Y, x.Box.W, x.Box.H, true); } return new Layout(n, p, s); }
        var full = new Box(0, 0, 1920, 1080);
        var A = Make("A", new Piece("a", a, full)); var B = Make("B", new Piece("b", b, full));
        Layout Grid(string n, int cols, int skip) => Make(n, many.Skip(skip).Select((s, i) => new Piece("m" + (i + skip), s, new Box(i % cols * (1920f / cols), i / cols * 200, 1920f / cols - 10, 180))).ToArray());
        var G = Grid("G", 6, 0); var K = Grid("K", 5, 6);
        var all = new[] { A, B, G, K };
        var m = new Mover(engine, null, 1920, 1080, 0.55); m.Cut(A); Thread.Sleep(1500);
        ObsRecorder? r = null;
        if (rec != null) { r = new ObsRecorder(engine); if (!r.Start(new RecordRequest { FilePath = rec })) Fail("no grabó"); }
        a.Volume = 0.7f;
        for (int i = 0; i < 12; i++) { m.Go(i % 2 == 0 ? B : A); Thread.Sleep(i < 6 ? 1000 : 200); } // seis completos, seis a mitad
        Thread.Sleep(900);
        r?.Stop(); Thread.Sleep(500); r?.Dispose();
        if (Math.Abs(a.Volume - 0.7f) > 1e-4) Fail($"cambió el volumen del usuario: {a.Volume}");
        a.Volume = 1;

        var s0 = engine.GetRenderStats(); double worst = 0; long t0 = m.TickTicks, n0 = m.Ticks;
        for (int i = 0; i < 16; i++) { m.Go(i % 2 == 0 ? G : K); Thread.Sleep(i % 4 == 3 ? 150 : 650); worst = Math.Max(worst, engine.AverageFrameTimeMs()); }
        var s1 = engine.GetRenderStats();
        Console.WriteLine($"24 fuentes: atrasados {s1.LaggedFrames - s0.LaggedFrames}, saltados {s1.SkippedFrames - s0.SkippedFrames}, peor promedio por cuadro {worst:0.00} ms, mover {(m.TickTicks - t0) * 1e6 / Stopwatch.Frequency / Math.Max(1, m.Ticks - n0):0.0} us/cuadro");

        // Ocho hilos pidiendo escenas a la vez, sin parar.
        int calls = 0; var until = DateTime.UtcNow.AddSeconds(8);
        var th = Enumerable.Range(0, 8).Select(k => new Thread(() => { var q = new Random(k); while (DateTime.UtcNow < until) { m.Go(all[q.Next(4)]); Interlocked.Increment(ref calls); Thread.Sleep(q.Next(1, 40)); } })).ToList();
        th.ForEach(x => x.Start()); foreach (var x in th) if (!x.Join(20000)) { Fail("SE TRANCÓ"); Environment.Exit(3); }
        Thread.Sleep(900); if (m.Busy) Fail("quedó a mitad");
        Console.WriteLine($"8 hilos: {calls} cambios sin trancarse");
        foreach (var x in all) { m.Go(x); Thread.Sleep(750); var g1 = engine.GrabCanvas(); if (x == G || x == K) { m.Cut(x); Thread.Sleep(80); var g2 = engine.GrabCanvas(); if (!g1!.Value.Rgba.AsSpan().SequenceEqual(g2!.Value.Rgba)) Fail("distinta " + x.Name); } }

        // Quitar y poner a mitad de un viaje, y al final cerrar todo a mitad, en orden, como la app.
        for (int i = 0; i < 25; i++) { m.Go(all[i % 4]); Thread.Sleep(i * 13 % 300); m.Dispose(); m = new Mover(engine, null, 1920, 1080, 0.55); m.Cut(all[(i + 1) % 4]); }
        m.Go(K); Thread.Sleep(200); m.Dispose(); m.Dispose(); m.Cut(A); m.Go(A);
        engine.SetOutputSource(0, null);
        foreach (var x in all) x.Scene.Dispose(); a.Dispose(); b.Dispose(); foreach (var x in many) x.Dispose();
        Thread.Sleep(500);
        var left = ObsEngine.LiveSourceNames(); if (left.Count > 0) Fail("sin soltar: " + string.Join(", ", left.Take(6)));
        var sw = Stopwatch.StartNew(); engine.Shutdown();
        Console.WriteLine($"DURO: {bad} fallas, cerró en {sw.ElapsedMilliseconds} ms");
        return bad;
    }
}
