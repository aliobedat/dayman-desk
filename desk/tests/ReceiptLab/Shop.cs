using System.Globalization;
using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.ReceiptLab;

/// <summary>What a paper really is. Only a Sale may get a QR.</summary>
public enum Kind { Sale, Refund, Report, Kitchen, PreBill, Quote, CardSlip, Note }

/// <summary>What a careful human reads on the paper.</summary>
public sealed class Truth
{
    public Kind Kind;
    public decimal Total;
    /// <summary>The printed invoice number, then the shorter forms a human may give for it (INV-00123: 00123, 123). Empty: none printed.</summary>
    public List<string> Numbers = new();
    /// <summary>The sale behind the paper: a reprint has the same one.</summary>
    public int SaleId;
    /// <summary>The time printed on it, and how much of it is printed.</summary>
    public DateTime Time;
    public bool HasDate, HasTime;
    public bool Reprint;
    /// <summary>Its printed day is not today.</summary>
    public bool Old;
    /// <summary>Everything that tells this sale from another on paper; two papers with the same one cannot be told apart.</summary>
    public string Content = "";
    /// <summary>Set when a human cannot know either: only "unsure" is right, and being sure is not counted as wrong.</summary>
    public string? Unfair;
}

public sealed class Paper
{
    public Sheet Sheet = null!;
    public ReceiptPage Page = null!;
    public Truth Truth = null!;
    public Style Style = null!;
    /// <summary>The PC's clock when it was printed.</summary>
    public DateTime Now;
    /// <summary>The file of its picture (Pictures).</summary>
    public string Name = "";
}

public sealed class Extra { public string Name = ""; public decimal? Price; }

public sealed class Item
{
    public string Name = "", Code = "";
    public decimal Qty = 1;
    public bool Weighed, Void;
    public decimal Price, Gross, Off, Rate;
    public List<Extra> Extras = new();
    /// <summary>What the line adds to the sum, its priced extras not included.</summary>
    public decimal Net => Gross - Off;
}

public sealed record TaxLine(decimal Rate, decimal Net, decimal Tax);

public sealed class Sale
{
    public int Id, Seq, Order, Covers, Pieces;
    public long Trans;
    public DateTime Time;
    public List<Item> Items = new();
    public decimal Sub, Off, Service, Delivery, Stamp, Round, Total, Change;
    public decimal? OffPercent;
    public List<TaxLine> Taxes = new();
    public List<(string how, decimal amount)> Paid = new();
    public string Table = "", Member = "", Number = "", Extra = "";
    public Sale? Of;
    public decimal Tax => Taxes.Sum(t => t.Tax);
    public decimal Net => Taxes.Sum(t => t.Net);
}

/// <summary>What a shop sells and how it adds up.</summary>
public sealed class Pricing
{
    public Goods.Good[] Goods = Array.Empty<Goods.Good>();
    public decimal[] Prices = Array.Empty<decimal>();
    /// <summary>A handful of round prices (1.000, 2.000, 0.500), where many amounts are equal by accident.</summary>
    public bool Few;
    public bool TaxIncluded = true;
    /// <summary>Rates in percent, one per good by its index.</summary>
    public decimal[] Rates = Array.Empty<decimal>();
    /// <summary>One tax printed as two equal halves (India: CGST and SGST).</summary>
    public bool Halves;
    public decimal ServicePercent, Stamp;
    public double OffP, LineOffP, DeliveryP, ExtraP, WeighP = 0.8, VoidP, FreeP, QtyP = 0.3;
    /// <summary>The smallest coin of a cash payment: 0.05.</summary>
    public decimal Coin;
    public int Min = 1, Max = 8;
    public double SingleP = 0.2;
    public decimal[] Notes = { 1, 5, 10, 20, 50 };
}

/// <summary>How often this printer prints anything but a new sale.</summary>
public sealed class Traffic
{
    public double Reprint = 0.04, OldReprint = 0.012, Refund = 0.03, Report = 0.015, Quote = 0.004, Note = 0.012, Twin = 0.05, Zero = 0.006, PreBill = 0.004, Slip = 0.004, Kitchen = 0.004;
    /// <summary>The kitchen ticket, the pre-bill or the card slip of each sale come out of the same printer.</summary>
    public bool KitchenToo, PreBillToo, SlipToo;
    public int GapMinutes = 9;
}

public enum NoForm { Plain, Padded, Prefix, DateCode, TillPrefix, YearSlash, Random }

/// <summary>How the invoice numbers of a shop look and grow.</summary>
public sealed class Numbering
{
    public NoForm Form;
    public int Pad = 6, Next = 1, StepMax = 1;
    public string Prefix = "";
    /// <summary>Starts again at 1 every day.</summary>
    public bool Daily;

    public string Text(int seq, DateTime t) => Form switch
    {
        NoForm.Padded => seq.ToString().PadLeft(Pad, '0'),
        NoForm.Prefix => Prefix + seq.ToString().PadLeft(Pad, '0'),
        NoForm.DateCode => t.ToString(Prefix, CultureInfo.InvariantCulture) + seq.ToString().PadLeft(4, '0'),
        NoForm.TillPrefix => Prefix + seq.ToString().PadLeft(Pad, '0'),
        NoForm.YearSlash => t.Year + "/" + seq,
        NoForm.Random => Scramble(seq),
        _ => seq.ToString(),
    };

    /// <summary>A number that does not grow: eight letters and digits that look like chance.</summary>
    string Scramble(int seq)
    {
        const string abc = "0123456789ABCDEFGHJKLMNPQRSTVWXYZ";
        ulong x = (ulong)seq * 0x9E3779B97F4A7C15UL ^ (ulong)(Prefix.Length + 7) * 0xD1B54A32D192ED03UL;
        var c = new char[8];
        for (int i = 0; i < 8; i++) { x ^= x >> 29; x *= 0xBF58476D1CE4E5B9UL; c[i] = abc[(int)(x >> 40) % 33 < 0 ? 0 : (int)((x >> 40) % 33)]; }
        c[2] = (char)('0' + x % 10); // never letters only
        return new string(c);
    }

    /// <summary>The number as printed and the shorter forms a human may type for it.</summary>
    public List<string> Forms(string printed, int seq)
    {
        var o = new List<string> { printed };
        if (Form == NoForm.Prefix && Prefix.Any(char.IsLetter) && !Prefix.Any(char.IsDigit)) o.Add(seq.ToString().PadLeft(Pad, '0'));
        if (Form == NoForm.YearSlash) o.Add(seq.ToString());
        return o;
    }
}

/// <summary>One till with its own fixed template. Prints the papers of its day in order, each with its truth.</summary>
public abstract class Shop
{
    /// <summary>What a sheet is besides a plain new sale.</summary>
    public enum Mark { None, Copy, Refund, PreBill, Quote }

    protected Shop(int seed, string family, Country country, double noise, Way? way, string? langs = null, bool latinDigits = false)
    {
        Seed = seed;
        Family = family;
        R = new Rnd(unchecked(seed * 7919 + 13));
        T = new Rnd(unchecked(seed * 104729 + 71));
        // The way of arrival first: some ways decide what the template may print.
        var probe = (langs ?? country.Langs).Split('|').SelectMany(l => l.Split('+')).Any(l => Words.Of(l, "total").Any(c => c > 0x24F));
        Path = Path.Draw(R, probe, noise, way);
        bool lost = Path.Way is Way.Garbled or Way.GarbledRuns;
        S = new Style(country, R, latinDigits || lost, langs);
        if (lost)
        {
            // Digits stay whole, so the currency must be readable or not needed.
            if (S.M.Cur.Any(c => c > 0x24F)) S.M.Cur = country.Cur;
            if (S.M.Point == "٫") S.M.Point = ".";
        }
        Clock = new DateTime(2026, 1, 1).AddDays(R.Int(0, 500)).AddHours(R.Int(8, 15)).AddMinutes(R.Int(0, 59));
        No = new Numbering();
        P = new Pricing();
        Has = new Traffic();
    }

    public int Seed { get; }
    public string Family { get; }
    public Style S { get; }
    public Path Path { get; }
    /// <summary>What is special about the template, for the bench's tables.</summary>
    public List<string> Features { get; } = new();
    public string Country => S.C.Iso;

    /// <summary>Chances of the template (drawn once) and of the day (drawn per paper).</summary>
    protected readonly Rnd R, T;
    protected Numbering No;
    protected Pricing P;
    protected Traffic Has;
    protected DateTime Clock;
    /// <summary>The columns of the paper.</summary>
    protected int W = 42;
    /// <summary>A sale's paper prints its day, its time, its number.</summary>
    protected bool DatePrinted = true, TimePrinted = true, NumberPrinted = true;
    protected bool RefundNegative = true;

    MoneyStyle M => S.M;
    readonly Queue<(Kind kind, Sale sale, Mark mark, bool again)> _queue = new();
    readonly List<Sale> _today = new(), _before = new();
    int _ids, _order, _zNo;
    long _trans;
    bool _opened;

    // ---------- the day ----------

    /// <summary>The shop's clock; NotBefore moves it on (two programs share one printer and one PC).</summary>
    public DateTime Now => Clock;
    public void StartAt(DateTime t) => Clock = t;
    public void NotBefore(DateTime t)
    {
        if (t <= Clock) return;
        if (_opened && t.Date > Clock.Date) NewDay();
        Clock = t;
    }

    public virtual Paper Next()
    {
        if (!_opened) Open();
        if (_queue.Count == 0) Plan();
        var (kind, sale, mark, again) = _queue.Dequeue();
        var s = new Sheet(W, S.Rtl);
        switch (kind)
        {
            case Kind.Report: DrawReport(s, T.P(0.7)); break;
            case Kind.Kitchen: DrawKitchen(s, sale); break;
            case Kind.CardSlip: DrawSlip(s, sale); break;
            case Kind.Note: DrawNote(s); break;
            default: DrawSale(s, sale, mark); break;
        }
        var now = Clock.AddSeconds(T.Int(0, 20));
        var truth = new Truth
        {
            Kind = kind, SaleId = sale.Id, Total = sale.Total, Time = sale.Time, HasDate = DatePrinted, HasTime = TimePrinted,
            Reprint = again, Old = again && DatePrinted && sale.Time.Date != now.Date,
        };
        if (kind == Kind.Sale)
        {
            if (NumberPrinted) truth.Numbers = Forms(sale);
            truth.Content = NumberPrinted ? sale.Number : Told(sale);
            truth.Unfair = Unfair(sale);
        }
        return new Paper { Sheet = s, Truth = truth, Style = S, Now = now, Page = Arrival.Make(s, Path, T) };
    }

    /// <summary>The numbers a human may give for this sale.</summary>
    protected virtual List<string> Forms(Sale x) => No.Forms(x.Number, x.Seq);
    protected virtual string? Unfair(Sale x) => null;

    /// <summary>All that a paper without a number says about its sale.</summary>
    string Told(Sale x) => string.Join(";", x.Items.Select(i => i.Name + i.Qty + i.Gross)) + "|" + x.Total + "|" + x.Table + "|" +
        (DatePrinted ? x.Time.ToString("yyMMdd") : "") + (TimePrinted ? x.Time.ToString("HHmm") : "");

    void Open()
    {
        _opened = true;
        _order = No.Daily ? 0 : T.Int(0, 60);
        _trans = T.Int(10_000, 900_000_000);
        _zNo = T.Int(3, 900);
        // Yesterday's last sales: a till in use before Desk came.
        var now = Clock;
        Clock = Clock.Date.AddDays(-1).AddHours(20);
        for (int i = 0; i < 4; i++) { Clock = Clock.AddMinutes(T.Int(2, 20)); _before.Add(NewSale()); }
        Clock = now;
        NewDay();
        if (No.Daily) { int skip = T.Int(0, 40); No.Next += skip; _order = skip; }
    }

    void NewDay()
    {
        if (No.Daily || No.Form == NoForm.DateCode) No.Next = 1;
        _order = 0;
        _before.AddRange(_today);
        if (_before.Count > 8) _before.RemoveRange(0, _before.Count - 8);
        _today.Clear();
    }

    void Plan()
    {
        Clock = Clock.AddMinutes(T.Int(1, Math.Max(1, Has.GapMinutes))).AddSeconds(T.Int(0, 50));
        if (Clock.Hour >= 22)
        {
            if (T.P(0.6)) _queue.Enqueue((Kind.Report, new Sale { Time = Clock }, Mark.None, false));
            if (_queue.Count > 0) return;
            NewDay();
            Clock = Clock.Date.AddDays(1).AddHours(T.Int(8, 11)).AddMinutes(T.Int(0, 59));
        }
        bool lost = Path.Way is Way.Garbled or Way.GarbledRuns; // letters lost: a paper told from a sale by a word only is not fair
        double k = T.Real(0, 1);
        bool In(double p) { bool hit = k >= 0 && k < p; k -= p; return hit; }
        if (In(Has.Reprint) && _today.Count > 0) { _queue.Enqueue((Kind.Sale, _today[^Math.Min(_today.Count, T.Of(1, 1, 1, 2, 3))], Mark.Copy, true)); return; }
        if (In(Has.OldReprint) && DatePrinted && _before.Count > 0) { _queue.Enqueue((Kind.Sale, T.Pick(_before), Mark.Copy, true)); return; }
        if (In(Has.Refund) && _today.Count + _before.Count > 0 && (!lost || RefundNegative)) { _queue.Enqueue((Kind.Refund, RefundOf(T.Pick(_today.Count > 0 ? _today : _before)), Mark.Refund, false)); return; }
        if (In(Has.Report)) { _queue.Enqueue((Kind.Report, new Sale { Time = Clock }, Mark.None, false)); return; }
        if (In(Has.Note)) { _queue.Enqueue((Kind.Note, new Sale { Time = Clock }, Mark.None, false)); return; }
        if (In(Has.Quote) && !lost) { _queue.Enqueue((Kind.Quote, NewSale(numbered: false), Mark.Quote, false)); return; }
        if (In(Has.PreBill) && !lost) { _queue.Enqueue((Kind.PreBill, NewSale(numbered: false), Mark.PreBill, false)); return; }
        if (In(Has.Kitchen)) { _queue.Enqueue((Kind.Kitchen, NewSale(numbered: false), Mark.None, false)); return; }
        if (In(Has.Slip)) { _queue.Enqueue((Kind.CardSlip, NewSale(numbered: false), Mark.None, false)); return; }
        // A new sale, sometimes with the very basket of the one before.
        var x = NewSale(_today.Count > 0 && T.P(Has.Twin) ? _today[^1] : null);
        _today.Add(x);
        if (Has.KitchenToo) _queue.Enqueue((Kind.Kitchen, x, Mark.None, false));
        if (Has.PreBillToo && !lost && T.P(0.5)) _queue.Enqueue((Kind.PreBill, x, Mark.PreBill, false));
        _queue.Enqueue((Kind.Sale, x, Mark.None, false));
        if (Has.SlipToo && x.Paid.Any(p => p.how == "card")) _queue.Enqueue((Kind.CardSlip, x, Mark.None, false));
    }

    // ---------- one sale ----------

    /// <summary>Goods of a trade with this shop's own prices.</summary>
    protected void Stock(string trade, bool few)
    {
        P.Goods = Goods.Of(S.Lang, trade);
        P.Few = few;
        if (few)
        {
            decimal u = (decimal)S.C.Few;
            var some = new[] { u, 2 * u, u / 2, 3 * u, 1.5m * u, 5 * u, 2.5m * u, 4 * u }.Where(p => p == M.Round(p)).ToArray();
            P.Prices = P.Goods.Select(_ => some[Math.Min(R.Int(0, some.Length - 1), R.Int(0, some.Length - 1))]).ToArray();
            P.WeighP = 0;
        }
        else
        {
            double step = R.Pick(S.C.Steps), level = R.Real(0.7, 1.5);
            bool nines = M.Dec == 2 && step < 0.06 && R.P(0.5);
            P.Prices = P.Goods.Select(g =>
            {
                decimal p = S.Price(g.Price * level, step);
                return nines && p >= 1 ? Math.Floor(p) + R.Of(0.99m, 0.99m, 0.49m, 0.95m) : p;
            }).ToArray();
        }
    }

    protected virtual string CodeOf(int good) => "";

    protected Sale NewSale(Sale? like = null, bool numbered = true)
    {
        var x = new Sale { Id = ++_ids, Time = Clock, Covers = T.Int(1, 6), Table = T.Int(1, 40).ToString(), Member = T.Int(1000, 99999).ToString() };
        x.Order = ++_order;
        _trans += T.Int(1, 900);
        x.Trans = _trans;
        if (numbered)
        {
            x.Seq = No.Next;
            No.Next += T.Int(1, No.StepMax);
            x.Number = No.Text(x.Seq, x.Time);
        }
        if (like != null) x.Items = like.Items;
        else Fill(x);
        AddUp(x, like);
        return x;
    }

    void Fill(Sale x)
    {
        int n = T.P(P.SingleP) ? 1 : T.Int(P.Min, Math.Max(P.Min, T.P(0.7) ? (P.Min + P.Max) / 2 : P.Max));
        for (int k = 0; k < n; k++)
        {
            int g = T.Int(0, P.Goods.Length - 1);
            var good = P.Goods[g];
            var it = new Item { Name = good.Name, Code = CodeOf(g), Price = P.Prices[g], Rate = P.Rates.Length == 0 ? 0 : P.Rates[g % P.Rates.Length] };
            if (good.ByWeight && T.P(P.WeighP)) { it.Weighed = true; it.Qty = Math.Round((decimal)T.Real(0.12, 2.6), 3); }
            else it.Qty = T.P(P.QtyP) ? T.Of(2, 2, 2, 3, 3, 4, 5, 6, 10, 12) : 1;
            if (T.P(P.FreeP)) it.Price = 0;
            it.Gross = M.Round(it.Price * it.Qty);
            if (it.Gross > 0 && T.P(P.LineOffP)) it.Off = M.Round(it.Gross * T.Of(0.1m, 0.2m, 0.25m, 0.5m));
            if (T.P(P.ExtraP))
                for (int e = T.Int(1, 2); e > 0; e--)
                    it.Extras.Add(new Extra { Name = T.Word(Goods.Extras(S.Lang)), Price = T.P(0.4) ? T.Pick(P.Prices.Where(p => p > 0).OrderBy(p => p).Take(3).ToArray()) : null });
            x.Items.Add(it);
            if (T.P(P.VoidP) && k + 1 < n) x.Items.Add(new Item { Name = it.Name, Code = it.Code, Qty = it.Qty, Weighed = it.Weighed, Price = it.Price, Gross = -it.Gross, Off = -it.Off, Rate = it.Rate, Void = true });
        }
    }

    /// <summary>Everything under the items, from the shop's own habits.</summary>
    protected virtual void AddUp(Sale x, Sale? like)
    {
        x.Pieces = (int)x.Items.Sum(i => i.Void ? (i.Weighed ? -1 : -i.Qty) : i.Weighed ? 1 : i.Qty);
        var byRate = x.Items.SelectMany(i => new[] { (i.Rate, v: i.Net) }.Concat(i.Extras.Select(e => (i.Rate, v: e.Price ?? 0)))).GroupBy(q => q.Rate).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(q => q.v));
        x.Sub = byRate.Values.Sum();
        if (like != null) { x.Off = like.Off; x.OffPercent = like.OffPercent; x.Delivery = like.Delivery; }
        else
        {
            if (T.P(Has.Zero)) { x.Off = x.Sub; x.OffPercent = 100; }
            else if (T.P(P.OffP))
            {
                if (T.P(0.5)) { x.OffPercent = T.Of(5m, 10, 10, 15, 20, 25, 50); x.Off = M.Round(x.Sub * x.OffPercent.Value / 100); }
                else { decimal step = M.Round((decimal)(S.C.Few / 2)); x.Off = Math.Min(M.Round(Math.Ceiling(x.Sub * (decimal)T.Real(0.02, 0.2) / step) * step), x.Sub); }
            }
            if (T.P(P.DeliveryP)) x.Delivery = T.Pick(new[] { 1m, 2, 3, 1.5m }) * M.Round((decimal)S.C.Few);
        }
        decimal after = x.Sub - x.Off;
        x.Service = M.Round(after * P.ServicePercent / 100);
        // The discount falls on the rates in proportion; the last one takes what rounding left.
        decimal left = x.Off;
        var rates = byRate.Keys.ToList();
        for (int i = 0; i < rates.Count; i++)
        {
            decimal rate = rates[i], amount = byRate[rate];
            decimal off = i == rates.Count - 1 ? left : x.Sub == 0 ? 0 : M.Round(x.Off * amount / x.Sub);
            left -= off;
            amount -= off;
            if (i == rates.Count - 1) amount += x.Service;
            decimal tax = P.TaxIncluded ? M.Round(amount * rate / (100 + rate)) : M.Round(amount * rate / 100);
            if (P.Halves && rate > 0) tax = 2 * M.Round(tax / 2);
            if (rate > 0) x.Taxes.Add(new TaxLine(rate, P.TaxIncluded ? amount - tax : amount, tax));
        }
        x.Stamp = P.Stamp;
        decimal sum = after + x.Service + x.Delivery + x.Stamp + (P.TaxIncluded ? 0 : x.Tax);
        x.Total = P.Coin > 0 ? M.Round(Math.Round(sum / P.Coin, MidpointRounding.AwayFromZero) * P.Coin) : sum;
        x.Round = x.Total - sum;
        Pay(x);
    }

    void Pay(Sale x)
    {
        if (x.Total <= 0) return;
        int k = T.Int(0, 99);
        if (k < 30) x.Paid.Add(("cash", x.Total));
        else if (k < 62)
        {
            // A banknote or a round amount above the total.
            decimal note = P.Notes.Select(n => n * (decimal)S.C.Few).FirstOrDefault(n => n >= x.Total);
            if (note == 0 || T.P(0.2)) { decimal top = P.Notes[^1] * (decimal)S.C.Few / 10; note = Math.Ceiling(x.Total / top) * top; }
            x.Paid.Add(("cash", M.Round(note)));
        }
        else if (k < 90) x.Paid.Add(("card", x.Total));
        else if (k < 94) x.Paid.Add(("wallet", x.Total));
        else
        {
            decimal part = M.Round(Math.Floor(x.Total * (decimal)T.Real(0.2, 0.8) / (decimal)S.C.Few * 2) * (decimal)S.C.Few / 2);
            if (part <= 0) x.Paid.Add(("card", x.Total));
            else { x.Paid.Add(("cash", part)); x.Paid.Add((T.Of("card", "wallet"), x.Total - part)); }
        }
        x.Change = x.Paid.Sum(p => p.amount) - x.Total;
    }

    Sale RefundOf(Sale x)
    {
        int sign = RefundNegative ? -1 : 1;
        var it = T.P(0.5) ? x.Items : new List<Item> { x.Items[0] };
        var r = new Sale { Id = ++_ids, Time = Clock, Of = x, Order = x.Order, Table = x.Table, Member = x.Member, Trans = _trans += T.Int(1, 900), Covers = x.Covers };
        r.Items = it.Select(i => new Item { Name = i.Name, Code = i.Code, Weighed = i.Weighed, Price = i.Price, Rate = i.Rate, Qty = RefundNegative ? -i.Qty : i.Qty, Gross = sign * i.Gross, Off = sign * i.Off, Void = i.Void }).ToList();
        r.Seq = T.P(0.5) ? No.Next++ : T.Int(1, 300);
        r.Number = No.Text(r.Seq, r.Time);
        r.Pieces = r.Items.Count;
        r.Sub = r.Items.Sum(i => i.Net);
        foreach (var g in r.Items.GroupBy(i => i.Rate).Where(g => g.Key > 0))
        {
            decimal a = g.Sum(i => i.Net), tax = P.TaxIncluded ? M.Round(a * g.Key / (100 + g.Key)) : M.Round(a * g.Key / 100);
            r.Taxes.Add(new TaxLine(g.Key, P.TaxIncluded ? a - tax : a, tax));
        }
        r.Total = r.Sub + (P.TaxIncluded ? 0 : r.Tax);
        if (r.Total != 0) r.Paid.Add(("cash", r.Total));
        return r;
    }

    // ---------- the papers ----------

    protected abstract void DrawSale(Sheet s, Sale x, Mark mark);

    /// <summary>A pre-bill or a quotation has no invoice number yet, and nothing was paid.</summary>
    protected static bool Numbered(Mark mark) => mark is Mark.None or Mark.Copy or Mark.Refund;

    // Short hands for the templates written by hand.
    protected string Cash(decimal v, CurOn rank = CurOn.All) => M.Show(v, rank);
    protected string Bare(decimal v) => M.Plain(v);
    protected string N(string s) => S.D(s);
    protected string N(decimal v, string format = "0.###") => MoneyStyle.Script(v.ToString(format, CultureInfo.InvariantCulture), S.AllDigits ? M.Digits : Digits.Latin);
    protected string PaidBy(Sale x, string cash, string card, string other) => x.Paid.Count == 0 ? cash : x.Paid[0].how switch { "cash" => cash, "card" => card, _ => other };
    protected decimal Given(Sale x) => x.Paid.Sum(p => p.amount);
    /// <summary>One tax rate, inside the prices or on top of them.</summary>
    protected void Taxed(bool included, params decimal[] rates) { P.Rates = rates; P.TaxIncluded = included; }
    protected void Baskets(int min, int max, double single) { P.Min = min; P.Max = max; P.SingleP = single; }
    protected void Counts(NoForm form, int first, int pad = 6, string prefix = "", int step = 1) => No = new Numbering { Form = form, Next = first, Pad = pad, Prefix = prefix, StepMax = step };

    /// <summary>The word that tells a paper from a plain sale, big or framed.</summary>
    protected void Banner(Sheet s, Mark mark)
    {
        string? key = mark switch { Mark.Copy => "copy", Mark.Refund => "refund", Mark.PreBill => "prebill", Mark.Quote => "quote", _ => null };
        if (key != null) s.Line(S.Both(key), Al.Center, mark == Mark.Copy ? 1 : 1.4, true);
    }

    protected virtual void DrawKitchen(Sheet s, Sale x)
    {
        s.Line(S.Both("kitchen"), Al.Center, 1.5, true);
        s.Pair(S.W("order") + ": " + S.D(x.Order.ToString()), S.W("table") + " " + S.D(x.Table), 1.3, true);
        s.Line(S.Date(x.Time) + " " + S.Time(x.Time));
        s.Rule();
        foreach (var it in x.Items.Where(i => !i.Void))
        {
            s.Line(S.D(it.Qty.ToString(CultureInfo.InvariantCulture)) + " x " + it.Name, Al.Start, 1.3, true);
            foreach (var e in it.Extras) s.Line("   + " + e.Name);
        }
        s.Rule();
        s.Line(S.W("cashier") + ": " + Goods.Person(S.Lang, T));
    }

    protected virtual void DrawSlip(Sheet s, Sale x)
    {
        s.Line(S.Both("slip"), Al.Center, 1.2, true);
        s.Pair(S.W("merchant"), T.Fill("0000######"));
        s.Pair(S.W("terminal"), T.Fill("########"));
        s.Pair(S.W("date"), S.Date(x.Time) + " " + S.Time(x.Time));
        s.Line(T.Of("VISA", "MASTERCARD", "VISA DEBIT") + "  **** **** **** " + T.Fill("####"));
        s.Pair(S.W("slipamt"), (S.M.Cur == "" ? S.C.Cur : S.M.Cur) + " " + M.Plain(x.Total), 1.4, true);
        s.Pair(S.W("auth"), T.Fill("######"));
        s.Pair("RRN", T.Fill("############"));
        s.Line(S.W("approved"), Al.Center, 1.2, true);
        s.Line(S.W("custcopy"), Al.Center);
    }

    protected virtual void DrawNote(Sheet s)
    {
        s.Line(string.Format(CultureInfo.InvariantCulture, S.W("note"), M.Show(T.Pick(P.Notes) * (decimal)S.C.Few * 10)), Al.Center);
        s.Line(S.Date(Clock) + "  " + S.Time(Clock), Al.Center);
        if (T.P(0.5)) s.Line(S.W("cashier") + ": " + Goods.Person(S.Lang, T));
        if (T.P(0.3)) s.Line("ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789");
    }

    /// <summary>The end of a day or a shift: many unrelated totals.</summary>
    protected virtual void DrawReport(Sheet s, bool z)
    {
        decimal unit = (decimal)S.C.Few;
        decimal cash = M.Round(_today.Sum(x => x.Total) + unit * T.Int(20, 900)), card = M.Round(unit * T.Int(10, 700) + unit / 4 * T.Int(0, 3));
        decimal back = T.P(0.5) ? M.Round(unit * T.Int(1, 9)) : 0, open = unit * T.Pick(P.Notes) * 10;
        decimal gross = cash + card + back;
        decimal rate = P.Rates.Length == 0 ? 0 : P.Rates[0], tax = rate == 0 ? 0 : M.Round((gross - back) * rate / (100 + rate));
        int count = _today.Count + T.Int(20, 200), last = Math.Max(1, No.Next - 1), first = Math.Max(1, last - count);
        s.Line(S.Both(z ? "zreport" : "xreport"), Al.Center, 1.3, true);
        if (R.P(0.7)) s.Line((z ? "Z " : "X ") + S.D(_zNo.ToString().PadLeft(4, '0')), Al.Center);
        s.Line(S.W("date") + ": " + S.Date(Clock) + " " + S.Time(Clock));
        s.Line(S.W("cashier") + ": " + Goods.Person(S.Lang, T));
        s.Rule();
        void Row(string key, decimal v) => s.Pair(S.W(key), M.Show(v, CurOn.Foot));
        s.Pair(S.W("invcount"), S.D(count.ToString()));
        Row("gross", gross);
        if (back != 0) Row("returns", -back);
        Row("off", M.Round(unit * T.Int(0, 12)));
        if (tax != 0) { Row("tax", tax); }
        Row("netsales", gross - back);
        s.Rule();
        Row("cashsales", cash);
        Row("cardsales", card);
        Row("opening", open);
        Row("drawer", open + cash - back);
        if (NumberPrinted && No.Form != NoForm.Random && T.P(0.6)) s.Line(string.Format(CultureInfo.InvariantCulture, S.W("fromto"), S.D(No.Text(first, Clock)), S.D(No.Text(last, Clock))));
        s.Rule('=');
        if (z) _zNo++;
    }
}
