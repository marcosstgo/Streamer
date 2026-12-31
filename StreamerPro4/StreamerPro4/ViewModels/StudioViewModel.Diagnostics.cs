using StreamerPro4.Core;
using StreamerPro4.Core.Diagnostics;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Diagnóstico de la sesión: eventos importantes con contexto en sp4.log y en el resumen del informe, y picos de
/// cuadros perdidos/con retraso/saltados medidos con el reloj de 1 s que ya existe. Nada de esto sale de la PC si la
/// persona no manda un informe.
/// </summary>
public sealed partial class StudioViewModel
{
    bool _reportSuggested;
    /// <summary>Hubo un error: se ofrece «Enviar informe» (discreto, en Actividad; nunca una ventana encima del juego).</summary>
    public bool ReportSuggested { get => _reportSuggested; set => Set(ref _reportSuggested, value); }

    readonly SpikeWatch _spikes = new();
    uint _lastLagged, _lastRendered, _lastSkipped, _lastEncoded;
    int _lastDropped, _lastFrames;

    /// <summary>Versión, codificador, lienzo, bitrate, formato y destino (sin la clave), para cada evento grave.</summary>
    public string ContextLine()
    {
        try
        {
            string enc = _stream?.EncoderId is { Length: > 0 } id ? $"{Settings.Encoder}→{id}" : Settings.Encoder;
            return $"SP4 {Updater.CurrentVersion} · {enc} · {Settings.Width}x{Settings.Height}@{Settings.Fps} · {Settings.BitrateKbps} kbps · {Settings.Format} · {LiveState} · destino {DestinationText}";
        }
        catch { return $"SP4 {Updater.CurrentVersion}"; }
    }

    /// <summary>Desde Actividad: los errores y avisos quedan como eventos (y los errores, con contexto en el registro).</summary>
    void NoteActivity(string text, string kind)
    {
        switch (kind)
        {
            case "error":
                string ctx = ContextLine();
                ReportService.Session.Add("error", $"{text} [{ctx}]");
                AppLog.Warn($"Contexto del error: {ctx}");
                ReportSuggested = true;
                break;
            case "warn":
                ReportService.Session.Add("aviso", text);
                break;
            case "live":
                ReportService.Session.Add("en-vivo", text);
                break;
        }
    }

    /// <summary>
    /// El codificador de la tarjeta no abrió o falló en vivo y esa salida siguió con x264: queda en el informe con el
    /// detalle técnico (qué se pidió, por qué) y el contexto, aparte del aviso que ve la persona en Actividad.
    /// </summary>
    void NoteEncoderFallback(string detail, bool live)
    {
        ReportService.Session.Add("codificador", $"{detail} [{ContextLine()}]");
        if (live) { ReportService.Session.Reconnecting(); ReportSuggested = true; }
    }

    /// <summary>Lo que salió mal al arrancar y no para la app: ajustes dañados, módulos de OBS que faltan.</summary>
    /// <summary>El motor no abrió por Visual C++: con este aviso (y solo con este) sale el botón de la descarga oficial.</summary>
    public string? VcRuntimeNotice { get; private set; }

    void CheckStartupHealth()
    {
        lock (Store.Damaged)
            foreach (var d in Store.Damaged)
            {
                AppLog.Error($"Archivo dañado, se usó lo de fábrica (copia en .danado): {d}");
                AddActivity(L.F("s.informe.danado", d), "error");
            }
        lock (Store.Recovered)
            foreach (var d in Store.Recovered)
            {
                AppLog.Warn($"Archivo dañado, se usó su versión anterior (copia del dañado en .danado): {d}");
                AddActivity(L.F("s.informe.recuperado", d), "warn");
            }
        lock (Store.Skipped)
            if (Store.Skipped.Count > 0)
            {
                string what = string.Join(", ", Store.Skipped);
                AppLog.Warn($"Esta versión no entendió esto y lo saltó (copia completa en .danado-fecha): {what}");
                AddActivity(L.F("s.informe.saltado", what), "warn");
                Banner ??= L.F("s.informe.saltado", what); // si el motor no abrió, ese aviso va primero
            }
        if (Engine is not { IsStarted: true }) return; // si no arrancó, ese es el error: los módulos ni se intentaron
        var missing = EssentialModules.Where(m => !Engine.LoadedModules.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count > 0)
        {
            AppLog.Error($"Faltan módulos de OBS: {string.Join(", ", missing)} (cargados: {string.Join(", ", Engine.LoadedModules)})");
            AddActivity(L.F("s.informe.modulos", string.Join(", ", missing)), "error");
        }
    }

    /// <summary>Sin estos no hay video, audio, codificador o salida.</summary>
    static readonly string[] EssentialModules = { "obs-ffmpeg", "obs-x264", "obs-outputs", "win-capture", "win-wasapi" };

    /// <summary>Cada segundo, en vivo o grabando: suma perdidos (red), con retraso (render) y saltados (codificación).</summary>
    void WatchSpikes(RenderStats render, double now, (int Dropped, int Frames)? stream)
    {
        bool active = IsLive || _recH != null || _recV != null;
        uint lagged = render.LaggedFrames, rendered = render.TotalRendered, skipped = render.SkippedFrames, encoded = render.TotalEncoded;
        if (active)
        {
            Check(_spikes.Add(SpikeWatch.Lagged, Delta(lagged, _lastLagged), Delta(rendered, _lastRendered), now));
            Check(_spikes.Add(SpikeWatch.Skipped, Delta(skipped, _lastSkipped), Delta(encoded, _lastEncoded), now));
            if (stream is { } s)
            {
                Check(_spikes.Add(SpikeWatch.Dropped, Math.Max(0, s.Dropped - _lastDropped), Math.Max(0, s.Frames - _lastFrames), now));
                _lastDropped = s.Dropped; _lastFrames = s.Frames;
            }
        }
        else { _spikes.Reset(); _lastDropped = 0; _lastFrames = 0; }
        _lastLagged = lagged; _lastRendered = rendered; _lastSkipped = skipped; _lastEncoded = encoded;
    }

    static long Delta(uint now, uint before) => now >= before ? now - before : 0;

    void Check(SpikeWatch.Result? r)
    {
        if (r is not { } p) return;
        ReportService.Session.Spike(p.What, (int)Math.Min(int.MaxValue, p.Bad));
        if (!p.Alert) return;
        double pct = 100.0 * p.Bad / Math.Max(1, p.Total);
        string what = p.What switch
        {
            SpikeWatch.Dropped => "perdidos por la red",
            SpikeWatch.Lagged => "con retraso al dibujar (render)",
            _ => "saltados al codificar",
        };
        string text = $"Pico: {p.Bad} cuadros {what} en 10 s ({pct:0.0} %)";
        ReportService.Session.Add("pico", text);
        AppLog.Warn($"{text} [{ContextLine()}]");
    }
}
