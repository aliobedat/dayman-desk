using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>
/// The reader's knowledge apart from the program: its networks and more words, in one signed file. The server names the pack a device
/// should run (a few devices first, then all); a device that is named none goes back to the program's own. A pack counts only when the
/// release key signed it, when it is for this program, and when it passes the exam here, on this PC, at the start. It holds knowledge,
/// never code or settings, and the shop's own learning stays where it is.
/// </summary>
public sealed class EnginePack
{
    const string Magic = "DAYMAN-ENGINE-1";
    public const long MaxBytes = 60L << 20;
    static readonly Regex VersionRx = new(@"^[0-9]{1,6}$", RegexOptions.Compiled);

    public string Version = "", MinApp = "", Words = "", Exam = "[]";
    public byte[] Letters = Array.Empty<byte>(), Letters2 = Array.Empty<byte>();

    /// <summary>"+e7" while a pack runs, else "": part of the engine's name in the counts and cases.</summary>
    public static string Running { get; private set; } = "";

    public void Write(Stream to)
    {
        using var w = new BinaryWriter(to, Encoding.UTF8, leaveOpen: true);
        foreach (var s in new[] { Magic, Version, MinApp, Words, Exam }) w.Write(s);
        foreach (var b in new[] { Letters, Letters2 }) { w.Write(b.Length); w.Write(b); }
    }

    public static EnginePack Read(Stream from)
    {
        using var r = new BinaryReader(from, Encoding.UTF8, leaveOpen: true);
        if (r.ReadString() != Magic) throw new InvalidDataException("not an engine pack");
        var p = new EnginePack { Version = r.ReadString(), MinApp = r.ReadString(), Words = r.ReadString(), Exam = r.ReadString() };
        byte[] Bytes() { int n = r.ReadInt32(); if (n < 0 || n > MaxBytes) throw new InvalidDataException("length"); var b = r.ReadBytes(n); return b.Length == n ? b : throw new EndOfStreamException(); }
        (p.Letters, p.Letters2) = (Bytes(), Bytes());
        if (!VersionRx.IsMatch(p.Version)) throw new InvalidDataException("version");
        return p;
    }

    static string FileIn(string dir) => Path.Combine(dir, "engine.pack");
    static string BadIn(string dir) => Path.Combine(dir, "engine.bad");

    /// <summary>At the program's start, before anything is read: the pack of this PC, or the program's own knowledge. What it did, for the log.</summary>
    public static string Start(string dir, string app, string key = Updater.PublicKeySpki)
    {
        string file = FileIn(dir);
        if (!File.Exists(file)) return "the program's own";
        string version = "";
        try
        {
            if (!Updater.Verify(file, File.ReadAllText(file + ".sig"), key)) throw new InvalidDataException("signature");
            EnginePack p;
            using (var s = File.OpenRead(file)) p = Read(s);
            version = p.Version;
            if (SemVer.IsNewer(p.MinApp, app)) throw new InvalidDataException("for a newer program");
            PrintLetters.Use(p.Letters, p.Letters2);
            Lexicon.Build(p.Words);
            if (Fails(EngineExam.Own.Concat(JsonSerializer.Deserialize<List<EngineExam.Paper>>(p.Exam) ?? new())) is { } failed) throw new InvalidDataException("exam: " + failed);
            Running = "+e" + version;
            return "pack " + version;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Reset();
            // (Not asked for again: the same file would fail again. Another version may come.)
            try { if (version.Length > 0) File.WriteAllText(BadIn(dir), version); File.Delete(file); File.Delete(file + ".sig"); } catch (IOException) { }
            return "pack " + version + " refused (" + ex.Message + "): the program's own";
        }
    }

    /// <summary>The program's own knowledge again.</summary>
    internal static void Reset()
    {
        PrintLetters.Use(null, null);
        Lexicon.Build("");
        Running = "";
    }

    static string? Fails(IEnumerable<EngineExam.Paper> papers) => papers.FirstOrDefault(p => !EngineExam.Passes(p))?.Name;

    /// <summary>What the server named on a heartbeat. The change counts from the program's next start. Null: nothing changed.</summary>
    public static async Task<string?> SyncAsync(HttpClient http, string dir, string? version, string? url, string key = Updater.PublicKeySpki)
    {
        string file = FileIn(dir);
        string? have = null;
        if (File.Exists(file)) try { using var s = File.OpenRead(file); have = Read(s).Version; } catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(url))
        {
            if (!File.Exists(file)) return null;
            File.Delete(file);
            File.Delete(file + ".sig");
            return "pack " + have + " taken back";
        }
        if (version == have || !VersionRx.IsMatch(version!) || File.Exists(BadIn(dir)) && File.ReadAllText(BadIn(dir)) == version) return null;
        Directory.CreateDirectory(dir);
        string part = file + ".part";
        try
        {
            if (!await Updater.DownloadAsync(http, url + ".sig", part + ".sig", Updater.MaxSigBytes).ConfigureAwait(false) || !await Updater.DownloadAsync(http, url!, part, MaxBytes).ConfigureAwait(false)) return "pack " + version + " is not there";
            if (!Updater.Verify(part, File.ReadAllText(part + ".sig"), key)) return "pack " + version + ": bad signature";
            using (var s = File.OpenRead(part)) if (Read(s).Version != version) return "pack " + version + ": another version";
            // (The signature first: a pack without its own is refused at the start, and comes again.)
            File.Copy(part + ".sig", file + ".sig", true);
            File.Copy(part, file, true);
            return "pack " + version + " waits for the next start";
        }
        finally { File.Delete(part); File.Delete(part + ".sig"); }
    }
}

/// <summary>Papers that every engine reads right before it reads a shop's: a sale with its number, and papers that are none.</summary>
public static class EngineExam
{
    public sealed class Paper
    {
        public string Name { get; set; } = "";
        public string[] Lines { get; set; } = Array.Empty<string>();
        /// <summary>A picture instead of lines: width, height and its dots, eight to a byte, base64.</summary>
        public int W { get; set; }
        public int H { get; set; }
        public string Ink { get; set; } = "";
        /// <summary>Null: no sale, or one in doubt: nothing may be given for it.</summary>
        public decimal? Total { get; set; }
        public string? Number { get; set; }
        public int? Decimals { get; set; }
        public DateTime Now { get; set; } = new(2026, 9, 12, 18, 0, 0);
    }

    static Paper Sale(string name, decimal total, string number, params string[] lines) => new() { Name = name, Lines = lines, Total = total, Number = number };
    static Paper None(string name, params string[] lines) => new() { Name = name, Lines = lines };
    static readonly string[] Items = { "قلم  2  1.500  3.000", "دفتر  1  4.250  4.250" };
    static string[] Shop(string head, params string[] foot) => new[] { "مكتبة 7540", head, "فاتورة رقم 5846306", "12/09/2026 17:52" }.Concat(Items).Concat(foot).ToArray();
    static readonly string[] Paid = { "المجموع  7.250", "المدفوع  10.000", "الباقي  2.750" };

    internal static readonly Paper[] Own =
    {
        Sale("arabic", 7.250m, "5846306", Shop("بيع نقدي", Paid)),
        Sale("english", 8.000m, "1042", "CORNER GRILL", "Invoice No: 1042", "Date: 12/09/2026 17:52", "2 x 2.500   5.000", "1 x 3.000   3.000", "TOTAL JOD   8.000", "Cash   10.000", "Change   2.000"),
        Sale("iraq", 12500m, "77120", "مطعم بغداد", "رقم الفاتورة 77120", "12/09/2026 17:52", "كباب  2  5,000  10,000", "شاي  5  500  2,500", "المجموع  12,500 IQD", "المدفوع  15,000", "الباقي  2,500"),
        None("kitchen", "KITCHEN ORDER 55", "Table 4", "2 x Burger no onion", "1 x Cola"),
        None("reprint", Shop("إعادة طباعة", Paid)), None("training", Shop("تدريب فقط", Paid)), None("quote", Shop("عرض سعر", "المجموع  7.250")), None("refund", Shop("مرتجع", Paid)),
        None("void", Shop("ملغاة", Paid)), None("deposit", Shop("عربون فقط", Paid)), None("before it is paid", Shop("حساب مبدئي", "المجموع  7.250")),
        None("day's end", "تقرير يومي", "12/09/2026 23:10", "عدد الفواتير  88", "مبيعات نقدية  420.500", "مبيعات شبكة  210.250", "المجموع  630.750"),
        None("two totals", Shop("بيع نقدي", "المجموع  7.250", "المبلغ النهائي  8.250", "المدفوع  10.000")),
    };

    public static bool Passes(Paper p)
    {
        var memory = new ReaderMemory { Decimals = p.Decimals };
        ReadResult r;
        if (p.W > 0)
        {
            var bits = Convert.FromBase64String(p.Ink);
            var picture = new MonoBitmap(p.W, p.H);
            for (int i = 0; i < p.W * p.H; i++) picture.Pixels[i] = (byte)(bits[i >> 3] >> (i & 7) & 1);
            var pages = new List<ReceiptPage>();
            ReadResult Says(ReceiptPage page) => SmartReader.Read(page, memory, p.Now);
            ReadResult All() => pages.Count == 0 ? new ReadResult() : OcrPages.Judge(pages, Says(pages[0]), Says);
            OcrPages.ReadAsync(null, picture, page => { if (page != null) pages.Add(page); return page != null && OcrPages.Enough(All(), pages.Count); }).GetAwaiter().GetResult();
            r = All();
        }
        else r = SmartReader.Read(ReceiptPage.FromLines(p.Lines), memory, p.Now);
        return p.Total is { } total ? r.Certain && r.Total == total && (p.Number == null || r.InvoiceNo == p.Number) : !r.Certain;
    }
}
