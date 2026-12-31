using StreamerPro4.Core;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>Escoger el codificador (NVIDIA, AMD, Intel o el procesador), sus ajustes y el respaldo a x264.</summary>
public class EncoderTests
{
    // Lo que registra libobs 33.0.3 en el runner del CI (sin tarjeta): ni NVENC, ni AMF, ni QSV.
    static readonly string[] Runner = { "ffmpeg_aac", "ffmpeg_opus", "ffmpeg_pcm_s16le", "ffmpeg_alac", "ffmpeg_flac", "obs_x264" };
    // Una PC con AMD serie RX 7000 (obs-amf-test dijo que sí): AMF de textura y el interno de respaldo.
    static readonly string[] Amd = { "ffmpeg_aac", "obs_x264", "h264_texture_amf", "h264_fallback_amf", "h265_texture_amf", "h265_fallback_amf", "av1_texture_amf", "av1_fallback_amf" };
    static readonly string[] Intel = { "ffmpeg_aac", "obs_x264", "obs_qsv11_v2", "obs_qsv11", "obs_qsv11_soft_v2", "obs_qsv11_soft" };
    static readonly string[] Nvidia = { "ffmpeg_aac", "obs_x264", "obs_nvenc_h264_tex", "obs_nvenc_h264_soft" };
    // Laptop con NVIDIA + gráficos Intel; o una PC con las tres.
    static readonly string[] Todas = Nvidia.Concat(Amd).Concat(Intel).Distinct().ToArray();

    [Theory]
    [InlineData("runner", "auto", "obs_x264")]
    [InlineData("amd", "auto", "h264_texture_amf")]
    [InlineData("intel", "auto", "obs_qsv11_v2")]
    [InlineData("nvidia", "auto", "obs_nvenc_h264_tex")]
    [InlineData("todas", "auto", "obs_nvenc_h264_tex")]   // orden: NVIDIA, AMD, Intel
    [InlineData("amd+intel", "auto", "h264_texture_amf")]
    [InlineData("todas", "amf", "h264_texture_amf")]
    [InlineData("todas", "qsv", "obs_qsv11_v2")]
    [InlineData("todas", "x264", "obs_x264")]
    [InlineData("amd", "amf", "h264_texture_amf")]
    [InlineData("amd", "nvenc", "obs_x264")]   // «nvenc» guardado sin NVIDIA: x264 como siempre, no se cambia de marca
    [InlineData("nvidia", "amf", "obs_x264")]   // «amf» guardado y ahora hay NVIDIA: tampoco se cambia sola
    [InlineData("runner", "amf", "obs_x264")]
    [InlineData("runner", "qsv", "obs_x264")]
    [InlineData("amd", "raro", "h264_texture_amf")] // preferencia desconocida = automático
    [InlineData("amd", null, "h264_texture_amf")]
    public void Pick_en_orden(string pc, string? pref, string expected) =>
        Assert.Equal(expected, EncoderChoice.Pick(Pc(pc), pref));

    static string[] Pc(string name) => name switch
    {
        "runner" => Runner,
        "amd" => Amd,
        "intel" => Intel,
        "nvidia" => Nvidia,
        "amd+intel" => Amd.Concat(Intel).ToArray(),
        _ => Todas,
    };

    [Fact]
    public void Lo_guardado_antes_no_cambia()
    {
        // Quien tenía NVENC o x264 guardado (beta 6) sigue con lo mismo en cualquier PC.
        Assert.Equal("obs_nvenc_h264_tex", EncoderChoice.Pick(Todas, "nvenc"));
        Assert.Equal("jim_nvenc", EncoderChoice.Pick(new[] { "obs_x264", "jim_nvenc" }, "nvenc"));
        Assert.Equal("obs_x264", EncoderChoice.Pick(Todas, "x264"));
        Assert.Equal("obs_nvenc_h264_tex", EncoderChoice.Pick(Nvidia, "auto"));
        foreach (var pref in new[] { "auto", "nvenc", "x264" })
            Assert.Equal(pref, new AppSettings { Encoder = pref }.Normalize().Encoder);
    }

    [Fact]
    public void Ajustes_guardan_amd_e_intel()
    {
        Assert.Equal("amf", new AppSettings { Encoder = "amf" }.Normalize().Encoder);
        Assert.Equal("qsv", new AppSettings { Encoder = "qsv" }.Normalize().Encoder);
        Assert.Equal("auto", new AppSettings { Encoder = "radeon" }.Normalize().Encoder);
        Assert.Equal("auto", new AppSettings().Encoder); // «Automático» de fábrica
    }

    [Fact]
    public void Nunca_escoge_el_de_respaldo_interno()
    {
        // h264_fallback_amf y obs_qsv11_soft_v2 son internos: libobs los usa solo si el de textura no puede.
        Assert.Equal("obs_x264", EncoderChoice.Pick(new[] { "obs_x264", "h264_fallback_amf" }, "auto"));
        Assert.Equal("obs_x264", EncoderChoice.Pick(new[] { "obs_x264", "obs_qsv11_soft_v2" }, "auto"));
        Assert.Equal("obs_qsv11", EncoderChoice.Pick(new[] { "obs_x264", "obs_qsv11" }, "auto")); // el viejo, si falta el v2
    }

    [Fact]
    public void Cadena_de_respaldo_por_salida()
    {
        // Sin tarjeta (CI): solo x264, nada que falle antes.
        Assert.Equal(new[] { "obs_x264" }, EncoderChoice.Chain(Runner, "auto"));
        Assert.Equal(new[] { "obs_x264" }, EncoderChoice.Chain(Todas, "x264"));
        // Con tarjeta: la tarjeta y, si no arranca, x264 (no otra marca).
        Assert.Equal(new[] { "h264_texture_amf", "obs_x264" }, EncoderChoice.Chain(Amd, "auto"));
        Assert.Equal(new[] { "obs_qsv11_v2", "obs_x264" }, EncoderChoice.Chain(Intel, "qsv"));
        Assert.Equal(new[] { "obs_nvenc_h264_tex", "obs_x264" }, EncoderChoice.Chain(Todas, "auto"));
        // Forzado (pruebas del CI): el id aunque libobs no lo tenga, y x264 detrás.
        Assert.Equal(new[] { "h264_texture_amf", "obs_x264" }, EncoderChoice.Chain(Runner, "auto", "h264_texture_amf"));
    }

    [Fact]
    public void Ajustes_solo_muestran_lo_que_hay()
    {
        Assert.Equal(new[] { "auto", "x264" }, EncoderChoice.AvailablePreferences(Runner));
        Assert.Equal(new[] { "auto", "amf", "x264" }, EncoderChoice.AvailablePreferences(Amd));
        Assert.Equal(new[] { "auto", "qsv", "x264" }, EncoderChoice.AvailablePreferences(Intel));
        Assert.Equal(new[] { "auto", "nvenc", "amf", "qsv", "x264" }, EncoderChoice.AvailablePreferences(Todas));
    }

    [Theory]
    [InlineData("obs_nvenc_h264_tex", EncoderFamily.Nvenc, "NVIDIA", true)]
    [InlineData("jim_nvenc", EncoderFamily.Nvenc, "NVIDIA", true)]
    [InlineData("h264_texture_amf", EncoderFamily.Amf, "AMD", true)]
    [InlineData("h264_fallback_amf", EncoderFamily.Amf, "AMD", true)]
    [InlineData("obs_qsv11_v2", EncoderFamily.Qsv, "Intel", true)]
    [InlineData("obs_qsv11_soft_v2", EncoderFamily.Qsv, "Intel", true)]
    [InlineData("obs_x264", EncoderFamily.X264, "CPU", false)]
    [InlineData("", EncoderFamily.Unknown, "", false)]
    public void Marca_de_cada_id(string id, EncoderFamily fam, string vendor, bool hw)
    {
        Assert.Equal(fam, EncoderChoice.FamilyOf(id));
        Assert.Equal(hw, EncoderChoice.IsHardware(id));
        if (vendor.Length > 0) Assert.Equal(vendor, EncoderChoice.Vendor(id));
    }

    [Theory]
    [InlineData("obs_nvenc_h264_tex")]
    [InlineData("h264_texture_amf")]
    [InlineData("obs_qsv11_v2")]
    [InlineData("obs_x264")]
    public void Transmitir_cbr_clave_2s_sin_cuadros_b(string id)
    {
        var s = EncoderChoice.StreamSettings(id, 6000, null);
        Assert.Equal("CBR", s["rate_control"]);
        Assert.Equal(6000, s["bitrate"]);
        Assert.Equal(2, s["keyint_sec"]);
        switch (EncoderChoice.FamilyOf(id))
        {
            case EncoderFamily.X264:
                Assert.Equal("bframes=0", s["x264opts"]);
                Assert.Equal("veryfast", s["preset"]);
                break;
            case EncoderFamily.Qsv:
                // QSV trae 3 cuadros B de fábrica (bframes) y «bf» gana si está: los dos en 0.
                Assert.Equal(0, s["bframes"]);
                Assert.Equal(0, s["bf"]);
                Assert.Equal("TU4", s["target_usage"]);
                Assert.False(s.ContainsKey("preset"));
                break;
            case EncoderFamily.Amf:
                // AMF trae bf = 2 de fábrica en OBS 33.
                Assert.Equal(0, s["bf"]);
                Assert.Equal("quality", s["preset"]);
                Assert.Equal("high", s["profile"]);
                break;
            default:
                Assert.Equal(0, s["bf"]);
                Assert.Equal("p5", s["preset"]);
                break;
        }
    }

    [Fact]
    public void Transmitir_respeta_el_preset_de_x264_del_ci() =>
        Assert.Equal("superfast", EncoderChoice.StreamSettings("obs_x264", 3000, "superfast")["preset"]);

    [Theory]
    [InlineData("obs_nvenc_h264_tex", "CQP", "cqp")]
    [InlineData("h264_texture_amf", "CQP", "cqp")]
    [InlineData("obs_qsv11_v2", "CQP", "cqp")]
    [InlineData("obs_x264", "CRF", "crf")]
    public void Grabar_a_calidad_constante(string id, string rc, string key)
    {
        var s = EncoderChoice.RecordSettings(id, 18, null);
        Assert.Equal(rc, s["rate_control"]);
        Assert.Equal(18, s[key]);
        Assert.Equal(2, s["keyint_sec"]);
        Assert.False(s.ContainsKey("bitrate"));
    }

    [Fact]
    public void Nombres_para_la_interfaz()
    {
        Assert.Equal("AMD AMF H.264", EncoderChoice.Friendly("h264_texture_amf"));
        Assert.Equal("Intel QSV H.264", EncoderChoice.Friendly("obs_qsv11_v2"));
        Assert.Equal("NVENC H.264", EncoderChoice.Friendly("obs_nvenc_h264_tex"));
        Assert.Equal("x264", EncoderChoice.Friendly("obs_x264"));
    }
}

/// <summary>El diagnóstico que manda quien prueba (uso de la tarjeta, pruebas de OBS, totales).</summary>
public class EncoderDiagnosticsTests
{
    [Fact]
    public void Gpu_suma_procesos_por_motor_y_toma_el_mas_ocupado()
    {
        var items = new (string, double)[]
        {
            ("pid_100_luid_0x00000000_0x0000D1A5_phys_0_eng_0_engtype_3D", 30),
            ("pid_200_luid_0x00000000_0x0000D1A5_phys_0_eng_0_engtype_3D", 25),   // mismo motor: 55
            ("pid_100_luid_0x00000000_0x0000D1A5_phys_0_eng_1_engtype_3D", 40),   // otro motor: 40
        };
        Assert.Equal(55, GpuEngineUsage.Aggregate(items));
        Assert.Null(GpuEngineUsage.Aggregate(Array.Empty<(string, double)>()));
        Assert.Equal(0, GpuEngineUsage.Aggregate(new[] { ("pid_1_luid_0x0_0x1_phys_0_eng_4_engtype_VideoEncode", 0.0) }));
        Assert.Equal(100, GpuEngineUsage.Aggregate(new[] { ("pid_1_luid_0x0_0x1_phys_0_eng_4_engtype_VideoEncode", 70.0), ("pid_2_luid_0x0_0x1_phys_0_eng_4_engtype_VideoEncode", 60.0) }));
    }

    [Fact]
    public void Prueba_amf_que_dice_que_si()
    {
        var v = HwTestVerdict.Parse("amf", "[0]\nis_amd=true\nsupports_avc=true\nsupports_hevc=true\nsupports_av1=true\n[1]\nis_amd=false\nsupports_avc=false\n");
        Assert.True(v.Supported);
        Assert.Contains("adaptador 0", v.Detail);
    }

    [Fact]
    public void Prueba_amf_sin_amd()
    {
        var v = HwTestVerdict.Parse("amf", "[error]\nstring=Failed to load AMF lib\n");
        Assert.False(v.Supported);
        Assert.Equal("Failed to load AMF lib", v.Detail);
        Assert.False(HwTestVerdict.Parse("amf", "").Supported);
        Assert.False(HwTestVerdict.Parse("amf", null, "no está obs-amf-test.exe").Supported);
    }

    [Fact]
    public void Prueba_qsv_y_nvenc()
    {
        Assert.True(HwTestVerdict.Parse("qsv", "[0]\nis_intel=true\nis_dgpu=false\nsupports_av1=false\nsupports_hevc=true\n").Supported);
        Assert.False(HwTestVerdict.Parse("qsv", "[0]\nis_intel=false\nis_dgpu=false\n").Supported);
        var nv = HwTestVerdict.Parse("nvenc", "driver_ver=566.36\ncuda_ver=12.7\ncuda_devices=1\nnvenc_ver=12.2\nnvenc_devices=1\n[general]\nnvenc_supported=true\n");
        Assert.True(nv.Supported);
        var no = HwTestVerdict.Parse("nvenc", "reason=nvml_lib\n[general]\nnvenc_supported=false\n");
        Assert.False(no.Supported);
        Assert.Equal("nvml_lib", no.Detail);
    }

    [Fact]
    public void Totales_y_renglones()
    {
        var t = new DiagTotals();
        var outs = new[] { new DiagOutput("transmisión horizontal", "AMD AMF H.264 (h264_texture_amf)", 6010, 0, 1800) };
        var s1 = new DiagSample(new DateTime(2026, 12, 20, 20, 0, 5), "EN VIVO", 8, 40, 70, 20, 60, 0, 0, 300, outs);
        var s2 = s1 with { At = s1.At.AddSeconds(5), AppCpuPct = 12, TotalCpuPct = 50, Gpu3dPct = 90, GpuEncodePct = 35, RenderFps = 58.5 };
        t.Add(s1); t.Add(s2);
        Assert.Equal(2, t.Samples);
        Assert.Equal(90, t.MaxGpu3d);
        Assert.Equal(35, t.MaxGpuEncode);
        Assert.Equal(10, t.AvgAppCpu);
        Assert.Equal(58.5, t.MinFps);
        string line = DiagTotals.FormatSample(s2);
        Assert.Contains("20:00:10", line);
        Assert.Contains("GPU 3D 90.0 %", line);
        Assert.Contains("h264_texture_amf", line);
        Assert.Contains("perdidos 0/1800", line);
        Assert.Contains("transmisión horizontal: AMD AMF", t.Summary());
        // Sin contadores de la tarjeta (el runner): «—», no un error.
        Assert.Contains("GPU 3D —", DiagTotals.FormatSample(s1 with { Gpu3dPct = null }));
    }
}
