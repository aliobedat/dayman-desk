namespace DaymanDesk.Core;

/// <summary>Where a proof comes from. Proofs of different groups are independent of each other.</summary>
internal enum ProofKind { Items, Foot, Pay, Repeat, Code }

/// <summary>An equation of the paper that makes one value the payable total. Strength: how unlikely by chance (log10).</summary>
internal sealed class Proof
{
    public Proof(ProofKind kind, long value, double strength, string why, bool plain = false) { Kind = kind; Value = value; Strength = strength; Why = why; Plain = plain; }
    public ProofKind Kind { get; }
    public long Value { get; }
    public double Strength { get; }
    public string Why { get; }
    /// <summary>The first thing to try, with nothing left out: all the items, the one payment less the one change. Real even when
    /// round amounts make a coincidence possible.</summary>
    public bool Plain { get; }
    public override string ToString() => $"{Kind} {Value / 1000m} {Strength:0.0} {Why}";
}

/// <summary>
/// The equations between the amounts of one paper: the items add up, a subtotal with its tax, service, discount and
/// rounding gives a total, a net and a tax give a gross, paid minus change gives the total. An equation is worth the
/// chance it would hold by accident: how fine the amounts are, against how many combinations were tried.
/// </summary>
internal sealed class Arithmetic
{
    readonly Sheet _s;
    public readonly List<Proof> Proofs = new();
    /// <summary>A value that is only a step to a later one (subtotal to total, total to rounded total), and how sure that is.</summary>
    public readonly Dictionary<long, (long to, double strength, bool plain)> Steps = new();
    /// <summary>A value that a printed tax rate shows to be before tax, while its gross is printed nowhere.</summary>
    public readonly HashSet<long> Bare = new();
    /// <summary>The charges that went into a value: (value, charge).</summary>
    public readonly HashSet<(long, long)> Used = new();
    /// <summary>The last row of the items and the first row after them (-1 when the page has no labelled foot).</summary>
    public int ItemsEnd = -1, Foot = -1;
    /// <summary>
    /// A total whose rounding is printed but not its result: (total, payable), proved by paid less change («TOTAL 12.37,
    /// ROUNDING -0.02, CASH 50.00, CHANGE 37.65»: 12.35).
    /// </summary>
    public (long total, long payable)? Unprinted;
    /// <summary>The value -> its amounts, for everything that may be the payable total.</summary>
    readonly Dictionary<long, List<Amount>> _targets = new();

    // The tax rates of the world's receipts, tried only when the paper prints no percentage.
    static readonly double[] Known = { 0.05, 0.06, 0.07, 0.08, 0.09, 0.10, 0.11, 0.12, 0.13, 0.14, 0.15, 0.16, 0.17, 0.18, 0.19, 0.20, 0.21, 0.22, 0.23, 0.24, 0.25, 0.27, 0.04, 0.03, 0.02, 0.01, 0.055, 0.075, 0.081, 0.025, 0.026 };

    public Arithmetic(Sheet s)
    {
        _s = s;
        ItemsEnd = s.ItemsEnd;
        Foot = s.Foot;
        foreach (var a in s.Amounts)
            if (a.Money && a.Units > 0 && !a.Negative && Payable(a.Role))
            {
                if (!_targets.TryGetValue(a.Units, out var l)) _targets[a.Units] = l = new();
                l.Add(a);
            }
        Tables();
        Weighed();
        Items();
        if (Turned()) Items();
        RunningSums();
        Rounded();
        PrintedChains();
        TaxPairs();
        TaxInside();
        Payments();
        TakenOff();
        Repeats();
        PaidLast();
    }

    static bool Payable(Role r) => r is not (Role.Tax or Role.Discount or Role.Service or Role.Round or Role.Change or Role.Qty or Role.Points or Role.Tip or Role.Debt);
    static bool SumRole(Role r) => r is Role.Grand or Role.Total or Role.Net or Role.Sub or Role.Amount;
    static bool ModRole(Role r) => r is Role.Tax or Role.Discount or Role.Service or Role.Round;
    static bool PayRole(Role r) => r is Role.Paid or Role.Cash or Role.Card;
    /// <summary>A payment («DEPOSIT -3.00» was paid before: it is taken off).</summary>
    static bool Pays(Amount a) => a.Money && a.Units > 0 && PayRole(a.Role) && !(a.Negative && a.Role == Role.Paid);

    void Add(ProofKind kind, long value, double strength, string why, bool plain = false)
    {
        if (strength > 0.05) Proofs.Add(new Proof(kind, value, strength, why, plain));
    }

    void Step(long from, long to, double strength, bool plain = false)
    {
        if (from == to || strength < (plain ? 0.2 : 0.5)) return;
        if (!Steps.TryGetValue(from, out var old) || old.strength < strength) Steps[from] = (to, strength, plain);
    }

    /// <summary>
    /// log10 of how unlikely it is that sums of multiples of g hit v by chance, over so many tries. A few amounts may share a
    /// larger step than prices have («20.000 + 20.000»): the step counts at most as a usual price step.
    /// </summary>
    double Luck(long v, long g, double tries)
    {
        long usual = _s.Habit.Decimals switch { 2 => 1000, 3 => 250, _ => v >= 10_000_000 ? 500_000 : 50_000 };
        return Math.Log10(Math.Max(1.0, (double)v / Math.Max(1, Math.Min(g, usual)))) - Math.Log10(Math.Max(1, tries));
    }

    // ---- One thing by weight ----

    /// <summary>
    /// The paper of a scale, or of one thing sold: its only money is weight x price = amount, on one row or under each other, in
    /// any order. That amount, 0 when the paper is none.
    /// </summary>
    public long Product;

    void Weighed()
    {
        var money = _s.Amounts.Where(a => a.Money && a.Units > 0).ToList();
        if (money.Count is 0 or > 12 || money.Any(a => a.Negative || PayRole(a.Role) || a.Role == Role.Change)) return;
        var values = new HashSet<long>(money.Select(a => a.Units));
        if (values.Count > 3) return;
        // «2.75 USD x 89,500 = 246,125 LBP»: the same money in another currency.
        var coins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in _s.Rows.SelectMany(r => r.Tokens).Where(t => t.Kind == TokenKind.Word))
        {
            if (t.Canon is "rate" or "exchange" or "صرف" or "سعرالصرف" or "taux" or "cambio" or "kurs" or "kur" or "tasso" or "курс") return;
            if (Lexicon.IsCurrency(t.Text)) coins.Add(t.Canon);
        }
        if (coins.Count > 1) return;
        var found = new HashSet<long>();
        foreach (var c in money)
            foreach (var a in _s.Amounts)
                foreach (var b in _s.Amounts)
                {
                    if (a == b || a == c || b == c || a.Units < b.Units || a.Token.Hash || b.Token.Hash || !Sheet.Multiplies(a, b, c)) continue;
                    // On one row, or one number a row close to each other.
                    bool row = a.Row == c.Row && b.Row == c.Row;
                    if (!row && (!Alone(a) || !Alone(b) || !Alone(c) || Math.Max(a.Row, Math.Max(b.Row, c.Row)) - Math.Min(a.Row, Math.Min(b.Row, c.Row)) != 2)) continue;
                    // No other row holds money but the total's own.
                    if (money.All(m => m.Units == c.Units || m.Row == c.Row || !row && (m == a || m == b)) && !money.Any(m => m.Units != c.Units && m.Role is Role.Grand or Role.Total && !m.Borrowed)) found.Add(c.Units);
                }
        if (found.Count == 1) Product = found.First();
        bool Alone(Amount a) => _s.Rows[a.Row].Tokens.Count(t => t.Kind is not (TokenKind.Word or TokenKind.Mark)) == 1;
    }

    // ---- Items ----

    /// <summary>One way to pick each row's line amount.</summary>
    IEnumerable<List<Amount>> Columns(int to)
    {
        List<List<Amount>> rows = new(), factors = new();
        for (int r = 0; r < to; r++)
        {
            if (_tips.Contains(r)) continue;
            var l = _s.ByRow[r].Where(a => a.Units != 0 && a.Role is not (Role.Change or Role.Points or Role.Balance or Role.Debt or Role.Tip or Role.Qty)).ToList();
            var line = l.Where(a => !a.Token.Factor).ToList();
            if (line.Count > 0) rows.Add(line); else if (l.Count > 0) { rows.Add(l); factors.Add(l); }
        }
        // «2 x 14,99» alone on a row is part of the item above or below, not a line of its own.
        if (factors.Count > 0 && factors.Count < rows.Count) rows.RemoveAll(factors.Contains);
        if (rows.Count == 0) yield break;
        yield return rows.Select(l => l[l.Count - 1]).ToList();
        if (Implied(rows) is { } implied) yield return implied;
        if (rows.All(l => l.Count == 1)) yield break;
        yield return rows.Select(l => l.OrderByDescending(a => a.Units).First()).ToList();
        yield return rows.Select(l => l[0]).ToList();
        // The printed columns, by their right edge and by their left one.
        var all = rows.SelectMany(l => l).ToList();
        foreach (var right in new[] { true, false })
        {
            double Edge(Amount a) => right ? a.Token.Right : a.Token.X;
            var sorted = all.OrderBy(Edge).ToList();
            var groups = new List<List<Amount>>();
            foreach (var a in sorted)
            {
                var g = groups.Count > 0 ? groups[groups.Count - 1] : null;
                if (g != null && Edge(a) - Edge(g[g.Count - 1]) <= 0.6 * a.Token.Height) g.Add(a); else groups.Add(new List<Amount> { a });
            }
            foreach (var g in groups.Where(g => g.Count >= 2).OrderByDescending(g => g.Count).Take(3))
                yield return g.GroupBy(a => a.Row).Select(x => x.First()).OrderBy(a => a.Row).ToList();
        }
    }

    /// <summary>Rows that print a quantity and a price but no amount («Socks 3 PCS 140.00»): the amounts they come to. Null when none does.</summary>
    List<Amount>? Implied(List<List<Amount>> rows)
    {
        bool any = false;
        var r = new List<Amount>();
        foreach (var l in rows)
        {
            var price = l[l.Count - 1];
            var q = l.Count > 1 || price.Role != Role.None ? null : _s.Numbers[price.Row].LastOrDefault(a => a.At < price.At && !a.Money && a.Units > 0 && !a.Token.Unit && !a.Token.Hash);
            long units = q == null ? 0 : (long)Math.Round((double)q.Units * price.Units / 1000);
            if (q == null || q.Units == 1000 || q.Units > 1_000_000 || units <= 0) { r.Add(price); continue; }
            any = true;
            r.Add(new Amount { Token = price.Token, Row = price.Row, At = price.At, Units = units, Negative = price.Negative, Decimals = price.Decimals, Money = true });
        }
        return any ? r : null;
    }

    sealed class Base { public long V, G; public double Tries; public int N; }

    /// <summary>
    /// The sums of the rows above the foot: all of them first, then with the top rows (a header's number) or the last ones
    /// (a count row's repeated amount) left out, each a further try. Then each sum alone, or with the foot's charges.
    /// </summary>
    void Items()
    {
        if (Foot <= 0) return;
        var mods = Mods(ItemsEnd + 1);
        var bases = new Dictionary<long, Base>();
        int variant = 0;
        foreach (var col in Columns(Foot))
        {
            variant++;
            foreach (bool plain in new[] { false, true })
            {
                // plain: without the discount, tax and service lines between the items (they may be only information).
                var c = plain ? col.Where(a => !ModRole(a.Role)).ToList() : col.Where(a => !ModRole(a.Role) || a.Row < ItemsEnd).ToList();
                if (plain && c.Count == col.Count) continue;
                for (int cut = 0; cut <= 2 && cut < c.Count; cut++)
                {
                    long sum = 0, g = 0;
                    for (int i = c.Count - 1 - cut; i >= 0; i--)
                    {
                        long x = c[i].Role == Role.Discount ? -c[i].Units : c[i].Signed;
                        sum += x;
                        g = Sheet.Gcd(g, x);
                        if (sum <= 0) continue;
                        double tries = (1 + i) * (1 + cut) * (variant <= 1 ? 1 : 2) * (plain ? 2 : 1);
                        int n = c.Count - cut - i;
                        if (!bases.TryGetValue(sum, out var b) || b.Tries > tries) bases[sum] = new Base { V = sum, G = n == 1 ? _s.Step : g, Tries = tries, N = n };
                    }
                }
            }
        }
        foreach (var b in bases.Values)
        {
            if (Target(b.V, Foot)) Add(ProofKind.Items, b.V, Luck(b.V, b.G, b.Tries), b.N + " items", b.Tries <= 1);
            if (b.Tries <= 24) Chain(b, mods, ProofKind.Items, b.N + " items", -1);
            if (b.Tries <= 1) _sums.Add(b.V);
        }
    }

    bool Target(long v, int from) => _targets.TryGetValue(v, out var l) && l.Any(a => a.Row >= from);

    /// <summary>The charges after the items: tax, service, discount, rounding, one amount a row.</summary>
    List<Amount> Mods(int from)
    {
        var r = new List<Amount>();
        for (int i = Math.Max(0, from); i < _s.Rows.Count && r.Count < 7; i++)
        {
            if (_tips.Contains(i)) continue;
            var m = _s.ByRow[i].Where(a => ModRole(a.Role) && a.Units != 0).ToList();
            if (m.Count == 0) continue;
            var x = m.OrderBy(a => a.Units).First();
            // Printed again in a summary: once. «CGST 130.25, SGST 130.25» under each other: two.
            if (!r.Any(y => y.Units == x.Units && y.Role == x.Role && !(x.Row - y.Row <= 2 && _s.Rows[x.Row].Static != _s.Rows[y.Row].Static))) r.Add(x);
        }
        return r;
    }

    /// <summary>base + some of the charges = a printed total. Every charge left out doubles the tries.</summary>
    void Chain(Base b, List<Amount> mods, ProofKind kind, string name, int baseRow)
    {
        if (mods.Count == 0) return;
        int n = Math.Min(mods.Count, 7);
        for (int mask = 1; mask < 1 << n; mask++)
        {
            long sum = b.V, g = b.G;
            int lowest = -1;
            Amount? round = null;
            for (int i = 0; i < n; i++)
            {
                if ((mask >> i & 1) == 0) continue;
                var m = mods[i];
                // A charge or a discount stands between its base and its result; a tax may stand anywhere (a tax summary).
                if (m.Role != Role.Tax) { if (m.Row < baseRow) { sum = 0; break; } lowest = Math.Max(lowest, m.Row); }
                g = Sheet.Gcd(g, m.Units);
                if (m.Role == Role.Round) { if (round != null) { sum = 0; break; } round = m; }
                else sum += m.Role == Role.Discount ? -m.Units : m.Signed;
            }
            if (sum <= 0) continue;
            if (mask == (1 << n) - 1 && b.Tries <= 1) _sums.Add(round == null ? sum : sum + round.Signed);
            for (int sign = 0; sign < (round == null || round.Negative ? 1 : 2); sign++)
            {
                long v = round == null ? sum : sum + (sign == 0 ? round.Signed : -round.Units);
                if (v == b.V)
                {
                    // «-1.50» and «+1.50»: the charges cancel out, and the total is the items' own sum again.
                    if (_targets.TryGetValue(v, out var again) && again.Any(a => a.Row > lowest && a.Role is Role.Grand or Role.Total)) Add(kind, v, Luck(v, g, b.Tries * 4), name + " and charges that cancel out");
                    continue;
                }
                if (!_targets.TryGetValue(v, out var at))
                {
                    // Rounded without a word: 364999.68 printed as 365000.00. (OCR: it would hide a misread digit.)
                    if (round != null || sign > 0 || !_s.Clean) continue;
                    long whole = _targets.Where(t => Coarser(sum, t.Key, nearest: true) && t.Value.Any(a => a.Row > baseRow && a.Role is Role.Grand or Role.Total)).Select(t => t.Key).FirstOrDefault();
                    if (whole == 0) continue;
                    at = _targets[whole];
                    v = whole;
                    g = Math.Max(g, Math.Abs(whole - sum) * 4);
                }
                if (!at.Any(a => a.Row >= lowest)) continue;
                int left = 0;
                for (int i = 0; i < n; i++) if ((mask >> i & 1) == 0 && !Inside(mods[i], v)) left++;
                double luck = Luck(v, g, b.Tries * (1 << left) * (sign + 1));
                for (int i = 0; i < n; i++) if ((mask >> i & 1) != 0) Used.Add((v, mods[i].Units));
                Add(kind, v, luck, name + " with " + string.Join(", ", Enumerable.Range(0, n).Where(i => (mask >> i & 1) != 0).Select(i => mods[i].Role.ToString().ToLowerInvariant())), b.Tries <= 1 && left == 0 && sign == 0);
                // The base printed again as the total below those charges is no step to anything.
                if (!(lowest >= 0 && _targets.TryGetValue(b.V, out var bases) && bases.Any(a => a.Row > lowest && !a.Borrowed && a.Role is Role.Grand or Role.Total))) Step(b.V, v, luck, b.Tries <= 1 && left == 0 && sign == 0);
            }
        }
    }

    /// <summary>A tax already inside this total («GST @6% INCLUDED»): nothing is left unexplained by it.</summary>
    bool Inside(Amount m, long v)
    {
        if (m.Role != Role.Tax) return false;
        if (m.Inside) return true;
        foreach (double r in _s.Rates.Count > 0 ? _s.Rates : (IEnumerable<double>)Known) if (Math.Abs(m.Units - v * r / (1 + r)) <= Unit * 1.01) return true;
        return false;
    }

    /// <summary>
    /// A printed tax, service or rounding that has no part in this total and is not inside it: the payable amount may be
    /// another one. (A discount line without a part in it only tells what the customer saved.)
    /// </summary>
    public bool Loose(long v)
    {
        var mods = Mods(ItemsEnd + 1);
        if (InsideTogether(mods, v)) mods.RemoveAll(m => m.Role == Role.Tax);
        foreach (var m in mods)
        {
            if (m.Role == Role.Discount || m.Units * 2 > v || Used.Contains((v, m.Units)) || Inside(m, v)) continue;
            // The tax split in parts («CGST 0.84, SGST 0.84»), or printed again in the tax summary beside its net.
            if (m.Role == Role.Tax && (Used.Any(u => u.Item1 == v && u.Item2 % m.Units == 0) || _pairs.Any(p => p.t == m.Units && p.n + p.t <= v))) continue;
            return true;
        }
        return false;
    }

    /// <summary>t is what a printed rate makes of v: its tax, inside it or on top of it.</summary>
    public bool TaxOf(long t, long v) => _s.Rates.Any(r => Math.Abs(t - v * r / (1 + r)) <= Unit * 1.01 || Math.Abs(t - v * r) <= Unit * 1.01);

    /// <summary>
    /// OCR: the value two equations agree on although it is printed nowhere: the items (with their charges) or the subtotal
    /// with its charges, and paid less change.
    /// </summary>
    public IEnumerable<long> Agreed()
    {
        var pay = _s.Amounts.Where(a => a.Money && PayRole(a.Role)).SelectMany(p => _s.Amounts.Where(c => c.Money && c.Role == Role.Change && c.Units > 0).Select(c => p.Units - c.Units)).Where(v => v > 0).ToList();
        foreach (long v in _sums.Distinct()) if (pay.Contains(v) && !_targets.ContainsKey(v)) yield return v;
    }

    /// <summary>What the items, a subtotal and all their charges come to, printed or not.</summary>
    readonly List<long> _sums = new();

    /// <summary>Two rates on one paper («7% 1.96», «19% 19.31»): each tax tells its part of the total, and the parts add up.</summary>
    bool InsideTogether(List<Amount> mods, long v)
    {
        double sum = 0, slack = Unit;
        int n = 0;
        foreach (var m in mods.Where(m => m.Role == Role.Tax))
        {
            var p = _s.Rows[m.Row].Tokens.FirstOrDefault(t => t.Kind == TokenKind.Percent);
            if (p == null || Sheet.Percent(p.Text) is not { } r) return false;
            sum += m.Units * (1 + r) / r;
            slack += Unit * 0.5 * (1 + r) / r;
            n++;
        }
        return n >= 2 && Math.Abs(sum - v) <= slack;
    }

    /// <summary>One unit of the last printed decimal.</summary>
    double Unit => _s.Habit.Decimals switch { 2 => 10, 3 => 1, _ => 1000 };

    // ---- Without words ----

    /// <summary>
    /// Going down the last amounts of the rows, a value that is the sum of the rows just above it: the items' total, on a
    /// paper with no readable word. Also a + b = c and a - b = c over three rows (subtotal, tax, total).
    /// </summary>
    void RunningSums()
    {
        int variant = 0;
        var sums = new HashSet<long>();
        foreach (var col in Columns(_s.Rows.Count))
        {
            variant++;
            for (int k = 1; k < col.Count; k++)
            {
                var v = col[k];
                if (v.Negative || !Payable(v.Role)) continue;
                long sum = 0, g = 0;
                for (int i = k - 1; i >= 0; i--)
                {
                    long x = col[i].Role == Role.Discount ? -col[i].Units : col[i].Signed;
                    sum += x;
                    g = Sheet.Gcd(g, x);
                    if (sum != v.Units || k - i < 2) continue;
                    if (col.Skip(i).Take(k - i).Any(a => PayRole(a.Role) || a.Role is Role.Grand or Role.Total)) continue;
                    double luck = Luck(sum, g, (1 + i) * (variant <= 1 ? 1 : 2));
                    for (int j = i; j < k; j++) if (ModRole(col[j].Role)) Used.Add((sum, col[j].Units));
                    // «VAT A 23% 18.70, VAT B 8% 2.22, SUM 20.92»: the sum of the taxes.
                    if (v.Role is not (Role.Grand or Role.Total) && col.Skip(i).Take(k - i).All(IsTax)) { Parts.Add(v.Row); break; }
                    bool step = sums.Contains(col[i].Units);
                    // «INVOICE 5.000, OLD 20.000, NEW 25.000»: the items' total and something that is no charge.
                    if (step && !col.Skip(i + 1).Take(k - i - 1).All(a => ModRole(a.Role) || a.Negative || RateOf(a.Units, col[i].Units) > 0)) { Add(ProofKind.Foot, sum, luck, "more than the total"); continue; }
                    Add(step ? ProofKind.Foot : ProofKind.Items, sum, luck, (k - i) + " rows above", !step && i == 0 && variant == 1);
                    if (step) Step(col[i].Units, sum, luck); else sums.Add(sum);
                }
            }
        }
    }

    /// <summary>A tax by its name, or what the percentage on its row makes of an amount printed on that row or above it.</summary>
    bool IsTax(Amount a)
    {
        if (a.Role == Role.Tax) return true;
        if (a.Role != Role.None || a.Row <= ItemsEnd && Foot >= 0) return false;
        var p = _s.Rows[a.Row].Tokens.Where(t => t.Kind == TokenKind.Percent).Select(t => Sheet.Percent(t.Text)).Where(x => x != null).Select(x => x!.Value).ToList();
        return p.Count > 0 && _s.Amounts.Any(b => b.Money && b != a && b.Row <= a.Row && b.Units > a.Units && p.Any(r => Math.Abs(a.Units - b.Units * r) <= Unit * 1.01 || Math.Abs(a.Units - b.Units * r / (1 + r)) <= Unit * 1.01));
    }

    // ---- Rounding ----

    /// <summary>
    /// Two totals printed one after the other, the second the first brought to a coarser step (102.39 and 102.40), with a
    /// rounding row between them or the second one paid: the second is payable, whatever the rounding row says.
    /// </summary>
    void Rounded()
    {
        var sums = _s.Amounts.Where(a => a.Money && !a.Negative && a.Units > 0 && a.Row > ItemsEnd && SumRole(a.Role)).ToList();
        foreach (var a in sums)
            foreach (var b in sums)
            {
                if (b.Row <= a.Row || b.Row > a.Row + 5 || !Coarser(a.Units, b.Units)) continue;
                bool between = _s.Hits.Skip(a.Row + 1).Take(b.Row - a.Row).Any(h => h.Any(x => x.Role == Role.Round));
                bool paid = _s.Amounts.Any(p => p.Money && PayRole(p.Role) && (p.Units == b.Units || _s.Amounts.Any(c => c.Money && c.Role == Role.Change && p.Units - c.Units == b.Units)));
                if (between || paid) Step(a.Units, b.Units, between && paid ? 2.5 : 1.5);
            }
    }

    /// <summary>b is a brought to a step of 0.05, 0.10, 0.25, 0.50 or 1 (each on the page's own scale).</summary>
    bool Coarser(long a, long b, bool nearest = false)
    {
        long d = Math.Abs(a - b);
        if (d == 0 || d > _s.RoundLimit(b)) return false;
        foreach (long g in _s.Habit.Decimals switch { 2 => new long[] { 50, 100, 250, 500, 1000 }, 3 => new long[] { 5, 10, 50, 250, 1000 }, _ => new long[] { 50_000, 100_000, 250_000, 500_000, 1_000_000 } })
            if (b % g == 0 && a % g != 0 && (nearest ? d * 2 <= g : d < g)) return true;
        return false;
    }

    // ---- Subtotal to total ----

    void PrintedChains()
    {
        var mods = Mods(ItemsEnd + 1);
        var bases = _s.Amounts.Where(a => a.Money && !a.Negative && a.Units != 0 && a.Row > ItemsEnd && (SumRole(a.Role) || a.Role == Role.None))
            .GroupBy(a => a.Units).ToList();
        int open = bases.Count(g => g.All(a => a.Role == Role.None));
        foreach (var g in bases)
        {
            bool named = g.Any(a => SumRole(a.Role));
            Chain(new Base { V = g.Key, G = g.Key, Tries = named ? 1 : 1 + open, N = 1 }, mods, ProofKind.Foot, "subtotal", g.Min(a => a.Row));
        }
        // No labels: a value, one or two charges and their result on rows that follow each other.
        var last = new List<Amount>();
        for (int r = 0; r < _s.Rows.Count; r++) if (!Parts.Contains(r) && _s.ByRow[r].Count > 0 && _s.ByRow[r][_s.ByRow[r].Count - 1] is var a && a.Units != 0) last.Add(a);
        bool Free(Amount a) => a.Role is Role.None;
        int spots = Math.Max(1, last.Count - 2);
        for (int k = 2; k < last.Count; k++)
        {
            var v = last[k];
            if (v.Negative || !Payable(v.Role) || PayRole(v.Role)) continue;
            Amount m = last[k - 1], b = last[k - 2];
            if (Free(m) && (Free(b) || SumRole(b.Role)) && b.Units > m.Units)
            {
                bool rate = RateOf(m.Units, b.Units) > 0;
                // («TOTAL 21.050, Stamp 0.100, TOTAL 21.150»: whatever stands between two totals.)
                bool named = SumRole(b.Role) && v.Role is Role.Grand or Role.Total;
                if (b.Units + m.Signed == v.Units && (rate || m.Negative || named)) { double l = Luck(v.Units, _s.Step, spots) - (rate ? 0 : 0.5); Add(ProofKind.Foot, v.Units, l, "charge"); Step(b.Units, v.Units, l); }
                else if (b.Units - m.Units == v.Units && m.Units * 2 < b.Units) { double l = Luck(v.Units, _s.Step, spots * 2) - 0.5; Add(ProofKind.Foot, v.Units, l, "discount"); if (SumRole(v.Role)) Step(b.Units, v.Units, l); } // (without a word: two payments as well)
            }
            if (k < 3) continue;
            Amount a0 = last[k - 3];
            if (Free(m) && Free(b) && (Free(a0) || SumRole(a0.Role)) && a0.Units > m.Units && a0.Units > b.Units)
                foreach (int s1 in new[] { 1, -1 })
                    foreach (int s2 in new[] { 1, -1 })
                        if (a0.Units + s1 * b.Units + s2 * m.Units == v.Units && v.Units != a0.Units)
                        { double l = Luck(v.Units, _s.Step, spots * 4) - 0.3; Add(ProofKind.Foot, v.Units, l, "two charges"); Step(a0.Units, v.Units, l); }
        }
    }

    /// <summary>The tax rate that makes t from n, 0 when none does.</summary>
    double RateOf(long t, long n)
    {
        foreach (double r in _s.Rates) if (Math.Abs(t - n * r) <= Unit * 1.01) return r;
        foreach (double r in Known) if (Math.Abs(t - n * r) <= Unit * 0.6) return r;
        return 0;
    }

    /// <summary>
    /// «DUE  PAID  CHANGE» over «0.501  1.000  0.499»: a print path may have turned the values' row round, and both ways the change
    /// fits. What the items come to tells which is the due one; when it does not, neither is.
    /// </summary>
    bool Turned()
    {
        for (int r = Math.Max(1, ItemsEnd + 1); r < _s.Rows.Count; r++)
        {
            var l = _s.ByRow[r].Where(a => a.Borrowed).ToList();
            if (l.Count != 3 || l.FirstOrDefault(a => SumRole(a.Role)) is not { } due || l.FirstOrDefault(a => PayRole(a.Role)) is not { } paid || l.FirstOrDefault(a => a.Role == Role.Change) is not { } back) continue;
            if (due.Units + back.Units != paid.Units || due.Units == back.Units || _sums.Contains(due.Units) || Proofs.Any(p => p.Kind == ProofKind.Items && p.Value == due.Units && p.Strength >= TotalReader.Enough)) continue;
            bool other = _sums.Contains(back.Units);
            if (_targets.TryGetValue(due.Units, out var t)) { t.Remove(due); if (t.Count == 0) _targets.Remove(due.Units); }
            (due.Role, back.Role) = other ? (Role.Change, due.Role) : (Role.None, Role.None);
            if (!other) { paid.Role = Role.None; Parts.Add(r); return false; }
            if (!_targets.TryGetValue(back.Units, out var l2)) _targets[back.Units] = l2 = new List<Amount>();
            l2.Add(back);
            return true;
        }
        return false;
    }

    // ---- After the total ----

    /// <summary>
    /// What is taken off a total under it, whatever its name (an insurance, a voucher, a deposit, the club's discount): rows with
    /// a minus, then what is left. That is what the customer pays.
    /// </summary>
    void TakenOff()
    {
        var last = new List<Amount>();
        for (int r = ItemsEnd + 1; r < _s.Rows.Count; r++) if (r >= 0 && !Parts.Contains(r) && _s.ByRow[r].LastOrDefault(a => a.Units != 0) is { } a0) last.Add(a0);
        int free = Math.Max(1, last.Count(a => a.Role == Role.None));
        for (int k = 0; k < last.Count; k++)
        {
            var v = last[k];
            if (v.Negative || !SumRole(v.Role) && v.Role != Role.None) continue;
            long left = v.Units, g = v.Units;
            int off = 0;
            for (int j = k + 1; j < last.Count && j <= k + 7; j++)
            {
                var x = last[j];
                if (Off(x) && x.Units < left) { left -= x.Units; g = Sheet.Gcd(g, x.Units); off++; continue; }
                if (off == 0 || x.Negative || x.Units != left || !Payable(x.Role)) continue;
                double luck = Luck(left, g, (v.Role == Role.None ? free : 1) * off);
                Add(ProofKind.Foot, left, luck, "total less what was taken off", v.Role != Role.None && off == 1);
                Step(v.Units, left, Math.Max(luck, 1.5));
                break;
            }
        }
    }

    /// <summary>(Cash or a card printed with a minus is a payment.)</summary>
    static bool Off(Amount a) => a.Units > 0 && (a.Negative && a.Role is not (Role.Change or Role.Balance or Role.Points or Role.Round or Role.Tax or Role.Cash or Role.Card) || a.Role == Role.Discount);

    /// <summary>A row with a minus under this total that has no part in it, and nothing after it says what is left: no total to give points for.</summary>
    public bool TakenFrom(long v)
    {
        int row = _s.Amounts.Where(a => a.Money && a.Units == v && !a.Negative && (SumRole(a.Role) || a.Role == Role.None)).Select(a => a.Row).DefaultIfEmpty(-1).Max();
        return row >= 0 && _s.Amounts.Any(a => a.Money && a.Row > row && (a.Negative || !_s.Exact && a.Role == Role.Discount) && Off(a) && (a.Units < v || a.Units == v && a.Role != Role.Paid) && !Used.Contains((v, a.Units)));
    }

    // ---- Net and tax ----

    readonly List<(int row, long n, long t)> _pairs = new();

    /// <summary>
    /// The rows of a tax table with several rates («25%  80.00  20.00  100.00», «12%  192.86  23.14  216.00»), without its sum:
    /// each tells only its own part, never the total.
    /// </summary>
    public readonly HashSet<int> Parts = new();

    void Tables()
    {
        var table = new List<(int row, List<Amount> l)>();
        for (int r = Math.Max(0, ItemsEnd + 1); r <= _s.Rows.Count; r++)
        {
            var l = r == _s.Rows.Count ? new List<Amount>() : _s.ByRow[r].Where(a => !a.Negative && !PayRole(a.Role) && a.Role is not (Role.Change or Role.Points or Role.Balance or Role.Debt)).ToList();
            if (l.Count >= 2 && (table.Count == 0 || r <= table[table.Count - 1].row + 2) && (TaxRow(l) || table.Count > 0 && l.Count == table[0].l.Count)) { table.Add((r, l)); continue; }
            if (table.Count > 0 && r <= table[table.Count - 1].row + 1 && r < _s.Rows.Count) continue;
            // Printed twice, or empty: no other row.
            var rows = table.GroupBy(x => string.Join(" ", x.l.Select(a => a.Units))).Select(g => g.First()).Where(x => x.l.Any(a => a.Units > 0)).ToList();
            if (rows.Count >= 2)
                foreach (var x in table)
                {
                    var others = rows.Where(y => !y.l.Select(a => a.Units).SequenceEqual(x.l.Select(a => a.Units))).ToList();
                    bool sum = others.All(y => y.l.Count == x.l.Count) && Enumerable.Range(0, x.l.Count).All(i => others.Sum(y => y.l[i].Units) == x.l[i].Units);
                    if (!sum) Parts.Add(x.row);
                }
            table.Clear();
            if (l.Count >= 2 && TaxRow(l)) table.Add((r, l));
        }
        Ideas();
        foreach (var kv in _targets.ToList())
        {
            kv.Value.RemoveAll(a => Parts.Contains(a.Row));
            if (kv.Value.Count == 0) _targets.Remove(kv.Key);
        }
    }

    /// <summary>
    /// Ideas for a tip under the total («18%: Tip 3.60  Total 23.60», «20%: Tip 4.00  Total 24.00»): rows with the same words
    /// whose amounts are other percentages of one value printed above. Nothing of them is payable.
    /// </summary>
    readonly HashSet<int> _tips = new();

    void Ideas()
    {
        var rows = new List<(int row, long of, double rate)>();
        for (int r = Math.Max(0, ItemsEnd + 1); r < _s.Rows.Count; r++)
        {
            var rates = _s.Rows[r].Tokens.Where(t => t.Kind == TokenKind.Percent).Select(t => Sheet.Percent(t.Text)).Where(p => p != null).Select(p => p!.Value).ToList();
            if (rates.Count == 0 || _s.ByRow[r].Count == 0 || _s.ByRow[r].Any(a => a.Role == Role.Tax || a.Negative)) continue;
            foreach (var v in _s.Amounts.Where(a => a.Money && a.Row < r && a.Row > ItemsEnd && a.Units > 0).Select(a => a.Units).Distinct())
                foreach (double p in rates)
                    if (_s.ByRow[r].Any(a => Math.Abs(a.Units - v * p) <= Unit * 1.01)) rows.Add((r, v, p));
        }
        foreach (var g in rows.GroupBy(x => x.of).Where(g => g.Select(x => x.rate).Distinct().Count() >= 2))
            foreach (var x in g)
                if (g.Any(y => y.rate != x.rate && _s.Rows[y.row].Static == _s.Rows[x.row].Static)) { Parts.Add(x.row); _tips.Add(x.row); }
    }

    /// <summary>The same value in another currency: some number of the paper is the rate between the two.</summary>
    public bool Converted(long v, long w) =>
        _s.Amounts.Any(x => x.Units > 0 && x.Units != 1000 && x.Units != v && x.Units != w && (Math.Abs((double)v * x.Units / 1000 - w) <= Unit * 1.01 || Math.Abs((double)w * x.Units / 1000 - v) <= Unit * 1.01));

    /// <summary>A net and its tax by a printed or known rate (or none: 0%), or net + tax = gross.</summary>
    bool TaxRow(List<Amount> l)
    {
        for (int i = 0; i + 1 < l.Count; i++)
        {
            long n = Math.Max(l[i].Units, l[i + 1].Units), t = Math.Min(l[i].Units, l[i + 1].Units);
            if (n > 0 && t > 0 && t * 2 < n && RateOf(t, n) > 0 || i + 2 < l.Count && t > 0 && l[i].Units + l[i + 1].Units == l[i + 2].Units) return true;
        }
        return false;
    }

    /// <summary>«28.00  1.68» in a tax summary: net and tax give the gross. Several rates: the rows add up first.</summary>
    void TaxPairs()
    {
        var pairs = _pairs;
        for (int r = Math.Max(0, ItemsEnd); r < _s.Rows.Count; r++)
        {
            var l = _s.ByRow[r].Where(a => !a.Negative && a.Role is not (Role.Change or Role.Points or Role.Balance or Role.Debt)).ToList();
            if (l.Count < 2) continue;
            for (int i = 0; i + 1 < l.Count; i++)
            {
                long n = Math.Max(l[i].Units, l[i + 1].Units), t = Math.Min(l[i].Units, l[i + 1].Units);
                if (i == 0 || l.Count > 2) pairs.Add((r, n, t));
                // «28.00  1.68  29.68»: the row proves itself.
                if (!Parts.Contains(r) && i + 2 < l.Count && l[i].Units + l[i + 1].Units == l[i + 2].Units && t > 0)
                { double x = Luck(l[i + 2].Units, _s.Step, 1 + pairs.Count) - 0.3; Add(ProofKind.Foot, l[i + 2].Units, x, "net, tax, gross"); Step(n, l[i + 2].Units, x); }
            }
        }
        if (pairs.Count == 0) return;
        foreach (var (row, n, t) in pairs)
        {
            if (t == 0 || t * 2 >= n || Parts.Contains(row) || !_targets.ContainsKey(n + t)) continue;
            double rate = RateOf(t, n);
            double luck = Luck(n + t, _s.Step, pairs.Count) + (rate == 0 ? -0.7 : _s.Rates.Contains(rate) ? 0.7 : 0.2);
            Add(ProofKind.Foot, n + t, luck, "net and tax");
            Step(n, n + t, luck);
        }
        for (int i = 0; i < pairs.Count; i++)
        {
            long sum = pairs[i].n + pairs[i].t;
            for (int j = i + 1; j < pairs.Count && j < i + 6 && pairs[j].row <= pairs[j - 1].row + 2 && pairs[j].row > pairs[j - 1].row; j++)
            {
                sum += pairs[j].n + pairs[j].t;
                if (pairs[j].n > 0 && _targets.ContainsKey(sum)) Add(ProofKind.Foot, sum, Luck(sum, _s.Step, pairs.Count * 2), "tax summary");
            }
        }
    }

    /// <summary>A printed tax that is exactly the part of a total its rate gives: that total is with tax. Or without.</summary>
    void TaxInside()
    {
        var taxes = _s.Amounts.Where(a => a.Money && a.Role == Role.Tax && a.Units > 0).Select(a => a.Units).Distinct().ToList();
        if (taxes.Count is 0 or > 8 || !_s.Clean) return;
        var rates = _s.Rates.Count > 0 ? _s.Rates : Known.ToList();
        foreach (var v in _targets.Keys.ToList())
        {
            if (!_targets[v].Any(a => a.Row > ItemsEnd && (SumRole(a.Role) || a.Role == Role.None || PayRole(a.Role)))) continue;
            foreach (long t in taxes)
            {
                if (t * 3 > v) continue;
                bool inside = rates.Any(r => Math.Abs(t - v * r / (1 + r)) <= Unit * 0.75), on = rates.Any(r => Math.Abs(t - v * r) <= Unit * 0.75);
                if (inside && !on) Add(ProofKind.Foot, v, Math.Min(2.5, Luck((long)(v * 0.2), (long)Unit, taxes.Count * (_s.Rates.Count > 0 ? rates.Count : rates.Count * 1.5))), "tax inside");
                else if (on && !inside && _s.Rates.Count > 0 && !_targets.ContainsKey(v + t)) Bare.Add(v);
            }
        }
    }

    // ---- Paid and change ----

    void Payments()
    {
        var paid = _s.Amounts.Where(a => Pays(a) && (Foot < 0 || a.Row > ItemsEnd)).GroupBy(a => (a.Units, a.Role)).Select(g => g.First()).Take(8).ToList();
        var change = _s.Amounts.Where(a => a.Money && a.Role == Role.Change).GroupBy(a => a.Units).Select(g => g.First()).Take(4).ToList();
        bool Is(long v) => v > 0 && _targets.TryGetValue(v, out var l) && l.Any(a => !PayRole(a.Role));
        double tries = Math.Max(1, paid.Count * Math.Max(1, change.Count));
        foreach (var p in paid)
        {
            foreach (var c in change)
                if (c.Units > 0 && Is(p.Units - c.Units)) Add(ProofKind.Pay, p.Units - c.Units, Luck(p.Units - c.Units, _s.Step, tries), "paid less change", tries <= 1);
            if (Is(p.Units) && (change.Count == 0 || change.Any(c => c.Units == 0) || p.Role == Role.Card)) Add(ProofKind.Pay, p.Units, Math.Min(1.6, Luck(p.Units, _s.Step, tries)), "paid", tries <= 1);
            foreach (var q in paid)
            {
                if (q == p || q.Units < p.Units) continue;
                foreach (long c in change.Select(x => x.Units).Concat(new long[] { 0 }).Distinct())
                    if (Is(p.Units + q.Units - c)) Add(ProofKind.Pay, p.Units + q.Units - c, Luck(p.Units + q.Units - c, _s.Step, tries * paid.Count), "two payments");
            }
        }
        // «TOTAL 50.00, CLUB -5.00, CASH 50.00, CHANGE 5.00»: 45.00 is printed nowhere.
        if (paid.Count == 1 && change.Count == 1 && change[0].Units > 0 && paid[0].Units - change[0].Units is var net && net > 0 && !_targets.ContainsKey(net))
            foreach (var m in _s.Amounts.Where(a => a.Money && Off(a)))
                if (_targets.TryGetValue(net + m.Units, out var whole) && whole.Any(a => a.Row < m.Row && SumRole(a.Role))) Unprinted = (net + m.Units, net);
        foreach (var r in _s.Amounts.Where(a => a.Money && a.Role == Role.Round && a.Units != 0))
            foreach (var p in paid)
                foreach (var c in change)
                    foreach (long d in r.Negative ? new[] { -r.Units } : new[] { r.Units, -r.Units })
                        if (Is(p.Units - c.Units - d) && !_targets.ContainsKey(p.Units - c.Units) && _targets[p.Units - c.Units - d].Any(a => a.Role is Role.Grand or Role.Total or Role.Amount or Role.Sub))
                            Unprinted = (p.Units - c.Units - d, p.Units - c.Units);
        // No labels: total, paid, change on rows that follow each other.
        var last = new List<Amount>();
        for (int r = Foot < 0 ? 0 : ItemsEnd; r < _s.Rows.Count; r++) if (r >= 0 && _s.ByRow[r].Count > 0) last.Add(_s.ByRow[r][_s.ByRow[r].Count - 1]);
        bool Free(Amount a) => a.Role == Role.None;
        for (int k = 0; k + 2 < last.Count; k++)
        {
            Amount v = last[k], p = last[k + 1], c = last[k + 2];
            if (!Free(p) && !PayRole(p.Role) || !Free(c) && c.Role != Role.Change || !Free(p) && !Free(c)) continue;
            if (c.Units > 0 && c.Units != v.Units && v.Units + c.Units == p.Units && Payable(v.Role)) Add(ProofKind.Pay, v.Units, Luck(v.Units, _s.Step, last.Count), "paid and change below");
        }
    }

    /// <summary>
    /// What the paper says was paid cannot be for this total: a card or cash amount that neither is it, nor covers it with the
    /// change, nor adds up to it.
    /// </summary>
    public bool PaidOther(long v)
    {
        var paid = _s.Amounts.Where(a => Pays(a) && (Foot < 0 || a.Row > ItemsEnd) && !(a.Role == Role.Card && a.Decimals == 0 && a.Token.Text.Length == 4)).GroupBy(a => (a.Units, a.Role)).Select(g => g.First()).Take(6).ToList();
        var change = _s.Amounts.Where(a => a.Money && a.Role == Role.Change).Select(a => a.Units).Concat(new long[] { 0 }).Distinct().ToList();
        // «TOTAL 50.00, CASH 50.00, CHANGE 5.00»: 45.00 was paid.
        if (paid.Count == 1 && change.Count == 2 && Math.Abs(paid[0].Units - v) <= _s.Grid && change.Max() > _s.Grid) return true;
        if (paid.Count == 0 || paid.Any(p => Math.Abs(p.Units - v) <= _s.Grid)) return false;
        long sum = paid.Sum(p => p.Units);
        // Also a part paid now: «PAID 966.00, REMAINING 966.30».
        if (change.Any(c => Math.Abs(sum - c - v) <= _s.Grid || Math.Abs(sum + c - v) <= _s.Grid || paid.Any(p => Math.Abs(p.Units - c - v) <= _s.Grid))) return false;
        // The rest under a name the lexicon does not know («Bon d'achat 44,10»).
        if (paid.Any(p => p.Units < v && _s.Amounts.Any(a => a.Money && a.Row > ItemsEnd && a.Units == v - p.Units && a.Role is Role.None or Role.Discount))) return false;
        // Cash above the total with no change printed is usual; a card pays exactly.
        return !(change.All(c => c == 0) && paid.Any(p => p.Role != Role.Card && p.Units > v));
    }

    /// <summary>
    /// The items give one total, and paid less change another one under a total word further down: a charge the lexicon
    /// does not know stands between them («Fee 3.00»). What was paid is payable, the first is a step to it.
    /// </summary>
    void PaidLast()
    {
        foreach (var p in Proofs.Where(p => p.Kind == ProofKind.Pay && p.Strength >= 1.5 && p.Why == "paid less change").ToList())
        {
            var paid = _targets[p.Value].Where(a => a.Role is Role.Grand or Role.Total or Role.Net).ToList();
            if (paid.Count == 0) continue;
            int row = paid.Max(a => a.Row);
            foreach (var kv in _targets)
                if (kv.Key != p.Value && kv.Value.All(a => a.Row < row) && kv.Value.Any(a => a.Row > ItemsEnd && a.Role is Role.Sub or Role.Total or Role.Net or Role.Amount))
                    Step(kv.Key, p.Value, p.Strength);
        }
    }

    /// <summary>The same amount on several rows after the items (total, paid, a copy at the end): weak on its own.</summary>
    void Repeats()
    {
        foreach (var kv in _targets)
        {
            int rows = kv.Value.Where(a => a.Row > ItemsEnd).Select(a => a.Row).Distinct().Count();
            if (rows >= 2) Add(ProofKind.Repeat, kv.Key, Math.Min(1.5, 0.6 * Luck(kv.Key, _s.Step, 1)), rows + " times");
        }
    }
}
