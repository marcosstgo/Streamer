using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>Escoger qué capturar: un monitor, una ventana, un juego o un dispositivo de audio (listas de libobs).</summary>
public partial class AddSourceWindow : Window
{
    public sealed record Option(string Value, string Title, string Detail, string Glyph);

    readonly ObsEngine _engine;
    readonly SourceKind _kind;
    readonly bool _console;
    readonly int _canvasFps;
    readonly Func<string, CameraSharing.InUse?>? _cameraInUse;
    public SourceConfig? Result { get; private set; }
    /// <summary>El último nombre que puso la ventana: si la persona escribió otro, no se toca.</summary>
    string _autoName = "";

    /// <summary>
    /// <paramref name="console"/>: «Consola / capturadora» (una cámara que va a pantalla completa con su audio, mantener
    /// activa ya puesto; las capturadoras salen primero).
    /// </summary>
    public AddSourceWindow(ObsEngine engine, SourceKind kind, bool console = false, int canvasFps = 30, Func<string, CameraSharing.InUse?>? cameraInUse = null)
    {
        InitializeComponent();
        _engine = engine;
        _kind = kind;
        _console = console && kind == SourceKind.Camera;
        _canvasFps = canvasFps;
        _cameraInUse = cameraInUse;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        string k = kind.ToString().ToLowerInvariant();
        Icono.Text = Glyphs.For(kind);
        Titulo.Text = L.T("s.agregar.titulo." + k);
        Subtitulo.Text = L.T("s.agregar.sub." + k);
        EtiquetaLista.Text = L.T("s.agregar.lista." + k);
        Nombre.Text = _autoName = L.T("s.tipo." + k);
        Loaded += async (_, _) => await LoadAsync();
        if (kind == SourceKind.Camera)
        {
            ScrollCamara.Visibility = Visibility.Visible;
            Height = 800;
            if (_console)
            {
                Icono.Text = Glyphs.Game;
                Titulo.Text = L.T("s.consola.titulo");
                Subtitulo.Text = L.T("s.consola.sub");
                Nombre.Text = L.T("s.consola.nombre");
                EtiquetaLista.Text = L.T("s.consola.lista");
            }
        }
    }

    async Task LoadAsync()
    {
        Vacio.Text = L.T("s.agregar.buscando");
        Vacio.Visibility = Visibility.Visible;
        Opciones.ItemsSource = null;
        var engine = _engine;
        var kind = _kind;
        var list = await Task.Run(() => Build(engine, kind));
        // Consola: las capturadoras primero.
        if (_console) list = list.OrderByDescending(o => CaptureDevices.LooksLikeCaptureCard(o.Title)).ToList();
        Opciones.ItemsSource = list;
        if (list.Count > 0) Opciones.SelectedIndex = 0;
        Vacio.Text = L.T(_kind == SourceKind.Camera ? "s.agregar.vacio.camera" : "s.agregar.vacio");
        Vacio.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BotonAgregar.IsEnabled = list.Count > 0 && Opciones.SelectedItem is Option sel && ReadyToAdd(sel);
    }

    static List<Option> Build(ObsEngine engine, SourceKind kind)
    {
        var list = new List<Option>();
        switch (kind)
        {
            case SourceKind.Monitor:
                foreach (var m in ObsCatalog.Monitors(engine))
                    list.Add(new Option(m.Id, m.FriendlyName, m.Width > 0 ? $"{m.Width} × {m.Height}{(m.IsPrimary ? " · " + L.T("s.agregar.principal") : "")}" : m.Label, Glyphs.Monitor));
                // El principal primero.
                list = list.OrderByDescending(o => o.Detail.Contains(L.T("s.agregar.principal"))).ToList();
                break;
            case SourceKind.Window:
            case SourceKind.Game:
                if (kind == SourceKind.Game)
                    list.Add(new Option("", L.T("s.agregar.cualquierjuego"), L.T("s.agregar.cualquierjuego.desc"), Glyphs.Game));
                foreach (var w in ObsCatalog.Windows(engine, kind == SourceKind.Game))
                    list.Add(new Option(w.Id, w.Title, w.Executable, kind == SourceKind.Game ? Glyphs.Game : Glyphs.Window));
                break;
            case SourceKind.Camera:
                foreach (var c in ObsCatalog.Cameras(engine))
                {
                    bool card = CaptureDevices.LooksLikeCaptureCard(c.Name);
                    list.Add(new Option(c.Value, c.Name, card ? L.T("s.camara.capturadora") : "", Glyphs.Camera));
                }
                break;
            case SourceKind.AudioOutput:
            case SourceKind.AudioInput:
                foreach (var d in ObsCatalog.AudioDevices(engine, kind == SourceKind.AudioOutput))
                    list.Add(new Option(d.Id, d.Name, d.IsDefault ? L.T("s.agregar.predeterminado") : "", kind == SourceKind.AudioOutput ? Glyphs.Speaker : Glyphs.Mic));
                break;
        }
        return list;
    }

    /// <summary>Cámara escogida: sus resoluciones y cuadros por segundo reales (se leen sin abrir la cámara).</summary>
    async void Opciones_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_kind is SourceKind.AudioOutput or SourceKind.AudioInput && Opciones.SelectedItem is Option a && Nombre.Text == _autoName)
        {
            // El nombre dice qué aparato es (con el predeterminado de Windows, el de siempre).
            string device = AudioNames.Short(a.Title, a.Value);
            Nombre.Text = _autoName = device.Length > 0 ? device : L.T("s.tipo." + _kind.ToString().ToLowerInvariant());
        }
        if (_kind != SourceKind.Camera) return;
        if (Opciones.SelectedItem is not Option o) { PanelCamara.CancelLoad(); BotonAgregar.IsEnabled = false; return; }
        // Agregar espera a que el panel sea de este aparato (y, en consola, con su audio y «Mantener activa» puestos).
        // Si se escoge otro mientras se lee, la lectura vieja se descarta y no toca el panel.
        BotonAgregar.IsEnabled = false;
        // Una cámara que ya sale en otra escena empieza con lo que tiene: con lo de fábrica les cambiaría la resolución a todas.
        var used = _cameraInUse?.Invoke(o.Value);
        PanelCamara.SetInUse(used, joining: true);
        if (!await PanelCamara.LoadAsync(_engine, o.Value, o.Title, used?.Settings, _canvasFps)) return;
        if (_console) PanelCamara.PresetConsole();
        BotonAgregar.IsEnabled = Opciones.SelectedItem is Option cur && cur.Value == o.Value;
    }

    /// <summary>¿Lo escogido está listo para agregarse? (una cámara: su panel ya terminó de leer el aparato)</summary>
    bool ReadyToAdd(Option o) => _kind != SourceKind.Camera || PanelCamara.IsLoadedFor(o.Value);

    async void Recargar_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    void Cancelar_Click(object sender, RoutedEventArgs e)
    {
        Finish(false);
    }

    /// <summary>Cierra como diálogo; si se abrió con Show (autotest) DialogResult no se puede usar.</summary>
    void Finish(bool ok)
    {
        try { DialogResult = ok; }
        catch (InvalidOperationException) { Close(); }
    }

    void Agregar_Click(object sender, RoutedEventArgs e)
    {
        if (Opciones.SelectedItem is not Option o) return;
        // También el doble clic de la lista: una cámara no se agrega antes de que su panel termine de leerla.
        if (!ReadyToAdd(o)) return;
        var cfg = new SourceConfig { Kind = _kind, Name = string.IsNullOrWhiteSpace(Nombre.Text) ? o.Title : Nombre.Text.Trim() };
        string key = _kind switch
        {
            SourceKind.Monitor => "monitor_id",
            SourceKind.Window or SourceKind.Game => "window",
            _ => "device_id",
        };
        if (_kind == SourceKind.Camera)
        {
            key = "video_device_id";
            foreach (var (k, v) in PanelCamara.Collect()) cfg.Settings[k] = v;
            if (_console)
            {
                // Consola: a pantalla completa (sin caja ni estilo), como un juego.
                cfg.Settings[CameraKeys.ConsoleMode] = "true";
            }
            else
            {
                // Cámara nueva: abajo a la derecha, redondeada y con sombra (todo se cambia con un clic).
                var (cw, ch) = ObsEngine.Canvas;
                CameraDefaults.Apply(cfg, cw, ch);
            }
            AppLog.Info($"Cámara nueva «{cfg.Name}» ({o.Title}): {StudioViewModel.CameraSummary(cfg)}{(_console ? ", modo consola" : "")}");
        }
        if (o.Value.Length > 0) cfg.Settings[key] = o.Value;
        cfg.Settings["label"] = o.Title;
        Result = cfg;
        Finish(true);
    }
}
