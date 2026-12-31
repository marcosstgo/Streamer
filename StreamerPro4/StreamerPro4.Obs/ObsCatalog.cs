namespace StreamerPro4.Obs;

/// <summary>Tipos de fuente de libobs que usa Streamer Pro 4.</summary>
public static class SourceTypes
{
    public const string Monitor = "monitor_capture";
    public const string Window = "window_capture";
    public const string Game = "game_capture";
    public const string AudioOutput = "wasapi_output_capture";
    public const string AudioInput = "wasapi_input_capture";
    public const string Media = "ffmpeg_source";
    public const string Color = "color_source_v3";
    public const string Image = "image_source";
    public const string Camera = "dshow_input";
}

/// <summary>Filtros de audio de obs-filters (OBS 33.0.3) y los nombres de sus ajustes.</summary>
public static class FilterTypes
{
    /// <summary>compressor-filter.c: ratio, threshold (double, dB), attack_time / release_time (int, ms), output_gain, sidechain_source (nombre).</summary>
    public const string Compressor = "compressor_filter";
    /// <summary>noise-suppress-filter.c: method = "rnnoise" | "speex", suppress_level (solo speex).</summary>
    public const string NoiseSuppress = "noise_suppress_filter_v2";
    /// <summary>color-grade-filter.c («Aplicar LUT»): image_path (.cube o .png), clut_amount (0..1), passthrough_alpha.</summary>
    public const string Lut = "clut_filter";
    /// <summary>color-correction-filter.c, versión 2: gamma, contrast, brightness, saturation, hue_shift, opacity, color_multiply, color_add.</summary>
    public const string ColorCorrection = "color_filter_v2";
}

/// <summary>
/// Listas para escoger (monitores, ventanas, dispositivos de audio). libobs las arma en las propiedades de cada tipo
/// de fuente; se crea una fuente privada temporal, se lee la lista y se suelta.
/// </summary>
public static class ObsCatalog
{
    static IReadOnlyList<PropertyItem> Read(ObsEngine engine, string typeId, string property)
    {
        using var probe = ObsSource.Create(engine, typeId, "sp4-catalogo", null, isPrivate: true);
        return probe?.GetListItems(property) ?? Array.Empty<PropertyItem>();
    }

    public static IReadOnlyList<MonitorInfo> Monitors(ObsEngine engine) =>
        MonitorInfo.Parse(Read(engine, SourceTypes.Monitor, "monitor_id"));

    public static IReadOnlyList<WindowInfo> Windows(ObsEngine engine, bool forGame) =>
        WindowInfo.Parse(Read(engine, forGame ? SourceTypes.Game : SourceTypes.Window, "window"));

    /// <summary>Cámaras (video_device_id de dshow_input). La fuente de prueba no tiene cámara escogida: no abre ninguna.</summary>
    public static IReadOnlyList<PropertyItem> Cameras(ObsEngine engine) =>
        PropertyLists.RealItems(Read(engine, SourceTypes.Camera, "video_device_id"));

    /// <summary>
    /// Resoluciones que da una cámara («1280x720», …). dshow_input las llena cuando cambia el dispositivo
    /// (DeviceSelectionChanged): se le avisa con obs_property_modified sobre unos ajustes con esa cámara, sin abrirla.
    /// </summary>
    public static IReadOnlyList<string> CameraResolutions(ObsEngine engine, string deviceId)
    {
        using var probe = ObsSource.Create(engine, SourceTypes.Camera, "sp4-catalogo", null, isPrivate: true);
        return probe?.GetListItemsAfter("video_device_id", deviceId, "resolution").Select(i => i.Value).Where(v => v.Length > 0).ToList()
            ?? (IReadOnlyList<string>)Array.Empty<string>();
    }

    /// <summary>
    /// Los modos reales de una cámara o capturadora: cada resolución con los cuadros por segundo y los formatos que acepta.
    /// Se leen de las propiedades de dshow_input (sin abrir el aparato), como hace la ventana de OBS al escoger.
    /// </summary>
    public static IReadOnlyList<DeviceMode> CameraModes(ObsEngine engine, string deviceId)
    {
        using var probe = ObsSource.Create(engine, SourceTypes.Camera, "sp4-catalogo", null, isPrivate: true);
        return probe?.ReadCameraModes(deviceId) ?? (IReadOnlyList<DeviceMode>)Array.Empty<DeviceMode>();
    }

    public static IReadOnlyList<AudioDeviceInfo> AudioDevices(ObsEngine engine, bool output) =>
        AudioDeviceInfo.Parse(ObsSource.ListItemsOfType(engine, output ? SourceTypes.AudioOutput : SourceTypes.AudioInput, "device_id"));
}
