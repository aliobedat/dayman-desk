namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the three lines of the setup window without the window: what each paper means, when to ask about the QR slip,
/// and how far the shop is (SetupStage, what the server shows the owner and us).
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

    readonly List<ReceiptRecord> _sales = new();
    /// <summary>The last two different sales read, oldest first.</summary>
    public IReadOnlyList<ReceiptRecord> Sales => _sales;
    public ReceiptRecord? LastPaper { get; private set; }
    /// <summary>The last paper was one of the two sales again: the owner is asked for another one.</summary>
    public bool Repeated { get; private set; }
    /// <summary>So many slips and no word from the owner: they come out (a window he closed answers nothing).</summary>
    public const int Silence = 5;
    bool _slip, _answered;
    int _refused, _slips;

    public bool SalesDone => _sales.Count >= SalesWanted;
    /// <summary>«هل خرجت ورقة عليها كود QR؟»: a slip was sent to the printer and the owner has not said whether it came out.</summary>
    public bool AskQr => SalesDone && _slip && !_answered;
    /// <summary>Two sales read, no slip yet: one more paper settles what is still unsure (an invoice number without a label).</summary>
    public bool OneMore => SalesDone && !_slip && _refused == 0 && !_answered;
    public bool Finished { get; private set; }
    /// <summary>Both ways of printing the slip were refused.</summary>
    public bool SlipFailed => _refused >= 2;

    /// <summary>A paper came through. Returns the stage it reaches.</summary>
    public string Paper(ReceiptRecord r)
    {
        LastPaper = r;
        Repeated = false;
        if (r.NonReceipt || r.Total is not > 0) return FirstPaper;
        if (r.QrPrinted)
        {
            _slip = true;
            if (++_slips >= Silence && _refused == 0) _answered = Finished = true;
        }
        int same = r.InvoiceNo == null ? -1 : _sales.FindIndex(s => s.InvoiceNo == r.InvoiceNo);
        if (same >= 0)
        {
            Repeated = !SalesDone;
            _sales[same] = r; // the second read of a paper may know more
            return FirstSale;
        }
        _sales.Add(r);
        if (_sales.Count > SalesWanted) _sales.RemoveAt(0);
        return FirstSale;
    }

    /// <summary>«الأرقام غير صحيحة» was corrected: the two papers are printed again.</summary>
    public void Restart() { _sales.Clear(); LastPaper = null; Repeated = _slip = _answered = false; _slips = 0; }

    /// <summary>The owner's answer. No: false asks the caller to try the other way of printing; the question comes back with its slip.</summary>
    public void Answer(bool came)
    {
        if (came) { _answered = Finished = true; return; }
        _refused++;
        _slip = false;
        _answered = SlipFailed;
    }

    /// <summary>The other way of printing has just printed a slip: ask again.</summary>
    public void SlipPrinted() => _slip = true;
}
