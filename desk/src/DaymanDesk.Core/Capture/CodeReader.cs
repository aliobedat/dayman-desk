using System.Text;

namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: what a QR code or a barcode on the receipt says. The dots come from the print job, not from a camera, so nothing is
/// searched at an angle; a code that is damaged beyond its own check says nothing. The content is only text for TaxCodes:
/// no link in it is ever opened.
/// </summary>
public static class CodeReader
{
    // Check bytes per block and blocks, versions 1 to 40, for the levels L, M, Q, H.
    static readonly byte[][] Check =
    {
        new byte[] { 7,10,15,20,26,18,20,24,30,18,20,24,26,30,22,24,28,30,28,28,28,28,30,30,26,28,30,30,30,30,30,30,30,30,30,30,30,30,30,30 },
        new byte[] { 10,16,26,18,24,16,18,22,22,26,30,22,22,24,24,28,28,26,26,26,26,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28,28 },
        new byte[] { 13,22,18,26,18,24,18,22,20,24,28,26,24,20,30,24,28,28,26,30,28,30,30,30,30,28,30,30,30,30,30,30,30,30,30,30,30,30,30,30 },
        new byte[] { 17,28,22,16,22,28,26,26,24,28,24,28,22,24,24,30,28,28,26,28,30,24,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30,30 },
    };
    static readonly byte[][] Blocks =
    {
        new byte[] { 1,1,1,1,1,2,2,2,2,4,4,4,4,4,6,6,6,6,7,8,8,9,9,10,12,12,12,13,14,15,16,17,18,19,19,20,21,22,24,25 },
        new byte[] { 1,1,1,2,2,4,4,4,5,5,5,8,9,9,10,10,11,13,14,16,17,17,18,20,21,23,25,26,28,29,31,33,35,37,38,40,43,45,47,49 },
        new byte[] { 1,1,2,2,4,4,6,6,8,8,8,10,12,16,12,17,16,18,21,20,23,23,25,27,29,34,34,35,38,40,43,45,48,51,53,56,59,62,65,68 },
        new byte[] { 1,1,2,4,4,4,5,6,8,8,11,11,16,16,18,16,19,21,25,25,25,34,30,32,35,37,40,42,45,48,51,54,57,60,63,66,70,74,77,81 },
    };
    static readonly byte[] Exp = new byte[512], Log = new byte[256];

    static CodeReader()
    {
        for (int i = 0, x = 1; i < 255; i++) { Exp[i] = Exp[i + 255] = (byte)x; Log[x] = (byte)i; x <<= 1; if (x > 255) x ^= 0x11D; }
    }

    // ---------------------------------------------------------------- finding, in a picture

    /// <summary>A code in a picture, in its dots. Text is null when it is damaged: it is still no text of the receipt.</summary>
    public readonly struct Found
    {
        public Found(string? text, bool qr, int left, int top, int right, int bottom) { Text = text; Qr = qr; Left = left; Top = top; Right = right; Bottom = bottom; }
        public string? Text { get; }
        public bool Qr { get; }
        public int Left { get; }
        public int Top { get; }
        public int Right { get; }
        public int Bottom { get; }
    }

    /// <summary>The codes in a picture of a page.</summary>
    public static List<Found> InPicture(MonoBitmap page)
    {
        var all = new List<Found>();
        try
        {
            foreach (var (grid, l, t, r, b) in Grids(page))
                if (Qr(grid) is { Length: > 0 } s && !all.Any(f => f.Qr && f.Left < r && l < f.Right && f.Top < b && t < f.Bottom)) all.Add(new Found(s, true, l, t, r, b));
            all.AddRange(BarsIn(page).Where(f => !all.Any(q => q.Left < f.Right && f.Left < q.Right && q.Top < f.Bottom && f.Top < q.Bottom)).ToList());
        }
        catch (IndexOutOfRangeException) { } // a shape that only looked like a code
        return all;
    }

    /// <summary>The picture without its codes: their dots are no letters.</summary>
    internal static MonoBitmap Without(MonoBitmap page, List<Found> codes)
    {
        if (codes.Count == 0) return page;
        var o = new MonoBitmap(page.Width, page.Height, (byte[])page.Pixels.Clone());
        foreach (var c in codes)
            for (int y = Math.Max(0, c.Top - 1); y <= Math.Min(o.Height - 1, c.Bottom + 1); y++)
                for (int x = Math.Max(0, c.Left - 2); x <= Math.Min(o.Width - 1, c.Right + 2); x++) o.Pixels[y * o.Width + x] = 0;
        return o;
    }

    /// <summary>What a picture that is one code says (a till that draws its QR as a bitmap).</summary>
    internal static string? Of(CodeFinder.Dots p)
    {
        // White around it: the finder looks for light runs.
        var m = new MonoBitmap(p.Width + 8, p.Height + 8);
        for (int y = 0; y < p.Height; y++) for (int x = 0; x < p.Width; x++) if (p[x, y]) m.Pixels[(y + 4) * m.Width + x + 4] = 1;
        return InPicture(m).Select(f => f.Text).FirstOrDefault(t => t != null);
    }

    /// <summary>The three corner squares of a QR (1 dark, 1 light, 3 dark, 1 light, 1 dark, across and down) give its size and its dots.</summary>
    static IEnumerable<(bool[,] Dots, int L, int T, int R, int B)> Grids(MonoBitmap m)
    {
        var corners = new List<(double X, double Y, double Dot)>();
        var run = new int[5];
        for (int y = 0; y < m.Height; y++)
        {
            Array.Clear(run, 0, 5);
            int o = y * m.Width, start = 0;
            bool dark = false;
            for (int x = 0; x <= m.Width; x++)
            {
                bool d = x < m.Width && m.Pixels[o + x] != 0;
                if (d == dark && x < m.Width) continue;
                if (dark || run[4] > 0 || x > 0)
                {
                    Array.Copy(run, 1, run, 0, 4);
                    run[4] = x - start;
                    if (dark && Ringed(run, out double dot))
                    {
                        double cx = x - (run[4] + run[3] + run[2] / 2.0);
                        if (Down(m, (int)cx, y, dot) is { } cy && !corners.Any(c => Math.Abs(c.X - cx) <= 2 * dot && Math.Abs(c.Y - cy) <= 2 * dot)) corners.Add((cx, cy, dot));
                    }
                }
                start = x;
                dark = d;
            }
        }
        if (corners.Count is < 3 or > 300) yield break;
        foreach (var a in corners)
            foreach (var b in corners.Where(b => b.X - a.X >= 13 && Math.Abs(b.Y - a.Y) <= a.Dot && Math.Abs(b.Dot - a.Dot) <= 0.4 * a.Dot))
                foreach (var c in corners)
                {
                    double w = b.X - a.X, h = c.Y - a.Y;
                    if (Math.Abs(c.X - a.X) > a.Dot || Math.Abs(w - h) > 1.5 * a.Dot) continue;
                    int n = (int)Math.Round((w / a.Dot + 7 - 17) / 4) * 4 + 17;
                    if (n is < 21 or > 177 || Math.Abs(w / a.Dot + 7 - n) > 0.12 * n) continue;
                    double dx = w / (n - 7), dy = h / (n - 7), x0 = a.X - 3.5 * dx, y0 = a.Y - 3.5 * dy;
                    var grid = new bool[n, n];
                    bool inside = true;
                    for (int y = 0; y < n && inside; y++)
                        for (int x = 0; x < n; x++)
                        {
                            int px = (int)(x0 + (x + 0.5) * dx), py = (int)(y0 + (y + 0.5) * dy);
                            if (px < 0 || py < 0 || px >= m.Width || py >= m.Height) { inside = false; break; }
                            grid[y, x] = m.Pixels[py * m.Width + px] != 0;
                        }
                    if (inside) yield return (grid, (int)x0, (int)y0, (int)(x0 + n * dx), (int)(y0 + n * dy));
                }
    }

    static bool Ringed(int[] r, out double dot)
    {
        int all = r[0] + r[1] + r[2] + r[3] + r[4];
        dot = all / 7.0;
        if (r[0] == 0 || r[4] == 0 || all < 7) return false;
        double off = Math.Max(0.6 * dot, 0.99);
        return Math.Abs(r[0] - dot) < off && Math.Abs(r[1] - dot) < off && Math.Abs(r[2] - 3 * dot) < 2 * off && Math.Abs(r[3] - dot) < off && Math.Abs(r[4] - dot) < off;
    }

    static double? Down(MonoBitmap m, int x, int y, double dot)
    {
        bool Dark(int yy) => yy >= 0 && yy < m.Height && m.Pixels[yy * m.Width + x] != 0;
        int Run(ref int yy, int step, bool dark) { int n = 0; while (yy >= 0 && yy < m.Height && Dark(yy) == dark) { yy += step; n++; } return n; }
        if (!Dark(y)) return null;
        int up = y - 1, down = y;
        var r = new int[5];
        r[2] = Run(ref up, -1, true);
        r[1] = Run(ref up, -1, false);
        r[0] = Run(ref up, -1, true);
        int top = up + 1;
        r[2] += Run(ref down, 1, true);
        r[3] = Run(ref down, 1, false);
        r[4] = Run(ref down, 1, true);
        return Ringed(r, out double d) && Math.Abs(d - dot) < 0.35 * dot + 0.5 ? (top + down) / 2.0 : null;
    }

    // ---------------------------------------------------------------- a QR's dots into its text

    /// <summary>The text of a QR code from its dots (true is dark), or null.</summary>
    public static string? Qr(bool[,] dark)
    {
        int n = dark.GetLength(0), version = (n - 17) / 4;
        if (n != dark.GetLength(1) || n < 21 || n > 177 || (n - 17) % 4 != 0) return null;
        // The level and the mask, written twice.
        int a = 0, b = 0;
        for (int i = 0; i < 15; i++)
        {
            var (x, y) = i < 6 ? (8, i) : i < 8 ? (8, i + 1) : i == 8 ? (7, 8) : (14 - i, 8);
            if (dark[y, x]) a |= 1 << i;
            (x, y) = i < 8 ? (n - 1 - i, 8) : (8, n - 15 + i);
            if (dark[y, x]) b |= 1 << i;
        }
        int format = -1, least = 4;
        for (int f = 0; f < 32; f++)
        {
            int rest = f;
            for (int i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
            int bits = (f << 10 | rest) ^ 0x5412, d = Math.Min(Ones(bits ^ a), Ones(bits ^ b));
            if (d < least) { least = d; format = f; }
        }
        if (format < 0) return null;
        int level = new[] { 1, 0, 3, 2 }[format >> 3], mask = format & 7;

        var words = Words(dark, n, version, mask);
        int blocks = Blocks[level][version - 1], check = Check[level][version - 1], shortLen = words.Length / blocks, longs = words.Length % blocks;
        var data = new List<byte>();
        for (int k = 0; k < blocks; k++)
        {
            int len = shortLen + (k >= blocks - longs ? 1 : 0), dl = len - check;
            var block = new byte[len];
            for (int i = 0; i < dl; i++) block[i] = words[i < shortLen - check ? i * blocks + k : (shortLen - check) * blocks + k - (blocks - longs)];
            for (int i = 0; i < check; i++) block[dl + i] = words[words.Length - check * blocks + i * blocks + k];
            if (!Mend(block, check)) return null;
            for (int i = 0; i < dl; i++) data.Add(block[i]);
        }
        return Text(data.ToArray(), version);
    }

    static int Ones(int v) { int n = 0; for (; v != 0; v &= v - 1) n++; return n; }

    static byte[] Words(bool[,] dark, int n, int version, int mask)
    {
        // What is not data: the corners with their level, the two rulers, the small squares, the version.
        var used = new bool[n, n];
        void Fill(int x0, int y0, int w, int h) { for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) used[y, x] = true; }
        Fill(0, 0, 9, 9); Fill(n - 8, 0, 8, 9); Fill(0, n - 8, 9, 8); Fill(6, 0, 1, n); Fill(0, 6, n, 1);
        if (version > 1)
        {
            int many = version / 7 + 2, step = version == 32 ? 26 : (version * 4 + many * 2 + 1) / (many * 2 - 2) * 2;
            var at = new int[many];
            at[0] = 6;
            for (int i = many - 1, p = n - 7; i >= 1; i--, p -= step) at[i] = p;
            for (int i = 0; i < many; i++) for (int j = 0; j < many; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == many - 1 || i == many - 1 && j == 0)) Fill(at[i] - 2, at[j] - 2, 5, 5);
        }
        if (version >= 7) { Fill(n - 11, 0, 3, 6); Fill(0, n - 11, 6, 3); }
        int free = 0;
        foreach (bool u in used) if (!u) free++;
        var words = new byte[free / 8];
        int bit = 0;
        for (int right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int v = 0; v < n; v++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j, y = ((right + 1) & 2) == 0 ? n - 1 - v : v;
                    if (used[y, x] || bit >= words.Length * 8) continue;
                    bool flip = mask switch
                    {
                        0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0, 4 => (x / 3 + y / 2) % 2 == 0,
                        5 => x * y % 2 + x * y % 3 == 0, 6 => (x * y % 2 + x * y % 3) % 2 == 0, _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                    };
                    if (dark[y, x] != flip) words[bit >> 3] |= (byte)(128 >> (bit & 7));
                    bit++;
                }
        }
        return words;
    }

    static byte Times(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];

    /// <summary>Repairs a block with its check bytes (a logo over the middle of a code, a speck); false when it cannot.</summary>
    static bool Mend(byte[] block, int check)
    {
        byte[] Signs()
        {
            var s = new byte[check];
            for (int i = 0; i < check; i++) { byte v = 0; foreach (byte c in block) v = (byte)(Times(v, Exp[i]) ^ c); s[i] = v; }
            return s;
        }
        var sign = Signs();
        if (sign.All(v => v == 0)) return true;
        // Berlekamp and Massey: the shortest rule that makes the signs names the wrong places.
        var rule = new byte[check + 1];
        var old = new byte[check + 1];
        rule[0] = old[0] = 1;
        int errors = 0, since = 1;
        byte last = 1;
        for (int i = 0; i < check; i++)
        {
            byte off = sign[i];
            for (int j = 1; j <= errors; j++) off ^= Times(rule[j], sign[i - j]);
            if (off == 0) { since++; continue; }
            var before = (byte[])rule.Clone();
            byte k = Times(off, Exp[255 - Log[last]]);
            for (int j = since; j <= check; j++) rule[j] ^= Times(k, old[j - since]);
            if (2 * errors <= i) { errors = i + 1 - errors; old = before; last = off; since = 1; }
            else since++;
        }
        if (errors * 2 > check) return false;
        var places = new List<int>();
        for (int p = 0; p < block.Length; p++)
        {
            byte v = 0;
            for (int j = errors; j >= 0; j--) v = (byte)(Times(v, Exp[(255 - p) % 255]) ^ rule[j]);
            if (v == 0) places.Add(p);
        }
        if (places.Count != errors) return false;
        // The value at each place: the signs are the sums of value times place to the power i.
        var m = new byte[errors, errors + 1];
        for (int i = 0; i < errors; i++)
        {
            for (int j = 0; j < errors; j++) m[i, j] = Exp[places[j] * i % 255];
            m[i, errors] = sign[i];
        }
        for (int c = 0; c < errors; c++)
        {
            int r = c;
            while (r < errors && m[r, c] == 0) r++;
            if (r == errors) return false;
            for (int j = 0; j <= errors; j++) (m[r, j], m[c, j]) = (m[c, j], m[r, j]);
            byte by = Exp[255 - Log[m[c, c]]];
            for (int j = 0; j <= errors; j++) m[c, j] = Times(m[c, j], by);
            for (int i = 0; i < errors; i++)
                if (i != c && m[i, c] != 0) { byte v = m[i, c]; for (int j = 0; j <= errors; j++) m[i, j] ^= Times(v, m[c, j]); }
        }
        for (int i = 0; i < errors; i++) block[block.Length - 1 - places[i]] ^= m[i, errors];
        return Signs().All(v => v == 0);
    }

    static string? Text(byte[] d, int version)
    {
        int at = 0, all = d.Length * 8;
        int Take(int n) { int v = 0; for (int i = 0; i < n; i++, at++) v = v << 1 | (at < all ? d[at >> 3] >> (7 - (at & 7)) & 1 : 0); return v; }
        int size = version < 10 ? 0 : version < 27 ? 1 : 2;
        const string alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
        var bytes = new List<byte>();
        void Say(string s) => bytes.AddRange(Encoding.ASCII.GetBytes(s));
        while (at + 4 <= all)
        {
            int kind = Take(4);
            if (kind == 0) break;
            if (kind == 7) { int v = Take(8); if ((v & 0x80) != 0) Take((v & 0x40) != 0 ? 16 : 8); continue; } // which letters: UTF-8 is tried below
            if (kind is 5 or 9) continue;
            if (kind == 3) { Take(16); continue; }
            int n = Take(kind switch { 1 => new[] { 10, 12, 14 }[size], 2 => new[] { 9, 11, 13 }[size], 4 => size == 0 ? 8 : 16, _ => 0 });
            if (n == 0 || kind is not (1 or 2 or 4) || at + (kind == 4 ? 8L * n : 3L * n) > all) return null;
            if (kind == 4) for (; n > 0; n--) bytes.Add((byte)Take(8));
            else if (kind == 1) for (; n > 0; n -= 3) { int k = Math.Min(3, n); Say(Take(k * 3 + 1).ToString().PadLeft(k, '0')); }
            else for (; n > 0; n -= 2)
            {
                int v = Take(n > 1 ? 11 : 6);
                if (v >= 45 * 45 || n == 1 && v >= 45) return null;
                Say(n > 1 ? $"{alnum[v / 45]}{alnum[v % 45]}" : alnum[v].ToString());
            }
        }
        if (bytes.Count == 0) return null;
        try { return new UTF8Encoding(false, true).GetString(bytes.ToArray()); }
        catch (ArgumentException) { return Encoding.GetEncoding(28591).GetString(bytes.ToArray()); }
    }

    // ---------------------------------------------------------------- barcodes

    // Code 128: the widths of bar, space, bar, space, bar, space of the values 0 to 105.
    const string Widths128 = "212222222122222221121223121322131222122213122312132212221213221312231212112232122132122231113222123122123221223211221132221231213212223112312131311222321122321221312212322112322211212123212321232121111323131123131321112313132113132311211313231113231311112133112331132131113123113321133121313121211331231131213113213311213131311123311321331121312113312311332111314111221411431111111224111422121124121421141122141221112214112412122114122411142112142211241211221114413111241112134111111242121142121241114212124112124211411212421112421211212141214121412121111143111341131141114113114311411113411311113141114131311141411131211412211214211232";
    // Code 39: nine elements, bars and spaces by turns, 1 is wide.
    const string Letters39 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%*";
    static readonly int[] Wide39 =
    {
        0x034, 0x121, 0x061, 0x160, 0x031, 0x130, 0x070, 0x025, 0x124, 0x064, 0x109, 0x049, 0x148, 0x019, 0x118, 0x058, 0x00D, 0x10C, 0x04C, 0x01C, 0x103, 0x043,
        0x142, 0x013, 0x112, 0x052, 0x007, 0x106, 0x046, 0x016, 0x181, 0x0C1, 0x1C0, 0x091, 0x190, 0x0D0, 0x085, 0x184, 0x0C4, 0x0A8, 0x0A2, 0x08A, 0x02A, 0x094,
    };

    static List<Found> BarsIn(MonoBitmap m)
    {
        var said = new Dictionary<string, (int Rows, int L, int T, int R, int B)>();
        var runs = new List<int>();
        void Take(int start, int end, int y)
        {
            if (Bars(runs) is { } s) said[s] = said.TryGetValue(s, out var k) ? (k.Rows + 1, Math.Min(k.L, start), k.T, Math.Max(k.R, end), y) : (1, start, y, end, y);
            runs.Clear();
        }
        for (int y = 1; y < m.Height; y += 3)
        {
            // The runs of the row, cut where the white is wide.
            int o = y * m.Width, from = 0, start = 0, thin = int.MaxValue;
            bool dark = false;
            runs.Clear();
            for (int x = 0; x <= m.Width; x++)
            {
                bool d = x < m.Width && m.Pixels[o + x] != 0;
                if (d == dark && x < m.Width) continue;
                int len = x - from;
                if (dark) { if (runs.Count == 0) { start = from; thin = len; } runs.Add(len); thin = Math.Min(thin, len); }
                else if (runs.Count > 0) { if (len >= 9 * thin) Take(start, from, y); else runs.Add(len); }
                from = x;
                dark = d;
            }
            if (runs.Count % 2 == 0 && runs.Count > 0) runs.RemoveAt(runs.Count - 1);
            if (runs.Count > 0) Take(start, m.Width, y);
        }
        return said.Where(p => p.Value.Rows >= 3).Select(p => new Found(p.Key, false, p.Value.L, p.Value.T - 3, p.Value.R, p.Value.B + 3)).ToList(); // the same on rows of its height
    }

    /// <summary>A barcode from the widths of its bars and spaces, starting and ending with a bar: Code 128 (its check digit must fit) or Code 39.</summary>
    public static string? Bars(IReadOnlyList<int> r) => r.Count < 25 ? null : Bars128(r) ?? Bars39(r);

    static string? Bars128(IReadOnlyList<int> r)
    {
        if ((r.Count - 7) % 6 != 0) return null;
        int n = (r.Count - 7) / 6;
        var v = new List<int>();
        for (int k = 0; k < n; k++)
        {
            double sum = 0;
            for (int i = 0; i < 6; i++) sum += r[k * 6 + i];
            int best = -1;
            double least = 1.7;
            for (int c = 0; c < 106; c++)
            {
                double off = 0;
                for (int i = 0; i < 6; i++) off += Math.Abs(r[k * 6 + i] * 11 / sum - (Widths128[c * 6 + i] - '0'));
                if (off < least) { least = off; best = c; }
            }
            if (best < 0) return null;
            v.Add(best);
        }
        if (v.Count < 3 || v[0] is < 103 or > 105) return null;
        int check = v[0];
        for (int i = 1; i < v.Count - 1; i++) check += i * v[i];
        if (check % 103 != v[v.Count - 1]) return null;
        var s = new StringBuilder();
        int set = v[0] - 103; // A, B, C
        bool shift = false;
        for (int i = 1; i < v.Count - 1; i++)
        {
            int c = v[i], now = shift ? 1 - set : set;
            shift = false;
            if (now == 2) { if (c < 100) s.Append(c.ToString("00")); else if (c == 100) set = 1; else if (c == 101) set = 0; continue; }
            if (c < 64) s.Append((char)(c + 32));
            else if (c < 96) { if (now == 1) s.Append((char)(c + 32)); }
            else if (c == 98) shift = true;
            else if (c == 99) set = 2;
            else if (c == 100 && now == 0) set = 1;
            else if (c == 101 && now == 1) set = 0;
        }
        return s.Length > 0 ? s.ToString() : null;
    }

    static string? Bars39(IReadOnlyList<int> r)
    {
        if ((r.Count + 1) % 10 != 0) return null;
        int thin = r.Min(), wide = r.Max();
        if (wide < 1.8 * thin) return null;
        double cut = (thin + wide) / 2.0;
        var s = new StringBuilder();
        for (int k = 0; k < r.Count; k += 10)
        {
            int bits = 0;
            for (int i = 0; i < 9; i++) bits = bits << 1 | (r[k + i] > cut ? 1 : 0);
            int c = Array.IndexOf(Wide39, bits);
            if (c < 0) return null;
            s.Append(Letters39[c]);
        }
        string t = s.ToString();
        return t.Length > 2 && t[0] == '*' && t[t.Length - 1] == '*' ? t.Substring(1, t.Length - 2) : null;
    }
}
