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

    readonly List<string> _held = new();

    /// <param name="read">What was read, where the record does not hold it.</param>
    public void Add(ReceiptRecord rec, string version, ReadResult? read = null)
    {
        var r = read ?? rec.Result ?? new ReadResult();
        string decision = rec.NonReceipt || r.Kind is not (PaperKind.Sale or PaperKind.Unknown) ? "no sale" : rec.Copy ? "copy" : r.Certain ? "qr" : "unsure";
        string F(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture) is { } s && s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"").Replace("\n", " ").Replace("\r", "") + "\"" : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
        string line = string.Join(",", new object?[]
        {
            rec.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), rec.Printer, r.Name == PaperName.None ? r.Kind.ToString() : r.Name.ToString(), decision,
            r.Total?.ToString("0.000", CultureInfo.InvariantCulture), r.InvoiceMade ? "" : r.InvoiceNo, r.InvoiceMade ? "1" : "", r.Certain ? "" : rec.Status, rec.OcrMs, version,
        }.Select(F));
        lock (_lock)
        try
        {
            Directory.CreateDirectory(_dir);
            string file = Path.Combine(_dir, rec.At.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".csv");
            if (!File.Exists(file))
            {
                File.WriteAllText(file, Head + "\r\n", new UTF8Encoding(true));
                foreach (var old in Directory.GetFiles(_dir, "*.csv").OrderByDescending(f => f, StringComparer.Ordinal).Skip(KeepDays)) File.Delete(old);
            }
            File.AppendAllText(file, string.Concat(_held) + line + "\r\n", new UTF8Encoding(false));
            _held.Clear();
        }
        // (Open in Excel: nobody may write to it. The lines go with the next paper.)
        catch (IOException) { if (_held.Count < 500) _held.Add(line + "\r\n"); }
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
            read = new { total = read.Total, sure = read.TotalCertain, why = Cut(read.TotalWhy, 200), row = read.TotalRow, number = Number(no), numberSure = read.InvoiceCertain, made = read.InvoiceMade, numberWhy = Cut(read.InvoiceWhy, 200), numberRow = read.InvoiceRow },
            truth = truth is { } t ? new { total = t.Total, number = Number(t.Number) } : null,
            rows = page.Rows.Zip(Rows(page), (r, t) => r.Zip(t, (x, says) => (X: x, Says: says))).Take(250).Select(r => r.Take(40).Select(q => new object[] { Cut(q.Says, 160), Math.Round(q.X.X), Math.Round(q.X.Y), Math.Round(q.X.Width), Math.Round(q.X.Height), (q.X.Bold ? 1 : 0) | (q.X.Sure ? 2 : 0) | (q.X.Torn ? 4 : 0) })),
        }, Json);
    }

    static string Cut(string? t, int most) => t == null ? "" : t.Length <= most ? t : t.Substring(0, most);

    /// <summary>The same kind of trouble on the same design: one case of it is enough, and how often it came is counted.</summary>
    public static string Signature(ReceiptPage page, string cause, string driver)
    {
        // (What the design prints on every paper: its words of receipts and where they stand, never its numbers.)
        string design = string.Join("|", Rows(page).Select(r => string.Join(" ", r.SelectMany(t => t.Split(' ')).Where(w => w.Length > 1 && w.All(char.IsLetter) && !Masked(w)))).Where(l => l.Length > 0));
        ulong h = 14695981039346656037;
        foreach (char c in cause + "\n" + driver + "\n" + design) { h ^= c; h *= 1099511628211; }
        return h.ToString("x16", CultureInfo.InvariantCulture);
    }

    static bool Masked(string w) => w.All(c => c is 'س' or 'x' or 'X');

    /// <summary>What stands on these rows is a person's: «الزبون», «هاتف», «عنوان», «Deliver to».</summary>
    static readonly HashSet<string> Persons = new("الزبون زبون العميل عميل للعميل للزبون الاسم اسم السيد السيده الهاتف هاتف تلفون تليفون موبايل جوال محمول واتساب واتس العنوان عنوان شارع عماره شقه طابق حي المندوب سائق السائق الموظف البائع الكاشير كاشير بائع موظف customer client name phone tel mobile mob whatsapp address street floor deliver driver cashier waiter server guest mr mrs ms email".Split(' ').Select(w => PageText.Canon(w)), StringComparer.Ordinal);
    /// <summary>Words of receipts that are people's names too: they stay only among other words of receipts.</summary>
    static readonly HashSet<string> Names = new("علي على امين بيان زين رجاء مثنى نداء موفق ولاء هديه سند صالح صالحه قابل جبر تاجر صراف نقاط صافي كامل شامل وحيد مختار bill mark dana dian grace stan rose may april june frank rich art mina mal mersi".Split(' ').Select(w => PageText.Canon(w)), StringComparer.Ordinal);
    static readonly System.Text.RegularExpressions.Regex WordRx = new(@"\p{L}[\p{L}\p{Mn}]*", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The page with nobody in it, row by row, piece by piece.</summary>
    static List<List<string>> Rows(ReceiptPage page)
    {
        var all = new List<List<string>>();
        bool below = false; // «العميل» alone on its row: the next one is his name
        foreach (var row in page.Rows)
        {
            var words = row.SelectMany(x => WordRx.Matches(x.Text).Cast<System.Text.RegularExpressions.Match>()).Select(m => PageText.Canon(PageText.Fold(m.Value))).ToList();
            bool person = words.Any(Persons.Contains);
            bool hide = person || below && words.Count > 0;
            // «0791  234  567» in three pieces is one number.
            var digits = row.Where(x => x.Text.Trim().Length > 0 && x.Text.All(c => char.IsDigit(c) || c is ' ' or '-' or '+' or '(' or ')' or '/')).Select(x => x.Text).ToList();
            bool split = digits.Count > 1 && string.Concat(digits) is var d && d.Count(char.IsDigit) >= 8 && d.TrimStart(' ', '(', '+') is { Length: > 0 } t && (t[0] is '0' or '٠' || d.Contains("962") || d.Contains('+'));
            bool friends = words.Any(w => Lexicon.Knows(w) && !Names.Contains(w)) && words.All(w => Lexicon.Knows(w)) || words.Count == 1 && row.Any(x => x.Text.Any(char.IsDigit));
            all.Add(row.Select(x => hide || split && digits.Contains(x.Text) ? Hidden(x.Text, hide) : Text(x.Text, friends)).ToList());
            below = person && row.All(x => WordRx.Matches(x.Text).Cast<System.Text.RegularExpressions.Match>().All(m => Persons.Contains(PageText.Canon(PageText.Fold(m.Value)))) && !x.Text.Any(char.IsDigit));
        }
        return all;
    }

    /// <summary>A person's row: its labels stay, every other letter and digit is covered.</summary>
    static string Hidden(string text, bool words) => new(WordRx.Replace(text, m => !words || Persons.Contains(PageText.Canon(PageText.Fold(m.Value))) ? m.Value : Cover(m.Value))
        .Select(c => c is >= '٠' and <= '٩' ? '٩' : char.IsDigit(c) ? '9' : c == '@' ? '#' : c).ToArray());

    static string Cover(string w) => new(w.Select(c => c < 0x250 ? char.IsUpper(c) ? 'X' : 'x' : 'س').ToArray());

    /// <summary>Words of receipts as they are, all others as so many «س» or «x»; long numbers by their last three digits.</summary>
    /// <param name="names">Words that are people's names too may stay: everything beside them is a word of receipts.</param>
    public static string Text(string text, bool names = false)
    {
        var o = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            int a = i;
            if (char.IsLetter(text[i]))
            {
                while (i < text.Length && (char.IsLetter(text[i]) || char.GetUnicodeCategory(text[i]) == UnicodeCategory.NonSpacingMark)) i++;
                string w = text.Substring(a, i - a);
                o.Append(Lexicon.Knows(w) && (names || !Names.Contains(PageText.Canon(PageText.Fold(w)))) ? w : Cover(w));
            }
            else if (char.IsDigit(text[i]))
            {
                // (Marks inside stay: «06-555 0122», «079.123.4567» and «079/1234567» are one number.)
                int k;
                while (i < text.Length && (char.IsDigit(text[i]) || (k = Next(text, i)) > i)) i = char.IsDigit(text[i]) ? i + 1 : Next(text, i);
                o.Append(Long(text.Substring(a, i - a)));
            }
            else { o.Append(text[i] == '@' ? '#' : text[i]); i++; }
        }
        return o.ToString();
    }

    /// <summary>Where the number goes on after the marks at i, or i when it ends there.</summary>
    static int Next(string t, int i)
    {
        int k = i;
        while (k < t.Length && k - i < 3 && "-/. ()".IndexOf(t[k]) >= 0) k++;
        return k > i && k < t.Length && char.IsDigit(t[k]) ? k : i;
    }

    static readonly System.Text.RegularExpressions.Regex ClockRx = new(@"^(?<a>\d{1,4})(?<m>[-/.])(?<b>\d{1,2})\k<m>(?<c>\d{1,4})(?: +\d{1,2})?$", System.Text.RegularExpressions.RegexOptions.Compiled);
    /// <summary>Money beside money: «12.500  3  37.500», «1.234.500».</summary>
    static readonly System.Text.RegularExpressions.Regex MoneyRx = new(@"^(?:(?!0\d)\d{1,6}\.\d{1,3}|(?!0)\d{1,3}(?:\.\d{3})+|\d{1,4})(?: +(?:(?!0\d)\d{1,6}\.\d{1,3}|(?!0)\d{1,3}(?:\.\d{3})+|\d{1,4}))*$", System.Text.RegularExpressions.RegexOptions.Compiled);

    static string Long(string n)
    {
        string latin = new(n.Select(c => c is >= '٠' and <= '٩' ? (char)(c - '٠' + '0') : c).ToArray());
        int digits = n.Count(char.IsDigit), at = 0;
        if (digits < 6 || Day(latin) || latin.Contains('.') && MoneyRx.IsMatch(latin)) return n;
        return new(n.Select(c => char.IsDigit(c) && ++at <= digits - 3 ? c is >= '٠' and <= '٩' ? '٩' : '9' : c).ToArray());
    }

    static bool Day(string n)
    {
        if (ClockRx.Match(n) is not { Success: true } m) return false;
        int a = int.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture), b = int.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture), c = int.Parse(m.Groups["c"].Value, CultureInfo.InvariantCulture);
        static bool Year(int y, int length) => length == 4 && y is >= 2000 and < 2100 || length == 2;
        static bool Date(int d, int mo) => d is >= 1 and <= 31 && mo is >= 1 and <= 12;
        return Year(a, m.Groups["a"].Length) && m.Groups["a"].Length == 4 && Date(c, b) || Year(c, m.Groups["c"].Length) && m.Groups["a"].Length <= 2 && (Date(a, b) || Date(b, a));
    }

    static string? Number(string? no) => no == null ? null : Text(no);
}

/// <summary>The cases of this PC, newest kept: one file for each kind of trouble, with how often it came.</summary>
public sealed class CaseBook
{
    public const int Most = 200;
    /// <summary>A case longer than this stays here: the server keeps 64 KB of it in its own, wider form.</summary>
    const int MostBytes = 48_000;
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
            foreach (var old in Directory.GetFiles(_dir, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).Skip(Most)) { File.Delete(old); File.Delete(Path.ChangeExtension(old, ".n")); File.Delete(Path.ChangeExtension(old, ".s")); }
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

    /// <summary>The cases the server has not seen in this state (never, or come more often since), those with the owner's truth first.</summary>
    public IReadOnlyList<(string Signature, string Json, int Times)> Unsent(int most, int bytes)
    {
        lock (_lock)
        {
            var o = new List<(string, string, int)>();
            if (!Directory.Exists(_dir)) return o;
            foreach (var x in Directory.GetFiles(_dir, "*.json").Select(f => (File: f, Json: File.ReadAllText(f), Times: Number(f, ".n")))
                .Where(x => x.Times != Number(x.File, ".s")).OrderBy(x => x.Json.Contains("\"truth\":null") ? 1 : 0).ThenBy(x => x.File, StringComparer.Ordinal))
            {
                int size = Encoding.UTF8.GetByteCount(x.Json) + 80;
                if (o.Count >= most) break;
                if (size > bytes || size > MostBytes) continue;
                // (A file that a power cut left half written would spoil the whole letter.)
                try { using var _ = JsonDocument.Parse(x.Json); } catch (JsonException) { File.Delete(x.File); continue; }
                bytes -= size;
                o.Add((Path.GetFileNameWithoutExtension(x.File), x.Json, x.Times));
            }
            return o;
        }
    }

    /// <summary>The server has them (or will never take them): a case is sent again only when it came again.</summary>
    public void Sent(IEnumerable<(string Signature, string Json, int Times)> cases)
    {
        lock (_lock) foreach (var c in cases) File.WriteAllText(Path.Combine(_dir, c.Signature + ".s"), c.Times.ToString(CultureInfo.InvariantCulture));
    }

    static int Number(string file, string kind) => File.Exists(Path.ChangeExtension(file, kind)) && int.TryParse(File.ReadAllText(Path.ChangeExtension(file, kind)), out int n) ? n : kind == ".n" ? 1 : 0;
}

/// <summary>How the program read, in numbers: one line a day and version, 40 days. No paper, no amount.</summary>
public sealed class DayBook
{
    public const int KeepDays = 40;
    /// <summary>Upper ends of the times counted (ms): the share of papers under each tells the slowest 5%.</summary>
    static readonly int[] Ends = { 10, 20, 35, 50, 75, 100, 150, 200, 300, 400, 600, 800, 1000, 1500, 2000, 3000, 5000, 10000, 60000 };

    public sealed class Line
    {
        public string Day { get; set; } = "";
        public string Engine { get; set; } = "";
        public int Papers { get; set; }
        public int Sales { get; set; }
        public int Sure { get; set; }
        public int Corrected { get; set; }
        public int Wrong { get; set; }
        public int[] Times { get; set; } = new int[Ends.Length];
        public bool Sent { get; set; }

        public int P95Ms
        {
            get
            {
                int all = Times.Sum(), seen = 0;
                for (int i = 0; i < Times.Length; i++) if ((seen += Times[i]) * 20L >= all * 19L && all > 0) return Ends[i];
                return 0;
            }
        }
    }

    readonly string _file;
    readonly object _lock = new();
    List<Line>? _lines;

    public DayBook(string file) => _file = file;

    public void Paper(DateTime at, string engine, bool sale, bool sure, long ms) => Change(at, engine, l =>
    {
        l.Papers++;
        if (sale) { l.Sales++; if (sure) l.Sure++; }
        int i = Array.FindIndex(Ends, e => ms <= e);
        l.Times[i < 0 ? Ends.Length - 1 : i]++;
    });

    /// <summary>The owner gave the right numbers of a paper; wrong: the program had been sure of others.</summary>
    public void Corrected(DateTime at, string engine, bool wrong) => Change(at, engine, l => { l.Corrected++; if (wrong) l.Wrong++; });

    /// <summary>The days that are over and not sent yet.</summary>
    public IReadOnlyList<Line> Unsent(DateTime today) { lock (_lock) return Lines().Where(l => !l.Sent && string.CompareOrdinal(l.Day, Key(today)) < 0).ToList(); }

    public void Sent(IEnumerable<Line> lines) { lock (_lock) { foreach (var l in lines) l.Sent = true; Save(); } }

    void Change(DateTime at, string engine, Action<Line> change)
    {
        lock (_lock)
        {
            var lines = Lines();
            var l = lines.Find(x => x.Day == Key(at) && x.Engine == engine);
            if (l == null)
            {
                lines.Add(l = new Line { Day = Key(at), Engine = engine });
                lines.Sort((a, b) => string.CompareOrdinal(a.Day, b.Day));
                if (lines.Count > KeepDays) lines.RemoveRange(0, lines.Count - KeepDays);
            }
            change(l);
            l.Sent = false;
            Save();
        }
    }

    static string Key(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    List<Line> Lines()
    {
        if (_lines != null) return _lines;
        try { if (File.Exists(_file)) _lines = JsonSerializer.Deserialize<List<Line>>(File.ReadAllText(_file)); } catch (JsonException) { }
        _lines ??= new();
        _lines.RemoveAll(l => l.Times.Length != Ends.Length);
        return _lines;
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, JsonSerializer.Serialize(_lines));
    }
}
