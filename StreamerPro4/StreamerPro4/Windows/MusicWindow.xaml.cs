using System.IO;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

/// <summary>
/// Agregar una fuente «Música» (carpeta o archivos, subcarpetas, aleatorio y repetir) o, con <c>video: true</c>, un
/// «Video o archivo»: «Un archivo» (como siempre) o «Una carpeta (lista)» que toca los videos uno tras otro
/// (por nombre o al azar, repetir la lista, cambio rápido o un segundo en negro entre videos).
/// </summary>
public partial class MusicWindow : Window
{
    readonly bool _video;
    string _folder = "";
    List<string> _files = new();
    public SourceConfig? Result { get; private set; }

    public MusicWindow() : this(false) { }

    public MusicWindow(bool video)
    {
        InitializeComponent();
        _video = video;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        if (video)
        {
            Title = L.T("s.agregar.titulo.video");
            Titulo.Text = L.T("s.agregar.titulo.video");
            Subtitulo.Text = L.T("s.agregar.sub.video");
            Icono.Text = ViewModels.Glyphs.Media;
            OrigenTitulo.Text = L.T("s.video.origen");
            TextoArchivos.Text = L.T("s.video.unarchivo");
            TextoCarpeta.Text = L.T("s.video.carpeta");
            // «Un archivo» primero: es lo de siempre.
            var parent = (System.Windows.Controls.Panel)BotonCarpeta.Parent;
            parent.Children.Remove(BotonArchivos);
            parent.Children.Insert(0, BotonArchivos);
            BotonArchivos.Margin = new Thickness(0);
            BotonCarpeta.Margin = new Thickness(10, 0, 0, 0);
            Subcarpetas.Visibility = Visibility.Collapsed;
            Aleatorio.Visibility = Visibility.Collapsed;
            Repetir.Margin = new Thickness(0);
            PanelOrden.Visibility = Visibility.Visible;
            PanelPausa.Visibility = Visibility.Visible;
            PanelOpciones.Visibility = Visibility.Collapsed; // se ve al escoger una carpeta
            Licencia.Visibility = Visibility.Collapsed;
            Nombre.Text = L.T("s.tipo.media");
            Origen.Text = L.T("s.musica.nada");
            Cuenta.Text = L.T("s.video.nada.ayuda");
        }
        else
        {
            Nombre.Text = L.T("s.tipo.music");
            Origen.Text = L.T("s.musica.nada");
            Cuenta.Text = L.T("s.musica.nada.ayuda");
        }
    }

    string DefaultName => L.T(_video ? "s.tipo.media" : "s.tipo.music");

    void Carpeta_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T(_video ? "s.video.carpeta" : "s.musica.carpeta") };
        if (dlg.ShowDialog(this) != true) return;
        UseFolder(dlg.FolderName);
    }

    /// <summary>Escoge la carpeta (también lo usa el autotest para la captura).</summary>
    public void UseFolder(string folder)
    {
        _folder = folder;
        _files.Clear();
        if (_video) PanelOpciones.Visibility = Visibility.Visible;
        Refresh();
    }

    void Archivos_Click(object sender, RoutedEventArgs e)
    {
        if (_video)
        {
            var one = new Microsoft.Win32.OpenFileDialog { Filter = L.T("s.archivo.filtro"), Title = L.T("s.video.unarchivo") };
            if (one.ShowDialog(this) != true) return;
            // Un solo video: la fuente de siempre (local_file, en bucle).
            Result = MainWindow.FileSource(SourceKind.Media, one.FileName);
            DialogResult = true;
            return;
        }
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("s.musica.archivos"),
            Multiselect = true,
            Filter = $"{L.T("s.musica.filtro")}|{MusicPlaylist.DialogPattern}",
        };
        if (dlg.ShowDialog(this) != true) return;
        _folder = "";
        _files = dlg.FileNames.Where(MusicPlaylist.IsAudioFile).ToList();
        Refresh();
    }

    void Opcion_Changed(object sender, RoutedEventArgs e) { if (IsLoaded && _folder.Length > 0) Refresh(); }

    /// <summary>Cuenta lo que se va a tocar; carpeta vacía = aviso amable y no se puede agregar.</summary>
    void Refresh()
    {
        int n;
        if (_folder.Length > 0)
        {
            n = _video ? MusicPlaylist.ScanVideos(_folder).Count : MusicPlaylist.Scan(_folder, Subcarpetas.IsChecked == true).Count;
            Origen.Text = _folder;
            if (Nombre.Text == DefaultName) Nombre.Text = Path.GetFileName(_folder.TrimEnd('\\', '/')) is { Length: > 0 } f ? f : Nombre.Text;
        }
        else
        {
            n = _files.Count;
            Origen.Text = n == 1 ? Path.GetFileName(_files[0]) : L.F("s.musica.nsueltos", n);
        }
        Cuenta.Text = _video
            ? (n == 0 ? L.T("s.video.vacia.ayuda") : n == 1 ? L.T("s.video.uno") : L.F("s.video.n", n))
            : (n == 0 ? L.T("s.musica.vacia.ayuda") : n == 1 ? L.T("s.musica.una") : L.F("s.musica.n", n));
        BotonAgregar.IsEnabled = n > 0;
    }

    void Cancelar_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    void Agregar_Click(object sender, RoutedEventArgs e)
    {
        var cfg = new SourceConfig { Kind = _video ? SourceKind.Media : SourceKind.Music, Name = string.IsNullOrWhiteSpace(Nombre.Text) ? DefaultName : Nombre.Text.Trim() };
        if (_video)
        {
            if (_folder.Length == 0) return;
            cfg.Settings[VideoKeys.Playlist] = "true";
            cfg.Settings[MusicKeys.Folder] = _folder;
            cfg.Settings[MusicKeys.Recursive] = "false";
            cfg.Settings["label"] = _folder;
            cfg.Settings[MusicKeys.Shuffle] = AlAzar.IsChecked == true ? "true" : "false";
            cfg.Settings[MusicKeys.Repeat] = Repetir.IsChecked == true ? "true" : "false";
            cfg.Settings[VideoKeys.GapMs] = PausaNegro.IsChecked == true ? VideoKeys.ShortGapMs.ToString() : "0";
        }
        else
        {
            if (_folder.Length > 0)
            {
                cfg.Settings[MusicKeys.Folder] = _folder;
                cfg.Settings[MusicKeys.Recursive] = Subcarpetas.IsChecked == true ? "true" : "false";
                cfg.Settings["label"] = _folder;
            }
            else cfg.Settings[MusicKeys.Files] = string.Join("\n", _files);
            cfg.Settings[MusicKeys.Shuffle] = Aleatorio.IsChecked == true ? "true" : "false";
            cfg.Settings[MusicKeys.Repeat] = Repetir.IsChecked == true ? "true" : "false";
        }
        if (MusicPlaylist.FromConfig(cfg).Count == 0) { Refresh(); return; }
        Result = cfg;
        DialogResult = true;
    }
}
