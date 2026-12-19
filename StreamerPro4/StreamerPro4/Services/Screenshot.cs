using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace StreamerPro4.Services;

/// <summary>
/// Captura de una ventana con PrintWindow(PW_RENDERFULLCONTENT): incluye lo que dibuja D3D11 (la vista previa de libobs),
/// que RenderTargetBitmap de WPF no ve.
/// </summary>
public static class Screenshot
{
    public static bool Save(Window window, string path)
    {
        var src = Capture(new WindowInteropHelper(window).Handle);
        return src != null && SavePng(src, path);
    }

    /// <summary>
    /// Igual que <see cref="Save"/>, pero después de que WPF dibuje lo último que cambió: PrintWindow toma el último
    /// cuadro presentado y, en el runner sin tarjeta (WARP), ese cuadro llega tarde (la captura salía un paso atrás).
    /// </summary>
    public static async Task<bool> SaveSettledAsync(Window window, string path)
    {
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        var tcs = new TaskCompletionSource();
        int frames = 0;
        EventHandler h = (_, _) => { if (++frames >= 4) tcs.TrySetResult(); };
        System.Windows.Media.CompositionTarget.Rendering += h;
        window.InvalidateVisual();
        await Task.WhenAny(tcs.Task, Task.Delay(2000));
        System.Windows.Media.CompositionTarget.Rendering -= h;
        await Task.Delay(700);
        return Save(window, path);
    }

    /// <summary>Captura una ventana con PrintWindow (incluye D3D11). null si no se pudo.</summary>
    public static BitmapSource? Capture(IntPtr hwnd)
    {
        try
        {
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return null;
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr bmp = CreateCompatibleBitmap(screen, w, h);
            IntPtr old = SelectObject(mem, bmp);
            bool ok = PrintWindow(hwnd, mem, 2 /* PW_RENDERFULLCONTENT */);
            SelectObject(mem, old);
            try
            {
                if (!ok) return null;
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                DeleteObject(bmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("captura de pantalla", ex);
            return null;
        }
    }

    /// <summary>
    /// Captura lo que se ve en la pantalla donde está una ventana (BitBlt con CAPTUREBLT): sirve para los menús y
    /// paneles emergentes con transparencia (ventanas «layered»), que PrintWindow no siempre dibuja.
    /// </summary>
    public static bool SaveScreenRegion(IntPtr hwnd, string path, int margin = 0)
    {
        try
        {
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return false;
            int x = r.Left - margin, y = r.Top - margin, w = r.Right - r.Left + 2 * margin, h = r.Bottom - r.Top + 2 * margin;
            if (w <= 0 || h <= 0) return false;
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr bmp = CreateCompatibleBitmap(screen, w, h);
            IntPtr old = SelectObject(mem, bmp);
            bool ok = BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020 /* SRCCOPY */ | 0x40000000 /* CAPTUREBLT */);
            SelectObject(mem, old);
            try
            {
                if (!ok) return false;
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                return SavePng(src, path);
            }
            finally
            {
                DeleteObject(bmp);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("captura de la pantalla", ex);
            return false;
        }
    }

    public static bool SavePng(BitmapSource src, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(src));
        enc.Save(fs);
        return true;
    }

    /// <summary>Esquina de arriba a la izquierda de una ventana relativa a otra (píxeles físicos).</summary>
    public static (int X, int Y, int W, int H) RectIn(IntPtr child, IntPtr parent)
    {
        if (!GetWindowRect(child, out var c) || !GetWindowRect(parent, out var p)) return (0, 0, 0, 0);
        return (c.Left - p.Left, c.Top - p.Top, c.Right - c.Left, c.Bottom - c.Top);
    }

    /// <summary>Color promedio (R, G, B) de un cuadrito de 5×5 alrededor de (x, y).</summary>
    public static (int R, int G, int B) AverageColor(BitmapSource src, int x, int y)
    {
        var conv = new FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        int x0 = Math.Clamp(x - 2, 0, conv.PixelWidth - 5), y0 = Math.Clamp(y - 2, 0, conv.PixelHeight - 5);
        var px = new byte[5 * 5 * 4];
        conv.CopyPixels(new Int32Rect(x0, y0, 5, 5), px, 5 * 4, 0);
        int r = 0, g = 0, b = 0;
        for (int i = 0; i < 25; i++) { b += px[i * 4]; g += px[i * 4 + 1]; r += px[i * 4 + 2]; }
        return (r / 25, g / 25, b / 25);
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
}
