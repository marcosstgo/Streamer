using System.Runtime.InteropServices;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>
/// El «Brillo del contenido SDR» que Windows usa en las pantallas con HDR (Configuración → Pantalla → HDR), en nits.
/// Con ese valor libobs convierte la captura HDR a la transmisión (que es SDR) y dibuja la vista previa: blanco de
/// Windows = blanco de la transmisión. Con un valor fijo distinto del de Windows la imagen sale más oscura o
/// sobreexpuesta (lo que se ve al compartir pantalla con HDR en Discord). Misma lectura que hace OBS
/// (libobs-d3d11 GetSdrMaxNits: DisplayConfigGetDeviceInfo SDR_WHITE_LEVEL × 80 / 1000).
/// Unas pocas llamadas a Windows (menos de 1 ms); solo al arrancar, al cambiar las pantallas o al volver a la app.
/// </summary>
public static class SdrWhite
{
    const int ERROR_INSUFFICIENT_BUFFER = 122, QDC_ONLY_ACTIVE_PATHS = 2, PathSize = 72, ModeSize = 64;
    const int GET_SOURCE_NAME = 1, GET_ADVANCED_COLOR_INFO = 9, GET_SDR_WHITE_LEVEL = 11;

    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint numPaths, byte[] paths, ref uint numModes, byte[] modes, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(byte[] packet);

    /// <summary>Lo que usa OBS Studio si no se sabe (Ajustes → Avanzado → «Nivel de blanco SDR»).</summary>
    public const float Default = 300f;

    /// <summary>
    /// Nivel de blanco SDR para la mezcla: el de la pantalla con HDR que se captura como Monitor (ver SdrLevels.Choose).
    /// null si ninguna está en HDR o Windows no respondió: entonces da igual (sin HDR libobs no lo usa).
    /// </summary>
    public static float? Read(IReadOnlyCollection<string> capturedMonitorIds)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            // Si una pantalla se conecta entre las dos llamadas, Windows contesta ERROR_INSUFFICIENT_BUFFER: se vuelve a pedir
            // el tamaño (como recomienda la documentación de QueryDisplayConfig), hasta 3 veces.
            uint np = 0, nm = 0;
            byte[] paths = Array.Empty<byte>(), modes = Array.Empty<byte>();
            int rc = ERROR_INSUFFICIENT_BUFFER;
            for (int intento = 0; intento < 3 && rc == ERROR_INSUFFICIENT_BUFFER; intento++)
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out np, out nm) != 0 || np == 0) return null;
                paths = new byte[np * PathSize];
                modes = new byte[nm * ModeSize];
                rc = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero);
            }
            if (rc != 0) return null;
            var levels = new List<(bool, float)>();
            for (int i = 0; i < np; i++)
            {
                // DISPLAYCONFIG_PATH_INFO: sourceInfo (20 bytes), luego targetInfo: adapterId (LUID, 8) e id (4).
                long luid = BitConverter.ToInt64(paths, i * PathSize + 20);
                uint id = BitConverter.ToUInt32(paths, i * PathSize + 28);
                var color = Packet(GET_ADVANCED_COLOR_INFO, 32, luid, id);
                if (DisplayConfigGetDeviceInfo(color) != 0) continue;
                bool hdr = (BitConverter.ToUInt32(color, 20) & 0x2) != 0; // advancedColorEnabled
                if (!hdr) continue;
                var white = Packet(GET_SDR_WHITE_LEVEL, 24, luid, id);
                if (DisplayConfigGetDeviceInfo(white) != 0) continue;
                float nits = BitConverter.ToUInt32(white, 20) * 80f / 1000f;
                // Nombre GDI («\\.\DISPLAY1») del origen de esta ruta, para saber si es una pantalla que se captura.
                var name = Packet(GET_SOURCE_NAME, 84, BitConverter.ToInt64(paths, i * PathSize), BitConverter.ToUInt32(paths, i * PathSize + 8));
                string gdi = DisplayConfigGetDeviceInfo(name) == 0 ? System.Text.Encoding.Unicode.GetString(name, 20, 64).TrimEnd('\0') : "";
                bool captured = gdi != "" && capturedMonitorIds.Any(m => DisplayProbe.SameDisplay(gdi, m));
                levels.Add((captured, nits));
            }
            return SdrLevels.Choose(levels);
        }
        catch (Exception ex) { AppLog.Warn($"No se pudo leer el brillo SDR de Windows ({ex.GetType().Name}: {ex.Message})"); return null; }
    }

    static byte[] Packet(int type, int size, long luid, uint id)
    {
        var p = new byte[size];
        BitConverter.TryWriteBytes(p.AsSpan(0), type);
        BitConverter.TryWriteBytes(p.AsSpan(4), size);
        BitConverter.TryWriteBytes(p.AsSpan(8), luid);
        BitConverter.TryWriteBytes(p.AsSpan(16), id);
        return p;
    }
}
