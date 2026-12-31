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
