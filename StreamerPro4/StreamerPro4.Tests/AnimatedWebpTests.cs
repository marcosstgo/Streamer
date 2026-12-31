using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using StreamerPro4.Core;
using Xunit;

namespace StreamerPro4.Tests;

public class AnimatedWebpTests
{
    static byte[] Chunk(string tag, params byte[] data)
    {
        var b = new List<byte>(Encoding.ASCII.GetBytes(tag));
        b.AddRange(BitConverter.GetBytes(data.Length)); b.AddRange(data);
        if (data.Length % 2 == 1) b.Add(0);
        return b.ToArray();
    }
    static byte[] U24(int v) => new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16) };
    static byte[] Riff(params byte[][] chunks)
    {
        var body = Encoding.ASCII.GetBytes("WEBP").Concat(chunks.SelectMany(c => c)).ToArray();
        return Encoding.ASCII.GetBytes("RIFF").Concat(BitConverter.GetBytes(body.Length)).Concat(body).ToArray();
    }
    /// <summary>El contenido «VP8L» es el color del cuadro: el lector de mentira lo rellena.</summary>
    static byte[] Frame(int x, int y, int w, int h, int ms, byte flags, byte[] color) =>
        Chunk("ANMF", U24(x / 2).Concat(U24(y / 2)).Concat(U24(w - 1)).Concat(U24(h - 1)).Concat(U24(ms)).Append(flags).Concat(Chunk("VP8L", color)).ToArray());
    static byte[] Sample(byte vflags = 0x12) => Riff(
        Chunk("VP8X", new byte[] { vflags, 0, 0, 0 }.Concat(U24(3)).Concat(U24(1)).ToArray()),
        Chunk("ANIM", 0, 0, 0, 0, 0, 0),
        Frame(0, 0, 4, 2, 40, 0, new byte[] { 255, 0, 0, 255 }),
        Frame(2, 0, 2, 2, 0, 1, new byte[] { 0, 0, 255, 128 }),   // se mezcla y después se borra
        Frame(0, 0, 2, 2, 80, 2, new byte[] { 0, 0, 0, 0 }));      // no se mezcla: deja hueco

    [Fact]
    public void Frames_become_a_looping_png_with_transparency_and_times()
    {
        var a = AnimatedWebp.Parse(Sample());
        Assert.Equal((4, 2, 3), (a.W, a.H, a.Frames.Count));
        using var ms = new MemoryStream();
        int next = 0;
        AnimatedWebp.WriteApng(a, still =>
        {
            Assert.Equal("RIFF", Encoding.ASCII.GetString(still, 0, 4));
            Assert.Equal(still.Length - 8, BitConverter.ToInt32(still, 4));
            var f = a.Frames[next++];
            return (f.W, f.H, Enumerable.Range(0, f.W * f.H).SelectMany(_ => still.Skip(20).Take(4)).ToArray());
        }, ms);

        var d = ms.ToArray();
        var frames = new List<byte[]>(); var delays = new List<int>(); int seq = 0;
        for (int i = 8; i < d.Length;)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(i)); string tag = Encoding.ASCII.GetString(d, i + 4, 4);
            var data = d.AsSpan(i + 8, size).ToArray();
            if (tag == "acTL") Assert.Equal((3, 0), (BinaryPrimitives.ReadInt32BigEndian(data), BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4))));
            if (tag is "fcTL" or "fdAT") Assert.Equal(seq++, BinaryPrimitives.ReadInt32BigEndian(data));
            if (tag == "fcTL") delays.Add(BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(20)));
            if (tag is "IDAT" or "fdAT") frames.Add(Inflate(tag == "fdAT" ? data[4..] : data, 4, 2));
            i += 12 + size;
        }
        Assert.Equal(new[] { 40, 100, 80 }, delays);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, frames[0][..4]);
        Assert.Equal(new byte[] { 127, 0, 128, 255 }, frames[1][8..12]); // azul a la mitad sobre rojo
        Assert.Equal(new byte[8], frames[2][..8]);                         // el hueco
        Assert.Equal(new byte[8], frames[2][8..16]);                       // lo que se borró
    }

    static byte[] Inflate(byte[] z, int w, int h)
    {
        using var s = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress);
        using var o = new MemoryStream(); s.CopyTo(o);
        var raw = o.ToArray(); var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int i = 0; i < w * 4; i++) px[y * w * 4 + i] = (byte)(raw[y * (w * 4 + 1) + 1 + i] + (y == 0 ? 0 : px[(y - 1) * w * 4 + i]));
        return px;
    }

    [Fact]
    public void Only_animated_webp_is_converted_and_broken_files_are_refused()
    {
        string p = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(p, Sample()); Assert.True(AnimatedWebp.IsAnimated(p));
            File.WriteAllBytes(p, Sample(0x10)); Assert.False(AnimatedWebp.IsAnimated(p));
            File.WriteAllBytes(p, new byte[] { 1, 2 }); Assert.False(AnimatedWebp.IsAnimated(p));
        }
        finally { File.Delete(p); }
        Assert.Throws<InvalidDataException>(() => AnimatedWebp.Parse(new byte[] { 1, 2, 3 }));
        Assert.Throws<InvalidDataException>(() => AnimatedWebp.Parse(Sample()[..40]));
    }

    [Fact]
    public void Animated_overlay_is_never_the_game_of_the_vertical()
    {
        var overlay = new SourceConfig { Id = "capa", Kind = SourceKind.Media, Settings = { [Overlays.Key] = "true" } };
        var game = new SourceConfig { Id = "juego", Kind = SourceKind.Game };
        Assert.Equal("juego", VerticalMath.FindGame(new[] { overlay, game }, null)!.Id);
        Assert.True(Overlays.IsAnimation("Alerta.WEBM"));
        Assert.False(Overlays.IsAnimation("logo.webp"));
    }
}
