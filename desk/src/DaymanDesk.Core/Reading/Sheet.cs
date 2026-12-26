using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>One paper ready to be reasoned about: its rows, the phrases found on them, and its amounts with what their labels say.</summary>
internal sealed class Sheet
{
    public ReceiptPage Page = null!;
    public bool Exact => Page.Exact;
    /// <summary>Exact, or a picture whose amounts were all read without doubt: a small rule may then look at one of them.</summary>
    public bool Clean => Exact || Amounts.Where(a => a.Money).All(a => a.Token.Sure);
    public List<TextRow> Rows = null!;
    public List<Hit>[] Hits = null!;
    public Dictionary<string, int> Langs = null!;
    public Habit Habit = null!;
    public List<Amount> Amounts = null!;
    /// <summary>The money of each row, in reading order.</summary>
    public List<Amount>[] ByRow = null!;
    /// <summary>All the numbers of each row, money or not.</summary>
    public List<Amount>[] Numbers = null!;
    /// <summary>The percentages printed on the paper (0.16 for «16%»).</summary>
    public List<double> Rates = new();
    /// <summary>The first and last row of the items, and the first row after them (-1 when there is none).</summary>
    public int FirstItem = -1, ItemsEnd = -1, Foot = -1;
    /// <summary>Rows where quantity x price = amount, or that repeat their one price as the amount.</summary>
    public int Lines;
    /// <summary>The smallest step of the page's money, in thousandths (10 for amounts like 80.91).</summary>
    public long Step = 1;

    /// <summary>
    /// The page read by its habit. Two readings when «2 500,00» may be one number or two: the arithmetic chooses.
    /// </summary>
    /// <param name="cells">How the shop prints its money over two columns (ReaderMemory.Cells), 0 when it does not.</param>
    public static List<Sheet> Read(ReceiptPage page, int? shopDecimals, int cells = 0)
    {
        var rows = PageText.Read(page);
        Func<string, string>? repair = null;
        int words = Words(rows, page.Exact);
        if (words < 4)
            foreach (var fix in TextRepair.For(page))
            {
                var fixedRows = PageText.Read(page, fix);
                int n = Words(fixedRows, page.Exact);
                if (n <= words + 1) continue;
                (rows, words, repair) = (fixedRows, n, fix);
            }
        Once(rows);
        if (Coins.Join(rows, cells) is var digits && digits > 0) return new List<Sheet> { Make(page, rows, digits) };
        Money.SplitItems(rows);
        var r = new List<Sheet> { Make(page, rows, shopDecimals) };
        if (rows.Any(x => x.Tokens.Any(t => t.Spaced)))
        {
            var split = PageText.Read(page, repair);
            Once(split);
            Money.SplitSpaced(split);
            r.Add(Make(page, split, shopDecimals));
        }
        return r;
    }

    /// <summary>The customer's copy and the shop's in one job: the second one is left out.</summary>
    static void Once(List<TextRow> rows)
    {
        int n = rows.Count;
        for (int k = Math.Max(4, n / 2 - 2); k <= n / 2 + 2 && k < n; k++)
        {
            int all = Math.Min(k, n - k);
            if (Enumerable.Range(0, all).Count(i => rows[i].Text == rows[k + i].Text) * 10 < all * 9) continue;
            rows.RemoveRange(k, n - k);
            return;
        }
    }

    /// <summary>How many phrases of the lexicon the rows show (words of 3 letters or more).</summary>
    static int Words(List<TextRow> rows, bool exact)
    {
        int n = 0;
        var hits = Lexicon.Find(rows, !exact, out _);
        for (int r = 0; r < hits.Length; r++) n += hits[r].Count(h => rows[r].Tokens.Skip(h.From).Take(h.To - h.From + 1).Sum(t => t.Canon.Length) >= 3);
        return n;
    }

    static Sheet Make(ReceiptPage page, List<TextRow> rows, int? shopDecimals)
    {
        var s = new Sheet { Page = page, Rows = rows };
        s.Hits = Lexicon.Find(rows, !page.Exact, out s.Langs);
        s.Habit = Money.Learn(rows, s.Hits, s.Langs, shopDecimals);
        s.Amounts = Money.Read(rows, s.Hits, s.Habit);
        s.ByRow = new List<Amount>[rows.Count];
        s.Numbers = new List<Amount>[rows.Count];
        for (int i = 0; i < rows.Count; i++) (s.ByRow[i], s.Numbers[i]) = (new List<Amount>(), new List<Amount>());
        foreach (var a in s.Amounts) { s.Numbers[a.Row].Add(a); if (a.Money) s.ByRow[a.Row].Add(a); }
        foreach (var row in rows)
            foreach (var t in row.Tokens)
                if (t.Kind == TokenKind.Percent && Percent(t.Text) is { } p && !s.Rates.Contains(p)) s.Rates.Add(p);
        s.Label();
        s.FindFoot();
        long g = 0;
        foreach (var a in s.Amounts) if (a.Money && a.Units != 0) g = Gcd(g, a.Units);
        s.Step = g == 0 ? 1 : g;
        return s;
    }

    /// <summary>«16», «8,1» as a rate, or null when it is no tax or discount rate.</summary>
    public static double? Percent(string text) =>
        double.TryParse(text.Replace(',', '.').Replace(" ", ""), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double p) && p > 0 && p < 60 ? p / 100 : null;

    public static long Gcd(long a, long b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a < 0 ? -a : a;
    }

    void FindFoot()
    {
        for (int r = 0; r < Rows.Count; r++)
        {
            foreach (var a in ByRow[r])
            {
                if (a.Units == 0) continue;
                if (Sum(a.Role) && FirstItem >= 0) { Foot = r; break; }
                if (a.Role == Role.None && FirstItem < 0) FirstItem = r;
            }
            if (Foot >= 0) break;
        }
        if (Foot < 0)
        {
            // No total word: the first payment, tax or discount row after which nothing without a label follows.
            for (int r = Rows.Count - 1; r >= 0; r--)
            {
                if (ByRow[r].Count == 0) continue;
                if (ByRow[r][0].Role == Role.None) break;
                Foot = r;
            }
        }
        int last = Foot < 0 ? Rows.Count : Foot;
        for (int r = 0; r < last; r++) if (ByRow[r].Any(a => a.Role == Role.None && a.Units != 0)) ItemsEnd = r;
        for (int r = 0; r < last; r++) if (Product(Numbers[r])) Lines++;
    }

    /// <summary>One of the row's amounts is the product of two other numbers of it.</summary>
    static bool Product(List<Amount> row)
    {
        if (row.Count is < 3 or > 8) return false;
        for (int i = row.Count - 1; i >= 0; i--)
            if (row[i].Money && row[i].Units > 0 && row.Any(q => q != row[i] && q.Units > 0 && row.Any(p => p != q && p != row[i] && p.Units > 0 && p.Money && Math.Abs((double)q.Units * p.Units / 1000 - row[i].Units) <= 5))) return true;
        return false;
    }

    /// <summary>
    /// The amount of a row that is exactly the product of two other numbers of it, none of them 1 («1.250  9.500  11.875», in
    /// any order): what the row costs. Its factors are a weight, a count and a price, whatever else they look like.
    /// </summary>
    public Amount? Costs(int r)
    {
        if (Numbers[r].Count < 3) return null;
        var row = Numbers[r].Where(a => a.Units > 0).ToList();
        if (row.Count is < 3 or > 8) return null;
        for (int i = row.Count - 1; i >= 0; i--)
            if (row[i].Money && row.Any(a => a != row[i] && row.Any(b => b.At > a.At && b != row[i] && Multiplies(a, b, row[i])))) return row[i];
        return null;
    }

    /// <summary>a x b = c to the coin (a scale may round to 5 or 10 of the smallest unit), none of them 1.</summary>
    public static bool Multiplies(Amount a, Amount b, Amount c)
    {
        if (a.Units == 1000 || b.Units == 1000 || a.Units == 0 || b.Units == 0) return false;
        long unit = c.Decimals switch { 0 => 1000, 1 => 100, 2 => 10, _ => c.Units % 10 == 0 ? 10 : c.Units % 5 == 0 ? 5 : 1 };
        return c.Units >= 100 * (c.Decimals >= 3 ? 1 : unit) && Math.Abs((double)a.Units * b.Units / 1000 - c.Units) <= unit * 0.5001;
    }

    void Label()
    {
        foreach (var a in Amounts)
        {
            var (role, borrowed) = RoleOf(a);
            a.Role = role;
            a.Borrowed = borrowed;
        }
        Products();
        // «ROUNDING 45.35»: no difference is that large, it is the total after rounding. A tiny amount without a label
        // between two totals is the difference.
        long top = Amounts.Where(a => a.Money && Sum(a.Role)).Select(a => a.Units).DefaultIfEmpty(0).Max();
        int first = Amounts.Where(a => a.Money && Sum(a.Role)).Select(a => a.Row).DefaultIfEmpty(int.MaxValue).Min();
        foreach (var a in Amounts)
        {
            if (a.Role == Role.Round && a.Units > RoundLimit(top)) a.Role = a.Units * 2 >= top ? Role.Grand : Role.None;
            else if (a.Role == Role.None && a.Money && a.Row > first && ByRow[a.Row].Count == 1 && a.Units > 0 && a.Units < Grid && !Rows[a.Row].HasWords
                && ByRow.Skip(a.Row + 1).FirstOrDefault(b => b.Count > 0) is { } next && (Sum(next[0].Role) || next[0].Role is Role.Paid or Role.Cash or Role.Card)) a.Role = Role.Round;
        }
    }

    /// <summary>
    /// Above the first total, a row where quantity x price = amount is an item whatever its name says («Delivery 1 45.00 45.00»,
    /// «رسوم تغليف 2 18.00 36.00»): its label is dropped.
    /// </summary>
    void Products()
    {
        for (int r = 0; r < Rows.Count; r++)
        {
            var row = Numbers[r];
            if (row.Any(a => a.Money && a.Units > 0 && Sum(a.Role)) && r > 0 && ByRow.Take(r).Any(b => b.Count > 0)) break;
            if (row.All(a => a.Role == Role.None) || !Product(row)) continue;
            foreach (var a in row) if (a.Role != Role.Discount || !a.Negative) a.Role = Role.None;
        }
    }

    /// <summary>The largest difference a rounding may make: under one unit of money, and small beside the total.</summary>
    public long RoundLimit(long total) => Habit.Decimals > 0 ? 999 : Math.Min(999_000, total / 10);

    /// <summary>The step cash is usually rounded to: 0.05 and up.</summary>
    public long Grid => Habit.Decimals == 2 ? 50 : Habit.Decimals == 3 ? 5 : 100_000;

    /// <summary>
    /// The label of an amount: the words between the number before it and itself; in a row whose words all stand after its
    /// only amount («15.00  الإجمالي»), those; else the words of the row above it (a value under its label).
    /// </summary>
    (Role, bool) RoleOf(Amount a)
    {
        var row = Rows[a.Row];
        var hits = Hits[a.Row];
        int k = a.At;
        bool count = false, shared = false;
        var mine = new List<Hit>();
        int end = k;
        for (int i = k - 1; i >= 0; i--)
        {
            var t = row.Tokens[i];
            if (t.Kind != TokenKind.Number || t.Remark && !a.Token.Remark) continue;
            var between = hits.Where(h => h.From > i && h.To < end).ToList();
            if (between.Count > 0) { mine.InsertRange(0, between); break; }
            // Only words without meaning in between, or nothing: the label may stand before that number («TOTAL 3 45.00»).
            if (row.Tokens.Skip(i + 1).Take(k - i - 1).Any(x => x.Kind == TokenKind.Word && !Lexicon.IsCurrency(x.Text) && x.Canon != "x")) return (Role.None, false);
            if (ByRow[a.Row].Any(x => x.At == i)) shared = true; else count = true;
            end = i;
        }
        if (mine.Count == 0) mine.AddRange(hits.Where(h => h.To < end && !row.Tokens.Take(end).Skip(h.To + 1).Any(t => t.Kind == TokenKind.Number && !(t.Remark && !a.Token.Remark))));
        // «Total charges (VAT 5% included 7.00)  147.00»: the number in the brackets has its label there.
        if (a.Token.Remark && mine.Any(h => row.Tokens[h.From].Remark)) mine.RemoveAll(h => !row.Tokens[h.From].Remark);
        if (mine.Count > 0)
        {
            // «ITEMS 3  45.00», «TOTAL QTY 1  80.91»: the count, then what the items come to.
            if (count && mine.Count == 1 && mine[0].Role == Role.Qty && mine[0].From == 0 && row.Tokens.Skip(mine[0].To + 1).All(t => t.Kind != TokenKind.Word || Lexicon.IsCurrency(t.Text))) return (Role.Sub, true);
            return (Resolve(mine, a, count), shared);
        }
        bool wordsBefore = row.Tokens.Take(k).Any(t => t.Kind == TokenKind.Word && !Lexicon.IsCurrency(t.Text));
        // «يلامجالا 26,400 DT Total TTC»: before it the same label in letters that cannot be read.
        if (wordsBefore && ByRow[a.Row].Count == 1 && row.Tokens.Take(k).All(t => t.Kind != TokenKind.Word || Lexicon.IsCurrency(t.Text) || t.Text[0] >= 0x590)
            && hits.Any(h => h.From > k) && hits.Where(h => h.From > k).All(h => row.Tokens[h.From].Text[0] < 0x250)) wordsBefore = false;
        if (!wordsBefore && ByRow[a.Row].Count > 0 && ByRow[a.Row][0] == a)
        {
            int next = row.Tokens.FindIndex(k + 1, t => t.Kind == TokenKind.Number);
            var after = hits.Where(h => h.From > k && (next < 0 || h.To < next)).ToList();
            if (after.Count > 0) return (Resolve(after, a, false), false);
        }
        if (row.Tokens.Any(t => t.Kind == TokenKind.Word && !Lexicon.IsCurrency(t.Text)) || a.Row == 0) return (Role.None, false);
        var above = Above(a);
        // A label alone on the row above its amount is the amount's own; a column's header is borrowed.
        return (above, !(ByRow[a.Row].Count == 1 && Hits[a.Row - 1].Select(h => h.Role).Distinct().Count() == 1));
    }

    /// <summary>A row of numbers only: its label is above it, alone or in the same column (never an item table's header).</summary>
    Role Above(Amount a)
    {
        int up = a.Row - 1;
        var above = Rows[up];
        if (Hits[up].Count == 0 || ByRow[up].Count > 0 || above.Top + 3.2 * above.Height < Rows[a.Row].Top) return Role.None;
        if (above.Tokens.Any(t => t.Kind == TokenKind.Number)) return Role.None;
        if (ByRow[a.Row].Count == 1 && Numbers[a.Row].Count == 1)
        {
            var hits = Hits[up];
            return hits.Any(h => h.Role is Role.Qty or Role.Item) ? Role.None : Resolve(hits, a, false);
        }
        if (Hits[up].Any(h => h.Role is Role.Qty or Role.Item)) return Role.None;
        // As many labels as numbers: one for each, in their order. Else the phrase over the amount, the nearest by its middle.
        if (Hits[up].Count == Numbers[a.Row].Count && Hits[up].Count >= 2 && above.Rtl == Rows[a.Row].Rtl) return Resolve(new List<Hit> { Hits[up][Numbers[a.Row].IndexOf(a)] }, a, false);
        Hit? best = null;
        double dist = double.MaxValue;
        foreach (var h in Hits[up])
        {
            var x1 = above.Tokens.Skip(h.From).Take(h.To - h.From + 1);
            double l = x1.Min(t => t.X), r = x1.Max(t => t.Right);
            double d = Math.Abs((l + r) / 2 - a.Token.Center);
            if (r + a.Token.Height * 2 < a.Token.X || l > a.Token.Right + a.Token.Height * 2 || d >= dist) continue;
            best = h;
            dist = d;
        }
        return best is { } b ? Resolve(new List<Hit> { b }, a, false) : Role.None;
    }

    static bool Sum(Role r) => r is Role.Grand or Role.Total or Role.Net or Role.Amount or Role.Sub;

    /// <summary>What several phrases say together: «TOTAL (EXCLUDING GST)» is a subtotal, «GST INCLUDED IN TOTAL» the tax.</summary>
    Role Resolve(List<Hit> hits, Amount a, bool count)
    {
        int At(Func<Role, bool> f) => hits.FindIndex(h => f(h.Role));
        bool Has(Role r) => hits.Any(h => h.Role == r);
        if (Has(Role.Tip)) return Role.Tip;
        if (Has(Role.Debt)) return Role.Debt;
        if (Has(Role.Balance) && !hits.Any(h => Sum(h.Role) || h.Role is Role.Paid or Role.Cash or Role.Card or Role.Change)) return Role.Balance;
        int sum = At(Sum), incl = At(r => r == Role.Incl), excl = At(r => r == Role.Excl), tax = At(r => r == Role.Tax);
        int disc = At(r => r == Role.Discount), serv = At(r => r == Role.Service), round = At(r => r == Role.Round);
        int pay = At(r => r is Role.Paid or Role.Cash or Role.Card);
        if (Has(Role.Change)) return Role.Change;
        // «TOTAL (3 ITEMS) 45.00», «TOTAL QTY 1 80.91»: the count is the integer, the amount is another thing.
        if (Has(Role.Qty) && sum < 0 && tax < 0 && disc < 0) return count || a.Decimals > 0 || a.Token.Currency || a.Token.Text.Length > 4 ? Role.None : Role.Qty;
        if (Has(Role.Points)) return Role.Points;
        if (tax >= 0)
        {
            if (sum < 0)
            {
                if (excl >= 0 && excl < tax) return Role.Sub;
                // «TOTAL GST INCL 38.37» may be the tax or the total with it: a vague word, the arithmetic tells.
                if (incl > tax && hits[tax].To > hits[tax].From) return Role.Amount;
                a.Inside = incl >= 0;
                return Role.Tax;
            }
            if (sum > tax) { a.Inside = incl >= 0; return Role.Tax; }              // «GST @6% INCLUDED IN TOTAL», «VAT TOTAL»
            // («AMOUNT BEFORE TAX», «TOTAL EXCL GST»: one phrase of the lexicon and the tax's name.)
            if (excl > sum || hits[sum].Role == Role.Sub) return Role.Sub;
            if (incl > sum) return Role.Grand;
            // An unknown word between them («TOTAL INCLUSLVE OF GST»): vague too.
            return hits[tax].From > hits[sum].To + 1 && Rows[a.Row].Tokens.Skip(hits[sum].To + 1).Take(hits[tax].From - hits[sum].To - 1).Any(t => t.Kind == TokenKind.Word) ? Role.Amount : Role.Tax;
        }
        if (disc >= 0)
        {
            if (sum < 0 || sum > disc) return Role.Discount;
            if (excl > sum) return Role.Sub;
            if (incl > sum) return Role.Grand;
            return hits[sum].Role == Role.Sub ? Role.Sub : Role.Discount;
        }
        if (serv >= 0 && (sum < 0 || !(incl > sum))) return excl > sum && sum >= 0 ? Role.Sub : Role.Service;
        if (round >= 0 && (sum < 0 || !(incl > sum))) return excl > sum && sum >= 0 ? Role.Sub : Role.Round;
        if (pay >= 0) return hits[pay].Role;
        if (sum < 0) return Role.None;
        if (hits.Any(h => h.Role == Role.Sub) || excl > sum) return Role.Sub;
        if (incl >= 0 || Has(Role.Grand)) return Role.Grand;
        return Has(Role.Total) ? Role.Total : hits[sum].Role;
    }
}
