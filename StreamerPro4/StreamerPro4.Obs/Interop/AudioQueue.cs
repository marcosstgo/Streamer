using System.Runtime.InteropServices;

namespace StreamerPro4.Obs.Interop;

/// <summary>
/// La cola de audio de Windows (RTWorkQ.dll). El módulo win-wasapi de OBS atiende el micrófono y el audio del sistema con
/// ella si la encuentra cargada, pero no la prende: eso lo hace el programa OBS al abrir (obs-main.cpp). Sin esto dependía
/// de que otro componente (Media Foundation) la tuviera prendida: si la apagaba justo al arrancar, el micrófono fallaba con
/// C00D3E85 y no entraba más hasta reabrir la app.
/// </summary>
static class AudioQueue
{
    [DllImport("RTWorkQ.dll")] static extern int RtwqStartup();
    [DllImport("RTWorkQ.dll")] static extern int RtwqShutdown();

    static bool _on;

    /// <summary>Antes de cargar los módulos de OBS. Devuelve el HRESULT (0 = bien).</summary>
    public static int Start()
    {
        if (_on) return 0;
        try
        {
            int hr = RtwqStartup();
            _on = hr >= 0;
            return hr;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return ex.HResult; }
    }

    /// <summary>Después de obs_shutdown.</summary>
    public static void Stop()
    {
        if (!_on) return;
        _on = false;
        RtwqShutdown();
    }
}
