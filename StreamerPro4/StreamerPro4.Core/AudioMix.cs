namespace StreamerPro4.Core;

/// <summary>
/// Niveles de fábrica para fuentes NUEVAS (las guardadas no se tocan nunca).
/// La voz manda: el micrófono a 0 dB y lo demás más abajo para que no la tape.
/// </summary>
public static class AudioDefaults
{
    /// <summary>−12 dB lineal (10^(−12/20) ≈ 0.251).</summary>
    public static readonly double Minus12Db = Math.Pow(10, -12 / 20.0);
    /// <summary>−6 dB lineal (≈ 0.501).</summary>
    public static readonly double Minus6Db = Math.Pow(10, -6 / 20.0);

    /// <summary>
    /// Micrófono 0 dB; audio del sistema (juego, apps) y música −12 dB; video o archivo −6 dB
    /// (un clip se tiene que oír, pero sin tapar la voz). Lo que no suena queda en 0 dB.
    /// </summary>
    public static double VolumeFor(SourceKind kind) => kind switch
    {
        SourceKind.AudioInput => 1.0,
        SourceKind.AudioOutput => Minus12Db,
        SourceKind.Music => Minus12Db,
        SourceKind.Media => Minus6Db,
        _ => 1.0,
    };

    /// <summary>
    /// Filtro de ruido (RNNoise): siempre apagado de fábrica; se prende a mano en cada micrófono.
    /// (Quien usa SteelSeries Sonar ya tiene ClearCast: no se le pone otro filtro encima sin que lo pida.)
    /// </summary>
    public static bool NoiseSuppressionFor(SourceKind kind) => false;

    /// <summary>
    /// Dispositivos virtuales de SteelSeries Sonar («SteelSeries Sonar - Gaming», «... - Microphone», «... - Stream»):
    /// Sonar ya pone sus niveles, así que van a 100 % (0 dB).
    /// </summary>
    public static bool IsSonarDevice(SourceConfig c) =>
        c.Kind is SourceKind.AudioInput or SourceKind.AudioOutput
        && ((c.Settings.TryGetValue("label", out var l) && l.Contains("Sonar", StringComparison.OrdinalIgnoreCase))
            || c.Name.Contains("Sonar", StringComparison.OrdinalIgnoreCase));

    /// <summary>Volumen de fábrica de esta fuente en particular (Sonar a 0 dB; lo demás según el tipo).</summary>
    public static double VolumeFor(SourceConfig c) => IsSonarDevice(c) ? 1.0 : VolumeFor(c.Kind);

    /// <summary>Pone los niveles de fábrica a una fuente recién creada.</summary>
    public static SourceConfig ApplyFactory(SourceConfig c)
    {
        c.Volume = VolumeFor(c);
        c.NoiseSuppression = NoiseSuppressionFor(c.Kind);
        return c;
    }
}

/// <summary>
/// «Bajar el juego cuando hablo»: un compresor de OBS (compressor_filter) con sidechain en el micrófono,
/// puesto en cada canal que no es micrófono. Se guarda con las escenas (escenas.json).
/// </summary>
public sealed class DuckingConfig
{
    public const double MinReductionDb = 6, MaxReductionDb = 20;
    public const int MinReleaseMs = 100, MaxReleaseMs = 1500;

    /// <summary>Compresión fija: 10:1 y ataque de 10 ms (baja enseguida que se habla).</summary>
    public const double Ratio = 10.0;
    public const int AttackMs = 10;
    /// <summary>
    /// Nivel de una voz normal en el sidechain (pico del envolvente, dBFS). El compresor baja
    /// (1 − 1/ratio) × (voz − umbral) dB: el umbral se calcula para que con esta voz baje lo que dice el deslizador.
    /// Con una voz más fuerte baja un poco más; con una más bajita, un poco menos.
    /// </summary>
    public const double NominalVoiceDb = -15.0;

    public bool Enabled { get; set; }
    /// <summary>Id de la fuente que dispara (un micrófono). Vacío o inexistente = el primer micrófono.</summary>
    public string TriggerId { get; set; } = "";
    /// <summary>«Cuánto baja» con una voz normal, en dB (6–20).</summary>
    public double ReductionDb { get; set; } = 15;
    /// <summary>«Qué tan rápido vuelve» (release del compresor), en ms.</summary>
    public int ReleaseMs { get; set; } = 400;

    /// <summary>Umbral del compresor (dB) para la reducción escogida: con 15 dB queda en ≈ −31.7 dB.</summary>
    public double ThresholdDb => ThresholdFor(ReductionDb);

    public static double ThresholdFor(double reductionDb) =>
        NominalVoiceDb - Math.Clamp(reductionDb, MinReductionDb, MaxReductionDb) / (1 - 1 / Ratio);

    /// <summary>Cuánto baja (dB) con una voz de <paramref name="voiceDb"/> dBFS.</summary>
    public double ReductionAt(double voiceDb) => Math.Max(0, (1 - 1 / Ratio) * (voiceDb - ThresholdDb));

    public DuckingConfig Normalize()
    {
        if (double.IsNaN(ReductionDb)) ReductionDb = 15;
        ReductionDb = Math.Clamp(ReductionDb, MinReductionDb, MaxReductionDb);
        ReleaseMs = Math.Clamp(ReleaseMs, MinReleaseMs, MaxReleaseMs);
        TriggerId ??= "";
        return this;
    }

    /// <summary>La fuente que dispara: la escogida si sigue en el audio global; si no, el primer micrófono.</summary>
    public SourceConfig? PickTrigger(IEnumerable<SourceConfig> globalAudio)
    {
        var list = globalAudio.ToList();
        return list.FirstOrDefault(a => TriggerId != "" && a.Id == TriggerId)
            ?? list.FirstOrDefault(a => a.Kind == SourceKind.AudioInput);
    }

    /// <summary>A qué canales se les baja el volumen: todo lo que suena menos los micrófonos y el que dispara.</summary>
    public static bool AppliesTo(SourceConfig c, SourceConfig? trigger) =>
        c.Kind is SourceKind.AudioOutput or SourceKind.Music or SourceKind.Media
        && (trigger == null || c.Id != trigger.Id);
}
