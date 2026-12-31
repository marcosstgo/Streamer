using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

/// <summary>
/// La ventana angosta o de lado (p. ej. la app en un segundo monitor vertical de 1080×1920 y el juego en el principal).
/// Ancha (como siempre): escenas y fuentes | vista previa y mezclador | transmisión.
/// Apilada: la vista previa arriba a todo el ancho (con su proporción); en medio escenas y fuentes lado a lado, el
/// mezclador y la actividad (si no caben, eso se desliza); y la transmisión con SALIR EN VIVO fija abajo.
/// Son los mismos controles, reacomodados: al volver a ancha todo queda exactamente como estaba (se guarda y se repone).
/// No hay relojes ni dibujo de más: solo se acomoda cuando cambia el tamaño de la ventana (o el monitor y su escala).
/// </summary>
public partial class MainWindow
{
    /// <summary>Más angosta que esto (DIP), o más alta que ancha, la ventana se apila.</summary>
    public const double CompactBelowWidth = 1180;
    /// <summary>Apilada y al menos así de ancha: la actividad va junto a escenas y fuentes, y la gráfica junto a los datos.</summary>
    const double SideBySideFromWidth = 960;
    /// <summary>Más angosta que esto, la barra de la fuente escogida baja a su propia fila (no cabe junto al nombre).</summary>
    const double StageBarBelowWidth = 1000;
    /// <summary>Más angosta que esto, la plataforma y el lienzo salen solo en la tarjeta de transmisión, no en el título.</summary>
    const double TitleCanvasBelowWidth = 980;
    const double TestLabelFullWidth = 1280;
    /// <summary>Angosta y más bajita que esto: sin la gráfica del bitrate.</summary>
    const double CompactGraphFromHeight = 1500;
    const double Gap = 14, MinListsHeight = 240, ActivityHeight = 190, StageMaxShare = 0.46;

    /// <summary>Alto máximo de las tarjetas del mezclador en la ancha (dos filas; MainWindow.xaml).</summary>
    const double WideMixerMaxHeight = 264;
    bool _compact;
    LayoutSnapshot? _wideLayout;
    // Pestañas del medio (apilada y sin alto para todo a la vez): cuál se ve, y lo que mide el mezclador entero
    // (se recuerda: con otra pestaña escondido no se puede medir).
    bool _tabs;
    string _tab = "mezclador";
    double _mixerExtent, _mixerChrome;

    /// <summary>¿El medio está en pestañas? (para el autotest)</summary>
    public bool MiddleTabs => _tabs;

    /// <summary>Escoge la pestaña del medio: «mezclador», «escenas» o «actividad» (autotest).</summary>
    public void SelectMiddleTab(string tab)
    {
        (tab switch { "escenas" => PestanaEscenas, "actividad" => PestanaActividad, _ => PestanaMezclador }).IsChecked = true;
    }

    void PestanaMedio_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string t }) _tab = t;
        if (_compact) FitCompactMiddle();
    }

    /// <summary>¿Está apilada? (para el autotest)</summary>
    public bool CompactLayout => _compact;

    void InitAdaptive()
    {
        SizeChanged += (_, _) => UpdateAdaptiveLayout();
        MarcoEscenario.SizeChanged += (_, e) => { if (_compact && e.WidthChanged) FitCompactStage(); };
        Cuerpo.SizeChanged += (_, e) => { if (_compact && e.HeightChanged) FitCompactStage(); };
        MedioCompacto.SizeChanged += (_, _) => { if (_compact) FitCompactMiddle(); };
        TarjetaMezclador.SizeChanged += (_, e) => { if (_compact && e.HeightChanged) FitCompactMiddle(); };
        // Más (o menos) canales en el mezclador con la tarjeta ya en su tope: su alto no cambia pero el contenido sí,
        // y eso puede pedir (o quitar) las pestañas (revisión de Codex, PR #5).
        MezcladorScroll.ScrollChanged += (_, e) => { if (_compact && Math.Abs(e.ExtentHeightChange) > 0.5) FitCompactMiddle(); };
        _vm.PropertyChanged += (_, e) =>
        {
            if (_compact && e.PropertyName is nameof(StudioViewModel.Format) or nameof(StudioViewModel.CanvasText)) FitCompactStage();
        };
    }

    /// <summary>Proporción del lienzo horizontal (16:9 de fábrica).</summary>
    double CanvasAspect => _vm.Settings.Width > 0 && _vm.Settings.Height > 0 ? (double)_vm.Settings.Width / _vm.Settings.Height : 16.0 / 9.0;

    void UpdateAdaptiveLayout()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        bool compact = w < CompactBelowWidth || h > w;
        if (compact != _compact)
        {
            if (compact) EnterCompact(); else LeaveCompact();
            AppLog.Info($"Ventana {w:0}×{h:0}: disposición {(compact ? "apilada" : "ancha")}");
        }
        TituloLienzo.Visibility = w < TitleCanvasBelowWidth ? Visibility.Collapsed : Visibility.Visible;
        // Copia de prueba: en una ventana angosta solo «PRUEBA» (la rama y el commit, en el globito y en el título).
        if (Updater.TestBuildLabel is { } prueba) TextoPrueba.Text = w < TestLabelFullWidth ? L.T("s.prueba.corto") : prueba;
        if (_compact) ArrangeCompact(w);
    }

    void EnterCompact()
    {
        _wideLayout = LayoutSnapshot.Take(
            new FrameworkElement[]
            {
                ColumnaIzq, ColumnaCentro, ColumnaDer, TarjetaEscenas, TarjetaFuentes, TarjetaMezclador, TarjetaActividad, MedioCompacto,
                MezcladorScroll, MarcoEscenario, BarraFuente, TituloTransmision, TarjetaDestino, BotonVivo, BloqueGrabar, BotonClip, DatosTransmision, TarjetaGrafica, Grafica,
            },
            new[] { Cuerpo, ColumnaIzq, ColumnaCentro, ColumnaDer, RejillaTransmision });
        _compact = true;

        // Cuerpo: la vista previa | lo del medio (se desliza si no cabe) | la transmisión, fija abajo.
        Cuerpo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Cuerpo.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Cuerpo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(ColumnaCentro, 0, 0, 3);
        ColumnaCentro.RowDefinitions[2].Height = new GridLength(0); // el espacio de arriba del mezclador (el mezclador baja)
        MedioCompacto.Visibility = Visibility.Visible;
        Place(MedioCompacto, 1, 0, 3, new Thickness(0, Gap, 0, Gap));
        Place(ColumnaDer, 2, 0, 3, new Thickness(0));
        ColumnaDer.RowDefinitions[1].Height = new GridLength(0);
        ColumnaDer.RowDefinitions[2].Height = new GridLength(0);

        // Escenas | fuentes (| actividad), lado a lado; debajo, el mezclador.
        Move(ColumnaIzq, RejillaCompacta, 0, 0, 1, new Thickness(0));
        ColumnaIzq.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        ColumnaIzq.RowDefinitions[1].Height = new GridLength(0);
        ColumnaIzq.RowDefinitions[2].Height = new GridLength(0);
        foreach (var len in new[] { 1.0, -Gap, 1.0, 0, 0 })
            ColumnaIzq.ColumnDefinitions.Add(new ColumnDefinition { Width = len > 0 ? new GridLength(len, GridUnitType.Star) : new GridLength(-len) });
        Place(TarjetaFuentes, 0, 2);
        Move(TarjetaMezclador, RejillaCompacta, 2, 0);

        // Transmisión: destino | SALIR EN VIVO; debajo, los datos y la gráfica.
        // La columna de los datos más ancha: los cuatro caben con sus nombres («CUADROS PERDIDOS») desde 960 DIP.
        RejillaTransmision.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.8, GridUnitType.Star) });
        RejillaTransmision.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
        RejillaTransmision.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // Sin el título «TRANSMISIÓN»: el destino y el botón se explican solos y el alto hace falta en medio.
        TituloTransmision.Visibility = Visibility.Collapsed;
        Place(TarjetaDestino, 1, 0);
        Place(BotonVivo, 1, 2, 1, new Thickness(0));
        BotonVivo.Height = double.NaN;
        BotonVivo.MinHeight = 58;
        BotonVivo.MaxHeight = 76;
        BotonVivo.VerticalAlignment = VerticalAlignment.Stretch;
        DatosTransmision.Columns = 4;
        // GRABAR, REPLAY y «Guardar clip» a todo lo ancho en una fila, debajo del destino y de SALIR EN VIVO.
        Place(BotonClip, 0, 2, 1, new Thickness(8, 0, 0, 0));
        Place(BloqueGrabar, 2, 0, 3, new Thickness(0, 2, 0, 0));
    }

    void LeaveCompact()
    {
        _compact = false;
        _wideLayout?.Restore();
        _wideLayout = null;
        MedioCompacto.Visibility = Visibility.Collapsed;
        _tabs = false;
        PestanasMedio.Visibility = Visibility.Collapsed;
        MedioCompacto.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        TituloTransmision.Visibility = Visibility.Visible;
        TarjetaGrafica.Visibility = Visibility.Visible;
        LayoutStage();
    }

    /// <summary>Lo que depende del ancho mientras está apilada (se puede llamar las veces que sea).</summary>
    void ArrangeCompact(double w)
    {
        bool side = w >= SideBySideFromWidth;
        if (side)
        {
            Move(TarjetaActividad, ColumnaIzq, 0, 4);
            ColumnaIzq.ColumnDefinitions[3].Width = new GridLength(Gap);
            ColumnaIzq.ColumnDefinitions[4].Width = new GridLength(1, GridUnitType.Star);
            // Datos en una fila y la gráfica a su lado, del mismo alto.
            Place(DatosTransmision, 3, 0, 1, new Thickness(-4, 10, -4, -4));
            Place(TarjetaGrafica, 3, 2, 1, new Thickness(0, 14, 0, 0));
            Grafica.Height = double.NaN;
            Grafica.MinHeight = 18;
        }
        else
        {
            Move(TarjetaActividad, RejillaCompacta, 4, 0);
            ColumnaIzq.ColumnDefinitions[3].Width = new GridLength(0);
            ColumnaIzq.ColumnDefinitions[4].Width = new GridLength(0);
            Place(DatosTransmision, 3, 0, 3, new Thickness(-4, 10, -4, 0));
            Place(TarjetaGrafica, 4, 0, 3, new Thickness(0, 8, 0, 0));
            Grafica.Height = 30;
            Grafica.MinHeight = 0;
        }
        // Angosta y bajita (p. ej. 1080×1920 al 150 %): la gráfica se esconde para dejarle alto al mezclador
        // (el bitrate sigue en los datos). Escondida no se dibuja.
        TarjetaGrafica.Visibility = !side && ActualHeight < CompactGraphFromHeight ? Visibility.Collapsed : Visibility.Visible;

        if (w < StageBarBelowWidth) Place(BarraFuente, 1, 0, 3, new Thickness(0, 0, 0, 10));
        else _wideLayout?.RestoreOne(BarraFuente);

        FitCompactStage();
        FitCompactMiddle();
    }

    /// <summary>
    /// Alto de la vista previa apilada: el que da el ancho con la proporción del lienzo (las dos del mismo alto en
    /// «Horizontal + Vertical», como en <see cref="LayoutStage"/>), sin pasar de casi la mitad del alto de la ventana.
    /// </summary>
    void FitCompactStage()
    {
        double W = MarcoEscenario.ActualWidth - 14;
        if (W <= 0) return;
        const double label = 26, edge = 4, gap = 12; // los mismos de LayoutStage
        double inner = _vm.Format switch
        {
            OutputFormat.Horizontal => W / CanvasAspect,
            OutputFormat.Both => (W - 2 * edge - gap) / (CanvasAspect + 9.0 / 16.0) + label + edge,
            _ => double.PositiveInfinity, // solo vertical: lo que deje el tope
        };
        double cap = Math.Max(200, Cuerpo.ActualHeight * StageMaxShare);
        double h = Math.Floor(Math.Min(inner, cap)) + 14;
        if (double.IsNaN(MarcoEscenario.Height) || Math.Abs(MarcoEscenario.Height - h) > 0.5) MarcoEscenario.Height = h;
    }

    /// <summary>
    /// El medio (escenas y fuentes, mezclador, actividad). Si cabe todo a la vez con el mezclador entero, apilado: el
    /// mezclador muestra todas sus tarjetas y escenas y fuentes se llevan lo que sobre. Si no cabe (1080×1920 al 125 o
    /// 150 %, o media pantalla), pestañas: Mezclador | Escenas y fuentes (| Actividad), y la que se ve usa todo el alto,
    /// sin deslizar el medio entero.
    /// </summary>
    void FitCompactMiddle()
    {
        double view = MedioCompacto.ActualHeight;
        if (view <= 0) return;
        bool below = ReferenceEquals(TarjetaActividad.Parent, RejillaCompacta);
        if (TarjetaMezclador.IsVisible && MezcladorScroll.ActualHeight > 0)
        {
            _mixerChrome = TarjetaMezclador.ActualHeight - MezcladorScroll.ActualHeight; // título y márgenes del mezclador
            _mixerExtent = MezcladorScroll.ExtentHeight;                                  // todas sus tarjetas
        }
        double need = MinListsHeight + Gap + _mixerChrome + _mixerExtent + (below ? Gap + ActivityHeight : 0);
        bool tabs = _mixerExtent > 0 && view < need - 0.5;
        if (tabs != _tabs)
        {
            _tabs = tabs;
            PestanasMedio.Visibility = tabs ? Visibility.Visible : Visibility.Collapsed;
            MedioCompacto.VerticalScrollBarVisibility = tabs ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            MedioCompacto.ScrollToTop();
            MezcladorScroll.ScrollToTop(); // al cambiar de acomodo, el mezclador desde su primera fila (no a medias)
        }
        PestanaActividad.Visibility = below ? Visibility.Visible : Visibility.Collapsed;
        if (!below && _tab == "actividad") PestanaEscenas.IsChecked = true; // la actividad ya va junto a las listas
        var rows = RejillaCompacta.RowDefinitions;

        if (tabs)
        {
            bool mix = _tab == "mezclador", lists = _tab == "escenas", act = below && _tab == "actividad";
            double bar = PestanasMedio.ActualHeight > 0 ? PestanasMedio.ActualHeight + PestanasMedio.Margin.Bottom : 44;
            double avail = Math.Max(160, Math.Floor(view - bar));
            ColumnaIzq.Visibility = lists ? Visibility.Visible : Visibility.Collapsed;
            TarjetaMezclador.Visibility = mix ? Visibility.Visible : Visibility.Collapsed;
            TarjetaActividad.Visibility = below ? (act ? Visibility.Visible : Visibility.Collapsed) : Visibility.Visible;
            SetRow(rows[0], lists ? new GridLength(avail) : new GridLength(0));
            SetRow(rows[1], new GridLength(0));
            SetRow(rows[2], mix ? GridLength.Auto : new GridLength(0));
            SetRow(rows[3], new GridLength(0));
            SetRow(rows[4], act ? new GridLength(avail) : new GridLength(0));
            double mixerMaxTab = Math.Max(120, avail - _mixerChrome);
            if (Math.Abs(MezcladorScroll.MaxHeight - mixerMaxTab) > 0.5) MezcladorScroll.MaxHeight = mixerMaxTab;
            return;
        }

        ColumnaIzq.Visibility = Visibility.Visible;
        TarjetaMezclador.Visibility = Visibility.Visible;
        TarjetaActividad.Visibility = Visibility.Visible;
        SetRow(rows[1], new GridLength(Gap));
        SetRow(rows[2], GridLength.Auto);
        SetRow(rows[3], new GridLength(below ? Gap : 0));
        SetRow(rows[4], new GridLength(below ? ActivityHeight : 0));
        double mixerMax = Math.Max(WideMixerMaxHeight, Math.Floor(view - MinListsHeight - Gap - (below ? Gap + ActivityHeight : 0) - _mixerChrome));
        if (TarjetaMezclador.ActualHeight > 0 && Math.Abs(MezcladorScroll.MaxHeight - mixerMax) > 0.5) MezcladorScroll.MaxHeight = mixerMax;
        double rest = TarjetaMezclador.ActualHeight + Gap + (below ? Gap + ActivityHeight : 0);
        SetRow(rows[0], new GridLength(Math.Max(MinListsHeight, Math.Floor(view - rest))));
    }

    static void SetRow(RowDefinition r, GridLength h)
    {
        if (r.Height != h) r.Height = h;
    }

    static void Place(FrameworkElement e, int row, int col, int colSpan = 1, Thickness? margin = null)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, col);
        Grid.SetRowSpan(e, 1);
        Grid.SetColumnSpan(e, colSpan);
        if (margin is { } m) e.Margin = m;
    }

    static void Move(FrameworkElement e, Panel to, int row, int col, int colSpan = 1, Thickness? margin = null)
    {
        if (!ReferenceEquals(e.Parent, to))
        {
            (e.Parent as Panel)?.Children.Remove(e);
            to.Children.Add(e);
        }
        Place(e, row, col, colSpan, margin);
    }

    /// <summary>
    /// Cómo estaba la disposición ancha (dónde estaba cada control, sus valores propios y las filas y columnas de las
    /// rejillas), para dejarla exactamente igual al volver.
    /// </summary>
    sealed class LayoutSnapshot
    {
        static readonly DependencyProperty[] Props =
        {
            Grid.RowProperty, Grid.ColumnProperty, Grid.RowSpanProperty, Grid.ColumnSpanProperty, FrameworkElement.MarginProperty,
            FrameworkElement.HeightProperty, FrameworkElement.MinHeightProperty, FrameworkElement.MaxHeightProperty,
            FrameworkElement.VerticalAlignmentProperty, FrameworkElement.HorizontalAlignmentProperty, UniformGrid.ColumnsProperty,
            UIElement.VisibilityProperty,
        };

        sealed record Item(FrameworkElement Element, Panel? Parent, int Index, object[] Values);
        sealed record GridDefs(Grid Grid, GridLength[] Rows, GridLength[] Columns);

        readonly List<Item> _items = new();
        readonly List<GridDefs> _grids = new();

        public static LayoutSnapshot Take(IEnumerable<FrameworkElement> elements, IEnumerable<Grid> grids)
        {
            var s = new LayoutSnapshot();
            foreach (var e in elements)
            {
                var parent = e.Parent as Panel;
                s._items.Add(new Item(e, parent, parent?.Children.IndexOf(e) ?? -1, Props.Select(e.ReadLocalValue).ToArray()));
            }
            foreach (var g in grids)
                s._grids.Add(new GridDefs(g, g.RowDefinitions.Select(r => r.Height).ToArray(), g.ColumnDefinitions.Select(c => c.Width).ToArray()));
            return s;
        }

        public void Restore()
        {
            // Primero se sacan todos los que se movieron y luego vuelven a su sitio, en el orden que tenían.
            var moved = _items.Where(i => !ReferenceEquals(i.Element.Parent, i.Parent)).ToList();
            foreach (var i in moved) (i.Element.Parent as Panel)?.Children.Remove(i.Element);
            foreach (var i in moved.OrderBy(i => i.Index))
                i.Parent?.Children.Insert(Math.Min(i.Index, i.Parent.Children.Count), i.Element);
            foreach (var i in _items) Apply(i);
            foreach (var g in _grids)
            {
                while (g.Grid.RowDefinitions.Count > g.Rows.Length) g.Grid.RowDefinitions.RemoveAt(g.Grid.RowDefinitions.Count - 1);
                while (g.Grid.ColumnDefinitions.Count > g.Columns.Length) g.Grid.ColumnDefinitions.RemoveAt(g.Grid.ColumnDefinitions.Count - 1);
                for (int r = 0; r < g.Rows.Length; r++) g.Grid.RowDefinitions[r].Height = g.Rows[r];
                for (int c = 0; c < g.Columns.Length; c++) g.Grid.ColumnDefinitions[c].Width = g.Columns[c];
            }
        }

        /// <summary>Repone solo los valores de un control (sin moverlo).</summary>
        public void RestoreOne(FrameworkElement e)
        {
            foreach (var i in _items) if (ReferenceEquals(i.Element, e)) Apply(i);
        }

        static void Apply(Item i)
        {
            for (int p = 0; p < Props.Length; p++)
            {
                object v = i.Values[p];
                if (v is BindingExpressionBase) continue; // enlazado: no se tocó
                if (v == DependencyProperty.UnsetValue) i.Element.ClearValue(Props[p]);
                else i.Element.SetValue(Props[p], v);
            }
        }
    }
}
