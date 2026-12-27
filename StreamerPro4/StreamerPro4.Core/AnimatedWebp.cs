using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace StreamerPro4.Core;

/// <summary>Imágenes y animaciones que van encima (logos, marcos, alertas): qué fuente le toca a cada archivo.</summary>
public static class Overlays
{
    /// <summary>Marca de una animación puesta desde «Imagen»: es una capa, no «el juego» del vertical.</summary>
    public const string Key = "capa";
    static readonly string[] Animations = { ".webm", ".mov", ".mp4", ".mkv", ".m4v", ".avi", ".flv", ".ts", ".apng" };

    /// <summary>image_source enseña un video congelado en el primer cuadro: esos van con la fuente de video, en bucle.</summary>
    public static bool IsAnimation(string path) => Animations.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>¿Es una capa (imagen o animación puesta como imagen)?</summary>
    public static bool Is(SourceConfig c) => c.Kind == SourceKind.Image || c.Kind == SourceKind.Media && c.Settings.ContainsKey(Key);
}

/// <summary>
/// WebP animado. El FFmpeg de OBS lee los WebP fijos pero no los animados («image data not found»: no se ve nada). Aquí se
/// separan los cuadros, cada uno como un WebP fijo (que sí se lee), y se arman en un PNG animado: sin pérdida, con su
/// transparencia y sus tiempos, y la fuente de video de OBS lo toca en bucle.
/// </summary>
public static class AnimatedWebp
{
    /// <summary>Un cuadro: dónde va, cuánto dura, si se mezcla con lo de abajo, si se borra después, y su WebP fijo.</summary>
    public sealed record Frame(int X, int Y, int W, int H, int Ms, bool Blend, bool Clear, byte[] Still);
    public sealed record Animation(int W, int H, IReadOnlyList<Frame> Frames);

    public static bool IsAnimated(string path)
    {
        try
        {
            using var f = File.OpenRead(path);
            Span<byte> h = stackalloc byte[21];
            return f.ReadAtLeast(h, 21, false) == 21 && Tag(h, 0, "RIFF") && Tag(h, 8, "WEBP") && Tag(h, 12, "VP8X") && (h[20] & 0x02) != 0;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static bool Tag(ReadOnlySpan<byte> d, int at, string tag) => d.Length >= at + 4 && d.Slice(at, 4).SequenceEqual(Encoding.ASCII.GetBytes(tag));
    static int U24(ReadOnlySpan<byte> d, int at) => d[at] | d[at + 1] << 8 | d[at + 2] << 16;

    /// <summary>Los trozos (nombre, dónde empieza el contenido, cuánto mide) de un pedazo de RIFF; se detiene en lo que esté cortado.</summary>
    static IEnumerable<(string Tag, int At, int Size)> Chunks(byte[] d, int from, int to)
    {
        while (from + 8 <= to)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(from + 4));
            if (size > (uint)(to - from - 8)) yield break;
            yield return (Encoding.ASCII.GetString(d, from, 4), from + 8, (int)size);
            from += 8 + (int)size + ((int)size & 1);
        }
    }

    public static Animation Parse(byte[] d)
    {
        if (!Tag(d, 0, "RIFF") || !Tag(d, 8, "WEBP")) throw new InvalidDataException("no es un WebP");
        int w = 0, h = 0;
        var frames = new List<Frame>();
        foreach (var (tag, at, size) in Chunks(d, 12, d.Length))
        {
            if (tag == "VP8X" && size >= 10) { w = U24(d, at + 4) + 1; h = U24(d, at + 7) + 1; }
            if (tag != "ANMF" || size < 16) continue;
            int fw = U24(d, at + 6) + 1, fh = U24(d, at + 9) + 1;
            var still = Still(d, at + 16, at + size, fw, fh);
            if (still == null) continue;
            byte flags = d[at + 15];
            frames.Add(new Frame(U24(d, at) * 2, U24(d, at + 3) * 2, fw, fh, U24(d, at + 12), (flags & 2) == 0, (flags & 1) != 0, still));
        }
        if (w == 0 || h == 0 || (long)w * h > 8192L * 8192 || frames.Count == 0) throw new InvalidDataException("el WebP no trae cuadros");
        return new Animation(w, h, frames);
    }

    /// <summary>Los trozos de imagen de un cuadro como un archivo WebP fijo.</summary>
    static byte[]? Still(byte[] d, int from, int to, int w, int h)
    {
        var parts = Chunks(d, from, to).Where(c => c.Tag is "ALPH" or "VP8 " or "VP8L").ToList();
        if (!parts.Any(c => c.Tag is "VP8 " or "VP8L")) return null;
        using var body = new MemoryStream();
        body.Write("WEBP"u8);
        Span<byte> n = stackalloc byte[4];
        if (parts.Any(c => c.Tag == "ALPH"))
        {
            body.Write("VP8X"u8);
            BinaryPrimitives.WriteUInt32LittleEndian(n, 10); body.Write(n);
            int a = w - 1, b = h - 1;
            body.Write(new byte[] { 0x10, 0, 0, 0, (byte)a, (byte)(a >> 8), (byte)(a >> 16), (byte)b, (byte)(b >> 8), (byte)(b >> 16) });
        }
        foreach (var (tag, at, size) in parts)
        {
            body.Write(Encoding.ASCII.GetBytes(tag));
            BinaryPrimitives.WriteUInt32LittleEndian(n, (uint)size); body.Write(n);
            body.Write(d, at, size);
            if ((size & 1) != 0) body.WriteByte(0);
        }
        using var file = new MemoryStream();
        file.Write("RIFF"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(n, (uint)body.Length); file.Write(n);
        body.WriteTo(file);
        return file.ToArray();
    }

    /// <summary>
    /// Escribe el PNG animado. <paramref name="decode"/> lee un WebP fijo a RGBA (alfa directo) o devuelve null si no pudo.
    /// </summary>
    public static void WriteApng(Animation a, Func<byte[], (int W, int H, byte[] Rgba)?> decode, Stream output)
    {
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, a.W); BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), a.H);
        ihdr[8] = 8; ihdr[9] = 6; // 8 bits, RGBA
        Chunk(output, "IHDR", ihdr);
        var actl = new byte[8]; // cuadros, y 0 vueltas = sin fin
        BinaryPrimitives.WriteInt32BigEndian(actl, a.Frames.Count);
        Chunk(output, "acTL", actl);

        var canvas = new byte[a.W * a.H * 4];
        int seq = 0;
        for (int i = 0; i < a.Frames.Count; i++)
        {
            var f = a.Frames[i];
            if (decode(f.Still) is not { } img || img.W != f.W || img.H != f.H) throw new InvalidDataException($"no se pudo leer el cuadro {i + 1}");
            Draw(canvas, a.W, a.H, f, img.Rgba);
            var fctl = new byte[26];
            BinaryPrimitives.WriteInt32BigEndian(fctl, seq++);
            BinaryPrimitives.WriteInt32BigEndian(fctl.AsSpan(4), a.W); BinaryPrimitives.WriteInt32BigEndian(fctl.AsSpan(8), a.H);
            BinaryPrimitives.WriteUInt16BigEndian(fctl.AsSpan(20), (ushort)Math.Clamp(f.Ms <= 10 ? 100 : f.Ms, 1, 65535)); // sin tiempo: 100 ms, como los navegadores
            BinaryPrimitives.WriteUInt16BigEndian(fctl.AsSpan(22), 1000);
            Chunk(output, "fcTL", fctl);
            byte[] data = Compress(canvas, a.W, a.H);
            if (i == 0) Chunk(output, "IDAT", data);
            else
            {
                var fdat = new byte[data.Length + 4];
                BinaryPrimitives.WriteInt32BigEndian(fdat, seq++);
                data.CopyTo(fdat, 4);
                Chunk(output, "fdAT", fdat);
            }
            if (f.Clear)
                for (int y = Math.Max(0, f.Y); y < Math.Min(a.H, f.Y + f.H); y++)
                    if (f.X < a.W) Array.Clear(canvas, (y * a.W + f.X) * 4, Math.Min(f.W, a.W - f.X) * 4);
        }
        Chunk(output, "IEND", Array.Empty<byte>());
    }

    static void Draw(byte[] canvas, int cw, int ch, Frame f, byte[] src)
    {
        for (int y = 0; y < f.H && f.Y + y < ch; y++)
            for (int x = 0; x < f.W && f.X + x < cw; x++)
            {
                int s = (y * f.W + x) * 4, d = ((f.Y + y) * cw + f.X + x) * 4;
                int sa = src[s + 3], da = canvas[d + 3];
                if (!f.Blend || sa == 255 || da == 0) { canvas[d] = src[s]; canvas[d + 1] = src[s + 1]; canvas[d + 2] = src[s + 2]; canvas[d + 3] = src[s + 3]; continue; }
                if (sa == 0) continue;
                int back = da * (255 - sa) / 255, oa = sa + back;
                for (int c = 0; c < 3; c++) canvas[d + c] = (byte)((src[s + c] * sa + canvas[d + c] * back) / oa);
                canvas[d + 3] = (byte)oa;
            }
    }

    /// <summary>Filas con el filtro «Up» (lo quieto queda en ceros) y zlib.</summary>
    static byte[] Compress(byte[] rgba, int w, int h)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true))
        {
            int stride = w * 4;
            var row = new byte[stride + 1];
            row[0] = 2;
            for (int y = 0; y < h; y++)
            {
                for (int i = 0; i < stride; i++) row[i + 1] = (byte)(rgba[y * stride + i] - (y == 0 ? 0 : rgba[(y - 1) * stride + i]));
                z.Write(row);
            }
        }
        return ms.ToArray();
    }

    static void Chunk(Stream o, string tag, byte[] data)
    {
        Span<byte> n = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(n, data.Length); o.Write(n);
        var t = Encoding.ASCII.GetBytes(tag);
        o.Write(t); o.Write(data);
        uint c = 0xFFFFFFFF;
        foreach (byte b in t) c = Crc[(c ^ b) & 0xFF] ^ c >> 8;
        foreach (byte b in data) c = Crc[(c ^ b) & 0xFF] ^ c >> 8;
        BinaryPrimitives.WriteUInt32BigEndian(n, ~c); o.Write(n);
    }

    static readonly uint[] Crc = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1;
        return c;
    }).ToArray();
}
