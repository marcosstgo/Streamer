using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// Color de una fuente: un LUT (.cube o .png, filtro «clut_filter» de OBS) con su intensidad y unos ajustes rápidos
/// (exposición, contraste, temperatura, saturación con «color_filter_v2»). Sin nada escogido no hay filtro (cero gasto).
/// Orden en libobs: LUT → ajustes → estilo (forma, sombra, borde), así la sombra y el borde no se tiñen.
/// </summary>
public sealed partial class StudioViewModel
{
    readonly Dictionary<string, ObsFilter> _lut = new();
    readonly Dictionary<string, ObsFilter> _adjust = new();
    bool _colorBypass;

    /// <summary>Carpeta de los LUT incluidos (junto al .exe).</summary>
    public static string LutDir => Path.Combine(AppContext.BaseDirectory, "luts");

    public static string? LutPath(string? id) => BuiltInLuts.PathFor(id, LutDir);

    /// <summary>Se avisa cuando cambia el color de una fuente (para el panel).</summary>
    public event Action<SourceVM>? ColorChanged;

    public bool HasColorFilters(string id) => _lut.ContainsKey(id) || _adjust.ContainsKey(id);
    public bool HasLutFilter(string id) => _lut.ContainsKey(id);
    public bool HasAdjustFilter(string id) => _adjust.ContainsKey(id);
    /// <summary>Cuántos filtros de color hay puestos en total (para el autotest: apagado = 0).</summary>
    public int ColorFilterCount => _lut.Count + _adjust.Count;

    /// <summary>Pone, cambia o quita los filtros de color de la fuente según lo guardado.</summary>
    void ApplyColor(SourceVM s)
    {
        if (Engine == null || s.Obs == null || !IsVisual(s.Config)) return;
        string id = s.Config.Id;
        var c = s.Config.Color;
        string? path = c?.HasLut == true ? LutPath(c.Lut) : null;
        if (path != null && !File.Exists(path))
        {
            AppLog.Warn($"Color de «{s.Config.Name}»: no está el LUT {path}");
            AddActivity(L.F("s.color.act.nolut", s.Config.Name), "warn");
            path = null;
        }
        bool wantLut = path != null, wantAdj = c?.HasAdjustments == true;
        bool haveLut = _lut.TryGetValue(id, out var lut) && lut.IsAlive, haveAdj = _adjust.TryGetValue(id, out var adj) && adj.IsAlive;

        if (wantLut != haveLut || wantAdj != haveAdj)
        {
            // Cambió qué filtros hay: se quitan y se ponen en orden (agregar = queda al final de la cadena), y el estilo
            // se vuelve a poner después (ApplyLayout) para que quede último.
            bool hadStyle = _style.ContainsKey(id);
            RemoveColor(id);
            if (hadStyle) RemoveStyle(id);
            if (wantLut)
            {
                var f = ObsFilter.Add(Engine, s.Obs, FilterTypes.Lut, "sp4-lut", LutSettings(path!, c!.Amount), enabled: !_colorBypass);
                if (f != null) _lut[id] = f;
                else AppLog.Warn($"No se pudo poner el LUT en «{s.Config.Name}» (falta obs-filters)");
            }
            if (wantAdj)
            {
                var f = ObsFilter.Add(Engine, s.Obs, FilterTypes.ColorCorrection, "sp4-ajustes", AdjustSettings(c!), enabled: !_colorBypass);
                if (f != null) _adjust[id] = f;
                else AppLog.Warn($"No se pudieron poner los ajustes de color en «{s.Config.Name}»");
            }
            if (hadStyle || s.Config.Style?.IsActive == true) ApplyLayout(s);
        }
        else
        {
            if (wantLut) lut!.Update(LutSettings(path!, c!.Amount));
            if (wantAdj) adj!.Update(AdjustSettings(c!));
        }
        ColorChanged?.Invoke(s);
    }

    static ObsSettings LutSettings(string path, double amount) => new()
    {
        ["image_path"] = path,
        ["clut_amount"] = Math.Clamp(amount, 0, 1),
        ["passthrough_alpha"] = true,
    };

    static ObsSettings AdjustSettings(SourceColor c)
    {
        var v = c.FilterValues();
        return new ObsSettings
        {
            ["gamma"] = v.Gamma,
            ["contrast"] = v.Contrast,
            ["brightness"] = 0.0,
            ["saturation"] = v.Saturation,
            ["hue_shift"] = 0.0,
            ["opacity"] = 1.0,
            ["color_multiply"] = v.ColorMultiply,
            ["color_add"] = 0L,
        };
    }

    void RemoveColor(string id)
    {
        if (_lut.Remove(id, out var a)) a.Remove();
        if (_adjust.Remove(id, out var b)) b.Remove();
    }

    void ReleaseColors()
    {
        foreach (var f in _lut.Values.Concat(_adjust.Values)) f.Dispose();
        _lut.Clear();
        _adjust.Clear();
    }

    // ================================================================ lo que hace la interfaz

    /// <summary>
    /// Cambia el color de la fuente. <paramref name="final"/> = guardar y anotar (los deslizadores guardan al soltar).
    /// Todo neutro = sin filtros.
    /// </summary>
    public void SetColor(SourceVM s, SourceColor? color, bool final = true)
    {
        var c = color?.Clone().Normalize().OrNull();
        s.Config.Color = c;
        ApplyColor(s);
        if (!final) return;
        Save();
        if (c?.HasLut == true)
        {
            Settings.LastLut = c.Lut;
            SaveAppSettings();
        }
        AppLog.InfoDebounced("color-" + s.Config.Id, c == null
            ? $"Color de «{s.Config.Name}»: sin LUT ni ajustes (sin filtros)"
            : $"Color de «{s.Config.Name}»: LUT {(c.HasLut ? BuiltInLuts.DisplayName(c.Lut) : "no")} al {c.Amount:P0}, ajustes exp {c.Exposure:0.00} con {c.Contrast:0.00} temp {c.Temperature:0.00} sat {c.Saturation:0.00}");
    }

    /// <summary>Un clic en la galería: pone ese LUT (conserva la intensidad y los ajustes).</summary>
    public void ApplyLut(SourceVM s, string lutId)
    {
        var c = s.Config.Color?.Clone() ?? new SourceColor();
        c.Lut = lutId;
        SetColor(s, c);
        AddActivity(L.F("s.color.act.lut", BuiltInLuts.DisplayName(lutId, L.Language == "en"), s.Config.Name), "info");
    }

    /// <summary>«Quitar»: fuera el LUT (y su filtro). Los ajustes rápidos se quedan si hay.</summary>
    public void RemoveLut(SourceVM s)
    {
        var c = s.Config.Color?.Clone();
        if (c == null) return;
        c.Lut = null;
        c.Amount = 1;
        SetColor(s, c);
    }

    /// <summary>«Antes / Después»: apaga por un momento los filtros de color de todas las fuentes (no se guarda).</summary>
    public bool ColorBypass
    {
        get => _colorBypass;
        set
        {
            if (_colorBypass == value) return;
            _colorBypass = value;
            foreach (var f in _lut.Values.Concat(_adjust.Values)) if (f.IsAlive) f.Enabled = !value;
            Raise();
            AppLog.Info($"Color: {(value ? "antes (sin filtros de color)" : "después (con color)")}");
        }
    }

    /// <summary>
    /// Una foto chiquita de la fuente tal como entra (sin color ni estilo), para las miniaturas de la galería. null si
    /// todavía no da imagen.
    /// </summary>
    public (int W, int H, byte[] Rgba)? GrabSourceThumbnail(SourceVM s, int width)
    {
        if (Engine == null || s.Obs == null) return null;
        var off = new List<ObsFilter>();
        if (_lut.TryGetValue(s.Config.Id, out var a)) off.Add(a);
        if (_adjust.TryGetValue(s.Config.Id, out var b)) off.Add(b);
        if (_style.TryGetValue(s.Config.Id, out var st)) off.Add(st);
        var g = Engine.GrabSource(s.Obs, width, off);
        if (g is { } f && !IsBlack(f.Rgba)) { LastThumbnailPath = "fuente"; return g; }
        // Plan B: sin filtros de color, lo que sale en el lienzo es la fuente tal cual: se recorta de ahí.
        if (!HasColorFilters(s.Config.Id) && s.InHorizontal && s.Item != null && Engine.GrabCanvas() is { } c)
        {
            var v = VisibleRect(s);
            var crop = Downscale(c.W, c.H, c.Rgba, v, width);
            if (crop != null && !IsBlack(crop.Value.Rgba)) { LastThumbnailPath = "lienzo"; AppLog.Info("Miniaturas: la foto de la fuente salió negra; se usa el lienzo"); return crop; }
        }
        LastThumbnailPath = "ninguna";
        AppLog.Warn($"Miniaturas: la foto de «{s.Config.Name}» salió {(g == null ? "vacía" : "negra")}");
        return null;
    }

    /// <summary>De dónde salió la última foto para las miniaturas (para el autotest).</summary>
    public string LastThumbnailPath { get; private set; } = "";

    static bool IsBlack(byte[] rgba)
    {
        int max = 0;
        for (int i = 0; i < rgba.Length; i += 16) max = Math.Max(max, Math.Max(rgba[i], Math.Max(rgba[i + 1], rgba[i + 2])));
        return max < 10;
    }

    /// <summary>Un pedazo del lienzo achicado a <paramref name="width"/> de ancho (vecino más cercano).</summary>
    static (int W, int H, byte[] Rgba)? Downscale(int cw, int ch, byte[] src, LayoutRect r, int width)
    {
        int x0 = Math.Clamp((int)r.X, 0, cw - 1), y0 = Math.Clamp((int)r.Y, 0, ch - 1);
        int rw = Math.Clamp((int)r.W, 1, cw - x0), rh = Math.Clamp((int)r.H, 1, ch - y0);
        if (rw < 8 || rh < 8) return null;
        int w = Math.Min(width, rw), h = Math.Max(2, (int)Math.Round(w * (double)rh / rw));
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = x0 + x * rw / w, sy = y0 + y * rh / h, si = (sy * cw + sx) * 4, di = (y * w + x) * 4;
                px[di] = src[si]; px[di + 1] = src[si + 1]; px[di + 2] = src[si + 2]; px[di + 3] = 255;
            }
        return (w, h, px);
    }

    public void SaveAppSettings()
    {
        try { Store?.SaveSettings(Settings); } catch (Exception ex) { AppLog.Error("No se pudieron guardar los ajustes", ex); }
    }

    /// <summary>Favoritos y carpeta de la galería (ajustes.json).</summary>
    public void SaveLutPreferences() => SaveAppSettings();

    // ================================================================ cámaras y capturadoras

    /// <summary>Ajustes de captura de una cámara ya puesta (resolución, avanzado, mantener activa, audio del HDMI).</summary>
    public void UpdateCamera(SourceVM s, IReadOnlyDictionary<string, string> settings)
    {
        if (s.Config.Kind != SourceKind.Camera) return;
        bool wasShared = CameraSharing.DeviceOf(s.Config) != null;
        foreach (var k in new[] { CameraKeys.Resolution, CameraKeys.Fps, CameraKeys.Format, CameraKeys.Range, CameraKeys.Space,
                     CameraKeys.Buffering, CameraKeys.KeepActive, CameraKeys.UseAudio })
        {
            if (settings.TryGetValue(k, out var v) && v != "") s.Config.Settings[k] = v;
            else s.Config.Settings.Remove(k);
        }
        var device = CameraSharing.DeviceOf(s.Config);
        if (device != null && wasShared) // es la misma cámara: lo que se escogió aquí vale para todas
            foreach (var other in CameraSharing.Sharing(Collection, device)) CameraSharing.CopyDevice(s.Config, other);
        else if (device != null) CameraSharing.Join(Collection, s.Config); // iba sola: en automático no le borra la resolución a las otras
        if (wasShared != (device != null)) RecreateInPlace(s); // con audio va sola; sin audio, compartida
        if (device != null) ApplyCameraDevice(s.Config);
        else if (!wasShared) s.Obs?.Update(SourceFactory.CameraSettings(s.Config));
        ApplyCameraAudio(s);
        RebuildMixer();
        Save();
        AppLog.Info($"Cámara «{s.Config.Name}»: {CameraSummary(s.Config)}");
    }

    public static string CameraSummary(SourceConfig c) =>
        $"{CameraKeys.Get(c, CameraKeys.Resolution, "auto")} a {CameraKeys.Get(c, CameraKeys.Fps, "auto")} fps, formato {CameraKeys.Get(c, CameraKeys.Format, "auto")}, " +
        $"rango {CameraKeys.Get(c, CameraKeys.Range, "auto")}, color {CameraKeys.Get(c, CameraKeys.Space, "auto")}, búfer {CameraKeys.Get(c, CameraKeys.Buffering, "auto")}, " +
        $"mantener activa {(CameraKeys.Flag(c, CameraKeys.KeepActive) ? "sí" : "no")}, audio {(CameraKeys.Flag(c, CameraKeys.UseAudio) ? "sí" : "no")}";

    /// <summary>El audio de la cámara (HDMI de una capturadora): silenciado si no se usa; si se usa, con su volumen y retraso.</summary>
    void ApplyCameraAudio(SourceVM s)
    {
        if (s.Obs == null || s.Config.Kind != SourceKind.Camera) return;
        bool use = CameraKeys.Flag(s.Config, CameraKeys.UseAudio);
        if (!use) { s.Obs.Muted = true; return; }
        s.Obs.Volume = (float)s.Config.Volume;
        s.Obs.Muted = s.Config.Muted;
        s.Obs.SyncOffsetMs = CameraKeys.AudioDelay(s.Config);
    }

    /// <summary>Fuentes de la escena que van al mezclador: videos y cámaras con «usar el audio».</summary>
    static bool HasSceneAudio(SourceVM s) =>
        s.Config.Kind == SourceKind.Media || (s.Config.Kind == SourceKind.Camera && CameraKeys.Flag(s.Config, CameraKeys.UseAudio));

    /// <summary>Retraso del audio de un canal (ms). Lo llama el canal del mezclador.</summary>
    void ApplyAudioDelay(AudioChannelVM ch)
    {
        if (ch.Obs == null) return;
        ch.Obs.SyncOffsetMs = CameraKeys.AudioDelay(ch.Config);
        AppLog.InfoDebounced("retraso-" + ch.Config.Id, $"Retraso del audio de «{ch.Name}»: {CameraKeys.AudioDelay(ch.Config)} ms");
    }
}
