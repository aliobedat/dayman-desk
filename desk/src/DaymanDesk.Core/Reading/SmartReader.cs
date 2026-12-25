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
}

/// <summary>Desk 3: reads a receipt it has never seen, by its arithmetic, its layout and what changes between receipts.</summary>
public static class SmartReader
{
    /// <summary>Reads one paper. Never changes the memory. now: the corrected local time of the shop.</summary>
    public static ReadResult Read(ReceiptPage page, ReaderMemory memory, DateTime now) => new();

    /// <summary>Learns from a paper after it was handled (called once per printed paper, in print order).</summary>
    public static void Remember(ReceiptPage page, ReadResult result, ReaderMemory memory, DateTime now) { }

    /// <summary>The owner showed which rows hold the invoice number and the total (-1: the paper has none).</summary>
    public static void Teach(ReceiptPage page, int invoiceRow, int totalRow, ReaderMemory memory, DateTime now) { }
}
