namespace DaymanDesk.Core;

/// <summary>Desk 3: the last receipt of the queue, for «الأرقام غير صحيحة» in the setup window.</summary>
public sealed partial class DeskAgent
{
    Tuple<PaperRead, ReadResult, string>? _lastRead;

    /// <summary>The last sale-like paper as the owner sees it, to show which rows hold the two numbers; null when there is none.</summary>
    public FieldConfirmation? LastPaperToConfirm()
    {
        lock (_lock)
        {
            if (_lastRead is not { } last) return _pending;
            return _pending = Confirmation(last.Item1, last.Item2, last.Item3);
        }
    }

    static FieldConfirmation Confirmation(PaperRead read, ReadResult r, string printer) => new()
    {
        Lines = read.Page!.Lines, InvoiceLine = r.InvoiceRow, TotalLine = r.TotalRow, InvoiceNo = r.InvoiceNo, Total = r.Total, At = Amman.Now,
        FromImage = read.Kind == ReceiptKind.Image, Page = read.Page, Printer = printer,
    };
}
