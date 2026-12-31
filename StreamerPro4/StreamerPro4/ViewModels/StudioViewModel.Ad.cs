using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// El anuncio en pantalla: una capa por encima de la escena en cada lienzo (sale en vivo, en la grabación y en los clips),
/// con el botón, una tecla, el Stream Deck o solo, cada tantos minutos mientras se transmite. Fuera de esos segundos no
/// existe: ni imágenes, ni canales, ni costo.
/// </summary>
public partial class StudioViewModel
{
    readonly List<ObsOverlay> _ads = new();
    OverlayClock? _adClock;
    ObsSource? _adSound;
    System.Windows.Threading.DispatcherTimer? _adTimer;
    double _adSeconds;
    /// <summary>Cuándo sale el próximo solo (segundos de _clock); 0 = no hay cuenta.</summary>
    double _adNext;

    /// <summary>El último guardado que salió: de ahí siguen los turnos.</summary>
    string? _adLast;

    public bool AdShowing => _adClock != null;
    /// <summary>Cuál de los guardados está en pantalla (null si ninguno o si es una prueba).</summary>
    public string? AdShowingId { get; private set; }
    public string AdButtonText => L.T(AdShowing ? "s.anuncio.boton.quitar" : "s.anuncio.boton");

    /// <summary>Saca uno de los guardados (sin <paramref name="id"/>, al que le toca). null si salió, o el motivo.</summary>
    public string? ShowSavedAd(string? id = null, string? style = null)
    {
        var ad = id == null ? Settings.Ads.Next(_adLast) : Settings.Ads.Find(id);
        if (ad == null) return L.T("s.anuncio.falta.ninguno");
        if (ShowAd(ad, style) is { } why) return why;
        _adLast = AdShowingId = ad.Id;
        return null;
    }

    /// <summary>
    /// Pone ese anuncio en pantalla una vez (se va solo). <paramref name="style"/> null = el suyo. Devuelve null si salió o el
    /// motivo en español.
    /// </summary>
    public string? ShowAd(AdSettings ad, string? style = null)
    {
        if (Engine == null || EngineState != EngineState.Ready) return L.T("s.estado.arrancando");
        style = string.IsNullOrEmpty(style) ? ad.Style : AdStyles.Normalize(style);
        if (!ad.CanShow(style)) return L.T(style == AdStyles.Qr ? "s.anuncio.falta.enlace" : "s.anuncio.falta.texto");
        ClearAd();
        try
        {
            var clock = new OverlayClock();
            bool logoFailed = false;
            void Put(ObsCanvas? canvas, int w, int h)
            {
                var art = AdArt.Build(ad, style, w, h);
                logoFailed |= art.LogoFailed;
                var (images, frame) = art.ToOverlay();
                if (ObsOverlay.Show(Engine, canvas, w, h, images, frame, clock) is { } o) _ads.Add(o);
            }
            if (Format.HasHorizontal()) Put(null, ObsEngine.Canvas.W, ObsEngine.Canvas.H);
            if (_vCanvas is { } vc) Put(vc, vc.Width, vc.Height);
            if (_ads.Count == 0) { RaiseAd(); return L.T("s.anuncio.nosale"); } // si había otro, ya se quitó
            if (logoFailed) AddActivity(L.T("s.anuncio.sinlogo"), "warn");
            _adClock = clock;
            _adSeconds = ad.Seconds;
            if (ad.Sound) PlayAdSound();
            _adTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(150), System.Windows.Threading.DispatcherPriority.Normal, (_, _) => WatchAd(), System.Windows.Threading.Dispatcher.CurrentDispatcher);
            _adStarted = _clock.Elapsed.TotalSeconds;
            _adTimer.Start();
            AppLog.Info($"Anuncio en pantalla: {style}, {ad.Seconds} s, {_ads.Count} lienzo(s)");
        }
        catch (Exception ex)
        {
            AppLog.Error("anuncio en pantalla", ex);
            ClearAd();
            RaiseAd();
            return L.T("s.anuncio.nosale");
        }
        RaiseAd();
        return null;
    }

    double _adStarted;

    void PlayAdSound()
    {
        try
        {
            _adSound = ObsSource.Create(Engine!, "ffmpeg_source", "sonido del anuncio", new ObsSettings
            {
                ["is_local_file"] = true, ["local_file"] = AdArt.EnsureSound(Store.Directory).Replace('\\', '/'),
                ["looping"] = false, ["restart_on_activate"] = false, ["close_when_inactive"] = false,
            }, isPrivate: true);
            Engine!.SetOutputSource(ObsOverlay.SoundChannel, _adSound);
        }
        catch (Exception ex) { AppLog.Error("sonido del anuncio", ex); } // el anuncio sale igual, sin sonido
    }

    /// <summary>Lo despide ya, con su salida (o de una vez si apenas entraba). Nada si no hay.</summary>
    public void HideAd()
    {
        if (_adClock is not { } c) return;
        double left = _adSeconds - 0.75 - c.Elapsed;
        if (c.Elapsed < 1.6) { ClearAd(); RaiseAd(); }
        else if (left > 0) c.Skip(left);
    }

    /// <summary>El botón, la tecla y el Stream Deck: sale o, si está en pantalla, se va. Pidiendo otro distinto, cambia a ese.</summary>
    public string? ToggleAd(string? id = null, string? style = null)
    {
        if (!AdShowing || (id != null && id != AdShowingId)) return ShowSavedAd(id, style);
        HideAd();
        return null;
    }

    void WatchAd()
    {
        if (_adClock is not { } c) { _adTimer?.Stop(); return; }
        // El segundo reloj es por si el lienzo no dibuja (tarjeta ocupada, video detenido): nunca se queda puesto.
        if (c.Elapsed < _adSeconds && _clock.Elapsed.TotalSeconds - _adStarted < _adSeconds + 5) return;
        ClearAd();
        RaiseAd();
    }

    /// <summary>Lo quita de una vez (se cambia el lienzo, se cierra la app). No hace nada si no hay.</summary>
    void ClearAd()
    {
        _adTimer?.Stop();
        _adClock = null;
        AdShowingId = null;
        foreach (var o in _ads) o.Dispose();
        _ads.Clear();
        if (_adSound != null)
        {
            Engine?.SetOutputSource(ObsOverlay.SoundChannel, null);
            _adSound.Dispose();
            _adSound = null;
        }
    }

    void RaiseAd() { Raise(nameof(AdShowing)); Raise(nameof(AdButtonText)); }

    /// <summary>Cada segundo: en vivo y con «sale solo», cuenta desde que se salió en vivo (o desde el último).</summary>
    void TickAd(double now)
    {
        if (!Settings.Ads.Auto || LiveState is not (LiveState.Live or LiveState.Reconnecting)) { _adNext = 0; return; }
        double every = Settings.Ads.EveryMinutes * 60.0 * AdMinuteForTest;
        if (_adNext <= 0 || _adNext > now + every) { _adNext = now + every; return; }
        if (now < _adNext) return;
        _adNext = now + every;
        if (AdShowing || LiveState != LiveState.Live) return;
        if (Settings.Ads.Next(_adLast) != null && ShowSavedAd() is { } why) AddActivity(why, "warn");
    }

    /// <summary>Solo para el autotest: cuánto dura un minuto.</summary>
    public double AdMinuteForTest { get; set; } = 1;

    public void SaveAds(AdBook ads)
    {
        // Cambiar un texto a mitad de directo no vuelve a empezar la cuenta; cambiar cada cuánto, sí.
        if (ads.EveryMinutes != Settings.Ads.EveryMinutes || ads.Auto != Settings.Ads.Auto) _adNext = 0;
        Settings.Ads = ads.Normalize();
        SaveAppSettings();
        RaiseAd();
    }
}
