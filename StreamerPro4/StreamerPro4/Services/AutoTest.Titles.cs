using System.IO;
using System.Windows.Controls;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// Títulos, medidos en el lienzo: la ventana por sus controles; cada estilo entra, se ve completo (con tildes, eñes y dos o tres
    /// líneas), no toca el borde de su cuadro, no se dibuja si está quieto, y cuánto le cuesta a la tarjeta.
    /// </summary>
    async Task CheckTitles()
    {
        var r = new Dictionary<string, object>();
        _result["titulos"] = r;
        var eng = _vm.Engine!;
        var (cw, ch) = ObsEngine.Canvas;
        int gpuErrors = 0;
        void Line(ObsLogLevel level, string t) { if (level == ObsLogLevel.Error) Interlocked.Increment(ref gpuErrors); }
        ObsEngine.Log += Line;
        var ours = new List<string>();
        var visible = _vm.Sources.Where(s => s.Visible).ToList();
        try
        {
            // La ventana: escribir, escoger «Moderno», otra letra y otro color.
            int before = _vm.Sources.Count;
            var w = _window.OpenTitleWindow(null, modal: false)!;
            for (int i = 0; i < 60 && w.Painted < 4; i++) await Task.Delay(100);
            if (w.Painted < 4) _failures.Add("títulos: las muestras de la ventana no se dibujan");
            await Task.Delay(2500);
            Draw((System.Windows.FrameworkElement)w.Content, "97-ventana-titulos.png");
            int p0 = w.Painted; await Task.Delay(1500); r["muestras_por_segundo"] = Math.Round((w.Painted - p0) / 1.5, 1); r["muestras_ms"] = Math.Round(w.CostMs, 2); if (w.Costs.Count > 0) { r["muestras_primer_cuadro_ms"] = Math.Round(w.Costs[0], 1); r["muestras_mediana_ms"] = Math.Round(w.Costs.Order().ElementAt(w.Costs.Count / 2), 2); r["muestras_picos"] = string.Join(" ", w.Costs.Select((c, i) => (c, i)).Where(x => x.c > 8).Select(x => $"{x.i}:{x.c:0}")) + $" de {w.Costs.Count}"; } r["letras_ms"] = Math.Round(w.LettersMs, 1);
            if (w.Painted - p0 < 5) _failures.Add("títulos: las muestras no se mueven");
            w.Frase.Text = "Mañana, a las 8, ¡más música y café!";
            w.Estilos.Children.OfType<RadioButton>().First(b => (string)b.Tag == Titles.Modern).IsChecked = true;
            w.Letra.SelectedItem = w.Letra.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == "sora");
            w.Animado.IsChecked = false; await Task.Delay(1500);
            Draw((System.Windows.FrameworkElement)w.Content, "97-ventana-titulos-larga.png");
            p0 = w.Painted; await Task.Delay(500);
            if (w.Painted != p0) _failures.Add($"títulos: con «Animado» apagado las muestras siguen gastando ({w.Painted - p0})");
            w.Animado.IsChecked = true;
            if (_vm.Sources.Count != before) _failures.Add("títulos: la escena cambió antes de aceptar");
            string id = w.Draft.Id;
            w.Accept(); ours.Add(id);
            await Task.Delay(500);
            var title = Find(id);
            if (title?.Obs == null) { _failures.Add("títulos: no se agregó"); return; }
            if (_vm.Sources.IndexOf(title) != 0) _failures.Add("títulos: no quedó encima de todo");
            if (Titles.StyleOf(title.Config).Id != Titles.Modern || Titles.FontOf(title.Config).Id != "sora" || title.KindText != L.T("s.tipo.titulo")) _failures.Add("títulos: no guardó lo escogido");
            for (int i = 0; i < 50 && ObsTitle.Count != 1; i++) await Task.Delay(100);
            if (ObsTitle.Count != 1) _failures.Add($"títulos: quedaron {ObsTitle.Count} vivos al cerrar la ventana");

            // Encima de lo que haya sale; lo demás se mide con el título solo, sobre negro.
            CanvasShot Grab() => CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            foreach (var s in _vm.Sources.Where(s => s != title).ToList()) s.Visible = false;
            var box = _vm.VisibleRect(title);
            r["cuadro"] = $"{box.X:0},{box.Y:0} {box.W:0}x{box.H:0}";
            if (Math.Abs(box.W / box.H - 3) > .02) _failures.Add($"títulos: el cuadro salió de {r["cuadro"]}");

            void Put(string style, string text, bool animated = true, string a = "")
            {
                var c = new SourceConfig { Kind = SourceKind.Image };
                Titles.Set(c, style, text, a: a, animated: animated);
                _vm.UpdateTitle(title, c);
            }
            // Lo que toca la orilla del cuadro: ahí no puede haber nada, o una letra salió cortada.
            double Edge(CanvasShot s)
            {
                double max = 0;
                void At(double x, double y) { var p = s.At(x, y); max = Math.Max(max, Math.Max(p.R, Math.Max(p.G, p.B))); }
                for (double x = box.X + 1; x < box.X + box.W - 1; x += 2) { At(x, box.Y + 1.5); At(x, box.Y + box.H - 1.5); }
                for (double y = box.Y + 1; y < box.Y + box.H - 1; y += 2) { At(box.X + 1.5, y); At(box.X + box.W - 1.5, y); }
                return max;
            }
            // Cuánto del cuadro está encendido, en puntos.
            double Lit(CanvasShot s)
            {
                int n = 0, on = 0;
                for (double y = box.Y + 2; y < box.Y + box.H; y += 4) for (double x = box.X + 2; x < box.X + box.W; x += 4) { n++; var p = s.At(x, y); if (p.R + p.G + p.B > 200) on++; }
                return on * 100.0 / n;
            }
            // SP4_PARTE=1/3: solo ese tercio de los estilos (para correr las partes a la vez).
            var part = (Environment.GetEnvironmentVariable("SP4_PARTE") ?? "1/1").Split('/').Select(int.Parse).ToArray();
            foreach (var style in Titles.Styles.Where((_, i) => i % part[1] == part[0] - 1))
            {
                bool across = style.Id == Titles.Ribbons; // cruzan el cuadro de lado a lado: ahí la orilla no dice nada
                Put(style.Id, "Gracias"); await Task.Delay(330);
                var entering = Grab(); entering.Save(Path.Combine(_o.OutDir, $"98-{style.Id}-entra.png"));
                await Task.Delay(550); Grab().Save(Path.Combine(_o.OutDir, $"98-{style.Id}-medio.png"));
                await Task.Delay(2350);
                var there = Grab(); there.Save(Path.Combine(_o.OutDir, $"98-{style.Id}.png"));
                double cost = ObsTitle.GpuMs(eng, title.Config.Id, .8);
                Put(style.Id, "¡Ñandú, Jöel y Ángela, qué emoción\ngrabar aquí!"); await Task.Delay(4300);
                var hard = Grab(); hard.Save(Path.Combine(_o.OutDir, $"99-{style.Id}-largo.png"));
                Put(style.Id, "Gracias", animated: false); await Task.Delay(300);
                int n0 = ObsTitle.Renders; var still = Grab(); await Task.Delay(400); int extra = ObsTitle.Renders - n0;
                double le = Lit(entering), lt = Lit(there), lh = Lit(hard), ls = Lit(still), edge = Math.Max(Edge(there), Math.Max(Edge(hard), Edge(entering)));
                r[style.Id] = new { entrando = Math.Round(le, 2), puesto = Math.Round(lt, 2), largo = Math.Round(lh, 2), estatico = Math.Round(ls, 2), orilla = edge, dibujos_estatico = extra, tarjeta_ms = Math.Round(cost, 4) };
                if (lt < 1 || lh < 1 || ls < 1) _failures.Add($"títulos: «{style.Id}» no se ve ({lt:0.0} / {lh:0.0} / {ls:0.0})");
                if (Math.Abs(le - lt) < .02) _failures.Add($"títulos: «{style.Id}» no entra animado");
                if (edge > 26 && !across) _failures.Add($"títulos: «{style.Id}» llega a la orilla ({edge:0})");
                if (extra > (style.Counts ? 1 : 0)) _failures.Add($"títulos: «{style.Id}» estático se dibujó {extra} veces");
            }

            // Partido, lo que sigue va una sola vez: en la última parte.
            if (part[0] == part[1]) await Extras();
            async Task Extras()
            {
            // La cuenta: baja un número por segundo, casi no se dibuja, otro color no la devuelve y salir un momento tampoco.
            void Count(int minutes, string a = "") { var c = new SourceConfig { Kind = SourceKind.Image }; Titles.Set(c, Titles.Countdown, "Empezamos en", a: a, minutes: minutes); _vm.UpdateTitle(title, c); }
            Count(5); await Task.Delay(3600);
            var first = Grab();
            double t0 = ObsTitle.TimeOf(title.Config.Id); int d0 = ObsTitle.Renders; var clock2 = System.Diagnostics.Stopwatch.StartNew();
            await Task.Delay(3000);
            double ran = ObsTitle.TimeOf(title.Config.Id) - t0, passed = clock2.Elapsed.TotalSeconds, per = (ObsTitle.Renders - d0) / passed;
            var later = Grab(); later.Save(Path.Combine(_o.OutDir, "98-cuenta-corriendo.png"));
            // Los números cambian de verdad en pantalla, y no solo por dentro.
            int moved = 0;
            for (double y = box.Y + 2; y < box.Y + box.H; y += 4) for (double x = box.X + 2; x < box.X + box.W; x += 4) { var (p, q) = (first.At(x, y), later.At(x, y)); if (Math.Abs(p.R + p.G + p.B - q.R - q.G - q.B) > 200) moved++; }
            if (moved < 40) _failures.Add($"títulos: los números de la cuenta no cambian en pantalla ({moved})");
            Count(5, "#22D3EE"); await Task.Delay(300); double colored = ObsTitle.TimeOf(title.Config.Id);
            title.Visible = false; await Task.Delay(1200); title.Visible = true; await Task.Delay(300); double returned = ObsTitle.TimeOf(title.Config.Id);
            Count(1); await Task.Delay(300); double again = ObsTitle.TimeOf(title.Config.Id);
            r["cuenta_corre"] = new { segundos = Math.Round(ran, 2), reloj = Math.Round(passed, 2), puntos_que_cambian = moved, dibujos_por_segundo = Math.Round(per, 1), otro_color = Math.Round(colored, 1), al_volver = Math.Round(returned, 1), otros_minutos = Math.Round(again, 1) };
            if (Math.Abs(ran - passed) > .25) _failures.Add($"títulos: la cuenta no va al paso del reloj ({ran:0.00} de {passed:0.00} s)");
            if (per < 1 || per > _vm.Settings.Fps * .6) _failures.Add($"títulos: la cuenta se dibuja {per:0} veces por segundo");
            if (colored < 6 || returned < colored + .8 || again is < 0 or > 1.5) _failures.Add($"títulos: la cuenta brinca (color {colored:0.0}, al volver {returned:0.0}, otros minutos {again:0.0})");

            // Vidrio con segunda línea y una frase larga; cintas con una frase corta y una larga.
            foreach (var (name, style, text) in new[] { ("vidrio-dos", Titles.Glass, "Vengo ahora\nRegreso en un momento"), ("vidrio-tres", Titles.Glass, "Empezamos en varios minutos\nBusca tu café y ponte cómodo\n¡Qué ñapa!"), ("cintas-corta", Titles.Ribbons, "Ya"), ("cintas-larga", Titles.Ribbons, "Empezamos en varios minutos, busca tu café y ponte cómodo que esto va a estar bueno"), ("cuenta-tres", Titles.Countdown, "¡Mañana jugamos!\nÑandú\nEmpezamos en") })
            {
                Put(style, text); await Task.Delay(3200);
                var shot = Grab(); shot.Save(Path.Combine(_o.OutDir, $"99-{name}.png"));
                r[name] = new { se_ve = Math.Round(Lit(shot), 2), orilla = Edge(shot), tarjeta_ms = Math.Round(ObsTitle.GpuMs(eng, title.Config.Id, 3), 4) };
                if (Lit(shot) < 1 || Edge(shot) > 26 && style != Titles.Ribbons) _failures.Add($"títulos: {name} no se ve bien");
            }
            }

            // Los nuevos, encima de lo que haya en la escena; y la ventana con los minutos a la vista.
            if (part[0] == Math.Max(1, part[1] - 1)) // en otra parte que lo de arriba, para repartir el tiempo
            {
                foreach (var s in visible) s.Visible = true;
                foreach (var (style, text) in new[] { (Titles.Gamer, "Vengo ahora"), (Titles.Glass, "Vengo ahora\nRegreso en un momento"), (Titles.Countdown, "Empezamos en") })
                {
                    Put(style, text); await Task.Delay(2800);
                    Grab().Save(Path.Combine(_o.OutDir, $"98-{style}-encima.png"));
                }
                foreach (var s in visible) s.Visible = false;
                var again = _window.OpenTitleWindow(title, modal: false)!;
                again.Estilos.Children.OfType<RadioButton>().First(b => (string)b.Tag == Titles.Countdown).BringIntoView();
                if (again.Cuenta.Visibility != System.Windows.Visibility.Visible) _failures.Add("títulos: la ventana no enseña los minutos");
                again.Minutos.Children.OfType<Button>().First(b => (int)b.Tag == 10).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(3500);
                Draw((System.Windows.FrameworkElement)again.Content, "97-ventana-cuenta.png");
                again.Accept(); await Task.Delay(300);
                if (Titles.MinutesOf(title.Config) != 10) _failures.Add($"títulos: no guardó los minutos ({Titles.MinutesOf(title.Config)})");
            }

            // Lo más cargado que se puede escribir: 90 letras. Y en árabe, donde las letras van pegadas.
            foreach (var (name, text) in new[] { ("noventa_letras", string.Concat(Enumerable.Repeat("Mañana jugamos ", 6))[..Titles.MaxText]), ("arabe", "مرحبا بكم") })
            {
                var c = new SourceConfig { Kind = SourceKind.Image };
                Titles.Set(c, Titles.Cheerful, text);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                TitleArt.Build(c, 1); double make = clock.Elapsed.TotalMilliseconds;
                Put(Titles.Cheerful, text); await Task.Delay(2600);
                var shot = Grab(); shot.Save(Path.Combine(_o.OutDir, $"99-{name}.png"));
                r[name] = new { hacerlo_ms = Math.Round(make, 1), tarjeta_ms = Math.Round(ObsTitle.GpuMs(eng, title.Config.Id, 1.2), 4), se_ve = Math.Round(Lit(shot), 2), orilla = Edge(shot) };
                if (Lit(shot) < 1 || Edge(shot) > 26) _failures.Add($"títulos: {name} no se ve bien");
            }

            // Asentado deja de dibujarse; al esconderlo y volver, entra otra vez; un color nuevo no lo hace entrar.
            Put(Titles.Impact, "Vengo ahora"); await Task.Delay(3800);
            int q0 = ObsTitle.Renders; await Task.Delay(500); int settled = ObsTitle.Renders - q0;
            double full = Lit(Grab());
            Put(Titles.Impact, "Vengo ahora", a: "#22D3EE"); await Task.Delay(120); double recolor = Lit(Grab());
            title.Visible = false; await Task.Delay(700); title.Visible = true; await Task.Delay(120); double back = Lit(Grab());
            r["quieto_y_vuelve"] = new { dibujos_asentado = settled, lleno = Math.Round(full, 2), otro_color = Math.Round(recolor, 2), al_volver = Math.Round(back, 2) };
            if (settled != 0) _failures.Add($"títulos: asentado sigue dibujándose ({settled})");
            if (Math.Abs(recolor - full) > full * .25) _failures.Add($"títulos: cambiar el color lo hizo entrar de nuevo ({full:0.0} → {recolor:0.0})");
            if (back > full * .6) _failures.Add($"títulos: al volver no entra animado ({back:0.0} de {full:0.0})");

            // Una vez por cuadro, también con los dos lienzos.
            Put(Titles.Wave, "Vengo ahora"); await Task.Delay(300);
            q0 = ObsTitle.Renders; await Task.Delay(1500); double one = (ObsTitle.Renders - q0) / 1.5, two;
            var keep = _vm.Format;
            _window.SelectFormat(OutputFormat.Both); await Task.Delay(1500);
            try
            {
                q0 = ObsTitle.Renders; await Task.Delay(1500); two = (ObsTitle.Renders - q0) / 1.5;
                var tall = CanvasShot.Grab(_vm.VerticalObsCanvas!);
                tall?.Save(Path.Combine(_o.OutDir, "98-vertical.png"));
                // En todo el lienzo vertical: la caja de arriba es la del horizontal.
                int on = 0, n = 0;
                if (tall != null) for (int y = 2; y < tall.H; y += 4) for (int x = 2; x < tall.W; x += 4) { n++; var p = tall.At(x, y); if (p.R + p.G + p.B > 200) on++; }
                double lit = on * 100.0 / Math.Max(1, n);
                r["vertical"] = Math.Round(lit, 2);
                if (lit < .5) _failures.Add($"títulos: en el vertical no se ve ({lit:0.00})");
            }
            finally { _window.SelectFormat(keep); await Task.Delay(600); }
            r["dibujos_por_segundo"] = new { un_lienzo = Math.Round(one, 1), dos = Math.Round(two, 1) };
            if (one < 5 || two < 5 || one > _vm.Settings.Fps * 1.15 || two > _vm.Settings.Fps * 1.15) _failures.Add($"títulos: se dibuja {one:0} / {two:0} veces por segundo a {_vm.Settings.Fps} fps");
            r["errores_de_la_tarjeta"] = gpuErrors;
            if (gpuErrors > 0 || ObsTitle.Failed) _failures.Add($"títulos: {gpuErrors} errores al dibujar");
        }
        finally
        {
            ObsEngine.Log -= Line;
            foreach (var id in ours) if (Find(id) is { } s) _vm.RemoveSource(s);
            foreach (var s in visible) s.Visible = true;
        }
    }
}
