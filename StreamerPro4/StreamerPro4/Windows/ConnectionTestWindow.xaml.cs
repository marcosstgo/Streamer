using System.Windows;
using System.Windows.Media;
using StreamerPro4.Core;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>
/// Prueba de conexión (docs/bitrate-dinamico.md). Mide al abrir; nunca cambia nada sola: «Usar este bitrate» devuelve
/// <see cref="RecommendedKbps"/> y quien la abrió lo pone en el campo (y el usuario guarda).
/// </summary>
public partial class ConnectionTestWindow : Window
{
    readonly StudioViewModel _vm;
    readonly PlatformInfo _platform;
    readonly string _server, _key;
    readonly int _currentKbps;
    CancellationTokenSource? _cts;
    readonly TaskCompletionSource _done = new();

    /// <summary>Lo que se aceptó con «Usar este bitrate» (null = no se aceptó nada).</summary>
    public int? RecommendedKbps { get; private set; }
    public ConnectionTestResult? Result { get; private set; }
    /// <summary>Termina cuando hay resultado (para el autotest).</summary>
    public Task Finished => _done.Task;

    public ConnectionTestWindow(StudioViewModel vm, PlatformInfo platform, string server, string channel, string key, int currentKbps)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        _vm = vm; _platform = platform; _currentKbps = currentKbps;
        (_server, _key) = StreamTarget.Build(server, channel, key);
        string name = platform.Id == Platforms.Custom ? L.T("s.destino.personalizado") : platform.Name;
        Destino.Text = L.F("s.red.destino", name, ConnectionTestPlan.HostPort(_server).Host, currentKbps);
        Loaded += async (_, _) => await RunAsync();
        Closed += (_, _) => _cts?.Cancel();
    }

    async Task RunAsync()
    {
        // Finished se cumple siempre (también si se cierra la ventana a mitad): hallazgo de la revisión de DeepSeek.
        try { await RunCoreAsync(); }
        finally { _done.TrySetResult(); }
    }

    async Task RunCoreAsync()
    {
        PanelMidiendo.Visibility = Visibility.Visible;
        PanelResultado.Visibility = Visibility.Collapsed;
        Usar.Visibility = Visibility.Collapsed;
        Otra.IsEnabled = false;
        if (_vm.IsLive || _vm.Engine == null)
        {
            Progreso.Text = L.T(_vm.IsLive ? "s.red.envivo" : "s.red.sinmotor");
            Otra.IsEnabled = !_vm.IsLive;
            return;
        }
        _cts = new CancellationTokenSource();
        var plan = ConnectionTestPlan.For(_platform, _server, _key, _currentKbps);
        var progress = new Progress<string>(t => Progreso.Text = t);
        try
        {
            Result = await ConnectionTester.RunAsync(_vm.Engine, plan, _vm.Settings.AudioBitrateKbps, _platform.MaxKbps, _currentKbps,
                _vm.Settings.Encoder, _vm.Options.X264Preset ?? "veryfast", progress, _cts.Token);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex)
        {
            AppLog.Error("Prueba de conexión", ex);
            Progreso.Text = L.F("s.red.error", ex.Message);
            Otra.IsEnabled = true;
            return;
        }
        Show(Result);
        // Solo cuenta como «ya probó» si hubo medición: si no, la sugerencia antes de salir en vivo sigue (DeepSeek).
        if (Result.Report.Verdict != ConnectionVerdict.Unknown)
        {
            _vm.Settings.ConnectionTestedOn = DateTime.Now.ToString("yyyy-MM-dd");
            _vm.Store.SaveSettings(_vm.Settings);
        }
    }

    void Show(ConnectionTestResult res)
    {
        var r = res.Report;
        PanelMidiendo.Visibility = Visibility.Collapsed;
        PanelResultado.Visibility = Visibility.Visible;
        Otra.IsEnabled = true;

        (string key, string brush) = r.Verdict switch
        {
            ConnectionVerdict.Good => ("s.red.v.buena", "B.Bien"),
            ConnectionVerdict.Fair => ("s.red.v.regular", "B.Aviso"),
            ConnectionVerdict.Bad => ("s.red.v.mala", "B.Vivo"),
            _ => ("s.red.v.nose", "B.Texto2"),
        };
        Veredicto.Text = L.T(key);
        Veredicto.Foreground = (Brush)FindResource(brush);
        CajaVeredicto.Background = (Brush)FindResource(r.Verdict switch
        {
            ConnectionVerdict.Good => "B.BienSuave", ConnectionVerdict.Fair => "B.AvisoSuave", ConnectionVerdict.Bad => "B.VivoSuave", _ => "B.Elevado",
        });

        string dash = "—";
        // Arriba de 10 000 kbps se lee mejor en Mbps (en el CI la subida HTTP daba «656,096 kbps»).
        static string Rate(double v) => v >= 10000 ? L.F("s.red.mbps", v / 1000) : L.F("s.red.kbps", v);
        Estable.Text = r.StableKbps > 0 ? (r.AtLeast ? L.F("s.red.almenos", Rate(r.StableKbps)) : Rate(r.StableKbps)) : dash;
        Pico.Text = r.PeakKbps > 0 ? Rate(r.PeakKbps) : dash;
        Latencia.Text = r.LatencyMs is { } l ? $"{l:0} ms" : dash;
        Jitter.Text = r.JitterMs is { } j ? $"{j:0} ms" : dash;
        int tried = res.Samples.RttMs.Count, failed = res.Samples.RttMs.Count(x => x == null);
        Fallidas.Text = tried > 0 ? L.F("s.red.dex", failed, tried) : dash;
        bool rtmp = res.Plan.Method == UploadMethod.Rtmp;
        EtiquetaCuadros.Visibility = Cuadros.Visibility = rtmp ? Visibility.Visible : Visibility.Collapsed;
        Cuadros.Text = L.F("s.red.dex", res.Samples.FramesDropped, res.Samples.FramesSent);

        if (r.RecommendedKbps > 0)
        {
            Recomendacion.Text = L.F("s.red.recomendado", r.RecommendedKbps, (int)Math.Round(r.Margin * 100)) +
                                 (r.SuggestChange ? "" : " " + L.F("s.red.yaesta", _currentKbps));
            if (r.SuggestChange)
            {
                Usar.Content = L.F("s.red.usar", r.RecommendedKbps);
                Usar.Visibility = Visibility.Visible;
            }
        }
        else Recomendacion.Text = L.T("s.red.sinrecomendacion") + (res.Error != null ? $" ({res.Error})" : "");

        var lines = new List<string>();
        void Add(ConnectionIssues f, string k) { if (r.Issues.HasFlag(f)) lines.Add("• " + L.T(k)); }
        Add(ConnectionIssues.CurrentTooHigh, "s.red.p.alto");
        Add(ConnectionIssues.TooSlow, "s.red.p.lenta");
        Add(ConnectionIssues.Dropping, "s.red.p.bajando");
        Add(ConnectionIssues.Unstable, "s.red.p.inestable");
        Add(ConnectionIssues.Jitter, "s.red.p.jitter");
        Add(ConnectionIssues.Loss, "s.red.p.fallidas");
        Add(ConnectionIssues.DroppedFrames, "s.red.p.cuadros");
        Add(ConnectionIssues.HighLatency, "s.red.p.latencia");
        Problemas.Text = string.Join("\n", lines);
        Problemas.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        string name = _platform.Id == Platforms.Custom ? L.T("s.destino.personalizado") : _platform.Name;
        Metodo.Text = rtmp ? L.F("s.red.m.rtmp", name)
            : _platform.Id == Platforms.Corillo ? L.T("s.red.m.corillo")
            : L.F("s.red.m.http", name);
        _vm.AddActivity(r.RecommendedKbps > 0 ? L.F("s.red.act", L.T(key), r.RecommendedKbps) : L.T("s.red.v.nose"), r.Verdict == ConnectionVerdict.Good ? "ok" : "warn");
    }

    async void Otra_Click(object sender, RoutedEventArgs e) => await RunAsync();

    void Usar_Click(object sender, RoutedEventArgs e)
    {
        RecommendedKbps = Result?.Report.RecommendedKbps;
        Finish(true);
    }

    void Cerrar_Click(object sender, RoutedEventArgs e) => Finish(false);

    void Finish(bool ok)
    {
        _cts?.Cancel();
        try { DialogResult = ok; }
        catch (InvalidOperationException) { Close(); }
    }
}
