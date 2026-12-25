using System.Diagnostics;
using System.IO;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Recorrido para el video de promoción (--autotest --demo): la app real hace los pasos del guion con pausas naturales
/// mientras el CI graba la pantalla. El «juego» es un video verde liso (se reemplaza por juego de verdad al componer) y la
/// cámara es un video de muestra. Escribe demo-marcas.json con el segundo en que empieza cada paso (para cortar el video).
/// No mide ni falla por rendimiento: eso lo hacen las otras pruebas.
/// </summary>
public sealed class AutoTestDemo
{
    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly AppOptions _o;
    readonly Stopwatch _clock = new();
    readonly List<object> _marks = new();

    public const string GameName = "Juego", CameraName = "Cámara";

    public AutoTestDemo(MainWindow window, StudioViewModel vm, AppOptions options) { _window = window; _vm = vm; _o = options; }

    void Mark(string step)
    {
        double t = Math.Round(_clock.Elapsed.TotalSeconds, 2);
        _marks.Add(new { paso = step, segundo = t });
        AppLog.Info($"Demo: {step} en {t:0.00} s");
    }

    static Task Wait(double s) => Task.Delay(TimeSpan.FromSeconds(s));

    // Capturas para el README y la página (carpeta «capturas»): la ventana entera o solo un panel.
    async Task Shot(System.Windows.Window w, string file)
    {
        string dir = Path.Combine(_o.OutDir, "capturas");
        Directory.CreateDirectory(dir);
        bool ok = await Screenshot.SaveSettledAsync(w, Path.Combine(dir, file));
        AppLog.Info($"Demo captura {file}: {(ok ? "ok" : "falló")}");
    }

    void ShotPanel(System.Windows.DependencyObject? visual, string file)
    {
        string dir = Path.Combine(_o.OutDir, "capturas");
        Directory.CreateDirectory(dir);
        var hwnd = visual is System.Windows.Media.Visual v && System.Windows.PresentationSource.FromVisual(v) is System.Windows.Interop.HwndSource hs ? hs.Handle : IntPtr.Zero;
        bool ok = Screenshot.SaveScreenRegion(hwnd, Path.Combine(dir, file), 6);
        AppLog.Info($"Demo captura {file}: {(ok ? "ok" : "falló")}");
    }

    public async Task RunAsync()
    {
        int code = 0;
        _ = Task.Delay(TimeSpan.FromMinutes(8)).ContinueWith(_ => { AppLog.Error("Demo: se acabó el tiempo"); Environment.Exit(21); });
        try { await RunCore(); }
        catch (Exception ex) { AppLog.Error("Demo falló", ex); code = 1; }
        Directory.CreateDirectory(_o.OutDir);
        File.WriteAllText(Path.Combine(_o.OutDir, "demo-marcas.json"), JsonSerializer.Serialize(_marks, new JsonSerializerOptions { WriteIndented = true }));
        App.ExitCode = code;
        _window.Close();
        await Task.Delay(30000);
        Environment.Exit(code == 0 ? 22 : code);
    }

    async Task RunCore()
    {
        Directory.CreateDirectory(_o.OutDir);
        // Toda la pantalla del runner (1920×1080): el CI graba el escritorio.
        _window.Left = 0; _window.Top = 0; _window.Width = 1920; _window.Height = 1080;
        // Encima de todo: en la primera prueba una consola del runner tapó la app a mitad del recorrido (y la barra de tareas).
        _window.Topmost = true;
        _window.Activate();

        for (int i = 0; i < 60 && _vm.EngineState == EngineState.Starting; i++) await Task.Delay(500);
        if (_vm.EngineState != EngineState.Ready) throw new InvalidOperationException("el motor no arrancó");

        // La cámara: abajo a la derecha con el borde de Corillo, como la pone la app de fábrica.
        var (cw, ch) = Obs.ObsEngine.Canvas;
        string? camVideo = _o.CameraVideoPath;
        SourceVM? cam = null;
        if (!string.IsNullOrEmpty(camVideo))
        {
            var cfg = new SourceConfig { Kind = SourceKind.Media, Name = CameraName, Muted = true, Settings = { ["local_file"] = Path.GetFullPath(camVideo), ["looping"] = "true" } };
            CameraDefaults.Apply(cfg, cw, ch);
            _vm.AddSource(cfg);
            cam = _vm.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Config.Id == cfg.Id);
            await Wait(2);
            if (cam != null) _vm.SetStyle(cam, SourceStyle.Preset(SourceStyle.PresetCorillo));
        }
        _vm.SelectedSource = null;
        await Wait(4); // que todo se asiente antes de empezar a contar
        _clock.Start();
        _marks.Add(new { paso = "inicio", segundo = 0.0, utc = DateTime.UtcNow.ToString("o") });

        // 1. El estudio (horizontal)
        Mark("estudio");
        await Wait(2);
        await Shot(_window, "01-estudio.png");
        await Wait(3);

        // 2. Ajustes: plataformas y la clave (nunca se ve: va con puntos)
        Mark("ajustes");
        var aj = _window.OpenSettings(modal: false);
        aj.Left = 460; aj.Top = 90;
        await Wait(2);
        foreach (var p in new[] { Platforms.Twitch, Platforms.YouTube, Platforms.Corillo })
        {
            aj.SelectPlatform(p);
            await Wait(1.3);
        }
        await Wait(1.5);
        await Shot(aj, "05-ajustes-plataformas.png");
        aj.ScrollToRemoteControl();
        await Wait(1.5);
        await Shot(aj, "06-ajustes-stream-deck.png");
        // Prueba de conexión
        Mark("conexion");
        var test = aj.OpenConnectionTest(modal: false);
        await Task.WhenAny(test.Finished, Task.Delay(30000));
        Mark("conexion-resultado");
        await Wait(2);
        await Shot(test, "07-prueba-conexion.png");
        await Wait(2);
        test.Close();
        aj.Close(); // sin guardar
        await Wait(1);

        // 3. Cámara con estilo y color (LUT)
        if (cam != null)
        {
            Mark("camara");
            _vm.SelectedSource = cam;
            await Wait(1.5);
            _window.BotonEstilo.IsChecked = true;
            await Wait(1.5);
            ShotPanel(_window.PanelEstilo.Child, "03-panel-estilo.png");
            await Shot(_window, "03b-estudio-estilo.png");
            _window.BotonEstilo.IsChecked = false;
            await Wait(1);
            _window.ColorPanelOpen = true;
            await Wait(2);
            _vm.ApplyLut(cam, BuiltInLut.Prefix + "noche-gamer");
            Mark("lut");
            await Wait(2);
            ShotPanel(_window.ColorPanelControl, "04-panel-color.png");
            await Wait(1);
            _vm.ApplyLut(cam, BuiltInLut.Prefix + "calido");
            await Wait(2.5);
            _vm.RemoveLut(cam); // sin LUT: la cámara se reemplaza después por color (clave magenta)
            _window.ColorPanelOpen = false;
            _vm.SelectedSource = null;
            await Wait(1);
        }

        // 4. Horizontal y vertical a la vez
        Mark("vertical");
        _window.SelectFormat(OutputFormat.Vertical);
        await Wait(3);
        await Shot(_window, "08-solo-vertical.png");
        _window.SelectFormat(OutputFormat.Both);
        await Wait(4);
        await Shot(_window, "02-horizontal-y-vertical.png");
        await Wait(3);

        // 5. Grabar sin transmitir + clip con la tecla
        var s = _vm.Settings;
        s.RecordFolder = Path.Combine(_o.OutDir, "grabaciones");
        s.RecordWhat = Recording.Both;
        s.ClipCanvas = Recording.Vertical;
        s.ClipSeconds = 15;
        _vm.RefreshTextsForTest();
        Mark("grabar");
        await _vm.ToggleRecordAsync();
        await Wait(9);
        Mark("clip");
        if (_vm.ClipsOn) await _vm.SaveClipAsync();
        await Wait(4);

        // 6. Audio: el mezclador y «bajar el audio cuando hablo»
        Mark("audio");
        _window.OpenDuckingPanel(true);
        await Wait(2);
        ShotPanel(_window.DuckingPopup.Child, "09-bajar-audio.png");
        await Wait(2);
        _window.OpenDuckingPanel(false);
        await Wait(1.5);

        // 7. Salir en vivo (canal de pruebas)
        Mark("envivo");
        await _vm.StartLiveAsync();
        for (int i = 0; i < 40 && _vm.LiveState == LiveState.Connecting; i++) await Task.Delay(500);
        Mark("envivo-conectado");
        await Wait(8);
        await Shot(_window, "00-en-vivo.png");
        await Wait(6);
        Mark("fin");
        await _vm.StopLiveAsync();
        if (_vm.RecordButtonOn) await _vm.ToggleRecordAsync();
        await Wait(2);
        Mark("cerrado");
    }
}
