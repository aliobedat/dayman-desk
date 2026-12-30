namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the three lines of the setup window without the window: what each paper means, when to ask whether the numbers are
/// right and whether the QR slip came out, and how far the shop is (SetupStage, what the server shows the owner and us).
/// It keeps the last papers with their pages, in memory only.
/// </summary>
public sealed class SetupSteps
{
    public const string Paired = "paired", Listening = "listening", FirstPaper = "first_paper", FirstSale = "first_sale", QrPrinted = "qr_printed";
    static readonly string[] Order = { Paired, Listening, FirstPaper, FirstSale, QrPrinted };
    public const int SalesWanted = 2;

    /// <summary>Forward only (a new pairing starts again). True when the stage changed.</summary>
    public static bool Advance(ConfigStore cfg, string stage)
    {
        if (Array.IndexOf(Order, stage) <= Array.IndexOf(Order, cfg.Current.SetupStage)) return false;
        cfg.Update(c => c.SetupStage = stage);
        return true;
    }

    public static bool Done(DeskConfig c) => c.SetupStage == QrPrinted;

    /// <summary>Paired and listening, but the owner's receipts never came: the window opens again at the next start.</summary>
    public static bool Unfinished(DeskConfig c) => c.Listen && c.Paired && c.QrEnabled && c.SetupStage != null && !Done(c);

    /// <summary>A setup file with a code this paired PC was not paired with: another shop's, or a new file of the same one.</summary>
    public static bool OtherShop(DeskConfig c, string? code) => c.Paired && code != null && DeskAgent.CleanPairCode(code) != c.PairedCode;

    /// <summary>Replaced, never changed: the window reads it from its own thread.</summary>
    List<ReceiptRecord> _sales = new();
    /// <summary>The printer of the two sales shown, and what came from others meanwhile: two papers of two printers never stand side by side.</summary>
    string _printer = "";
    readonly Dictionary<string, List<ReceiptRecord>> _others = new();
    bool _slip, _accepted, _answered;
    int _refused;

    /// <summary>The last two different sales read, oldest first.</summary>
    public IReadOnlyList<ReceiptRecord> Sales => _sales;
    public ReceiptRecord? LastPaper { get; private set; }
    /// <summary>The last paper was one of the two sales again: the owner is asked for another one.</summary>
    public bool Repeated { get; private set; }
    /// <summary>A slip with numbers the owner corrected is out: he is told to throw it away.</summary>
    public bool BadSlip { get; private set; }

    /// <summary>Papers that say of themselves that they are no sale, while no sale came yet.</summary>
    public int NotSales { get; private set; }

    public bool SalesDone => _sales.Count >= SalesWanted;
    /// <summary>The last paper has rows but no total was found on it, and nothing says that it is another document: the owner shows the rows.</summary>
    public ReceiptRecord? Unread => !SalesDone && LastPaper is { Page.Lines.Count: >= 3, Total: not > 0, Result.Kind: PaperKind.Unknown or PaperKind.Sale or PaperKind.Other } p ? p : null;
    /// <summary>
    /// Two sales read, no slip came out because the owner has not said that this printer prints his receipts, or because the reader is
    /// not sure of one: he says whether they are his and the numbers right.
    /// </summary>
    public bool AskNumbers => SalesDone && !_slip && !_accepted && !_answered && _refused == 0 && _sales.Any(s => s.Unconfirmed || Unsure(s));
    /// <summary>The printer the two sales came from.</summary>
    public string Printer => _printer;
    /// <summary>The numbers are settled, but no slip could go behind a receipt yet: the next one brings it.</summary>
    public bool OneMore => SalesDone && !_slip && !AskNumbers && _refused == 0 && !_answered;
    public static bool Unsure(ReceiptRecord r) => r.Result is { Certain: false };
    /// <summary>
    /// A slip was sent to the printer: the check slip follows, and the owner types the digits his phone shows. Only that ends the
    /// setup; a window he closed answers nothing, however many slips were sent.
    /// </summary>
    public bool AskQr => SalesDone && _slip && !_answered;
    public bool Finished { get; private set; }
    /// <summary>Both ways of printing the slip were refused.</summary>
    public bool SlipFailed => _refused >= 2;

    /// <summary>A paper came through. Returns the stage it reaches.</summary>
    public string Paper(ReceiptRecord r)
    {
        LastPaper = r;
        Repeated = false;
        if (Unread == null && r.NonReceipt && r.Page != null && _sales.Count == 0) NotSales++;
        if (r.NonReceipt || r.Total is not > 0) return FirstPaper;
        NotSales = 0;
        if (r.QrPrinted)
        {
            _slip = true;
            BadSlip = false;
        }
        string from = r.Printer ?? "";
        if (_sales.Count == 0) _printer = from;
        else if (from != _printer)
        {
            var own = _others.TryGetValue(from, out var before) ? before : new List<ReceiptRecord>();
            _others[from] = own;
            // What he is looking at stays until the other printer has two sales as well, and for good once he said yes.
            if (SalesDone && (_accepted || own.Count + 1 < SalesWanted || Same(own, r) >= 0))
            {
                if (Same(own, r) < 0) own.Add(r);
                if (own.Count > SalesWanted) own.RemoveAt(0); // (each holds its whole paper: a day of sales would fill the memory)
                return FirstSale;
            }
            (_others[_printer], _sales, _printer) = (_sales, own, from);
        }
        // The same number and total: the same receipt again. The same number on another total is a number read wrong, and both are shown.
        int same = Same(_sales, r);
        if (same >= 0)
        {
            // (A till that prints two copies: the second comes by itself, nobody printed the wrong thing.)
            Repeated = !SalesDone && (r.At - _sales[same].At).Duration() > TimeSpan.FromSeconds(20);
            Put(same, r); // the second read of a paper may know more
            return FirstSale;
        }
        _sales = _sales.Skip(_sales.Count + 1 - SalesWanted).Append(r).ToList();
        return FirstSale;
    }

    static int Same(List<ReceiptRecord> sales, ReceiptRecord r) => r.InvoiceNo == null ? -1 : sales.FindIndex(s => s.InvoiceNo == r.InvoiceNo && s.Total == r.Total);

    void Put(int at, ReceiptRecord r) => _sales = _sales.Select((s, i) => i == at ? r : s).ToList();

    /// <summary>The paper a correction starts from: the one nobody could read, else a sale the reader was not sure of, else the newest one.</summary>
    public ReceiptRecord? ToCorrect => Unread ?? _sales.LastOrDefault(s => s.Page != null && Unsure(s)) ?? _sales.LastOrDefault(s => s.Page != null);

    /// <summary>The owner said that the numbers shown are right.</summary>
    public void Accept() => _accepted = true;

    /// <summary>
    /// The owner showed the rows on one paper: all papers are read again with that (a paper nobody could read becomes a sale). A slip
    /// that already came out with a corrected receipt is worth nothing, so the question about it waits for a new one.
    /// </summary>
    public void Corrected(ReceiptRecord paper, Func<ReceiptRecord, ReceiptRecord> readAgain)
    {
        _accepted = true;
        _slip = false;
        BadSlip |= paper.QrPrinted;
        bool among = _sales.Contains(paper);
        _sales = _sales.Select(readAgain).Where(s => s.Total is > 0).ToList();
        if (among) LastPaper = _sales.LastOrDefault();
        else if (readAgain(paper) is { NonReceipt: false, Total: > 0 } now) { bool slip = _slip; Paper(now); _slip = slip; }
    }

    /// <summary>A sale got its slip after the owner settled its numbers.</summary>
    public void Settled(ReceiptRecord was, ReceiptRecord now)
    {
        int i = _sales.IndexOf(was);
        if (i >= 0) Put(i, now);
        if (LastPaper == was) LastPaper = now;
        if (now.QrPrinted) _slip = true;
    }

    /// <summary>Both ways were refused and the printer was seen to: the check begins again.</summary>
    public void CheckAgain() { _refused = 0; _answered = false; _slip = true; }

    /// <summary>The owner's answer: the digits were right, or no slip came out (or none that a phone reads). False asks the caller to try the other way of printing; the question comes back with its slip.</summary>
    public void Answer(bool came)
    {
        if (came) { _answered = Finished = true; return; }
        _refused++;
        _slip = false;
        _answered = SlipFailed;
    }

    /// <summary>The other way of printing has just printed a slip: ask again.</summary>
    public void SlipPrinted() => _slip = true;

    /// <summary>A new pairing begins from nothing.</summary>
    public void Restart()
    {
        _sales = new List<ReceiptRecord>();
        _others.Clear();
        _printer = "";
        LastPaper = null;
        Repeated = BadSlip = _slip = _accepted = _answered = Finished = false;
        _refused = NotSales = 0;
    }
}
