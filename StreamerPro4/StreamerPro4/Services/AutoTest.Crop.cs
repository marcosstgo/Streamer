using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// --solo-recorte: recortar por los lados arrastrando, «Cuadrado», «Quitar recorte» y que el menú no tape la cámara. La
    /// fuente es una imagen donde el color dice de qué punto salió (rojo = a lo ancho, verde = a lo alto): así se ve si algo
    /// se movió, se deformó o se recortó de más.
    /// </summary>
    async Task CheckSideCrop()
    {
        var r = new Dictionary<string, object>();
        _result["recorte_lados"] = r;
        void Expect(bool ok, string what) { if (!ok) _failures.Add("recorte: " + what); }
        Expect(_window.PantallaInicio.Visibility == Visibility.Collapsed && _window.Cuerpo.IsVisible, "la pantalla del logo no se quitó al abrir");
        _window.PantallaInicio.BeginAnimation(UIElement.OpacityProperty, null);
        _window.PantallaInicio.Visibility = Visibility.Visible;
        await Task.Delay(300);
        Expect(!_window.GiroHalo.HasAnimatedProperties && !_window.GiroAnillo.HasAnimatedProperties, "la aurora del logo sigue girando después de abrir");
        _window.BarraInicio.IsIndeterminate = true;
        _window.SpinAurora(true);
        await Task.Delay(900);
        Draw(_window.PantallaInicio, "r-inicio.png");
        Expect(System.Windows.Media.RenderCapability.Tier >> 16 == 0 || _window.GiroHalo.Angle > 5, "la aurora del logo no gira");
        _window.SpinAurora(false);
        _window.BarraInicio.IsIndeterminate = false;
        _window.PantallaInicio.Visibility = Visibility.Collapsed;
        const int SW = 1600, SH = 900;
        string png = Path.Combine(_o.OutDir, "mapa.png");
        var px = new byte[SW * SH * 4];
        for (int y = 0; y < SH; y++)
            for (int x = 0; x < SW; x++)
            {
                int i = (y * SW + x) * 4;
                px[i] = 128; px[i + 1] = (byte)(255.0 * y / SH); px[i + 2] = (byte)(255.0 * x / SW); px[i + 3] = 255;
            }
        Screenshot.SavePng(BitmapSource.Create(SW, SH, 96, 96, PixelFormats.Bgra32, null, px, SW * 4), png);
        var (cw, ch) = ObsEngine.Canvas;
        var cfg = new SourceConfig { Kind = SourceKind.Image, Name = "Mapa", Settings = { ["file"] = png } };
        cfg.Transform = SourceTransform.FromCanvas(new LayoutRect(cw * 0.3, ch * 0.3, cw * 0.4, ch * 0.4), cw, ch);
        foreach (var s in _vm.Sources.Where(s => s.Visible && !s.Config.IsAudioOnly).ToList()) s.Visible = false;
        _vm.AddSource(cfg);
        var src = _vm.SelectedSource!;
        await Task.Delay(900);
        var ed = _window.Editor!;
        double perPx = 0; { var a = ed.CanvasToScreen(0, 0); var b = ed.CanvasToScreen(cw, 0); perPx = (double)cw / Math.Max(1, b.X - a.X); }
        double tol = 2 * perPx + 2;

        // Cada punto de lo que se ve tiene que salir de donde dice «win» (píxeles de la fuente).
        async Task Look(string name, LayoutRect win, bool inset = false)
        {
            await Task.Delay(450);
            var shot = CanvasShot.Grab(_vm.Engine!) ?? throw new InvalidOperationException("no se pudo leer el lienzo");
            shot.Save(Path.Combine(_o.OutDir, $"r-{name}.png"));
            var v = _vm.VisibleRect(src);
            double worst = 0; int seen = 0;
            foreach (double u in new[] { 0.06, 0.5, 0.94 })
                foreach (double w in new[] { 0.06, 0.5, 0.94 })
                {
                    if (inset && u != 0.5 && w != 0.5) continue; // las esquinas redondas no se ven
                    double x = v.X + v.W * u, y = v.Y + v.H * w;
                    if (x < 1 || y < 1 || x > cw - 2 || y > ch - 2) continue;
                    var c = shot.At(x, y); seen++;
                    worst = Math.Max(worst, Math.Max(Math.Abs(c.R / 255.0 - (win.X + win.W * u) / SW), Math.Abs(c.G / 255.0 - (win.Y + win.H * w) / SH)));
                }
            Expect(seen >= 4, $"{name}: casi nada de la fuente quedó en el lienzo ({seen} puntos)");
            // Justo afuera, por los cuatro lados, no hay imagen (el mapa siempre lleva azul 128; el fondo es negro).
            var outside = new[] { (v.Right + 6, v.CenterY), (v.X - 6, v.CenterY), (v.CenterX, v.Y - 6), (v.CenterX, v.Bottom + 6) }
                .Where(p => p.Item1 > 0 && p.Item1 < cw - 1 && p.Item2 > 0 && p.Item2 < ch - 1).Select(p => shot.At(p.Item1, p.Item2)).ToList();
            Expect(outside.Count > 0 && outside.All(c => c.B < 20), $"{name}: hay imagen fuera del recorte");
            r[name] = new { visto = $"{v.X:0},{v.Y:0} {v.W:0}x{v.H:0}", ventana = $"{win.X:0},{win.Y:0} {win.W:0}x{win.H:0}", error = Math.Round(worst, 4), afuera = string.Join(" ", outside.Select(Rgb)), recorte = _vm.ItemCrop(src).ToString(), filtro = _vm.HasStyleFilter(cfg.Id) };
            Expect(worst < 0.02, $"{name}: la imagen no sale de donde debe (se va {worst:P1})");
        }
        LayoutRect Win() => _vm.GetZoomFrame(src, CanvasKind.Horizontal).Window;
        void Drag(int side, double dx, double dy, bool lost = false)
        {
            var v = _vm.VisibleRect(src);
            var (mx, my) = LayoutMath.SideCenter(v, side);
            var a = ed.CanvasToScreen(mx, my); var b = ed.CanvasToScreen(mx + dx, my + dy);
            ed.SimulateDrag(a.X, a.Y, b.X, b.Y, false, captureLost: lost);
        }
        bool Same(LayoutRect a, LayoutRect b, double t) => Math.Abs(a.X - b.X) < t && Math.Abs(a.Y - b.Y) < t && Math.Abs(a.Right - b.Right) < t && Math.Abs(a.Bottom - b.Bottom) < t;

        try
        {
            var whole = _vm.VisibleRect(src);
            await Look("entera", new LayoutRect(0, 0, SW, SH));
            Expect(_vm.ItemCrop(src) == default && !_vm.HasStyleFilter(cfg.Id), "sin recortar ya tenía recorte o filtro");

            // ---- El lado derecho hacia adentro: el izquierdo no se mueve y la imagen tampoco
            Drag(LayoutMath.SideRight, -whole.W * 0.3, 0);
            var v1 = _vm.VisibleRect(src);
            Expect(Math.Abs(v1.X - whole.X) < 1 && Math.Abs(v1.H - whole.H) < 1 && Math.Abs(v1.W - whole.W * 0.7) < tol, $"el lado derecho dejó {v1.W:0}x{v1.H:0} en {v1.X:0}");
            await Look("derecha", new LayoutRect(0, 0, SW * v1.W / whole.W, SH));
            Expect(!_vm.HasStyleFilter(cfg.Id), "«Limpia» recortada puso un filtro");

            // ---- Y el de arriba, y el izquierdo: la imagen sigue en su sitio
            Drag(LayoutMath.SideTop, 0, whole.H * 0.2);
            Drag(LayoutMath.SideLeft, whole.W * 0.1, 0);
            var v2 = _vm.VisibleRect(src);
            LayoutRect From(LayoutRect v) => new((v.X - whole.X) / whole.W * SW, (v.Y - whole.Y) / whole.H * SH, v.W / whole.W * SW, v.H / whole.H * SH);
            await Look("tres_lados", From(v2));
            Expect(Math.Abs(v2.Bottom - whole.Bottom) < 1.5 && Math.Abs(v2.Right - v1.Right) < 1.5, "el lado contrario se movió");

            // ---- Las esquinas respetan el recorte
            var br = ed.CanvasToScreen(v2.Right, v2.Bottom); var to = ed.CanvasToScreen(v2.Right + 90, v2.Bottom + 60);
            var cut = Win();
            ed.SimulateDrag(br.X, br.Y, to.X, to.Y, false);
            var v3 = _vm.VisibleRect(src);
            Expect(v3.W > v2.W + 20 && Math.Abs(v3.W / v3.H - v2.W / v2.H) < 0.01, "la esquina no respetó la proporción del recorte");
            await Look("esquina", cut);

            // ---- Con forma (filtro): lo mismo, y volver a «Limpia» no pierde el recorte a mano
            _window.RefreshSourceBar();
            Click(_window.EstiloRedondeada);
            await Look("redondeada", cut, inset: true);
            Expect(_vm.HasStyleFilter(cfg.Id) && _vm.ItemCrop(src) == default, "redondeada: el recorte tenía que ir en el filtro");
            var before = _vm.VisibleRect(src);
            Drag(LayoutMath.SideRight, before.W * 2, 0); // muy afuera: se para donde se acaba la imagen
            Expect(Math.Abs(Win().Right - SW) < 1.5, $"hacia afuera no llegó al final de la imagen ({Win().Right:0})");
            await Look("redondeada_afuera", Win(), inset: true);
            Click(_window.EstiloLimpia);
            Expect(src.Config.Style!.ViewAspect > 0, "«Limpia» perdió el recorte hecho a mano");

            // ---- «Quitar recorte»
            _window.BotonEstilo.IsChecked = true;
            await Task.Delay(500);
            Expect(_window.BotonQuitarRecorte.IsVisible, "no sale «Quitar recorte»");
            Draw((FrameworkElement)((Border)_window.PanelEstilo.Child).Child, "r-panel.png");
            // Los colores de la aurora, desde el menú: el botón nuevo se guarda en la fuente.
            var plain = (src.Config.Style ?? new SourceStyle()).Clone(); var aurora = plain.Clone(); aurora.Border = true; aurora.BorderAnim = BorderAnims.Aurora;
            _window.BotonEstilo.IsChecked = false; _vm.SetStyle(src, aurora); await Task.Delay(300);
            _window.BotonEstilo.IsChecked = true; await Task.Delay(500);
            _window.PaletasAurora.Children.OfType<RadioButton>().First(b => (string)b.Tag == AuroraPalettes.StreamerPro).IsChecked = true;
            await Task.Delay(300);
            Expect(src.Config.Style?.AuroraColors == AuroraPalettes.StreamerPro, "el botón «Streamer Pro» no cambió los colores de la aurora");
            Draw((FrameworkElement)_window.FilaAurora, "r-paletas.png");
            _window.BotonEstilo.IsChecked = false; _vm.SetStyle(src, plain); await Task.Delay(300);
            _window.BotonEstilo.IsChecked = true; await Task.Delay(500);
            Click(_window.BotonQuitarRecorte);
            Expect(src.Config.Style is not { IsFramed: true } && _vm.ItemCrop(src) == default, "«Quitar recorte» no lo quitó");
            await Look("sin_recorte", new LayoutRect(0, 0, SW, SH));
            Expect(!_window.BotonQuitarRecorte.IsVisible, "sin recorte, «Quitar recorte» sigue");

            // ---- «Cuadrado» de un toque, y se nota cuál está puesto
            Click(_window.EstiloCuadrado);
            var sq = _vm.VisibleRect(src);
            Expect(Math.Abs(sq.W - sq.H) < 0.5 && !_vm.HasStyleFilter(cfg.Id), $"«Cuadrado» dio {sq.W:0.0}x{sq.H:0.0}, o puso un filtro");
            Expect((string)_window.EstiloCuadrado.Tag == "True" && (string)_window.EstiloLimpia.Tag == "", "no se marca «Cuadrado»");
            await Look("cuadrado", new LayoutRect((SW - SH) / 2.0, 0, SH, SH));
            // Alt + arrastrar mueve lo que se ve dentro del cuadrado
            var c0 = ed.CanvasToScreen(sq.CenterX, sq.CenterY); var c1 = ed.CanvasToScreen(sq.CenterX + sq.W * 0.2, sq.CenterY);
            ed.SimulateDrag(c0.X, c0.Y, c1.X, c1.Y, false, alt: true);
            Expect(Win().X < (SW - SH) / 2.0 - 60, "Alt + arrastrar no movió lo que se ve en el cuadrado");
            await Look("cuadrado_movido", Win());
            Click(_window.EstiloCirculo);
            Click(_window.EstiloLimpia);
            Expect(Math.Abs(_vm.VisibleRect(src).W / _vm.VisibleRect(src).H - 16.0 / 9) < 0.01, "de «Cuadrado» a «Limpia» no volvió su forma");
            _window.BotonEstilo.IsChecked = false;

            // ---- Plantilla de esquina con la cuadrada, y Alt+Tab a mitad de un lado
            Click(_window.EstiloCuadrado);
            _vm.ApplyTemplate(src, LayoutTemplate.BottomRight);
            Expect(_vm.CurrentTemplate(src) == LayoutTemplate.BottomRight, "la cuadrada en la esquina no marca la plantilla");
            Drag(LayoutMath.SideLeft, 40, 0, lost: true);
            Expect(!ed.Dragging && src.Config.Style!.ViewAspect < 0.97, "al perder el ratón, el lado no se quedó donde se veía");

            // ---- A pantalla completa solo se agarra el tirador: la orilla no recorta
            _vm.SetStyle(src, SourceStyle.Preset(SourceStyle.PresetClean));
            _vm.FullScreen(src);
            await Task.Delay(200);
            var e0 = ed.CanvasToScreen(cw - 1, ch * 0.2);
            ed.SimulateDrag(e0.X - 1, e0.Y, e0.X - 41, e0.Y, false);
            Expect(src.Config.Style is not { IsFramed: true }, "mover el juego por la orilla lo recortó");
            _vm.FullScreen(src);
            Drag(LayoutMath.SideRight, -cw * 0.25, 0);
            await Look("completa_recortada", new LayoutRect(0, 0, SW * _vm.VisibleRect(src).W / cw, SH));

            // ---- El menú se abre donde no tape la fuente
            var places = new List<object>();
            foreach (var (name, box) in new[] { ("arriba_derecha", new LayoutRect(cw * 0.6, 0, cw * 0.4, ch * 0.4)), ("arriba_izquierda", new LayoutRect(0, 0, cw * 0.4, ch * 0.4)),
                ("centro", new LayoutRect(cw * 0.3, ch * 0.3, cw * 0.4, ch * 0.4)), ("abajo_derecha", new LayoutRect(cw * 0.7, ch * 0.7, cw * 0.3, ch * 0.3)) })
            {
                _vm.SetStyle(src, SourceStyle.Preset(SourceStyle.PresetClean));
                _vm.SetVisibleRect(src, box, false, true);
                foreach (var (b, p) in new[] { ((ToggleButton)_window.BotonEstilo, _window.PanelEstilo), (_window.BotonColor, _window.PanelColor) })
                {
                    b.IsChecked = true;
                    await Task.Delay(350);
                    var el = (FrameworkElement)p.Child;
                    Expect(p.IsOpen && el.IsVisible, $"menú {name}: no abrió");
                    var a = el.PointToScreen(new Point(0, 0)); var z = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
                    var at = new LayoutRect(a.X, a.Y, z.X - a.X, z.Y - a.Y);
                    var cam = _window.SelectedOnScreen()!.Value;
                    places.Add(new { name, menu = $"{at.X:0},{at.Y:0} {at.W:0}x{at.H:0}", fuente = $"{cam.X:0},{cam.Y:0} {cam.W:0}x{cam.H:0}" });
                    Expect(PanelPlacement.Overlap(at, cam) < 1, $"menú {p.Name} {name}: tapa la fuente");
                    b.IsChecked = false;
                    await Task.Delay(150);
                }
            }
            r["menu"] = places;

            // ---- Vertical: «Cuadrado» y quitarlo, con y sin forma
            _window.SelectFormat(OutputFormat.Both);
            _vm.ActiveCanvas = CanvasKind.Vertical;
            await Task.Delay(700);
            _vm.FullVertical(src);
            Click(_window.EstiloCuadrado);
            var vq = _vm.VerticalVisibleRect(src);
            Expect(Math.Abs(vq.W - vq.H) < 1 && vq.X >= -1 && vq.Right <= VerticalMath.Width + 1, $"vertical: «Cuadrado» dio {vq.W:0}x{vq.H:0} en {vq.X:0}");
            Click(_window.EstiloRedondeada);
            vq = _vm.VerticalVisibleRect(src);
            Expect(Math.Abs(vq.W - vq.H) < 1, "vertical: la redondeada no siguió cuadrada");
            _vm.Uncrop(src);
            vq = _vm.VerticalVisibleRect(src);
            Expect(Math.Abs(vq.W / vq.H - 16.0 / 9) < 0.01, "vertical: «Quitar recorte» no volvió la imagen entera");
            _vm.ActiveCanvas = CanvasKind.Horizontal;

            // ---- Vertical: sin acercar, si cabe, la imagen no se mueve al quitar el recorte
            _vm.ActiveCanvas = CanvasKind.Vertical;
            _vm.SetActiveStyle(src, SourceStyle.Preset(SourceStyle.PresetRounded), true);
            _vm.SetVerticalRect(src, new LayoutRect(200, 800, 640, 360), true);
            var small = _vm.VerticalVisibleRect(src);
            var side = SourceStyle.Preset(SourceStyle.PresetRounded); side.ViewAspect = 1; side.FocusX = 0.35;
            _vm.SetActiveStyle(src, side, true);
            var bf = _vm.GetZoomFrame(src, CanvasKind.Vertical).Window;
            var shown = _vm.VerticalVisibleRect(src);
            _vm.Uncrop(src);
            var af = _vm.VerticalVisibleRect(src);
            double sc = shown.W / bf.W;
            Expect(Math.Abs(af.W - SW * sc) < 1.5 && Math.Abs(af.X - (shown.X - bf.X * sc)) < 1.5 && Math.Abs(af.H - SH * sc) < 1.5 && Math.Abs(af.Y - (shown.Y - bf.Y * sc)) < 1.5, $"vertical: «Quitar recorte» movió la imagen ({af.X:0} {af.W:0}, era {small.X:0} {small.W:0})");
            _vm.ActiveCanvas = CanvasKind.Horizontal;

            // ---- Recortar a lo ancho y a lo alto por igual también se puede quitar; y hasta el tope no se pierde
            _vm.SetStyle(src, SourceStyle.Preset(SourceStyle.PresetClean));
            var home = new LayoutRect(cw * 0.2, ch * 0.2, cw * 0.5, ch * 0.5);
            _vm.SetVisibleRect(src, home, false, true);
            _vm.BeginSide(src, LayoutMath.SideRight);
            _vm.SetSideRect(src, home with { W = home.W / 2 }, true);
            _vm.BeginSide(src, LayoutMath.SideBottom);
            _vm.SetSideRect(src, home with { W = home.W / 2, H = home.H / 2 }, true);
            Expect(_vm.CanUncrop(src), "recortada por igual a lo ancho y a lo alto, no deja quitar el recorte");
            await Look("por_igual", new LayoutRect(0, 0, SW / 2, SH / 2));
            r["ms_por_cuadro_recortada"] = await FrameMedianMs();
            _vm.Uncrop(src);
            Expect(Same(_vm.VisibleRect(src), home, 1.5), "«Quitar recorte» no volvió a su sitio");
            await Look("de_vuelta", new LayoutRect(0, 0, SW, SH));
            r["ms_por_cuadro_entera"] = await FrameMedianMs();
            var lim = _vm.BeginSide(src, LayoutMath.SideRight);
            _vm.SetSideRect(src, home with { W = lim.Min - home.X }, true);
            Expect(src.Config.Style!.ViewAspect > 0, "al recortar hasta el tope se perdió el recorte");
            _vm.Uncrop(src);

            // ---- Lo guardado vuelve igual
            Click(_window.EstiloCuadrado);
            var json = System.Text.Json.JsonSerializer.Serialize(src.Config.Style);
            Expect(System.Text.Json.JsonSerializer.Deserialize<SourceStyle>(json)!.Normalize().IsSquareView, "el cuadrado no se guarda");
        }
        catch (Exception ex) { _failures.Add("recorte: " + ex); }

        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
}
