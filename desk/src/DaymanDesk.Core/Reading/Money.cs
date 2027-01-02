using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>How one page prints its money.</summary>
internal sealed class Habit
{
    /// <summary>'.', ',' or '٬'; '\0' when the page prints no decimals.</summary>
    public char Mark;
    /// <summary>Digits after the mark: 2, 3 or 0.</summary>
    public int Decimals;
    /// <summary>Amounts are printed as short as they get («7.5», «15»): an integer is an amount too.</summary>
    public bool Short;
    /// <summary>«12.500» alone may be twelve and a half or twelve thousand, and nothing on the page tells.</summary>
    public bool Unsure;
    /// <summary>The page itself shows its habit (a leading zero, a currency, two marks): worth remembering.</summary>
    public bool Shown;
    /// <summary>Money of three decimals whose points were read as commas here and there: before three digits both are the point.</summary>
    public bool Either;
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
    /// <summary>The label says this tax is already inside the prices («INCLUDED», «dont TVA»).</summary>
    public bool Inside;
    public long Signed => Negative ? -Units : Units;
    public decimal Value => Units / 1000m;
    public override string ToString() => (Negative ? "-" : "") + Value.ToString(CultureInfo.InvariantCulture) + " " + Role + (Borrowed ? "~" : "") + (Money ? "" : "?");
}

/// <summary>Reads numbers by the page's own habit: which mark is the decimal one, how many decimals, what parts thousands.</summary>
internal static class Money
{
    static readonly char[] Seps = PageText.Seps;

    /// <summary>
    /// The habit seen on the page. shop: how many decimals this shop's money prints, when the papers before showed it or the
    /// program knows the shop's currency; it decides only what this page leaves open.
    /// </summary>
    public static Habit Learn(List<TextRow> rows, List<Hit>[] hits, Dictionary<string, int> langs, int? shop)
    {
        var dec = new Dictionary<char, int>();
        var thousands = new Dictionary<char, int>();
        var digits = new Dictionary<int, int>();
        var open = new Dictionary<char, int>();
        var zero = new HashSet<char>();
        int currency = -1, footIntegers = 0, fils = 0, bare = 0;
        bool doubt = false, none = false, three = false; // none, three: a currency without decimals was named, and one of three
        void Add<T>(Dictionary<T, int> d, T k, int n = 1) where T : notnull => d[k] = d.TryGetValue(k, out int c) ? c + n : n;
        foreach (var row in rows)
        {
            bool foot = hits[row.Index].Any(h => h.Role is >= Role.Grand and <= Role.Change && h.Role != Role.Amount);
            // Rows whose integer would be an amount: a total, a payment, a change. Not a card's last digits, not a count.
            bool sum = hits[row.Index].Any(h => h.Role is >= Role.Grand and <= Role.Sub or Role.Paid or Role.Cash or Role.Change) && !hits[row.Index].Any(h => h.Role is Role.Qty or Role.Card or Role.Other or Role.Policy or Role.InvoiceWord or Role.Date);
            for (int i = 0; i < row.Tokens.Count; i++)
            {
                var t = row.Tokens[i];
                // «العملة  I9D»: one of its three letters was read badly.
                if (t.Text.Length == 3 && t.Kind is TokenKind.Word or TokenKind.Code && row.Tokens.Count <= 4 && row.Tokens.Any(x => x.Canon is "العمله" or "عمله" or "currency") && Lexicon.CurrencyLike(t.Text) is { } like)
                {
                    int c = Lexicon.CurrencyDecimals(like);
                    none |= c == 0; three |= c == 3; currency = c;
                }
                else if (t.Kind == TokenKind.Word)
                {
                    int c = Lexicon.CurrencyDecimals(t.Text);
                    // A currency counts beside a number or among words of money, not inside a sentence («le», «us», «da»).
                    bool near = i > 0 && t.Height * 3 > PageText.Gap(row.Tokens[i - 1], t) && row.Tokens[i - 1].Kind == TokenKind.Number
                        || i + 1 < row.Tokens.Count && row.Tokens[i + 1].Kind == TokenKind.Number || foot || row.Tokens.Count == 1
                        || row.Tokens.Count <= 3 && t.Text.Length == 3 && t.Text.All(l => l is >= 'A' and <= 'Z') && !row.Tokens.Any(x => x.Kind is TokenKind.Number or TokenKind.Code)
                        || row.Tokens.Count <= 4 && row.Tokens.Any(x => x.Canon is "العمله" or "عمله" or "currency"); // «العملة JOD»
                    // «رقم 7434993      IQD»: the currency by its three capitals at the end of a short row.
                    near |= t.Text.Length == 3 && t.Text.All(l => l is >= 'A' and <= 'Z') && (i == 0 || i == row.Tokens.Count - 1) && row.Tokens.Count <= 4 && !Lexicon.IsWordToo(t.Canon);
                    // «Call us 3600», «Le 05/03»: short names that are words too stand beside a real amount.
                    if (c >= 0 && Lexicon.IsWordToo(t.Canon)) near = i > 0 && Parted(row.Tokens[i - 1]) || i + 1 < row.Tokens.Count && Parted(row.Tokens[i + 1]);
                    if (c >= 0 && near) { none |= c == 0; three |= c == 3; if (currency < 0 || c == 3 || c == 0) currency = c; }
                }
                if (t.Kind != TokenKind.Number || t.Unit) continue;
                (none, three) = (none || t.Coins == 0, three || t.Coins == 3);
                if (t.Coins >= 0 && (currency < 0 || t.Coins != 2) && t.Text.IndexOfAny(Seps) > 0) currency = t.Coins;
                // A size inside an item's name («0.7 مم», «16 x 22») is no money: only the numbers after the last word count.
                bool inside = !foot && !t.Currency && row.Tokens.Skip(i + 1).Any(x => x.Kind == TokenKind.Word && x.Canon.Length > 1 && !Lexicon.IsCurrency(x.Text))
                    && row.Tokens.Skip(i + 1).Any(x => x.Kind == TokenKind.Number);
                if (inside || hits[row.Index].LastOrDefault(h => h.To < i) is { Role: Role.Qty, To: var q } && !row.Tokens.Skip(q + 1).Take(i - q - 1).Any(x => x.Kind == TokenKind.Number)) continue;
                string s = t.Text.Replace(" ", "").Replace("'", "");
                int last = s.LastIndexOfAny(Seps);
                if (s is "0" or "٠" && hits[row.Index].Any(h => h.Role is Role.Change or Role.Discount or Role.Tax)) bare++;
                if (last < 0) { if (sum && t.Text.Length < 8 && t.Text[0] != '0' && !row.Tokens.Any(x => x.Kind == TokenKind.Number && x.Text.IndexOfAny(Seps) > 0)) footIntegers++; continue; }
                char m = s[last];
                int d = s.Length - last - 1, first = s.IndexOfAny(Seps);
                if (first == last)
                {
                    if (d == 3 && !(s[0] == '0' && last == 1) && (last <= 3 || t.Spaced)) { Add(open, m, foot ? 4 : 2); continue; }
                    if (d > 4 || d == 0) continue;
                    // («0.543 x 26.000 = 14.118»: a weight has three decimals whatever the money is.)
                    if (d == 3 && t.Factor) continue;
                    if (d == 3) { zero.Add(m); if (s[0] == '0' && s.Any(c => c is >= '1' and <= '9')) fils++; }
                    Add(dec, m, foot ? 4 : 2);
                    if (d <= 3) Add(digits, d, foot ? 2 : 1);
                    if (d < 3 && !t.Sure) doubt = true;
                    if (t.Spaced || t.Text.IndexOf('\'') > 0) Add(dec, m, 2);
                }
                else if (s[first] != m) { Add(dec, m, 4); Add(thousands, s[first], 4); if (d <= 3) Add(digits, d, 2); }
                // («1.0.450» is 10.450 read badly: thousands stand in threes.)
                else if (d == 3 && s.Split(m).Skip(1).All(g => g.Length == 3) && first <= 3) Add(thousands, m, 4);
            }
        }
        var h = new Habit();
        // «JOD» read as «IQD» beside «0.450» and «0.275»: Iraq prints no fils.
        if (currency == 0 && fils >= 2) { currency = shop == 3 ? 3 : -1; h.Unsure = shop != 3; }
        char mark = dec.Count == 0 ? '\0' : dec.OrderByDescending(x => x.Value).ThenBy(x => x.Key).First().Key;
        // Dinars of three decimals: a lone «0,318» misread among «3.500» and «2.000» does not make thousands of them.
        if (mark != '\0' && (currency == 3 || currency < 0 && shop == 3) && thousands.Count == 0 && open.Count > 0 && open.OrderByDescending(x => x.Value).First() is var most && most.Key != mark && most.Value > dec[mark])
        {
            mark = most.Key;
            dec[mark] = (dec.TryGetValue(mark, out int had) ? had : 0) + most.Value;
            zero.Add(mark);
        }
        // A mark that parts thousands somewhere is no decimal mark, whatever a stray number says.
        if (mark != '\0' && thousands.TryGetValue(mark, out int th) && th >= dec[mark]) mark = '\0';
        // Mostly «60.000», and a lone «2.00» (a count, a rate): the stray one tells nothing about the money.
        // «0.850» and «1250.500» do tell: three decimals.
        if (mark != '\0' && !zero.Contains(mark) && open.TryGetValue(mark, out int many) && many > dec[mark]) { mark = '\0'; digits.Clear(); }
        // Iraq's dinar: «٠٫٠٠٠» and «٢٫٠٢٣» part thousands (or are a weight), as everything else with three digits.
        if (currency == 0 && mark != '\0' && open.Values.Sum() + (digits.TryGetValue(3, out int threes) ? threes : 0) > digits.Where(x => x.Key != 3).Sum(x => x.Value)) { mark = '\0'; digits.Clear(); }
        // «0.850» beside «26.000 Rp»: a weight, or money after all.
        if (mark != '\0' && open.ContainsKey(mark) && !digits.Keys.Any(d => d != 3) && currency is 0 or 2 && shop != 3) h.Unsure = true;
        // «1.00  255,000  255,000»: the decimals are the quantities', the largest number of every row has none.
        if (mark != '\0' && Largest(rows, hits) is var (with, parted) && with * 4 <= parted && parted >= 2) { mark = '\0'; digits.Clear(); }
        h.Shown = mark != '\0' || thousands.Count > 0;
        // Iraq's dinar has no decimals: «50.500 IQD» beside «21.00» in doubt is a picture read badly, never fifty and a half.
        if (currency == 0 && mark != '\0' && open.Count > 0 && doubt) h.Unsure = true;
        if (mark == '\0' && open.Count > 0)
        {
            char m = open.OrderByDescending(x => x.Value).First().Key;
            bool Speaks(string l) => langs.TryGetValue(l, out int n) && n > 0;
            bool round = rows.All(row => row.Tokens.All(t => t.Kind != TokenKind.Number || t.Unit || t.Text.LastIndexOfAny(Seps) != t.Text.Length - 4 || t.Text.Length < 5 || t.Text.EndsWith("000", StringComparison.Ordinal)));
            bool ar = Speaks("ar"), other = langs.Any(l => l.Value > 0 && l.Key != "ar" && l.Key != "en");
            // Dinars of three decimals never print «1.234.500» beside «3.500» with one mark for both: something was misread.
            if (thousands.ContainsKey(m) && currency == 3) { mark = m; h.Unsure = true; }
            else if (thousands.ContainsKey(m)) { }
            else if (currency == 3) { mark = m; h.Shown = true; }
            else if (currency is 0 or 2) h.Shown = true;
            else if (shop != null) { if (shop == 3) mark = m; }
            // No currency anywhere: the languages. Three decimals are printed in the Arab world and Tunisia, the others
            // part thousands. A page in English only may be from Amman or Jakarta: a guess, never sure.
            // Only «5.000» and «145.000», and nothing tells whose money: both read well.
            else if (m == '.' && ar) { mark = m; h.Unsure = round; h.Shown = !round; }
            // French with a point: 115.000 dinars in Tunis, 115 thousand francs in Dakar.
            else if (m == '.' && Speaks("fr")) h.Unsure = true;
            // «2,690» in English is 2690. French prints it in Tunis (three decimals), Arabic in Baghdad and in Tunis.
            else if (m == ',' && !ar && !Speaks("fr") || other && !ar && m != ',') { }
            else { h.Unsure = true; if (m != '٬') mark = m; }
            if (mark != '\0') Add(digits, 3, open[m]);
        }
        else if (mark != '\0' && open.TryGetValue(mark, out int o)) Add(digits, 3, o);
        // «3 600» in Arabic with no currency: 3600, or a dinar's column beside the fils.
        else if (mark == '\0' && currency < 0 && shop == null && langs.TryGetValue("ar", out int arabic) && arabic > 0 && !(langs.TryGetValue("fr", out int french) && french > 0) && rows.Any(row => row.Tokens.Any(t => t.Spaced))) h.Unsure = true;
        h.Mark = mark;
        // «11,000» beside «11.000K.D.»: no till prints both, a picture's reader does. No number of the page has two marks.
        h.Either = (currency == 3 || currency < 0 && shop == 3) && thousands.Count == 0 && mark is '.' or ',' && (open.ContainsKey(mark == '.' ? ',' : '.') || dec.ContainsKey(mark == '.' ? ',' : '.')) && digits.Keys.All(d => d == 3);
        if (mark != '\0' && digits.Count > 0)
        {
            h.Decimals = digits.OrderByDescending(x => x.Value).ThenByDescending(x => x.Key).First().Key;
            int all = digits.Values.Sum();
            // «7.5» among «12.25»: numbers printed as short as they get. One decimal alone is a habit of its own.
            if (digits.TryGetValue(1, out int one) && (h.Decimals == 1 || one * 5 >= all)) { h.Short = true; h.Decimals = Math.Max(2, h.Decimals); }
            else if (h.Decimals == 3 && digits.TryGetValue(2, out int two) && two * 5 >= all) h.Short = true;
        }
        // The shop's money has no decimals, and a paper that names no other currency shows some: thousands read badly.
        if (none && three && shop != 3) h.Unsure = true; // «العملة IQD» and a smudge read as «دل»
        if (h.Decimals > 0 && (h.Decimals == 3 || open.Count > 0) && (shop == 0 && currency < 0 || currency == 0 && (shop is null or 0))) h.Unsure = true;
        // «39,926» and «الباقي 0»: dinars of three decimals print «0.000». Nobody named the currency, so nobody knows.
        if (bare > 0 && mark != '\0' && h.Decimals == 3 && currency < 0 && shop == null && zero.Count == 0) h.Unsure = true;
        // A total or a payment printed as an integer beside decimals elsewhere: the zeros are dropped («253», «30.36»).
        if (h.Decimals > 0 && footIntegers > 0) h.Short = true;
        return h;
    }

    static bool Parted(Token t) => t.Kind == TokenKind.Number && t.Text.IndexOfAny(Seps) > 0;

    /// <summary>Of how many rows the largest number has one or two decimals (or three after a zero), and of how many it is parted in thousands.</summary>
    static (int with, int parted) Largest(List<TextRow> rows, List<Hit>[] hits)
    {
        int with = 0, parted = 0;
        foreach (var row in rows)
        {
            // («SmartPOS 2.14» is no money.)
            if (hits[row.Index].Any(h => h.Role is Role.Other or Role.Date or Role.Points)) continue;
            double top = 0;
            string text = "";
            if (row.Tokens.Any(t => t.Kind == TokenKind.Number && !t.Unit && !t.Factor && t.Text.Length == 5 && t.Text[0] == '0' && Seps.Contains(t.Text[1]))) return (rows.Count, 0); // «0.850» is no thousand
            foreach (var t in row.Tokens)
            {
                if (t.Kind != TokenKind.Number || t.Unit) continue;
                string s = t.Text.Replace(" ", "").Replace("'", "");
                int last = s.LastIndexOfAny(Seps), d = last < 0 ? 0 : s.Length - last - 1;
                // («5.000  13.99  69.95»: compared as decimals, a parted thousand is no smaller than its quantity either.)
                bool several = last > 0 && s.IndexOfAny(Seps) != last;
                double v = double.Parse(new string((d == 3 && several || last < 0 ? s : s.Substring(0, last)).Where(char.IsDigit).DefaultIfEmpty('0').Take(15).ToArray()), CultureInfo.InvariantCulture);
                if (v >= top) (top, text) = (v, s);
            }
            int at = text.LastIndexOfAny(Seps);
            if (at < 0) continue;
            if (text.Length - at - 1 == 3 && text[0] != '0') parted++; else with++;
        }
        return (with, parted);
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
            bool isDec = mixed || (single && (m == h.Mark || h.Either && d == 3 || d != 3 || (s[0] == '0' && last == 1)));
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
            if (!long.TryParse(f3, NumberStyles.None, CultureInfo.InvariantCulture, out f)) return null;
            if (frac.Length > 3 && frac[3] >= '5') f++;
        }
        return (w * 1000 + f, decimals);
    }

    /// <summary>
    /// «x 1 110,00  110,00»: an item's row where only the cut makes quantity x price = amount. The other rows of the page may
    /// well part their thousands with a space («NET A PAYER 1 532,42»).
    /// </summary>
    public static void SplitItems(List<TextRow> rows)
    {
        foreach (var row in rows)
        {
            if (!row.Tokens.Any(t => t.Spaced)) continue;
            var whole = Values(row.Tokens);
            var cut = Values(row.Tokens.SelectMany(t => t.Spaced ? t.Text.Split(new[] { ' ' }, 2).Select(x => new Token { Kind = TokenKind.Number, Text = x }) : new[] { t }));
            if (Multiplies(cut) && !Multiplies(whole)) SplitSpaced(new List<TextRow> { row });
        }
    }

    static List<double> Values(IEnumerable<Token> tokens) =>
        tokens.Where(t => t.Kind == TokenKind.Number && !t.Unit).Select(t => t.Text.Replace(" ", "").Replace("'", "")).Select(t =>
        {
            int last = t.LastIndexOfAny(Seps);
            string d = last < 0 ? t : new string(t.Substring(0, last).Where(char.IsDigit).ToArray()) + "." + t.Substring(last + 1);
            return double.TryParse(d, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double v) ? v : 0;
        }).Where(v => v > 0).ToList();

    static bool Multiplies(List<double> v)
    {
        for (int c = 0; c < v.Count; c++)
            for (int a = 0; a < v.Count; a++)
                for (int b = a + 1; b < v.Count; b++)
                    if (a != c && b != c && Math.Abs(v[a] * v[b] - v[c]) < 0.006) return true;
        return false;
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
                var a = new Token { Kind = TokenKind.Number, Text = t.Text.Substring(0, cut), Row = t.Row, PageRow = t.PageRow, X = t.X, Right = t.X + cut * step, Height = t.Height, Bold = t.Bold, Sure = t.Sure, Hash = t.Hash };
                var b = new Token
                {
                    Kind = TokenKind.Number, Text = t.Text.Substring(cut + 1), Row = t.Row, PageRow = t.PageRow, X = t.X + (cut + 1) * step, Right = t.Right, Height = t.Height, Bold = t.Bold, Sure = t.Sure,
                    Currency = t.Currency, Unit = t.Unit, Negative = t.Negative, Factor = t.Factor, Spaced = t.Text.IndexOf(' ', cut + 1) > 0,
                };
                row.Tokens[i] = a;
                row.Tokens.Insert(i + 1, b);
            }
    }

    /// <summary>The first row with an amount that nothing else looks like: decimals, parted thousands, a currency, or a quantity x price.</summary>
    static int FirstSure(List<TextRow> rows, Habit h)
    {
        foreach (var row in rows)
        {
            var n = row.Tokens.Where(t => t.Kind == TokenKind.Number && !t.Unit && !t.Hash).ToList();
            if (n.Any(t => t.Currency || Parse(t.Text, h) is { } p && (h.Decimals > 0 ? p.decimals > 0 && p.decimals <= h.Decimals : t.Text.IndexOfAny(Seps) > 0))) return row.Index;
            if (n.Count < 3) continue;
            var v = n.Select(t => Parse(t.Text, h)?.units ?? 0).Where(u => u > 1000).ToList();
            foreach (long c in v) foreach (long a in v) foreach (long b in v) if (a < c && b < c && Math.Abs((double)a * b / 1000 - c) < 5) return row.Index;
        }
        return 0;
    }

    /// <summary>Every number of the page that may be money.</summary>
    public static List<Amount> Read(List<TextRow> rows, List<Hit>[] hits, Habit h)
    {
        var r = new List<Amount>();
        // Above the first sure amount and the paper's own data (date, number, cashier) stands the shop's head.
        int sure = FirstSure(rows, h), head = 0;
        for (int i = 0; i < sure; i++) if (hits[i].Any(x => x.Role is Role.Date or Role.InvoiceNo or Role.ReceiptNo or Role.InvoiceWord or Role.Order or Role.Other or Role.Item)) head = i + 1;
        sure = Math.Min(sure, head);
        // «7,000» and «12,500» on the page: a bare 824840 is another number.
        var ends = rows.Select(row => row.Tokens.LastOrDefault(t => t.Kind == TokenKind.Number && !t.Unit)).Where(t => t is { Text.Length: > 3 }).ToList();
        bool parted = h.Decimals == 0 && ends.Count(t => t!.Text.IndexOfAny(Seps) > 0) is var with && with >= 2 && with * 2 > ends.Count;
        foreach (var row in rows)
        {
            bool dated = row.Tokens.Any(t => t.Kind is TokenKind.Date or TokenKind.Time);
            int lastNumber = row.Tokens.FindLastIndex(t => t.Kind == TokenKind.Number && !t.Unit);
            for (int i = 0; i < row.Tokens.Count; i++)
            {
                var t = row.Tokens[i];
                if (t.Kind != TokenKind.Number || t.Hash) continue;
                if (Parse(t.Text, h) is not { } p) continue;
                bool money, separated = t.Text.IndexOfAny(Seps) > 0 || t.Spaced;
                if (p.decimals > 0) money = h.Decimals > 0 && (p.decimals == h.Decimals || (h.Short && p.decimals < h.Decimals) || (p.decimals == 2 && t.Currency));
                else
                {
                    // An integer is money with a currency or parted thousands; on a page that prints integer amounts also as
                    // the last number of a row, unless its label says it is another number (an invoice, a table, a count).
                    // («TOTAL  2  500»: the first one is a count.)
                    bool named = Labelled(hits[row.Index], i) && !(i + 1 < row.Tokens.Count && row.Tokens[i + 1].Kind == TokenKind.Number && t.Text.Length <= 3);
                    money = separated && (h.Decimals == 0 || h.Short || named) || t.Currency && t.Text.Length <= 9 && !NumberLabel(hits[row.Index], i);
                    // Above the first sure amount stands the shop's head, with its street numbers.
                    if (!money && (h.Decimals == 0 || h.Short) && row.Index >= sure && !dated && !(parted && t.Text.Length > 3 && !named))
                        money = t.Text.Length <= (h.Decimals == 0 ? 9 : 7) && (i == lastNumber || named) && !NumberLabel(hits[row.Index], i) && !(t.Text.Length == 4 && hits[row.Index].LastOrDefault(x => x.To < i).Role == Role.Card && h.Decimals > 0);
                }
                if (t.Unit || t.Text.Length > 1 && t.Text[0] == '0' && char.IsDigit(t.Text[1])) money = false;
                r.Add(new Amount { Token = t, Row = row.Index, At = i, Units = p.units, Decimals = p.decimals, Negative = t.Negative && p.units != 0, Money = money });
            }
        }
        return r;
    }

    static bool Labelled(List<Hit> hits, int at) => hits.Any(h => h.To < at && h.Role is >= Role.Grand and <= Role.Change);

    /// <summary>The label right before the number names a paper, a person, a place or a date.</summary>
    static bool NumberLabel(List<Hit> hits, int at)
    {
        var last = hits.LastOrDefault(h => h.To < at);
        return last.Role is Role.InvoiceNo or Role.ReceiptNo or Role.SerialNo or Role.No or Role.Other or Role.Date or Role.PrintTime or Role.InvoiceWord or Role.Points or Role.Qty;
    }
}
