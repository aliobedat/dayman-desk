using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>What a printed paper is. Only a Sale ever gets a QR.</summary>
public enum PaperKind { Unknown, Sale, Refund, Report, PreBill, Kitchen, Other }

/// <summary>What the reader is sure of on one paper, and why (Why is for logs and reports: never a customer's data).</summary>
public sealed class ReadResult
{
    public PaperKind Kind { get; init; }
    public decimal? Total { get; init; }
    /// <summary>Proven (by the receipt's own arithmetic, a tax QR, or a learned place that agrees): safe to give points for.</summary>
    public bool TotalCertain { get; init; }
    public string TotalWhy { get; init; } = "";
    /// <summary>Index in ReceiptPage.Rows, -1 when none.</summary>
    public int TotalRow { get; init; } = -1;
    public string? InvoiceNo { get; init; }
    public bool InvoiceCertain { get; init; }
    public string InvoiceWhy { get; init; } = "";
    public int InvoiceRow { get; init; } = -1;
    /// <summary>The paper prints no invoice number: InvoiceNo is made from its content (the same paper gives the same one).</summary>
    public bool InvoiceMade { get; init; }
    /// <summary>The number that is printed there and that one reading did not make sure of, when InvoiceNo is the program's own mark instead.</summary>
    public string? Printed { get; init; }
    /// <summary>The sale's date and time as printed, when one is read with confidence.</summary>
    public DateTime? PrintedTime { get; init; }
    /// <summary>A reprint of an older sale (its printed day is not today), or of one that was never seen here: no QR.</summary>
    public bool Old { get; init; }
    /// <summary>Set by the agent: the paper does not look like the sales the owner confirmed (a pay slip, a supplier's invoice): never a QR, its rows go nowhere.</summary>
    public bool Unlike { get; init; }
    /// <summary>A picture: the digits of the total and of the number were read without doubt, or the paper's own sums prove them. One such reading is enough.</summary>
    public bool Clear { get; init; }
    /// <summary>How many sums of the paper itself give the total (its items, its payment, a tax inside, ...).</summary>
    public int Solid { get; init; }
    /// <summary>The number's own digits were read without doubt.</summary>
    public bool InvoiceSure { get; init; }
    /// <summary>What the paper calls itself («عرض سعر», «إعادة طباعة»), None for a plain sale; and its currency, when it names one (JOD).</summary>
    public PaperName Name { get; init; }
    public string? Currency { get; init; }
    public bool Certain => Kind == PaperKind.Sale && TotalCertain && InvoiceCertain && !Old;
}

/// <summary>A place that held the proven total.</summary>
public sealed class LearnedPlace
{
    /// <summary>The row's text without its numbers, and that of the row above it.</summary>
    public string Key { get; set; } = "";
    public string Above { get; set; } = "";
    public string Below { get; set; } = "";
    public int FromEnd { get; set; }
    /// <summary>Which amount of the row, from its last one.</summary>
    public int Nth { get; set; }
    /// <summary>Papers where this place held the proven total, and where another one did.</summary>
    public int Wins { get; set; }
    public int Losses { get; set; }
    /// <summary>
    /// Papers in a row where nothing proved a total and this place was the best guess, each time with another amount.
    /// </summary>
    public int Guesses { get; set; }
    public decimal Last { get; set; }
    /// <summary>Of the rows with this very text, which one from the last; and how many rows with money stand under it.</summary>
    public int Turn { get; set; }
    public int? Tail { get; set; }
    /// <summary>The static rows of the paper it was last right on, as short marks: it speaks only for papers of that layout.</summary>
    public string Layout { get; set; } = "";
    /// <summary>Papers in a row without this place.</summary>
    public int Idle { get; set; }
    /// <summary>The shop owner pointed at it.</summary>
    public bool Taught { get; set; }
    /// <summary>On every paper where it was right the same amount stood on another row too: alone it was never seen to be the total.</summary>
    public bool Twin { get; set; }
}

/// <summary>A place that holds a number, and what it did from paper to paper.</summary>
public sealed class LearnedNumber
{
    public string Key { get; set; } = "";
    public string Last { get; set; } = "";
    /// <summary>Sales in a row that kept the last number, that changed it, and that grew it by a small step.</summary>
    public int Same { get; set; }
    public int Changed { get; set; }
    public int Grew { get; set; }
    /// <summary>The largest step it grew by.</summary>
    public int Step { get; set; }
    public int Idle { get; set; }
    public bool Taught { get; set; }
}

/// <summary>A sale paper read before: its content as one word, the number it got, its day.</summary>
public sealed class SeenPaper
{
    public string Paper { get; set; } = "";
    public string No { get; set; } = "";
    public string Day { get; set; } = "";
    public bool Made { get; set; }
    public bool Sure { get; set; }
    /// <summary>Its total in thousandths, its printed day, and its number as it was read, sure or not.</summary>
    public long Total { get; set; }
    public string Date { get; set; } = "";
    public string Raw { get; set; } = "";
}

/// <summary>A paper design this printer did not have before: another program of the same shop, or the old one after an update.</summary>
public sealed class NewDesign
{
    public string Layout { get; set; } = "";
    /// <summary>Different sales of this design, each certain by itself, whose number grew from one to the next.</summary>
    public int Sales { get; set; }
    public string LastNo { get; set; } = "";
}

/// <summary>What the reader learned from one printer's papers. Stored in config.json, so plain properties only.</summary>
public sealed class ReaderMemory
{
    /// <summary>
    /// How many decimals this shop's money prints (0, 2 or 3): learned from a paper that shows it, or set by the program
    /// when it knows the shop's currency. It decides only what a page leaves open: «12.500» with no currency.
    /// </summary>
    public int? Decimals { get; set; }
    /// <summary>
    /// The owner showed a total printed in two cells («3 | 600»): how many digits the small unit has, negative when it stands on
    /// the left. 0: money stands in one piece.
    /// </summary>
    public int Cells { get; set; }
    public List<LearnedPlace> Totals { get; set; } = new();
    /// <summary>Totals in a row with two or three decimals (up to 50). «7.5» or a proven «15» starts it again.</summary>
    public int Pointed { get; set; }
    public List<LearnedNumber> Numbers { get; set; } = new();
    /// <summary>The last sale papers, newest last.</summary>
    public List<SeenPaper> Seen { get; set; } = new();
    /// <summary>How the shop's printer draws its digits (receipts printed as pictures).</summary>
    public DigitMemory Digits { get; set; } = new();
    /// <summary>Designs that are not the shop's yet, newest last.</summary>
    public List<NewDesign> Fresh { get; set; } = new();
    /// <summary>Headings that look like «no sale» on the papers the owner showed as his sales («DELIVERY ORDER»).</summary>
    public List<string> Headings { get; set; } = new();
    /// <summary>Sale papers learned (counted up to 100).</summary>
    public int Sales { get; set; }
    /// <summary>Sales in a row that printed a number, and that did not.</summary>
    public int Numbered { get; set; }
    public int Unnumbered { get; set; }
    /// <summary>The shop owner said that his papers print no invoice number.</summary>
    public bool TaughtNoNumber { get; set; }
    /// <summary>A PC with a wrong clock: the same distance in days on every new paper, and on how many in a row.</summary>
    public int Away { get; set; }
    public int AwaySeen { get; set; }
}

/// <summary>Desk 3: reads a receipt it has never seen, by its arithmetic, its layout and what changes between receipts.</summary>
public static class SmartReader
{
    /// <summary>For the lab only: see NumberReader.OwnNames.</summary>
    public static bool OwnNames { get => NumberReader.OwnNames; set => NumberReader.OwnNames = value; }

    /// <summary>How many papers a till remembers, to know a reprint of one.</summary>
    const int SeenPapers = 60;
    const int NumberPlaces = 40;

    /// <summary>Everything one paper says.</summary>
    sealed class Reading
    {
        public TotalFound Total = null!;
        public CodeFacts Codes = null!;
        public PaperKind Kind;
        public DayFound Day = null!;
        public string Content = "";
        public NumberFound Number = null!;
        public Sheet Sheet => Total.Sheet;
        public Sheet Whole = null!;
    }

    /// <summary>Reads one paper. Never changes the memory. now: the corrected local time of the shop.</summary>
    public static ReadResult Read(ReceiptPage page, ReaderMemory memory, DateTime now)
    {
        try
        {
            var r = Reason(page, memory, now);
            if (r == null) return new ReadResult { Kind = PaperKind.Other };
            bool total = r.Total.Value > 0;
            var name = PaperNames.Of(r.Sheet, r.Total, memory.Headings);
            // The last word against a slip: whatever the sums say, a paper that calls itself a kitchen's or a quotation is paid by nobody.
            // (A kitchen's part may stand on one paper with the receipt itself: then the receipt has a total's word.)
            if (r.Total.Certain && name is not (PaperName.None or PaperName.Reprint or PaperName.Conflict or PaperName.Incomplete) && !(name is PaperName.Kitchen or PaperName.Packing && r.Total.Best is { Word: >= 1.4 })) (r.Total.Certain, r.Total.Why) = (false, "it calls itself " + name + "; " + r.Total.Why);
            return new ReadResult
            {
                Kind = r.Number.Missing && r.Kind == PaperKind.Sale ? PaperKind.Unknown : r.Kind,
                Total = total ? r.Total.Value / 1000m : null,
                TotalCertain = total && r.Total.Certain, TotalWhy = r.Total.Why, TotalRow = r.Total.Row,
                InvoiceNo = r.Number.No, InvoiceCertain = r.Number.Certain, InvoiceMade = r.Number.Made, Printed = r.Number.Printed, InvoiceWhy = r.Number.Why, InvoiceRow = r.Number.Row, Solid = r.Total.Best?.Solid ?? 0, InvoiceSure = r.Number.Sure,
                PrintedTime = r.Day.Time, Old = r.Day.Old, Name = name, Currency = PaperNames.Currency(r.Sheet),
                Clear = total && r.Total.Best!.At.Any(a => !a.Token.Torn) && (r.Total.Best!.Solid >= 2 || r.Total.Best.At.Any(a => a.Token.Sure)) && (r.Number.Made || r.Number.Sure),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never a reason to stop the program: an unread paper is reported, as any other.
            return new ReadResult { TotalWhy = "reader error " + ex.GetType().Name };
        }
    }

    /// <summary>
    /// How much this paper looks like the sales this printer is known by: 1 the same rows around the numbers (or nothing is known yet),
    /// 0 another document. A right sum and a number do not make a paper a sale of this shop.
    /// </summary>
    public static double Alike(ReceiptPage page, ReaderMemory memory)
    {
        try { return page.Runs.Count == 0 ? 0 : Sheet.Read(page, memory.Decimals, memory.Cells).Max(s => Places.Alike(s, memory)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return 0; }
    }

    static Reading? Reason(ReceiptPage page, ReaderMemory memory, DateTime now)
    {
        if (page.Runs.Count == 0) return null;
        var codes = TaxCodes.Read(page.Codes);
        TotalFound? best = null;
        bool shown = memory.Totals.Any(p => p.Taught);
        var sheets = Sheet.Read(page, memory.Decimals, memory.Cells);
        foreach (var sheet in sheets)
        {
            var place = Places.Find(sheet, memory);
            var t = TotalReader.Read(sheet, place, codes.Total, memory.Pointed >= 2);
            // The owner showed where the total stands, and this paper has no such place: another program's paper, or no sale.
            if (shown && place == null && t.Certain && !(t.Best!.Solid >= 2 && t.Best.Word >= 2.4)) t.Certain = false;
            if (best == null || t.Certain && !best.Certain) best = t;
            // «2 811,60» read as one number and as two, both proven: a comma for the decimals goes with a space for the thousands.
            else if (t.Certain && best.Certain && t.Value != best.Value && best.Sheet.Habit.Mark == '.') best.Certain = false;
        }
        // (Numbers are read on the first sheet, where «1 701» is one: the same paper always gives the same number.)
        var r = new Reading { Total = best!, Codes = codes, Whole = sheets[0] };
        r.Day = PaperReader.Day(r.Sheet, now, memory.AwaySeen >= 3 ? memory.Away : 0);
        r.Content = PaperReader.Content(r.Sheet, r.Total, r.Day);
        // The words of the owner's own sales are excused on papers that look like them.
        double alike = Places.Alike(r.Sheet, memory);
        var excused = alike >= 0.5 ? memory.Headings : new List<string>();
        r.Kind = PaperReader.Kind(r.Sheet, r.Total, codes, excused);
        if (r.Kind == PaperKind.Sale && Places.Negative(r.Sheet, memory)) r.Kind = PaperKind.Refund;
        // Nothing but the place speaks for the total: then the paper must look like the sales it was learned on (a card's slip
        // prints a total too).
        if (alike < 0.5 && r.Sheet.Exact && r.Total.Certain && r.Total.Best is { Solid: 0 }) r.Total.Certain = false;
        // One word of a report is enough on a paper that does not look like this till's sales.
        if (r.Kind == PaperKind.Sale && alike < 0.5 && PaperReader.Reports(r.Sheet, excused) >= 1) r.Kind = PaperKind.Report;
        r.Number = NumberReader.Read(r.Whole, memory, codes, r.Content, r.Total, r.Day, page.Done);
        // «إعادة طباعة» of a sale that this program never saw: whether it has had its points, nobody here knows.
        if (!r.Day.Old && PaperReader.Copied(r.Sheet, excused) && !memory.Seen.Any(p => p.Paper == r.Content || p.No == r.Number.No)) r.Day.Old = true;
        return r;
    }

    /// <summary>Learns from a paper after it was handled (called once per printed paper, in print order).</summary>
    public static void Remember(ReceiptPage page, ReadResult result, ReaderMemory memory, DateTime now)
    {
        try { Learn(page, result, memory, now); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    static void Learn(ReceiptPage page, ReadResult result, ReaderMemory memory, DateTime now)
    {
        var r = Reason(page, memory, now);
        if (r == null || r.Kind is not (PaperKind.Sale or PaperKind.Unknown)) return;
        var s = r.Sheet;
        // (What the owner confirmed stays.)
        if (s.Habit.Shown && !s.Habit.Unsure && (s.Exact || s.Amounts.Where(a => a.Money).All(a => a.Token.Sure)) && !(memory.Decimals != null && memory.Totals.Any(p => p.Taught))) memory.Decimals = s.Habit.Decimals;
        // What the paper's own arithmetic proves, without the learned places.
        var bare = TotalReader.Read(s, null, r.Codes.Total);
        bool again = memory.Seen.Any(p => p.Paper == r.Content);
        if (again || r.Kind != PaperKind.Sale) return;
        if (page.Digits != null && r.Total.Certain && r.Total.Best is { Solid: >= 2 }) memory.Digits.Learn(page.Digits, r.Total.Value / 1000m);
        if (r.Total.Certain && r.Total.Best is { } total) Point(memory, total.At.Where(a => a.Row == r.Total.SheetRow));
        LearnDay(r.Day, memory, now);
        if (r.Day.Old && memory.AwaySeen < 3) return;
        if (bare.SheetRow >= 0 && bare.Certain) Places.Learn(s, memory, bare.Value, bare.SheetRow);
        else if (bare.SheetRow >= 0 && !s.Habit.Unsure) Places.Guess(s, memory, bare.Value, bare.SheetRow);
        LearnNumbers(r.Whole, r, memory);
        if (r.Number.Own) { }
        else if (r.Number.Made) { if (++memory.Unnumbered >= 5) memory.Numbered = 0; }
        else if (memory.Seen.Count > 0 && memory.Seen[memory.Seen.Count - 1].No == r.Number.No) memory.Numbered = 0; // it did not change: no number of a sale
        else { memory.Numbered = Math.Min(memory.Numbered + 1, 50); memory.Unnumbered = 0; }
        // (The sale keeps the name it was registered by: several readings together may have settled on another than this one does alone.)
        var (no, made, sure) = result.Certain && result.InvoiceNo != null && r.Total.Value > 0 && result.Total == r.Total.Value / 1000m ? (result.InvoiceNo, result.InvoiceMade, true) : (r.Number.No, r.Number.Made, r.Number.Certain);
        if (no != null)
            memory.Seen.Add(new SeenPaper { Paper = r.Content, No = no, Made = made, Sure = sure, Total = r.Total.Certain ? r.Total.Value : 0, Date = r.Day.Time?.ToString("yyMMdd", CultureInfo.InvariantCulture) ?? "", Raw = r.Number.Raw, Day = now.ToString("yyMMdd", CultureInfo.InvariantCulture) });
        if (memory.Seen.Count > SeenPapers) memory.Seen.RemoveRange(0, memory.Seen.Count - SeenPapers);
        memory.Sales = Math.Min(memory.Sales + 1, 100);
    }

    /// <summary>Papers of a new design before it counts as the shop's own.</summary>
    public const int NewDesignAfter = 3;

    /// <summary>
    /// A paper unlike the shop's receipts (Alike is low). A POS that was updated, or a second program on the same printer, prints
    /// such papers all day; a supplier's invoice or a pay slip comes once. So a design becomes the shop's own only when its papers
    /// carry the shop's own name as the known ones do, when each is a certain sale by itself, of this very minute, with a printed number,
    /// and when that number grew by small steps over three of them. True when this paper made it so. Nothing else is learned here.
    /// </summary>
    public static bool Meet(ReceiptPage page, ReaderMemory memory, DateTime now)
    {
        try
        {
            var r = Reason(page, memory, now);
            if (r == null || r.Kind != PaperKind.Sale || r.Day.Old || !r.Total.Certain || !r.Number.Certain || r.Number.Made || r.Number.No is not { } no || !Places.SameName(r.Sheet, memory)) return false;
            // Printed the moment it was sold: pay slips and statements of the same shop carry a day at most.
            if (!r.Day.HasTime || r.Day.Time is not { } t || Math.Abs((t.TimeOfDay - now.TimeOfDay).TotalMinutes) > 10) return false;
            var d = memory.Fresh.FirstOrDefault(f => Places.Alike(r.Sheet, f.Layout) >= 0.6);
            if (d == null)
            {
                memory.Fresh.Add(new NewDesign { Layout = Places.LayoutOf(r.Sheet), Sales = 1, LastNo = no });
                while (memory.Fresh.Count > 4) memory.Fresh.RemoveAt(0);
                return false;
            }
            if (no == d.LastNo) return false; // the same sale again
            d.Sales = NumberCandidate.Growth(d.LastNo, no) is > 0 and <= 50 ? d.Sales + 1 : 1;
            d.LastNo = no;
            d.Layout = Places.Common(r.Sheet, d.Layout);
            if (d.Sales < NewDesignAfter) return false;
            memory.Fresh.Remove(d);
            return Places.Adopt(r.Sheet, memory, r.Total);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return false; }
    }

    /// <summary>A till whose clock is wrong prints every new sale the same number of days away, at the time of the day it is.</summary>
    static void Point(ReaderMemory memory, IEnumerable<Amount> total)
    {
        if (total.FirstOrDefault() is not { } a) return;
        // («33,167» dinars of Iraq: its mark parts thousands, and «787» will have none.)
        if (a.Decimals == 0 && a.Token.Text.IndexOfAny(PageText.Seps) >= 0) return;
        int mark = a.Token.Text.LastIndexOfAny(PageText.Seps);
        memory.Pointed = mark >= 0 && a.Token.Text.Length - mark - 1 >= 2 ? Math.Min(memory.Pointed + 1, 50) : 0;
    }

    static void LearnDay(DayFound day, ReaderMemory memory, DateTime now)
    {
        if (!day.Printed || day.Time is not { } t) return;
        bool live = day.HasTime && Math.Abs((t.TimeOfDay - now.TimeOfDay).TotalMinutes) <= 10;
        if (day.Away == 0 || !live) { if (day.Away == 0) memory.AwaySeen = 0; return; }
        if (memory.Away == day.Away) memory.AwaySeen = Math.Min(memory.AwaySeen + 1, 9);
        else { memory.Away = day.Away; memory.AwaySeen = 1; }
    }

    static void LearnNumbers(Sheet s, Reading r, ReaderMemory memory)
    {
        // (The numbers of the owner's own row are followed whatever their labels say.)
        string? shown = memory.Numbers.FirstOrDefault(n => n.Taught) is { } mine ? NumberCandidate.RowOf(mine.Key) : null;
        bool His(NumberCandidate c) => shown != null && NumberCandidate.RowOf(c.Key) == shown;
        var here = NumberReader.Collect(s, r.Codes, His).Where(c => c.Rank > -1 || His(c)).GroupBy(c => c.Key).Select(g => g.First()).ToList();
        foreach (var n in memory.Numbers) n.Idle++;
        foreach (var c in here)
        {
            string text = c.Text.Length > 40 ? c.Text.Substring(c.Text.Length - 40) : c.Text;
            var n = memory.Numbers.FirstOrDefault(x => x.Key == c.Key);
            if (n == null) { memory.Numbers.Add(new LearnedNumber { Key = c.Key, Last = text }); continue; }
            n.Idle = 0;
            if (NumberCandidate.Normal(n.Last) == text) { n.Same++; n.Grew = 0; continue; }
            long? step = NumberCandidate.Growth(NumberCandidate.Normal(n.Last), text);
            n.Grew = step is > 0 and <= 50 ? Math.Min(n.Grew + 1, 50) : 0;
            if (n.Grew > 0) n.Step = Math.Max(n.Step, (int)step!.Value);
            n.Changed = Math.Min(n.Changed + 1, 50);
            n.Same = 0;
            n.Last = text;
        }
        // «MC#01  07941», «Customer 51723  Order 41»: the owner's row holds two numbers. The one that stays the same on two
        // sales is not the invoice's, nor is one that jumps when the other grows.
        if (memory.Numbers.FirstOrDefault(n => n.Taught) is { Grew: 0 } wrong && wrong.Same + wrong.Changed > 0)
        {
            bool named = wrong.Changed > 0 && here.Any(c => c.Key == wrong.Key && c.Rank >= 2);
            var better = here.Where(c => His(c) && c.Key != wrong.Key && (!named || c.Rank >= 2)).Select(c => memory.Numbers.First(n => n.Key == c.Key)).FirstOrDefault(n => n.Same == 0 && (n.Grew >= 1 || wrong.Changed == 0 && n.Changed >= 1));
            if (better != null) { wrong.Taught = false; better.Taught = true; }
        }
        while (memory.Numbers.Count > NumberPlaces) memory.Numbers.Remove(memory.Numbers.OrderBy(n => n.Taught ? 1 : 0).ThenByDescending(n => n.Idle).First());
    }

    /// <summary>The owner saw this very result and left it as right: its places count as shown by him.</summary>
    public static bool Confirm(ReceiptPage page, ReadResult result, ReaderMemory memory, DateTime now) =>
        result.TotalRow >= 0 && Teach(page, result.InvoiceMade || result.InvoiceNo == null ? -1 : result.InvoiceRow, result.TotalRow, memory, now, result.Total);

    /// <summary>
    /// The shop owner pointed at the row of the invoice number and at the row of the total on this very page (indexes of
    /// page.Rows; invoiceRow -1: there is no number). Both places are kept as confirmed by a person: later papers of the same
    /// layout are read there with certainty, unless their arithmetic clearly says otherwise. False when a row holds no value.
    /// </summary>
    public static bool Teach(ReceiptPage page, int invoiceRow, int totalRow, ReaderMemory memory, DateTime now) => Teach(page, invoiceRow, totalRow, memory, now, null);

    /// <summary>
    /// The owner typed the total and the number as his paper shows them (rows: where he touched, or -1; number: null when his papers
    /// print none). Doubt: nothing was learned, this shop's own papers say otherwise; insist says that he looked again.
    /// </summary>
    public static Told Tell(ReceiptPage page, int invoiceRow, string? number, int totalRow, decimal total, ReaderMemory memory, DateTime now, bool insist = false) =>
        OwnerWord.Tell(page, invoiceRow, number, totalRow, total, memory, now, insist);

    /// <summary>The same picture read again with what he typed: when its own sums now give his total, the digits he named are this shop's.</summary>
    public static void Checked(ReadResult again, decimal total, ReaderMemory memory)
    {
        // (One sum may be the same wrong digit twice, «1 x 12.450 = 12.450»: two sums, or the digits wait for another paper.)
        if (again.Total == total && again.Solid >= 2) memory.Digits.Agreed(); else memory.Digits.Wait();
    }

    internal static bool Teach(ReceiptPage page, int invoiceRow, int totalRow, ReaderMemory memory, DateTime now, decimal? total)
    {
        if (page.Runs.Count == 0 || totalRow < 0 || totalRow >= page.Rows.Count || invoiceRow >= page.Rows.Count) return false;
        var s = Sheet.Read(page, memory.Decimals, memory.Cells)[0];
        foreach (var h in PaperReader.Headings(s).Where(h => !memory.Headings.Contains(h)).Take(8).ToList()) memory.Headings.Add(h);
        while (memory.Headings.Count > 16) memory.Headings.RemoveAt(0);
        int Mine(int pageRow) => s.Rows.FindIndex(r => r.Tokens.Any(t => t.PageRow == pageRow));
        int at = Mine(totalRow);
        if (at < 0 || Places.Shown(s, at, total) is not { } amount) return false;
        // «TOTAL 3 | 600»: the row he showed holds two cells. They are one amount unless only the plain reading adds up.
        if (total == null && Coins.Beside(s, amount) is { } two)
        {
            var joined = Sheet.Read(page, null, two.shown)[0];
            bool Adds(Sheet x, long v) => TotalReader.Read(x, null, null) is var t && t.Value == v && t.Best!.Proofs.Values.Any(p => p.Kind != ProofKind.Repeat);
            if (Places.Shown(joined, at, null) is { } whole && (Adds(joined, whole.Units) || !Adds(s, amount.Units))) (s, amount, memory.Cells) = (joined, whole, two.shown);
        }
        NumberCandidate? number = null;
        if (invoiceRow >= 0)
        {
            int row = Mine(invoiceRow);
            // Of several numbers on the row: never one that stayed the same, then by a real label, then the one that grew since the
            // sale before («Table 16  Invoice 290073», «Customer 51723  Order 41»).
            LearnedNumber? Known(NumberCandidate c) => memory.Numbers.FirstOrDefault(n => n.Key == c.Key);
            bool Grew(NumberCandidate c) => Known(c) is { } n && (n.Grew > 0 || NumberCandidate.Growth(NumberCandidate.Normal(n.Last), c.Text) is > 0 and <= 50);
            var on = row < 0 ? new List<NumberCandidate>() : NumberReader.Collect(s, TaxCodes.Read(page.Codes), c => c.Token.Row == row).Where(c => c.Token.Row == row)
                .OrderBy(c => Known(c) is { Changed: 0 } n && (n.Same >= 1 || NumberCandidate.Normal(n.Last) == c.Text && memory.Sales > 1) ? 1 : 0)
                .ThenByDescending(c => c.Rank >= 2 ? c.Rank : 0).ThenByDescending(Grew).ThenByDescending(c => c.Rank).ThenByDescending(c => c.Order).ThenByDescending(c => c.Text.Count(char.IsDigit)).ToList();
            number = on.FirstOrDefault();
            if (number == null) return false;
            foreach (var c in on.Skip(1).Where(c => Known(c) == null)) memory.Numbers.Add(new LearnedNumber { Key = c.Key, Last = c.Text });
        }
        if (memory.Cells != 0) memory.Decimals = Math.Abs(memory.Cells);
        // (A scale that nothing on the paper tells is fixed only by the total he saw and confirmed.)
        if (total != null || !s.Habit.Unsure) memory.Decimals ??= s.Habit.Decimals;
        // «مجموع الأصناف 12.00» and under it «المبلغ المستحق 12.00»: he pointed at one of two rows that say the same today. The one
        // whose word is a total's is the place; the other one is a total only as long as nothing is added or taken off.
        int place = s.Amounts.Where(a => a.Money && a.Units == amount.Units && !a.Negative && a.Row != at && TotalReader.Word(a) >= 2.4 && !a.Borrowed).OrderByDescending(TotalReader.Word).ThenByDescending(a => a.Row).FirstOrDefault() is { } twin
            && TotalReader.Word(amount) < 1.4 ? twin.Row : at;
        Places.Learn(s, memory, amount.Units, place, taught: true);
        Point(memory, new[] { amount });
        memory.TaughtNoNumber = invoiceRow < 0;
        string? before = memory.Numbers.FirstOrDefault(n => n.Taught)?.Key;
        foreach (var n in memory.Numbers) n.Taught = false;
        if (number != null)
        {
            var n = memory.Numbers.FirstOrDefault(x => x.Key == number.Key);
            // The same phone number on both papers he showed: no number of a sale.
            if (n != null && before == n.Key && number.Rank < 1.5 && NumberCandidate.Normal(n.Last) == number.Text) n.Same = Math.Max(n.Same, 2);
            if (n == null) memory.Numbers.Add(n = new LearnedNumber { Key = number.Key, Last = number.Text });
            n.Taught = true;
        }
        return true;
    }
}
