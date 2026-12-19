using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StreamerPro4.Controls;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>Una miniatura de la galería.</summary>
public sealed class LutTile : ObservableObject
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Tip { get; init; } = "";
    public string? Path { get; init; }

    ImageSource? _thumb;
    public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }

    bool _fav;
    public bool IsFavorite { get => _fav; set => Set(ref _fav, value); }

    bool _current;
    public bool IsCurrent { get => _current; set => Set(ref _current, value); }
}

/// <summary>
/// Galería de LUTs: los incluidos (cámaras en Log y looks de Corillo) y los de «Mi carpeta», cada uno con una miniatura
/// de la fuente con ese LUT. Las miniaturas se hacen en el CPU con una sola foto chiquita de la fuente (sin poner
/// filtros en libobs) y se guardan mientras la galería está abierta. Un clic lo pone; la galería se queda para probar.
/// La carpeta se vigila (FileSystemWatcher) solo mientras esta ventana está abierta.
/// </summary>
public partial class LutGalleryWindow : Window
{
    public const int ThumbWidth = 96;

    readonly StudioViewModel _vm;
    readonly SourceVM _source;
    readonly List<LutTile> _all = new();
    FileSystemWatcher? _watcher;
    DispatcherTimer? _folderRefresh;
    (int W, int H, byte[] Rgba)? _frame;
    readonly CancellationTokenSource _cts = new();
    readonly HashSet<LutTile> _inFlight = new();
    readonly TaskCompletionSource _ready = new();

    /// <summary>Se cumple cuando la galería ya tiene sus listas y la foto de la fuente (las miniaturas siguen solas).</summary>
    public Task Ready => _ready.Task;

    /// <summary>LUTs ya leídos (ruta + fecha → cubo), para no leer el .cube de nuevo cada vez que se abre la galería.</summary>
    static readonly ConcurrentDictionary<string, (DateTime Stamp, CubeLut Lut)> LutCache = new();

    /// <summary>Para el autotest: cuántas miniaturas se terminaron y si la foto vino de la fuente o es la de muestra.</summary>
    public int ThumbsDone { get; private set; }
    public int ThumbsWanted { get; private set; }
    public bool UsedSourceFrame { get; private set; }

    public LutGalleryWindow(StudioViewModel vm, SourceVM source)
    {
        InitializeComponent();
        _vm = vm;
        _source = source;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Subtitulo.Text = L.F("s.galeria.sub", source.Name);
        _vm.ColorChanged += OnColorChanged;
        Closed += (_, _) =>
        {
            _vm.ColorChanged -= OnColorChanged;
            _cts.Cancel();
            StopWatching();
        };
        Loaded += async (_, _) => await BuildAsync();
    }

    void OnColorChanged(SourceVM s) { if (s == _source) MarkCurrent(); }

    async Task BuildAsync()
    {
        bool en = L.Language == "en";
        var favs = _vm.Settings.LutFavorites;
        LutTile Tile(BuiltInLut b) => new()
        {
            Id = b.Id, Name = en ? b.NameEn : b.Name, Detail = LutText.Describe(b), Tip = LutText.Describe(b),
            Path = StudioViewModel.LutPath(b.Id), IsFavorite = favs.Contains(b.Id),
        };
        var cam = BuiltInLuts.All.Where(b => b.Group == BuiltInLut.GroupCamera).Select(Tile).ToList();
        var looks = BuiltInLuts.All.Where(b => b.Group == BuiltInLut.GroupLook).Select(Tile).ToList();
        ListaCamara.ItemsSource = cam;
        ListaLooks.ItemsSource = looks;
        _all.AddRange(cam);
        _all.AddRange(looks);
        LoadFolder();
        RefreshFavorites();
        MarkCurrent();
        // Una sola foto chiquita de la fuente tal como entra (sin color ni estilo). Sin imagen: una de muestra.
        _frame = _vm.GrabSourceThumbnail(_source, ThumbWidth * 2);
        UsedSourceFrame = _frame != null;
        _frame ??= SampleFrame(ThumbWidth * 2, ThumbWidth * 9 / 8);
        AppLog.Info($"Galería de LUTs para «{_source.Name}»: {_all.Count} LUTs, foto {(UsedSourceFrame ? $"de la fuente {_frame.Value.W}x{_frame.Value.H}" : "de muestra (la fuente no da imagen)")}");
        _ready.TrySetResult();
        await RenderThumbsAsync(_all.ToList());
    }

    /// <summary>Hace las miniaturas que faltan (en otro hilo; aplicar un cubo de 33 a 192×108 tarda unos milisegundos).</summary>
    async Task RenderThumbsAsync(IReadOnlyList<LutTile> tiles)
    {
        if (_frame is not { } f) return;
        var todo = tiles.Where(t => t.Thumb == null && _inFlight.Add(t)).ToList();
        ThumbsWanted += todo.Count;
        var token = _cts.Token;
        foreach (var t in todo)
        {
            if (token.IsCancellationRequested) return;
            var path = t.Path;
            var px = await Task.Run(() =>
            {
                try
                {
                    var lut = path == null ? null : Load(path);
                    if (lut == null) return null;
                    var copy = (byte[])f.Rgba.Clone();
                    lut.ApplyRgba(copy);
                    return copy;
                }
                catch (Exception ex) { AppLog.Warn($"Miniatura de {path}: {ex.Message}"); return null; }
            }, token).ConfigureAwait(true);
            if (px != null) t.Thumb = ToBitmap(f.W, f.H, px);
            _inFlight.Remove(t);
            ThumbsDone++;
        }
    }

    /// <summary>Lee un .cube o un .png (de la carpeta del usuario o de los incluidos), con caché por fecha.</summary>
    public static CubeLut? Load(string path)
    {
        if (!File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        if (LutCache.TryGetValue(path, out var c) && c.Stamp == stamp) return c.Lut;
        CubeLut lut;
        if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            var dec = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var bmp = new FormatConvertedBitmap(dec.Frames[0], PixelFormats.Bgra32, null, 0);
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            var px = new byte[w * h * 4];
            bmp.CopyPixels(px, w * 4, 0);
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]); // BGRA → RGBA
            lut = CubeLut.FromPng(w, h, px);
        }
        else lut = CubeLut.Load(path);
        LutCache[path] = (stamp, lut);
        return lut;
    }

    static BitmapSource ToBitmap(int w, int h, byte[] rgba)
    {
        var bgra = (byte[])rgba.Clone();
        for (int i = 0; i < bgra.Length; i += 4) { (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]); bgra[i + 3] = 255; }
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
        b.Freeze();
        return b;
    }

    /// <summary>Foto de muestra cuando la fuente no da imagen: barras de color suaves y una rampa de grises, en «Log» (lavada).</summary>
    static (int W, int H, byte[] Rgba) SampleFrame(int w, int h)
    {
        var px = new byte[w * h * 4];
        (double, double, double)[] bars = { (0.75, 0.75, 0.75), (0.75, 0.75, 0.1), (0.1, 0.75, 0.75), (0.1, 0.75, 0.1), (0.75, 0.1, 0.75), (0.75, 0.1, 0.1), (0.1, 0.1, 0.75) };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double r, g, b;
                if (y < h * 2 / 3) (r, g, b) = bars[Math.Min(bars.Length - 1, x * bars.Length / w)];
                else r = g = b = (double)x / (w - 1);
                // Como se ve en Log: todo hacia el medio (sin negros ni blancos de verdad).
                r = 0.12 + 0.5 * r; g = 0.12 + 0.5 * g; b = 0.12 + 0.5 * b;
                int i = (y * w + x) * 4;
                px[i] = (byte)(r * 255); px[i + 1] = (byte)(g * 255); px[i + 2] = (byte)(b * 255); px[i + 3] = 255;
            }
        return (w, h, px);
    }

    /// <summary>Para el autotest: guarda la foto de la fuente y una miniatura (para ver qué salió).</summary>
    public void SaveDebug(string framePath, string thumbPath, string lutId)
    {
        static void Png(BitmapSource b, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using var f = File.Create(path);
            enc.Save(f);
        }
        if (_frame is { } fr) Png(ToBitmap(fr.W, fr.H, fr.Rgba), framePath);
        if (Find(lutId)?.Thumb is BitmapSource t) Png(t, thumbPath);
    }

    /// <summary>Brillo promedio (0..255) de la foto de la fuente.</summary>
    public double FrameLuma => _frame is { } f ? Enumerable.Range(0, f.Rgba.Length / 4).Average(i => (f.Rgba[i * 4] + f.Rgba[i * 4 + 1] + f.Rgba[i * 4 + 2]) / 3.0) : -1;

    // ================================================================ Mi carpeta

    void LoadFolder()
    {
        string? dir = _vm.Settings.LutFolder;
        bool has = !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
        TextoCarpeta.Text = has ? dir : L.T("s.galeria.sincarpeta");
        TextoCarpeta.ToolTip = has ? dir : null;
        TextoBotonCarpeta.Text = L.T(has ? "s.galeria.cambiarcarpeta" : "s.galeria.escogercarpeta");
        _all.RemoveAll(t => !BuiltInLuts.IsBuiltIn(t.Id));
        var tiles = new List<LutTile>();
        if (has)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir!).Where(BuiltInLuts.IsLutFile).OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase).Take(300))
                    tiles.Add(new LutTile
                    {
                        Id = f, Path = f, Name = Path.GetFileNameWithoutExtension(f), Detail = Path.GetExtension(f).TrimStart('.').ToUpperInvariant(),
                        Tip = f, IsFavorite = _vm.Settings.LutFavorites.Contains(f),
                    });
            }
            catch (Exception ex) { AppLog.Warn("Mi carpeta de LUTs: " + ex.Message); }
        }
        _all.AddRange(tiles);
        ListaCarpeta.ItemsSource = tiles;
        CarpetaVacia.Text = !has ? L.T("s.galeria.carpeta.ayuda") : tiles.Count == 0 ? L.T("s.galeria.carpeta.vacia") : "";
        CarpetaVacia.Visibility = CarpetaVacia.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        Watch(has ? dir : null);
        MarkCurrent();
    }

    void Watch(string? dir)
    {
        StopWatching();
        if (dir == null) return;
        try
        {
            _watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            FileSystemEventHandler h = (_, _) => Dispatcher.BeginInvoke(QueueFolderRefresh);
            _watcher.Created += h; _watcher.Deleted += h; _watcher.Changed += h;
            _watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(QueueFolderRefresh);
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) { AppLog.Warn("No se pudo vigilar la carpeta de LUTs: " + ex.Message); }
    }

    void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
        _folderRefresh?.Stop();
    }

    /// <summary>Copiar 20 archivos avisa 20 veces: se espera a que se calme.</summary>
    void QueueFolderRefresh()
    {
        if (_folderRefresh == null)
        {
            _folderRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _folderRefresh.Tick += async (_, _) =>
            {
                _folderRefresh.Stop();
                LoadFolder();
                RefreshFavorites();
                await RenderThumbsAsync(_all.ToList());
            };
        }
        _folderRefresh.Stop();
        _folderRefresh.Start();
    }

    async void Carpeta_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("s.galeria.escogercarpeta") };
        if (_vm.Settings.LutFolder is { } cur && Directory.Exists(cur)) dlg.InitialDirectory = cur;
        if (dlg.ShowDialog(this) != true) return;
        _vm.Settings.LutFolder = dlg.FolderName;
        _vm.SaveLutPreferences();
        AppLog.Info("Carpeta de LUTs: " + dlg.FolderName);
        LoadFolder();
        RefreshFavorites();
        await RenderThumbsAsync(_all.ToList());
    }

    /// <summary>Para el autotest: usar esta carpeta sin el diálogo.</summary>
    public async Task UseFolderAsync(string dir)
    {
        _vm.Settings.LutFolder = dir;
        LoadFolder();
        RefreshFavorites();
        await RenderThumbsAsync(_all.ToList());
    }

    // ================================================================ escoger, favoritos

    void Lut_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<ToggleButton>(d) != null) return; // la estrella
        if (sender is FrameworkElement { DataContext: LutTile t }) Pick(t);
    }

    public void Pick(LutTile t)
    {
        if (t.Path == null || !File.Exists(t.Path)) { AppLog.Warn("LUT no encontrado: " + t.Id); return; }
        _vm.ApplyLut(_source, t.Id);
    }

    public LutTile? Find(string id) => _all.FirstOrDefault(t => t.Id == id);

    void Favorito_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LutTile t }) return;
        SetFavorite(t, t.IsFavorite);
        e.Handled = true;
    }

    public void SetFavorite(LutTile t, bool on)
    {
        var favs = _vm.Settings.LutFavorites;
        favs.Remove(t.Id);
        if (on) favs.Add(t.Id);
        foreach (var x in _all.Where(x => x.Id == t.Id)) x.IsFavorite = on;
        _vm.SaveLutPreferences();
        RefreshFavorites();
    }

    void RefreshFavorites()
    {
        var favs = _vm.Settings.LutFavorites;
        // Las mismas miniaturas (un mismo objeto puede salir en Favoritos y en su grupo).
        var list = favs.Select(id => _all.FirstOrDefault(t => t.Id == id)).Where(t => t != null).Select(t => t!).ToList();
        ListaFavoritos.ItemsSource = list;
        SeccionFavoritos.Visibility = list.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void MarkCurrent()
    {
        string? cur = _source.Config.Color?.Lut;
        foreach (var t in _all) t.IsCurrent = t.Id == cur;
        bool en = L.Language == "en";
        TextoActual.Text = cur == null ? L.T("s.color.sinlut") : L.F("s.galeria.puesto", BuiltInLuts.DisplayName(cur, en), (_source.Config.Color?.Amount ?? 1) * 100);
        BotonQuitar.IsEnabled = cur != null;
    }

    void Quitar_Click(object sender, RoutedEventArgs e) => _vm.RemoveLut(_source);

    void Cerrar_Click(object sender, RoutedEventArgs e) => Close();

    static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null && d is not T) d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
