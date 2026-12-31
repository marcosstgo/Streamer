using System.Collections.ObjectModel;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>Iconos (Segoe Fluent Icons / MDL2) por tipo de fuente.</summary>
public static class Glyphs
{
    public const string Monitor = "", Window = "", Game = "", Speaker = "", Mic = "",
        Media = "", Music = "\uE8D6", Camera = "\uE714", Crop = "\uE7A8", Background = "\uE790", Title = "\uE8D2", Chat = "\uE8BD", Info = "\uE946", Color = "", Image = "", Muted = "", Eye = "", EyeOff = "";

    public static string For(SourceConfig c) => AnimatedBackgrounds.Is(c) ? Background : Titles.Is(c) ? Title : ChatPanel.Is(c) ? Chat : InfoBar.Is(c) ? Info : For(c.Kind);

    public static string For(SourceKind k) => k switch
    {
        SourceKind.Monitor => Monitor,
        SourceKind.Window => Window,
        SourceKind.Game => Game,
        SourceKind.AudioOutput => Speaker,
        SourceKind.AudioInput => Mic,
        SourceKind.Media => Media,
        SourceKind.Color => Color,
        SourceKind.Image => Image,
        SourceKind.Music => Music,
        SourceKind.Camera => Camera,
        SourceKind.Crop => Crop,
        _ => Monitor,
    };
}

public sealed class SceneVM : ObservableObject
{
    public SceneConfig Config { get; }
    public ObsScene? Obs { get; set; }
    /// <summary>La misma escena en el lienzo vertical (solo existe con el formato «Horizontal + Vertical» o «Vertical»).</summary>
    public ObsScene? VObs { get; set; }
    public ObservableCollection<SourceVM> Sources { get; } = new();

    public SceneVM(SceneConfig config) { Config = config; }

    public string Name
    {
        get => Config.Name;
        set { if (Config.Name != value) { Config.Name = value; Raise(); } }
    }

    bool _isProgram;
    /// <summary>Es la escena que está saliendo (programa).</summary>
    public bool IsProgram { get => _isProgram; set => Set(ref _isProgram, value); }

    public string Summary => Sources.Count switch { 0 => L.T("s.escena.vacia"), 1 => L.T("s.escena.una"), var n => string.Format(L.T("s.escena.n"), n) };
    public void RefreshSummary() => Raise(nameof(Summary));
}

public sealed class SourceVM : ObservableObject
{
    public SourceConfig Config { get; }
    public ObsSource? Obs { get; set; }
    public ObsSceneItem? Item { get; set; }
    // En el vertical: un espejo de la fuente (la captura es una sola), su elemento de escena, su estilo y lo guardado.
    public ObsSource? VMirror { get; set; }
    public ObsSceneItem? VItem { get; set; }
    public ObsFilter? VStyle { get; set; }
    public VerticalItem? VConfig { get; set; }
    /// <summary>Lista de videos (una carpeta): el reproductor vive con la fuente, no con la tarjeta del mezclador.</summary>
    public MusicPlayer? Player { get; set; }
    readonly Action _changed;
    readonly StudioViewModel? _studio;

    public SourceVM(SourceConfig config, Action changed, StudioViewModel? studio = null) { Config = config; _changed = changed; _studio = studio; }

    public string Glyph => Glyphs.For(Config);
    public string KindText => L.T("s.tipo." + (AnimatedBackgrounds.Is(Config) ? "fondo" : Titles.Is(Config) ? "titulo" : ChatPanel.Is(Config) ? "chat" : InfoBar.Is(Config) ? "barra" : Config.Kind.ToString().ToLowerInvariant()));

    public string Name
    {
        get => Config.Name;
        set { if (Config.Name != value) { Config.Name = value; Raise(); _changed(); } }
    }

    OutputFormat Format => _studio?.Format ?? OutputFormat.Horizontal;

    /// <summary>El ojo: se ve en algún lienzo del formato de ahora.</summary>
    public bool Visible
    {
        get => Format switch
        {
            OutputFormat.Vertical => Config.Visible && (VConfig?.Visible ?? true),
            OutputFormat.Both => VConfig == null ? Config.Visible : InHorizontal || InVertical,
            _ => Config.Visible && (Config.HorizontalVisible || !CanHorizontal),
        };
        set
        {
            if (Visible == value) return;
            Config.Visible = value;
            // Prenderla con el ojo siempre la enseña: si no salía en ningún lienzo de este formato, sale en los que hay.
            if (value && !Visible)
            {
                if (Format.HasHorizontal()) Config.HorizontalVisible = true;
                if (Format.HasVertical() && VConfig != null) VConfig.Visible = true;
            }
            ShownChanged();
        }
    }

    /// <summary>Un recorte del juego (el mapa) solo sale en el vertical.</summary>
    public bool CanHorizontal => !GameCrop.Is(Config);

    public bool InHorizontal { get => Config.Visible && Config.HorizontalVisible && CanHorizontal; set => SetIn(horizontal: true, value); }
    public bool InVertical { get => Config.Visible && VConfig is { Visible: true }; set => SetIn(horizontal: false, value); }

    void SetIn(bool horizontal, bool show)
    {
        if ((horizontal ? InHorizontal : InVertical) == show || (horizontal ? !CanHorizontal : VConfig == null)) return;
        var (on, h, v) = SourceCanvases.Set(Config.Visible, Config.HorizontalVisible && CanHorizontal, VConfig?.Visible ?? false, horizontal, show);
        Config.Visible = on;
        if (CanHorizontal) Config.HorizontalVisible = h;
        if (VConfig != null) VConfig.Visible = v;
        ShownChanged();
    }

    void ShownChanged()
    {
        _studio?.ApplyShown(this);
        _studio?.KeepCapturesWarm();
        RaiseShown();
        _changed();
        _studio?.NotifyLayout();
    }

    public void RaiseShown() { Raise(nameof(Visible)); Raise(nameof(VisibleGlyph)); Raise(nameof(InHorizontal)); Raise(nameof(InVertical)); }

    /// <summary>Solo sale en el vertical pero suena: en el horizontal está puesta fuera del cuadro (ver ApplyShown).</summary>
    public bool Parked { get; set; }

    /// <summary>El último tamaño con imagen: al apagarse (cámara o juego fuera de su escena) la fuente mide 0×0 un momento.</summary>
    internal (int W, int H) KnownSize;

    public string VisibleGlyph => Visible ? Glyphs.Eye : Glyphs.EyeOff;

    string _detail = "";
    /// <summary>Tamaño real que da la captura (o «sin imagen»).</summary>
    public string Detail { get => _detail; private set => Set(ref _detail, value); }

    bool _noSignal;
    public bool NoSignal { get => _noSignal; private set => Set(ref _noSignal, value); }

    public void RefreshDetail()
    {
        if (Obs == null) { Detail = L.T("s.fuente.nocreada"); NoSignal = true; return; }
        int w = Obs.BaseWidth, h = Obs.BaseHeight; // sin el margen de la sombra del estilo
        string label = Config.Settings.TryGetValue("label", out var l) ? l : "";
        if (w > 0 && h > 0)
        {
            NoSignal = false;
            // La resolución va primero: si el texto no cabe, se corta el nombre y no los números.
            Detail = string.IsNullOrEmpty(label) ? $"{KindText}  ·  {w}×{h}" : $"{w}×{h}  ·  {label}";
        }
        else
        {
            NoSignal = Config.Visible;
            Detail = string.IsNullOrEmpty(label) ? $"{KindText}  ·  {L.T("s.fuente.sinimagen")}" : $"{label}  ·  {L.T("s.fuente.sinimagen")}";
        }
    }
}

/// <summary>Un canal del mezclador: volumen, silencio y el medidor animado.</summary>
public sealed class AudioChannelVM : ObservableObject
{
    public SourceConfig Config { get; }
    public ObsSource? Obs { get; set; }
    public ObsVolMeter? Meter { get; set; }
    /// <summary>Solo en las fuentes «Música»: la lista y los botones anterior / pausa / siguiente.</summary>
    public MusicPlayer? Music { get; set; }
    public bool IsMusic => Config.Kind == SourceKind.Music;
    /// <summary>Música o lista de videos: lleva anterior / pausa / siguiente y «Empezar al salir en vivo».</summary>
    public bool HasPlayer => Music != null;
    /// <summary>Texto de «Empezar … al salir en vivo» (música: «a tocar»; videos: «la lista»).</summary>
    public string PlayOnLiveText => L.T(IsMusic ? "s.musica.envivo" : "s.video.envivo");
    /// <summary>Micrófono: lleva el interruptor del filtro de ruido.</summary>
    public bool IsMic => Config.Kind == SourceKind.AudioInput;
    /// <summary>Lo llama el estudio para prender o apagar el filtro en libobs.</summary>
    public Action<AudioChannelVM>? NoiseChanged { get; set; }

    /// <summary>Efectos VST3 del canal, en orden.</summary>
    public System.Collections.ObjectModel.ObservableCollection<VstVM> Effects { get; set; } = new();

    /// <summary>Filtro de ruido RNNoise (se prende y se apaga en vivo).</summary>
    public bool NoiseSuppression
    {
        get => Config.NoiseSuppression;
        set
        {
            if (Config.NoiseSuppression == value) return;
            Config.NoiseSuppression = value;
            NoiseChanged?.Invoke(this);
            Raise();
            _changed();
        }
    }
    /// <summary>
    /// El aparato, debajo del nombre («SteelSeries Sonar - Stream»); "" si el nombre ya lo dice. Con el predeterminado de
    /// Windows, el que OBS abrió de verdad.
    /// </summary>
    public string DeviceLine
    {
        get
        {
            if (Config.Kind is not (SourceKind.AudioOutput or SourceKind.AudioInput)) return "";
            string fixedOne = AudioNames.Short(Config.Settings.GetValueOrDefault("label"), Config.Settings.GetValueOrDefault("device_id"));
            string d = fixedOne.Length > 0 ? fixedOne : AudioNames.Short(_openedDevice);
            return Config.Name.Contains(d, StringComparison.OrdinalIgnoreCase) ? "" : d;
        }
    }
    bool FollowsWindows => Config.Settings.GetValueOrDefault("device_id") is null or "" or "default";

    string? _openedDevice;
    /// <summary>El nombre completo del aparato que OBS abrió (lo dice su registro).</summary>
    public string? OpenedDevice
    {
        get => _openedDevice;
        set
        {
            if (!Set(ref _openedDevice, value)) return;
            Raise(nameof(DeviceLine)); Raise(nameof(HasDeviceLine)); Raise(nameof(DeviceText));
        }
    }
    public bool HasDeviceLine => DeviceLine.Length > 0;
    /// <summary>Audio global (escritorio/micrófono) o de una fuente de la escena (video).</summary>
    public bool IsGlobal { get; }

    /// <summary>Video de una escena: lleva «Leer con la tarjeta».</summary>
    public bool IsSceneVideo => !IsGlobal && Config.Kind == SourceKind.Media;
    /// <summary>Lo llama el estudio para cambiar hw_decode en libobs (la fuente vuelve a abrir el archivo).</summary>
    public Action<AudioChannelVM>? HwDecodeChanged { get; set; }

    /// <summary>«Usar la tarjeta para leer el video» (hw_decode de la fuente de FFmpeg). Falta = no (como antes).</summary>
    public bool HwDecode
    {
        get => Config.Settings.TryGetValue("hw_decode", out var v) && v == "true";
        set
        {
            if (HwDecode == value) return;
            Config.Settings["hw_decode"] = value ? "true" : "false";
            Config.Settings[VideoKeys.HwManual] = "true"; // escogido a mano: una lista de videos ya no lo decide sola
            HwDecodeChanged?.Invoke(this);
            Raise();
            _changed();
        }
    }

    /// <summary>«Empezar a tocar al salir en vivo» (solo Música). Falta = no: la música nunca toca sola.</summary>
    public bool PlayOnLive
    {
        get => Config.Settings.TryGetValue(MusicKeys.PlayOnLive, out var v) && v == "true";
        set
        {
            if (PlayOnLive == value) return;
            Config.Settings[MusicKeys.PlayOnLive] = value ? "true" : "false";
            AppLog.Info($"{(IsMusic ? "Música" : "Video")} «{Name}»: empezar al salir en vivo {(value ? "sí" : "no")}");
            Raise();
            _changed();
        }
    }

    /// <summary>Lo llama el estudio para prender o apagar «Escuchar» en libobs.</summary>
    public Action<AudioChannelVM>? MonitorChanged { get; set; }

    /// <summary>
    /// «Escuchar» 🎧: se oye en tus audífonos (monitoreo de OBS «escuchar y transmitir»); lo que sale al stream no cambia.
    /// Falta = apagado (nunca se prende solo, para que no haga eco). Se guarda en la fuente (<c>Monitor</c>).
    /// </summary>
    public bool Monitor
    {
        get => Config.Monitor;
        set
        {
            if (Config.Monitor == value) return;
            Config.Monitor = value;
            if (value) ShowMonitorHint = false;
            MonitorChanged?.Invoke(this);
            Raise(); Raise(nameof(MonitorWarning)); Raise(nameof(HasMonitorWarning));
            _changed();
        }
    }

    bool _monitorHint;
    /// <summary>Consejo de una sola vez en videos y música: «¿Quieres escucharlo? Toca 🎧» (no lo prende).</summary>
    public bool ShowMonitorHint { get => _monitorHint; set => Set(ref _monitorHint, value); }

    /// <summary>Audio del escritorio con «Escuchar» prendido: puede hacer eco (se permite igual).</summary>
    public bool HasMonitorWarning => Config.Monitor && AudioMonitoring.EchoRisk(Config.Kind);
    public string? MonitorWarning => HasMonitorWarning ? L.T("s.mezcla.escuchar.eco") : null;

    /// <summary>Lo llama el estudio para poner el retraso en libobs (sync_offset).</summary>
    public Action<AudioChannelVM>? DelayChanged { get; set; }

    /// <summary>
    /// Retraso del audio en milisegundos (−2000..2000; positivo = el audio sale más tarde, para cuadrarlo con una
    /// cámara o capturadora que llega atrasada). 0 = como siempre, no se guarda nada.
    /// </summary>
    public int DelayMs
    {
        get => CameraKeys.AudioDelay(Config);
        set
        {
            value = Math.Clamp(value, -2000, 2000);
            if (DelayMs == value) return;
            if (value == 0) Config.Settings.Remove(CameraKeys.AudioDelayMs);
            else Config.Settings[CameraKeys.AudioDelayMs] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            DelayChanged?.Invoke(this);
            Raise(); Raise(nameof(DelayText)); Raise(nameof(HasDelay));
            _changed();
        }
    }

    public string DelayText => DelayMs == 0 ? "0 ms" : $"{DelayMs:+0;−0} ms";
    public bool HasDelay => DelayMs != 0;

    bool _delayOpen;
    /// <summary>La fila del retraso se ve si se abrió con el reloj o si ya tiene un retraso puesto.</summary>
    public bool DelayOpen { get => _delayOpen || HasDelay; set { _delayOpen = value; Raise(); } }

    /// <summary>Música no lleva retraso (no hay imagen con la que cuadrarla).</summary>
    public bool CanDelay => !IsMusic;

    /// <summary>Avisa a la interfaz que hw_decode cambió desde el estudio (detección automática).</summary>
    public void RaiseHwDecode() => Raise(nameof(HwDecode));
    readonly Action _changed;

    public AudioChannelVM(SourceConfig config, bool isGlobal, Action changed)
    {
        Config = config; IsGlobal = isGlobal; _changed = changed;
        _fader = Math.Cbrt(Math.Clamp(config.Volume, 0, 1));
    }

    public string Name => Config.Name;
    /// <summary>Nombre completo del dispositivo (p. ej. «SteelSeries Sonar - Microphone»), para distinguir los virtuales.</summary>
    public string DeviceText =>
        FollowsWindows && !string.IsNullOrEmpty(_openedDevice) ? $"{Config.Name} — {L.F("s.mezcla.deWindows", _openedDevice)}"
        : Config.Settings.TryGetValue("label", out var l) && l != "" && l != Config.Name ? $"{Config.Name} — {l}" : Config.Name;

    /// <summary>Por si algún control muestra el objeto directo: que salga el nombre, no la clase.</summary>
    public override string ToString() => DeviceText;
    public string Glyph => Config.Muted ? Glyphs.Muted : Glyphs.For(Config);
    public string KindText => L.T("s.tipo." + Config.Kind.ToString().ToLowerInvariant());

    double _fader;
    /// <summary>Posición del deslizador 0..1. Volumen = posición³ (curva parecida a la del oído, como el fader de OBS).</summary>
    public double Fader
    {
        get => _fader;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (!Set(ref _fader, value)) return;
            double mul = value * value * value;
            Config.Volume = mul;
            if (Obs != null) Obs.Volume = (float)mul;
            Raise(nameof(DbText));
            _changed();
            AppLog.InfoDebounced("volumen-" + Config.Id, $"Volumen de «{Name}»: {DbText}");
        }
    }

    public string DbText
    {
        get
        {
            double mul = _fader * _fader * _fader;
            return mul <= 0.000001 ? "−∞ dB" : $"{20 * Math.Log10(mul):0.0} dB".Replace('-', '−');
        }
    }

    public bool Muted
    {
        get => Config.Muted;
        set
        {
            if (Config.Muted == value) return;
            Config.Muted = value;
            if (Obs != null) Obs.Muted = value;
            Raise(); Raise(nameof(Glyph));
            _changed();
        }
    }

    // Lo que se dibuja (dB), con caída suave y pico retenido.
    double _l = -60, _r = -60, _pl = -60, _pr = -60, _holdL, _holdR;
    public double LeftDb { get => _l; private set => Set(ref _l, value); }
    public double RightDb { get => _r; private set => Set(ref _r, value); }
    public double LeftPeakDb { get => _pl; private set => Set(ref _pl, value); }
    public double RightPeakDb { get => _pr; private set => Set(ref _pr, value); }

    /// <summary>Se llama en cada cuadro de la interfaz con el tiempo transcurrido.</summary>
    public void Tick(double dt)
    {
        double inL = Meter?.PeakLeft ?? -100, inR = Meter?.PeakRight ?? -100;
        const double fall = 26; // dB por segundo
        LeftDb = Math.Max(Math.Max(inL, -60), LeftDb - fall * dt);
        RightDb = Math.Max(Math.Max(inR, -60), RightDb - fall * dt);
        (LeftPeakDb, _holdL) = Hold(LeftPeakDb, _holdL, inL, dt);
        (RightPeakDb, _holdR) = Hold(RightPeakDb, _holdR, inR, dt);
    }

    static (double peak, double hold) Hold(double peak, double hold, double input, double dt)
    {
        if (input >= peak) return (Math.Max(input, -60), 1.2);
        hold -= dt;
        if (hold > 0) return (peak, hold);
        return (Math.Max(-60, peak - 20 * dt), 0);
    }
}

/// <summary>Un canal en «Qué baja cuando hablas»: el interruptor guarda Duck en la fuente y pone o quita el compresor.</summary>
public sealed class DuckTargetVM : ObservableObject
{
    public SourceConfig Config { get; }
    readonly Action<DuckTargetVM> _changed;

    public DuckTargetVM(SourceConfig config, Action<DuckTargetVM> changed) { Config = config; _changed = changed; }

    public string Glyph => Glyphs.For(Config);

    string _label = "";
    /// <summary>Nombre del canal; los videos llevan además la escena («Intro · Principal»).</summary>
    public string Label { get => _label; set => Set(ref _label, value); }

    public bool Duck
    {
        get => Config.Duck;
        set
        {
            if (Config.Duck == value) return;
            Config.Duck = value;
            Raise();
            _changed(this);
        }
    }

    public override string ToString() => Label;
}
