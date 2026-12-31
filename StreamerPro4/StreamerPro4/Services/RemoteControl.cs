using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Control local para Stream Deck y otras botoneras (docs/stream-deck.md). Apagado de fábrica: sin la opción en Ajustes
/// no existe el servidor, no se abre ningún puerto y no se mira nada (costo cero). Prendido escucha solo en 127.0.0.1 y
/// pide el token. Cada comando corre en el hilo de la interfaz y usa lo mismo que los botones de la app (no hay una
/// segunda lógica de transmisión, grabación ni clips).
/// </summary>
public sealed class RemoteControl : IControlHandler, IAsyncDisposable
{
    readonly MainWindow _window;
    readonly StudioViewModel _vm;
    readonly ConfirmGate _confirm = new();
    // Estado a los clientes: solo mientras hay alguno conectado, y solo se manda si cambió (ControlServer.Publish).
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    ControlServer? _server;
    int _port;
    string? _token;
    bool _liveRequest;
    bool _applying;

    public RemoteControl(MainWindow window, StudioViewModel vm)
    {
        _window = window; _vm = vm;
        _timer.Tick += (_, _) => PublishNow();
    }

    public string AppVersion => Updater.CurrentVersion;
    public bool Running => _server != null;
    public int Port => _server?.Port ?? 0;
    public int ClientCount => _server?.ClientCount ?? 0;
    /// <summary>Para el autotest: el servidor (conexiones rechazadas, comandos atendidos).</summary>
    public ControlServer? Server => _server;

    /// <summary>El token guardado (descifrado). Si la opción está prendida y no hay uno, se genera y se guarda.</summary>
    public static string EnsureToken(StudioViewModel vm)
    {
        string t = SecretProtector.Unprotect(vm.Settings.ProtectedRemoteToken);
        if (ControlAuth.IsUsableToken(t)) return t;
        t = ControlAuth.NewToken();
        vm.Settings.ProtectedRemoteToken = SecretProtector.Protect(t);
        vm.SaveAppSettings();
        AppLog.Info("Control local: token nuevo generado");
        return t;
    }

    /// <summary>Pone el servidor como dicen los Ajustes: lo prende, lo apaga o lo reinicia si cambió el puerto o el token.</summary>
    public async Task ApplyAsync()
    {
        if (_applying) return;
        _applying = true;
        try
        {
            var s = _vm.Settings;
            string? token = s.RemoteControl ? EnsureToken(_vm) : null;
            if (_server != null && (token == null || _port != s.RemoteControlPort || _token != token)) await StopAsync();
            if (token != null && _server == null) Start(s.RemoteControlPort, token);
            if (token == null) _vm.RemoteControlStatus = L.T("s.aj.sd.apagado");
        }
        finally { _applying = false; }
    }

    void Start(int port, string token)
    {
        var server = new ControlServer(port, token, this, AppLog.Info);
        server.ClientsChanged += n => _window.Dispatcher.BeginInvoke(() => OnClientsChanged(n));
        try { server.Start(); }
        catch (SocketException ex)
        {
            AppLog.Warn($"Control local: no se pudo abrir 127.0.0.1:{port} ({ex.SocketErrorCode})");
            _vm.RemoteControlStatus = L.F("s.aj.sd.ocupado", port);
            _vm.AddActivity(_vm.RemoteControlStatus, "warn");
            _ = server.DisposeAsync().AsTask();
            return;
        }
        _server = server; _port = port; _token = token;
        _vm.RemoteControlStatus = L.F("s.aj.sd.escuchando", port, 0);
        _vm.AddActivity(L.F("s.act.sd.prendido", port), "info");
    }

    async Task StopAsync()
    {
        var s = _server;
        if (s == null) return;
        _server = null; _token = null;
        _timer.Stop();
        _confirm.Reset();
        await s.DisposeAsync();
    }

    void OnClientsChanged(int n)
    {
        if (_server == null) return;
        _vm.RemoteControlStatus = L.F("s.aj.sd.escuchando", _server.Port, n);
        if (n > 0) { if (!_timer.IsEnabled) _timer.Start(); PublishNow(); }
        else _timer.Stop();
    }

    void PublishNow()
    {
        if (_server is not { ClientCount: > 0 } s) return;
        s.Publish(ControlProtocol.StateJson(BuildState()));
    }

    ControlState BuildState()
    {
        string live = _vm.LiveState switch
        {
            LiveState.Connecting => LiveStates.Connecting,
            LiveState.Live => LiveStates.Live,
            LiveState.Reconnecting => LiveStates.Reconnecting,
            LiveState.Stopping => LiveStates.Stopping,
            _ => LiveStates.Idle,
        };
        var n = _vm.LiveNumbers;
        return new ControlState(
            _vm.EngineState == EngineState.Ready, live, _vm.RecordingOn, _vm.RecordButtonOn, _vm.ClipsOn, _vm.LastClipFiles.Count,
            _vm.SelectedScene?.Name, _vm.Scenes.Select(s => s.Name).ToList(),
            _vm.Mixer.Select(c => new ControlChannel(c.Config.Id, c.Name, ControlProtocol.FaderToDb(c.Fader), c.Muted, c.IsMic)).ToList(),
            n.Kbps, n.Dropped, n.DroppedPct, _vm.MarkerCount, _vm.LastMarker)
        {
            Paused = _vm.RecordingPaused,
            CanPause = _vm.CanPauseRecording,
            ClipsEnabled = _vm.ClipsEnabled,
            Sources = _vm.ControlSources(),
            Luts = _vm.ControlLuts(),
            Destinations = _vm.ControlDestinations(),
            AdShowing = _vm.AdShowing,
            AdId = _vm.AdShowingId,
            Ads = _vm.Settings.Ads.Items.Select(a => new ControlAd(a.Id, a.Label, a.Style)).ToList(),
        };
    }

    // ================================================================ comandos

    public async Task<ControlReply> HandleAsync(ControlRequest request, CancellationToken ct)
    {
        var reply = await _window.Dispatcher.InvokeAsync(() => HandleOnUiAsync(request)).Task.Unwrap();
        await _window.Dispatcher.InvokeAsync(PublishNow);
        return reply;
    }

    async Task<ControlReply> HandleOnUiAsync(ControlRequest r)
    {
        var id = r.Id;
        AppLog.Info($"Control local: {r.Command}");
        if (r.Command == ControlProtocol.Commands.State)
            return ControlReply.Success(id, new JsonObject { ["estado"] = JsonNode.Parse(ControlProtocol.StateJson(BuildState())) });
        if (_vm.EngineState != EngineState.Ready) return ControlReply.Fail(id, ControlProtocol.Errors.NotReady, L.T("s.estado.arrancando"));

        switch (r.Command)
        {
            case ControlProtocol.Commands.LiveStart: return await StartLiveAsync(id);
            case ControlProtocol.Commands.LiveStop: return await StopLiveAsync(id, r.GetString("confirmacion"));
            case ControlProtocol.Commands.RecordStart: return await RecordAsync(id, true);
            case ControlProtocol.Commands.RecordStop: return await RecordAsync(id, false);
            case ControlProtocol.Commands.RecordToggle: return await RecordAsync(id, !_vm.RecordButtonOn);
            case ControlProtocol.Commands.Clip:
                // Sin búfer: la app avisa (con los clips apagados, el aviso con «Prender clips») y el botón muestra su alerta.
                if (!_vm.ClipsOn) return ControlReply.Fail(id, ControlProtocol.Errors.ClipsOff, _vm.ClipAskedWithoutBuffer());
                return await _vm.SaveClipAsync() ? ControlReply.Success(id) : ControlReply.Fail(id, ControlProtocol.Errors.Failed, L.T("s.rec.clip.nohay"));
            case ControlProtocol.Commands.Scene: return Scene(id, r.GetString("escena")!);
            case ControlProtocol.Commands.MicMute: return Mute(id, r.GetString("canal"), _ => true);
            case ControlProtocol.Commands.MicUnmute: return Mute(id, r.GetString("canal"), _ => false);
            case ControlProtocol.Commands.MicToggle: return Mute(id, r.GetString("canal"), ch => !ch.Muted);
            case ControlProtocol.Commands.Volume: return Volume(id, r.GetString("canal")!, r.GetDouble("paso_db")!.Value);
            case ControlProtocol.Commands.Marker: return await MarkAsync(id);
            case ControlProtocol.Commands.PauseOn: return await PauseAsync(id, true);
            case ControlProtocol.Commands.PauseOff: return await PauseAsync(id, false);
            case ControlProtocol.Commands.PauseToggle: return await PauseAsync(id, !_vm.RecordingPaused);
            case ControlProtocol.Commands.ClipsOn: return await ClipsAsync(id, true);
            case ControlProtocol.Commands.ClipsOff: return await ClipsAsync(id, false);
            case ControlProtocol.Commands.ClipsToggle: return await ClipsAsync(id, !_vm.ClipsEnabled);
            case ControlProtocol.Commands.ReplayOn: return await ReplayAsync(id, true);
            case ControlProtocol.Commands.ReplayOff: return await ReplayAsync(id, false);
            case ControlProtocol.Commands.ReplayToggle: return await ReplayAsync(id, !_vm.ClipsOn);
            case ControlProtocol.Commands.DestinationOn: return Destination(id, r, _ => true);
            case ControlProtocol.Commands.DestinationOff: return Destination(id, r, _ => false);
            case ControlProtocol.Commands.DestinationToggle: return Destination(id, r, d => !d.On);
            case ControlProtocol.Commands.SourceShow: return Source(id, r, _ => true);
            case ControlProtocol.Commands.SourceHide: return Source(id, r, _ => false);
            case ControlProtocol.Commands.SourceToggle: return Source(id, r, s => !s.Visible);
            case ControlProtocol.Commands.Screenshot: return await ScreenshotAsync(id);
            case ControlProtocol.Commands.Lut: return Lut(id, r);
            case ControlProtocol.Commands.AdShow: return Ad(id, r, _vm.ShowSavedAd);
            case ControlProtocol.Commands.AdHide: _vm.HideAd(); return ControlReply.Success(id);
            case ControlProtocol.Commands.AdToggle: return Ad(id, r, _vm.ToggleAd);
        }
        return ControlReply.Fail(id, ControlProtocol.Errors.Unknown, r.Command);
    }

    /// <summary>
    /// SALIR EN VIVO: el mismo camino que el botón (MainWindow.StartLiveCheckedAsync): la sugerencia de la prueba de
    /// conexión (si toca, se abre en SP4 y no se sale) y todas las revisiones de StudioViewModel.StartLiveAsync.
    /// </summary>
    async Task<ControlReply> StartLiveAsync(JsonNode? id)
    {
        if (_vm.IsLive) return ControlReply.Success(id, new JsonObject { ["ya"] = true });
        if (_vm.LiveState != LiveState.Idle || _liveRequest) return ControlReply.Fail(id, ControlProtocol.Errors.Busy, _vm.StatusText);
        _liveRequest = true;
        try
        {
            bool? ok = await _window.StartLiveCheckedAsync(fromRemote: true);
            if (ok == null) return ControlReply.Fail(id, ControlProtocol.Errors.Failed, L.T("s.sd.vivo.prueba"));
            if (ok == false) return ControlReply.Fail(id, ControlProtocol.Errors.Failed, _vm.Banner ?? L.T("s.sd.vivo.nosalio"));
            _vm.AddActivity(L.T("s.act.sd.vivo"), "info");
            return ControlReply.Success(id);
        }
        finally { _liveRequest = false; }
    }

    /// <summary>
    /// TERMINAR: el botón de la app pregunta «¿Terminar la transmisión?»; desde la botonera esa pregunta es una segunda
    /// pulsación en 5 s con el código que da SP4 (<see cref="ConfirmGate"/>). Sin el código, nunca termina.
    /// </summary>
    async Task<ControlReply> StopLiveAsync(JsonNode? id, string? code)
    {
        if (_vm.LiveState == LiveState.Idle) return ControlReply.Success(id, new JsonObject { ["ya"] = true });
        if (_vm.LiveState == LiveState.Stopping) return ControlReply.Fail(id, ControlProtocol.Errors.Busy, _vm.StatusText);
        if (!_confirm.TryConsume(code, DateTime.UtcNow, _vm.LiveSession))
        {
            string c = _confirm.Issue(DateTime.UtcNow, _vm.LiveSession);
            return ControlReply.Fail(id, ControlProtocol.Errors.Confirm, L.T("s.confirmar.terminar"),
                new JsonObject { ["confirmacion"] = c, ["segundos"] = (int)ConfirmGate.Window.TotalSeconds });
        }
        AppLog.Info("Control local: TERMINAR confirmado con la segunda pulsación");
        await _vm.StopLiveAsync();
        _vm.AddActivity(L.T("s.act.sd.terminar"), "info");
        return ControlReply.Success(id);
    }

    async Task<ControlReply> RecordAsync(JsonNode? id, bool on)
    {
        if (_vm.RecordButtonOn == on) return ControlReply.Success(id, new JsonObject { ["ya"] = true });
        await _vm.ToggleRecordAsync(); // lo mismo que el botón GRABAR
        if (_vm.RecordButtonOn != on) return ControlReply.Fail(id, ControlProtocol.Errors.Failed, _vm.Banner ?? L.T("s.sd.grabar.nosalio"));
        return ControlReply.Success(id);
    }

    /// <summary>«Marcador»: lo mismo que la tecla de marcar. Sin estar en vivo ni grabando: nada_que_marcar.</summary>
    async Task<ControlReply> MarkAsync(JsonNode? id)
    {
        var m = await _vm.MarkAsync();
        if (m == null) return ControlReply.Fail(id, ControlProtocol.Errors.NothingToMark, L.T("s.mk.nada"));
        var files = new JsonArray();
        foreach (var e in m.Entries)
            files.Add(new JsonObject
            {
                ["tipo"] = e.Kind switch { MarkerTargetKind.Stream => "transmision", MarkerTargetKind.Vertical => "vertical", _ => "horizontal" },
                ["archivo"] = e.File,
                ["hora"] = MarkerBook.FormatTime(e.At),
                ["segundos"] = Math.Round(e.At.TotalSeconds, 2),
            });
        return ControlReply.Success(id, new JsonObject
        {
            ["marcador"] = m.Number,
            ["hora"] = MarkerBook.FormatTime(m.Primary),
            ["segundos"] = Math.Round(m.Primary.TotalSeconds, 2),
            ["archivos"] = files,
        });
    }

    async Task<ControlReply> PauseAsync(JsonNode? id, bool pause)
    {
        if (_vm.RecordingOn && _vm.RecordingPaused == pause) return ControlReply.Success(id, new JsonObject { ["ya"] = true, ["pausado"] = pause });
        if (await _vm.SetRecordingPausedAsync(pause) is { } err) return ControlReply.Fail(id, err.Error, err.Message);
        return ControlReply.Success(id, new JsonObject { ["pausado"] = _vm.RecordingPaused });
    }

    async Task<ControlReply> ClipsAsync(JsonNode? id, bool on)
    {
        if (_vm.ClipsEnabled == on) return ControlReply.Success(id, new JsonObject { ["ya"] = true, ["clips_prendidos"] = on });
        if (!await _vm.SetClipsEnabledAsync(on)) return ControlReply.Fail(id, ControlProtocol.Errors.Busy, L.T("s.ac.clips.ocupado"));
        return ControlReply.Success(id, new JsonObject { ["clips_prendidos"] = _vm.ClipsEnabled, ["clips"] = _vm.ClipsOn });
    }

    /// <summary>REPLAY: lo mismo que el botón. Apagarlo sin que corra apaga el ajuste (tampoco habrá clips en el próximo directo).</summary>
    async Task<ControlReply> ReplayAsync(JsonNode? id, bool on)
    {
        if (_vm.ClipsOn == on && (on || !_vm.ClipsEnabled)) return ControlReply.Success(id, new JsonObject { ["ya"] = true, ["clips"] = on });
        if (!on) { if (!await _vm.SetClipsEnabledAsync(false)) return ControlReply.Fail(id, ControlProtocol.Errors.Busy, L.T("s.ac.clips.ocupado")); }
        else await _vm.ToggleReplayAsync();
        if (_vm.ClipsOn != on) return ControlReply.Fail(id, ControlProtocol.Errors.Failed, _vm.Banner ?? L.T("s.ac.clips.ocupado"));
        return ControlReply.Success(id, new JsonObject { ["clips"] = _vm.ClipsOn });
    }

    /// <summary>El switch de un destino (tarjeta de Transmisión). En vivo no se toca, igual que en la app.</summary>
    ControlReply Destination(JsonNode? id, ControlRequest r, Func<ControlDestination, bool> want)
    {
        string name = r.GetString("destino")!.Trim();
        var all = _vm.ControlDestinations();
        var d = all.FirstOrDefault(x => string.Equals(x.Id, name, StringComparison.OrdinalIgnoreCase))
             ?? all.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase));
        if (d == null) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, L.F("s.sd.destino.nohay", name));
        if (!_vm.CanSwitchDestinations) return ControlReply.Fail(id, ControlProtocol.Errors.Busy, L.T("s.sd.destino.envivo"));
        bool on = want(d);
        if (d.Id == ControlDestination.Vertical) _vm.VerticalOn = on; else _vm.SetDestinationOn(d.Id, on);
        return ControlReply.Success(id, new JsonObject { ["destino"] = d.Id, ["nombre"] = d.Name, ["prendido"] = on });
    }

    ControlReply Source(JsonNode? id, ControlRequest r, Func<SourceVM, bool> visible)
    {
        string name = r.GetString("fuente")!;
        var s = _vm.FindSourceFor(name, r.GetString("escena"));
        if (s == null) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, L.F("s.sd.fuente.nohay", name));
        _vm.SetSourceVisible(s, visible(s)); // lo mismo que el ojo de la lista de fuentes
        return ControlReply.Success(id, new JsonObject { ["fuente"] = s.Config.Id, ["nombre"] = s.Config.Name, ["visible"] = s.Visible });
    }

    async Task<ControlReply> ScreenshotAsync(JsonNode? id)
    {
        var shots = await _vm.SaveScreenshotsAsync();
        if (shots.Count == 0) return ControlReply.Fail(id, ControlProtocol.Errors.Failed, L.T("s.ac.captura.no"));
        var files = new JsonArray();
        foreach (var (canvas, file, w, h, ms) in shots)
            files.Add(new JsonObject { ["lienzo"] = canvas, ["archivo"] = file, ["ancho"] = w, ["alto"] = h, ["ms"] = ms });
        return ControlReply.Success(id, new JsonObject { ["archivos"] = files });
    }

    ControlReply Ad(JsonNode? id, ControlRequest r, Func<string?, string?, string?> act)
    {
        string? which = r.GetString("anuncio");
        if (string.IsNullOrWhiteSpace(which)) which = null;
        if (which != null && _vm.Settings.Ads.Find(which) == null) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, "Ese anuncio ya no está guardado.");
        return act(which, r.GetString("estilo")) is { } why ? ControlReply.Fail(id, ControlProtocol.Errors.Failed, why) : ControlReply.Success(id);
    }

    ControlReply Lut(JsonNode? id, ControlRequest r)
    {
        string name = r.GetString("fuente")!, lut = r.GetString("lut")!.Trim();
        var s = _vm.FindSourceFor(name, r.GetString("escena"));
        if (s == null) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, L.F("s.sd.fuente.nohay", name));
        if (!StudioViewModel.CanHaveLut(s)) return ControlReply.Fail(id, ControlProtocol.Errors.Param, L.F("s.sd.lut.sinimagen", s.Config.Name));
        // Solo los LUT que ofrece SP4 (incluidos y favoritos): la botonera no puede hacer que libobs abra cualquier archivo.
        if (lut.Length > 0 && _vm.ControlLuts().All(l => l.Id != lut)) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, L.F("s.sd.lut.nohay", lut));
        _vm.SetSourceLut(s, lut);
        return ControlReply.Success(id, new JsonObject { ["fuente"] = s.Config.Id, ["nombre"] = s.Config.Name, ["lut"] = s.Config.Color?.Lut });
    }

    ControlReply Scene(JsonNode? id, string name)
    {
        var sc = _vm.Scenes.FirstOrDefault(s => s.Name == name)
              ?? _vm.Scenes.FirstOrDefault(s => string.Equals(s.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (sc == null)
        {
            var list = new JsonArray();
            foreach (var s in _vm.Scenes) list.Add(s.Name);
            return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, L.F("s.sd.escena.nohay", name), new JsonObject { ["escenas"] = list });
        }
        _vm.SelectedScene = sc; // lo mismo que tocarla en la lista
        return ControlReply.Success(id, new JsonObject { ["escena"] = sc.Name });
    }

    AudioChannelVM? FindChannel(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return _vm.Mixer.FirstOrDefault(c => c.IsMic);
        return _vm.Mixer.FirstOrDefault(c => c.Config.Id == name)
            ?? _vm.Mixer.FirstOrDefault(c => string.Equals(c.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));
    }

    ControlReply Mute(JsonNode? id, string? name, Func<AudioChannelVM, bool> muted)
    {
        var ch = FindChannel(name);
        if (ch == null) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, string.IsNullOrWhiteSpace(name) ? L.T("s.sd.mic.nohay") : L.F("s.sd.canal.nohay", name));
        ch.Muted = muted(ch); // lo mismo que el botón del mezclador
        return ControlReply.Success(id, new JsonObject { ["canal"] = ch.Config.Id, ["nombre"] = ch.Name, ["silenciado"] = ch.Muted });
    }

    ControlReply Volume(JsonNode? id, string name, double stepDb)
    {
        var ch = FindChannel(name);
        if (ch == null) return ControlReply.Fail(id, ControlProtocol.Errors.NotFound, L.F("s.sd.canal.nohay", name));
        ch.Fader = ControlProtocol.StepFader(ch.Fader, stepDb); // lo mismo que mover el deslizador
        return ControlReply.Success(id, new JsonObject { ["canal"] = ch.Config.Id, ["nombre"] = ch.Name, ["db"] = ControlProtocol.FaderToDb(ch.Fader) is { } db ? Math.Round(db, 1) : null });
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
