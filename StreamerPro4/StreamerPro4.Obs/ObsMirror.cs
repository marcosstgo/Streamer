using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using StreamerPro4.Obs.Interop;
using static StreamerPro4.Obs.Interop.Native;

namespace StreamerPro4.Obs;

/// <summary>
/// «sp4_espejo»: una fuente propia, privada y sin audio, que dibuja otra fuente tal cual (sin sus filtros de estilo).
/// El lienzo vertical pone espejos en sus escenas en vez de la fuente original, por dos razones:
/// 1) el estilo (forma, borde, sombra) es un filtro que vive en la fuente: si el vertical usara la misma fuente, una
///    cámara redonda en el horizontal saldría redonda también en el vertical. El espejo lleva su propio filtro.
/// 2) la captura sigue siendo una sola: el espejo no captura nada, solo dibuja la fuente que ya existe (y le avisa a
///    libobs que la está mostrando, para que una cámara que se apaga cuando nadie la ve siga prendida).
/// Costo: una llamada más por cuadro; los píxeles son los mismos.
/// <para>
/// Audio: libobs mezcla el audio de una escena elemento por elemento (obs-scene.c, scene_audio_render), y un espejo sin
/// audio no aporta nada. En «Horizontal + Vertical» eso es lo correcto: el audio sale de la escena horizontal y el lienzo
/// vertical no mezcla. En «Vertical» la escena horizontal ya no está en el programa, así que el espejo es el único camino
/// del audio de un video o una capturadora: para eso existe el tipo «sp4_espejo_audio» (OBS_SOURCE_COMPOSITE con
/// audio_render), que entrega a su escena la mezcla ya hecha de la fuente original (con su volumen, silencio y retraso),
/// igual que hace una escena con sus elementos. Solo se usa cuando el lienzo vertical mezcla el audio; en los demás
/// formatos el espejo sigue sin audio (ni un memcpy de más).
/// </para>
/// </summary>
public static unsafe class ObsMirror
{
    public const string TypeId = "sp4_espejo";
    /// <summary>El mismo espejo, que además entrega el audio de su fuente (solo en formato «Vertical»).</summary>
    public const string AudioTypeId = "sp4_espejo_audio";

    sealed class Instance { public IntPtr Self, Target; }

    static readonly ConcurrentDictionary<IntPtr, Instance> Instances = new();
    static IntPtr _idStr, _audioIdStr, _nameStr;
    static bool _registered;
    [ThreadStatic] static IntPtr _pendingTarget;
    [ThreadStatic] static int _bypass;

    /// <summary>
    /// Mayor que cero mientras un espejo dibuja su fuente (hilo de gráficos): el filtro de estilo de la fuente original se
    /// salta, así el vertical nunca hereda el estilo del horizontal.
    /// </summary>
    internal static bool Bypassing => _bypass > 0;

    public static bool IsRegistered => _registered;

    internal static void Register()
    {
        if (_registered) return;
        _idStr = Marshal.StringToCoTaskMemUTF8(TypeId);
        _nameStr = Marshal.StringToCoTaskMemUTF8("Streamer Pro: espejo");
        var info = new obs_source_info
        {
            id = _idStr,
            type = OBS_SOURCE_TYPE_INPUT,
            output_flags = OBS_SOURCE_VIDEO | OBS_SOURCE_CUSTOM_DRAW | OBS_SOURCE_SRGB,
            get_name = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&GetName,
            create = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)&Create,
            destroy = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Destroy,
            get_width = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetWidth,
            get_height = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint>)&GetHeight,
            video_render = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Render,
            enum_active_sources = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&EnumActive,
        };
        obs_register_source_s(&info, (nuint)sizeof(obs_source_info));
        _audioIdStr = Marshal.StringToCoTaskMemUTF8(AudioTypeId);
        info.id = _audioIdStr;
        info.output_flags |= OBS_SOURCE_COMPOSITE;
        info.audio_render = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, ulong*, IntPtr*, uint, nuint, nuint, byte>)&AudioRender;
        obs_register_source_s(&info, (nuint)sizeof(obs_source_info));
        _registered = true;
        ObsEngine.Emit(ObsLogLevel.Info, $"[espejo] fuentes «{TypeId}» y «{AudioTypeId}» registradas");
    }

    /// <summary>
    /// Crea un espejo de <paramref name="target"/> (privado: no sale en las listas). null si no se pudo.
    /// <paramref name="withAudio"/>: también entrega el audio de la fuente (solo cuando el lienzo del espejo mezcla el audio).
    /// </summary>
    public static ObsSource? Create(ObsEngine engine, ObsSource target, string name, bool withAudio = false) => engine.Invoke(() =>
    {
        if (!_registered || !target.IsAlive) return null;
        IntPtr t = obs_source_get_ref(target.Handle);
        if (t == IntPtr.Zero) return null;
        _pendingTarget = t;
        try
        {
            string type = withAudio ? AudioTypeId : TypeId;
            IntPtr h = obs_source_create_private(type, name, IntPtr.Zero);
            if (h == IntPtr.Zero) { obs_source_release(t); return null; }
            return ObsSource.Wrap(engine, h, type, name);
        }
        finally { _pendingTarget = IntPtr.Zero; }
    });

    /// <summary>¿Cuántos espejos hay vivos? (pruebas)</summary>
    public static int Count => Instances.Count;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr GetName(IntPtr typeData) => _nameStr;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static IntPtr Create(IntPtr settings, IntPtr source)
    {
        try
        {
            IntPtr t = _pendingTarget;
            _pendingTarget = IntPtr.Zero;
            if (t == IntPtr.Zero) return IntPtr.Zero; // solo se crean desde ObsMirror.Create
            Instances[source] = new Instance { Self = source, Target = t };
            return source;
        }
        catch { return IntPtr.Zero; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Destroy(IntPtr data)
    {
        try
        {
            if (Instances.TryRemove(data, out var inst) && inst.Target != IntPtr.Zero) obs_source_release(inst.Target);
        }
        catch { }
    }

    // El tamaño de la fuente sin sus filtros (el estilo del horizontal le agrega margen para la sombra).
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetWidth(IntPtr data)
    {
        try { return Instances.TryGetValue(data, out var i) ? obs_source_get_base_width(i.Target) : 0; } catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static uint GetHeight(IntPtr data)
    {
        try { return Instances.TryGetValue(data, out var i) ? obs_source_get_base_height(i.Target) : 0; } catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void Render(IntPtr data, IntPtr effect)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst)) return;
            _bypass++;
            try { obs_source_video_render(inst.Target); }
            finally { _bypass--; }
        }
        catch { }
    }

    /// <summary>
    /// audio_render del espejo con audio (hilo de audio de libobs). La fuente original ya se procesó en este ciclo (libobs
    /// recorre el árbol de hijos a padres), así que basta copiar su mezcla, con su marca de tiempo, a los búferes del
    /// espejo: <paramref name="output"/> apunta a ellos (float* [MAX_AUDIO_MIXES][MAX_AUDIO_CHANNELS]).
    /// Sin audio todavía (o pendiente) se devuelve false, como hace una escena: libobs lo trata como silencio.
    /// </summary>
    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static byte AudioRender(IntPtr data, ulong* tsOut, IntPtr* output, uint mixers, nuint channels, nuint sampleRate)
    {
        try
        {
            if (!Instances.TryGetValue(data, out var inst) || inst.Target == IntPtr.Zero) return 0;
            IntPtr t = inst.Target;
            if (obs_source_audio_pending(t)) return 0;
            ulong ts = obs_source_get_audio_timestamp(t);
            if (ts == 0) return 0;
            IntPtr* child = stackalloc IntPtr[MAX_AUDIO_MIXES * MAX_AUDIO_CHANNELS];
            obs_source_get_audio_mix(t, child);
            int ch = (int)Math.Min(channels, (nuint)MAX_AUDIO_CHANNELS);
            long bytes = AUDIO_OUTPUT_FRAMES * sizeof(float);
            for (int mix = 0; mix < MAX_AUDIO_MIXES; mix++)
            {
                if ((mixers & (1u << mix)) == 0) continue;
                for (int c = 0; c < ch; c++)
                {
                    IntPtr src = child[mix * MAX_AUDIO_CHANNELS + c], dst = output[mix * MAX_AUDIO_CHANNELS + c];
                    if (src != IntPtr.Zero && dst != IntPtr.Zero) Buffer.MemoryCopy((void*)src, (void*)dst, bytes, bytes);
                }
            }
            *tsOut = ts;
            return 1;
        }
        catch { return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    static void EnumActive(IntPtr data, IntPtr callback, IntPtr param)
    {
        try
        {
            if (Instances.TryGetValue(data, out var inst) && callback != IntPtr.Zero)
                ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)callback)(inst.Self, inst.Target, param);
        }
        catch { }
    }
}
