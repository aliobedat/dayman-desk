using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>How one page prints its money.</summary>
internal sealed class Habit
{
    /// <summary>'.', ',' or '٬'; '\0' when the page prints no decimals.</summary>
    public char Mark;
    /// <summary>Digits after the mark: 2, 3 or 0.</summary>
    public int Decimals;
    /// <summary>A space parts the thousands («1 234,50»); else such a piece is two numbers.</summary>
    public bool Spaces;
    /// <summary>Amounts are printed as short as they get («7.5», «15»): an integer is an amount too.</summary>
    public bool Short;
    /// <summary>«12,500» alone may be twelve and a half or twelve thousand, and nothing on the page tells.</summary>
    public bool Unsure;
}

/// <summary>A number of the page that may be money.</summary>
internal sealed class Amount
{
    public Token Token = null!;
    public int Row;
    /// <summary>Place of its token in the row, in reading order.</summary>
    public int At;
    /// <summary>The absolute value in thousandths.</summary>
    public long Units;
    public bool Negative;
    public int Decimals;
    /// <summary>Printed the way this page prints money (the others are quantities, weights, bare integers).</summary>
    public bool Money;
    /// <summary>What its label says it is.</summary>
    public Role Role;
    /// <summary>The label belongs to an amount before it in the row, or to the row above.</summary>
    public bool Borrowed;
    public long Signed => Negative ? -Units : Units;
    public decimal Value => Units / 1000m;
    public override string ToString() => (Negative ? "-" : "") + Value.ToString(CultureInfo.InvariantCulture) + " " + Role + " @" + Row;
}

/// <summary>Reads numbers by the page's own habit: which mark is the decimal one, how many decimals, what parts thousands.</summary>
internal static class Money
{
    static readonly char[] Seps = PageText.Seps;

    /// <summary>The habit seen on the page, or taken from the papers before when this one does not show it.</summary>
    public static Habit Learn(List<TextRow> rows, Dictionary<string, int> langs, bool spaces, Habit? before)
    {
        var dec = new Dictionary<char, int>();
        var thousands = new Dictionary<char, int>();
        var digits = new Dictionary<int, int>();
        var open = new Dictionary<char, int>();
        int plain = 0, currency = -1;
        void Add<T>(Dictionary<T, int> d, T k, int n = 1) where T : notnull => d[k] = d.TryGetValue(k, out int c) ? c + n : n;
        foreach (var row in rows)
            foreach (var t in row.Tokens)
            {
                if (t.Kind == TokenKind.Word)
                {
                    int c = Lexicon.CurrencyDecimals(t.Text);
                    if (c >= 0 && (currency < 0 || c == 3 || c == 0)) currency = c;
                }
                if (t.Kind != TokenKind.Number || t.Unit) continue;
                string s = t.Text;
                int space = s.LastIndexOf(' ');
                if (space >= 0 && !spaces) s = s.Substring(space + 1);
                s = s.Replace(" ", "").Replace("'", "");
                int last = s.LastIndexOfAny(Seps);
                if (last < 0) { plain++; continue; }
                char m = s[last];
                int d = s.Length - last - 1, first = s.IndexOfAny(Seps);
                if (first == last)
                {
                    if (d == 3 && !(s[0] == '0' && last == 1) && last <= 3) { Add(open, m); continue; }
                    if (d > 4 || d == 0) continue;
                    Add(dec, m, 2);
                    if (d <= 3) Add(digits, d);
                    if (space >= 0 || t.Text.IndexOf('\'') > 0) Add(dec, m, 2);
                }
                else if (s[first] != m) { Add(dec, m, 4); Add(thousands, s[first], 4); if (d <= 3) Add(digits, d); }
                else if (d == 3) Add(thousands, m, 4);
            }
        var h = new Habit { Spaces = spaces };
        char mark = dec.Count == 0 ? '\0' : dec.OrderByDescending(x => x.Value).ThenBy(x => x.Key).First().Key;
        // A mark that parts thousands somewhere is no decimal mark, whatever a stray number says.
        if (mark != '\0' && thousands.TryGetValue(mark, out int th) && th >= dec[mark]) mark = '\0';
        if (mark == '\0' && open.Count > 0)
        {
            char m = open.OrderByDescending(x => x.Value).First().Key;
            if (thousands.ContainsKey(m)) { }
            else if (before != null && (before.Mark == m || before.Decimals == 0) && !before.Unsure) mark = before.Mark == m ? m : '\0';
            else if (currency == 3) mark = m;
            else if (currency is 0 or 2) { }
            else
            {
                // No currency: the languages. Three decimals are printed in the Arab world and Tunisia; the others part thousands.
                bool Speaks(string l) => langs.TryGetValue(l, out int n) && n > 0;
                bool ar = Speaks("ar"), other = langs.Any(l => l.Value > 0 && l.Key != "ar" && l.Key != "en");
                if (m == '.') { if (!other || ar) mark = m; }
                else if (Speaks("fr") && m == ',') mark = m;
                else if (ar) { mark = m == '٬' ? '\0' : m; h.Unsure = true; }
            }
            if (mark != '\0') Add(digits, 3, open[m]);
        }
        else if (mark != '\0' && open.TryGetValue(mark, out int o)) Add(digits, 3, o);
        h.Mark = mark;
        if (mark != '\0' && digits.Count > 0)
        {
            h.Decimals = digits.OrderByDescending(x => x.Value).ThenByDescending(x => x.Key).First().Key;
            int all = digits.Values.Sum();
            // «7.5» among «12.25»: numbers printed as short as they get. One decimal alone is a habit of its own.
            if (digits.TryGetValue(1, out int one) && (h.Decimals == 1 || one * 5 >= all)) { h.Short = true; h.Decimals = Math.Max(2, h.Decimals); }
            else if (h.Decimals == 3 && digits.TryGetValue(2, out int two) && two * 5 >= all) h.Short = true;
        }
        return h;
    }

    /// <summary>The value in thousandths and the decimals printed, or null when it is no number of this habit.</summary>
    public static (long units, int decimals)? Parse(string text, Habit h)
    {
        string s = text.Replace(" ", "").Replace("'", "");
        int last = s.LastIndexOfAny(Seps), decimals = 0;
        string whole = s, frac = "";
        if (last >= 0)
        {
            char m = s[last];
            int d = s.Length - last - 1, first = s.IndexOfAny(Seps);
            bool single = first == last, mixed = s[first] != m;
            bool isDec = mixed || (single && (m == h.Mark || d != 3 || (s[0] == '0' && last == 1)));
            if (mixed && s.IndexOf(m) != last) return null;            // «1.234,56,78»
            if (!single && !mixed && d != 3) return null;              // «1.2.3»
            if (isDec) { whole = s.Substring(0, last); frac = s.Substring(last + 1); decimals = d; }
            foreach (var g in whole.Split(Seps).Skip(1)) if (g.Length is not (2 or 3)) return null; // 2: «1,25,000»
            whole = new string(whole.Where(char.IsDigit).ToArray());
        }
        if (whole.Length == 0) whole = "0";
        if (whole.Length > 12 || frac.Length > 6) return null;
        if (!long.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out long w)) return null;
        long f = 0;
        if (frac.Length > 0)
        {
            string f3 = (frac + "000").Substring(0, 3);
            f = long.Parse(f3, NumberStyles.None, CultureInfo.InvariantCulture);
            if (frac.Length > 3 && frac[3] >= '5') f++;
        }
        return (w * 1000 + f, decimals);
    }

    /// <summary>A piece like «2 500,00» cut into its two numbers, on a page that does not part thousands with a space.</summary>
    public static void SplitSpaced(List<TextRow> rows)
    {
        foreach (var row in rows)
            for (int i = 0; i < row.Tokens.Count; i++)
            {
                var t = row.Tokens[i];
                if (!t.Spaced) continue;
                int cut = t.Text.IndexOf(' ');
                double step = (t.Right - t.X) / t.Text.Length;
                // In a right-to-left row a number still runs left to right.
                var a = new Token { Kind = TokenKind.Number, Text = t.Text.Substring(0, cut), Row = t.Row, PageRow = t.PageRow, X = t.X, Right = t.X + cut * step, Height = t.Height, Bold = t.Bold, Hash = t.Hash };
                var b = new Token
                {
                    Kind = TokenKind.Number, Text = t.Text.Substring(cut + 1), Row = t.Row, PageRow = t.PageRow, X = t.X + (cut + 1) * step, Right = t.Right, Height = t.Height, Bold = t.Bold,
                    Currency = t.Currency, Unit = t.Unit, Negative = t.Negative, Factor = t.Factor, Spaced = t.Text.IndexOf(' ', cut + 1) > 0,
                };
                row.Tokens[i] = a;
                row.Tokens.Insert(i + 1, b);
            }
    }

    /// <summary>Every number of the page that may be money.</summary>
    public static List<Amount> Read(List<TextRow> rows, List<Hit>[] hits, Habit h)
    {
        var r = new List<Amount>();
        foreach (var row in rows)
            for (int i = 0; i < row.Tokens.Count; i++)
            {
                var t = row.Tokens[i];
                if (t.Kind != TokenKind.Number || t.Hash) continue;
                if (Parse(t.Text, h) is not { } p) continue;
                bool money;
                if (h.Decimals > 0)
                    money = p.decimals > 0 ? p.decimals == h.Decimals || (h.Short && p.decimals < h.Decimals) || (p.decimals == 2 && t.Currency)
                        : t.Currency && t.Text.Length <= 7 || t.Text.IndexOfAny(Seps) > 0 && t.Currency;
                else
                    money = p.decimals == 0 && t.Text.Length <= 11 && (t.Text.IndexOfAny(Seps) > 0 || t.Spaced || t.Currency || (t.Text[0] != '0' && t.Text.Length is >= 2 and <= 8) || t.Text == "0");
                if (t.Unit || t.Text.Length > 1 && t.Text[0] == '0' && char.IsDigit(t.Text[1])) money = false;
                r.Add(new Amount { Token = t, Row = row.Index, At = i, Units = p.units, Decimals = p.decimals, Negative = t.Negative && p.units != 0, Money = money });
            }
        return r;
    }
}
