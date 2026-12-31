using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>
/// Ventana de lado (monitor vertical): la app en 1080×1920 (escala 100 %) y 720×1280 (1080×1920 al 150 %), en
/// «Horizontal» y en «Horizontal + Vertical», y de vuelta a 1600×900. Revisa que nada se salga por los lados, que
/// SALIR EN VIVO se vea entero, que la vista previa ocupe el ancho con su proporción y que la ancha quede igualita.
/// Capturas 80–88 (83 y 83b: pestañas del medio al 125 %; 88: media pantalla 1080×960).
/// </summary>
public sealed partial class AutoTest
{
    async Task CheckAdaptiveLayout()
    {
        var r = new Dictionary<string, object>();
        _result["disposicion"] = r;
        try
        {
            var format = _vm.Format;
            if (format != OutputFormat.Horizontal) _window.SelectFormat(OutputFormat.Horizontal);
            // Una fuente de imagen escogida: así sale también la barra de posición y estilo de la vista previa.
            var selected = _vm.SelectedSource;
            _vm.SelectedSource = _vm.Sources.FirstOrDefault(s => !s.Config.IsAudioOnly) ?? selected;

            await Size(1600, 900, "80-ancha-1600x900.png", r);
            var before = Bounds();
            await Size(1080, 1920, "81-de-lado-1080x1920.png", r);
            await Size(720, 1280, "82-de-lado-720x1280.png", r);
            await Size(864, 1536, "83-de-lado-864x1536.png", r); // 1080×1920 al 125 %: no cabe todo, pestañas
            _window.SelectMiddleTab("escenas");
            await Size(864, 1537, "83b-de-lado-864x1536-escenas.png", r);
            _window.SelectMiddleTab("mezclador");
            await Size(1080, 960, "88-media-pantalla-1080x960.png", r);
            _window.SelectFormat(OutputFormat.Both);
            await Size(1080, 1920, "84-de-lado-1080x1920-ambos.png", r);
            await Size(720, 1280, "85-de-lado-720x1280-ambos.png", r);
            _window.SelectFormat(OutputFormat.Vertical);
            await Size(1080, 1920, "87-de-lado-1080x1920-solo-vertical.png", r);
            _window.SelectFormat(OutputFormat.Horizontal);
            await Size(1600, 900, "86-ancha-otra-vez.png", r);


            // La ancha queda exactamente igual que antes de apilarla.
            var after = Bounds();
            // (la barra de la fuente va centrada entre el nombre y los fps, que cambian solos: de ella no cuenta la X)
            var moved = before.Where(kv => !after.TryGetValue(kv.Key, out var a) || !Near(kv.Key == "BarraFuente" ? a with { X = kv.Value.X } : a, kv.Value)).Select(kv => $"{kv.Key} {kv.Value} → {after.GetValueOrDefault(kv.Key)}").ToList();
            r["ancha_igual_al_volver"] = moved.Count == 0;
            if (moved.Count > 0) _failures.Add("disposición: al volver a ancha cambió " + string.Join("; ", moved));
            AppLog.Info($"Autotest disposición: ancha igual al volver: {moved.Count == 0}{(moved.Count > 0 ? " (" + string.Join("; ", moved) + ")" : "")}");

            _vm.SelectedSource = selected;
            if (format != _vm.Format) _window.SelectFormat(format);
            await Task.Delay(800);
        }
        catch (Exception ex)
        {
            AppLog.Error("Autotest disposición", ex);
            _failures.Add("disposición: excepción: " + ex.Message);
        }
    }

    /// <summary>Qué se ve del medio sin deslizar: alto visible del mezclador y su contenido, alto de las listas.</summary>
    object Medio()
    {
        var mix = (ScrollViewer)_window.FindName("MezcladorScroll");
        var medio = (ScrollViewer)_window.FindName("MedioCompacto");
        var fuentes = (FrameworkElement)_window.FindName("TarjetaFuentes");
        return new
        {
            mezclador_visible = mix.IsVisible ? Math.Round(mix.ViewportHeight) : 0,
            mezclador_contenido = mix.IsVisible ? Math.Round(mix.ExtentHeight) : 0,
            listas_alto = fuentes.IsVisible ? Math.Round(fuentes.ActualHeight) : 0,
            medio_desliza = medio.IsVisible ? Math.Round(medio.ScrollableHeight) : 0,
        };
    }

    static bool Near(Rect a, Rect b) => Math.Abs(a.X - b.X) < 0.6 && Math.Abs(a.Y - b.Y) < 0.6 && Math.Abs(a.Width - b.Width) < 0.6 && Math.Abs(a.Height - b.Height) < 0.6;

    /// <summary>Dónde está cada tarjeta y botón principal (DIP, relativo a la ventana).</summary>
    Dictionary<string, Rect> Bounds()
    {
        var d = new Dictionary<string, Rect>();
        foreach (var name in new[] { "TarjetaEscenas", "TarjetaFuentes", "TarjetaEscenario", "TarjetaMezclador", "TarjetaTransmision", "TarjetaActividad",
                     "BotonVivo", "MarcoEscenario", "DatosTransmision", "TarjetaGrafica", "TarjetaDestino", "BarraFuente", "Vista", "TituloLienzo" })
            if (_window.FindName(name) is FrameworkElement e && e.IsVisible) d[name] = BoundsOf(e);
        return d;
    }

    Rect BoundsOf(FrameworkElement e) => e.TransformToAncestor(_window).TransformBounds(new Rect(e.RenderSize));

    async Task<object> Size(double w, double h, string shot, Dictionary<string, object> r)
    {
        _window.Width = w; _window.Height = h;
        _window.Left = 0; _window.Top = 0;
        await Task.Delay(1500);
        _window.UpdateLayout();
        await ShotTall(System.IO.Path.Combine(_o.OutDir, shot));
        string key = $"{w:0}x{h:0}{(_vm.Format == OutputFormat.Both ? "_ambos" : _vm.Format == OutputFormat.Vertical ? "_vertical" : "")}";
        var fails = new List<string>();
        double W = _window.ActualWidth, H = _window.ActualHeight;
        bool expectCompact = W < MainWindow.CompactBelowWidth || H > W;
        if (_window.CompactLayout != expectCompact) fails.Add($"apilada={_window.CompactLayout} (se esperaba {expectCompact})");

        // Nada se sale por los lados: cada botón, casilla o pestaña visible cabe en la ventana y en su tarjeta.
        int checkedCount = 0;
        foreach (var c in Visible<ButtonBase>(_window))
        {
            checkedCount++;
            var b = BoundsOf(c);
            if (b.Left < -0.5 || b.Right > W + 0.5) fails.Add($"«{Label(c)}» se sale de la ventana ({b.Left:0}–{b.Right:0} de {W:0})");
            else if (Card(c) is { } card && (BoundsOf(card) is var cb) && (b.Left < cb.Left - 0.5 || b.Right > cb.Right + 0.5))
                fails.Add($"«{Label(c)}» se sale de {card.Name} ({b.Left:0}–{b.Right:0}, tarjeta {cb.Left:0}–{cb.Right:0})");
        }
        // Lo que no se debe tapar entre sí en la cabecera de la vista previa: la barra de la fuente y lo de la derecha.
        var bar = (FrameworkElement)_window.FindName("BarraFuente");
        var vista = (FrameworkElement)_window.FindName("Vista");
        var stageCard = (FrameworkElement)_window.FindName("TarjetaEscenario");
        if (bar.IsVisible)
        {
            var bb = BoundsOf(bar);
            var sc = BoundsOf(stageCard);
            if (bb.Left < sc.Left || bb.Right > sc.Right) fails.Add($"la barra de la fuente se sale de la vista previa ({bb.Left:0}–{bb.Right:0})");
            var fps = BoundsOf((FrameworkElement)_window.FindName("BotonVistaPrevia"));
            if (bb.IntersectsWith(fps)) fails.Add("la barra de la fuente tapa el botón de la vista previa");
        }

        // SALIR EN VIVO se ve entero (no queda fuera ni deslizado fuera de la vista).
        var live = (FrameworkElement)_window.FindName("BotonVivo");
        var lb = BoundsOf(live);
        bool liveVisible = live.IsVisible && lb.Left >= 0 && lb.Top >= 0 && lb.Right <= W + 0.5 && lb.Bottom <= H + 0.5 && lb.Height >= 40;
        if (!liveVisible) fails.Add($"SALIR EN VIVO no se ve entero ({lb})");

        // La vista previa: a todo el ancho y con su proporción.
        var body = BoundsOf((FrameworkElement)_window.FindName("Cuerpo"));
        var vb = BoundsOf(vista);
        double share = 0;
        if (_window.CompactLayout)
        {
            if (_vm.Format == OutputFormat.Horizontal)
            {
                share = vb.Width / body.Width;
                double aspect = vb.Height > 0 ? vb.Width / vb.Height : 0;
                if (share < 0.92) fails.Add($"la vista previa ocupa {share:P0} del ancho");
                // De lado: 16:9 a todo el ancho. Bajita (p. ej. 1080×960) la vista previa llega a su tope de alto y la
                // imagen va 16:9 con franjas a los lados (la dibuja libobs así).
                if (H > W && Math.Abs(aspect - 16.0 / 9.0) > 0.03) fails.Add($"la vista previa no queda 16:9 ({vb.Width:0}×{vb.Height:0})");
            }
            else if (_vm.Format == OutputFormat.Vertical)
            {
                // Solo vertical: 9:16 centrada, del alto que deja el tope (no a todo el ancho).
                var vv = BoundsOf((FrameworkElement)_window.FindName("VistaVertical"));
                double aspect = vv.Height > 0 ? vv.Width / vv.Height : 0;
                share = vv.Height / H;
                if (Math.Abs(aspect - 9.0 / 16.0) > 0.03) fails.Add($"la vista previa vertical no queda 9:16 ({vv.Width:0}×{vv.Height:0})");
                if (Math.Abs((vv.Left + vv.Right) / 2 - (body.Left + body.Right) / 2) > 4) fails.Add("la vista previa vertical no queda centrada");
                if (vv.Bottom > lb.Top) fails.Add("la vista previa vertical y SALIR EN VIVO se tapan");
            }
            else
            {
                var pv = BoundsOf((FrameworkElement)_window.FindName("PanelV"));
                var ph = BoundsOf((FrameworkElement)_window.FindName("PanelH"));
                share = (pv.Right - ph.Left) / body.Width;
                if (share < 0.9) fails.Add($"las dos vistas previas ocupan {share:P0} del ancho");
                if (Math.Abs(pv.Height - ph.Height) > 1) fails.Add("las dos vistas previas no quedan del mismo alto");
            }
            if (vista.IsVisible && vb.Bottom > lb.Top) fails.Add("la vista previa y SALIR EN VIVO se tapan");
        }
        // El medio: nunca se desliza entero. De lado al 100 % (1080×1920, «Horizontal») cabe todo sin pestañas; si no
        // cabe, pestañas y la que se ve usa todo el alto.
        var medio = (ScrollViewer)_window.FindName("MedioCompacto");
        if (_window.CompactLayout && medio.ScrollableHeight > 0.5 && _window.MiddleTabs) fails.Add($"con pestañas el medio se desliza ({medio.ScrollableHeight:0})");
        if (_window.CompactLayout && Math.Round(W) == 1080 && Math.Round(H) == 1920 && _vm.Format == OutputFormat.Horizontal && _window.MiddleTabs)
            fails.Add("1080×1920 en «Horizontal» cabe todo y salió con pestañas");
        var mixScroll = (ScrollViewer)_window.FindName("MezcladorScroll");
        if (_window.MiddleTabs && mixScroll.IsVisible && mixScroll.VerticalOffset > 0.5) fails.Add("el mezclador no empieza en su primera fila");
        // El mezclador sin barra de lado.
        var mixer = MixerLayout();

        var (pw, ph2) = _vm.PreviewCreated ? ((Controls.PreviewHost)vista).ClientSize() : (0, 0);
        r[key] = new
        {
            ventana = new[] { Math.Round(W), Math.Round(H) },
            apilada = _window.CompactLayout,
            controles_revisados = checkedCount,
            vista_previa = new[] { Math.Round(vb.Width), Math.Round(vb.Height) },
            vista_previa_px = new[] { pw, ph2 },
            ancho_vista_previa = Math.Round(share, 3),
            en_vivo = new[] { Math.Round(lb.Left), Math.Round(lb.Top), Math.Round(lb.Width), Math.Round(lb.Height) },
            mezclador = mixer,
            pestanas = _window.MiddleTabs,
            medio = Medio(),
            fallas = fails,
        };
        AppLog.Info($"Autotest disposición {key}: apilada={_window.CompactLayout}, {checkedCount} controles, vista previa {vb.Width:0}×{vb.Height:0} ({share:P0}), EN VIVO en {lb.Top:0}–{lb.Bottom:0} de {H:0}; {(fails.Count == 0 ? "bien" : string.Join("; ", fails))}");
        foreach (var f in fails) _failures.Add($"disposición {key}: {f}");
        return r[key];
    }

    /// <summary>
    /// Captura de una ventana más alta que la pantalla del runner (1080 de alto): PrintWindow deja en negro lo que queda
    /// fuera, así que se captura arriba y luego con la ventana subida, y se juntan (todo es la imagen real, D3D incluido).
    /// </summary>
    async Task ShotTall(string path)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
        await Screenshot.SaveSettledAsync(_window, path);
        var rect = ScreenAreas.WindowRect(hwnd);
        int screenH = (int)Math.Round(SystemParameters.PrimaryScreenHeight * VisualTreeHelper.GetDpi(_window).DpiScaleY);
        if (rect is not { } wr || wr.Height <= screenH) return;
        var top = Screenshot.Capture(hwnd);
        double oldTop = _window.Top;
        _window.Top = oldTop - (wr.Height - screenH) / VisualTreeHelper.GetDpi(_window).DpiScaleY;
        await Task.Delay(400);
        await Screenshot.SaveSettledAsync(_window, path + ".abajo.png");
        var bottom = Screenshot.Capture(hwnd);
        _window.Top = oldTop;
        await Task.Delay(400);
        System.IO.File.Delete(path + ".abajo.png");
        if (top == null || bottom == null || top.PixelWidth != bottom.PixelWidth || top.PixelHeight != bottom.PixelHeight) return;
        int w = top.PixelWidth, h = top.PixelHeight, stride = w * 4;
        byte[] Pixels(BitmapSource b)
        {
            var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            var px = new byte[stride * h];
            c.CopyPixels(px, stride, 0);
            return px;
        }
        var a = Pixels(top);
        var bb = Pixels(bottom);
        // Arriba: las filas que estaban en pantalla; abajo: el resto, de la segunda captura.
        int cut = screenH * stride;
        Array.Copy(bb, cut, a, cut, a.Length - cut);
        var merged = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, a, stride);
        Screenshot.SavePng(merged, path);
    }

    static IEnumerable<T> Visible<T>(DependencyObject root) where T : FrameworkElement
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is UIElement { IsVisible: false }) continue;
            if (c is T t && t.ActualWidth > 0) yield return t;
            foreach (var x in Visible<T>(c)) yield return x;
        }
    }

    /// <summary>La tarjeta («Tarjeta…») donde está un control, si está en una.</summary>
    static FrameworkElement? Card(DependencyObject c)
    {
        for (var p = VisualTreeHelper.GetParent(c); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is FrameworkElement { Name: { } n } fe && n.StartsWith("Tarjeta", StringComparison.Ordinal)) return fe;
        return null;
    }

    static string Label(FrameworkElement c) =>
        !string.IsNullOrEmpty(c.Name) ? c.Name : c is ContentControl { Content: string s } ? s : c.ToolTip as string ?? c.GetType().Name;
}
