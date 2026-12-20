using System.IO;
using System.Windows;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4;

public partial class App : Application
{
    /// <summary>Código de salida (el autotest lo pone).</summary>
    public static int ExitCode;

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

        DispatcherUnhandledException += (_, ev) =>
        {
            AppLog.Error("Error no manejado en la interfaz", ev.Exception);
            ev.Handled = true;
            if (options.StudioAutoTest) Environment.Exit(30);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => AppLog.Error("Error no manejado", ev.ExceptionObject as Exception);

        if (options.AutoTest) AutoTest.PrepareData(options, dataDir);

        // Idioma: lo que diga ajustes.json (español por defecto).
        var settings = new ConfigStore(dataDir).LoadSettings();
        L.Apply(settings.Language);

        var studio = new StudioViewModel(options);
        var window = new MainWindow(studio);
        window.UseBounds(settings.Window);
        MainWindow = window;
        window.Show();

        if (options.AutoTest && options.Red) _ = new AutoTestRed(window, studio, options).RunAsync();
        else if (options.AutoTest && options.Control) _ = new AutoTestControl(window, studio, options).RunAsync();
        else if (options.AutoTest) _ = new AutoTest(window, studio, options).RunAsync();
        else if (options.AutoTestReopen) _ = new AutoTestReopen(window, studio, options).RunAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ExitCode != 0) e.ApplicationExitCode = ExitCode;
        AppLog.Info($"Salida (código {e.ApplicationExitCode})");
        AppLog.Close();
        base.OnExit(e);
    }
}
