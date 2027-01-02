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
            string? json = MemoryOf(k.Printer) is { } known ? _cfg.Read(_ => JsonSerializer.Serialize(known, DeskApiClient.Json)) : null;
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
        Corrected(k, was, invoiceRow, totalRow);
        return null;
    }

    /// <summary>The owner showed or typed the numbers of his own receipt: its printer is confirmed, and a paper that was sure and wrong is told of.</summary>
    /// <param name="other">He typed the numbers: whether they are others than the program read. Null: he showed rows.</param>
    void Corrected(KeptPaper k, ReadResult was, int invoiceRow, int totalRow, bool? other = null)
    {
        ConfirmPrinter(k.Printer); // he showed the numbers of his receipt on its paper
        Forget(k.Printer);
        bool wrong = was.Certain && (other ?? was.TotalRow != totalRow || was.InvoiceRow != invoiceRow);
        try { Days?.Corrected(_now().DateTime, _version + EnginePack.Running, wrong); } catch (Exception ex) { _log.Warn("day not counted: " + ex.GetType().Name); }
        if (wrong)
        {
            // The one thing that must never happen: sure, and wrong. We want to know of each.
            _log.Error("the owner corrected a receipt that was read as certain");
            Count(c => c.TodayCorrected++);
            _ = ReportAsync("error", "other", $"the owner corrected a certain receipt: total row {was.TotalRow} -> {totalRow} ({was.TotalWhy}), invoice row {was.InvoiceRow} -> {invoiceRow} ({was.InvoiceWhy})",
                SampleOf(k.Read.Page!), force: true);
        }
    }

    public const string LookAgain = "هذا يخالف ما قرأه البرنامج على فواتيرك السابقة. راجع الورقة، وإن كنت متأكداً فاضغط «حفظ» مرة أخرى.";

    /// <summary>
    /// The owner typed what his paper says, where a digit was read wrong (rows: the lines he touched; number: null when his papers print
    /// none). The same paper is then read again: only when its own sums give his total do the digits he named count as this printer's.
    /// Null when learned, LookAgain when this shop's papers say otherwise (insist: he looked), else the Arabic reason.
    /// </summary>
    public async Task<string?> TellPaperAsync(ReceiptRecord paper, int invoiceRow, string? number, int totalRow, decimal total, bool insist = false)
    {
        if (paper.Kept is not KeptPaper { Read.Page: { } page } k) return "لم تعد هذه الفاتورة في ذاكرة البرنامج. اطبع فاتورة أخرى.";
        var told = Told.NotFound;
        Learn(k.Printer, m => told = SmartReader.Tell(page, invoiceRow, number, totalRow, total, m, TillTime, insist));
        if (told == Told.Doubt) return LookAgain;
        if (told == Told.NotFound) return "لم يجد البرنامج هذا الرقم في السطر الذي اخترته. تأكد من السطر ومن الرقم.";
        Answered();
        var was = paper.Result ?? new ReadResult();
        bool other = was.Total != total || number != null && !was.InvoiceMade && was.InvoiceNo != null && DeskSigner.NormalizeInvoice(number) != DeskSigner.NormalizeInvoice(was.InvoiceNo);
        Corrected(k, was, invoiceRow, totalRow, other);
        _log.Info("the owner typed the numbers of a receipt");
        KeepCase(page, was, was.Certain && other ? "certain-wrong" : "typed", k.Printer, (total, number));
        var again = new ReadResult();
        if (k.Read.Kind == ReceiptKind.Image)
        {
            try
            {
                var read = await ReadPaperAsync(new Paper { Content = k.Paper.Content, At = k.Paper.At }, k.Printer, trying: true).ConfigureAwait(false);
                if (read.Page != null) { again = Judge(read, k.Printer); if (again.Total == total) k.Read = read; }
            }
            catch (Exception ex) { _log.Warn("the corrected paper was not read again: " + ex.GetType().Name); } // its file is gone: the digits wait for the next receipt
        }
        Learn(k.Printer, m => SmartReader.Checked(again, total, m));
        return null;
    }

    /// <summary>The questions about unsure papers are answered, here and on the dashboard.</summary>
    void Answered()
    {
        lock (_lock)
        {
            if (_remote != null) _appliedSampleId = _remote.SampleId;
            _pending = null; _remote = null; _remoteProblem = null;
            foreach (var lane in _lanes.Values) lane.Unsure = 0;
        }
    }

    /// <summary>The owner saw these numbers beside the papers and went on: their places count as confirmed by a person.</summary>
    public void ConfirmPapers(IEnumerable<ReceiptRecord> papers)
    {
        papers = papers.ToList();
        foreach (var printer in papers.Select(p => p.Printer).Distinct()) ConfirmPrinter(printer);
        foreach (var p in papers.Where(p => p.Page != null && p.Result?.Total != null).ToList())
        {
            Learn(p.Printer ?? "", m =>
            {
                var (none, shown) = (m.TaughtNoNumber, m.Numbers.Where(n => n.Taught).ToList());
                SmartReader.Confirm(p.Page!, p.Result!, m, TillTime);
                if (p.Result!.InvoiceRow >= 0) return;
                // «بلا رقم» left standing is not his word that his papers print none: only the button of PickRowsForm says that. The
                // reader may still find the number that grows from paper to paper, and the cashier's entry of it must meet ours.
                m.TaughtNoNumber = none;
                foreach (var n in shown) n.Taught = true;
            });
            if (!p.Result!.Certain) Forget(p.Printer ?? "");
        }
        // The dashboard's own question about these papers, if one waits there, is answered too.
        Answered();
    }

    /// <summary>The setup's papers all say that they are no sale: we hear why, and see the last one's rows only from a confirmed printer.</summary>
    public Task ReportNoSaleAsync(ReceiptRecord paper) => paper.Kept is KeptPaper { Read.Page: { } page } k
        ? ReportAsync("warn", "parse_failed", "setup: no paper is a sale, the last one: " + PaperSummary(k.Read, paper.Result ?? new ReadResult()), Trusted(k.Printer) ? SampleOf(page) : null, force: true) : Task.CompletedTask;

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
        again.Unconfirmed = !Trusted(k.Printer);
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
            if (paper.Unconfirmed) c.TodayReceipts++;
            c.TodayRegistered++;
            if (!paper.Unconfirmed) c.TodayNotRegistered = Math.Max(0, c.TodayNotRegistered - 1);
            if (rec.QrPrinted)
            {
                c.TodayQr++;
                if (paper.Missed is { } was && c.TodayMissed.TryGetValue(was, out int n)) c.TodayMissed[was] = Math.Max(0, n - 1);
            }
        });
        return rec;
    }

    /// <summary>
    /// The setup's last step: a slip that shows on the owner's phone what Desk read of this receipt, and four digits he types. No
    /// code, no receipt, no number of a receipt is used, and the server writes nothing. Null while the server has not told us our
    /// claim address or taken our key (no internet): the check waits, the setup is not over.
    /// </summary>
    public (Slip Slip, string Number)? CheckSlip(ReceiptRecord receipt)
    {
        var c = _cfg.Current;
        if (receipt.Total is not { } total || Signer() is not { } signer || !c.KeyRegistered || c.DeviceNumber is not int num || !ValidClaimBase(c.ClaimBase)) return null;
        string invoice = DeskSigner.NormalizeInvoice(receipt.Result?.InvoiceMade == true ? "" : receipt.InvoiceNo ?? "");
        if (invoice.Length > 40) invoice = invoice.Substring(0, 40);
        uint salt = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0); // in the place of a receipt's number: each check slip has its own digits
        string token = DeskSigner.CheckToken(DeskSigner.Payload(num, salt, (long)Math.Round(total * 1000m), DeskSigner.Day(_now()), invoice), signer);
        string url = DeskSigner.CheckUrl(c.ClaimBase!, token);
        var read = (receipt.Kept as KeptPaper)?.Read;
        return (new Slip(url, QrReceipt.Build(url, read?.CodePage, read?.CodeTable, caption: QrReceipt.CheckCaption, head: read?.Head ?? 0), invoice.Length > 0 ? invoice : null, read?.TakesEscPos == true, QrReceipt.CheckCaption) { Ink = InkOf(receipt.Printer ?? "", read?.Page) },
            DeskSigner.CheckNumber(token));
    }

    static FieldConfirmation Confirmation(PaperRead read, ReadResult r, string printer) => new()
    {
        Lines = read.Page!.Lines, InvoiceLine = r.InvoiceRow, TotalLine = r.TotalRow, InvoiceNo = r.InvoiceNo, Total = r.Total, At = Amman.Now,
        FromImage = read.Kind == ReceiptKind.Image, Page = read.Page, Printer = printer,
    };
}
