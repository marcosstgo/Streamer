using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using StreamerPro4.Core;
using StreamerPro4.Core.Diagnostics;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

/// <summary>
/// «Enviar informe»: la persona escribe qué pasó (opcional), marca qué va, puede ver exactamente lo que se envía, y
/// lo manda o lo guarda en un archivo. Nada sale sin el clic en Enviar. Todo se arma fuera del hilo de la interfaz y
/// el envío tiene límite de tiempo: la transmisión y la ventana nunca esperan por esto.
/// </summary>
public partial class ReportWindow : Window
{
    readonly StudioViewModel? _vm;
    readonly AppSettings _settings;
    readonly string _reason;
    readonly SessionInfo? _crash;
    readonly string? _startupError;
    readonly string _code = ReportCode.New();
    bool _busy, _sent;

    /// <summary>Lo último que se armó (para el autotest: lo que se vio, se guardó o se mandó).</summary>
    public string? LastJson { get; private set; }
    public SendResult? LastResult { get; private set; }
    public string Code => _code;

    public ReportWindow(StudioViewModel? vm, AppSettings settings, string reason, SessionInfo? crash = null, string? startupError = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        _vm = vm; _settings = settings; _reason = reason; _crash = crash; _startupError = startupError;
        if (crash != null)
        {
            CajaCierre.Visibility = Visibility.Visible;
            TextoCierre.Text = L.F("s.informe.cierre", crash.Version, crash.StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        }
        else if (startupError != null)
        {
            CajaCierre.Visibility = Visibility.Visible;
            TextoCierre.Text = L.F("s.informe.noarranco", startupError);
        }
        AppLog.Info($"Informe {_code}: se abrió la ventana ({reason}); no se ha enviado nada");
    }

    /// <summary>Lo que la persona puso (para el autotest).</summary>
    public void SetNote(string text) => QuePaso.Text = text;

    /// <summary>Arma el informe: lo de la ventana aquí, lo pesado (registro, tachar, JSON) en otro hilo.</summary>
    public async Task<(string Json, byte[] Gzip)> BuildAsync()
    {
        var input = new ReportInputDraft
        {
            Note = QuePaso.Text,
            Log = IncluirRegistro.IsChecked == true,
            System = IncluirEquipo.IsChecked == true,
            Setup = IncluirConfig.IsChecked == true,
            Stats = IncluirStats.IsChecked == true,
            SetupJson = ReportService.Setup(_vm, _settings),
            StatsJson = ReportService.Stats(_vm),
        };
        if (_startupError != null) input.StatsJson["error_al_arrancar"] = _startupError;
        string logPath = ReportService.LogPath;
        var settings = _settings;
        return await Task.Run(() =>
        {
            var redactor = ReportService.Redactor(settings); // compila los patrones la primera vez: fuera de la interfaz
            var report = DiagnosticReport.Build(_code, new ReportInput
            {
                Reason = _reason,
                Note = input.Note,
                AppVersion = Updater.CurrentVersion,
                IncludeLog = input.Log,
                IncludeSystem = input.System,
                IncludeSetup = input.Setup,
                IncludeStats = input.Stats,
                Log = input.Log ? LogTail.Read(logPath) : null,
                System = input.System ? ReportService.SystemInfo() : null,
                Setup = input.SetupJson,
                Stats = input.StatsJson,
                Crash = ReportService.CrashInfo(_crash),
            }, redactor);
            string json = DiagnosticReport.ToJson(report);
            return (json, DiagnosticReport.Gzip(json));
        });
    }

    sealed class ReportInputDraft
    {
        public string? Note;
        public bool Log, System, Setup, Stats;
        public System.Text.Json.Nodes.JsonObject SetupJson = new();
        public System.Text.Json.Nodes.JsonObject StatsJson = new();
    }

    // ================================================================ botones

    async void Ver_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        SetBusy(true, null);
        try
        {
            var (json, gz) = await BuildAsync();
            LastJson = json;
            ShowPreview(json, gz.Length, modal: true);
        }
        catch (Exception ex) { AppLog.Error("Informe: no se pudo armar", ex); ShowState(L.T("s.informe.error.armar"), false); }
        finally { SetBusy(false, null); }
    }

    public Window ShowPreview(string json, int gzipBytes, bool modal)
    {
        var box = new TextBox
        {
            Text = json, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12,
            TextWrapping = TextWrapping.NoWrap, AcceptsReturn = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var info = new TextBlock
        {
            Text = L.F("s.informe.tamano", Encoding.UTF8.GetByteCount(json) / 1024.0, gzipBytes / 1024.0),
            Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap,
        };
        info.SetResourceReference(StyleProperty, "T.Tenue");
        var panel = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(info, Dock.Top);
        panel.Children.Add(info);
        panel.Children.Add(box);
        var w = new Window
        {
            Title = L.T("s.informe.ver"), Width = 860, Height = 640, Owner = this, Content = panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        w.SetResourceReference(BackgroundProperty, "B.Panel");
        w.SetResourceReference(ForegroundProperty, "B.Texto");
        w.SourceInitialized += (_, _) => WindowStyling.ApplyDark(w);
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    async void Guardar_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"{_code}.json",
            Filter = L.T("s.informe.filtro") + " (*.json)|*.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog(this) != true) return;
        await SaveToAsync(dlg.FileName);
    }

    /// <summary>Guarda el mismo JSON que se enviaría (ya tachado), para mandarlo por Discord si no hay cómo enviarlo.</summary>
    public async Task<bool> SaveToAsync(string path)
    {
        SetBusy(true, null);
        try
        {
            var (json, _) = await BuildAsync();
            LastJson = json;
            await File.WriteAllTextAsync(path, json, new UTF8Encoding(false));
            AppLog.Info($"Informe {_code}: guardado en un archivo ({Path.GetFileName(path)}, {json.Length / 1024} KB)");
            ShowState(L.F("s.informe.guardado", path), true);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Informe: no se pudo guardar", ex);
            ShowState(L.F("s.informe.error.guardar", ex.Message), false);
            return false;
        }
        finally { SetBusy(false, null); }
    }

    async void Enviar_Click(object sender, RoutedEventArgs e) => await SendAsync();

    public async Task<SendResult?> SendAsync()
    {
        if (_busy || _sent) return null;
        SetBusy(true, L.T("s.informe.enviando"));
        try
        {
            var (json, gz) = await BuildAsync();
            LastJson = json;
            if (gz.Length > DiagnosticReport.MaxCompressedBytes) { ShowState(L.T("s.informe.error.grande"), false); return null; }
            string url = ReportService.ReportUrl(_settings);
            AppLog.Info($"Informe {_code}: enviando ({gz.Length / 1024} KB comprimido, motivo {_reason})");
            var r = await ReportSender.SendAsync(url, gz, _code, $"StreamerPro4/{Updater.CurrentVersion}");
            LastResult = r;
            if (r.Ok)
            {
                _sent = true;
                AppLog.Info($"Informe {r.Code}: enviado");
                ReportService.Session.Add("informe", $"Informe {r.Code} enviado");
                ShowState(L.T("s.informe.enviado"), true, r.Code);
                BotonEnviar.Visibility = Visibility.Collapsed;
                BotonCancelar.Content = L.T("s.cerrar");
                if (_vm != null) _vm.ReportSuggested = false;
            }
            else
            {
                AppLog.Warn($"Informe {_code}: no se pudo enviar ({r.Outcome}{(r.Status != null ? " " + r.Status : "")}{(r.Detail != null ? ": " + new ReportRedactor(null, Environment.UserName, Environment.MachineName).Redact(r.Detail) : "")})");
                string why = r.Outcome switch
                {
                    SendOutcome.TooMany => L.T("s.informe.error.muchos"),
                    SendOutcome.TooBig => L.T("s.informe.error.grande"),
                    SendOutcome.Timeout or SendOutcome.NoConnection => L.T("s.informe.error.red"),
                    SendOutcome.BadUrl => L.T("s.informe.error.url"),
                    _ => L.F("s.informe.error.servidor", r.Status?.ToString() ?? "?"),
                };
                ShowState(why + " " + L.T("s.informe.error.guardalo"), false);
                BotonEnviar.Content = L.T("s.informe.reintentar");
            }
            return r;
        }
        catch (Exception ex)
        {
            AppLog.Error("Informe: falló el envío", ex);
            ShowState(L.T("s.informe.error.red") + " " + L.T("s.informe.error.guardalo"), false);
            return null;
        }
        finally { SetBusy(false, null); }
    }

    void Copiar_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Codigo.Text); } catch { }
    }

    void Cancelar_Click(object sender, RoutedEventArgs e)
    {
        if (!_sent) AppLog.Info($"Informe {_code}: no se envió (la persona cerró la ventana)");
        Close();
    }

    void SetBusy(bool busy, string? status)
    {
        _busy = busy;
        BotonEnviar.IsEnabled = BotonVer.IsEnabled = BotonGuardar.IsEnabled = !busy;
        if (status != null) ShowState(status, true);
    }

    void ShowState(string text, bool ok, string? code = null)
    {
        CajaEstado.Visibility = Visibility.Visible;
        Estado.Text = text;
        Estado.SetResourceReference(ForegroundProperty, ok ? "B.Texto" : "B.Vivo");
        FilaCodigo.Visibility = code != null ? Visibility.Visible : Visibility.Collapsed;
        if (code != null) Codigo.Text = code;
    }
}
