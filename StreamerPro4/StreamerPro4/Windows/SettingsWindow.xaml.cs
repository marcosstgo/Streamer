using System.Windows;
using System.Windows.Controls;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

public partial class SettingsWindow : Window
{
    readonly StudioViewModel _vm;
    static readonly (int W, int H)[] Resolutions = { (1920, 1080), (1280, 720), (2560, 1440), (1600, 900), (3840, 2160) };

    bool _hasKey, _borrarClave;

    void ActualizarClaveUI()
    {
        bool escribiendo = Clave.Password.Length > 0;
        MarcaClave.Visibility = _hasKey && !escribiendo ? Visibility.Visible : Visibility.Collapsed;
        BorrarClave.Visibility = _hasKey && !escribiendo ? Visibility.Visible : Visibility.Collapsed;
        EstadoClave.Text = _borrarClave ? L.T("s.aj.clave.seborra")
            : _hasKey ? (escribiendo ? L.T("s.aj.clave.nueva") : L.T("s.aj.clave.guardada"))
            : L.T("s.aj.clave.cifrada");
    }

    void Clave_PasswordChanged(object sender, RoutedEventArgs e) { if (Clave.Password.Length > 0) _borrarClave = false; ActualizarClaveUI(); }

    void BorrarClave_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _borrarClave = true; _hasKey = false; ActualizarClaveUI();
    }

    public SettingsWindow(StudioViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        var s = vm.Settings;

        Servidor.Text = s.ServerUrl;
        Canal.Text = s.Channel;
        bool hasKey = !string.IsNullOrEmpty(s.ProtectedKey);
        _hasKey = hasKey;
        ActualizarClaveUI();

        var list = Resolutions.ToList();
        if (!list.Contains((s.Width, s.Height))) list.Insert(0, (s.Width, s.Height));
        foreach (var (w, h) in list)
            Resolucion.Items.Add(new ComboBoxItem { Content = $"{w} × {h}{(w == 1920 && h == 1080 ? "  ·  " + L.T("s.aj.recomendado") : "")}", Tag = (w, h) });
        Resolucion.SelectedIndex = list.IndexOf((s.Width, s.Height));

        (s.Fps == 60 ? Fps60 : Fps30).IsChecked = true;
        Bitrate.Text = s.BitrateKbps.ToString();
        (s.Encoder switch { "nvenc" => CodNvenc, "x264" => CodX264, _ => CodAuto }).IsChecked = true;
        Reconectar.IsChecked = s.Reconnect;
        Idioma.SelectedIndex = s.Language == "en" ? 1 : 0;

        var types = vm.Engine?.EncoderTypes ?? Array.Empty<string>();
        string auto = EncoderChoice.Pick(types, "auto");
        Detectado.Text = EncoderChoice.IsNvenc(auto) ? L.T("s.aj.cod.hay.nvenc") : L.T("s.aj.cod.no.nvenc");

        if (!vm.CanEditVideo)
        {
            SeccionVideo.IsEnabled = false;
            AvisoVivo.Visibility = Visibility.Visible;
        }
    }

    void Corillo_Click(object sender, RoutedEventArgs e) => Servidor.Text = AppSettings.CorilloServer;

    void Cancelar_Click(object sender, RoutedEventArgs e) => Finish(false);

    void Finish(bool ok)
    {
        try { DialogResult = ok; }
        catch (InvalidOperationException) { Close(); } // abierta con Show (autotest)
    }

    void Guardar_Click(object sender, RoutedEventArgs e)
    {
        string server = StreamTarget.NormalizeServer(Servidor.Text);
        if (!StreamTarget.IsValidServer(server)) { ShowError(L.T("s.error.servidor")); return; }
        if (!int.TryParse(Bitrate.Text.Trim(), out int kbps) || kbps < 500 || kbps > 50000) { ShowError(L.T("s.aj.error.bitrate")); return; }
        var (w, h) = Resolucion.SelectedItem is ComboBoxItem { Tag: ValueTuple<int, int> r } ? r : (1920, 1080);

        var updated = new AppSettings
        {
            ServerUrl = server,
            Channel = Canal.Text.Trim().Trim('/'),
            Width = w,
            Height = h,
            Fps = Fps60.IsChecked == true ? 60 : 30,
            BitrateKbps = kbps,
            AudioBitrateKbps = _vm.Settings.AudioBitrateKbps,
            Encoder = CodNvenc.IsChecked == true ? "nvenc" : CodX264.IsChecked == true ? "x264" : "auto",
            Reconnect = Reconectar.IsChecked == true,
            ReconnectRetries = _vm.Settings.ReconnectRetries,
            ReconnectDelaySec = _vm.Settings.ReconnectDelaySec,
            Language = (Idioma.SelectedItem as ComboBoxItem)?.Tag as string ?? "es",
        };
        // Clave vacía = se queda la que había. La nueva se cifra con DPAPI al guardar y nunca se escribe en el registro.
        string? newKey = string.IsNullOrEmpty(Clave.Password) ? (_borrarClave ? "" : null) : Clave.Password;
        _vm.ApplySettings(updated, newKey);
        Clave.Clear();
        Finish(true);
    }

    void ShowError(string text)
    {
        Error.Text = text;
        Error.Visibility = Visibility.Visible;
    }
}
