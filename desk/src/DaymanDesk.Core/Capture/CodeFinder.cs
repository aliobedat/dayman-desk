namespace DaymanDesk.Core;

/// <summary>Finds a QR code or a barcode by its shape, in a bitmap or among small dark rectangles. CodeReader reads it.</summary>
internal static class CodeFinder
{
    internal sealed class Dots
    {
        public Dots(int w, int h, bool[] dark) { Width = w; Height = h; _dark = dark; Blank = Array.IndexOf(dark, true) < 0; }
        readonly bool[] _dark;
        public int Width { get; }
        public int Height { get; }
        public bool Blank { get; }
        public bool this[int x, int y] => _dark[y * Width + x];
    }

    /// <summary>A plain bitmap as dark and light dots, or null for a kind we do not read or one too big.</summary>
    public static Dots? Bitmap(byte[] d, int info, int infoLen, int bits, int bitsLen)
    {
        if (infoLen < 40 || SpoolReader.U32(d, info) < 40) return null;
        int head = (int)Math.Min(SpoolReader.U32(d, info), int.MaxValue), w = (int)SpoolReader.U32(d, info + 4), h = (int)SpoolReader.U32(d, info + 8), depth = d[info + 14];
        bool down = h < 0;
        if (h == int.MinValue || w <= 0) return null;
        h = Math.Abs(h);
        if (h == 0 || (long)w * h > 40_000_000 || SpoolReader.U32(d, info + 16) is not (0 or 3) || depth is not (1 or 4 or 8 or 24 or 32)) return null;
        long stride = ((long)w * depth + 31) / 32 * 4;
        if (stride * h > bitsLen) return null;
        int used = (int)Math.Min(SpoolReader.U32(d, info + 32), 256), colors = depth > 8 ? 0 : used == 0 ? 1 << depth : used;
        if (head + (long)colors * 4 > infoLen) return null;
        var dark = new bool[w * h];
        bool Dark(int o) => d[o] * 11 + d[o + 1] * 59 + d[o + 2] * 30 < 12800;
        var table = new bool[256];
        for (int i = 0; i < colors; i++) table[i] = Dark(info + head + i * 4);
        for (int y = 0; y < h; y++)
        {
            int row = bits + (int)(stride * (down ? y : h - 1 - y));
            for (int x = 0; x < w; x++)
                dark[y * w + x] = depth switch
                {
                    1 => table[d[row + (x >> 3)] >> (7 - (x & 7)) & 1],
                    4 => table[d[row + (x >> 1)] >> ((x & 1) == 0 ? 4 : 0) & 15],
                    8 => table[d[row + x]],
                    _ => Dark(row + x * (depth / 8)),
                };
        }
        return new Dots(w, h, dark);
    }

    /// <summary>The code that is the whole picture (a white edge around it is allowed), in dots.</summary>
    public static (bool Qr, Box Box)? InPicture(Dots p)
    {
        int l = p.Width, t = p.Height, r = -1, b = -1;
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
                if (p[x, y]) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        int w = r - l + 1, h = b - t + 1;
        if (w < 21 || h < 10) return null;
        var box = new Box(l, t, r + 1, b + 1);
        if (Math.Abs(w - h) <= 0.04 * w)
        {
            // The corner square of a QR is 7 dots wide: that gives the size of a dot.
            int side = 0;
            while (side < w && p[l + side, t]) side++;
            return side >= 7 && IsQr(w * 7.0 / side, (u, v) => p[l + Math.Min(w - 1, (int)(u * w)), t + Math.Min(h - 1, (int)(v * h))]) ? (true, box) : null;
        }
        // Bars: three rows far apart are the same, with many changes.
        int changes = 0;
        for (int x = l; x <= r; x++)
        {
            bool a = p[x, t + h / 8];
            if (p[x, t + h / 4] != a || p[x, t + h / 2] != a) return null;
            if (x > l && p[x - 1, t + h / 8] != a) changes++;
        }
        return changes >= 30 ? (false, box) : null;
    }

    /// <param name="dots">Its dots, to be read, when it is one.</param>
    public static Box? Qr(List<Box> dark, out bool[,]? dots)
    {
        dots = null;
        // The smallest squares are its dots; some programs draw a row of dots as one rectangle.
        var small = dark.Where(b => b.R - b.L > 0 && b.B - b.T > 0).ToList();
        if (small.Count < 60) return null;
        double dot = small.GroupBy(b => Math.Round(b.B - b.T, 1)).OrderByDescending(g => g.Count()).First().Key;
        var parts = small.Where(b => Math.Abs(b.B - b.T - dot) <= 0.2 * dot && b.R - b.L >= 0.8 * dot).ToList();
        if (dot <= 0 || parts.Count < 60) return null;
        var all = parts.Aggregate(Box.None, (a, b) => a.Or(b));
        double w = all.R - all.L, h = all.B - all.T;
        int n = (int)Math.Round(w / dot);
        if (Math.Abs(w - h) > 0.04 * w || n is < 21 or > 180) return null;
        var grid = new bool[n, n];
        foreach (var b in parts)
        {
            int y = (int)(((b.T + b.B) / 2 - all.T) / h * n);
            for (int x = (int)Math.Round((b.L - all.L) / w * n), to = (int)Math.Round((b.R - all.L) / w * n); x < to; x++) if (x < n && y < n) grid[y, x] = true;
        }
        if (!IsQr(n, (u, v) => grid[Math.Min(n - 1, (int)(v * n)), Math.Min(n - 1, (int)(u * n))])) return null;
        dots = grid;
        return all;
    }

    // 21 to 177 dots a side, by fours, and the three corner squares: a ring, a white ring, a full middle.
    static bool IsQr(double size, Func<double, double, bool> dark)
    {
        int n = (int)Math.Round((size - 17) / 4) * 4 + 17;
        if (n < 21 || n > 177 || Math.Abs(size - n) > 0.08 * n) return false;
        int wrong = 0;
        foreach (var (cx, cy) in new[] { (0, 0), (n - 7, 0), (0, n - 7) })
            for (int y = 0; y < 7; y++)
                for (int x = 0; x < 7; x++)
                {
                    int ring = Math.Max(Math.Abs(x - 3), Math.Abs(y - 3));
                    if (dark((cx + x + 0.5) / n, (cy + y + 0.5) / n) != (ring != 2)) wrong++;
                }
        return wrong <= 4;
    }

    /// <param name="widths">Its bars and the white between them, by turns.</param>
    public static Box? Bars(List<Box> dark, out List<int>? widths)
    {
        widths = null;
        foreach (var g in dark.Where(b => b.B - b.T > 4 * (b.R - b.L)).GroupBy(b => (Math.Round(b.T), Math.Round(b.B))))
        {
            var bars = g.OrderBy(b => b.L).ToList();
            if (bars.Count < 18) continue;
            // Close together, all along: letters that are bars («ا», «l») stand among others.
            double tall = bars[0].B - bars[0].T;
            bool close = true;
            for (int i = 1; i < bars.Count; i++) close &= bars[i].L - bars[i - 1].R < 0.3 * tall;
            if (!close) continue;
            // Bars that touch were drawn as two.
            widths = new List<int>();
            double from = bars[0].L, end = bars[0].R;
            foreach (var b in bars.Skip(1))
            {
                if (b.L - end > 0.01 * tall / 10) { widths.Add((int)Math.Round((end - from) * 16)); widths.Add((int)Math.Round((b.L - end) * 16)); from = b.L; }
                end = Math.Max(end, b.R);
            }
            widths.Add((int)Math.Round((end - from) * 16));
            return bars.Aggregate(Box.None, (a, b) => a.Or(b));
        }
        return null;
    }
}
