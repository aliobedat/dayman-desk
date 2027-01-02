using System.Numerics;
using System.Text;

namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: reads one piece of printed text (Arabic, English, both kinds of digits) from its dots. A small network of our own,
/// trained on open fonts painted as receipt printers print them (tests/ReceiptLab/pictures/letters), inside this library:
/// nothing to install, nothing to download, no other program. Its input is 32 dots high; it looks at the piece from left to right.
/// </summary>
public sealed class PrintLetters
{
    const int High = 32;
    readonly string _chars;
    readonly Conv _stem, _flat, _out;
    readonly (Conv Deep, Conv Point)[] _body, _line;

    /// <summary>One convolution with its shift. Deep: each channel by itself.</summary>
    sealed class Conv { public int In, Out, KH, KW, SH, SW; public bool Deep; public float[] W = null!, B = null!; }

    static PrintLetters? Load(string name)
    {
        using var s = typeof(PrintLetters).Assembly.GetManifestResourceStream(name);
        return s == null ? null : new PrintLetters(s);
    }

    static Lazy<PrintLetters?> Own = new(() => Load("letters.bin")), Other = new(() => Load("letters2.bin"));

    /// <summary>The networks of an engine pack in the place of the program's own; null: the program's own again. Before anything is read.</summary>
    internal static void Use(byte[]? first, byte[]? second)
    {
        static Lazy<PrintLetters?> Of(byte[]? b, string own)
        {
            if (b is not { Length: > 0 }) return new(() => Load(own));
            var made = new PrintLetters(new MemoryStream(b, false)); // (read now: a broken one is told of here)
            return new(() => made);
        }
        (Own, Other) = (Of(first, "letters.bin"), Of(second, "letters2.bin"));
    }

    /// <summary>A second network that learned from other papers and other printers: asked when the first one leaves a receipt in doubt.</summary>
    public static PrintLetters? Second => Other.Value;
    /// <summary>The network of this version of the program.</summary>
    public static PrintLetters? Shipped => Own.Value;

    public PrintLetters(Stream model)
    {
        using var r = new BinaryReader(model, Encoding.UTF8);
        if (r.ReadInt32() != 0x314C5044) throw new InvalidDataException("not a letters file");
        _chars = r.ReadString();
        Conv Next()
        {
            var c = new Conv { In = r.ReadUInt16(), Out = r.ReadUInt16(), KH = r.ReadByte(), KW = r.ReadByte(), SH = r.ReadByte(), SW = r.ReadByte(), Deep = r.ReadBoolean() };
            int each = (c.Deep ? 1 : c.In) * c.KH * c.KW;
            c.W = new float[c.Out * each];
            c.B = new float[c.Out];
            for (int o = 0; o < c.Out; o++)
            {
                float scale = r.ReadSingle();
                c.B[o] = r.ReadSingle();
                for (int i = 0; i < each; i++) c.W[o * each + i] = r.ReadSByte() * scale;
            }
            return c;
        }
        _stem = Next();
        _body = Enumerable.Range(0, r.ReadByte()).Select(_ => (Next(), Next())).ToArray();
        _flat = Next();
        _line = Enumerable.Range(0, r.ReadByte()).Select(_ => (Next(), Next())).ToArray();
        _out = Next();
    }

    /// <summary>What a piece says: its characters from left to right as printed, how sure each one is, and where it stands (0 to 1 of the width).</summary>
    public readonly struct Said
    {
        public Said(string text, float[] sure, float[] at) { Text = text; Sure = sure; At = at; }
        public string Text { get; }
        public float[] Sure { get; }
        public float[] At { get; }
    }

    /// <summary>
    /// Letters the printer itself made twice as wide or as high repeat every column or row: one of the two is dropped, and they have
    /// the shape of letters again.
    /// </summary>
    static (byte[] Ink, int W, int H) Single(byte[] ink, int w, int h)
    {
        bool Pairs(int n, int first, Func<int, int, bool> same) { for (int i = first; i + 1 < n; i += 2) if (!same(i, i + 1)) return false; return true; }
        bool Column(int a, int b) { for (int y = 0; y < h; y++) if (ink[y * w + a] != ink[y * w + b]) return false; return true; }
        bool Row(int a, int b) { for (int x = 0; x < w; x++) if (ink[a * w + x] != ink[b * w + x]) return false; return true; }
        // (The ink of a piece begins and ends with it, so the first pair begins at its edge. The room around it is white.)
        if (w >= 12 && w % 2 == 0 && Pairs(w, 0, Column))
        {
            var o = new byte[w / 2 * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w / 2; x++) o[y * (w / 2) + x] = ink[y * w + 2 * x];
            (ink, w) = (o, w / 2);
        }
        int top = 0;
        while (top < h && !ink.Skip(top * w).Take(w).Any(p => p != 0)) top++;
        if (h - top >= 16 && Pairs(h, top, Row))
        {
            int rows = top / 2 + (h - top) / 2;
            var o = new byte[w * rows];
            for (int y = 0; y < (h - top) / 2; y++) Array.Copy(ink, (top + 2 * y) * w, o, (top / 2 + y) * w, w);
            (ink, h) = (o, rows);
        }
        return (ink, w, h);
    }

    /// <summary>ink: 1 for a black dot, 0 for white, row by row. The whole height is the band of the printed row.</summary>
    public Said Read(byte[] ink, int width, int height)
    {
        // A till prints its name, its labels and its items in the same dots on every receipt: read once, remembered.
        var key = new Dots(ink, width, height);
        lock (_known) if (_known.TryGetValue(key, out var k)) { k.Used = ++_reads; return k.Said; }
        var said = Look(ink, width, height);
        lock (_known)
        {
            if (_known.Count >= MostKnown)
            {
                long half = _known.Values.Select(v => v.Used).OrderBy(u => u).ElementAt(_known.Count / 2);
                foreach (var old in _known.Where(p => p.Value.Used <= half).Select(p => p.Key).ToList()) _known.Remove(old);
            }
            _known[key] = new Known { Said = said, Used = ++_reads };
        }
        return said;
    }

    /// <summary>Pieces remembered: some receipts' worth, two or three megabytes.</summary>
    const int MostKnown = 1500;
    readonly Dictionary<Dots, Known> _known = new();
    long _reads;
    sealed class Known { public Said Said; public long Used; }

    /// <summary>A piece by its very dots, eight to a byte: compared whole, never by a hash alone.</summary>
    readonly struct Dots : IEquatable<Dots>
    {
        readonly byte[] _bits;
        readonly int _w, _h, _hash;
        public Dots(byte[] ink, int w, int h)
        {
            (_w, _h, _bits) = (w, h, new byte[(ink.Length + 7) / 8]);
            for (int i = 0; i < ink.Length; i++) if (ink[i] != 0) _bits[i >> 3] |= (byte)(1 << (i & 7));
            unchecked { int x = w * 397 ^ h; foreach (byte b in _bits) x = x * 16777619 ^ b; _hash = x; }
        }
        public bool Equals(Dots o) => _w == o._w && _h == o._h && _hash == o._hash && _bits.AsSpan().SequenceEqual(o._bits);
        public override bool Equals(object? o) => o is Dots d && Equals(d);
        public override int GetHashCode() => _hash;
    }

    Said Look(byte[] ink, int width, int height)
    {
        (ink, width, height) = Single(ink, width, height);
        int w = Math.Max(4, (int)Math.Round((double)width * High / height)), full = w + 8 + (w & 1);
        var x = new float[High * full];
        Shrink(ink, width, height, x, w, full, 4);
        int h = High;
        x = Run(_stem, x, ref h, ref full);
        foreach (var (deep, point) in _body) x = Block(deep, point, x, ref h, ref full);
        x = Run(_flat, x, ref h, ref full);
        foreach (var (deep, point) in _line) x = Block(deep, point, x, ref h, ref full);
        x = Run(_out, x, ref h, ref full, relu: false);
        return Spell(x, _out.Out, full, w);
    }

    Said Spell(float[] y, int classes, int n, int width)
    {
        var text = new StringBuilder();
        var sure = new List<float>();
        var at = new List<float>();
        int last = 0;
        for (int t = 0; t < n; t++)
        {
            int best = 0;
            float top = y[t];
            for (int c = 1; c < classes; c++) if (y[c * n + t] > top) { top = y[c * n + t]; best = c; }
            if (best != 0)
            {
                double all = 0;
                for (int c = 0; c < classes; c++) all += Math.Exp(y[c * n + t] - top);
                float p = (float)(1 / all);
                if (best != last) { text.Append(_chars[best - 1]); sure.Add(p); at.Add(((t + 0.5f) * 2 - 4) / width); }
                else if (p > sure[sure.Count - 1]) sure[sure.Count - 1] = p;
            }
            last = best;
        }
        return new Said(text.ToString(), sure.ToArray(), at.ToArray());
    }

    /// <summary>The picture 32 dots high: each new dot is the share of ink under it (or between its neighbours when it grows).</summary>
    static void Shrink(byte[] ink, int w0, int h0, float[] to, int w, int full, int left)
    {
        var across = Weights(w0, w);
        var down = Weights(h0, High);
        var row = new float[h0 * w];
        for (int y = 0; y < h0; y++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                var (from, part) = across[x];
                for (int i = 0; i < part.Length; i++) if (ink[y * w0 + from + i] != 0) sum += part[i];
                row[y * w + x] = sum;
            }
        for (int y = 0; y < High; y++)
        {
            var (from, part) = down[y];
            for (int i = 0; i < part.Length; i++)
                for (int x = 0; x < w; x++) to[y * full + left + x] += part[i] * row[(from + i) * w + x];
        }
    }

    static (int From, float[] Part)[] Weights(int n0, int n)
    {
        var all = new (int, float[])[n];
        double k = (double)n0 / n;
        for (int i = 0; i < n; i++)
        {
            double a, b;
            if (k >= 1) { a = i * k; b = a + k; } // the dots under it
            else { a = (i + 0.5) * k - 0.5; b = a + 1; } // between the two nearest
            int from = Math.Max(0, (int)Math.Floor(a)), to = Math.Min(n0, (int)Math.Ceiling(b - 1e-9));
            var part = new float[Math.Max(1, to - from)];
            double sum = 0;
            for (int j = 0; j < part.Length; j++) { double v = Math.Max(0, Math.Min(b, from + j + 1) - Math.Max(a, from + j)); part[j] = (float)v; sum += v; }
            if (sum <= 0) { part[0] = 1; sum = 1; }
            for (int j = 0; j < part.Length; j++) part[j] /= (float)sum;
            all[i] = (from, part);
        }
        return all;
    }

    static float[] Block(Conv deep, Conv point, float[] x, ref int h, ref int w)
    {
        var y = Run(point, Run(deep, x, ref h, ref w), ref h, ref w, relu: false);
        if (deep.In == point.Out && deep.SH == 1 && deep.SW == 1) for (int i = 0; i < y.Length; i++) y[i] += x[i];
        Cut(y);
        return y;
    }

    static void Cut(float[] y) { for (int i = 0; i < y.Length; i++) if (y[i] < 0) y[i] = 0; }

    static float[] Run(Conv c, float[] x, ref int h, ref int w, bool relu = true)
    {
        int ph = c.KH == 4 ? 0 : c.KH / 2, pw = c.KW / 2; // the one 4 dots high closes the height
        int h2 = (h + 2 * ph - c.KH) / c.SH + 1, w2 = (w + 2 * pw - c.KW) / c.SW + 1, each = c.KH * c.KW;
        var y = new float[c.Out * h2 * w2];
        if (!c.Deep && c.KW == 1 && c.SH == 1 && c.SW == 1)
        {
            // Channels only: the input rows a new row looks at, one after the other, are its channels.
            int rows = c.KH;
            for (int r = 0; r < h2; r++) Mix(c, x, r * w, h * w, w, rows, y, r * w2, h2 * w2, w2);
            if (relu) Cut(y);
            h = h2; w = w2;
            return y;
        }
        for (int o = 0; o < c.Out; o++)
        {
            int at = o * h2 * w2;
            for (int i = 0; i < h2 * w2; i++) y[at + i] = c.B[o];
            for (int q = c.Deep ? o : 0; q < (c.Deep ? o + 1 : c.In); q++)
                for (int ky = 0; ky < c.KH; ky++)
                    for (int kx = 0; kx < c.KW; kx++)
                    {
                        float v = c.W[(o * (c.Deep ? 1 : c.In) + (c.Deep ? 0 : q)) * each + ky * c.KW + kx];
                        if (v == 0) continue;
                        for (int r = 0; r < h2; r++)
                        {
                            int y0 = r * c.SH + ky - ph;
                            if (y0 < 0 || y0 >= h) continue;
                            int shift = kx - pw, from = shift >= 0 ? 0 : (-shift + c.SW - 1) / c.SW, to = Math.Min(w2, (w - 1 - shift) / c.SW + 1);
                            if (c.SW == 1) Add(y, at + r * w2 + from, x, (q * h + y0) * w + from + shift, to - from, v);
                            else for (int i = from; i < to; i++) y[at + r * w2 + i] += v * x[(q * h + y0) * w + i * c.SW + shift];
                        }
                    }
        }
        if (relu) Cut(y);
        h = h2; w = w2;
        return y;
    }

    /// <summary>
    /// y[o] = b[o] + the sum over i of w[o, i] * x[i], along n places: most of the work of the network, so four outputs and two
    /// vectors at a time stay in the registers. An input is a channel (xStep apart) and, inside it, one of its rows (row apart).
    /// </summary>
    static void Mix(Conv c, float[] x, int x0, int xStep, int row, int rows, float[] y, int y0, int yStep, int n)
    {
        int each = c.In * rows, step = Vector<float>.Count, o = 0;
        var at = new int[each];
        for (int q = 0; q < c.In; q++) for (int r = 0; r < rows; r++) at[q * rows + r] = x0 + q * xStep + r * row;
        for (; o + 4 <= c.Out; o += 4)
        {
            int w0 = o * each, w1 = w0 + each, w2 = w1 + each, w3 = w2 + each, t = 0;
            int ya = y0 + o * yStep, yb = ya + yStep, yc = yb + yStep, yd = yc + yStep;
            var w = c.W;
            for (; t + 2 * step <= n; t += 2 * step)
            {
                Vector<float> a0 = new(c.B[o]), a1 = a0, b0 = new(c.B[o + 1]), b1 = b0, c0 = new(c.B[o + 2]), c1 = c0, d0 = new(c.B[o + 3]), d1 = d0;
                for (int i = 0; i < at.Length; i++)
                {
                    var p = new Vector<float>(x, at[i] + t);
                    var q = new Vector<float>(x, at[i] + t + step);
                    var v = new Vector<float>(w[w0 + i]); a0 += v * p; a1 += v * q;
                    v = new Vector<float>(w[w1 + i]); b0 += v * p; b1 += v * q;
                    v = new Vector<float>(w[w2 + i]); c0 += v * p; c1 += v * q;
                    v = new Vector<float>(w[w3 + i]); d0 += v * p; d1 += v * q;
                }
                a0.CopyTo(y, ya + t); a1.CopyTo(y, ya + t + step); b0.CopyTo(y, yb + t); b1.CopyTo(y, yb + t + step);
                c0.CopyTo(y, yc + t); c1.CopyTo(y, yc + t + step); d0.CopyTo(y, yd + t); d1.CopyTo(y, yd + t + step);
            }
            for (; t < n; t++)
            {
                float a = c.B[o], b = c.B[o + 1], e = c.B[o + 2], d = c.B[o + 3];
                for (int i = 0; i < at.Length; i++) { float v = x[at[i] + t]; a += v * w[w0 + i]; b += v * w[w1 + i]; e += v * w[w2 + i]; d += v * w[w3 + i]; }
                y[ya + t] = a; y[yb + t] = b; y[yc + t] = e; y[yd + t] = d;
            }
        }
        for (; o < c.Out; o++)
        {
            for (int t = 0; t < n; t++) y[y0 + o * yStep + t] = c.B[o];
            for (int i = 0; i < at.Length; i++) Add(y, y0 + o * yStep, x, at[i], n, c.W[o * each + i]);
        }
    }

    /// <summary>y += v * x</summary>
    static void Add(float[] y, int yo, float[] x, int xo, int n, float v)
    {
        int i = 0, step = Vector<float>.Count;
        var f = new Vector<float>(v);
        for (; i <= n - step; i += step) (new Vector<float>(y, yo + i) + f * new Vector<float>(x, xo + i)).CopyTo(y, yo + i);
        for (; i < n; i++) y[yo + i] += v * x[xo + i];
    }
}
