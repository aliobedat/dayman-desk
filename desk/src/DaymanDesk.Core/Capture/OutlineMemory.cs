using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>
/// This shop's own shapes: the digits of a web font that is not on the PC. The consensus read them and the receipt's arithmetic
/// proved the amounts they stand in, so on the next papers of this printer the consensus is sure of them. One per printer, plain
/// properties for JSON, a few kilobytes.
/// </summary>
public sealed class OutlineMemory
{
    internal const string Name = "learned";
    const int Grid = 2000, Most = 80;

    public sealed class Shape
    {
        public string C { get; set; } = "";
        /// <summary>The step to the next letter, and the contours as x, y, x, y..., in two-thousandths of the font's size, y down from the foot line.</summary>
        public int Step { get; set; }
        public List<int[]> Lines { get; set; } = new();
    }

    public List<Shape> Shapes { get; set; } = new();

    /// <summary>
    /// The arithmetic of a receipt proved these amounts: the shapes they were printed with are known from now on. True when
    /// something new was learned (save the memory then). A reading that was not exact may teach too: the proof is what counts.
    /// </summary>
    public bool Learn(OutlineReading reading, IEnumerable<decimal> proved)
    {
        var amounts = new HashSet<decimal>(proved);
        bool any = false;
        foreach (var word in OutlineReader.Words(reading.Letters))
        {
            if (word.Count < 3 || !word.All(l => l.Font == OutlineReader.ByAgreement) || !word.All(l => l.Char is >= '0' and <= '9' or '.' or ',')) continue;
            var digits = word.Where(l => l.Char is >= '0' and <= '9').ToList();
            if (digits.Count < 2 || !decimal.TryParse(string.Concat(word.Select(l => l.Char).Where(c => c != ',')), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) || !amounts.Contains(d)) continue;
            double em = Middle(digits.Select(l => l.Shape.Height)) / OutlineReader.DigitHeight, foot = Middle(digits.Select(l => l.Shape.Y + l.Shape.Height));
            foreach (var l in digits) any |= Add(l, em, foot);
        }
        return any;
    }

    static double Middle(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }

    bool Add(OutlineLetter l, double em, double foot)
    {
        if (Shapes.Count >= Most) return false;
        var s = new Shape { C = l.Char.ToString(), Step = (int)Math.Round((l.X1 - l.X0) / em * Grid) };
        foreach (var c in l.Shape.Contours)
            s.Lines.Add(c.SelectMany(p => new[] { (int)Math.Round((p.X - l.X0) / em * Grid), (int)Math.Round((p.Y - foot) / em * Grid) }).ToArray());
        // Known already, at this weight: the same line within the rounding of a dot.
        var mine = new OutlineShape(Glyph(s).Contours);
        double dot = 1.6 / em;
        foreach (var o in Shapes.Where(o => o.C == s.C))
        {
            var other = new OutlineShape(Glyph(o).Contours);
            if (other.Contours == mine.Contours && mine.Distance(other, 1, (mine.L + mine.R - other.L - other.R) / 2, 0, 1) < dot) return false;
        }
        Shapes.Add(s);
        return true;
    }

    static FontGlyph Glyph(Shape s) => new(s.Lines.Select(c => (IReadOnlyList<OutlinePoint>)Enumerable.Range(0, c.Length / 2)
        .Select(i => new OutlinePoint(c[2 * i] / (double)Grid, c[2 * i + 1] / (double)Grid)).ToList()).ToList(), s.Step / (double)Grid);

    internal Face? Face()
    {
        var chars = Shapes.Where(s => s.C.Length == 1 && s.Lines.Count > 0).Select(s => Glyph(s) is var g ? new FaceChar { C = s.C[0], Shape = new OutlineShape(g.Contours), Advance = g.Advance } : null!)
            .Where(c => c.Shape.Contours > 0 && c.Shape.W > 0 && c.Shape.H > 0).OrderBy(c => c.C).ToArray();
        return chars.Length == 0 ? null : new Face { Family = Name, Whole = true, Learned = true, Chars = chars, DigitHeight = OutlineReader.DigitHeight };
    }
}
