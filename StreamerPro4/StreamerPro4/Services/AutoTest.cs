using System.IO;
using System.Text.Json;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>Nombres de las fuentes de la prueba de mezcla (--audio).</summary>
public static class AutoTestNames
{
    public const string Game = "Juego de prueba", Voice = "Voz de prueba", Noise = "Ruido de prueba";
}

/// <summary>
/// Prueba sin manos para el CI (--autotest): usa la app real de punta a punta.
/// 1) arranca el motor y la interfaz, 2) captura la ventana, 3) sale en vivo con el mismo botón que usa Marcos,
/// 4) transmite N segundos al canal de pruebas, 5) para, 6) abre Ajustes, Créditos y Agregar fuente para capturarlos,
/// 7) escribe autotest.json y sale con 0 solo si hubo bytes, cuadros, 0 perdidos, vista previa y medidores vivos.
/// </summary>
public sealed class AutoTest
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
        if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true);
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
            // Vigilante: si algo se cuelga, salir con error igual.
            _ = Task.Delay(TimeSpan.FromSeconds(_o.Seconds + 180)).ContinueWith(_ =>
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

    async Task<int> RunCore()
    {
        Directory.CreateDirectory(_o.OutDir);
        _window.Width = 1600; _window.Height = 900;
        _window.Left = 0; _window.Top = 0;

        // 1. Motor listo
        for (int i = 0; i < 60 && _vm.EngineState == EngineState.Starting; i++) await Task.Delay(500);
        _result["motor"] = _vm.EngineState.ToString();
        _result["libobs"] = _vm.Engine?.Version ?? "";
        _result["codificadores"] = _vm.Engine?.EncoderTypes ?? (IReadOnlyList<string>)Array.Empty<string>();
        if (_vm.EngineState != EngineState.Ready) { _failures.Add("el motor no arrancó"); return 2; }
        var monitors = await Task.Run(() => Obs.ObsCatalog.Monitors(_vm.Engine!));
        _result["monitores"] = monitors.Select(m => m.Label).ToList();
        _result["escenas"] = _vm.Scenes.Select(s => new { s.Name, fuentes = s.Sources.Select(x => $"{x.Config.Kind}:{x.Name}:{x.Obs?.Width}x{x.Obs?.Height}").ToList() }).ToList();
        _result["mezclador"] = _vm.Mixer.Select(m => m.Name).ToList();

        await Task.Delay(4000);
        _result["vista_previa"] = _vm.PreviewCreated;
        if (!_vm.PreviewCreated) _failures.Add("no se creó la vista previa");
        Shot("01-estudio.png");

        // 2. En vivo con el botón de la interfaz
        var start = DateTime.Now;
        await _vm.StartLiveAsync();
        for (int i = 0; i < 40 && _vm.LiveState == LiveState.Connecting; i++) await Task.Delay(500);
        _result["conecto"] = _vm.IsLive;
        if (!_vm.IsLive) { _failures.Add("no llegó a EN VIVO: " + (_vm.Banner ?? "?")); return 3; }
        AppLog.Info($"Autotest: EN VIVO en {(DateTime.Now - start).TotalSeconds:0.0} s");
        _result["segundos_hasta_envivo"] = Math.Round((DateTime.Now - start).TotalSeconds, 1);

        long meterStart = _vm.Mixer.Sum(m => m.Meter?.Updates ?? 0);
        var liveStart = DateTime.Now;

        // Mezcla en vivo (mientras transmite): filtro de ruido y «bajar el juego cuando hablo».
        if (!string.IsNullOrEmpty(_o.AudioTestDir)) await CheckAudioMix();
        bool shotTaken = false;
        while ((DateTime.Now - liveStart).TotalSeconds < _o.Seconds)
        {
            await Task.Delay(5000);
            AppLog.Info($"Autotest: t={(DateTime.Now - liveStart).TotalSeconds:0}s estado={_vm.LiveState} kbps={_vm.KbpsText} perdidos={_vm.DroppedText} cpu={_vm.CpuText} fps={_vm.FpsText}");
            if (!_vm.IsLive) { _failures.Add("se cayó la transmisión: " + (_vm.Banner ?? "?")); break; }
            if (!shotTaken && (DateTime.Now - liveStart).TotalSeconds >= 15) { Shot("02-en-vivo.png"); shotTaken = true; }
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
        _result["errores_registro"] = AppLog.ErrorCount;
        if (t == null || t.Bytes == 0) _failures.Add("0 bytes enviados");
        if (t != null && t.Frames == 0) _failures.Add("0 cuadros");
        if (t != null && t.Dropped != 0) _failures.Add($"{t.Dropped} cuadros perdidos");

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

        var add = _window.AddSourceOfKind(SourceKind.Game, modal: false);
        if (add != null)
        {
            await Task.Delay(3000);
            Shot(add, "06-agregar-juego.png");
            add.Close();
        }

        var music = new Windows.MusicWindow { Owner = _window };
        music.Show();
        await Task.Delay(1500);
        Shot(music, "07-agregar-musica.png");
        music.Close();

        // 5. Escena nueva y quitarla: ejercita crear/soltar escenas en libobs.
        _vm.AddScene();
        await Task.Delay(800);
        if (_vm.SelectedScene != null && _vm.Scenes.Count > 1) _vm.RemoveScene(_vm.SelectedScene);
        _result["escenas_despues"] = _vm.Scenes.Count;

        return _failures.Count == 0 ? 0 : 10;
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
    async Task<Dictionary<string, object>> Burst(AudioChannelVM game, AudioChannelVM voice, string label)
    {
        double before = await Level(game, 1.5);
        var t0 = DateTime.Now;
        voice.Obs?.MediaRestart();
        await Task.Delay(1000);
        double during = await Level(game, 2.0);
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
        AppLog.Info($"Autotest mezcla [{label}]: juego antes {before} dB, con voz {during} dB (bajó {drop} dB), después {after} dB, volvió en {recoverMs:0} ms");
        return new() { ["antes_db"] = before, ["con_voz_db"] = during, ["bajo_db"] = drop, ["despues_db"] = after, ["volvio_ms"] = Math.Round(recoverMs) };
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

        // 5. Apagar en vivo y dejar los ajustes de fábrica.
        _vm.DuckingReductionDb = 15;
        _vm.DuckingEnabled = false;
        await Task.Delay(300);
        var off2 = await Burst(game, voice, "apagado otra vez");
        mix["apagado_otra_vez"] = off2;
        if (Math.Abs((double)off2["bajo_db"]) > 2) _failures.Add($"mezcla: apagado otra vez, el juego bajó {off2["bajo_db"]} dB");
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
