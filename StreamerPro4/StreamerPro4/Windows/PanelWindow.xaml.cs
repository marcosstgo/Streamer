using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

public enum PanelMode { Chat, Bar, Cover }

/// <summary>Poner el chat en vivo, la barra de datos o la portada completa. La muestra es el mismo dibujo que sale al aire, con
/// mensajes de ejemplo. Nada cambia en la escena hasta aceptar.</summary>
public partial class PanelWindow : Window
{
    /// <summary>Lo escogido.</summary>
    public SourceConfig Chat { get; } = new() { Kind = SourceKind.Image };
    public SourceConfig Bar { get; } = new() { Kind = SourceKind.Image };
    public int CountMinutes { get; private set; } = Titles.DefaultMinutes;
    public event Action? Accepted;

    readonly PanelMode _mode;
    readonly bool _onAir;
    readonly List<(TextBox Label, TextBox Value)> _rows = new();
    readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly PanelCard[] _sample;

    /// <param name="current">La que se cambia; null = nueva.</param>
    /// <param name="last">Un chat que ya esté puesto: sus canales salen escritos.</param>
    /// <param name="corillo">El canal de Corillo de los ajustes.</param>
    public PanelWindow(PanelMode mode, SourceConfig? current, SourceConfig? last, string corillo, bool onAir = false)
    {
        InitializeComponent();
        _mode = mode;
        _onAir = onAir;
        bool chat = mode != PanelMode.Bar, bar = mode != PanelMode.Chat;
        string key = mode switch { PanelMode.Chat => "s.tipo.chat", PanelMode.Bar => "s.tipo.barra", _ => "s.portada" };
        Icono.Text = mode == PanelMode.Bar ? Glyphs.Info : Glyphs.Chat;
        SetResourceReference(TitleProperty, key);
        Titular.SetResourceReference(TextBlock.TextProperty, key);
        Detalle.SetResourceReference(TextBlock.TextProperty, mode switch { PanelMode.Chat => "s.chat.sub", PanelMode.Bar => "s.barra.sub", _ => "s.portada.sub" });
        BotonAceptar.SetResourceReference(ContentProperty, mode == PanelMode.Cover ? "s.portada.crear" : current == null ? "s.fondo.poner" : "s.guardar");
        Canales.Visibility = VistaChat.Visibility = chat ? Visibility.Visible : Visibility.Collapsed;
        Datos.Visibility = VistaBarra.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        Cuenta.Visibility = mode == PanelMode.Cover ? Visibility.Visible : Visibility.Collapsed;
        if (mode == PanelMode.Bar) RotuloDatos.Margin = new Thickness(0, 0, 0, 6);
        if (mode == PanelMode.Cover) VistaChat.MaxHeight = 380;
        if (chat && bar) VistaBarra.Margin = new Thickness(0, 14, 0, 0);
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);

        var from = mode == PanelMode.Chat ? current ?? last : last;
        if (from != null) (Twitch.Text, Corillo.Text, Palabras.Text) = (ChatPanel.TwitchOf(from), ChatPanel.CorilloOf(from), ChatPanel.WordsOf(from));
        else Corillo.Text = ChatPanel.CorilloChannel(corillo) ?? "";

        string[] labels = L.T("s.barra.rotulos").Split('|');
        var now = mode == PanelMode.Bar && current != null ? InfoBar.Of(current) : null;
        for (int i = 0; i < InfoBar.Items; i++)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var label = new TextBox { MaxLength = InfoBar.MaxLabel, Text = now?[i].Label ?? labels[i], Margin = new Thickness(0, 0, 8, 0) };
            var value = new TextBox { MaxLength = InfoBar.MaxValue, Text = now?[i].Value ?? "" };
            label.SetResourceReference(ToolTipProperty, "s.barra.rotulo");
            value.SetResourceReference(ToolTipProperty, "s.barra.valor");
            label.TextChanged += Cambio;
            value.TextChanged += Cambio;
            Grid.SetColumn(value, 1);
            row.Children.Add(label);
            row.Children.Add(value);
            Datos.Children.Add(row);
            _rows.Add((label, value));
        }
        foreach (int m in new[] { 3, 5, 10, 15, 30 })
        {
            var b = new Button { Content = m.ToString(), Tag = m, FontSize = 12, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
            b.Click += (_, _) => { CountMinutes = m; ShowMinutes(); };
            Minutos.Children.Add(b);
        }
        ShowMinutes();

        _sample = chat ? L.T("s.chat.muestra").Split('|').Select((s, i) =>
        {
            int cut = s.IndexOf(": ", StringComparison.Ordinal);
            var m = new ChatMessage(i % 2 == 0 ? "twitch" : "corillo", "muestra" + i, "", s[..cut], s[(cut + 2)..], "", DateTime.UtcNow, []);
            return PanelArt.Message(m, 1, _ => (null, true));
        }).ToArray() : Array.Empty<PanelCard>();
        _typing.Tick += (_, _) => { _typing.Stop(); ShowSample(); };
        Closed += (_, _) => _typing.Stop();
        Loaded += (_, _) => (chat ? Twitch : _rows[0].Value).Focus();
        ShowSample();
    }

    void ShowMinutes()
    {
        foreach (Button b in Minutos.Children) b.Style = (Style)FindResource((int)b.Tag == CountMinutes ? "BotonPrimario" : "BotonSecundario");
    }

    void Cambio(object sender, TextChangedEventArgs e) { if (_sample != null) { Check(); _typing.Stop(); _typing.Start(); } }

    void Read()
    {
        ChatPanel.Set(Chat, Twitch.Text, Corillo.Text, Palabras.Text);
        InfoBar.Set(Bar, _rows.Select(r => r.Value.Text.Trim() == "" ? ("", "") : (r.Label.Text, r.Value.Text)).ToArray());
        (Chat.Name, Bar.Name) = (L.T("s.tipo.chat"), L.T("s.tipo.barra"));
        (Chat.Transform, Bar.Transform) = (ChatPanel.Spot(), InfoBar.Spot());
    }

    /// <summary>¿Se puede aceptar? En el acto, con cada letra; el dibujo espera a que se pare de escribir.</summary>
    void Check()
    {
        Read();
        string twitch = ChatPanel.TwitchOf(Chat), corillo = ChatPanel.CorilloOf(Chat);
        bool bad = Twitch.Text.Trim() != "" && twitch == "" || Corillo.Text.Trim() != "" && corillo == "";
        bool any = InfoBar.Of(Bar).Any(i => i.Value != "");
        BotonAceptar.IsEnabled = _mode == PanelMode.Bar ? any : !bad && twitch + corillo != "";
        Aviso.Text = _mode == PanelMode.Bar ? "" : bad ? L.T("s.chat.mal") : _mode == PanelMode.Cover && _onAir ? L.T("s.portada.vivo") : "";
    }

    void ShowSample()
    {
        Check();
        string twitch = ChatPanel.TwitchOf(Chat), corillo = ChatPanel.CorilloOf(Chat);
        bool any = InfoBar.Of(Bar).Any(i => i.Value != "");
        if (_mode != PanelMode.Bar)
            VistaChat.Source = PanelArt.Preview(new PanelArtwork(ChatPanel.Width, ChatPanel.Height, 1, PanelArt.ChatBack(twitch != "", corillo != "", L.T("s.chat.cabeza"), null, 1), _sample, PanelArt.Area));
        if (_mode == PanelMode.Chat) return;
        var bar = Bar;
        if (!any) // con ejemplos, para ver cómo queda
        {
            bar = new SourceConfig { Kind = SourceKind.Image };
            InfoBar.Set(bar, _rows.Select(r => (r.Label.Text, "…")).ToArray());
        }
        VistaBarra.Source = PanelArt.Preview(PanelArt.Bar(bar, 1));
    }

    public void Accept()
    {
        _typing.Stop();
        ShowSample();
        if (!BotonAceptar.IsEnabled) return;
        Close();
        Accepted?.Invoke();
    }

    void Aceptar_Click(object sender, RoutedEventArgs e) => Accept();
    void Cancelar_Click(object sender, RoutedEventArgs e) => Close();
}
