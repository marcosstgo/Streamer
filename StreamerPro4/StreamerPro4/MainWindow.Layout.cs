using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using StreamerPro4.Controls;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>La barra de posición (plantillas, centrar) y el panel «Estilo» de la fuente escogida.</summary>
public partial class MainWindow
{
    PreviewEditor? _editor;
    bool _syncingStyle;
    DispatcherTimer? _styleSave;
    SourceVM? _styleTarget;

    /// <summary>Para el autotest (arrastrar, mostrar tiradores).</summary>
    public PreviewEditor? Editor => _editor;

    void InitLayoutTools()
    {
        _editor = new PreviewEditor(Vista, _vm);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StudioViewModel.SelectedSource)) RefreshSourceBar();
        };
        _vm.LayoutChanged += RefreshSourceBar;
        _vm.ZoomChanged += s => { if (s == VisualSelected && PanelEstilo.IsOpen) SyncZoomPanel(s); };
        Encuadre.FocusDragged += Encuadre_FocusDragged;
        BuildSwatches();
        InitPanelPlacement();
        _vm.ColorChanged += s => { if (s == VisualSelected) BotonColor.Tag = s.Config.Color?.IsActive == true ? "True" : ""; };
        RefreshSourceBar();
    }

    /// <summary>La fuente escogida si es de imagen y está en el lienzo activo.</summary>
    SourceVM? VisualSelected => _vm.SelectedSource is { } s && !s.Config.IsAudioOnly && (_vm.VerticalActive ? s.VConfig != null : !GameCrop.Is(s.Config)) ? s : null;

    /// <summary>
    /// Muestra la barra del lienzo activo: en el horizontal, las esquinas de la fuente escogida; en el vertical, las
    /// plantillas de la escena (siempre) y, con una fuente escogida, centrar y estilo.
    /// </summary>
    public void RefreshSourceBar()
    {
        var s = VisualSelected;
        bool vertical = _vm.VerticalActive;
        PlantillasH.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        PlantillasV.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        BotonCentrar.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
        BotonEstilo.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
        BarraFuente.Visibility = s == null && !vertical ? Visibility.Collapsed : Visibility.Visible;
        RefreshColorButtons(s);
        SyncInVerticalButton(s);
        SyncVerticalActions(s);
        if (vertical)
        {
            var vt = _vm.CurrentVerticalTemplate();
            Mark(PlantillaVTresFranjas, vt == VerticalTemplate.CameraGamePanel);
            Mark(PlantillaVCamaraArriba, vt == VerticalTemplate.CameraTop);
            Mark(PlantillaVJuegoArriba, vt == VerticalTemplate.GameTop);
            Mark(PlantillaVMitad, vt == VerticalTemplate.Split);
            Mark(PlantillaVFlotante, vt == VerticalTemplate.Floating);
            Mark(PlantillaVSoloJuego, vt == VerticalTemplate.GameOnly);
            BotonCentrar.ToolTip = s != null && _vm.VerticalPansCrop(s) ? L.T("s.v.centrarrecorte") : L.T("s.pos.centrar");
            if (s == null) { BotonEstilo.IsChecked = false; return; }
            if (PanelEstilo.IsOpen) SyncStylePanel();
            return;
        }
        BotonCentrar.ToolTip = L.T("s.pos.centrar");
        if (s == null) { BotonEstilo.IsChecked = false; return; }
        var t = _vm.CurrentTemplate(s);
        Mark(PlantillaArribaIzq, t == LayoutTemplate.TopLeft);
        Mark(PlantillaArribaDer, t == LayoutTemplate.TopRight);
        Mark(PlantillaAbajoIzq, t == LayoutTemplate.BottomLeft);
        Mark(PlantillaAbajoDer, t == LayoutTemplate.BottomRight);
        Mark(PlantillaCompleta, t == LayoutTemplate.Full);
        if (PanelEstilo.IsOpen) SyncStylePanel();
    }

    static void Mark(FrameworkElement b, bool on) => b.Tag = on ? "True" : "";

    void Plantilla_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is not { } s || sender is not Button { CommandParameter: string p } || !Enum.TryParse<LayoutTemplate>(p, out var t)) return;
        _vm.ApplyTemplate(s, t);
    }

    void Centrar_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is not { } s) return;
        if (!_vm.VerticalActive) _vm.CenterSource(s);
        else if (_vm.VerticalPansCrop(s)) _vm.CenterVerticalCrop(s); // en el vertical, la que llena su región: centrar lo que se ve
        else _vm.CenterVertical(s);
    }

    // ================================================================ estilo

    /// <summary>Estilo actual de la fuente (sin estilo = «Limpia»).</summary>
    SourceStyle CurrentStyle(SourceVM s) => _vm.ActiveStyle(s)?.Clone() ?? SourceStyle.Preset(SourceStyle.PresetClean);

    void PanelEstilo_Opened(object? sender, EventArgs e)
    {
        // Con un borde animado el panel no cabe en una pantalla de 1080: se desplaza por dentro.
        DesplazarEstilo.MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 48);
        SyncStylePanel();
    }

    /// <summary>Pone los controles como está el estilo de la fuente (sin disparar cambios).</summary>
    void SyncStylePanel()
    {
        if (VisualSelected is not { } s) return;
        _syncingStyle = true;
        try
        {
            var st = CurrentStyle(s);
            string? preset = st.MatchingPreset();
            Mark(EstiloLimpia, preset == SourceStyle.PresetClean);
            Mark(EstiloCuadrado, preset == SourceStyle.PresetSquare);
            Mark(EstiloRedondeada, preset == SourceStyle.PresetRounded);
            Mark(EstiloCirculo, preset == SourceStyle.PresetCircle);
            Mark(EstiloBorde, preset == SourceStyle.PresetCorillo);
            FormaCuadrada.IsChecked = st.Shape == StyleShapes.Square;
            FormaRedondeada.IsChecked = st.Shape == StyleShapes.Rounded;
            FormaCirculo.IsChecked = st.Shape == StyleShapes.Circle;
            Esquinas.Value = st.Radius;
            Sombra.IsChecked = st.Shadow;
            Suavidad.Value = st.Softness;
            Borde.IsChecked = st.Border;
            Grosor.Value = st.BorderWidth;
            foreach (var b in Animaciones.Children.OfType<RadioButton>()) b.IsChecked = (string)b.Tag == st.BorderAnim;
            foreach (var b in PaletasAurora.Children.OfType<RadioButton>()) b.IsChecked = (string)b.Tag == st.AuroraColors;
            foreach (var b in Colores2.Children.OfType<Button>())
                Mark(b, string.Equals(b.CommandParameter as string, st.BorderColor2, StringComparison.OrdinalIgnoreCase));
            VelocidadAnim.Value = st.AnimSpeed;
            Resplandor.Value = st.AnimGlow;
            bool known = false;
            foreach (var b in Colores.Children.OfType<Button>())
            {
                if (b == _plusSwatch) continue;
                bool on = string.Equals(b.CommandParameter as string, st.BorderColor, StringComparison.OrdinalIgnoreCase);
                known |= on;
                Mark(b, on);
            }
            // Un color propio: se marca el «+» con ese color adentro.
            if (_plusSwatch != null)
            {
                Mark(_plusSwatch, !known && st.Border);
                _plusSwatch.Background = !known && SourceStyle.TryParseColor(st.BorderColor, out byte pr, out byte pg, out byte pb)
                    ? new SolidColorBrush(Color.FromRgb(pr, pg, pb)) : Brushes.Transparent;
            }
            UpdateStyleTexts(st);
            SyncZoomPanel(s);
        }
        finally { _syncingStyle = false; }
    }

    /// <summary>«Acercar» y «Encuadre» como están en el lienzo activo (sin disparar cambios).</summary>
    void SyncZoomPanel(SourceVM s)
    {
        bool was = _syncingStyle;
        _syncingStyle = true;
        try
        {
            var f = _vm.ActiveZoomFrame(s);
            if (Math.Abs(Acercar.Value - f.Zoom) > 1e-6) Acercar.Value = f.Zoom;
            TextoAcercar.Text = $"{f.Zoom * 100:0} %";
            BotonQuitarRecorte.Visibility = _vm.CanUncrop(s) ? Visibility.Visible : Visibility.Collapsed;
            if (f.Valid)
            {
                var w = f.Window;
                Encuadre.Set(f.SourceW / f.SourceH, new Rect(w.X / f.SourceW, w.Y / f.SourceH, w.W / f.SourceW, w.H / f.SourceH));
            }
            else Encuadre.Set(16.0 / 9.0, new Rect(0, 0, 1, 1));
        }
        finally { _syncingStyle = was; }
    }

    void Acercar_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingStyle || !IsLoaded || VisualSelected is not { } s) return;
        // Acercar desde el centro de lo que se ve (el foco se queda); se guarda medio segundo después de soltar.
        var f = _vm.ActiveZoomFrame(s);
        _vm.SetZoom(s, _vm.ActiveCanvas, Acercar.Value, f.FocusX, f.FocusY, final: false);
        TextoAcercar.Text = $"{Acercar.Value * 100:0} %";
    }

    void Encuadre_FocusDragged(double fx, double fy, bool final)
    {
        if (VisualSelected is not { } s) return;
        var f = _vm.ActiveZoomFrame(s);
        _vm.SetZoom(s, _vm.ActiveCanvas, f.Zoom, fx, fy, final);
    }

    void CentrarEncuadre_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is not { } s) return;
        _vm.CenterZoom(s, _vm.ActiveCanvas);
    }

    void QuitarRecorte_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is { } s) _vm.Uncrop(s);
    }

    void UpdateStyleTexts(SourceStyle st)
    {
        FilaEsquinas.Visibility = st.Shape == StyleShapes.Rounded ? Visibility.Visible : Visibility.Collapsed;
        FilaSombra.IsEnabled = st.Shadow;
        FilaSombra.Opacity = st.Shadow ? 1 : 0.45;
        FilaBorde.IsEnabled = st.Border;
        FilaBorde.Opacity = st.Border ? 1 : 0.45;
        TextoEsquinas.Text = $"{st.Radius * 100:0} %";
        TextoSuavidad.Text = $"{st.Softness * 100:0} %";
        TextoGrosor.Text = $"{st.BorderWidth:0} px";
        static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        bool aurora = st.BorderAnim == BorderAnims.Aurora;
        FilaAurora.Visibility = If(aurora);
        FilaColor2.Visibility = If(st.BorderAnim == BorderAnims.TwoColors || aurora && st.AuroraColors == AuroraPalettes.Own);
        FilaVelocidad.Visibility = If(st.BorderAnim is not (BorderAnims.None or BorderAnims.Voice)); // la voz lleva su ritmo
        FilaResplandor.Visibility = If(st.BorderAnim != BorderAnims.None);
        bool usesColor = BorderAnims.UsesColor(st.BorderAnim);
        Colores.Visibility = If(usesColor);
        if (!usesColor) SelectorColor.Visibility = Visibility.Collapsed;
        TextoVelocidad.Text = $"{st.AnimSpeed:0.0}×";
        TextoResplandor.Text = $"{st.AnimGlow * 100:0} %";
    }

    /// <summary>Lo que dicen los controles ahora.</summary>
    SourceStyle StyleFromPanel(SourceVM s)
    {
        var st = CurrentStyle(s);
        st.Shape = FormaCirculo.IsChecked == true ? StyleShapes.Circle : FormaRedondeada.IsChecked == true ? StyleShapes.Rounded : StyleShapes.Square;
        st.Radius = Esquinas.Value;
        st.Shadow = Sombra.IsChecked == true;
        st.Softness = Suavidad.Value;
        st.Border = Borde.IsChecked == true;
        st.BorderWidth = Grosor.Value;
        static string? Picked(Panel p) => p.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true)?.Tag as string;
        st.BorderAnim = Picked(Animaciones) ?? st.BorderAnim;
        st.AuroraColors = Picked(PaletasAurora) ?? st.AuroraColors;
        st.AnimSpeed = VelocidadAnim.Value;
        st.AnimGlow = Resplandor.Value;
        return st;
    }

    /// <summary>Se ve al momento; se guarda medio segundo después del último cambio (un deslizador no escribe el disco 30 veces).</summary>
    void ApplyStyle(SourceStyle st, bool fromSlider)
    {
        if (VisualSelected is not { } s) return;
        _vm.SetActiveStyle(s, st, final: !fromSlider);
        if (fromSlider)
        {
            _styleTarget = s;
            if (_styleSave == null)
            {
                _styleSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _styleSave.Tick += (_, _) => FlushStyleSave();
            }
            _styleSave.Stop();
            _styleSave.Start();
        }
        SyncStylePanel();
    }

    void FlushStyleSave()
    {
        _styleSave?.Stop();
        if (_styleTarget is { } t && _vm.ActiveStyle(t) is { } cur) _vm.SetActiveStyle(t, cur, final: true);
        _styleTarget = null;
    }

    /// <summary>
    /// Al cerrar la app: lo que esperaba su medio segundo para guardarse (estilo, color, acercar) se guarda ya, con el
    /// motor todavía vivo. Si no, el último ajuste de un deslizador o de la rueda se perdía al reabrir.
    /// </summary>
    void FlushPendingSaves()
    {
        try
        {
            FlushStyleSave();
            ContenidoColor.FlushSave();
            _vm.FlushZoomSave();
        }
        catch (Exception ex) { AppLog.Error("Al cerrar: no se pudo guardar el último ajuste", ex); }
    }

    void EstiloPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string id } || VisualSelected is not { } s) return;
        // El acercamiento y el encuadre se quedan al cambiar de estilo.
        var st = SourceStyle.Preset(id).WithFraming(_vm.ActiveStyle(s)).WithViewOf(_vm.ActiveStyle(s));
        // El borde que ya se había escogido (color, grosor, animación) se respeta (salvo «Con borde Corillo»: es su color).
        if (id != SourceStyle.PresetCorillo && _vm.ActiveStyle(s) is { } old) st.WithBorderOf(old);
        ApplyStyle(st, false);
    }

    void Forma_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingStyle || VisualSelected is not { } s) return;
        ApplyStyle(StyleFromPanel(s), false);
    }

    void EstiloCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingStyle || VisualSelected is not { } s) return;
        ApplyStyle(StyleFromPanel(s), false);
    }

    void EstiloSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingStyle || !IsLoaded || VisualSelected is not { } s) return;
        ApplyStyle(StyleFromPanel(s), true);
    }

    // ================================================================ colores del borde

    Button? _plusSwatch;
    bool _pickingHs;
    double _pickH, _pickS = 1, _pickV = 1;
    bool _syncingPicker;

    /// <summary>Los botones de color: Corillo primero (BorderPalette) y al final «+» (color propio). Hasta dos filas.</summary>
    void BuildSwatches()
    {
        Colores.Children.Clear();
        var style = (Style)FindResource("MuestraColor");
        bool first = true;
        foreach (var (hex, name) in BorderPalette.Swatches)
        {
            var b = new Button { Style = style, CommandParameter = hex, ToolTip = $"{name} ({hex})", Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) };
            if (first) { b.Width = b.Height = 28; b.Margin = new Thickness(0, -2, 8, 4); } // el naranja Corillo, primero y más grande
            first = false;
            b.Click += Color_Click;
            Colores.Children.Add(b);
        }
        Colores2.Children.Clear();
        foreach (var (hex, name) in BorderPalette.Swatches)
        {
            var b = new Button { Style = style, CommandParameter = hex, ToolTip = $"{name} ({hex})", Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) };
            b.Click += Color2_Click;
            Colores2.Children.Add(b);
        }
        _plusSwatch = new Button { Style = (Style)FindResource("MuestraColorMas"), Margin = new Thickness(0, 0, 6, 6), Background = Brushes.Transparent };
        _plusSwatch.SetResourceReference(ToolTipProperty, "s.estilo.color.propio");
        _plusSwatch.Click += ColorPropio_Click;
        Colores.Children.Add(_plusSwatch);
    }

    void ColorPropio_Click(object sender, RoutedEventArgs e)
    {
        bool open = SelectorColor.Visibility != Visibility.Visible;
        SelectorColor.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open) return;
        if (ImagenTono.Source == null) ImagenTono.Source = HueSatImage();
        string start = VisualSelected is { } s && CurrentStyle(s).BorderColor is { } c ? c : SourceStyle.CorilloOrange;
        (_pickH, _pickS, _pickV) = BorderPalette.ToHsv(start);
        SyncPicker(updateHex: true);
        SyncRecents();
    }

    /// <summary>El campo de tono (a lo ancho) y saturación (de arriba, llena, a abajo, gris), a brillo completo.</summary>
    static System.Windows.Media.Imaging.BitmapSource HueSatImage()
    {
        const int W = 180, H = 64;
        var px = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var hex = BorderPalette.FromHsv(360.0 * x / (W - 1), 1 - (double)y / (H - 1), 1);
                SourceStyle.TryParseColor(hex, out byte r, out byte g, out byte b);
                int i = (y * W + x) * 4;
                px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255;
            }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, px, W * 4);
        bmp.Freeze();
        return bmp;
    }

    string PickedHex => BorderPalette.FromHsv(_pickH, _pickS, _pickV);

    void SyncPicker(bool updateHex)
    {
        _syncingPicker = true;
        try
        {
            double w = CampoTono.ActualWidth > 0 ? CampoTono.ActualWidth : 326, h = CampoTono.ActualHeight > 0 ? CampoTono.ActualHeight : 96;
            System.Windows.Controls.Canvas.SetLeft(MarcaTono, _pickH / 360 * w - 6);
            System.Windows.Controls.Canvas.SetTop(MarcaTono, (1 - _pickS) * h - 6);
            BrilloColor.Value = _pickV;
            SourceStyle.TryParseColor(PickedHex, out byte r, out byte g, out byte b);
            MuestraPropia.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
            if (updateHex) HexColor.Text = PickedHex;
        }
        finally { _syncingPicker = false; }
    }

    void SyncRecents()
    {
        ColoresRecientes.Children.Clear();
        var style = (Style)FindResource("MuestraColor");
        foreach (var hex in _vm.Settings.RecentBorderColors.Take(BorderPalette.MaxRecent))
        {
            if (BorderPalette.Normalize(hex) is not { } n) continue;
            var b = new Button { Style = style, CommandParameter = n, ToolTip = n, Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(n)) };
            b.Click += (_, _) => { (_pickH, _pickS, _pickV) = BorderPalette.ToHsv(n); SyncPicker(true); UseCustomColor(n, remember: true); };
            ColoresRecientes.Children.Add(b);
        }
        FilaRecientes.Visibility = ColoresRecientes.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Pone el color propio en el borde (se ve al momento). <paramref name="remember"/> = guardarlo en los últimos 3.</summary>
    public void UseCustomColor(string hex, bool remember)
    {
        if (BorderPalette.Normalize(hex) is not { } n || VisualSelected is not { } s) return;
        var st = StyleFromPanel(s);
        PutColor(st, n);
        ApplyStyle(st, fromSlider: !remember);
        if (remember)
        {
            _vm.Settings.RecentBorderColors = BorderPalette.AddRecent(_vm.Settings.RecentBorderColors, n);
            _vm.SaveAppSettings();
            SyncRecents();
        }
    }

    void PickAt(Point p, bool final)
    {
        double w = Math.Max(1, CampoTono.ActualWidth), h = Math.Max(1, CampoTono.ActualHeight);
        _pickH = Math.Clamp(p.X / w, 0, 1) * 360;
        _pickS = 1 - Math.Clamp(p.Y / h, 0, 1);
        if (_pickV < 0.15) _pickV = 1; // escoger un tono a oscuras no se vería: vuelve a brillo completo
        SyncPicker(updateHex: true);
        UseCustomColor(PickedHex, remember: final);
    }

    void CampoTono_Down(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _pickingHs = CampoTono.CaptureMouse();
        PickAt(e.GetPosition(CampoTono), false);
    }

    void CampoTono_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_pickingHs) PickAt(e.GetPosition(CampoTono), false);
    }

    void CampoTono_Up(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_pickingHs) return;
        _pickingHs = false;
        CampoTono.ReleaseMouseCapture();
        PickAt(e.GetPosition(CampoTono), true);
    }

    void BrilloColor_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingPicker || !IsLoaded) return;
        _pickV = BrilloColor.Value;
        SyncPicker(updateHex: true);
        UseCustomColor(PickedHex, remember: false);
    }

    void HexColor_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        ApplyHexField(remember: true);
        e.Handled = true;
    }

    void HexColor_LostFocus(object sender, RoutedEventArgs e) => ApplyHexField(remember: false);

    void ApplyHexField(bool remember)
    {
        if (_syncingPicker || BorderPalette.Normalize(HexColor.Text) is not { } n) return;
        (_pickH, _pickS, _pickV) = BorderPalette.ToHsv(n);
        SyncPicker(updateHex: true);
        UseCustomColor(n, remember);
    }

    void UsarColor_Click(object sender, RoutedEventArgs e)
    {
        var hex = BorderPalette.Normalize(HexColor.Text) ?? PickedHex;
        UseCustomColor(hex, remember: true);
    }

    /// <summary>Para el autotest: abre el «+» (el selector de color propio).</summary>
    public void OpenCustomColor() { if (SelectorColor.Visibility != Visibility.Visible) ColorPropio_Click(this, new RoutedEventArgs()); }

    void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string hex } || VisualSelected is not { } s) return;
        var st = StyleFromPanel(s);
        PutColor(st, hex);
        ApplyStyle(st, false);
    }

    /// <summary>Escoger un color es querer el borde, y verlo: la aurora pasa a colores propios.</summary>
    static void PutColor(SourceStyle st, string hex)
    {
        st.BorderColor = hex;
        st.Border = true;
        if (st.BorderAnim == BorderAnims.Aurora) st.AuroraColors = AuroraPalettes.Own;
    }

    void Color2_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string hex } || VisualSelected is not { } s) return;
        var st = StyleFromPanel(s);
        st.BorderColor2 = hex;
        ApplyStyle(st, false);
    }
}
