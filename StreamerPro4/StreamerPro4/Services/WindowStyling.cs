using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace StreamerPro4.Services;

/// <summary>Borde oscuro, esquinas redondeadas (Windows 11) y color del marco igual al tema.</summary>
public static class WindowStyling
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34, DWMWA_CAPTION_COLOR = 35;

    public static void ApplyDark(Window w)
    {
        try
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int on = 1, round = 2, border = 0x003A2A23 /* #232A3A en COLORREF */, caption = 0x001E1511 /* #11151E */;
            DwmSetWindowAttribute(h, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, 4);
            DwmSetWindowAttribute(h, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
            DwmSetWindowAttribute(h, DWMWA_BORDER_COLOR, ref border, 4);
            DwmSetWindowAttribute(h, DWMWA_CAPTION_COLOR, ref caption, 4);
        }
        catch { /* Windows 10 viejo: sin efecto */ }
    }

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
