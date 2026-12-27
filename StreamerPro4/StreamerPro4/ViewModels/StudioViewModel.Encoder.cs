using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Codificador de la tarjeta (NVIDIA, AMD o Intel) con x264 de respaldo por salida, y el diagnóstico para quien prueba.
/// <list type="bullet">
/// <item>Al arrancar: si la tarjeta no abre en una salida, esa salida va con x264 y se avisa; las demás siguen con la tarjeta.</item>
/// <item>En vivo: si el codificador de la tarjeta falla (código -8 de libobs), esa salida se vuelve a conectar sola con x264
/// en vez de caerse.</item>
/// </list>
/// </summary>
public partial class StudioViewModel
{
    /// <summary>Código de parada de libobs cuando el codificador falla (OBS_OUTPUT_ENCODE_ERROR).</summary>
    public const int EncodeErrorCode = -8;

    StreamRequest? _primaryReq, _verticalReq;
    /// <summary>Sube con cada TERMINAR: un respaldo en vivo que llega tarde no revive una transmisión terminada.</summary>
    volatile int _liveSession;
    /// <summary>Hay un respaldo en vivo reconectando la salida principal: un segundo −8 no lanza otro Start a la vez.</summary>
    bool _primaryRescueBusy;
    double? _appCpuPct;

    /// <summary>Solo autotest: el vertical pide este id aunque libobs no lo tenga (prueba el respaldo a x264 en el CI sin tarjeta).</summary>
    public string? TestForceVerticalEncoderId { get; set; }

    /// <summary>Avisos de respaldo de esta sesión (autotest y diagnóstico).</summary>
    public List<string> EncoderFallbacks { get; } = new();

    /// <summary>El último respaldo avisado (sesión, salida, codificador): un reintento no lo repite.</summary>
    (int Session, string Output, string Encoder)? _lastFallbackNotice;

    /// <summary>«Transmisión», «Vertical»… para los avisos.</summary>
    static string OutputName(StreamRequest req) => req.Tag == "-v" ? L.T("s.cod.salida.v") : L.T("s.cod.salida.h");

    /// <summary>La tarjeta no abrió en esta salida y va con x264: se dice claro (actividad + aviso arriba) una vez.</summary>
    void NotifyFallback(string output, string requestedId, string? reason)
    {
        // El segundo intento de la misma salida (p. ej. de RTMPS a RTMP) vuelve a caer en x264: es el mismo aviso.
        var notice = (_liveSession, output, requestedId);
        if (notice == _lastFallbackNotice)
        {
            AppLog.Info($"Respaldo del codificador: {output} sigue con obs_x264 al reintentar");
            return;
        }
        _lastFallbackNotice = notice;
        string msg = L.F("s.cod.respaldo", output, EncoderChoice.Vendor(requestedId), string.IsNullOrWhiteSpace(reason) ? "?" : reason);
        EncoderFallbacks.Add($"{output}: {requestedId} → obs_x264 ({reason})");
        NoteEncoderFallback($"{output}: {requestedId} no arrancó ({reason}); va con obs_x264", live: false);
        AddActivity(msg, "warn");
        Banner = msg;
        AppLog.Warn($"Respaldo del codificador: {output} pidió {requestedId} y va con obs_x264 ({reason})");
        Diagnostics?.Write($"  RESPALDO: {output}: {requestedId} no arrancó ({reason}); va con obs_x264");
    }

    void CheckFallback(ObsStream stream, StreamRequest req)
    {
        if (stream.FellBack) NotifyFallback(OutputName(req), stream.RequestedEncoderId, stream.FallbackReason);
    }

    /// <summary>
    /// La salida principal se paró porque el codificador de la tarjeta falló en vivo: se vuelve a conectar con x264 (la
    /// sesión sigue: mismo tiempo en vivo, misma música). true = se encargó; false = no aplica (se cae como siempre).
    /// </summary>
    bool TryRescuePrimary(StreamEvent ev, ObsStream stream)
    {
        if (_primaryRescueBusy) return true; // ya se está reconectando: este aviso es de la misma caída
        if (ev.Code != EncodeErrorCode || !EncoderChoice.IsHardware(stream.EncoderId) || _primaryReq == null) return false;
        var req = _primaryReq with { EncoderPreference = EncoderChoice.PrefX264, ForceEncoderId = null };
        string failed = stream.EncoderId;
        string output = OutputName(req);
        string msg = L.F("s.cod.respaldo.vivo", output, EncoderChoice.Vendor(failed));
        EncoderFallbacks.Add($"{output}: {failed} falló en vivo → obs_x264");
        NoteEncoderFallback($"{output}: {failed} falló en vivo (código {ev.Code}); reconecto con obs_x264", live: true);
        AddActivity(msg, "warn");
        Banner = msg;
        AppLog.Warn($"El codificador {failed} falló en vivo ({output}); reconecto con obs_x264");
        Diagnostics?.Write($"  RESPALDO EN VIVO: {output}: {failed} falló (código {ev.Code}); reconecto con obs_x264");
        LiveState = LiveState.Connecting;
        int session = _liveSession;
        _primaryRescueBusy = true;
        // Si se pidió TERMINAR mientras tanto, no se vuelve a arrancar (y si ya arrancó, se para abajo).
        _ = Task.Run(() => session == _liveSession && stream.Start(req)).ContinueWith(t =>
        {
            void After()
            {
                _primaryRescueBusy = false;
                bool ok = t.Status == TaskStatus.RanToCompletion && t.Result;
                if (session != _liveSession || LiveState is LiveState.Idle or LiveState.Stopping)
                {
                    // El objeto de salida se reutiliza: si ya arrancó una transmisión NUEVA, la salida es de ella y no se toca.
                    if (ok && LiveState is LiveState.Idle or LiveState.Stopping)
                    { _ = Task.Run(stream.Stop); AppLog.Info("Respaldo en vivo: se terminó la transmisión mientras reconectaba; paro la salida nueva"); }
                    return;
                }
                if (ok)
                {
                    _primaryReq = req;
                    EncoderText = EncoderChoice.Friendly(stream.EncoderId);
                    if (req.Canvas != null) VerticalEncoderText = EncoderText;
                    AppLog.Info($"Reconectado con {stream.EncoderId} después de que falló {failed}");
                }
                else
                {
                    AppLog.Error($"Tampoco arrancó con obs_x264: {stream.LastError}");
                    // Solo si sigue siendo la misma sesión (no la paró ni la cambió nadie mientras se reconectaba).
                    if (ReferenceEquals(_stream, stream) && LiveState == LiveState.Connecting)
                        OnPrimaryDropped(new StreamEvent(StreamEventKind.Stopped, ev.Code, DateTime.Now), stream);
                }
            }
            if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(After); else After();
        });
        return true;
    }

    /// <summary>Lo mismo para el vertical aparte: si su codificador de tarjeta falla en vivo, sigue con x264 (el horizontal ni se entera).</summary>
    async Task<bool> TryRescueVerticalAsync(StreamEvent ev, ObsStream stream)
    {
        if (ev.Code != EncodeErrorCode || !EncoderChoice.IsHardware(stream.EncoderId) || _verticalReq == null) return false;
        var req = _verticalReq with { EncoderPreference = EncoderChoice.PrefX264, ForceEncoderId = null };
        string failed = stream.EncoderId;
        string output = L.T("s.cod.salida.v");
        string msg = L.F("s.cod.respaldo.vivo", output, EncoderChoice.Vendor(failed));
        EncoderFallbacks.Add($"{output}: {failed} falló en vivo → obs_x264");
        NoteEncoderFallback($"{output}: {failed} falló en vivo (código {ev.Code}); reconecto con obs_x264", live: true);
        AddActivity(msg, "warn");
        AppLog.Warn($"El codificador {failed} del vertical falló en vivo; reconecto con obs_x264");
        Diagnostics?.Write($"  RESPALDO EN VIVO: {output}: {failed} falló (código {ev.Code}); reconecto con obs_x264");
        int session = _liveSession;
        await StartVerticalAlongsideAsync(req);
        // Si se pidió TERMINAR mientras reconectaba, el vertical nuevo no se queda prendido solo.
        // (Si ya arrancó una transmisión nueva, el vertical es de ella y no se toca.)
        if (LiveState is LiveState.Idle or LiveState.Stopping) await StopVerticalAsync();
        else if (session != _liveSession) AppLog.Info("Respaldo del vertical: empezó otra transmisión mientras reconectaba; el vertical queda con ella");
        return true;
    }

    // ================================================================ diagnóstico

    /// <summary>El diagnóstico prendido o el último de esta sesión (para «Ver archivo»).</summary>
    public EncoderDiagnostics? Diagnostics { get; private set; }

    /// <summary>Prende el diagnóstico (archivo en el Escritorio, o en <paramref name="folder"/>).</summary>
    public bool StartDiagnostics(string? folder = null)
    {
        if (Diagnostics?.IsRunning == true) return true;
        var d = EncoderDiagnostics.Create(folder ?? EncoderDiagnostics.DefaultFolder(), out var error);
        if (d == null)
        {
            Banner = L.F("s.diag.error", error ?? "?");
            AddActivity(Banner, "error");
            AppLog.Error($"Diagnóstico: no se pudo crear el archivo ({error})");
            return false;
        }
        Diagnostics = d;
        d.Section("Esta PC");
        foreach (var l in EncoderDiagnostics.MachineLines()) d.Write(l);
        d.Section("Codificador");
        foreach (var l in EncoderLines()) d.Write(l);
        d.RunHardwareTestsAsync(new[] { AppContext.BaseDirectory, Engine?.BinDir ?? "" });
        d.Section($"Muestras cada {EncoderDiagnostics.SampleSeconds} s (CPU y tarjeta en %, cuadros perdidos por la red / enviados)");
        AddActivity(L.F("s.diag.act.empezo", d.FilePath), "info");
        AppLog.Info($"Diagnóstico del codificador prendido: {d.FilePath}");
        return true;
    }

    /// <summary>Lo que se sabe del codificador: lo que registró libobs, lo escogido y lo que usa cada salida ahora.</summary>
    public List<string> EncoderLines()
    {
        var types = Engine?.EncoderTypes ?? Array.Empty<string>();
        string auto = EncoderChoice.Pick(types, EncoderChoice.Auto);
        string mine = EncoderChoice.Pick(types, Settings.Encoder);
        var lines = new List<string>
        {
            $"libobs {Engine?.Version ?? "?"}; lienzo {Settings.Width}x{Settings.Height} a {Settings.Fps} fps, {Settings.BitrateKbps} kbps; formato {Format}; vertical {Settings.VerticalBitrateKbps} kbps",
            $"Codificadores que registró libobs: {string.Join(", ", types)}",
            $"Opciones en Ajustes: {string.Join(", ", EncoderChoice.AvailablePreferences(types))}",
            $"«Automático» escogería: {EncoderChoice.Friendly(auto)} ({auto})",
            $"Escogido en Ajustes: «{Settings.Encoder}» → {EncoderChoice.Friendly(mine)} ({mine}); si no abre: {string.Join(" → ", EncoderChoice.Chain(types, Settings.Encoder))}",
        };
        lines.AddRange(OutputEncoderLines());
        foreach (var f in EncoderFallbacks) lines.Add("Respaldo en esta sesión: " + f);
        return lines;
    }

    IEnumerable<string> OutputEncoderLines()
    {
        if (_stream != null && LiveState != LiveState.Idle)
            yield return $"Ahora: {(Format == OutputFormat.Vertical ? "transmisión vertical" : "transmisión horizontal")} con {_stream.EncoderId}{(_stream.FellBack ? $" (respaldo: {_stream.RequestedEncoderId} no arrancó)" : "")}";
        if (_vStream != null && VerticalState is not (VerticalLiveState.Off or VerticalLiveState.Failed))
            yield return $"Ahora: transmisión vertical aparte con {_vStream.EncoderId}{(_vStream.FellBack ? $" (respaldo: {_vStream.RequestedEncoderId} no arrancó)" : "")}";
        foreach (var (r, v) in new[] { (_recH, false), (_recV, true) })
            if (r != null)
                yield return $"Ahora: grabación {(v ? "vertical" : "horizontal")} con {r.EncoderId} {(r.SharesEncoder ? "(el de la transmisión)" : "(propio)")}{(r.FellBack ? $" (respaldo: {r.RequestedEncoderId} no arrancó)" : "")}";
    }

    public void StopDiagnostics(bool closing = false)
    {
        var d = Diagnostics;
        if (d == null || !d.IsRunning) return;
        d.Stop(EncoderLines().Select(l => "Al terminar — " + l), closing ? 1000 : 12000);
        AddActivity(L.F("s.diag.act.termino", d.FilePath), "ok");
        AppLog.Info($"Diagnóstico del codificador guardado: {d.FilePath} ({d.Samples} muestras)");
    }

    /// <summary>
    /// Lo mismo, para el botón de Ajustes: si las pruebas de OBS todavía corren (hasta 10 s al empezar), se esperan sin
    /// trabar la ventana (antes la app entera, vista previa incluida, se quedaba congelada mientras tanto).
    /// </summary>
    public async Task StopDiagnosticsAsync()
    {
        var d = Diagnostics;
        if (d == null || !d.IsRunning) return;
        if (!d.HardwareTests.IsCompleted) await Task.WhenAny(d.HardwareTests, Task.Delay(12000));
        // Mientras se esperaba pudo cerrarse la app (ya lo terminó) o empezar otro: entonces no se toca.
        if (ReferenceEquals(Diagnostics, d)) StopDiagnostics();
    }

    /// <summary>Una muestra (cada 5 s con el diagnóstico prendido). Fuera del hilo de la interfaz lo que es lento.</summary>
    async Task SampleDiagnosticsAsync(RenderStats render)
    {
        var d = Diagnostics;
        if (d == null) return;
        var outputs = new List<DiagOutput>();
        var main = _stream;
        if (main != null && LiveState != LiveState.Idle)
        {
            var st = await Task.Run(main.GetStats);
            double.TryParse(KbpsText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double kbps);
            outputs.Add(new DiagOutput(Format == OutputFormat.Vertical ? "transmisión vertical" : "transmisión horizontal",
                Describe(main.EncoderId, main.FellBack), kbps, st.DroppedFrames, st.TotalFrames));
        }
        var vs = _vStream;
        if (vs != null && VerticalState is not (VerticalLiveState.Off or VerticalLiveState.Failed))
        {
            var st = await Task.Run(vs.GetStats);
            double.TryParse(VerticalKbpsText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double kbps);
            uint? skipped = _vCanvas == null ? null : (await Task.Run(_vCanvas.GetVideoFrames)).Skipped;
            outputs.Add(new DiagOutput("transmisión vertical", Describe(vs.EncoderId, vs.FellBack), kbps, st.DroppedFrames, st.TotalFrames, skipped));
        }
        foreach (var (r, v) in new[] { (_recH, false), (_recV, true) })
        {
            if (r == null) continue;
            var st = await Task.Run(r.GetStats);
            outputs.Add(new DiagOutput($"grabación {(v ? "vertical" : "horizontal")}",
                Describe(r.EncoderId, r.FellBack) + (r.SharesEncoder ? " del stream" : " propio"), 0, st.DroppedFrames, st.TotalFrames));
        }
        var (cpu, g3, ge) = await Task.Run(d.Measure);
        string state = LiveState.ToString() + (VerticalState != VerticalLiveState.Off ? $" + vertical {VerticalState}" : "") + (RecordingOn ? " + grabando" : "") + (ClipsOn ? " + clips" : "");
        d.Add(new DiagSample(DateTime.Now, state, _appCpuPct, cpu, g3, ge, render.ActiveFps, render.LaggedFrames, render.SkippedFrames, render.TotalEncoded, outputs));
    }

    static string Describe(string id, bool fellBack) => $"{EncoderChoice.Friendly(id)} ({id}){(fellBack ? " [respaldo]" : "")}";
}
