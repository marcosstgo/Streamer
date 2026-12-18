using System.Reflection;
using System.Windows;
using StreamerPro4.Services;

namespace StreamerPro4.Windows;

public partial class CreditsWindow : Window
{
    public CreditsWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        string v = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "4.0";
        int plus = v.IndexOf('+');
        Version.Text = L.F("s.cred.version", plus > 0 ? v[..plus] : v);
    }

    void Cerrar_Click(object sender, RoutedEventArgs e) => Close();
}
