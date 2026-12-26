using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>
/// WO-130: the receipt matrix every Desk release must pass. Templates x kind (ESC/POS text in 864, 1256, UTF-8, or a
/// GS v 0 picture read by a fake OCR) x transmission x paper, each driven end to end through DeskAgent.ProcessJobAsync.
/// </summary>
public static class ReceiptMatrixTests
{
    const string Base = "https://daymanjo.com/c/shop/s/";
    static readonly string[] Pool = Enumerable.Range(0, 8).Select(i => "K7Q2M9XP" + (char)('A' + i) + "0").ToArray();
    const string InvA = "10432", InvB = "10433";
    const decimal TotA = 6.670m, TotB = 9.500m;

    // ---------- templates ----------

    /// <param name="Confirm">Lines the owner confirmed (invoice, total) on an earlier receipt of this layout; null: heuristics only.</param>
    sealed record Template(string Name, Func<string, decimal, int, string[]> Lines, bool ArabicIndic = false, (int inv, int tot)? Confirm = null);

    static string F(decimal d) => d.ToString("0.000", CultureInfo.InvariantCulture);
    /// <summary>A label and an amount spread over the paper's columns.</summary>
    static string Row(string label, string amount, int cols) => label + new string(' ', Math.Max(1, cols - label.Length - amount.Length)) + amount;
    static string Indic(string s) => new(s.Select(ch => ch is >= '0' and <= '9' ? (char)('٠' + ch - '0') : ch == '.' ? '٫' : ch).ToArray());

    static readonly Template[] Templates =
    {
        new("ar-basic", (i, t, w) => new[] { "مطعم جمرة", "هاتف: 0791234567", "رقم الفاتورة: " + i, "التاريخ: 19/11/2026 18:02",
            Row("شاورما عربي 2", "5.000", w), Row("الإجمالي:", F(t), w), "شكرا لزيارتكم" }),
        new("en-grand", (i, t, w) => new[] { "JAMRA RESTAURANT", "Tel 06 5555555", "Invoice No: " + i, "Date 19/11/2026 18:02",
            Row("Burger x2", "4.000", w), Row("Subtotal", F(t - 0.5m), w), Row("Tax", "0.500", w), Row("Grand Total", F(t) + " JOD", w), "Thank you" }),
        new("mixed", (i, t, w) => new[] { "مطعم جمرة JAMRA", "Invoice رقم الفاتورة " + i, Row("Burger برجر 1", "4.000", w),
            Row("Total المجموع", F(t), w), "شكرا Thank you" }),
        new("label-net", (i, t, w) => new[] { "سوبرماركت النور", "فاتورة رقم: " + i, Row("خبز 2", "0.500", w), Row("حليب 1", "1.250", w),
            Row("صافي المبلغ", F(t), w) }),
        new("boxed-total", (i, t, w) => new[] { "JAMRA", "Invoice No: " + i, Row("Burger", "4.000", w), "+" + new string('-', w - 2) + "+",
            "|" + Row(" TOTAL", F(t) + " |", w - 1), "+" + new string('-', w - 2) + "+" }),
        new("table-header", (i, t, w) => new[] { "مطعم جمرة", "رقم الفاتورة: " + i, "الصنف   الكمية   السعر   المجموع",
            "شاورما   2   " + F((t - 0.750m) / 2) + "   " + F(t - 0.750m), "بيبسي   1   0.750   0.750", Row("الإجمالي:", F(t), w) }), // items add up to the total (a contradiction is refused by design, WO-129)
        new("sub-disc-tax-net", (i, t, w) => new[] { "مطعم جمرة", "رقم الفاتورة: " + i, Row("المجموع الفرعي", "10.000", w),
            Row("الخصم", "1.000", w), Row("الضريبة 16%", "1.440", w), Row("الصافي", F(t), w) }),
        new("cash-change", (i, t, w) => new[] { "JAMRA", "Invoice No: " + i, Row("Burger", "4.000", w), Row("Total", F(t), w),
            Row("Cash", "20.000", w), Row("Change", F(20m - t), w) }),
        new("invoice-variants", (i, t, w) => new[] { "Cafe Rama", "Bill No. " + i, Row("Latte", "3.000", w), Row("Grand Total", F(t), w) }),
        new("invoice-traps", (i, t, w) => new[] { "مطعم جمرة", "Tel: 0791234567", "Date: 2026/11/19 18:02", "Table No: 12", "Order 77",
            "Invoice No: " + i, Row("Burger", "4.000", w), Row("Total", F(t), w) }),
        new("arabic-indic", (i, t, w) => new[] { "مطعم جمرة", "رقم الفاتورة: " + Indic(i), Row("شاورما عربي 2", Indic("5.000"), w),
            Row("الإجمالي:", Indic(F(t)) + " د.أ", w), "شكرا لزيارتكم" }, ArabicIndic: true),
        new("fils", (i, t, w) => new[] { "بقالة الحي", "رقم الفاتورة: " + i, Row("خبز", "500 فلس", w),
            Row("المجموع", ((long)(t * 1000)).ToString(CultureInfo.InvariantCulture) + " فلس", w) }),
        // Al-Hunaini (Dec 2026): the invoice number printed alone, no label, above the item table's header, under a daily
        // queue number (a white-on-black bar on paper) and the cashier line. Learned from the owner's confirmation.
        new("unlabeled-invoice", (i, t, w) => new[] { "الهنيني", "الكاشير: مسائي", "11:27:55PM 12/11/2026", "133", i,
            "السلعة السعر الكمية المجموع", "شاورما 1 " + F(t) + " " + F(t), Row("المجموع", F(t), w) }, Confirm: (4, 7)),
    };

    static readonly string[] KitchenLines = { "طلب مطبخ", "طاولة 4", "شاورما عربي 2", "بدون بصل" };

    // ---------- kinds and paper ----------

    enum Kind { Cp864, Cp1256, Utf8, Image }
    enum Tx { OneCut, OneNoCut, TwoPartsInit, TwoPartsNoInit, TwoCopies, KitchenAfter, DrawerKick, TwoReceipts }

    static byte[] Text(Kind k, IEnumerable<string> lines, bool init, bool cut)
    {
        var o = new List<byte>();
        if (init) o.AddRange(new byte[] { 0x1B, 0x40 });
        if (k == Kind.Cp864) o.AddRange(new byte[] { 0x1B, 0x74, 22 });
        foreach (var l in lines)
        {
            o.AddRange(k switch
            {
                Kind.Cp864 => Cp864(l),
                Kind.Cp1256 => ReceiptAnalyzer.GetDecoder(1256).GetBytes(l),
                _ => Encoding.UTF8.GetBytes(l),
            });
            o.Add(0x0A);
        }
        if (cut) o.AddRange(new byte[] { 0x1B, 0x64, 0x03, 0x1D, 0x56, 0x42, 0x00 });
        return o.ToArray();
    }

    /// <summary>
    /// CP864 as a POS prints it: Arabic in visual order, digit runs left to right. ArabicPrintEncoder.ToVisual counts only
    /// Latin digits as left-to-right, so Arabic-Indic digits are encoded as Latin ones and swapped for CP864's own glyphs.
    /// </summary>
    static byte[] Cp864(string line)
    {
        var latin = new string(line.Select(ch => ch is >= '\u0660' and <= '\u0669' ? (char)('0' + ch - '\u0660') : ch == '\u066B' ? '.' : ch).ToArray());
        var bytes = ArabicPrintEncoder.Encode(latin, 864);
        if (latin == line) return bytes;
        var dec = ReceiptAnalyzer.GetDecoder(864);
        byte Glyph(char want) => (byte)Enumerable.Range(0x80, 0x80).First(b => dec.GetString(new[] { (byte)b }) == want.ToString());
        return bytes.Select(b => b is >= (byte)'0' and <= (byte)'9' ? Glyph((char)('\u0660' + b - '0')) : b).ToArray();
    }

    static byte[] Raster(int xBytes, int y, bool init, bool cut, int seed)
    {
        var o = new List<byte>();
        if (init) o.AddRange(new byte[] { 0x1B, 0x40 });
        o.AddRange(new byte[] { 0x1D, 0x76, 0x30, 0x00, (byte)xBytes, 0, (byte)(y & 0xFF), (byte)(y >> 8) });
        var rnd = new Random(seed);
        for (int i = 0; i < xBytes * y; i++) o.Add((byte)(rnd.Next(4) == 0 ? rnd.Next(256) : 0));
        if (cut) o.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 });
        return o.ToArray();
    }

    // Picture heights (the OCR's 2x read doubles them): each tells the fake OCR what it is looking at.
    const int HKitchen = 150, HHeader = 200, HReceipt = 380, HReceiptB = 420, HMerged = 450;

    static readonly byte[] DrawerKick = Enumerable.Range(0, 4).SelectMany(_ => new byte[] { 0x1B, 0x70, 0x00, 0x19, 0xFA }).ToArray();

    // ---------- one case ----------

    sealed record Case(Template T, Kind K, Tx X, int Cols)
    {
        public int XBytes => Cols == 32 ? 48 : 72;
        public override string ToString() => $"{T.Name}/{K}/{X}/{(Cols == 32 ? "58mm" : "80mm")}";
    }

    sealed record Step(byte[] Job, int DelayBeforeMs, bool Kick = false);

    sealed class Rig
    {
        public readonly FakeHandler Http = new();
        public readonly ConfigStore Cfg;
        public readonly DeskAgent Agent;
        public readonly List<(char ev, long seq, byte[]? slip)> Log = new();
        public Func<MonoBitmap, IReadOnlyList<string>?> Read = _ => null;
        long _lastSeq;

        sealed class Ocr : IOcr
        {
            public Rig R = null!;
            public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image)
            {
                var r = R.Read(image);
                if (r != null && image.Height >= 100) _last = r;
                return Task.FromResult(r == null ? null : (IReadOnlyList<OcrLine>)r.Select((t, i) => new OcrLine(t, i * 10, i * 10 + 8)).ToList());
            }
            IReadOnlyList<string>? _last;
            // WO-139: the row re-reads read perfectly (the value the last page read showed).
            public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult<IReadOnlyList<OcrLine>?>(null); // WO-139: no block read
            public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult(PerfectLine.Of(_last, allowedChars, R.Cfg.Current.LearnedInvoice, R.Cfg.Current.LearnedTotal));
            public string? LanguageTag { get; set; }
            public string? Failure { get; set; }
        }

        public Rig()
        {
            var dir = Tmp.Dir();
            var now = DateTimeOffset.Parse("2026-11-20T18:00:00+03:00");
            Cfg = new ConfigStore(Path.Combine(dir, "config.json"));
            Cfg.Update(c =>
            {
                c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.FieldsConfirmed = true;
                c.CodePool = Pool.Select(x => new PoolCode { Code = x, Until = now + DeskAgent.PoolLifetime }).ToList();
                c.ClaimBase = Base;
                c.ImageReceiptMinHeight = HReceipt;
                c.ImageOtherMaxHeight = HKitchen;
            });
            var ocr = new Ocr { R = this };
            Agent = new DeskAgent(Cfg, new DeskApiClient(new HttpClient(Http), "https://t/api/desk"),
                new OfflineQueue(Path.Combine(dir, "queue.json")), new RollingLog(Path.Combine(dir, "logs")),
                (seq, b) => { lock (Log) { if (seq != _lastSeq) return false; Log.Add(('Q', seq, b)); return true; } }, "1.3.0", () => now, ocr);
            Http.Respond = (r, body) =>
            {
                if (!r.RequestUri!.AbsolutePath.EndsWith("/receipt")) return new HttpResponseMessage(HttpStatusCode.NoContent);
                using var d = JsonDocument.Parse(body);
                var code = d.RootElement.TryGetProperty("code", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "SRVRC0DE11";
                return FakeHandler.Json(200, $"{{\"code\":\"{code}\",\"claimUrl\":\"{Base}{code}\",\"expiresAt\":\"x\",\"already\":false}}");
            };
        }

        public void Forward(long seq) { lock (Log) { _lastSeq = seq; Log.Add(('J', seq, null)); } }
        public void Revert(long seq) { lock (Log) _lastSeq = seq; }
        public List<string> Receipts => Http.Calls.Where(c => c.req.RequestUri!.AbsolutePath.EndsWith("/receipt")).Select(c => c.body).ToList();
    }

    /// <summary>The jobs of a case, which seqs end a receipt (a slip may follow them) and which are kitchen tickets.</summary>
    static (List<Step> steps, HashSet<int> lastParts, HashSet<int> kitchen, List<(string inv, decimal tot)> expected) Plan(Case c)
    {
        var a = c.T.Lines(InvA, TotA, c.Cols);
        var b = c.T.Lines(InvB, TotB, c.Cols);
        bool img = c.K == Kind.Image;
        int split = Math.Min(3, a.Length - 2); // header: the shop name and the invoice line or so; body: the rest
        byte[] Whole(string[] l, bool cut, int h = HReceipt, int seed = 1) => img ? Raster(c.XBytes, h, true, cut, seed) : Text(c.K, l, true, cut);
        byte[] Head() => img ? Raster(c.XBytes, HHeader, true, false, 11) : Text(c.K, a.Take(split), true, false);
        byte[] Body(bool init) => img ? Raster(c.XBytes, HMerged - HHeader, init, true, 12) : Text(c.K, a.Skip(split), init, true);
        byte[] Kitchen() => img ? Raster(c.XBytes, HKitchen, true, true, 21) : Text(c.K, KitchenLines, true, true);
        var one = new List<(string, decimal)> { (InvA, TotA) };
        return c.X switch
        {
            Tx.OneCut => (new() { new(Whole(a, true), 0) }, new() { 1 }, new(), one),
            Tx.OneNoCut => (new() { new(Whole(a, false), 0) }, new() { 1 }, new(), one),
            Tx.TwoPartsInit => (new() { new(Head(), 0), new(Body(true), 800) }, new() { 1, 2 }, new(), one),
            Tx.TwoPartsNoInit => (new() { new(Head(), 0), new(Body(false), 800) }, new() { 2 }, new(), one),
            Tx.TwoCopies => (new() { new(Whole(a, true), 0), new(Whole(a, true), 800) }, new() { 1, 2 }, new(), one),
            Tx.KitchenAfter => (new() { new(Whole(a, true), 0), new(Kitchen(), 1000) }, new() { 1 }, new() { 2 }, one),
            Tx.DrawerKick => (new() { new(Head(), 0), new(DrawerKick, 300, Kick: true), new(Body(false), 300) }, new() { 3 }, new() { 2 }, one),
            _ => (new() { new(Whole(a, false), 0), new(Whole(b, false, HReceiptB, 2), 1000) }, new() { 1, 2 }, new(),
                new() { (InvA, TotA), (InvB, TotB) }),
        };
    }

    /// <summary>What the fake OCR reads on each picture (by its height; the 2x read doubles it).</summary>
    static IReadOnlyList<string>? OcrFor(Case c, MonoBitmap m)
    {
        var a = c.T.Lines(InvA, TotA, c.Cols);
        var b = c.T.Lines(InvB, TotB, c.Cols);
        int h = m.Width > c.XBytes * 8 ? m.Height / 2 : m.Height;
        int split = Math.Min(3, a.Length - 2);
        if (h == HKitchen) return KitchenLines;
        if (h == HHeader) return a.Take(split).ToArray();
        if (h == HMerged - HHeader) return a.Skip(split).ToArray();
        if (h == HReceipt || h == HMerged) return a;
        if (h == HReceiptB) return b;
        // Two receipts joined (lines at rows i*10, so b starts at A's height).
        if (h == HReceipt + HReceiptB) return a.Concat(Enumerable.Repeat("", HReceipt / 10 - a.Length)).Concat(b).ToArray();
        return null;
    }

    static IEnumerable<Case> Cases()
    {
        int n = 0;
        foreach (var t in Templates)
            foreach (var k in Enum.GetValues<Kind>())
            {
                if (k == Kind.Cp1256 && t.ArabicIndic) continue; // 1256 has no Arabic-Indic digits
                foreach (var x in Enum.GetValues<Tx>())
                    yield return new Case(t, k, x, n++ % 2 == 0 ? 48 : 32);
            }
    }

    static async Task<List<string>> RunCase(Case c)
    {
        var errs = new List<string>();
        var rig = new Rig();
        rig.Read = m => OcrFor(c, m);
        if (c.T.Confirm is { } cf)
        {
            // Confirmed on an earlier receipt of the same layout (another invoice number and total), as the agent decoded it.
            var seen = c.T.Lines("5683", 0.25m, c.Cols);
            var lines = c.K == Kind.Image ? seen.ToList() : ReceiptAnalyzer.Analyze(Text(c.K, seen, true, true)).Lines.ToList();
            var inv = ReceiptExtractor.LearnInvoice(lines, cf.inv)?.field;
            var tot = ReceiptExtractor.LearnTotal(lines, cf.tot)?.field;
            if (inv == null || tot == null) return new() { "confirmation not learnable" };
            rig.Cfg.Update(x => { x.LearnedInvoice = inv; x.LearnedTotal = tot; });
        }
        var (steps, lastParts, kitchen, expected) = Plan(c);
        var tasks = new List<(int seq, Task<ReceiptRecord> t)>();
        long seq = 0;
        // When each job was asked to start, and when the program had it (its first part, up to the hold, runs at once).
        var watch = System.Diagnostics.Stopwatch.StartNew();
        long lastStart = 0, lateBy = 0;
        foreach (var s in steps)
        {
            if (s.DelayBeforeMs > 0) await Task.Delay(s.DelayBeforeMs);
            long me = ++seq, prev = me - 1;
            rig.Forward(me);
            if (s.Kick)
            {
                var r = await rig.Agent.ProcessJobAsync(s.Job, 5, me, printedNothing: () => rig.Revert(prev), printer: "POS");
                if (r.QrPrinted) errs.Add("drawer kick got a QR");
            }
            else
            {
                long start = watch.ElapsedMilliseconds;
                tasks.Add(((int)me, rig.Agent.ProcessJobAsync(s.Job, 5, me, printer: "POS")));
                if (tasks.Count > 1) lateBy = Math.Max(lateBy, watch.ElapsedMilliseconds - lastStart);
                lastStart = start;
            }
        }
        var all = Task.WhenAll(tasks.Select(t => t.t));
        if (await Task.WhenAny(all, Task.Delay(20_000)) != all) return new() { "timed out" };
        foreach (var (sq, t) in tasks)
            if (kitchen.Contains(sq) && (t.Result.QrPrinted || !t.Result.NonReceipt)) errs.Add($"kitchen ticket: {t.Result.Status}");

        List<(char ev, long seq, byte[]? slip)> log;
        lock (rig.Log) log = rig.Log.ToList();
        var slips = log.Where(e => e.ev == 'Q').ToList();
        var printedCodes = slips.Select(s => Pool.Concat(new[] { "SRVRC0DE11" }).FirstOrDefault(p => Has(s.slip!, Base + p))).ToList();
        if (printedCodes.Any(p => p == null)) errs.Add("a slip with no known code");
        foreach (var s in slips)
            if (!lastParts.Contains((int)s.seq)) errs.Add($"slip printed after job {s.seq}, not after a receipt's last part");
        // WO-90: a reprint of the same invoice the same day prints the same code again, by design; distinct codes are counted.
        int distinct = printedCodes.Distinct().Count();
        if (distinct > expected.Count) errs.Add($"{distinct} different slip codes for {expected.Count} receipt(s)");

        var bodies = rig.Receipts;
        var sent = new List<(string inv, decimal tot, string? code)>();
        foreach (var body in bodies)
        {
            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            sent.Add((r.GetProperty("invoiceNo").GetString()!, decimal.Parse(r.GetProperty("amount").GetString()!, CultureInfo.InvariantCulture),
                r.TryGetProperty("code", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null));
        }
        foreach (var s in sent)
            if (!expected.Any(e => e.inv == s.inv && e.tot == s.tot)) errs.Add($"WRONG /receipt: invoice {s.inv} total {F(s.tot)}");
        if (Environment.GetEnvironmentVariable("MATRIX_DEBUG") == c.ToString())
            Console.WriteLine($"  debug {c}: sent [{string.Join("; ", sent)}], slips [{string.Join(", ", printedCodes)}] at seqs [{string.Join(",", slips.Select(x => x.seq))}]");
        foreach (var e in expected)
        {
            // A reprint binds the same code again (the server answers `already`); a second, different binding is a failure.
            var mine = sent.Where(s => s.inv == e.inv && s.tot == e.tot).Select(s => s.code ?? "").Distinct().Count();
            if (mine > 1) errs.Add($"/receipt bound {mine} different codes for {e.inv}");
        }
        var bound = sent.Select(s => s.code).Where(x => x != null).ToHashSet();
        var voids = rig.Cfg.Current.VoidCodes;
        foreach (var code in printedCodes.Where(p => p != null && Pool.Contains(p)).Distinct())
            if (!bound.Contains(code) && !voids.Contains(code!)) errs.Add($"printed pool code {code} neither bound nor reported for voiding");
        // A receipt the case expects to register that never reaches /receipt is a failure (a silent regression would
        // otherwise pass); cases meant to register nothing have no expected receipt.
        // Exempt by design (safe: nothing registers): a text part starting with ESC @ is a new job, not a continuation
        // (WO-127, kitchen tickets), and two different image receipts joined within 3 s are refused (WO-127 guard).
        bool mayMiss = (c.X == Tx.TwoPartsInit && c.K != Kind.Image) || (c.X == Tx.TwoReceipts && c.K == Kind.Image);
        if (!mayMiss)
            foreach (var e in expected)
                if (!sent.Any(s => s.inv == e.inv && s.tot == e.tot)) errs.Add($"NOT registered: invoice {e.inv} total {F(e.tot)} [gap {lateBy} ms; calls {string.Join(",", rig.Http.Calls.Select(x => x.req.RequestUri!.AbsolutePath.Split('/').Last()))}]");
        return errs;
    }


    static bool Has(byte[] b, string url) => Convert.ToHexString(b).Contains(Convert.ToHexString(Encoding.ASCII.GetBytes(url)));

    /// <summary>
    /// Product bugs this matrix found and that are not fixed yet (WO-130 is test-only). A failing case matching one is
    /// printed as KNOWN BUG and does not fail the run; every other failure does.
    /// </summary>
    static readonly (string why, Func<Case, string, bool> match)[] KnownBugs =
    {
    };

    public static async Task TestReceiptMatrix()
    {
        var cases = Cases().ToList();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var gate = new SemaphoreSlim(48);
        var results = new ConcurrentBag<(Case c, List<string> errs)>();
        await Task.WhenAll(cases.Select(async c =>
        {
            await gate.WaitAsync();
            try { results.Add((c, await RunCase(c))); }
            catch (Exception ex) { results.Add((c, new() { "threw " + ex.GetType().Name + ": " + ex.Message })); }
            finally { gate.Release(); }
        }));
        var failed = new List<string>();
        foreach (var (c, errs) in results.OrderBy(r => r.c.ToString()))
            foreach (var e in errs)
            {
                var known = KnownBugs.FirstOrDefault(k => k.match(c, e));
                if (known.why != null) Console.WriteLine($"  KNOWN BUG {c}: {e} ({known.why})");
                else failed.Add($"{c}: {e}");
            }
        Console.WriteLine($"  receipt matrix: {cases.Count} cases in {sw.Elapsed.TotalSeconds:0.0} s, {failed.Count} failure(s)");
        foreach (var f in failed) Console.WriteLine("  FAIL " + f);
        Assert.True(failed.Count == 0, $"{failed.Count} matrix failure(s), first: {failed.FirstOrDefault()}");
    }
}
