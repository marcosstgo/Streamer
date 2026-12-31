using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamerPro4.Controls;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>
/// El formato (Horizontal · Horizontal + Vertical · Vertical) y las dos vistas previas: lado a lado y del mismo alto,
/// cada una con su etiqueta y su punto EN VIVO; la del lienzo activo lleva un contorno naranja suave. En una ventana
/// angosta pasan a pestañas.
/// </summary>
public partial class MainWindow
{
    PreviewEditor? _vEditorUi;
    IntPtr _vPreviewHwnd;
    bool _syncingFormat, _syncingTabs;
    bool _tabMode;

    /// <summary>Para el autotest.</summary>
    public PreviewEditor? VerticalEditor => _vEditorUi;
    public bool TabMode => _tabMode;

    void InitVertical()
    {
        _vEditorUi = new PreviewEditor(VistaVertical, _vm, _vm.VerticalCanvas, _vm.VerticalTarget);
        VistaVertical.Ready += (hwnd, w, h) => { _vPreviewHwnd = hwnd; SyncVerticalPreview(); };
        VistaVertical.Resized += (w, h) => _vm.ResizeVerticalPreview(w, h);
        VistaVertical.Destroying += () => _vm.DetachVerticalPreview();
        MarcoEscenario.SizeChanged += (_, _) => LayoutStage();
        _vm.PropertyChanged += OnVerticalChanged;
        SyncFormatRadios();
        LayoutStage();
    }

    void OnVerticalChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StudioViewModel.Format):
                SyncFormatRadios();
                SyncVerticalPreview();
                LayoutStage();
                RefreshSourceBar();
                break;
            case nameof(StudioViewModel.ActiveCanvas):
                LayoutStage();
                RefreshSourceBar();
                break;
            case nameof(StudioViewModel.HorizontalIsLive):
            case nameof(StudioViewModel.VerticalIsLive):
            case nameof(StudioViewModel.VerticalState):
            case nameof(StudioViewModel.PlatformText):
            case nameof(StudioViewModel.VerticalPlatformText):
            case nameof(StudioViewModel.EngineState):
                UpdateCanvasLabels();
                break;
            case nameof(StudioViewModel.PreviewOn):
                SyncVerticalPreview();
                LayoutStage();
                break;
        }
    }

    void SyncFormatRadios()
    {
        _syncingFormat = true;
        try
        {
            FormatoH.IsChecked = _vm.Format == OutputFormat.Horizontal;
            FormatoAmbos.IsChecked = _vm.Format == OutputFormat.Both;
            FormatoV.IsChecked = _vm.Format == OutputFormat.Vertical;
        }
        finally { _syncingFormat = false; }
    }

    void Formato_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingFormat || sender is not RadioButton { Tag: string id }) return;
        if (_vm.EngineState != EngineState.Ready) { SyncFormatRadios(); return; }
        if (!_vm.SetFormat(OutputFormats.Parse(id))) SyncFormatRadios();
    }

    /// <summary>Cambia el formato desde el autotest (como si se tocara el botón).</summary>
    public bool SelectFormat(OutputFormat f)
    {
        bool ok = _vm.SetFormat(f);
        SyncFormatRadios();
        SyncVerticalPreview();
        LayoutStage();
        UpdateLayout();
        return ok;
    }

    /// <summary>
    /// La vista previa vertical (su cadena de intercambio de D3D) solo existe si el formato tiene vertical: en «Horizontal»
    /// no hay nada que dibujar ni que pagar.
    /// </summary>
    void SyncVerticalPreview()
    {
        bool want = _vm.ShowsVertical && _vm.EngineState == EngineState.Ready && _vPreviewHwnd != IntPtr.Zero;
        if (want && !_vm.VerticalPreviewCreated)
        {
            var (w, h) = VistaVertical.ClientSize();
            _vm.AttachVerticalPreview(_vPreviewHwnd, Math.Max(1, w), Math.Max(1, h));
        }
        else if (!want && _vm.VerticalPreviewCreated) _vm.DetachVerticalPreview();
    }

    /// <summary>Acomoda las vistas previas según el formato y el espacio.</summary>
    void LayoutStage()
    {
        if (!IsLoaded && MarcoEscenario.ActualWidth <= 0) return;
        double W = Math.Max(0, MarcoEscenario.ActualWidth - 14), H = Math.Max(0, MarcoEscenario.ActualHeight - 14);
        var f = _vm.Format;
        const double label = 26, edge = 4, gap = 12;
        double hAspect = CanvasAspect;
        const double vAspect = 9.0 / 16.0;

        bool showH = f.HasHorizontal(), showV = f.HasVertical();
        _tabMode = false;
        if (f == OutputFormat.Both && W > 0 && H > 0)
        {
            // Mismo alto para las dos; si no caben, se achican juntas. Muy angosto → pestañas.
            double h = H - label - edge;
            double need = h * (hAspect + vAspect) + 2 * edge + gap;
            if (need > W) h = (W - 2 * edge - gap) / (hAspect + vAspect);
            if (h < (H - label - edge) * 0.5 && W < 820) _tabMode = true;
            else
            {
                ColH.Width = new GridLength(h * hAspect + edge);
                ColEspacio.Width = new GridLength(gap);
                ColV.Width = new GridLength(h * vAspect + edge);
                Escenarios.HorizontalAlignment = HorizontalAlignment.Center;
                Escenarios.VerticalAlignment = VerticalAlignment.Center;
                Escenarios.Height = h + label + edge;
            }
        }
        if (_tabMode)
        {
            showH = _vm.ActiveCanvas == CanvasKind.Horizontal;
            showV = !showH;
        }
        if (f != OutputFormat.Both || _tabMode)
        {
            if (showH && !showV)
            {
                if (f == OutputFormat.Horizontal)
                {
                    // Como siempre: la vista previa llena el escenario.
                    ColH.Width = new GridLength(1, GridUnitType.Star);
                    Escenarios.HorizontalAlignment = HorizontalAlignment.Stretch;
                    Escenarios.VerticalAlignment = VerticalAlignment.Stretch;
                    Escenarios.Height = double.NaN;
                }
                else
                {
                    double h = Math.Min(H - label - edge, (W - edge) / hAspect);
                    ColH.Width = new GridLength(Math.Max(1, h * hAspect + edge));
                    Escenarios.HorizontalAlignment = HorizontalAlignment.Center;
                    Escenarios.VerticalAlignment = VerticalAlignment.Center;
                    Escenarios.Height = Math.Max(1, h + label + edge);
                }
                ColEspacio.Width = new GridLength(0);
                ColV.Width = new GridLength(0);
            }
            else if (showV)
            {
                double h = Math.Max(1, Math.Min(H - label - edge, (W - edge) / vAspect));
                ColH.Width = new GridLength(0);
                ColEspacio.Width = new GridLength(0);
                ColV.Width = new GridLength(h * vAspect + edge);
                Escenarios.HorizontalAlignment = HorizontalAlignment.Center;
                Escenarios.VerticalAlignment = VerticalAlignment.Center;
                Escenarios.Height = h + label + edge;
            }
        }
        PanelH.Visibility = showH ? Visibility.Visible : Visibility.Collapsed;
        PanelV.Visibility = showV ? Visibility.Visible : Visibility.Collapsed;
        FilaEtiquetaH.Height = new GridLength(f == OutputFormat.Horizontal ? 0 : label);
        bool both = f == OutputFormat.Both && !_tabMode;
        // Contorno naranja suave en el lienzo activo (solo hace falta cuando hay dos).
        var soft = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0x5A, 0x1F));
        MarcoH.BorderBrush = both && _vm.ActiveCanvas == CanvasKind.Horizontal ? soft : Brushes.Transparent;
        MarcoV.BorderBrush = both && _vm.ActiveCanvas == CanvasKind.Vertical ? soft : Brushes.Transparent;
        MarcoH.BorderThickness = new Thickness(f == OutputFormat.Horizontal ? 0 : 2);
        _vm.SetPreviewShown(showH, showV);

        PestanasLienzo.Visibility = _tabMode ? Visibility.Visible : Visibility.Collapsed;
        _syncingTabs = true;
        PestanaH.IsChecked = _vm.ActiveCanvas == CanvasKind.Horizontal;
        PestanaV.IsChecked = _vm.ActiveCanvas == CanvasKind.Vertical;
        _syncingTabs = false;
        PistaLienzo.Visibility = _tabMode ? Visibility.Collapsed : Visibility.Visible;
        PistaLienzo.Text = f == OutputFormat.Horizontal ? "" :
            _vm.ActiveCanvas == CanvasKind.Vertical ? L.T("s.v.pista") : L.T("s.v.pista.h");
        UpdateCanvasLabels();
    }

    void UpdateCanvasLabels()
    {
        TextoEtiquetaH.Text = $"{L.T("s.formato.horizontal")}  ·  {_vm.PlatformText}";
        TextoEtiquetaV.Text = $"{L.T("s.formato.vertical")}  ·  {_vm.VerticalPlatformText}";
        VivoH.Visibility = _vm.HorizontalIsLive && _vm.Format != OutputFormat.Horizontal ? Visibility.Visible : Visibility.Collapsed;
        VivoV.Visibility = _vm.VerticalIsLive ? Visibility.Visible : Visibility.Collapsed;
        var active = (Brush)FindResource("B.Texto");
        var idle = (Brush)FindResource("B.Texto2");
        TextoEtiquetaH.Foreground = _vm.ActiveCanvas == CanvasKind.Horizontal ? active : idle;
        TextoEtiquetaV.Foreground = _vm.ActiveCanvas == CanvasKind.Vertical ? active : idle;
        PuntoVertical.Fill = (Brush)FindResource(_vm.VerticalState switch
        {
            VerticalLiveState.Live => "B.Vivo",
            VerticalLiveState.Connecting or VerticalLiveState.Reconnecting => "B.Aviso",
            VerticalLiveState.Failed => "B.Vivo",
            _ => _vm.VerticalNotSetUp ? "B.Aviso" : "B.Texto3",
        });
        // En «Vertical» la tarjeta del horizontal no sale; en las otras, la del horizontal dice su lienzo.
        TituloDestinoH.Text = _vm.Format == OutputFormat.Both ? $"{L.T("s.formato.horizontal")} · {_vm.PlatformText}" : _vm.PlatformText;
        IconoDestinoH.Visibility = _vm.Format == OutputFormat.Both ? Visibility.Collapsed : Visibility.Visible;
        FormaDestinoH.Visibility = _vm.Format == OutputFormat.Both ? Visibility.Visible : Visibility.Collapsed;
    }

    void EtiquetaH_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.ActiveCanvas = CanvasKind.Horizontal;
    void EtiquetaV_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => _vm.ActiveCanvas = CanvasKind.Vertical;

    void Pestana_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingTabs) return;
        _vm.ActiveCanvas = sender == PestanaV ? CanvasKind.Vertical : CanvasKind.Horizontal;
    }

    void PlantillaV_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string p } || !Enum.TryParse<VerticalTemplate>(p, out var t)) return;
        _vm.ApplyVerticalTemplate(t);
    }

    void AjustesVertical_Click(object sender, RoutedEventArgs e)
    {
        var w = new Windows.SettingsWindow(_vm, focusVertical: true) { Owner = this };
        if (w.ShowDialog() == true) Grafica.Reference = _vm.Format == OutputFormat.Vertical ? _vm.Settings.VerticalBitrateKbps : _vm.Settings.BitrateKbps;
    }

    async void ReintentarVertical_Click(object sender, RoutedEventArgs e) => await _vm.RetryVerticalAsync();

    /// <summary>«Reintentar» de un destino caído (varias plataformas a la vez).</summary>
    void DestinoOn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Primitives.ToggleButton { DataContext: ViewModels.DestinationRow row } b) _vm.SetDestinationOn(row.Id, b.IsChecked == true);
    }

    void ReintentarDestino_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ViewModels.DestinationRow row) _vm.RetryDestination(row);
    }

    /// <summary>En el vertical: si la fuente escogida sale o no (logos y capas grandes empiezan escondidos).</summary>
    void SyncInVerticalButton(SourceVM? s)
    {
        bool show = _vm.VerticalActive && s?.VConfig != null;
        BotonEnVertical.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        bool on = s!.VConfig!.Visible;
        BotonEnVertical.Content = on ? "\uE890" : "\uED1A";
        BotonEnVertical.Opacity = on ? 1 : 0.55;
        BotonEnVertical.ToolTip = L.T(on ? "s.v.quitar" : "s.v.mostrar");
    }

    /// <summary>La fila de botones del vertical: qué se mueve, llenar o entera, el marco de la cámara y el mapa.</summary>
    void SyncVerticalActions(SourceVM? s)
    {
        static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        // La fila está siempre que haya vertical: si saliera al tocarlo, la vista previa brincaría bajo el ratón.
        AccionesV.Visibility = Show(_vm.VerticalCanvasExists);
        if (!_vm.VerticalActive) s = null;
        BotonMoverV.Visibility = Show(s != null && _vm.VerticalPansCrop(s));
        BotonMoverV.SetResourceReference(ContentProperty, _vm.VerticalDragsImage ? "s.v.mover.imagen" : "s.v.mover.cuadro");
        BotonLlenarV.Visibility = Show(s != null && _vm.VerticalCanFill(s));
        BotonLlenarV.SetResourceReference(ContentProperty, s?.VConfig?.Fill == true ? "s.v.entera" : "s.v.llenar");
        bool glued = s?.VConfig?.FrameOf != null;
        BotonMarcoV.Visibility = Show(s != null && (glued || _vm.FrameHost(s) != null));
        BotonMarcoV.SetResourceReference(ContentProperty, glued ? "s.v.marco.soltar" : "s.v.marco.pegar");
        BotonMapaV.SetResourceReference(ContentProperty, s != null && GameCrop.Is(s.Config) ? "s.recorte.cambiar" : "s.recorte.boton");
    }

    void MoverV_Click(object sender, RoutedEventArgs e) => _vm.VerticalDragsImage = !_vm.VerticalDragsImage;

    void LlenarV_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is not { VConfig: { } vc } s) return;
        _vm.SetVerticalFill(s, !vc.Fill);
        RefreshSourceBar();
    }

    void MarcoV_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is { } s) _vm.ToggleVerticalFrame(s);
    }

    void MapaV_Click(object sender, RoutedEventArgs e) =>
        OpenCropWindow(VisualSelected is { } s && GameCrop.Is(s.Config) ? s : null);

    void MenuRecorte_Click(object sender, RoutedEventArgs e) => OpenCropWindow(null);

    /// <summary>«Mapa del juego»: escoger el pedazo con un marco y ponerlo en el vertical (o cambiar uno que ya está).</summary>
    public Windows.CropWindow? OpenCropWindow(SourceVM? crop, bool modal = true)
    {
        if (!_vm.VerticalCanvasExists) { _vm.Banner = L.T("s.recorte.sinvertical"); return null; }
        var targets = _vm.CropTargets();
        if (targets.Count == 0) { _vm.Banner = L.T("s.recorte.sinjuego"); return null; }
        var w = new Windows.CropWindow(_vm, targets, crop == null ? _vm.DefaultCropTarget() : _vm.CropTargetOf(crop), crop) { Owner = this };
        if (!modal) { w.Show(); return w; }
        if (w.ShowDialog() != true || w.Target is not { } target) return null;
        if (crop == null) _vm.AddGameCrop(target, w.Region, w.Shape, w.SourceAspect);
        else _vm.UpdateGameCrop(crop, target, w.Region, w.Shape, w.SourceAspect);
        RefreshSourceBar();
        return null;
    }

    void EnVertical_Click(object sender, RoutedEventArgs e)
    {
        if (VisualSelected is not { VConfig: { } vc } s) return;
        _vm.SetVerticalVisible(s, !vc.Visible);
        RefreshSourceBar();
    }
}
