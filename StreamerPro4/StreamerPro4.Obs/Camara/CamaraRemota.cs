using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace StreamerPro4.Camara;

/// <summary>
/// El lado de la app: lanza sp4-camara.exe, pasa sus cuadros a una fuente y lo vuelve a lanzar si se cae o se tranca.
/// Un solo hilo por cámara, dormido hasta que llega un cuadro. Un canal nuevo en cada intento: no se hereda nada dañado.
/// </summary>
internal sealed unsafe class CamaraRemota : IDisposable
{
    public delegate void AlLlegar(in Cuadro c);

    public enum Que { Abrio, NoArranco, NoAbrio, SeCayo, SeTranco }
    /// <param name="Salida">Con qué código terminó el programa, o el error al abrir.</param>
    /// <param name="Ms">Abrio: cuánto se estuvo sin imagen. Las demás: a cuánto de arrancar dio su último cuadro (o se fue sin dar ninguno).</param>
    public sealed record Suceso(Que Que, int Proceso, DateTime DesdeUtc, int Salida, long Ms, int Cuadros, string Imagen);

    public sealed record Pedido(string Camara, int Ancho = 0, int Alto = 0, double Fps = 0);

    static readonly TimeSpan SinPrimero = TimeSpan.FromSeconds(12), SinCuadros = TimeSpan.FromSeconds(3), Sano = TimeSpan.FromSeconds(30);
    static readonly int[] Esperas = { 250, 1000, 2000, 5000, 10000 };

    readonly string _exe;
    readonly Pedido _pedido;
    readonly AlLlegar _cuadro;
    readonly Action? _sinImagen;
    readonly Func<int, string>? _falla;
    readonly Action<Suceso>? _suceso;
    readonly ManualResetEvent _fin = new(false);
    readonly Thread _hilo;
    volatile Process? _proceso;

    /// <summary>Solo pruebas: los tiempos de cada cuadro (ms entre que lo dio la cámara y libobs ya lo tiene).</summary>
    public List<double>? Tiempos;
    public int Arranques, Caidas, Trancadas, Cuadros, Perdidos, Rotos, Rechazados;
    /// <summary>false: Windows no aceptó el grupo; queda el vigilante del propio programa de la cámara.</summary>
    public bool EnGrupo;
    public int UltimaSalida, UltimoError;
    public long UltimoCuadro;
    public Process? Proceso => _proceso;

    /// <param name="cuadro">En el hilo de la cámara; los datos solo valen durante la llamada.</param>
    /// <param name="sinImagen">Lleva rato caída: quitar la última imagen.</param>
    public CamaraRemota(string exe, Pedido pedido, AlLlegar cuadro, Action? sinImagen = null, Func<int, string>? falla = null, Action<Suceso>? suceso = null)
    {
        (_exe, _pedido, _cuadro, _sinImagen, _falla, _suceso) = (exe, pedido, cuadro, sinImagen, falla, suceso);
        _hilo = new Thread(Vigilar) { IsBackground = true, Name = "camara aparte" };
        _hilo.Start();
    }

    void Vigilar()
    {
        int seguidas = 0;
        while (!_fin.WaitOne(0))
        {
            var vida = Stopwatch.StartNew();
            try { UnaVez(); }
            catch (Exception ex) { UltimoError = ex.HResult; Avisar(Que.NoArranco, null, ex.HResult, vida.ElapsedMilliseconds, 0); }
            if (_fin.WaitOne(0)) return;
            seguidas = vida.Elapsed > Sano ? 0 : seguidas + 1;
            QuitarVieja();
            for (int falta = Esperas[Math.Min(Math.Max(seguidas, 1) - 1, Esperas.Length - 1)]; falta > 0; falta -= 250)
            {
                if (_fin.WaitOne(Math.Min(falta, 250))) return;
                QuitarVieja();
            }
        }
    }

    void Avisar(Que que, Process? p, int salida, long ms, int cuadros, string imagen = "")
    {
        try { _suceso?.Invoke(new(que, p?.Id ?? 0, _desdeUtc, salida, ms, cuadros, imagen)); } catch { } // contar algo nunca tumba la cámara
    }

    DateTime _desdeUtc;
    readonly long _nacio = Stopwatch.GetTimestamp();
    static readonly TimeSpan Vieja = TimeSpan.FromSeconds(5);
    bool _hayImagen;

    /// <summary>Una imagen parada más de 5 s se quita: mejor nada que una cara congelada.</summary>
    void QuitarVieja()
    {
        if (!_hayImagen || Stopwatch.GetElapsedTime(UltimoCuadro) < Vieja) return;
        _hayImagen = false;
        _sinImagen?.Invoke();
    }

    void UnaVez()
    {
        string nombre = "sp4-cam-" + Guid.NewGuid().ToString("N");
        // YUY2 es lo más grande que se espera; con 0 no se sabe el tamaño: se reserva hasta 1440p (GoPro da 1080p).
        // Nunca menos de 1080p: una cámara puede no tener lo pedido y dar otro tamaño.
        bool sabe = _pedido.Ancho > 0 && (long)_pedido.Ancho * _pedido.Alto <= 3840 * 2160;
        long total = !sabe ? Canal.Total(2560, 1440) : Math.Max(Canal.Total(_pedido.Ancho, _pedido.Alto), Canal.Total(1920, 1080));
        using var canal = Canal.Crear(nombre, total);
        var si = new ProcessStartInfo(_exe) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(_exe)! };
        foreach (string s in new[] { nombre, total.ToString(CultureInfo.InvariantCulture), Environment.ProcessId.ToString(CultureInfo.InvariantCulture), _pedido.Camara,
            _pedido.Ancho.ToString(CultureInfo.InvariantCulture), _pedido.Alto.ToString(CultureInfo.InvariantCulture), _pedido.Fps.ToString(CultureInfo.InvariantCulture),
            _falla?.Invoke(Arranques) ?? "" }) si.ArgumentList.Add(s);
        _desdeUtc = DateTime.UtcNow;
        using var p = Process.Start(si)!;
        _proceso = p;
        Arranques++;
        try
        {
            EnGrupo = Trabajo.Meter(p); // si la app muere de golpe, Windows cierra también este
            using var murio = new ManualResetEvent(false) { SafeWaitHandle = new(p.Handle, false) };
            var espera = new WaitHandle[] { _fin, murio, canal.Hay };
            long visto = 0;
            int antes = Cuadros;
            var desde = Stopwatch.StartNew();
            long empezo = Stopwatch.GetTimestamp();
            long Duro() => (long)Stopwatch.GetElapsedTime(empezo, Cuadros > antes ? UltimoCuadro : Stopwatch.GetTimestamp()).TotalMilliseconds;
            while (true)
            {
                int cual = WaitHandle.WaitAny(espera, 250);
                if (cual == 0) return;
                if (cual == 1)
                {
                    Caidas++; UltimaSalida = p.ExitCode;
                    bool noAbrio = p.ExitCode == 2 && canal.Estado == Estado.Fallo;
                    if (noAbrio) UltimoError = canal.Error;
                    Avisar(noAbrio ? Que.NoAbrio : Que.SeCayo, p, noAbrio ? UltimoError : p.ExitCode, Duro(), Cuadros - antes);
                    return;
                }
                if (canal.Leer(visto, out var c))
                {
                    _cuadro(c);
                    if (!canal.SigueEntero(c)) Rotos++;
                    canal.Soltar();
                    if (visto > 0) Perdidos += (int)Math.Min(c.Numero - visto - 1, 1000);
                    else Avisar(Que.Abrio, p, 0, (long)Stopwatch.GetElapsedTime(UltimoCuadro > 0 ? UltimoCuadro : _nacio).TotalMilliseconds, 0, $"{c.Ancho}x{c.Alto} {c.Formato}");
                    visto = c.Numero; Cuadros++;
                    UltimoCuadro = Stopwatch.GetTimestamp();
                    _hayImagen = true;
                    if (Tiempos != null) lock (Tiempos) Tiempos.Add((UltimoCuadro - c.Hora) * 1000.0 / Stopwatch.Frequency);
                    desde.Restart();
                }
                else
                {
                    if (desde.Elapsed > (visto == 0 ? SinPrimero : SinCuadros)) 
                    {
                        Trancadas++;
                        Avisar(Que.SeTranco, p, 0, Duro(), Cuadros - antes);
                        return;
                    }
                    QuitarVieja();
                }
            }
        }
        finally
        {
            Rechazados += canal.Invalidos;
            _proceso = null;
            canal.PedirParar();
            // Solo se espera por las buenas si se está quitando la cámara; trancado o dañado, se cierra a la fuerza.
            if (!p.WaitForExit(_fin.WaitOne(0) ? 1500 : 200))
            {
                try { p.Kill(); p.WaitForExit(2000); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }

    /// <summary>Después de esto no se llama más a <c>cuadro</c>: la fuente ya se puede soltar. Puede tardar ~3.5 s si la cámara está trancada: fuera del hilo de la interfaz.</summary>
    public void Dispose() { _fin.Set(); _hilo.Join(); _fin.Dispose(); }

    /// <summary>Grupo de procesos de Windows que se cierra con la app, aunque la app se caiga.</summary>
    internal static class Trabajo
    {
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr sa, string? name);
        [DllImport("kernel32", SetLastError = true)] static extern int SetInformationJobObject(IntPtr job, int cls, void* info, int len);
        [DllImport("kernel32", SetLastError = true)] static extern int AssignProcessToJobObject(IntPtr job, IntPtr process);
        static readonly IntPtr Grupo = Crear();

        static IntPtr Crear()
        {
            IntPtr j = CreateJobObjectW(IntPtr.Zero, null);
            byte* info = stackalloc byte[144]; // JOBOBJECT_EXTENDED_LIMIT_INFORMATION (x64)
            new Span<byte>(info, 144).Clear();
            *(uint*)(info + 16) = 0x2000; // KILL_ON_JOB_CLOSE
            return j != IntPtr.Zero && SetInformationJobObject(j, 9, info, 144) != 0 ? j : IntPtr.Zero;
        }
        public static bool Meter(Process p) => Grupo != IntPtr.Zero && AssignProcessToJobObject(Grupo, p.Handle) != 0;
    }
}
