using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DaymanDesk.Core;

/// <summary>
/// The watch («وضع المراقبة»): every paper of the till and what the program would have done with it, one line each, a file a day, on this
/// PC only. The shop's own daily report beside it tells how right the program is before a single point is given.
/// </summary>
public sealed class WatchLog
{
    public const int KeepDays = 60;
    const string Head = "time,printer,paper,decision,total,number,own number,why,ms,version";
    readonly string _dir;
    readonly object _lock = new();

    public WatchLog(string dir) => _dir = dir;
    public string Dir => _dir;

    public void Add(ReceiptRecord rec, string version)
    {
        var r = rec.Result ?? new ReadResult();
        string decision = rec.NonReceipt || r.Kind is not (PaperKind.Sale or PaperKind.Unknown) ? "no sale" : rec.Copy ? "copy" : r.Certain ? "qr" : "unsure";
        string F(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture) is { } s && s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"").Replace("\n", " ").Replace("\r", "") + "\"" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        string line = string.Join(",", new object?[]
        {
            rec.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), rec.Printer, r.Name == PaperName.None ? r.Kind.ToString() : r.Name.ToString(), decision,
            r.Total?.ToString("0.000", CultureInfo.InvariantCulture), r.InvoiceMade ? "" : r.InvoiceNo, r.InvoiceMade ? "1" : "", r.Certain ? "" : rec.Status, rec.OcrMs, version,
        }.Select(F));
        lock (_lock)
        {
            Directory.CreateDirectory(_dir);
            string file = Path.Combine(_dir, rec.At.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");
            if (!File.Exists(file))
            {
                File.WriteAllText(file, Head + "\r\n", new UTF8Encoding(true));
                foreach (var old in Directory.GetFiles(_dir, "*.csv").OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeepDays)) File.Delete(old);
            }
            File.AppendAllText(file, line + "\r\n", new UTF8Encoding(false));
        }
    }
}

/// <summary>
/// A paper that taught the reader something: why it was hard, its rows with every word that no receipt needs taken out, and what the
/// truth was when the owner said it. Nothing in it names a person, a shop or an address. It stays on this PC until the owner lets it go.
/// </summary>
public static class CaseFile
{
    public const int Version = 1;
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="truth">The owner's own numbers, when he gave them.</param>
    public static string Make(ReceiptPage page, ReadResult read, string cause, string engine, string driver, (decimal Total, string? Number)? truth = null)
    {
        string? no = read.InvoiceMade ? null : read.InvoiceNo;
        return JsonSerializer.Serialize(new
        {
            v = Version, cause, engine, driver, source = page.Source, exact = page.Exact, width = Math.Round(page.Width),
            kind = read.Kind.ToString(), name = read.Name.ToString(), currency = read.Currency,
            read = new { total = read.Total, sure = read.TotalCertain, why = read.TotalWhy, row = read.TotalRow, number = Number(no), numberSure = read.InvoiceCertain, made = read.InvoiceMade, numberWhy = read.InvoiceWhy, numberRow = read.InvoiceRow },
            truth = truth is { } t ? new { total = t.Total, number = Number(t.Number) } : null,
            rows = page.Rows.Select(r => r.Select(x => new object[] { Text(x.Text), Math.Round(x.X), Math.Round(x.Y), Math.Round(x.Width), Math.Round(x.Height), (x.Bold ? 1 : 0) | (x.Sure ? 2 : 0) | (x.Torn ? 4 : 0) })),
        }, Json);
    }

    /// <summary>The same kind of trouble on the same design: one case of it is enough, and how often it came is counted.</summary>
    public static string Signature(ReceiptPage page, string cause, string driver)
    {
        // (What the design prints on every paper: its words of receipts and where they stand, never its numbers.)
        string design = string.Join("|", page.Rows.Select(r => string.Join(" ", r.Select(x => Text(x.Text)).SelectMany(t => t.Split(' ')).Where(w => w.Length > 1 && w.All(char.IsLetter) && !Masked(w)))).Where(l => l.Length > 0));
        ulong h = 14695981039346656037;
        foreach (char c in cause + "\n" + driver + "\n" + design) { h ^= c; h *= 1099511628211; }
        return h.ToString("x16", CultureInfo.InvariantCulture);
    }

    static bool Masked(string w) => w.All(c => c is 'س' or 'x' or 'X');

    /// <summary>Words of receipts as they are, all others as so many «س» or «x»; long numbers by their last three digits.</summary>
    public static string Text(string text)
    {
        var o = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            int a = i;
            if (char.IsLetter(text[i]))
            {
                while (i < text.Length && (char.IsLetter(text[i]) || char.GetUnicodeCategory(text[i]) == UnicodeCategory.NonSpacingMark)) i++;
                string w = text.Substring(a, i - a);
                if (Lexicon.Knows(w)) o.Append(w);
                else foreach (char c in w) o.Append(c < 0x250 ? char.IsUpper(c) ? 'X' : 'x' : 'س');
            }
            else if (char.IsDigit(text[i]))
            {
                // (Marks inside stay: «06-555 0122» and «079/1234567» are one number.)
                while (i < text.Length && (char.IsDigit(text[i]) || i + 1 < text.Length && "-/ ".IndexOf(text[i]) >= 0 && char.IsDigit(text[i + 1]))) i++;
                string n = text.Substring(a, i - a);
                int digits = n.Count(char.IsDigit), at = 0;
                bool day = System.Text.RegularExpressions.Regex.IsMatch(n, @"^\d{1,4}([-/])\d{1,2}\1\d{1,4}( \d{1,2})?$");
                foreach (char c in n) o.Append(char.IsDigit(c) && ++at <= digits - 3 && digits >= 6 && !day ? c is >= '٠' and <= '٩' ? '٩' : '9' : c);
            }
            else { o.Append(text[i] == '@' ? '#' : text[i]); i++; }
        }
        return o.ToString();
    }

    static string? Number(string? no) => no == null ? null : Text(no);
}

/// <summary>The cases of this PC, newest kept: one file for each kind of trouble, with how often it came.</summary>
public sealed class CaseBook
{
    public const int Most = 200;
    readonly string _dir;
    readonly object _lock = new();

    public CaseBook(string dir) => _dir = dir;
    public string Dir => _dir;

    /// <summary>True when it is a new one.</summary>
    public bool Add(ReceiptPage page, ReadResult read, string cause, string engine, string driver, (decimal Total, string? Number)? truth = null)
    {
        string name = CaseFile.Signature(page, cause, driver);
        lock (_lock)
        {
            Directory.CreateDirectory(_dir);
            string file = Path.Combine(_dir, name + ".json"), count = Path.Combine(_dir, name + ".n");
            int n = File.Exists(count) && int.TryParse(File.ReadAllText(count), out int had) ? had : 0;
            File.WriteAllText(count, (n + 1).ToString(CultureInfo.InvariantCulture));
            // (One whose truth the owner told says more than one without.)
            if (File.Exists(file) && truth == null) return false;
            File.WriteAllText(file, CaseFile.Make(page, read, cause, engine, driver, truth), new UTF8Encoding(false));
            foreach (var old in Directory.GetFiles(_dir, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).Skip(Most)) { File.Delete(old); File.Delete(Path.ChangeExtension(old, ".n")); }
            return n == 0;
        }
    }

    public IReadOnlyList<(string Json, int Times)> All()
    {
        lock (_lock)
        {
            if (!Directory.Exists(_dir)) return Array.Empty<(string, int)>();
            return Directory.GetFiles(_dir, "*.json").OrderBy(f => f, StringComparer.Ordinal).Select(f => (File.ReadAllText(f), File.Exists(Path.ChangeExtension(f, ".n")) && int.TryParse(File.ReadAllText(Path.ChangeExtension(f, ".n")), out int n) ? n : 1)).ToList();
        }
    }
}
