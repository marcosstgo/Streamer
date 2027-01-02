using System.Diagnostics;
using StreamerPro4.Camara;
using StreamerPro4.Obs;
using Xunit;

namespace StreamerPro4.Tests;

/// <summary>La cámara en un programa aparte: cuál va, qué se le pide y que nada raro del otro lado pase a la app.</summary>
public unsafe class CameraAsideTests
{
    [Theory]
    [InlineData("GoPro Webcam:", true)]
    [InlineData("gopro webcam:", true)]
    [InlineData("OBS Virtual Camera:", false)]
    [InlineData("Streamer X:\\\\?\\usb#22vid_19f7", false)]
    [InlineData("USB Video (GoPro Webcam):", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Solo_la_gopro_va_aparte(string? id, bool va) => Assert.Equal(va, CamaraAparte.Va(id));

    [Fact]
    public void El_tamano_y_los_cuadros_salen_de_los_ajustes_de_siempre()
    {
        Assert.Equal((1920, 1080, 30.0), ObsCameraAside.Size(1, "1920x1080", 333333, 60) is var (w, h, f) ? (w, h, Math.Round(f, 2)) : default);
        Assert.Equal((1280, 720, 60.0), ObsCameraAside.Size(1, "1280x720", -1, 60)); // los del lienzo
        Assert.Equal((0, 0, 60.0), ObsCameraAside.Size(0, "1920x1080", 333333, 60)); // automático
        Assert.Equal((0, 0, 60.0), ObsCameraAside.Size(1, "raro", 333333, 60));
        Assert.Equal((0, 0, 60.0), ObsCameraAside.Size(1, null, 333333, 60));
    }

    [Fact]
    public void Los_modos_se_agrupan_por_tamano_y_lo_que_no_se_entiende_se_ignora()
    {
        var m = ObsCameraAside.ParseModes(new[] { "1920\t1080\t29.97\t4", "1920\t1080\t59.94\t4", "1920\t1080\t29.97\t2", "1280\t720\t29.97\t8", "x\t1\t1\t1", "", "0\t0\t30\t4" });
        Assert.Equal(2, m.Count);
        Assert.Equal(new[] { 59.94, 29.97 }, m[0].Fps);
        Assert.Equal(new long[] { 301, 201 }, m[0].Formats);
        Assert.Empty(m[1].Formats);
    }

    static (Canal App, Canal Camara) Par()
    {
        string n = "sp4-prueba-" + Guid.NewGuid().ToString("N");
        long total = Canal.Total(640, 480);
        var app = Canal.Crear(n, total);
        return (app, Canal.Abrir(n, total));
    }

    [Fact]
    public void Un_cuadro_llega_igual_y_solo_una_vez()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (app, cam) = Par();
        using (app) using (cam)
        {
            var datos = new byte[640 * 480 * 2];
            new Random(3).NextBytes(datos);
            fixed (byte* p = datos)
            {
                Assert.False(app.Leer(0, out _));
                Assert.True(cam.Escribir(p, datos.Length, Formato.YUY2, 640, 480, false, Stopwatch.GetTimestamp()));
                Assert.True(app.Hay.WaitOne(1000));
                Assert.True(app.Leer(0, out var c));
                Assert.Equal((640, 480, 1280, Formato.YUY2), (c.Ancho, c.Alto, c.Paso, c.Formato));
                Assert.True(new Span<byte>(c.Datos, datos.Length).SequenceEqual(datos));
                Assert.True(app.SigueEntero(c));
                Assert.False(app.Leer(c.Numero, out _));
                Assert.False(cam.Escribir(p, 100, Formato.YUY2, 640, 480, false, 0)); // cortado
                Assert.False(cam.Escribir(p, long.MaxValue, Formato.BGRX, 4096, 4096, false, 0)); // no cabe
            }
        }
    }

    [Fact]
    public void Nadie_escribe_encima_del_cuadro_que_se_esta_leyendo()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (app, cam) = Par();
        using (app) using (cam)
        {
            int largo = 640 * 480 * 2, buenos = 0;
            using var fin = new CancellationTokenSource();
            var escribe = Task.Run(() =>
            {
                var datos = new byte[largo];
                for (int n = 1; !fin.IsCancellationRequested; n++)
                {
                    Array.Fill(datos, (byte)n);
                    fixed (byte* p = datos) cam.Escribir(p, largo, Formato.YUY2, 640, 480, false, Stopwatch.GetTimestamp());
                }
            });
            long visto = 0;
            try
            {
            for (var t = Stopwatch.StartNew(); t.ElapsedMilliseconds < 1500;)
            {
                if (!app.Leer(visto, out var c)) continue;
                Assert.True(c.Numero > visto);
                var s = new Span<byte>(c.Datos, largo);
                byte uno = s[0];
                if (buenos % 20 == 0) Thread.Sleep(5); // un lector atrasado muchos cuadros
                Assert.Equal(-1, s.IndexOfAnyExcept(uno));
                Assert.True(app.SigueEntero(c));
                app.Soltar();
                visto = c.Numero; buenos++;
            }
            }
            finally { fin.Cancel(); escribe.Wait(); } // antes de soltar la memoria, pase lo que pase
            Assert.True(buenos > 50, $"{buenos}");
        }
    }

    [Fact]
    public void Basura_y_medidas_imposibles_no_pasan()
    {
        if (!OperatingSystem.IsWindows()) return;
        var (app, cam) = Par();
        using (app) using (cam)
        {
            foreach (var (w, h, f) in new[] { (int.MaxValue, int.MaxValue, 8), (-1920, 1080, 4), (4096, 4096, 99), (0, 0, 2), (4096, 4096, 8), (641, 480, 4) })
            {
                cam.Mentir(w, h, f);
                Assert.False(app.Leer(0, out _), $"{w}x{h} {f}");
            }
            var r = new Random(5);
            for (int i = 0; i < 2000; i++)
            {
                cam.Ensuciar(r);
                if (app.Leer(0, out var c)) Assert.True(Canal.BytesDe(c.Formato, c.Ancho, c.Alto) <= 640 * 480 * 4 + 4095);
            }
        }
    }
}
