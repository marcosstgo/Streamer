using System.Diagnostics;
using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

/// <summary>
/// La galería de LUTs con una biblioteca grande como la de Marcos (D:\Luts: ~330 .cube en ~60 subcarpetas): búsqueda
/// recursiva, grupos, buscador, filtros por entrada, miniaturas solo de lo que se ve (con su tiempo y la memoria), un
/// 65³, uno roto, poner un LUT de una subcarpeta y que quede (favorito, último y carpeta) al volver a abrir.
/// </summary>
public sealed partial class AutoTest
{
    /// <summary>Lo que debe encontrar --autotest-reopen de la galería.</summary>
    public const string ReopenGalleryFile = "reabrir-galeria.json";

    FakeLutLibrary? _lutLib;

    async Task ShotSettled(System.Windows.Window w, string file)
    {
        bool ok = await Screenshot.SaveSettledAsync(w, Path.Combine(_o.OutDir, file));
        AppLog.Info($"Captura {file}: {(ok ? "ok" : "falló")}");
    }

    static double MB(long b) => Math.Round(b / 1048576.0, 1);

    static long PrivateBytes()
    {
        var p = Process.GetCurrentProcess();
        p.Refresh();
        return p.PrivateMemorySize64;
    }

    async Task CheckLutGallery(Dictionary<string, object> r, SourceVM log, string slog3, double gx, double gy)
    {
        var eng = _vm.Engine!;
        var g = new Dictionary<string, object>();
        r["galeria"] = g;
        var fallas = _failures;
        void Falla(string t) => fallas.Add("galería: " + t);

        // ---- La biblioteca de mentira (fuera de la carpeta de salida: no se sube con las capturas)
        string root = Path.Combine(Path.GetTempPath(), "sp4-luts-prueba", "Luts");
        var lib = await Task.Run(() => FakeLutLibrary.Build(root, StudioViewModel.LutPath(BuiltInLut.Prefix + "frio")!, WriteSepiaPng));
        _lutLib = lib;
        g["biblioteca"] = new
        {
            luts = lib.Total, carpetas = lib.Groups, slog3 = lib.SLog3, rec709 = lib.Rec709, vlog = lib.VLog,
            de_17 = lib.Size17, de_33 = lib.Size33, de_65 = 1, rotos = 1, enlace_que_da_vueltas = lib.JunctionMade,
            mb = MB(lib.Bytes), hecha_en_ms = Math.Round(lib.Ms),
        };
        AppLog.Info($"Autotest galería: biblioteca de prueba con {lib.Total} LUTs en {lib.Groups} carpetas ({MB(lib.Bytes)} MB, {lib.Ms:0} ms), enlace {lib.JunctionMade}");

        // Desde cero: sin miniaturas guardadas. La carpeta ya escogida, como Marcos al abrir la galería.
        LutGalleryWindow.ClearThumbCaches();
        _vm.Settings.LutFolder = lib.Root;
        _vm.SaveLutPreferences();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        long memBefore = PrivateBytes(), gcBefore = GC.GetTotalMemory(false);
        int parsesBefore = LutGalleryWindow.ParseCount;

        _window.ColorPanelControl.Show(_vm, log);
        var gal = _window.ColorPanelControl.OpenGallery();
        if (gal == null) { Falla("no abrió"); return; }
        try
        {
            gal.Left = 40; gal.Top = 40;
            await Task.WhenAny(gal.Ready, Task.Delay(15000));
            await Task.WhenAny(gal.ScanTask, Task.Delay(30000));
            bool visOk = await gal.WaitVisibleThumbsAsync(20000);
            long memOpen = PrivateBytes();
            var scan = gal.LastScan;
            g["abrir"] = new
            {
                primera_pintura_ms = Math.Round(gal.FirstPaintMs ?? -1),
                carpeta_dibujada_ms = Math.Round(gal.FolderShownMs ?? -1),
                miniaturas_visibles_ms = Math.Round(gal.VisibleThumbsMs ?? -1),
                buscar_ms = Math.Round(scan?.Ms ?? -1),
                mayor_bloqueo_ms = Math.Round(gal.MaxStallMs),
                miniaturas_hechas = gal.ThumbsDone, visibles = gal.ThumbsWanted, cubos_leidos = LutGalleryWindow.ParseCount - parsesBefore,
                memoria_mb = new { antes = MB(memBefore), abierta = MB(memOpen), aumento = MB(memOpen - memBefore), cubos_en_cache = MB(LutGalleryWindow.ParsedCacheBytes) },
            };
            AppLog.Info($"Autotest galería: abrir → pintura {gal.FirstPaintMs:0} ms, carpeta {gal.FolderShownMs:0} ms, miniaturas visibles {gal.VisibleThumbsMs:0} ms; {gal.ThumbsDone} hechas; bloqueo {gal.MaxStallMs:0} ms; memoria +{MB(memOpen - memBefore)} MB");

            // ---- Búsqueda: cuántos, grupos, sin ocultas ni enlaces
            if (scan == null) { Falla("no terminó de buscar"); return; }
            g["busqueda"] = new { encontrados = scan.Entries.Count, esperados = lib.Total, grupos = scan.Groups, grupos_esperados = lib.Groups, carpetas_vistas = scan.FoldersVisited, enlaces_saltados = scan.FoldersSkipped, tope = scan.Capped };
            if (scan.Entries.Count != lib.Total) Falla($"encontró {scan.Entries.Count} LUTs (esperaba {lib.Total}; ¿contó la carpeta oculta, la del sistema o el enlace?)");
            if (scan.Groups != lib.Groups) Falla($"{scan.Groups} grupos (esperaba {lib.Groups})");
            if (lib.JunctionMade && scan.FoldersSkipped < 1) Falla("no saltó el enlace a la raíz");
            if (scan.Entries.Any(e => e.Path.Contains("_oculta") || e.Path.Contains("_sistema") || e.Path.Contains("Atajo a la raiz"))) Falla("entró en una carpeta oculta, del sistema o en el enlace");
            if (!visOk) Falla($"las miniaturas visibles no terminaron en 20 s ({gal.VisiblePending} faltan)");
            if (!gal.UsedSourceFrame) Falla("las miniaturas no usaron la foto de la fuente");
            if (gal.ThumbsDone > 80) Falla($"hizo {gal.ThumbsDone} miniaturas al abrir (solo debe hacer las que se ven)");
            if (gal.FolderShownMs is not { } fs || fs > 6000) Falla($"la carpeta tardó {gal.FolderShownMs:0} ms en salir (tope 6000)");
            if (gal.VisibleThumbsMs is not { } vt || vt > 12000) Falla($"las miniaturas visibles tardaron {gal.VisibleThumbsMs:0} ms (tope 12000)");
            if (memOpen - memBefore > 400L << 20) Falla($"abrir subió la memoria {MB(memOpen - memBefore)} MB");
            if (!gal.WatchingRecursive) Falla("no vigila la carpeta con subcarpetas");

            // ---- Filtro de fábrica: la fuente tiene el S-Log3 incluido → «Para S-Log3»
            g["filtro_de_fabrica"] = gal.Chip.ToString();
            if (gal.Chip != LutChip.SLog3) Falla($"con S-Log3 puesto abrió en {gal.Chip} (esperaba SLog3)");
            g["filtro_slog3"] = new { mostrados = gal.ShownFolderCount, esperados = lib.SLog3 };
            if (gal.ShownFolderCount != lib.SLog3) Falla($"«Para S-Log3» muestra {gal.ShownFolderCount} (esperaba {lib.SLog3})");
            await ShotSettled(gal, "62-galeria-luts.png");
            var t0 = Stopwatch.StartNew();
            await gal.ScrollToFolderAsync();
            await gal.WaitVisibleThumbsAsync(15000);
            g["bajar_a_mi_carpeta_ms"] = Math.Round(t0.Elapsed.TotalMilliseconds);
            g["grupos_slog3"] = gal.ShownGroups;
            await ShotSettled(gal, "62b-galeria-grupos-y-filtros.png");

            // ---- Los otros filtros
            var chips = new Dictionary<string, object>();
            foreach (var (chip, want) in new[] { (LutChip.All, lib.Total), (LutChip.Rec709, lib.Rec709), (LutChip.VLog, lib.VLog), (LutChip.SLog3, lib.SLog3) })
            {
                gal.SelectChip(chip);
                await Task.Delay(150);
                chips[chip.ToString()] = new { mostrados = gal.ShownFolderCount, esperados = want, grupos = gal.ShownGroups.Count };
                if (gal.ShownFolderCount != want) Falla($"filtro {chip}: {gal.ShownFolderCount} (esperaba {want})");
            }
            g["filtros"] = chips;

            // ---- Plegar un grupo
            int rowsOpen = gal.RowCount;
            gal.ToggleGroup(@"PGS Slog3 Contemporary\Slog3");
            await Task.Delay(150);
            int rowsFolded = gal.RowCount;
            gal.ToggleGroup(@"PGS Slog3 Contemporary\Slog3");
            await Task.Delay(150);
            g["plegar"] = new { filas_abierto = rowsOpen, filas_plegado = rowsFolded, filas_otra_vez = gal.RowCount };
            if (!(rowsFolded < rowsOpen && gal.RowCount == rowsOpen)) Falla($"plegar el grupo no cambió las filas ({rowsOpen} → {rowsFolded} → {gal.RowCount})");

            // ---- Buscar
            gal.SelectChip(LutChip.All);
            gal.Search("noske");
            await gal.WaitVisibleThumbsAsync(10000);
            var noske = new { mostrados = gal.ShownFolderCount, esperados = lib.Noske, grupos = gal.ShownGroups };
            if (gal.ShownFolderCount != lib.Noske) Falla($"buscar «noske»: {gal.ShownFolderCount} (esperaba {lib.Noske})");
            if (!gal.ShownGroups.SequenceEqual(new[] { "Tom Noske iPhone", "Tom Noske iPhone › Extras" })) Falla($"buscar «noske»: grupos {string.Join(" / ", gal.ShownGroups)}");
            await ShotSettled(gal, "62c-galeria-buscar.png");
            gal.Search("powergrade noche");
            await Task.Delay(100);
            var pgn = new { mostrados = gal.ShownFolderCount, esperados = lib.PowerGradeNoche, grupos = gal.ShownGroups };
            if (gal.ShownFolderCount != lib.PowerGradeNoche) Falla($"buscar «powergrade noche»: {gal.ShownFolderCount} (esperaba {lib.PowerGradeNoche})");
            g["buscar"] = new { noske, powergrade_noche = pgn };

            // ---- El 65³ carga; el roto sale «No se pudo leer» sin tumbar nada
            var sw65 = Stopwatch.StartNew();
            var big = CubeLut.Load(lib.BigPath);
            double ms65 = sw65.Elapsed.TotalMilliseconds;
            gal.Search("Grande 65");
            await gal.WaitVisibleThumbsAsync(15000);
            var bigTile = gal.Find(lib.BigPath);
            gal.Search("Roto");
            await gal.WaitVisibleThumbsAsync(10000);
            var broken = gal.Find(lib.BrokenPath);
            await ShotSettled(gal, "62e-galeria-no-se-pudo-leer.png");
            g["cubo_65"] = new { tamano = big.Size, leer_ms = Math.Round(ms65), miniatura = bigTile?.Thumb != null, roto = bigTile?.Failed };
            g["cubo_roto"] = new { sale = broken != null, no_se_pudo_leer = broken?.Failed };
            if (big.Size != 65 || bigTile?.Thumb == null || bigTile.Failed) Falla("el 65³ no hizo su miniatura");
            if (broken == null || !broken.Failed) Falla("el .cube roto no salió como «No se pudo leer»");

            // ---- Reparar el roto (mismo nombre, otro contenido): la fila se renueva y deja de decir «No se pudo leer»
            //      (revisión de Copilot, PR #3: la clave de la fila era solo la ruta y se quedaba la tarjeta vieja).
            File.Copy(StudioViewModel.LutPath(BuiltInLut.Prefix + "frio")!, lib.BrokenPath, overwrite: true);
            File.SetLastWriteTimeUtc(lib.BrokenPath, DateTime.UtcNow.AddSeconds(5));
            LutTile? fixedTile = null;
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(250);
                fixedTile = gal.ShownTile(lib.BrokenPath);
                if (fixedTile != null && !ReferenceEquals(fixedTile, broken)) break;
            }
            // En el runner la miniatura puede tardar más de 10 s: se espera por ella, no por el reloj.
            for (int i = 0; i < 120; i++)
            {
                fixedTile = gal.ShownTile(lib.BrokenPath);
                if (fixedTile is { Failed: true } or { Thumb: not null }) break;
                await Task.Delay(250);
            }
            await ShotSettled(gal, "62f-galeria-roto-reparado.png");
            g["cubo_reparado"] = new { fila_nueva = fixedTile != null && !ReferenceEquals(fixedTile, broken), no_se_pudo_leer = fixedTile?.Failed, miniatura = fixedTile?.Thumb != null };
            if (fixedTile == null || ReferenceEquals(fixedTile, broken)) Falla("al reparar el .cube roto la fila se quedó con la tarjeta vieja");
            else if (fixedTile.Failed || fixedTile.Thumb == null) Falla("el .cube reparado sigue como «No se pudo leer» o sin miniatura");

            // ---- Recorrer toda la biblioteca de arriba abajo: que no se trabe
            gal.Search("");
            gal.SelectChip(LutChip.All);
            await Task.Delay(300);
            var sv = gal.Desplazar;
            int doneBefore = gal.ThumbsDone;
            gal.ResetStall();
            var tScroll = Stopwatch.StartNew();
            int steps = 0;
            if (sv != null)
                while (sv.VerticalOffset + sv.ViewportHeight < sv.ExtentHeight - 2 && steps < 400)
                {
                    sv.ScrollToVerticalOffset(sv.VerticalOffset + sv.ViewportHeight * 0.6);
                    await Task.Delay(45);
                    steps++;
                }
            double stallScroll = gal.MaxStallMs;
            bool endOk = await gal.WaitVisibleThumbsAsync(15000);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long memScroll = PrivateBytes();
            g["recorrer"] = new
            {
                pasos = steps, ms = Math.Round(tScroll.Elapsed.TotalMilliseconds), mayor_bloqueo_ms = Math.Round(stallScroll),
                miniaturas_hechas_al_pasar = gal.ThumbsDone - doneBefore, al_final_visibles_listas = endOk,
                memoria_mb = MB(memScroll), aumento_desde_antes_mb = MB(memScroll - memBefore), gc_mb = MB(GC.GetTotalMemory(false) - gcBefore),
                cubos_en_cache_mb = MB(LutGalleryWindow.ParsedCacheBytes),
            };
            AppLog.Info($"Autotest galería: recorrer {steps} pasos, bloqueo {stallScroll:0} ms, {gal.ThumbsDone - doneBefore} miniaturas al pasar, memoria +{MB(memScroll - memBefore)} MB");
            await ShotSettled(gal, "62f-galeria-al-final.png");
            if (stallScroll > 1500) Falla($"recorrer la lista trabó la interfaz {stallScroll:0} ms");
            if (memScroll - memBefore > 500L << 20) Falla($"recorrer subió la memoria {MB(memScroll - memBefore)} MB");

            // ---- Poner un LUT de una subcarpeta (rojo: el gris tiene que salir rojizo) y marcarlo favorito
            sv?.ScrollToTop();
            var red = gal.Find(lib.RedPath);
            if (red == null) Falla("no está el LUT de la subcarpeta");
            else
            {
                var noAdj = log.Config.Color!.Clone(); noAdj.ResetAdjustments();
                _vm.SetColor(log, noAdj);
                gal.Pick(red);
                await Task.Delay(1000);
                var px = Mean(CanvasShot.Grab(eng)!, gx, gy);
                g["lut_de_subcarpeta"] = new { lut = log.Config.Color?.Lut, filtro = _vm.HasLutFilter(log.Config.Id), gris = F3(px), marcado = red.IsCurrent };
                if (log.Config.Color?.Lut != lib.RedPath || !_vm.HasLutFilter(log.Config.Id)) Falla("el LUT de la subcarpeta no se puso");
                if (!(px.R > px.G + 0.05 && px.R > px.B + 0.05)) Falla($"el LUT de la subcarpeta no se vio en el lienzo ({F3(px)})");
                if (!red.IsCurrent) Falla("el LUT puesto no quedó marcado en la galería");
                gal.SetFavorite(red, true);
            }
            if (gal.Find(BuiltInLut.Prefix + "noche-gamer") is { } fav) gal.SetFavorite(fav, true);
            if (_vm.ColorFilterCount != 1) Falla($"con la galería abierta hay {_vm.ColorFilterCount} filtros de color (las miniaturas no deben poner filtros)");
            await gal.SaveDebugAsync(Path.Combine(_o.OutDir, "62c-foto-para-miniaturas.png"), Path.Combine(_o.OutDir, "62d-miniatura-slog3.png"), slog3);
            AppLog.Info($"Autotest color: foto para miniaturas por «{_vm.LastThumbnailPath}», brillo {gal.FrameLuma:0}");
            if (gal.FrameLuma < 10) Falla($"la foto para las miniaturas salió negra (brillo {gal.FrameLuma:0}, por {_vm.LastThumbnailPath})");

            // El PNG de la raíz, puesto con un clic: el gris tiene que salir sepia (R > G > B).
            var sepia = gal.Find(lib.PngPath);
            if (sepia == null) Falla("el PNG de «Mi carpeta» no salió");
            else
            {
                gal.Pick(sepia);
                await Task.Delay(1000);
                var sp = Mean(CanvasShot.Grab(eng)!, gx, gy);
                r["png_sepia_gris"] = F3(sp);
                if (!(sp.R > sp.G + 0.02 && sp.G > sp.B + 0.02)) _failures.Add($"color: el LUT en PNG no se aplicó como sepia ({F3(sp)})");
            }
            g["favoritos"] = _vm.Settings.LutFavorites.ToList();
        }
        finally { gal.Close(); }

        // ---- Abrir otra vez sin memoria: las miniaturas salen del disco (lut-thumbs)
        await Task.Delay(500);
        LutGalleryWindow.ClearMemoryThumbs();
        var log2 = log.Config.Color!.Clone(); log2.Lut = slog3;
        _vm.SetColor(log, log2);
        var gal2 = _window.ColorPanelControl.OpenGallery();
        if (gal2 == null) { Falla("no abrió la segunda vez"); return; }
        try
        {
            gal2.Left = 40; gal2.Top = 40;
            await Task.WhenAny(gal2.ScanTask, Task.Delay(30000));
            await gal2.WaitVisibleThumbsAsync(15000);
            await gal2.ScrollToFolderAsync();
            await gal2.WaitVisibleThumbsAsync(15000);
            int files = Directory.Exists(LutGalleryWindow.ThumbDir) ? Directory.GetFiles(LutGalleryWindow.ThumbDir, "*.png").Length : 0;
            g["abrir_otra_vez"] = new
            {
                carpeta_dibujada_ms = Math.Round(gal2.FolderShownMs ?? -1), miniaturas_visibles_ms = Math.Round(gal2.VisibleThumbsMs ?? -1),
                del_disco = gal2.ThumbsFromDisk, hechas = gal2.ThumbsDone, guardadas_en_disco = files, mayor_bloqueo_ms = Math.Round(gal2.MaxStallMs),
            };
            AppLog.Info($"Autotest galería: abrir otra vez → carpeta {gal2.FolderShownMs:0} ms, miniaturas {gal2.VisibleThumbsMs:0} ms, {gal2.ThumbsFromDisk} del disco de {gal2.ThumbsDone}; {files} guardadas");
            if (gal2.ThumbsFromDisk == 0) Falla("la segunda vez no usó las miniaturas guardadas en disco");
        }
        finally { gal2.Close(); }
    }

    /// <summary>Para --autotest-reopen: la carpeta, el favorito de la subcarpeta y el LUT puesto en la cámara.</summary>
    void WriteReopenGallery(string cameraId, string lut)
    {
        if (_lutLib == null) return;
        var expect = new { carpeta = _lutLib.Root, favorito = _lutLib.RedPath, lut, camara = cameraId, total = _lutLib.Total };
        File.WriteAllText(Path.Combine(_o.OutDir, ReopenGalleryFile), JsonSerializer.Serialize(expect, new JsonSerializerOptions { WriteIndented = true }));
    }
}
