using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>
/// Money printed over two columns, the large unit beside the small one («دينار | فلس», «JD | Fils», in any order): «1 | 200» is
/// 1.200, never 200. The two cells are joined into one number before anything else is read.
/// </summary>
internal static class Coins
{
    static readonly HashSet<string> Large = Words("دينار|دنانير|دينار اردني|ريال|ريالات|درهم|دراهم|جنيه|جنيهات|ليرة|jd|jod|jds|dinar|dinars|kd|kwd|bd|bhd|ro|omr|rial|riyal|riyals|rials|sr|sar|qr|qar|dhs|dh|aed|dirham|dirhams|le|egp|pound|pounds|lira|usd|dollar|dollars|euro|euros|tl|rs|rupees|د ا|د ك|د ب|ر ع|ر س|ر ق|د إ|ج م|د ل");
    /// <summary>The small units, and how many digits they print.</summary>
    static readonly Dictionary<string, int> Small = new(StringComparer.Ordinal);

    static Coins()
    {
        foreach (var w in Words("فلس|فلسا|فلوس|fils|fills|بيسة|بيسه|baisa|baiza|bz")) Small[w] = 3;
        foreach (var w in Words("هللة|هللات|halala|halalas|hh|قرش|قروش|pt|piaster|piasters|piastre|piastres|qirsh|درهم|dirham|سنت|سنتيم|cent|cents|centime|centimes|cts|kurus|krs|paisa|paise|بيسا|پيسے")) if (!Small.ContainsKey(w)) Small[w] = 2;
    }

    static HashSet<string> Words(string s) => new(s.Split('|').Select(w => PageText.Canon(PageText.Fold(w).Replace(" ", ""))), StringComparer.Ordinal);

    static bool IsLarge(Token t) => t.Kind == TokenKind.Word && Large.Contains(t.Canon);
    static bool Whole(Token t) => t.Kind == TokenKind.Number && !t.Unit && !t.Hash && t.Text.Length <= 6 && t.Text.All(char.IsDigit);

    /// <summary>How many digits the small one of two units side by side prints, 0 when they are no such pair.</summary>
    static int Pair(Token a, Token b)
    {
        if (a.Kind != TokenKind.Word || b.Kind != TokenKind.Word) return 0;
        if (!(IsLarge(a) && Small.ContainsKey(b.Canon) || IsLarge(b) && Small.ContainsKey(a.Canon))) return 0;
        // «ريال | درهم» in Doha, «دينار | درهم» in Tripoli, «درهم | فلس» in Dubai: the large unit tells how many.
        bool first = IsLarge(a) && Small.ContainsKey(b.Canon) && !(a.Canon == "درهم" && Small[b.Canon] == 2 && IsLarge(b));
        var (large, small) = first ? (a.Canon, b.Canon) : (b.Canon, a.Canon);
        return large is "درهم" or "دراهم" or "dhs" or "dh" or "aed" or "dirham" or "dirhams" ? 2 : large is "دينار" or "دنانير" or "jd" or "jod" or "dinar" ? 3 : Small[small];
    }

    /// <summary>
    /// Joins the cells, by the header over them or as the owner showed (shown: how many digits the small unit has, negative when
    /// it stands on the left). How many digits the small unit has, 0 when the page has no such columns.
    /// </summary>
    public static int Join(List<TextRow> rows, int shown)
    {
        int digits = 0;
        foreach (var row in rows) digits = Math.Max(digits, Inline(row));
        int head = rows.FindIndex(r => r.Tokens.All(t => t.Kind is TokenKind.Word or TokenKind.Mark) && Enumerable.Range(0, Math.Max(0, r.Tokens.Count - 1)).Any(i => Pair(r.Tokens[i], r.Tokens[i + 1]) > 0));
        if (head < 0)
        {
            if (shown == 0) return digits;
            Money.SplitSpaced(rows);
            foreach (var row in rows) Shown(row, shown);
            return Math.Abs(shown);
        }
        var columns = new List<(double large, double small)>();
        var others = new List<double>();
        var h = rows[head].Tokens;
        for (int i = 0; i < h.Count; i++)
        {
            int n = i + 1 < h.Count ? Pair(h[i], h[i + 1]) : 0;
            if (n == 0) { others.Add(h[i].Center); continue; }
            digits = n;
            bool first = IsLarge(h[i]) && Small.ContainsKey(h[i + 1].Canon);
            columns.Add(first ? (h[i].Center, h[i + 1].Center) : (h[i + 1].Center, h[i].Center));
            i++;
        }
        var under = rows.Skip(head + 1).ToList();
        Money.SplitSpaced(under);
        bool left = columns[0].large < columns[0].small;
        foreach (var row in under)
        {
            bool any = false;
            foreach (var (large, small) in columns)
            {
                double wide = Math.Abs(large - small);
                Token? At(double x) => row.Tokens.Where(t => Whole(t) && Math.Abs(t.Center - x) <= 0.6 * wide && !others.Any(o => Math.Abs(t.Center - o) < Math.Abs(t.Center - x))).OrderBy(t => Math.Abs(t.Center - x)).FirstOrDefault();
                Token? a = At(large), b = At(small);
                if (a != null && a == b) { if (Math.Abs(a.Center - large) <= Math.Abs(a.Center - small)) b = null; else a = null; }
                if (b != null && b.Text.Length > digits || a == null && (b == null || b.Text.Length != digits)) continue;
                Put(row, a, b, digits);
                any = true;
            }
            // «المجموع 3 600» printed out of its columns.
            if (!any) Shown(row, left ? digits : -digits, last: true);
        }
        return digits;
    }

    /// <summary>«5 دينار و 200 فلس», «JD 5 Fils 200».</summary>
    static int Inline(TextRow row)
    {
        var t = row.Tokens;
        for (int i = 0; i + 3 < t.Count; i++)
        {
            int k = i + 2 < t.Count && t[i + 2].Kind == TokenKind.Word && t[i + 2].Canon is "و" or "and" ? 1 : 0;
            if (i + 3 + k >= t.Count) break;
            var (a, b) = Whole(t[i]) && Whole(t[i + 2 + k]) && Pair(t[i + 1], t[i + 3 + k]) > 0 ? (t[i], t[i + 2 + k]) : k == 0 && Whole(t[i + 1]) && Whole(t[i + 3]) && Pair(t[i], t[i + 2]) > 0 ? (t[i + 1], t[i + 3]) : (null, null);
            if (a == null || b == null) continue;
            int digits = Pair(t.First(x => x.Kind == TokenKind.Word && t.IndexOf(x) >= i && IsLarge(x)), t.First(x => t.IndexOf(x) >= i && Small.ContainsKey(x.Canon)));
            if (b.Text.Length > digits) continue;
            Put(row, a, b, digits);
            return digits;
        }
        return 0;
    }

    /// <summary>Two whole numbers side by side, the small one with all its digits: from the side of the small unit. last: only the last pair.</summary>
    static void Shown(TextRow row, int shown, bool last = false)
    {
        int digits = Math.Abs(shown);
        var line = row.Tokens.OrderBy(t => t.X).ToList();
        if (shown < 0) line.Reverse();
        for (int i = line.Count - 1; i > 0; i--)
        {
            if (!Whole(line[i]) || !Whole(line[i - 1]) || line[i].Text.Length != digits) continue;
            Put(row, line[i - 1], line[i], digits);
            if (last) return;
            i--;
        }
    }

    /// <summary>One token in the place of the two.</summary>
    static void Put(TextRow row, Token? large, Token? small, int digits)
    {
        var (a, b) = (large ?? small!, small ?? large!);
        int at = Math.Min(row.Tokens.IndexOf(a), row.Tokens.IndexOf(b));
        var t = new Token
        {
            Kind = TokenKind.Number, Text = (large?.Text ?? "0") + "." + (small?.Text ?? "").PadLeft(digits, '0'), Row = a.Row, PageRow = a.PageRow,
            X = Math.Min(a.X, b.X), Right = Math.Max(a.Right, b.Right), Height = Math.Max(a.Height, b.Height), Bold = a.Bold, Negative = a.Negative || b.Negative, Sure = a.Sure && b.Sure, Currency = true, Cells = true,
        };
        row.Tokens.Remove(a);
        row.Tokens.Remove(b);
        row.Tokens.Insert(at, t);
    }

    // ---- No header can be read ----

    /// <summary>
    /// A whole amount with another whole number right beside it, one of the two with exactly 3 digits or 2: the page may print
    /// its money over two columns. What the two come to in thousandths, and how to join them (as the memory keeps it), or null.
    /// </summary>
    public static (long units, int shown)? Beside(Sheet s, Amount a)
    {
        if (a.Token.Currency || a.Token.Cells || !Whole(a.Token)) return null;
        var row = s.Rows[a.Row].Tokens;
        foreach (int k in new[] { a.At - 1, a.At + 1 })
        {
            if (k < 0 || k >= row.Count || !Whole(row[k]) || row[k].Currency || row[k].Factor) continue;
            var (l, r) = row[k].X < a.Token.X ? (row[k], a.Token) : (a.Token, row[k]);
            foreach (int digits in new[] { 3, 2 })
            {
                bool right = r.Text.Length == digits, left = l.Text.Length == digits;
                if (!right && !left) continue;
                // Numbers read from left to right, unless only the left one can be the small unit.
                bool small = right && !(left && l.Text[0] == '0' && r.Text[0] != '0');
                var (big, coins) = small ? (l, r) : (r, l);
                if (big.Text.Length > 4) continue;
                return (long.Parse(big.Text, CultureInfo.InvariantCulture) * 1000 + long.Parse(coins.Text, CultureInfo.InvariantCulture) * (digits == 3 ? 1 : 10), small ? digits : -digits);
            }
        }
        return null;
    }
}
