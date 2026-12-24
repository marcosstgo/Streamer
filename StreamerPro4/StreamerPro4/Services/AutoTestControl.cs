using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Prueba sin manos del control local (--autotest --control), para el CI de Windows (docs/stream-deck.md):
/// A) 30 s con el control APAGADO (costo de fábrica; el puerto no debe estar abierto);
/// B) se prende en Ajustes como lo haría una persona y se mide 30 s escuchando sin clientes;
/// C) escribe control.json (puerto y token) para el cliente de prueba de afuera (streamdeck/tools/prueba-control.mjs,
///    que usa el mismo cliente del plugin), espera a que termine sus comandos (grabar, marcadores, clip, escena, mic,
///    volumen, en vivo con confirmación) y mide 30 s con ese cliente conectado;
/// D) marcadores: graba 30 s sin marcar y 30 s marcando cada segundo (medida de CPU y memoria) y revisa el .txt;
/// E) teclas globales: asigna captura y pausa en Ajustes, las aprieta (keybd_event) con la de marcar, y las quita;
/// F) clip con los clips apagados: grabando, Ctrl+Alt+C saca el aviso «Los clips están apagados», «Prender clips» los
///    prende y la misma tecla guarda el clip.
/// Escribe control-autotest.json en --out.
/// </summary>
public sealed class AutoTestControl
{
    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly AppOptions _o;
    readonly Dictionary<string, object?> _result = new();
    readonly List<string> _failures = new();
    public const int MeasureSeconds = 30;

    public AutoTestControl(MainWindow window, StudioViewModel vm, AppOptions options) { _window = window; _vm = vm; _o = options; }

    public async Task RunAsync()
    {
        int code = 1;
        _ = Task.Delay(TimeSpan.FromMinutes(15)).ContinueWith(_ => { AppLog.Error("Autotest del control: se acabó el tiempo"); Environment.Exit(21); });
        try { code = await RunCore(); }
        catch (Exception ex) { AppLog.Error("Autotest del control falló", ex); _failures.Add("excepción: " + ex.Message); }
        _result["ok"] = code == 0 && _failures.Count == 0;
        _result["fallas"] = _failures;
        Directory.CreateDirectory(_o.OutDir);
        File.WriteAllText(Path.Combine(_o.OutDir, "control-autotest.json"), JsonSerializer.Serialize(_result, new JsonSerializerOptions { WriteIndented = true }));
        // El token de la prueba no se queda en los artefactos.
        try { File.Delete(Path.Combine(_o.OutDir, "control.json")); } catch (IOException) { }
        AppLog.Info($"Autotest del control terminado: {(_failures.Count == 0 && code == 0 ? "BIEN" : "FALLÓ: " + string.Join("; ", _failures))}");
        App.ExitCode = _failures.Count == 0 ? code : 1;
        _window.Close();
        await Task.Delay(30000);
        Environment.Exit(App.ExitCode == 0 ? 22 : App.ExitCode);
    }

    async Task<int> RunCore()
    {
        Directory.CreateDirectory(_o.OutDir);
        for (int i = 0; i < 60 && _vm.EngineState == EngineState.Starting; i++) await Task.Delay(500);
        if (_vm.EngineState != EngineState.Ready) { _failures.Add("el motor no arrancó"); return 2; }
        _window.Width = 1600; _window.Height = 900; _window.Left = 0; _window.Top = 0;

        // Dos escenas (el cliente cambia de una a otra), clips horizontales y la carpeta de grabaciones en --out.
        var first = _vm.SelectedScene;
        _vm.AddScene();
        _vm.SelectedScene = first;
        var s = _vm.Settings;
        s.RecordFolder = Path.Combine(_o.OutDir, "grabaciones");
        s.RecordWhat = Recording.Horizontal;
        s.ClipCanvas = Recording.Horizontal;
        s.ClipSeconds = 15;
        _vm.SaveAppSettings();
        _vm.RefreshTextsForTest();
        _result["escenas"] = _vm.Scenes.Select(x => x.Name).ToList();
        _result["mezclador"] = _vm.Mixer.Select(m => new { m.Name, mic = m.IsMic }).ToList();
        int port = s.RemoteControlPort;
        _result["puerto"] = port;
        await Task.Delay(5000); // que se asiente el arranque antes de medir

        // ---- A. Apagado de fábrica: nada escuchando
        _result["apagado_de_fabrica"] = !s.RemoteControl;
        if (s.RemoteControl) _failures.Add("el control local vino prendido de fábrica");
        if (await PortOpen(port)) _failures.Add($"con el control apagado hay algo escuchando en 127.0.0.1:{port}");
        if (_window.Remote?.Running == true) _failures.Add("con el control apagado el servidor existe");
        _result["medida_apagado"] = await MeasureAsync("apagado");

        // ---- B. Prenderlo en Ajustes (como una persona) y medir sin clientes
        var aj = _window.OpenSettings(modal: false);
        await Task.Delay(800);
        aj.SetRemoteControlForTest(true);
        aj.ScrollToRemoteControl();
        await Task.Delay(700);
        await Screenshot.SaveSettledAsync(aj, Path.Combine(_o.OutDir, "sd-01-ajustes.png"));
        aj.SaveForTest();
        for (int i = 0; i < 20 && _window.Remote?.Running != true; i++) await Task.Delay(250);
        var remote = _window.Remote;
        if (remote?.Running != true) { _failures.Add("al guardar Ajustes con la opción prendida no arrancó el control: " + _vm.RemoteControlStatus); return 3; }
        _result["prendido_en"] = remote.Port;
        if (!_vm.Settings.RemoteControl) _failures.Add("Ajustes no guardó la opción");
        if (string.IsNullOrEmpty(_vm.Settings.ProtectedRemoteToken)) _failures.Add("no se guardó el token (cifrado)");
        if (!await PortOpen(remote.Port)) _failures.Add("prendido, el puerto no contesta");
        _result["medida_prendido_sin_clientes"] = await MeasureAsync("prendido sin clientes");

        // ---- C. Cliente de prueba de afuera
        string token = RemoteControl.EnsureToken(_vm);
        File.WriteAllText(Path.Combine(_o.OutDir, "control.json"), JsonSerializer.Serialize(new { puerto = remote.Port, token }));
        AppLog.Info("Autotest del control: control.json listo; esperando al cliente de prueba");
        string done = Path.Combine(_o.OutDir, "cliente-listo.json");
        var wait = Stopwatch.StartNew();
        while (!File.Exists(done) && wait.Elapsed < TimeSpan.FromMinutes(6)) await Task.Delay(500);
        if (!File.Exists(done)) { _failures.Add("el cliente de prueba no terminó en 6 min"); }
        _result["segundos_cliente"] = Math.Round(wait.Elapsed.TotalSeconds, 1);
        await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "sd-02-estudio-despues.png"));
        _result["clientes_conectados_al_medir"] = remote.ClientCount;
        if (remote.ClientCount < 1) _failures.Add("el cliente de prueba no se quedó conectado para medir");
        _result["medida_prendido_con_cliente"] = await MeasureAsync("prendido con un cliente");
        File.WriteAllText(Path.Combine(_o.OutDir, "fin-medida.txt"), "listo");

        // ---- D. Marcadores: lo que cuestan. Grabando 30 s sin marcar y 30 s marcando cada segundo (mucho más de lo
        // que marca una persona); el .txt tiene que tener un renglón por marcador, a ~1 s uno del otro.
        await MarkerCostAsync();

        // ---- E. Teclas globales de verdad: se asignan en Ajustes como una persona y se aprietan con SendInput.
        await HotkeysAsync();

        // ---- F. Clip pedido con los clips apagados: aviso con «Prender clips» (antes no pasaba nada).
        await ClipsOffNoticeAsync();

        _result["comandos_atendidos"] = remote.Server?.CommandsHandled ?? 0;
        _result["conexiones_rechazadas"] = remote.Server?.Rejected ?? 0;
        if ((remote.Server?.Rejected ?? 0) < 3) _failures.Add("el servidor no rechazó las conexiones malas del cliente (token, Origin, Host)");
        _result["grabaciones"] = _vm.LastRecordedFiles.ToList();
        _result["clips"] = _vm.LastClipFiles.ToList();
        if (_vm.LastRecordedFiles.Count == 0) _failures.Add("no quedó ninguna grabación de «grabar.iniciar»");
        if (_vm.LastClipFiles.Count == 0) _failures.Add("no quedó ningún clip de «clip»");
        foreach (var f in _vm.LastRecordedFiles.Concat(_vm.LastClipFiles))
            if (!File.Exists(f) || new FileInfo(f).Length < 100_000) _failures.Add($"archivo vacío o ausente: {Path.GetFileName(f)}");
        _result["errores_registro"] = AppLog.ErrorCount;

        // Apagarlo otra vez en Ajustes: el puerto se cierra.
        var aj2 = _window.OpenSettings(modal: false);
        await Task.Delay(500);
        aj2.SetRemoteControlForTest(false);
        aj2.SaveForTest();
        for (int i = 0; i < 20 && _window.Remote?.Running == true; i++) await Task.Delay(250);
        await Task.Delay(500);
        _result["apagado_al_final"] = _window.Remote?.Running != true && !await PortOpen(remote.Port);
        if (_window.Remote?.Running == true || await PortOpen(remote.Port)) _failures.Add("al apagarlo en Ajustes el puerto siguió abierto");
        return 0;
    }

    async Task MarkerCostAsync()
    {
        if (_vm.RecordButtonOn || _vm.IsLive) { _failures.Add("marcadores: algo seguía grabando o en vivo antes de medir"); return; }
        if (await _vm.MarkAsync() != null) _failures.Add("marcadores: sin grabar ni transmitir hubo algo que marcar");
        await _vm.ToggleRecordAsync();
        if (!_vm.RecordingOn) { _failures.Add("marcadores: no arrancó la grabación para medir"); return; }
        await Task.Delay(3000);
        _result["medida_grabando_sin_marcar"] = await MeasureAsync("grabando sin marcar");
        using var stop = new CancellationTokenSource();
        int made = 0;
        var marking = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await _window.Dispatcher.InvokeAsync(async () => { if (await _vm.MarkAsync() != null) made++; }).Task.Unwrap();
                try { await Task.Delay(1000, stop.Token); } catch (TaskCanceledException) { }
            }
        });
        _result["medida_grabando_marcando"] = await MeasureAsync("grabando y marcando cada segundo");
        stop.Cancel();
        await marking;
        await _vm.ToggleRecordAsync(); // parar: el MP4 se cierra con los capítulos
        string? file = _vm.LastRecordedFiles.LastOrDefault();
        var txt = file == null ? null : MarkerBook.FileFor(file);
        var times = txt != null && File.Exists(txt) ? MarkerBook.ParseFile(File.ReadAllLines(txt)) : new List<TimeSpan>();
        var gaps = times.Zip(times.Skip(1), (a, b) => (b - a).TotalSeconds).ToList();
        _result["marcadores_medida"] = new
        {
            archivo = txt,
            hechos = made,
            renglones = times.Count,
            primero = times.Count > 0 ? MarkerBook.FormatTime(times[0]) : null,
            ultimo = times.Count > 0 ? MarkerBook.FormatTime(times[^1]) : null,
            salto_max_s = gaps.Count > 0 ? gaps.Max() : 0,
        };
        if (made < 20) _failures.Add($"marcadores: solo se hicieron {made} en 30 s");
        if (times.Count != made) _failures.Add($"marcadores: el .txt tiene {times.Count} renglones y se hicieron {made}");
        // Las horas suben de a ~1 s (el renglón es en segundos completos: 0, 1 o 2 entre uno y otro).
        if (gaps.Any(g => g < 0 || g > 3)) _failures.Add($"marcadores: horas fuera de orden o con saltos ({string.Join(",", gaps)})");
        if (times.Count > 0 && times[0] < TimeSpan.FromSeconds(30)) _failures.Add($"marcadores: el primero ({times[0]}) llegó antes de los 30 s grabando sin marcar");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>Aprieta y suelta una combinación (como el teclado: Windows la manda a quien registró la tecla global).</summary>
    static async Task PressAsync(HotkeyCombo c)
    {
        var mods = new List<byte>();
        if ((c.Modifiers & HotkeyCombo.Ctrl) != 0) mods.Add(0x11);
        if ((c.Modifiers & HotkeyCombo.Alt) != 0) mods.Add(0x12);
        if ((c.Modifiers & HotkeyCombo.Shift) != 0) mods.Add(0x10);
        foreach (var m in mods) keybd_event(m, 0, 0, UIntPtr.Zero);
        keybd_event((byte)c.Vk, 0, 0, UIntPtr.Zero);
        await Task.Delay(60);
        keybd_event((byte)c.Vk, 0, 2, UIntPtr.Zero);
        foreach (var m in Enumerable.Reverse(mods)) keybd_event(m, 0, 2, UIntPtr.Zero);
    }

    async Task HotkeysAsync()
    {
        var r = new Dictionary<string, object?>();
        _result["teclas"] = r;
        // Sin asignar (de fábrica) no hay ninguna tecla de las acciones.
        if (_vm.Settings.ActionHotkeys.Count != 0) _failures.Add("teclas: vinieron asignadas de fábrica");
        var aj = _window.OpenSettings(modal: false);
        await Task.Delay(600);
        aj.SetActionKeyForTest(Hotkeys.Actions.Screenshot, "Ctrl+Alt+F9");
        aj.SetActionKeyForTest(Hotkeys.Actions.Pause, "Ctrl+Alt+F10");
        aj.ScrollToRemoteControl();
        await Task.Delay(500);
        await Screenshot.SaveSettledAsync(aj, Path.Combine(_o.OutDir, "sd-03-ajustes-teclas.png"));
        aj.SaveForTest();
        await Task.Delay(800);
        r["guardadas"] = new Dictionary<string, string>(_vm.Settings.ActionHotkeys);
        string folder = _vm.RecordFolderPath;
        int Shots() => Directory.Exists(folder) ? Directory.GetFiles(folder, "Captura *.png").Length : 0;

        // Captura con la tecla
        int before = Shots();
        Hotkeys.TryParse("Ctrl+Alt+F9", out var shot);
        await PressAsync(shot);
        for (int i = 0; i < 30 && Shots() == before; i++) await Task.Delay(200);
        r["captura_con_tecla"] = Shots() > before;
        if (Shots() <= before) _failures.Add("teclas: Ctrl+Alt+F9 (captura) no sacó la captura");

        // Marcar y pausar con las teclas mientras graba
        await _vm.ToggleRecordAsync();
        await Task.Delay(2500);
        int marks = _vm.MarkerCount;
        Hotkeys.TryParse(_vm.Settings.MarkerHotkey, out var mk);
        await PressAsync(mk);
        for (int i = 0; i < 20 && _vm.MarkerCount == marks; i++) await Task.Delay(150);
        r["marcar_con_tecla"] = _vm.MarkerCount > marks;
        if (_vm.MarkerCount <= marks) _failures.Add($"teclas: {_vm.Settings.MarkerHotkey} (marcar) no marcó");
        Hotkeys.TryParse("Ctrl+Alt+F10", out var pause);
        await PressAsync(pause);
        for (int i = 0; i < 20 && !_vm.RecordingPaused; i++) await Task.Delay(150);
        r["pausar_con_tecla"] = _vm.RecordingPaused;
        if (!_vm.RecordingPaused) _failures.Add("teclas: Ctrl+Alt+F10 no pausó la grabación");
        r["pastilla_en_pausa"] = _vm.StatusText;
        if (_vm.RecordingPaused && _vm.StatusText != L.T("s.rec.pausa")) _failures.Add($"teclas: en pausa la pastilla dice «{_vm.StatusText}»");
        await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "sd-04-grabacion-en-pausa.png"));
        await PressAsync(pause);
        for (int i = 0; i < 20 && _vm.RecordingPaused; i++) await Task.Delay(150);
        r["reanudar_con_tecla"] = !_vm.RecordingPaused;
        if (_vm.RecordingPaused) _failures.Add("teclas: Ctrl+Alt+F10 no reanudó");
        await Task.Delay(1500);
        await _vm.ToggleRecordAsync();

        // Quitarlas en Ajustes: se sueltan (la tecla ya no hace nada).
        var aj2 = _window.OpenSettings(modal: false);
        await Task.Delay(500);
        aj2.SetActionKeyForTest(Hotkeys.Actions.Screenshot, "");
        aj2.SetActionKeyForTest(Hotkeys.Actions.Pause, "");
        aj2.SaveForTest();
        await Task.Delay(800);
        before = Shots();
        await PressAsync(shot);
        await Task.Delay(1500);
        r["sin_tecla_no_hace_nada"] = Shots() == before;
        if (Shots() != before) _failures.Add("teclas: después de quitarla, Ctrl+Alt+F9 siguió sacando capturas");
    }

    async Task ClipsOffNoticeAsync()
    {
        var r = new Dictionary<string, object?>();
        _result["clip_con_clips_apagados"] = r;
        if (_vm.RecordButtonOn) { await _vm.ToggleRecordAsync(); await Task.Delay(1000); }
        await _vm.SetClipsEnabledAsync(false);
        await Task.Delay(500);
        if (_vm.ClipsEnabled) { _failures.Add("clips apagados: no se pudieron apagar"); return; }
        // Sin transmitir ni grabar la tecla no se toma (no se le quita a otro programa) y el botón no se ve.
        r["boton_en_reposo"] = _vm.ClipButtonVisible;
        if (_vm.ClipButtonVisible) _failures.Add("clips apagados: «Guardar clip» se ve sin transmitir ni grabar");
        await _vm.ToggleRecordAsync();
        await Task.Delay(2500);
        r["grabando"] = _vm.RecordingOn;
        r["boton_grabando"] = _vm.ClipButtonVisible;
        if (!_vm.RecordingOn) { _failures.Add("clips apagados: GRABAR no arrancó"); return; }
        if (!_vm.ClipButtonVisible) _failures.Add("clips apagados: grabando no se ve «Guardar clip»");
        Hotkeys.TryParse(Recording.HotkeyText, out var key);
        await PressAsync(key);
        for (int i = 0; i < 20 && !_vm.ClipsOffNoticeVisible; i++) await Task.Delay(150);
        r["aviso_con_tecla"] = _vm.ClipsOffNoticeVisible;
        r["aviso_texto"] = _vm.ClipsOffNoticeText;
        if (!_vm.ClipsOffNoticeVisible) _failures.Add($"clips apagados: {Recording.HotkeyText} no sacó el aviso");
        await Screenshot.SaveSettledAsync(_window, Path.Combine(_o.OutDir, "sd-05-aviso-clips-apagados.png"));
        await _vm.TurnOnClipsFromNoticeAsync();
        for (int i = 0; i < 30 && !_vm.ClipsOn; i++) await Task.Delay(200);
        r["prendidos_desde_el_aviso"] = _vm.ClipsOn;
        r["aviso_se_quito"] = !_vm.ClipsOffNoticeVisible;
        if (!_vm.ClipsOn) _failures.Add("clips apagados: «Prender clips» no prendió el búfer");
        if (_vm.ClipsOffNoticeVisible) _failures.Add("clips apagados: el aviso se quedó después de prenderlos");
        await Task.Delay(5000); // que el búfer tenga algo
        int before = _vm.LastClipFiles.Count;
        await PressAsync(key);
        for (int i = 0; i < 60 && _vm.LastClipFiles.Count == before; i++) await Task.Delay(250);
        r["clip_con_tecla_despues"] = _vm.LastClipFiles.Count > before;
        if (_vm.LastClipFiles.Count <= before) _failures.Add($"clips apagados: después de prenderlos, {Recording.HotkeyText} no guardó el clip");
        await _vm.ToggleRecordAsync();
        await Task.Delay(1500);
    }

    static async Task<bool> PortOpen(int port)
    {
        try
        {
            using var c = new TcpClient();
            var t = c.ConnectAsync("127.0.0.1", port);
            return await Task.WhenAny(t, Task.Delay(1500)) == t && c.Connected;
        }
        catch (SocketException) { return false; }
    }

    /// <summary>CPU del proceso (todos los núcleos = 100 %) y memoria, una muestra por segundo.</summary>
    async Task<object> MeasureAsync(string what)
    {
        var p = Process.GetCurrentProcess();
        var cpu = new List<double>();
        var ws = new List<double>();
        var priv = new List<double>();
        p.Refresh();
        var lastCpu = p.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        double lastT = 0;
        for (int i = 0; i < MeasureSeconds; i++)
        {
            await Task.Delay(1000);
            p.Refresh();
            double now = clock.Elapsed.TotalSeconds;
            var c = p.TotalProcessorTime;
            cpu.Add((c - lastCpu).TotalSeconds / Math.Max(0.001, now - lastT) / Environment.ProcessorCount * 100);
            lastCpu = c; lastT = now;
            ws.Add(p.WorkingSet64 / 1048576.0);
            priv.Add(p.PrivateMemorySize64 / 1048576.0);
        }
        var r = new
        {
            segundos = MeasureSeconds,
            cpu_prom = Math.Round(cpu.Average(), 2),
            cpu_max = Math.Round(cpu.Max(), 2),
            memoria_mb_prom = Math.Round(ws.Average(), 1),
            memoria_mb_max = Math.Round(ws.Max(), 1),
            privada_mb_prom = Math.Round(priv.Average(), 1),
            hilos = p.Threads.Count,
            fps = _vm.FpsText,
        };
        AppLog.Info($"Autotest del control: medida «{what}»: {JsonSerializer.Serialize(r)}");
        return r;
    }
}
