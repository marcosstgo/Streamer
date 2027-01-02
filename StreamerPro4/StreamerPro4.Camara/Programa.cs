using System.Diagnostics;
using System.Runtime.InteropServices;

namespace StreamerPro4.Camara;

/// <summary>
/// sp4-camara.exe &lt;canal&gt; &lt;bytes&gt; &lt;pid de la app&gt; &lt;cámara&gt; &lt;ancho&gt; &lt;alto&gt; &lt;fps&gt; [falla]
/// Códigos de salida: 0 pidieron parar o se fue la app; 2 no abrió la cámara.
/// sp4-camara.exe lista | nombres | modos &lt;cámara&gt;: las cámaras (id, nombre) y lo que ofrece una (ancho, alto, fps, formato), con tabuladores.
/// «sintetica» como cámara hace sus propios cuadros (pruebas). [falla] = memoria:N, monton:N, congela:N, basura:N, mentira:N.
/// </summary>
static unsafe class Programa
{
    [DllImport("kernel32")] static extern uint SetErrorMode(uint m);
    [DllImport("kernel32")] static extern int WerSetFlags(uint f);
    [DllImport("user32")] static extern uint MsgWaitForMultipleObjects(uint n, IntPtr* h, int todos, uint ms, uint que);
    [DllImport("user32")] static extern int PeekMessageW(byte* msg, IntPtr w, uint a, uint b, uint quitar);
    [DllImport("user32")] static extern int TranslateMessage(byte* msg);
    [DllImport("user32")] static extern IntPtr DispatchMessageW(byte* msg);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32")] static extern int TerminateProcess(nint h, uint code);
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("kernel32")] static extern IntPtr GetProcessHeap();
    [DllImport("kernel32")] static extern IntPtr HeapAlloc(IntPtr h, uint f, nuint n);
    [DllImport("kernel32")] static extern int HeapFree(IntPtr h, uint f, IntPtr p);

    [STAThread]
    static int Main(string[] a)
    {
        // Que un fallo no abra ventanas de Windows encima del juego, pero que Windows sí anote qué archivo falló (va en el informe).
        SetErrorMode(0x8001);
        WerSetFlags(0x21); // sin ventana y sin guardar la memoria
        if (a.Length is 1 or 2)
        {
            using var sale = new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false));
            if (a[0] is "lista" or "nombres") foreach (var (id, nombre) in CamaraDirectShow.Lista(a[0] == "nombres")) sale.WriteLine($"{id}\t{nombre}");
            else if (a.Length == 2 && a[0] == "modos")
                foreach (var m in CamaraDirectShow.Modos(a[1])) sale.WriteLine(FormattableString.Invariant($"{m.W}\t{m.H}\t{m.Fps:0.###}\t{(int)m.F}"));
            return 0;
        }
        using var canal = Canal.Abrir(a[0], long.Parse(a[1]));
        Process app;
        try { app = Process.GetProcessById(int.Parse(a[2])); } catch (ArgumentException) { return 0; }
        using var irse = new ManualResetEvent(false) { SafeWaitHandle = new(app.Handle, false) };
        // Aunque el filtro tenga trancado el hilo principal, al irse la app se va este programa.
        IntPtr hApp = app.Handle;
        new Thread(() => { WaitForSingleObject(hApp, uint.MaxValue); TerminateProcess(-1, 0); }, 64 * 1024) { IsBackground = true }.Start();
        var falla = Falla(a.Length > 7 ? a[7] : "", canal);
        int w = int.Parse(a[4]), h = int.Parse(a[5]); double fps = double.Parse(a[6], System.Globalization.CultureInfo.InvariantCulture);

        if (a[3] == CamaraAparte.Sintetica) { Sintetica(canal, irse, w, h, fps, falla); return 0; }
        var cam = new CamaraDirectShow(canal) { AlLlegar = falla };
        try
        {
            canal.Estado = Estado.Abriendo;
            cam.Abrir(a[3], w, h, fps);
            canal.Estado = Estado.Corriendo;
        }
        catch (Exception ex) { canal.Error = ex.HResult; canal.Estado = Estado.Fallo; return 2; }

        // Hilo con ventana de mensajes, como el de OBS: hay filtros que la necesitan.
        IntPtr* esperar = stackalloc IntPtr[2] { canal.Parar.SafeWaitHandle.DangerousGetHandle(), app.Handle };
        byte* msg = stackalloc byte[64];
        while (MsgWaitForMultipleObjects(2, esperar, 0, uint.MaxValue, 0x04FF) == 2)
            while (PeekMessageW(msg, IntPtr.Zero, 0, 0, 1) != 0) { TranslateMessage(msg); DispatchMessageW(msg); }
        cam.Cerrar();
        return 0;
    }

    static void Sintetica(Canal canal, WaitHandle irse, int w, int h, double fps, Action<int>? falla)
    {
        timeBeginPeriod(1);
        long bytes = Canal.BytesDe(Formato.YUY2, w, h);
        byte* p = (byte*)NativeMemory.AllocZeroed((nuint)bytes);
        for (long i = 0; i < bytes; i += 2) { p[i] = (byte)(16 + i / 2 % w * 219 / w); p[i + 1] = 128; }
        canal.Estado = Estado.Corriendo;
        var fin = new[] { canal.Parar, irse };
        var reloj = Stopwatch.StartNew();
        for (int n = 1; ; n++)
        {
            double falta = n * 1000.0 / fps - reloj.Elapsed.TotalMilliseconds;
            if (WaitHandle.WaitAny(fin, Math.Max(0, (int)falta)) != WaitHandle.WaitTimeout) return;
            falla?.Invoke(n);
            for (int x = 0; x < 64; x += 2) p[x] = (byte)((n >> (x / 8)) % 2 * 200 + 20);
            canal.Escribir(p, bytes, Formato.YUY2, w, h, false, Stopwatch.GetTimestamp());
        }
    }

    static Action<int>? Falla(string cual, Canal canal)
    {
        if (cual == "") return null;
        int cuando = int.Parse(cual[(cual.IndexOf(':') + 1)..]);
        var r = new Random(7);
        return cual[..cual.IndexOf(':')] switch
        {
            "memoria" => n => { if (n == cuando) *(int*)16 = 1; },
            "monton" => n => // pisa memoria del montón de Windows, como se vio en los cierres de la GoPro
            {
                if (n < cuando) return;
                for (int k = 0; k < 200; k++)
                {
                    IntPtr q = HeapAlloc(GetProcessHeap(), 0, 64);
                    for (int i = -32; i < 128; i++) ((byte*)q)[i] = (byte)r.Next(256);
                    HeapFree(GetProcessHeap(), 0, q);
                }
            },
            "congela" => n => { if (n == cuando) Thread.Sleep(Timeout.Infinite); },
            "basura" => n => { if (n >= cuando) { canal.Ensuciar(r); Thread.Sleep(4); } },
            "mentira" => n => { if (n >= cuando) { canal.Mentir(int.MaxValue, int.MaxValue, 8); canal.Mentir(-1920, 1080, 4); canal.Mentir(4096, 4096, 99); canal.Mentir(0, 0, 2); Thread.Sleep(4); } },
            _ => throw new ArgumentException(cual),
        };
    }
}
