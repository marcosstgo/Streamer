namespace StreamerPro4.Core;

/// <summary>Cómo va la conexión con una plataforma, como las barritas de OBS. Off = no se está transmitiendo.</summary>
public enum SignalLevel { Off, Disconnected, Bad, Mediocre, Good, Excellent }

/// <summary>
/// La cuenta de OBS (frontend/widgets/OBSBasicStatusBar.cpp, UpdateDroppedFrames), una vez por segundo: qué tan llena está la
/// cola de lo que falta por enviar (0 a 1), promediada cada 4 medidas y con los mismos límites.
/// </summary>
public sealed class SignalWatch
{
    const int Window = 4;
    /// <summary>Entre un aviso y otro de la misma conexión.</summary>
    public const double NoticeSeconds = 60;

    float _last, _sum;
    int _count;
    bool _first = true;
    double _noticed = double.NegativeInfinity;
    public SignalLevel Level { get; private set; } = SignalLevel.Off;

    /// <summary>true = se acaba de poner mala y toca avisar.</summary>
    public bool Add(float congestion, bool reconnecting, double now)
    {
        if (reconnecting)
        {
            Level = SignalLevel.Disconnected;
            (_sum, _count, _first, _last) = (0, 0, true, 0);
            return false;
        }
        float avg = Math.Clamp(Math.Max(congestion, (congestion + _last) * 0.5f), 0, 1);
        _last = congestion;
        if (_count >= Window) { avg = _sum / _count; (_sum, _count) = (0, 0); }
        else { _sum += avg; _count++; if (!_first) return false; }
        _first = false;
        var before = Level;
        Level = avg <= 0.0001f ? SignalLevel.Excellent : avg <= 0.3333f ? SignalLevel.Good : avg <= 0.6667f ? SignalLevel.Mediocre : SignalLevel.Bad;
        if (Level != SignalLevel.Bad || before == SignalLevel.Bad || now - _noticed < NoticeSeconds) return false;
        _noticed = now;
        return true;
    }
}
