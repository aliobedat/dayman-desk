using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.ReceiptLab;

/// <summary>How the papers of one till reach the reader.</summary>
public enum Way
{
    /// <summary>A print job: one run per piece of text, proportional letters.</summary>
    Runs,
    /// <summary>One run per word.</summary>
    Words,
    /// <summary>One run per few letters, touching each other.</summary>
    Letters,
    /// <summary>The whole row is one run.</summary>
    RowRuns,
    /// <summary>Fixed-width text, the start of each row first.</summary>
    Lines,
    /// <summary>Fixed-width text as the eye sees it: on an Arabic paper the amount is on the left.</summary>
    LinesPlaced,
    /// <summary>The same with the Arabic letters in the order they stand on the paper (backwards).</summary>
    Visual,
    /// <summary>Arabic letters lost, digits intact; as lines or as runs.</summary>
    Garbled, GarbledRuns,
    /// <summary>A picture read by an OCR engine: small mistakes, moved rows.</summary>
    Ocr,
}

/// <summary>The habits of one till's print path, the same for all its papers.</summary>
public sealed class Path
{
    public Way Way;
    /// <summary>0 '?', 1 '.', 2 windows-1256 read as 1252, 3 UTF-8 read as 1252, 4 an empty box.</summary>
    public int Garble;
    /// <summary>Page units per letter height, and the page's own margins.</summary>
    public double Unit = 20, Left = 8, Top = 10;
    public string Source = "emf";
    /// <summary>OCR only: the chance of a mistake per digit.</summary>
    public double Noise;
    /// <summary>The capture finds the QR codes and barcodes of the job.</summary>
    public bool SeesCodes = true;

    public static Path Draw(Rnd r, bool arabicLetters, double noise, Way? only = null)
    {
        Way way;
        if (only != null) way = only.Value;
        else
        {
            int k = r.Int(0, 99);
            way = k < 36 ? Way.Runs : k < 45 ? Way.Words : k < 49 ? Way.Letters : k < 57 ? Way.RowRuns : k < 72 ? Way.Lines :
                k < 77 ? Way.LinesPlaced : k < 83 ? Way.Visual : k < 87 ? Way.Garbled : k < 90 ? Way.GarbledRuns : Way.Ocr;
        }
        // Only letters outside the printer's alphabet are lost or turned round.
        if (!arabicLetters && way is Way.Garbled or Way.Visual or Way.LinesPlaced) way = Way.Lines;
        if (!arabicLetters && way == Way.GarbledRuns) way = Way.Runs;
        return new Path
        {
            Way = way,
            Garble = r.Of(0, 0, 0, 1, 2, 2, 3, 4),
            Unit = r.Of(10.0, 14, 20, 22, 24, 28, 60, 100, 150),
            Left = r.Of(0.0, 4, 12, 30),
            Top = r.Of(0.0, 10, 40),
            Source = way == Way.Ocr ? "ocr" : way is Way.Lines or Way.LinesPlaced or Way.Visual or Way.Garbled ? r.Of("escpos", "lines") : r.Of("emf", "emf", "xps"),
            Noise = noise * r.Of(0.3, 1, 1, 2),
            SeesCodes = r.P(way == Way.Ocr ? 0.3 : 0.75),
        };
    }
}

public static class Arrival
{
    static Arrival() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static ReceiptPage Make(Sheet s, Path p, Rnd r)
    {
        var codes = p.SeesCodes ? s.Codes : new List<string>();
        switch (p.Way)
        {
            case Way.Lines: return Lines(s.ToLines(false), p, codes);
            case Way.LinesPlaced: return Lines(s.ToLines(true), p, codes);
            case Way.Visual: return Lines(s.ToLines(true).Select(Backwards).ToList(), p, codes);
            case Way.Garbled: return Lines(Lose(s, p.Garble).ToLines(false), p, codes);
            case Way.GarbledRuns: return new ReceiptPage(Runs(Lose(s, p.Garble), p, Way.Runs, r, s.Rtl), p.Source, true, 0, codes);
            case Way.Ocr: return Misread.Page(Runs(s, p, r.P(0.5) ? Way.Words : Way.Runs, r, s.Rtl), p, r, codes);
            default: return new ReceiptPage(Runs(s, p, p.Way, r, s.Rtl), p.Source, true, 0, codes);
        }
    }

    static ReceiptPage Lines(List<string> lines, Path p, List<string> codes)
    {
        var page = ReceiptPage.FromLines(lines, p.Source);
        return codes.Count == 0 ? page : new ReceiptPage(page.Runs, p.Source, true, 0, codes);
    }

    // ---------- places ----------

    /// <summary>The width of a letter in letter heights: a proportional font.</summary>
    static double CharWidth(char c) => c switch
    {
        ' ' or '.' or ',' or ':' or '\'' or 'i' or 'l' or 'I' or '|' or 'ا' or 'أ' or 'إ' or '٫' or '٬' => 0.27,
        >= '0' and <= '9' => 0.5,
        'M' or 'W' or 'm' or 'w' or '@' or '%' => 0.6,
        _ => Sheet.Wide(c) == 2 ? 1.0 : Sheet.Wide(c) == 0 ? 0 : char.IsUpper(c) ? 0.58 : 0.46,
    };
    static double Width(string s) => s.Sum(CharWidth);
    const double Grid = 0.6;

    /// <summary>Every cell where a proportional font puts it. mirror: the start side is on the right.</summary>
    static List<TextRun> Runs(Sheet s, Path p, Way way, Rnd r, bool mirror)
    {
        var o = new List<TextRun>();
        double y = p.Top;
        foreach (var row in s.Rows)
        {
            double h = row.Scale;
            var pieces = new List<(string text, double x, double w)>();
            foreach (var c in row.Cells)
            {
                double w = Width(c.Text) * h, box = c.Width * Grid, free = Math.Max(0, box - w);
                double x = c.Col * Grid + c.Align switch { Al.Start => 0, Al.Center => free / 2, _ => free };
                pieces.Add((c.Text, mirror ? s.W * Grid - x - w : x, w));
            }
            if (way == Way.RowRuns && pieces.Count > 1)
            {
                // One string with spaces between the columns, from the first letter to the last.
                double x0 = pieces.Min(q => q.x), x1 = pieces.Max(q => q.x + q.w);
                var line = new StringBuilder(pieces[0].text);
                for (int i = 1; i < pieces.Count; i++)
                {
                    var (a, b) = (pieces[i - 1], pieces[i]);
                    double gap = mirror ? a.x - b.x - b.w : b.x - a.x - a.w;
                    line.Append(' ', Math.Max(2, (int)(gap / (0.27 * h)))).Append(b.text);
                }
                pieces = new() { (line.ToString(), x0, x1 - x0) };
            }
            foreach (var (text, x, w) in pieces)
            {
                if (way is Way.Words or Way.Letters) Split(o, text, x, w, y, h, row.Bold, p, way == Way.Letters, r);
                else o.Add(new TextRun(text, p.Left + x * p.Unit, y, w * p.Unit, h * p.Unit, row.Bold));
            }
            y += (row.Cells.Count == 0 ? 0.6 : h * 1.25) * p.Unit;
        }
        return o;
    }

    /// <summary>One run per word or per few letters. Arabic words follow each other from right to left.</summary>
    static void Split(List<TextRun> o, string text, double x, double w, double y, double h, bool bold, Path p, bool letters, Rnd r)
    {
        bool rtl = text.Any(IsRtl);
        double at = rtl ? x + w : x;
        // On a right-to-left line, Latin words that follow each other keep their own order.
        var groups = new List<string>();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (rtl && groups.Count > 0 && groups[^1].Any(char.IsAsciiLetter) && word.Any(char.IsAsciiLetter)) groups[^1] += " " + word;
            else groups.Add(word);
        }
        foreach (var g in groups)
        {
            double gw = Width(g) * h;
            double left = rtl ? at - gw : at;
            if (!letters || g.Length < 3) Put(g, left, gw);
            else
            {
                bool back = g.Any(IsRtl);
                if (back && g.Any(char.IsDigit)) Put(g, left, gw);
                else
                {
                    double pos = back ? left + gw : left;
                    for (int i = 0; i < g.Length;)
                    {
                        int n = Math.Min(r.Int(1, 4), g.Length - i);
                        string part = g.Substring(i, n);
                        double pw = Width(part) * h;
                        if (back) pos -= pw;
                        Put(part, pos, pw);
                        if (!back) pos += pw;
                        i += n;
                    }
                }
            }
            at = rtl ? at - gw - 0.27 * h : at + gw + 0.27 * h;
        }
        void Put(string t, double px, double pw) => o.Add(new TextRun(t, p.Left + px * p.Unit, y, pw * p.Unit, h * p.Unit, bold));
    }

    public static bool IsRtl(char c) => c is >= '\u0590' and <= '\u08FF' and not (>= '٠' and <= '٩') and not (>= '۰' and <= '۹') and not '٫' and not '٬'
        or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC';

    // ---------- letters lost or turned round ----------

    /// <summary>A line whose letters are stored in the order they stand on the paper: Arabic backwards, numbers and Latin words not.</summary>
    static string Backwards(string line)
    {
        if (!line.Any(IsRtl)) return line;
        var sb = new StringBuilder();
        foreach (var piece in System.Text.RegularExpressions.Regex.Split(line, "( {2,})"))
        {
            if (!piece.Any(IsRtl)) { sb.Append(piece); continue; }
            // Whole piece from its end, then each stretch without Arabic put right again.
            var a = piece.Reverse().ToArray();
            int i = 0;
            while (i < a.Length)
            {
                if (IsRtl(a[i]) || a[i] == ' ') { i++; continue; }
                int j = i;
                while (j < a.Length && !IsRtl(a[j]) && !(a[j] == ' ' && !(j + 1 < a.Length && char.IsAsciiLetter(a[j + 1]) && char.IsAsciiLetter(a[j - 1])))) j++;
                Array.Reverse(a, i, j - i);
                i = j;
            }
            sb.Append(new string(a));
        }
        return sb.ToString();
    }

    /// <summary>The same sheet with every letter the print path cannot carry replaced.</summary>
    static Sheet Lose(Sheet s, int how)
    {
        var o = new Sheet(s.W, s.Rtl);
        foreach (var row in s.Rows)
        {
            var n = new SheetRow { Scale = row.Scale, Bold = row.Bold };
            foreach (var c in row.Cells) n.Cells.Add(c with { Text = Lose(c.Text, how) });
            o.Rows.Add(n);
        }
        return o;
    }

    static string Lose(string t, int how)
    {
        if (!t.Any(c => c > 0x24F)) return t;
        var sb = new StringBuilder();
        foreach (char c in t)
        {
            if (c <= 0x24F) sb.Append(c);
            else sb.Append(how switch
            {
                1 => ".",
                2 => Encoding.GetEncoding(1252).GetString(Encoding.GetEncoding(1256).GetBytes(new[] { c })),
                3 => Encoding.GetEncoding(1252).GetString(Encoding.UTF8.GetBytes(new[] { c })),
                4 => "\u25A1",
                _ => "?",
            });
        }
        return sb.ToString();
    }
}

/// <summary>What an OCR engine does to a clean page.</summary>
public static class Misread
{
    static readonly Dictionary<char, string> Digit = new()
    {
        ['0'] = "8O6", ['1'] = "7l4", ['2'] = "7Z", ['3'] = "8955", ['4'] = "19A", ['5'] = "6S3", ['6'] = "805b", ['7'] = "1T2", ['8'] = "3B06", ['9'] = "048g",
    };

    public static ReceiptPage Page(List<TextRun> runs, Path p, Rnd r, List<string> codes)
    {
        double n = p.Noise;
        var o = new List<TextRun>();
        // Rows as printed: runs that share a top edge.
        foreach (var row in runs.GroupBy(q => q.Y).OrderBy(g => g.Key))
        {
            double move = 0;
            var list = row.ToList();
            double h = list[0].Height;
            if (r.P(n * 0.6)) move = -h * r.Real(0.7, 1.0);            // read together with the row above
            int cut = list.Count > 1 && r.P(n * 0.8) ? r.Int(1, list.Count - 1) : -1; // its end read as another row
            for (int i = 0; i < list.Count; i++)
            {
                var q = list[i];
                if (r.P(n * 0.15)) continue;                            // not seen at all
                double y = q.Y + move + h * r.Real(-0.06, 0.06) + (cut >= 0 && i >= cut ? h * 0.65 : 0);
                o.Add(new TextRun(Text(q.Text, n, r), q.X + h * r.Real(-0.1, 0.1), y, q.Width, q.Height * r.Real(0.92, 1.08)));
            }
        }
        return new ReceiptPage(o, "ocr", false, 0, codes);
    }

    static string Text(string t, double n, Rnd r)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i];
            if (Digit.TryGetValue(c, out var like) && r.P(n)) { sb.Append(like[r.Int(0, like.Length - 1)]); continue; }
            if (c is >= '٠' and <= '٩' or >= '۰' and <= '۹' or >= '०' and <= '९' && r.P(n * 1.5)) { sb.Append((char)(c + (r.P(0.5) && c is not ('٠' or '۰' or '०') ? -1 : c is '٩' or '۹' or '९' ? 0 : 1))); continue; }
            bool mark = c is '.' or ',' or '٫' && i > 0 && i + 1 < t.Length && char.IsDigit(t[i - 1]) && char.IsDigit(t[i + 1]);
            if (mark && r.P(n * 1.5))
            {
                int k = r.Int(0, 3);
                if (k == 0) continue;                                   // 2.500 as 2500
                sb.Append(k == 1 ? (c == '.' ? "," : ".") : k == 2 ? c + " " : " ");
                continue;
            }
            if (c == ' ' && r.P(n)) continue;                           // two words as one
            if (char.IsDigit(c) && r.P(n * 0.15)) { sb.Append(c).Append(r.P(0.5) ? " " : "."); continue; }
            if (char.IsLetter(c) && r.P(n * 1.2)) { sb.Append(r.P(0.3) ? "" : (r.P(0.5) ? c == 'l' ? '1' : c == 'O' ? '0' : c == 'S' ? '5' : c : (char)(c ^ 1)).ToString()); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
