using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using StreamerPro4.Core;
using StreamerPro4.Core.Diagnostics;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4;

public partial class MainWindow : Window
{
    readonly StudioViewModel _vm;
    IntPtr _previewHwnd;
    int _previewW, _previewH;
    readonly Stopwatch _frameClock = Stopwatch.StartNew();
    double _lastFrame;
    bool _closing, _closingDone;
    readonly UpdateCoordinator _updates;

    public StudioViewModel Studio => _vm;

    public MainWindow(StudioViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        // Copia de prueba: marca naranja arriba y en el título de la ventana (la barra de tareas), con la versión exacta.
        if (Updater.TestBuildLabel is { } prueba)
        {
            TextoPrueba.Text = prueba;
            MarcaPrueba.ToolTip = $"{prueba} — {Updater.CurrentVersion}";
            MarcaPrueba.Visibility = Visibility.Visible;
            Title = $"Streamer Pro 4 — {prueba} — {Updater.CurrentVersion}";
        }

        Vista.Drawn = () => _vm.PreviewCreated;
        VistaVertical.Drawn = () => _vm.VerticalPreviewCreated;
        Vista.WaitingText = VistaVertical.WaitingText = L.T("s.vista.cargando");
        Vista.Ready += (hwnd, w, h) =>
        {
            _previewHwnd = hwnd; _previewW = w; _previewH = h;
            TryAttachPreview();
        };
        Vista.Resized += (w, h) => { _previewW = w; _previewH = h; _vm.ResizePreview(w, h); };
        Vista.Destroying += () => _vm.DetachPreview();

        _vm.PropertyChanged += OnStudioChanged;
        _updates = new UpdateCoordinator(this, vm, vm.Options);
        _updates.PendingChanged += OnUpdatePending;
        _vm.BitrateSample += kbps => Grafica.Push(kbps);
        _vm.Scenes.CollectionChanged += (_, _) => UpdateEmptyHint();
        InitLayoutTools();
        InitVertical();
        InitAdaptive();
        InitPlacement();
        InitRecording();
        InitRemote();

        SourceInitialized += (_, _) =>
        {
            WindowStyling.ApplyDark(this);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndHook);
        };
        // Al volver a la app (por ejemplo, de mover el «Brillo del contenido SDR» en Configuración de Windows).
        Activated += (_, _) => _vm.RefreshSdrWhite();
        // Al pasar a otro monitor (uno puede estar en HDR y el otro no), la vista previa vuelve a mirar el color.
        // Solo cuando cambia el monitor, no en cada píxel que se mueve la ventana.
        // Se mira el monitor de cada vista previa (su ventana hija), no el de la ventana principal: con horizontal + vertical
        // cada una puede cruzar en un momento distinto (D3D11 de OBS escoge el color por la ventana de la cadena).
        LocationChanged += (_, _) =>
        {
            IntPtr h = Mon(Vista.Handle), v = Mon(VistaVertical.Handle);
            if (h == _lastMonitorH && v == _lastMonitorV) return;
            _lastMonitorH = h; _lastMonitorV = v;
            _vm.RefreshPreviewColorSpace();
        };
        Loaded += async (_, _) =>
        {
            if (_closing) return; // se cerró antes de terminar de salir
            var started = new TaskCompletionSource();
            _startup = started.Task;
            try { await StartStudioAsync(); }
            finally
            {
                if (!_closing) ShowStudio(); // también si algo falló: el aviso está debajo del logo
                started.TrySetResult();
            }
            if (_closing) return;
            await ApplyRemoteAsync();
            if (_closing) return;
            _ = _updates.OnStartedAsync();
        };

        async Task StartStudioAsync()
        {
            UpdateLiveVisuals();
            SpinAurora(true);
            _ = SlowStartNoteAsync();
            await _vm.InitializeAsync();
            if (_closing) return;
            Cuerpo.Visibility = Visibility.Visible;
            CargandoMotor.Visibility = _vm.EngineState == EngineState.Ready ? Visibility.Collapsed : Visibility.Visible;
            UpdatePreviewPlaceholder();
            Grafica.Reference = _vm.Settings.BitrateKbps;
            TryAttachPreview();
            SyncFormatRadios();
            SyncVerticalPreview();
            LayoutStage();
            UpdateEmptyHint();
            UpdateLiveVisuals();
            AppLog.Info($"Listo para usar en {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds:0.00} s desde el doble clic");
        }
        StateChanged += (_, _) =>
        {
            // Con WindowChrome, una ventana maximizada se sale unos píxeles de la pantalla: se compensa.
            Raiz.Padding = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            BotonMaximizar.Content = WindowState == WindowState.Maximized ? "" : "";
        };
        // Minimizada no se ve: que libobs no dibuje la vista previa.
        StateChanged += (_, _) => _vm.SetMinimized(WindowState == WindowState.Minimized);
        // Tampoco se animan los medidores: con la ventana minimizada (jugando) no se dibujan en cada cuadro del monitor.
        StateChanged += (_, _) => SetFrameLoop(WindowState != WindowState.Minimized && !_closing);
        SetFrameLoop(true);
        Closing += OnClosing;
    }

    /// <summary>La primera vez (o en una PC lenta) OBS puede tardar varios segundos: que no parezca trancada.</summary>
    async Task SlowStartNoteAsync()
    {
        await Task.Delay(5000);
        if (_startScreenGone || _closing) return;
        TextoInicioLento.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(300)));
        await Task.Delay(25000);
        if (_startScreenGone || _closing) return;
        AppLog.Warn("A los 30 s el motor todavía no está listo: se quita el logo");
        ShowStudio(); // que queden a la mano Ajustes y el informe
    }

    /// <summary>El arranque (null = no ha empezado). Al cerrar se espera: apagar OBS mientras crea las escenas tumbaba la app.</summary>
    Task? _startup;
    bool _startScreenGone;

    /// <summary>La aurora del logo. Solo mientras se ve: después no queda ninguna animación andando.</summary>
    internal void SpinAurora(bool on)
    {
        if (RenderCapability.Tier >> 16 == 0) return; // sin aceleración de video la dibujaría el procesador: se ve quieta
        DoubleAnimation? Turn(double degrees, double seconds) =>
            on ? new DoubleAnimation(0, degrees, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever } : null;
        GiroHalo.BeginAnimation(RotateTransform.AngleProperty, Turn(360, 4.5));
        GiroAnillo.BeginAnimation(RotateTransform.AngleProperty, Turn(-360, 2.6));
    }

    /// <summary>El logo se va y queda el estudio.</summary>
    void ShowStudio()
    {
        Cuerpo.Visibility = Visibility.Visible;
        if (_startScreenGone) return;
        _startScreenGone = true;
        PantallaInicio.IsHitTestVisible = false;
        BarraInicio.IsIndeterminate = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { PantallaInicio.Visibility = Visibility.Collapsed; SpinAurora(false); };
        PantallaInicio.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Veces que se animaron los medidores (autotest).</summary>
    internal int MeterFrames { get; private set; }
    bool _frameOn;

    /// <summary>Prende o apaga la animación de los medidores (una sola suscripción a la vez).</summary>
    void SetFrameLoop(bool on)
    {
        if (on == _frameOn) return;
        _frameOn = on;
        if (!on) { CompositionTarget.Rendering -= OnFrame; return; }
        _lastFrame = _frameClock.Elapsed.TotalSeconds; // al volver, el primer paso no cuenta el rato minimizada
        CompositionTarget.Rendering += OnFrame;
    }

    void TryAttachPreview()
    {
        if (_previewHwnd == IntPtr.Zero || _vm.EngineState != EngineState.Ready) return;
        var (w, h) = Vista.ClientSize();
        _vm.AttachPreview(_previewHwnd, w > 0 ? w : _previewW, h > 0 ? h : _previewH);
    }

    void OnFrame(object? sender, EventArgs e)
    {
        double now = _frameClock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastFrame, 0, 0.1);
        _lastFrame = now;
        _vm.TickMeters(dt);
        MeterFrames++;
    }

    void OnStudioChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StudioViewModel.Banner):
                Aviso.Visibility = string.IsNullOrEmpty(_vm.Banner) ? Visibility.Collapsed : Visibility.Visible;
                BotonVisualC.Visibility = _vm.Banner != null && _vm.Banner == _vm.VcRuntimeNotice ? Visibility.Visible : Visibility.Collapsed;
                break;
            case nameof(StudioViewModel.LiveState):
            case nameof(StudioViewModel.EngineState):
                UpdateLiveVisuals();
                if (_vm.LiveState == LiveState.Connecting) Grafica.Clear();
                break;
            case nameof(StudioViewModel.PreviewOn):
                UpdatePreviewPlaceholder();
                break;
            case nameof(StudioViewModel.SelectedScene):
            case nameof(StudioViewModel.Sources):
                UpdateEmptyHint();
                break;
        }
    }

    void UpdatePreviewPlaceholder() =>
        VistaApagada.Visibility = _vm.EngineState == EngineState.Ready && !_vm.PreviewOn ? Visibility.Visible : Visibility.Collapsed;

    void PrenderVista_Click(object s, RoutedEventArgs e) => _vm.PreviewOn = true;

    void UpdateEmptyHint()
    {
        var src = _vm.SelectedScene?.Sources;
        if (src != null)
        {
            src.CollectionChanged -= SourcesChanged;
            src.CollectionChanged += SourcesChanged;
        }
        SinFuentes.Visibility = src == null || src.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void SourcesChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdateEmptyHint();

    /// <summary>Colores de la pastilla de estado y de la etiqueta del programa según el estado de la transmisión.</summary>
    void UpdateLiveVisuals()
    {
        Brush Res(string k) => (Brush)FindResource(k);
        PuntoEstado.BeginAnimation(OpacityProperty, null);
        TiempoEstado.Visibility = _vm.IsLive ? Visibility.Visible : Visibility.Collapsed;
        switch (_vm.LiveState)
        {
            case LiveState.Live:
                PastillaEstado.Background = Res("B.VivoSuave");
                PastillaEstado.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xF2, 0x38, 0x4A));
                PuntoEstado.Fill = Res("B.Vivo");
                Pulse();
                EtiquetaPrograma.Background = Res("B.Vivo");
                TextoPrograma.Foreground = Brushes.White;
                TextoPrograma.Text = L.T("s.vista.envivo");
                break;
            case LiveState.Connecting:
            case LiveState.Reconnecting:
            case LiveState.Stopping:
                PastillaEstado.Background = Res("B.AvisoSuave");
                PastillaEstado.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xF7, 0xB2, 0x3B));
                PuntoEstado.Fill = Res("B.Aviso");
                Pulse();
                EtiquetaPrograma.Background = Res("B.Elevado");
                TextoPrograma.Foreground = Res("B.Texto2");
                TextoPrograma.Text = L.T("s.vista.programa");
                break;
            default:
                PastillaEstado.Background = Res("B.Elevado");
                PastillaEstado.BorderBrush = Res("B.Borde");
                PuntoEstado.Fill = _vm.EngineState switch
                {
                    EngineState.Ready => Res("B.Bien"),
                    EngineState.Failed => Res("B.Vivo"),
                    _ => Res("B.Aviso"),
                };
                EtiquetaPrograma.Background = Res("B.Elevado");
                TextoPrograma.Foreground = Res("B.Texto2");
                TextoPrograma.Text = L.T("s.vista.programa");
                break;
        }
        PuntoMotor.Fill = PuntoEstado.Fill is SolidColorBrush && _vm.EngineState == EngineState.Ready ? Res("B.Bien") : _vm.EngineState == EngineState.Failed ? Res("B.Vivo") : Res("B.Aviso");
        BotonVivo.IsEnabled = _vm.EngineState == EngineState.Ready && !_vm.IsBusy;
        // Sin motor (arrancando o falló), GRABAR y REPLAY no hacen nada: se ven apagados como EN VIVO, no como si sirvieran.
        BotonGrabar.IsEnabled = BotonReplay.IsEnabled = _vm.EngineState == EngineState.Ready;
    }

    void Pulse() => PuntoEstado.BeginAnimation(OpacityProperty,
        new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });

    // ================================================================ barra de título

    void Minimizar_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximizar_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Cerrar_Click(object s, RoutedEventArgs e) => Close();

    public void Ajustes_Click(object s, RoutedEventArgs e) => OpenSettings(modal: true);

    public SettingsWindow OpenSettings(bool modal)
    {
        var w = new SettingsWindow(_vm) { Owner = this };
        if (modal)
        {
            if (w.ShowDialog() == true) Grafica.Reference = _vm.Settings.BitrateKbps;
        }
        else w.Show();
        return w;
    }

    public void Creditos_Click(object s, RoutedEventArgs e) => new CreditsWindow(_vm.Engine?.Version) { Owner = this }.ShowDialog();

    void CerrarAviso_Click(object s, RoutedEventArgs e) => _vm.Banner = null;

    /// <summary>La descarga oficial de Microsoft, en el navegador. La app no instala nada.</summary>
    void BajarVisualC_Click(object s, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://aka.ms/vs/17/release/vc_redist.x64.exe") { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Warn($"No se pudo abrir el navegador: {ex.Message}"); }
    }

    // ================================================================ informes de diagnóstico

    void EnviarInforme_Click(object s, RoutedEventArgs e) => OpenReport(_vm.ReportSuggested || _vm.Banner != null ? ReportReasons.Error : ReportReasons.Manual);

    /// <summary>«Enviar informe» (Créditos, el aviso de error, Actividad). Nada se envía hasta que la persona le da a Enviar.</summary>
    public ReportWindow OpenReport(string reason, SessionInfo? crash = null, bool modal = true)
    {
        var w = new ReportWindow(_vm, _vm.Settings, reason, crash) { Owner = this };
        if (modal) w.ShowDialog(); else w.Show();
        return w;
    }

    /// <summary>Un error en la interfaz que no tumbó la app: aviso discreto (sin ventana encima del juego).</summary>
    public void OfferReport(string text)
    {
        _vm.ReportSuggested = true;
        _vm.AddActivity(text, "error");
        _vm.Banner ??= text;
    }

    /// <summary>La vez anterior se cerró sola: «¿Nos envías el informe?» Sí abre la ventana del informe (todavía sin enviar).</summary>
    public void AskCrashReport(SessionInfo unclean)
    {
        var ask = new PromptWindow(L.F("s.informe.preguntar", unclean.Version, ReportService.When(unclean)), null,
            L.T("s.informe.preguntar.si"), L.T("s.informe.preguntar.no")) { Owner = this };
        if (ask.ShowDialog() == true) OpenReport(ReportReasons.Crash, unclean);
        else AppLog.Info("Cierre inesperado: la persona no quiso enviar el informe");
    }

    // ================================================================ actualización

    /// <summary>El aviso pequeño de la barra de título: hay versión nueva (si está en vivo, se ofrece al terminar).</summary>
    void OnUpdatePending(ReleaseInfo? release, bool waitingForLive)
    {
        AvisoActualizacion.Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
        if (release != null)
            AvisoActualizacion.ToolTip = L.F(waitingForLive ? "s.upd.envivo.tip" : "s.upd.pill.tip", release.Version);
    }

    void AvisoActualizacion_Click(object s, RoutedEventArgs e) => _updates.Offer();

    // ================================================================ escenas

    void EscenaAgregar_Click(object s, RoutedEventArgs e)
    {
        if (s is not Button { ContextMenu: { } menu } b) return;
        (menu.PlacementTarget, menu.Placement, menu.IsOpen) = (b, System.Windows.Controls.Primitives.PlacementMode.Bottom, true);
    }

    void EscenaVacia_Click(object s, RoutedEventArgs e) => _vm.AddScene();

    void EscenaQuitar_Click(object s, RoutedEventArgs e)
    {
        if (_vm.SelectedScene is { } sc && Confirm(L.F("s.confirmar.quitarescena", sc.Name))) _vm.RemoveScene(sc);
    }

    void EscenaRenombrar_Click(object s, RoutedEventArgs e)
    {
        if (_vm.SelectedScene is not { } sc) return;
        var p = new PromptWindow(L.T("s.renombrar.escena"), sc.Name) { Owner = this };
        if (p.ShowDialog() == true) _vm.RenameScene(sc, p.Value);
    }

    void EscenaSubir_Click(object s, RoutedEventArgs e) { if (_vm.SelectedScene is { } sc) _vm.MoveScene(sc, -1); }
    void EscenaBajar_Click(object s, RoutedEventArgs e) { if (_vm.SelectedScene is { } sc) _vm.MoveScene(sc, +1); }

    // ================================================================ fuentes

    void AgregarFuente_Click(object s, RoutedEventArgs e)
    {
        if (_vm.EngineState != EngineState.Ready) return;
        MenuFuentes.PlacementTarget = BotonAgregarFuente;
        MenuFuentes.IsOpen = true;
    }

    void MenuFuente_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && Enum.TryParse<SourceKind>(tag, out var kind)) AddSourceOfKind(kind);
    }

    public AddSourceWindow? AddSourceOfKind(SourceKind kind, bool modal = true, bool console = false)
    {
        if (_vm.Engine == null) return null;
        if (kind == SourceKind.Media)
        {
            // «Un archivo» (como siempre) o «Una carpeta (lista)».
            var v = new MusicWindow(video: true) { Owner = this };
            if (v.ShowDialog() == true && v.Result != null) _vm.AddSource(v.Result, to: ChosenTarget);
            return null;
        }
        if (kind is SourceKind.Media or SourceKind.Image)
        {
            bool image = kind == SourceKind.Image;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = L.T(image ? "s.imagen.filtro" : "s.archivo.filtro"),
                Title = L.T(image ? "s.imagen.titulo" : "s.tipo.media"),
            };
            if (dlg.ShowDialog(this) != true) return null;
            _ = AddFileAsync(kind, dlg.FileName, ChosenTarget);
            return null;
        }
        if (kind == SourceKind.Music)
        {
            var m = new MusicWindow { Owner = this };
            if (m.ShowDialog() == true && m.Result != null) _vm.AddSource(m.Result);
            return null;
        }
        var w = new AddSourceWindow(_vm.Engine, kind, console, _vm.Settings.Fps, d => CameraSharing.UsedBy(_vm.Collection, d)) { Owner = this };
        if (!modal) { w.Show(); return w; }
        if (w.ShowDialog() == true && w.Result != null) _vm.AddSource(w.Result, to: ChosenTarget);
        return null;
    }

    /// <summary>Pone un archivo en la escena. Un WebP animado se convierte antes (OBS no lo sabe leer).</summary>
    public async Task<SourceConfig?> AddFileAsync(SourceKind kind, string path, AddTarget? to = null)
    {
        var cfg = FileSource(kind, path);
        var scene = _vm.SelectedScene; // convertir tarda: si cambia de escena, entra en la que lo pidió
        if (AnimatedWebp.IsAnimated(path))
        {
            string preparing = L.T("s.imagen.preparando");
            _vm.Banner = preparing;
            try
            {
                cfg = FileSource(SourceKind.Image, await Task.Run(() => ConvertWebp(path)));
                cfg.Name = System.IO.Path.GetFileNameWithoutExtension(path);
                cfg.Settings["label"] = System.IO.Path.GetFileName(path);
                if (_vm.Banner == preparing) _vm.Banner = null;
            }
            catch (Exception ex)
            {
                AppLog.Error("No se pudo convertir un WebP animado", ex);
                _vm.Banner = L.T("s.imagen.noseabre");
                return null;
            }
        }
        _vm.AddSource(cfg, scene, to);
        return cfg;
    }

    /// <summary>El PNG animado de un WebP, en la carpeta de datos (una vez por archivo).</summary>
    string ConvertWebp(string path)
    {
        byte[] data = System.IO.File.ReadAllBytes(path);
        string dir = System.IO.Path.Combine(_vm.Store.Directory, "animaciones");
        System.IO.Directory.CreateDirectory(dir);
        string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))[..16].ToLowerInvariant();
        string dest = System.IO.Path.Combine(dir, id + ".apng");
        if (System.IO.File.Exists(dest)) return dest;
        string tmp = System.IO.Path.Combine(dir, id + ".cuadro.webp"), part = dest + ".parte";
        try
        {
            using (var o = System.IO.File.Create(part))
                AnimatedWebp.WriteApng(AnimatedWebp.Parse(data), still => { System.IO.File.WriteAllBytes(tmp, still); return Obs.ObsEngine.ReadImage(tmp); }, o);
            System.IO.File.Move(part, dest, true);
        }
        finally { System.IO.File.Delete(tmp); System.IO.File.Delete(part); }
        AppLog.Info($"WebP animado convertido: {System.IO.Path.GetFileName(path)}, {new System.IO.FileInfo(dest).Length / 1024} KB");
        return dest;
    }

    /// <summary>
    /// Fuente de un archivo: video («local_file») o imagen («file»; image_source de OBS, con transparencia). Una animación
    /// (WEBM, MOV…) puesta desde «Imagen» va con la fuente de video, en bucle: como imagen se quedaría congelada.
    /// </summary>
    public static SourceConfig FileSource(SourceKind kind, string path)
    {
        bool animation = kind == SourceKind.Image && Overlays.IsAnimation(path);
        if (animation) kind = SourceKind.Media;
        var c = new SourceConfig
        {
            Kind = kind,
            Name = System.IO.Path.GetFileNameWithoutExtension(path),
            Settings =
            {
                [kind == SourceKind.Image ? "file" : "local_file"] = path,
                ["label"] = System.IO.Path.GetFileName(path),
            },
        };
        if (animation) c.Settings[Overlays.Key] = "true";
        return c;
    }

    void FuenteQuitar_Click(object s, RoutedEventArgs e)
    {
        if (_vm.SelectedSource is { } src && Confirm(L.F("s.confirmar.quitarfuente", src.Name))) _vm.RemoveSource(src);
    }

    /// <summary>El consejo «¿Quieres escucharlo? Toca 🎧»: un clic lo cierra (no prende nada).</summary>
    void ConsejoEscuchar_Click(object s, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((s as FrameworkElement)?.DataContext is AudioChannelVM ch) ch.ShowMonitorHint = false;
    }

    void AudioQuitar_Click(object s, RoutedEventArgs e)
    {
        if ((s as FrameworkElement)?.DataContext is AudioChannelVM ch && Confirm(L.F("s.confirmar.quitarfuente", ch.Name)))
            _vm.RemoveAudio(ch);
    }

    void BajarAjustes_Closed(object? s, EventArgs e) { BajarAjustes.IsChecked = false; _vm.DuckPanelOpen = false; }
    void BajarAjustes_Opened(object? s, EventArgs e) => _vm.DuckPanelOpen = true;
    async void Calibrar_Click(object s, RoutedEventArgs e) => await _vm.CalibrateAsync();

    // Para las capturas del autotest: el panel ⚙ de «bajar cuando hablo» y el menú «Agregar fuente».
    public System.Windows.Controls.Primitives.Popup DuckingPopup => PanelBajar;
    public void OpenDuckingPanel(bool open) => BajarAjustes.IsChecked = open;
    public System.Windows.Controls.ContextMenu SourceMenu => MenuFuentes;
    public void OpenSourceMenu() { MenuFuentes.PlacementTarget = BotonAgregarFuente; MenuFuentes.IsOpen = true; }
    /// <summary>Rectángulo de la vista previa en píxeles de la ventana (para leer un píxel de la captura).</summary>
    public IntPtr PreviewHwnd => Vista.Hwnd;
    /// <summary>Para el autotest.</summary>
    public uint PreviewEraseColor() => Vista.EraseColorForTest();

    static MusicPlayer? MusicOf(object s) => ((s as FrameworkElement)?.DataContext as AudioChannelVM)?.Music;
    void MusicaAnterior_Click(object s, RoutedEventArgs e) => MusicOf(s)?.Previous();
    void MusicaPausa_Click(object s, RoutedEventArgs e) => MusicOf(s)?.TogglePause();
    void MusicaSiguiente_Click(object s, RoutedEventArgs e) => MusicOf(s)?.Next();

    void FuenteSubir_Click(object s, RoutedEventArgs e) { if (_vm.SelectedSource is { } src) _vm.MoveSource(src, -1); }
    void FuenteBajar_Click(object s, RoutedEventArgs e) { if (_vm.SelectedSource is { } src) _vm.MoveSource(src, +1); }

    bool Confirm(string text) => new PromptWindow(text, null) { Owner = this }.ShowDialog() == true;

    // ================================================================ en vivo

    async void Vivo_Click(object s, RoutedEventArgs e)
    {
        if (_vm.IsLive && !_vm.Options.StudioAutoTest && !Confirm(L.T("s.confirmar.terminar"))) return;
        if (_vm.LiveState == ViewModels.LiveState.Idle) { await StartLiveCheckedAsync(); return; }
        await _vm.ToggleLiveAsync();
    }

    // ================================================================ cierre

    async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closingDone) return;
        // Ya se está cerrando (otro clic en la X, Alt+F4 o «Cerrar ventana» en la barra de tareas): el primero termina.
        // Antes el segundo apagaba el motor mientras el primero aún paraba la transmisión.
        if (_closing) { e.Cancel = true; return; }
        if (_vm.IsLive && !_vm.Options.StudioAutoTest && !Confirm(L.T("s.confirmar.cerrarenvivo"))) { e.Cancel = true; return; }
        e.Cancel = true;
        _closing = true;
        IsEnabled = false;
        SaveBounds();
        FlushPendingSaves();
        SetFrameLoop(false);
        _vm.StopStarting();
        if (_startup is { IsCompleted: false } startup)
        {
            await Task.Yield(); // dentro de Closing no se puede esconder
            Hide();
            if (await Task.WhenAny(startup, Task.Delay(20000)) != startup)
            {
                // El motor está trancado: apagarlo esperaría para siempre. La marca de sesión se queda y al abrir se ofrece el informe.
                AppLog.Error("Al cerrar: el motor seguía arrancando a los 20 s; se cierra a la fuerza");
                Process.GetCurrentProcess().Kill();
            }
        }
        await DisposeRemoteAsync(); // el control local primero: que nadie mande comandos mientras se cierra
        try
        {
            if (_vm.IsLive || _vm.LiveState == LiveState.Connecting) await _vm.StopLiveAsync();
            // TERMINAR justo antes de cerrar: esperar a que esa parada acabe (hasta 15 s) antes de apagar el motor.
            await Task.WhenAny(_vm.CurrentStop, Task.Delay(15000));
        }
        // Si algo falla al terminar, la app se cierra igual (antes la ventana se quedaba apagada y sin cerrar).
        catch (Exception ex) { AppLog.Error("al cerrar (terminar la transmisión)", ex); }
        _vm.Dispose();
        _closingDone = true;
        // Fuera del evento Closing (si no hubo await, seguimos dentro y Close() lanzaría).
        await Dispatcher.BeginInvoke(Close);
    }

    // ================================================================ mensajes de Windows

    IntPtr WndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024, WM_MOUSEWHEEL = 0x020A, WM_DISPLAYCHANGE = 0x007E;
        // Windows cambió las pantallas (resolución, HDR prendido o apagado): como OBS Studio, recalcular el color.
        if (msg == WM_DISPLAYCHANGE) { _vm.RefreshPreviewColorSpace(); _vm.RefreshSdrWhite(); }
        if (msg == WM_MOUSEWHEEL)
        {
            // La rueda llega a la ventana con el foco: si el ratón está sobre una vista previa, es para ella (acercar).
            long lp = lParam.ToInt64();
            int sx = (short)(lp & 0xFFFF), sy = (short)((lp >> 16) & 0xFFFF), delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            if (Vista.ForwardWheel(sx, sy, delta) || VistaVertical.ForwardWheel(sx, sy, delta)) { handled = true; return IntPtr.Zero; }
        }
        if (msg == WM_GETMINMAXINFO && _vm.Options.StudioAutoTest)
        {
            // En el runner la pantalla es pequeña: dejar que la ventana sea más grande que la pantalla para la captura.
            var mmi = System.Runtime.InteropServices.Marshal.PtrToStructure<MINMAXINFO>(lParam);
            mmi.ptMaxTrackSize = new POINT { X = 4000, Y = 3000 };
            System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, lParam, true);
        }
        return IntPtr.Zero;
    }

    IntPtr _lastMonitorH, _lastMonitorV;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    static IntPtr Mon(IntPtr hwnd) => hwnd == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct POINT { public int X, Y; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
}
