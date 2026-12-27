using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

/// <summary>
/// Ajustes → «Más destinos» (varias plataformas a la vez): hasta 2 destinos más para el mismo horizontal. Cada uno con
/// la clave de SU plataforma (cifrada con DPAPI al guardar). Se agregan o se quitan sin estar en vivo.
/// </summary>
public partial class SettingsWindow
{
    List<ExtraDestination> _extras = new();
    /// <summary>Claves escritas aquí (plataforma → clave): se cifran al darle a Guardar y nunca se escriben en el registro.</summary>
    readonly Dictionary<string, string> _extraKeys = new();

    void InitDestinations()
    {
        _extras = _vm.Settings.ExtraDestinations.Select(d => d.Clone()).ToList();
        bool idle = _vm.LiveState == ViewModels.LiveState.Idle;
        SeccionDestinos.IsEnabled = idle;
        PrincipalOn.IsChecked = _vm.Settings.PlatformEnabled;
        PrincipalOn.IsEnabled = idle;
        AvisoDestinosVivo.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        Bitrate.TextChanged += (_, _) => RefreshDestinations();
        RefreshDestinations();
    }

    static string DestinationName(string platformId) =>
        platformId == Platforms.Custom ? L.T("s.destino.personalizado") : Platforms.Get(platformId)?.Name ?? platformId;

    bool ExtraHasKey(string platformId) => _extraKeys.ContainsKey(platformId) || _vm.Settings.HasKey(platformId);

    /// <summary>La lista, el botón de agregar, el aviso de subida y el consejo de bitrate.</summary>
    void RefreshDestinations()
    {
        if (ListaDestinos == null) return; // todavía armando la ventana
        // La principal no puede ser también un destino extra (las claves chocarían).
        string main = (Plataforma.SelectedItem as PlatformItem)?.Info.Id ?? _vm.Settings.Platform ?? "";
        _extras = MultiDestinations.Normalize(_extras, main);

        ListaDestinos.Children.Clear();
        foreach (var d in _extras)
        {
            var (server, channel) = MultiDestinations.Resolve(d);
            bool key = ExtraHasKey(d.Platform);
            string detail = channel.Length > 0 ? channel : StreamTarget.Describe(server, "");
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var card = new Border
            {
                Background = (Brush)FindResource("B.Elevado"), CornerRadius = new CornerRadius(9), Padding = new Thickness(12, 8, 12, 8),
                BorderBrush = (Brush)FindResource("B.BordeSuave"), BorderThickness = new Thickness(1),
            };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = DestinationName(d.Platform), FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = $"{detail} · {(_extraKeys.ContainsKey(d.Platform) ? L.T("s.aj.multi.clave.nueva") : key ? L.T("s.aj.multi.clave.si") : L.T("s.aj.multi.clave.no"))}",
                Style = (Style)FindResource("T.Tenue"), TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = key ? (Brush)FindResource("B.Texto3") : (Brush)FindResource("B.Aviso"),
            });
            card.Child = text;
            card.Opacity = d.Enabled ? 1 : 0.5;
            row.Children.Add(card);
            var sw = new CheckBox
            {
                Style = (Style)FindResource("Interruptor"), IsChecked = d.Enabled, ToolTip = L.T("s.multi.switch"),
                Margin = new Thickness(10, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            sw.Click += (_, _) => { d.Enabled = sw.IsChecked == true; RefreshDestinations(); };
            Grid.SetColumn(sw, 1);
            row.Children.Add(sw);
            var quitar = new Button
            {
                Content = L.T("s.aj.multi.quitar"), Style = (Style)FindResource("BotonSecundario"), Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Tag = d.Platform,
            };
            quitar.Click += QuitarDestino_Click;
            Grid.SetColumn(quitar, 2);
            row.Children.Add(quitar);
            ListaDestinos.Children.Add(row);
        }

        bool full = _extras.Count >= MultiDestinations.MaxExtras;
        AgregarDestino.Visibility = full || PanelNuevoDestino.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        MaxDestinos.Visibility = full ? Visibility.Visible : Visibility.Collapsed;

        var on = _extras.Where(d => d.Enabled).ToList();
        bool mainOn = PrincipalOn.IsChecked == true;
        int n = (mainOn ? 1 : 0) + on.Count;
        AvisoTodoApagado.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        int.TryParse(Bitrate.Text.Trim(), out int kbps);
        if (n > 1 && kbps > 0)
        {
            double mbps = MultiDestinations.UploadKbps(kbps, _vm.Settings.AudioBitrateKbps, n) / 1000.0;
            AvisoSubida.Text = L.F("s.aj.multi.subida", n, kbps, mbps.ToString("0.0", CultureInfo.InvariantCulture));
            AvisoSubida.Visibility = Visibility.Visible;
            // El bitrate es uno para todos: se avisa si pasa del que recomienda algún destino (Twitch pide hasta 6000).
            var strict = on.Select(d => Platforms.Get(d.Platform)).Append(mainOn ? Platforms.Get(main) : null)
                .Where(p => p is { MaxKbps: > 0 } && kbps > p.MaxKbps).OrderBy(p => p!.MaxKbps).FirstOrDefault();
            AvisoBitrateMulti.Text = strict == null ? "" : L.F("s.aj.multi.bitrate", strict.Name, strict.MaxKbps, kbps);
            AvisoBitrateMulti.Visibility = strict == null ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            AvisoSubida.Visibility = Visibility.Collapsed;
            AvisoBitrateMulti.Visibility = Visibility.Collapsed;
        }
    }

    void PrincipalOn_Click(object sender, RoutedEventArgs e) => RefreshDestinations();

    void QuitarDestino_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string id) return;
        _extras.RemoveAll(d => d.Platform == id);
        _extraKeys.Remove(id);
        RefreshDestinations();
    }

    void AgregarDestino_Click(object sender, RoutedEventArgs e)
    {
        string main = (Plataforma.SelectedItem as PlatformItem)?.Info.Id ?? "";
        var items = MultiDestinations.Addable(main, _extras).Select(p => new PlatformItem(p, DestinationName(p.Id))).ToList();
        if (items.Count == 0) return;
        NuevoPlataforma.ItemsSource = items;
        NuevoPlataforma.SelectedIndex = 0;
        NuevaClave.Clear();
        NuevoError.Visibility = Visibility.Collapsed;
        PanelNuevoDestino.Visibility = Visibility.Visible;
        RefreshDestinations();
    }

    PlatformInfo? NewPlatform => (NuevoPlataforma.SelectedItem as PlatformItem)?.Info;

    void NuevoPlataforma_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (NewPlatform is not { } p) return;
        NuevaClave.Clear(); // la clave escrita era de la otra plataforma: nunca se guarda en esta
        PanelNuevoServidor.Visibility = p.ServerEditable ? Visibility.Visible : Visibility.Collapsed;
        NuevoServidor.Text = p.Id == Platforms.Kick ? p.Server : "";
        PanelNuevoCanal.Visibility = p.UsesChannel ? Visibility.Visible : Visibility.Collapsed;
        // Corillo: de fábrica el canal que ya está en Ajustes (si la principal no es Corillo).
        NuevoCanal.Text = p.Id == Platforms.Corillo ? _vm.Settings.Channel : "";
        Grid.SetColumn(PanelNuevaClave, p.UsesChannel ? 2 : 0);
        Grid.SetColumnSpan(PanelNuevaClave, p.UsesChannel ? 1 : 3);
        NuevaMarcaClave.Visibility = _vm.Settings.HasKey(p.Id) ? Visibility.Visible : Visibility.Collapsed;
        NuevoError.Visibility = Visibility.Collapsed;
    }

    void CancelarDestino_Click(object sender, RoutedEventArgs e)
    {
        PanelNuevoDestino.Visibility = Visibility.Collapsed;
        NuevaClave.Clear();
        RefreshDestinations();
    }

    void ConfirmarDestino_Click(object sender, RoutedEventArgs e)
    {
        if (NewPlatform is not { } p) return;
        var d = new ExtraDestination
        {
            Platform = p.Id,
            Server = p.ServerEditable ? StreamTarget.NormalizeServer(NuevoServidor.Text) : null,
            Channel = p.UsesChannel ? NuevoCanal.Text.Trim().Trim('/') : null,
        };
        string typed = NuevaClave.Password;
        // Pegada completa desde corillo.live («canal?secret=clave»): el canal va en su campo.
        if (p.UsesChannel && typed.Contains("secret=", StringComparison.OrdinalIgnoreCase))
        {
            var (canal, clave) = StreamTarget.SplitPasted(typed);
            if (canal.Length > 0) d.Channel = canal;
            typed = clave;
        }
        string? missing = MultiDestinations.Missing(d, typed.Length > 0 || _vm.Settings.HasKey(p.Id));
        if (missing != null)
        {
            NuevoError.Text = L.F("s.aj.multi.error." + missing, DestinationName(p.Id));
            NuevoError.Visibility = Visibility.Visible;
            return;
        }
        if (typed.Length > 0) _extraKeys[p.Id] = typed;
        _extras.Add(d);
        NuevaClave.Clear();
        PanelNuevoDestino.Visibility = Visibility.Collapsed;
        RefreshDestinations();
    }

    /// <summary>Solo autotest: agrega un destino como si se hubiera llenado el formulario.</summary>
    public void AddDestinationForTest(ExtraDestination d, string? key)
    {
        _extras.Add(d);
        if (!string.IsNullOrEmpty(key)) _extraKeys[d.Platform] = key;
        RefreshDestinations();
    }
}
