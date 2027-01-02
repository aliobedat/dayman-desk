namespace DaymanDesk.Core;

/// <summary>The digits as one shop's printer draws them: learned only from totals that the arithmetic of a receipt proved. Stored with the reader's memory.</summary>
public sealed class DigitMemory
{
    const int Most = 160;

    public sealed class Shape
    {
        public string C { get; set; } = "";
        public int W { get; set; }
        public int H { get; set; }
        /// <summary>Its dots row by row, eight to a byte, base64.</summary>
        public string Ink { get; set; } = "";
        /// <summary>The owner named it, and no sum has agreed yet: 1, or 2 while the paper he spoke of is read again (then it counts for that reading only).</summary>
        public int Told { get; set; }
        /// <summary>The paper he named it on: the same paper saved twice is said once.</summary>
        public string? On { get; set; }
    }

    public List<Shape> Shapes { get; set; } = new();
    /// <summary>A copy made to read his paper again: only here does a shape he just named (Told 2) count.</summary>
    internal bool Trying;

    bool Waits(Shape s) => s.Told == 1 || s.Told == 2 && !Trying;

    internal IEnumerable<DigitShapes.Glyph> Known()
    {
        foreach (var s in Shapes)
        {
            byte[] bits;
            try { bits = Convert.FromBase64String(s.Ink); } catch (FormatException) { continue; }
            if (s.C.Length != 1 || s.W <= 0 || s.H <= 0 || bits.Length < (s.W * s.H + 7) / 8) continue;
            var g = new DigitShapes.Glyph { Char = s.C[0], Sure = Waits(s) ? 0.97f : 0.9995f, W = s.W, H = s.H, Ink = new byte[s.W * s.H], Proven = !Waits(s), From = s };
            for (int i = 0; i < g.Ink.Length; i++) if ((bits[i >> 3] >> (i & 7) & 1) != 0) { g.Ink[i] = 1; g.Black++; }
            yield return g;
        }
    }

    /// <summary>The paper's total is proven: the digits it is printed with are what they were read as.</summary>
    internal void Learn(IEnumerable<IReadOnlyList<DigitShapes.Glyph>> numbers, decimal total)
    {
        var known = Known().ToList();
        foreach (var number in numbers)
        {
            string s = string.Concat(number.Select(g => g.Char is >= '٠' and <= '٩' ? (char)(g.Char - '٠' + '0') : g.Char));
            if (s.Length < 2 || !Is(s, total)) continue;
            foreach (var g in number)
            {
                // What the owner named and the sums now say too is the shop's; what they deny is gone.
                foreach (var k in known.Where(k => k.From is { Told: > 0 } && DigitShapes.Same(k, g)).ToList())
                    if (k.Char == g.Char) k.From!.Told = 0; else { Shapes.Remove(k.From!); known.Remove(k); }
                if (g.Sure < 0.5f || known.Any(k => DigitShapes.Same(k, g))) continue; // (one it knows as another digit was put right, or left the number unsure)
                Shapes.Add(Of(g, g.Char));
                known.Add(g);
            }
        }
        if (Shapes.Count > Most) Shapes.RemoveRange(0, Shapes.Count - Most);
    }

    static Shape Of(DigitShapes.Glyph g, char c)
    {
        var bits = new byte[(g.Ink.Length + 7) / 8];
        for (int i = 0; i < g.Ink.Length; i++) if (g.Ink[i] != 0) bits[i >> 3] |= (byte)(1 << (i & 7));
        return new Shape { C = c.ToString(), W = g.W, H = g.H, Ink = Convert.ToBase64String(bits) };
    }

    /// <summary>A shape that the sums of this shop's papers proved to be another digit than he says.</summary>
    internal bool Denies(DigitShapes.Glyph g, char said) => Known().Any(k => k.From!.Told == 0 && k.Char != said && DigitShapes.Same(k, g));

    /// <summary>The owner named these digits. Said twice, on two papers, they stand; once, they wait for a sum that agrees.</summary>
    internal void Tell(IEnumerable<(DigitShapes.Glyph, char)> named, string paper)
    {
        foreach (var (g, c) in named)
        {
            var same = Known().Where(k => DigitShapes.Same(k, g)).ToList();
            foreach (var k in same.Where(k => k.Char != c)) Shapes.Remove(k.From!);
            if (same.FirstOrDefault(k => k.Char == c) is { } had) { if (had.From!.Told != 0 && had.From.On != paper) had.From.Told = 0; else if (had.From.Told == 1) had.From.Told = 2; continue; }
            var s = Of(g, c);
            (s.Told, s.On) = (2, paper);
            Shapes.Add(s);
        }
        if (Shapes.Count > Most) Shapes.RemoveRange(0, Shapes.Count - Most);
    }

    internal void Agreed() { foreach (var s in Shapes) if (s.Told == 2) s.Told = 0; }
    internal void Wait() { foreach (var s in Shapes) if (s.Told == 2) s.Told = 1; }

    /// <summary>The digits alone, without marks: «1250» of 1.250, 12.50 or 1,250.</summary>
    static bool Is(string digits, decimal total)
    {
        for (int k = 0; k <= 3; k++, total *= 10)
            if (total == Math.Floor(total) && digits.TrimStart('0') == total.ToString("0", System.Globalization.CultureInfo.InvariantCulture)) return true;
        return false;
    }
}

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
        /// <summary>From the shop's memory.</summary>
        public bool Proven;
        public DigitMemory.Shape? From;
    }

    /// <summary>Two dots in ten may differ: where the letter fell between the printer's dots.</summary>
    const double Equal = 0.13, Other = 0.24;

    public static bool Same(Glyph a, Glyph b) => Far(a, b) < Equal;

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
            if (group.Where(g => g.Proven).Select(g => g.Char).Distinct().ToList() is { Count: 1 } told)
            {
                foreach (var g in group) (g.Char, g.Sure, g.Backed) = (told[0], Math.Max(g.Sure, 0.995f), true);
                continue;
            }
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
