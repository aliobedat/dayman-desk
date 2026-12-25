using System.Globalization;
using System.Text;

namespace DaymanDesk.ReceiptLab;

/// <summary>Start is the side reading begins on: the right edge of an Arabic paper.</summary>
public enum Al { Start, Center, End }

/// <summary>A piece of text in a box, in character columns counted from the start side.</summary>
public sealed record Cell(string Text, int Col, int Width, Al Align = Al.Start);

public sealed class SheetRow
{
    public List<Cell> Cells { get; } = new();
    public double Scale = 1;
    public bool Bold;
}

/// <summary>One paper as the POS lays it out: rows of cells on a grid of W columns. Text is in reading order.</summary>
public sealed class Sheet
{
    public Sheet(int columns, bool rtl) { W = columns; Rtl = rtl; }

    public int W { get; }
    public bool Rtl { get; }
    public List<SheetRow> Rows { get; } = new();
    /// <summary>What the QR codes and barcodes on the paper hold.</summary>
    public List<string> Codes { get; } = new();

    /// <summary>Free text, wrapped at the paper's width.</summary>
    public Sheet Line(string text, Al al = Al.Start, double scale = 1, bool bold = false)
    {
        int w = Math.Max(4, (int)(W / scale));
        foreach (var part in Wrap(text, w)) Add(scale, bold, new Cell(part, 0, W, al));
        return this;
    }

    /// <summary>A label at the start and a value at the end; on two rows when they do not fit on one.</summary>
    public Sheet Pair(string label, string value, double scale = 1, bool bold = false)
    {
        if ((Wide(label) + Wide(value) + 1) * scale > W) scale = 1;
        int v = Units(value, scale);
        if (Units(label, scale) + v + 1 <= W) Add(scale, bold, new Cell(label, 0, W - v - 1), new Cell(value, W - v, v, Al.End));
        else { Line(label, Al.Start, scale, bold); Add(scale, bold, new Cell(value, 0, W, Al.End)); }
        return this;
    }

    /// <summary>Label, value in the middle, second label at the end (papers in two languages).</summary>
    public Sheet Triple(string a, string value, string b, double scale = 1, bool bold = false)
    {
        if ((Wide(a) + Wide(value) + Wide(b) + 2) * scale > W) scale = 1;
        int la = Units(a, scale), lb = Units(b, scale), lv = Units(value, scale);
        if (la + lb + lv + 2 > W) return Pair(a + " " + b, value, scale, bold);
        int at = Math.Clamp((W - lv) / 2, la + 1, W - lb - 1 - lv);
        Add(scale, bold, new Cell(a, 0, la), new Cell(value, at, lv, Al.Center), new Cell(b, W - lb, lb, Al.End));
        return this;
    }

    public Sheet Cells(params Cell[] cells) { Add(1, false, cells); return this; }
    public Sheet Cells(double scale, bool bold, params Cell[] cells) { Add(scale, bold, cells); return this; }
    /// <summary>A rule made of characters (a rule drawn as a line is no text: Blank).</summary>
    public Sheet Rule(char c = '-') { Add(1, false, new Cell(new string(c, W), 0, W)); return this; }
    public Sheet Blank() { Rows.Add(new SheetRow()); return this; }

    void Add(double scale, bool bold, params Cell[] cells)
    {
        var row = new SheetRow { Scale = scale, Bold = bold };
        row.Cells.AddRange(cells.Where(c => c.Text.Trim().Length > 0));
        Rows.Add(row);
    }

    static int Units(string s, double scale) => (int)Math.Ceiling(Wide(s) * scale);

    /// <summary>Columns a text takes: two for a Chinese, Japanese or Korean letter, none for a mark over or under another.</summary>
    public static int Wide(string s) => s.Sum(Wide);
    public static int Wide(char c)
    {
        if (c < 0x300) return 1;
        if (c >= 0x1100 && (c <= 0x115F || (c >= 0x2E80 && c <= 0xA4CF) || (c >= 0xAC00 && c <= 0xD7A3) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFF60) || (c >= 0xFFE0 && c <= 0xFFE6))) return 2;
        var k = CharUnicodeInfo.GetUnicodeCategory(c);
        return k is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format ? 0 : 1;
    }

    public static List<string> Wrap(string text, int width)
    {
        var o = new List<string>();
        if (Wide(text) <= width) { o.Add(text); return o; }
        var line = new StringBuilder();
        int have = 0;
        foreach (var word0 in text.Split(' '))
        {
            var word = word0;
            while (Wide(word) > width)
            {
                if (have > 0) { o.Add(line.ToString()); line.Clear(); have = 0; }
                int n = 0, w = 0;
                while (n < word.Length && w + Wide(word[n]) <= width) w += Wide(word[n++]);
                o.Add(word.Substring(0, n));
                word = word.Substring(n);
            }
            int ww = Wide(word);
            if (have > 0 && have + 1 + ww > width) { o.Add(line.ToString()); line.Clear(); have = 0; }
            if (have > 0) { line.Append(' '); have++; }
            line.Append(word);
            have += ww;
        }
        if (have > 0) o.Add(line.ToString());
        return o;
    }

    /// <summary>The rows as fixed-width text. placed: the paper as the eye sees it, left to right, so an Arabic label is on
    /// the right; otherwise the start of each row comes first, as a POS sends it.</summary>
    public List<string> ToLines(bool placed)
    {
        var o = new List<string>();
        foreach (var row in Rows)
        {
            var sb = new StringBuilder();
            int at = 0;
            foreach (var (text, col) in Spots(row, placed && Rtl).OrderBy(x => x.col))
            {
                int pad = Math.Max(col - at, at == 0 ? 0 : 1);
                sb.Append(' ', pad).Append(text);
                at += pad + Wide(text);
            }
            o.Add(sb.ToString().TrimEnd());
        }
        return o;
    }

    /// <summary>The first column of each cell of a row on a fixed-width printer, where every size takes the same place.</summary>
    IEnumerable<(string text, int col)> Spots(SheetRow row, bool mirror)
    {
        foreach (var c in row.Cells)
        {
            int w = Wide(c.Text), free = Math.Max(0, c.Width - w);
            int col = c.Col + c.Align switch { Al.Start => 0, Al.Center => free / 2, _ => free };
            yield return (c.Text, mirror ? Math.Max(0, W - col - w) : col);
        }
    }
}
