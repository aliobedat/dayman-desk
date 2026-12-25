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
    /// <summary>The sale's date and time as printed, when one is read with confidence.</summary>
    public DateTime? PrintedTime { get; init; }
    /// <summary>A reprint of an older sale (its printed day is not today): no QR.</summary>
    public bool Old { get; init; }
    public bool Certain => Kind == PaperKind.Sale && TotalCertain && InvoiceCertain && !Old;
}

/// <summary>What the reader learned from one printer's papers. Stored in config.json, so plain properties only.</summary>
public sealed class ReaderMemory
{
    /// <summary>
    /// How many decimals this shop's money prints (0, 2 or 3): learned from a paper that shows it, or set by the program
    /// when it knows the shop's currency. It decides only what a page leaves open: «12.500» with no currency.
    /// </summary>
    public int? Decimals { get; set; }
}

/// <summary>Desk 3: reads a receipt it has never seen, by its arithmetic, its layout and what changes between receipts.</summary>
public static class SmartReader
{
    /// <summary>Reads one paper. Never changes the memory. now: the corrected local time of the shop.</summary>
    public static ReadResult Read(ReceiptPage page, ReaderMemory memory, DateTime now)
    {
        var total = Total(page, memory);
        return new ReadResult
        {
            Kind = total.Value > 0 ? PaperKind.Sale : PaperKind.Unknown,
            Total = total.Value > 0 ? total.Value / 1000m : null,
            TotalCertain = total.Certain, TotalWhy = total.Why, TotalRow = total.Row,
        };
    }

    static TotalFound Total(ReceiptPage page, ReaderMemory memory)
    {
        TotalFound? best = null;
        foreach (var sheet in Sheet.Read(page, memory.Decimals))
        {
            var t = TotalReader.Read(sheet, null, null);
            if (best == null || (t.Certain && !best.Certain)) best = t;
            else if (t.Certain && best.Certain && t.Value != best.Value) best.Certain = false;
        }
        return best!;
    }

    /// <summary>Learns from a paper after it was handled (called once per printed paper, in print order).</summary>
    public static void Remember(ReceiptPage page, ReadResult result, ReaderMemory memory, DateTime now) { }
}
