// P/Invoke mínimo a obs.dll (libobs de OBS Studio 33.x, Windows x64).
// Las firmas salen de libobs/obs.h y libobs/obs-data.h de la etiqueta 33.0.3.
// libobs es GPL-2.0-or-later: cualquier programa que la cargue así forma una obra combinada (ver README).
using System.Runtime.InteropServices;

namespace ObsProto;

[StructLayout(LayoutKind.Sequential)]
internal struct obs_video_info
{
    public IntPtr graphics_module;   // const char*  ("libobs-d3d11")
    public uint fps_num;
    public uint fps_den;
    public uint base_width;
    public uint base_height;
    public uint output_width;
    public uint output_height;
    public int output_format;        // enum video_format: 2 = NV12
    public uint adapter;
    [MarshalAs(UnmanagedType.U1)] public bool gpu_conversion;
    public int colorspace;           // enum video_colorspace: 2 = 709
    public int range;                // enum video_range_type: 1 = partial
    public int scale_type;           // enum obs_scale_type: 2 = bicubic
}

[StructLayout(LayoutKind.Sequential)]
internal struct obs_audio_info
{
    public uint samples_per_sec;
    public int speakers;             // enum speaker_layout: 2 = stereo
}

internal static unsafe class Obs
{
    const string Lib = "obs";

    public const int OBS_VIDEO_SUCCESS = 0;

    [DllImport(Lib)] public static extern IntPtr obs_get_version_string();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_startup([MarshalAs(UnmanagedType.LPUTF8Str)] string locale, IntPtr moduleConfigPath, IntPtr store);
    [DllImport(Lib)] public static extern void obs_shutdown();
    [DllImport(Lib)] public static extern void obs_add_data_path([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Lib)] public static extern int obs_reset_video(ref obs_video_info ovi);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_reset_audio(ref obs_audio_info oai);

    [DllImport(Lib)] public static extern int obs_open_module(out IntPtr module, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string dataPath);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_init_module(IntPtr module);
    [DllImport(Lib)] public static extern void obs_post_load_modules();
    [DllImport(Lib)] public static extern void obs_log_loaded_modules();

    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_source_types(nuint idx, out IntPtr id);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_encoder_types(nuint idx, out IntPtr id);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_output_types(nuint idx, out IntPtr id);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_service_types(nuint idx, out IntPtr id);

    [DllImport(Lib)] public static extern IntPtr obs_get_video();
    [DllImport(Lib)] public static extern IntPtr obs_get_audio();

    [DllImport(Lib)] public static extern IntPtr obs_data_create();
    [DllImport(Lib)] public static extern void obs_data_release(IntPtr data);
    [DllImport(Lib)] public static extern void obs_data_set_string(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string val);
    [DllImport(Lib)] public static extern void obs_data_set_int(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, long val);
    [DllImport(Lib)] public static extern void obs_data_set_bool(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.U1)] bool val);

    [DllImport(Lib)] public static extern IntPtr obs_source_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_source_release(IntPtr source);
    [DllImport(Lib)] public static extern uint obs_source_get_width(IntPtr source);
    [DllImport(Lib)] public static extern uint obs_source_get_height(IntPtr source);
    [DllImport(Lib)] public static extern void obs_set_output_source(uint channel, IntPtr source);

    [DllImport(Lib)] public static extern IntPtr obs_video_encoder_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern IntPtr obs_audio_encoder_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, nuint mixerIdx, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_encoder_set_video(IntPtr encoder, IntPtr video);
    [DllImport(Lib)] public static extern void obs_encoder_set_audio(IntPtr encoder, IntPtr audio);
    [DllImport(Lib)] public static extern void obs_encoder_release(IntPtr encoder);

    [DllImport(Lib)] public static extern IntPtr obs_service_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_service_release(IntPtr service);

    [DllImport(Lib)] public static extern IntPtr obs_output_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_output_set_video_encoder(IntPtr output, IntPtr encoder);
    [DllImport(Lib)] public static extern void obs_output_set_audio_encoder(IntPtr output, IntPtr encoder, nuint idx);
    [DllImport(Lib)] public static extern void obs_output_set_service(IntPtr output, IntPtr service);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_start(IntPtr output);
    [DllImport(Lib)] public static extern void obs_output_stop(IntPtr output);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_active(IntPtr output);
    [DllImport(Lib)] public static extern IntPtr obs_output_get_last_error(IntPtr output);
    [DllImport(Lib)] public static extern ulong obs_output_get_total_bytes(IntPtr output);
    [DllImport(Lib)] public static extern int obs_output_get_total_frames(IntPtr output);
    [DllImport(Lib)] public static extern int obs_output_get_frames_dropped(IntPtr output);
    [DllImport(Lib)] public static extern int obs_output_get_connect_time_ms(IntPtr output);
    [DllImport(Lib)] public static extern void obs_output_release(IntPtr output);

    // Registro de libobs: base_set_log_handler(handler, param). El mensaje llega como printf + va_list.
    [DllImport(Lib)] public static extern void base_set_log_handler(delegate* unmanaged[Cdecl]<int, byte*, IntPtr, IntPtr, void> handler, IntPtr param);

    public static string? Str(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);
}

internal static unsafe class Win32
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetDllDirectoryW(string path);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr AddDllDirectory(string path);
    // En Windows x64 un va_list es un char*: msvcrt lo formatea igual que libobs.
    [DllImport("msvcrt", CallingConvention = CallingConvention.Cdecl)]
    public static extern int _vsnprintf(byte* buffer, nuint count, byte* format, IntPtr args);
}
