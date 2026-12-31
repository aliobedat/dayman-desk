using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the ways a POS sends its papers that are not «one sale, one job, one printer» (docs/COMPATIBILITY.md): several papers in one
/// job, one sale on two printers, and a till that goes on printing on another printer.
/// </summary>
public sealed partial class DeskAgent
{
    // ---------- several papers in one job ----------

    static readonly Regex MoneyRx = new(@"(?<![\d.,٫:/-])[\d٠-٩]+[.,٫][\d٠-٩]{2,3}(?![\d.,٫٠-٩:/-])", RegexOptions.Compiled);

    static string Letters(string line) => new(TextNormalizer.Normalize(line).Where(char.IsLetter).ToArray());
    static string Digits(string line) => new(TextNormalizer.Normalize(line).Where(char.IsDigit).ToArray());

    /// <summary>
    /// The job goes on with the cook's ticket after the receipt: a slip behind the job would lie under the ticket. Told by a title of a
    /// kitchen ticket below the last money, and by a line under it that names a thing sold above («مطبخنا مفتوح حتى 12» does not).
    /// </summary>
    static bool KitchenBehind(ReceiptPage page, ReadResult r)
    {
        int last = r.TotalRow;
        for (int i = page.Lines.Count - 1; i > last; i--) if (MoneyRx.IsMatch(page.Lines[i])) { last = i; break; }
        if (last < 0 || page.Rows.Count - last < 3) return false;
        var below = new ReceiptPage(page.Rows.Skip(last + 1).SelectMany(x => x), page.Source, page.Exact, page.Width);
        if (SmartReader.Read(below, NewMemory(), DateTime.MinValue).Kind != PaperKind.Kitchen) return false;
        static IEnumerable<string> Words(string line) => Regex.Split(TextNormalizer.Normalize(line), @"\P{L}+").Where(w => w.Length >= 3);
        var sold = new HashSet<string>(page.Lines.Take(Math.Max(r.TotalRow, 0)).Where(l => MoneyRx.IsMatch(l)).SelectMany(Words));
        return below.Lines.Skip(1).Any(l => l.Any(char.IsDigit) && Words(l).Any(sold.Contains));
    }

    /// <summary>The row of the invoice number stands twice, with two numbers: two receipts in one job (yesterday's printed again, a whole table's bills).</summary>
    static bool TwoSales(ReceiptPage page, ReadResult r)
    {
        if (!page.Exact || r.InvoiceMade || r.InvoiceRow < 0 || r.InvoiceRow >= page.Lines.Count) return false;
        string label = Letters(page.Lines[r.InvoiceRow]), number = Digits(page.Lines[r.InvoiceRow]);
        return label.Length >= 3 && page.Lines.Any(l => Letters(l) == label && Digits(l) is { Length: > 0 } other && other != number);
    }

    // ---------- one sale on two printers ----------

    readonly List<(DateTimeOffset At, decimal Total, string Digits, string No, bool Made)> _sold = new();

    /// <summary>
    /// The name this sale goes by. Two printers print the same sale, and each knows the shop's papers by itself: where one has learned the
    /// printed number and the other goes by the program's own mark, the sale would get two codes. Every digit of the two papers is the
    /// same and one of them names a printed number: one sale, under the name it got first.
    /// </summary>
    string OneName(ReceiptPage page, ReadResult r, string no)
    {
        string digits = string.Concat(page.Lines.Select(Digits));
        lock (_sold)
        {
            _sold.RemoveAll(s => (_now() - s.At).Duration() > CopyWindow);
            foreach (var s in _sold) if (s.Total == r.Total && s.Digits == digits && !(s.Made && r.InvoiceMade)) return s.No;
            _sold.Add((_now(), r.Total ?? 0, digits, no, r.InvoiceMade));
            return no;
        }
    }

    // ---------- the till prints on another printer now ----------

    /// <summary>The owner is adding a printer himself: he answers for it, nothing is followed.</summary>
    public bool AddingPrinter { get; set; }
    /// <summary>Papers of this many other documents on a new printer: it is an office printer, and is left alone.</summary>
    const int Strange = 10;

    /// <summary>Papers of confirmed printers so far. Under _lock.</summary>
    long _own;
    /// <summary>Per printer nobody confirmed: the last sale of the shop seen on it, and how many papers were none. Only its lane touches its entry.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Known, string No, long Own, int Others)> _elsewhere = new();

    /// <summary>
    /// The old printer broke and a new one stands in its place, or the POS was set to another one. The owner said once what his receipts
    /// look like: two different sales that are certain by what is known of a confirmed printer, with no paper on any confirmed printer
    /// between them, and the new printer is his receipt printer too. A second printer that only repeats the receipts (the kitchen's)
    /// never gets there: the first one had them, or prints between them.
    /// </summary>
    void FollowTheTill(PaperRead read, string printer, long own)
    {
        var cfg = _cfg.Current;
        if (!DeskConfig.FollowNewPrinters || AddingPrinter || read.Page == null || !cfg.Listen || !cfg.Paired || Trusted(printer)) return;
        var known = _cfg.Read(c => c.ReceiptPrinters.Where(c.Memories.ContainsKey).ToList());
        if (known.Count == 0) return;
        _elsewhere.TryGetValue(printer, out var before);
        foreach (var old in known)
        {
            if (Judge(read, old) is not { Certain: true, InvoiceNo: { } no }) continue;
            // (The confirmed printer had this very sale: a copy, for the kitchen or the shop.)
            if (_cfg.Read(c => c.Memories[old].Seen.Any(s => s.No == no))) { before.Known = ""; break; }
            long now;
            lock (_lock) now = _own;
            if (before.Known != old || before.Own != now) { _elsewhere[printer] = (old, no, own, before.Others); return; }
            if (before.No == no) return;
            lock (_reader)
            {
                _cfg.Update(c =>
                {
                    c.Follow(old, printer, both: true);
                    // (How a slip goes and which port it has are the other printer's own.)
                    c.SlipWay.Remove(printer);
                    c.PrinterPlaces.Remove(printer);
                });
                _tried.Remove(printer);
                _triedShapes.Remove(printer);
            }
            _elsewhere.TryRemove(printer, out _);
            _log.Info($"the till prints on «{printer}» now: its papers are the receipts known from «{old}»");
            _ = ReportAsync("info", "other", "the till prints on another printer now: followed", force: true);
            return;
        }
        int others = before.Others + 1;
        _elsewhere[printer] = (before.Known, before.No, before.Own, others);
        if (others == Strange) _cfg.Update(c => { if (c.KnownPrinters is { } all && !all.Contains(printer)) all.Add(printer); });
    }
}
