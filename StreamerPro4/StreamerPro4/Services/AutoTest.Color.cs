using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Color con LUT de punta a punta, en el lienzo real de libobs: un video «grabado en S-Log3» (lo hace
/// .github/scripts/video-slog3.py, con su propia copia de las fórmulas de Sony, no con las de la app) con 7 barras de
/// color y 8 cartulinas grises. Se le pone el LUT incluido de S-Log3 y se miden los píxeles: el gris del 18 % tiene que
/// quedar en 0.40–0.45, el negro abajo, el blanco del 90 % claro sin quemarse y el rojo rojo.
/// </summary>
public sealed partial class AutoTest
{
    /// <summary>Lo que debe encontrar --autotest-reopen del color.</summary>
    public const string ReopenColorFile = "reabrir-color.json";

    // Las mismas cartulinas que escribe video-slog3.py (1920×1080): abajo 8 grises, arriba 7 barras.
    public static readonly double[] GrayPatches = { 0, 0.02, 0.045, 0.09, 0.18, 0.36, 0.60, 0.90 };
    public static readonly string[] BarNames = { "rojo", "verde", "azul", "amarillo", "cian", "magenta", "piel" };

    static (double X, double Y) GrayAt(int i, int cw, int ch) => ((i + 0.5) * cw / 8.0, ch * 0.78);
    static (double X, double Y) BarAt(int i, int cw, int ch) => ((i + 0.5) * cw / 7.0, ch * 0.25);

    /// <summary>Promedio de un cuadrito de 9×9 alrededor del punto (el video viene de x264 sin pérdida, pero por si acaso).</summary>
    static (double R, double G, double B) Mean(CanvasShot s, double x, double y)
    {
        double r = 0, g = 0, b = 0; int n = 0;
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++) { var c = s.At(x + dx, y + dy); r += c.R; g += c.G; b += c.B; n++; }
        return (r / n / 255, g / n / 255, b / n / 255);
    }

    static string F3((double R, double G, double B) c) => $"{c.R:0.000},{c.G:0.000},{c.B:0.000}";

    async Task CheckColor()
    {
        var r = new Dictionary<string, object>();
        _result["color"] = r;
        var hidden = new List<SourceVM>();
        SourceVM? log = null;
        try
        {
            var eng = _vm.Engine!;
            var (cw, ch) = ObsEngine.Canvas;

            // ---- 0. Lo que va en el paquete
            var files = BuiltInLuts.All.Select(l => File.Exists(Path.Combine(StudioViewModel.LutDir, l.File))).ToList();
            r["luts_en_el_paquete"] = files.Count(x => x);
            if (files.Any(x => !x)) _failures.Add($"color: faltan LUTs en {StudioViewModel.LutDir}");
            r["filtros_de_color_al_empezar"] = _vm.ColorFilterCount;
            if (_vm.ColorFilterCount != 0) _failures.Add($"color: de fábrica hay {_vm.ColorFilterCount} filtros de color (tiene que ser 0)");

            if (string.IsNullOrEmpty(_o.ColorVideoPath) || !File.Exists(_o.ColorVideoPath)) { _failures.Add("color: falta --color-video"); return; }

            // ---- 1. El video en S-Log3, solo en el lienzo
            hidden = _vm.Sources.Where(s => s.Visible && !s.Config.IsAudioOnly).ToList();
            foreach (var s in hidden) s.Visible = false;
            var cfg = new SourceConfig
            {
                Kind = SourceKind.Media, Name = "Log de prueba", Muted = true,
                Settings = { ["local_file"] = Path.GetFullPath(_o.ColorVideoPath), ["looping"] = "true" },
            };
            _vm.AddSource(cfg);
            log = Find(cfg.Id);
            for (int i = 0; i < 30 && (log?.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(250);
            await Task.Delay(1500);
            if (log?.Obs == null || log.Obs.BaseWidth == 0) { _failures.Add("color: el video en S-Log3 no abrió"); return; }
            int filtersOff = ObsFilter.CountOn(eng, log.Obs);
            r["filtros_sin_color"] = filtersOff;
            if (filtersOff != 0) _failures.Add($"color: la fuente sin color tiene {filtersOff} filtros");

            var before = CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            before.Save(Path.Combine(_o.OutDir, "60-color-antes-slog3.png"));

            // ---- 2. LUT de S-Log3 al 100 %
            const string slog3 = BuiltInLut.Prefix + "slog3";
            _vm.SelectedSource = log;
            _vm.ApplyLut(log, slog3);
            await Task.Delay(1200);
            r["filtro_lut"] = _vm.HasLutFilter(cfg.Id);
            r["filtros_con_lut"] = ObsFilter.CountOn(eng, log.Obs);
            if (!_vm.HasLutFilter(cfg.Id)) { _failures.Add("color: no se puso el filtro del LUT (clut_filter)"); return; }
            var after = CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            after.Save(Path.Combine(_o.OutDir, "61-color-despues-slog3.png"));
            Shot("61b-estudio-slog3.png");

            var grises = new List<object>();
            var curve = new List<(double Lin, double Out)>();
            for (int i = 0; i < GrayPatches.Length; i++)
            {
                var (x, y) = GrayAt(i, cw, ch);
                var a = Mean(before, x, y); var b = Mean(after, x, y);
                double expect = LutFactory.Encode709(LutFactory.ToneMap(GrayPatches[i] * LutFactory.Exposure));
                grises.Add(new { reflectancia = GrayPatches[i], antes = F3(a), despues = F3(b), esperado = Math.Round(expect, 3) });
                curve.Add((GrayPatches[i], (b.R + b.G + b.B) / 3));
                AppLog.Info($"Autotest color: gris {GrayPatches[i] * 100:0.#} %: en Log {F3(a)} → con LUT {F3(b)} (esperado {expect:0.000})");
                double tint = Math.Max(Math.Abs(b.R - b.G), Math.Max(Math.Abs(b.R - b.B), Math.Abs(b.G - b.B)));
                if (tint > 0.03) _failures.Add($"color: el gris del {GrayPatches[i] * 100:0.#} % salió con color ({F3(b)})");
            }
            r["grises"] = grises;
            double g18 = curve[4].Out, black = curve[0].Out, white = curve[7].Out;
            r["gris_18"] = Math.Round(g18, 3);
            r["negro"] = Math.Round(black, 3);
            r["blanco_90"] = Math.Round(white, 3);
            if (g18 is < 0.40 or > 0.45) _failures.Add($"color: el gris del 18 % quedó en {g18:0.000} (esperado 0.40–0.45)");
            if (black > 0.05) _failures.Add($"color: el negro quedó en {black:0.000}");
            if (white is < 0.75 or > 0.92) _failures.Add($"color: el blanco del 90 % quedó en {white:0.000}");
            for (int i = 1; i < curve.Count; i++)
                if (curve[i].Out < curve[i - 1].Out - 0.01) _failures.Add($"color: los grises no van subiendo ({curve[i - 1].Lin} → {curve[i].Lin})");

            var barras = new Dictionary<string, object>();
            var barsAfter = new List<(double R, double G, double B)>();
            for (int i = 0; i < BarNames.Length; i++)
            {
                var (x, y) = BarAt(i, cw, ch);
                var a = Mean(before, x, y); var b = Mean(after, x, y);
                barsAfter.Add(b);
                static double Sat((double R, double G, double B) c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
                barras[BarNames[i]] = new { antes = F3(a), despues = F3(b), color_antes = Math.Round(Sat(a), 3), color_despues = Math.Round(Sat(b), 3) };
            }
            r["barras"] = barras;
            var red = barsAfter[0]; var green = barsAfter[1]; var blue = barsAfter[2]; var skin = barsAfter[6];
            if (!(red.R > red.G + 0.25 && red.R > red.B + 0.25)) _failures.Add($"color: la barra roja no salió roja ({F3(red)})");
            if (!(green.G > green.R + 0.2 && green.G > green.B + 0.2)) _failures.Add($"color: la barra verde no salió verde ({F3(green)})");
            if (!(blue.B > blue.R + 0.2 && blue.B > blue.G + 0.1)) _failures.Add($"color: la barra azul no salió azul ({F3(blue)})");
            if (!(skin.R > skin.G && skin.G > skin.B)) _failures.Add($"color: la piel no salió en orden R > G > B ({F3(skin)})");
            after.SaveZoom(Path.Combine(_o.OutDir, "61c-cerca-grises.png"), cw / 2.0, ch * 0.78, 480, 2);

            // ---- 3. Intensidad: al 50 % queda entre el Log y el LUT completo
            var half = log.Config.Color!.Clone(); half.Amount = 0.5;
            _vm.SetColor(log, half);
            await Task.Delay(900);
            var mid = CanvasShot.Grab(eng)!;
            var (wx, wy) = GrayAt(7, cw, ch);
            double wBefore = Mean(before, wx, wy).R, wHalf = Mean(mid, wx, wy).R;
            r["intensidad_50_blanco"] = new { log = Math.Round(wBefore, 3), mitad = Math.Round(wHalf, 3), completo = Math.Round(white, 3) };
            if (!(wHalf > wBefore + 0.03 && wHalf < white - 0.03)) _failures.Add($"color: al 50 % el blanco no quedó entre Log y LUT ({wBefore:0.000} / {wHalf:0.000} / {white:0.000})");
            var full = log.Config.Color!.Clone(); full.Amount = 1;
            _vm.SetColor(log, full);

            // ---- 4. Ajustes rápidos: más exposición aclara el gris; el orden queda LUT → ajustes
            var adj = log.Config.Color!.Clone(); adj.Exposure = 0.4; adj.Temperature = 0.5;
            _vm.SetColor(log, adj);
            await Task.Delay(900);
            var withAdj = CanvasShot.Grab(eng)!;
            var (gx, gy) = GrayAt(4, cw, ch);
            var gAdj = Mean(withAdj, gx, gy);
            r["ajustes"] = new { filtro = _vm.HasAdjustFilter(cfg.Id), gris_18 = F3(gAdj), filtros = ObsFilter.CountOn(eng, log.Obs) };
            if (!_vm.HasAdjustFilter(cfg.Id)) _failures.Add("color: no se puso el filtro de ajustes");
            if (!(gAdj.G > g18 + 0.03)) _failures.Add($"color: más exposición no aclaró el gris ({g18:0.000} → {gAdj.G:0.000})");
            if (!(gAdj.R > gAdj.B + 0.02)) _failures.Add($"color: «cálido» no calentó el gris ({F3(gAdj)})");

            // Antes / después: apaga los filtros sin quitarlos.
            _vm.ColorBypass = true;
            await Task.Delay(900);
            var by = CanvasShot.Grab(eng)!;
            double wBy = Mean(by, wx, wy).R;
            _vm.ColorBypass = false;
            await Task.Delay(600);
            r["antes_despues_blanco"] = new { antes = Math.Round(wBy, 3), log = Math.Round(wBefore, 3) };
            if (Math.Abs(wBy - wBefore) > 0.02) _failures.Add($"color: «Antes» no muestra el Log ({wBy:0.000} contra {wBefore:0.000})");
            if (!_vm.HasLutFilter(cfg.Id)) _failures.Add("color: «Antes / después» quitó el filtro");

            // ---- 5. Panel «Color» abierto y galería con miniaturas
            _window.RefreshSourceBar();
            _window.ColorPanelOpen = true;
            await Task.Delay(900);
            ShotPopup(_window.ColorPanelControl, "63-panel-color.png");
            _window.ColorPanelOpen = false;
            await Task.Delay(300);

            // «Mi carpeta»: una copia de un look (.cube) y un PNG hecho aquí (sepia), para ver que salen y que el PNG funciona.
            string myDir = Path.Combine(_o.OutDir, "mis-luts");
            Directory.CreateDirectory(myDir);
            File.Copy(StudioViewModel.LutPath(BuiltInLut.Prefix + "frio")!, Path.Combine(myDir, "Mi frio.cube"), true);
            string pngPath = Path.Combine(myDir, "Sepia de prueba.png");
            WriteSepiaPng(pngPath);
            _window.ColorPanelControl.Show(_vm, log);
            var gal = _window.ColorPanelControl.OpenGallery();
            if (gal == null) { _failures.Add("color: no abrió la galería"); }
            else
            {
                gal.Left = 40; gal.Top = 40;
                await Task.WhenAny(gal.Ready, Task.Delay(15000));
                await gal.UseFolderAsync(myDir);
                for (int i = 0; i < 60 && (gal.ThumbsDone < gal.ThumbsWanted || gal.ThumbsWanted == 0); i++) await Task.Delay(250);
                if (gal.Find(BuiltInLut.Prefix + "noche-gamer") is { } fav) gal.SetFavorite(fav, true);
                await Task.Delay(700);
                r["galeria"] = new { foto = _vm.LastThumbnailPath, miniaturas = gal.ThumbsDone, esperadas = gal.ThumbsWanted, foto_de_la_fuente = gal.UsedSourceFrame, favoritos = _vm.Settings.LutFavorites.ToList() };
                AppLog.Info($"Autotest color: galería con {gal.ThumbsDone}/{gal.ThumbsWanted} miniaturas, foto de la fuente {gal.UsedSourceFrame}");
                if (gal.ThumbsDone < 12) _failures.Add($"color: la galería hizo {gal.ThumbsDone} miniaturas (esperaba 12: 10 incluidos y 2 de la carpeta)");
                if (!gal.UsedSourceFrame) _failures.Add("color: las miniaturas no usaron la foto de la fuente");
                if (_vm.ColorFilterCount != 2) _failures.Add($"color: con la galería abierta hay {_vm.ColorFilterCount} filtros de color (las miniaturas no deben poner filtros)");
                gal.SaveDebug(Path.Combine(_o.OutDir, "62c-foto-para-miniaturas.png"), Path.Combine(_o.OutDir, "62d-miniatura-slog3.png"), slog3);
                AppLog.Info($"Autotest color: foto para miniaturas por «{_vm.LastThumbnailPath}», brillo {gal.FrameLuma:0}");
                if (gal.FrameLuma < 10) _failures.Add($"color: la foto para las miniaturas salió negra (brillo {gal.FrameLuma:0}, por {_vm.LastThumbnailPath})");
                Shot(gal, "62-galeria-luts.png");
                gal.Desplazar.ScrollToEnd();
                await Task.Delay(500);
                Shot(gal, "62b-galeria-mi-carpeta.png");

                // El PNG de la carpeta, puesto con un clic: el gris tiene que salir sepia (R > G > B).
                var sepia = gal.Find(pngPath);
                if (sepia == null) _failures.Add("color: el PNG de «Mi carpeta» no salió en la galería");
                else
                {
                    var noAdj = log.Config.Color!.Clone(); noAdj.ResetAdjustments();
                    _vm.SetColor(log, noAdj);
                    gal.Pick(sepia);
                    await Task.Delay(1000);
                    var sp = Mean(CanvasShot.Grab(eng)!, gx, gy);
                    r["png_sepia_gris"] = F3(sp);
                    if (!(sp.R > sp.G + 0.02 && sp.G > sp.B + 0.02)) _failures.Add($"color: el LUT en PNG no se aplicó como sepia ({F3(sp)})");
                }
                gal.Close();
            }

            // ---- 6. Costo: sin color, con LUT, con LUT y ajustes (mediana de rondas alternadas). Apagado = 0 filtros.
            var off = new List<double>(); var lut = new List<double>(); var both = new List<double>();
            var cLut = new SourceColor { Lut = slog3 };
            var cBoth = new SourceColor { Lut = slog3, Exposure = 0.2, Contrast = 0.1, Temperature = 0.2, Saturation = 0.1 };
            int countOff = -1;
            for (int round = 0; round < 3; round++)
            {
                _vm.SetColor(log, null);
                await Task.Delay(700);
                if (round == 0) countOff = ObsFilter.CountOn(eng, log.Obs);
                off.Add(await FrameMedianMs(6));
                _vm.SetColor(log, cLut);
                await Task.Delay(700);
                lut.Add(await FrameMedianMs(6));
                _vm.SetColor(log, cBoth);
                await Task.Delay(700);
                both.Add(await FrameMedianMs(6));
            }
            static double Med(List<double> v) { var c = v.OrderBy(x => x).ToList(); return Math.Round(c[c.Count / 2], 3); }
            r["costo"] = new
            {
                cuadro_ms_sin_color = Med(off), cuadro_ms_con_lut = Med(lut), cuadro_ms_lut_y_ajustes = Med(both),
                diferencia_lut_ms = Med(lut.Zip(off, (a, b) => a - b).ToList()), diferencia_lut_y_ajustes_ms = Med(both.Zip(off, (a, b) => a - b).ToList()),
                rondas_sin = off, rondas_lut = lut, rondas_ambos = both, filtros_sin_color = countOff,
                nota = "fuente de 1920×1080 a pantalla completa; runner sin tarjeta: libobs dibuja con WARP (el CPU hace de tarjeta)",
            };
            AppLog.Info($"Autotest color: tiempo de cuadro (mediana de 3 rondas) sin color {Med(off):0.000} ms, con LUT {Med(lut):0.000} ms, LUT + ajustes {Med(both):0.000} ms; sin color {countOff} filtros");
            if (countOff != 0) _failures.Add($"color: sin color quedaron {countOff} filtros en la fuente");

            // ---- 7. Looks de Corillo sobre un video normal (una copia aparte del de prueba: el original no se toca)
            _vm.SetColor(log, null);
            log.Visible = false;
            if (!string.IsNullOrEmpty(_o.VideoPath) && File.Exists(_o.VideoPath))
            {
                var lookCfg = new SourceConfig
                {
                    Kind = SourceKind.Media, Name = "Looks de prueba", Muted = true,
                    Settings = { ["local_file"] = Path.GetFullPath(_o.VideoPath), ["looping"] = "true" },
                };
                _vm.AddSource(lookCfg);
                var looks = Find(lookCfg.Id);
                for (int i = 0; i < 30 && (looks?.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(250);
                await Task.Delay(800);
                if (looks != null)
                {
                    CanvasShot.Grab(eng)?.Save(Path.Combine(_o.OutDir, "65-look-ninguno.png"));
                    foreach (var l in BuiltInLuts.All.Where(l => l.Group == BuiltInLut.GroupLook))
                    {
                        _vm.ApplyLut(looks, l.Id);
                        await Task.Delay(900);
                        CanvasShot.Grab(eng)?.Save(Path.Combine(_o.OutDir, $"65-look-{l.Key}.png"));
                    }
                    _vm.RemoveSource(looks);
                }
            }

            // ---- 8. Capturadora: «Avanzado» con modos inventados (con P010 = aviso de HDR) y el modo consola
            var addCam = _window.AddSourceOfKind(SourceKind.Camera, modal: false);
            if (addCam != null)
            {
                await Task.Delay(2500);
                var fake = new List<CameraMode>
                {
                    new(3840, 2160, new[] { 30.0, 25 }, new long[] { 400, CameraKeys.DshowP010 }),
                    new(1920, 1080, new[] { 60.0, 59.94, 30, 25 }, new long[] { 201, 301, 400, CameraKeys.DshowP010 }),
                    new(1280, 720, new[] { 60.0, 30 }, new long[] { 201, 301 }),
                };
                addCam.PanelCamara.SetModes(fake, null, 60, "Cam Link 4K");
                addCam.PanelCamara.ExpandAdvanced();
                await Task.Delay(500);
                addCam.ScrollCamara.ScrollToEnd();
                await Task.Delay(500);
                var col = addCam.PanelCamara.Collect();
                r["capturadora_de_fabrica"] = col;
                if (!col.TryGetValue(CameraKeys.Resolution, out var res) || res != "1920x1080" || col.GetValueOrDefault(CameraKeys.Fps) != "60")
                    _failures.Add($"capturadora: lo de fábrica no fue 1920x1080 a 60 ({string.Join(", ", col.Select(kv => kv.Key + "=" + kv.Value))})");
                if (col.ContainsKey(CameraKeys.KeepActive)) _failures.Add("capturadora: «Mantener activa» vino prendido de fábrica");
                Shot(addCam, "64-capturadora-avanzado.png");
                addCam.Close();
            }
            var addConsole = _window.AddSourceOfKind(SourceKind.Camera, modal: false, console: true);
            if (addConsole != null)
            {
                await Task.Delay(2500);
                addConsole.PanelCamara.SetModes(new List<CameraMode> { new(1920, 1080, new[] { 60.0, 30 }, new long[] { 201, 301 }) }, null, 60, "Elgato HD60 X");
                addConsole.PanelCamara.PresetConsole();
                await Task.Delay(600);
                var col = addConsole.PanelCamara.Collect();
                r["consola"] = col;
                if (col.GetValueOrDefault(CameraKeys.KeepActive) != "true" || col.GetValueOrDefault(CameraKeys.UseAudio) != "true")
                    _failures.Add("consola: no vino con «Mantener activa» y el audio del HDMI");
                Shot(addConsole, "64b-consola.png");
                addConsole.Close();
            }

            // Cámara con «usar el audio»: sale en el mezclador (dshow sin aparato: no da imagen, pero la fuente existe).
            var camAudio = new SourceConfig { Kind = SourceKind.Camera, Name = "Capturadora con audio", Settings = { [CameraKeys.UseAudio] = "true", [CameraKeys.KeepActive] = "true" } };
            _vm.AddSource(camAudio);
            await Task.Delay(800);
            var inMixer = _vm.Mixer.FirstOrDefault(m => m.Config.Id == camAudio.Id);
            r["capturadora_en_mezclador"] = inMixer != null;
            if (inMixer == null) _failures.Add("capturadora: con «usar el audio» no salió en el mezclador");
            else
            {
                inMixer.DelayMs = 120;
                await Task.Delay(300);
                int got = inMixer.Obs?.SyncOffsetMs ?? -1;
                r["retraso_ms"] = new { puesto = 120, en_libobs = got, guardado = camAudio.Settings.GetValueOrDefault(CameraKeys.AudioDelayMs) };
                if (got != 120) _failures.Add($"retraso del audio: libobs tiene {got} ms (esperaba 120)");
                await Task.Delay(500);
                Shot("66-mezclador-retraso.png");
            }
            if (Find(camAudio.Id) is { } ca) _vm.RemoveSource(ca);
            r["filtros_de_color_al_final"] = _vm.ColorFilterCount;
        }
        catch (Exception ex) { _failures.Add("color: " + ex.Message); AppLog.Error("Autotest color", ex); }
        finally
        {
            if (log != null && Find(log.Config.Id) is { } l) _vm.RemoveSource(l);
            foreach (var s in hidden) s.Visible = true;
            _vm.ColorBypass = false;
            // Lo que se escondió vuelve a dar imagen antes de seguir (el vertical mide el tamaño del juego).
            for (int i = 0; i < 40 && hidden.Any(s => s.Config.Kind == SourceKind.Media && (s.Obs?.BaseWidth ?? 0) == 0); i++) await Task.Delay(250);
            AppLog.Info("Autotest color: al terminar, " + string.Join(", ", hidden.Select(s => $"«{s.Name}» {s.Obs?.BaseWidth}x{s.Obs?.BaseHeight}")));
            await Task.Delay(1000);
        }
    }

    /// <summary>Al final: un look al 70 % con un poco de exposición en la cámara de prueba, para --autotest-reopen.</summary>
    async Task LeaveColorForReopen()
    {
        var cam = _vm.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Name == AutoTestNames.Camera);
        if (cam == null) { _failures.Add("color: no está la cámara de prueba para dejarle color"); return; }
        var c = new SourceColor { Lut = BuiltInLut.Prefix + "calido", Amount = 0.7, Exposure = 0.1 };
        var scene = _vm.SelectedScene;
        _vm.SetColor(cam, c);
        await Task.Delay(800);
        var expect = new { id = cam.Config.Id, lut = c.Lut, amount = c.Amount, exposure = c.Exposure, lut_filtro = _vm.HasLutFilter(cam.Config.Id), ajustes_filtro = _vm.HasAdjustFilter(cam.Config.Id) };
        File.WriteAllText(Path.Combine(_o.OutDir, ReopenColorFile), JsonSerializer.Serialize(expect, new JsonSerializerOptions { WriteIndented = true }));
        if (!expect.lut_filtro || !expect.ajustes_filtro) _failures.Add("color: la cámara de prueba no quedó con LUT y ajustes");
    }

    /// <summary>Un LUT en PNG (512×512, 64 cuadros de 64, como OBS) que vuelve todo sepia.</summary>
    static void WriteSepiaPng(string path)
    {
        var px = new byte[512 * 512 * 4];
        for (int z = 0; z < 64; z++)
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    double r = x / 63.0, g = y / 63.0, b = z / 63.0, l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    int i = (((z / 8) * 64 + y) * 512 + (z % 8) * 64 + x) * 4;
                    px[i] = (byte)Math.Round(Math.Min(1, l * 0.62) * 255);           // B
                    px[i + 1] = (byte)Math.Round(Math.Min(1, l * 0.88) * 255);       // G
                    px[i + 2] = (byte)Math.Round(Math.Min(1, l * 1.12) * 255);       // R
                    px[i + 3] = 255;
                }
        var bmp = BitmapSource.Create(512, 512, 96, 96, PixelFormats.Bgra32, null, px, 512 * 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
