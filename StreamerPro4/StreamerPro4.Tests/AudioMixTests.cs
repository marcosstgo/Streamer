using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class AudioMixTests
{
    [Fact]
    public void Factory_levels_for_new_sources()
    {
        Assert.Equal(1.0, AudioDefaults.VolumeFor(SourceKind.AudioInput));
        Assert.Equal(-12.0, 20 * Math.Log10(AudioDefaults.VolumeFor(SourceKind.AudioOutput)), 3);
        Assert.Equal(-12.0, 20 * Math.Log10(AudioDefaults.VolumeFor(SourceKind.Music)), 3);
        Assert.Equal(-6.0, 20 * Math.Log10(AudioDefaults.VolumeFor(SourceKind.Media)), 3);
        Assert.Equal(1.0, AudioDefaults.VolumeFor(SourceKind.Monitor));

        var mic = AudioDefaults.ApplyFactory(new SourceConfig { Kind = SourceKind.AudioInput });
        Assert.False(mic.NoiseSuppression); // nunca se prende solo
        Assert.Equal(1.0, mic.Volume);
        var desk = AudioDefaults.ApplyFactory(new SourceConfig { Kind = SourceKind.AudioOutput });
        Assert.False(desk.NoiseSuppression);
        Assert.Equal(0.251, desk.Volume, 3);
    }

    [Theory]
    [InlineData(SourceKind.AudioOutput, "SteelSeries Sonar - Gaming")]
    [InlineData(SourceKind.AudioOutput, "SteelSeries Sonar - Stream")]
    [InlineData(SourceKind.AudioInput, "SteelSeries Sonar - Microphone")]
    public void Sonar_devices_start_at_0_dB(SourceKind kind, string label)
    {
        var c = AudioDefaults.ApplyFactory(new SourceConfig { Kind = kind, Name = "Juego", Settings = { ["label"] = label } });
        Assert.True(AudioDefaults.IsSonarDevice(c));
        Assert.Equal(1.0, c.Volume);
        Assert.False(c.NoiseSuppression);
        // Otro dispositivo del sistema sigue a −12 dB.
        var other = AudioDefaults.ApplyFactory(new SourceConfig { Kind = SourceKind.AudioOutput, Name = "Altavoces", Settings = { ["label"] = "Realtek" } });
        Assert.Equal(AudioDefaults.Minus12Db, other.Volume, 6);
    }

    [Fact]
    public void First_run_collection_uses_factory_levels_and_ducking_off()
    {
        var c = SceneCollection.CreateDefault("m1");
        var desk = c.Audio.Single(a => a.Kind == SourceKind.AudioOutput);
        var mic = c.Audio.Single(a => a.Kind == SourceKind.AudioInput);
        Assert.Equal(AudioDefaults.Minus12Db, desk.Volume, 6);
        Assert.Equal(1.0, mic.Volume);
        Assert.False(mic.NoiseSuppression);
        Assert.False(desk.NoiseSuppression);
        Assert.False(c.Ducking.Enabled);
        Assert.Equal(15, c.Ducking.ReductionDb);
        Assert.Equal(400, c.Ducking.ReleaseMs);
    }

    [Fact]
    public void Old_scenes_without_new_fields_keep_volumes_and_load_with_ducking_off()
    {
        using var dir = new TempDir();
        // escenas.json de antes de la mezcla: sin Ducking ni NoiseSuppression, volúmenes a mano.
        File.WriteAllText(Path.Combine(dir.Path, ConfigStore.ScenesFile), """
        {
          "Scenes": [ { "Name": "Principal", "Sources": [ { "Id": "v1", "Kind": "Media", "Name": "Intro", "Volume": 1.0 } ] } ],
          "CurrentScene": "Principal",
          "Audio": [
            { "Id": "d1", "Kind": "AudioOutput", "Name": "Audio del escritorio", "Volume": 1.0, "Muted": false, "Settings": { "device_id": "default" } },
            { "Id": "m1", "Kind": "AudioInput", "Name": "Micrófono", "Volume": 0.7, "Muted": true, "Settings": { "device_id": "default" } }
          ]
        }
        """);
        var c = new ConfigStore(dir.Path).LoadScenes()!;
        Assert.False(c.Ducking.Enabled);
        Assert.Equal(1.0, c.Audio[0].Volume);
        Assert.Equal(0.7, c.Audio[1].Volume);
        Assert.True(c.Audio[1].Muted);
        Assert.False(c.Audio[1].NoiseSuppression);
        Assert.Equal(1.0, c.Scenes[0].Sources[0].Volume);

        // "Ducking": null también queda apagado.
        File.WriteAllText(Path.Combine(dir.Path, ConfigStore.ScenesFile), """{ "Scenes": [ { "Name": "A" } ], "Ducking": null }""");
        Assert.False(new ConfigStore(dir.Path).LoadScenes()!.Ducking.Enabled);
    }

    [Fact]
    public void Ducking_and_noise_settings_round_trip()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var c = SceneCollection.CreateDefault("m1");
        var mic = c.Audio.Single(a => a.Kind == SourceKind.AudioInput);
        mic.NoiseSuppression = true;
        c.Ducking = new DuckingConfig { Enabled = true, TriggerId = mic.Id, ReductionDb = 9, ReleaseMs = 800 };
        store.SaveScenes(c);
        var back = store.LoadScenes()!;
        Assert.True(back.Ducking.Enabled);
        Assert.Equal(mic.Id, back.Ducking.TriggerId);
        Assert.Equal(9, back.Ducking.ReductionDb);
        Assert.Equal(800, back.Ducking.ReleaseMs);
        Assert.True(back.Audio.Single(a => a.Kind == SourceKind.AudioInput).NoiseSuppression);
    }

    [Fact]
    public void Out_of_range_ducking_is_clamped()
    {
        var d = new DuckingConfig { ReductionDb = 50, ReleaseMs = 5 }.Normalize();
        Assert.Equal(20, d.ReductionDb);
        Assert.Equal(100, d.ReleaseMs);
        d = new DuckingConfig { ReductionDb = double.NaN, ReleaseMs = 99999 }.Normalize();
        Assert.Equal(15, d.ReductionDb);
        Assert.Equal(1500, d.ReleaseMs);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(15)]
    [InlineData(20)]
    public void Threshold_gives_the_chosen_reduction_with_a_normal_voice(double reduction)
    {
        var d = new DuckingConfig { ReductionDb = reduction };
        Assert.Equal(reduction, d.ReductionAt(DuckingConfig.NominalVoiceDb), 6);
        Assert.Equal(0, d.ReductionAt(d.ThresholdDb - 10)); // ruido de fondo bajo el umbral: no baja nada
    }

    [Fact]
    public void Default_threshold_is_about_minus_30()
    {
        var d = new DuckingConfig();
        Assert.InRange(d.ThresholdDb, -33, -30);
        Assert.Equal(10, DuckingConfig.Ratio);
        Assert.Equal(10, DuckingConfig.AttackMs);
    }

    [Fact]
    public void Trigger_is_the_chosen_mic_or_the_first_one()
    {
        var desk = new SourceConfig { Kind = SourceKind.AudioOutput };
        var mic1 = new SourceConfig { Kind = SourceKind.AudioInput };
        var mic2 = new SourceConfig { Kind = SourceKind.AudioInput };
        var audio = new[] { desk, mic1, mic2 };
        Assert.Same(mic1, new DuckingConfig().PickTrigger(audio));
        Assert.Same(mic2, new DuckingConfig { TriggerId = mic2.Id }.PickTrigger(audio));
        Assert.Same(mic1, new DuckingConfig { TriggerId = "ya-no-existe" }.PickTrigger(audio));
        Assert.Null(new DuckingConfig().PickTrigger(new[] { desk }));
    }

    [Fact]
    public void Ducking_applies_to_everything_but_mics_and_the_trigger()
    {
        var mic = new SourceConfig { Kind = SourceKind.AudioInput };
        Assert.True(DuckingConfig.AppliesTo(new SourceConfig { Kind = SourceKind.AudioOutput }, mic));
        Assert.True(DuckingConfig.AppliesTo(new SourceConfig { Kind = SourceKind.Music }, mic));
        Assert.True(DuckingConfig.AppliesTo(new SourceConfig { Kind = SourceKind.Media }, mic));
        Assert.False(DuckingConfig.AppliesTo(mic, mic));
        Assert.False(DuckingConfig.AppliesTo(new SourceConfig { Kind = SourceKind.AudioInput }, mic));
        Assert.False(DuckingConfig.AppliesTo(new SourceConfig { Kind = SourceKind.Monitor }, mic));
        var fileTrigger = new SourceConfig { Kind = SourceKind.Media };
        Assert.False(DuckingConfig.AppliesTo(fileTrigger, fileTrigger));
    }

    [Fact]
    public void Unchecked_channels_are_not_ducked()
    {
        var mic = new SourceConfig { Kind = SourceKind.AudioInput };
        var game = new SourceConfig { Kind = SourceKind.AudioOutput };
        var music = new SourceConfig { Kind = SourceKind.Music, Duck = false };
        var video = new SourceConfig { Kind = SourceKind.Media, Duck = false };
        Assert.True(DuckingConfig.AppliesTo(game, mic));
        Assert.False(DuckingConfig.AppliesTo(music, mic));
        Assert.False(DuckingConfig.AppliesTo(video, mic));
        // Sigue siendo escogible (sale en la lista), solo que no baja.
        Assert.True(DuckingConfig.IsEligible(music));
        Assert.False(DuckingConfig.IsEligible(mic));
    }

    [Fact]
    public void Old_sources_without_Duck_are_ducked_and_old_ducking_keeps_its_threshold()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, ConfigStore.ScenesFile), """
        {
          "Scenes": [ { "Name": "Principal", "Sources": [ { "Id": "v1", "Kind": "Media", "Name": "Intro" } ] } ],
          "Audio": [ { "Id": "d1", "Kind": "AudioOutput", "Name": "Escritorio" }, { "Id": "m1", "Kind": "AudioInput", "Name": "Mic" } ],
          "Ducking": { "Enabled": true, "TriggerId": "m1", "ReductionDb": 15, "ReleaseMs": 400 }
        }
        """);
        var c = new ConfigStore(dir.Path).LoadScenes()!;
        Assert.True(c.Audio[0].Duck);
        Assert.True(c.Scenes[0].Sources[0].Duck);
        Assert.Equal(DuckingConfig.NominalVoiceDb, c.Ducking.VoiceDb);
        Assert.Equal(DuckingConfig.ThresholdFor(15), c.Ducking.ThresholdDb, 6);
        Assert.Equal(-31.67, c.Ducking.ThresholdDb, 2);
    }

    [Fact]
    public void Duck_flags_and_voice_level_round_trip()
    {
        using var dir = new TempDir();
        var store = new ConfigStore(dir.Path);
        var c = SceneCollection.CreateDefault("m1");
        c.Audio[0].Duck = false;
        c.Scenes[0].Sources.Add(new SourceConfig { Kind = SourceKind.Media, Name = "Clip", Duck = false });
        c.Ducking.VoiceDb = -27;
        store.SaveScenes(c);
        var back = store.LoadScenes()!;
        Assert.False(back.Audio[0].Duck);
        Assert.True(back.Audio[1].Duck);
        Assert.False(back.Scenes[0].Sources.Single(s => s.Name == "Clip").Duck);
        Assert.Equal(-27, back.Ducking.VoiceDb);
    }

    [Theory]
    [InlineData(-15, 15)]
    [InlineData(-25, 15)]
    [InlineData(-35, 6)]
    [InlineData(-30, 20)]
    [InlineData(-10, 8)]
    public void Threshold_follows_the_calibrated_voice(double voice, double reduction)
    {
        var d = new DuckingConfig { VoiceDb = voice, ReductionDb = reduction };
        Assert.Equal(reduction, d.ReductionAt(voice), 6);
        Assert.InRange(d.ThresholdDb, DuckingConfig.MinThresholdDb, 0);
    }

    [Fact]
    public void Quiet_voice_with_the_default_reference_ducks_little()
    {
        // Una voz de −25 dB con la referencia de fábrica (−15): baja unos 6 dB en vez de 15 (lo que vio Marcos).
        var d = new DuckingConfig { ReductionDb = 15 };
        Assert.Equal(6, d.ReductionAt(-25), 1);
        d.VoiceDb = -25;
        Assert.Equal(15, d.ReductionAt(-25), 6);
    }

    [Fact]
    public void Threshold_never_goes_below_what_OBS_accepts()
    {
        var d = new DuckingConfig { VoiceDb = -35, ReductionDb = 20 };
        Assert.Equal(-57.2, d.ThresholdDb, 1);
        Assert.True(DuckingConfig.ThresholdFor(20, -80) >= DuckingConfig.MinThresholdDb);
    }

    [Fact]
    public void Voice_level_is_clamped()
    {
        Assert.Equal(-35, new DuckingConfig { VoiceDb = -70 }.Normalize().VoiceDb);
        Assert.Equal(-10, new DuckingConfig { VoiceDb = 3 }.Normalize().VoiceDb);
        Assert.Equal(-15, new DuckingConfig { VoiceDb = double.NaN }.Normalize().VoiceDb);
    }

    [Fact]
    public void Calibration_takes_the_typical_voiced_level()
    {
        // 5 s a ~25 ms: 1 s de silencio, 3 s de voz alrededor de −24 dB, 1 s de silencio.
        var samples = new List<double>();
        samples.AddRange(Enumerable.Repeat(-100.0, 40));
        var rnd = new Random(7);
        for (int i = 0; i < 120; i++) samples.Add(-24 + (rnd.NextDouble() - 0.5) * 6);
        samples.AddRange(Enumerable.Repeat(-70.0, 40));
        var v = DuckingConfig.Calibrate(samples);
        Assert.NotNull(v);
        Assert.InRange(v!.Value, -25, -23);

        // Un tono seguido: el nivel exacto.
        Assert.Equal(-28.0, DuckingConfig.Calibrate(Enumerable.Repeat(-28.0, 100).ToList()));
    }

    [Fact]
    public void Calibration_without_voice_gives_nothing()
    {
        Assert.Null(DuckingConfig.Calibrate(Enumerable.Repeat(-100.0, 200).ToList()));
        Assert.Null(DuckingConfig.Calibrate(Enumerable.Repeat(-62.0, 200).ToList())); // solo ruido de fondo
        Assert.Null(DuckingConfig.Calibrate(Array.Empty<double>()));
        // Un golpe suelto (3 lecturas de 200) no es una voz.
        var one = Enumerable.Repeat(-100.0, 197).Concat(new[] { -20.0, -20.0, -20.0 }).ToList();
        Assert.Null(DuckingConfig.Calibrate(one));
    }

    static SourceConfig Aud(string name, SourceKind kind = SourceKind.AudioInput, bool muted = false) => new() { Kind = kind, Name = name, Muted = muted };

    [Theory]
    [InlineData("SteelSeries Sonar - Stream", true)]
    [InlineData("Wave Link Stream (Elgato Wave:3)", true)]
    [InlineData("SteelSeries Sonar - Microphone", false)]
    [InlineData("Wave Link MicrophoneFX", false)]
    [InlineData("Speakers (Streamer X Main)", false)] // «Stream» solo no basta
    public void La_mezcla_completa_se_conoce_por_el_nombre(string device, bool mix)
    {
        var c = Aud("Audio", SourceKind.AudioOutput);
        c.Settings["label"] = device;
        Assert.Equal(mix, AudioDefaults.IsFullMix(c));
    }

    [Fact]
    public void La_marca_y_Stream_tienen_que_ir_en_el_mismo_nombre()
    {
        var c = Aud("Micrófono Sonar");
        c.Settings["label"] = "Mic (Streamer X Main)";
        Assert.False(AudioDefaults.IsFullMix(c));
    }

    [Fact]
    public void Voz_doble_con_la_mezcla_y_un_microfono_aparte()
    {
        var mic = Aud("Micrófono"); var mix = Aud("SteelSeries Sonar - Stream", SourceKind.AudioOutput); var pc = Aud("Escritorio", SourceKind.AudioOutput);
        Assert.Equal((mix, mic), AudioDefaults.VoiceTwice(new[] { pc, mic, mix }, mix));
        Assert.Equal((mix, mic), AudioDefaults.VoiceTwice(new[] { pc, mix, mic }, mic)); // al revés también
        Assert.Null(AudioDefaults.VoiceTwice(new[] { pc, mix }, mix));
        Assert.Null(AudioDefaults.VoiceTwice(new[] { mix, mic, pc }, pc));
        mic.Muted = true;
        Assert.Null(AudioDefaults.VoiceTwice(new[] { mic, mix }, mix));
    }
}
