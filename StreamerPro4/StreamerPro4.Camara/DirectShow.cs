using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace StreamerPro4.Camara;

[StructLayout(LayoutKind.Sequential)]
struct MediaType
{
    public Guid Major, Sub;
    public int Fixed, Temporal, SampleSize;
    public Guid Format;
    public IntPtr Unk;
    public int FormatSize;
    public IntPtr FormatPtr;
}

[ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ICreateDevEnum { [PreserveSig] int CreateClassEnumerator(in Guid cls, out IEnumMoniker? e, int flags); }

[ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyBag { [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string name, ref object? v, IntPtr log); }

[ComImport, Guid("56a86891-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPin
{
    void Connect(IPin to, IntPtr mt); void ReceiveConnection(IPin p, IntPtr mt); void Disconnect();
    [PreserveSig] int ConnectedTo(out IPin? p);
    void ConnectionMediaType(out MediaType mt); void QueryPinInfo(IntPtr info);
    [PreserveSig] int QueryDirection(out int dir);
    void QueryId(out IntPtr id); [PreserveSig] int QueryAccept(IntPtr mt);
    [PreserveSig] int EnumMediaTypes(out IEnumMediaTypes? e);
}

[ComImport, Guid("89c31040-846b-11ce-97d3-00aa0055595a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEnumMediaTypes { [PreserveSig] int Next(int n, out IntPtr mt, out int got); }

[ComImport, Guid("56a86892-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEnumPins { [PreserveSig] int Next(int n, out IPin? pin, out int got); }

[ComImport, Guid("56a86895-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IBaseFilter
{
    void GetClassID(out Guid id);
    void Stop(); void Pause(); void Run(long t); void GetState(int ms, out int s); void SetSyncSource(IntPtr clock); void GetSyncSource(out IntPtr clock);
    [PreserveSig] int EnumPins(out IEnumPins e);
}

[ComImport, Guid("56a86899-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMediaFilter
{
    void GetClassID(out Guid id);
    void Stop(); void Pause(); void Run(long t); void GetState(int ms, out int s);
    [PreserveSig] int SetSyncSource(IntPtr clock);
}

[ComImport, Guid("56a868a9-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IGraphBuilder
{
    [PreserveSig] int AddFilter(IBaseFilter f, [MarshalAs(UnmanagedType.LPWStr)] string name);
    void RemoveFilter(IBaseFilter f); void EnumFilters(out IntPtr e);
    void FindFilterByName([MarshalAs(UnmanagedType.LPWStr)] string name, out IBaseFilter f);
    [PreserveSig] int ConnectDirect(IPin a, IPin b, IntPtr mt);
}

[ComImport, Guid("56a868b1-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
interface IMediaControl { [PreserveSig] int Run(); [PreserveSig] int Pause(); [PreserveSig] int Stop(); }

[ComImport, Guid("C6E13340-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAMStreamConfig
{
    [PreserveSig] int SetFormat(IntPtr mt); [PreserveSig] int GetFormat(out IntPtr mt);
    [PreserveSig] int GetNumberOfCapabilities(out int n, out int size); [PreserveSig] int GetStreamCaps(int i, out IntPtr mt, IntPtr caps);
}

[ComImport, Guid("0579154A-2B53-4994-B0D0-E773148EFF85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISampleGrabberCB { [PreserveSig] int SampleCB(double t, IntPtr sample); [PreserveSig] int BufferCB(double t, IntPtr buf, int len); }

[ComImport, Guid("6B652FFF-11FE-4fce-92AD-0266B5D7C78F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISampleGrabber
{
    [PreserveSig] int SetOneShot(int on); [PreserveSig] int SetMediaType(in MediaType mt); [PreserveSig] int GetConnectedMediaType(out MediaType mt);
    [PreserveSig] int SetBufferSamples(int on); void GetCurrentBuffer(ref int n, IntPtr b); void GetCurrentSample(out IntPtr s);
    [PreserveSig] int SetCallback(ISampleGrabberCB? cb, int which);
}

[ComImport, Guid("31EFAC30-515C-11d0-A9AA-00AA0061BE93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IKsPropertySet
{
    void Set(in Guid set, int id, IntPtr inst, int instLen, IntPtr data, int len);
    [PreserveSig] int Get(in Guid set, int id, IntPtr inst, int instLen, out Guid data, int len, out int got);
}

/// <summary>Una cámara DirectShow sin comprimir (YUY2, UYVY, NV12, I420, RGB32): lo que dan las cámaras virtuales.</summary>
sealed unsafe class CamaraDirectShow : ISampleGrabberCB
{
    static readonly Guid Video = new("73646976-0000-0010-8000-00AA00389B71"), InfoVideo = new("05589f80-c356-11ce-bf01-00aa0055595a"),
        Rgb32 = new("e436eb7e-524f-11ce-9f53-0020af0ba770"), Entradas = new("860BB310-5D01-11d0-BD3B-00A0C911CE86");
    static Guid FourCc(string s) => new(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);
    static readonly (Guid Id, Formato F)[] Formatos =
    {
        (FourCc("YUY2"), Formato.YUY2), (FourCc("NV12"), Formato.NV12), (FourCc("UYVY"), Formato.UYVY), (FourCc("I420"), Formato.I420),
        (FourCc("IYUV"), Formato.I420), (Rgb32, Formato.BGRX),
    };

    readonly Canal _canal;
    IGraphBuilder? _grafo;
    IMediaControl? _control;
    ISampleGrabber? _toma;
    Formato _formato; int _w, _h; bool _alReves;
    long _cada, _proximo;
    public int Cuadros, Rechazados;
    /// <summary>Prueba: se llama en el hilo del filtro, antes de cada cuadro.</summary>
    public Action<int>? AlLlegar;

    public CamaraDirectShow(Canal c) => _canal = c;

    static object Nuevo(string clsid) => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(clsid), true)!)!;
    static void Ver(int hr, string que) { if (hr < 0) throw new COMException(que, hr); }

    /// <summary>El id que guarda win-dshow de OBS: «nombre:ruta», con # y : escritos #22 y #3A.</summary>
    static (string Nombre, string Ruta) Partir(string id)
    {
        int i = id.IndexOf(':');
        static string D(string s) => s.Replace("#3A", ":").Replace("#22", "#");
        return i < 0 ? (D(id), "") : (D(id[..i]), D(id[(i + 1)..]));
    }

    /// <summary>Las cámaras de Windows en su orden. <paramref name="ver"/> devuelve false para no seguir. Leer el nombre no carga la pieza de la cámara.</summary>
    static void Recorrer(Func<IMoniker, string, string, bool> ver)
    {
        var lista = (ICreateDevEnum)Nuevo("62BE5D10-60EB-11d0-BD3B-00A0C911CE86");
        Ver(lista.CreateClassEnumerator(Entradas, out var e, 0), "lista de cámaras");
        var uno = new IMoniker[1];
        while (e != null && e.Next(1, uno, IntPtr.Zero) == 0)
        {
            object? n = null, r = null;
            try
            {
                Guid bolsa = typeof(IPropertyBag).GUID;
                uno[0].BindToStorage(null!, null, ref bolsa, out object b);
                ((IPropertyBag)b).Read("FriendlyName", ref n, IntPtr.Zero);
                ((IPropertyBag)b).Read("DevicePath", ref r, IntPtr.Zero);
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException) { } // una mal instalada no esconde las demás
            if (n is string nombre && !ver(uno[0], nombre, r as string ?? "")) return;
        }
    }

    static IBaseFilter Cargar(IMoniker m)
    {
        Guid filtro = typeof(IBaseFilter).GUID;
        m.BindToObject(null!, null, ref filtro, out object f);
        return (IBaseFilter)f;
    }

    static IBaseFilter Buscar(string id)
    {
        var (nombre, ruta) = Partir(id);
        IBaseFilter? esta = null;
        Recorrer((m, n, r) =>
        {
            if (n != nombre || (ruta != "" && r != ruta)) return true;
            esta = Cargar(m);
            return false;
        });
        return esta ?? throw new FileNotFoundException("no está esa cámara");
    }

    /// <summary>
    /// Las cámaras, como las da OBS (id y nombre): sin las que no cargan. Las que van aparte salen sin cargarlas.
    /// </summary>
    /// <param name="soloNombres">No carga ninguna: por si la pieza de otra cámara falla.</param>
    public static List<(string Id, string Nombre)> Lista(bool soloNombres)
    {
        static string E(string s) => s.Replace("#", "#22").Replace(":", "#3A");
        var l = new List<(string, string)>();
        Recorrer((m, n, r) =>
        {
            string id = E(n) + ":" + E(r);
            if (!soloNombres && !CamaraAparte.Va(id))
                try { Marshal.ReleaseComObject(Cargar(m)); } catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException) { return true; }
            l.Add((id, n));
            return true;
        });
        const string elgato = "39F50F4C-99E1-464A-B6F9-D605B4FB5918";
        if (soloNombres)
        {
            using var k = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey($"CLSID\\{{{elgato}}}");
            if (k != null) l.Add(("Elgato Game Capture HD:__elgato", "Elgato Game Capture HD"));
            return l;
        }
        // La misma excepción que hace OBS: una capturadora de Elgato que no se anota entre las cámaras de Windows.
        try { Marshal.ReleaseComObject(Nuevo(elgato)); l.Add(("Elgato Game Capture HD:__elgato", "Elgato Game Capture HD")); }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException) { }
        return l;
    }

    /// <summary>La salida de video continuo, no la de fotos ni la de vista previa. Las virtuales no siempre lo dicen.</summary>
    static bool EsCaptura(IPin p) => p is IKsPropertySet k
        && k.Get(new Guid("9B00F101-1567-11D1-B3F1-00AA003761C5"), 0, IntPtr.Zero, 0, out Guid clase, 16, out _) >= 0
        && clase == new Guid("FB6C4281-0353-11D1-905F-0000C0CC16BA");

    /// <summary>Hay cámaras con varias salidas (audio, foto): la que ofrece video.</summary>
    static bool DaVideo(IPin p)
    {
        if (p.EnumMediaTypes(out var e) < 0 || e == null || e.Next(1, out IntPtr mt, out _) != 0) return false;
        bool si = ((MediaType*)mt)->Major == Video;
        Soltar(mt);
        return si;
    }

    static IPin Pin(IBaseFilter f, int dir)
    {
        Ver(f.EnumPins(out var e), "conexiones");
        IPin? primera = null, video = null;
        while (e.Next(1, out var p, out _) == 0 && p != null)
        {
            if (p.QueryDirection(out int d) < 0 || d != dir) continue;
            if (dir == 0) return p;
            bool da = DaVideo(p);
            if (da && EsCaptura(p)) return p;
            if (da) video ??= p;
            primera ??= p;
        }
        if ((video ?? primera) is { } q) return q;
        throw new InvalidOperationException("sin conexión de video");
    }

    static void Soltar(IntPtr mt)
    {
        if (mt == IntPtr.Zero) return;
        var m = (MediaType*)mt;
        if (m->FormatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(m->FormatPtr);
        if (m->Unk != IntPtr.Zero) Marshal.Release(m->Unk);
        Marshal.FreeCoTaskMem(mt);
    }

    static bool Medidas(in MediaType m, out int w, out int h, out Formato f)
    {
        w = h = 0; f = 0;
        if (m.Format != InfoVideo || m.FormatSize < 88 || m.FormatPtr == IntPtr.Zero) return false;
        foreach (var x in Formatos) if (x.Id == m.Sub) f = x.F;
        w = *(int*)(m.FormatPtr + 52); h = *(int*)(m.FormatPtr + 56);
        return f != 0;
    }

    /// <summary>Escoge el modo más parecido a lo pedido; con 0, deja el que la cámara prefiere. false: la cámara no se deja escoger así.</summary>
    static bool Escoger(IPin salida, int w, int h, double fps)
    {
        if (w <= 0 || salida is not IAMStreamConfig cfg || cfg.GetNumberOfCapabilities(out int n, out int tam) < 0) return false;
        IntPtr caps = Marshal.AllocCoTaskMem(Math.Max(tam, 128)), mejor = IntPtr.Zero; int nota = -1;
        try
        {
            for (int i = 0; i < n; i++)
            {
                if (cfg.GetStreamCaps(i, out IntPtr mt, caps) != 0) continue;
                int puntos = -1;
                if (Medidas(*(MediaType*)mt, out int mw, out int mh, out Formato f) && mw == w && Math.Abs(mh) == h)
                {
                    long pedido = fps > 0 ? (long)(1e7 / fps) : 0, min = *(long*)(caps + 104), max = *(long*)(caps + 112);
                    bool cabe = pedido > 0 && pedido >= min - 10 && pedido <= max + 10;
                    puntos = (cabe ? 10 : 0) + f switch { Formato.NV12 or Formato.I420 => 3, Formato.YUY2 or Formato.UYVY => 2, _ => 1 };
                    if (cabe) *(long*)(((MediaType*)mt)->FormatPtr + 40) = Math.Clamp(pedido, min, max);
                }
                if (puntos > nota) { Soltar(mejor); mejor = mt; nota = puntos; } else Soltar(mt);
            }
            return nota >= 0 && cfg.SetFormat(mejor) >= 0;
        }
        finally { Soltar(mejor); Marshal.FreeCoTaskMem(caps); }
    }

    /// <summary>Los modos que ofrece una cámara, sin prenderla: ancho, alto, cuadros por segundo y formato.</summary>
    public static List<(int W, int H, double Fps, Formato F)> Modos(string id)
    {
        var l = new List<(int, int, double, Formato)>();
        void Anotar(IntPtr mt)
        {
            if (Medidas(*(MediaType*)mt, out int w, out int h, out Formato f) && *(long*)(((MediaType*)mt)->FormatPtr + 40) is > 0 and var cada) l.Add((w, Math.Abs(h), 1e7 / cada, f));
            Soltar(mt);
        }
        var pin = Pin(Buscar(id), 1);
        if (pin is IAMStreamConfig cfg && cfg.GetNumberOfCapabilities(out int n, out int tam) >= 0)
        {
            IntPtr caps = Marshal.AllocCoTaskMem(Math.Max(tam, 128));
            for (int i = 0; i < n; i++) if (cfg.GetStreamCaps(i, out IntPtr mt, caps) == 0) Anotar(mt);
            Marshal.FreeCoTaskMem(caps);
        }
        if (pin.EnumMediaTypes(out var e) >= 0 && e != null)
            for (int i = 0; i < 1000 && e.Next(1, out IntPtr mt, out _) == 0; i++) Anotar(mt);
        return l.Distinct().ToList();
    }

    /// <summary>
    /// Muchas cámaras virtuales (GoPro) no dejan escoger por IAMStreamConfig: se busca en la lista de la conexión y se conecta
    /// con ese modo. Lo que devuelve hay que soltarlo; cero = no hay uno de ese tamaño.
    /// </summary>
    static IntPtr EscogerDeLista(IPin salida, int w, int h, double fps)
    {
        if (w <= 0 || salida.EnumMediaTypes(out var e) < 0 || e == null) return IntPtr.Zero;
        IntPtr mejor = IntPtr.Zero; double nota = double.MaxValue;
        for (int i = 0; i < 1000 && e.Next(1, out IntPtr mt, out _) == 0; i++)
        {
            double lejos = double.MaxValue;
            if (Medidas(*(MediaType*)mt, out int mw, out int mh, out Formato f) && mw == w && Math.Abs(mh) == h)
            {
                long cada = *(long*)(((MediaType*)mt)->FormatPtr + 40);
                lejos = (fps > 0 && cada > 0 ? Math.Abs(1e7 / cada - fps) : 0) + (f == Formato.BGRX ? 0.1 : 0);
            }
            if (lejos < nota) { Soltar(mejor); mejor = mt; nota = lejos; } else Soltar(mt);
        }
        return mejor;
    }

    public string Abrir(string id, int w, int h, double fps)
    {
        var camara = Buscar(id);
        _grafo = (IGraphBuilder)Nuevo("e436ebb3-524f-11ce-9f53-0020af0ba770");
        var toma = (IBaseFilter)Nuevo("C1F400A0-3F08-11D3-9F0B-006008039E37");
        var nada = (IBaseFilter)Nuevo("C1F400A4-3F08-11D3-9F0B-006008039E37");
        _toma = (ISampleGrabber)toma;
        Ver(_grafo.AddFilter(camara, "camara"), "añadir cámara"); Ver(_grafo.AddFilter(toma, "toma"), "añadir toma"); Ver(_grafo.AddFilter(nada, "nada"), "añadir final");
        var salida = Pin(camara, 1);
        bool puesto = Escoger(salida, w, h, fps);
        var entrada = Pin(toma, 0);
        int hr = -1;
        if (puesto && salida is IAMStreamConfig p && p.GetFormat(out IntPtr listo) == 0 && listo != IntPtr.Zero)
        {
            _toma.SetMediaType(new MediaType { Major = Video, Sub = ((MediaType*)listo)->Sub, Format = InfoVideo });
            Soltar(listo);
            hr = _grafo.ConnectDirect(salida, entrada, IntPtr.Zero);
        }
        IntPtr modo = hr >= 0 ? IntPtr.Zero : EscogerDeLista(salida, w, h, fps);
        if (modo != IntPtr.Zero)
        {
            _toma.SetMediaType(new MediaType { Major = Video, Sub = ((MediaType*)modo)->Sub, Format = InfoVideo });
            hr = _grafo.ConnectDirect(salida, entrada, modo);
            Soltar(modo);
        }
        // Primero el formato que la cámara tiene puesto; después, los demás.
        Guid actual = default;
        if (salida is IAMStreamConfig c && c.GetFormat(out IntPtr tiene) == 0 && tiene != IntPtr.Zero) { actual = ((MediaType*)tiene)->Sub; Soltar(tiene); }
        if (hr < 0) foreach (var x in Formatos.OrderByDescending(x => x.Id == actual))
        {
            if (_toma.SetMediaType(new MediaType { Major = Video, Sub = x.Id, Format = InfoVideo }) < 0) continue;
            if ((hr = _grafo.ConnectDirect(salida, entrada, IntPtr.Zero)) >= 0) break;
        }
        Ver(hr, "conectar la cámara");
        Ver(_toma.GetConnectedMediaType(out var conectado), "formato conectado");
        bool sirve = Poner(conectado);
        if (conectado.FormatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(conectado.FormatPtr);
        if (!sirve || !_canal.Cabe(_formato, _w, _h)) throw new InvalidOperationException("formato sin soporte o más grande de lo que cabe");
        if (fps > 0) _cada = (long)(Stopwatch.Frequency / fps);
        Ver(_grafo.ConnectDirect(Pin(toma, 1), Pin(nada, 0), IntPtr.Zero), "conectar final");
        _toma.SetBufferSamples(0); _toma.SetOneShot(0);
        Ver(_toma.SetCallback(this, 0), "aviso de cuadros");
        ((IMediaFilter)_grafo).SetSyncSource(IntPtr.Zero); // sin reloj: cada cuadro pasa al llegar
        _control = (IMediaControl)_grafo;
        Ver(_control.Run(), "arrancar la cámara");
        return $"{_w}x{_h} {_formato}";
    }

    bool Poner(in MediaType m)
    {
        if (!Medidas(m, out int w, out int h, out Formato f)) return false;
        (_w, _h, _formato, _alReves) = (w, Math.Abs(h), f, f == Formato.BGRX && h > 0); // RGB de Windows: de abajo arriba
        return true;
    }

    public int SampleCB(double t, IntPtr muestra)
    {
        long ahora = Stopwatch.GetTimestamp();
        AlLlegar?.Invoke(++Cuadros);
        // IMediaSample por su tabla: 3 = GetPointer, 11 = GetActualDataLength. Sin crear un objeto por cuadro.
        void** tabla = *(void***)muestra;
        IntPtr nuevo = IntPtr.Zero; // 13 = GetMediaType: solo trae algo si la cámara cambió de formato sobre la marcha
        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)tabla[13])(muestra, &nuevo) == 0 && nuevo != IntPtr.Zero)
        {
            bool sirve = Poner(*(MediaType*)nuevo);
            Soltar(nuevo);
            if (!sirve) _formato = 0; // uno que no sabemos leer: nada pasa hasta que vuelva uno conocido
        }
        // Más cuadros de los pedidos no se copian (la pantalla de espera de GoPro manda 60-87 por segundo).
        if (_cada > 0)
        {
            if (ahora < _proximo - _cada / 4) return 0;
            _proximo = ahora - _proximo > _cada ? ahora + _cada : _proximo + _cada;
        }
        byte* datos;
        if (((delegate* unmanaged[Stdcall]<IntPtr, byte**, int>)tabla[3])(muestra, &datos) < 0 || datos == null) return 0;
        int largo = ((delegate* unmanaged[Stdcall]<IntPtr, int>)tabla[11])(muestra);
        if (!_canal.Escribir(datos, largo, _formato, _w, _h, _alReves, ahora)) Rechazados++;
        return 0;
    }

    public int BufferCB(double t, IntPtr b, int n) => 0;

    public void Cerrar() { _control?.Stop(); _toma?.SetCallback(null, 0); }
}
