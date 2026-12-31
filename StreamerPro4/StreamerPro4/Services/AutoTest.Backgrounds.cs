using System.IO;
using System.Windows.Controls;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>La primera vez que se abre: una sola escena con el fondo del logo moviéndose, los audios listos y todo guardado.</summary>
    async Task CheckFirstRun()
    {
        var eng = _vm.Engine!;
        var src = _vm.Scenes.Count == 1 && _vm.Sources.Count == 1 ? _vm.Sources[0] : null;
        if (src == null || AnimatedBackgrounds.KindOf(src.Config) != AnimatedBackgrounds.Signal || !AnimatedBackgrounds.Is(src.Config) || src.Obs == null)
        { _failures.Add($"primera vez: {_vm.Scenes.Count} escenas y {_vm.Sources.Count} fuentes; tenía que ser una con el fondo del logo"); return; }
        var audio = _vm.Mixer.Select(m => m.Config.Kind).ToList();
        if (!audio.SequenceEqual(new[] { SourceKind.AudioOutput, SourceKind.AudioInput }) || _vm.Mixer.Any(m => m.Obs == null))
            _failures.Add($"primera vez: el audio quedó en [{string.Join(", ", audio)}] (tenía que ser el escritorio y el micrófono, ya creados)");
        CanvasShot Grab() => CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
        static double Diff(CanvasShot a, CanvasShot b) => Enumerable.Range(0, 36 * 20).Average(i =>
        {
            var (x, y) = (a.At((i % 36 + 0.5) * a.W / 36, (i / 36 + 0.5) * a.H / 20), b.At((i % 36 + 0.5) * b.W / 36, (i / 36 + 0.5) * b.H / 20));
            return (Math.Abs(x.R - y.R) + Math.Abs(x.G - y.G) + Math.Abs(x.B - y.B)) / 3.0;
        });
        var one = Grab(); await Task.Delay(900); var two = Grab();
        two.Save(Path.Combine(_o.OutDir, "97-primera-vez.png"));
        double moves = Diff(one, two), light = two.Luma(0, 0, two.W, two.H);
        int n0 = ObsBackground.Renders; await Task.Delay(2000); double perSecond = (ObsBackground.Renders - n0) / 2.0;
        var saved = _vm.Store.LoadScenes();
        bool kept = saved?.Scenes is [{ Sources: [var s] }] && AnimatedBackgrounds.LookOf(s) == AnimatedBackgrounds.LookOf(src.Config);
        _result["primera_vez"] = new { fuente = src.Name, se_mueve = Math.Round(moves, 2), luz = Math.Round(light, 1), dibujos_por_segundo = perSecond, guardado = kept,
            tarjeta_ms_1080p = Math.Round(ObsBackground.GpuMs(eng, SourceFactory.BackgroundLookOf(src.Config), 1920, 1080), 4) };
        if (moves < 0.4) _failures.Add($"primera vez: el fondo no se mueve ({moves:0.00})");
        if (light < 4 || ObsBackground.AnyFailed) _failures.Add($"primera vez: el fondo no se dibuja (luz {light:0.0})");
        if (!kept) _failures.Add("primera vez: la escena no quedó guardada");
        Shot("97-app-primera-vez.png");
    }

    /// <summary>
    /// Fondos animados, medidos en el lienzo: que se vean, se muevan (y quietos no), sigan los colores, entren detrás de todo, se
    /// dibujen una vez por cuadro, no gasten apagados, y cuánto le cuestan a la tarjeta. La ventana, por sus controles.
    /// </summary>
    async Task CheckBackgrounds()
    {
        var r = new Dictionary<string, object>();
        _result["fondos"] = r;
        var eng = _vm.Engine!;
        var (cw, ch) = ObsEngine.Canvas;
        int gpuErrors = 0;
        void Line(ObsLogLevel level, string t) { if (level == ObsLogLevel.Error) Interlocked.Increment(ref gpuErrors); }
        ObsEngine.Log += Line;
        var ours = new List<string>();
        try
        {
            var cam = _vm.Sources[0];
            var old = new SourceConfig { Kind = SourceKind.Color, Name = "Liso de abajo", Settings = { ["color"] = "4280295456" } };
            _vm.AddSource(old); ours.Add(old.Id);
            _vm.MoveSourceTo(Find(old.Id)!, _vm.Sources.Count - 1);

            // La ventana: escoger «Ondas», otros colores y ponerlo.
            int before = _vm.Sources.Count;
            var w = _window.OpenBackgroundWindow(null, modal: false)!;
            for (int i = 0; i < 60 && w.Painted < 4; i++) await Task.Delay(100);
            if (w.Painted < 4) _failures.Add("fondos: las muestras de la ventana no se dibujan");
            Draw((System.Windows.FrameworkElement)w.Content, "95-ventana-fondos.png");
            int p0 = w.Painted, screen = 0; EventHandler onScreen = (_, _) => screen++;
            System.Windows.Media.CompositionTarget.Rendering += onScreen; await Task.Delay(2000); System.Windows.Media.CompositionTarget.Rendering -= onScreen;
            double shown = (w.Painted - p0) / 2.0; r["pantalla_por_segundo"] = screen / 2.0;
            r["muestras_por_segundo"] = shown; r["muestras_ms"] = Math.Round(w.CostMs, 2);
            // Donde nada se ve (escritorio oculto, GitHub) Windows mismo pinta a unos 20 por segundo.
            if (shown < 5 || shown < Math.Min(screen / 2.0, 60) * 0.5) _failures.Add($"fondos: las muestras van a {shown:0} cuadros por segundo");
            w.Fondos.Children.OfType<RadioButton>().First(b => (string)b.Tag == AnimatedBackgrounds.Waves).IsChecked = true;
            w.Paletas.Children.OfType<RadioButton>().First(b => (string)b.Tag == "oceano").IsChecked = true;
            // Quietas: dejan de pedirse; al mover la velocidad, siguen.
            w.Velocidad.Value = 0; await Task.Delay(1200); p0 = w.Painted; await Task.Delay(500); int parked = w.Painted - p0;
            w.Velocidad.Value = 150; await Task.Delay(500); int again = w.Painted - p0;
            r["muestras_quietas"] = new { quietas = parked, de_vuelta = again };
            if (parked != 0 || again < 3) _failures.Add($"fondos: muestras quietas {parked}, al moverlas {again}");
            await Task.Delay(500);
            Draw((System.Windows.FrameworkElement)w.Content, "95-ventana-fondos-oceano.png");
            if (_vm.Sources.Count != before) _failures.Add("fondos: la escena cambió antes de aceptar");
            string added = w.Draft.Id;
            w.Accept();
            await Task.Delay(700);
            ours.Add(added);
            var bg = Find(added);
            if (bg?.Obs == null) { _failures.Add("fondos: no se agregó"); return; }
            int at = _vm.Sources.IndexOf(bg);
            r["puesto"] = $"{at + 1} de {_vm.Sources.Count}";
            if (at < 1 || _vm.Sources.Skip(at + 1).Any(s => s.Config.Kind != SourceKind.Color) || _vm.Sources[at - 1].Config.Kind == SourceKind.Color) _failures.Add($"fondos: entró en el puesto {r["puesto"]} (tenía que quedar detrás de todo, encima del color liso)");
            var look = SourceFactory.BackgroundLookOf(bg.Config);
            if (look != new BackgroundLook(1, 0x19E3C2, 0x1466FF, 0xFFFFFF, 1.5)) _failures.Add($"fondos: la ventana dejó {look}");
            if (bg.KindText != L.T("s.tipo.fondo") || MainWindow.CanColor(bg)) _failures.Add("fondos: no se presenta como fondo animado");
            for (int i = 0; i < 50 && ObsBackground.Count != 1; i++) await Task.Delay(100);
            if (ObsBackground.Count != 1) _failures.Add($"fondos: quedaron {ObsBackground.Count} fuentes vivas al cerrar la ventana (tenía que ser 1)");

            // Encima sigue la cámara; el fondo solo se ve alrededor.
            CanvasShot Grab() => CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            var v = _vm.VisibleRect(cam);
            var s1 = Grab();
            cam.Visible = false; await Task.Delay(300);
            var s2 = Grab();
            var (c1, c2) = (s1.At(v.CenterX, v.CenterY), s2.At(v.CenterX, v.CenterY));
            r["centro_con_y_sin_camara"] = $"{Rgb(c1)} / {Rgb(c2)}";
            if (c1 == c2) _failures.Add("fondos: tapa la cámara");
            foreach (var s in _vm.Sources.Where(s => s != bg && s.Config.Id != old.Id).ToList()) s.Visible = false;

            List<(int R, int G, int B)> Points(CanvasShot s) =>
                Enumerable.Range(0, 36 * 20).Select(i => s.At((i % 36 + 0.5) * cw / 36, (i / 36 + 0.5) * ch / 20)).ToList();
            static double Diff(List<(int R, int G, int B)> a, List<(int R, int G, int B)> b) =>
                a.Zip(b, (x, y) => (Math.Abs(x.R - y.R) + Math.Abs(x.G - y.G) + Math.Abs(x.B - y.B)) / 3.0).Average();
            void Put(string kind, string a, string b, double speed)
            {
                var c = new SourceConfig { Kind = SourceKind.Color };
                AnimatedBackgrounds.Set(c, kind, a, b, "#FFFFFF", speed);
                _vm.UpdateBackground(bg, c);
            }
            foreach (var kind in AnimatedBackgrounds.All)
            {
                Put(kind, "#FF5A1F", "#2458FF", 1); await Task.Delay(500);
                var a = Points(Grab()); await Task.Delay(900);
                var shot = Grab(); var b = Points(shot);
                shot.Save(Path.Combine(_o.OutDir, $"96-fondo-{kind}.png"));
                Put(kind, "#FF5A1F", "#2458FF", 0); await Task.Delay(250);
                int n0 = ObsBackground.Renders; var q1 = Points(Grab()); await Task.Delay(400); var q2 = Points(Grab()); int n1 = ObsBackground.Renders;
                Put(kind, "#00FF40", "#00FF40", 1); await Task.Delay(250);
                var green = Points(Grab());
                double moves = Diff(a, b), still = Diff(q1, q2), light = b.Average(x => (x.R + x.G + x.B) / 3.0);
                r[kind] = new { se_mueve = Math.Round(moves, 2), quieto = Math.Round(still, 2), dibujos_quieto = n1 - n0, luz = Math.Round(light, 1),
                    verde = Math.Round(green.Average(x => x.G - x.R), 1), tarjeta_ms_1080p = Math.Round(ObsBackground.GpuMs(eng, new(Array.IndexOf(AnimatedBackgrounds.All, kind), 0xFF5A1F, 0x2458FF, 0xFFFFFF, 1), 1920, 1080), 4) };
                if (moves < 0.4) _failures.Add($"fondos: «{kind}» no se mueve ({moves:0.00})");
                if (still > 0.01 || n1 != n0) _failures.Add($"fondos: «{kind}» quieto cambió ({still:0.00}; {n1 - n0} dibujos)");
                if (light < 4) _failures.Add($"fondos: «{kind}» sale negro ({light:0.0})");
                if (green.Average(x => x.G - x.R) < 4) _failures.Add($"fondos: «{kind}» no usa los colores");
            }

            // Una vez por cuadro; apagado, ninguna.
            Put(AnimatedBackgrounds.Aurora, "#FF5A1F", "#2458FF", 1); await Task.Delay(200);
            int c0 = ObsBackground.Renders; await Task.Delay(2000); double perSecond = (ObsBackground.Renders - c0) / 2.0;
            r["dibujos_por_segundo"] = perSecond;
            if (perSecond > _vm.Settings.Fps * 1.15) _failures.Add($"fondos: se calcula {perSecond:0} veces por segundo a {_vm.Settings.Fps} fps");
            bg.Visible = false; await Task.Delay(300);
            int d0 = ObsBackground.Renders; await Task.Delay(500);
            if (ObsBackground.Renders != d0) _failures.Add("fondos: apagado sigue gastando");
            bg.Visible = true;

            if (Find(old.Id) is { } plain) plain.Visible = false; // que lo que se mida sea el fondo
            // Minimizada: los medidores no se animan; al volver, sí.
            async Task<int> Meters(System.Windows.WindowState state)
            {
                _window.WindowState = state; await Task.Delay(300);
                int from = _window.MeterFrames; await Task.Delay(700); return _window.MeterFrames - from;
            }
            int hidden = await Meters(System.Windows.WindowState.Minimized), back = await Meters(System.Windows.WindowState.Normal);
            r["medidores"] = new { minimizada = hidden, de_vuelta = back };
            if (hidden != 0 || back == 0) _failures.Add($"medidores: minimizada {hidden} veces, de vuelta {back}");
            // Horizontal y vertical a la vez: llena el 9:16 y se sigue dibujando una sola vez por cuadro.
            var keep = _vm.Format;
            _window.SelectFormat(OutputFormat.Both); await Task.Delay(1500);
            try
            {
                var tall = CanvasShot.Grab(_vm.VerticalObsCanvas!) ?? throw new InvalidOperationException("no se pudo leer el vertical");
                tall.Save(Path.Combine(_o.OutDir, "96-fondo-vertical.png"));
                double top = tall.Luma(0, 0, tall.W, tall.H * 0.3), low = tall.Luma(0, tall.H * 0.75, tall.W, tall.H * 0.25);
                int v0 = ObsBackground.Renders; await Task.Delay(2000); double both = (ObsBackground.Renders - v0) / 2.0;
                r["vertical"] = new { luz_arriba = Math.Round(top, 1), luz_abajo = Math.Round(low, 1), dibujos_por_segundo = both };
                if (top < 4 || low < 4) _failures.Add($"fondos: no llena el vertical ({top:0.0} / {low:0.0})");
                if (both < 5 || both > _vm.Settings.Fps * 1.15) _failures.Add($"fondos: con los dos lienzos se calcula {both:0} veces por segundo");
            }
            finally { _window.SelectFormat(keep); await Task.Delay(600); }

            // Y con la cámara encima, la ventana de la app (para mirarla).
            foreach (var s in _vm.Sources) if (s == cam) s.Visible = true;
            await Task.Delay(400);
            _window.RefreshSourceBar();
            Shot("96-app-con-fondo.png");
            r["errores_de_la_tarjeta"] = gpuErrors;
            if (gpuErrors > 0 || ObsBackground.AnyFailed) _failures.Add($"fondos: {gpuErrors} errores al dibujar");
        }
        finally
        {
            ObsEngine.Log -= Line;
            foreach (var id in ours) if (Find(id) is { } s) _vm.RemoveSource(s);
            foreach (var s in _vm.Sources) s.Visible = true;
        }
        for (int i = 0; i < 50 && ObsBackground.Count != 0; i++) await Task.Delay(100);
        if (ObsBackground.Count != 0) _failures.Add($"fondos: quedaron {ObsBackground.Count} sin soltar");
    }

}
