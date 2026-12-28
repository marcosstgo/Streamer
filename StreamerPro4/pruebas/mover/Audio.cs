using StreamerPro4.Obs;

/// <summary>Diagnóstico del sonido: seis cambios de cada clase, uno por segundo, para medir huecos en la grabación.</summary>
static class Audio
{
    public static async Task Run(string obs, string media, string rec, string kind)
    {
        ObsEngine.Log += (l, m) => { if (m.Contains("buffering")) Console.WriteLine("  " + m); };
        var engine = new ObsEngine(obs); await engine.StartAsync(new VideoSettings(1920, 1080, 60));
        ObsSource Tone(string f) => ObsSource.Create(engine, "ffmpeg_source", f, new ObsSettings { ["local_file"] = Path.Combine(media, f + ".mp4"), ["looping"] = true, ["is_local_file"] = true, ["close_when_inactive"] = false, ["restart_on_activate"] = false })!;
        var a = Tone("a440"); var b = Tone("b1000");
        Layout Make(string n, params Piece[] p) { var s = ObsScene.Create(engine, n); foreach (var x in p) { using var it = s.Add(x.Source, false)!; it.SetBox(x.Box.X, x.Box.Y, x.Box.W, x.Box.H, true); } return new Layout(n, p, s); }
        var full = new Box(0, 0, 1920, 1080); var small = new Box(1300, 60, 480, 270);
        // misma: la fuente viaja sola · igual: el tono viaja y otra fuente con sonido ya estaba · distinta: sale una y entra otra
        var A = Make("A", new Piece("a", a, full));
        var B = kind.StartsWith("misma") ? Make("B", new Piece("a", a, small)) : Make("B", new Piece("b", b, full));
        var m = new Mover(engine, null, 1920, 1080, 0.55); m.Cut(A); Thread.Sleep(3000);
        var r = new ObsRecorder(engine); if (!r.Start(new RecordRequest { FilePath = rec })) Console.WriteLine("no grabó"); Thread.Sleep(1000);
        for (int i = 0; i < 6; i++) { var to = i % 2 == 0 ? B : A; if (kind.EndsWith("corte")) m.Cut(to); else m.Go(to); Thread.Sleep(1000); }
        r.Stop(); Thread.Sleep(500); Console.Out.Flush(); Environment.Exit(0);
    }
}
