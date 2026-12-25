using System.Text.Json;

namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the receipts of the setup, where a person sees the numbers beside the paper: he goes on (they are right), or
/// shows on which rows they stand. The pages live in their records, in memory only.
/// </summary>
public sealed partial class DeskAgent
{
    /// <summary>What a record keeps of its paper, to read it again or to print its slip a little later.</summary>
    sealed class KeptPaper
    {
        public Paper Paper = null!;
        public PaperRead Read = null!;
        public string Printer = "";
        public PaperLane Lane = null!;
    }

    static ReceiptRecord RecordOf(KeptPaper k, ReadResult r) => new()
    {
        At = k.Paper.At, Kind = k.Read.Kind, InvoiceNo = r.InvoiceNo, Total = r.Total, Confidence = r.Certain ? 1 : r.TotalCertain || r.InvoiceCertain ? 0.5 : 0,
        Printer = k.Printer, OcrMs = k.Read.OcrMs, NonReceipt = k.Read.Nothing || (k.Read.Page != null && !SaleLike(r)),
        Page = k.Read.Page, Result = r, Kept = k,
    };

    /// <summary>What this paper gives when these rows hold the two numbers (-1: it prints no invoice number). Nothing is learned.</summary>
    public ReadResult Try(ReceiptRecord paper, int invoiceRow, int totalRow)
    {
        if (paper.Kept is not KeptPaper { Read.Page: { } page } k) return new ReadResult();
        lock (_reader)
        {
            string? json = _cfg.Read(c => c.Memories.TryGetValue(k.Printer, out var m) ? JsonSerializer.Serialize(m, DeskApiClient.Json) : null);
            var copy = (json == null ? null : JsonSerializer.Deserialize<ReaderMemory>(json, DeskApiClient.Json)) ?? NewMemory();
            if (!SmartReader.Teach(page, invoiceRow, totalRow, copy, TillTime)) return new ReadResult();
            copy.Seen.Clear();
            return ReadPage(page, copy, TillTime);
        }
    }

    /// <summary>The owner showed the two rows on this paper (invoiceRow -1: it prints no number). Null when learned, else the Arabic reason.</summary>
    public string? TeachPaper(ReceiptRecord paper, int invoiceRow, int totalRow)
    {
        if (paper.Kept is not KeptPaper { Read.Page: { } page } k) return "لم تعد هذه الفاتورة في ذاكرة البرنامج. اطبع فاتورة أخرى.";
        var was = paper.Result ?? new ReadResult();
        if (ConfirmFields(Confirmation(k.Read, was, k.Printer), invoiceRow, totalRow) is { } reason) return reason;
        Forget(k.Printer);
        if (was.Certain && (was.TotalRow != totalRow || was.InvoiceRow != invoiceRow))
        {
            // The one thing that must never happen: sure, and wrong. We want to know of each.
            _log.Error("the owner corrected a receipt that was read as certain");
            _ = ReportAsync("error", "other", $"the owner corrected a certain receipt: total row {was.TotalRow} -> {totalRow} ({was.TotalWhy}), invoice row {was.InvoiceRow} -> {invoiceRow} ({was.InvoiceWhy})",
                SampleOf(page), force: true);
        }
        return null;
    }

    /// <summary>The owner saw these numbers beside the papers and went on: their places count as confirmed by a person.</summary>
    public void ConfirmPapers(IEnumerable<ReceiptRecord> papers)
    {
        foreach (var p in papers.Where(p => p.Page != null && p.Result?.Total != null).ToList())
        {
            Learn(p.Printer ?? "", m => SetupReader.Confirm(p.Page!, p.Result!, m, TillTime));
            if (!p.Result!.Certain) Forget(p.Printer ?? "");
        }
    }

    /// <summary>
    /// The reader gives a paper it knows the number it gave it then. After a person said what is right, that is over: every paper
    /// is read afresh (one with a printed number gives that, one without gives the same made one).
    /// </summary>
    void Forget(string printer) => Learn(printer, m => m.Seen.Clear());

    /// <summary>The same paper with what the reader knows now; what happened to it (its slip, the server) stays.</summary>
    public ReceiptRecord ReadAgain(ReceiptRecord paper)
    {
        if (paper.Kept is not KeptPaper { Read.Page: not null } k) return paper;
        var again = RecordOf(k, Judge(k.Read, k.Printer));
        again.Status = paper.Status;
        again.QrPrinted = paper.QrPrinted;
        again.Registered = paper.Registered;
        again.Unsure = !again.Result!.Certain && !again.NonReceipt;
        return again;
    }

    /// <summary>
    /// A paper that is sure now and was not when it printed: registered, and its slip printed, unless a newer paper came out
    /// after it (then the slip would lie under the wrong one).
    /// </summary>
    public async Task<ReceiptRecord> SettleAsync(ReceiptRecord paper)
    {
        var rec = ReadAgain(paper);
        if (paper.Registered || paper.Kept is not KeptPaper k || rec.Result is not { Certain: true } r) return rec;
        rec.Unsure = false;
        await JudgePaperAsync(k.Paper, k.Read, r, k.Printer, k.Lane, rec, new TaskCompletionSource<bool>()).ConfigureAwait(false);
        _log.Info($"paper settled by the owner: {(rec.QrPrinted ? "qr" : "no qr")}");
        if (rec.Registered) Count(c =>
        {
            c.TodayRegistered++;
            c.TodayNotRegistered = Math.Max(0, c.TodayNotRegistered - 1);
            if (rec.QrPrinted) c.TodayQr++;
        });
        return rec;
    }

    static FieldConfirmation Confirmation(PaperRead read, ReadResult r, string printer) => new()
    {
        Lines = read.Page!.Lines, InvoiceLine = r.InvoiceRow, TotalLine = r.TotalRow, InvoiceNo = r.InvoiceNo, Total = r.Total, At = Amman.Now,
        FromImage = read.Kind == ReceiptKind.Image, Page = read.Page, Printer = printer,
    };
}

/// <summary>
/// Stands in for SmartReader.Confirm(page, result, memory, now) until the reader has it: the rows it read are taught as they are.
/// A paper without a number is not «this shop prints none»: only the owner's own words say that, and the reader may still find
/// the number that grows from paper to paper.
/// </summary>
static class SetupReader
{
    public static void Confirm(ReceiptPage page, ReadResult r, ReaderMemory memory, DateTime now)
    {
        if (r.TotalRow < 0) return;
        var (none, numbers) = (memory.TaughtNoNumber, memory.Numbers.Where(n => n.Taught).ToList());
        bool number = !r.InvoiceMade && r.InvoiceRow >= 0;
        SmartReader.Teach(page, number ? r.InvoiceRow : -1, r.TotalRow, memory, now);
        if (number) return;
        memory.TaughtNoNumber = none;
        foreach (var n in numbers) n.Taught = true;
    }
}
