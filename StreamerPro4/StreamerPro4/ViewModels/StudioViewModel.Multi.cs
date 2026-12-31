using System.Collections.ObjectModel;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>Un destino del horizontal en la tarjeta de Transmisión (la principal y los extra), con su estado.</summary>
public sealed class DestinationRow : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    /// <summary>La que hace de principal en esta salida (pone el codificador).</summary>
    public bool IsMain { get; init; }
    /// <summary>Su switch.</summary>
    public bool On { get; init; } = true;

    DestinationState _state = DestinationState.Off;
    public DestinationState State
    {
        get => _state;
        set { if (Set(ref _state, value)) { Raise(nameof(StatusText)); Raise(nameof(Kind)); Raise(nameof(CanRetry)); } }
    }
    string? _detail;
    /// <summary>Por qué se cayó (sin clave ni dirección completa).</summary>
    public string? Detail { get => _detail; set { if (Set(ref _detail, value)) Raise(nameof(StatusText)); } }
    int _kbps;
    public int Kbps { get => _kbps; set { if (Set(ref _kbps, value)) Raise(nameof(KbpsText)); } }
    public string KbpsText => State is DestinationState.Live or DestinationState.Reconnecting ? $"{Kbps} kbps" : "";
    bool _sessionLive;
    /// <summary>La transmisión sigue en vivo (Reintentar solo tiene sentido así).</summary>
    public bool SessionLive { get => _sessionLive; set { if (Set(ref _sessionLive, value)) Raise(nameof(CanRetry)); } }
    public bool CanRetry => State == DestinationState.Failed && SessionLive;

    public string StatusText => State switch
    {
        DestinationState.Connecting => L.T("s.multi.conectando"),
        DestinationState.Live => L.T("s.multi.envivo"),
        DestinationState.Reconnecting => L.T("s.multi.reconectando"),
        DestinationState.Failed => string.IsNullOrWhiteSpace(Detail) ? L.T("s.multi.caido") : L.F("s.multi.caido.por", Detail),
        _ => L.T(On ? "s.multi.listo" : "s.multi.apagado"),
    };
    /// <summary>live, warn, error u off: el color del punto.</summary>
    public string Kind => State switch
    {
        DestinationState.Live => "live",
        DestinationState.Connecting or DestinationState.Reconnecting => "warn",
        DestinationState.Failed => "error",
        _ => "off",
    };
}

/// <summary>
/// «Varias plataformas a la vez» (<see cref="MultiDestinations"/>): el horizontal sale a la principal y a hasta 2 destinos
/// más, todos con el MISMO codificador (un solo codificado: la tarjeta no trabaja más; solo se suma la subida).
/// <list type="bullet">
/// <item>Con un solo destino no corre nada de esto: la tarjeta de Transmisión se ve igual que siempre.</item>
/// <item>Los extra arrancan cuando la principal ya está en vivo (así el respaldo RTMP o x264 de la principal al arrancar
/// no los deja en un codificador viejo).</item>
/// <item>Cada destino tiene su reconexión, su respaldo RTMPS→RTMP (Corillo, al arrancar) y su «Reintentar». Si uno se cae,
/// los demás siguen; si se cae la principal y algún extra sigue en vivo, la transmisión sigue.</item>
/// <item>Si el codificador compartido falla en vivo (−8), la principal pasa a x264 y los extra se vuelven a enganchar a él.</item>
/// </list>
/// </summary>
public partial class StudioViewModel
{
    sealed class ExtraOutput
    {
        public required ExtraDestination Dest { get; init; }
        public required ObsStream Stream { get; init; }
        public required StreamRequest Req { get; set; }
        public required DestinationRow Row { get; init; }
        public bool EverLive, UsedRtmpFallback, Busy;
        /// <summary>El codificador que falló (−8): se espera a que la principal tenga otro para volver a engancharse.</summary>
        public string? FailedEncoderId;
        public double ReattachSince;
        public ulong LastBytes;
        public double LastAt;
    }

    readonly List<ExtraOutput> _extras = new();
    /// <summary>Lo que se preparó al salir (destino y su pedido): arranca cuando la principal ya está en vivo.</summary>
    readonly List<(ExtraDestination Dest, StreamRequest Req)> _pendingExtras = new();
    DestinationRow? _mainRow;
    /// <summary>La principal se cayó pero algún extra sigue en vivo: la sesión sigue.</summary>
    bool _primaryDown;
    ObsStream? _statsStream;

    /// <summary>Filas de la tarjeta de Transmisión (vacía con un solo destino: se ve como siempre).</summary>
    public ObservableCollection<DestinationRow> DestinationRows { get; } = new();

    /// <summary>Hay destinos extra para el horizontal (en Ajustes) y el formato tiene horizontal.</summary>
    public bool HasExtraDestinations => (Settings.ExtraDestinations.Count > 0 || !Settings.PlatformEnabled) && Format.HasHorizontal();

    /// <summary>La que hace de principal con los switches como están (null = todo apagado).</summary>
    public AppSettings? HorizontalMain => MultiDestinations.Live(Settings)?.Main;

    /// <summary>Los switches se tocan sin estar en vivo.</summary>
    public bool CanSwitchDestinations => LiveState == LiveState.Idle;

    /// <summary>El switch de un destino del horizontal (tarjeta de Transmisión). La clave y lo demás se quedan.</summary>
    public void SetDestinationOn(string platformId, bool on)
    {
        if (CanSwitchDestinations)
        {
            if (platformId == Settings.Platform) Settings.PlatformEnabled = on;
            else if (Settings.ExtraDestinations.FirstOrDefault(d => d.Platform == platformId) is { } d) d.Enabled = on;
            Store.SaveSettings(Settings);
            Banner = null;
            AppLog.Info($"Destino {platformId}: {(on ? "prendido" : "apagado")}");
        }
        RaiseSettingsTexts();
        RaiseMultiTexts();
    }

    /// <summary>El vertical tiene un sitio a donde transmitir (con «solo grabar» no hay nada que apagar).</summary>
    public bool VerticalHasSwitch => !Recording.VerticalRecordsOnly(Settings);

    public bool VerticalOn
    {
        get => Settings.VerticalEnabled;
        set
        {
            if (CanSwitchDestinations && value != Settings.VerticalEnabled)
            {
                Settings.VerticalEnabled = value;
                Store.SaveSettings(Settings);
                Banner = null;
                AppLog.Info($"Destino del vertical: {(value ? "prendido" : "apagado")}");
            }
            RaiseVerticalTexts();
        }
    }

    /// <summary>Los destinos con su switch, para la botonera (los del horizontal en el orden de Ajustes, y el vertical).</summary>
    public IReadOnlyList<ControlDestination> ControlDestinations()
    {
        var list = new List<ControlDestination> { new(Settings.Platform!, DestName(new ExtraDestination { Platform = Settings.Platform! }), Settings.PlatformEnabled) };
        list.AddRange(Settings.ExtraDestinations.Select(d => new ControlDestination(d.Platform, DestName(d), d.Enabled)));
        if (VerticalHasSwitch) list.Add(new(ControlDestination.Vertical, "Vertical", Settings.VerticalEnabled));
        return list;
    }

    string ExtraKey(string platformId)
    {
        if (KeyOverrideExtras != null && KeyOverrideExtras.TryGetValue(platformId, out var k)) return k;
        return OperatingSystem.IsWindows() ? SecretProtector.Unprotect(Settings.GetProtectedKey(platformId)) : "";
    }

    string _uploadText = "";
    /// <summary>«Subida total 12.3 Mbps» mientras salen varios destinos.</summary>
    public string UploadText { get => _uploadText; private set => Set(ref _uploadText, value); }

    /// <summary>Para el autotest: estado de cada destino extra (nombre, estado, bytes).</summary>
    public IReadOnlyList<(string Name, DestinationState State, ulong Bytes, string Encoder)> ExtraSnapshot() =>
        _extras.Select(e => (e.Row.Name, e.Row.State, e.Stream.GetStats().TotalBytes, e.Stream.EncoderId)).ToList();

    void RaiseMultiTexts()
    {
        Raise(nameof(HasExtraDestinations));
        if (LiveState == LiveState.Idle) BuildIdleRows();
    }

    /// <summary>Filas sin transmitir: la principal y los extra en «Listo» (así se ve a dónde va a salir).</summary>
    void BuildIdleRows()
    {
        DestinationRows.Clear();
        _mainRow = null;
        if (!HasExtraDestinations) return;
        // En el orden de Ajustes, también las apagadas (con su switch).
        string? main = HorizontalMain?.Platform;
        var all = Settings.ExtraDestinations.Prepend(new ExtraDestination { Platform = Settings.Platform!, Enabled = Settings.PlatformEnabled });
        foreach (var d in all)
        {
            var row = new DestinationRow { Id = d.Platform, Name = DestName(d), IsMain = d.Enabled && d.Platform == main, On = d.Enabled };
            if (row.IsMain) _mainRow = row;
            DestinationRows.Add(row);
        }
    }

    static string DestName(ExtraDestination d) => d.Platform == Platforms.Custom ? L.T("s.destino.personalizado") : MultiDestinations.Name(d);

    /// <summary>
    /// Antes de salir: arma el pedido de cada destino extra (con la clave de SU plataforma). Si a uno le falta algo no se
    /// sale y se dice cuál (igual que con la principal). Nada que hacer con un solo destino.
    /// </summary>
    bool PrepareExtras(StreamRequest main, out string? error)
    {
        error = null;
        _pendingExtras.Clear();
        if (main.Canvas != null || !Format.HasHorizontal() || MultiDestinations.Live(Settings) is not { } plan) return true;
        int i = 2;
        foreach (var d in plan.Extras)
        {
            string key = ExtraKey(d.Platform);
            string? missing = MultiDestinations.Missing(d, key.Length > 0);
            if (missing != null)
            {
                error = L.F("s.multi.falta." + missing, DestName(d));
                AppLog.Warn($"No se sale en vivo: al destino extra {d.Platform} le falta {missing}");
                return false;
            }
            AppLog.Redactor.AddSecret(key);
            var (target, channel) = MultiDestinations.Resolve(d);
            var (server, streamKey) = StreamTarget.Build(target, channel, key);
            _pendingExtras.Add((d, main with { Server = server, StreamKey = streamKey, Tag = $"-d{i++}" }));
        }
        return true;
    }

    /// <summary>Solo autotest: claves de los destinos extra sin pasar por DPAPI.</summary>
    public Dictionary<string, string>? KeyOverrideExtras { get; set; }

    /// <summary>La principal llegó a EN VIVO: arrancan los extra, cada uno compartiendo su codificador.</summary>
    void StartExtras()
    {
        if (_pendingExtras.Count == 0 || _stream == null) return;
        var source = _stream;
        foreach (var (d, req) in _pendingExtras)
        {
            var row = DestinationRows.FirstOrDefault(r => !r.IsMain && r.Id == d.Platform) ?? new DestinationRow { Id = d.Platform, Name = DestName(d) };
            if (!DestinationRows.Contains(row)) DestinationRows.Add(row);
            var ex = new ExtraOutput { Dest = d, Stream = new ObsStream(Engine!), Req = req, Row = row };
            _extras.Add(ex);
            row.SessionLive = true;
            AppLog.Info($"Destino extra: {d.Platform} a {StreamTarget.Describe(MultiDestinations.Resolve(d).Server, MultiDestinations.Resolve(d).Channel)} (codificador compartido {source.EncoderId})");
            StartExtra(ex, source, req);
        }
        _pendingExtras.Clear();
    }

    void StartExtra(ExtraOutput ex, ObsStream source, StreamRequest req) =>
        RunExtraStart(ex, req, () => ex.Stream.StartShared(req, source));

    /// <summary>Arranca un extra en segundo plano (compartiendo, o con codificador propio si rescata al grupo).</summary>
    void RunExtraStart(ExtraOutput ex, StreamRequest req, Func<bool> start)
    {
        ex.Row.State = DestinationState.Connecting;
        ex.Row.Detail = null;
        ex.Busy = true;
        ex.Stream.Events.Clear(); // avisos de la salida anterior (ya parada): no son de esta
        int session = _liveSession;
        _ = Task.Run(start).ContinueWith(t =>
        {
            void After()
            {
                ex.Busy = false;
                bool ok = t.Status == TaskStatus.RanToCompletion && t.Result;
                // Se terminó (o empezó otra) mientras conectaba: TERMINAR ya pudo haber soltado esta salida (Dispose), así
                // que se suelta otra vez entera (Stop + el GCHandle que StartShared volvió a pedir). Nunca queda una
                // salida suelta mandando video.
                if (session != _liveSession || LiveState is LiveState.Idle or LiveState.Stopping || !_extras.Contains(ex))
                {
                    _ = Task.Run(ex.Stream.Dispose);
                    return;
                }
                ex.Req = req;
                if (ok) return; // «En vivo» llega con la señal start
                ex.Row.State = DestinationState.Failed;
                ex.Row.Detail = ex.Stream.LastError;
                AddActivity(L.F("s.multi.act.nosalio", ex.Row.Name, ex.Stream.LastError ?? "?"), "error");
                AppLog.Error($"Destino extra {ex.Dest.Platform}: no arrancó ({ex.Stream.LastError})");
                EndIfNothingLive();
            }
            if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(After); else After();
        });
    }

    /// <summary>Cada segundo con extra en vivo: sus avisos, sus kbps, volver a engancharse tras un −8 y la subida total.</summary>
    async Task TickExtrasAsync(double now)
    {
        int total = 0;
        foreach (var ex in _extras.ToList())
        {
            // Mientras arranca no se toca la cola: un «stop» que llegue antes de que termine StartShared (clave rechazada
            // al instante) se procesa en el próximo segundo, no se pierde.
            if (!ex.Busy) while (ex.Stream.Events.TryDequeue(out var ev)) HandleExtraEvent(ex, ev, now);
            if (LiveState is LiveState.Idle or LiveState.Stopping) return;
            if (ex.FailedEncoderId != null && !ex.Busy) TryReattach(ex, now);
            var s = await Task.Run(ex.Stream.GetStats);
            NoteSignal(ex.Stream, ex.Row.Name, s, now);
            double dt = Math.Max(0.2, now - ex.LastAt);
            int kbps = ex.LastAt > 0 && s.TotalBytes >= ex.LastBytes ? (int)Math.Round((s.TotalBytes - ex.LastBytes) * 8 / 1000.0 / dt) : 0;
            ex.LastBytes = s.TotalBytes; ex.LastAt = now;
            ex.Row.Kbps = s.Active ? kbps : 0;
            if (ex.Row.State is DestinationState.Live or DestinationState.Reconnecting) total += ex.Row.Kbps;
        }
        if (_mainRow != null && !_primaryDown && IsLive && int.TryParse(KbpsText, out int mk)) total += mk;
        UploadText = L.F("s.multi.subida", (total / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
    }

    void HandleExtraEvent(ExtraOutput ex, StreamEvent ev, double now)
    {
        AppLog.Info($"Destino extra {ex.Dest.Platform}: {ev.Kind} (código {ev.Code})");
        switch (ev.Kind)
        {
            case StreamEventKind.Started:
                ex.Row.State = DestinationState.Live;
                ex.FailedEncoderId = null;
                if (!ex.EverLive) AddActivity(L.F("s.multi.act.envivo", ex.Row.Name), "live");
                else AddActivity(L.F("s.multi.act.reconectado", ex.Row.Name), "ok");
                ex.EverLive = true;
                break;
            case StreamEventKind.Reconnecting:
                ex.Row.State = DestinationState.Reconnecting;
                AddActivity(L.F("s.multi.act.reconectando", ex.Row.Name), "warn");
                break;
            case StreamEventKind.Reconnected:
                ex.Row.State = DestinationState.Live;
                AddActivity(L.F("s.multi.act.reconectado", ex.Row.Name), "ok");
                break;
            case StreamEventKind.Stopped when ex.Row.State != DestinationState.Off:
                string? rtmp = ex.UsedRtmpFallback ? null : StreamTarget.CorilloRtmpFallback(ex.Req.Server);
                switch (MultiDestinations.OnStopped(ev.Code, ex.EverLive, rtmp != null))
                {
                    case ExtraStopAction.RtmpFallback:
                        ex.UsedRtmpFallback = true;
                        NoteRtmpFallback(ex.Row.Name, ex.Req.Server, rtmp!, ex.Stream.ReadLastError());
                        RestartExtra(ex, ex.Req with { Server = rtmp! });
                        break;
                    case ExtraStopAction.Reattach:
                        ex.FailedEncoderId = ex.Stream.EncoderId;
                        ex.ReattachSince = now;
                        ex.Row.State = DestinationState.Reconnecting;
                        AppLog.Warn($"Destino extra {ex.Dest.Platform}: falló el codificador compartido ({ex.FailedEncoderId}); espero el de la principal");
                        break;
                    default:
                        string why = StreamEvent.DescribeStopCode(ev.Code);
                        ex.Row.State = DestinationState.Failed;
                        ex.Row.Detail = why;
                        AddActivity(L.F("s.multi.act.caido", ex.Row.Name, why), "error");
                        AppLog.Error($"Destino extra {ex.Dest.Platform} se cayó: {why} ({ex.Stream.ReadLastError()}); los demás siguen");
                        _ = Task.Run(ex.Stream.Stop);
                        EndIfNothingLive();
                        break;
                }
                break;
        }
    }

    /// <summary>De dónde se comparte el codificador: la principal si está arriba; si no, un extra en vivo.</summary>
    ObsStream? EncoderSource(ObsStream? except = null)
    {
        if (!_primaryDown && !_primaryRescueBusy && _stream is { IsActive: true } p && !ReferenceEquals(p, except)) return p;
        return _extras.FirstOrDefault(e => e.Row.State == DestinationState.Live && !ReferenceEquals(e.Stream, except))?.Stream;
    }

    void RestartExtra(ExtraOutput ex, StreamRequest req)
    {
        var source = EncoderSource(ex.Stream);
        if (source == null)
        {
            ex.Row.State = DestinationState.Failed;
            ex.Row.Detail = L.T("s.multi.sinfuente");
            EndIfNothingLive(); // si era el último destino (la principal caída), se termina la sesión
            return;
        }
        StartExtra(ex, source, req);
    }

    void TryReattach(ExtraOutput ex, double now)
    {
        // La principal ya está caída: nadie más va a crear el codificador nuevo. El primer extra que lo note arranca con
        // x264 propio (como haría la principal) y los demás se enganchan a él.
        if (_primaryDown && EncoderChoice.IsHardware(ex.FailedEncoderId ?? "") && !_extras.Any(e => e != ex && e.Busy))
        {
            var other = _extras.FirstOrDefault(e => e != ex && e.Row.State == DestinationState.Live && e.Stream.IsActive && e.Stream.EncoderId != ex.FailedEncoderId);
            if (other != null)
            {
                AppLog.Info($"Destino extra {ex.Dest.Platform}: me engancho al codificador nuevo de {other.Dest.Platform} ({other.Stream.EncoderId})");
                ex.FailedEncoderId = null;
                StartExtra(ex, other.Stream, ex.Req);
                return;
            }
            if (!_extras.Any(e => e != ex && e.FailedEncoderId == null && e.Row.State is DestinationState.Connecting))
            {
                string failed = ex.FailedEncoderId!;
                var xreq = ex.Req with { EncoderPreference = EncoderChoice.PrefX264, ForceEncoderId = null };
                string msg = L.F("s.cod.respaldo.vivo", ex.Row.Name, EncoderChoice.Vendor(failed));
                EncoderFallbacks.Add($"{ex.Row.Name}: {failed} falló en vivo → obs_x264");
                NoteEncoderFallback($"{ex.Row.Name}: {failed} falló en vivo con la principal caída; reconecto con obs_x264", live: true);
                AddActivity(msg, "warn");
                Banner = msg;
                ex.FailedEncoderId = null;
                RunExtraStart(ex, xreq, () => ex.Stream.Start(xreq));
                return;
            }
        }
        // La principal ya va con otro codificador (x264 de respaldo): se engancha a ese.
        if (!_primaryDown && !_primaryRescueBusy && _stream is { IsActive: true } p && p.EncoderId != ex.FailedEncoderId)
        {
            AppLog.Info($"Destino extra {ex.Dest.Platform}: me engancho al codificador nuevo ({p.EncoderId})");
            ex.FailedEncoderId = null;
            StartExtra(ex, p, ex.Req);
            return;
        }
        if (now - ex.ReattachSince < 30) return;
        ex.FailedEncoderId = null;
        ex.Row.State = DestinationState.Failed;
        ex.Row.Detail = StreamEvent.DescribeStopCode(EncodeErrorCode);
        AddActivity(L.F("s.multi.act.caido", ex.Row.Name, ex.Row.Detail), "error");
        EndIfNothingLive();
    }

    /// <summary>
    /// La principal se cayó sola. Si algún extra sigue en vivo, la transmisión sigue (con la principal en rojo y
    /// «Reintentar»). true = se encargó.
    /// </summary>
    bool KeepLiveOnExtras(StreamEvent ev, ObsStream stream)
    {
        // También los que todavía conectan (recién arrancados o en Reintentar): si al final no conectan, EndIfNothingLive
        // termina la sesión.
        if (!_extras.Any(e => e.Busy || e.FailedEncoderId != null || e.Row.State is DestinationState.Live or DestinationState.Reconnecting or DestinationState.Connecting)) return false;
        string why = StreamEvent.DescribeStopCode(ev.Code);
        _primaryDown = true;
        if (_mainRow != null) { _mainRow.State = DestinationState.Failed; _mainRow.Detail = why; }
        Banner = L.F("s.multi.principal.caida", PlatformText, why);
        AddActivity(Banner, "error");
        AppLog.Error($"La principal ({PlatformText}) se cayó: {why} ({stream.ReadLastError()}); los otros destinos siguen en vivo");
        if (LiveState == LiveState.Reconnecting) LiveState = LiveState.Live;
        _ = Task.Run(stream.Stop);
        return true;
    }

    /// <summary>Ya no queda ningún destino en vivo (ni la principal): se termina la sesión como si se hubiera caído.</summary>
    void EndIfNothingLive()
    {
        if (!_primaryDown || _stream == null) return;
        // «Reintentar» de la principal en curso (o ya conectó y su «start» aún no se procesó): la sesión sigue.
        if (_mainRow?.State is DestinationState.Connecting or DestinationState.Live or DestinationState.Reconnecting) return;
        if (_extras.Any(e => e.Busy || e.FailedEncoderId != null || e.Row.State is DestinationState.Live or DestinationState.Reconnecting or DestinationState.Connecting)) return;
        AppLog.Warn("No queda ningún destino en vivo: termino la transmisión");
        _primaryDown = false;
        OnPrimaryDropped(new StreamEvent(StreamEventKind.Stopped, -5, DateTime.Now), _stream);
    }

    /// <summary>«Reintentar» de una fila (la principal caída o un extra caído). Solo en vivo.</summary>
    public void RetryDestination(DestinationRow row)
    {
        if (!row.CanRetry || Engine == null) return;
        if (row.IsMain)
        {
            if (!_primaryDown || _stream == null || _primaryReq == null) return;
            var source = EncoderSource(_stream);
            if (source == null) { row.Detail = L.T("s.multi.sinfuente"); return; }
            var stream = _stream;
            var req = _primaryReq;
            row.State = DestinationState.Connecting;
            row.Detail = null;
            AppLog.Info($"Reintentar la principal ({PlatformText}) con el codificador compartido");
            int session = _liveSession;
            long liveSession = LiveSession; // cambia también si la sesión terminó sola (sin TERMINAR)
            // El objeto de salida de la principal se reutiliza en la próxima sesión: si esta terminó antes de que el
            // reintento arranque, no se arranca (StartShared pararía la salida de la sesión nueva).
            _ = Task.Run(() => session == _liveSession && liveSession == LiveSession && stream.StartShared(req, source)).ContinueWith(t =>
            {
                void After()
                {
                    bool ok = t.Status == TaskStatus.RanToCompletion && t.Result;
                    if (session != _liveSession || liveSession != LiveSession || LiveState is LiveState.Idle or LiveState.Stopping)
                    {
                        // Solo si no empezó otra transmisión: si empezó, la salida es de ella y no se toca.
                        if (ok && LiveState is LiveState.Idle or LiveState.Stopping) _ = Task.Run(stream.Stop);
                        return;
                    }
                    if (ok) return; // «En vivo» llega con la señal start (ahí deja de estar caída)
                    row.State = DestinationState.Failed;
                    row.Detail = stream.LastError;
                    EndIfNothingLive();
                }
                if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(After); else After();
            });
            return;
        }
        var ex = _extras.FirstOrDefault(e => ReferenceEquals(e.Row, row));
        if (ex == null || ex.Busy) return;
        AppLog.Info($"Reintentar el destino extra {ex.Dest.Platform}");
        ex.UsedRtmpFallback = false;
        RestartExtra(ex, ex.Req);
    }

    /// <summary>La salida que da los números de la tarjeta: la principal, o un extra en vivo si la principal se cayó.</summary>
    ObsStream StatsStream(ObsStream primary) =>
        _primaryDown ? _extras.FirstOrDefault(e => e.Row.State is DestinationState.Live or DestinationState.Reconnecting)?.Stream ?? primary : primary;

    /// <summary>TERMINAR o se cayó todo: se paran los extra (en paralelo) y las filas vuelven a «Listo».</summary>
    async Task StopExtrasAsync()
    {
        var all = _extras.ToList();
        _extras.Clear();
        _pendingExtras.Clear();
        _primaryDown = false;
        _statsStream = null;
        // Las filas se rehacen ANTES de esperar: si mientras se sueltan empieza otra transmisión, sus filas no se tocan.
        UploadText = "";
        BuildIdleRows();
        if (all.Count > 0) await Task.WhenAll(all.Select(e => Task.Run(() => { e.Stream.Stop(); e.Stream.Dispose(); })));
    }

    void OnMainLive()
    {
        if (_mainRow == null) return;
        _mainRow.SessionLive = true;
        if (!_primaryDown) _mainRow.State = LiveState == LiveState.Reconnecting ? DestinationState.Reconnecting : DestinationState.Live;
    }
}
