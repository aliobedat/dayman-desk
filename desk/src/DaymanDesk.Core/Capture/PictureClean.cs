namespace DaymanDesk.Core;

/// <summary>One connected shape of ink, corners included.</summary>
internal sealed class Spot
{
    public int Left, Top, Right, Bottom, Ink;
    public List<(int Y, int From, int To)> Runs = new();
    public int High => Bottom - Top + 1;
    public int Wide => Right - Left + 1;

    public static List<Spot> Of(MonoBitmap m)
    {
        var up = new List<int>(); // the tree of joined runs
        int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var runs = new List<(int Y, int From, int To)>();
        int before = 0, beforeEnd = 0;
        for (int y = 0; y < m.Height; y++)
        {
            int start = runs.Count, o = y * m.Width, k = before;
            for (int x = 0; x < m.Width;)
            {
                if (m.Pixels[o + x] == 0) { x++; continue; }
                int from = x;
                while (x < m.Width && m.Pixels[o + x] != 0) x++;
                int me = runs.Count;
                runs.Add((y, from, x - 1));
                up.Add(me);
                while (k < beforeEnd && runs[k].To < from - 1) k++;
                for (int j = k; j < beforeEnd && runs[j].From <= x; j++) up[Root(j)] = Root(me);
            }
            before = start;
            beforeEnd = runs.Count;
        }
        var all = new Dictionary<int, Spot>();
        for (int i = 0; i < runs.Count; i++)
        {
            int root = Root(i);
            var (y, from, to) = runs[i];
            if (!all.TryGetValue(root, out var s)) all[root] = s = new Spot { Left = from, Right = to, Top = y, Bottom = y };
            s.Left = Math.Min(s.Left, from);
            s.Right = Math.Max(s.Right, to);
            s.Bottom = Math.Max(s.Bottom, y);
            s.Top = Math.Min(s.Top, y);
            s.Ink += to - from + 1;
            s.Runs.Add(runs[i]);
        }
        return all.Values.ToList();
    }

    /// <summary>The height of the letters: that of the shapes which carry most of the ink (dots are many, frames are few).</summary>
    public static double Usual(IEnumerable<Spot> spots)
    {
        // (A black band behind a total is six times as wide as high on a narrow paper, and holds more ink than all the letters: no letter.)
        var l = spots.Where(s => s.High <= 80 && s.Wide <= 6 * Math.Max(12, s.High) && s.Ink * 10 >= s.High * s.Wide && !(s.Wide >= 3 * s.High && s.High >= 20 && s.Ink * 2 >= s.High * s.Wide)).OrderBy(s => s.High).ToList();
        long half = l.Sum(s => (long)s.Ink) / 2, sum = 0;
        foreach (var s in l) if ((sum += s.Ink) >= half) return s.High;
        return 1;
    }
}

/// <summary>
/// Desk 3: what lies around the letters of a picture is taken away, and only that: the lines of a table, a box around an amount
/// (also one its digits touch), a grey ground. White letters on black become black on white, wherever the black stands: a whole
/// row or one cell. Light print whose dots did not all print is closed.
/// </summary>
public static class PictureClean
{
    public static MonoBitmap Clean(MonoBitmap image)
    {
        var m = new MonoBitmap(image.Width, image.Height, (byte[])image.Pixels.Clone());
        Close(m);
        Ground(m);
        // A black cell in a frame in a frame: one layer at a time.
        for (int pass = 0; pass < 4; pass++)
        {
            var spots = Spot.Of(m);
            double usual = Math.Max(8, Spot.Usual(spots));
            bool any = false;
            foreach (var s in spots)
            {
                if (s.High >= 1.1 * usual && s.Wide >= 1.3 * usual && s.Ink >= 0.55 * s.High * s.Wide && s.High * s.Wide - s.Ink >= 12 && Edged(s)) any |= Invert(m, s, usual);
                else if (s.Wide > 5 * usual && s.High <= 0.4 * usual || s.High > 4 * usual && s.Wide <= 0.4 * usual) { Wipe(m, s); any = true; }
                else if (s.Wide >= 1.5 * usual && s.High >= 1.3 * usual && s.Ink < 0.55 * s.High * s.Wide && (s.Wide >= 6 * usual || Holds(spots, s))) any |= Unframe(m, s, usual, s.High < 2.2 * usual && !Holds(spots, s));
            }
            if (!any) break;
        }
        Dotted(m);
        return m;
    }

    static void Wipe(MonoBitmap m, Spot s) { foreach (var (y, from, to) in s.Runs) Array.Clear(m.Pixels, y * m.Width + from, to - from + 1); }

    /// <summary>Another shape, larger than a dot, stands inside it with white around.</summary>
    static bool Holds(List<Spot> all, Spot s) => all.Any(o => o != s && o.Left > s.Left && o.Right < s.Right && o.Top > s.Top && o.Bottom < s.Bottom && o.High * 3 >= s.High);

    /// <summary>Its four edges are black from end to end: a cell, not a bold letter («M», «D»).</summary>
    static bool Edged(Spot s)
    {
        int left = 0, right = 0;
        var top = s.Runs.Where(r => r.Y == s.Top + 1 && r.To - r.From + 1 >= 0.9 * s.Wide);
        var bottom = s.Runs.Where(r => r.Y == s.Bottom - 1 && r.To - r.From + 1 >= 0.9 * s.Wide);
        foreach (var r in s.Runs) { if (r.From <= s.Left + 1) left++; if (r.To >= s.Right - 1) right++; }
        return top.Any() && bottom.Any() && left >= 0.8 * s.High && right >= 0.8 * s.High;
    }

    /// <summary>White on black: inside the edges of the black, black is white and white is ink. Not a solid picture.</summary>
    static bool Invert(MonoBitmap m, Spot s, double usual)
    {
        if (s.High > 9 * usual) return false;
        foreach (var row in s.Runs.GroupBy(r => r.Y))
            for (int x = row.Min(r => r.From), to = row.Max(r => r.To), o = row.Key * m.Width; x <= to; x++) m.Pixels[o + x] ^= 1;
        return true;
    }

    /// <summary>
    /// The long straight strokes of a frame or a table, across and down, when they are thin. Where a letter's stroke goes through a
    /// line, the letter keeps it. word: it is no higher than a word and holds nothing, so only a line as wide as all of it goes:
    /// a stretched «المجمـــــوع» has its letters at both ends of the stroke.
    /// </summary>
    static bool Unframe(MonoBitmap m, Spot s, double usual, bool word)
    {
        int w = s.Wide, h = s.High, thin = Math.Max(3, (int)(0.35 * usual));
        var ink = new bool[w * h];
        foreach (var (y, from, to) in s.Runs) for (int x = from; x <= to; x++) ink[(y - s.Top) * w + x - s.Left] = true;
        var across = new bool[w * h];
        var down = new bool[w * h];
        int longX = (int)Math.Max(24, Math.Min(3 * usual, 0.9 * w)), longY = (int)Math.Max(14, Math.Min(1.7 * usual, 0.9 * h));
        if (word) longX = Math.Max(longX, (int)(0.93 * w));
        foreach (var (y, from, to) in s.Runs) if (to - from + 1 >= longX) for (int x = from; x <= to; x++) across[(y - s.Top) * w + x - s.Left] = true;
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h;)
            {
                if (!ink[y * w + x]) { y++; continue; }
                int from = y;
                while (y < h && ink[y * w + x]) y++;
                if (y - from >= longY) for (int i = from; i < y; i++) down[i * w + x] = true;
            }
        bool any = false;
        void Take(int i) { m.Pixels[(s.Top + i / w) * m.Width + s.Left + i % w] = 0; any = true; }
        // Across: at one x, the band of the line from its top to its bottom.
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h;)
            {
                if (!across[y * w + x]) { y++; continue; }
                int from = y;
                while (y < h && across[y * w + x]) y++;
                if (y - from > thin) continue; // thicker than a line: a black cell, or a letter
                bool above = from > 0 && ink[(from - 1) * w + x] && !down[(from - 1) * w + x], below = y < h && ink[y * w + x] && !down[y * w + x];
                if (!(above && below)) for (int i = from; i < y; i++) Take(i * w + x);
            }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w;)
            {
                if (!down[y * w + x]) { x++; continue; }
                int from = x;
                while (x < w && down[y * w + x]) x++;
                if (x - from > thin) continue;
                bool left = from > 0 && ink[y * w + from - 1] && !across[y * w + from - 1], right = x < w && ink[y * w + x] && !across[y * w + x];
                if (!(left && right)) for (int i = from; i < x; i++) Take(y * w + i);
            }
        return any;
    }

    /// <summary>A grey ground: single dots, or a chessboard of them, close together over an area. A letter's own dots are larger or alone.</summary>
    static void Ground(MonoBitmap m)
    {
        int w = m.Width, h = m.Height;
        var single = new bool[w * h];
        int many = 0;
        bool Ink(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && m.Pixels[y * w + x] != 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (m.Pixels[y * w + x] != 0 && !Ink(x - 1, y) && !Ink(x + 1, y) && !Ink(x, y - 1) && !Ink(x, y + 1)) { single[y * w + x] = true; many++; }
        if (many < 60) return;
        var sum = new int[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++) for (int x = 0, row = 0; x < w; x++) { if (single[y * w + x]) row++; sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + row; }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!single[y * w + x]) continue;
                int x0 = Math.Max(0, x - 6), x1 = Math.Min(w, x + 7), y0 = Math.Max(0, y - 6), y1 = Math.Min(h, y + 7);
                if (sum[y1 * (w + 1) + x1] - sum[y0 * (w + 1) + x1] - sum[y1 * (w + 1) + x0] + sum[y0 * (w + 1) + x0] >= 9) m.Pixels[y * w + x] = 0;
            }
    }

    /// <summary>Light print: lone white dots inside the strokes, many of them. They are filled.</summary>
    static void Close(MonoBitmap m)
    {
        int w = m.Width, ink = 0;
        var holes = new List<int>();
        for (int y = 1; y < m.Height - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x;
                if (m.Pixels[i] != 0) { ink++; continue; }
                if (m.Pixels[i - 1] + m.Pixels[i + 1] + m.Pixels[i - w] + m.Pixels[i + w] >= 3) holes.Add(i);
            }
        if (holes.Count * 12 > ink) foreach (int i in holes) m.Pixels[i] = 1;
    }

    /// <summary>Lines made of dots, across and down: small shapes of one size at one step, more of them than any text has.</summary>
    static void Dotted(MonoBitmap m)
    {
        var spots = Spot.Of(m);
        double usual = Math.Max(8, Spot.Usual(spots));
        var small = spots.Where(s => s.High <= 0.25 * usual + 1 && s.Wide <= 0.4 * usual + 1).ToList();
        var gone = new HashSet<Spot>();
        void Chains(Func<Spot, int> line, Func<Spot, int> along)
        {
            foreach (var g in small.GroupBy(line))
            {
                var l = g.OrderBy(along).ToList();
                for (int i = 0; i + 1 < l.Count;)
                {
                    int end = i + 1, step = along(l[i + 1]) - along(l[i]);
                    while (end < l.Count && Math.Abs(along(l[end]) - along(l[end - 1]) - step) <= 1 && step <= 0.8 * usual) end++;
                    if (end - i >= 8) for (int k = i; k < end; k++) gone.Add(l[k]);
                    i = Math.Max(i + 1, end - 1);
                }
            }
        }
        Chains(s => s.Left, s => s.Top);
        Chains(s => s.Top, s => s.Left);
        // The strokes between the columns, one under the other at the same place, taller than any letter there.
        foreach (var g in spots.Where(s => s.High >= 1.15 * usual && s.Wide <= 0.25 * usual && s.Ink >= 0.95 * s.High * s.Wide).GroupBy(s => (s.Left, s.Wide, s.High)).Where(g => g.Count() >= 3)) foreach (var s in g) gone.Add(s);
        foreach (var s in gone) Wipe(m, s);
    }
}
