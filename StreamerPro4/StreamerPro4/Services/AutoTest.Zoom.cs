using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Acercar y encuadrar dentro de la forma. 1) La cámara de prueba en «Círculo» con borde naranja: antes y después de
/// 1.6× con el foco en (0.5, 0.35), el costo (cuadro con 1× contra 1.6×) y el panel. 2) La rueda y Alt + arrastrar
/// cambian el zoom y el encuadre; arrastrar sin Alt y las esquinas siguen moviendo y agrandando. 3) Píxeles exactos con
/// una imagen de coordenadas (rojo = x, verde = y de la fuente): cada píxel del lienzo dice qué punto de la fuente se ve.
/// 4) «Limpia» acercada = recorte del elemento y 0 filtros.
/// </summary>
public sealed partial class AutoTest
{
    const int CoordW = 1280, CoordH = 720;

    async Task CheckZoom(SourceVM cam, Dictionary<string, object> r)
    {
        var z = new Dictionary<string, object>();
        r["zoom"] = z;
        try
        {
            var eng = _vm.Engine!;
            var (cw, ch) = ObsEngine.Canvas;

            // ---- 1. Como la de Marcos: círculo con borde naranja en la esquina, antes y después
            var circle = SourceStyle.Preset(SourceStyle.PresetCorillo);
            circle.Shape = StyleShapes.Circle;
            _vm.SetStyle(cam, circle);
            _vm.ApplyTemplate(cam, LayoutTemplate.BottomRight);
            _vm.SelectedSource = cam;
            await Task.Delay(900);
            Shot("70-zoom-antes.png");
            var before = CanvasShot.Grab(eng);
            var v0 = _vm.VisibleRect(cam);
            before?.Save(Path.Combine(_o.OutDir, "70b-zoom-antes-lienzo.png"));
            before?.SaveZoom(Path.Combine(_o.OutDir, "70c-zoom-antes-cerca.png"), v0.CenterX, v0.CenterY, (int)Math.Ceiling(v0.W) + 12, 2);

            _vm.SetZoom(cam, CanvasKind.Horizontal, 1.6, 0.5, 0.35, final: true);
            await Task.Delay(900);
            Shot("71-zoom-despues.png");
            var after = CanvasShot.Grab(eng);
            after?.Save(Path.Combine(_o.OutDir, "71b-zoom-despues-lienzo.png"));
            after?.SaveZoom(Path.Combine(_o.OutDir, "71c-zoom-despues-cerca.png"), v0.CenterX, v0.CenterY, (int)Math.Ceiling(v0.W) + 12, 2);
            var v1 = _vm.VisibleRect(cam);
            z["camara"] = new
            {
                zoom = cam.Config.Style?.Zoom, foco = $"{cam.Config.Style?.FocusX:0.000},{cam.Config.Style?.FocusY:0.000}",
                misma_caja = Math.Abs(v1.X - v0.X) < 0.01 && Math.Abs(v1.W - v0.W) < 0.01,
                filtro = _vm.HasStyleFilter(cam.Config.Id),
            };
            if (cam.Config.Style is not { Zoom: 1.6 }) _failures.Add($"zoom: la cámara no quedó a 1.6× ({cam.Config.Style?.Zoom})");
            if (Math.Abs(v1.W - v0.W) > 0.01) _failures.Add("zoom: acercar cambió el tamaño de la forma en el lienzo");
            if (after != null && before != null)
            {
                // Lo de adentro del círculo cambió (se acercó), lo de afuera no.
                double inBefore = before.Luma(v0.X + v0.W * 0.3, v0.Y + v0.H * 0.3, v0.W * 0.4, v0.H * 0.4);
                double inAfter = after.Luma(v0.X + v0.W * 0.3, v0.Y + v0.H * 0.3, v0.W * 0.4, v0.H * 0.4);
                z["brillo_adentro"] = new { antes = Math.Round(inBefore, 1), despues = Math.Round(inAfter, 1) };
            }

            // Costo: el mismo círculo con borde a 1× contra 1.6× (mismo paso del filtro; alternado tres veces).
            var one = new List<double>(); var zoomed = new List<double>();
            int rendersOne = 0, rendersZoom = 0;
            for (int round = 0; round < 3; round++)
            {
                _vm.SetZoom(cam, CanvasKind.Horizontal, 1.0, 0.5, 0.5, final: true);
                await Task.Delay(700);
                int n0 = ObsStyleFilter.Renders;
                one.Add(await FrameMedianMs(6));
                rendersOne += ObsStyleFilter.Renders - n0;
                _vm.SetZoom(cam, CanvasKind.Horizontal, 1.6, 0.5, 0.35, final: true);
                await Task.Delay(700);
                n0 = ObsStyleFilter.Renders;
                zoomed.Add(await FrameMedianMs(6));
                rendersZoom += ObsStyleFilter.Renders - n0;
            }
            static double Med(List<double> v) { var c = v.OrderBy(x => x).ToList(); return Math.Round(c[c.Count / 2], 3); }
            var diffs = zoomed.Zip(one, (a, b) => a - b).ToList();
            z["costo"] = new
            {
                cuadro_ms_zoom_1 = Med(one), cuadro_ms_zoom_1_6 = Med(zoomed), diferencia_ms = Med(diffs),
                rondas_1 = one, rondas_1_6 = zoomed, dibujos_filtro_1 = rendersOne, dibujos_filtro_1_6 = rendersZoom,
                nota = "círculo con borde, mismo filtro en los dos; runner sin tarjeta (WARP) y x264 transmitiendo",
            };
            AppLog.Info($"Autotest zoom: cuadro (mediana de 3 rondas) a 1× {Med(one):0.000} ms, a 1.6× {Med(zoomed):0.000} ms, diferencia {Med(diffs):0.000} ms");

            // El panel: «Acercar» al 160 %, el encuadre y la pista.
            _window.RefreshSourceBar();
            _window.BotonEstilo.IsChecked = true;
            await Task.Delay(900);
            z["panel"] = new { acercar = _window.TextoAcercar.Text, pista = _window.PistaAcercar.Text };
            if (!_window.TextoAcercar.Text.StartsWith("160")) _failures.Add($"zoom: el panel no dice 160 % ({_window.TextoAcercar.Text})");
            if (!_window.PistaAcercar.Text.Contains("Alt")) _failures.Add($"zoom: falta la pista de la rueda y Alt ({_window.PistaAcercar.Text})");
            ShotPopup(_window.PanelEstilo.Child, "72-panel-acercar.png");
            // Colores del borde: el naranja Corillo primero, el rojo en vivo de Corillo y «+» al final (hasta dos filas).
            var swatches = _window.Colores.Children.OfType<System.Windows.Controls.Button>().ToList();
            var hexes = swatches.Select(b => b.CommandParameter as string ?? "+").ToList();
            double rows = swatches.Count == 0 ? 0 : Math.Round(_window.Colores.ActualHeight / 30.0, 1);
            z["colores"] = new { botones = hexes, alto_px = Math.Round(_window.Colores.ActualHeight, 1), filas_aprox = rows };
            if (hexes.FirstOrDefault() != "#FF5A1F") _failures.Add($"colores: el primero no es el naranja Corillo ({hexes.FirstOrDefault()})");
            if (!hexes.Contains("#FF2D55")) _failures.Add("colores: falta el rojo en vivo de Corillo #FF2D55");
            if (hexes.LastOrDefault() != "+") _failures.Add("colores: el último no es «+»");
            if (_window.Colores.ActualHeight > 2 * 34 + 2) _failures.Add($"colores: ocupan más de dos filas ({_window.Colores.ActualHeight:0} px)");
            // «+»: el selector con tono/saturación, brillo y hex; usar un color propio lo pone en el borde y lo recuerda.
            _window.OpenCustomColor();
            await Task.Delay(500);
            foreach (var hx in new[] { "#7A3CFF", "#00C2A8", "#FFB000", "#7A3CFF", "#E0115F" }) _window.UseCustomColor(hx, remember: true);
            await Task.Delay(700);
            var recent = _vm.Settings.RecentBorderColors.ToList();
            z["color_propio"] = new { borde = cam.Config.Style?.BorderColor, recientes = recent };
            if (cam.Config.Style?.BorderColor != "#E0115F") _failures.Add($"colores: el color propio no se puso en el borde ({cam.Config.Style?.BorderColor})");
            if (!recent.SequenceEqual(new[] { "#E0115F", "#7A3CFF", "#FFB000" })) _failures.Add($"colores: los últimos 3 no son los esperados ({string.Join(",", recent)})");
            ShotPopup(_window.PanelEstilo.Child, "72b-panel-colores-propio.png");
            SaveElement(_window.Colores.Parent as FrameworkElement, "72c-colores.png");
            _window.UseCustomColor("#FF5A1F", remember: false); // de vuelta al naranja (no cuenta como propio: está en la fila)
            _window.SelectorColor.Visibility = Visibility.Collapsed;
            await Task.Delay(700);

            SaveElement(_window.PistaAcercar.Parent as FrameworkElement ?? _window.PistaAcercar, "73-pista-acercar.png");
            SaveElement(_window.SeccionAcercar, "73b-seccion-acercar.png");
            // El cuadrito de encuadre: arrastrar el punto muy arriba se queda en la orilla posible (0.3125 a 1.6× en el círculo).
            _window.Encuadre.SimulateFocus(0.5, 0.05);
            await Task.Delay(400);
            double padY = cam.Config.Style?.FocusY ?? -1;
            z["cuadrito_arriba"] = Math.Round(padY, 4);
            if (Math.Abs(padY - 225.0 / 720.0) > 0.003) _failures.Add($"zoom: el cuadrito de encuadre no se quedó en la orilla ({padY:0.0000})");
            // El deslizador: se ve al momento y se guarda medio segundo después.
            _window.Acercar.Value = 2.0;
            await Task.Delay(900);
            z["deslizador"] = cam.Config.Style?.Zoom ?? 0;
            if (Math.Abs((cam.Config.Style?.Zoom ?? 0) - 2.0) > 1e-6) _failures.Add($"zoom: el deslizador no cambió el zoom ({cam.Config.Style?.Zoom})");
            _window.BotonEstilo.IsChecked = false;
            _vm.SetZoom(cam, CanvasKind.Horizontal, 1.6, 0.5, 0.35, final: true);
            await Task.Delay(300);

            // ---- 2. Rueda y Alt + arrastrar en la vista previa
            await CheckZoomMouse(cam, z);

            // ---- 3 y 4. Píxeles exactos con la imagen de coordenadas; «Limpia» con recorte
            await CheckZoomPixels(z);
        }
        catch (Exception ex) { _failures.Add("zoom: " + ex.Message); AppLog.Error("Autotest zoom", ex); }
    }

    async Task CheckZoomMouse(SourceVM cam, Dictionary<string, object> z)
    {
        var ed = _window.Editor;
        if (ed == null) { _failures.Add("zoom: no hay editor de la vista previa"); return; }
        var m = new Dictionary<string, object>();
        z["raton"] = m;
        _vm.ActiveCanvas = CanvasKind.Horizontal;
        _vm.SelectedSource = cam;
        await Task.Delay(300);
        var v = _vm.VisibleRect(cam);
        double z0 = cam.Config.Style!.Zoom;

        // Rueda hacia adelante en el centro: 1.6 → 1.76.
        var (sx, sy) = ed.CanvasToScreen(v.CenterX, v.CenterY);
        ed.SimulateWheel(sx, sy, 120);
        await Task.Delay(300);
        double z1 = cam.Config.Style!.Zoom;
        m["rueda_centro"] = $"{z0:0.000} → {z1:0.000}";
        if (Math.Abs(z1 - z0 * ZoomMath.WheelStep) > 0.01) _failures.Add($"zoom: la rueda no acercó ({m["rueda_centro"]})");

        // Rueda a la izquierda del centro: acerca hacia allá (el foco va a la izquierda).
        double fx0 = _vm.GetZoomFrame(cam, CanvasKind.Horizontal).FocusX;
        var (lx, ly) = ed.CanvasToScreen(v.X + v.W * 0.2, v.CenterY);
        ed.SimulateWheel(lx, ly, 120);
        await Task.Delay(300);
        double fx1 = _vm.GetZoomFrame(cam, CanvasKind.Horizontal).FocusX;
        m["rueda_izquierda_foco_x"] = $"{fx0:0.000} → {fx1:0.000}";
        if (!(fx1 < fx0 - 0.005)) _failures.Add($"zoom: la rueda no acercó alrededor del ratón ({m["rueda_izquierda_foco_x"]})");

        // Rueda hacia atrás: aleja.
        double z2 = cam.Config.Style!.Zoom;
        ed.SimulateWheel(sx, sy, -240);
        await Task.Delay(300);
        double z3 = cam.Config.Style!.Zoom;
        m["rueda_atras"] = $"{z2:0.000} → {z3:0.000}";
        if (!(z3 < z2 - 0.1)) _failures.Add($"zoom: la rueda hacia atrás no alejó ({m["rueda_atras"]})");

        // Rueda fuera de la cámara: nada.
        var (ox, oy) = ed.CanvasToScreen(40, 40);
        ed.SimulateWheel(ox, oy, 120);
        await Task.Delay(200);
        m["rueda_afuera_sin_cambio"] = Math.Abs(cam.Config.Style!.Zoom - z3) < 1e-9;
        if (Math.Abs(cam.Config.Style!.Zoom - z3) > 1e-9) _failures.Add("zoom: la rueda fuera de la cámara la acercó");

        // Se guarda medio segundo después (escenas.json).
        await Task.Delay(800);
        double saved = _vm.Store.LoadScenes()?.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Id == cam.Config.Id)?.Style?.Zoom ?? 0;
        m["guardado_tras_rueda"] = Math.Round(saved, 4);
        if (Math.Abs(saved - z3) > 1e-6) _failures.Add($"zoom: lo de la rueda no se guardó en escenas.json ({saved} y no {z3})");

        // Alt + arrastrar a la derecha: enseña lo de la izquierda (el foco baja) y la cámara no se mueve del sitio.
        var f0 = _vm.GetZoomFrame(cam, CanvasKind.Horizontal);
        var vb = _vm.VisibleRect(cam);
        var (ax0, ay0) = ed.CanvasToScreen(vb.CenterX, vb.CenterY);
        var (ax1, ay1) = ed.CanvasToScreen(vb.CenterX + vb.W * 0.25, vb.CenterY + vb.H * 0.15);
        ed.SimulateDrag(ax0, ay0, ax1, ay1, shift: false, alt: true);
        await Task.Delay(400);
        var f1 = _vm.GetZoomFrame(cam, CanvasKind.Horizontal);
        var va = _vm.VisibleRect(cam);
        m["alt_arrastrar"] = $"foco {f0.FocusX:0.000},{f0.FocusY:0.000} → {f1.FocusX:0.000},{f1.FocusY:0.000}; caja quieta {Math.Abs(va.X - vb.X) < 0.01 && Math.Abs(va.Y - vb.Y) < 0.01}";
        if (!(f1.FocusX < f0.FocusX - 0.01) || !(f1.FocusY < f0.FocusY - 0.005)) _failures.Add($"zoom: Alt + arrastrar no movió el encuadre ({m["alt_arrastrar"]})");
        if (Math.Abs(va.X - vb.X) > 0.01 || Math.Abs(va.Y - vb.Y) > 0.01) _failures.Add("zoom: Alt + arrastrar movió la cámara");
        if (Math.Abs(f1.Zoom - f0.Zoom) > 1e-9) _failures.Add("zoom: Alt + arrastrar cambió el zoom");

        // Arrastrar sin Alt sigue moviendo la cámara (y no toca el zoom ni el encuadre).
        var (bx0, by0) = ed.CanvasToScreen(va.CenterX, va.CenterY);
        var (bx1, by1) = ed.CanvasToScreen(va.CenterX - 200, va.CenterY - 100);
        ed.SimulateDrag(bx0, by0, bx1, by1, shift: false);
        await Task.Delay(400);
        var vm2 = _vm.VisibleRect(cam);
        var f2 = _vm.GetZoomFrame(cam, CanvasKind.Horizontal);
        m["arrastrar_mueve"] = $"{vm2.X - va.X:0.0},{vm2.Y - va.Y:0.0} (esperado ≈ -200,-100); zoom igual {Math.Abs(f2.Zoom - f1.Zoom) < 1e-9}";
        if (Math.Abs(vm2.X - va.X + 200) > 6 || Math.Abs(vm2.Y - va.Y + 100) > 6) _failures.Add($"zoom: arrastrar sin Alt ya no mueve ({m["arrastrar_mueve"]})");
        if (Math.Abs(f2.Zoom - f1.Zoom) > 1e-9 || Math.Abs(f2.FocusX - f1.FocusX) > 1e-9) _failures.Add("zoom: mover la cámara cambió el encuadre");

        // La esquina sigue cambiando el tamaño (el círculo sigue redondo).
        var (cx0, cy0) = ed.CanvasToScreen(vm2.Right, vm2.Bottom);
        var (cx1, cy1) = ed.CanvasToScreen(vm2.Right + 80, vm2.Bottom + 80);
        ed.SimulateDrag(cx0, cy0, cx1, cy1, shift: false);
        await Task.Delay(400);
        var vg = _vm.VisibleRect(cam);
        m["esquina_agranda"] = $"{vm2.W:0}→{vg.W:0}, redondo {Math.Abs(vg.W - vg.H) < 0.5}";
        if (vg.W < vm2.W + 40 || Math.Abs(vg.W - vg.H) > 0.5) _failures.Add($"zoom: la esquina ya no agranda ({m["esquina_agranda"]})");
        if (Math.Abs(_vm.GetZoomFrame(cam, CanvasKind.Horizontal).Zoom - f2.Zoom) > 1e-9) _failures.Add("zoom: agrandar cambió el zoom");

        ed.ForceShow = true; ed.Refresh();
        await Task.Delay(500);
        Shot("74-zoom-raton.png");
        ed.ForceShow = false; ed.Refresh();
        _vm.ApplyTemplate(cam, LayoutTemplate.BottomRight);
        AppLog.Info($"Autotest zoom con el ratón: rueda {m["rueda_centro"]}, alrededor del ratón {m["rueda_izquierda_foco_x"]}, atrás {m["rueda_atras"]}; Alt {m["alt_arrastrar"]}; mover {m["arrastrar_mueve"]}; esquina {m["esquina_agranda"]}");
    }

    /// <summary>Una imagen donde el rojo dice la x y el verde la y de cada píxel (0..255 a lo ancho y a lo alto).</summary>
    string CoordinateImage()
    {
        string path = Path.Combine(_o.OutDir, "zoom-coordenadas.png");
        var px = new byte[CoordW * CoordH * 4];
        for (int y = 0; y < CoordH; y++)
            for (int x = 0; x < CoordW; x++)
            {
                int i = (y * CoordW + x) * 4;
                px[i] = 60; // B
                px[i + 1] = (byte)Math.Round(255.0 * y / (CoordH - 1)); // G = y
                px[i + 2] = (byte)Math.Round(255.0 * x / (CoordW - 1)); // R = x
                px[i + 3] = 255;
            }
        Screenshot.SavePng(BitmapSource.Create(CoordW, CoordH, 96, 96, PixelFormats.Bgra32, null, px, CoordW * 4), path);
        return path;
    }

    static (double X, double Y) SourcePoint(CanvasShot s, double x, double y)
    {
        // Promedio de 3×3 (quita el ruido del redondeo de 8 bits).
        double r = 0, g = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++) { var c = s.At(x + dx, y + dy); r += c.R; g += c.G; }
        return (r / 9 / 255.0 * (CoordW - 1), g / 9 / 255.0 * (CoordH - 1));
    }

    /// <summary>
    /// Compara puntos de lo que se ve con la ventana esperada de la fuente (x0, y0, ancho, alto): el punto (u, v) de la
    /// forma tiene que enseñar el píxel x0 + u·ancho, y0 + v·alto de la fuente.
    /// </summary>
    List<string> ComparePoints(CanvasShot s, LayoutRect vis, (double X, double Y, double W, double H) expect, string what, double tol = 9)
    {
        var rows = new List<string>();
        foreach (var (u, v) in new[] { (0.5, 0.5), (0.25, 0.5), (0.75, 0.5), (0.5, 0.25), (0.5, 0.75) })
        {
            var (gx, gy) = SourcePoint(s, vis.X + u * vis.W, vis.Y + v * vis.H);
            double ex = expect.X + u * expect.W, ey = expect.Y + v * expect.H;
            rows.Add($"({u:0.00},{v:0.00}) fuente {gx:0},{gy:0} esperado {ex:0},{ey:0}");
            if (Math.Abs(gx - ex) > tol || Math.Abs(gy - ey) > tol) _failures.Add($"zoom: {what} en ({u:0.00},{v:0.00}) enseña {gx:0},{gy:0} y no {ex:0},{ey:0}");
        }
        return rows;
    }

    async Task CheckZoomPixels(Dictionary<string, object> z)
    {
        var eng = _vm.Engine!;
        var (cw, ch) = ObsEngine.Canvas;
        var px = new Dictionary<string, object>();
        z["pixeles"] = px;
        var hidden = _vm.Sources.Where(s => s.Visible && !s.Config.IsAudioOnly).ToList();
        foreach (var s in hidden) s.Visible = false;
        var cfg = MainWindow.FileSource(SourceKind.Image, CoordinateImage());
        cfg.Name = "Coordenadas de prueba";
        try
        {
            _vm.AddSource(cfg);
            var src = Find(cfg.Id);
            for (int i = 0; i < 20 && (src?.Obs?.BaseWidth ?? 0) == 0; i++) await Task.Delay(250);
            await Task.Delay(1200);
            if (src?.Obs == null || src.Obs.BaseWidth != CoordW) { _failures.Add("zoom: no cargó la imagen de coordenadas"); return; }

            // Círculo con borde, grande en el medio (más píxeles = medida más fina).
            var circle = SourceStyle.Preset(SourceStyle.PresetCorillo);
            circle.Shape = StyleShapes.Circle;
            _vm.SetStyle(src, circle);
            double d = ch * 0.8;
            _vm.SetVisibleRect(src, new LayoutRect((cw - d) / 2, (ch - d) / 2, d, d), false, final: true);
            await Task.Delay(900);

            // 1×: el cuadrado del centro de la fuente (280..1000 a lo ancho, todo a lo alto).
            var vis = _vm.VisibleRect(src);
            var s1 = CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            s1.Save(Path.Combine(_o.OutDir, "75-zoom-coordenadas-1x.png"));
            px["circulo_1x"] = ComparePoints(s1, vis, (280, 0, 720, 720), "círculo a 1×");

            // 1.6× con el foco en (0.5, 0.35): ventana de 450×450 con centro en (640, 252) → 415..865 y 27..477.
            _vm.SetZoom(src, CanvasKind.Horizontal, 1.6, 0.5, 0.35, final: true);
            await Task.Delay(900);
            var s2 = CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            s2.Save(Path.Combine(_o.OutDir, "76-zoom-coordenadas-1_6x.png"));
            px["circulo_1_6x"] = ComparePoints(s2, vis, (415, 27, 450, 450), "círculo a 1.6×");
            // Ampliado y corrido: lo mismo de ancho en el lienzo enseña 1.6 veces menos de la fuente.
            var (l25, _) = SourcePoint(s1, vis.X + 0.25 * vis.W, vis.CenterY); var (l75, _) = SourcePoint(s1, vis.X + 0.75 * vis.W, vis.CenterY);
            var (m25, _) = SourcePoint(s2, vis.X + 0.25 * vis.W, vis.CenterY); var (m75, _) = SourcePoint(s2, vis.X + 0.75 * vis.W, vis.CenterY);
            double mag = (l75 - l25) / Math.Max(1, m75 - m25);
            var (_, c1y) = SourcePoint(s1, vis.CenterX, vis.CenterY); var (_, c2y) = SourcePoint(s2, vis.CenterX, vis.CenterY);
            px["ampliacion"] = Math.Round(mag, 3);
            px["centro_y_fuente"] = $"{c1y:0} → {c2y:0} (esperado 360 → 252)";
            if (Math.Abs(mag - 1.6) > 0.06) _failures.Add($"zoom: la ampliación medida es {mag:0.000} y no 1.6");
            if (Math.Abs(c2y - 252) > 9) _failures.Add($"zoom: el centro no se corrió hacia arriba ({px["centro_y_fuente"]})");
            // El borde naranja sigue en la orilla del círculo.
            double half = SourceStyle.DefaultBorder * ch / 1080.0 / 2;
            var edge = s2.At(vis.CenterX, vis.Y + half);
            px["borde_arriba"] = Rgb(edge);
            if (!IsOrange(edge)) _failures.Add($"zoom: el borde del círculo acercado no es naranja ({Rgb(edge)})");
            s2.SaveZoom(Path.Combine(_o.OutDir, "76b-zoom-coordenadas-cerca.png"), vis.CenterX, vis.Y + 20, 64, 6);

            // ---- «Limpia» acercada: recorte del elemento y 0 filtros (gratis)
            _vm.SetStyle(src, SourceStyle.Preset(SourceStyle.PresetClean).WithFraming(src.Config.Style));
            await Task.Delay(900);
            var crop = _vm.ItemCrop(src);
            int filters = ObsFilter.CountOn(eng, src.Obs!);
            var visC = _vm.VisibleRect(src);
            var s3 = CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            s3.Save(Path.Combine(_o.OutDir, "77-zoom-limpia-recorte.png"));
            // La fuente entera acercada 1.6×: 800×450 con centro en (640, 252) → 240..1040 y 27..477.
            px["limpia_1_6x"] = ComparePoints(s3, visC, (240, 27, 800, 450), "«Limpia» a 1.6×");
            px["limpia"] = new { recorte = $"{crop.L},{crop.T},{crop.R},{crop.B}", filtros_en_libobs = filters, filtro_estilo = _vm.HasStyleFilter(cfg.Id) };
            if (crop != (240, 27, 240, 243)) _failures.Add($"zoom: el recorte de «Limpia» es {crop} y no (240, 27, 240, 243)");
            if (filters != 0 || _vm.HasStyleFilter(cfg.Id)) _failures.Add($"zoom: «Limpia» acercada tiene {filters} filtros (tiene que ser 0)");
            // De vuelta a 1×: sin recorte y sin filtros.
            _vm.SetZoom(src, CanvasKind.Horizontal, 1.0, 0.5, 0.5, final: true);
            await Task.Delay(600);
            var crop1 = _vm.ItemCrop(src);
            int filters1 = ObsFilter.CountOn(eng, src.Obs!);
            px["limpia_1x"] = new { recorte = $"{crop1.L},{crop1.T},{crop1.R},{crop1.B}", filtros_en_libobs = filters1 };
            if (crop1 != (0, 0, 0, 0) || filters1 != 0) _failures.Add($"zoom: «Limpia» a 1× quedó con recorte {crop1} o {filters1} filtros");
            AppLog.Info($"Autotest zoom píxeles: ampliación {mag:0.000}, centro {px["centro_y_fuente"]}, borde {Rgb(edge)}; Limpia recorte {crop}, {filters} filtros; a 1× {crop1}, {filters1} filtros");
        }
        finally
        {
            if (Find(cfg.Id) is { } coord) _vm.RemoveSource(coord);
            foreach (var s in hidden) s.Visible = true;
            await Task.Delay(500);
        }
    }

    /// <summary>Foto de un pedazo de la interfaz (WPF lo dibuja solo; sirve para la pista y la sección del panel).</summary>
    void SaveElement(FrameworkElement? el, string file)
    {
        try
        {
            if (el == null || el.ActualWidth <= 0 || el.ActualHeight <= 0) { AppLog.Info($"Captura {file}: sin tamaño"); return; }
            double scale = 2;
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(el.ActualWidth * scale) + 16, (int)Math.Ceiling(el.ActualHeight * scale) + 16, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1B, 0x21, 0x30)), null, new Rect(0, 0, el.ActualWidth + 8, el.ActualHeight + 8));
                dc.DrawRectangle(new VisualBrush(el), null, new Rect(4, 4, el.ActualWidth, el.ActualHeight));
            }
            rtb.Render(dv);
            bool ok = Screenshot.SavePng(rtb, Path.Combine(_o.OutDir, file));
            AppLog.Info($"Captura {file}: {(ok ? "ok" : "falló")}");
        }
        catch (Exception ex) { AppLog.Warn($"Captura {file}: {ex.Message}"); }
    }
}
