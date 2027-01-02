using System.IO;
using System.Text.Json;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>Nombres de las fuentes de la prueba de mezcla (--audio).</summary>
public static class AutoTestNames
{
    public const string Game = "Juego de prueba", Voice = "Voz de prueba", Noise = "Ruido de prueba", QuietVoice = "Voz baja de prueba";
    public const string Video = "Video de prueba";
    /// <summary>Un video que hace de cámara (el runner no tiene webcam).</summary>
    public const string Camera = "Cámara de prueba";
}

/// <summary>
/// Prueba sin manos para el CI (--autotest): usa la app real de punta a punta.
/// 1) arranca el motor y la interfaz, 2) captura la ventana, 3) sale en vivo con el mismo botón que usa Marcos,
/// 4) transmite N segundos al canal de pruebas, 5) para, 6) abre Ajustes, Créditos y Agregar fuente para capturarlos,
/// 7) escribe autotest.json y sale con 0 solo si hubo bytes, cuadros, 0 perdidos, vista previa y medidores vivos.
/// </summary>
public sealed partial class AutoTest
{
    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly AppOptions _o;
    readonly Dictionary<string, object> _result = new();
    readonly List<string> _failures = new();

    public AutoTest(MainWindow window, StudioViewModel vm, AppOptions options)
    {
        _window = window; _vm = vm; _o = options;
    }

    /// <summary>Datos limpios: ajustes con el canal de pruebas y la clave cifrada con DPAPI (el mismo camino que en la PC).</summary>
    public static void PrepareData(AppOptions o, string dataDir)
    {
        if (AppOptions.VstGuilty == null && Directory.Exists(dataDir)) Directory.Delete(dataDir, true);
        var store = new ConfigStore(dataDir);
        string key = Environment.GetEnvironmentVariable("CORILLO_PRUEBAS_KEY") ?? "";
        AppLog.Redactor.AddSecret(key);
        var s = new AppSettings
        {
            ServerUrl = o.Server,
            Channel = o.StreamName,
            // El runner no tiene GPU: 720p para que WARP + x264 vayan holgados (en la PC el defecto es 1080p).
            Width = 1280, Height = 720, Fps = 30, BitrateKbps = 3000,
            Encoder = "auto",
        };
        if (OperatingSystem.IsWindows() && key.Length > 0) s.ProtectedKey = SecretProtector.Protect(key);
        store.SaveSettings(s);
        AppLog.Info($"Autotest: ajustes en {dataDir} (clave {(key.Length > 0 ? "cifrada con DPAPI" : "vacía")})");
    }

    public async Task RunAsync()
    {
        int code = 1;
        try
        {
            // Vigilante: si algo se cuelga, salir con error igual. La corrida completa del CI ya pasa de 12 minutos.
            _ = Task.Delay(TimeSpan.FromSeconds(_o.Seconds + 900)).ContinueWith(_ =>
            {
                AppLog.Error("Autotest: se acabó el tiempo");
                Environment.Exit(21);
            });
            code = await RunCore();
        }
        catch (Exception ex)
        {
            AppLog.Error("Autotest falló", ex);
            _failures.Add("excepción: " + ex.Message);
            code = 1;
        }
        _result["ok"] = code == 0;
        _result["fallas"] = _failures;
        File.WriteAllText(Path.Combine(_o.OutDir, "autotest.json"), JsonSerializer.Serialize(_result, new JsonSerializerOptions { WriteIndented = true }));
        AppLog.Info($"Autotest terminado: {(code == 0 ? "BIEN" : "FALLÓ: " + string.Join("; ", _failures))}");
        App.ExitCode = code;
        _window.Close(); // cierra ordenado (para todo, suelta libobs) y la app sale con App.ExitCode
        await Task.Delay(30000);
        AppLog.Error("Autotest: la app no cerró sola en 30 s");
        Environment.Exit(code == 0 ? 22 : code);
    }

    /// <summary>
    /// Abrir muchas veces la lista de «Audio del sistema»: no puede crear fuentes (libobs se quedaba apuntando a la que ya
    /// se había borrado y la app se caía rato después, en el hilo del audio).
    /// </summary>
    async Task CheckAudioDeviceList()
    {
        int created = 0, devices = 0, noted = 0, forgotten = 0, onTime = 0;
        void Count(Obs.ObsLogLevel level, string text)
        {
            if (text.Contains("sp4-catalogo")) Interlocked.Increment(ref created);
            if (text.Contains("sp4-quitar") && text.Contains("used for audio monitoring")) Interlocked.Increment(ref noted);
            if (text.Contains("Deduplication logic stopped")) Interlocked.Increment(ref forgotten);
        }
        Obs.ObsEngine.Log += Count;
        try
        {
            for (int i = 0; i < 40; i++) devices = (await Task.Run(() => Obs.ObsCatalog.AudioDevices(_vm.Engine!, i % 4 != 3))).Count;
            // Soltar un «Audio del sistema»: el hilo del audio lo tiene que haber olvidado antes. Una escena lo sujeta para
            // que libobs no lo destruya (ahí también lo olvida, pero tarde). Se espera a que abra el aparato: win-wasapi se
            // tranca (y con él todo lo que está por destruirse) si lo destruyen antes.
            for (int i = 0; i < 5; i++)
            {
                using var holder = Obs.ObsScene.Create(_vm.Engine!, $"sp4-sujeta{i}");
                using var src = Obs.ObsSource.Create(_vm.Engine!, Obs.SourceTypes.AudioOutput, $"sp4-quitar{i}", null, isPrivate: true);
                if (src == null) break;
                using var item = holder.Add(src); // sin soltarlo, la fuente llega viva al apagar y a veces libobs se cae
                await Task.Delay(400);
                int before = Volatile.Read(ref forgotten);
                await Task.Run(src.Dispose); // espera al hilo del audio: al volver ya tiene que estar olvidada
                if (Volatile.Read(ref forgotten) > before) onTime++;
            }
            await Task.Delay(500);
        }
        finally { Obs.ObsEngine.Log -= Count; }
        _result["lista_de_aparatos"] = new { veces = 40, aparatos = devices, fuentes_de_prueba = created, apuntadas = noted, olvidadas_a_tiempo = onTime };
        if (noted > 0 && onTime < 5) _failures.Add($"quitar «Audio del sistema»: OBS solo olvidó {onTime} de 5 antes de soltarlas");
        if (created > 0) _failures.Add($"la lista de aparatos de audio crea fuentes ({created} avisos): OBS se queda con una borrada y la app se cae");
    }

    async Task<int> RunCore()
    {
        Directory.CreateDirectory(_o.OutDir);
        _window.Width = 1600; _window.Height = 900;
        _window.Left = _o.Aside ? -9000 : 0; _window.Top = 0;

        // Mientras el motor arranca, la vista previa se pinta sola (si no, se ve lo que hay detrás de la ventana).
        for (int i = 0; i < 20 && _window.PreviewHwnd == IntPtr.Zero; i++) await Task.Delay(50);
        bool early = !_vm.PreviewCreated && _window.PreviewHwnd != IntPtr.Zero;
        uint waiting = _window.PreviewEraseColor();
        _result["vista_esperando"] = new { antes_de_obs = early, color = waiting.ToString("X6") };
        if (early && waiting != 0x0D0907) _failures.Add($"al abrir, la vista previa no pinta su fondo ({waiting:X6}): se ve lo que hay detrás");

        // 1. Motor listo
        for (int i = 0; i < 60 && _vm.EngineState == EngineState.Starting; i++) await Task.Delay(500);
        _result["motor"] = _vm.EngineState.ToString();
        _result["libobs"] = _vm.Engine?.Version ?? "";
        _result["codificadores"] = _vm.Engine?.EncoderTypes ?? (IReadOnlyList<string>)Array.Empty<string>();
        if (_o.WindowsRuntimeDir != null && _vm.VcRuntimeNotice != null) return await CheckVcRuntimeNotice();
        if (_vm.EngineState != EngineState.Ready) { _failures.Add("el motor no arrancó"); return 2; }
        CheckEncoderDetection();
        var monitors = await Task.Run(() => Obs.ObsCatalog.Monitors(_vm.Engine!));
        _result["monitores"] = monitors.Select(m => m.Label).ToList();
        _result["escenas"] = _vm.Scenes.Select(s => new { s.Name, fuentes = s.Sources.Select(x => $"{x.Config.Kind}:{x.Name}:{x.Obs?.Width}x{x.Obs?.Height}").ToList() }).ToList();
        _result["mezclador"] = _vm.Mixer.Select(m => m.Name).ToList();

        await Task.Delay(4000);
        _result["vista_previa"] = _vm.PreviewCreated;
        if (!_vm.PreviewCreated) _failures.Add("no se creó la vista previa");
        if (_vm.PreviewCreated && _window.PreviewEraseColor() != 0xFFFFFF) _failures.Add("con OBS dibujando, la vista previa borra su fondo (parpadearía al cambiar de tamaño)");
        Shot("01-estudio.png");
        if (_o.FirstRunOnly) { await CheckFirstRun(); return _failures.Count == 0 ? 0 : 4; }
        await CheckAudioDeviceList();

        if (_o.VerticalOnly) { await CheckVerticalOnly(); return _failures.Count == 0 ? 0 : 4; }

        // Sin nivel de blanco, en un monitor HDR la vista previa sale toda negra (PC de Adrián, beta 8).
        float blanco = _vm.Engine!.SdrWhiteLevel();
        _result["blanco_sdr_nits"] = blanco;
        if (blanco < 80) _failures.Add($"nivel de blanco SDR en {blanco:0} nits: con un monitor en HDR la vista previa saldría negra");

        // RTMPS (Kick y Facebook): la salida rtmp_output de este OBS lo tiene que hablar.
        bool rtmps = _vm.Engine!.SupportsProtocol("RTMPS");
        _result["rtmps"] = rtmps;
        AppLog.Info($"Autotest: RTMPS {(rtmps ? "sí" : "NO")} (RTMP {(_vm.Engine.SupportsProtocol("RTMP") ? "sí" : "no")})");
        if (!rtmps) _failures.Add("este OBS no habla RTMPS (Kick y Facebook no funcionarían)");

        // Imagen con transparencia encima del video, y leer el video con la tarjeta (y volver).
        await CheckImage();
        await CheckHwDecode();

        // Una clave por plataforma: Twitch sin clave no sale (no usa la de Corillo) y la de Corillo sigue ahí.
        await CheckPlatformKeys();

        // Música: abre en pausa (nunca toca sola). Se prende «Empezar a tocar al salir en vivo» para probarlo.
        var musicCh = _vm.MusicChannels.FirstOrDefault();
        if (!string.IsNullOrEmpty(_o.MusicDir) && musicCh?.Music != null)
        {
            var mm = musicCh.Music;
            double peak = musicCh.Meter?.PeakLeft ?? -100;
            bool quiet = mm.IsPaused && !mm.IsPlaying && mm.TracksStarted == 0;
            _result["musica_al_abrir"] = new { en_pausa = mm.IsPaused, tocando = mm.IsPlaying, empezadas = mm.TracksStarted, cancion = mm.Title, pico_db = Math.Round(peak, 1), empezar_en_vivo_de_fabrica = musicCh.PlayOnLive };
            AppLog.Info($"Autotest: música al abrir: pausa={mm.IsPaused}, tocando={mm.IsPlaying}, empezadas={mm.TracksStarted}, «{mm.Title}», pico {peak:0.0} dB");
            if (!quiet) _failures.Add("música: al abrir empezó a tocar sola");
            if (peak > -50) _failures.Add($"música: al abrir el medidor marca {peak:0.0} dB");
            if (musicCh.PlayOnLive) _failures.Add("música: «Empezar a tocar al salir en vivo» vino prendido");
            musicCh.PlayOnLive = true;
        }

        // 2. En vivo con el botón de la interfaz
        var start = DateTime.Now;
        await _vm.StartLiveAsync();
        for (int i = 0; i < 40 && _vm.LiveState == LiveState.Connecting; i++) await Task.Delay(500);
        _result["conecto"] = _vm.IsLive;
        if (!_vm.IsLive) { _failures.Add("no llegó a EN VIVO: " + (_vm.Banner ?? "?")); return 3; }
        AppLog.Info($"Autotest: EN VIVO en {(DateTime.Now - start).TotalSeconds:0.0} s");
        _result["segundos_hasta_envivo"] = Math.Round((DateTime.Now - start).TotalSeconds, 1);
        // Corillo por RTMPS: tiene que salir por el 1936 (cifrado), no por el respaldo RTMP.
        _result["servidor_usado"] = _vm.PrimaryServer ?? "";
        _result["respaldo_rtmp"] = _vm.CorilloRtmpFallbacks.ToList();
        AppLog.Info($"Autotest: salió por {_vm.PrimaryServer} (respaldos RTMP: {_vm.CorilloRtmpFallbacks.Count})");
        if (StreamTarget.CorilloRtmpFallback(_o.Server) != null && _vm.CorilloRtmpFallbacks.Count > 0)
            _failures.Add("RTMPS: no conectó por el 1936 y salió por el respaldo RTMP");
        if (musicCh?.Music != null && !string.IsNullOrEmpty(_o.MusicDir))
        {
            await Task.Delay(500);
            _result["musica_al_salir_en_vivo"] = musicCh.Music.IsPlaying;
            if (!musicCh.Music.IsPlaying) _failures.Add("música: con «Empezar a tocar al salir en vivo» no tocó al salir en vivo");
        }

        long meterStart = _vm.Mixer.Sum(m => m.Meter?.Updates ?? 0);
        var liveStart = DateTime.Now;

        // Mezcla en vivo (mientras transmite): filtro de ruido y «bajar el juego cuando hablo».
        if (!string.IsNullOrEmpty(_o.AudioTestDir)) await CheckAudioMix();
        // Escuchar 🎧: se prende y se apaga en libobs y lo que sale al stream no cambia.
        await CheckMonitoring();
        bool shotTaken = false;
        while ((DateTime.Now - liveStart).TotalSeconds < _o.Seconds)
        {
            await Task.Delay(5000);
            AppLog.Info($"Autotest: t={(DateTime.Now - liveStart).TotalSeconds:0}s estado={_vm.LiveState} kbps={_vm.KbpsText} perdidos={_vm.DroppedText} cpu={_vm.CpuText} fps={_vm.FpsText}");
            if (!_vm.IsLive) { _failures.Add("se cayó la transmisión: " + (_vm.Banner ?? "?")); break; }
            if (!shotTaken && (DateTime.Now - liveStart).TotalSeconds >= 15)
            {
                Shot("02-en-vivo.png"); shotTaken = true;
                await CheckHorizontalHasNoVertical("en_vivo");
                await CheckPreviewOff();
                await CheckCamera();
            }
        }
        long meterUpdates = _vm.Mixer.Sum(m => m.Meter?.Updates ?? 0) - meterStart;
        _result["medidores_actualizaciones"] = meterUpdates;
        _result["medidores"] = _vm.Mixer.Select(m => new { m.Name, actualizaciones = m.Meter?.Updates ?? 0, pico_db = Math.Round(m.LeftPeakDb, 1) }).ToList();
        if (meterUpdates <= 0) _failures.Add("los medidores de audio no se movieron");

        // Música: con dos canciones de 5 s, en los segundos en vivo tuvo que pasar sola a la segunda (aviso media_ended).
        if (!string.IsNullOrEmpty(_o.MusicDir)) CheckMusic();

        // 3. Parar con el mismo camino que el botón
        await _vm.StopLiveAsync();
        var t = _vm.LastTotals;
        _result["bytes"] = t?.Bytes ?? 0;
        _result["cuadros"] = t?.Frames ?? 0;
        _result["perdidos"] = t?.Dropped ?? -1;
        _result["segundos"] = Math.Round(t?.Duration.TotalSeconds ?? 0, 1);
        _result["kbps_promedio"] = t == null || t.Duration.TotalSeconds <= 0 ? 0 : Math.Round(t.Bytes * 8 / 1000.0 / t.Duration.TotalSeconds);
        _result["codificador"] = t?.Encoder ?? "";
        CheckAutoEncoderResult(t?.Encoder);
        _result["errores_registro"] = AppLog.ErrorCount;
        if (musicCh?.Music != null && !string.IsNullOrEmpty(_o.MusicDir))
        {
            _result["musica_al_terminar"] = new { tocando = musicCh.Music.IsPlaying, pausa = musicCh.Music.IsPaused };
            if (musicCh.Music.IsPlaying) _failures.Add("música: con «Empezar a tocar al salir en vivo» no se pausó al terminar");
            musicCh.PlayOnLive = false;
        }
        if (t == null || t.Bytes == 0) _failures.Add("0 bytes enviados");
        if (t != null && t.Frames == 0) _failures.Add("0 cuadros");
        if (t != null && t.Dropped != 0) _failures.Add($"{t.Dropped} cuadros perdidos");

        await CheckLogDebounce();

        // La misma cámara en varias escenas: un solo aparato, cada escena con su borde y su color.
        await CheckSharedCamera();
        await CheckCameraAside();

        // Color con LUT (video en S-Log3, píxeles en el lienzo, galería, costo) y capturadoras.
        await CheckColor();

        // Salida vertical (9:16): formatos, plantillas, recorte, los dos en vivo, cortar solo el vertical, solo vertical.
        await CheckVertical();

        // Grabar en esta PC y clips: sin transmitir (sin clave), los dos en vivo grabando, y vertical solo grabado.
        await CheckRecording();

        // Varias plataformas a la vez: la principal y un destino extra al canal de pruebas, un solo codificado.
        await CheckMultiDestination();

        // «Enviar informe»: sin ningún secreto, sin trabar la interfaz, y con mensaje claro si no hay servidor.
        await CheckReport();

        // 4. Capturas de los diálogos
        await Task.Delay(1500);
        Shot("03-estudio-despues.png");
        var settings = _window.OpenSettings(modal: false);
        await Task.Delay(1500);
        Shot(settings, "04-ajustes.png");
        settings.Close();

        var credits = new Windows.CreditsWindow { Owner = _window };
        credits.Show();
        await Task.Delay(1500);
        Shot(credits, "05-creditos.png");
        credits.Close();

        // Ajustes con la lista de plataformas: Twitch (servidor fijo) y Kick (servidor a la vista para pegar).
        var platforms = _window.OpenSettings(modal: false);
        await Task.Delay(800);
        platforms.SelectPlatform(Platforms.Twitch);
        await Task.Delay(700);
        Shot(platforms, "04b-ajustes-twitch.png");
        platforms.SelectPlatform(Platforms.Kick);
        await Task.Delay(700);
        Shot(platforms, "04c-ajustes-kick.png");
        platforms.Close(); // sin guardar

        // Menú «Agregar fuente» (con Imagen).
        _window.OpenSourceMenu();
        await Task.Delay(1000);
        ShotPopup(_window.SourceMenu, "08-agregar-fuente.png");
        _window.SourceMenu.IsOpen = false;

        // Mezclador a 1280×720.
        _window.Width = 1280; _window.Height = 720;
        await Task.Delay(1500);
        Shot("10-estudio-1280x720.png");
        _result["mezclador_1280"] = MixerLayout();
        _window.Width = 1600; _window.Height = 900;
        await Task.Delay(1000);
        _result["mezclador_1600"] = MixerLayout();

        // Monitor de lado: 1080×1920 y 720×1280 (150 %), apilada; y de vuelta a ancha, igualita.
        await CheckAdaptiveLayout();

        var add = _window.AddSourceOfKind(SourceKind.Game, modal: false);
        if (add != null)
        {
            await Task.Delay(3000);
            Shot(add, "06-agregar-juego.png");
            add.Close();
        }
        var addCam = _window.AddSourceOfKind(SourceKind.Camera, modal: false);
        if (addCam != null)
        {
            await Task.Delay(3000);
            Shot(addCam, "06b-agregar-camara.png");
            addCam.Close();
        }

        var music = new Windows.MusicWindow { Owner = _window };
        music.Show();
        await Task.Delay(1500);
        Shot(music, "07-agregar-musica.png");
        music.Close();

        // 5. Escena nueva y quitarla: ejercita crear/soltar escenas en libobs. «Qué baja» no se debe perder al cambiar
        //    de escena ni al guardar (se lee de nuevo escenas.json).
        var video = _vm.Scenes.SelectMany(sc => sc.Sources).FirstOrDefault(x => x.Name == AutoTestNames.Video);
        var vt = video == null ? null : _vm.DuckTargetFor(video.Config.Id);
        if (vt != null) vt.Duck = false;
        _vm.AddScene();
        await Task.Delay(800);
        if (vt != null)
        {
            var again = _vm.DuckTargetFor(video!.Config.Id);
            var saved = _vm.Store.LoadScenes()?.Scenes.SelectMany(sc => sc.Sources).FirstOrDefault(x => x.Id == video.Config.Id);
            _result["que_baja_tras_cambiar_escena"] = new { mismo_interruptor = ReferenceEquals(again, vt), marcado = again?.Duck, guardado = saved?.Duck };
            if (again == null || again.Duck || !ReferenceEquals(again, vt)) _failures.Add("«Qué baja»: el interruptor del video se perdió al cambiar de escena");
            if (saved == null || saved.Duck) _failures.Add("«Qué baja»: no se guardó en escenas.json");
            vt.Duck = true;
        }
        if (_vm.SelectedScene != null && _vm.Scenes.Count > 1) _vm.RemoveScene(_vm.SelectedScene);
        _result["escenas_despues"] = _vm.Scenes.Count;

        // Lista de videos (en una escena aparte, sin transmitir).
        await CheckVideoPlaylist();

        // Lo último: color en la cámara de prueba, para ver que vuelve al reabrir.
        await LeaveColorForReopen();

        return _failures.Count == 0 ? 0 : 10;
    }

    /// <summary>Arrastrar un deslizador (20 pasos seguidos) deja una sola línea en sp4.log, con el valor final.</summary>
    async Task CheckLogDebounce()
    {
        var ch = _vm.Mixer.FirstOrDefault(m => m.IsGlobal);
        if (ch == null) return;
        var lines = new List<string>();
        void On(string l) { lock (lines) lines.Add(l); }
        AppLog.Line += On;
        double start = ch.Fader, release = _vm.DuckingReleaseMs;
        try
        {
            for (int i = 1; i <= 20; i++) { ch.Fader = Math.Clamp(start - i * 0.01, 0, 1); _vm.DuckingReleaseMs = 100 + i * 50; await Task.Delay(20); }
            await Task.Delay(1000);
        }
        finally { AppLog.Line -= On; }
        int vol, duck;
        lock (lines) { vol = lines.Count(l => l.Contains($"Volumen de «{ch.Name}»")); duck = lines.Count(l => l.Contains("Bajar al hablar:")); }
        _result["registro_deslizadores"] = new { pasos = 20, lineas_volumen = vol, lineas_bajar = duck };
        AppLog.Info($"Autotest registro: 20 pasos de deslizador → {vol} línea(s) de volumen, {duck} de bajar al hablar");
        if (vol != 1) _failures.Add($"registro: 20 pasos del volumen dejaron {vol} líneas (esperaba 1)");
        if (duck > 1) _failures.Add($"registro: 20 pasos de «vuelve» dejaron {duck} líneas (esperaba 1)");
        ch.Fader = start; _vm.DuckingReleaseMs = release;
    }

    // ================================================================ claves por plataforma

    /// <summary>
    /// Los ajustes del CI traen la clave como en la beta 3 (una sola, sin plataforma): al leerlos tiene que quedar en
    /// Corillo. Luego Ajustes cambia a Twitch sin escribir clave: SALIR EN VIVO no arranca y dice que falta la de Twitch.
    /// Se vuelve a Corillo (sin escribir nada) y la clave de Corillo sigue ahí.
    /// </summary>
    async Task CheckPlatformKeys()
    {
        var r = new Dictionary<string, object>();
        _result["claves"] = r;
        var original = _vm.Settings;
        r["corillo_tiene_clave"] = original.HasKey(Platforms.Corillo);
        r["twitch_tiene_clave"] = original.HasKey(Platforms.Twitch);
        if (!original.HasKey(Platforms.Corillo)) _failures.Add("claves: la clave vieja no pasó a Corillo");
        if (original.HasKey(Platforms.Twitch)) _failures.Add("claves: Twitch tiene clave sin haberla escrito");

        AppSettings Copy(string platform, string server) => new()
        {
            Platform = platform, ServerUrl = server, Channel = original.Channel, Width = original.Width, Height = original.Height,
            Fps = original.Fps, BitrateKbps = original.BitrateKbps, AudioBitrateKbps = original.AudioBitrateKbps, Encoder = original.Encoder,
            Reconnect = original.Reconnect, ReconnectRetries = original.ReconnectRetries, ReconnectDelaySec = original.ReconnectDelaySec, Language = original.Language,
        };
        string corilloServer = original.ServerUrl;
        _vm.ApplySettings(Copy(Platforms.Twitch, "rtmp://live.twitch.tv/app"), null);
        bool started = await _vm.StartLiveAsync();
        r["twitch_sin_clave_salio"] = started;
        r["twitch_sin_clave_aviso"] = _vm.Banner ?? "";
        AppLog.Info($"Autotest claves: Twitch sin clave → salió={started}, aviso «{_vm.Banner}»");
        if (started) { _failures.Add("claves: salió en vivo a Twitch sin clave de Twitch"); await _vm.StopLiveAsync(); }
        if (_vm.Banner == null || !_vm.Banner.Contains("Twitch")) _failures.Add("claves: no dijo que falta la clave de Twitch");
        var ajustes = _window.OpenSettings(modal: false);
        await Task.Delay(1200);
        Shot(ajustes, "04d-ajustes-twitch-sin-clave.png");
        ajustes.Close();
        _vm.Banner = null;

        _vm.ApplySettings(Copy(Platforms.Corillo, corilloServer), null);
        r["corillo_de_vuelta_tiene_clave"] = _vm.Settings.HasKey(Platforms.Corillo);
        r["ajustes_guardados_corillo"] = _vm.Store.LoadSettings().HasKey(Platforms.Corillo);
        if (!_vm.Settings.HasKey(Platforms.Corillo) || _vm.Settings.ServerUrl != corilloServer) _failures.Add("claves: al volver a Corillo se perdió la clave o el servidor de pruebas");
    }

    // ================================================================ mezcla

    /// <summary>Mediana del nivel (RMS, dB, ya con el volumen del canal) durante unos segundos.</summary>
    static async Task<double> Level(AudioChannelVM ch, double seconds)
    {
        var vals = new List<double>();
        var end = DateTime.Now.AddSeconds(seconds);
        while (DateTime.Now < end) { vals.Add(ch.Meter?.MagnitudeLeft ?? -100); await Task.Delay(50); }
        vals.Sort();
        return vals.Count == 0 ? -100 : Math.Round(vals[vals.Count / 2], 1);
    }

    /// <summary>
    /// Toca la «voz» (4 s de tono a −15 dBFS) y mide el «juego»: antes, durante (de 1 a 3 s) y después.
    /// Devuelve cuánto bajó y en cuánto tiempo volvió a menos de 3 dB de donde estaba.
    /// </summary>
    async Task<Dictionary<string, object>> Burst(AudioChannelVM game, AudioChannelVM voice, string label, AudioChannelVM? other = null)
    {
        var bOther = other == null ? null : Level(other, 1.5);
        double before = await Level(game, 1.5);
        double otherBefore = bOther == null ? 0 : await bOther;
        var t0 = DateTime.Now;
        voice.Obs?.MediaRestart();
        await Task.Delay(1000);
        var dOther = other == null ? null : Level(other, 2.0);
        double during = await Level(game, 2.0);
        double otherDuring = dOther == null ? 0 : await dOther;
        while ((DateTime.Now - t0).TotalSeconds < 4.0) await Task.Delay(20);
        // La voz se acabó: cuánto tarda el juego en volver (a menos de 3 dB de antes), hasta 4 s.
        var tEnd = DateTime.Now;
        double recoverMs = -1;
        while ((DateTime.Now - tEnd).TotalSeconds < 4.0)
        {
            if ((game.Meter?.MagnitudeLeft ?? -100) >= before - 3) { recoverMs = (DateTime.Now - tEnd).TotalMilliseconds; break; }
            await Task.Delay(20);
        }
        await Task.Delay(500);
        double after = await Level(game, 1.0);
        double drop = Math.Round(before - during, 1);
        AppLog.Info($"Autotest mezcla [{label}]: juego antes {before} dB, con voz {during} dB (bajó {drop} dB), después {after} dB, volvió en {recoverMs:0} ms"
            + (other == null ? "" : $"; «{other.Name}» antes {otherBefore} dB, con voz {otherDuring} dB (bajó {Math.Round(otherBefore - otherDuring, 1)} dB)"));
        var r = new Dictionary<string, object> { ["antes_db"] = before, ["con_voz_db"] = during, ["bajo_db"] = drop, ["despues_db"] = after, ["volvio_ms"] = Math.Round(recoverMs) };
        if (other != null) { r["otro"] = other.Name; r["otro_antes_db"] = otherBefore; r["otro_con_voz_db"] = otherDuring; r["otro_bajo_db"] = Math.Round(otherBefore - otherDuring, 1); }
        return r;
    }

    async Task CheckAudioMix()
    {
        var mix = new Dictionary<string, object>();
        _result["mezcla"] = mix;
        AudioChannelVM? Ch(string name) => _vm.Mixer.FirstOrDefault(m => m.IsGlobal && m.Name == name);
        var game = Ch(AutoTestNames.Game);
        var voice = Ch(AutoTestNames.Voice);
        var noise = Ch(AutoTestNames.Noise);
        var mic = _vm.Mixer.FirstOrDefault(m => m.IsMic);
        if (game?.Obs == null || voice?.Obs == null || noise?.Obs == null) { _failures.Add("mezcla: faltan las fuentes de prueba (juego, voz, ruido)"); return; }

        // Niveles de fábrica de fuentes nuevas.
        mix["volumen_microfono_db"] = mic == null ? "sin micrófono" : mic.DbText;
        mix["volumen_escritorio_db"] = _vm.Mixer.FirstOrDefault(m => m.Config.Kind == SourceKind.AudioOutput)?.DbText ?? "-";
        mix["volumen_musica_db"] = _vm.Mixer.FirstOrDefault(m => m.IsMusic)?.DbText ?? "-";
        mix["volumen_video_db"] = game.DbText;

        // 1. Filtro de ruido: apagado de fábrica en el micrófono (nunca se prende solo); prenderlo en vivo lo pone
        //    sin errores en la fuente WASAPI real; y de verdad baja el ruido blanco.
        mix["filtro_ruido_microfono_de_fabrica"] = mic != null && (mic.NoiseSuppression || _vm.HasNoiseFilter(mic.Config.Id));
        if (mic != null && (mic.NoiseSuppression || _vm.HasNoiseFilter(mic.Config.Id))) _failures.Add("mezcla: el filtro de ruido se prendió solo en el micrófono");
        if (mic?.Obs != null)
        {
            int before = Obs.ObsFilter.CountOn(_vm.Engine!, mic.Obs);
            mic.NoiseSuppression = true;
            int on = Obs.ObsFilter.CountOn(_vm.Engine!, mic.Obs);
            mix["filtro_ruido_microfono_prendido"] = _vm.HasNoiseFilter(mic.Config.Id);
            mix["filtros_en_microfono"] = $"{before} -> {on}";
            if (!_vm.HasNoiseFilter(mic.Config.Id) || on != before + 1) _failures.Add("mezcla: el filtro de ruido no se puso en el micrófono");
            mic.NoiseSuppression = false;
        }
        if (!_vm.HasNoiseFilter(noise.Config.Id)) { _failures.Add("mezcla: el filtro de ruido no se puso en la fuente de ruido"); return; }
        await Task.Delay(500);
        double withFilter = await Level(noise, 2.0);
        noise.NoiseSuppression = false; // en vivo
        await Task.Delay(500);
        double without = await Level(noise, 2.0);
        noise.NoiseSuppression = true;
        double noiseCut = Math.Round(without - withFilter, 1);
        // En la máquina de GitHub, a veces el filtro recién prendido todavía no hace efecto en la ventana medida
        // (2 de 17 corridas: quitó 2 y 5.4 dB; lo normal son ~60). Se mide otra vez, con más espera, antes de fallar.
        if (noiseCut < 6)
        {
            mix["ruido_primera_medida_db"] = noiseCut;
            await Task.Delay(1500);
            withFilter = await Level(noise, 2.0);
            noiseCut = Math.Round(without - withFilter, 1);
            AppLog.Info($"Autotest mezcla: la primera medida del filtro de ruido dio {mix["ruido_primera_medida_db"]} dB; otra vez: {noiseCut} dB");
        }
        mix["ruido_sin_filtro_db"] = without;
        mix["ruido_con_filtro_db"] = withFilter;
        mix["ruido_quitado_db"] = noiseCut;
        AppLog.Info($"Autotest mezcla: ruido blanco sin filtro {without} dB, con RNNoise {withFilter} dB (quitó {noiseCut} dB)");
        if (noiseCut < 6) _failures.Add($"mezcla: el filtro de ruido solo quitó {noiseCut} dB");

        // 2. Bajar al hablar: apagado no baja nada (escenas viejas = apagado, sin filtro).
        mix["compresor_antes_de_prender"] = _vm.HasDuckFilter(game.Config.Id);
        var off = await Burst(game, voice, "apagado");
        mix["apagado"] = off;
        if (Math.Abs((double)off["bajo_db"]) > 2) _failures.Add($"mezcla: apagado, el juego bajó {off["bajo_db"]} dB");

        // 3. Prendido en vivo (15 dB, de fábrica): baja más o menos 15 dB y vuelve.
        _vm.DuckingEnabled = true;
        mix["compresor_en_juego"] = _vm.HasDuckFilter(game.Config.Id);
        mix["compresor_en_voz"] = _vm.HasDuckFilter(voice.Config.Id);
        if (!_vm.HasDuckFilter(game.Config.Id)) _failures.Add("mezcla: no se puso el compresor en el juego");
        if (_vm.HasDuckFilter(voice.Config.Id)) _failures.Add("mezcla: se le puso compresor a la voz que dispara");
        mix["umbral_db"] = Math.Round(_vm.Collection.Ducking.ThresholdDb, 1);
        await Task.Delay(500);
        var d15 = await Burst(game, voice, $"prendido {_vm.DuckingReductionDb:0} dB");
        mix["prendido_15"] = d15;
        double drop15 = (double)d15["bajo_db"];
        if (Math.Abs(drop15 - _vm.DuckingReductionDb) > 4) _failures.Add($"mezcla: con {_vm.DuckingReductionDb:0} dB el juego bajó {drop15} dB");
        if ((double)d15["despues_db"] < (double)d15["antes_db"] - 2) _failures.Add("mezcla: el juego no volvió a su nivel");

        // 4. Menos reducción en vivo (8 dB).
        _vm.DuckingReductionDb = 8;
        await Task.Delay(300);
        var d8 = await Burst(game, voice, "prendido 8 dB");
        mix["prendido_8"] = d8;
        double drop8 = (double)d8["bajo_db"];
        if (Math.Abs(drop8 - 8) > 4 || drop8 > drop15 - 3) _failures.Add($"mezcla: con 8 dB el juego bajó {drop8} dB");

        _vm.DuckingReductionDb = 15;
        await Task.Delay(300);

        // 4b. «Qué baja cuando hablas»: el video desmarcado no baja (ni lleva compresor); el juego sí.
        var video = _vm.Mixer.FirstOrDefault(m => m.IsSceneVideo && m.Name == AutoTestNames.Video);
        var vt = video == null ? null : _vm.DuckTargetFor(video.Config.Id);
        if (video == null || vt == null) _failures.Add("mezcla: el video no sale en «Qué baja cuando hablas»");
        else
        {
            mix["que_baja_canales"] = _vm.DuckTargets.Select(t => $"{t.Label}={(t.Duck ? "sí" : "no")}").ToList();
            bool filterBefore = _vm.HasDuckFilter(video.Config.Id);
            vt.Duck = false;
            await Task.Delay(300);
            bool filterOff = _vm.HasDuckFilter(video.Config.Id);
            var sel = await Burst(game, voice, "video desmarcado", video);
            mix["video_desmarcado"] = sel;
            mix["compresor_video_marcado_desmarcado"] = $"{filterBefore} -> {filterOff}";
            double gameDrop = (double)sel["bajo_db"], videoDrop = (double)sel["otro_bajo_db"];
            if (!filterBefore) _failures.Add("mezcla: el video marcado no tenía compresor");
            if (filterOff) _failures.Add("mezcla: al desmarcar el video no se le quitó el compresor");
            if (Math.Abs(gameDrop - 15) > 4) _failures.Add($"mezcla: con el video desmarcado el juego bajó {gameDrop} dB");
            if (Math.Abs(videoDrop) > 2) _failures.Add($"mezcla: el video desmarcado bajó {videoDrop} dB");
            vt.Duck = true;
            await Task.Delay(300);
            var sel2 = await Burst(game, voice, "video marcado otra vez", video);
            mix["video_marcado"] = sel2;
            if (!_vm.HasDuckFilter(video.Config.Id)) _failures.Add("mezcla: al marcar el video otra vez no volvió el compresor");
            if ((double)sel2["otro_bajo_db"] < 8) _failures.Add($"mezcla: el video marcado solo bajó {sel2["otro_bajo_db"]} dB");
        }

        // 4c. Una voz más bajita (−25 dBFS) con la sensibilidad de fábrica baja poco; con «Calibrar» llega a lo escogido.
        var quiet = Ch(AutoTestNames.QuietVoice);
        if (quiet?.Obs == null) _failures.Add("mezcla: falta la voz baja de prueba");
        else await CheckCalibration(mix, game, voice, quiet);

        // 5. Apagar en vivo y dejar los ajustes de fábrica.
        _vm.DuckingReductionDb = 15;
        _vm.DuckingEnabled = false;
        await Task.Delay(300);
        var off2 = await Burst(game, voice, "apagado otra vez");
        mix["apagado_otra_vez"] = off2;
        if (Math.Abs((double)off2["bajo_db"]) > 2) _failures.Add($"mezcla: apagado otra vez, el juego bajó {off2["bajo_db"]} dB");
    }

    async Task CheckCalibration(Dictionary<string, object> mix, AudioChannelVM game, AudioChannelVM voice, AudioChannelVM quiet)
    {
        _vm.DuckingTrigger = quiet;
        _vm.DuckingVoiceDb = DuckingConfig.NominalVoiceDb;
        await Task.Delay(300);
        var low = await Burst(game, quiet, "voz baja, sensibilidad de fábrica");
        mix["voz_baja_sin_calibrar"] = low;
        double lowDrop = (double)low["bajo_db"];
        if (lowDrop > _vm.DuckingReductionDb - 5) _failures.Add($"mezcla: la voz baja sin calibrar bajó {lowDrop} dB (esperaba poco)");

        // «Calibrar» con el panel ⚙ abierto (captura del panel con el medidor y la rayita del umbral).
        _window.OpenDuckingPanel(true);
        await Task.Delay(400);
        var cal = _vm.CalibrateAsync(5);
        await Task.Delay(150);
        quiet.Obs?.MediaRestart();
        double? measured = await cal;
        mix["calibrado_db"] = measured ?? double.NaN;
        mix["sensibilidad_db"] = _vm.DuckingVoiceDb;
        mix["calibrar_texto"] = _vm.CalibrationText;
        mix["umbral_calibrado_db"] = Math.Round(_vm.DuckingThresholdDb, 1);
        AppLog.Info($"Autotest mezcla: calibrar con la voz baja → {measured?.ToString("0.0") ?? "nada"} dB («{_vm.CalibrationText}»), umbral {_vm.DuckingThresholdDb:0.0} dB");
        // Tono de −25 dBFS de pico: el medidor (y el compresor) lo ven en ≈ −28 (con −15 vieron ≈ −18).
        if (measured == null || measured < -31 || measured > -25) _failures.Add($"mezcla: calibrar midió {measured?.ToString("0.0") ?? "nada"} dB (esperaba ≈ −28)");

        // Captura del panel mientras la voz suena (medidor arriba de la rayita, «bajando»).
        quiet.Obs?.MediaRestart();
        await Task.Delay(1500);
        mix["panel_bajando"] = _vm.DuckingActive;
        mix["panel_medidor_db"] = Math.Round(_vm.DuckMeterDb, 1);
        ShotPopup(_window.DuckingPopup.Child, "09-bajar-panel.png");
        if (!_vm.DuckingActive) _failures.Add("mezcla: el panel no marcó «bajando» con la voz sonando");
        await Task.Delay(3500);
        _window.OpenDuckingPanel(false);

        var cald = await Burst(game, quiet, $"voz baja calibrada ({_vm.DuckingVoiceDb:0} dB)");
        mix["voz_baja_calibrada"] = cald;
        double calDrop = (double)cald["bajo_db"];
        if (Math.Abs(calDrop - _vm.DuckingReductionDb) > 2) _failures.Add($"mezcla: calibrada, la voz baja bajó {calDrop} dB (esperaba {_vm.DuckingReductionDb:0} ± 2)");

        // Dejarlo como estaba.
        _vm.DuckingVoiceDb = DuckingConfig.NominalVoiceDb;
        _vm.DuckingTrigger = voice;
        await Task.Delay(300);
    }

    /// <summary>
    /// Agrega un PNG de 1280×720 generado aquí: transparente (pero de color naranja con alfa 0) salvo un cuadro naranja
    /// opaco en el centro. Si la transparencia se respeta, en la vista previa el centro sale naranja y los lados muestran
    /// el video; si se perdiera, todo saldría naranja.
    /// </summary>
    async Task CheckImage()
    {
        var img = new Dictionary<string, object>();
        _result["imagen"] = img;
        try
        {
            string path = Path.Combine(_o.OutDir, "capa-transparente.png");
            int W = 1280, H = 720;
            var px = new byte[W * H * 4];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    int i = (y * W + x) * 4;
                    bool solid = x >= W * 3 / 10 && x < W * 7 / 10 && y >= H * 3 / 10 && y < H * 7 / 10;
                    px[i] = 0; px[i + 1] = 140; px[i + 2] = 255; px[i + 3] = (byte)(solid ? 255 : 0); // BGRA naranja
                }
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(W, H, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, W * 4);
            Screenshot.SavePng(bmp, path);

            _vm.AddSource(MainWindow.FileSource(SourceKind.Image, path));
            await Task.Delay(2500);
            var src = _vm.Sources.FirstOrDefault(x => x.Config.Kind == SourceKind.Image);
            img["fuente"] = src == null ? "no" : $"{src.Obs?.Width}x{src.Obs?.Height}";
            if (src?.Obs == null || src.Obs.Width != W) { _failures.Add("imagen: no se creó o no cargó el PNG"); return; }

            IntPtr main = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
            var shot = Screenshot.Capture(main);
            if (shot == null) { _failures.Add("imagen: no se pudo capturar la ventana"); return; }
            Screenshot.SavePng(shot, Path.Combine(_o.OutDir, "01b-imagen-encima.png"));
            var (px0, py0, pw, ph) = Screenshot.RectIn(_window.PreviewHwnd, main);
            var (lx, ly, lw, lh) = Obs.ObsDisplay.Letterbox(_vm.Settings.Width, _vm.Settings.Height, pw, ph);
            (int R, int G, int B) At(double fx, double fy) => Screenshot.AverageColor(shot, px0 + lx + (int)(lw * fx), py0 + ly + (int)(lh * fy));
            static bool Orange((int R, int G, int B) c) => c.R > 200 && c.G is > 95 and < 185 && c.B < 80;
            var center = At(0.5, 0.5);
            var left = At(0.08, 0.5);
            var right = At(0.92, 0.5);
            var corner = At(0.15, 0.15);
            img["centro_rgb"] = $"{center.R},{center.G},{center.B}";
            img["izquierda_rgb"] = $"{left.R},{left.G},{left.B}";
            img["derecha_rgb"] = $"{right.R},{right.G},{right.B}";
            img["esquina_rgb"] = $"{corner.R},{corner.G},{corner.B}";
            img["vista_previa_px"] = $"{pw}x{ph} (lienzo en {lw}x{lh}+{lx}+{ly})";
            bool ok = Orange(center) && !Orange(left) && !Orange(right) && !Orange(corner);
            img["transparencia_ok"] = ok;
            AppLog.Info($"Autotest imagen: centro {img["centro_rgb"]}, izquierda {img["izquierda_rgb"]}, derecha {img["derecha_rgb"]}, esquina {img["esquina_rgb"]} → {(ok ? "bien" : "MAL")}");
            if (!Orange(center)) _failures.Add($"imagen: el centro no salió naranja ({img["centro_rgb"]})");
            if (Orange(left) || Orange(right) || Orange(corner)) _failures.Add("imagen: la parte transparente tapó el video");
        }
        catch (Exception ex) { _failures.Add("imagen: " + ex.Message); }
    }

    /// <summary>«Leer con la tarjeta» en el video de prueba: prenderlo no lo rompe (el runner no tiene GPU: OBS lee con el CPU).</summary>
    async Task CheckHwDecode()
    {
        var ch = _vm.Mixer.FirstOrDefault(m => m.IsSceneVideo && m.Name == AutoTestNames.Video);
        if (ch?.Obs == null) { _failures.Add("tarjeta: no está el video de prueba"); return; }
        var r = new Dictionary<string, object> { ["de_fabrica"] = ch.HwDecode };
        _result["leer_con_tarjeta"] = r;
        if (ch.HwDecode) _failures.Add("tarjeta: el video de prueba (720p) empezó con la tarjeta");
        ch.HwDecode = true;
        await Task.Delay(3000);
        r["prendido_estado"] = ch.Obs.MediaState.ToString();
        r["prendido_tamano"] = $"{ch.Obs.Width}x{ch.Obs.Height}";
        long m0 = ch.Meter?.Updates ?? 0;
        await Task.Delay(1000);
        r["prendido_audio_medidor"] = (ch.Meter?.Updates ?? 0) - m0;
        bool playing = ch.Obs.MediaState == Obs.MediaState.Playing && ch.Obs.Width == 1280;
        ch.HwDecode = false;
        await Task.Delay(2000);
        r["apagado_estado"] = ch.Obs.MediaState.ToString();
        AppLog.Info($"Autotest tarjeta: prendido {r["prendido_estado"]} {r["prendido_tamano"]}, apagado {r["apagado_estado"]}");
        if (!playing) _failures.Add($"tarjeta: con «leer con la tarjeta» el video quedó {r["prendido_estado"]} {r["prendido_tamano"]}");
        if (ch.Obs.MediaState != Obs.MediaState.Playing) _failures.Add("tarjeta: al apagarlo el video no siguió");
    }

    /// <summary>Apagar la vista previa en vivo: la transmisión sigue; se mide el tiempo de cuadro de libobs con y sin ella.</summary>
    async Task CheckPreviewOff()
    {
        var r = new Dictionary<string, object>();
        _result["vista_previa_apagada"] = r;
        async Task<double> FrameMs()
        {
            var v = new List<double>();
            for (int i = 0; i < 8; i++) { v.Add(await Task.Run(_vm.Engine!.AverageFrameTimeMs)); await Task.Delay(500); }
            v.Sort();
            return Math.Round(v[v.Count / 2], 2);
        }
        var before = await Task.Run(_vm.Engine!.GetRenderStats);
        r["cuadro_ms_prendida"] = await FrameMs();
        _vm.PreviewOn = false;
        await Task.Delay(1500);
        r["dibujando_apagada"] = _vm.PreviewDrawing;
        Shot("02b-vista-previa-apagada.png");
        r["cuadro_ms_apagada"] = await FrameMs();
        bool live = _vm.IsLive;
        _vm.PreviewOn = true;
        await Task.Delay(1000);
        r["dibujando_prendida"] = _vm.PreviewDrawing;
        var after = await Task.Run(_vm.Engine!.GetRenderStats);
        r["en_vivo_con_ella_apagada"] = live;
        r["cuadros_saltados_mientras"] = after.SkippedFrames - before.SkippedFrames;
        AppLog.Info($"Autotest vista previa: tiempo de cuadro prendida {r["cuadro_ms_prendida"]} ms, apagada {r["cuadro_ms_apagada"]} ms; en vivo: {live}");
        if (_vm.PreviewDrawing == false || (bool)r["dibujando_apagada"]) _failures.Add("vista previa: no se apagó o no volvió");
        if (!live) _failures.Add("vista previa: al apagarla se cayó la transmisión");
    }

    /// <summary>Cómo quedaron las tarjetas del mezclador (columnas y ancho).</summary>
    object MixerLayout()
    {
        var sv = (System.Windows.Controls.ScrollViewer)_window.FindName("MezcladorScroll");
        var (cols, w) = Controls.FitWrapPanel.Layout(_vm.Mixer.Count, sv.ViewportWidth, 184, 292, 12);
        bool hscroll = sv.ExtentWidth > sv.ViewportWidth + 1;
        AppLog.Info($"Autotest mezclador {_window.Width}x{_window.Height}: {_vm.Mixer.Count} canales, {cols} columnas de {w:0} px, ancho {sv.ViewportWidth:0}, barra horizontal: {hscroll}");
        if (hscroll) _failures.Add($"mezclador: barra horizontal a {_window.Width}x{_window.Height}");
        if (cols < Math.Min(4, _vm.Mixer.Count) && _window.Width >= 1600) _failures.Add($"mezclador: a 1600 solo caben {cols} canales por fila");
        return new { canales = _vm.Mixer.Count, columnas = cols, ancho_tarjeta = Math.Round(w), ancho = Math.Round(sv.ViewportWidth), alto = Math.Round(sv.ActualHeight) };
    }

    void ShotPopup(System.Windows.DependencyObject? visual, string file)
    {
        var hwnd = visual is System.Windows.Media.Visual v && System.Windows.PresentationSource.FromVisual(v) is System.Windows.Interop.HwndSource hs ? hs.Handle : IntPtr.Zero;
        bool ok = Screenshot.SaveScreenRegion(hwnd, Path.Combine(_o.OutDir, file), 6);
        AppLog.Info($"Captura {file}: {(ok ? "ok" : "falló")}");
    }

    void CheckMusic()
    {
        var ch = _vm.MusicChannels.FirstOrDefault();
        var m = ch?.Music;
        if (m == null) { _failures.Add("no se creó la fuente Música"); return; }
        _result["musica"] = new
        {
            canciones = m.Count,
            empezadas = m.TracksStarted,
            avances_por_fin = m.EndedAdvances,
            tocadas = m.PlayedIndices.OrderBy(i => i).ToList(),
            actual = m.Title,
            medidor = ch!.Meter?.Updates ?? 0,
        };
        AppLog.Info($"Autotest: música {m.Count} canciones, {m.TracksStarted} empezadas, {m.EndedAdvances} avances por media_ended, tocadas [{string.Join(",", m.PlayedIndices.OrderBy(i => i))}]");
        if (m.Count < 2) _failures.Add($"la música encontró {m.Count} canciones (esperaba 2)");
        if (m.EndedAdvances < 1 || !m.PlayedIndices.Contains(1)) _failures.Add("la música no pasó sola a la segunda canción");
        if ((ch.Meter?.Updates ?? 0) <= 0) _failures.Add("el medidor de la música no se movió");

        // Botones del mezclador: siguiente, anterior, pausa y seguir (no deben trancar nada).
        int before = m.TracksStarted;
        m.Next();
        m.Previous();
        m.TogglePause();
        bool paused = m.IsPaused;
        m.TogglePause();
        AppLog.Info($"Autotest: botones de música: {m.TracksStarted - before} cambios, pausa={(paused ? "sí" : "no")}, sigue={(!m.IsPaused ? "sí" : "no")}");
        if (m.TracksStarted - before != 2 || !paused || m.IsPaused) _failures.Add("los botones de la música no respondieron");
    }

    void Shot(string file) => Shot(_window, file);

    void Shot(Window w, string file)
    {
        string path = Path.Combine(_o.OutDir, file);
        bool ok = Screenshot.Save(w, path);
        AppLog.Info($"Captura {file}: {(ok ? "ok" : "falló")}");
    }
}
