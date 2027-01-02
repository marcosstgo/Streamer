using System.Diagnostics;
using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// La cámara que se abre en su propio programa (GoPro). Con una inventada que hace sus cuadros: se abre una sola vez
    /// para dos escenas, y se le provocan las fallas que cerrarían la app (memoria prohibida, memoria dañada, congelada).
    /// En cada una la app no se atrasa, la cámara vuelve sola y queda anotado. Al quitarla no queda ningún programa abierto.
    /// </summary>
    async Task CheckCameraAside()
    {
        var r = new Dictionary<string, object>();
        _result["camara_aparte"] = r;
        void Fail(string t) => _failures.Add("cámara aparte: " + t);
        var eng = _vm.Engine!;
        static int Programs() => Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ObsCameraAside.HelperName)).Length;
        async Task<bool> Until(Func<bool> ok, int ms)
        {
            for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < ms; await Task.Delay(50)) if (ok()) return true;
            return ok();
        }
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, ObsCameraAside.HelperName))) { Fail("falta " + ObsCameraAside.HelperName); return; }
        if (!ObsCameraAside.Handles("GoPro Webcam:")) Fail("la GoPro no iría aparte");
        if (ObsCameraAside.Handles("Streamer X:\\\\?\\usb#22vid") || ObsCameraAside.Handles("") || ObsCameraAside.Handles(ObsCameraAside.TestCamera)) Fail("otra cámara iría aparte");

        var first = _vm.SelectedScene!;
        ViewModels.SceneVM? second = null;
        ViewModels.SourceVM? a = null, b = null;
        int before = Programs();
        var faults = new List<CameraAsideFault>();
        void Note(CameraAsideFault f) { lock (faults) faults.Add(f); }
        ObsCameraAside.Faulted += Note;
        ObsCameraAside.AllowTestCamera = true;
        static SourceConfig Cam(string name) => new()
        {
            Kind = SourceKind.Camera, Name = name, Transform = new SourceTransform { X = 0, Y = 0, W = 0.5, H = 0.5 },
            Settings = { ["video_device_id"] = ObsCameraAside.TestCamera, [CameraKeys.Resolution] = "1920x1080", [CameraKeys.Fps] = "60" },
        };
        try
        {
            // ---- 1. Abre, se ve, y es una sola para las dos escenas
            _vm.AddSource(Cam("Aparte A"));
            a = _vm.SelectedScene!.Sources.First(s => s.Config.Name == "Aparte A");
            bool opened = await Until(() => a.Obs?.BaseWidth == 1920, 8000);
            _vm.AddScene();
            second = _vm.SelectedScene!;
            _vm.AddSource(Cam("Aparte B"));
            b = second.Sources.First(s => s.Config.Name == "Aparte B");
            await Task.Delay(700);
            var shot = b.Obs == null ? null : eng.GrabSource(b.Obs, 320);
            r["abrio"] = new { a_tiempo = opened, tamano = $"{a.Obs?.BaseWidth}x{a.Obs?.BaseHeight}", programas = Programs() - before, tipo = _vm.SharedCameraOf(a)?.TypeId ?? "" };
            if (!opened) { Fail("no dio imagen"); return; }
            if (_vm.SharedCameraOf(a)?.TypeId != ObsCameraAside.TypeId) Fail("no se abrió aparte");
            if (Programs() - before != 1) Fail($"{Programs() - before} programas abiertos y era 1");
            if (shot is not { } s1 || !s1.Rgba.Where((v, i) => i % 4 != 3).Any(v => v > 60)) Fail("la imagen salió negra");

            // ---- 2. Las fallas: dos seguidas de cada una
            var cases = new List<object>();
            foreach (var (kind, limit, mark) in new[] { ("memoria", 6000, "0xC0000005"), ("monton", 6000, "0xC0000374"), ("congela", 9000, "se trancó") })
            {
                int seen;
                lock (faults) seen = faults.Count;
                // Arranque nuevo con la falla a los 40 cuadros, dos veces; el tercero corre bien.
                int armed = 2;
                ObsCameraAside.TestFault = _ => Interlocked.Decrement(ref armed) >= 0 ? $"{kind}:40" : "";
                var stats0 = eng.GetRenderStats();
                _vm.UpdateCamera(a, new Dictionary<string, string>(a.Config.Settings) { [CameraKeys.Fps] = a.Config.Settings[CameraKeys.Fps] == "60" ? "59" : "60" }); // un ajuste nuevo la vuelve a abrir
                int Count() { lock (faults) return faults.Count - seen; }
                bool two = await Until(() => Count() >= 2, limit * 2);
                int frames = ObsCameraAside.Totals.Frames;
                bool back = await Until(() => ObsCameraAside.Totals.Frames > frames + 60, limit);
                await Task.Delay(300);
                var stats1 = eng.GetRenderStats();
                long late = (long)stats1.LaggedFrames - stats0.LaggedFrames;
                List<string> texts; lock (faults) texts = faults.Skip(seen).Select(f => f.Text).ToList();
                cases.Add(new { falla = kind, anotadas = texts, volvio = back, cuadros_con_retraso = late });
                if (!two) Fail($"{kind}: {Count()} fallas anotadas y eran 2");
                if (texts.Any(x => !x.Contains(mark))) Fail($"{kind}: falló por otra cosa: {string.Join(" | ", texts)}");
                if (!back) Fail($"{kind}: la cámara no volvió");
                if (a.Obs?.BaseWidth != 1920) Fail($"{kind}: quedó sin imagen ({a.Obs?.BaseWidth})");
            }
            r["fallas"] = cases;
            ObsCameraAside.TestFault = null;

            // ---- 3. Apagada con el ojo se cierra; al prenderla, vuelve
            b.InHorizontal = false;
            _vm.SelectedScene = second;
            bool closed = await Until(() => Programs() == before, 6000);
            b.InHorizontal = true;
            bool again = await Until(() => b.Obs?.BaseWidth == 1920, 6000);
            r["ojo"] = new { se_cerro = closed, volvio = again };
            if (!closed) Fail("apagada con el ojo sigue abierta");
            if (!again) Fail("no volvió al prenderla");

            // ---- 4. Las listas salen sin cargar la pieza de nadie en la app
            var t = Stopwatch.StartNew();
            var cams = await Task.Run(() => ObsCatalog.Cameras(eng));
            r["lista"] = new { camaras = cams.Select(c => c.Name).ToList(), ms = t.ElapsedMilliseconds };
            using var me = Process.GetCurrentProcess();
            bool loaded = me.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.StartsWith("GoPro", StringComparison.OrdinalIgnoreCase));
            r["pieza_gopro_en_la_app"] = loaded;
            if (_o.AsideOnly && loaded) Fail("la pieza de la GoPro está cargada dentro de la app");
        }
        finally
        {
            ObsCameraAside.TestFault = null;
            if (b != null && second != null) { _vm.SelectedScene = second; _vm.RemoveSource(b); }
            if (second != null) _vm.RemoveScene(second);
            _vm.SelectedScene = first;
            if (a != null) _vm.RemoveSource(a);
            bool gone = await Until(() => Programs() == before, 6000);
            r["al_quitarla"] = new { programas = Programs() - before };
            if (!gone) Fail("al quitarla quedó un programa de cámara abierto");
            await Task.Delay(_o.AsideOnly ? 3500 : 0); // lo que Windows anotó llega después
            ObsCameraAside.AllowTestCamera = false;
            ObsCameraAside.Faulted -= Note;
        }
    }
}
