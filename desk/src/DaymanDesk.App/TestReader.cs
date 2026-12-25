using System.Globalization;
using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// CI only (CI=true and DAYMAN_SIMPLE_READER=1): a reader of the end-to-end test's own receipts («TEST SALE», «INVOICE 12»,
/// «TOTAL 3.500»), to test the queue without the real reader.
/// </summary>
static class TestReader
{
    public static bool On => Environment.GetEnvironmentVariable("CI") == "true" && Environment.GetEnvironmentVariable("DAYMAN_SIMPLE_READER") == "1";

    public static ReadResult Read(ReceiptPage page, ReaderMemory memory, DateTime now)
    {
        string all = string.Join("\n", page.Lines);
        var total = Regex.Match(all, @"TOTAL\s+(\d+\.\d+)");
        var invoice = Regex.Match(all, @"INVOICE\s+(\d+)");
        bool sale = all.Contains("TEST SALE");
        return new ReadResult
        {
            Kind = sale ? PaperKind.Sale : all.Contains("KITCHEN") ? PaperKind.Kitchen : PaperKind.Unknown,
            Total = total.Success ? decimal.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture) : null, TotalCertain = sale && total.Success,
            InvoiceNo = invoice.Success ? invoice.Groups[1].Value : null, InvoiceCertain = invoice.Success,
        };
    }
}
