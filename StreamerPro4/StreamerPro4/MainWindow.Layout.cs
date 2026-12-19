using System.Windows;
using System.Windows.Controls;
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
        _vm.ColorChanged += s => { if (s == VisualSelected) BotonColor.Tag = s.Config.Color?.IsActive == true ? "True" : ""; };
        RefreshSourceBar();
    }

    /// <summary>La fuente escogida si es de imagen y está en el lienzo activo.</summary>
    SourceVM? VisualSelected => _vm.SelectedSource is { } s && !s.Config.IsAudioOnly && (!_vm.VerticalActive || s.VConfig != null) ? s : null;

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
        if (vertical)
        {
            var vt = _vm.CurrentVerticalTemplate();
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

    void PanelEstilo_Opened(object? sender, EventArgs e) => SyncStylePanel();

    /// <summary>Pone los controles como está el estilo de la fuente (sin disparar cambios).</summary>
    void SyncStylePanel()
    {
        if (VisualSelected is not { } s) return;
        _syncingStyle = true;
        try
        {
            var st = CurrentStyle(s);
            string? preset = st.IsActive ? st.MatchingPreset() : SourceStyle.PresetClean;
            Mark(EstiloLimpia, preset == SourceStyle.PresetClean);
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
            foreach (var b in Colores.Children.OfType<Button>())
                Mark(b, string.Equals(b.CommandParameter as string, st.BorderColor, StringComparison.OrdinalIgnoreCase));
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
                _styleSave.Tick += (_, _) =>
                {
                    _styleSave.Stop();
                    if (_styleTarget is { } t && _vm.ActiveStyle(t) is { } cur) _vm.SetActiveStyle(t, cur, final: true);
                    _styleTarget = null;
                };
            }
            _styleSave.Stop();
            _styleSave.Start();
        }
        SyncStylePanel();
    }

    void EstiloPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string id } || VisualSelected is not { } s) return;
        // El acercamiento y el encuadre se quedan al cambiar de estilo.
        var st = SourceStyle.Preset(id).WithFraming(_vm.ActiveStyle(s));
        // El color y el grosor del borde que ya se habían escogido se respetan (salvo «Con borde Corillo»: es su color).
        if (id != SourceStyle.PresetCorillo && _vm.ActiveStyle(s) is { } old) { st.BorderColor = old.BorderColor; st.BorderWidth = old.BorderWidth; }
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

    void Color_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string hex } || VisualSelected is not { } s) return;
        var st = StyleFromPanel(s);
        st.BorderColor = hex;
        st.Border = true; // escoger un color es querer el borde
        ApplyStyle(st, false);
    }
}
