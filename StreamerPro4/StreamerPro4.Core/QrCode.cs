using System.Text;

namespace StreamerPro4.Core;

/// <summary>
/// Código QR (ISO/IEC 18004) para el anuncio en pantalla: modo de bytes, corrección M, versiones 1 a 10 (hasta 213 bytes:
/// un enlace largo cabe de sobra). Sin paquetes de afuera. Se comprueba leyéndolo con otro programa (docs de la prueba).
/// </summary>
public static class QrCode
{
    // Corrección M, por versión (1..10): códigos de corrección por bloque y cantidad de bloques.
    static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
    static readonly int[] Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
    public const int MaxVersion = 10;

    /// <summary>La matriz [fila, columna] (true = oscuro), sin la zona blanca de alrededor. null si no cabe.</summary>
    public static bool[,]? Encode(string text)
    {
        byte[] data = Encoding.UTF8.GetBytes(text);
        int version = 1;
        while (version <= MaxVersion && 4 + LengthBits(version) + data.Length * 8 > DataCodewords(version) * 8) version++;
        if (version > MaxVersion) return null;

        var bits = new List<bool>();
        void Put(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
        Put(4, 4);
        Put(data.Length, LengthBits(version));
        foreach (byte b in data) Put(b, 8);
        int capacity = DataCodewords(version) * 8;
        Put(0, Math.Min(4, capacity - bits.Count));
        Put(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var words = new byte[capacity / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) words[i >> 3] |= (byte)(0x80 >> (i & 7));

        byte[] all = Interleave(words, version);
        int size = version * 4 + 17;
        bool[,]? best = null;
        int bestScore = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            var m = new bool[size, size];
            var fixedAt = new bool[size, size];
            Patterns(m, fixedAt, version);
            Format(m, fixedAt, mask);
            Place(m, fixedAt, all, mask);
            int score = Penalty(m);
            if (score < bestScore) { bestScore = score; best = m; }
        }
        return best;
    }

    static int LengthBits(int version) => version <= 9 ? 8 : 16;

    /// <summary>Módulos libres para datos y corrección (sin patrones, formato ni versión).</summary>
    static int RawModules(int v)
    {
        int r = (16 * v + 128) * v + 64;
        if (v >= 2)
        {
            int n = v / 7 + 2;
            r -= (25 * n - 10) * n - 55;
            if (v >= 7) r -= 36;
        }
        return r;
    }

    static int DataCodewords(int v) => RawModules(v) / 8 - EccPerBlock[v] * Blocks[v];

    static byte[] Interleave(byte[] data, int v)
    {
        int nb = Blocks[v], ecc = EccPerBlock[v], raw = RawModules(v) / 8;
        int shortBlocks = nb - raw % nb, shortLen = raw / nb;
        byte[] divisor = Divisor(ecc);
        var blocks = new List<(byte[] Data, byte[] Ecc)>();
        for (int i = 0, k = 0; i < nb; i++)
        {
            int len = shortLen - ecc + (i < shortBlocks ? 0 : 1);
            var d = data[k..(k + len)];
            k += len;
            blocks.Add((d, Remainder(d, divisor)));
        }
        var result = new List<byte>(raw);
        for (int i = 0; i < blocks.Max(b => b.Data.Length); i++)
            foreach (var b in blocks) if (i < b.Data.Length) result.Add(b.Data[i]);
        for (int i = 0; i < ecc; i++)
            foreach (var b in blocks) result.Add(b.Ecc[i]);
        return result.ToArray();
    }

    static byte Multiply(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    static byte[] Divisor(int degree)
    {
        var r = new byte[degree];
        r[degree - 1] = 1;
        byte root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                r[j] = Multiply(r[j], root);
                if (j + 1 < degree) r[j] ^= r[j + 1];
            }
            root = Multiply(root, 2);
        }
        return r;
    }

    static byte[] Remainder(byte[] data, byte[] divisor)
    {
        var r = new byte[divisor.Length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ r[0]);
            Array.Copy(r, 1, r, 0, r.Length - 1);
            r[^1] = 0;
            for (int i = 0; i < r.Length; i++) r[i] ^= Multiply(divisor[i], factor);
        }
        return r;
    }

    static void Patterns(bool[,] m, bool[,] f, int v)
    {
        int n = m.GetLength(0);
        void Set(int row, int col, bool dark) { m[row, col] = dark; f[row, col] = true; }
        for (int i = 0; i < n; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        void Finder(int cy, int cx)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), y = cy + dy, x = cx + dx;
                    if (y >= 0 && y < n && x >= 0 && x < n) Set(y, x, d != 2 && d != 4);
                }
        }
        Finder(3, 3); Finder(3, n - 4); Finder(n - 4, 3);
        int[] at = Alignment(v);
        for (int i = 0; i < at.Length; i++)
            for (int j = 0; j < at.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == at.Length - 1) || (i == at.Length - 1 && j == 0)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++) Set(at[i] + dy, at[j] + dx, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        if (v < 7) return;
        int rem = v;
        for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        int info = v << 12 | rem;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((info >> i) & 1) != 0;
            int a = n - 11 + i % 3, b = i / 3;
            Set(b, a, bit); Set(a, b, bit);
        }
    }

    static int[] Alignment(int v)
    {
        if (v == 1) return Array.Empty<int>();
        int count = v / 7 + 2, step = (v * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var r = new int[count];
        r[0] = 6;
        for (int i = count - 1, pos = v * 4 + 10; i >= 1; i--, pos -= step) r[i] = pos;
        return r;
    }

    static void Format(bool[,] m, bool[,] f, int mask)
    {
        int n = m.GetLength(0), rem = mask; // M = 00 delante de la máscara
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int bits = (mask << 10 | rem) ^ 0x5412;
        bool Bit(int i) => ((bits >> i) & 1) != 0;
        void Set(int col, int row, bool dark) { m[row, col] = dark; f[row, col] = true; }
        for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
        Set(8, 7, Bit(6)); Set(8, 8, Bit(7)); Set(7, 8, Bit(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
        for (int i = 0; i < 8; i++) Set(n - 1 - i, 8, Bit(i));
        for (int i = 8; i < 15; i++) Set(8, n - 15 + i, Bit(i));
        Set(8, n - 8, true);
    }

    static void Place(bool[,] m, bool[,] f, byte[] data, int mask)
    {
        int n = m.GetLength(0), i = 0;
        for (int right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < n; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j, y = ((right + 1) & 2) == 0 ? n - 1 - vert : vert;
                    if (f[y, x]) continue;
                    bool dark = i < data.Length * 8 && ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                    i++;
                    m[y, x] = dark ^ Masked(mask, x, y);
                }
        }
    }

    static bool Masked(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0,
        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    static int Penalty(bool[,] m)
    {
        int n = m.GetLength(0), score = 0, dark = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int a = 0; a < n; a++)
            {
                bool At(int b) => pass == 0 ? m[a, b] : m[b, a];
                for (int b = 0, run = 0; b < n; b++)
                {
                    run = b > 0 && At(b) == At(b - 1) ? run + 1 : 1;
                    if (run == 5) score += 3; else if (run > 5) score++;
                    if (b < 10) continue;
                    int bits = 0;
                    for (int k = 0; k < 11; k++) bits = bits << 1 | (At(b - 10 + k) ? 1 : 0);
                    if (bits is 0b10111010000 or 0b00001011101) score += 40;
                }
            }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (m[y, x]) dark++;
                if (y > 0 && x > 0 && m[y, x] == m[y - 1, x] && m[y, x] == m[y, x - 1] && m[y, x] == m[y - 1, x - 1]) score += 3;
            }
        return score + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
    }
}
