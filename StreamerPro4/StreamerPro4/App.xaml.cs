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
        string dataDir = options.DataDir ?? ConfigStore.DefaultDirectory();
        AppLog.Open(options.AutoTest ? options.OutDir : dataDir);
        AppLog.Info($"Streamer Pro 4 arrancando (Windows {Environment.OSVersion.Version}, {Environment.ProcessorCount} núcleos){(options.AutoTest ? " — AUTOTEST" : "")}");

        DispatcherUnhandledException += (_, ev) =>
        {
            AppLog.Error("Error no manejado en la interfaz", ev.Exception);
            ev.Handled = true;
            if (options.AutoTest) Environment.Exit(30);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) => AppLog.Error("Error no manejado", ev.ExceptionObject as Exception);

        if (options.AutoTest) AutoTest.PrepareData(options, dataDir);

        // Idioma: lo que diga ajustes.json (español por defecto).
        var settings = new ConfigStore(dataDir).LoadSettings();
        L.Apply(settings.Language);

        var studio = new StudioViewModel(options);
        var window = new MainWindow(studio);
        MainWindow = window;
        window.Show();

        if (options.AutoTest) _ = new AutoTest(window, studio, options).RunAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ExitCode != 0) e.ApplicationExitCode = ExitCode;
        AppLog.Info($"Salida (código {e.ApplicationExitCode})");
        AppLog.Close();
        base.OnExit(e);
    }
}
