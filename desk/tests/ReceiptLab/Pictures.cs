using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DaymanDesk.Core;
using Files = System.IO.Path;

namespace DaymanDesk.ReceiptLab;

/// <summary>
/// Pictures of receipts, read by the real OCR (the way «Ocr» only invents its mistakes): -draw writes the papers of a run as
/// rows of boxes, pictures/draw.py paints them as a till does, -pictures reads them with Tesseract through the program's own steps.
/// </summary>
public static class Pictures
{
    public static string Name(int seed, int index) => $"{seed}-{index}";

    /// <summary>One line of JSON for each paper, for draw.py.</summary>
    public static void Write(Bench bench, string dir)
    {
        Directory.CreateDirectory(dir);
        using var o = new StreamWriter(Files.Combine(dir, "papers.jsonl"));
        for (int s = 0; s < bench.Shops; s++)
        {
            var shop = bench.Open(bench.Seed + s);
            for (int i = 0; i < bench.Papers; i++)
            {
                var p = shop.Next();
                o.WriteLine(JsonSerializer.Serialize(new
                {
                    id = Name(bench.Seed + s, i), shop = bench.Seed + s, w = p.Sheet.W, rtl = p.Sheet.Rtl,
                    rows = p.Sheet.Rows.Select(r => new { s = r.Scale, b = r.Bold, c = r.Cells.Select(c => new object[] { c.Text, c.Col, c.Width, (int)c.Align }) }),
                }));
            }
        }
    }

    /// <summary>A binary PBM (P4).</summary>
    public static MonoBitmap Load(string file)
    {
        var b = File.ReadAllBytes(file);
        int at = 0;
        string Word()
        {
            while (b[at] <= 32) at++;
            int from = at;
            while (b[at] > 32) at++;
            return Encoding.ASCII.GetString(b, from, at - from);
        }
        if (Word() != "P4") throw new FormatException(file + " is no P4");
        int w = int.Parse(Word()), h = int.Parse(Word()), row = (w + 7) / 8;
        at++;
        var m = new MonoBitmap(w, h);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) m.Pixels[y * w + x] = (byte)(b[at + y * row + x / 8] >> (7 - x % 8) & 1);
        return m;
    }
}

/// <summary>The same papers with every letter given right (-truth): what the reader would do with perfect eyes, the ceiling of any OCR here.</summary>
public sealed class TrueLetters : IReader
{
    public object NewMemory() => new ReaderMemory();
    static ReceiptPage Page(Paper p)
    {
        var runs = new List<TextRun>();
        double y = 0, col = 10;
        foreach (var r in p.Sheet.Rows)
        {
            double h = 17 * r.Scale;
            foreach (var c in r.Cells)
            {
                string t = c.Text.Trim();
                if (t.Length == 0) continue;
                double w = Math.Min(t.Length * col * r.Scale * 0.9, p.Sheet.W * col), free = Math.Max(0, c.Width * col - w), x = c.Col * col + ((int)c.Align == 1 ? free / 2 : (int)c.Align == 2 ? free : 0);
                if (p.Sheet.Rtl) x = p.Sheet.W * col - x - w;
                runs.Add(new TextRun(t, x, y, w, h, r.Bold));
            }
            y += h * 1.4;
        }
        return new ReceiptPage(runs, "emf", true, p.Sheet.W * col, p.Page.Codes);
    }
    public ReadResult Read(Paper p, object m) { p.Page = Page(p); return SmartReader.Read(p.Page, (ReaderMemory)m, p.Now); }
    public void Remember(Paper p, ReadResult r, object m) => SmartReader.Remember(p.Page, r, (ReaderMemory)m, p.Now);
    public bool Teach(Paper p, int invoiceRow, int totalRow, object m) => SmartReader.Teach(p.Page, invoiceRow, totalRow, (ReaderMemory)m, p.Now);
    public bool Tell(Paper p, string? number, decimal total, object m) => SmartReader.Tell(p.Page, -1, number, -1, total, (ReaderMemory)m, p.Now) == Told.Done;
}

/// <summary>The program's reading of a picture: several readings, two must agree.</summary>
public sealed class PictureReader : IReader
{
    readonly string _dir;
    readonly IOcr? _ocr;
    readonly PrintLetters? _letters;
    public int Readings, Papers;
    public long Ticks;
    public PictureReader(string dir, IOcr? ocr, PrintLetters? letters = null) { _dir = dir; _ocr = ocr; _letters = letters; }

    public object NewMemory() => new ReaderMemory();

    public ReadResult Read(Paper p, object m)
    {
        var memory = (ReaderMemory)m;
        var pages = new List<ReceiptPage>();
        ReadResult Says(ReceiptPage page) => SmartReader.Read(page, memory, p.Now);
        ReadResult All() => pages.Count == 0 ? new ReadResult() : OcrPages.Judge(pages, Says(pages[0]), Says);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        OcrPages.ReadAsync(_ocr, Pictures.Load(Files.Combine(_dir, p.Name + ".pbm")), page =>
        {
            if (page == null) return false;
            pages.Add(page);
            Interlocked.Increment(ref Readings);
            return OcrPages.Enough(All(), pages.Count);
        }, _letters, memory.Digits).GetAwaiter().GetResult();
        var says = All();
        if (!says.Certain) { foreach (var page in pages) page.Done = true; says = All(); }
        Interlocked.Add(ref Ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
        Interlocked.Increment(ref Papers);
        Turned(p);
        p.Page = pages.FirstOrDefault() ?? new ReceiptPage(Array.Empty<TextRun>(), "ocr", false);
        return says;
    }

    /// <summary>«ايصال 01-001407»: in an Arabic line the parts of the number change places on the paper, and the cashier reads them so.</summary>
    internal static void Turned(Paper p)
    {
        foreach (var n in p.Truth.Numbers.ToList())
            foreach (char mark in "-/")
                if (n.Split(mark) is { Length: 2 } two && two[0].All(char.IsDigit) && two[1].All(char.IsDigit) && !p.Truth.Numbers.Contains(two[1] + mark + two[0]) && Arabic(p)) p.Truth.Numbers.Add(two[1] + mark + two[0]);
    }

    static bool Arabic(Paper p) => p.Page.Lines.Any(l => l.Any(c => c is >= '\u0621' and <= '\u066F'));

    public void Remember(Paper p, ReadResult r, object m) => SmartReader.Remember(p.Page, r, (ReaderMemory)m, p.Now);
    public bool Teach(Paper p, int invoiceRow, int totalRow, object m) => SmartReader.Teach(p.Page, invoiceRow, totalRow, (ReaderMemory)m, p.Now);
    public bool Tell(Paper p, string? number, decimal total, object m)
    {
        if (SmartReader.Tell(p.Page, -1, number, -1, total, (ReaderMemory)m, p.Now) != Told.Done) return false;
        var page = p.Page;
        SmartReader.Checked(Read(p, m), total, (ReaderMemory)m);
        p.Page = page;
        return true;
    }
}

/// <summary>
/// The readings of a folder's pictures, kept once in its pages.jsonl (-kept): the reader's own steps over thousands of papers in seconds.
/// The shapes of the digits are not kept, so a shop's own digits do not take part.
/// </summary>
public sealed class KeptReader : IReader
{
    readonly Dictionary<string, List<ReceiptPage>> _pages = new();
    public KeptReader(string file)
    {
        foreach (var line in File.ReadLines(file))
        {
            using var d = JsonDocument.Parse(line);
            _pages[d.RootElement.GetProperty("n").GetString()!] = d.RootElement.GetProperty("p").EnumerateArray().Select(p => new ReceiptPage(
                p.GetProperty("r").EnumerateArray().Select(r => new TextRun(r[0].GetString()!, r[1].GetDouble(), r[2].GetDouble(), r[3].GetDouble(), r[4].GetDouble(), (r[5].GetInt32() & 1) != 0) { Sure = (r[5].GetInt32() & 2) != 0, Torn = (r[5].GetInt32() & 4) != 0 }),
                "ocr", false, p.GetProperty("w").GetDouble(), p.GetProperty("c").EnumerateArray().Select(c => c.GetString()!).ToList())).ToList();
        }
    }

    public object NewMemory() => new ReaderMemory();

    public ReadResult Read(Paper p, object m)
    {
        var memory = (ReaderMemory)m;
        ReadResult Says(ReceiptPage page) => SmartReader.Read(page, memory, p.Now);
        var pages = new List<ReceiptPage>();
        ReadResult says = new();
        foreach (var page in _pages.TryGetValue(p.Name, out var kept) ? kept : new())
        {
            pages.Add(page);
            says = OcrPages.Judge(pages, Says(pages[0]), Says);
            if (OcrPages.Enough(says, pages.Count)) break;
        }
        if (!says.Certain && pages.Count > 0) { foreach (var page in pages) page.Done = true; says = OcrPages.Judge(pages, Says(pages[0]), Says); }
        PictureReader.Turned(p);
        p.Page = pages.FirstOrDefault() ?? new ReceiptPage(Array.Empty<TextRun>(), "ocr", false);
        return says;
    }

    public void Remember(Paper p, ReadResult r, object m) => SmartReader.Remember(p.Page, r, (ReaderMemory)m, p.Now);
    public bool Teach(Paper p, int invoiceRow, int totalRow, object m) => SmartReader.Teach(p.Page, invoiceRow, totalRow, (ReaderMemory)m, p.Now);
    public bool Tell(Paper p, string? number, decimal total, object m) => SmartReader.Tell(p.Page, -1, number, -1, total, (ReaderMemory)m, p.Now) == Told.Done;
}

/// <summary>Tesseract of this system (libtesseract5, tessdata_fast ara and eng as the program ships them). What it said is kept beside the pictures.</summary>
public sealed class SystemTesseract : IOcr
{
    const string Lib = "libtesseract.so.5";
    [DllImport(Lib)] static extern IntPtr TessBaseAPICreate();
    [DllImport(Lib)] static extern int TessBaseAPIInit3(IntPtr h, string? path, string language);
    [DllImport(Lib)] static extern void TessBaseAPISetPageSegMode(IntPtr h, int mode);
    [DllImport(Lib)] static extern int TessBaseAPISetVariable(IntPtr h, string name, string value);
    [DllImport(Lib)] static extern void TessBaseAPISetImage(IntPtr h, byte[] data, int width, int height, int bytes, int stride);
    [DllImport(Lib)] static extern void TessBaseAPISetSourceResolution(IntPtr h, int ppi);
    [DllImport(Lib)] static extern IntPtr TessBaseAPIGetTsvText(IntPtr h, int page);
    [DllImport(Lib)] static extern IntPtr TessBaseAPIGetUTF8Text(IntPtr h);
    [DllImport(Lib)] static extern void TessDeleteText(IntPtr text);

    readonly string? _kept;
    readonly ThreadLocal<(IntPtr Page, IntPtr Line)> _engines;
    public int Asked, Fresh;
    public string? LanguageTag => "tesseract-ara+eng";
    public string? Failure => null;

    public SystemTesseract(string? kept)
    {
        _kept = kept;
        if (kept != null) Directory.CreateDirectory(kept);
        _engines = new(() => (Engine("ara+eng"), Engine("eng")));
    }

    static IntPtr Engine(string language)
    {
        var h = TessBaseAPICreate();
        if (TessBaseAPIInit3(h, null, language) != 0) throw new InvalidOperationException("no tesseract language " + language);
        return h;
    }

    string Ask(MonoBitmap m, string how, Func<string> read)
    {
        Interlocked.Increment(ref Asked);
        string? file = null;
        if (_kept != null)
        {
            using var sha = SHA256.Create();
            sha.TransformBlock(m.Pixels, 0, m.Pixels.Length, null, 0);
            var head = Encoding.ASCII.GetBytes($"{m.Width}x{m.Height} {how}");
            sha.TransformFinalBlock(head, 0, head.Length);
            string name = Convert.ToHexString(sha.Hash!, 0, 12);
            file = Files.Combine(_kept, name.Substring(0, 2), name);
            if (File.Exists(file)) return File.ReadAllText(file);
        }
        Interlocked.Increment(ref Fresh);
        string said = read();
        if (file != null) { Directory.CreateDirectory(Files.GetDirectoryName(file)!); File.WriteAllText(file, said); }
        return said;
    }

    static void Show(IntPtr h, MonoBitmap m)
    {
        var grey = new byte[m.Pixels.Length];
        for (int i = 0; i < grey.Length; i++) grey[i] = m.Pixels[i] != 0 ? (byte)0 : (byte)255;
        TessBaseAPISetImage(h, grey, m.Width, m.Height, 1, m.Width);
        TessBaseAPISetSourceResolution(h, 70); // what the Windows library takes for a picture without one
    }

    static string Take(IntPtr text) { try { return Marshal.PtrToStringUTF8(text) ?? ""; } finally { TessDeleteText(text); } }

    IReadOnlyList<OcrLine>? Page(MonoBitmap image, int mode)
    {
        var lines = new List<OcrLine>();
        int y0 = 0;
        foreach (var part in image.SplitForOcr(4000))
        {
            string tsv = Ask(part, "page " + mode, () =>
            {
                var h = _engines.Value.Page;
                TessBaseAPISetPageSegMode(h, mode);
                Show(h, part);
                return Take(TessBaseAPIGetTsvText(h, 0));
            });
            // level page block par line word left top width height conf text
            var rows = tsv.Split('\n').Select(l => l.Split('\t')).Where(c => c.Length >= 12).ToList();
            foreach (var g in rows.Where(c => c[0] == "5" && c[11].Trim().Length > 0).GroupBy(c => (c[2], c[3], c[4])))
            {
                var box = rows.First(c => c[0] == "4" && (c[2], c[3], c[4]) == g.Key);
                int N(string[] c, int i) => int.Parse(c[i], CultureInfo.InvariantCulture);
                var words = g.Select(c => new OcrWord(c[11].Trim(), N(c, 6), N(c, 6) + N(c, 8))).ToList();
                lines.Add(new OcrLine(string.Join(" ", words.Select(w => w.Text)), N(box, 7) + y0, N(box, 7) + N(box, 9) + y0,
                    words.Where(w => !w.Text.Any(char.IsDigit)).Select(w => (w.Left, w.Right)).ToList(), N(box, 6), N(box, 6) + N(box, 8)) { Words = words });
            }
            y0 += part.Height;
        }
        return lines;
    }

    public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image) => Task.FromResult(Page(image, 4));
    public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult(Page(image, 6));

    public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult<string?>(Ask(crop, "line " + allowedChars, () =>
    {
        var h = _engines.Value.Line;
        TessBaseAPISetVariable(h, "tessedit_char_whitelist", allowedChars);
        TessBaseAPISetPageSegMode(h, 7);
        Show(h, crop);
        return Take(TessBaseAPIGetUTF8Text(h)).Trim();
    }));
}
