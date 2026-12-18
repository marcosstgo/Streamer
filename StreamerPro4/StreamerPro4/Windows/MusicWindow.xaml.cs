using System.IO;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

/// <summary>Agregar una fuente «Música»: carpeta o archivos, subcarpetas, aleatorio y repetir.</summary>
public partial class MusicWindow : Window
{
    string _folder = "";
    List<string> _files = new();
    public SourceConfig? Result { get; private set; }

    public MusicWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Nombre.Text = L.T("s.tipo.music");
        Origen.Text = L.T("s.musica.nada");
        Cuenta.Text = L.T("s.musica.nada.ayuda");
    }

    void Carpeta_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("s.musica.carpeta") };
        if (dlg.ShowDialog(this) != true) return;
        _folder = dlg.FolderName;
        _files.Clear();
        Refresh();
    }

    void Archivos_Click(object sender, RoutedEventArgs e)
    {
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

    /// <summary>Cuenta las canciones que se van a tocar; carpeta vacía = aviso amable y no se puede agregar.</summary>
    void Refresh()
    {
        int n;
        if (_folder.Length > 0)
        {
            n = MusicPlaylist.Scan(_folder, Subcarpetas.IsChecked == true).Count;
            Origen.Text = _folder;
            if (Nombre.Text == L.T("s.tipo.music")) Nombre.Text = Path.GetFileName(_folder.TrimEnd('\\', '/')) is { Length: > 0 } f ? f : Nombre.Text;
        }
        else
        {
            n = _files.Count;
            Origen.Text = n == 1 ? Path.GetFileName(_files[0]) : L.F("s.musica.nsueltos", n);
        }
        Cuenta.Text = n == 0 ? L.T("s.musica.vacia.ayuda") : n == 1 ? L.T("s.musica.una") : L.F("s.musica.n", n);
        BotonAgregar.IsEnabled = n > 0;
    }

    void Cancelar_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    void Agregar_Click(object sender, RoutedEventArgs e)
    {
        var cfg = new SourceConfig { Kind = SourceKind.Music, Name = string.IsNullOrWhiteSpace(Nombre.Text) ? L.T("s.tipo.music") : Nombre.Text.Trim() };
        if (_folder.Length > 0)
        {
            cfg.Settings[MusicKeys.Folder] = _folder;
            cfg.Settings[MusicKeys.Recursive] = Subcarpetas.IsChecked == true ? "true" : "false";
            cfg.Settings["label"] = _folder;
        }
        else cfg.Settings[MusicKeys.Files] = string.Join("\n", _files);
        cfg.Settings[MusicKeys.Shuffle] = Aleatorio.IsChecked == true ? "true" : "false";
        cfg.Settings[MusicKeys.Repeat] = Repetir.IsChecked == true ? "true" : "false";
        if (MusicPlaylist.FromConfig(cfg).Count == 0) { Refresh(); return; }
        Result = cfg;
        DialogResult = true;
    }
}
