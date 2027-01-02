using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StreamerPro4.Obs;

namespace CamaraAparte;

/// <summary>Una fuente de video de libobs que recibe los cuadros de <see cref="CamaraRemota"/>.</summary>
public sealed unsafe class FuenteRemota : IDisposable
{
    const string Tipo = "sp_camara_aparte";

    /// <summary>struct obs_source_frame de libobs 33.0.3 (obs.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Frame
    {
        public fixed ulong Data[8];
        public fixed uint Line[8];
        public uint W, H; public ulong Hora; public int Formato;
        public fixed float Matriz[16];
        public byte RangoCompleto; public ushort MaxLum;
        public fixed float Min[3], Max[3];
        public byte Flip, Flags, Trc; public int Refs; public byte Previo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        public IntPtr Id; public int Type; public uint Flags;
        public IntPtr GetName, Create, Destroy;
        public fixed ulong Resto[64];
    }

    [DllImport("obs")] static extern void obs_register_source_s(void* info, nuint size);
    [DllImport("obs")] static extern IntPtr obs_source_create_private([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr s);
    [DllImport("obs")] static extern void obs_source_release(IntPtr s);
    [DllImport("obs")] static extern void obs_source_output_video(IntPtr s, Frame* f);
    [DllImport("obs")] static extern void obs_source_set_async_unbuffered(IntPtr s, byte on);
    [DllImport("obs")] static extern void obs_set_output_source(uint canal, IntPtr s);
    [DllImport("obs")] static extern byte video_format_get_parameters_for_format(int cs, int range, int fmt, float* m, float* min, float* max);

    static bool _registrada;
    static IntPtr _nombre;
    readonly ObsEngine _motor;
    IntPtr _f;
    Frame _marco;
    int _w, _h; Formato _fmt;
    public CamaraRemota Camara { get; }

    public static void Registrar(ObsEngine motor) => motor.Invoke(() =>
    {
        if (_registrada) return;
        NativeLibrary.SetDllImportResolver(typeof(FuenteRemota).Assembly, (l, _, _) => l == "obs" ? NativeLibrary.Load(Path.Combine(motor.BinDir, "obs.dll")) : IntPtr.Zero);
        _nombre = Marshal.StringToCoTaskMemUTF8("Streamer Pro: cámara aparte");
        var i = new Info
        {
            Id = Marshal.StringToCoTaskMemUTF8(Tipo), Type = 0, Flags = 1 | 1 << 2 | 1 << 7, // VIDEO | ASYNC | DO_NOT_DUPLICATE
            GetName = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&Nombre,
            Create = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&Crear,
            Destroy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Destruir,
        };
        obs_register_source_s(&i, 40 + 8); // id, tipo, banderas, nombre, crear, destruir
        _registrada = true;
    });

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] static IntPtr Nombre(IntPtr t) => _nombre;
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] static IntPtr Crear(IntPtr s, IntPtr f) => f;
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })] static void Destruir(IntPtr d) { }

    public FuenteRemota(ObsEngine motor, string exe, CamaraRemota.Pedido pedido, Func<int, string>? falla = null, bool medir = false)
    {
        _motor = motor;
        Registrar(motor);
        _f = motor.Invoke(() =>
        {
            IntPtr f = obs_source_create_private(Tipo, "camara aparte", IntPtr.Zero);
            if (f == IntPtr.Zero) throw new InvalidOperationException("no se creó la fuente");
            obs_source_set_async_unbuffered(f, 1);
            obs_set_output_source(0, f);
            return f;
        });
        Camara = new CamaraRemota(exe, pedido, Pasar, () => obs_source_output_video(_f, null), falla) { Tiempos = medir ? new() : null };
    }

    /// <summary>libobs hace su propia copia aquí adentro. Es la única copia de más contra abrir la cámara en la app.</summary>
    void Pasar(in Cuadro c)
    {
        fixed (Frame* m = &_marco)
        {
            if (c.Ancho != _w || c.Alto != _h || c.Formato != _fmt)
            {
                *m = default;
                (_w, _h, _fmt) = (c.Ancho, c.Alto, c.Formato);
                m->W = (uint)c.Ancho; m->H = (uint)c.Alto; m->Formato = (int)c.Formato; m->Line[0] = (uint)c.Paso;
                if (c.Formato == Formato.NV12) m->Line[1] = (uint)c.Paso;
                if (c.Formato == Formato.I420) m->Line[1] = m->Line[2] = (uint)c.Paso / 2;
                bool rgb = c.Formato == Formato.BGRX;
                m->RangoCompleto = (byte)(rgb ? 1 : 0);
                video_format_get_parameters_for_format(0, rgb ? 2 : 1, (int)c.Formato, m->Matriz, m->Min, m->Max);
            }
            long luz = (long)c.Ancho * c.Alto;
            m->Data[0] = (ulong)c.Datos;
            if (c.Formato is Formato.NV12 or Formato.I420) m->Data[1] = (ulong)(c.Datos + luz);
            if (c.Formato == Formato.I420) m->Data[2] = (ulong)(c.Datos + luz + luz / 4);
            m->Flip = (byte)(c.AlReves ? 1 : 0);
            m->Hora = (ulong)Canal.Ns(c.Hora);
            obs_source_output_video(_f, m);
        }
    }

    public void Dispose()
    {
        Camara.Dispose(); // primero la cámara: así nadie escribe en una fuente ya soltada
        _motor.Invoke(() => { obs_set_output_source(0, IntPtr.Zero); obs_source_release(_f); _f = IntPtr.Zero; });
    }
}
