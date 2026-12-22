using System.Reflection;
using System.Windows;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

public partial class CreditsWindow : Window
{
    /// <param name="obsVersion">La versión del motor que está corriendo (ObsEngine.Version): así «Tecnología» se
    /// actualiza sola cuando se cambia de OBS.</param>
    public CreditsWindow(string? obsVersion = null)
    {
        InitializeComponent();
        if (!string.IsNullOrWhiteSpace(obsVersion)) ObsTitulo.Text = $"OBS Studio · libobs {obsVersion}";
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Version.Text = L.F("s.cred.version", Updater.CurrentVersion);
        if (Updater.TestBuildLabel is { } prueba)
        {
            Version.Text = $"{L.F("s.cred.version.prueba", Updater.CurrentVersion)} · {prueba}";
            Version.Foreground = (System.Windows.Media.Brush)FindResource("B.AcentoClaro");
        }
    }

    void Cerrar_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>«Enviar informe» (siempre disponible: es manual).</summary>
    void Informe_Click(object sender, RoutedEventArgs e)
    {
        if (Owner is not MainWindow main) return;
        Close();
        main.OpenReport(Core.Diagnostics.ReportReasons.Manual);
    }

    async void Buscar_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateCoordinator.Current is not { } updates) return;
        BotonBuscar.IsEnabled = false;
        EstadoBuscar.Text = L.T("s.upd.buscando");
        EstadoBuscar.Visibility = Visibility.Visible;
        try { EstadoBuscar.Text = await updates.CheckAsync(manual: true, owner: this); }
        finally { if (IsLoaded) BotonBuscar.IsEnabled = true; }
    }
}
