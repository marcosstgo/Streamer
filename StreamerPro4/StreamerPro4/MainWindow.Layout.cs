using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using StreamerPro4.Controls;
using StreamerPro4.Core;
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
        RefreshSourceBar();
    }

    SourceVM? VisualSelected => _vm.SelectedSource is { } s && !s.Config.IsAudioOnly ? s : null;

    /// <summary>Muestra la barra si la fuente escogida es de imagen y marca la plantilla y el estilo que tiene.</summary>
    public void RefreshSourceBar()
    {
        var s = VisualSelected;
        BarraFuente.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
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
        if (VisualSelected is { } s) _vm.CenterSource(s);
    }

    // ================================================================ estilo

    /// <summary>Estilo actual de la fuente (sin estilo = «Limpia»).</summary>
    static SourceStyle CurrentStyle(SourceVM s) => s.Config.Style?.Clone() ?? SourceStyle.Preset(SourceStyle.PresetClean);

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
        }
        finally { _syncingStyle = false; }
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
        _vm.SetStyle(s, st, final: !fromSlider);
        if (fromSlider)
        {
            _styleTarget = s;
            if (_styleSave == null)
            {
                _styleSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _styleSave.Tick += (_, _) =>
                {
                    _styleSave.Stop();
                    if (_styleTarget is { Config.Style: { } cur } t) _vm.SetStyle(t, cur, final: true);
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
        var st = SourceStyle.Preset(id);
        // El color y el grosor del borde que ya se habían escogido se respetan (salvo «Con borde Corillo»: es su color).
        if (id != SourceStyle.PresetCorillo && s.Config.Style is { } old) { st.BorderColor = old.BorderColor; st.BorderWidth = old.BorderWidth; }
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
