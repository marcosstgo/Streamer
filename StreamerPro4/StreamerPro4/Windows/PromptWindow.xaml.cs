using System.Windows;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

/// <summary>Pregunta de sí/no (initial = null) o para escribir un texto (p. ej. renombrar una escena).</summary>
public partial class PromptWindow : Window
{
    public string Value => Entrada.Text.Trim();

    public PromptWindow(string message, string? initial, string? yes = null, string? no = null)
    {
        InitializeComponent();
        if (yes != null) Si.Content = yes;
        if (no != null) No.Content = no;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        Mensaje.Text = message;
        if (initial != null)
        {
            Entrada.Visibility = Visibility.Visible;
            Entrada.Text = initial;
            Loaded += (_, _) => { Entrada.Focus(); Entrada.SelectAll(); };
        }
    }

    void Si_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    void No_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
