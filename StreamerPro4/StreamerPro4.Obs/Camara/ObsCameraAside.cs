using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using StreamerPro4.Camara;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>Una falla de la cámara aparte, para el registro y el informe. Proceso 0 = ni siquiera arrancó.</summary>
/// <param name="Crashed">Windows puede haber anotado qué archivo falló. También si se trancó: en una PC lenta, mientras Windows lo anota parece trancada.</param>
public sealed record CameraAsideFault(string Text, int Pid, DateTime StartedUtc, bool Crashed);

/// <summary>
/// «sp4_camara_aparte»: una cámara que se abre en otro programa (sp4-camara.exe) y llega por memoria compartida. Si la pieza
/// de esa cámara falla se cae ese programa, no la app: la transmisión sigue y la cámara se vuelve a abrir sola.
/// Entiende los mismos ajustes que dshow_input, así lo demás (compartirla entre escenas, mantenerla activa…) no cambia.
/// </summary>
public static unsafe class ObsCameraAside
{
    public const string TypeId = "sp4_camara_aparte";
    public const string HelperName = "sp4-camara.exe";
    /// <summary>Solo pruebas: la cámara inventada, y la falla que hace el programa en cada arranque («memoria:60»…).</summary>
    public const string TestCamera = CamaraAparte.Sintetica;
    public static bool AllowTestCamera { get; set; }
    public static Func<int, string>? TestFault { get; set; }

    /// <summary>Algo falló. Llega en el hilo de la cámara: quien escucha no se queda ahí.</summary>
    public static event Action<CameraAsideFault>? Faulted;

    static string Helper => Path.Combine(AppContext.BaseDirectory, HelperName);
    static bool _registered;
    static IntPtr _idStr, _nameStr;
    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();

    /// <summary>¿Esta cámara va aparte? No, si falta el programa: se abre como siempre.</summary>
    public static bool Handles(string? deviceId) => _registered && (CamaraAparte.Va(deviceId) || AllowTestCamera && deviceId == TestCamera) && File.Exists(Helper);

    /// <summary>Cuántos programas de cámara hay abiertos, cuántas veces arrancaron y cuántas fallaron (autotest).</summary>
    public static (int Open, int Starts, int Faults, int Frames) Totals
    {
        get
        {
            int o = 0, s = 0, f = 0, c = 0;
            foreach (var i in Instances.Values)
                if (i.Camera is { } x) { if (x.Proceso != null) o++; s += x.Arranques; f += x.Caidas + x.Trancadas; c += x.Cuadros; }
            return (o, s, f, c);
        }
    }

    // ------------------------------------------------------------------ las listas, sin cargar la pieza de la cámara en la app

    /// <summary>
    /// ¿Está instalada una cámara de estas? Se mira en el registro de Windows: armar la lista con dshow_input carga la pieza
    /// de cada cámara dentro de la app.
    /// </summary>
    static bool Installed()
    {
        try
        {
            using var k = Registry.ClassesRoot.OpenSubKey(@"CLSID\{860BB310-5D01-11d0-BD3B-00A0C911CE86}\Instance");
            foreach (string n in k?.GetSubKeyNames() ?? Array.Empty<string>())
                using (var i = k!.OpenSubKey(n)) if (CamaraAparte.Va(i?.GetValue("FriendlyName") as string)) return true;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return false;
    }

    /// <summary>Las cámaras de la PC, o null si no hace falta hacerlo aparte o no se pudo (entonces, como siempre).</summary>
    internal static IReadOnlyList<PropertyItem>? List()
    {
        if (!_registered || !File.Exists(Helper) || !Installed()) return null;
        // Si la pieza de alguna cámara tumba o tranca la lista, solo los nombres: así no se carga ninguna.
        var l = (Ask("lista") ?? Ask("nombres"))?.Select(x => x.Split('\t')).Where(x => x.Length == 2).Select(x => new PropertyItem(x[1], x[0])).ToList();
        return l is { Count: > 0 } ? l : null;
    }

    /// <summary>Los modos de una cámara que va aparte. Vacía si no los dijo: la cámara abre con el que prefiera.</summary>
    internal static IReadOnlyList<DeviceMode> Modes(string deviceId) => ParseModes(Ask("modos", deviceId) ?? Array.Empty<string>());

    internal static IReadOnlyList<DeviceMode> ParseModes(IEnumerable<string> lines)
    {
        var all = new List<(int W, int H, double Fps, long Format)>();
        foreach (var line in lines)
        {
            var p = line.Split('\t');
            if (p.Length == 4 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) && w > 0 && h > 0
                && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double fps) && fps > 0 && int.TryParse(p[3], out int f))
                all.Add((w, h, Math.Round(fps, 2), (Formato)f switch { Formato.NV12 => 201, Formato.YUY2 => 301, _ => 0 }));
        }
        return all.GroupBy(m => (m.W, m.H)).Select(g => new DeviceMode(g.Key.W, g.Key.H,
            g.Select(m => m.Fps).Distinct().OrderByDescending(x => x).ToList(), g.Select(m => m.Format).Where(f => f != 0).Distinct().ToList())).ToList();
    }

    static IReadOnlyList<string>? Ask(params string[] args)
    {
        try
        {
            var si = new ProcessStartInfo(Helper) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = AppContext.BaseDirectory };
            foreach (var a in args) si.ArgumentList.Add(a);
            using var p = Process.Start(si)!;
            CamaraRemota.Trabajo.Meter(p); // si la app se cierra mientras tanto, se va con ella
            var text = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(8000)) { p.Kill(); ObsEngine.Emit(ObsLogLevel.Warning, $"[cámara aparte] «{args[0]}» no contestó en 8 s"); return null; }
            if (p.ExitCode != 0) { ObsEngine.Emit(ObsLogLevel.Warning, $"[cámara aparte] «{args[0]}» falló (código 0x{p.ExitCode:X8})"); return null; }
            return text.Wait(2000) ? text.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
            ObsEngine.Emit(ObsLogLevel.Warning, $"[cámara aparte] «{args[0]}» no se pudo correr: {ex.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------------ la fuente

    /// <summary>struct obs_source_frame de libobs 33.0.3 (obs.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Frame
    {
        public fixed ulong Data[8];
        public fixed uint Line[8];
        public uint W, H; public ulong Time; public int Format;
        public fixed float Matrix[16];
        public byte FullRange; public ushort MaxLuminance;
        public fixed float Min[3], Max[3];
        public byte Flip, Flags, Trc; public int Refs; public byte Previous;
    }

    /// <summary>Los colores escogidos en «Avanzado» (enum video_colorspace y video_range_type; 0 = automático).</summary>
    sealed record Colors(int Space, int Range);

    sealed class Instance
    {
        public required string Name { get; init; }
        /// <summary>La fuente de libobs; cero = soltada. Solo se toca con <see cref="Out"/>: nadie escribe en una que ya no está.</summary>
        public IntPtr Source;
        public readonly object Out = new();
        // Lo que se quiere. Con State.
        public readonly object State = new();
        public CamaraRemota.Pedido? Want;
        public bool OnlyWhenShown = true, Shown, Gone, Working;
        public volatile Colors Look = new(0, 0);
        // Solo el hilo que abre y cierra (uno a la vez).
        public CamaraRemota.Pedido? Open;
        public volatile CamaraRemota? Camera;
        // Solo el hilo de la cámara.
        public Frame Mark; public int W, H; public Formato Format; public Colors? Used;
        public int FaultsInRow;

        public CamaraRemota.Pedido? Target => Gone || OnlyWhenShown && !Shown ? null : Want;
    }

    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: cámara aparte");
        var info = new obs_source_info
        {
            id = _idStr,
            type = OBS_SOURCE_TYPE_INPUT,
            output_flags = OBS_SOURCE_VIDEO | OBS_SOURCE_ASYNC | OBS_SOURCE_DO_NOT_DUPLICATE,
            get_name = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&GetName,
            create = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&Create,
            destroy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Destroy,
            update = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Update,
            show = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Show,
            hide = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Hide,
        };
        obs_register_source_s(&info, (nuint)sizeof(obs_source_info));
        _registered = true;
        if (!File.Exists(Helper)) ObsEngine.Emit(ObsLogLevel.Warning, $"[cámara aparte] falta {HelperName}: la GoPro se abre como las demás");
    }

    /// <summary>Lo que se le pide a la cámara, desde los ajustes de dshow_input (SourceFactory.SettingsFor).</summary>
    internal static (int W, int H, double Fps) Size(long resType, string? resolution, long interval, double canvasFps)
    {
        var p = (resolution ?? "").Split('x');
        if (resType != 1 || p.Length != 2 || !int.TryParse(p[0], out int w) || !int.TryParse(p[1], out int h) || w <= 0 || h <= 0) return (0, 0, canvasFps); // automático: el modo que prefiera, sin pasar más cuadros que el lienzo
        return (w, h, interval > 0 ? 1e7 / interval : canvasFps);
    }

    static void Read(Instance inst, IntPtr source, IntPtr settings)
    {
        string S(string k) => Str(obs_data_get_string(settings, k)) ?? "";
        long I(string k) => obs_data_get_int(settings, k);
        double canvas = obs_get_video_info(out var v) && v.fps_den > 0 ? (double)v.fps_num / v.fps_den : 30;
        var (w, h, fps) = Size(I("res_type"), S("resolution"), I("frame_interval"), canvas);
        string id = S("video_device_id");
        inst.Look = new Colors(S("color_space") switch { "601" => 1, "709" => 2, _ => 0 }, S("color_range") switch { "partial" => 1, "full" => 2, _ => 0 });
        obs_source_set_async_unbuffered(source, I("buffering") != 1); // automático = sin espera, como dshow_input con video sin comprimir
        lock (inst.State)
        {
            inst.Want = id.Length == 0 ? null : new(id, w, h, fps);
            inst.OnlyWhenShown = obs_data_get_bool(settings, "deactivate_when_not_showing");
        }
        Reconcile(inst);
    }

    /// <summary>
    /// Abre, cierra o cambia la cámara hasta que esté como se quiere, en su propio hilo: cerrar una trancada tarda unos
    /// segundos y nadie puede esperarla (ni la interfaz ni el hilo de video).
    /// </summary>
    static void Reconcile(Instance inst)
    {
        lock (inst.State)
        {
            if (inst.Working || Equals(inst.Target, inst.Open)) return;
            inst.Working = true;
        }
        new Thread(() =>
        {
            while (true) try
            {
                CamaraRemota.Pedido? want;
                lock (inst.State)
                {
                    want = inst.Target;
                    if (Equals(want, inst.Open)) { inst.Working = false; return; }
                }
                var old = inst.Camera;
                old?.Dispose();
                inst.Camera = null;
                inst.FaultsInRow = 0;
                lock (inst.State) want = inst.Target; // cerrar tarda: mientras tanto la pudieron apagar o quitar
                if (want == null) Clear(inst); // como dshow_input al soltar la cámara: sin imagen vieja
                else inst.Camera = new CamaraRemota(Helper, want, (in Cuadro c) => Push(inst, c), () => Clear(inst), TestFault, s => Tell(inst, s));
                if (old != null || want != null) ObsEngine.Emit(ObsLogLevel.Info, $"[cámara aparte] «{inst.Name}»: {(want == null ? "cerrada" : $"abriendo {(want.Ancho > 0 ? FormattableString.Invariant($"{want.Ancho}x{want.Alto} a {want.Fps:0.##}") : "en automático")}")}");
                lock (inst.State) inst.Open = want;
            }
            catch (Exception ex) // p. ej. sin memoria para otro hilo: la app sigue, y se intenta de nuevo al rato
            {
                ObsEngine.Emit(ObsLogLevel.Warning, $"[cámara aparte] «{inst.Name}»: {ex.GetType().Name}: {ex.Message}");
                try { inst.Camera?.Dispose(); Clear(inst); } catch { }
                inst.Camera = null;
                lock (inst.State) inst.Open = null;
                Thread.Sleep(5000);
            }
        }) { IsBackground = true, Name = "camara aparte: abrir" }.Start();
    }

    static void Clear(Instance inst)
    {
        lock (inst.Out) if (inst.Source != IntPtr.Zero) obs_source_output_video(inst.Source, IntPtr.Zero);
    }

    /// <summary>En el hilo de la cámara. libobs hace su propia copia aquí adentro.</summary>
    static void Push(Instance inst, in Cuadro c)
    {
        var look = inst.Look;
        fixed (Frame* m = &inst.Mark)
        {
            if (c.Ancho != inst.W || c.Alto != inst.H || c.Formato != inst.Format || !ReferenceEquals(look, inst.Used))
            {
                *m = default;
                (inst.W, inst.H, inst.Format, inst.Used) = (c.Ancho, c.Alto, c.Formato, look);
                m->W = (uint)c.Ancho; m->H = (uint)c.Alto; m->Format = (int)c.Formato; m->Line[0] = (uint)c.Paso;
                if (c.Formato == Formato.NV12) m->Line[1] = (uint)c.Paso;
                if (c.Formato == Formato.I420) m->Line[1] = m->Line[2] = (uint)c.Paso / 2;
                int range = c.Formato == Formato.BGRX || look.Range == 2 ? 2 : 1;
                m->FullRange = (byte)(range == 2 ? 1 : 0);
                video_format_get_parameters_for_format(look.Space, range, (int)c.Formato, m->Matrix, m->Min, m->Max);
            }
            long luma = (long)c.Ancho * c.Alto;
            m->Data[0] = (ulong)c.Datos;
            if (c.Formato is Formato.NV12 or Formato.I420) m->Data[1] = (ulong)(c.Datos + luma);
            if (c.Formato == Formato.I420) m->Data[2] = (ulong)(c.Datos + luma + luma / 4);
            m->Flip = (byte)(c.AlReves ? 1 : 0);
            m->Time = (ulong)Canal.Ns(c.Hora);
            lock (inst.Out) if (inst.Source != IntPtr.Zero) obs_source_output_video(inst.Source, (IntPtr)m);
        }
    }

    /// <summary>Al registro. Si falla sin parar, las cinco primeras y después una de cada treinta: el registro no se llena.</summary>
    static void Tell(Instance inst, CamaraRemota.Suceso s)
    {
        string S(long ms) => (ms / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";
        if (s.Que == CamaraRemota.Que.Abrio)
        {
            ObsEngine.Emit(ObsLogLevel.Info, $"[cámara aparte] «{inst.Name}»: {(inst.FaultsInRow > 0 ? "volvió sola" : "primera imagen")} a los {S(s.Ms)} ({s.Imagen}, proceso {s.Proceso})");
            return;
        }
        if (s.Que != CamaraRemota.Que.NoAbrio && s.Cuadros > 300) inst.FaultsInRow = 0; // corrió bien un rato: es otra falla, no la misma
        int n = ++inst.FaultsInRow;
        if (n > 5 && n % 30 != 0) return;
        string what = s.Que switch
        {
            CamaraRemota.Que.SeCayo => $"se cayó su programa a los {S(s.Ms)}, con {s.Cuadros} cuadros (código 0x{s.Salida:X8})",
            CamaraRemota.Que.SeTranco => $"se trancó a los {S(s.Ms)}, con {s.Cuadros} cuadros",
            CamaraRemota.Que.NoAbrio => $"no abrió (error 0x{s.Salida:X8})",
            _ => $"su programa no arrancó (error 0x{s.Salida:X8})",
        };
        string text = $"Cámara «{inst.Name}»: {what}. Falla {n} seguida; la app sigue y se vuelve a abrir sola";
        ObsEngine.Emit(ObsLogLevel.Warning, "[cámara aparte] " + text);
        Faulted?.Invoke(new(text, s.Proceso, s.DesdeUtc, s.Que is CamaraRemota.Que.SeCayo or CamaraRemota.Que.SeTranco));
    }

    // ------------------------------------------------------------------ callbacks de libobs (nunca lanzan)

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr GetName(IntPtr typeData) => _nameStr;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr Create(IntPtr settings, IntPtr source)
    {
        try
        {
            var inst = new Instance { Name = Str(obs_source_get_name(source)) ?? "", Source = source };
            Instances[source] = inst;
            Read(inst, source, settings);
            return source;
        }
        catch { Instances.TryRemove(source, out _); return IntPtr.Zero; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Update(IntPtr data, IntPtr settings)
    {
        try { if (Instances.TryGetValue(data, out var inst)) Read(inst, data, settings); } catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Show(IntPtr data) => SetShown(data, true);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Hide(IntPtr data) => SetShown(data, false);

    static void SetShown(IntPtr data, bool on)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst)) return;
            lock (inst.State) inst.Shown = on;
            Reconcile(inst);
        }
        catch { }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Destroy(IntPtr data)
    {
        try
        {
            if (!Instances.TryRemove(data, out var inst)) return;
            lock (inst.Out) inst.Source = IntPtr.Zero; // espera, si acaso, a que termine la copia de un cuadro
            lock (inst.State) inst.Gone = true;
            Reconcile(inst);
        }
        catch { }
    }
}
