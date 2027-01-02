using System.Diagnostics;
using System.Text.Json;
using StreamerPro4.Obs;
using CamaraAparte;

// prueba-camara.exe <carpeta obs> <sp4-camara.exe> <salida.json> <prueba> [cámara] [veces]
// retraso · comparar · fallas · veces · huerfano
string obs = args[0], exe = Path.GetFullPath(args[1]), salida = Path.GetFullPath(args[2]), cual = args[3];
string camara = args.Length > 4 ? args[4] : "OBS Virtual Camera:";
int veces = args.Length > 5 ? int.Parse(args[5]) : 5;
var yo = Process.GetCurrentProcess();
var r = new Dictionary<string, object?>(); var fallas = new List<string>();

if (cual == "hijo") // se deja matar: ¿queda vivo el programa de la cámara?
{
    using var c = new CamaraRemota(exe, new("sintetica", 640, 360, 30), (in Cuadro _) => { });
    while (c.Cuadros < 5) Thread.Sleep(20);
    File.WriteAllText(salida, c.Proceso!.Id.ToString());
    Thread.Sleep(Timeout.Infinite);
}
if (cual == "huerfano")
{
    string nota = salida + ".pid"; File.Delete(nota);
    using var h = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, new[] { obs, exe, nota, "hijo" }) { UseShellExecute = false })!;
    var t = Stopwatch.StartNew();
    while ((!File.Exists(nota) || new FileInfo(nota).Length == 0) && t.Elapsed.TotalSeconds < 15) Thread.Sleep(50);
    Thread.Sleep(100);
    using var cam = Process.GetProcessById(int.Parse(File.ReadAllText(nota)));
    h.Kill(); bool fue = cam.WaitForExit(3000);
    r["cerro_con_la_app"] = fue; if (!fue) { fallas.Add("quedó vivo sin la app"); cam.Kill(); }
    Guardar(); return fallas.Count;
}

using var motor = new ObsEngine(obs);
motor.StartAsync(new VideoSettings(1920, 1080, 60)).Wait();
Thread.Sleep(1000);

double Cpu(Process? p) { try { if (p == null) return 0; p.Refresh(); return p.TotalProcessorTime.TotalMilliseconds; } catch { return 0; } }
Dictionary<string, object?> Medir(Func<Process?> otro, double seg)
{
    var a = motor.GetRenderStats(); double c0 = Cpu(yo); var o = otro(); double o0 = Cpu(o); var t = Stopwatch.StartNew();
    Thread.Sleep((int)(seg * 1000));
    double ms = t.Elapsed.TotalMilliseconds, c1 = Cpu(yo), o1 = Cpu(o); var b = motor.GetRenderStats();
    yo.Refresh();
    return new()
    {
        ["cpu_motor_pct_de_un_nucleo"] = Math.Round((c1 - c0) / ms * 100, 1), ["cpu_camara_pct_de_un_nucleo"] = Math.Round((o1 - o0) / ms * 100, 1),
        ["ram_motor_MB"] = yo.PrivateMemorySize64 >> 20, ["ram_camara_MB"] = o is { HasExited: false } ? o.PrivateMemorySize64 >> 20 : 0,
        ["cuadros_con_retraso"] = b.LaggedFrames - a.LaggedFrames, ["fps"] = Math.Round(b.ActiveFps, 1),
    };
}
static double Pct(List<double> l, double p) { lock (l) { if (l.Count == 0) return -1; var s = l.Order().ToList(); return Math.Round(s[(int)Math.Min(s.Count - 1, p * s.Count)], 3); } }
Dictionary<string, object?> Cuentas(CamaraRemota c) => new()
{
    ["arranques"] = c.Arranques, ["caidas"] = c.Caidas, ["trancadas"] = c.Trancadas, ["cuadros"] = c.Cuadros, ["perdidos"] = c.Perdidos, ["rotos"] = c.Rotos, ["rechazados"] = c.Rechazados, ["en_grupo"] = c.EnGrupo,
    ["ultima_salida"] = "0x" + c.UltimaSalida.ToString("X8"), ["ultimo_error"] = "0x" + c.UltimoError.ToString("X8"),
};
static bool Esperar(Func<bool> f, double seg) { var t = Stopwatch.StartNew(); while (!f()) { if (t.Elapsed.TotalSeconds > seg) return false; Thread.Sleep(10); } return true; }
/// Brillo promedio y si hay imagen (no un solo color).
(double Brillo, bool Imagen, byte[] Px)? Foto()
{
    if (motor.GrabCanvas() is not { } g) return null;
    double s = 0; byte min = 255, max = 0;
    for (int i = 1; i < g.Rgba.Length; i += 404) { byte v = g.Rgba[i]; s += v; if (v < min) min = v; if (v > max) max = v; }
    return (s / (g.Rgba.Length / 404), max - min > 20, g.Rgba);
}

switch (cual)
{
    case "retraso":
        foreach (var (w, h, fps) in new[] { (1920, 1080, 60.0), (3840, 2160, 30.0) })
        {
            using var f = new FuenteRemota(motor, exe, new("sintetica", w, h, fps), medir: true);
            if (!Esperar(() => f.Camara.Cuadros > 30, 10)) { fallas.Add($"{w}: sin cuadros"); continue; }
            lock (f.Camara.Tiempos!) f.Camara.Tiempos.Clear();
            int antes = f.Camara.Cuadros, perd = f.Camara.Perdidos;
            var m = Medir(() => f.Camara.Proceso, 8);
            m["cuadros"] = f.Camara.Cuadros - antes; m["perdidos"] = f.Camara.Perdidos - perd; m["rotos"] = f.Camara.Rotos;
            m["ms_mitad"] = Pct(f.Camara.Tiempos, .5); m["ms_99"] = Pct(f.Camara.Tiempos, .99); m["ms_peor"] = Pct(f.Camara.Tiempos, 1);
            if (f.Camara.Rotos > 0) fallas.Add($"{w}: cuadros rotos");
            m["imagen"] = Foto()?.Imagen; if (Foto()?.Imagen != true) fallas.Add($"{w}: lienzo sin imagen");
            r[$"{w}x{h}@{fps}"] = m;
        }
        break;

    case "comparar": // la misma cámara dentro de la app (como hoy) y aparte
    {
        byte[]? dentro = null, fuera = null;
        r["vacio"] = Medir(() => null, 5);
        var s = new ObsSettings { ["video_device_id"] = camara, ["last_video_device_id"] = camara, ["res_type"] = 1, ["resolution"] = "1920x1080", ["buffering"] = 2, ["frame_interval"] = 333666L };
        using (var d = ObsSource.Create(motor, "dshow_input", "dentro", s)!)
        {
            motor.SetOutputSource(0, d);
            if (!Esperar(() => d.Width > 0, 10)) fallas.Add("dentro: sin imagen");
            Thread.Sleep(1500);
            r["dentro"] = Medir(() => null, 8); dentro = Foto()?.Px;
            motor.SetOutputSource(0, null);
        }
        Thread.Sleep(1000);
        using (var f = new FuenteRemota(motor, exe, new(camara, 1920, 1080, 29.97), medir: true))
        {
            if (!Esperar(() => f.Camara.Cuadros > 10, 10)) fallas.Add("aparte: sin imagen");
            Thread.Sleep(1500);
            int antes = f.Camara.Cuadros;
            var m = Medir(() => f.Camara.Proceso, 8); fuera = Foto()?.Px;
            m["ms_mitad"] = Pct(f.Camara.Tiempos!, .5); m["ms_99"] = Pct(f.Camara.Tiempos!, .99); m["cuadros_por_segundo"] = Math.Round((f.Camara.Cuadros - antes) / 8.0, 1); m["cuentas"] = Cuentas(f.Camara);
            r["aparte"] = m;
        }
        if (dentro != null && fuera != null)
        {
            long suma = 0; int peor = 0; for (int i = 0; i < dentro.Length; i++) { int x = Math.Abs(dentro[i] - fuera[i]); suma += x; peor = Math.Max(peor, x); }
            r["diferencia_promedio"] = Math.Round((double)suma / dentro.Length, 3); r["diferencia_peor"] = peor;
            if (suma / (double)dentro.Length > 1) fallas.Add("la imagen no es la misma");
        }
        break;
    }

    case "mirar-dentro": // segundo a segundo, qué sale al abrir la cámara (una GoPro da su pantalla de espera, un color liso y luego video)
    case "mirar-aparte":
    {
        var s = new ObsSettings { ["video_device_id"] = camara, ["last_video_device_id"] = camara, ["res_type"] = 1, ["resolution"] = "1920x1080", ["buffering"] = 2, ["frame_interval"] = 333666L };
        using var d = cual == "mirar-dentro" ? ObsSource.Create(motor, "dshow_input", "dentro", s) : null;
        if (d != null) motor.SetOutputSource(0, d);
        using var f = d == null ? new FuenteRemota(motor, exe, new(camara, 1920, 1080, 29.97), medir: true) : null;
        var lista = new List<string>(); r["segundos"] = lista; byte[]? ayer = null;
        for (int i = 1; i <= 18; i++)
        {
            Thread.Sleep(1000);
            var x = Foto(); long dif = 0; if (x != null && ayer != null) for (int k = 0; k < ayer.Length; k++) dif += Math.Abs(ayer[k] - x.Value.Px[k]);
            lista.Add($"{i}: brillo {x?.Brillo:0.0} {(x?.Imagen == true ? "imagen" : "liso")} cambio {(ayer == null ? 0 : (double)dif / ayer.Length):0.00} cuadros {f?.Camara.Cuadros}"); ayer = x?.Px;
        }
        if (d != null) motor.SetOutputSource(0, null);
        break;
    }

    case "fallas":
        foreach (string que in args.Length > 4 ? new[] { camara } : new[] { "memoria:60", "monton:60", "congela:60", "basura:60", "mentira:60" })
        {
            // Con números falsos en el canal la cámara puede seguir bien: basta con que los cuadros buenos sigan pasando.
            bool miente = que.StartsWith("basura") || que.StartsWith("mentira");
            // Falla en los dos primeros arranques; el tercero sale bien.
            var f = new FuenteRemota(motor, exe, new("sintetica", 1920, 1080, 60), n => n < 2 ? que : "");
            var a = motor.GetRenderStats(); var t = Stopwatch.StartNew(); long peor = 0;
            bool volvio = Esperar(() =>
            {
                if (f.Camara.UltimoCuadro > 0) peor = Math.Max(peor, Stopwatch.GetTimestamp() - f.Camara.UltimoCuadro);
                return (f.Camara.Arranques >= 3 || miente && f.Camara.Cuadros > 300) && f.Camara.Cuadros > 0 && Stopwatch.GetTimestamp() - f.Camara.UltimoCuadro < Stopwatch.Frequency / 10;
            }, 20);
            Thread.Sleep(500);
            var b = motor.GetRenderStats(); var foto = Foto(); f.Dispose(); var m = Cuentas(f.Camara);
            m["volvio_sola"] = volvio; m["mayor_corte_ms"] = Math.Round(peor * 1000.0 / Stopwatch.Frequency); m["cuadros_con_retraso_del_lienzo"] = b.LaggedFrames - a.LaggedFrames; m["imagen_al_final"] = foto?.Imagen;
            r[que] = m;
            if (miente && f.Camara.Rechazados == 0) fallas.Add(que + ": no llegó a rechazar nada");
            if (!volvio) fallas.Add(que + ": no volvió"); if (foto?.Imagen != true) fallas.Add(que + ": sin imagen al final");
            if (b.TotalRendered - a.TotalRendered < t.Elapsed.TotalSeconds * 50) fallas.Add(que + ": el lienzo se detuvo");
        }
        break;

    case "veces":
        var l = new List<object>(); r["veces"] = l;
        for (int i = 0; i < veces; i++)
        {
            var t = Stopwatch.StartNew(); double primero = -1;
            using var f = new FuenteRemota(motor, exe, new(camara, 1920, 1080, 29.97), medir: true);
            if (Esperar(() => f.Camara.Cuadros > 0, 6)) primero = Math.Round(t.Elapsed.TotalMilliseconds);
            Thread.Sleep(6000); // una GoPro tarda unos 4 s en pasar de su pantalla de espera al video
            var m = Cuentas(f.Camara); m["ms_primer_cuadro"] = primero; m["brillo"] = Foto()?.Brillo; m["imagen"] = Foto()?.Imagen; l.Add(m);
            if (primero < 0 || !Equals(m["imagen"], true) || f.Camara.Arranques != 1) fallas.Add($"vez {i}: no abrió bien a la primera");
        }
        break;
}
Guardar();
motor.Dispose();
return fallas.Count;

void Guardar()
{
    r["fallas"] = fallas;
    string j = JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    File.WriteAllText(salida, j); Console.WriteLine(j);
}
