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
}

/// <summary>Filtros de audio de obs-filters (OBS 33.0.3) y los nombres de sus ajustes.</summary>
public static class FilterTypes
{
    /// <summary>compressor-filter.c: ratio, threshold (double, dB), attack_time / release_time (int, ms), output_gain, sidechain_source (nombre).</summary>
    public const string Compressor = "compressor_filter";
    /// <summary>noise-suppress-filter.c: method = "rnnoise" | "speex", suppress_level (solo speex).</summary>
    public const string NoiseSuppress = "noise_suppress_filter_v2";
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

    public static IReadOnlyList<AudioDeviceInfo> AudioDevices(ObsEngine engine, bool output) =>
        AudioDeviceInfo.Parse(Read(engine, output ? SourceTypes.AudioOutput : SourceTypes.AudioInput, "device_id"));
}
