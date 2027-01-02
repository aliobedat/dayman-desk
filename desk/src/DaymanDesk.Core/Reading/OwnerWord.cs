using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>What became of the owner's own numbers. Doubt: this shop's papers say otherwise (a slip of the finger): ask him once more.</summary>
public enum Told { Done, NotFound, Doubt }

/// <summary>
/// The owner typed what his paper says, where the picture was read wrong: the page is put right, its rows are learned as shown by
/// him, and the shapes of the digits he named are kept apart until a receipt's own sums agree with them (DigitMemory). One wrong
/// word of his makes later papers doubtful at most, never wrong.
/// </summary>
internal static class OwnerWord
{
    static readonly Regex NumberRx = new(@"[0-9٠-٩]+(?:[.,٫٬'][0-9٠-٩]+)*", RegexOptions.Compiled);
    static readonly Regex CodeRx = new(@"[0-9٠-٩A-Za-z]+(?:[-/_.#][0-9٠-٩A-Za-z]+)*", RegexOptions.Compiled);

    /// <summary>One printed number put right.</summary>
    sealed class Spot { public int Row, Run, At, Length, Cost; public string Was = "", Now = ""; public double Word; }

    static char Latin(char c) => c is >= '٠' and <= '٩' ? (char)(c - '٠' + '0') : c;
    static string Digits(string s) => new(s.Where(char.IsDigit).Select(Latin).ToArray());

    /// <summary>invoiceRow, totalRow: the rows he touched in page.Rows, -1 when he only typed. number: null when his papers print none.</summary>
    public static Told Tell(ReceiptPage page, int invoiceRow, string? number, int totalRow, decimal total, ReaderMemory memory, DateTime now, bool insist)
    {
        if (total <= 0 || total > 9_999_999 || page.Rows.Count == 0) return Told.NotFound;
        var words = WordsOf(page, memory);
        var sum = Find(page, totalRow, NumberRx, (was, _) => Amount(was, total, memory.Decimals), words);
        if (sum == null) return Told.NotFound;
        Spot? no = null;
        string? typed = number == null ? null : new string(number.Trim().Where(c => c != ' ').ToArray());
        if (typed is { Length: > 0 })
        {
            no = Find(page, invoiceRow, CodeRx, (was, row) => row == sum.Row ? null : Code(was, typed), null);
            if (no == null && invoiceRow >= 0) return Told.NotFound;
        }
        var named = Named(page, sum).Concat(no == null ? Enumerable.Empty<(DigitShapes.Glyph, char)>() : Named(page, no)).ToList();
        if (!insist && (Against(page, memory, now, total) || named.Any(x => memory.Digits.Denies(x.Item1, x.Item2)) || Twofold(named))) return Told.Doubt;
        var right = Right(page, new[] { sum, no });
        // (He typed a number that nobody can find on the page: his papers have one, and its place stays open.)
        bool none = memory.TaughtNoNumber;
        var shown = memory.Numbers.Where(n => n.Taught).ToList();
        if (!SmartReader.Teach(right, no?.Row ?? -1, sum.Row, memory, now, total)) return Told.NotFound;
        if (no == null && typed is { Length: > 0 }) { memory.TaughtNoNumber = none; foreach (var n in shown) n.Taught = true; }
        memory.Digits.Tell(named, PaperReader.Mark(string.Join("\n", page.Runs.Select(r => r.Text))));
        return Told.Done;
    }

    /// <summary>The total's words on each row, to choose among rows with the same amount.</summary>
    static double[] WordsOf(ReceiptPage page, ReaderMemory memory)
    {
        var w = new double[page.Rows.Count];
        foreach (var a in Sheet.Read(page, memory.Decimals, memory.Cells)[0].Amounts) w[a.Token.PageRow] = Math.Max(w[a.Token.PageRow], TotalReader.Word(a));
        return w;
    }

    static Spot? Find(ReceiptPage page, int only, Regex rx, Func<string, int, (string Now, int Cost)?> fits, double[]? words)
    {
        Spot? best = null;
        for (int r = 0; r < page.Rows.Count; r++)
        {
            if (only >= 0 && r != only) continue;
            for (int i = 0; i < page.Rows[r].Count; i++)
                foreach (Match m in rx.Matches(page.Rows[r][i].Text))
                {
                    if (!m.Value.Any(char.IsDigit) || fits(m.Value, r) is not { } f) continue;
                    var s = new Spot { Row = r, Run = i, At = m.Index, Length = m.Length, Was = m.Value, Now = f.Now, Cost = f.Cost, Word = words?[r] ?? 0 };
                    if (best == null || s.Cost < best.Cost || s.Cost == best.Cost && words != null && s.Word >= best.Word) best = s;
                }
        }
        return best;
    }

    /// <summary>A printed amount that may be his total: the same digits, or as many with a third of them misread, or one lost or added.</summary>
    static (string, int)? Amount(string was, decimal total, int? decimals)
    {
        string read = Digits(was);
        (string, int)? best = null;
        for (int d = 0; d <= 3; d++)
        {
            decimal units = total * (decimal)Math.Pow(10, d);
            if (units != Math.Floor(units)) continue;
            string want = units.ToString("0", CultureInfo.InvariantCulture).PadLeft(d + 1, '0');
            if (Cost(read, want) is not { } cost) continue;
            // (How this shop prints its money goes first among «12.5», «12.50» and «12.500».)
            int all = cost * 4 + (decimals is { } own && own != d ? 1 : 0) + (MarkAt(was) == d ? 0 : 1);
            if (best is { } b && b.Item2 <= all) continue;
            string text = read.Length == want.Length && MarkAt(was) == d ? Fill(was, want) : Script(d == 0 ? want : want.Insert(want.Length - d, "."), was);
            best = (text, all);
        }
        return best;
    }

    static (string, int)? Code(string was, string want)
    {
        string a = new(was.Where(char.IsLetterOrDigit).Select(c => char.ToUpperInvariant(Latin(c))).ToArray()), b = new(want.Where(char.IsLetterOrDigit).Select(c => char.ToUpperInvariant(Latin(c))).ToArray());
        if (b.Length == 0 || !b.Any(char.IsDigit) || Cost(a, b) is not { } cost) return null;
        return (cost == 0 ? was : a.Length == b.Length && a.All(char.IsDigit) && b.All(char.IsDigit) ? Fill(was, b) : Script(want, was), cost);
    }

    static int? Cost(string read, string want)
    {
        if (read == want) return 0;
        if (read.Length == want.Length) return read.Zip(want, (x, y) => x == y ? 0 : 1).Sum() is var off && off <= Math.Max(1, want.Length / 3) ? off : null;
        return want.Length >= 4 && Math.Abs(read.Length - want.Length) == 1 && Lexicon.OneOff(read, want) ? 2 : null;
    }

    /// <summary>How many digits stand after the last mark, 0 when there is none.</summary>
    static int MarkAt(string s) => s.LastIndexOfAny(PageText.Seps) is var i && i < 0 ? 0 : s.Length - i - 1;

    /// <summary>The printed marks and the printed kind of digits, with his digits.</summary>
    static string Fill(string was, string want)
    {
        var o = new StringBuilder();
        int i = 0;
        foreach (char c in was) o.Append(char.IsDigit(c) ? Like(want[i++], c) : c);
        return o.ToString();
    }

    static char Like(char digit, char printed) => printed is >= '٠' and <= '٩' ? (char)(Latin(digit) - '0' + '٠') : Latin(digit);
    static string Script(string want, string was) => was.Any(c => c is >= '٠' and <= '٩') ? new string(want.Select(c => char.IsDigit(c) ? Like(c, '٠') : c == '.' ? '٫' : c).ToArray()) : want;

    /// <summary>The shapes of a number's digits, each with the digit he says it is.</summary>
    static IEnumerable<(DigitShapes.Glyph, char)> Named(ReceiptPage page, Spot s)
    {
        string was = Digits(s.Was), want = Digits(s.Now);
        if (page.Digits == null || was.Length != want.Length) yield break;
        var shapes = page.Digits.FirstOrDefault(n => new string(n.Select(g => Latin(g.Char)).ToArray()) == was);
        if (shapes == null) yield break;
        for (int i = 0; i < want.Length; i++) yield return (shapes[i], Like(want[i], shapes[i].Char));
    }

    /// <summary>One shape named as two digits: one of them is a slip.</summary>
    static bool Twofold(List<(DigitShapes.Glyph, char)> named)
    {
        for (int i = 0; i < named.Count; i++) for (int k = i + 1; k < named.Count; k++) if (named[i].Item2 != named[k].Item2 && DigitShapes.Same(named[i].Item1, named[k].Item1)) return true;
        return false;
    }

    /// <summary>The paper proves another total by its own sums.</summary>
    static bool Against(ReceiptPage page, ReaderMemory memory, DateTime now, decimal total) =>
        SmartReader.Read(page, memory, now) is { TotalCertain: true } r && r.Total != total;

    static ReceiptPage Right(ReceiptPage page, Spot?[] spots)
    {
        var runs = new List<TextRun>();
        for (int r = 0; r < page.Rows.Count; r++)
            for (int i = 0; i < page.Rows[r].Count; i++)
            {
                var run = page.Rows[r][i];
                var mine = spots.Where(s => s != null && s.Row == r && s.Run == i).Select(s => s!).OrderByDescending(s => s.At).ToList();
                if (mine.Count == 0) { runs.Add(run); continue; }
                string text = run.Text;
                foreach (var s in mine) text = text.Substring(0, s.At) + s.Now + text.Substring(s.At + s.Length);
                runs.Add(new TextRun(text, run.X, run.Y, run.Width, run.Height, run.Bold) { Sure = true });
            }
        return new ReceiptPage(runs, page.Source, page.Exact, page.Width, page.Codes) { Digits = page.Digits, Done = page.Done };
    }
}
