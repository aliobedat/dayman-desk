using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>Desk 3: one piece of text where it stands on the paper. Text is in reading (logical) order.</summary>
public sealed class TextRun
{
    public TextRun(string text, double x, double y, double width, double height, bool bold = false)
    { Text = text; X = x; Y = y; Width = width; Height = height; Bold = bold; }

    public string Text { get; }
    /// <summary>Left and top edge, width, and letter height, in the page's own unit (only the ratios matter).</summary>
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public bool Bold { get; }
    /// <summary>A picture's text: every digit in it was read twice, the same, with no other character near. (A page that is not Exact only.)</summary>
    public bool Sure { get; init; }
    /// <summary>A picture's text whose number may be only a part of one («114 500»): no sum makes it certain.</summary>
    public bool Torn { get; init; }
    public double Right => X + Width;
    public double Middle => Y + Height / 2;
}

/// <summary>
/// Desk 3: one printed paper as text with places, whatever it came from (a Windows spool file, ESC/POS bytes, OCR).
/// The capture side fills it, SmartReader reads it, and the old extractor and the owner's dashboard get Lines.
/// </summary>
public sealed class ReceiptPage
{
    public ReceiptPage(IEnumerable<TextRun> runs, string source, bool exact, double width = 0, IEnumerable<string>? codes = null)
    {
        Runs = runs.Where(r => r.Text.Trim().Length > 0).ToList();
        Source = source;
        Exact = exact;
        Width = width > 0 ? width : Runs.Count == 0 ? 0 : Runs.Max(r => r.Right);
        Codes = codes?.ToList() ?? new List<string>();
        Rows = Group(Runs);
        Lines = Rows.Select(Join).ToList();
    }

    /// <summary>
    /// This page with the letters the printer itself prints beside its pictures. Some drivers cannot print both in one row and put the
    /// letters a line higher or lower than their words, always the same way: then they are moved back beside them.
    /// </summary>
    public ReceiptPage With(IReadOnlyList<TextRun> printed)
    {
        if (printed.Count == 0) return this;
        double by = Runs.Count == 0 ? 0 : Beside(printed);
        var moved = by == 0 ? printed : printed.Select(r => new TextRun(r.Text, r.X, r.Y + by, r.Width, r.Height) { Sure = r.Sure });
        return new ReceiptPage(Runs.Concat(moved), Source, Exact, Width, Codes) { Digits = Digits, Done = Done };
    }

    /// <summary>How far the letters are from the words they belong to; 0 when they stand beside them, or when it is not plain which are theirs.</summary>
    double Beside(IReadOnlyList<TextRun> printed)
    {
        var rows = Rows.Select(r => r.Average(x => x.Middle)).ToList();
        int there = 0;
        var up = new List<double>();
        var down = new List<double>();
        foreach (var r in printed)
        {
            double above = rows.Where(y => y <= r.Middle).Select(y => r.Middle - y).DefaultIfEmpty(1e6).Min(), below = rows.Where(y => y > r.Middle).Select(y => y - r.Middle).DefaultIfEmpty(1e6).Min();
            if (Math.Min(above, below) <= 0.5 * r.Height) there++;
            up.Add(above);
            down.Add(below);
        }
        if (printed.Count < 3 || there > 0.3 * printed.Count) return 0;
        double tall = Math.Max(printed.Max(r => r.Height), Runs.OrderBy(r => r.Height).ElementAt(Runs.Count / 2).Height);
        // Every one of them the same way off (to a fifth of a letter), and the words on its other side farther.
        bool All(List<double> near, List<double> far, double d) => d <= 1.6 * tall && near.Count(x => Math.Abs(x - d) <= 0.2 * tall) >= 0.9 * near.Count && Middle(far) >= 1.25 * d && near.Zip(far, (n, f) => f >= 1.05 * n).Count(x => x) >= 0.9 * near.Count;
        double Middle(List<double> l) => l.OrderBy(x => x).ElementAt(l.Count / 2);
        double u = Middle(up), w = Middle(down);
        return All(down, up, w) ? w : All(up, down, u) ? -u : 0;
    }

    public IReadOnlyList<TextRun> Runs { get; }
    /// <summary>"emf", "xps", "escpos", "ocr" or "lines".</summary>
    public string Source { get; }
    /// <summary>The characters come from the print job itself (false: OCR, where a digit may be misread).</summary>
    public bool Exact { get; }
    public double Width { get; }
    /// <summary>The content of QR codes and barcodes found in the job (a tax QR carries the total, a barcode the invoice number).</summary>
    public IReadOnlyList<string> Codes { get; }
    /// <summary>A picture: the shapes of each number's digits.</summary>
    internal List<IReadOnlyList<DigitShapes.Glyph>>? Digits { get; init; }

    /// <summary>A picture that every reader has read by now: a printed number whose digits are still not clear gives way to the program's own mark.</summary>
    public bool Done { get; set; }
    /// <summary>The runs by printed row, top to bottom, each row left to right.</summary>
    public IReadOnlyList<IReadOnlyList<TextRun>> Rows { get; }
    /// <summary>Each row as one line of text, right to left when its letters are Arabic, two spaces between pieces.</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>Plain lines (ESC/POS text, old captures, tests): one row per line, a piece per run of 2 spaces, columns kept.</summary>
    public static ReceiptPage FromLines(IEnumerable<string> lines, string source = "lines", bool exact = true)
    {
        var runs = new List<TextRun>();
        int y = 0;
        foreach (var line in lines)
        {
            foreach (Match m in Piece.Matches(line)) runs.Add(new TextRun(m.Value, m.Index, y * 2, m.Length, 1));
            y++;
        }
        return new ReceiptPage(runs, source, exact);
    }

    static readonly Regex Piece = new(@"\S+(?: \S+)*", RegexOptions.Compiled);

    static List<IReadOnlyList<TextRun>> Group(IReadOnlyList<TextRun> runs)
    {
        // A run belongs to the row whose middle passes through it: a tall total beside small text stays one row.
        var rows = new List<List<TextRun>>();
        foreach (var r in runs.OrderBy(r => r.Middle))
        {
            var last = rows.Count > 0 ? rows[rows.Count - 1] : null;
            double mid = last == null ? 0 : last.Average(x => x.Middle);
            if (last != null && Math.Abs(r.Middle - mid) <= 0.5 * Math.Min(r.Height, last.Max(x => x.Height))) last.Add(r);
            else rows.Add(new List<TextRun> { r });
        }
        return rows.Select(r => (IReadOnlyList<TextRun>)r.OrderBy(x => x.X).ToList()).ToList();
    }

    static string Join(IReadOnlyList<TextRun> row)
    {
        bool rtl = row.Sum(r => r.Text.Count(TextNormalizer.IsArabicLetter)) > row.Sum(r => r.Text.Count(c => c < 0x250 && char.IsLetter(c)));
        return string.Join("  ", (rtl ? row.Reverse() : row).Select(r => r.Text.Trim()));
    }
}
