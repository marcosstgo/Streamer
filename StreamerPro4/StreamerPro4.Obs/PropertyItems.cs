using System.Globalization;
using System.Text.RegularExpressions;

namespace StreamerPro4.Obs;

/// <summary>Un modo de una cámara o capturadora: tamaño, cuadros por segundo que acepta y formatos (VideoFormat de dshow).</summary>
public sealed record DeviceMode(int Width, int Height, IReadOnlyList<double> Fps, IReadOnlyList<long> Formats);

/// <summary>Un elemento de una propiedad de lista de libobs: lo que se ve (Name) y lo que se guarda (Value).</summary>
public sealed record PropertyItem(string Name, string Value);

public static class PropertyLists
{
    /// <summary>
    /// Quita los elementos que no son reales: OBS pone primero «[Seleccionar pantalla…]» (o el equivalente en otro idioma)
    /// con valor vacío, y a veces «DUMMY». Esos no se pueden escoger.
    /// </summary>
    public static IReadOnlyList<PropertyItem> RealItems(IEnumerable<PropertyItem> items) =>
        items.Where(i => !string.IsNullOrWhiteSpace(i.Value) && !string.Equals(i.Value, "DUMMY", StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <summary>Un monitor según la lista «monitor_id» de monitor_capture.</summary>
public sealed partial record MonitorInfo(string Id, string Label, string FriendlyName, int Width, int Height, int X, int Y, bool IsPrimary)
{
    // OBS escribe «Nombre: 3440x1440 @ 0,0» (y en algunas versiones «(Primary)» o «Monitor 1: ...»).
    [GeneratedRegex(@"(\d+)\s*x\s*(\d+)\s*@\s*(-?\d+)\s*,\s*(-?\d+)")]
    private static partial Regex Geometry();

    public static MonitorInfo FromItem(PropertyItem item)
    {
        string label = item.Name.Trim();
        int w = 0, h = 0, x = int.MinValue, y = int.MinValue;
        var m = Geometry().Match(label);
        if (m.Success)
        {
            w = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            h = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            x = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            y = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        }
        string friendly = label;
        int colon = label.IndexOf(':');
        if (colon > 0) friendly = label[..colon].Trim();
        // En Windows el monitor principal siempre está en (0,0) del escritorio virtual.
        bool primary = (x == 0 && y == 0) ||
                       label.Contains("primary", StringComparison.OrdinalIgnoreCase) ||
                       label.Contains("principal", StringComparison.OrdinalIgnoreCase);
        return new MonitorInfo(item.Value, label, friendly, w, h, x == int.MinValue ? 0 : x, y == int.MinValue ? 0 : y, primary);
    }

    /// <summary>Monitores reales de la lista de libobs (sin el «[Seleccionar pantalla…]»).</summary>
    public static IReadOnlyList<MonitorInfo> Parse(IEnumerable<PropertyItem> items) =>
        PropertyLists.RealItems(items).Select(FromItem).ToList();

    /// <summary>El principal, o el primero si no se sabe cuál es.</summary>
    public static MonitorInfo? PickPrimary(IReadOnlyList<MonitorInfo> monitors) =>
        monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();

    /// <summary>Texto para la interfaz: «MSI MAG341CQ · 3440×1440 · principal».</summary>
    public string Display => Width > 0
        ? $"{FriendlyName} · {Width}×{Height}{(IsPrimary ? " · principal" : "")}"
        : FriendlyName;
}

/// <summary>Una ventana según la lista «window» de window_capture o game_capture.</summary>
public sealed partial record WindowInfo(string Id, string Label, string Title, string Executable)
{
    // OBS escribe «[juego.exe]: Título de la ventana»; el valor es «Título:Clase:juego.exe» con ':' escapado como #3A.
    [GeneratedRegex(@"^\[(?<exe>[^\]]+)\]:\s*(?<title>.*)$")]
    private static partial Regex LabelPattern();

    public static WindowInfo FromItem(PropertyItem item)
    {
        var m = LabelPattern().Match(item.Name);
        if (m.Success) return new WindowInfo(item.Value, item.Name, m.Groups["title"].Value.Trim(), m.Groups["exe"].Value.Trim());
        // Sin la forma conocida: sacar lo que se pueda del valor.
        var parts = item.Value.Split(':');
        string title = parts.Length > 0 ? parts[0].Replace("#3A", ":") : item.Name;
        string exe = parts.Length > 2 ? parts[2].Replace("#3A", ":") : "";
        return new WindowInfo(item.Value, item.Name, string.IsNullOrWhiteSpace(title) ? item.Name : title, exe);
    }

    public static IReadOnlyList<WindowInfo> Parse(IEnumerable<PropertyItem> items) =>
        PropertyLists.RealItems(items).Select(FromItem).ToList();
}

/// <summary>Un dispositivo de audio según la lista «device_id» de wasapi_input_capture / wasapi_output_capture.</summary>
public sealed record AudioDeviceInfo(string Id, string Name)
{
    public bool IsDefault => Id == "default";

    public static IReadOnlyList<AudioDeviceInfo> Parse(IEnumerable<PropertyItem> items) =>
        PropertyLists.RealItems(items).Select(i => new AudioDeviceInfo(i.Value, i.Name)).ToList();
}
