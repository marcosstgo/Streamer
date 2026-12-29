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

    /// <summary>
    /// La mezcla completa de Sonar o de Wave Link («SteelSeries Sonar - Stream», «Wave Link Stream»): suele traer también el
    /// micrófono.
    /// </summary>
    public static bool IsFullMix(SourceConfig c)
    {
        if (c.Kind is not (SourceKind.AudioInput or SourceKind.AudioOutput)) return false;
        return Mix(c.Name) || Mix(c.Settings.GetValueOrDefault("label") ?? "");

        static bool Mix(string n) => (n.Contains("Sonar", StringComparison.OrdinalIgnoreCase) || n.Contains("Wave Link", StringComparison.OrdinalIgnoreCase))
            && n.Contains("Stream", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Al agregar <paramref name="added"/>: ¿la voz puede salir dos veces, por la mezcla completa y por un micrófono aparte?
    /// Devuelve cuáles son; null = no, o alguno está en silencio.
    /// </summary>
    public static (SourceConfig Mix, SourceConfig Mic)? VoiceTwice(IEnumerable<SourceConfig> audio, SourceConfig added)
    {
        static bool Mic(SourceConfig c) => c.Kind == SourceKind.AudioInput && !IsFullMix(c);
        bool addedMix = IsFullMix(added);
        if (added.Muted || !addedMix && !Mic(added)) return null;
        var other = audio.FirstOrDefault(c => c != added && !c.Muted && (addedMix ? Mic(c) : IsFullMix(c)));
        return other == null ? null : addedMix ? (added, other) : (other, added);
    }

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
/// «Bajar el audio cuando hablo»: un compresor de OBS (compressor_filter) con sidechain en el micrófono,
/// puesto en cada canal escogido en «Qué baja cuando hablas». Se guarda con las escenas (escenas.json).
/// </summary>
public sealed class DuckingConfig
{
    public const double MinReductionDb = 6, MaxReductionDb = 20;
    public const int MinReleaseMs = 100, MaxReleaseMs = 1500;
    public const double MinVoiceDb = -35, MaxVoiceDb = -10;
    /// <summary>Lo más bajo que acepta el umbral del compresor de OBS 33 (compressor-filter.c: −60 a 0 dB).</summary>
    public const double MinThresholdDb = -60;

    /// <summary>Compresión fija: 10:1 y ataque de 10 ms (baja enseguida que se habla).</summary>
    public const double Ratio = 10.0;
    public const int AttackMs = 10;
    /// <summary>
    /// Nivel de una voz normal en el sidechain (dBFS) si no se ha calibrado: el de siempre (−15).
    /// El compresor baja (1 − 1/ratio) × (voz − umbral) dB: el umbral se calcula para que con esta voz baje lo que
    /// dice el deslizador. Con una voz más fuerte baja un poco más; con una más bajita, menos.
    /// </summary>
    public const double NominalVoiceDb = -15.0;

    public bool Enabled { get; set; }
    /// <summary>Id de la fuente que dispara (un micrófono). Vacío o inexistente = el primer micrófono.</summary>
    public string TriggerId { get; set; } = "";
    /// <summary>«Cuánto baja» con una voz normal, en dB (6–20).</summary>
    public double ReductionDb { get; set; } = 15;
    /// <summary>«Qué tan rápido vuelve» (release del compresor), en ms.</summary>
    public int ReleaseMs { get; set; } = 400;
    /// <summary>
    /// «Sensibilidad del micrófono»: el nivel de tu voz normal (dBFS, −35 a −10), medido con «Calibrar» o a mano.
    /// Falta en escenas viejas = −15 (el umbral queda igual que antes).
    /// </summary>
    public double VoiceDb { get; set; } = NominalVoiceDb;

    /// <summary>Umbral del compresor (dB) para la voz y la reducción escogidas: −15 y 15 dB → ≈ −31.7 dB.</summary>
    public double ThresholdDb => ThresholdFor(ReductionDb, VoiceDb);

    public static double ThresholdFor(double reductionDb, double voiceDb = NominalVoiceDb) =>
        Math.Max(MinThresholdDb, Math.Clamp(voiceDb, MinVoiceDb, MaxVoiceDb)
            - Math.Clamp(reductionDb, MinReductionDb, MaxReductionDb) / (1 - 1 / Ratio));

    /// <summary>Cuánto baja (dB) con una voz de <paramref name="voiceDb"/> dBFS.</summary>
    public double ReductionAt(double voiceDb) => Math.Max(0, (1 - 1 / Ratio) * (voiceDb - ThresholdDb));

    public DuckingConfig Normalize()
    {
        if (double.IsNaN(ReductionDb)) ReductionDb = 15;
        ReductionDb = Math.Clamp(ReductionDb, MinReductionDb, MaxReductionDb);
        ReleaseMs = Math.Clamp(ReleaseMs, MinReleaseMs, MaxReleaseMs);
        if (double.IsNaN(VoiceDb) || double.IsInfinity(VoiceDb)) VoiceDb = NominalVoiceDb;
        VoiceDb = Math.Clamp(VoiceDb, MinVoiceDb, MaxVoiceDb);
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

    /// <summary>Canales que se pueden escoger en «Qué baja cuando hablas»: lo que suena y no es micrófono.</summary>
    public static bool IsEligible(SourceConfig c) => c.Kind is SourceKind.AudioOutput or SourceKind.Music or SourceKind.Media;

    /// <summary>A qué canales se les baja el volumen: los escogidos (Duck) que no son micrófono ni el que dispara.</summary>
    public static bool AppliesTo(SourceConfig c, SourceConfig? trigger) =>
        IsEligible(c) && c.Duck && (trigger == null || c.Id != trigger.Id);

    /// <summary>
    /// «Calibrar»: de las lecturas del medidor del micrófono (pico de cada bloque de ~23 ms en dBFS, unas cada ~25 ms,
    /// ya sin el volumen del canal) saca el nivel típico de la voz: la mediana de los ratos con voz (los que pasan de
    /// −50 dB y están a menos de 30 dB del más fuerte). null si casi no hubo voz (menos de 1/5 de las lecturas).
    /// El compresor de OBS sigue una envolvente con ataque rápido y salida lenta, que con voz anda cerca de esos picos.
    /// </summary>
    public static double? Calibrate(IReadOnlyList<double> levelsDb)
    {
        var valid = levelsDb.Where(v => !double.IsNaN(v) && v > -100).ToList();
        if (valid.Count == 0 || levelsDb.Count == 0) return null;
        double loudest = valid.Max();
        var voiced = valid.Where(v => v > -50 && v > loudest - 30).OrderBy(v => v).ToList();
        if (voiced.Count < Math.Max(3, levelsDb.Count / 5)) return null;
        double median = voiced.Count % 2 == 1 ? voiced[voiced.Count / 2] : (voiced[voiced.Count / 2 - 1] + voiced[voiced.Count / 2]) / 2;
        return Math.Round(median, 1);
    }
}
