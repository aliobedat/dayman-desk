using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.ReceiptLab;

/// <summary>What was wrong with a paper the reader was certain of.</summary>
public enum Bad { None, Total, Number, NumberCut, NotSale, Old, Clash, Split, Threw, Mutated }

public sealed class Verdict
{
    public int Index;
    public Truth Truth = null!;
    public ReadResult Read = null!;
    public Bad Bad;
    /// <summary>Certain, and all of it true.</summary>
    public bool Right;
    /// <summary>Soft remarks: a made number though one is printed, a wrong printed time.</summary>
    public bool Made, TimeWrong;
    public bool TotalTrue, NumberTrue;
    /// <summary>One half was certain and false on a true sale, whatever the other half said: tomorrow's wrong QR.</summary>
    public bool TotalLie, NumberLie;
    /// <summary>Kept for the papers worth showing.</summary>
    public Paper? Paper;
    public string Error = "";
}

public sealed class ShopResult
{
    public int Seed;
    public string Family = "", Country = "", Way = "";
    public List<string> Features = new();
    public List<Verdict> Papers = new();
    public long ReadTicks, WorstTicks, MemoryBytes;
    public bool Taught;
}

/// <summary>What a shop owner does at setup: he points at the row of the total and the row of the number.</summary>
public static class OwnerEye
{
    public static bool Teach(List<Paper> papers, IReader reader, object memory)
    {
        // The same row on every paper: its words are the same and it holds that paper's total (or number).
        var totals = papers.Select(p => Rows(p, r => Pieces(r).Any(x => x == Amount(p)))).ToList();
        var numbers = papers.Select(p => p.Truth.Numbers.Count == 0 ? new() : Rows(p, r => p.Truth.Numbers.Take(1).Any(n => Bench.Norm(r).Contains(Bench.Norm(n))))).ToList();
        // Several rows may show the amount (total, cash, card): he points at the biggest, then at the first.
        double Size(string k) => papers[0].Page.Rows[totals[0][k]].Max(r => r.Height);
        string? total = Common(totals, k => -Size(k)), number = Common(numbers, _ => 0);
        bool any = false;
        for (int i = 0; i < papers.Count && total != null; i++)
            any |= reader.Teach(papers[i], number == null ? -1 : numbers[i][number], totals[i][total], memory);
        return any;
    }

    /// <summary>He sees the paper itself, not what was read of it.</summary>
    public static bool Tell(List<Paper> papers, IReader reader, object memory)
    {
        bool any = false;
        foreach (var p in papers) any |= reader.Tell(p, p.Truth.Numbers.FirstOrDefault(), p.Truth.Total, memory);
        return any;
    }

    static string? Common(List<Dictionary<string, int>> of, Func<string, double> by) =>
        of[0].Keys.Where(k => of.All(o => o.ContainsKey(k))).OrderByDescending(k => k.Length > 0).ThenBy(k => Math.Round(by(k), 1)).ThenBy(k => of[0][k]).FirstOrDefault();

    static Dictionary<string, int> Rows(Paper p, Func<string, bool> holds)
    {
        var found = new Dictionary<string, int>();
        for (int i = 0; i < p.Page.Lines.Count; i++)
            if (holds(p.Page.Lines[i])) found[new string(p.Page.Lines[i].Where(char.IsLetter).ToArray())] = i;
        return found;
    }

    static IEnumerable<string> Pieces(string row) =>
        System.Text.RegularExpressions.Regex.Matches(MoneyStyle.ToLatin(row), @"\d[\d.,'٫٬ ]*").Select(m => new string(m.Value.Where(char.IsDigit).ToArray()));

    static string Amount(Paper p) => new(MoneyStyle.ToLatin(p.Style.M.Plain(p.Truth.Total)).Where(char.IsDigit).ToArray());
}

public sealed class Bench
{
    public int Shops = 200, Papers = 20, Seed = 1, Show = 8, ShowUnsure, Threads = Environment.ProcessorCount;
    public double Noise = 0.004, Limit = 100;
    public Way? Way;
    public string? Country, Family;
    /// <summary>0 public families, 1 public and hidden, 2 hidden only.</summary>
    public int Hidden;
    /// <summary>
    /// The owner looks at the first papers of his setup (the program shows him the numbers it read): when this many sales have
    /// come he has pointed at the two rows, and from then on the bench counts. A wrong number before that he sees himself.
    /// </summary>
    public int Owner;
    /// <summary>He types the two numbers as his paper shows them, whatever the program read.</summary>
    public bool Types;
    public IReader Reader = new RealReader();
    public TextWriter Out = Console.Out;

    public Shop Open(int seed) => Families.Open(seed, Noise, Way, Country?.Split(',') is { } some ? some[seed % some.Length] : null, Family, Hidden);

    public List<ShopResult> Run()
    {
        var all = new ShopResult[Shops];
        Parallel.For(0, Shops, new ParallelOptions { MaxDegreeOfParallelism = Threads }, i => all[i] = Play(Seed + i));
        return all.ToList();
    }

    /// <summary>One shop's papers in print order, through Read then Remember with its own memory, as the program does.</summary>
    ShopResult Play(int seed)
    {
        var shop = Open(seed);
        var res = new ShopResult { Seed = seed, Family = shop.Family, Country = shop.Country, Way = shop.Path.Way.ToString(), Features = shop.Features };
        var memory = Reader.NewMemory();
        // The program starts a shop with the three decimals of the dinar.
        if (memory is ReaderMemory mine && shop.Country is "JO") mine.Decimals = 3;
        var given = new Dictionary<string, Verdict>();   // day and number: the paper it was given to
        var numbers = new Dictionary<int, string>();     // sale: the number it was given
        var setup = new List<Paper>();                   // the sales the owner saw at setup
        for (int i = 0; i < Papers; i++)
        {
            var paper = shop.Next();
            paper.Name = Pictures.Name(seed, i);
            var v = new Verdict { Index = i, Truth = paper.Truth };
            bool look = i % 16 == 5;
            string before = look ? Json(memory) : "";
            long t0 = Stopwatch.GetTimestamp();
            try { v.Read = Reader.Read(paper, memory); }
            catch (Exception e) { v.Read = new ReadResult(); v.Bad = Bad.Threw; v.Error = "Read: " + e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
            long ticks = Stopwatch.GetTimestamp() - t0;
            res.ReadTicks += ticks;
            res.WorstTicks = Math.Max(res.WorstTicks, ticks);
            if (look && v.Bad == Bad.None && Json(memory) != before) { v.Bad = Bad.Mutated; v.Error = "Read changed the memory"; }
            if (v.Bad == Bad.None) Judge(v, given, numbers);
            try { Reader.Remember(paper, v.Read, memory); }
            catch (Exception e) { v.Bad = Bad.Threw; v.Error = "Remember: " + e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
            if (setup.Count < Owner)
            {
                if (v.Bad is not (Bad.None or Bad.Threw or Bad.Mutated)) v.Bad = Bad.None;
                v.TotalLie = v.NumberLie = false;
                if (paper.Truth is { Kind: Kind.Sale, Old: false, Reprint: false })
                {
                    setup.Add(paper);
                    if (setup.Count == Owner) res.Taught = Types ? OwnerEye.Tell(setup, Reader, memory) : OwnerEye.Teach(setup, Reader, memory);
                }
            }
            // The program starts again now and then: the memory lives in config.json.
            if (i is 3 or 11) memory = JsonSerializer.Deserialize(Json(memory), memory.GetType())!;
            if (v.Bad != Bad.None || v.TotalLie || v.NumberLie || (ShowUnsure > 0 && !v.Read.Certain && v.Truth is { Kind: Kind.Sale, Old: false } && i >= 6)) v.Paper = paper;
            res.Papers.Add(v);
        }
        res.MemoryBytes = Json(memory).Length;
        return res;
    }

    static string Json(object m) => JsonSerializer.Serialize(m, m.GetType());

    // ---------- the judge ----------

    /// <summary>Digits as 0-9, letters and digits only, no leading zeros: how a number is compared with the truth.</summary>
    public static string Norm(string? s) =>
        new string(MoneyStyle.ToLatin(s ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray()).TrimStart('0');

    public static void Judge(Verdict v, Dictionary<string, Verdict> given, Dictionary<int, string> numbers)
    {
        var (t, r) = (v.Truth, v.Read);
        v.TotalTrue = r.Total == t.Total;
        string no = Norm(r.InvoiceNo);
        v.NumberTrue = t.Numbers.Count == 0 ? r.InvoiceMade && no != "" : !r.InvoiceMade && no != "" && t.Numbers.Any(n => Norm(n) == no);
        v.TimeWrong = t.Kind == Kind.Sale && r.PrintedTime is DateTime p && t.HasDate && (p.Date != t.Time.Date || (t.HasTime && p.TimeOfDay != TimeSpan.Zero && (p.Hour != t.Time.Hour || p.Minute != t.Time.Minute)));
        bool half = t is { Kind: Kind.Sale, Old: false } && r is { Kind: PaperKind.Sale, Old: false };
        v.TotalLie = half && r.TotalCertain && !v.TotalTrue;
        v.NumberLie = half && r.InvoiceCertain && !v.NumberTrue && !(r.InvoiceMade && t.Numbers.Count > 0);
        if (!r.Certain) return;
        if (t.Kind != Kind.Sale) { v.Bad = Bad.NotSale; return; }
        if (t.Old) { v.Bad = Bad.Old; return; }
        if (!v.TotalTrue) { v.Bad = Bad.Total; return; }
        if (t.Unfair != null) { v.Right = true; return; }
        v.Made = r.InvoiceMade && t.Numbers.Count > 0;
        if (!v.NumberTrue && !v.Made)
        {
            v.Bad = no.Length > 0 && t.Numbers.Any(n => Norm(n).EndsWith(no, StringComparison.Ordinal)) ? Bad.NumberCut : Bad.Number;
            return;
        }
        // The server keeps one QR per number and day: two sales with one number lose a customer's points,
        // one sale with two numbers gives them twice.
        string key = t.Time.ToString("yyMMdd") + " " + MoneyStyle.ToLatin(r.InvoiceNo!).Trim().ToUpperInvariant();
        if (!given.TryGetValue(key, out var other)) given[key] = v;
        else if (other.Truth.SaleId != t.SaleId && other.Truth.Content != t.Content && (r.InvoiceMade || other.Read.InvoiceMade)) { v.Bad = Bad.Clash; return; }
        if (numbers.TryGetValue(t.SaleId, out var had)) { if (had != key) { v.Bad = Bad.Split; return; } }
        else numbers[t.SaleId] = key;
        v.Right = true;
    }

    // ---------- the report ----------

    sealed class Count
    {
        public int Sales, Right, Wrong, Unsure, Papers;
        public void Add(Verdict v)
        {
            Papers++;
            if (v.Bad != Bad.None) Wrong++;
            if (v.Truth is not { Kind: Kind.Sale, Old: false }) return;
            Sales++;
            if (v.Right) Right++;
            else if (v.Bad == Bad.None) Unsure++;
        }
        public string Row => $"{Sales,7} {Pc(Right, Sales),7} {Pc(Unsure, Sales),7} {Wrong,6}";
        public static string Pc(double a, double b) => b == 0 ? "-" : (100 * a / b).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    public int Report(List<ShopResult> all, double seconds)
    {
        var papers = all.SelectMany(s => s.Papers).ToList();
        var total = new Count();
        foreach (var v in papers) total.Add(v);

        Out.WriteLine($"{all.Count} shops x {Papers} papers, seed {Seed}, {seconds:0.0} s");
        Out.WriteLine();
        Out.WriteLine("papers by kind            papers   sure  unsure");
        foreach (var g in papers.GroupBy(v => v.Truth is { Kind: Kind.Sale } t ? t.Old ? "old reprint" : t.Reprint ? "reprint today" : "sale" : v.Truth.Kind.ToString()).OrderByDescending(g => g.Count()))
            Out.WriteLine($"  {g.Key,-22} {g.Count(),7} {g.Count(v => v.Read.Certain),6} {g.Count(v => !v.Read.Certain),7}");

        Out.WriteLine();
        Out.WriteLine("sales a shop needed before the first certain one");
        var firsts = all.Select(s => { int n = 0; foreach (var v in s.Papers.Where(v => v.Truth is { Kind: Kind.Sale, Reprint: false })) { n++; if (v.Read.Certain) return n; } return 0; }).ToList();
        foreach (var (name, from, to) in new[] { ("the first", 1, 1), ("2", 2, 2), ("3", 3, 3), ("4 to 5", 4, 5), ("6 to 10", 6, 10), ("more", 11, 9999), ("never", 0, 0) })
        {
            int n = firsts.Count(f => f >= from && f <= to);
            Out.WriteLine($"  {name,-10} {n,6} {Count.Pc(n, firsts.Count),7}");
        }
        Setups(all);
        Out.WriteLine("right and certain by the n-th paper of a shop");
        var line = new StringBuilder("  ");
        for (int i = 0; i < Papers; i += Papers > 24 ? Papers / 12 : 1)
        {
            var at = papers.Where(v => v.Index == i && v.Truth is { Kind: Kind.Sale, Old: false }).ToList();
            if (at.Count > 0) line.Append(i + 1).Append(':').Append((100.0 * at.Count(v => v.Right) / at.Count).ToString("0", CultureInfo.InvariantCulture)).Append("% ");
        }
        Out.WriteLine(line);

        Out.WriteLine();
        Out.WriteLine("what was missing on unsure sales");
        var unsure = papers.Where(v => v.Truth is { Kind: Kind.Sale, Old: false } && !v.Read.Certain && v.Bad == Bad.None).ToList();
        void Miss(string name, Func<Verdict, bool> f) { int n = unsure.Count(f); if (n > 0) Out.WriteLine($"  {name,-44} {n,6} {Count.Pc(n, unsure.Count),7}"); }
        Miss("not taken for a sale", v => v.Read.Kind != PaperKind.Sale);
        Miss("taken for an old reprint", v => v.Read.Old);
        Miss("total not certain, but true", v => !v.Read.TotalCertain && v.TotalTrue);
        Miss("total not certain, and false", v => !v.Read.TotalCertain && v.Read.Total != null && !v.TotalTrue);
        Miss("no total", v => v.Read.Total == null);
        Miss("number not certain, but true", v => !v.Read.InvoiceCertain && v.NumberTrue);
        Miss("number not certain, and false", v => !v.Read.InvoiceCertain && v.Read.InvoiceNo != null && !v.NumberTrue);
        Miss("no number", v => v.Read.InvoiceNo == null);

        Out.WriteLine();
        Out.WriteLine("each half alone, on true sales       certain    right    wrong");
        var sales = papers.Where(v => v.Truth is { Kind: Kind.Sale, Old: false } && v.Read is { Kind: PaperKind.Sale, Old: false }).ToList();
        void Half(string name, Func<Verdict, bool> sure, Func<Verdict, bool> lie) { int n = sales.Count(sure), l = sales.Count(lie); Out.WriteLine($"  {name,-32} {n,9} {Count.Pc(n - l, total.Sales),8} {l,8}"); }
        Half("total", v => v.Read.TotalCertain, v => v.TotalLie);
        Half("number", v => v.Read.InvoiceCertain, v => v.NumberLie);

        Table("way of arrival", all, s => new[] { s.Way });
        Table("country", all, s => new[] { s.Country });
        if (Shapes.Count > 0) Table("shape", all, s => Shapes.TryGetValue(s.Seed.ToString(CultureInfo.InvariantCulture), out var f) ? new[] { f } : Array.Empty<string>());
        if (all.Select(s => s.Family).Distinct().Count() > 1) Table("template family", all, s => new[] { s.Family });
        Table("template feature", all, s => s.Features);

        int wrong = papers.Count(v => v.Bad != Bad.None), sure = papers.Count(v => v.Read.Certain);
        Worst(all);
        Out.WriteLine();
        double rate = sure == 0 ? (wrong > 0 ? 100 : 0) : 100.0 * wrong / sure;
        double perMs = 1000.0 / Stopwatch.Frequency;
        Out.WriteLine("SUMMARY " + string.Join(" ", new[]
        {
            $"shops={all.Count}", $"papers={papers.Count}", $"sales={total.Sales}", $"right={Count.Pc(total.Right, total.Sales)}", $"unsure={Count.Pc(total.Unsure, total.Sales)}",
            $"certain={sure}", $"wrong={wrong}", "wrongrate=" + rate.ToString("0.000", CultureInfo.InvariantCulture) + "%",
        }.Concat(Enum.GetValues<Bad>().Where(b => b != Bad.None).Select(b => b.ToString().ToLowerInvariant() + "=" + papers.Count(v => v.Bad == b))).Concat(new[]
        {
            $"total-lies={papers.Count(v => v.TotalLie)}", $"number-lies={papers.Count(v => v.NumberLie)}", $"made-though-printed={papers.Count(v => v.Made)}", $"time-wrong={papers.Count(v => v.TimeWrong)}",
            "ms-per-read=" + (all.Sum(s => s.ReadTicks) * perMs / Math.Max(1, papers.Count)).ToString("0.00", CultureInfo.InvariantCulture),
            "ms-worst=" + (all.Max(s => s.WorstTicks) * perMs).ToString("0", CultureInfo.InvariantCulture),
            $"memory-worst={all.Max(s => s.MemoryBytes)}b",
        })));
        bool bad = rate > Limit;
        Out.WriteLine(bad ? $"FAILED: {rate.ToString("0.000", CultureInfo.InvariantCulture)}% of the QRs are wrong, the limit is {Limit.ToString(CultureInfo.InvariantCulture)}%" : "OK");
        return bad ? 1 : 0;
    }

    static List<Verdict> Sales(ShopResult s) => s.Papers.Where(v => v.Truth is { Kind: Kind.Sale, Old: false, Reprint: false }).ToList();

    /// <summary>
    /// What the owner sees at setup, shop by shop: by its n-th sale, how many shops had their first right QR, how many had one on
    /// at least 8 of 10 sales from there on, and how many had seen a wrong one. Then why the shops with none at all had none.
    /// </summary>
    void Setups(List<ShopResult> all)
    {
        Out.WriteLine();
        Out.WriteLine($"setup, by shop ({all.Count})                      first QR    works after    saw a wrong one");
        foreach (int n in new[] { 1, 2, 5, 10 })
        {
            var some = all.Select(Sales).ToList();
            int first = some.Count(v => v.Take(n).Any(x => x.Right)), wrong = some.Count(v => v.Take(n).Any(x => x.Bad != Bad.None));
            var on = some.Where(v => v.Count > n).ToList();
            int works = on.Count(v => v.Skip(n).Count(x => x.Right) >= 0.8 * (v.Count - n) && v.All(x => x.Bad == Bad.None));
            Out.WriteLine($"  after {n,2} sales {"",24} {first,5} {Count.Pc(first, all.Count),7}  {works,5} {Count.Pc(works, on.Count),7}  {wrong,5}");
        }
        var never = all.Where(s => !Sales(s).Any(v => v.Right)).ToList();
        if (never.Count == 0) return;
        Out.WriteLine("shops with no QR at all, and what each sale missed");
        foreach (var s in never)
            Out.WriteLine($"  {s.Seed} {s.Family} {s.Country} {s.Way}: " + string.Join(", ", Sales(s).GroupBy(Why).OrderByDescending(g => g.Count()).Select(g => $"{g.Count()} x {g.Key}")));
        Out.WriteLine("every sale without a QR, by what it missed");
        var none = all.SelectMany(Sales).Where(v => !v.Right).ToList();
        foreach (var g in none.GroupBy(Why).OrderByDescending(g => g.Count())) Out.WriteLine($"  {g.Key,-46} {g.Count(),6} {Count.Pc(g.Count(), none.Count),7}");
    }

    /// <summary>The first thing that kept a sale from its QR.</summary>
    static string Why(Verdict v)
    {
        var r = v.Read;
        if (v.Bad != Bad.None) return "WRONG " + v.Bad;
        if (r.Total == null && r.InvoiceNo == null) return "nothing read";
        if (r.TotalWhy.Contains("do not agree") || r.InvoiceWhy.Contains("do not agree")) return (v.TotalTrue ? "" : "total misread, ") + (v.NumberTrue ? "" : "number misread, ") + "two readings do not agree";
        bool total = r.TotalCertain, number = r.InvoiceCertain;
        string t = total ? "" : v.TotalTrue ? "total true, not proven" : r.Total == null ? "no total" : "total misread", n = number ? "" : r.InvoiceMade ? v.Truth.Numbers.Count == 0 ? "no number printed, not sure of it" : "number not found" : v.NumberTrue ? "number true, not sure" : "number misread";
        if (t != "" && n != "") return t + " + " + n;
        if (t + n != "") return t + n;
        return r.Old ? "taken for an old one" : r.Kind != PaperKind.Sale ? "taken for " + r.Kind : r.Certain ? "certain, one reading in doubt" : "other";
    }

    void Table(string name, List<ShopResult> all, Func<ShopResult, IEnumerable<string>> of)
    {
        var d = new Dictionary<string, Count>();
        foreach (var s in all)
            foreach (var k in of(s))
            {
                if (!d.TryGetValue(k, out var c)) d[k] = c = new Count();
                foreach (var v in s.Papers) c.Add(v);
            }
        Out.WriteLine();
        Out.WriteLine($"{name,-44}   sales   right  unsure  wrong");
        foreach (var (k, c) in d.OrderBy(kv => kv.Key.Contains(' ') ? kv.Key.Split(' ')[0] : kv.Key, StringComparer.Ordinal).ThenBy(kv => kv.Value.Sales == 0 ? 0 : -(double)kv.Value.Right / kv.Value.Sales))
            Out.WriteLine($"  {k,-42} {c.Row}");
    }

    /// <summary>The shape each shop's pictures were given (draw.py --forms), by its seed.</summary>
    public Dictionary<string, string> Shapes = new();

    // ---------- the worst papers ----------

    void Worst(List<ShopResult> all)
    {
        var bad = all.SelectMany(s => s.Papers.Where(v => v.Bad != Bad.None).Select(v => (s, v))).ToList();
        // One of each kind of mistake in turn, from as many shops as possible.
        var turns = bad.GroupBy(q => q.v.Bad).OrderBy(g => g.Key).Select(g => new Queue<(ShopResult s, Verdict v)>(g.GroupBy(q => q.s.Seed).SelectMany(x => x.Select((q, i) => (q, i))).OrderBy(x => x.i).Select(x => x.q))).ToList();
        int shown = 0;
        while (shown < Show && turns.Any(q => q.Count > 0))
            foreach (var q in turns)
                if (q.Count > 0 && shown < Show) { var (s, v) = q.Dequeue(); Print(s, v, "WRONG " + v.Bad); shown++; }
        // Then the halves that were certain and false.
        foreach (var (s, v) in all.SelectMany(s => s.Papers.Where(v => v.Bad == Bad.None && (v.TotalLie || v.NumberLie)).Take(1).Select(v => (s, v))).Take(Math.Max(0, Show - shown)))
            Print(s, v, v.TotalLie ? "the total is certain and FALSE" : "the number is certain and FALSE");
        var un = all.SelectMany(s => s.Papers.Where(v => v is { Bad: Bad.None, TotalLie: false, NumberLie: false } && v.Paper != null).Take(1).Select(v => (s, v))).ToList();
        foreach (var (s, v) in un.Take(ShowUnsure)) Print(s, v, "UNSURE");
    }

    /// <summary>The numbers of a row that were not read without doubt.</summary>
    static string Doubt(IReadOnlyList<TextRun> row) => string.Concat(row.Where(r => !r.Sure && r.Text.Any(char.IsDigit)).Select(r => "   ~" + r.Text));

    void Print(ShopResult s, Verdict v, string title)
    {
        var (t, r) = (v.Truth, v.Read);
        Out.WriteLine();
        Out.WriteLine($"=== {title}: shop {s.Seed} paper {v.Index + 1} ({s.Family} {s.Country} {s.Way}) {v.Error}");
        Out.WriteLine($"    truth: {Say(t)}");
        Out.WriteLine($"    read:  {r.Kind}{(r.Old ? " old" : "")} total {r.Total?.ToString(CultureInfo.InvariantCulture) ?? "-"}{(r.TotalCertain ? " certain" : "")} [{r.TotalWhy}] number {r.InvoiceNo ?? "-"}{(r.InvoiceMade ? " made" : "")}{(r.InvoiceCertain ? " certain" : "")} [{r.InvoiceWhy}] {(r.PrintedTime is DateTime d ? d.ToString("yyyy-MM-dd HH:mm") : "")}");
        if (v.Paper == null) return;
        var lines = v.Paper.Page.Lines;
        for (int i = 0; i < lines.Count; i++) Out.WriteLine($"  {(i == r.TotalRow ? "T" : i == r.InvoiceRow ? "N" : " ")}{i,3} | {lines[i]}{(v.Paper.Page.Source == "ocr" ? Doubt(v.Paper.Page.Rows[i]) : "")}");
        foreach (var c in v.Paper.Page.Codes) Out.WriteLine("      code " + c);
    }

    public static string Say(Truth t) =>
        $"{(t.Reprint ? t.Old ? "old reprint of a " : "reprint of a " : "")}{t.Kind} total {t.Total.ToString(CultureInfo.InvariantCulture)} number {(t.Numbers.Count == 0 ? "none" : string.Join(" or ", t.Numbers))} time {t.Time:yyyy-MM-dd HH:mm}{(t.HasDate ? "" : " (no date)")}{(t.HasTime ? "" : " (no time)")} sale {t.SaleId}{(t.Unfair == null ? "" : " UNFAIR " + t.Unfair)}";

    /// <summary>One shop's whole day as text, with what the reader said of each paper.</summary>
    public void PrintShop(int seed)
    {
        var shop = Open(seed);
        var memory = Reader.NewMemory();
        // The program starts a shop with the three decimals of the dinar.
        if (memory is ReaderMemory mine && shop.Country is "JO") mine.Decimals = 3;
        Out.WriteLine($"shop {seed}: {shop.Family} {shop.Country} {shop.Path.Way}; {string.Join("; ", shop.Features)}");
        var res = new ShopResult { Seed = seed, Family = shop.Family, Country = shop.Country, Way = shop.Path.Way.ToString() };
        var (given, numbers) = (new Dictionary<string, Verdict>(), new Dictionary<int, string>());
        for (int i = 0; i < Papers; i++)
        {
            var paper = shop.Next();
            paper.Name = Pictures.Name(seed, i);
            var v = new Verdict { Index = i, Truth = paper.Truth, Paper = paper, Read = Reader.Read(paper, memory) };
            Judge(v, given, numbers);
            Reader.Remember(paper, v.Read, memory);
            Print(res, v, v.Bad != Bad.None ? "WRONG " + v.Bad : v.Read.Certain ? "certain" : "unsure");
        }
        Out.WriteLine(Json(memory));
    }
}
