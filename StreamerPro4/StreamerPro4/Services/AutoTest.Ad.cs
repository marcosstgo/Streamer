using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// El anuncio en pantalla, medido en los dos lienzos: los cuatro estilos entran, se quedan y se van sin dejar nada; no
    /// tocan lo que no les toca; se despiden al pedirlo; salen solos en vivo; y cuánto cuestan mientras están.
    /// </summary>
    async Task CheckAd()
    {
        var r = new Dictionary<string, object>();
        _result["anuncio"] = r;
        var eng = _vm.Engine!;
        var bg = new SourceConfig { Kind = SourceKind.Color, Name = "Fondo de prueba", Settings = { ["color"] = "4284510256", ["width"] = "1920", ["height"] = "1080" } }; // #307060
        int gpuErrors = 0;
        void Line(ObsLogLevel level, string t) { if (level == ObsLogLevel.Error) Interlocked.Increment(ref gpuErrors); }
        ObsEngine.Log += Line;
        var oldAds = _vm.Settings.Ads.Copy();
        try
        {
            if (!_vm.SetFormat(OutputFormat.Both)) _failures.Add("anuncio: no se pudo poner «Horizontal + Vertical»");
            foreach (var s in _vm.Sources.Where(s => s.Visible && !s.Config.IsAudioOnly).ToList()) s.Visible = false;
            _vm.AddSource(bg);
            await Task.Delay(1500);
            CanvasShot H() => CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            CanvasShot V() => CanvasShot.Grab(_vm.VerticalObsCanvas!) ?? throw new InvalidOperationException("no se pudo leer el vertical");
            var (h0, v0) = (H(), V());
            // Cuánto cambió contra el lienzo limpio (porcentaje de puntos distintos).
            static double Changed(CanvasShot a, CanvasShot b)
            {
                int n = 0, all = 0;
                for (int y = 2; y < a.H; y += 6)
                    for (int x = 2; x < a.W; x += 6)
                    {
                        var (p, q) = (a.At(x, y), b.At(x, y));
                        all++;
                        if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 12) n++;
                    }
                return Math.Round(100.0 * n / all, 2);
            }
            var idle = await FrameMedianMs(5);
            var costs = new Dictionary<string, double>();

            foreach (var style in AdStyles.All)
            {
                var ad = new AdSettings { Style = style, Seconds = 6, Sound = false }.Normalize();
                if (_vm.ShowAd(ad) is { } why) { _failures.Add($"anuncio: {style}: no salió ({why})"); continue; }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var seen = new List<string>();
                double midH = 0, midV = 0;
                foreach (var (name, at) in new[] { ("entra", .45), ("abre", .95), ("quieto", 2.6), ("sale", 5.55) })
                {
                    int wait = (int)(at * 1000 - clock.ElapsedMilliseconds);
                    if (wait > 0) await Task.Delay(wait);
                    var (h, v) = (H(), V());
                    double ch = Changed(h0, h), cv = Changed(v0, v);
                    seen.Add($"{name} {ch}/{cv}");
                    if (name == "quieto") (midH, midV) = (ch, cv);
                    h.Save(Path.Combine(_o.OutDir, $"99-anuncio-{style}-{name}-h.png"));
                    v.Save(Path.Combine(_o.OutDir, $"99-anuncio-{style}-{name}-v.png"));
                    if (name == "quieto") costs[style] = await FrameMedianMs(3);
                }
                r[style] = seen;
                if (midH is < 1.5 or > 20 || midV is < 1.5 or > 20) _failures.Add($"anuncio: {style}: ocupa {midH} % / {midV} % (se esperaba entre 1.5 y 20)");
                for (int i = 0; i < 40 && _vm.AdShowing; i++) await Task.Delay(100);
                await Task.Delay(300);
                double leftH = Changed(h0, H()), leftV = Changed(v0, V());
                if (_vm.AdShowing || ObsOverlay.Count > 0 || eng.HasOutputSource(ObsOverlay.Channel)) _failures.Add($"anuncio: {style}: no se fue (capas vivas: {ObsOverlay.Count})");
                if (leftH + leftV > 0) _failures.Add($"anuncio: {style}: dejó algo en pantalla ({leftH} / {leftV})");
            }
            r["cuadro_ms"] = new { sin_anuncio = idle, con = costs, despues = await FrameMedianMs(5) };

            // Se despide al pedirlo (con su salida), y de una vez si apenas entraba.
            _vm.ShowAd(new AdSettings { Seconds = 20, Sound = false });
            await Task.Delay(2200);
            _vm.HideAd();
            await Task.Delay(1600);
            if (_vm.AdShowing) _failures.Add("anuncio: «quitar» no lo despidió");
            _vm.ShowAd(new AdSettings { Seconds = 20, Sound = false });
            await Task.Delay(400);
            _vm.HideAd();
            if (_vm.AdShowing) _failures.Add("anuncio: «quitar» recién entrado no lo quitó");
            // Uno encima de otro: queda solo el último.
            _vm.ShowAd(new AdSettings { Seconds = 20, Sound = false });
            _vm.ShowAd(new AdSettings { Seconds = 20, Sound = false, Style = AdStyles.Card });
            await Task.Delay(700);
            if (ObsOverlay.Count != 2) _failures.Add($"anuncio: dos seguidos dejaron {ObsOverlay.Count} capas (se esperaban 2, una por lienzo)");
            // Cambiar el formato con uno puesto: se quita y no se rompe nada.
            _vm.SetFormat(OutputFormat.Vertical);
            await Task.Delay(500);
            if (_vm.AdShowing) _failures.Add("anuncio: siguió puesto al cambiar el formato");
            if (_vm.ShowAd(new AdSettings { Seconds = 5, Sound = false }) is { } w2) _failures.Add("anuncio: no salió en «Vertical»: " + w2);
            await Task.Delay(700);
            if (ObsOverlay.Count != 1) _failures.Add($"anuncio: en «Vertical» hay {ObsOverlay.Count} capas");
            // En «Vertical» el sonido va por el mismo camino que el micrófono: se graba para medirlo (lo mide quien corre la prueba).
            _vm.HideAd();
            string? keepFolder = _vm.Settings.RecordFolder;
            string folder = Path.Combine(_o.OutDir, "grabaciones");
            _vm.Settings.RecordFolder = folder;
            await _vm.ToggleRecordAsync();
            await Task.Delay(1500);
            _vm.ShowAd(new AdSettings { Seconds = 5, Sound = true });
            await Task.Delay(3000);
            await _vm.ToggleRecordAsync();
            await Task.Delay(1500);
            _vm.Settings.RecordFolder = keepFolder;
            r["grabacion_vertical"] = Directory.Exists(folder) ? new DirectoryInfo(folder).GetFiles("*", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTime).FirstOrDefault()?.FullName ?? "" : "";
            if ((string)r["grabacion_vertical"] == "") _failures.Add("anuncio: no se grabó en «Vertical»");
            _vm.HideAd();
            _vm.SetFormat(OutputFormat.Horizontal);
            await Task.Delay(500);
            // Sin texto o sin enlace, lo dice y no sale.
            if (_vm.ShowAd(new AdSettings { Style = AdStyles.Qr, Link = "" }) == null) _failures.Add("anuncio: salió un código QR sin enlace");

            // La ventana, por los controles de verdad.
            var win = _window.OpenAdSettings(modal: false);
            foreach (var style in AdStyles.All)
            {
                win.UseStyle(style);
                win.FreezeAt(3);
                await Screenshot.SaveSettledAsync(win, Path.Combine(_o.OutDir, $"99-ventana-{style}.png"));
            }
            // Dos más: uno nuevo (que salta de una vez en el turno) y una copia fuera de los turnos.
            win.Add();
            win.Nombre.Text = "Mi estudio de fotografía y video"; win.Texto.Text = "Bodas, quinceañeros y eventos"; win.Enlace.Text = "ejemplo.com";
            win.UseStyle(AdStyles.Card);
            win.FreezeAt(3);
            win.BotonDuplicar.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            win.Nombre.Text = "Auspiciador"; win.EnTurno.IsChecked = false;
            win.Pick(((System.Windows.Controls.RadioButton)win.Lista.Children[1]).Tag as AdSettings ?? throw new InvalidOperationException("la lista"));
            await Task.Delay(400);
            if (win.Nombre.Text != "Mi estudio de fotografía y video") _failures.Add($"anuncio: al escoger otro, la ventana dejó «{win.Nombre.Text}»");
            await Screenshot.SaveSettledAsync(win, Path.Combine(_o.OutDir, "99-ventana-varios.png"));
            win.Save();
            win.Close();
            var saved = _vm.Store.LoadSettings().Ads.Items;
            r["guardados"] = saved.Select(a => $"{a.Label} · {a.Style}{(a.InTurn ? "" : " (fuera)")}").ToList();
            if (saved is not [{ Style: AdStyles.Qr }, { Style: AdStyles.Card, Name: "Mi estudio de fotografía y video", InTurn: true }, { Style: AdStyles.Card, Name: "Auspiciador", InTurn: false }])
                _failures.Add("anuncio: «Guardar» no guardó los tres: " + string.Join(" | ", (List<string>)r["guardados"]));

            // Por turnos con el botón; el de fuera solo si se pide; pedir otro con uno puesto cambia a ese.
            var turns = new List<string>();
            for (int i = 0; i < 3; i++) { _vm.ToggleAd(); turns.Add(_vm.AdShowingId ?? "-"); await Task.Delay(300); _vm.HideAd(); }
            if (!turns.SequenceEqual(new[] { saved[0].Id, saved[1].Id, saved[0].Id })) _failures.Add("anuncio: los turnos salieron mal: " + string.Join(", ", turns));
            _vm.ToggleAd(saved[2].Id);
            if (_vm.AdShowingId != saved[2].Id) _failures.Add("anuncio: pedir uno por su id no sacó ese");
            _vm.ToggleAd(saved[1].Id);
            if (_vm.AdShowingId != saved[1].Id) _failures.Add("anuncio: pedir otro con uno puesto no cambió a ese");
            _vm.ToggleAd(saved[1].Id);
            if (_vm.AdShowing) _failures.Add("anuncio: pedir el mismo no lo quitó");

            // En vivo: sale solo y con sonido (un «minuto» de 7 segundos: el anuncio, de 5, cabe entero). El receptor guarda el video para mirarlo.
            _vm.SaveAds(new AdBook { Auto = true, EveryMinutes = 1, Items = { new() { Seconds = 5 }, new() { Seconds = 5, Style = AdStyles.Card } } });
            _vm.AdMinuteForTest = 7 / 60.0;
            if (!await _vm.StartLiveAsync()) _failures.Add("anuncio: no salió en vivo para probar el automático");
            else
            {
                for (int i = 0; i < 100 && !_vm.IsLive; i++) await Task.Delay(100);
                int shows = 0; bool was = false; var who = new HashSet<string>();
                for (int i = 0; i < 170; i++)
                {
                    if (_vm.AdShowing && !was) { shows++; who.Add(_vm.AdShowingId ?? "-"); }
                    was = _vm.AdShowing;
                    if (i == 95) await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "99-estudio-anuncio.png"));
                    await Task.Delay(100);
                }
                r["salidas_solo"] = shows;
                if (shows < 2) _failures.Add($"anuncio: en vivo salió solo {shows} veces (se esperaban 2 o más)");
                if (who.Count < 2) _failures.Add("anuncio: en vivo no se turnaron");
                await _vm.StopLiveAsync();
                for (int i = 0; i < 60 && _vm.LiveState != LiveState.Idle; i++) await Task.Delay(100);
            }
            r["errores_de_la_tarjeta"] = gpuErrors;
            r["cuadros_dibujados"] = ObsOverlay.Renders;
            if (gpuErrors > 0) _failures.Add($"anuncio: libobs dio {gpuErrors} errores");
        }
        finally
        {
            ObsEngine.Log -= Line;
            _vm.AdMinuteForTest = 1;
            _vm.SaveAds(oldAds);
            if (Find(bg.Id) is { } s) _vm.RemoveSource(s);
        }
    }
}
