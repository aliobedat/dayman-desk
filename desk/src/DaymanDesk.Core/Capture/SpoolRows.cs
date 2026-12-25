using System.Globalization;
using System.Text;

namespace DaymanDesk.Core;

/// <summary>One character with its place, for a reader that finds the letters by itself (letters drawn as outlines).</summary>
public sealed class PlacedChar
{
    /// <summary>The character as it is drawn (a presentation form or the plain letter), or U+FFFD when it is not known.</summary>
    public string Text { get; init; } = "";
    /// <summary>The left end and the height of the line the letters stand on, y down.</summary>
    public double X { get; init; }
    public double Foot { get; init; }
    /// <summary>The step to the next letter as the font says it (the ink alone makes gaps too wide), or NaN: learned from its neighbours.</summary>
    public double Width { get; init; } = double.NaN;
    /// <summary>The size of the font (not of the letter).</summary>
    public double Em { get; init; }
    public bool Bold { get; init; }

    /// <summary>The paper as rows of text in reading order: the same work for every kind of job.</summary>
    public static ReceiptPage ToPage(IEnumerable<PlacedChar> chars, string source, bool exact, double width = 0)
    {
        var paper = new SpoolPaper { Width = width };
        foreach (var c in chars)
            if (c.Text.Length > 0) paper.Add(new Letter { Text = c.Text, X = c.X, Foot = c.Foot, Width = c.Width, Em = c.Em, Bold = c.Bold, Run = paper.NewRun() });
        paper.Settle();
        return paper.Page(source, exact);
    }
}

/// <summary>
/// How wide each letter stands. Most jobs say it (the step to the next letter); one that places letters one by one does not, and one
/// that jumps to the next column inside one string says too much. A gap taken for a letter would glue two numbers into one.
/// </summary>
internal static class LetterWidths
{
    public static void Settle(List<Letter> letters)
    {
        foreach (var font in letters.GroupBy(l => (l.Font, Math.Round(l.Em, 1))))
        {
            var all = font.OrderBy(l => l.Order).ToList();
            var said = new Dictionary<string, double>();
            var near = new Dictionary<string, double>();
            static void Least(Dictionary<string, double> d, Letter l, double w)
            {
                if (l.Digit) Put(d, AnyDigit, w);
                Put(d, l.Text, w);
            }
            static void Put(Dictionary<string, double> d, string k, double w) { if (!d.TryGetValue(k, out var o) || w < o) d[k] = w; }
            foreach (var l in all) if (l.Width > 0.02 * l.Em) Least(said, l, l.Width);
            // Two letters placed one by one, both held at the same end: the space between them is one letter wide.
            for (int i = 1; i < all.Count; i++)
            {
                var (a, b) = (all[i - 1], all[i]);
                double step = Math.Abs(a.X - b.X);
                if (a.Hold != b.Hold || a.Run == b.Run || a.Hold == 2 || Math.Abs(a.Foot - b.Foot) > 0.1 * a.Em || step < 0.02 * a.Em) continue;
                var one = (a.X < b.X) == (a.Hold == 1) ? b : a;
                bool alone = one == a ? i < 2 || all[i - 2].Run != a.Run : i + 1 == all.Count || all[i + 1].Run != b.Run;
                if (alone && double.IsNaN(one.Width)) Least(near, one, step);
            }
            double digit = said.TryGetValue(AnyDigit, out var d0) ? d0 : 0, even = Even(said.Concat(near.Where(k => !said.ContainsKey(k.Key))));
            if (even == 0 && Fixed.Any(f => font.Key.Font.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)) even = digit > 0 ? digit : 0.6 * font.Key.Item2;
            // The usual digit: most fonts have one width for all ten, in some the 1 is narrow.
            var ten = said.Where(k => k.Key.Length == 1 && char.IsDigit(k.Key[0])).Select(k => k.Value).OrderBy(v => v).ToList();
            digit = ten.Count == 0 ? 0 : ten[ten.Count / 2];
            foreach (var l in all)
            {
                double typical = even > 0 && !SpoolRows.IsMark(l.Text) ? even : Typical(l.Text) * l.Em;
                if (double.IsNaN(l.Width))
                {
                    l.Guess = !said.TryGetValue(l.Text, out var w) && !(l.Digit && (w = digit) > 0);
                    // A step much wider than the letter holds a gap too.
                    bool Fits(string key, out double step) => near.TryGetValue(key, out step) && step <= (l.Digit || even > 0 ? 1.2 : 1.35) * typical;
                    if (l.Guess && !Fits(l.Text, out w) && !(l.Digit && Fits(AnyDigit, out w))) w = typical;
                    l.Width = w;
                }
                // Wider than its letter: the string jumps to the next column.
                else if (l.Digit && ten.Count >= 3 ? l.Width > Math.Max(1.3 * digit, 0.68 * l.Em) : l.Width > Math.Max(1.35 * typical, 0.68 * l.Em) && (l.Text[0] < 0x590 || l.Width > 1.7 * l.Em))
                    l.Width = l.Digit && ten.Count >= 3 ? digit : typical;
            }
        }
        // Strings whose letters had no places of their own: one letter after the other.
        foreach (var run in letters.Where(l => l.Loose).GroupBy(l => l.Run))
        {
            double x = run.First().X - (run.First().Hold is 0 ? 0 : run.Sum(l => l.Width) / run.First().Hold);
            foreach (var l in run) { l.X = x; x += l.Width; l.Loose = false; }
        }
    }

    const string AnyDigit = "0-9";
    static readonly string[] Fixed = { "courier", "consol", "mono" };

    /// <summary>The one width of the letters of a fixed font, or 0: five different ones or more, nearly all the same.</summary>
    public static double Even(IEnumerable<KeyValuePair<string, double>> widths)
    {
        var w = widths.Where(k => k.Value > 0 && !SpoolRows.IsMark(k.Key)).Select(k => k.Value).OrderBy(v => v).ToList();
        if (w.Count < 5) return 0;
        double mid = w[w.Count / 2];
        return w.Count(v => Math.Abs(v - mid) <= 0.03 * mid) >= 0.7 * w.Count ? mid : 0;
    }

    /// <summary>A usual width in em, for the few letters whose job and font say nothing.</summary>
    public static double Typical(string s)
    {
        char c = s[0];
        if (SpoolRows.IsMark(s)) return 0;
        if (c is >= '\uFE70' and <= '\uFEFC' || c is >= '\u0621' and <= '\u06D3')
        {
            char b = SpoolRows.Fold(s) is { Length: > 0 } f ? f[f.Length - 1] : c;
            bool joined = c >= '\uFE70' && Joins(c);
            return b switch
            {
                'ا' or 'أ' or 'إ' or 'آ' => 0.28, 'ل' or 'ن' or 'ي' or 'ئ' or 'ب' or 'ت' or 'ث' or 'پ' => joined ? 0.32 : 0.75,
                'س' or 'ش' or 'ص' or 'ض' => joined ? 0.85 : 1.2, 'ف' or 'ق' => joined ? 0.5 : 0.8, 'ج' or 'ح' or 'خ' => 0.62, 'ر' or 'ز' or 'و' or 'د' or 'ذ' => 0.48, _ => 0.58,
            };
        }
        if (c < 0x250)
        {
            if ("il.,:;!|'jI/\\ftr()[]- ".IndexOf(c) >= 0) return 0.3;
            if ("mwMW@%".IndexOf(c) >= 0) return 0.87;
            return char.IsUpper(c) ? 0.68 : 0.556;
        }
        return c >= 0x2E80 && c < 0xFB00 || c >= 0xFF01 && c <= 0xFF60 ? 1 : 0.556;
    }

    // Presentation forms come as isolated, final, initial, medial; letters that never join forward have only the first two.
    static bool Joins(char c)
    {
        string f = SpoolRows.Fold(c.ToString());
        if (f.Length != 1) return false;
        int first = c;
        while (first > 0xFE80 && SpoolRows.Fold(((char)(first - 1)).ToString()) == f) first--;
        return c - first >= 2;
    }
}

/// <summary>From letters with places to what the eye reads: rows, pieces and words by the gaps, each piece in reading order.</summary>
internal static class SpoolRows
{
    public static List<TextRun> Runs(List<Letter> letters)
    {
        var spaces = Spaces(letters);
        // Two rules draw no letter but touch some: the marks above and below Arabic letters, and the underline character.
        var seen = letters.Where(l => l.Text.Trim().Length > 0 && !IsMark(l.Text)).OrderBy(l => l.Middle).ThenBy(l => l.X).ToList();
        var rows = new List<List<Letter>>();
        double sum = 0, foot = 0, tall = 0;
        foreach (var l in seen)
        {
            var row = rows.Count > 0 ? rows[rows.Count - 1] : null;
            // The rule ReceiptPage groups by, so both see the same rows; and letters of any size on one foot line.
            double least = Math.Min(l.Height, tall);
            if (row != null && (Math.Abs(l.Middle - sum / row.Count) <= 0.5 * least || Math.Abs(l.Foot - foot / row.Count) <= 0.1 * least)) { row.Add(l); sum += l.Middle; foot += l.Foot; tall = Math.Max(tall, l.Height); }
            else { rows.Add(new List<Letter> { l }); sum = l.Middle; foot = l.Foot; tall = l.Height; }
        }
        var runs = new List<TextRun>();
        foreach (var row in rows) Row(row, spaces, runs);
        return runs;
    }

    // The width of a space per font: the one width of a fixed font, else the space's own, else the point's or the comma's, which are
    // as wide in nearly every font.
    static Dictionary<(string, double), double> Spaces(List<Letter> letters)
    {
        var d = new Dictionary<(string, double), double>();
        foreach (var g in letters.GroupBy(Key))
        {
            double em = g.Key.Item2, w = LetterWidths.Even(g.GroupBy(l => l.Text).Select(t => new KeyValuePair<string, double>(t.Key, t.Min(l => l.Width))));
            if (w == 0) w = g.Where(l => l.Text is " " or "\u00A0").Select(l => l.Width).DefaultIfEmpty(0).Min();
            if (w == 0) w = g.Where(l => l.Text is "." or "," or ":").Select(l => l.Width).DefaultIfEmpty(0).Min();
            if (w > 0) d[g.Key] = Math.Min(0.75 * em, Math.Max(0.2 * em, w));
        }
        return d;
    }

    static (string, double) Key(Letter l) => (l.Font, Math.Round(l.Em, 1));

    static void Row(List<Letter> row, Dictionary<(string, double), double> spaces, List<TextRun> runs)
    {
        // Stable: letters at one place keep the order they were drawn in (a Thai vowel over its letter).
        row = Clean(row.OrderBy(l => l.X).ThenBy(l => l.Order).ToList());
        int arabic = row.Sum(l => l.Text.Count(IsRtl)), latin = row.Sum(l => l.Text.Count(c => char.IsLetter(c) && !IsRtl(c)));
        double SpaceOf(Letter l) => spaces.TryGetValue(Key(l), out var s) ? s : 0.28 * l.Em;
        var piece = new List<Unit>();
        int from = 0;
        for (int i = 0; i <= row.Count; i++)
        {
            bool end = i == row.Count, word = false;
            if (i > 0 && !end)
            {
                var (a, b) = (row[i - 1], row[i]);
                double gap = b.X - Right(row, i), sa = SpaceOf(a), sb = SpaceOf(b);
                word = gap > (a.Guess || b.Guess ? 0.7 : 0.5) * Math.Min(sa, sb);
                // Two spaces are 2; GDI+ sets parts of one string up to 1.6 apart.
                end = gap > 1.75 * Math.Max(sa, sb);
            }
            if (i > 0 && end)
            {
                var part = row.GetRange(from, i - from);
                string text = VisualText.Read(piece, arabic > latin);
                double x = part[0].X, right = part.Max(l => l.Right), top = part.Min(l => l.Top), foot = part.Max(l => l.Foot);
                var weight = part.Where(l => l.Digit).ToList() is { Count: > 0 } n ? n : part;
                if (text.Length > 0) runs.Add(new TextRun(text, x, top, right - x, foot - top, weight.Count(l => l.Bold) * 2 > weight.Count));
                piece = new List<Unit>();
                from = i;
            }
            if (i == row.Count) break;
            if (word && !end) piece.Add(Unit.Space);
            piece.Add(new Unit(Fold(row[i].Text)));
        }
    }

    // The right end of what stands before letter i: a wide letter may reach over the narrow one after it.
    static double Right(List<Letter> row, int i)
    {
        double r = row[i - 1].Right;
        for (int k = i - 2; k >= 0 && k >= i - 4; k--) r = Math.Max(r, row[k].Right);
        return r;
    }

    // Two different texts on one place: nobody can read them, so neither do we. An underline or a dash through a letter is only a line.
    static List<Letter> Clean(List<Letter> row)
    {
        var gone = new HashSet<Letter>();
        for (int i = 1; i < row.Count; i++)
            for (int k = i - 1; k >= 0 && k >= i - 6; k--)
            {
                var (a, b) = (row[k], row[i]);
                double both = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X), least = Math.Min(a.Width, b.Width);
                if (a.Run == b.Run || least < 0.15 * Math.Min(a.Em, b.Em) || both <= 0.5 * least) continue;
                if (IsLine(a) != IsLine(b)) { gone.Add(IsLine(a) ? a : b); continue; }
                if (a.Guess || b.Guess) continue;
                a.Text = b.Text = Letter.Hole;
            }
        return gone.Count == 0 ? row : row.Where(l => !gone.Contains(l)).ToList();
    }

    static bool IsLine(Letter l) => l.Text is "_" or "-" or "\u2013" or "\u2014" or "\u00AF" or "=";

    /// <summary>What takes no place of its own and says nothing here: Arabic vowel marks, direction marks, zero-width characters.</summary>
    public static bool IsMark(string s)
    {
        foreach (char c in s)
            if (!(c is >= '\u064B' and <= '\u065F' or '\u0670' or >= '\uFE70' and <= '\uFE7F' or >= '\u0591' and <= '\u05BD' or >= '\u200B' and <= '\u200D' or '\u2060' or '\uFEFF' or '\u00AD' or '\u0640'
                || TextNormalizer.IsBidiMark(c) || char.IsControl(c))) return false;
        return true;
    }

    public static bool IsRtl(char c) => c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFE' && !char.IsDigit(c) && char.IsLetter(c);

    /// <summary>Presentation forms and full-width forms to plain letters, without their Arabic vowel marks; everything else as it is.</summary>
    public static string Fold(string s)
    {
        bool plain = true;
        foreach (char c in s) if (c is >= '\uFB00' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC' or >= '\uFF00' and <= '\uFFEF' || s.Length > 1 && IsMark(c.ToString())) plain = false;
        if (plain) return s;
        var sb = new StringBuilder();
        foreach (char c in s.Normalize(NormalizationForm.FormKC))
            if (c != ' ' && !IsMark(c.ToString())) sb.Append(c);
        return sb.ToString();
    }
}
