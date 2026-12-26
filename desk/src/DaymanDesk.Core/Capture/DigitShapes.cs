namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the digits of a printed page check each other. A program draws the same digit the same way every time, so shapes that are
/// equal must have been read as one digit, and shapes that differ as two. A «٣» read once as «٢» stands among its equals and is put
/// right, or its number is no longer sure.
/// </summary>
internal static class DigitShapes
{
    /// <summary>One read character of a piece, with its own ink.</summary>
    public sealed class Glyph
    {
        public char Char;
        public float Sure;
        public int W, H, Black;
        public byte[] Ink = Array.Empty<byte>();
        /// <summary>It has equals on the page that were read the same.</summary>
        public bool Backed;
    }

    /// <summary>Two dots in ten may differ: where the letter fell between the printer's dots.</summary>
    const double Equal = 0.13, Other = 0.24;

    public static void Check(List<Glyph> all)
    {
        var groups = new List<List<Glyph>>();
        foreach (var g in all.OrderByDescending(g => g.Sure))
        {
            List<Glyph>? best = null;
            double least = Equal;
            foreach (var group in groups) { double d = Far(g, group[0]); if (d < least) { least = d; best = group; } }
            if (best != null) best.Add(g); else groups.Add(new List<Glyph> { g });
        }
        foreach (var group in groups.Where(g => g.Count > 1))
        {
            var votes = group.GroupBy(g => g.Char).Select(v => (Char: v.Key, Weight: v.Sum(g => -Math.Log(1.001 - g.Sure)), Most: v.Max(g => g.Sure))).OrderByDescending(v => v.Weight).ToList();
            bool clear = votes.Count == 1 || votes[0].Weight >= 3 * votes.Skip(1).Sum(v => v.Weight) && votes[0].Most > 0.9;
            foreach (var g in group)
            {
                if (!clear) { g.Sure = 0; continue; }
                g.Char = votes[0].Char;
                g.Sure = Math.Max(g.Sure, votes[0].Most);
                g.Backed = true;
            }
        }
        // Two shapes of one size and weight that are not alike, read as one digit: one of them is another.
        for (int i = 0; i < groups.Count; i++)
            for (int k = i + 1; k < groups.Count; k++)
            {
                var (a, b) = (groups[i][0], groups[k][0]);
                if (a.Char != b.Char || Math.Max(a.Black, b.Black) > 1.25 * Math.Min(a.Black, b.Black) || Far(a, b) is not (> Other and < 9)) continue;
                double wa = groups[i].Sum(g => -Math.Log(1.001 - g.Sure)), wb = groups[k].Sum(g => -Math.Log(1.001 - g.Sure));
                foreach (var g in wa >= 3 * wb ? groups[k] : wb >= 3 * wa ? groups[i] : groups[i].Concat(groups[k])) g.Sure = 0;
            }
    }

    /// <summary>The share of the ink that differs when one lies on the other as well as it can; 9 when they are of two sizes.</summary>
    static double Far(Glyph a, Glyph b)
    {
        if (Math.Abs(a.W - b.W) > 1 + a.W / 24 || Math.Abs(a.H - b.H) > 1 + a.H / 24) return 9;
        int least = int.MaxValue;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int off = 0;
                for (int y = -1; y <= a.H && off < least; y++)
                    for (int x = -1; x <= a.W; x++)
                    {
                        bool p = x >= 0 && y >= 0 && x < a.W && y < a.H && a.Ink[y * a.W + x] != 0;
                        int u = x + dx, v = y + dy;
                        bool q = u >= 0 && v >= 0 && u < b.W && v < b.H && b.Ink[v * b.W + u] != 0;
                        if (p != q) off++;
                    }
                least = Math.Min(least, off);
            }
        return (double)least / Math.Max(1, Math.Max(a.Black, b.Black));
    }
}
