using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>
/// «Recorte del juego»: enseña el juego (dos fotos por segundo, solo mientras está abierta) y se escoge con un marco el
/// pedazo que va aparte en el vertical: rectángulo, cuadrado, vertical o círculo.
/// </summary>
public partial class CropWindow : Window
{
    readonly StudioViewModel _vm;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    bool _sync = true;
    bool _placed; // el marco ya se puso a mano o venía guardado: no se vuelve al sitio de fábrica

    public SourceVM? Target => Fuentes.SelectedItem as SourceVM;
    public CropRegion Region => Marco.Region;
    public string Shape => Marco.Shape;
    public double SourceAspect => Marco.SourceAspect;

    /// <param name="crop">El recorte que se cambia, o null para uno nuevo.</param>
    public CropWindow(StudioViewModel vm, IReadOnlyList<SourceVM> targets, SourceVM? initial, SourceVM? crop)
    {
        InitializeComponent();
        _vm = vm;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Fuentes.ItemsSource = targets;
        Fuentes.SelectedItem = initial ?? targets.FirstOrDefault();
        string shape = crop == null ? GameCrop.Square : GameCrop.ShapeOf(crop.Config);
        if (crop != null)
        {
            Marco.Set(GameCrop.RegionOf(crop.Config), shape);
            Poner.SetResourceReference(ContentProperty, "s.recorte.guardar");
            _placed = true;
        }
        foreach (var b in new[] { FormaRect, FormaCuad, FormaVert, FormaCirc }) b.IsChecked = (string)b.Tag == shape;
        _sync = false;
        _timer.Tick += (_, _) => Snapshot();
        Loaded += (_, _) => { Snapshot(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    void Snapshot()
    {
        var g = Target is { } t ? _vm.SnapshotForCrop(t) : null;
        SinImagen.Visibility = g == null ? Visibility.Visible : Visibility.Collapsed;
        Poner.IsEnabled = g != null;
        if (g is not { } shot) { Marco.SetImage(null, 0); return; }
        var px = shot.Rgba;
        for (int i = 0; i < px.Length; i += 4) { (px[i], px[i + 2]) = (px[i + 2], px[i]); px[i + 3] = 255; }
        var bmp = BitmapSource.Create(shot.W, shot.H, 96, 96, PixelFormats.Bgra32, null, px, shot.W * 4);
        bmp.Freeze();
        Marco.SetImage(bmp, shot.Aspect);
        if (_placed) return;
        _placed = true;
        Marco.Set(GameCrop.Default(shot.Aspect), Marco.Shape);
    }

    void Fuentes_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync) Snapshot();
    }

    void Forma_Checked(object sender, RoutedEventArgs e)
    {
        if (!_sync && sender is RadioButton { Tag: string shape }) Marco.Reshape(shape);
    }

    void Poner_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
