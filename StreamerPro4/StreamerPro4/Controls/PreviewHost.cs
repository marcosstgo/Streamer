using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace StreamerPro4.Controls;

/// <summary>
/// Ventana Win32 hija donde libobs dibuja la vista previa con D3D11 (obs_display).
/// WPF no puede pintar encima de ella (problema de «airspace»): todo lo demás va alrededor.
/// El tamaño se reporta en píxeles físicos (el proceso es Per-Monitor DPI Aware v2).
/// </summary>
public enum PreviewCursor { Arrow, Move, SizeNwse, SizeNesw, Hand, SizeWe, SizeNs }

public sealed class PreviewHost : HwndHost
{
    const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000;
    const int WM_SIZE = 0x0005, WM_ERASEBKGND = 0x0014, WM_SETCURSOR = 0x0020, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201,
        WM_LBUTTONUP = 0x0202, WM_MOUSELEAVE = 0x02A3, WM_CAPTURECHANGED = 0x0215, WM_RBUTTONUP = 0x0205, WM_MOUSEWHEEL = 0x020A;
    const int MK_SHIFT = 0x0004, MK_CONTROL = 0x0008;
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

    /// <summary>Ratón en la vista previa (píxeles físicos de la ventana, ¿Shift?).</summary>
    public event Action<int, int, bool>? PointerDown;
    public event Action<int, int, bool>? PointerMove;
    public event Action<int, int, bool>? PointerUp;
    public event Action? PointerLeave;
    /// <summary>
    /// Windows le quitó el ratón a la vista previa con el botón todavía apretado (Alt+Tab, la tecla Windows, una ventana
    /// que sale): el botón se suelta en otro lado y aquí nunca llega el «soltar».
    /// </summary>
    public event Action? CaptureLost;
    bool _captured;
    /// <summary>Rueda del ratón (píxeles de la ventana, delta: 120 por paso, positivo = hacia adelante).</summary>
    public event Action<int, int, int>? Wheel;
    /// <summary>Clic derecho (para el menú de la fuente).</summary>
    public event Action<int, int>? ContextRequested;

    /// <summary>Qué flecha del ratón se ve en la vista previa.</summary>
    public PreviewCursor PointerCursor { get; set; } = PreviewCursor.Arrow;
    /// <summary>¿Se apretó con Ctrl? (el último clic; en el vertical, Ctrl + arrastrar hace lo contrario de lo escogido: mover el cuadro o la imagen).</summary>
    public bool CtrlDown { get; set; }
    /// <summary>¿Se apretó con Alt? (el último clic; Alt + arrastrar mueve el encuadre dentro de la forma)</summary>
    public bool AltDown { get; set; }
    bool _tracking;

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
            case WM_LBUTTONDOWN:
            {
                var (x, y) = Point(lParam);
                SetCapture(hwnd);
                _captured = true;
                CtrlDown = (wParam.ToInt64() & MK_CONTROL) != 0;
                AltDown = GetKeyState(0x12) < 0; // VK_MENU
                PointerDown?.Invoke(x, y, (wParam.ToInt64() & MK_SHIFT) != 0);
                handled = true;
                return IntPtr.Zero;
            }
            case WM_MOUSEMOVE:
            {
                if (!_tracking)
                {
                    var tme = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 0x00000002, hwndTrack = hwnd };
                    _tracking = TrackMouseEvent(ref tme);
                }
                var (x, y) = Point(lParam);
                PointerMove?.Invoke(x, y, (wParam.ToInt64() & MK_SHIFT) != 0);
                handled = true;
                return IntPtr.Zero;
            }
            case WM_LBUTTONUP:
            {
                var (x, y) = Point(lParam);
                _captured = false; // antes de soltar: ReleaseCapture manda WM_CAPTURECHANGED aquí mismo
                ReleaseCapture();
                PointerUp?.Invoke(x, y, (wParam.ToInt64() & MK_SHIFT) != 0);
                handled = true;
                return IntPtr.Zero;
            }
            case WM_MOUSEWHEEL:
            {
                // Viene con coordenadas de pantalla.
                var pt = new POINT { X = (short)(lParam.ToInt64() & 0xFFFF), Y = (short)((lParam.ToInt64() >> 16) & 0xFFFF) };
                ScreenToClient(hwnd, ref pt);
                Wheel?.Invoke(pt.X, pt.Y, (short)((wParam.ToInt64() >> 16) & 0xFFFF));
                handled = true;
                return IntPtr.Zero;
            }
            case WM_RBUTTONUP:
            {
                var (x, y) = Point(lParam);
                ContextRequested?.Invoke(x, y);
                handled = true;
                return IntPtr.Zero;
            }
            case WM_CAPTURECHANGED:
                // lParam = la ventana que se queda con el ratón. Si no somos nosotros y el botón seguía apretado, el
                // arrastre se acaba aquí (si no, la fuente se quedaría pegada al ratón sin apretar nada).
                if (_captured && lParam != hwnd)
                {
                    _captured = false;
                    CaptureLost?.Invoke();
                }
                break;
            case WM_MOUSELEAVE:
                _tracking = false;
                PointerLeave?.Invoke();
                break;
            case WM_SETCURSOR:
                if ((lParam.ToInt64() & 0xFFFF) == 1) // HTCLIENT
                {
                    SetCursor(LoadCursorW(IntPtr.Zero, PointerCursor switch
                    {
                        PreviewCursor.Move => 32646,     // IDC_SIZEALL
                        PreviewCursor.SizeNwse => 32642, // IDC_SIZENWSE
                        PreviewCursor.SizeNesw => 32643, // IDC_SIZENESW
                        PreviewCursor.Hand => 32649,     // IDC_HAND
                        PreviewCursor.SizeWe => 32644,   // IDC_SIZEWE
                        PreviewCursor.SizeNs => 32645,   // IDC_SIZENS
                        _ => 32512,                      // IDC_ARROW
                    }));
                    handled = true;
                    return new IntPtr(1);
                }
                break;
            case WM_ERASEBKGND:
                // Al abrir, libobs todavía no dibuja aquí: sin esto se quedaba a la vista lo que había detrás de la ventana.
                if (Drawn?.Invoke() != true)
                {
                    PaintWaiting(hwnd, wParam);
                    handled = true;
                    return new IntPtr(1);
                }
                // libobs pinta todo el área: no borrar evita el parpadeo al cambiar de tamaño.
                handled = true;
                return new IntPtr(1);
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    /// <summary>¿Ya hay un obs_display dibujando en esta ventana? Mientras no, el fondo lo pinta ella misma.</summary>
    public Func<bool>? Drawn { get; set; }
    /// <summary>Lo que dice mientras tanto.</summary>
    public string WaitingText { get; set; } = "";

    void PaintWaiting(IntPtr hwnd, IntPtr hdc)
    {
        if (!GetClientRect(hwnd, out var r)) return;
        FillRect(hdc, ref r, _brush);
        if (WaitingText.Length == 0) return;
        int size = (int)Math.Round(14 * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleY);
        IntPtr font = CreateFontW(-size, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI"); // 5 = CLEARTYPE_QUALITY
        IntPtr old = SelectObject(hdc, font);
        SetBkMode(hdc, 1); // TRANSPARENT
        SetTextColor(hdc, 0x00A8A09A); // 0x00BBGGRR
        DrawTextW(hdc, WaitingText, -1, ref r, 0x1 | 0x4 | 0x20 | 0x800); // centrado, una línea, sin «&»
        SelectObject(hdc, old);
        DeleteObject(font);
    }

    /// <summary>Para el autotest: el color (0x00BBGGRR) que deja en una esquina al borrar el fondo, sobre un lienzo blanco.</summary>
    public uint EraseColorForTest()
    {
        IntPtr screen = GetDC(IntPtr.Zero), dc = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, 8, 8), old = SelectObject(dc, bmp);
        SetPixel(dc, 1, 1, 0xFFFFFF);
        SendMessageW(_hwnd, WM_ERASEBKGND, dc, IntPtr.Zero);
        uint c = GetPixel(dc, 1, 1);
        SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
        return c;
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        try { Destroying?.Invoke(); } catch { }
        DestroyWindow(hwnd.Handle);
        _hwnd = IntPtr.Zero;
    }

    static (int X, int Y) Point(IntPtr lParam)
    {
        long lp = lParam.ToInt64();
        return ((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
    }

    /// <summary>
    /// La ventana principal pasa aquí la rueda que le llega cuando el ratón está encima de la vista previa (Windows manda
    /// la rueda a la ventana con el foco, no siempre a la que está debajo del ratón). Coordenadas de pantalla.
    /// true si estaba encima.
    /// </summary>
    public bool ForwardWheel(int screenX, int screenY, int delta)
    {
        if (_hwnd == IntPtr.Zero || !IsWindowVisible(_hwnd)) return false;
        var pt = new POINT { X = screenX, Y = screenY };
        if (WindowFromPoint(pt) != _hwnd) return false;
        ScreenToClient(_hwnd, ref pt);
        Wheel?.Invoke(pt.X, pt.Y, delta);
        return true;
    }

    /// <summary>Para el autotest: la rueda en un punto de la ventana.</summary>
    public void SimulateWheel(int x, int y, int delta) => Wheel?.Invoke(x, y, delta);

    /// <summary>Cambia la flecha ya (sin esperar a que el ratón se mueva).</summary>
    public void ApplyCursor()
    {
        if (_hwnd == IntPtr.Zero) return;
        SetCursor(LoadCursorW(IntPtr.Zero, PointerCursor switch
        {
            PreviewCursor.Move => 32646, PreviewCursor.SizeNwse => 32642, PreviewCursor.SizeNesw => 32643, PreviewCursor.Hand => 32649, PreviewCursor.SizeWe => 32644, PreviewCursor.SizeNs => 32645, _ => 32512,
        }));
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
    struct TRACKMOUSEEVENT { public uint cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }
    [DllImport("user32")] static extern bool ScreenToClient(IntPtr hwnd, ref POINT pt);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern short GetKeyState(int key);
    [DllImport("user32")] static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT tme);
    [DllImport("user32")] static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32")] static extern bool ReleaseCapture();
    [DllImport("user32")] static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32")] static extern IntPtr LoadCursorW(IntPtr instance, int id);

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
    [DllImport("user32")] static extern int FillRect(IntPtr hdc, ref RECT r, IntPtr brush);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int DrawTextW(IntPtr hdc, string text, int count, ref RECT r, uint format);
    [DllImport("gdi32", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFontW(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32")] static extern uint SetTextColor(IntPtr hdc, uint color);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int w, int h);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32")] static extern uint GetPixel(IntPtr hdc, int x, int y);
    [DllImport("gdi32")] static extern uint SetPixel(IntPtr hdc, int x, int y, uint color);
    [DllImport("user32")] static extern IntPtr SendMessageW(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
}
