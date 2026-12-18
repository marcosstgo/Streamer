using System.Diagnostics;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

/// <summary>
/// «Hay una versión nueva…, ¿actualizar ahora?»: muestra las notas, y con «Actualizar» baja, verifica, prepara
/// y abre el actualizador. Nunca actualiza solo: lo decide Marcos (en la prueba sin manos lo acepta el autotest).
/// </summary>
public partial class UpdateWindow : Window
{
    readonly ReleaseInfo _release;
    readonly AppOptions _options;
    CancellationTokenSource? _cts;
    bool _busy;

    /// <summary>Se abrió el actualizador: la app tiene que cerrar.</summary>
    public bool Launched { get; private set; }
    /// <summary>Por qué no se actualizó (cancelada, verificación, etc.); null si no se intentó o salió bien.</summary>
    public string? FailReason { get; private set; }

    public UpdateWindow(ReleaseInfo release, AppOptions options)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        _release = release;
        _options = options;
        Titulo.Text = L.F("s.upd.hay", release.Version);
        Actual.Text = Updater.CurrentVersion;
        Nueva.Text = release.Version;
        string notes = UpdateFeed.PlainNotes(release.Notes);
        if (notes.Length == 0) BloqueNotas.Visibility = Visibility.Collapsed;
        else Notas.Text = notes;

        if (!UpdateSwap.IsWritable(Updater.InstallDir))
        {
            AppLog.Warn($"Actualización: no se puede escribir en {Updater.InstallDir}; se ofrece la página de descarga");
            Show(L.F("s.upd.noescribe", Updater.InstallDir));
            BotonSi.Visibility = Visibility.Collapsed;
            BotonPagina.Visibility = Visibility.Visible;
            FailReason = "carpeta sin permiso de escritura";
        }
        Closing += (_, _) => { if (_busy) _cts?.Cancel(); };
    }

    public bool CanUpdate => BotonSi.Visibility == Visibility.Visible;

    void Si_Click(object sender, RoutedEventArgs e) => _ = StartAsync();

    void No_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) { _cts?.Cancel(); return; }
        DialogResult = false;
    }

    void Pagina_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_release.PageUrl ?? "https://github.com/marcosstgo/Streamer/releases") { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Error("No se pudo abrir la página de descarga", ex); }
    }

    /// <summary>Baja, verifica, prepara y abre el actualizador. Si sale bien, cierra el diálogo con Launched = true.</summary>
    public async Task StartAsync()
    {
        if (_busy || !CanUpdate) return;
        _busy = true;
        FailReason = null;
        _cts = new CancellationTokenSource();
        BotonSi.IsEnabled = false;
        BotonNo.Content = L.T("s.cancelar");
        Barra.Value = 0;
        Barra.Visibility = Visibility.Visible;
        Show(L.T("s.upd.conectando"));
        AppLog.Info($"Actualización a {_release.Version}: aceptada");
        try
        {
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                double mb = p.Done / 1048576.0;
                if (p.Total > 0)
                {
                    Barra.IsIndeterminate = false;
                    Barra.Value = Math.Min(95, 95.0 * p.Done / p.Total);
                    Estado.Text = L.F("s.upd.bajando", mb, p.Total / 1048576.0);
                }
                else
                {
                    Barra.IsIndeterminate = true;
                    Estado.Text = L.F("s.upd.bajando.sintotal", mb);
                }
            });
            string root = await Updater.PrepareAsync(_release, progress, s => { Estado.Text = s; Barra.IsIndeterminate = true; }, _cts.Token);
            Barra.IsIndeterminate = false;
            Barra.Value = 100;
            Estado.Text = L.T("s.upd.reiniciando");
            BotonNo.IsEnabled = false;
            Updater.LaunchApplier(root, _options);
            Launched = true;
            await Task.Delay(400);
            if (IsVisible) DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            FailReason = "cancelada";
            AppLog.Info("Actualización: cancelada; no se cambió nada");
            Reset(L.T("s.upd.cancelada"));
        }
        catch (UpdateException ex)
        {
            FailReason = ex.Message;
            Reset(ex.Message);
        }
        catch (Exception ex)
        {
            FailReason = ex.Message;
            AppLog.Error("Actualización: falló", ex);
            Reset(L.F("s.upd.error", ex.Message));
        }
        finally
        {
            _busy = false;
        }
    }

    void Show(string text)
    {
        Estado.Text = text;
        Estado.Visibility = Visibility.Visible;
    }

    void Reset(string message)
    {
        Show(message);
        Barra.IsIndeterminate = false;
        Barra.Visibility = Visibility.Collapsed;
        BotonSi.IsEnabled = true;
        BotonNo.IsEnabled = true;
        BotonNo.Content = L.T("s.upd.ahorano");
    }
}
