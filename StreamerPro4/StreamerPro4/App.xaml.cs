using System.IO;
using System.Windows;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Core.Diagnostics;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

public partial class App : Application
{
    /// <summary>Código de salida (el autotest lo pone).</summary>
    public static int ExitCode;
    /// <summary>No se pudo arrancar ni ofrecer el informe: la marca se queda para preguntar al próximo arranque.</summary>
    static bool _keepMarker;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var options = AppOptions.Parse(e.Args);

        // El actualizador: esta copia (la versión nueva, en %TEMP%) cambia los archivos de la instalada. Sin ventana.
        if (options.ApplyUpdate)
        {
            int code;
            try { code = UpdateApplier.Run(options); }
            catch (Exception ex) { AppLog.Error("Actualizador: error", ex); code = 9; }
            ExitCode = code;
            Shutdown(code);
            return;
        }

        // Copia de prueba sin --data-dir: carpeta propia, para que la app de todos los días no se cruce con sus escenas.
        if (Updater.TestBranch != null && options.DataDir == null) ConfigStore.UseTestFolder();
        string dataDir = options.DataDir ?? ConfigStore.DefaultDirectory();
        AppLog.Open(options.AnyAutoTest ? options.OutDir : dataDir);
        AppLog.Info($"Streamer Pro 4 {Updater.CurrentVersion} arrancando desde {Updater.InstallDir} (Windows {Environment.OSVersion.Version}, {Environment.ProcessorCount} núcleos){(options.AutoTest ? " — AUTOTEST" : options.AutoTestReopen ? " — AUTOTEST (REABRIR)" : options.AutoTestUpdate ? " — AUTOTEST DE ACTUALIZACIÓN" : "")}");

        // Solo para la prueba de «la versión nueva no arranca» del CI: esta versión se cierra enseguida.
        if (Environment.GetEnvironmentVariable("SP4_PRUEBA_FALLA_VERSION") is { Length: > 0 } fail && fail == Updater.CurrentVersion)
        {
            AppLog.Error($"Prueba: la versión {fail} se cierra al arrancar (SP4_PRUEBA_FALLA_VERSION)");
            ExitCode = 3;
            Shutdown(3);
            return;
        }

        // Cierre inesperado: la marca de «sesión abierta» (se borra al cerrar bien). Un archivo al abrir y otro al cerrar.
        if (!options.AutoTestUpdate && !options.AutoTestUpdateDone) ReportService.BeginSession(dataDir, options);

        DispatcherUnhandledException += (_, ev) =>
        {
            AppLog.Crash("Error no manejado en la interfaz", ev.Exception);
            ev.Handled = true;
            if (options.StudioAutoTest) Environment.Exit(30);
            // Aviso discreto con «Enviar informe» (la app sigue; la transmisión no se toca).
            if (MainWindow is MainWindow mw) mw.OfferReport(L.F("s.informe.error.interfaz", ev.Exception.GetType().Name));
        };
        // La app se va a cerrar: queda la pila completa en sp4.log y la marca sin borrar → al reabrir se ofrece el informe.
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => AppLog.Crash($"Error no manejado (la app se cierra: {ev.IsTerminating})", ev.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ev) =>
        {
            AppLog.Crash("Error no manejado en una tarea", ev.Exception);
            ev.SetObserved();
            ReportService.Session.Add("error", "Error no manejado en una tarea: " + ev.Exception.InnerException?.GetType().Name);
        };

        if (options.AutoTest) AutoTest.PrepareData(options, dataDir);

        // Idioma: lo que diga ajustes.json (español por defecto).
        var settings = new ConfigStore(dataDir).LoadSettings();
        L.Apply(settings.Language);

        MainWindow window;
        StudioViewModel studio;
        try
        {
            studio = new StudioViewModel(options);
            studio.StartEngineEarly();
            window = new MainWindow(studio);
            window.UseBounds(settings.Window);
            MainWindow = window;
            if (options.AutoTest && options.Aside) { window.WindowStartupLocation = WindowStartupLocation.Manual; window.Left = -9000; window.ShowActivated = window.ShowInTaskbar = false; }
            window.Show();
        }
        catch (Exception ex)
        {
            // No se pudo ni abrir la ventana: se ofrece el informe aquí mismo. Si tampoco se puede, la marca de sesión
            // se queda (no se borra al salir) y se ofrece al próximo arranque.
            AppLog.Crash("Streamer Pro no pudo abrir su ventana", ex);
            _keepMarker = true;
            if (!options.AnyAutoTest)
            {
                try
                {
                    var rw = new Windows.ReportWindow(null, settings, ReportReasons.Error, null, $"{ex.GetType().Name}: {ex.Message}");
                    rw.ShowDialog();
                    _keepMarker = false; // ya se le ofreció
                }
                catch (Exception ex2) { AppLog.Crash("Tampoco se pudo mostrar el informe", ex2); }
            }
            ExitCode = 5;
            Shutdown(5);
            return;
        }

        // La vez anterior se cerró sola: se pregunta cuando la ventana ya está a la vista (nunca se envía solo).
        if (ReportService.UncleanSession is { } unclean && !options.AnyAutoTest)
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => window.AskCrashReport(unclean));

        if (options.AutoTest && options.Red) _ = new AutoTestRed(window, studio, options).RunAsync();
        else if (options.AutoTest && options.Control) _ = new AutoTestControl(window, studio, options).RunAsync();
        else if (options.AutoTest) _ = new AutoTest(window, studio, options).RunAsync();
        else if (options.AutoTestReopen) _ = new AutoTestReopen(window, studio, options).RunAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ExitCode != 0) e.ApplicationExitCode = ExitCode;
        AppLog.Info($"Salida (código {e.ApplicationExitCode})");
        if (!_keepMarker) ReportService.EndSession();
        AppLog.Close();
        base.OnExit(e);
    }
}
