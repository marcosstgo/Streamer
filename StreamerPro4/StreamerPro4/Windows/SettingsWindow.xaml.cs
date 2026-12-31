using System.IO;
using System.Windows;
using System.Windows.Controls;
using StreamerPro4.Core;
using StreamerPro4.Core.Control;
using StreamerPro4.Obs;
using StreamerPro4.Services;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Windows;

public partial class SettingsWindow : Window
{
    readonly StudioViewModel _vm;
    static readonly (int W, int H)[] Resolutions = { (1920, 1080), (1280, 720), (2560, 1440), (1600, 900), (3840, 2160) };

    // Una clave por plataforma: «guardada» solo si la plataforma que se ve tiene la suya.
    bool _hasKey, _borrarClave;
    // Canal sacado de una clave pegada en el formato de corillo.live («tea?secret=…»); se avisa debajo.
    string? _canalSeparado;

    void ActualizarClaveUI()
    {
        bool escribiendo = Clave.Password.Length > 0;
        MarcaClave.Visibility = _hasKey && !escribiendo ? Visibility.Visible : Visibility.Collapsed;
        BorrarClave.Visibility = _hasKey && !escribiendo ? Visibility.Visible : Visibility.Collapsed;
        var p = _shown ?? _startPlatform;
        string nombre = p == null ? "" : p.Id == Platforms.Custom ? L.T("s.destino.personalizado") : p.Name;
        EstadoClave.Text = _borrarClave ? L.T("s.aj.clave.seborra")
            : escribiendo && _canalSeparado != null ? L.F("s.aj.clave.separada", _canalSeparado.Length > 0 ? _canalSeparado : Canal.Text.Trim())
            : _hasKey ? (escribiendo ? L.T("s.aj.clave.nueva") : L.T("s.aj.clave.guardada"))
            : escribiendo ? L.T("s.aj.clave.cifrada")
            : L.F("s.aj.clave.falta", nombre);
    }

    void Clave_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (Clave.Password.Length > 0) _borrarClave = false;
        if (Clave.Password.Length == 0) _canalSeparado = null;
        // Pegada completa desde corillo.live («tea?secret=abc»): el canal va en su campo y aquí queda solo la clave.
        var p = _shown ?? _startPlatform;
        if (p != null && p.UsesChannel && Clave.Password.Contains("secret=", StringComparison.OrdinalIgnoreCase))
        {
            var (canal, clave) = StreamTarget.SplitPasted(Clave.Password);
            if (canal.Length > 0) Canal.Text = canal;
            _canalSeparado = canal;
            Clave.Password = clave;   // vuelve a entrar aquí, ya sin «secret=»
            return;
        }
        ActualizarClaveUI();
    }

    void BorrarClave_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _borrarClave = true; _hasKey = false; ActualizarClaveUI();
    }

    public SettingsWindow(StudioViewModel vm, bool focusVertical = false)
    {
        InitializeComponent();
        _vm = vm;
        SourceInitialized += (_, _) => WindowStyling.ApplyDark(this);
        var s = vm.Settings;

        _startPlatform = Platforms.Get(s.Platform) ?? Platforms.Detect(s.ServerUrl);
        Servidor.Text = s.ServerUrl;
        Canal.Text = s.Channel;
        Plataforma.ItemsSource = Platforms.All.Select(p => new PlatformItem(p, p.Id == Platforms.Custom ? L.T("s.destino.personalizado") : p.Name)).ToList();
        SelectPlatform(_startPlatform.Id);
        _hasKey = s.HasKey(_startPlatform.Id);
        ActualizarClaveUI();

        var list = Resolutions.ToList();
        if (!list.Contains((s.Width, s.Height))) list.Insert(0, (s.Width, s.Height));
        foreach (var (w, h) in list)
            Resolucion.Items.Add(new ComboBoxItem { Content = $"{w} × {h}{(w == 1920 && h == 1080 ? "  ·  " + L.T("s.aj.recomendado") : "")}", Tag = (w, h) });
        Resolucion.SelectedIndex = list.IndexOf((s.Width, s.Height));

        (s.Fps == 60 ? Fps60 : Fps30).IsChecked = true;
        Bitrate.Text = s.BitrateKbps.ToString();
        InitEncoder(s.Encoder);
        Reconectar.IsChecked = s.Reconnect;
        CalidadAuto.IsChecked = s.AutoQuality;
        Idioma.SelectedIndex = s.Language == "en" ? 1 : 0;

        UpdateDiagUI();

        InitVertical(focusVertical);
        InitRecording();
        InitAudio();
        InitRemoteControl();
        InitDestinations();

        if (!vm.CanEditVideo)
        {
            SeccionVideo.IsEnabled = false;
            AvisoVivo.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Un renglón de la lista de plataformas (nombre traducido).</summary>
    public sealed record PlatformItem(PlatformInfo Info, string Name)
    {
        public override string ToString() => Name;
    }

    readonly PlatformInfo _startPlatform;
    PlatformInfo Selected => (Plataforma.SelectedItem as PlatformItem)?.Info ?? Platforms.All[0];

    /// <summary>Escoge una plataforma (también lo usa el autotest para la captura).</summary>
    public void SelectPlatform(string id) =>
        Plataforma.SelectedItem = ((IEnumerable<PlatformItem>)Plataforma.ItemsSource).FirstOrDefault(i => i.Info.Id == id);

    PlatformInfo? _shown;

    void Plataforma_Changed(object sender, SelectionChangedEventArgs e)
    {
        var p = Selected;
        var before = _shown;
        _shown = p;
        // Al cambiar a Kick o Personalizado, el campo se llena con lo que toca (el guardado si era de esa plataforma).
        if (p.ServerEditable && before != null && before.Id != p.Id)
            Servidor.Text = p.Id == _startPlatform.Id ? _vm.Settings.ServerUrl : p.Server;
        else if (p.Id == Platforms.Kick && Platforms.IsCorillo(Servidor.Text)) Servidor.Text = p.Server;

        PanelServidor.Visibility = p.ServerEditable ? Visibility.Visible : Visibility.Collapsed;
        ServidorFijo.Visibility = p.ServerEditable ? Visibility.Collapsed : Visibility.Visible;
        string fixedServer = Platforms.ServerFor(p, p.Id == _startPlatform.Id ? _vm.Settings.ServerUrl : "");
        ServidorFijo.Text = L.F("s.aj.servidor.fijo", fixedServer);
        ServidorFijo.ToolTip = fixedServer;
        AyudaServidor.Text = p.Id == Platforms.Kick ? L.T("s.aj.kick.ayuda") : L.T("s.aj.custom.ayuda");

        // Canal solo en Corillo y Personalizado; si no hay canal, la clave usa todo el ancho.
        PanelCanal.Visibility = p.UsesChannel ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(PanelClave, p.UsesChannel ? 2 : 0);
        Grid.SetColumnSpan(PanelClave, p.UsesChannel ? 1 : 3);

        ConsejoBitrate.Text = p.MaxKbps > 0 ? L.F("s.aj.bitrate.consejo", p.Name, p.MaxKbps) : "";
        RefreshDestinations();
        ConsejoBitrate.Visibility = p.MaxKbps > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (before == null || before.Id != p.Id)
        {
            // Otra plataforma: su propia clave. Lo escrito para la anterior no se pasa a esta.
            _hasKey = _vm.Settings.HasKey(p.Id);
            _borrarClave = false;
            if (before != null) Clave.Clear();
        }
        ActualizarClaveUI();
    }

    /// <summary>
    /// Prueba de conexión con lo que está escrito ahora (plataforma, servidor, canal, clave y bitrate), aunque no se haya
    /// guardado. «Usar este bitrate» solo llena el campo: se guarda con «Guardar», como todo lo demás.
    /// </summary>
    // ---------------------------------------------------------------- codificador

    RadioButton EncoderButton(string pref) => pref switch
    {
        EncoderChoice.PrefNvenc => CodNvenc,
        EncoderChoice.PrefAmf => CodAmf,
        EncoderChoice.PrefQsv => CodQsv,
        EncoderChoice.PrefX264 => CodX264,
        _ => CodAuto,
    };

    string SelectedEncoder =>
        new[] { EncoderChoice.PrefNvenc, EncoderChoice.PrefAmf, EncoderChoice.PrefQsv, EncoderChoice.PrefX264 }
            .FirstOrDefault(p => EncoderButton(p).IsChecked == true) ?? EncoderChoice.Auto;

    /// <summary>Solo las marcas que libobs encontró en esta PC (más la guardada, si ya no está: así se ve qué pasa).</summary>
    void InitEncoder(string saved)
    {
        var types = _vm.Engine?.EncoderTypes ?? Array.Empty<string>();
        var shown = EncoderChoice.AvailablePreferences(types);
        foreach (var p in new[] { EncoderChoice.PrefNvenc, EncoderChoice.PrefAmf, EncoderChoice.PrefQsv })
            EncoderButton(p).Visibility = shown.Contains(p) || p == saved ? Visibility.Visible : Visibility.Collapsed;
        EncoderButton(EncoderChoice.IsKnownPreference(saved) ? saved : EncoderChoice.Auto).IsChecked = true;
        UpdateDetected();
    }

    void Cod_Checked(object sender, RoutedEventArgs e) { if (IsLoaded) UpdateDetected(); }

    /// <summary>Qué va a usar de verdad con lo escogido, en palabras.</summary>
    void UpdateDetected()
    {
        var types = _vm.Engine?.EncoderTypes ?? Array.Empty<string>();
        string pref = SelectedEncoder;
        string id = EncoderChoice.Pick(types, pref);
        string auto = EncoderChoice.Pick(types, EncoderChoice.Auto);
        if (_vm.Engine == null || !_vm.Engine.IsStarted) Detectado.Text = L.T("s.aj.cod.sinmotor");
        else if (pref != EncoderChoice.Auto && pref != EncoderChoice.PrefX264 && !EncoderChoice.IsHardware(id))
            Detectado.Text = L.F("s.aj.cod.noesta", VendorName(pref));
        else if (EncoderChoice.IsHardware(id))
            Detectado.Text = L.F(pref == EncoderChoice.Auto ? "s.aj.cod.auto.usa" : "s.aj.cod.usa", EncoderChoice.Vendor(id), EncoderChoice.Friendly(id));
        else if (pref == EncoderChoice.PrefX264 && EncoderChoice.IsHardware(auto))
            Detectado.Text = L.F("s.aj.cod.cpu.aviso", EncoderChoice.Vendor(auto));
        else Detectado.Text = L.T("s.aj.cod.sintarjeta");
    }

    static string VendorName(string pref) => pref switch
    {
        EncoderChoice.PrefNvenc => "NVIDIA",
        EncoderChoice.PrefAmf => "AMD",
        EncoderChoice.PrefQsv => "Intel",
        _ => pref,
    };

    // ---------------------------------------------------------------- diagnóstico

    void UpdateDiagUI()
    {
        var d = _vm.Diagnostics;
        bool on = d?.IsRunning == true;
        DiagBoton.Content = L.T(on ? "s.diag.terminar" : "s.diag.empezar");
        DiagEstado.Text = on ? L.F("s.diag.prendido", d!.FilePath)
            : d?.FilePath != null ? L.F("s.diag.listo", d.FilePath)
            : L.T("s.diag.ayuda");
        DiagAbrir.Visibility = d?.FilePath != null ? Visibility.Visible : Visibility.Collapsed;
    }

    async void Diag_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Diagnostics?.IsRunning == true)
        {
            // Terminar justo después de empezar (o un doble clic): se esperan las pruebas de OBS sin trabar la app.
            DiagBoton.IsEnabled = false;
            try { await _vm.StopDiagnosticsAsync(); }
            catch (Exception ex) { AppLog.Error("Diagnóstico: no se pudo terminar", ex); }
            finally { DiagBoton.IsEnabled = true; }
        }
        else _vm.StartDiagnostics();
        UpdateDiagUI();
    }

    void DiagAbrir_Click(object sender, RoutedEventArgs e) => _vm.Diagnostics?.Reveal();

    void ProbarConexion_Click(object sender, RoutedEventArgs e) => OpenConnectionTest();

    public ConnectionTestWindow OpenConnectionTest(bool modal = true)
    {
        var platform = Selected;
        string server = platform.ServerEditable ? Platforms.ServerFor(platform, StreamTarget.NormalizeServer(Servidor.Text))
            : Platforms.ServerFor(platform, platform.Id == _startPlatform.Id ? _vm.Settings.ServerUrl : "");
        string key = Clave.Password.Length > 0 ? Clave.Password
            : _borrarClave || !OperatingSystem.IsWindows() ? "" : SecretProtector.Unprotect(_vm.Settings.GetProtectedKey(platform.Id));
        if (key.Length > 0) AppLog.Redactor.AddSecret(key);
        int kbps = int.TryParse(Bitrate.Text.Trim(), out int k) && k >= 500 ? k : _vm.Settings.BitrateKbps;
        var w = new ConnectionTestWindow(_vm, platform, server, platform.UsesChannel ? Canal.Text.Trim().Trim('/') : "", key, kbps) { Owner = this };
        if (!modal) { w.Show(); return w; }
        if (w.ShowDialog() == true && w.RecommendedKbps is int rec) Bitrate.Text = rec.ToString();
        return w;
    }

    void Cancelar_Click(object sender, RoutedEventArgs e) => Finish(false);

    void Finish(bool ok)
    {
        try { DialogResult = ok; }
        catch (InvalidOperationException) { Close(); } // abierta con Show (autotest)
    }

    void Guardar_Click(object sender, RoutedEventArgs e)
    {
        var platform = Selected;
        string typed = StreamTarget.NormalizeServer(Servidor.Text);
        // Lo que se guarda: lo escrito en Kick y Personalizado; en las demás, su servidor (Corillo conserva el de
        // pruebas si era de corillo.live).
        string server = platform.ServerEditable ? Platforms.ServerFor(platform, typed)
            : Platforms.ServerFor(platform, platform.Id == _startPlatform.Id ? _vm.Settings.ServerUrl : "");
        if (!StreamTarget.IsValidServer(server)) { ShowError(L.T("s.error.servidor")); return; }
        if (!int.TryParse(Bitrate.Text.Trim(), out int kbps) || kbps < 500 || kbps > 50000) { ShowError(L.T("s.aj.error.bitrate")); return; }
        var (w, h) = Resolucion.SelectedItem is ComboBoxItem { Tag: ValueTuple<int, int> r } ? r : (1920, 1080);

        var updated = new AppSettings
        {
            Platform = platform.Id,
            ServerUrl = server,
            Channel = Canal.Text.Trim().Trim('/'),
            Width = w,
            Height = h,
            Fps = Fps60.IsChecked == true ? 60 : 30,
            BitrateKbps = kbps,
            AudioBitrateKbps = _vm.Settings.AudioBitrateKbps,
            Encoder = SelectedEncoder,
            Reconnect = Reconectar.IsChecked == true,
            AutoQuality = CalidadAuto.IsChecked == true,
            ReconnectRetries = _vm.Settings.ReconnectRetries,
            ReconnectDelaySec = _vm.Settings.ReconnectDelaySec,
            Language = (Idioma.SelectedItem as ComboBoxItem)?.Tag as string ?? "es",
        };
        // Clave vacía = se queda la que había. La nueva se cifra con DPAPI al guardar y nunca se escribe en el registro.
        string? newKey = string.IsNullOrEmpty(Clave.Password) ? (_borrarClave ? "" : null) : Clave.Password;
        // Vertical
        var vd = VSelected;
        if (!int.TryParse(VBitrate.Text.Trim(), out int vkbps) || vkbps < 500 || vkbps > 20000) { ShowError(L.T("s.aj.v.error.bitrate")); return; }
        updated.VerticalPlatform = vd.Id;
        updated.VerticalBitrateKbps = vkbps;
        updated.VerticalServers = new(_vm.Settings.VerticalServers ?? new());
        if (vd.ServerEditable)
        {
            string vs = StreamTarget.NormalizeServer(VServidor.Text);
            if (vs.Length > 0 && !StreamTarget.IsValidServer(vs)) { ShowError(L.T("s.aj.v.error.servidor")); return; }
            updated.VerticalServers[vd.Id] = vs;
        }
        var dev = EscucharPor.SelectedItem as DeviceItem ?? new DeviceItem(_vm.Settings.MonitorDeviceName, _vm.Settings.MonitorDeviceId);
        updated.MonitorDeviceId = dev.Id;
        updated.MonitorDeviceName = dev.Id == AudioMonitoring.DefaultId ? AudioMonitoring.DefaultName : dev.Name;
        updated.RecordWhat = GrabarH.IsChecked == true ? Recording.Horizontal : GrabarV.IsChecked == true ? Recording.Vertical : Recording.Both;
        updated.RecordOnLive = GrabarEnVivo.IsChecked == true;
        updated.ClipCanvas = ClipsH.IsChecked == true ? Recording.Horizontal : ClipsV.IsChecked == true ? Recording.Vertical : ClipsAmbos.IsChecked == true ? Recording.Both : Recording.Off;
        updated.ClipSeconds = ClipSegundos.SelectedItem is ComboBoxItem { Tag: int secs } ? secs : Recording.DefaultClipSeconds;
        updated.RecordFolder = _recordFolder;
        if (!int.TryParse(ControlPuerto.Text.Trim(), out int cport) || cport < ControlProtocol.MinPort || cport > ControlProtocol.MaxPort)
        {
            if (ControlRemoto.IsChecked == true) { ShowError(L.T("s.aj.sd.error.puerto")); return; }
            cport = _vm.Settings.RemoteControlPort;
        }
        // Tecla de marcar: vacía = sin tecla; si no se entiende o choca con la de los clips, no se guarda.
        if (!Hotkeys.TryParse(ClipTecla.Text.Trim(), out var clipCombo)) { ShowError(L.T("s.replay.tecla.error")); return; }
        string clipKey = updated.ClipHotkey = Hotkeys.Format(clipCombo);
        string mk = MarcadorTecla.Text.Trim();
        if (mk.Length > 0)
        {
            if (!Hotkeys.TryParse(mk, out var mkCombo)) { ShowError(L.T("s.aj.mk.error")); return; }
            mk = Hotkeys.Format(mkCombo);
            if (string.Equals(mk, clipKey, StringComparison.OrdinalIgnoreCase)) { ShowError(L.F("s.aj.mk.error.clip", clipKey)); return; }
        }
        updated.MarkerHotkey = mk;
        // Teclas de las otras acciones: vacías = sin tecla; ninguna se puede repetir (ni ser la de clips).
        var actionKeys = new Dictionary<string, string>();
        foreach (var (box, action, label) in ActionKeyBoxes())
        {
            string t = box.Text.Trim();
            if (t.Length == 0) continue;
            if (!Hotkeys.TryParse(t, out var ac)) { ShowError(L.F("s.aj.ac.error", L.T(label))); return; }
            actionKeys[action] = Hotkeys.Format(ac);
        }
        if (Hotkeys.FindConflict(actionKeys.Values.Prepend(mk), clipKey) is { } clash) { ShowError(L.F("s.aj.ac.choque", clash)); return; }
        updated.ActionHotkeys = actionKeys;
        updated.RemoteControl = ControlRemoto.IsChecked == true;
        updated.RemoteControlPort = cport;
        // El token se guarda cifrado con DPAPI (como las claves); si nunca se prendió, queda vacío.
        updated.ProtectedRemoteToken = _controlToken != null ? SecretProtector.Protect(_controlToken) : _vm.Settings.ProtectedRemoteToken;
        string? newVKey = string.IsNullOrEmpty(VClave.Password) ? (_vBorrarClave ? "" : null) : VClave.Password;
        // Varias plataformas: la lista y las claves nuevas de cada destino (se cifran en ApplySettings).
        updated.ExtraDestinations = _extras.Select(d => d.Clone()).ToList();
        updated.PlatformEnabled = PrincipalOn.IsChecked == true;
        updated.VerticalEnabled = VerticalOn.IsChecked == true;
        _vm.ApplySettings(updated, newKey, newVKey, _extraKeys);
        _extraKeys.Clear();
        Clave.Clear();
        VClave.Clear();
        Finish(true);
    }

    // ================================================================ audio: «Escuchar por»

    /// <summary>Un aparato de salida para «Escuchar por» (nombre completo, p. ej. «SteelSeries Sonar - Media»).</summary>
    public sealed record DeviceItem(string Name, string Id)
    {
        public override string ToString() => Name;
    }

    /// <summary>Aparatos que ofrece la lista (para el autotest).</summary>
    public IReadOnlyList<DeviceItem> MonitorDevices { get; private set; } = Array.Empty<DeviceItem>();

    void InitAudio()
    {
        var list = _vm.MonitoringDeviceChoices();
        MonitorDevices = list.Select(d => new DeviceItem(d.Name, d.Id)).ToList();
        EscucharPor.ItemsSource = MonitorDevices;
        EscucharPor.SelectedItem = MonitorDevices.FirstOrDefault(d => d.Id == _vm.Settings.MonitorDeviceId) ?? MonitorDevices[0];
        // Solo «Predeterminado» = libobs no encontró aparatos de salida (p. ej. una PC sin sonido): se dice, no falla.
        EscucharSinAparatos.Visibility = MonitorDevices.Count <= 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Escoge el aparato (autotest).</summary>
    public void SelectMonitorDevice(string id) => EscucharPor.SelectedItem = MonitorDevices.FirstOrDefault(d => d.Id == id) ?? EscucharPor.SelectedItem;

    /// <summary>Lleva la vista a la sección de audio y abre la lista (autotest: captura).</summary>
    public void ShowAudioSection(bool open) { SeccionAudio.BringIntoView(); UpdateLayout(); EscucharPor.IsDropDownOpen = open; }

    public void SaveForTest() => Guardar_Click(this, new RoutedEventArgs());

    // ================================================================ grabar en esta PC

    string? _recordFolder;

    void InitRecording()
    {
        var s = _vm.Settings;
        (s.RecordWhat switch { Recording.Horizontal => GrabarH, Recording.Vertical => GrabarV, _ => GrabarAmbos }).IsChecked = true;
        GrabarEnVivo.IsChecked = s.RecordOnLive;
        (s.ClipCanvas switch { Recording.Horizontal => ClipsH, Recording.Vertical => ClipsV, Recording.Both => ClipsAmbos, _ => ClipsNo }).IsChecked = true;
        foreach (int secs in Recording.ClipChoices)
            ClipSegundos.Items.Add(new ComboBoxItem { Content = secs >= 120 ? L.F("s.replay.minutos", secs / 60) : L.F("s.aj.rec.segundos.item", secs), Tag = secs });
        ClipSegundos.SelectedIndex = Math.Max(0, Array.IndexOf(Recording.ClipChoices, s.ClipSeconds));
        ClipTecla.Text = s.ClipHotkey;
        ClipsAyuda.Text = L.F("s.aj.rec.clips.ayuda", s.ClipHotkey);
        _recordFolder = s.RecordFolder;
        CarpetaGrabar.Text = _vm.RecordFolderPath;
        // Mientras se graba no se cambia qué ni dónde (la próxima vez sí).
        SeccionGrabar.IsEnabled = !_vm.RecordingOn && !_vm.ClipsOn;
    }

    void CambiarCarpeta_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = L.T("s.aj.rec.escoger"), InitialDirectory = CarpetaGrabar.Text };
        if (dlg.ShowDialog(this) != true) return;
        _recordFolder = dlg.FolderName;
        CarpetaGrabar.Text = dlg.FolderName;
    }

    void AbrirCarpeta_Click(object sender, RoutedEventArgs e) => _vm.OpenRecordFolder();

    /// <summary>Lleva la vista a «Grabar en esta PC» (autotest: captura).</summary>
    public void ScrollToRecording() { SeccionGrabar.BringIntoView(); UpdateLayout(); }

    /// <summary>Autotest: escoge qué grabar y los clips como lo haría una persona.</summary>
    public void SelectRecordingForTest(string what, string clips)
    {
        (what switch { Recording.Horizontal => GrabarH, Recording.Vertical => GrabarV, _ => GrabarAmbos }).IsChecked = true;
        (clips switch { Recording.Horizontal => ClipsH, Recording.Vertical => ClipsV, Recording.Both => ClipsAmbos, _ => ClipsNo }).IsChecked = true;
    }

    // ================================================================ vertical

    public sealed record VerticalItemUi(VerticalDestinationInfo Info, string Name)
    {
        public override string ToString() => Name;
    }

    bool _vHasKey, _vBorrarClave;
    VerticalDestinationInfo? _vShown;
    VerticalDestinationInfo VSelected => (VPlataforma.SelectedItem as VerticalItemUi)?.Info ?? VerticalDestinations.All[0];

    void InitVertical(bool focus)
    {
        var s = _vm.Settings;
        VPlataforma.ItemsSource = VerticalDestinations.All.Select(d => new VerticalItemUi(d, d.Id switch
        {
            VerticalDestinations.Custom => L.T("s.destino.personalizado"),
            VerticalDestinations.Record => L.T("s.destino.grabar"),
            _ => d.Name,
        })).ToList();
        SelectVerticalDestination(s.VerticalPlatform);
        VBitrate.Text = s.VerticalBitrateKbps.ToString();
        VerticalOn.IsChecked = s.VerticalEnabled;
        VerticalOn.IsEnabled = _vm.CanSwitchDestinations;
        VFormatoActual.Text = L.F("s.aj.v.formato", StudioViewModel.FormatName(s.OutputFormat));
        if (focus) Loaded += (_, _) => SeccionVertical.BringIntoView();
    }

    /// <summary>Escoge el destino del vertical (también lo usa el autotest para la captura).</summary>
    public void SelectVerticalDestination(string id) =>
        VPlataforma.SelectedItem = ((IEnumerable<VerticalItemUi>)VPlataforma.ItemsSource).FirstOrDefault(i => i.Info.Id == VerticalDestinations.Get(id).Id);

    public void ScrollToVertical() { SeccionVertical.BringIntoView(); UpdateLayout(); }

    void VPlataforma_Changed(object sender, SelectionChangedEventArgs e)
    {
        var d = VSelected;
        var before = _vShown;
        _vShown = d;
        bool corillo = d.Id == VerticalDestinations.Corillo;
        bool record = d.Id == VerticalDestinations.Record;
        VPanelServidor.Visibility = d.ServerEditable ? Visibility.Visible : Visibility.Collapsed;
        VPanelClave.Visibility = corillo || record ? Visibility.Collapsed : Visibility.Visible;
        if (d.ServerEditable) VServidor.Text = _vm.Settings.VerticalServers?.GetValueOrDefault(d.Id) ?? "";
        if (corillo)
        {
            // Automático: el mismo canal con «_v» y la misma clave.
            var probe = new AppSettings { Platform = Selected.Id, ServerUrl = _vm.Settings.ServerUrl, Channel = Canal.Text.Trim(), VerticalPlatform = d.Id };
            var (srv, ch) = VerticalDestinations.Resolve(probe);
            VServidorFijo.Text = L.F("s.aj.v.corillo", StreamTarget.Describe(srv, ch.Length > 0 ? ch : "<canal>_v"));
            VServidorFijo.Visibility = Visibility.Visible;
        }
        else if (record) VServidorFijo.Visibility = Visibility.Collapsed;
        else if (!d.ServerEditable)
        {
            VServidorFijo.Text = L.F("s.aj.servidor.fijo", d.Server);
            VServidorFijo.Visibility = Visibility.Visible;
        }
        else VServidorFijo.Visibility = Visibility.Collapsed;
        VNotaTexto.Text = d.Id switch
        {
            VerticalDestinations.TikTok => L.T("s.aj.v.nota.tiktok"),
            VerticalDestinations.YouTube => L.T("s.aj.v.nota.youtube"),
            VerticalDestinations.Instagram => L.T("s.aj.v.nota.instagram"),
            VerticalDestinations.Custom => L.T("s.aj.v.nota.custom"),
            VerticalDestinations.Record => L.T("s.aj.v.nota.grabar"),
            _ => L.T(Canal.Text.Trim().Length > 0 ? "s.aj.v.nota.corillo" : "s.aj.v.nota.corillo.falta"),
        };
        if (before == null || before.Id != d.Id)
        {
            _vHasKey = !corillo && !record && _vm.Settings.HasKey(VerticalDestinations.KeyId(d.Id));
            _vBorrarClave = false;
            if (before != null) VClave.Clear();
        }
        ActualizarVClaveUI();
    }

    void ActualizarVClaveUI()
    {
        bool escribiendo = VClave.Password.Length > 0;
        VMarcaClave.Visibility = _vHasKey && !escribiendo ? Visibility.Visible : Visibility.Collapsed;
        VBorrarClave.Visibility = _vHasKey && !escribiendo ? Visibility.Visible : Visibility.Collapsed;
        VEstadoClave.Text = _vBorrarClave ? L.T("s.aj.clave.seborra")
            : _vHasKey ? (escribiendo ? L.T("s.aj.clave.nueva") : L.T("s.aj.clave.guardada"))
            : escribiendo ? L.T("s.aj.clave.cifrada")
            : L.F("s.aj.clave.falta", VSelected.Id == VerticalDestinations.Custom ? L.T("s.destino.personalizado") : VSelected.Name);
    }

    void VClave_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (VClave.Password.Length > 0) _vBorrarClave = false;
        // Solo si el destino personalizado apunta a Corillo y se pegó «canal?secret=…»: se queda la clave sola.
        // Las claves de TikTok, YouTube, Instagram u otro servidor van tal cual aunque traigan «secret=» (Codex, PR #4).
        if (VSelected.ServerEditable && VServidor.Text.Contains("corillo.live", StringComparison.OrdinalIgnoreCase)
            && VClave.Password.Contains("secret=", StringComparison.OrdinalIgnoreCase))
        {
            VClave.Password = StreamTarget.SplitPasted(VClave.Password).Key;
            return;
        }
        ActualizarVClaveUI();
    }

    void VBorrarClave_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _vBorrarClave = true; _vHasKey = false; ActualizarVClaveUI();
    }

    void ShowError(string text)
    {
        Error.Text = text;
        Error.Visibility = Visibility.Visible;
    }

    // ================================================================ Stream Deck y botoneras (control local)

    /// <summary>Token que se ve (el guardado, o uno nuevo sin guardar). null = no hay ninguno y la opción está apagada.</summary>
    string? _controlToken;

    void InitRemoteControl()
    {
        var s = _vm.Settings;
        PluginPanel.Visibility = File.Exists(PluginFile) ? Visibility.Visible : Visibility.Collapsed; // un build local puede no traerlo
        if (!HasStreamDeckApp) PluginEstado.Text = L.T("s.aj.sd.instalar.falta");
        ControlRemoto.IsChecked = s.RemoteControl;
        ControlPuerto.Text = s.RemoteControlPort.ToString();
        string saved = SecretProtector.Unprotect(s.ProtectedRemoteToken);
        _controlToken = ControlAuth.IsUsableToken(saved) ? saved : null;
        ControlEstado.Text = _vm.RemoteControlStatus;
        MarcadorTecla.Text = s.MarkerHotkey;
        foreach (var (box, action, _) in ActionKeyBoxes()) box.Text = s.ActionHotkeys.TryGetValue(action, out var k) ? k : "";
        ShowRemoteControl();
    }

    void ShowRemoteControl()
    {
        bool on = ControlRemoto.IsChecked == true;
        // Al prenderlo por primera vez ya se ve el token que va a valer (se guarda con «Guardar»).
        if (on && _controlToken == null) _controlToken = ControlAuth.NewToken();
        ControlToken.Text = _controlToken ?? "";
        ControlDetalles.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    void ControlRemoto_Changed(object sender, RoutedEventArgs e) { if (IsLoaded || ControlDetalles != null) ShowRemoteControl(); }

    /// <summary>El plugin de Stream Deck que viene en el paquete (lo compila el CI; ver StreamerPro4.csproj).</summary>
    static string PluginFile => Path.Combine(AppContext.BaseDirectory, "complementos", "live.corillo.streamerpro.streamDeckPlugin");

    static bool HasStreamDeckApp => FileAssociation.HasProgram(".streamDeckPlugin");

    /// <summary>Lo abre como con doble clic: el programa de Elgato pregunta y lo instala. Deja listo el control y el token.</summary>
    void InstalarPlugin_Click(object sender, RoutedEventArgs e)
    {
        if (!HasStreamDeckApp)
        {
            AppLog.Info("Plugin de Stream Deck: esta PC no tiene el programa de Elgato; no se abre nada");
            PluginEstado.Text = L.T("s.aj.sd.instalar.falta");
            return;
        }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(PluginFile) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            AppLog.Warn($"Plugin de Stream Deck: no se pudo abrir ({ex.Message})");
            PluginEstado.Text = L.T("s.aj.sd.instalar.error");
            return;
        }
        AppLog.Info("Plugin de Stream Deck: abierto para instalar");
        ControlRemoto.IsChecked = true;
        ShowRemoteControl();
        PluginEstado.Text = L.T(CopyToken() ? "s.aj.sd.instalar.listo" : "s.aj.sd.instalar.sin.copiar");
    }

    void CopiarToken_Click(object sender, RoutedEventArgs e) => CopyToken();

    bool CopyToken()
    {
        if (string.IsNullOrEmpty(_controlToken)) return false;
        try { Clipboard.SetText(_controlToken); }
        catch (System.Runtime.InteropServices.COMException) { return false; } // el portapapeles lo tenía otro programa
        ControlEstado.Text = L.T("s.aj.sd.copiado");
        return true;
    }

    void RegenerarToken_Click(object sender, RoutedEventArgs e)
    {
        _controlToken = ControlAuth.NewToken();
        ControlToken.Text = _controlToken;
        ControlEstado.Text = L.T("s.aj.sd.nuevo");
        AppLog.Info("Control local: token regenerado en Ajustes (vale al guardar)");
    }

    (TextBox Box, string Action, string Label)[] ActionKeyBoxes() => new[]
    {
        (TeclaPausa, Hotkeys.Actions.Pause, "s.aj.ac.pausa"),
        (TeclaClips, Hotkeys.Actions.Clips, "s.aj.ac.clips"),
        (TeclaMic, Hotkeys.Actions.Mic, "s.aj.ac.mic"),
        (TeclaCaptura, Hotkeys.Actions.Screenshot, "s.aj.ac.captura"),
        (TeclaAnuncio, Hotkeys.Actions.Ad, "s.aj.ac.anuncio"),
    };

    /// <summary>Autotest: escribe la tecla de una acción como lo haría una persona.</summary>
    public void SetActionKeyForTest(string action, string text) => ActionKeyBoxes().First(b => b.Action == action).Box.Text = text;

    /// <summary>Autotest: prende o apaga la opción como lo haría una persona.</summary>
    public void SetRemoteControlForTest(bool on, int? port = null)
    {
        ControlRemoto.IsChecked = on;
        if (port is int p) ControlPuerto.Text = p.ToString();
    }

    /// <summary>Lleva la vista a «Stream Deck y botoneras» (autotest: captura).</summary>
    public void ScrollToRemoteControl() { SeccionBotoneras.BringIntoView(); UpdateLayout(); }
}
