using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Corillo va por RTMPS (puerto 1936) de fábrica. Si al ARRANCAR no conecta (código −2 de libobs, p. ej. una red que
/// bloquea el 1936), se reintenta UNA vez por RTMP normal (1935) y se dice claro: aviso arriba (no modal), actividad y
/// registro, nunca con la clave. Solo antes de salir en vivo: si se cae después, reconecta libobs como siempre.
/// El respaldo es RTMP, así que no se encadena otro (<see cref="StreamTarget.CorilloRtmpFallback"/> da null).
/// </summary>
public partial class StudioViewModel
{
    /// <summary>Código de parada de libobs cuando no pudo conectar al servidor (OBS_OUTPUT_CONNECT_FAILED).</summary>
    public const int ConnectFailedCode = -2;

    /// <summary>Respaldos RTMPS → RTMP de esta sesión («Transmisión: rtmps://… → rtmp://…»), para el autotest y el diagnóstico.</summary>
    public List<string> CorilloRtmpFallbacks { get; } = new();

    /// <summary>Servidor por el que salió la principal la última vez (sin la clave).</summary>
    public string? PrimaryServer => _primaryReq?.Server;

    /// <summary>
    /// La salida principal no conectó al arrancar y era el RTMPS de Corillo: se reintenta una vez por RTMP.
    /// true = se encargó; false = no aplica (se cae como siempre).
    /// </summary>
    bool TryCorilloRtmpFallback(StreamEvent ev, ObsStream stream)
    {
        if (ev.Code != ConnectFailedCode || _liveSince.HasValue || LiveState != LiveState.Connecting || _primaryReq == null) return false;
        string? rtmp = StreamTarget.CorilloRtmpFallback(_primaryReq.Server);
        if (rtmp == null) return false;
        var req = _primaryReq with { Server = rtmp };
        string output = OutputName(req);
        NoteRtmpFallback(output, _primaryReq.Server, rtmp, stream.ReadLastError());
        int session = _liveSession;
        _primaryRescueBusy = true;
        _ = Task.Run(() => session == _liveSession && stream.Start(req)).ContinueWith(t =>
        {
            void After()
            {
                _primaryRescueBusy = false;
                bool ok = t.Status == TaskStatus.RanToCompletion && t.Result;
                if (session != _liveSession || LiveState is LiveState.Idle or LiveState.Stopping)
                {
                    if (ok && LiveState is LiveState.Idle or LiveState.Stopping)
                    { _ = Task.Run(stream.Stop); AppLog.Info("Respaldo RTMP: se terminó la transmisión mientras reconectaba; paro la salida nueva"); }
                    return;
                }
                if (ok)
                {
                    _primaryReq = req;
                    EncoderText = EncoderChoice.Friendly(stream.EncoderId);
                    if (req.Canvas != null) VerticalEncoderText = EncoderText;
                    AppLog.Info($"Respaldo RTMP: conectando a {rtmp}");
                }
                else
                {
                    AppLog.Error($"Respaldo RTMP: tampoco arrancó ({stream.LastError})");
                    if (ReferenceEquals(_stream, stream) && LiveState == LiveState.Connecting)
                        OnPrimaryDropped(new StreamEvent(StreamEventKind.Stopped, ev.Code, DateTime.Now), stream);
                }
            }
            if (System.Windows.Application.Current?.Dispatcher is { } d) d.BeginInvoke(After); else After();
        });
        return true;
    }

    /// <summary>Lo mismo para el vertical aparte de Corillo («canal_v»): no conectó al arrancar → una vez por RTMP.</summary>
    async Task<bool> TryCorilloRtmpFallbackVerticalAsync(StreamEvent ev, ObsStream stream)
    {
        if (ev.Code != ConnectFailedCode || VerticalState != VerticalLiveState.Connecting || _verticalReq == null) return false;
        string? rtmp = StreamTarget.CorilloRtmpFallback(_verticalReq.Server);
        if (rtmp == null) return false;
        var req = _verticalReq with { Server = rtmp };
        NoteRtmpFallback(L.T("s.cod.salida.v"), _verticalReq.Server, rtmp, stream.ReadLastError());
        int session = _liveSession;
        await Task.Run(stream.Stop);
        // Si se pidió TERMINAR mientras se paraba la salida RTMPS, no se arranca el respaldo (hallazgo de Codex en #15).
        if (session != _liveSession || LiveState is LiveState.Idle or LiveState.Stopping)
        {
            AppLog.Info("Respaldo RTMP del vertical: se terminó la transmisión antes de reintentar; no lo arranco");
            return true;
        }
        await StartVerticalAlongsideAsync(req);
        // Y si se terminó mientras arrancaba, el vertical nuevo no se queda prendido solo (igual que TryRescueVerticalAsync).
        if (LiveState is LiveState.Idle or LiveState.Stopping) await StopVerticalAsync();
        else if (session != _liveSession) AppLog.Info("Respaldo RTMP del vertical: empezó otra transmisión mientras reconectaba; el vertical queda con ella");
        return true;
    }

    void NoteRtmpFallback(string output, string from, string to, string? detail)
    {
        string msg = L.F("s.rtmps.respaldo", output);
        CorilloRtmpFallbacks.Add($"{output}: {from} → {to}");
        AddActivity(msg, "warn");
        Banner = msg;
        // Solo servidores (sin canal ni clave): el detalle de libobs puede traer la dirección, pasa por el redactor del registro.
        AppLog.Warn($"RTMPS no conectó ({output}: {from}{(string.IsNullOrWhiteSpace(detail) ? "" : $", {detail}")}); reintento UNA vez por RTMP sin cifrar: {to}");
        Diagnostics?.Write($"  RESPALDO RTMP: {output}: {from} no conectó; reintento por {to}");
    }
}
