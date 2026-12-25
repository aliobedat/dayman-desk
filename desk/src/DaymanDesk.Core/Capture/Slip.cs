namespace DaymanDesk.Core;

/// <summary>Desk 3: a QR slip ready to print: ESC/POS bytes, and what a slip drawn through the driver needs.</summary>
public sealed class Slip
{
    public Slip(string url, byte[] escPos, string? invoiceNo, bool raw) { Url = url; EscPos = escPos; InvoiceNo = invoiceNo; Raw = raw; }
    public string Url { get; }
    public byte[] EscPos { get; }
    /// <summary>As printed on the receipt; null when the receipt has none.</summary>
    public string? InvoiceNo { get; }
    /// <summary>The receipt itself came as ESC/POS: the printer speaks it, no need to ask the driver.</summary>
    public bool Raw { get; }
}

/// <summary>Desk 3: tells from what a printer's driver makes of a small page whether the printer speaks ESC/POS.</summary>
public static class PrinterLanguage
{
    /// <summary>
    /// ESC/POS: its own commands (GS v 0, GS ( L, GS V, ESC *), or plain text (the Generic / Text Only driver, which shops
    /// put on receipt printers). Everything else (PCL, PostScript, XPS, Star, labels, nothing at all): the driver draws.
    /// </summary>
    public static bool IsEscPos(byte[] drawn)
    {
        if (drawn.Length == 0) return false;
        string head = System.Text.Encoding.ASCII.GetString(drawn, 0, Math.Min(drawn.Length, 64)).TrimStart('\0', ' ', '\r', '\n');
        foreach (var other in new[] { "\u001b%-12345X", "\u001bE", "%!", "%PDF", "PK", "^XA", "\u0010CT~~", "SIZE ", "CLS", "! 0 ", "N\r\n", ") HP-PCL" })
            if (head.StartsWith(other, StringComparison.Ordinal)) return false;
        for (int i = 0; i + 2 < drawn.Length; i++)
        {
            if (drawn[i] == 0x1B && drawn[i + 1] == (byte)'*' && drawn[i + 2] == (byte)'r') return false; // Star raster
            if (drawn[i] == 0x1D && "v(8V*".IndexOf((char)drawn[i + 1]) >= 0) return true;
            if (drawn[i] == 0x1B && drawn[i + 1] == (byte)'*' && (drawn[i + 2] is 0 or 1 or 32 or 33)) return true;
        }
        int text = drawn.Count(b => b is >= 0x20 and < 0x7F or 0x0A or 0x0D or 0x0C or 0x09);
        return drawn.Any(b => b is > 0x20 and < 0x7F) && text >= drawn.Length * 0.95;
    }
}
