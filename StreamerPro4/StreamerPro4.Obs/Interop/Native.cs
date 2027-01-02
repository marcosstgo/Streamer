// P/Invoke a obs.dll (libobs de OBS Studio 33.x, Windows x64).
// Las firmas salen de libobs/obs.h, obs-data.h, obs-properties.h, graphics/graphics.h y util/base.h de la etiqueta 33.0.3.
// libobs es GPL-2.0-or-later: Streamer Pro 4 la carga sin modificar y se distribuye bajo GPL-3.0-or-later.
using System.Runtime.InteropServices;

namespace StreamerPro4.Obs.Interop;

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

/// <summary>struct gs_init_data (graphics.h). En Windows, gs_window es { void *hwnd; }.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct gs_init_data
{
    public IntPtr hwnd;
    public uint cx;
    public uint cy;
    public uint num_backbuffers;
    public int format;               // enum gs_color_format: 5 = GS_BGRA
    public int zsformat;             // enum gs_zstencil_format: 0 = GS_ZS_NONE
    public uint adapter;
}

/// <summary>
/// struct obs_source_info de libobs 33.0.3 (obs-source.h), campo por campo y en el mismo orden. Todos los punteros a
/// funciones son IntPtr (se llenan con punteros de métodos UnmanagedCallersOnly). Se registra con su tamaño completo:
/// obs_register_source_s copia lo que se le da y rechaza un tamaño más grande que el suyo.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct obs_source_info
{
    public IntPtr id;
    public int type;
    public uint output_flags;
    public IntPtr get_name, create, destroy, get_width, get_height;
    public IntPtr get_defaults, get_properties, update, activate, deactivate, show, hide, video_tick, video_render;
    public IntPtr filter_video, filter_audio, enum_active_sources, save, load;
    public IntPtr mouse_click, mouse_move, mouse_wheel, focus, key_click, filter_remove;
    public IntPtr type_data, free_type_data, audio_render, enum_all_sources, transition_start, transition_stop;
    public IntPtr get_defaults2, get_properties2, audio_mix;
    public int icon_type;
    public IntPtr media_play_pause, media_restart, media_stop, media_next, media_previous;
    public IntPtr media_get_duration, media_get_time, media_set_time, media_get_state;
    public uint version;
    public IntPtr unversioned_id, missing_files, video_get_color_space, filter_add, get_dark_icon, get_light_icon;
}

internal static unsafe class Native
{
    public const string Lib = "obs";

    public const int OBS_VIDEO_SUCCESS = 0;
    public const int GS_BGRA = 5;
    public const int OBS_BOUNDS_SCALE_INNER = 2;
    public const uint OBS_SOURCE_VIDEO = 1 << 0;
    public const uint OBS_SOURCE_AUDIO = 1 << 1;
    /// <summary>La fuente entrega cuadros cuando los tiene (obs_source_output_video).</summary>
    public const uint OBS_SOURCE_ASYNC = 1 << 2;
    public const uint OBS_SOURCE_DO_NOT_DUPLICATE = 1 << 7;
    public const int OBS_FADER_LOG = 2;
    public const int MAX_AUDIO_CHANNELS = 8;

    // --- Arranque y apagado ---
    [DllImport(Lib)] public static extern IntPtr obs_get_version_string();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_startup([MarshalAs(UnmanagedType.LPUTF8Str)] string locale, IntPtr moduleConfigPath, IntPtr store);
    [DllImport(Lib)] public static extern void obs_shutdown();
    [DllImport(Lib)] public static extern void obs_enum_sources(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte> proc, IntPtr param);
    [DllImport(Lib)] public static extern void obs_enum_scenes(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte> proc, IntPtr param);
    [DllImport(Lib)] public static extern IntPtr obs_source_get_name(IntPtr source);
    // Desde OBS 28 las fuentes se destruyen en un hilo aparte: hay que esperar esa cola antes de obs_shutdown.
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_wait_for_destroy_queue();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_initialized();
    [DllImport(Lib)] public static extern void obs_add_data_path([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Lib)] public static extern int obs_reset_video(ref obs_video_info ovi);
    /// <summary>Nivel de blanco SDR y pico nominal HDR en nits. Sin llamarla quedan en 0 (libobs no les pone valor).</summary>
    [DllImport(Lib)] public static extern void obs_set_video_levels(float sdrWhiteLevel, float hdrNominalPeakLevel);
    [DllImport(Lib)] public static extern float obs_get_video_sdr_white_level();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_get_video_info(out obs_video_info ovi);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_reset_audio(ref obs_audio_info oai);

    [DllImport(Lib)] public static extern int obs_open_module(out IntPtr module, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string dataPath);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_init_module(IntPtr module);
    [DllImport(Lib)] public static extern void obs_post_load_modules();

    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_source_types(nuint idx, out IntPtr id);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_encoder_types(nuint idx, out IntPtr id);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_enum_output_types(nuint idx, out IntPtr id);

    [DllImport(Lib)] public static extern IntPtr obs_get_video();
    /// <summary>Hora (ns) del cuadro que se está dibujando.</summary>
    [DllImport(Lib)] public static extern ulong obs_get_video_frame_time();
    [DllImport(Lib)] public static extern IntPtr obs_get_audio();
    [DllImport(Lib)] public static extern double obs_get_active_fps();
    [DllImport(Lib)] public static extern uint obs_get_lagged_frames();
    [DllImport(Lib)] public static extern ulong obs_get_average_frame_time_ns();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_is_output_protocol_registered([MarshalAs(UnmanagedType.LPUTF8Str)] string protocol);
    [DllImport(Lib)] public static extern uint obs_get_total_frames();
    [DllImport(Lib)] public static extern uint video_output_get_skipped_frames(IntPtr video);
    [DllImport(Lib)] public static extern uint video_output_get_total_frames(IntPtr video);

    // --- obs_data ---
    [DllImport(Lib)] public static extern IntPtr obs_data_create();
    [DllImport(Lib)] public static extern void obs_data_release(IntPtr data);
    [DllImport(Lib)] public static extern void obs_data_set_string(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string val);
    [DllImport(Lib)] public static extern void obs_data_set_int(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, long val);
    [DllImport(Lib)] public static extern void obs_data_set_double(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, double val);
    [DllImport(Lib)] public static extern void obs_data_set_bool(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.U1)] bool val);
    [DllImport(Lib)] public static extern IntPtr obs_data_get_string(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_data_get_bool(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern long obs_data_get_int(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    // --- Fuentes ---
    [DllImport(Lib)] public static extern IntPtr obs_source_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern IntPtr obs_source_create_private([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings);
    [DllImport(Lib)] public static extern void obs_source_release(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_remove(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_inc_showing(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_output_video(IntPtr source, IntPtr frame);
    [DllImport(Lib)] public static extern void obs_source_set_async_unbuffered(IntPtr source, [MarshalAs(UnmanagedType.U1)] bool unbuffered);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool video_format_get_parameters_for_format(int colorSpace, int range, int format, float* matrix, float* min, float* max);
    [DllImport(Lib)] public static extern void obs_source_dec_showing(IntPtr source);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool obs_source_showing(IntPtr source);
    [DllImport(Lib)] public static extern uint obs_source_get_width(IntPtr source);
    [DllImport(Lib)] public static extern uint obs_source_get_height(IntPtr source);
    [DllImport(Lib)] public static extern uint obs_source_get_output_flags(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_update(IntPtr source, IntPtr settings);
    [DllImport(Lib)] public static extern void obs_source_set_volume(IntPtr source, float volume);
    [DllImport(Lib)] public static extern float obs_source_get_volume(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_set_muted(IntPtr source, [MarshalAs(UnmanagedType.U1)] bool muted);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_source_muted(IntPtr source);
    [DllImport(Lib)] public static extern void obs_set_output_source(uint channel, IntPtr source);

    // --- Filtros (obs.h 33.0.3): el padre toma su propia referencia al agregar y la suelta al quitar o al destruirse. ---
    [DllImport(Lib)] public static extern void obs_source_filter_add(IntPtr source, IntPtr filter);
    [DllImport(Lib)] public static extern void obs_source_filter_remove(IntPtr source, IntPtr filter);
    [DllImport(Lib)] public static extern nuint obs_source_filter_count(IntPtr source);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_source_enabled(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_set_enabled(IntPtr source, [MarshalAs(UnmanagedType.U1)] bool enabled);
    // Retraso del audio de una fuente (nanosegundos; positivo = el audio sale más tarde).
    [DllImport(Lib)] public static extern void obs_source_set_sync_offset(IntPtr source, long offset);
    [DllImport(Lib)] public static extern long obs_source_get_sync_offset(IntPtr source);

    // --- Escuchar (monitoreo de audio, obs.h de 33.0.3). Las de «monitoring_type» están marcadas OBS_DEPRECATED y escriben
    // «… is deprecated» en el registro en cada llamada; las de «monitoring_enabled» están exportadas en el obs.dll 33.0.3
    // (revisado en la tabla de exportaciones) y hacen lo mismo que MONITOR_AND_OUTPUT / NONE.
    public const int OBS_MONITORING_TYPE_NONE = 0;
    public const int OBS_MONITORING_TYPE_MONITOR_AND_OUTPUT = 2;
    [DllImport(Lib)] public static extern void obs_source_set_monitoring_enabled(IntPtr source, [MarshalAs(UnmanagedType.U1)] bool enabled);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_source_get_monitoring_enabled(IntPtr source);
    /// <summary>typedef bool (*obs_enum_audio_device_cb)(void *data, const char *name, const char *id);</summary>
    [DllImport(Lib)] public static extern void obs_enum_audio_monitoring_devices(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, byte> cb, IntPtr data);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_set_audio_monitoring_device([MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Lib)] public static extern void obs_get_audio_monitoring_device(out IntPtr name, out IntPtr id);

    // --- Control de medios (obs.h 33.0.3, «Media controls») y señales de la fuente ---
    // enum obs_media_state (obs-source.h): NONE, PLAYING, OPENING, BUFFERING, PAUSED, STOPPED, ENDED, ERROR.
    public const int OBS_MEDIA_STATE_NONE = 0, OBS_MEDIA_STATE_PLAYING = 1, OBS_MEDIA_STATE_OPENING = 2, OBS_MEDIA_STATE_BUFFERING = 3,
        OBS_MEDIA_STATE_PAUSED = 4, OBS_MEDIA_STATE_STOPPED = 5, OBS_MEDIA_STATE_ENDED = 6, OBS_MEDIA_STATE_ERROR = 7;
    [DllImport(Lib)] public static extern void obs_source_media_play_pause(IntPtr source, [MarshalAs(UnmanagedType.U1)] bool pause);
    [DllImport(Lib)] public static extern void obs_source_media_restart(IntPtr source);
    [DllImport(Lib)] public static extern void obs_source_media_stop(IntPtr source);
    [DllImport(Lib)] public static extern long obs_source_media_get_duration(IntPtr source);
    [DllImport(Lib)] public static extern long obs_source_media_get_time(IntPtr source);
    [DllImport(Lib)] public static extern int obs_source_media_get_state(IntPtr source);
    [DllImport(Lib)] public static extern IntPtr obs_source_get_signal_handler(IntPtr source);

    // --- Propiedades (listas de monitores, ventanas y dispositivos de audio) ---
    [DllImport(Lib)] public static extern IntPtr obs_source_properties(IntPtr source);
    /// <summary>Le dice a libobs qué aparato usa una fuente de audio del sistema (nulo = ninguno: deja de apuntarla).</summary>
    [DllImport(Lib)] public static extern void obs_source_audio_output_capture_device_changed(IntPtr source, IntPtr deviceId);
    public const int OBS_TASK_AUDIO = 2;
    [DllImport(Lib)] public static extern unsafe void obs_queue_task(int type, delegate* unmanaged[Cdecl]<IntPtr, void> task, IntPtr param, [MarshalAs(UnmanagedType.U1)] bool wait);
    /// <summary>Las propiedades de un tipo de fuente, sin crear ninguna.</summary>
    [DllImport(Lib)] public static extern IntPtr obs_get_source_properties([MarshalAs(UnmanagedType.LPUTF8Str)] string id);
    [DllImport(Lib)] public static extern void obs_properties_destroy(IntPtr props);
    [DllImport(Lib)] public static extern IntPtr obs_properties_get(IntPtr props, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern nuint obs_property_list_item_count(IntPtr p);
    [DllImport(Lib)] public static extern IntPtr obs_property_list_item_name(IntPtr p, nuint idx);
    [DllImport(Lib)] public static extern IntPtr obs_property_list_item_string(IntPtr p, nuint idx);
    [DllImport(Lib)] public static extern long obs_property_list_item_int(IntPtr p, nuint idx);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_property_list_item_disabled(IntPtr p, nuint idx);

    // --- Escenas ---
    [DllImport(Lib)] public static extern IntPtr obs_scene_create([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern void obs_scene_release(IntPtr scene);
    [DllImport(Lib)] public static extern IntPtr obs_scene_get_source(IntPtr scene);
    [DllImport(Lib)] public static extern IntPtr obs_scene_add(IntPtr scene, IntPtr source);
    [DllImport(Lib)] public static extern void obs_sceneitem_addref(IntPtr item);
    [DllImport(Lib)] public static extern void obs_sceneitem_release(IntPtr item);
    [DllImport(Lib)] public static extern void obs_sceneitem_remove(IntPtr item);
    [DllImport(Lib)] public static extern void obs_sceneitem_set_order(IntPtr item, int movement); // 0 arriba, 1 abajo, 2 al tope, 3 al fondo
    [DllImport(Lib)] public static extern void obs_sceneitem_set_order_position(IntPtr item, int position);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_sceneitem_set_visible(IntPtr item, [MarshalAs(UnmanagedType.U1)] bool visible);
    [DllImport(Lib)] public static extern void obs_sceneitem_set_bounds_type(IntPtr item, int type);
    [DllImport(Lib)] public static extern void obs_sceneitem_set_bounds_alignment(IntPtr item, uint alignment);
    [DllImport(Lib)] public static extern void obs_sceneitem_set_bounds(IntPtr item, float* bounds); // struct vec2 { float x, y; }
    [DllImport(Lib)] public static extern void obs_sceneitem_set_pos(IntPtr item, float* pos);

    // --- Posición y tamaño de un elemento de escena (obs.h 33.0.3) ---
    public const int OBS_BOUNDS_NONE = 0, OBS_BOUNDS_STRETCH = 1;
    [DllImport(Lib)] public static extern void obs_sceneitem_get_pos(IntPtr item, float* pos);
    [DllImport(Lib)] public static extern void obs_sceneitem_get_bounds(IntPtr item, float* bounds);
    [DllImport(Lib)] public static extern int obs_sceneitem_get_bounds_type(IntPtr item);
    [DllImport(Lib)] public static extern void obs_sceneitem_set_scale(IntPtr item, float* scale);
    [DllImport(Lib)] public static extern void obs_sceneitem_defer_update_begin(IntPtr item);
    [DllImport(Lib)] public static extern void obs_sceneitem_defer_update_end(IntPtr item);

    // --- Un filtro propio registrado desde la app (obs-source.h / obs-module.c 33.0.3) ---
    public const int OBS_SOURCE_TYPE_FILTER = 1;
    public const uint OBS_SOURCE_SRGB = 1 << 15;
    public const int GS_RGBA = 3, GS_BGRX = 4;
    public const int OBS_NO_DIRECT_RENDERING = 0;
    public const int GS_BLEND_ZERO = 0, GS_BLEND_ONE = 1, GS_BLEND_INVSRCALPHA = 5;
    [DllImport(Lib)] public static extern void obs_register_source_s(obs_source_info* info, nuint size);
    [DllImport(Lib)] public static extern IntPtr obs_filter_get_target(IntPtr filter);
    [DllImport(Lib)] public static extern IntPtr obs_filter_get_parent(IntPtr filter);
    [DllImport(Lib)] public static extern uint obs_source_get_base_width(IntPtr source);
    [DllImport(Lib)] public static extern uint obs_source_get_base_height(IntPtr source);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool obs_source_process_filter_begin(IntPtr filter, int format, int allowDirect);
    [DllImport(Lib)] public static extern void obs_source_process_filter_end(IntPtr filter, IntPtr effect, uint width, uint height);
    [DllImport(Lib)] public static extern void obs_source_skip_video_filter(IntPtr filter);
    [DllImport(Lib)] public static extern void obs_enter_graphics();
    [DllImport(Lib)] public static extern void obs_leave_graphics();
    [DllImport(Lib)] public static extern IntPtr gs_effect_create(byte* effectString, byte* filename, byte** errorString);
    [DllImport(Lib)] public static extern void gs_effect_destroy(IntPtr effect);
    [DllImport(Lib)] public static extern IntPtr gs_effect_get_param_by_name(IntPtr effect, byte* name);
    [DllImport(Lib)] public static extern void gs_effect_set_float(IntPtr param, float val);
    [DllImport(Lib)] public static extern void gs_effect_set_vec2(IntPtr param, float* val);
    [DllImport(Lib)] public static extern void gs_effect_set_vec4(IntPtr param, float* val);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool gs_effect_loop(IntPtr effect, byte* techName);
    [DllImport(Lib)] public static extern void gs_blend_state_push();
    [DllImport(Lib)] public static extern void gs_blend_state_pop();
    [DllImport(Lib)] public static extern void gs_blend_function(int src, int dest);
    [DllImport(Lib)] public static extern void gs_draw_sprite(IntPtr tex, uint flip, uint width, uint height);
    [DllImport(Lib)] public static extern void gs_matrix_push();
    [DllImport(Lib)] public static extern void gs_matrix_pop();
    [DllImport(Lib)] public static extern void gs_matrix_identity();
    [DllImport(Lib)] public static extern void gs_matrix_translate3f(float x, float y, float z);
    [DllImport(Lib)] public static extern void gs_matrix_scale3f(float x, float y, float z);
    [DllImport(Lib)] public static extern IntPtr gs_texture_create(uint width, uint height, int format, uint levels, byte** data, uint flags);
    [DllImport(Lib)] public static extern void gs_texture_destroy(IntPtr tex);
    [DllImport(Lib)] public static extern void bfree(void* ptr);

    // --- Leer el lienzo (pruebas: píxeles exactos de lo que sale al aire) ---
    [DllImport(Lib)] public static extern IntPtr obs_get_main_texture();
    [DllImport(Lib)] public static extern uint gs_texture_get_width(IntPtr tex);
    [DllImport(Lib)] public static extern uint gs_texture_get_height(IntPtr tex);
    [DllImport(Lib)] public static extern int gs_texture_get_color_format(IntPtr tex);
    [DllImport(Lib)] public static extern IntPtr gs_stagesurface_create(uint width, uint height, int format);
    [DllImport(Lib)] public static extern void gs_stagesurface_destroy(IntPtr surf);
    [DllImport(Lib)] public static extern void gs_stage_texture(IntPtr dst, IntPtr src);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool gs_stagesurface_map(IntPtr surf, byte** data, uint* linesize);
    [DllImport(Lib)] public static extern void gs_stagesurface_unmap(IntPtr surf);

    // --- Propiedades que cambian según lo escogido (las resoluciones de una cámara) ---
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_property_modified(IntPtr p, IntPtr settings);

    // --- Vista previa (obs_display) y dibujo ---
    [DllImport(Lib)] public static extern IntPtr obs_display_create(ref gs_init_data data, uint backgroundColor);
    [DllImport(Lib)] public static extern void obs_display_destroy(IntPtr display);
    [DllImport(Lib)] public static extern void obs_display_resize(IntPtr display, uint cx, uint cy);
    [DllImport(Lib)] public static extern void obs_display_set_enabled(IntPtr display, [MarshalAs(UnmanagedType.U1)] bool enable);
    [DllImport(Lib)] public static extern void obs_display_add_draw_callback(IntPtr display, delegate* unmanaged[Cdecl]<IntPtr, uint, uint, void> draw, IntPtr param);
    [DllImport(Lib)] public static extern void obs_display_remove_draw_callback(IntPtr display, delegate* unmanaged[Cdecl]<IntPtr, uint, uint, void> draw, IntPtr param);
    [DllImport(Lib)] public static extern void obs_render_main_texture();
    /// <summary>Como OBS Studio en su vista previa: reemplaza el color del fondo en vez de mezclarlo con el alfa del lienzo.</summary>
    [DllImport(Lib)] public static extern void obs_render_main_texture_src_color_only();
    [DllImport(Lib)] public static extern void obs_render_canvas_texture_src_color_only(IntPtr canvas);
    /// <summary>Pide que la cadena de intercambio vuelva a mirar el espacio de color del monitor (SDR/HDR) en el próximo cuadro.</summary>
    [DllImport(Lib)] public static extern void obs_display_update_color_space(IntPtr display);
    [DllImport(Lib)] public static extern void gs_viewport_push();
    [DllImport(Lib)] public static extern void gs_viewport_pop();
    [DllImport(Lib)] public static extern void gs_projection_push();
    [DllImport(Lib)] public static extern void gs_projection_pop();
    [DllImport(Lib)] public static extern void gs_ortho(float left, float right, float top, float bottom, float znear, float zfar);
    [DllImport(Lib)] public static extern void gs_set_viewport(int x, int y, int width, int height);

    // --- Medidores de audio ---
    [DllImport(Lib)] public static extern IntPtr obs_volmeter_create(int type);
    [DllImport(Lib)] public static extern void obs_volmeter_destroy(IntPtr volmeter);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_volmeter_attach_source(IntPtr volmeter, IntPtr source);
    [DllImport(Lib)] public static extern void obs_volmeter_detach_source(IntPtr volmeter);
    [DllImport(Lib)] public static extern void obs_volmeter_add_callback(IntPtr volmeter, delegate* unmanaged[Cdecl]<IntPtr, float*, float*, float*, void> callback, IntPtr param);
    [DllImport(Lib)] public static extern void obs_volmeter_remove_callback(IntPtr volmeter, delegate* unmanaged[Cdecl]<IntPtr, float*, float*, float*, void> callback, IntPtr param);

    // --- Codificadores, servicio y salida RTMP ---
    [DllImport(Lib)] public static extern IntPtr obs_video_encoder_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern IntPtr obs_audio_encoder_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, nuint mixerIdx, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_encoder_set_video(IntPtr encoder, IntPtr video);
    [DllImport(Lib)] public static extern void obs_encoder_set_audio(IntPtr encoder, IntPtr audio);
    [DllImport(Lib)] public static extern void obs_encoder_release(IntPtr encoder);
    /// <summary>Otra referencia al mismo codificador (la grabación usa el de la transmisión sin codificar dos veces).</summary>
    [DllImport(Lib)] public static extern IntPtr obs_encoder_get_ref(IntPtr encoder);

    [DllImport(Lib)] public static extern IntPtr obs_service_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_service_release(IntPtr service);

    [DllImport(Lib)] public static extern IntPtr obs_output_create([MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr settings, IntPtr hotkeyData);
    [DllImport(Lib)] public static extern void obs_output_set_video_encoder(IntPtr output, IntPtr encoder);
    [DllImport(Lib)] public static extern void obs_output_set_audio_encoder(IntPtr output, IntPtr encoder, nuint idx);
    [DllImport(Lib)] public static extern void obs_output_set_service(IntPtr output, IntPtr service);
    [DllImport(Lib)] public static extern void obs_output_set_reconnect_settings(IntPtr output, int retryCount, int retrySec);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_start(IntPtr output);
    [DllImport(Lib)] public static extern void obs_output_stop(IntPtr output);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_active(IntPtr output);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_reconnecting(IntPtr output);
    /// <summary>Pausa o reanuda una salida que lo permite (OBS_OUTPUT_CAN_PAUSE). Pausa sus codificadores.</summary>
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_pause(IntPtr output, [MarshalAs(UnmanagedType.U1)] bool pause);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_paused(IntPtr output);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_output_can_pause(IntPtr output);
    [DllImport(Lib)] public static extern IntPtr obs_output_get_last_error(IntPtr output);
    [DllImport(Lib)] public static extern ulong obs_output_get_total_bytes(IntPtr output);
    [DllImport(Lib)] public static extern int obs_output_get_total_frames(IntPtr output);
    [DllImport(Lib)] public static extern int obs_output_get_frames_dropped(IntPtr output);
    [DllImport(Lib)] public static extern int obs_output_get_connect_time_ms(IntPtr output);
    [DllImport(Lib)] public static extern void obs_output_release(IntPtr output);
    /// <summary>Cola de envío / umbral de botar cuadros (0 = vacía; 1 = en el umbral). rtmp-stream.c:1786.</summary>
    [DllImport(Lib)] public static extern float obs_output_get_congestion(IntPtr output);
    [DllImport(Lib)] public static extern IntPtr obs_encoder_get_codec(IntPtr encoder);
    [DllImport(Lib)] public static extern uint obs_encoder_get_caps(IntPtr encoder);
    public const uint EncoderCapDynBitrate = 1 << 2; // OBS_ENCODER_CAP_DYN_BITRATE

    /// <summary>Cada paquete codificado pasa por aquí justo antes de la salida (hilo del codificador). obs-output.c:1747.</summary>
    [DllImport(Lib)] public static extern unsafe void obs_output_add_packet_callback(IntPtr output, delegate* unmanaged[Cdecl]<IntPtr, EncoderPacket*, IntPtr, IntPtr, void> cb, IntPtr param);

    /// <summary>struct encoder_packet (obs-encoder.h:100, libobs 33.0.3).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct EncoderPacket
    {
        public byte* Data; public nuint Size;
        public long Pts, Dts;
        public int TimebaseNum, TimebaseDen;
        public int Type;
        public byte Keyframe;
        public long DtsUsec, SysDtsUsec;
        public int Priority, DropPriority;
        public nuint TrackIdx;
        public IntPtr Encoder;
    }

    /// <summary>Ajustes vivos del codificador (con referencia: soltar con obs_data_release).</summary>
    [DllImport(Lib)] public static extern IntPtr obs_encoder_get_settings(IntPtr encoder);
    /// <summary>Cambia ajustes del codificador en marcha; libobs los aplica en el próximo cuadro (el bitrate, sin reiniciarlo).</summary>
    [DllImport(Lib)] public static extern void obs_encoder_update(IntPtr encoder, IntPtr settings);

    // --- Señales de la salida (start, stop, reconnect...) ---
    [DllImport(Lib)] public static extern IntPtr obs_output_get_signal_handler(IntPtr output);
    [DllImport(Lib)] public static extern void signal_handler_connect(IntPtr handler, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> callback, IntPtr data);
    [DllImport(Lib)] public static extern void signal_handler_disconnect(IntPtr handler, [MarshalAs(UnmanagedType.LPUTF8Str)] string signal, delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> callback, IntPtr data);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool calldata_get_data(IntPtr data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, void* output, nuint size);

    // --- Llamar procedimientos de una salida (replay_buffer: «save» y «get_last_replay») ---
    // struct calldata { uint8_t *stack; size_t size; size_t capacity; bool fixed; }: se pasa en ceros y se libera con bfree.
    [StructLayout(LayoutKind.Sequential)]
    public struct calldata_t { public IntPtr stack; public nuint size; public nuint capacity; [MarshalAs(UnmanagedType.U1)] public bool @fixed; }
    [DllImport(Lib)] public static extern IntPtr obs_output_get_proc_handler(IntPtr output);
    [DllImport(Lib)] public static extern IntPtr obs_source_get_proc_handler(IntPtr source);
    /// <summary>enum obs_order_movement: el de arriba toca el sonido primero y el de abajo, de último.</summary>
    public const int OBS_ORDER_MOVE_TOP = 2, OBS_ORDER_MOVE_BOTTOM = 3;
    [DllImport(Lib)] public static extern int obs_source_filter_get_index(IntPtr source, IntPtr filter);
    [DllImport(Lib)] public static extern void obs_source_filter_set_order(IntPtr source, IntPtr filter, int movement);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool proc_handler_call(IntPtr handler, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref calldata_t data);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool calldata_get_string(ref calldata_t data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, out IntPtr str);
    /// <summary>calldata_set_string es inline en calldata.h: llama a esta con el texto y su \0.</summary>
    [DllImport(Lib)] public static extern void calldata_set_data(ref calldata_t data, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, void* input, nuint size);

    // --- Lienzos (canvas, OBS 31+; obs.h 33.0.3 «Canvases»): el vertical es un lienzo aparte con su propia mezcla de video ---
    public const uint CANVAS_ACTIVATE = 1 << 1, CANVAS_MIX_AUDIO = 1 << 2;
    [DllImport(Lib)] public static extern IntPtr obs_canvas_create_private([MarshalAs(UnmanagedType.LPUTF8Str)] string name, ref obs_video_info ovi, uint flags);
    [DllImport(Lib)] public static extern void obs_canvas_remove(IntPtr canvas);
    [DllImport(Lib)] public static extern void obs_canvas_release(IntPtr canvas);
    [DllImport(Lib)] public static extern void obs_canvas_set_channel(IntPtr canvas, uint channel, IntPtr source);
    [DllImport(Lib)] public static extern IntPtr obs_canvas_scene_create(IntPtr canvas, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern void obs_canvas_scene_remove(IntPtr scene);
    [DllImport(Lib)] public static extern IntPtr obs_canvas_get_video(IntPtr canvas);
    [DllImport(Lib)] public static extern void obs_render_canvas_texture(IntPtr canvas);
    [DllImport(Lib)] public static extern IntPtr obs_get_output_source(uint channel);

    // --- Codificadores vivos (para comprobar que lo que no se usa no existe) ---
    [DllImport(Lib)] public static extern void obs_enum_encoders(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte> proc, IntPtr param);
    [DllImport(Lib)] public static extern IntPtr obs_encoder_get_name(IntPtr encoder);

    // --- Recorte de un elemento de escena (struct obs_sceneitem_crop { int left, top, right, bottom; }) ---
    [DllImport(Lib)] public static extern void obs_sceneitem_set_crop(IntPtr item, int* crop);
    [DllImport(Lib)] public static extern void obs_sceneitem_get_crop(IntPtr item, int* crop);

    // --- Una fuente que dibuja otra (el «espejo» del vertical) ---
    public const int OBS_SOURCE_TYPE_INPUT = 0;
    public const uint OBS_SOURCE_CUSTOM_DRAW = 1 << 3;
    [DllImport(Lib)] public static extern void obs_source_video_render(IntPtr source);
    [DllImport(Lib)] public static extern IntPtr obs_source_get_ref(IntPtr source);

    // --- El audio de una fuente compuesta (el espejo con audio, como hace una escena: obs-scene.c scene_audio_render) ---
    /// <summary>Fuente que compone otras y mezcla su audio con audio_render (obs-source.h OBS_SOURCE_COMPOSITE).</summary>
    public const uint OBS_SOURCE_COMPOSITE = 1 << 6;
    public const int MAX_AUDIO_MIXES = 6;
    public const int AUDIO_OUTPUT_FRAMES = 1024;
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool obs_source_audio_pending(IntPtr source);
    [DllImport(Lib)] public static extern ulong obs_source_get_audio_timestamp(IntPtr source);
    /// <summary>struct obs_source_audio_mix = float* [MAX_AUDIO_MIXES][MAX_AUDIO_CHANNELS] (punteros a los búferes de la fuente).</summary>
    [DllImport(Lib)] public static extern void obs_source_get_audio_mix(IntPtr source, IntPtr* mix);

    // --- La mezcla final (lo mismo que recibe el codificador de audio): solo para medir en las pruebas ---
    [DllImport(Lib)] public static extern void obs_add_raw_audio_callback(nuint mixIdx, IntPtr conversion, delegate* unmanaged[Cdecl]<IntPtr, nuint, IntPtr, void> callback, IntPtr param);
    [DllImport(Lib)] public static extern void obs_remove_raw_audio_callback(nuint mixIdx, delegate* unmanaged[Cdecl]<IntPtr, nuint, IntPtr, void> callback, IntPtr param);

    // --- Leer un lienzo que no es el principal (pruebas) ---
    public const uint GS_CLEAR_COLOR = 1;
    [DllImport(Lib)] public static extern IntPtr gs_texrender_create(int format, int zsformat);
    [DllImport(Lib)] public static extern void gs_texrender_destroy(IntPtr texrender);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool gs_texrender_begin(IntPtr texrender, uint cx, uint cy);
    [DllImport(Lib)] public static extern void gs_texrender_end(IntPtr texrender);
    [DllImport(Lib)] public static extern IntPtr gs_texrender_get_texture(IntPtr texrender);
    [DllImport(Lib)] public static extern void gs_clear(uint flags, float* color, float depth, byte stencil);

    // --- Recorte de una fuente (el mapa del juego): dibujarla en una textura del tamaño del pedazo ---
    public const int OBS_EFFECT_DEFAULT = 0;
    [DllImport(Lib)] public static extern void gs_texrender_reset(IntPtr texrender);
    [DllImport(Lib)] public static extern IntPtr obs_get_base_effect(int effect);
    [DllImport(Lib)] public static extern void gs_effect_set_texture(IntPtr param, IntPtr tex);
    [DllImport(Lib)] public static extern void gs_effect_set_texture_srgb(IntPtr param, IntPtr tex);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool gs_set_linear_srgb([MarshalAs(UnmanagedType.U1)] bool linear);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool gs_get_linear_srgb();
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool gs_framebuffer_srgb_enabled();
    [DllImport(Lib)] public static extern void gs_enable_framebuffer_srgb([MarshalAs(UnmanagedType.U1)] bool enable);
    [DllImport(Lib)] public static extern void gs_reset_blend_state();
    /// <summary>Lee una imagen a la memoria (FFmpeg). alphaMode 0 = alfa directo. Se suelta con bfree.</summary>
    [DllImport(Lib)] public static extern byte* gs_create_texture_file_data3(byte* file, int alphaMode, int* format, uint* cx, uint* cy, int* space);

    // --- Registro: base_set_log_handler(handler, param). El mensaje llega como printf + va_list. ---
    [DllImport(Lib)] public static extern void base_set_log_handler(delegate* unmanaged[Cdecl]<int, byte*, IntPtr, IntPtr, void> handler, IntPtr param);

    public static string? Str(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);
}

internal static unsafe class Win32
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SetDllDirectoryW(string path);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr AddDllDirectory(string path);
    public const uint SEM_FAILCRITICALERRORS = 1;
    [DllImport("kernel32", SetLastError = true)]
    public static extern bool SetThreadErrorMode(uint mode, out uint before);
    // La duplicación de escritorio (DXGI) exige un proceso Per-Monitor DPI Aware v2 (el manifiesto de la app ya lo declara;
    // esto es un respaldo por si se usa la librería desde otro programa). -4 = DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2.
    [DllImport("user32", SetLastError = true)]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    // En Windows x64 un va_list es un char*: msvcrt lo formatea igual que libobs.
    [DllImport("msvcrt", CallingConvention = CallingConvention.Cdecl)]
    public static extern int _vsnprintf(byte* buffer, nuint count, byte* format, IntPtr args);
}
