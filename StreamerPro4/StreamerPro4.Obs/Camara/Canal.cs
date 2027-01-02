using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace StreamerPro4.Camara;

/// <summary>Formatos de video de libobs (enum video_format) que pasan por el canal.</summary>
internal enum Formato { I420 = 1, NV12 = 2, YUY2 = 4, UYVY = 5, BGRX = 8 }

internal enum Estado { Arrancando, Abriendo, Corriendo, Fallo }

/// <summary>Un cuadro ya revisado: los números son una copia, no se vuelven a leer de la memoria compartida.</summary>
internal unsafe struct Cuadro
{
    public byte* Datos;
    public int Ancho, Alto, Paso;
    public Formato Formato;
    public bool AlReves;
    public long Hora, Numero;
    internal int Puesto;
    internal long Sello;
}

/// <summary>
/// La memoria compartida entre la app y el programa de la cámara: cuatro puestos, el último cuadro gana. El que escribe nunca
/// espera al que lee: se salta el puesto que se está leyendo, así un cuadro nunca sale mezclado con otro. Lo que llega del otro lado no es de fiar (allí puede haber memoria dañada): el que lee revisa cada
/// número contra el tamaño que él mismo reservó.
/// </summary>
internal sealed unsafe class Canal : IDisposable
{
    const uint Marca = 0x34505343; // «CSP4»
    const int Version = 1, Puestos = 4, Cabecera = 4096, Fila = 64;
    public const int LadoMaximo = 4096;

    readonly MemoryMappedFile _mapa;
    readonly MemoryMappedViewAccessor _vista;
    readonly byte* _p;
    readonly long _puesto; // bytes de cada puesto
    readonly EventWaitHandle _hay, _parar;
    long _numero, _ultimaHora;
    /// <summary>Cuadros con número, sello, medidas o formato imposibles que no se dejaron pasar.</summary>
    public int Invalidos;

    public WaitHandle Hay => _hay;
    public WaitHandle Parar => _parar;

    Canal(MemoryMappedFile mapa, long total, EventWaitHandle hay, EventWaitHandle parar)
    {
        (_mapa, _hay, _parar) = (mapa, hay, parar);
        _vista = mapa.CreateViewAccessor(0, total);
        _vista.SafeMemoryMappedViewHandle.AcquirePointer(ref _p);
        _puesto = (total - Cabecera) / Puestos;
    }

    public static long Total(int anchoMax, int altoMax) => Cabecera + (long)Puestos * (((long)anchoMax * altoMax * 4 + 4095) & ~4095L);

    /// <summary>La app lo crea. Windows solo gasta la memoria que de verdad se toca.</summary>
    public static Canal Crear(string nombre, long total)
    {
        var c = new Canal(MemoryMappedFile.CreateNew(@"Local\" + nombre, total), total,
            new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + nombre + "-hay"),
            new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\" + nombre + "-parar"));
        *(int*)(c._p + 4) = Version;
        Volatile.Write(ref *(uint*)c._p, Marca);
        return c;
    }

    public static Canal Abrir(string nombre, long total)
    {
        var c = new Canal(MemoryMappedFile.OpenExisting(@"Local\" + nombre), total,
            EventWaitHandle.OpenExisting(@"Local\" + nombre + "-hay"), EventWaitHandle.OpenExisting(@"Local\" + nombre + "-parar"));
        if (*(uint*)c._p != Marca || *(int*)(c._p + 4) != Version) { c.Dispose(); throw new InvalidDataException("canal de otra versión"); }
        return c;
    }

    ref long Ultimo => ref *(long*)(_p + 8);
    /// <summary>El puesto que la app está leyendo (1 a 4; 0 = ninguno).</summary>
    ref int Ocupado => ref *(int*)(_p + 32);
    /// <summary>Lado de la app: ya copió el cuadro.</summary>
    public void Soltar() => Volatile.Write(ref Ocupado, 0);
    public bool Cabe(Formato f, int w, int h) => Vale(f, w, h, _puesto);
    public Estado Estado { get => (Estado)Volatile.Read(ref *(int*)(_p + 24)); set => Volatile.Write(ref *(int*)(_p + 24), (int)value); }
    public int Error { get => Volatile.Read(ref *(int*)(_p + 28)); set => Volatile.Write(ref *(int*)(_p + 28), value); }
    public void PedirParar() => _parar.Set();

    public static int PasoDe(Formato f, int w) => f switch { Formato.YUY2 or Formato.UYVY => w * 2, Formato.BGRX => w * 4, _ => w };
    public static long BytesDe(Formato f, int w, int h) => f switch
    {
        Formato.YUY2 or Formato.UYVY => 2L * w * h,
        Formato.BGRX => 4L * w * h,
        Formato.NV12 or Formato.I420 => (long)w * h * 3 / 2,
        _ => long.MaxValue,
    };

    static bool Vale(Formato f, int w, int h, long cabe) =>
        f is Formato.I420 or Formato.NV12 or Formato.YUY2 or Formato.UYVY or Formato.BGRX
        && w is >= 16 and <= LadoMaximo && h is >= 16 and <= LadoMaximo && (w & 1) == 0 && (h & 1) == 0 && BytesDe(f, w, h) <= cabe;

    /// <summary>Lado de la cámara: copia el cuadro al próximo puesto. false si no cabe o llegó cortado.</summary>
    public bool Escribir(byte* datos, long largo, Formato f, int w, int h, bool alReves, long hora)
    {
        if (!Vale(f, w, h, _puesto)) return false;
        long bytes = BytesDe(f, w, h);
        if (largo < bytes) return false;
        long n = ++_numero;
        if (Volatile.Read(ref Ocupado) == n % Puestos + 1) n = ++_numero; // lo están leyendo: el siguiente, sin tocarlo
        // Por si empiezan a leerlo justo ahora. Primero se marca y después se mira si lo están leyendo; la app lo hace al revés: uno de los dos siempre se entera.
        long antes = Volatile.Read(ref *(long*)(_p + 64 + n % Puestos * Fila));
        Volatile.Write(ref *(long*)(_p + 64 + n % Puestos * Fila), 2 * n - 1); // impar: a medio escribir
        Thread.MemoryBarrier();
        if (Volatile.Read(ref Ocupado) == n % Puestos + 1)
        {
            Volatile.Write(ref *(long*)(_p + 64 + n % Puestos * Fila), antes);
            n = ++_numero;
            Volatile.Write(ref *(long*)(_p + 64 + n % Puestos * Fila), 2 * n - 1);
            Thread.MemoryBarrier();
        }
        int i = (int)(n % Puestos);
        byte* fila = _p + 64 + i * Fila;
        ref long sello = ref *(long*)fila;
        *(int*)(fila + 8) = w; *(int*)(fila + 12) = h; *(int*)(fila + 16) = (int)f; *(int*)(fila + 20) = alReves ? 1 : 0;
        *(long*)(fila + 24) = hora;
        Buffer.MemoryCopy(datos, _p + Cabecera + i * _puesto, _puesto, bytes);
        Volatile.Write(ref sello, 2 * n);
        Volatile.Write(ref Ultimo, n);
        _hay.Set();
        return true;
    }

    /// <summary>
    /// Lado de la app: el cuadro más nuevo, si es más nuevo que <paramref name="visto"/> y sus números tienen sentido. Nadie le
    /// escribe encima hasta <see cref="Soltar"/>.
    /// </summary>
    public bool Leer(long visto, out Cuadro c)
    {
        if (Tomar(visto, out c)) return true;
        Soltar();
        return false;
    }

    bool Tomar(long visto, out Cuadro c)
    {
        c = default;
        long n = Volatile.Read(ref Ultimo);
        if (n < 0 || n > long.MaxValue / 4) { Invalidos++; return false; }
        if (n <= visto) return false;
        int i = (int)(n % Puestos);
        Volatile.Write(ref Ocupado, i + 1);
        Thread.MemoryBarrier();
        byte* fila = _p + 64 + i * Fila;
        long sello = Volatile.Read(ref *(long*)fila);
        if (sello != 2 * n) { Invalidos++; return false; }
        int w = *(int*)(fila + 8), h = *(int*)(fila + 12);
        var f = (Formato)(*(int*)(fila + 16));
        bool rev = *(int*)(fila + 20) == 1;
        long hora = *(long*)(fila + 24);
        if (!Vale(f, w, h, _puesto)) { Invalidos++; return false; }
        long ahora = Stopwatch.GetTimestamp();
        if (hora > ahora || hora < ahora - Stopwatch.Frequency || hora <= _ultimaHora) hora = ahora; // una hora sin sentido no llega a libobs
        c = new Cuadro { Datos = _p + Cabecera + i * _puesto, Ancho = w, Alto = h, Paso = PasoDe(f, w), Formato = f, AlReves = rev, Hora = hora, Numero = n, Puesto = i, Sello = sello };
        if (!SigueEntero(c)) return false;
        _ultimaHora = hora;
        return true;
    }

    /// <summary>¿Nadie escribió encima mientras se copiaba?</summary>
    public bool SigueEntero(in Cuadro c)
    {
        Thread.MemoryBarrier();
        return Volatile.Read(ref *(long*)(_p + 64 + c.Puesto * Fila)) == c.Sello;
    }

    /// <summary>Solo pruebas: llena de basura la cabecera, como haría un filtro que escribe donde no debe.</summary>
    public void Ensuciar(Random r)
    {
        for (int i = 8; i < Cabecera; i++) _p[i] = (byte)r.Next(256);
        _hay.Set();
    }

    /// <summary>Solo pruebas: cabecera bien formada con medidas absurdas.</summary>
    public void Mentir(int w, int h, int formato)
    {
        long n = ++_numero; byte* fila = _p + 64 + n % Puestos * Fila;
        *(int*)(fila + 8) = w; *(int*)(fila + 12) = h; *(int*)(fila + 16) = formato;
        Volatile.Write(ref *(long*)fila, 2 * n);
        Volatile.Write(ref Ultimo, n);
        _hay.Set();
    }

    public void Dispose()
    {
        _vista.SafeMemoryMappedViewHandle.ReleasePointer();
        _vista.Dispose(); _mapa.Dispose(); _hay.Dispose(); _parar.Dispose();
    }

    public static long Ns(long qpc) => (long)((Int128)qpc * 1_000_000_000 / Stopwatch.Frequency);
}
