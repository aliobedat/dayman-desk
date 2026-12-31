namespace DaymanDesk.Core;

/// <summary>Desk 3: a QR slip ready to print: ESC/POS bytes, and what a slip drawn through the driver needs.</summary>
public sealed class Slip
{
    public Slip(string url, byte[] escPos, string? invoiceNo, bool raw, string? caption = null) { Url = url; EscPos = escPos; InvoiceNo = invoiceNo; Raw = raw; Caption = caption ?? QrReceipt.FixedCaption; }
    /// <summary>The words above the QR.</summary>
    public string Caption { get; }
    public string Url { get; }
    public byte[] EscPos { get; }
    /// <summary>As printed on the receipt; null when the receipt has none.</summary>
    public string? InvoiceNo { get; }
    /// <summary>The left and right end of the shop's receipts, as parts of the driver's page (SlipWays.Area); null: not known.</summary>
    public (double Left, double Right)? Ink { get; init; }
    /// <summary>The receipt itself came as ESC/POS: the printer speaks it, no need to ask the driver.</summary>
    public bool Raw { get; }
}

/// <summary>Desk 3: tells from what a printer's driver makes of a small page whether the printer speaks ESC/POS.</summary>
public static class PrinterLanguage
{
    /// <summary>The words the test page draws: a text-only driver sends them as they are.</summary>
    public const string TestText = "Dayman 123";

    /// <summary>
    /// ESC/POS: the page is one of its pictures (GS v 0, GS ( L, ESC *), or the bare words (the Generic / Text Only driver, which
    /// shops put on receipt printers). Everything else (PCL, PostScript, XPS, Star, labels, a maker's own commands, nothing at
    /// all): the driver draws the slip, which is right on any printer.
    /// </summary>
    public static bool IsEscPos(byte[] drawn)
    {
        for (int i = 0; i + 1 < drawn.Length && i < 256; i++)
            if (drawn[i] == 0x1B && (drawn[i + 1] is 0x1D or 0x1E)) return false; // Star line mode
        for (int i = 0; i + 3 < drawn.Length && i < 1024; i++)
            if (drawn[i] == 0x1B && drawn[i + 1] == '*' && drawn[i + 2] == 'r' && (drawn[i + 3] is (byte)'A' or (byte)'R')) return false; // Star raster
        if (drawn.Length < 1000 && drawn.All(b => b is >= 0x20 and < 0x7F or 0x0A or 0x0D or 0x0C or 0x09 or 0))
        {
            string text = System.Text.Encoding.ASCII.GetString(drawn);
            return text.Contains(TestText) && !text.Contains('"');
        }
        var job = EscPosParser.Parse(drawn);
        return !job.ForeignFormat && job.RasterCommands > 0 && job.TruncatedRaster == 0 && job.RasterBytes >= job.TotalBytes * 0.3;
    }
}

/// <summary>Desk 3: what a job of a queue turned out to be, for the listener.</summary>
public enum PaperForm
{
    /// <summary>A printer command: no paper came out.</summary>
    Nothing,
    /// <summary>The POS sends ESC/POS text itself.</summary>
    RawText,
    /// <summary>Printer bytes that hold a picture or an unknown language: maybe made by the driver before the queue.</summary>
    RawDrawn,
    /// <summary>The POS's own drawing: text with places, or a picture Desk draws itself.</summary>
    Drawing,
    Unreadable,
}
