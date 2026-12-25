namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the dots of a QR code (ISO/IEC 18004: model 2, byte mode, error correction M, the smallest version that fits),
/// for a slip drawn through a printer driver. An ESC/POS printer makes its own QR (QrReceipt).
/// </summary>
public static class QrCode
{
    // Error correction M, by version 1 to 20: codewords per block for correction, and blocks.
    static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26 };
    static readonly int[] Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16 };

    /// <summary>[x, y] true = black, without the quiet zone (4 modules on each side are the caller's).</summary>
    public static bool[,] Encode(byte[] data)
    {
        int version = 1;
        while (version < Blocks.Length && 4 + (version < 10 ? 8 : 16) + data.Length * 8 > DataCodewords(version) * 8) version++;
        if (version == Blocks.Length) throw new ArgumentException("too long for a QR", nameof(data));

        var bits = new List<bool>();
        void Put(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) != 0); }
        Put(4, 4); // byte mode
        Put(data.Length, version < 10 ? 8 : 16);
        foreach (var b in data) Put(b, 8);
        int capacity = DataCodewords(version) * 8;
        Put(0, Math.Min(4, capacity - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var words = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) words[i / 8] |= (byte)(0x80 >> (i % 8));

        return Best(version, Interleave(version, words));
    }

    static int Size(int version) => version * 4 + 17;

    /// <summary>Dots left for data after the finder, timing, alignment, format and version patterns.</summary>
    static int RawModules(int version)
    {
        int r = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            int n = version / 7 + 2;
            r -= (25 * n - 10) * n - 55;
            if (version >= 7) r -= 36;
        }
        return r;
    }

    static int DataCodewords(int version) => RawModules(version) / 8 - EccPerBlock[version] * Blocks[version];

    /// <summary>The data cut into blocks, each with its Reed-Solomon codewords, taken in turns.</summary>
    static byte[] Interleave(int version, byte[] data)
    {
        int blocks = Blocks[version], ecc = EccPerBlock[version], raw = RawModules(version) / 8;
        int shortBlocks = blocks - raw % blocks, shortLen = raw / blocks;
        var gen = Generator(ecc);
        var parts = new List<byte[]>();
        for (int i = 0, k = 0; i < blocks; i++)
        {
            int len = shortLen - ecc + (i < shortBlocks ? 0 : 1);
            var d = new byte[len];
            Array.Copy(data, k, d, 0, len);
            k += len;
            var block = new byte[shortLen + 1]; // a short block has a hole before its correction codewords
            d.CopyTo(block, 0);
            Remainder(d, gen).CopyTo(block, shortLen + 1 - ecc);
            parts.Add(block);
        }
        var o = new List<byte>(raw);
        for (int i = 0; i <= shortLen; i++)
            for (int j = 0; j < blocks; j++)
                if (i != shortLen - ecc || j >= shortBlocks) o.Add(parts[j][i]);
        return o.ToArray();
    }

    static byte[] Generator(int degree)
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

    static byte[] Remainder(byte[] data, byte[] gen)
    {
        var r = new byte[gen.Length];
        foreach (var b in data)
        {
            byte factor = (byte)(b ^ r[0]);
            Array.Copy(r, 1, r, 0, r.Length - 1);
            r[r.Length - 1] = 0;
            for (int i = 0; i < r.Length; i++) r[i] ^= Multiply(gen[i], factor);
        }
        return r;
    }

    /// <summary>A product in GF(2^8) modulo 0x11D.</summary>
    static byte Multiply(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= (y >> i & 1) * x;
        }
        return (byte)z;
    }

    /// <summary>The symbol under each of the 8 masks; the one a camera reads best (lowest penalty) stays.</summary>
    static bool[,] Best(int version, byte[] words)
    {
        bool[,]? best = null;
        int low = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            var m = Draw(version, words, mask);
            int p = Penalty(m);
            if (p < low) { low = p; best = m; }
        }
        return best!;
    }

    static bool[,] Draw(int version, byte[] words, int mask)
    {
        int size = Size(version);
        var m = new bool[size, size];
        var fixedDots = new bool[size, size];
        void Set(int x, int y, bool dark) { m[x, y] = dark; fixedDots[x, y] = true; }

        for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); } // timing
        void Finder(int cx, int cy)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), x = cx + dx, y = cy + dy;
                    if (x >= 0 && x < size && y >= 0 && y < size) Set(x, y, d != 2 && d != 4);
                }
        }
        Finder(3, 3); Finder(size - 4, 3); Finder(3, size - 4);
        var at = Alignment(version);
        for (int i = 0; i < at.Length; i++)
            for (int j = 0; j < at.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == at.Length - 1) || (i == at.Length - 1 && j == 0)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++) Set(at[i] + dx, at[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        // Format: error correction M (00) and the mask, with its BCH code.
        int rem = mask;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int f = (mask << 10 | rem) ^ 0x5412;
        bool F(int i) => (f >> i & 1) != 0;
        for (int i = 0; i <= 5; i++) Set(8, i, F(i));
        Set(8, 7, F(6)); Set(8, 8, F(7)); Set(7, 8, F(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, F(i));
        for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, F(i));
        for (int i = 8; i < 15; i++) Set(8, size - 15 + i, F(i));
        Set(8, size - 8, true);
        if (version >= 7)
        {
            rem = version;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int v = version << 12 | rem;
            for (int i = 0; i < 18; i++)
            {
                bool dark = (v >> i & 1) != 0;
                int a = size - 11 + i % 3, b = i / 3;
                Set(a, b, dark); Set(b, a, dark);
            }
        }

        // The codewords, in columns of two from the right, up and down in turns, each dot under the mask.
        int n = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int k = 0; k < size; k++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j, y = ((right + 1) & 2) == 0 ? size - 1 - k : k;
                    if (fixedDots[x, y]) continue;
                    bool dark = n < words.Length * 8 && (words[n >> 3] >> (7 - (n & 7)) & 1) != 0;
                    n++;
                    m[x, y] = dark ^ Masked(mask, x, y);
                }
        }
        return m;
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

    static int[] Alignment(int version)
    {
        if (version == 1) return Array.Empty<int>();
        int n = version / 7 + 2, step = (version * 4 + n * 2 + 1) / (n * 2 - 2) * 2;
        var r = new int[n];
        r[0] = 6;
        for (int i = n - 1, pos = Size(version) - 7; i >= 1; i--, pos -= step) r[i] = pos;
        return r;
    }

    static int Penalty(bool[,] m)
    {
        int size = m.GetLength(0), p = 0, dark = 0;
        for (int turn = 0; turn < 2; turn++)
            for (int a = 0; a < size; a++)
            {
                int run = 0;
                for (int b = 0; b < size; b++)
                {
                    bool At(int k) => turn == 0 ? m[k, a] : m[a, k];
                    run = b > 0 && At(b) == At(b - 1) ? run + 1 : 1;
                    if (run == 5) p += 3; else if (run > 5) p++;
                    // A finder look-alike: dark 1:1:3:1:1 with 4 light dots before or after it.
                    if (b + 7 > size || !(At(b) && !At(b + 1) && At(b + 2) && At(b + 3) && At(b + 4) && !At(b + 5) && At(b + 6))) continue;
                    bool Light(int from) { for (int k = from; k < from + 4; k++) if (k >= 0 && k < size && At(k)) return false; return true; }
                    if (Light(b - 4)) p += 40;
                    if (Light(b + 7)) p += 40;
                }
            }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (m[x, y]) dark++;
                if (x + 1 < size && y + 1 < size && m[x, y] == m[x + 1, y] && m[x, y] == m[x, y + 1] && m[x, y] == m[x + 1, y + 1]) p += 3;
            }
        return p + Math.Abs(dark * 20 - size * size * 10) / (size * size) * 10;
    }
}
