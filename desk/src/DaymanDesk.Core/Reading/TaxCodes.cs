using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>What the QR codes and barcodes of a paper say: a tax QR's total and time, a document number, a refund.</summary>
internal sealed class CodeFacts
{
    public decimal? Total, Tax;
    public DateTime? Time;
    /// <summary>The seller's tax number: never the invoice number.</summary>
    public string? Seller;
    public string? Number;
    public bool Refund;
    /// <summary>Codes that are only a value (a barcode): the invoice number when it is also printed.</summary>
    public List<string> Plain = new();
}

/// <summary>
/// Reads e-invoice codes: ZATCA's base64 list of tag, length, value and its look-alikes (1 seller, 2 tax number, 3 time,
/// 4 total with tax, 5 tax; other tags skipped), and codes made of named values: a URL's query, JSON, «A:..*O:12.50».
/// </summary>
internal static class TaxCodes
{
    static readonly HashSet<string> TotalNames = new(StringComparer.OrdinalIgnoreCase)
    { "s", "am", "amount", "amt", "total", "totalamount", "total_amount", "totalwithvat", "grandtotal", "sum", "tot", "totale", "importe", "prc", "price", "o", "odenecek", "vergidahil", "toplam", "invoicetotal", "ukupno", "payable", "valor" };
    static readonly HashSet<string> TaxNames = new(StringComparer.OrdinalIgnoreCase) { "tax", "vat", "taxtotal", "vattotal", "totalvat", "vatamount", "taxamount", "n", "iva" };
    static readonly HashSet<string> NumberNames = new(StringComparer.OrdinalIgnoreCase) { "no", "invoice", "invoiceno", "invoicenumber", "invoice_no", "inv", "number", "bill", "billno", "receipt", "receiptno", "docno", "g", "i", "invno" };

    public static CodeFacts Read(IReadOnlyList<string> codes)
    {
        var f = new CodeFacts();
        foreach (var raw in codes.Take(12))
        {
            string code = raw?.Trim() ?? "";
            if (code.Length == 0 || code.Length > 6000) continue;
            if (Tlv(code, f)) continue;
            var named = Named(code);
            if (named.Count > 0) { Take(named, f); continue; }
            if (code.Length <= 40 && code.IndexOf(' ') < 0 && code.Any(char.IsDigit)) f.Plain.Add(code);
        }
        return f;
    }

    static bool Tlv(string code, CodeFacts f)
    {
        byte[] b;
        if (code.Length < 16 || code.IndexOf("://", StringComparison.Ordinal) >= 0 || code[0] == '{') return false;
        try { b = Convert.FromBase64String(code.PadRight((code.Length + 3) / 4 * 4, '=')); }
        catch (FormatException)
        {
            if (code.Length % 2 != 0 || !code.All(Uri.IsHexDigit)) return false;
            b = new byte[code.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(code.Substring(2 * i, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }
        var tags = new Dictionary<int, string>();
        for (int i = 0; i + 1 < b.Length;)
        {
            int tag = b[i], len = b[i + 1];
            i += 2;
            if (len >= 0x81 && len <= 0x82 && tag > 5) // a long value (a signature) with its length in one or two more bytes
            {
                int n = len - 0x80;
                if (i + n > b.Length) break;
                len = 0;
                for (int k = 0; k < n; k++) len = len << 8 | b[i + k];
                i += n;
            }
            if (i + len > b.Length) break;
            if (!tags.ContainsKey(tag)) tags[tag] = Encoding.UTF8.GetString(b, i, len);
            i += len;
        }
        if (!tags.TryGetValue(4, out var total) || !tags.ContainsKey(1) || Number(total) is not { } t) return false;
        f.Total ??= t;
        if (tags.TryGetValue(5, out var tax)) f.Tax ??= Number(tax);
        if (tags.TryGetValue(2, out var seller)) f.Seller ??= new string(seller.Where(char.IsLetterOrDigit).ToArray());
        if (tags.TryGetValue(3, out var time) && DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)) f.Time ??= at;
        return true;
    }

    static readonly Regex Json = new(@"""([^""]{1,40})""\s*:\s*""?([^"",}]{0,80})""?", RegexOptions.Compiled);
    static readonly Regex Query = new(@"[?&;#]([A-Za-z_]{1,24})=([^&;#\s]{0,80})", RegexOptions.Compiled);

    static List<(string, string)> Named(string code)
    {
        var r = new List<(string, string)>();
        if (code[0] == '{') foreach (Match m in Json.Matches(code)) r.Add((m.Groups[1].Value, m.Groups[2].Value));
        else if (code.IndexOf('*') > 0 && code.IndexOf(':') is 1 or 2)
            foreach (var part in code.Split('*')) { int c = part.IndexOf(':'); if (c > 0) r.Add((part.Substring(0, c), part.Substring(c + 1))); }
        else if (code.IndexOf('=') > 0) foreach (Match m in Query.Matches(code.IndexOf('?') < 0 ? "?" + code : code)) r.Add((m.Groups[1].Value, m.Groups[2].Value));
        return r;
    }

    static void Take(List<(string name, string value)> named, CodeFacts f)
    {
        foreach (var (name, value) in named)
        {
            if (TotalNames.Contains(name) && Number(value) is { } t && t > 0) f.Total ??= t;
            else if (TaxNames.Contains(name) && Number(value) is { } x && value.IndexOf('.') > 0) f.Tax ??= x;
            else if (NumberNames.Contains(name) && value.Length is >= 1 and <= 40 && value.Any(char.IsDigit)) f.Number ??= Uri.UnescapeDataString(value);
            // A Russian receipt: n=2 is a refund; a Portuguese one: D:NC, a credit note; a Turkish one: tip IADE.
            if (name == "n" && value == "2" && named.Any(p => p.name == "fn") || name == "D" && value == "NC" || name == "tip" && value.StartsWith("IADE", StringComparison.OrdinalIgnoreCase)) f.Refund = true;
        }
    }

    static decimal? Number(string s)
    {
        s = new string(s.Where(c => char.IsDigit(c) || c is '.' or ',' or '-').ToArray());
        if (s.IndexOf('.') < 0 && s.IndexOf(',') == s.Length - 3 && s.Length > 3) s = s.Replace(',', '.');
        s = s.Replace(",", "");
        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) && v < 1_000_000_000_000m ? v : null;
    }
}
