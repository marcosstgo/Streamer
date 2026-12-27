using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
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
    /// <summary>Subcarpeta dentro de «Mi carpeta» ("" = la raíz o un incluido).</summary>
    public string RelativeDir { get; init; } = "";
    /// <summary>De «Mi carpeta» (null = incluido).</summary>
    public LutEntry? Entry { get; init; }
    public string Section { get; init; } = "";

    ImageSource? _thumb;
    public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }

    bool _failed;
    /// <summary>El archivo no se pudo leer (cubo roto): sale «No se pudo leer» en vez de la miniatura.</summary>
    public bool Failed { get => _failed; set => Set(ref _failed, value); }

    bool _fav;
    public bool IsFavorite { get => _fav; set => Set(ref _fav, value); }

    bool _current;
    public bool IsCurrent { get => _current; set => Set(ref _current, value); }

    /// <summary>Un hilo de miniaturas la está haciendo.</summary>
    internal volatile bool Rendering;
}

/// <summary>Una fila de la lista virtual de la galería.</summary>
public abstract class GalleryRow : ObservableObject
{
    /// <summary>Lo que la identifica (si la clave no cambia, la fila se reusa y no se vuelve a dibujar).</summary>
    public string Key { get; init; } = "";
}

public sealed class HeaderRow : GalleryRow
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public bool Big { get; init; }
}

public sealed class TextRow : GalleryRow { public string Text { get; init; } = ""; }

/// <summary>La cabecera de «Mi carpeta» (una sola, se actualiza en su sitio).</summary>
public sealed class FolderRow : GalleryRow
{
    string _path = "", _button = "", _status = "";
    public string PathText { get => _path; set => Set(ref _path, value); }
    public string ButtonText { get => _button; set => Set(ref _button, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
}

/// <summary>Una subcarpeta de «Mi carpeta» («PGS Slog3 Contemporary › Slog3»); clic la pliega.</summary>
public sealed class GroupRow : GalleryRow
{
    public string Dir { get; init; } = "";
    public string Title { get; init; } = "";
    public string Tip { get; init; } = "";
    public int Count { get; init; }
    public bool Collapsed { get; init; }
}

public sealed class TilesRow : GalleryRow { public IReadOnlyList<LutTile> Tiles { get; init; } = Array.Empty<LutTile>(); }

/// <summary>
/// Galería de LUTs: los incluidos (cámaras en Log y looks de Corillo) y «Mi carpeta» (toda la biblioteca, con sus
/// subcarpetas como grupos plegables, buscador y filtros por entrada). Es una sola lista virtual de filas: solo existen
/// las filas que se ven, y solo las miniaturas que se ven se hacen, en dos hilos de prioridad baja. Cada miniatura se
/// guarda en %LOCALAPPDATA%\StreamerPro4\lut-thumbs (ruta + fecha + foto de la fuente) y los cubos leídos quedan en
/// memoria con un tope. Un clic pone el LUT; la galería se queda para probar. La carpeta (y sus subcarpetas) se vigila
/// solo mientras esta ventana está abierta.
/// </summary>
public partial class LutGalleryWindow : Window
{
    public const int ThumbWidth = 96;
    /// <summary>Ancho de una miniatura con su margen (150 + 12).</summary>
    const double TileStride = 162;
    const int Workers = 2;

    readonly StudioViewModel _vm;
    readonly SourceVM _source;
    readonly List<LutTile> _builtIns = new();
    List<LutTile> _folderTiles = new();
    Dictionary<string, LutTile> _byPath = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _collapsed = new(StringComparer.OrdinalIgnoreCase);
    readonly FolderRow _folderRow = new() { Key = "carpeta" };
    ObservableCollection<GalleryRow> _rows = new();
    LutScanResult? _scan;
    bool _scanning;
    int _scanGen;
    TaskCompletionSource _scanDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    LutChip _chip;
    bool _chipByUser, _settingChip;
    string _query = "";
    int _columns = 4;
    ScrollViewer? _sv;
    VirtualizingStackPanel? _panel;
    List<LutTile> _visible = new();
    readonly DispatcherTimer _visibleTimer, _searchTimer, _stallTimer;
    FileSystemWatcher? _watcher;
    DispatcherTimer? _folderRefresh;
    (int W, int H, byte[] Rgba)? _frame;
    string _frameHash = "";
    readonly CancellationTokenSource _cts = new();
    readonly TaskCompletionSource _ready = new();
    readonly object _qLock = new();
    List<LutTile> _queue = new();
    readonly SemaphoreSlim _signal = new(0, int.MaxValue);
    readonly Stopwatch _clock = Stopwatch.StartNew();
    DateTime _lastTick;

    /// <summary>Se cumple cuando la galería ya tiene sus listas y la foto de la fuente (las miniaturas siguen solas).</summary>
    public Task Ready => _ready.Task;
    /// <summary>Se cumple cuando termina la búsqueda de «Mi carpeta» que esté en curso.</summary>
    public Task ScanTask => _scanDone.Task;

    // ---- caché de LUTs leídos (por ruta y fecha) y de miniaturas
    static readonly LutLru Parsed = new(64L << 20);
    static readonly ConcurrentDictionary<string, BitmapSource> MemThumbs = new();
    static int _pruned;
    static int _parses;

    /// <summary>Carpeta de las miniaturas guardadas.</summary>
    public static string ThumbDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StreamerPro4", "lut-thumbs");

    // ---- para el autotest
    public int ThumbsDone { get; private set; }
    public int ThumbsFailed { get; private set; }
    public int ThumbsFromDisk { get; private set; }
    public int ThumbsFromMemory { get; private set; }
    public int ThumbsWanted => _visible.Count;
    public bool UsedSourceFrame { get; private set; }
    public static int ParseCount => _parses;
    public static long ParsedCacheBytes => Parsed.UsedBytes;
    public double? FirstPaintMs { get; private set; }
    public double? FolderShownMs { get; private set; }
    public double? VisibleThumbsMs { get; private set; }
    public double MaxStallMs { get; private set; }
    public LutScanResult? LastScan => _scan;
    public LutChip Chip => _chip;
    public int ShownFolderCount { get; private set; }
    public IReadOnlyList<string> ShownGroups { get; private set; } = Array.Empty<string>();
    public int RowCount => _rows.Count;
    public IReadOnlyList<LutTile> VisibleTiles => _visible;
    public int VisiblePending => _visible.Count(t => t.Thumb == null && !t.Failed);
    public ScrollViewer? Desplazar => _sv;

    public LutGalleryWindow(StudioViewModel vm, SourceVM source)
    {
        InitializeComponent();
        _vm = vm;
        _source = source;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Subtitulo.Text = L.F("s.galeria.sub", source.Name);
        Lista.ItemsSource = _rows;
        ChipTodos.Content = L.T("s.galeria.chip.todos");
        ChipSlog3.Content = L.T("s.galeria.chip.slog3");
        Chip709.Content = L.T("s.galeria.chip.709");
        ChipVlog.Content = L.T("s.galeria.chip.vlog");
        // Lo normal es sin LUT (Rec.709): se abre en «Para Rec.709» salvo que la fuente ya tenga una conversión de Log.
        SetChip(LutLibrary.DefaultChip(source.Config.Color?.Lut, vm.Settings.LutFolder));
        _visibleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        _visibleTimer.Tick += (_, _) => { _visibleTimer.Stop(); UpdateVisible(); };
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ApplySearch(); };
        // Mide si el hilo de la interfaz se traba (el mayor salto entre dos ticks de 15 ms). Solo en el autotest, que es
        // quien lee MaxStallMs: en uso normal despertaría la interfaz ~66 veces por segundo, con la galería abierta, para nada.
        _stallTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
        _stallTimer.Tick += (_, _) =>
        {
            var now = DateTime.UtcNow;
            double gap = (now - _lastTick).TotalMilliseconds - 15;
            if (gap > MaxStallMs) MaxStallMs = gap;
            _lastTick = now;
        };
        _vm.ColorChanged += OnColorChanged;
        ContentRendered += (_, _) => FirstPaintMs ??= _clock.Elapsed.TotalMilliseconds;
        Closed += (_, _) =>
        {
            _vm.ColorChanged -= OnColorChanged;
            _cts.Cancel();
            _signal.Release(Workers);
            _visibleTimer.Stop(); _searchTimer.Stop(); _stallTimer.Stop();
            StopWatching();
        };
        Loaded += async (_, _) => await BuildAsync();
    }

    void OnColorChanged(SourceVM s) { if (s == _source) MarkCurrent(); }

    async Task BuildAsync()
    {
        _lastTick = DateTime.UtcNow;
        if (_vm.Options.StudioAutoTest) _stallTimer.Start();
        Lista.ApplyTemplate();
        _sv = Lista.Template.FindName("Desplazar", Lista) as ScrollViewer;
        if (_sv != null) _sv.ScrollChanged += (_, _) => ScheduleVisible();
        Lista.SizeChanged += (_, _) => { if (UpdateColumns()) Rebuild(); else ScheduleVisible(); };
        UpdateColumns();

        bool en = L.Language == "en";
        var favs = _vm.Settings.LutFavorites;
        LutTile Tile(BuiltInLut b) => new()
        {
            Id = b.Id, Name = en ? b.NameEn : b.Name, Detail = LutText.Describe(b), Tip = LutText.Describe(b),
            Path = StudioViewModel.LutPath(b.Id), IsFavorite = favs.Contains(b.Id), Section = b.Group,
        };
        _builtIns.AddRange(BuiltInLuts.All.Select(Tile));
        // Una sola foto chiquita de la fuente tal como entra (sin color ni estilo). Sin imagen: una de muestra.
        _frame = _vm.GrabSourceThumbnail(_source, ThumbWidth * 2);
        UsedSourceFrame = _frame != null;
        _frame ??= SampleFrame(ThumbWidth * 2, ThumbWidth * 9 / 8);
        _frameHash = FrameHash(_frame.Value);
        for (int i = 0; i < Workers; i++)
            new Thread(WorkerLoop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "sp4-miniaturas-" + i }.Start();
        PruneDiskCache();
        MarkCurrent();
        Rebuild();
        AppLog.Info($"Galería de LUTs para «{_source.Name}»: foto {(UsedSourceFrame ? $"de la fuente {_frame.Value.W}x{_frame.Value.H}" : "de muestra (la fuente no da imagen)")}, filtro {_chip}");
        _ready.TrySetResult();
        await ScanAsync();
    }

    bool UpdateColumns()
    {
        double w = Lista.ActualWidth - 24 - 12 - 10;
        int cols = Math.Max(1, (int)(w / TileStride));
        if (cols == _columns || Lista.ActualWidth <= 0) return false;
        _columns = cols;
        return true;
    }

    // ================================================================ Mi carpeta: buscar en otro hilo

    async Task ScanAsync()
    {
        int gen = ++_scanGen;
        if (_scanDone.Task.IsCompleted) _scanDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = _scanDone;
        string? dir = _vm.Settings.LutFolder;
        bool has = !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
        _folderRow.PathText = has ? dir! : L.T("s.galeria.sincarpeta");
        _folderRow.ButtonText = L.T(has ? "s.galeria.cambiarcarpeta" : "s.galeria.escogercarpeta");
        if (!has)
        {
            _scan = null; _scanning = false;
            _folderTiles = new(); _byPath = new(StringComparer.OrdinalIgnoreCase);
            _folderRow.Status = "";
            Filtros.Visibility = Visibility.Collapsed;
            Watch(null);
            Rebuild();
            done.TrySetResult();
            return;
        }
        _scanning = true;
        _folderRow.Status = L.T("s.galeria.buscando");
        if (_folderTiles.Count == 0) Rebuild();
        LutScanResult res;
        try { res = await Task.Run(() => LutLibrary.Scan(dir!, LutLibrary.DefaultCap, _cts.Token)); }
        catch (OperationCanceledException) { done.TrySetResult(); return; }
        catch (Exception ex) { AppLog.Warn("Mi carpeta de LUTs: " + ex.Message); res = new LutScanResult { Root = dir! }; }
        if (gen != _scanGen || _cts.IsCancellationRequested) { done.TrySetResult(); return; }

        var favs = _vm.Settings.LutFavorites;
        var tiles = new List<LutTile>(res.Entries.Count);
        var byPath = new Dictionary<string, LutTile>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in res.Entries)
        {
            // Si el archivo no cambió, se reusa la miniatura que ya había.
            if (!_byPath.TryGetValue(e.Path, out var t) || t.Entry?.Stamp != e.Stamp || t.Entry?.Size != e.Size)
            {
                string ext = Path.GetExtension(e.Path).TrimStart('.').ToUpperInvariant();
                string input = e.Input switch { LutInput.SLog3 => "S-Log3", LutInput.Rec709 => "Rec.709", LutInput.VLog => "V-Log", _ => "" };
                t = new LutTile
                {
                    Id = e.Path, Path = e.Path, Name = e.Name, RelativeDir = e.RelativeDir, Entry = e, Section = "carpeta",
                    Detail = input.Length > 0 ? $"{input} · {ext}" : ext, Tip = e.Path,
                };
            }
            t.IsFavorite = favs.Contains(t.Id);
            tiles.Add(t);
            byPath[e.Path] = t;
        }
        _folderTiles = tiles;
        _byPath = byPath;
        _scan = res;
        _scanning = false;
        _folderRow.Status = res.Entries.Count == 0 ? "" : L.F("s.galeria.contados", res.Entries.Count, res.Groups) + (res.Capped ? L.F("s.galeria.tope", LutLibrary.DefaultCap) : "");
        int N(LutInput i) => tiles.Count(t => t.Entry!.Input == i);
        ChipTodos.Content = $"{L.T("s.galeria.chip.todos")}  {tiles.Count}";
        ChipSlog3.Content = $"{L.T("s.galeria.chip.slog3")}  {N(LutInput.SLog3)}";
        Chip709.Content = $"{L.T("s.galeria.chip.709")}  {N(LutInput.Rec709)}";
        ChipVlog.Content = $"{L.T("s.galeria.chip.vlog")}  {N(LutInput.VLog)}";
        Filtros.Visibility = tiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_chipByUser) SetChip(LutLibrary.DefaultChip(_source.Config.Color?.Lut, dir));
        MarkCurrent();
        Rebuild();
        AppLog.Info($"Mi carpeta de LUTs: {res.Entries.Count} en {res.Groups} carpetas ({res.FoldersVisited} vistas, {res.FoldersSkipped} enlaces saltados, {res.Errors} sin permiso{(res.Capped ? ", llegó al tope" : "")}) en {res.Ms:0} ms; filtro {_chip}");
        // Lo primero que se ve con la carpeta ya dibujada.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
        FolderShownMs ??= _clock.Elapsed.TotalMilliseconds;
        Watch(dir);
        UpdateVisible();
        done.TrySetResult();
    }

    // ================================================================ las filas

    bool MatchSearch(LutTile t) => LutLibrary.MatchesSearch(t.Name, t.Entry != null ? t.RelativeDir : t.Detail, _query);

    /// <summary>
    /// La clave de una tarjeta en su fila: un archivo de «Mi carpeta» lleva su fecha y tamaño, así un LUT sobrescrito o
    /// reparado cambia la fila (miniatura nueva, sin el «Failed» viejo) en vez de quedarse con la tarjeta anterior.
    /// </summary>
    internal static string TileKey(LutTile t) => t.Entry is { } e ? $"{t.Id}@{e.Stamp.Ticks}:{e.Size}" : t.Id;

    void Rebuild()
    {
        var rows = new List<GalleryRow>();
        void AddTiles(string prefix, IReadOnlyList<LutTile> list)
        {
            for (int i = 0; i < list.Count; i += _columns)
            {
                var chunk = list.Skip(i).Take(_columns).ToList();
                rows.Add(new TilesRow { Key = prefix + "|" + string.Join("|", chunk.Select(TileKey)), Tiles = chunk });
            }
        }

        var favTiles = _vm.Settings.LutFavorites.Select(Find).Where(t => t != null && MatchSearch(t)).Select(t => t!).ToList();
        if (favTiles.Count > 0)
        {
            rows.Add(new HeaderRow { Key = "h:fav", Title = L.T("s.galeria.favoritos") });
            AddTiles("fav", favTiles);
        }
        var cam = _builtIns.Where(t => t.Section == BuiltInLut.GroupCamera && MatchSearch(t)).ToList();
        var looks = _builtIns.Where(t => t.Section == BuiltInLut.GroupLook && MatchSearch(t)).ToList();
        if (cam.Count + looks.Count > 0) rows.Add(new HeaderRow { Key = "h:incluidos", Title = L.T("s.galeria.incluidos"), Big = true });
        if (cam.Count > 0)
        {
            rows.Add(new HeaderRow { Key = "h:camara", Title = L.T("s.galeria.camara"), Subtitle = L.T("s.galeria.camara.desc") });
            AddTiles("camara", cam);
        }
        if (looks.Count > 0)
        {
            rows.Add(new HeaderRow { Key = "h:looks", Title = L.T("s.galeria.looks") });
            AddTiles("looks", looks);
        }

        rows.Add(_folderRow);
        var groups = new List<string>();
        int shown = 0;
        if (_scan == null && !_scanning) rows.Add(new TextRow { Key = "t:ayuda", Text = L.T("s.galeria.carpeta.ayuda") });
        else if (_scan != null && _folderTiles.Count == 0 && !_scanning) rows.Add(new TextRow { Key = "t:vacia", Text = L.T("s.galeria.carpeta.vacia") });
        else if (_folderTiles.Count > 0)
        {
            var list = _folderTiles.Where(t => LutLibrary.Matches(t.Entry!, _chip) && MatchSearch(t)).ToList();
            shown = list.Count;
            if (list.Count == 0)
                rows.Add(new TextRow { Key = "t:nada:" + _query, Text = _query.Length > 0 ? L.F("s.galeria.nadabusqueda", _query) : L.T("s.galeria.nadachip") });
            string root = _scan?.Root ?? _vm.Settings.LutFolder ?? "";
            foreach (var g in list.GroupBy(t => t.RelativeDir, StringComparer.OrdinalIgnoreCase))
            {
                var items = g.ToList();
                bool collapsed = _collapsed.Contains(g.Key);
                string title = LutLibrary.GroupTitle(g.Key, root);
                groups.Add(title);
                rows.Add(new GroupRow
                {
                    Key = $"g:{g.Key}:{items.Count}:{collapsed}", Dir = g.Key, Title = title, Count = items.Count, Collapsed = collapsed,
                    Tip = L.T("s.galeria.grupo.ayuda"),
                });
                if (!collapsed) AddTiles("g:" + g.Key, items);
            }
        }
        ShownFolderCount = shown;
        ShownGroups = groups;
        ApplyRows(rows);
        ScheduleVisible();
    }

    /// <summary>
    /// Pone las filas nuevas sin vaciar la colección: lo igual al principio y al final se queda (no se vuelve a dibujar
    /// ni se mueve el scroll al plegar un grupo); si cambió casi todo (una búsqueda), se pone una colección nueva.
    /// </summary>
    void ApplyRows(List<GalleryRow> next)
    {
        int min = Math.Min(_rows.Count, next.Count);
        int pre = 0;
        while (pre < min && _rows[pre].Key == next[pre].Key) pre++;
        int suf = 0;
        while (suf < min - pre && _rows[_rows.Count - 1 - suf].Key == next[next.Count - 1 - suf].Key) suf++;
        int removeCount = _rows.Count - pre - suf, insertCount = next.Count - pre - suf;
        if (removeCount + insertCount > 80)
        {
            for (int i = 0; i < pre; i++) next[i] = _rows[i];
            _rows = new ObservableCollection<GalleryRow>(next);
            Lista.ItemsSource = _rows;
            return;
        }
        for (int i = 0; i < removeCount; i++) _rows.RemoveAt(pre);
        for (int i = 0; i < insertCount; i++) _rows.Insert(pre + i, next[pre + i]);
    }

    // ================================================================ qué se ve → qué miniaturas se hacen

    void ScheduleVisible()
    {
        _visibleTimer.Stop();
        _visibleTimer.Start();
    }

    /// <summary>Las filas de miniaturas que se ven (y media pantalla más abajo y arriba) van a la cola; lo demás sale de ella.</summary>
    void UpdateVisible()
    {
        if (_sv == null) return;
        _panel = FindChild<VirtualizingStackPanel>(Lista);
        if (_panel == null) return;
        var vis = new List<LutTile>();
        var near = new List<LutTile>();
        double vh = _sv.ViewportHeight;
        foreach (var child in _panel.Children.OfType<FrameworkElement>())
        {
            if (child.DataContext is not TilesRow r || !child.IsVisible) continue;
            double top;
            try { top = child.TransformToAncestor(_sv).Transform(new Point(0, 0)).Y; }
            catch (InvalidOperationException) { continue; }
            double bottom = top + child.ActualHeight;
            if (bottom > 0 && top < vh) vis.AddRange(r.Tiles);
            else if (bottom > -vh / 2 && top < vh * 1.5) near.AddRange(r.Tiles);
        }
        _visible = vis.Distinct().ToList();
        Want(_visible.Concat(near));
        CheckVisibleDone();
    }

    void Want(IEnumerable<LutTile> tiles)
    {
        int n;
        lock (_qLock)
        {
            _queue = tiles.Where(t => t.Thumb == null && !t.Failed && !t.Rendering && t.Path != null).Distinct().ToList();
            n = _queue.Count;
        }
        if (n > 0) _signal.Release(Math.Min(n, Workers));
    }

    void CheckVisibleDone()
    {
        if (FolderShownMs != null && VisibleThumbsMs == null && _visible.Count > 0 && VisiblePending == 0)
            VisibleThumbsMs = _clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>Hilo de miniaturas (hay dos, de prioridad baja): saca de la cola lo que se ve y lo hace.</summary>
    void WorkerLoop()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            LutTile? t = null;
            lock (_qLock)
            {
                if (_queue.Count > 0) { t = _queue[0]; _queue.RemoveAt(0); t.Rendering = true; }
            }
            if (t == null)
            {
                try { _signal.Wait(500, token); } catch (OperationCanceledException) { return; }
                continue;
            }
            var r = RenderThumb(t.Path!, _frame!.Value, _frameHash);
            Dispatcher.BeginInvoke(() =>
            {
                t.Rendering = false;
                if (r.Bmp != null) t.Thumb = r.Bmp;
                else { t.Failed = true; ThumbsFailed++; }
                ThumbsDone++;
                if (r.From == "disco") ThumbsFromDisk++;
                else if (r.From == "memoria") ThumbsFromMemory++;
                CheckVisibleDone();
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// Una miniatura: de memoria, del disco (lut-thumbs) o se hace (leer el cubo, aplicarlo a la foto, guardarla).
    /// Bmp null = el archivo no se pudo leer.
    /// </summary>
    static (BitmapSource? Bmp, string From) RenderThumb(string path, (int W, int H, byte[] Rgba) f, string frameHash)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return (null, "falta");
            string key = Hash($"v1|{fi.FullName.ToLowerInvariant()}|{fi.LastWriteTimeUtc.Ticks}|{fi.Length}|{frameHash}|{f.W}x{f.H}");
            if (MemThumbs.TryGetValue(key, out var m)) return (m, "memoria");
            string file = Path.Combine(ThumbDir, key + ".png");
            if (File.Exists(file))
            {
                try
                {
                    using var fs = File.OpenRead(file);
                    var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    var b = dec.Frames[0];
                    b.Freeze();
                    Remember(key, b);
                    return (b, "disco");
                }
                catch { /* guardada a medias: se hace de nuevo */ }
            }
            var lut = Load(path);
            if (lut == null) return (null, "falta");
            var copy = (byte[])f.Rgba.Clone();
            lut.ApplyRgba(copy);
            var bmp = ToBitmap(f.W, f.H, copy);
            Remember(key, bmp);
            try
            {
                Directory.CreateDirectory(ThumbDir);
                string tmp = file + "." + Environment.CurrentManagedThreadId + ".tmp";
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(tmp)) enc.Save(fs);
                File.Move(tmp, file, true);
            }
            catch (Exception ex) { AppLog.Warn("No se pudo guardar la miniatura: " + ex.Message); }
            return (bmp, "nueva");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Miniatura de {path}: {ex.Message}");
            return (null, "error");
        }
    }

    static void Remember(string key, BitmapSource b)
    {
        if (MemThumbs.Count > 1500) MemThumbs.Clear();
        MemThumbs[key] = b;
    }

    static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..32].ToLowerInvariant();

    /// <summary>
    /// Huella de la foto de la fuente, gruesa a propósito (16×9 promedios en 32 niveles): la misma escena con un poco
    /// de ruido de cámara da la misma huella y se reusan las miniaturas guardadas.
    /// </summary>
    static string FrameHash((int W, int H, byte[] Rgba) f)
    {
        var q = new byte[16 * 9 * 3];
        for (int gy = 0; gy < 9; gy++)
            for (int gx = 0; gx < 16; gx++)
            {
                long r = 0, g = 0, b = 0; int n = 0;
                for (int y = gy * f.H / 9; y < (gy + 1) * f.H / 9; y++)
                    for (int x = gx * f.W / 16; x < (gx + 1) * f.W / 16; x++)
                    {
                        int i = (y * f.W + x) * 4; r += f.Rgba[i]; g += f.Rgba[i + 1]; b += f.Rgba[i + 2]; n++;
                    }
                int k = (gy * 16 + gx) * 3;
                if (n > 0) { q[k] = (byte)(r / n >> 3); q[k + 1] = (byte)(g / n >> 3); q[k + 2] = (byte)(b / n >> 3); }
            }
        return Convert.ToHexString(SHA256.HashData(q))[..16];
    }

    /// <summary>Una vez por sesión: si hay más de 4000 miniaturas guardadas, se borran las más viejas (quedan 3000).</summary>
    static void PruneDiskCache()
    {
        if (Interlocked.Exchange(ref _pruned, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                if (!Directory.Exists(ThumbDir)) return;
                var files = new DirectoryInfo(ThumbDir).GetFiles("*.png");
                if (files.Length <= 4000) return;
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - 3000)) { try { f.Delete(); } catch { } }
                AppLog.Info($"Miniaturas de LUTs: se borraron {files.Length - 3000} viejas");
            }
            catch (Exception ex) { AppLog.Warn("Limpiar miniaturas: " + ex.Message); }
        });
    }

    /// <summary>Borra las miniaturas guardadas (para que el autotest mida desde cero).</summary>
    public static void ClearThumbCaches()
    {
        MemThumbs.Clear();
        try { if (Directory.Exists(ThumbDir)) Directory.Delete(ThumbDir, true); } catch { }
    }

    /// <summary>Lee un .cube o un .png (de la carpeta del usuario o de los incluidos), con caché por fecha y tope de memoria.</summary>
    public static CubeLut? Load(string path)
    {
        if (!File.Exists(path)) return null;
        var stamp = File.GetLastWriteTimeUtc(path);
        if (Parsed.TryGet(path, stamp, out var cached)) return cached;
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
        Interlocked.Increment(ref _parses);
        Parsed.Put(path, stamp, lut);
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

    /// <summary>Hace la miniatura ya (sin esperar a que se vea). Para el autotest.</summary>
    public async Task EnsureThumbAsync(LutTile t)
    {
        if (t.Thumb != null || t.Failed || t.Path == null || _frame is not { } f) return;
        string hash = _frameHash;
        var r = await Task.Run(() => RenderThumb(t.Path, f, hash));
        if (r.Bmp != null) t.Thumb = r.Bmp; else t.Failed = true;
    }

    /// <summary>Para el autotest: guarda la foto de la fuente y una miniatura (para ver qué salió).</summary>
    public async Task SaveDebugAsync(string framePath, string thumbPath, string lutId)
    {
        static void Png(BitmapSource b, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using var f = File.Create(path);
            enc.Save(f);
        }
        if (_frame is { } fr) Png(ToBitmap(fr.W, fr.H, fr.Rgba), framePath);
        if (Find(lutId) is { } t) { await EnsureThumbAsync(t); if (t.Thumb is BitmapSource b) Png(b, thumbPath); }
    }

    /// <summary>Brillo promedio (0..255) de la foto de la fuente.</summary>
    public double FrameLuma => _frame is { } f ? Enumerable.Range(0, f.Rgba.Length / 4).Average(i => (f.Rgba[i * 4] + f.Rgba[i * 4 + 1] + f.Rgba[i * 4 + 2]) / 3.0) : -1;

    /// <summary>Para el autotest: espera a que todas las miniaturas que se ven estén hechas (o marcadas como rotas).</summary>
    public async Task<bool> WaitVisibleThumbsAsync(int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            await Dispatcher.InvokeAsync(UpdateVisible, DispatcherPriority.Background);
            if (_visible.Count > 0 && VisiblePending == 0) return true;
            await Task.Delay(50);
        }
        return false;
    }

    public void ResetStall() { MaxStallMs = 0; _lastTick = DateTime.UtcNow; }

    /// <summary>Solo la memoria (las guardadas en disco se quedan): para medir abrir con lo del disco.</summary>
    public static void ClearMemoryThumbs() => MemThumbs.Clear();

    /// <summary>Lleva «Mi carpeta» arriba de todo (para las capturas del autotest).</summary>
    public async Task ScrollToFolderAsync()
    {
        int idx = _rows.IndexOf(_folderRow);
        if (idx < 0 || _sv == null) return;
        _panel = FindChild<VirtualizingStackPanel>(Lista);
        _panel?.BringIndexIntoViewPublic(idx);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (Lista.ItemContainerGenerator.ContainerFromIndex(idx) is FrameworkElement fe)
        {
            double top = fe.TransformToAncestor(_sv).Transform(new Point(0, 0)).Y;
            _sv.ScrollToVerticalOffset(_sv.VerticalOffset + top);
        }
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
        UpdateVisible();
    }

    // ================================================================ buscar, filtros, grupos

    void Buscar_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = Buscar.Text.Length == 0;
        BuscarAyuda.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        BuscarBorrar.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        _searchTimer?.Stop();
        _searchTimer?.Start();
    }

    void ApplySearch()
    {
        string q = Buscar.Text.Trim();
        if (q == _query) return;
        _query = q;
        Rebuild();
        ScrollTopAfterLayout();
    }

    /// <summary>Arriba de todo, pero después de que la lista nueva se acomode (si no, el scroll viejo se queda).</summary>
    void ScrollTopAfterLayout()
    {
        _sv?.ScrollToTop();
        Dispatcher.BeginInvoke(() => { _sv?.ScrollToTop(); ScheduleVisible(); }, DispatcherPriority.Loaded);
    }

    void BuscarBorrar_Click(object sender, RoutedEventArgs e) { Buscar.Text = ""; Buscar.Focus(); }

    /// <summary>Para el autotest: buscar sin esperar la pausa del teclado.</summary>
    public void Search(string q)
    {
        Buscar.Text = q;
        _searchTimer.Stop();
        ApplySearch();
    }

    void Chip_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingChip || sender is not RadioButton { Tag: string tag } || !Enum.TryParse<LutChip>(tag, out var chip)) return;
        _chipByUser = true;
        if (chip == _chip) return;
        _chip = chip;
        AppLog.Info("Galería de LUTs: filtro " + chip);
        Rebuild();
        ScrollTopAfterLayout();
    }

    void SetChip(LutChip chip)
    {
        _chip = chip;
        _settingChip = true;
        try
        {
            (chip switch { LutChip.SLog3 => ChipSlog3, LutChip.Rec709 => Chip709, LutChip.VLog => ChipVlog, _ => ChipTodos }).IsChecked = true;
        }
        finally { _settingChip = false; }
    }

    /// <summary>Para el autotest: escoger un filtro como si fuera un clic.</summary>
    public void SelectChip(LutChip chip)
    {
        _chipByUser = true;
        if (chip == _chip) return;
        SetChip(chip);
        Rebuild();
        ScrollTopAfterLayout();
    }

    void Grupo_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GroupRow g }) ToggleGroup(g.Dir);
    }

    public void ToggleGroup(string relativeDir)
    {
        if (!_collapsed.Remove(relativeDir)) _collapsed.Add(relativeDir);
        Rebuild();
    }

    // ================================================================ vigilar la carpeta (y sus subcarpetas)

    void Watch(string? dir)
    {
        StopWatching();
        if (dir == null || _cts.IsCancellationRequested) return;
        try
        {
            _watcher = new FileSystemWatcher(dir)
            {
                IncludeSubdirectories = true, InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            };
            FileSystemEventHandler h = (_, a) => { if (a.ChangeType != WatcherChangeTypes.Changed || BuiltInLuts.IsLutFile(a.FullPath)) Dispatcher.BeginInvoke(QueueFolderRefresh); };
            _watcher.Created += h; _watcher.Deleted += h; _watcher.Changed += h;
            _watcher.Renamed += (_, _) => Dispatcher.BeginInvoke(QueueFolderRefresh);
            _watcher.Error += (_, _) => Dispatcher.BeginInvoke(QueueFolderRefresh); // se llenó el búfer: buscar todo otra vez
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

    /// <summary>Para el autotest: ¿se está vigilando la carpeta, con subcarpetas?</summary>
    public bool WatchingRecursive => _watcher is { EnableRaisingEvents: true, IncludeSubdirectories: true };

    /// <summary>Copiar 20 archivos avisa 20 veces: se espera a que se calme.</summary>
    void QueueFolderRefresh()
    {
        if (_cts.IsCancellationRequested) return;
        if (_folderRefresh == null)
        {
            _folderRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _folderRefresh.Tick += async (_, _) =>
            {
                _folderRefresh.Stop();
                await ScanAsync();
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
        AppLog.Info("Carpeta de LUTs: " + dlg.FolderName);
        await UseFolderAsync(dlg.FolderName);
    }

    /// <summary>Usar esta carpeta (se guarda en ajustes.json) y esperar a que termine la búsqueda.</summary>
    public async Task UseFolderAsync(string dir)
    {
        _vm.Settings.LutFolder = dir;
        _vm.SaveLutPreferences();
        _collapsed.Clear();
        _sv?.ScrollToTop();
        await ScanAsync();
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
        if (t.Failed) { AppLog.Warn("LUT que no se pudo leer, no se pone: " + t.Id); return; }
        _vm.ApplyLut(_source, t.Id);
    }

    /// <summary>La tarjeta que de verdad está en las filas que se ven (pruebas: que un archivo cambiado se renueve).</summary>
    public LutTile? ShownTile(string id) =>
        _rows.OfType<TilesRow>().SelectMany(r => r.Tiles).FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));

    public LutTile? Find(string id) =>
        _builtIns.FirstOrDefault(t => t.Id == id) ?? (_byPath.TryGetValue(id, out var t) ? t : null);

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
        t.IsFavorite = on;
        _vm.SaveLutPreferences();
        Rebuild();
    }

    void MarkCurrent()
    {
        string? cur = _source.Config.Color?.Lut;
        foreach (var t in _builtIns.Concat(_folderTiles)) t.IsCurrent = cur != null && string.Equals(t.Id, cur, StringComparison.OrdinalIgnoreCase);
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

    static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } r) return r;
        }
        return null;
    }
}

/// <summary>Cubos ya leídos, con tope de memoria (un 33³ son 431 KB; un 65³, 3.3 MB): se suelta el que se usó hace más.</summary>
sealed class LutLru
{
    readonly long _budget;
    long _used;
    readonly Dictionary<string, (LinkedListNode<string> Node, DateTime Stamp, CubeLut Lut)> _map = new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<string> _order = new();

    public LutLru(long budgetBytes) { _budget = budgetBytes; }

    public long UsedBytes { get { lock (_map) return _used; } }

    public bool TryGet(string path, DateTime stamp, out CubeLut lut)
    {
        lock (_map)
        {
            if (_map.TryGetValue(path, out var e) && e.Stamp == stamp)
            {
                _order.Remove(e.Node); _order.AddFirst(e.Node);
                lut = e.Lut;
                return true;
            }
        }
        lut = null!;
        return false;
    }

    public void Put(string path, DateTime stamp, CubeLut lut)
    {
        lock (_map)
        {
            if (_map.Remove(path, out var old)) { _order.Remove(old.Node); _used -= Bytes(old.Lut); }
            var node = _order.AddFirst(path);
            _map[path] = (node, stamp, lut);
            _used += Bytes(lut);
            while (_used > _budget && _order.Count > 1)
            {
                var last = _order.Last!;
                _order.RemoveLast();
                if (_map.Remove(last.Value, out var ev)) _used -= Bytes(ev.Lut);
            }
        }
    }

    static long Bytes(CubeLut l) => l.Data.Length * 4L;
}
