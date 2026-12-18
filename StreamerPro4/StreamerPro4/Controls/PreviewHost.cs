using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace StreamerPro4.Controls;

/// <summary>
/// Ventana Win32 hija donde libobs dibuja la vista previa con D3D11 (obs_display).
/// WPF no puede pintar encima de ella (problema de «airspace»): todo lo demás va alrededor.
/// El tamaño se reporta en píxeles físicos (el proceso es Per-Monitor DPI Aware v2).
/// </summary>
public sealed class PreviewHost : HwndHost
{
    const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000;
    const int WM_SIZE = 0x0005, WM_ERASEBKGND = 0x0014;
    const string ClassName = "StreamerPro4Preview";
    static bool _registered;
    static IntPtr _brush;

    IntPtr _hwnd;

    /// <summary>La ventana existe: (hwnd, ancho, alto) en píxeles físicos.</summary>
    public event Action<IntPtr, int, int>? Ready;
    /// <summary>Cambió de tamaño (píxeles físicos).</summary>
    public event Action<int, int>? Resized;
    /// <summary>Se va a destruir: hay que soltar el obs_display antes.</summary>
    public event Action? Destroying;

    public IntPtr Hwnd => _hwnd;

    /// <summary>Color de fondo mientras libobs no ha dibujado (0xRRGGBB).</summary>
    public static uint BackgroundRgb { get; set; } = 0x07090D;

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        EnsureClass();
        _hwnd = CreateWindowExW(0, ClassName, "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | WS_CLIPSIBLINGS,
            0, 0, 16, 9, hwndParent.Handle, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) throw new InvalidOperationException($"CreateWindowEx falló ({Marshal.GetLastWin32Error()})");
        Dispatcher.BeginInvoke(() =>
        {
            var (w, h) = ClientSize();
            Ready?.Invoke(_hwnd, w, h);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
        return new HandleRef(this, _hwnd);
    }

    public (int W, int H) ClientSize()
    {
        if (_hwnd == IntPtr.Zero || !GetClientRect(_hwnd, out var r)) return (0, 0);
        return (r.Right - r.Left, r.Bottom - r.Top);
    }

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_SIZE:
                long lp = lParam.ToInt64();
                Resized?.Invoke((int)(lp & 0xFFFF), (int)((lp >> 16) & 0xFFFF));
                break;
            case WM_ERASEBKGND:
                // libobs pinta todo el área: no borrar evita el parpadeo al cambiar de tamaño.
                handled = true;
                return new IntPtr(1);
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        try { Destroying?.Invoke(); } catch { }
        DestroyWindow(hwnd.Handle);
        _hwnd = IntPtr.Zero;
    }

    static void EnsureClass()
    {
        if (_registered) return;
        uint c = BackgroundRgb;
        _brush = CreateSolidBrush(((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF)); // COLORREF = 0x00BBGGRR
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            style = 0x0020 | 0x0002 | 0x0001, // CS_OWNDC | CS_HREDRAW | CS_VREDRAW
            lpfnWndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
            hInstance = GetModuleHandleW(null),
            hbrBackground = _brush,
            lpszClassName = ClassName,
        };
        if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410) // 1410 = ya existe
            throw new InvalidOperationException($"RegisterClassEx falló ({Marshal.GetLastWin32Error()})");
        _registered = true;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(int exStyle, string className, string windowName, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32", SetLastError = true)]
    static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32")]
    static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("gdi32")]
    static extern IntPtr CreateSolidBrush(uint color);
}
