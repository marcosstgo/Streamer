namespace StreamerPro4.Obs;

/// <summary>De qué marca es un codificador de video.</summary>
public enum EncoderFamily { Unknown, Nvenc, Amf, Qsv, X264 }

/// <summary>
/// Escoge el codificador de video según lo que libobs registró en esta máquina y arma sus ajustes.
/// <para>
/// libobs 33 solo registra los codificadores de tarjeta que pasaron su prueba al cargar el módulo: obs-nvenc corre
/// obs-nvenc-test.exe, obs-ffmpeg corre obs-amf-test.exe y obs-qsv11 corre obs-qsv-test.exe (los tres junto al .exe de la
/// app). Si un id aparece en <c>obs_enum_encoder_types</c>, la tarjeta y su driver ya dijeron que pueden H.264. Igual
/// puede fallar al abrir (sesiones ocupadas, driver raro): por eso cada salida prueba la cadena de <see cref="Chain"/>.
/// </para>
/// </summary>
public static class EncoderChoice
{
    // Preferencias guardadas en settings.json («Encoder»). nvenc y x264 son las de siempre; amf y qsv son nuevas.
    public const string Auto = "auto";
    public const string PrefNvenc = "nvenc";
    public const string PrefAmf = "amf";
    public const string PrefQsv = "qsv";
    public const string PrefX264 = "x264";

    /// <summary>NVENC de OBS 31+ (por textura), luego el NVENC viejo, luego el NVENC por memoria.</summary>
    public static readonly string[] NvencIds = { "obs_nvenc_h264_tex", "jim_nvenc", "obs_nvenc_h264_soft" };
    /// <summary>
    /// AMD (obs-ffmpeg/texture-amf.cpp). Se pide el de textura, como el modo simple de OBS 33; si la textura no se puede
    /// compartir (otra tarjeta, escalado en el CPU), libobs lo reenvía solo a «h264_fallback_amf», que es interno.
    /// </summary>
    public static readonly string[] AmfIds = { "h264_texture_amf" };
    /// <summary>
    /// Intel QuickSync (obs-qsv11). «obs_qsv11_v2» es el que usa el modo simple de OBS 33 (por textura; si no se puede,
    /// libobs lo reenvía a «obs_qsv11_soft_v2»). «obs_qsv11» es el viejo (marcado obsoleto), solo por si falta el v2.
    /// </summary>
    public static readonly string[] QsvIds = { "obs_qsv11_v2", "obs_qsv11" };
    public const string X264 = "obs_x264";

    /// <summary>Orden de «Automático»: NVIDIA, AMD, Intel; y al final el procesador.</summary>
    static readonly (string Pref, string[] Ids)[] HardwareOrder = { (PrefNvenc, NvencIds), (PrefAmf, AmfIds), (PrefQsv, QsvIds) };

    /// <summary>¿Es una preferencia que Streamer Pro entiende?</summary>
    public static bool IsKnownPreference(string? pref) => pref is Auto or PrefNvenc or PrefAmf or PrefQsv or PrefX264;

    static string? FirstOf(HashSet<string> set, string[] ids)
    {
        foreach (var id in ids)
            if (set.Contains(id)) return id;
        return null;
    }

    static HashSet<string> Set(IEnumerable<string> available) => new(available, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// El codificador para la preferencia. «auto» (o algo desconocido): el primero de tarjeta que haya (NVIDIA, AMD, Intel),
    /// si no x264. Una marca escogida a mano que no está en esta PC usa x264, como siempre hizo «nvenc» sin NVIDIA: nunca
    /// se cambia sola de marca.
    /// </summary>
    public static string Pick(IEnumerable<string> available, string? preference)
    {
        var set = Set(available);
        string pref = (preference ?? Auto).ToLowerInvariant();
        if (pref == PrefX264) return X264;
        foreach (var (p, ids) in HardwareOrder)
        {
            if (pref != Auto && pref != p && IsKnownPreference(pref)) continue;
            if (FirstOf(set, ids) is { } id) return id;
            if (pref == p) return X264;
        }
        return X264;
    }

    /// <summary>
    /// Lo que prueba una salida, en orden: el escogido y, si es de tarjeta, x264 de respaldo (solo para esa salida).
    /// <paramref name="force"/> es solo para pruebas: un id fijo aunque libobs no lo tenga (para probar el respaldo en el
    /// CI, que no tiene tarjeta).
    /// </summary>
    public static IReadOnlyList<string> Chain(IEnumerable<string> available, string? preference, string? force = null)
    {
        string first = string.IsNullOrWhiteSpace(force) ? Pick(available, preference) : force!;
        return string.Equals(first, X264, StringComparison.OrdinalIgnoreCase) ? new[] { X264 } : new[] { first, X264 };
    }

    /// <summary>Las opciones que tiene sentido mostrar en Ajustes: Automático, las marcas que hay en esta PC y el procesador.</summary>
    public static IReadOnlyList<string> AvailablePreferences(IEnumerable<string> available)
    {
        var set = Set(available);
        var list = new List<string> { Auto };
        foreach (var (p, ids) in HardwareOrder)
            if (FirstOf(set, ids) != null) list.Add(p);
        list.Add(PrefX264);
        return list;
    }

    public static EncoderFamily FamilyOf(string? id)
    {
        if (string.IsNullOrEmpty(id)) return EncoderFamily.Unknown;
        if (NvencIds.Contains(id, StringComparer.OrdinalIgnoreCase) || id.Contains("nvenc", StringComparison.OrdinalIgnoreCase)) return EncoderFamily.Nvenc;
        if (id.Contains("_amf", StringComparison.OrdinalIgnoreCase)) return EncoderFamily.Amf;
        if (id.StartsWith("obs_qsv11", StringComparison.OrdinalIgnoreCase)) return EncoderFamily.Qsv;
        if (string.Equals(id, X264, StringComparison.OrdinalIgnoreCase)) return EncoderFamily.X264;
        return EncoderFamily.Unknown;
    }

    public static bool IsNvenc(string? id) => FamilyOf(id) == EncoderFamily.Nvenc;
    /// <summary>¿Codifica la tarjeta (NVIDIA, AMD o Intel)?</summary>
    public static bool IsHardware(string? id) => FamilyOf(id) is EncoderFamily.Nvenc or EncoderFamily.Amf or EncoderFamily.Qsv;

    /// <summary>La marca, para los textos («NVIDIA», «AMD», «Intel», «procesador»).</summary>
    public static string Vendor(string? id) => FamilyOf(id) switch
    {
        EncoderFamily.Nvenc => "NVIDIA",
        EncoderFamily.Amf => "AMD",
        EncoderFamily.Qsv => "Intel",
        EncoderFamily.X264 => "CPU",
        _ => id ?? "?",
    };

    /// <summary>Nombre corto para la interfaz.</summary>
    public static string Friendly(string? id) => FamilyOf(id) switch
    {
        EncoderFamily.Nvenc => "NVENC H.264",
        EncoderFamily.Amf => "AMD AMF H.264",
        EncoderFamily.Qsv => "Intel QSV H.264",
        EncoderFamily.X264 => "x264",
        _ => id ?? "—",
    };

    /// <summary>
    /// Ajustes para transmitir: CBR al bitrate pedido, cuadro clave cada 2 s y sin cuadros B en todos. Sin cuadros B porque
    /// el HLS de MediaMTX se cae con «too many reordered frames» cuando OBS bota cuadros por la red y WebRTC en el navegador
    /// no los acepta (Streamer Pro 3 tampoco los usaba). Ojo: AMF (bf = 2) y QSV (bframes = 3) los traen prendidos de
    /// fábrica en OBS 33, así que hay que apagarlos a mano.
    /// </summary>
    public static ObsSettings StreamSettings(string encoderId, int bitrateKbps, string? x264Preset)
    {
        var vs = new ObsSettings
        {
            ["rate_control"] = "CBR",
            ["bitrate"] = bitrateKbps,
            ["keyint_sec"] = 2,
        };
        switch (FamilyOf(encoderId))
        {
            case EncoderFamily.Nvenc:
                vs["preset"] = "p5";        // calidad alta sin pasarse de carga
                vs["tune"] = "hq";
                vs["multipass"] = "qres";
                vs["profile"] = "high";
                vs["bf"] = 0;
                break;
            case EncoderFamily.Amf:
                // Lo de fábrica del modo simple de OBS 33 para AMD («AMDPreset» = quality), sin cuadros B.
                vs["preset"] = "quality";
                vs["profile"] = "high";
                vs["bf"] = 0;
                break;
            case EncoderFamily.Qsv:
                // TU4 = «balanced», lo de fábrica de OBS 33. latency «normal» = lo de fábrica (lookahead corto en CBR).
                vs["target_usage"] = "TU4";
                vs["profile"] = "high";
                vs["latency"] = "normal";
                vs["bframes"] = 0;
                vs["bf"] = 0;            // en QSV «bf», si viene, gana sobre «bframes» (obs-qsv11.c)
                break;
            default:
                vs["preset"] = string.IsNullOrWhiteSpace(x264Preset) ? "veryfast" : x264Preset!;
                vs["profile"] = "main";
                vs["x264opts"] = "bframes=0";
                break;
        }
        return vs;
    }

    /// <summary>
    /// Ajustes para grabar con un codificador propio: calidad constante (más que la del stream: es para editar), como
    /// «Grabación de alta calidad» del modo simple de OBS 33 (CQP en NVENC, AMF y QSV; CRF en x264).
    /// </summary>
    public static ObsSettings RecordSettings(string encoderId, int quality, string? x264Preset)
    {
        var vs = new ObsSettings { ["keyint_sec"] = 2 };
        switch (FamilyOf(encoderId))
        {
            case EncoderFamily.Nvenc:
                vs["rate_control"] = "CQP";
                vs["cqp"] = quality;
                vs["preset"] = "p5";
                vs["tune"] = "hq";
                vs["profile"] = "high";
                break;
            case EncoderFamily.Amf:
                vs["rate_control"] = "CQP";
                vs["cqp"] = quality;
                vs["preset"] = "quality";
                vs["profile"] = "high";
                break;
            case EncoderFamily.Qsv:
                vs["rate_control"] = "CQP";
                vs["cqp"] = quality;
                vs["target_usage"] = "TU4";
                vs["profile"] = "high";
                break;
            default:
                vs["rate_control"] = "CRF";
                vs["crf"] = quality;
                vs["preset"] = string.IsNullOrWhiteSpace(x264Preset) ? "veryfast" : x264Preset!;
                vs["profile"] = "high";
                break;
        }
        return vs;
    }
}
