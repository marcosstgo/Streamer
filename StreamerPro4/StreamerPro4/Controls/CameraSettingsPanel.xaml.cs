using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.Controls;

/// <summary>
/// Ajustes de captura de una cámara o capturadora. Las resoluciones y los cuadros por segundo salen de lo que el aparato
/// dice que da (sin abrirlo). Nuevo: la más grande hasta 1080p a 30 o 60 (según el lienzo). Todo lo demás, automático.
/// </summary>
public partial class CameraSettingsPanel : UserControl
{
    public sealed record Option(string Value, string Title);

    IReadOnlyList<CameraMode> _modes = Array.Empty<CameraMode>();
    string _deviceName = "";
    bool _loading;
    int _loadSeq;
    string? _loadedDevice;
    bool _unverifiedSaved;

    /// <summary>¿Ya están los modos y lo guardado del aparato <paramref name="deviceId"/>? (Agregar y Guardar esperan esto.)</summary>
    public bool IsLoadedFor(string deviceId) => _loadedDevice == deviceId;

    /// <summary>¿Lo guardado no se pudo comprobar con el aparato (lista vacía o desconectado)? Se conserva tal cual.</summary>
    public bool KeepsUnverifiedSaved => _unverifiedSaved;

    public CameraSettingsPanel()
    {
        InitializeComponent();
        Formato.ItemsSource = new[] { new Option("", L.T("s.camara.automatico")), new Option("nv12", "NV12"), new Option("yuy2", "YUY2"), new Option("mjpeg", "MJPEG") };
        Rango.ItemsSource = new[] { new Option("", L.T("s.camara.automatico")), new Option("partial", L.T("s.camara.rango.parcial")), new Option("full", L.T("s.camara.rango.completo")) };
        Espacio.ItemsSource = new[] { new Option("", L.T("s.camara.automatico")), new Option("709", "Rec. 709"), new Option("601", "Rec. 601") };
        Bufer.ItemsSource = new[] { new Option("", L.T("s.camara.automatico")), new Option("on", L.T("s.camara.si")), new Option("off", L.T("s.camara.bufer.no")) };
        Formato.SelectedIndex = Rango.SelectedIndex = Espacio.SelectedIndex = Bufer.SelectedIndex = 0;
        SetModes(Array.Empty<CameraMode>(), null, 30);
    }

    /// <summary>Los modos que dio el aparato (para el autotest se le pueden dar unos inventados).</summary>
    public IReadOnlyList<CameraMode> Modes => _modes;

    /// <summary>
    /// Lee los modos del aparato (en otro hilo) y pone lo guardado (<paramref name="current"/>) o lo de fábrica.
    /// Si mientras tanto se pidió otro aparato, esta respuesta vieja se descarta (devuelve false) y no toca el panel.
    /// </summary>
    public async Task<bool> LoadAsync(ObsEngine engine, string deviceId, string deviceName, IReadOnlyDictionary<string, string>? current, int canvasFps)
    {
        int seq = ++_loadSeq;
        _loadedDevice = null;
        _deviceName = deviceName;
        TextoModos.Text = L.T("s.camara.leyendo");
        var modes = await Task.Run(() =>
        {
            try { return ObsCatalog.CameraModes(engine, deviceId).Select(m => new CameraMode(m.Width, m.Height, m.Fps, m.Formats)).ToList(); }
            catch (Exception ex) { AppLog.Warn("Modos de la cámara: " + ex.Message); return new List<CameraMode>(); }
        });
        if (seq != _loadSeq)
        {
            AppLog.Info($"Cámara «{deviceName}»: lectura vieja descartada (ya se escogió otro aparato)");
            return false;
        }
        AppLog.Info($"Cámara «{deviceName}»: {modes.Count} resoluciones ({string.Join(", ", modes.Take(8).Select(m => $"{m.Resolution}@{string.Join("/", m.Fps.Select(CaptureDevices.FpsText))}"))}{(modes.Count > 8 ? ", …" : "")})");
        SetModes(modes, current, canvasFps, deviceName);
        _loadedDevice = deviceId;
        return true;
    }

    /// <summary>Invalida cualquier lectura en curso (al cambiar de aparato a uno que no es cámara, o al cerrar).</summary>
    public void CancelLoad() { _loadSeq++; _loadedDevice = null; }

    /// <summary>Pone la lista de modos y escoge lo guardado o, si no hay nada guardado, lo de fábrica.</summary>
    public void SetModes(IReadOnlyList<CameraMode> modes, IReadOnlyDictionary<string, string>? current, int canvasFps, string? deviceName = null)
    {
        _loading = true;
        try
        {
            if (deviceName != null) _deviceName = deviceName;
            _modes = modes.OrderByDescending(m => m.Width * m.Height).ThenByDescending(m => m.Width).ToList();
            var items = new List<Option> { new("", L.T("s.camara.auto")) };
            items.AddRange(_modes.Select(m => new Option(m.Resolution, $"{m.Width} × {m.Height}")));
            Resolucion.ItemsSource = items;
            string? res = null; double fps = 0;
            if (current != null && current.TryGetValue(CameraKeys.Resolution, out var r) && r != "")
            {
                res = r;
                if (current.TryGetValue(CameraKeys.Fps, out var f)) double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out fps);
            }
            else if (current == null && CaptureDevices.PickDefault(_modes, canvasFps) is { } d) { res = d.Mode.Resolution; fps = d.Fps; }
            // Lo guardado que el aparato no confirmó (no dio su lista, o está desconectado): se conserva tal cual, marcado
            // «(guardada)», en vez de cambiarlo a Automático sin avisar.
            _unverifiedSaved = res != null && items.FindIndex(o => o.Value == res) < 0;
            if (_unverifiedSaved)
            {
                items.Add(new Option(res!, $"{res!.Replace("x", " × ")} {L.T("s.camara.guardada")}"));
                Resolucion.ItemsSource = null;
                Resolucion.ItemsSource = items;
            }
            Resolucion.SelectedIndex = Math.Max(0, items.FindIndex(o => o.Value == res));
            FillFps(fps > 0 ? fps : canvasFps >= 50 ? 60 : 30);

            Select(Formato, current, CameraKeys.Format);
            Select(Rango, current, CameraKeys.Range);
            Select(Espacio, current, CameraKeys.Space);
            Select(Bufer, current, CameraKeys.Buffering);
            MantenerActiva.IsChecked = current != null && current.TryGetValue(CameraKeys.KeepActive, out var k) && k == "true";
            UsarAudio.IsChecked = current != null && current.TryGetValue(CameraKeys.UseAudio, out var a) && a == "true";
            bool advanced = new[] { CameraKeys.Format, CameraKeys.Range, CameraKeys.Space, CameraKeys.Buffering }.Any(key => current?.TryGetValue(key, out var v) == true && v != "");
            if (advanced) Avanzado.IsExpanded = true;
            TextoModos.Text = _unverifiedSaved
                ? L.F("s.camara.sinverificar", res!.Replace("x", " × "), (Cuadros.SelectedItem as Option)?.Value ?? "30")
                : _modes.Count == 0 ? (deviceName == null ? "" : L.T("s.camara.sinmodos")) : L.F("s.camara.modos", _modes.Count);
            AvisoHdr.Visibility = _modes.Any(m => m.HasP010) ? Visibility.Visible : Visibility.Collapsed;
            RefreshSuggestion();
        }
        finally { _loading = false; }
    }

    static void Select(ComboBox box, IReadOnlyDictionary<string, string>? current, string key)
    {
        string v = current != null && current.TryGetValue(key, out var x) ? x : "";
        var items = (IList<Option>)box.ItemsSource;
        int i = items.ToList().FindIndex(o => o.Value == v);
        box.SelectedIndex = Math.Max(0, i);
    }

    void FillFps(double want)
    {
        var mode = _modes.FirstOrDefault(m => m.Resolution == (Resolucion.SelectedItem as Option)?.Value);
        // Sin modo comprobado (Automático, o lo guardado que el aparato no confirmó): 60 y 30, más lo que se quería
        // (un 59.94 o 25 guardado no se cambia solo).
        var list = (mode?.Fps.Count > 0 ? mode.Fps : new[] { 60.0, 30.0, want }.Where(f => f > 0)).Distinct().OrderByDescending(f => f).ToList();
        var items = list.Select(f => new Option(CaptureDevices.FpsText(f), $"{CaptureDevices.FpsText(f)} fps")).ToList();
        Cuadros.ItemsSource = items;
        // El más cercano a lo que se quería (59.94 cuenta como 60).
        int best = 0;
        for (int i = 1; i < list.Count; i++) if (Math.Abs(list[i] - want) < Math.Abs(list[best] - want)) best = i;
        Cuadros.SelectedIndex = items.Count == 0 ? -1 : best;
        Cuadros.IsEnabled = mode != null;
    }

    void Resolucion_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        double cur = double.TryParse((Cuadros.SelectedItem as Option)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 30;
        FillFps(cur);
    }

    void Mantener_Changed(object sender, RoutedEventArgs e) => RefreshSuggestion();

    void RefreshSuggestion() =>
        Sugerencia.Visibility = CaptureDevices.LooksLikeCaptureCard(_deviceName) && MantenerActiva.IsChecked != true ? Visibility.Visible : Visibility.Collapsed;

    void Sugerencia_Click(object sender, RoutedEventArgs e) => MantenerActiva.IsChecked = true;

    /// <summary>Modo «Consola / capturadora»: mantener activa y el audio del HDMI ya puestos.</summary>
    public void PresetConsole()
    {
        MantenerActiva.IsChecked = true;
        UsarAudio.IsChecked = true;
    }

    public void ExpandAdvanced() => Avanzado.IsExpanded = true;

    /// <summary>Lo escogido, como se guarda en la fuente (lo automático no se guarda).</summary>
    public Dictionary<string, string> Collect()
    {
        var d = new Dictionary<string, string>();
        if (Resolucion.SelectedItem is Option { Value.Length: > 0 } r)
        {
            d[CameraKeys.Resolution] = r.Value;
            d[CameraKeys.Fps] = (Cuadros.SelectedItem as Option)?.Value ?? "30";
        }
        void Put(ComboBox b, string key) { if (b.SelectedItem is Option { Value.Length: > 0 } o) d[key] = o.Value; }
        Put(Formato, CameraKeys.Format);
        Put(Rango, CameraKeys.Range);
        Put(Espacio, CameraKeys.Space);
        Put(Bufer, CameraKeys.Buffering);
        if (MantenerActiva.IsChecked == true) d[CameraKeys.KeepActive] = "true";
        if (UsarAudio.IsChecked == true) d[CameraKeys.UseAudio] = "true";
        return d;
    }
}
