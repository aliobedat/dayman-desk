using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Papers that look like a sale and are none, two totals that do not agree, Arabic letters in other tables, and an owner who pointed at the wrong row.</summary>
public static class EngineTests
{
    static readonly DateTime Now = new(2026, 9, 12, 18, 0, 0);

    static string[] Paper(string head, string currency = "JOD", string[]? sums = null, string[]? foot = null) => new[] { "مكتبة 7540", head, "رقم 5846306                 " + currency, "12/09/2026 17:52", "--------------------------------", "قلم  2  1.500  3.000", "دفتر  1  4.250  4.250", "--------------------------------" }
        .Concat(sums ?? new[] { "المجموع الفرعي  7.250", "الإجمالي الصافي  7.250", "المدفوع  7.250", "الباقي  0.000" }).Concat(foot ?? Array.Empty<string>()).Where(l => l.Length > 0).ToArray();

    static ReadResult Read(string[] lines, ReaderMemory? m = null, int table = 50, int page = 1256)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var job = new byte[] { 0x1B, 0x40, 0x1B, 0x74, (byte)table }.Concat(Encoding.GetEncoding(page).GetBytes(string.Join("\n", lines) + "\n\n")).ToArray();
        var a = ReceiptAnalyzer.Analyze(job);
        Assert.Equal(ReceiptKind.Text, a.Kind);
        return SmartReader.Read(EscPosText.ToPage(a.Lines, a.Codes), m ?? new ReaderMemory(), Now);
    }

    static readonly string[] Unpaid = { "المجموع الفرعي  7.250", "الإجمالي الصافي  7.250" };

    public static void TestTheSaleItselfIsTaken()
    {
        var r = Read(Paper("بيع مدفوع"));
        Assert.True(r.Certain && r.Total == 7.250m && r.InvoiceNo == "5846306" && !r.InvoiceMade, "the number stands beside its currency: " + r.InvoiceNo + " " + r.InvoiceWhy);
    }

    /// <summary>Seen on real prints (2 Jan 2027): a shop may be called so, and a narrow paper breaks its name over two rows.</summary>
    public static void TestAShopMayBeCalledExperimental()
    {
        foreach (var name in new[] { new[] { "مختبر دايما التجريبي" }, new[] { "مختبر دايما", "التجريبي" }, new[] { "مركز المطبخ العربي" }, new[] { "مكتبة التقرير" } })
            Assert.True(Read(name.Concat(Paper("").Skip(1)).ToArray()).Certain, string.Join(" ", name));
    }

    public static void TestPapersThatAreNoSale()
    {
        foreach (var head in new[] { "تقرير يومي", "CLOSING REPORT", "عربون فقط", "DEPOSIT ONLY", "تدريب فقط", "TRAINING ONLY", "طلب تحضير", "PREP TICKET", "حساب مبدئي", "عرض سعر", "ملغاة", "مرتجع", "إذن تسليم", "إعادة طباعة", "DUPLICATE COPY" })
        {
            Assert.True(!Read(Paper(head, sums: Unpaid)).Certain, head + " at the top");
            Assert.True(!Read(Paper("", sums: Unpaid, foot: new[] { head })).Certain, head + " at the foot");
        }
    }

    public static void TestACopyOfAKnownSaleKeepsItsCode()
    {
        var m = new ReaderMemory();
        var page = ReceiptPage.FromLines(Paper("بيع مدفوع"));
        var first = SmartReader.Read(page, m, Now);
        SmartReader.Remember(page, first, m, Now);
        var again = SmartReader.Read(ReceiptPage.FromLines(Paper("إعادة طباعة")), m, Now);
        Assert.True(first.Certain && again.Certain && again.InvoiceNo == first.InvoiceNo, "the same sale, the same code");
        Assert.True(SmartReader.Read(ReceiptPage.FromLines(Paper("بيع مدفوع").Select(l => l.Replace("دفتر", "Copy Paper A4 500")).ToArray()), new ReaderMemory(), Now).Certain, "a paper that one buys is no copy");
    }

    public static void TestTwoTotalsThatDoNotAgree()
    {
        var sums = new[] { "المجموع الفرعي  7.250", "الإجمالي الصافي  7.250", "المبلغ النهائي  8.250", "المدفوع  7.250", "الباقي  0.000" };
        Assert.True(!Read(Paper("بيع مدفوع", sums: sums)).TotalCertain, "one dinar more");
        sums[2] = "المبلغ النهائي  7.251";
        Assert.True(!Read(Paper("بيع مدفوع", sums: sums)).TotalCertain, "one fils more");
        Assert.True(!Read(Paper("بيع مدفوع", sums: new[] { "المجموع الفرعي  7.250" })).TotalCertain, "cut after the subtotal");
    }

    public static void TestIraqsThousandsByTheCurrencyOfTheHead()
    {
        var r = Read(new[] { "مكتبة 7720", "بيع مدفوع", "رقم 7784032        IQD", "12/09/2026 17:50", "قلم  5  21,250  106,250", "دفتر  1  16,250  16,250", "المجموع الفرعي  122,500", "صافي الفاتورة", "122,500", "المدفوع  122,500", "الباقي  0" });
        Assert.True(r.Certain && r.Total == 122500m && r.InvoiceNo == "7784032", r.Total + " " + r.InvoiceNo);
    }

    public static void TestShortArabicInAnyTable()
    {
        // No word here is on the old list: the letters alone tell the table, and which way they stand.
        var sale = new[] { "مطبخ 6829", "حساب مبدئي", "No. 8788381  AED", "12/09/2026 05:13", "عصير  13.29  2  26.58", "26.58  SUBTOTAL", "26.58  GRAND TOTAL" };
        var bytes = Encoding.GetEncoding(1256).GetBytes(string.Join("\n", sale));
        Assert.Equal(1256, ReceiptAnalyzer.Analyze(bytes).CodePage);
        Assert.True(!Read(sale).Certain, "a bill before payment");
        Assert.True(EscPosText.ToPage(new[] { "ألبان 8658", "تدريب فقط" }).Lines.Any(l => l.Contains("تدريب")), "plain letters stand as they were sent");
    }

    /// <summary>«مجموع الأصناف» and «المبلغ المستحق» said the same when the owner pointed at the first one; then a service is added.</summary>
    public static void TestTheOwnerPointedAtTheSubtotal()
    {
        string[] P(int no, string items, string due, params string[] between) => new[] { "مقهى الساحة", "فاتورة رقم: " + no, "12/09/2026 17:0" + no % 10, "قهوة   " + items, "مجموع الأصناف   " + items }.Concat(between).Concat(new[] { "المبلغ المستحق   " + due, "شكرا لزيارتكم" }).ToArray();
        ReceiptPage Ocr(string[] l) => new(ReceiptPage.FromLines(l).Runs.Select(r => new TextRun(r.Text, r.X * 10, r.Y * 15, r.Width * 10, 17) { Sure = true }), "ocr", false);
        var m = new ReaderMemory();
        var shown = Ocr(P(101, "12.000", "12.000"));
        Assert.True(SmartReader.Teach(shown, 1, 4, m, Now), "taught");
        var r = SmartReader.Read(Ocr(P(102, "12.000", "14.000", "خدمة الصالة والتوصيل للطاولة   2.000")), m, Now);
        Assert.True(r.Total == 14.000m || !r.TotalCertain, "the row he meant, not the one he touched: " + r.Total + " " + r.TotalWhy);
    }

    public static void TestALabelGluedToItsNumber()
    {
        var m = new ReaderMemory();
        var r = Read(new[] { "CAFE", "Order No-9-", "12/09/2026 17:50", "Tea  2  1.000  2.000", "TOTAL JOD  2.000", "CASH  2.000" }, m);
        Assert.True(r.InvoiceMade || r.InvoiceNo == "9", "«" + r.InvoiceNo + "»");
    }

    static ReceiptPage Picture(string[] l, string shownAs, string really)
    {
        // Each digit of the total with a shape of its own, as the picture's reader keeps them.
        var shapes = shownAs.Where(char.IsDigit).Zip(really.Where(char.IsDigit), (read, true_) => Shape(true_, read)).ToList();
        return new ReceiptPage(ReceiptPage.FromLines(l).Runs.Select(r => new TextRun(r.Text, r.X * 10, r.Y * 15, r.Width * 10, 17) { Sure = true }), "ocr", false) { Digits = new() { shapes } };
    }

    /// <summary>A digit drawn with its own dots, read as another.</summary>
    static DigitShapes.Glyph Shape(char drawn, char read)
    {
        var g = new DigitShapes.Glyph { Char = read, Sure = 0.9f, W = 12, H = 18, Ink = new byte[12 * 18] };
        var r = new Random(drawn);
        for (int y = 0; y < 18; y += 3) for (int x = 0; x < 12; x += 3) if (r.Next(2) == 0) for (int dy = 0; dy < 3; dy++) for (int dx = 0; dx < 3; dx++) { g.Ink[(y + dy) * 12 + x + dx] = 1; g.Black++; }
        return g;
    }

    static readonly string[] Misread = { "CAFE", "Invoice No: 771", "12/09/2026 17:50", "Tea   12.850", "TOTAL   12.850" };

    public static void TestTheOwnerTypesWhatHisPaperSays()
    {
        var m = new ReaderMemory();
        Assert.Equal(Told.Done, SmartReader.Tell(Picture(Misread, "12.850", "12.350"), 1, "771", 4, 12.350m, m, Now));
        Assert.True(m.Totals.Any(p => p.Taught) && m.Numbers.Any(n => n.Taught), "both places are his");
        // One word of his is no law: the shape waits, and is believed when a sum agrees, when he says it again, or when the paper read again proves it.
        Assert.True(m.Digits.Shapes.Count > 0 && m.Digits.Shapes.All(s => s.Told == 2), "it counts for the paper he spoke of");
        SmartReader.Checked(new ReadResult { Total = 99m }, 12.350m, m);
        Assert.True(m.Digits.Shapes.All(s => s.Told == 1) && m.Digits.Known().All(k => !k.Proven), "nothing agreed: it waits");
        m.Digits.Learn(new List<IReadOnlyList<DigitShapes.Glyph>> { "12350".Select(c => Shape(c, c)).ToList() }, 12.350m);
        Assert.True(m.Digits.Shapes.All(s => s.Told == 0), "a receipt's own sums agreed");
        Assert.Equal(Told.Doubt, SmartReader.Tell(Picture(Misread, "12.850", "12.350"), 1, "771", 4, 12.950m, m, Now));
        Assert.Equal(Told.NotFound, SmartReader.Tell(Picture(Misread, "12.850", "12.350"), 1, "771", 4, 777.1m, m, Now));
    }

    public static void TestAWrongWordOfTheOwnerIsForgotten()
    {
        var m = new ReaderMemory();
        // The paper says 12.350 and was read so; his finger slipped: 12.850.
        var page = Picture(Misread.Select(l => l.Replace("850", "350")).ToArray(), "12.350", "12.350");
        Assert.Equal(Told.Done, SmartReader.Tell(page, 1, "771", 4, 12.850m, m, Now));
        SmartReader.Checked(SmartReader.Read(page, m, Now), 12.850m, m);
        m.Digits.Learn(new List<IReadOnlyList<DigitShapes.Glyph>> { "12350".Select(c => Shape(c, c)).ToList() }, 12.350m);
        Assert.True(!m.Digits.Shapes.Any(s => s.C == "8") && m.Digits.Shapes.Any(s => s.C == "3"), "the shop's own receipts put it right");
    }

    /// <summary>The watch writes down what it would have done, and gives nothing.</summary>
    public static async Task TestTheWatchGivesNothing()
    {
        string dir = Tmp.Dir();
        var rig = new PaperTests.Rig(watch: new WatchLog(Path.Combine(dir, "watch")), cases: new CaseBook(Path.Combine(dir, "cases")));
        rig.Agent.ReadPage = SmartReader.Read;
        rig.Cfg.Update(c => c.Watching = true);
        string[] Sale(int no, string total) => new[] { "CORNER GRILL HOUSE", "Invoice No: " + no, "Date: 25/12/2026 17:30", "Burger   1.500", "Cola   0.500", "TOTAL JOD   " + total, "Cash   " + total };
        var a = await rig.Job("a", PaperTests.Page(Sale(1001, "2.000")));
        var b = await rig.Job("b", PaperTests.Page("KITCHEN ORDER 55", "Table 4", "2 x Burger no onion", "1 x Cola"));
        var c = await rig.Job("c", PaperTests.Page("محل خياطة النور", "هاتف 0791234567", "للسيدة سعاد الخطيب", "سند 4471", "تفصيل ثوب", "35.000", "شكرا لكم"));
        Assert.True(a.Watched && a.Result!.Certain && !a.QrPrinted && !a.Registered && rig.Slips.Count == 0, a.Status);
        lock (rig.Http.Calls) Assert.True(!rig.Http.Calls.Any(x => x.req.RequestUri!.AbsolutePath.EndsWith("/receipt")), "nothing is registered");
        var lines = File.ReadAllLines(Directory.GetFiles(Path.Combine(dir, "watch")).Single());
        Assert.Equal(4, lines.Length);
        Assert.True(lines[1].Contains(",qr,2.000,1001,") && lines[2].Contains(",no sale,") && lines[3].Contains(",unsure,"), string.Join("\n", lines));
        var one = new CaseBook(Path.Combine(dir, "cases")).All().Single();
        foreach (var name in new[] { "سعاد", "الخطيب", "النور", "0791234567", "079123" }) Assert.True(!one.Json.Contains(name), name + " stays in the shop");
        Assert.True(one.Json.Contains("35.000") && one.Json.Contains("شكرا"), one.Json);
    }

    public static async Task TestCasesGoOnlyWhenSharedAndOnce()
    {
        string dir = Tmp.Dir();
        var rig = new PaperTests.Rig(cases: new CaseBook(Path.Combine(dir, "cases")), days: new DayBook(Path.Combine(dir, "days.json")));
        rig.Agent.ReadPage = SmartReader.Read;
        await rig.Job("a", PaperTests.Page("محل خياطة النور", "هاتف 0791234567", "للسيدة سعاد الخطيب", "سند 4471", "تفصيل ثوب", "35.000", "شكرا لكم"));
        string[] Sent() { lock (rig.Http.Calls) return rig.Http.Calls.Where(x => x.req.RequestUri!.AbsolutePath.EndsWith("/cases")).Select(x => x.body).ToArray(); }
        rig.Http.Respond = (q, _) => q.RequestUri!.AbsolutePath.EndsWith("/heartbeat") ? FakeHandler.Json(200, "{\"qrEnabled\":true,\"codeValidityDays\":2,\"serverTime\":null}") : FakeHandler.Json(200, "{\"kept\":1}");
        await rig.Agent.HeartbeatAsync();
        Assert.Equal(0, Sent().Length);
        rig.Cfg.Update(c => c.ShareCases = true);
        rig.Now = rig.Now.AddDays(1);
        await rig.Agent.HeartbeatAsync();
        string one = Sent().Single();
        using (var doc = System.Text.Json.JsonDocument.Parse(one))
        {
            var c = doc.RootElement.GetProperty("cases")[0];
            Assert.Equal(16, c.GetProperty("signature").GetString()!.Length);
            Assert.Equal(1, c.GetProperty("times").GetInt32());
            Assert.Equal(1, c.GetProperty("body").GetProperty("v").GetInt32());
            var d = doc.RootElement.GetProperty("days")[0];
            Assert.Equal(1, d.GetProperty("papers").GetInt32());
            Assert.Equal(0, d.GetProperty("sure").GetInt32());
        }
        foreach (var name in new[] { "سعاد", "الخطيب", "النور", "079123", "\\u06" }) Assert.True(!one.Contains(name), name);
        rig.Now = rig.Now.AddDays(1);
        await rig.Agent.HeartbeatAsync();
        Assert.Equal(1, Sent().Length);
    }

    public static void TestDaysAreCountedAndKept()
    {
        string file = Path.Combine(Tmp.Dir(), "days.json");
        var at = new DateTime(2027, 1, 2, 12, 0, 0);
        var book = new DayBook(file);
        for (int i = 0; i < 95; i++) book.Paper(at, "4", true, true, 40);
        for (int i = 0; i < 5; i++) book.Paper(at, "4", true, false, 900);
        book.Paper(at, "4", false, true, 5);
        book.Corrected(at, "4", true);
        Assert.Equal(0, book.Unsent(at).Count);
        var l = new DayBook(file).Unsent(at.AddDays(1)).Single();
        Assert.Equal("101 100 95 1 1 50", $"{l.Papers} {l.Sales} {l.Sure} {l.Corrected} {l.Wrong} {l.P95Ms}");
        File.WriteAllText(file, "{broken");
        Assert.Equal(0, new DayBook(file).Unsent(at.AddDays(1)).Count);
        for (int i = 0; i < 50; i++) book.Paper(at.AddDays(i), "4", true, true, 1);
        Assert.Equal(DayBook.KeepDays, book.Unsent(at.AddDays(60)).Count);
    }

    static ReceiptPage Picture(bool sure, params string[] rows) =>
        new(rows.Select((t, i) => new TextRun(t, 10, i * 30, t.Length * 10, 24) { Sure = sure || !t.StartsWith("Invoice") }), "ocr", exact: false, 576);

    public static void TestWhatAPaperCallsItselfIsTheLastWord()
    {
        foreach (var head in new[] { "PREP TICKET", "طلب تحضير", "عرض سعر", "تدريب فقط" })
            Assert.True(!Read(new[] { "زهور 9601", head, "رقم 9989299  JOD", "12/09/2026 17:34", "بطاقة  2  11.424  22.848", "شكرا" }).Certain, head + " with one priced row");
        var two = Picture(true, "CORNER GRILL HOUSE", "Invoice No: 48213", "Date: 12/09/2026 17:30", "2 x 1.500   3.000", "1 x 0.500   0.500", "Subtotal   3.500", "Fina1 amaunt   3.500", "Fina1 amaunt   4.500");
        Assert.True(!SmartReader.Read(two, new ReaderMemory { Decimals = 3 }, Now).Certain, "the same words with two amounts, read badly");
        Assert.True(Lexicon.Whole(new List<Token> { new() { Kind = TokenKind.Word, Canon = PageText.Canon("بيع") }, new() { Kind = TokenKind.Word, Canon = PageText.Canon("نجريي") } }) != null, "«بيع تجريبي» without its dots");
    }

    public static void TestTheOwnersDigitsNeedASecondPaper()
    {
        var g = new DigitShapes.Glyph { Char = '3', Sure = 0.9f, W = 2, H = 4, Black = 5, Ink = new byte[] { 1, 1, 0, 1, 0, 1, 1, 0 } };
        bool Proven(DigitMemory m) => m.Known().Single().Proven;
        var m = new ReaderMemory();
        m.Digits.Tell(new[] { (g, '4') }, "paper one");
        Assert.True(!Proven(m.Digits), "papers of the till do not go by it");
        Assert.True(Proven(new DigitMemory { Shapes = m.Digits.Shapes, Trying = true }), "only the second look at his own paper does");
        SmartReader.Checked(new ReadResult { Total = 12.450m, Solid = 1 }, 12.450m, m);
        Assert.True(!Proven(m.Digits), "one sum may be the same wrong digit twice");
        m.Digits.Tell(new[] { (g, '4') }, "paper one");
        m.Digits.Wait();
        Assert.True(!Proven(m.Digits), "the same paper again says nothing new");
        m.Digits.Tell(new[] { (g, '4') }, "paper two");
        Assert.True(Proven(m.Digits), "another paper does");
    }

    public static void TestAReprintKeepsTheNumberTwoReadersGave()
    {
        string[] rows = { "CORNER GRILL HOUSE", "Invoice No: 48213", "Date: 02/01/2027 17:30", "2 x 1.500   3.000", "1 x 0.500   0.500", "Subtotal   3.500", "TOTAL JOD   3.500", "Cash   5.000", "Change   1.500" };
        var now = new DateTime(2027, 1, 2, 17, 31, 0);
        var memory = new ReaderMemory { Decimals = 3 };
        ReadResult Read(DateTime at, out List<ReceiptPage> pages)
        {
            var seen = pages = new List<ReceiptPage>();
            ReadResult Says(ReceiptPage p) => SmartReader.Read(p, memory, at);
            ReadResult r = new();
            for (int i = 0; i < 2; i++) { seen.Add(Picture(false, rows)); r = OcrPages.Judge(seen, Says(seen[0]), Says); if (OcrPages.Enough(r, seen.Count)) break; }
            return r;
        }
        var first = Read(now, out var all);
        Assert.True(first.Certain && !first.InvoiceMade && first.InvoiceNo == "48213", $"{first.InvoiceNo} {first.InvoiceWhy} {first.TotalWhy}");
        SmartReader.Remember(all[0], first, memory, now);
        var again = Read(now.AddMinutes(20), out _);
        Assert.Equal("48213", again.InvoiceNo);
    }

    public static void TestACaseNamesNobody()
    {
        foreach (var (text, want) in new[]
        {
            ("079.123.4567", "999.999.9567"), ("0791-23-4567", "9999-99-9567"), ("06-55-5012", "99-99-9012"), ("(06) 555 0122", "(99) 999 9122"),
            ("12.500  3  37.500", "12.500  3  37.500"), ("1250.500", "1250.500"), ("1.234.500", "1.234.500"), ("2027-01-02 13:45", "2027-01-02 13:45"), ("Bill Stan", "Xxxx Xxxx"),
        }) Assert.Equal(want, CaseFile.Text(text));
        var page = new ReceiptPage(new[]
        {
            new TextRun("العميل علي سند امين", 200, 0, 200, 24), new TextRun("0791", 10, 40, 40, 24), new TextRun("234", 60, 40, 40, 24), new TextRun("567", 110, 40, 40, 24),
            new TextRun("الزبون", 200, 80, 60, 24), new TextRun("زين بيان", 200, 120, 90, 24), new TextRun("سند 4471", 200, 160, 90, 24), new TextRun("المجموع", 200, 200, 90, 24), new TextRun("12.350", 10, 200, 60, 24),
        }, "ocr", false, 576);
        string json = CaseFile.Make(page, new ReadResult(), "typed", "4", "XP-80C");
        foreach (var name in new[] { "علي", "امين", "زين", "بيان", "0791", "234", "567" }) Assert.True(!json.Contains(name), name + " in " + json);
        foreach (var kept in new[] { "العميل", "الزبون", "سند 4471", "المجموع", "12.350" }) Assert.True(json.Contains(kept), kept + " not in " + json);
        Assert.Equal("سسسسس سسسس المجموع 12.350", CaseFile.Text("مكتبة سعاد المجموع 12.350"));
        Assert.Equal("Invoice 9999384  Xxxx Xxx", CaseFile.Text("Invoice 5846384  Lara Oud"));
        Assert.Equal("12/09/2026 17:52", CaseFile.Text("12/09/2026 17:52"));
        Assert.Equal("99-999 9122", CaseFile.Text("06-555 0122"));
    }
}
