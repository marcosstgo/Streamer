using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StreamerPro4.Services;

/// <summary>
/// Emojis a color. WPF solo los sabe pintar de un color; Windows sí tiene los de color (Direct2D). Cada emoji se pinta una vez y
/// se guarda. Si Windows no puede, devuelve null y sale como letra.
/// </summary>
public static unsafe class EmojiArt
{
    const int MaxKept = 400;
    static readonly ConcurrentDictionary<(string, int), BitmapSource?> Kept = new();
    static readonly object Lock = new();
    static IntPtr _d2d, _dwrite, _wic;
    static bool _failed;

    public static bool Is(string element)
    {
        foreach (var r in element.EnumerateRunes())
            if (r.Value is 0xFE0F or 0x20E3 or (>= 0x1F000 and <= 0x1FAFF) or (>= 0x2600 and <= 0x27BF) or (>= 0x2B05 and <= 0x2B55) or 0x231A or 0x231B or 0x23F0 or 0x23F3) return true;
        return false;
    }

    /// <param name="px">Lado del cuadro, en píxeles.</param>
    public static BitmapSource? Get(string emoji, int px)
    {
        if (_failed || px is < 4 or > 512) return null;
        if (Kept.TryGetValue((emoji, px), out var b)) return b;
        lock (Lock)
        {
            try { b = emoji == PuertoRico ? Flag(px) : Draw(emoji, px); }
            catch (Exception ex) { _failed = true; AppLog.Warn($"[chat] sin emojis a color: {ex.Message}"); return null; }
        }
        if (Kept.Count >= MaxKept) Kept.Clear();
        return Kept[(emoji, px)] = b;
    }

    /// <summary>Windows no trae banderas entre sus emojis (salen dos letras). Esta se dibuja aquí.</summary>
    const string PuertoRico = "\U0001F1F5\U0001F1F7";

    static BitmapSource Flag(int px)
    {
        static Brush C(byte r, byte g, byte b) { var c = new SolidColorBrush(Color.FromRgb(r, g, b)); c.Freeze(); return c; }
        static Geometry Shape(params System.Windows.Point[] p)
        {
            var g = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var c = g.Open()) { c.BeginFigure(p[0], true, true); c.PolyLineTo(p[1..], true, false); }
            g.Freeze();
            return g;
        }
        double w = px * .94, h = w * 2 / 3, x = (px - w) / 2, y = (px - h) / 2, t = h * .866;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new System.Windows.Rect(x, y, w, h), px * .06, px * .06));
            for (int i = 0; i < 5; i++) dc.DrawRectangle(i % 2 == 0 ? C(237, 28, 46) : Brushes.White, null, new System.Windows.Rect(x, y + h * i / 5, w, h / 5 + .5));
            dc.DrawGeometry(C(9, 104, 224), null, Shape(new(x, y), new(x + t, y + h / 2), new(x, y + h)));
            var star = Enumerable.Range(0, 10).Select(i => (A: -Math.PI / 2 + i * Math.PI / 5, R: h * (i % 2 == 0 ? .19 : .073)))
                .Select(p => new System.Windows.Point(x + t / 3 + Math.Cos(p.A) * p.R, y + h / 2 + Math.Sin(p.A) * p.R)).ToArray();
            dc.DrawGeometry(Brushes.White, null, Shape(star));
        }
        var b = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }

    static BitmapSource Draw(string text, int px)
    {
        Ready();
        IntPtr bitmap = IntPtr.Zero, target = IntPtr.Zero, format = IntPtr.Zero, brush = IntPtr.Zero;
        try
        {
            var pbgra = new Guid("6fddc324-4e03-4bfe-b185-3d77768dc910");
            Check(((delegate* unmanaged<IntPtr, uint, uint, Guid*, int, IntPtr*, int>)Fn(_wic, 17))(_wic, (uint)px, (uint)px, &pbgra, 1, &bitmap));
            var props = new TargetProps { Type = 1, Format = 87, Alpha = 1, DpiX = 96, DpiY = 96 }; // software; BGRA premultiplicado
            Check(((delegate* unmanaged<IntPtr, IntPtr, TargetProps*, IntPtr*, int>)Fn(_d2d, 13))(_d2d, bitmap, &props, &target));
            fixed (char* family = "Segoe UI Emoji") fixed (char* locale = "es")
                Check(((delegate* unmanaged<IntPtr, char*, IntPtr, int, int, int, float, char*, IntPtr*, int>)Fn(_dwrite, 15))(_dwrite, family, IntPtr.Zero, 400, 0, 5, px * .74f, locale, &format));
            ((delegate* unmanaged<IntPtr, int, int>)Fn(format, 3))(format, 2); // centrado a lo ancho
            ((delegate* unmanaged<IntPtr, int, int>)Fn(format, 4))(format, 2); // y a lo alto
            float* white = stackalloc float[4] { 1, 1, 1, 1 };
            Check(((delegate* unmanaged<IntPtr, float*, IntPtr, IntPtr*, int>)Fn(target, 8))(target, white, IntPtr.Zero, &brush));
            float* rect = stackalloc float[4] { 0, 0, px, px };
            float* clear = stackalloc float[4] { 0, 0, 0, 0 };
            ((delegate* unmanaged<IntPtr, void>)Fn(target, 48))(target);
            ((delegate* unmanaged<IntPtr, float*, void>)Fn(target, 47))(target, clear);
            ((delegate* unmanaged<IntPtr, int, void>)Fn(target, 34))(target, 2); // borde suave sin colores
            fixed (char* s = text)
                ((delegate* unmanaged<IntPtr, char*, uint, IntPtr, float*, IntPtr, int, int, void>)Fn(target, 27))(target, s, (uint)text.Length, format, rect, brush, 4, 0); // 4 = letras de color
            Check(((delegate* unmanaged<IntPtr, ulong*, ulong*, int>)Fn(target, 49))(target, null, null));
            var data = new byte[px * px * 4];
            fixed (byte* p = data)
                Check(((delegate* unmanaged<IntPtr, IntPtr, uint, uint, byte*, int>)Fn(bitmap, 7))(bitmap, IntPtr.Zero, (uint)px * 4, (uint)data.Length, p));
            var done = BitmapSource.Create(px, px, 96, 96, PixelFormats.Pbgra32, null, data, px * 4);
            done.Freeze();
            return done;
        }
        finally { Release(brush); Release(format); Release(target); Release(bitmap); }
    }

    static void Ready()
    {
        if (_wic != IntPtr.Zero) return;
        var d2dId = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
        var writeId = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
        var wicClass = new Guid("cacaf262-9370-4615-a13b-9f5539da4c0a");
        var wicId = new Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
        if (_d2d == IntPtr.Zero) Check(D2D1CreateFactory(1, ref d2dId, IntPtr.Zero, out _d2d)); // 1 = desde cualquier hilo
        if (_dwrite == IntPtr.Zero) Check(DWriteCreateFactory(0, ref writeId, out _dwrite));
        Check(CoCreateInstance(ref wicClass, IntPtr.Zero, 1, ref wicId, out _wic));
    }

    static IntPtr Fn(IntPtr com, int index) => (*(IntPtr**)com)[index];
    static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    static void Release(IntPtr p) { if (p != IntPtr.Zero) Marshal.Release(p); }

    [StructLayout(LayoutKind.Sequential)]
    struct TargetProps { public int Type, Format, Alpha; public float DpiX, DpiY; public int Usage, MinLevel; }

    [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int type, ref Guid id, IntPtr options, out IntPtr factory);
    [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int type, ref Guid id, out IntPtr factory);
    [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid cls, IntPtr outer, int context, ref Guid id, out IntPtr obj);
}
