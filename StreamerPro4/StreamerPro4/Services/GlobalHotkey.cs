using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace StreamerPro4.Services;

/// <summary>
/// Una tecla global de Windows (funciona con el juego en primer plano) en una ventana de solo mensajes propia: no toca
/// la ventana principal. Solo existe mientras se usa (Register/Dispose): con los clips apagados no se roba ninguna tecla
/// (la de marcar, solo en vivo o grabando).
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    const int WM_HOTKEY = 0x0312, Id = 0x5350; // «SP»
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    HwndSource? _src;
    bool _registered;
    readonly Action _pressed;

    GlobalHotkey(Action pressed) { _pressed = pressed; }

    /// <summary>Registra la tecla; null si otro programa ya la tiene.</summary>
    public static GlobalHotkey? Register(uint modifiers, uint vk, Action pressed, string name = "sp4-tecla-clip")
    {
        var h = new GlobalHotkey(pressed);
        var p = new HwndSourceParameters(name) { ParentWindow = new IntPtr(-3), WindowStyle = 0 }; // HWND_MESSAGE
        h._src = new HwndSource(p);
        h._src.AddHook(h.Hook);
        if (!RegisterHotKey(h._src.Handle, Id, modifiers | MOD_NOREPEAT, vk))
        {
            AppLog.Warn($"Tecla global: no se pudo registrar (error {Marshal.GetLastWin32Error()})");
            h.Dispose();
            return null;
        }
        h._registered = true;
        return h;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == Id)
        {
            handled = true;
            try { _pressed(); } catch (Exception ex) { AppLog.Error("tecla global", ex); }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_src == null) return;
        if (_registered) UnregisterHotKey(_src.Handle, Id);
        _registered = false;
        _src.RemoveHook(Hook);
        _src.Dispose();
        _src = null;
    }
}
