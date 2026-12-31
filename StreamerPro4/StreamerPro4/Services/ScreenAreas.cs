using System.Runtime.InteropServices;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

/// <summary>Los monitores (su área de trabajo, sin la barra de tareas) y mover la ventana, en píxeles físicos.</summary>
public static class ScreenAreas
{
    /// <summary>El área de trabajo de cada monitor y cuál es la principal.</summary>
    public static (IReadOnlyList<PixelRect> Areas, int Primary) WorkAreas()
    {
        var list = new List<PixelRect>();
        int primary = 0;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfoW(h, ref mi))
            {
                if ((mi.dwFlags & 1) != 0) primary = list.Count; // MONITORINFOF_PRIMARY
                list.Add(new PixelRect(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top));
            }
            return true;
        }, IntPtr.Zero);
        return (list, primary);
    }

    public static PixelRect? WindowRect(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : null;

    public static void Move(IntPtr hwnd, PixelRect r) =>
        SetWindowPos(hwnd, IntPtr.Zero, r.X, r.Y, r.Width, r.Height, 0x0004 /* SWP_NOZORDER */ | 0x0010 /* SWP_NOACTIVATE */);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    /// <summary>La pantalla de ese punto sin la barra de tareas (píxeles).</summary>
    public static StreamerPro4.Core.LayoutRect WorkAreaAt(int x, int y)
    {
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(MonitorFromPoint(new POINT { X = x, Y = y }, 2 /* la más cercana */), ref mi)) return new(0, 0, 1920, 1080);
        return new(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right - mi.rcWork.Left, mi.rcWork.Bottom - mi.rcWork.Top);
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO mi);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
}
