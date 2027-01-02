using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>One value of the paper as the payable total: what speaks for it.</summary>
internal sealed class Candidate
{
    public long Value;
    public List<Amount> At = new();
    /// <summary>The best word on any of its rows (3 grand total, 2.5 total, less for the vague ones, below 0 for a subtotal).</summary>
    public double Word;
    /// <summary>The strongest proof of each kind.</summary>
    public Dictionary<ProofKind, Proof> Proofs = new();
    public double Look;
    public bool Learned;
    public bool Step;
    public double Proven => Proofs.Values.Sum(p => Math.Min(3, p.Strength));
    /// <summary>Kinds of proof that stand on their own (the same amount printed again is no equation).</summary>
    public int Solid => Proofs.Values.Count(p => p.Kind != ProofKind.Repeat && p.Strength >= TotalReader.Enough);
    public double Score => Word + Proven + Look + (Learned ? 2.5 : 0) - (Step ? 4 : 0);
}

/// <summary>The total one reading of the page gives.</summary>
internal sealed class TotalFound
{
    public long Value;
    public bool Certain;
    /// <summary>Two rows of what is to be paid that differ; a paper that ends at its subtotal.</summary>
    public bool Torn, Cut;
    public string Why = "";
    /// <summary>Its row in ReceiptPage.Rows, and in the sheet.</summary>
    public int Row = -1, SheetRow = -1;
    public Candidate? Best;
    public Sheet Sheet = null!;
    public Arithmetic Math = null!;
}

/// <summary>Weighs the words, the equations, the typography and the learned place of every amount, and decides.</summary>
internal static class TotalReader
{
    /// <summary>A proof weaker than this (about one chance in six) is no proof.</summary>
    public const double Enough = 0.8;

    /// <summary>
    /// place: the amount at the place that held the total on this shop's papers. code: the total a tax QR says. pointed: this
    /// shop's totals have always been printed with a decimal mark.
    /// </summary>
    public static TotalFound Read(Sheet s, (Amount amount, LearnedPlace place)? place, decimal? code, bool pointed = false)
    {
        var found = Weigh(s, place, code);
        if (!s.Exact && found.Certain && Unlike(s, found, pointed) is { } why) { found.Certain = false; found.Why += "; " + why; }
        return found;
    }

    /// <summary>
    /// A picture may lose the point of its total and nothing else («1.25» read 125): the place, the word and the letters all look
    /// right, and the customer gets a hundred times his points. So a total without a mark on a paper, or in a shop, that prints
    /// marks is none; and one that nothing on the paper agrees with, though items stand above it, is none either.
    /// </summary>
    static string? Unlike(Sheet s, TotalFound found, bool pointed)
    {
        if (found.Best is not { } best || best.Value != found.Value) return null; // (one that equations gave is printed otherwise)
        static bool Bare(Amount a) => a.Token.Text.IndexOfAny(PageText.Seps) < 0;
        // «025»: no till prints money so.
        if (best.At.Any(a => a.Token.Text.Length >= 2 && a.Token.Text[0] == '0' && Bare(a))) return "a number lost its point";
        bool bare = best.At.Any(a => a.Row == found.SheetRow) && best.At.Where(a => a.Row == found.SheetRow).All(Bare);
        if (bare && pointed) return "this shop prints its totals with a point";
        // «١٥١٬٧٧٢» for «١٥١٫٧٧٢», its payment read the same way: the other amounts of the paper have decimals, and this one a thousand times its worth.
        if (best.At.All(a => a.Decimals == 0) && s.Amounts.Count(a => a.Money && a.Units > 0 && a.Decimals > 0) >= 3) return "no decimals, on a paper that prints them";
        if (best.Solid > 0) return null;
        if (bare && s.Habit.Mark != '\0' && s.Amounts.Any(a => a.Money && a.Units > 0 && !Bare(a))) return "no point, on a paper that prints them";
        if (best.Proofs.Count == 0 && best.At.Select(a => a.Row).Distinct().Count() < 2 && s.Amounts.Any(a => a.Money && a.Units > 0 && a.Row < found.SheetRow && a.Row <= found.Math.ItemsEnd)) return "nothing on the paper agrees with it";
        return null;
    }

    static TotalFound Weigh(Sheet s, (Amount amount, LearnedPlace place)? place, decimal? code)
    {
        var math = new Arithmetic(s);
        var found = new TotalFound { Sheet = s, Math = math };
        var all = new Dictionary<long, Candidate>();
        foreach (var a in s.Amounts)
        {
            if (!a.Money || a.Units <= 0 || a.Negative || math.Parts.Contains(a.Row)) continue;
            if (!all.TryGetValue(a.Units, out var c)) all[a.Units] = c = new Candidate { Value = a.Units };
            c.At.Add(a);
        }
        if (all.Count == 0) return found;
        if (math.Product > 0 && all.TryGetValue(math.Product, out var only) && !(place is { } other && Places.Trust(other.place) == 3 && other.amount.Units != only.Value))
        {
            only.Proofs[ProofKind.Items] = new Proof(ProofKind.Items, only.Value, 2.5, "a x b = c", true);
            var at = only.At.OrderByDescending(a => a.Row).First();
            (found.Value, found.Best, found.Row, found.SheetRow, found.Certain, found.Why) = (only.Value, only, at.Token.PageRow, at.Row, !s.Habit.Unsure && !(found.Cut = Cut(s, only)) && !Nothing(s, only) && !(!s.Exact && s.Amounts.Any(a => a.Role == Role.Discount && a.Units != 0)), "a x b = c, the paper's only amounts");
            return found;
        }
        var heights = s.Amounts.Where(a => a.Money).Select(a => a.Token.Height).OrderBy(h => h).ToList();
        double usual = heights[heights.Count / 2];
        foreach (var c in all.Values)
        {
            c.Word = c.At.Max(Word);
            if (c.At.Any(a => a.Token.Height >= 1.3 * usual && a.Row >= math.ItemsEnd)) c.Look = 0.7;
            c.Learned = place is { } p && p.amount.Units == c.Value;
        }
        foreach (var p in math.Proofs)
            if (all.TryGetValue(p.Value, out var c) && (!c.Proofs.TryGetValue(p.Kind, out var old) || old.Strength < p.Strength)) c.Proofs[p.Kind] = p;
        // A subtotal that the items prove carries its proof to the total its charges give.
        foreach (var st in math.Steps.OrderBy(x => x.Key))
            if (all.TryGetValue(st.Key, out var from) && (st.Value.strength >= Enough || st.Value.plain))
            {
                // («صافي 93.07» printed above the items: no sum leads from the total down to what one item costs.)
                if (all.TryGetValue(st.Value.to, out var to) && from.Word >= 1.4 && to.Word <= 0 && from.Proofs.ContainsKey(ProofKind.Items) && to.At.All(a => a.Row <= math.ItemsEnd)) continue;
                from.Step = true;
                if (to == null) continue;
                if (from.Proofs.TryGetValue(ProofKind.Items, out var p) && (!to.Proofs.TryGetValue(ProofKind.Items, out var q) || q.Strength < p.Strength))
                    to.Proofs[ProofKind.Items] = new Proof(ProofKind.Items, to.Value, Math.Min(p.Strength, st.Value.strength), p.Why + ", then charges");
            }
        // «TOTAL  3 | 600» and «3.600» elsewhere: the total in two cells, and whole.
        for (int r = Math.Max(0, math.ItemsEnd); r < s.Rows.Count; r++)
            if (s.Hits[r].Any(h => h.Role is Role.Grand or Role.Total) && s.Numbers[r].LastOrDefault() is { Decimals: 0 } cell && Coins.Beside(s, cell) is { } two && s.Habit.Decimals > 0 && all.TryGetValue(two.units, out var whole))
            {
                whole.Word = Math.Max(whole.Word, 2.5);
                whole.Proofs[ProofKind.Foot] = new Proof(ProofKind.Foot, whole.Value, 1.5, "in two cells and in one");
                foreach (var c in all.Values.Where(c => c.At.Any(a => a.Row == r))) c.Step = true;
            }
        if (code is { } qr && all.TryGetValue((long)(qr * 1000), out var byCode))
            byCode.Proofs[ProofKind.Code] = new Proof(ProofKind.Code, byCode.Value, 3, "tax code");

        var order = all.Values.OrderByDescending(c => c.Score).ThenByDescending(c => c.At.Max(a => a.Row)).ToList();
        var best = order[0];
        found.Best = best;
        found.Value = best.Value;
        // Without a word the last row of the value: the first one may be an item.
        // Nor is it a payment's row when it stands elsewhere: another sale is paid in two ways.
        var shown = best.Word > 0 ? best.At.OrderBy(a => a.Role is Role.Paid or Role.Cash or Role.Card).ThenByDescending(Word).ThenBy(a => a.Row).First() : best.At.OrderByDescending(a => a.Row).First();
        found.Row = shown.Token.PageRow;
        found.SheetRow = shown.Row;
        found.Why = string.Join("; ", best.Proofs.Values.OrderByDescending(p => p.Strength).Select(p => p.Why).Concat(best.Word >= 1.5 ? new[] { "word" } : Array.Empty<string>()));
        if (math.Unprinted is { } un && un.total == best.Value && !s.Habit.Unsure && best.Proofs.Values.Any(p => p.Kind != ProofKind.Repeat && (p.Plain || p.Strength >= Enough)))
        {
            found.Value = un.payable;
            found.Why = "total with its rounding, paid less change; " + found.Why;
            found.Certain = true;
            return found;
        }
        // What this paper proves by itself.
        (found.Cut, found.Torn) = (Cut(s, best), Torn(s, best, order, math));
        bool proven = !found.Cut && !found.Torn && (order.Count < 2 || best.Score - order[1].Score >= 1) && Certain(best, order, math, s);
        // A tax QR that names another amount (beyond a cash rounding): one of the two is misread or not of this sale.
        if (code is { } said && Math.Abs(said * 1000 - best.Value) > s.Grid) proven = false;
        // The items add up to what was paid less the change: whatever a place says.
        bool both = best.Proofs.TryGetValue(ProofKind.Items, out var sold) && best.Proofs.TryGetValue(ProofKind.Pay, out var paid) && (sold.Plain || sold.Strength >= Enough) && paid.Strength >= Enough && paid.Why.Contains("change");
        // A place that was right as often as wrong has no say against a total with its word and two sums.
        bool weak = place is { } some && Places.Trust(some.place) == 0 && best.Word >= 2.4 && best.Solid >= 2;
        found.Certain = proven && (place == null || weak || best.Learned || both || best.Proofs.ContainsKey(ProofKind.Code));
        // OCR: the total has one digit wrong, and two equations agree on the value that differs from it by just that digit.
        if (!s.Exact && !proven && best.Word >= 2.4 && best.Solid == 0 && !s.Habit.Unsure)
        {
            var fits = math.Agreed().Where(v => OneDigit(v, best.Value)).Distinct().ToList();
            if (fits.Count == 1) { found.Value = fits[0]; found.Certain = true; found.Why = "one digit repaired: items and payment agree"; return found; }
        }
        if (found.Certain || place is not { } known || Places.Trust(known.place) is var trust && trust == 0) return found;
        // «3» on a paper of «1.5» and «0.75»: the owner says that it is money.
        if (!all.TryGetValue(known.amount.Units, out var there) && trust < 3) return found;
        there ??= new Candidate { Value = known.amount.Units, At = { known.amount }, Word = Word(known.amount) };

        // A place believed by itself (shown by the owner, or right on paper after paper): it stands unless the arithmetic
        // of this paper says otherwise. When that arithmetic goes on from it («TOTAL 10.00, DISCOUNT 1.00, NET 9.00»), its end counts.
        bool sure = trust == 3 && there.Word >= 2.4 && there.Solid >= 1 && !Leads(math, there.Value, best.Value);
        if (proven && best != there && !sure)
        {
            found.Certain = Leads(math, there.Value, best.Value) && best.Word > 0;
            return found;
        }
        // Why the place alone is not enough today, null when it is.
        string? doubt = null;
        void Doubt(bool when, string why) { if (when) doubt ??= why; }
        Doubt(s.Habit.Unsure, "how this paper prints money is not clear");
        Doubt(Torn(s, there, order, math), "two totals that do not agree");
        Doubt(Nothing(s, there, trust == 3), "nothing is payable");
        Doubt(there.Step && !sure, "a step to a later total");
        Doubt(math.PaidOther(there.Value), "another amount was paid");
        Doubt(math.TakenFrom(there.Value), "something was taken off it");
        Doubt(Factor(s, known.amount), "a price, not what the row costs");
        // OCR: the amount must also stand on another row, or in an equation.
        Doubt(!s.Exact && !known.amount.Token.Sure && there.Solid == 0 && there.At.Where(a => a.Row > math.ItemsEnd).Select(a => a.Row).Distinct().Count() < 2, "a digit that was not clear");
        Doubt(!sure && order.Any(c => c != there && !c.Step && (c.Solid >= 2 || c.Solid >= 1 && c.Word >= 2.4 && (trust < 3 || there.Solid == 0))), "another amount has sums of its own");
        if (trust < 3) Doubt(Word(known.amount) < 0 || there.Solid == 0 && (math.Loose(there.Value) || known.amount.Role is Role.Paid or Role.Cash or Role.Card && s.Amounts.Any(a => a.Money && a.Units > 0 && a.Units != there.Value)), "its word says no total");
        // The best guess of the papers before, and a total's word further down with another amount.
        if (trust < 3) Doubt(order.Any(c => c != there && !c.Step && c.At.Any(a => Word(a) >= 2.4 && a.Row > known.amount.Row)), "a total's word further down");
        // The owner showed a row that says no total, and today a total's word stands under it with another amount; or its amount
        // always stood on another row too, and today it does not: something was added or taken off between them.
        if (trust == 3 && Word(known.amount) < 1.4 && there.Solid == 0)
        {
            Doubt(order.Any(c => c != there && c.At.Any(a => Word(a) >= 2.4 && !a.Borrowed && a.Row > known.amount.Row)), "a total's word further down");
            Doubt(known.place.Twin && there.At.Select(a => a.Row).Distinct().Count() < 2, "it stood on two rows before");
        }
        // «نقدا 25.00, الباقي 11.87»: the day the owner showed this row, the customer had the exact money.
        bool Given(Amount a) => a.Role is Role.Paid or Role.Cash || s.Hits[a.Row].Any(h => h.Role is Role.Paid or Role.Cash);
        Doubt(there.At.All(Given) && s.Amounts.Any(a => a.Money && a.Units > 0 && a.Row > known.amount.Row && a.Units != there.Value), "money given, and some given back");
        // A picture's subtotal above it is larger, and nothing printed took anything off: a digit of the total was lost («١٠٨٧٦», then «١٨٧٦»).
        Doubt(!s.Exact && there.Solid < 2 && s.Amounts.Any(a => a.Money && a.Role == Role.Sub && !a.Borrowed && !a.Negative && a.Row > math.ItemsEnd && a.Units > there.Value && !Leads(math, a.Units, there.Value)), "the subtotal is larger");
        // Only its place speaks for it: then nothing larger stands on the paper but what was paid.
        if ((trust < 3 || !Places.Worded(known.place.Key)) && there.Solid == 0) Doubt(order.Any(c => c.Value > there.Value && !c.Step && !c.At.All(a => a.Role is Role.Paid or Role.Cash or Role.Card)), "something larger on the paper");
        // Never against the exact sum of the items, printed under them.
        Doubt(there.Solid == 0 && order.Any(c => c != there && !c.Step && c.Proofs.TryGetValue(ProofKind.Items, out var q) && q.Plain && c.At.Any(a => a.Row > math.ItemsEnd || math.Foot < 0)), "the items give another sum");
        // A row without words is told only by its place: nothing else on the paper may look like the total.
        if (!Places.Worded(known.place.Key)) Doubt((there.Solid == 0 || trust < 3) && Rival(order, there), "a row without words, and a rival");
        found.Value = there.Value;
        found.Best = there;
        found.Row = known.amount.Token.PageRow;
        found.SheetRow = known.amount.Row;
        found.Certain = doubt == null;
        found.Why = trust == 3 ? "the place the shop showed" : trust == 2 ? "the place of the proven totals" : "the same place on paper after paper";
        if (doubt != null) found.Why += "; " + doubt;
        return found;
    }

    /// <summary>The charges printed on the paper lead from one value to the other.</summary>
    static bool Leads(Arithmetic math, long from, long to)
    {
        for (int i = 0; i < 5 && math.Steps.TryGetValue(from, out var next); i++) { if (next.to == to) return true; from = next.to; }
        return false;
    }

    /// <summary>A weight or a price of a row that says itself what it costs.</summary>
    static bool Factor(Sheet s, Amount a) => s.Costs(a.Row) is { } c && c.Units != a.Units;

    static bool OneDigit(long a, long b)
    {
        string x = a.ToString(CultureInfo.InvariantCulture), y = b.ToString(CultureInfo.InvariantCulture);
        return x.Length == y.Length && x.Zip(y, (p, q) => p != q).Count(d => d) == 1;
    }

    internal static double Word(Amount a)
    {
        double w = a.Role switch
        {
            Role.Grand => 3, Role.Total => 2.5, Role.Net => 1.5, Role.Amount => 1.5, Role.None => 0, Role.Paid or Role.Cash or Role.Card => 0.3,
            Role.Sub => -0.5, _ => -3,
        };
        return a.Borrowed && w > 0 ? w * 0.5 : w;
    }

    /// <summary>
    /// A total of zero under this one: a discount took it all, nothing is payable. «BALANCE DUE 0.00» under what was paid is
    /// only the end of a sale.
    /// </summary>
    static bool Nothing(Sheet s, Candidate c, bool shown = false)
    {
        int row = c.At.Min(x => x.Row);
        if (s.Amounts.Any(a => a.Role == Role.Discount && a.Units == c.Value) && s.Amounts.Any(a => a.Units == 0 && a.Row > row && a.Role is Role.Grand or Role.Total or Role.Net or Role.Paid or Role.Cash or Role.Card or Role.Balance)) return true;
        // The owner knows his «0.000 to collect» under what was paid before.
        if (shown) return false;
        return s.Amounts.Any(a => a.Units == 0 && a.Role is Role.Grand or Role.Total or Role.Net && !a.Borrowed && a.Row > row
            && !s.Amounts.Any(p => p.Units > 0 && p.Role is Role.Paid or Role.Cash or Role.Card && p.Row > row && p.Row < a.Row));
    }

    /// <summary>
    /// One equation is too little when the total's row holds a piece of another number («142 60» read by OCR for 142.60,
    /// «3,500 LBP 1٬82» cut by the print path), or when a subtotal is larger than it and nothing was taken off.
    /// </summary>
    static bool Doubtful(Sheet s, Arithmetic math, Candidate best) =>
        best.At.Any(a => Word(a) >= 2.4 && s.Numbers[a.Row].Any(b => b != a && !b.Money && !b.Token.Unit && b.Role != Role.Qty && (b.Token.Text.IndexOfAny(PageText.Seps) > 0 || !s.Clean && Math.Abs(b.At - a.At) == 1)))
        // A picture's item row taken for the total: rows of larger amounts without a word still follow it.
        || !s.Exact && best.At.Max(a => a.Row) is var last && s.Amounts.Where(a => a.Money && a.Row > last && a.Role == Role.None && a.Units > best.Value).Select(a => a.Row).Distinct().Count() >= 3
        || s.Amounts.Any(a => a.Money && a.Role == Role.Sub && !a.Borrowed && !a.Negative && a.Row > math.ItemsEnd && a.Units > best.Value && !Leads(math, a.Units, best.Value))
            // (A discount that was not read well stands between them, and the money given less the change is the total to the last digit.)
            && !(best.Proofs.TryGetValue(ProofKind.Pay, out var pay) && pay.Plain && pay.Why.Contains("less change") && s.Amounts.Any(a => a.Role == Role.Discount && a.Row > math.ItemsEnd));

    /// <summary>
    /// A picture whose words under the total were lost («الخسم 13585, .. 122300, الباقي 35» under 135850): one amount below, taken off, gives
    /// another amount below or what was paid less the change. Then the total is not what the customer pays.
    /// </summary>
    static bool Lowered(Sheet s, Candidate best)
    {
        int row = best.At.Max(a => a.Row);
        var below = s.Amounts.Where(a => a.Money && a.Units > 0 && a.Row > row).ToList();
        foreach (var x in below)
        {
            if (x.Units >= best.Value || x.Role is Role.Tax or Role.Net or Role.Paid or Role.Cash or Role.Card or Role.Change) continue;
            long rest = best.Value - x.Units;
            if (below.Any(a => a != x && a.Role is not (Role.Tax or Role.Net) && (a.Units == rest || a.Units > rest && below.Any(b => b.Row > a.Row && a.Units - b.Units == rest)))) return true;
        }
        return false;
    }

    /// <summary>A worded total above it and the next amount below it add up to it: it is the customer's money, and they are the price and the change.</summary>
    static bool Given(Sheet s, Candidate best)
    {
        int row = best.At.Max(a => a.Row);
        var change = s.Amounts.Where(a => a.Money && a.Units > 0 && a.Row > row).OrderBy(a => a.Row).FirstOrDefault();
        return change != null && change.Role is not (Role.Tax or Role.Net) && s.Amounts.Any(a => a.Money && a.Row < row && Word(a) >= 1.4 && a.Units != change.Units && a.Units + change.Units == best.Value);
    }

    /// <summary>Another amount with an equation of its own. (The net and the tax beside it in a table's last row are none.)</summary>
    static bool Rival(List<Candidate> order, Candidate best) =>
        order.Any(c => c != best && !c.Step && !c.At.All(a => best.At.Any(b => b.Row == a.Row)) && c.Proofs.Values.Any(p => p.Kind is ProofKind.Items or ProofKind.Foot or ProofKind.Pay && (p.Plain || p.Strength >= Enough)));

    /// <summary>A subtotal is printed and nothing after it: no total, no payment. The paper was cut, or is no sale.</summary>
    static bool Cut(Sheet s, Candidate best) =>
        best.At.Any(a => a.Role == Role.Sub && !a.Borrowed) && !s.Amounts.Any(a => a.Role is Role.Grand or Role.Total or Role.Net or Role.Amount or Role.Paid or Role.Cash or Role.Card or Role.Change);

    /// <summary>
    /// «الإجمالي الصافي 82.06» and under it «المبلغ النهائي 83.06»: two rows, each with the word of what is to be paid, near each
    /// other and unlike, and nothing on the paper leads from one to the other. Which of them the customer paid is not for a reader to say.
    /// </summary>
    static bool Torn(Sheet s, Candidate best, List<Candidate> order, Arithmetic math)
    {
        var mine = best.At.Where(a => a.Role is Role.Grand or Role.Total or Role.Net or Role.Amount && !a.Borrowed).ToList();
        // The same words twice, one row under the other, with two amounts («المبدغ النهائي 13.975» and «14.975»), whether they were read well or not.
        foreach (var a in best.At.Where(a => a.Row > math.ItemsEnd))
            foreach (int near in new[] { a.Row - 1, a.Row + 1 })
                if (near >= 0 && near < s.Rows.Count && s.Rows[near].Static is { Length: >= 5 } words && words == s.Rows[a.Row].Static && s.Amounts.Where(x => x.Row == near && x.Money).ToList() is { Count: 1 } one && one[0].Units != best.Value && one[0].Units > 0) return true;
        if (mine.Count == 0) return false;
        // (A tax, a discount or a rounding explains the other one only when it is printed.)
        bool charged = s.Amounts.Any(a => a.Role is Role.Tax or Role.Discount or Role.Service or Role.Round && a.Units != 0 && a.Row > math.ItemsEnd);
        foreach (var c in order)
        {
            if (c == best || c.Step && charged || (c.Value * 2 < best.Value || best.Value * 2 < c.Value) && Math.Abs(c.Value - best.Value) > 5000) continue;
            // (A picture: under the total a row whose word was not read whole, with an amount a little off: «المبدغ النهائي 223.62» under 222.62.)
            var other = c.At.Where(a => a.Role == Role.Grand && !a.Borrowed || !s.Exact && a.Role is Role.None or Role.Total or Role.Net or Role.Amount && a.Row > mine.Max(x => x.Row) && Math.Abs(c.Value - best.Value) <= Math.Max(1000, best.Value / 50)
                && s.Rows[a.Row].Tokens.Any(t => Lexicon.Final(t) || t.Canon is "مبلغ" or "amount") && !s.Rows[a.Row].Tokens.All(Lexicon.Spelled)).ToList();
            if (other.Count == 0 || charged && (Leads(math, c.Value, best.Value) || Leads(math, best.Value, c.Value)) || math.Converted(best.Value, c.Value)) continue;
            // «TOTAL 12.37, TO PAY 12.35»: the later row is the rounder one.
            if (Math.Abs(c.Value - best.Value) <= s.Grid && other.Max(a => a.Row) is var at && mine.Max(a => a.Row) is var own && at != own && (at > own ? Round(c.Value) > Round(best.Value) : Round(best.Value) > Round(c.Value))) continue;
            return true;
        }
        return false;
    }

    /// <summary>The largest step of money that gives this value.</summary>
    static long Round(long v) => new long[] { 1_000_000, 500_000, 250_000, 100_000, 50_000, 10_000, 5_000, 1000, 500, 250, 100, 50, 10, 5 }.FirstOrDefault(u => v % u == 0);

    static bool Certain(Candidate best, List<Candidate> order, Arithmetic math, Sheet s)
    {
        if (s.Habit.Unsure || best.Step) return false;
        // A code that says the amount proves it on a paper that shows it as one: under a word, twice, or with a sum. A code alone makes no sale.
        if (best.Proofs.ContainsKey(ProofKind.Code) && (best.Word >= 1.4 || best.Solid >= 2 || best.At.Select(a => a.Row).Distinct().Count() >= 2)) return true;
        // «TOTAL  3 | 600» with no header: 3.600 or 600? Only an amount that also stands alone is sure.
        if (s.Habit.Decimals == 0 && best.At.All(a => Word(a) < 2.4 || Coins.Beside(s, a) != null) && best.At.Any(a => Coins.Beside(s, a) != null) && !best.At.Any(a => a.Row > math.ItemsEnd && Coins.Beside(s, a) == null)) return false;
        bool word = best.Word >= 2.4;
        int plain = best.Proofs.Values.Count(p => p.Plain && p.Kind != ProofKind.Repeat);
        // What makes it certain: an equation and a word, two equations that do not depend on each other, or an equation
        // and the learned place. Round amounts make every equation weak («20.000 + 20.000»): then two plain ones.
        // A vague word («net», «amount») counts when no other row of the paper claims to be a total.
        if (!word && best.Word >= 1.4 && plain >= 1 && !order.Any(c => c != best && !c.Step && c.At.Any(a => a.Row > math.ItemsEnd && a.Role is Role.Grand or Role.Total or Role.Net or Role.Amount or Role.Sub))) word = true;
        // «4 x 0.46 = 1.84», then 1.84 as the subtotal, the total and what was paid: one small thing bought, and each row says so.
        bool single = s.Exact && best.Word >= 1.4 && best.Proofs.ContainsKey(ProofKind.Items) && best.Proofs.ContainsKey(ProofKind.Pay) && best.At.Select(a => a.Row).Distinct().Count() >= 3
            && best.At.Any(a => a.Row <= math.ItemsEnd && s.Costs(a.Row)?.Units == best.Value) && !order.Any(c => c != best && c.At.Any(a => a.Row > math.ItemsEnd && a.Role is not (Role.Change or Role.Points or Role.Debt or Role.Balance)));
        if (!(single || best.Solid >= 1 && (word || best.Learned) || word && plain >= 2 || best.Solid >= 2 && best.Proven >= 2.2)) return false;
        if (best.Solid < 2 && Doubtful(s, math, best)) return false;
        bool paid = best.Proofs.TryGetValue(ProofKind.Pay, out var pay) && (pay.Strength >= Enough || pay.Plain);
        if (!paid && (math.Bare.Contains(best.Value) || math.Loose(best.Value) || math.PaidOther(best.Value))) return false;
        // Without a word, a payment under its own word must agree.
        if (!word && best.Word < 1.4 && !paid && s.Amounts.Any(a => a.Money && a.Units > 0 && !a.Negative && a.Role is Role.Paid or Role.Cash or Role.Card)) return false;
        if (!paid && math.TakenFrom(best.Value)) return false;
        if (!paid && !s.Exact && Lowered(s, best)) return false;
        // A picture's discount under it, and its words below were lost: what is payable was not read.
        if (!paid && !s.Exact && s.Amounts.Any(a => a.Money && a.Role == Role.Discount && a.Units != 0 && a.Row > best.At.Max(x => x.Row))) return false;
        // «المبلغ النهائي 12.189 | للدفوع 13.000 | الباقي 0.811»: the word of what was paid was misread.
        if (!s.Exact && Given(s, best)) return false;
        // «٨٥١٠٠٠٠» beside «٩٧٠١٫٤٠»: a picture's mark was lost, the zeros after it were not.
        if (!s.Exact && (s.Habit.Decimals is 2 or 3) && best.At.All(a => a.Decimals == 0 && a.Token.Text.Length >= s.Habit.Decimals + 3 && a.Token.Text.EndsWith(new string('0', s.Habit.Decimals), StringComparison.Ordinal))) return false;
        // «٤٦١  ١٥»: the mark between the thousands was lost, and the number fell in two. Each row of it did so.
        if (!s.Exact && best.At.All(a => a.Token.Text.Length == 3 && a.Token.Text.All(char.IsDigit) && s.Rows[a.Row].Tokens.Any(t => t != a.Token && t.Kind == TokenKind.Number && t.Text.Length <= 3 && t.Text.All(char.IsDigit)))) return false;
        // «OFFER 100% -4.000, BALANCE DUE 0.000»: nothing is payable.
        if (Nothing(s, best)) return false;
        // No word, and another amount with an equation of its own («OLD 20.000, NEW 25.000»): either may be it.
        if (!word && best.Word < 1.4 && !(best.Proofs.ContainsKey(ProofKind.Items) && paid && pay!.Why.Contains("change")) && Rival(order, best)) return false;
        int row = best.At.Where(a => Word(a) >= 2.4).Select(a => a.Row).DefaultIfEmpty(best.At.Min(a => a.Row)).Min();
        foreach (var c in order)
        {
            if (c == best || c.Step || c.Word < 2.4 || c.Value * 2 < best.Value && math.TaxOf(c.Value, best.Value) || c.Solid == 0 && math.Converted(best.Value, c.Value)) continue;
            // Another total with a proof of its own, or a total word further down that nothing explains: a guess.
            if (c.Solid >= 1 || !(paid && best.Solid >= 2) && c.At.Any(a => Word(a) >= 2.4 && a.Row > row)) return false;
        }
        return true;
    }
}
