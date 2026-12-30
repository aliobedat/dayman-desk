using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3: only the receipts of a printer the owner confirmed get a QR, and each sale gets one.</summary>
public static class ReceiptPrinterTests
{
    static string[] Receipt(int no, string a, string b, string total) => new[] { "CORNER GRILL HOUSE", "King Street 12, Amman", "Invoice No: " + no, "Date: 25/12/2026 17:30", "Burger   " + a, "Cola   " + b, "TOTAL JOD   " + total, "Cash   " + total, "Thank you" };
    static string[] ReceiptAr(int no, string a, string b, string total) => new[] { "مطعم الزاوية", "رقم الفاتورة " + no, "التاريخ 25/12/2026 17:30", "برغر لحم   " + a, "كولا   " + b, "المجموع الكلي   " + total + " دينار", "شكرا لزيارتكم" };

    internal static readonly (string Name, string[] Lines)[] Others =
    {
        ("payroll", new[] { "Salaries December 2026", "Ahmad Saleh  350.000", "Omar Naser  420.000", "Lina Awad  390.500", "Total  1160.500" }),
        ("payroll ar", new[] { "كشف رواتب شهر 12", "أحمد صالح   350.000", "عمر ناصر   420.000", "لينا عوض   390.500", "المجموع   1160.500" }),
        ("payslip", new[] { "CORNER GRILL HOUSE", "Pay slip No: 77", "Date: 25/12/2026", "Basic salary   300.000", "Overtime   50.000", "Total   350.000" }),
        ("kitchen", new[] { "KITCHEN ORDER 55", "Table 4", "2 x Burger no onion", "1 x Cola" }),
        ("kitchen ar", new[] { "طلب مطبخ رقم 55", "طاولة 4", "2 برغر بدون بصل", "1 كولا" }),
        ("kitchen priced", new[] { "KITCHEN", "Order No: 55", "Burger   1.500", "Cola   0.500", "Total   2.000" }),
        ("quotation", new[] { "CORNER GRILL HOUSE", "QUOTATION", "Quotation No: 812", "Date: 25/12/2026", "Catering box   30.000", "Drinks   12.000", "TOTAL JOD   42.000", "Valid for 7 days" }),
        ("quotation ar", new[] { "مطعم الزاوية", "عرض سعر", "رقم 812", "التاريخ 25/12/2026", "بوكس ضيافة   30.000", "مشروبات   12.000", "المجموع الكلي   42.000 دينار" }),
        ("refund", new[] { "CORNER GRILL HOUSE", "REFUND", "Invoice No: 1004", "Date: 25/12/2026 17:40", "Burger   1.500", "Cola   0.500", "TOTAL JOD   2.000" }),
        ("refund ar", new[] { "مطعم الزاوية", "فاتورة مرتجع", "رقم الفاتورة 1004", "التاريخ 25/12/2026 17:40", "برغر لحم   1.500", "كولا   0.500", "المجموع الكلي   2.000 دينار" }),
        ("closing", new[] { "CORNER GRILL HOUSE", "Z REPORT", "Date: 25/12/2026 23:50", "Cash sales   420.500", "Card sales   180.000", "Total sales   600.500" }),
        ("closing ar", new[] { "مطعم الزاوية", "تقرير إغلاق الصندوق", "التاريخ 25/12/2026 23:50", "مبيعات نقدية   420.500", "مبيعات بطاقة   180.000", "المجموع   600.500" }),
        ("shift ar", new[] { "مطعم الزاوية", "اغلاق وردية", "الكاشير سامر", "نقدا   420.500", "بطاقة   180.000", "المجموع   600.500" }),
        ("supplier", new[] { "ACME Packaging Ltd", "Invoice No: 88412", "Bill to: Our Shop", "Cups box   12.000", "Lids box   8.000", "Total due   20.000" }),
        ("deposit", new[] { "Bank deposit slip", "Ref 5512345", "Cash 300.000", "Cheques 200.000", "Total 500.000" }),
        ("expenses", new[] { "Monthly expenses of the office", "Rent    450.000", "Electricity   62.300", "Water   18.750", "Internet   25.000", "Total   556.050" }),
    };

    static PaperTests.Rig Till(bool confirmed = true, string? folder = null)
    {
        var rig = new PaperTests.Rig(confirmed: confirmed, folder: folder);
        rig.Agent.ReadPage = SmartReader.Read;
        return rig;
    }

    static string Sent(PaperTests.Rig rig)
    {
        lock (rig.Http.Calls)
            return string.Join("\n", rig.Http.Calls.Where(c => !c.req.RequestUri!.AbsolutePath.EndsWith("/codes")).Select(c =>
            {
                string sample = System.Text.Json.JsonDocument.Parse(c.body).RootElement.TryGetProperty("sample", out var s) && s.GetString() is { } b ? Encoding.UTF8.GetString(Convert.FromBase64String(b)) : "";
                return c.req.RequestUri!.AbsolutePath + " " + c.body + " " + sample;
            }));
    }

    static string Disk(PaperTests.Rig rig)
    {
        rig.Cfg.Update(_ => { });
        return string.Join("\n", Directory.GetFiles(rig.Folder, "*", SearchOption.AllDirectories).Select(f => { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); return new StreamReader(s).ReadToEnd(); }));
    }

    /// <summary>A pay slip, a supplier's invoice, a bank's paper on the office printer: no QR, nothing on the disk, nothing to the server.</summary>
    public static async Task TestAnotherPrinterGivesNothing()
    {
        var rig = Till();
        rig.Cfg.Update(c => c.SamplesSent = 0);
        foreach (var (name, lines) in Others)
            for (int twice = 0; twice < 2; twice++)
            {
                var rec = await rig.Job(name, PaperTests.Page(lines), "HP LaserJet A4");
                Assert.True(!rec.QrPrinted && !rec.Registered && rec.Unconfirmed, name + ": " + rec.Status);
            }
        await rig.Job("letter", PaperTests.Raw(Encoding.ASCII.GetBytes("%!PS-Adobe-3.0\n(Dear Omar, your salary is 900) show\nshowpage\n")), "HP LaserJet A4");
        Assert.Equal(0, rig.Slips.Count);
        Assert.Equal("", Sent(rig), "not a word to the server");
        Assert.True(rig.Cfg.Current.TodayReceipts == 0 && rig.Cfg.Current.SamplesSent == 0 && !rig.Cfg.Current.Memories.ContainsKey("HP LaserJet A4"), "nothing counted or learned");
        string disk = Disk(rig);
        foreach (var secret in new[] { "1160.5", "Ahmad", "Salaries", "رواتب", "5512345", "Omar" }) Assert.True(!disk.Contains(secret), "on the disk: " + secret);
    }

    /// <summary>The same documents on the receipt printer itself: they print as ever, and none is taken for a sale.</summary>
    public static async Task TestOtherDocumentsOnTheReceiptPrinter()
    {
        foreach (bool ar in new[] { false, true })
            foreach (var (name, lines) in Others)
            {
                var rig = Till(confirmed: false);
                rig.Cfg.Update(c => c.SamplesSent = 0);
                string[] R(int i) => ar ? ReceiptAr(1000 + i, $"{i}.500", "0.500", $"{i + 1}.000") : Receipt(1000 + i, $"{i}.500", "0.500", $"{i + 1}.000");
                rig.Agent.ConfirmPapers(new[] { await rig.Paper(R(1)), await rig.Paper(R(2)) });
                for (int times = 1; times <= 4; times++)
                {
                    var rec = await rig.Paper(lines);
                    Assert.True(!rec.QrPrinted && !rec.Registered, $"{name} after {(ar ? "Arabic" : "English")} receipts, time {times}: {rec.Status}");
                }
                Assert.True(!Sent(rig).Contains(lines[1]) && !Sent(rig).Contains("1160.500"), name + " was sent: " + Sent(rig));
                var next = await rig.Paper(R(3));
                Assert.True(next.QrPrinted && next.Total == 4m && next.InvoiceNo == "1003", $"the next receipt after {name}: {next.Status}");
            }
    }

    /// <summary>A minute after the rig's clock, as a till on this PC prints it (in the PC's own time zone).</summary>
    static string SoldNow => DateTimeOffset.Parse("2026-12-25T18:01:00+03:00").LocalDateTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    static string[] Updated(int no, string item, string price, string total) => new[] { "CORNER GRILL HOUSE", "Branch 2", "Tax Invoice", "#" + no + "   Cashier Lina", SoldNow, "Qty  Item  Amount",
        "1  " + item + "   " + price, "1  Water   0.250", "Sub Total   " + total, "Amount Due   " + total, "Visa   " + total, "Follow us @cornergrill" };

    /// <summary>The POS was updated: its papers look new, carry the shop's name, and their number grows. After three of them the shop has its slips again, by itself.</summary>
    public static async Task TestANewDesignOfTheShopIsLearned()
    {
        foreach (bool both in new[] { false, true })
        {
            var rig = Till(confirmed: false);
            rig.Agent.ConfirmPapers(new[] { await rig.Paper(Receipt(1001, "1.500", "0.500", "2.000")), await rig.Paper(Receipt(1002, "2.500", "0.500", "3.000")) });
            var got = new List<string>();
            for (int i = 0; i < 6; i++)
            {
                var rec = await rig.Paper(Updated(7001 + i, i % 2 == 0 ? "Falafel" : "Hummus", $"{i + 1}.500", $"{i + 1}.750"));
                got.Add(rec.QrPrinted ? "qr" : "-");
                if (rec.QrPrinted) Assert.True(rec.Total == i + 1.75m && rec.InvoiceNo == (7001 + i).ToString(), $"{rec.InvoiceNo} {rec.Total}");
                // A second program beside the old one: the old receipts go on as before.
                if (both) Assert.True((await rig.Paper(Receipt(1003 + i, $"{i}.500", "0.500", $"{i + 1}.000"))).QrPrinted, "the old design " + i);
            }
            Assert.Equal("- - - qr qr qr", string.Join(" ", got), both ? "two programs" : "an update");
        }
    }

    /// <summary>What must not become the shop's own design, however often it comes.</summary>
    public static async Task TestOtherDocumentsNeverBecomeADesign()
    {
        string[] Slip(int i) => new[] { "CORNER GRILL HOUSE", "Pay slip No: " + (77 + i), "Date: 25/12/2026", "Basic salary   300.000", "Overtime   " + i + "0.000", "Total   3" + i + "0.000" };
        string[] Supplier(int i) => new[] { "ACME Packaging Ltd", "Invoice No: " + (88412 + i), SoldNow, "Cups box   1" + i + ".000", "Lids box   8.000", "Total   " + (18 + i) + ".000", "Cash   " + (18 + i) + ".000" };
        string[] SameNumber(int i) => Updated(7001, "Falafel", $"{i}.500", $"{i}.750");
        string[] Leaps(int i) => Updated(7001 + 400 * i, "Falafel", $"{i}.500", $"{i}.750");
        string[] Yesterday(int i) => Updated(7001 + i, "Falafel", $"{i}.500", $"{i}.750").Select(l => l.Replace("2026-12-25", "2026-12-20")).ToArray();
        foreach (var (name, paper) in new (string, Func<int, string[]>)[] { ("pay slips", Slip), ("a supplier", Supplier), ("one number", SameNumber), ("leaps", Leaps), ("old papers", Yesterday) })
        {
            var rig = Till(confirmed: false);
            rig.Agent.ConfirmPapers(new[] { await rig.Paper(Receipt(1001, "1.500", "0.500", "2.000")), await rig.Paper(Receipt(1002, "2.500", "0.500", "3.000")) });
            for (int i = 1; i <= 8; i++) { var rec = await rig.Paper(paper(i)); Assert.True(!rec.QrPrinted && !rec.Registered, $"{name}, paper {i}: {rec.Status}"); }
            Assert.True((await rig.Paper(Receipt(1003, "3.500", "0.500", "4.000"))).QrPrinted, "the shop's own after " + name);
        }
    }

    /// <summary>In the setup nothing leaves the PC before the owner said that these are his receipts; then the newest gets its slip.</summary>
    public static async Task TestTheSetupWaitsForTheOwner()
    {
        var rig = new SetupPaperTests.Rig(confirmed: false);
        // The office prints its salaries on another printer in the middle of the setup.
        await rig.Paper(Receipt(1001, "1.500", "0.500", "2.000"));
        await rig.PaperOn("HP LaserJet A4", Others[0].Lines);
        await rig.Paper(Receipt(1002, "2.500", "0.500", "3.000"));
        Assert.True(rig.Slips.Count == 0 && rig.Server() == "" && rig.Queue.Count == 0, "no slip, nothing sent");
        Assert.True(rig.Steps.AskNumbers && rig.Steps.Printer == "XP-80", "the owner is asked, about one printer");
        Assert.Equal("1001 2.000, 1002 3.000", rig.Shown());
        rig.Agent.ConfirmPapers(rig.Steps.Sales);
        rig.Steps.Accept();
        await rig.Settle();
        Assert.Equal("1002", string.Join(",", rig.Slips));
        Assert.Equal("1002 3.000", rig.Server());
        Assert.Equal("XP-80", string.Join(",", rig.Cfg.Current.ReceiptPrinters), "only that printer");
        Assert.True(rig.Steps.AskQr && rig.Cfg.Current.TodayReceipts == 1 && rig.Cfg.Current.TodayRegistered == 1, "and he is asked about the slip");
        Assert.True((await rig.Paper(Receipt(1003, "3.500", "0.500", "4.000"))).QrPrinted, "the next one by itself");
        Assert.True(!(await rig.PaperOn("HP LaserJet A4", Others[13].Lines)).QrPrinted, "the office printer never");
    }

    /// <summary>Salaries first, twice: the two real receipts take their place.</summary>
    public static async Task TestTheReceiptsReplaceOtherPapersInTheSetup()
    {
        var rig = new SetupPaperTests.Rig(confirmed: false);
        await rig.PaperOn("HP LaserJet A4", Others[13].Lines);
        await rig.PaperOn("HP LaserJet A4", Others[13].Lines.Select(l => l.Replace("88412", "88413")).ToArray());
        await rig.Paper(Receipt(1001, "1.500", "0.500", "2.000"));
        await rig.Paper(Receipt(1002, "2.500", "0.500", "3.000"));
        Assert.True(rig.Steps.Printer == "XP-80" && rig.Shown() == "1001 2.000, 1002 3.000", rig.Steps.Printer + ": " + rig.Shown());
    }

    /// <summary>A listener of ours that throws, or a paper nobody can read, never silences the printer.</summary>
    public static async Task TestAnErrorNeverSilencesThePrinter()
    {
        var rig = new PaperTests.Rig();
        int throws = 2;
        rig.Agent.ReceiptProcessed += _ => { if (throws-- > 0) throw new IOException("disk full"); };
        var broken = rig.Agent.ProcessPaperAsync("XP-80", () => throw new InvalidOperationException("broken"), _ => true);
        var first = rig.Paper("SALE one", "INVOICE 501", "TOTAL 6.670");
        var next = rig.Paper("SALE two", "INVOICE 502", "TOTAL 7.000");
        var all = Task.WhenAll(broken, first, next);
        Assert.True(await Task.WhenAny(all, Task.Delay(8000)) == all, "the lane goes on");
        Assert.True((await first).QrPrinted && (await next).QrPrinted, "and both receipts have their slips");
        Assert.Equal(0, await rig.Agent.SendWaitingAsync(TimeSpan.FromSeconds(3)), "nothing hangs");
    }

    /// <summary>How many receipts got a QR, and why the others did not, is one number; how many QRs were wrong another.</summary>
    public static async Task TestCoverageIsCountedApartFromCorrectness()
    {
        var rig = new PaperTests.Rig();
        for (int i = 1; i <= 8; i++) await rig.Paper("SALE " + i, "INVOICE " + (500 + i), "TOTAL 6.670");
        rig.TooLate = true;
        await rig.Paper("SALE late", "INVOICE 509", "TOTAL 6.670");
        rig.TooLate = false;
        await rig.Paper("SALE torn", "INVOICE 510");
        await rig.Paper("REFUND", "INVOICE 9", "TOTAL 5.000");
        rig.Agent.SlipLost(); // Windows printed a newer paper before the eighth slip
        var c = rig.Cfg.Current;
        Assert.True(c.TodayQr == 7 && c.TodayMissed["late"] == 2 && c.TodayMissed["unsure_total"] == 1 && c.TodayMissed.Count == 2, $"{c.TodayQr}: {string.Join(", ", c.TodayMissed)}");
        rig.Now += TimeSpan.FromDays(1);
        await rig.Paper("SALE next", "INVOICE 511", "TOTAL 6.670");
        for (int i = 0; i < 100 && !rig.Bodies("/report").Any(b => b.GetProperty("message").GetString()!.StartsWith("coverage")); i++) await Task.Delay(20);
        Assert.Equal("coverage 2026-12-25: qr 7 of 10 (70.0%), late 2, unsure_total 1; corrected by the owner 0",
            rig.Bodies("/report").Select(b => b.GetProperty("message").GetString()).Single(m => m!.StartsWith("coverage")));
        Assert.True(c.TodayQr == 1 && c.TodayMissed.Count == 0, "a new day");
    }

    // ---------- the check slip ----------

    /// <summary>It shows the receipt and gives nothing: no call, no code, no number used, and it can never pass for a receipt's QR.</summary>
    public static async Task TestTheCheckSlipGivesNothing()
    {
        var rig = Till(confirmed: false);
        ReceiptRecord one = await rig.Paper(Receipt(1001, "1.500", "0.500", "2.000")), two = await rig.Paper(Receipt(1002, "2.500", "0.500", "3.000"));
        rig.Agent.ConfirmPapers(new[] { one, two });
        var c = rig.Cfg.Current;
        long seq = c.NextSeq;
        int calls = rig.Http.Calls.Count, codes = c.CodePool.Count, qr = c.TodayQr;
        var (slip, number) = rig.Agent.CheckSlip(two)!.Value;
        Assert.True(slip.Url.StartsWith("https://daymanjo.com/c/shop/k/") && slip.Caption == QrReceipt.CheckCaption && number.Length == 4, slip.Url);
        Assert.True(c.NextSeq == seq && rig.Http.Calls.Count == calls && c.CodePool.Count == codes && c.TodayQr == qr && c.PrintedCodes.Count == 0, "nothing is used or sent");
        var token = slip.Url.Substring(slip.Url.LastIndexOf('/') + 1).Split('.');
        byte[] payload = DeskSigner.FromB64Url(token[0]), signature = DeskSigner.FromB64Url(token[1]);
        using var key = DeskSigner.Open(c.SignKeyProtected!);
        Assert.True(payload[0] == 2 && Encoding.UTF8.GetString(payload, 13, payload.Length - 13) == "1002" && (payload[7] << 24 | payload[8] << 16 | payload[9] << 8 | payload[10]) == 3000, "this receipt");
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes("dayman-check|").Concat(payload).ToArray(), signature, System.Security.Cryptography.HashAlgorithmName.SHA256), "signed by this device, as a check");
        payload[0] = 1;
        Assert.True(!key.VerifyData(payload, signature, System.Security.Cryptography.HashAlgorithmName.SHA256), "and never a receipt's signature");
        Assert.True(rig.Agent.CheckSlip(two)!.Value.Slip.Url != slip.Url, "each one its own");
        rig.Cfg.Update(x => x.ClaimBase = null);
        Assert.True(rig.Agent.CheckSlip(two) == null, "without the server it waits");
    }

    /// <summary>A printer renamed, or plugged in again under another name, stays the receipt printer; another one of the office does not become it.</summary>
    public static void TestAPrinterKeepsItsPlaceUnderAnotherName()
    {
        var c = new DeskConfig { ReceiptPrinters = { "XP-80" }, Listened = { new ListenedPrinter { Name = "XP-80", Direct = true } }, PrinterPlaces = { ["XP-80"] = "USB001|XP" }, Memories = { ["XP-80"] = new ReaderMemory { Sales = 9 } } };
        var hp = ("HP", "USB005", "HP");
        Assert.Equal(0, c.Moved(new[] { ("XP-80", "USB001", "XP"), hp }).Count, "nothing moved");
        Assert.Equal(0, c.Moved(Array.Empty<(string, string, string)>()).Count, "the spooler is down: no guess");
        Assert.Equal(0, c.Moved(new[] { hp }).Count, "gone");
        Assert.Equal(0, c.Moved(new[] { ("A", "USB001", "XP"), ("B", "USB001", "XP") }).Count, "two could be it: no guess");
        var copy = c.Moved(new[] { ("XP-80", "USB001", "XP"), ("XP-80 (Copy 1)", "USB002", "XP"), ("XP-80 (HP)", "USB005", "HP") }).Single();
        Assert.True(copy == ("XP-80", "XP-80 (Copy 1)", true), "plugged in again");
        c.Follow(copy.Old, copy.New, copy.Both);
        Assert.True(string.Join(",", c.ReceiptPrinters) == "XP-80,XP-80 (Copy 1)" && c.Memories["XP-80 (Copy 1)"].Sales == 9 && c.Listened.Single().Name == "XP-80", "both are ours, each with its own settings");
        c = new DeskConfig { ReceiptPrinters = { "XP-80" }, Listened = { new ListenedPrinter { Name = "XP-80", Direct = true } }, PrinterPlaces = { ["XP-80"] = "USB001|XP" }, Memories = { ["XP-80"] = new ReaderMemory { Sales = 9 } } };
        var named = c.Moved(new[] { ("Cashier", "USB001", "XP"), hp }).Single();
        c.Follow(named.Old, named.New, named.Both);
        Assert.True(c.ReceiptPrinters.Single() == "Cashier" && c.Listened.Single() is { Name: "Cashier", Direct: true } && c.Memories.Keys.Single() == "Cashier" && c.PrinterPlaces.Keys.Single() == "Cashier", "all of it under the new name");
    }

    // ---------- one slip and one claim for each sale ----------

    /// <summary>Two customers, the same amount, one right after the other: two QRs. A reprint, also after a restart and without internet: the same one.</summary>
    public static async Task TestOneClaimForEachSale()
    {
        var rig = Till(confirmed: false);
        rig.Agent.ConfirmPapers(new[] { await rig.Paper(Receipt(1001, "1.500", "0.500", "2.000")), await rig.Paper(Receipt(1002, "2.500", "0.500", "3.000")) });
        var both = await Task.WhenAll(rig.Paper(Receipt(1003, "1.500", "0.500", "2.000")), rig.Paper(Receipt(1004, "1.500", "0.500", "2.000")));
        Assert.True(both.All(r => r.QrPrinted), "both slips");
        Assert.True(rig.Slips[0].Url != rig.Slips[1].Url && rig.Slips[0].Invoice == "1003" && rig.Slips[1].Invoice == "1004", "each its own");
        await rig.Paper(Receipt(1003, "1.500", "0.500", "2.000"));
        Assert.Equal(rig.Slips[0].Url, rig.Slips[2].Url, "a reprint");

        rig.Offline = true;
        await rig.Paper(Receipt(1005, "1.500", "0.500", "2.000"));
        rig.Now += TimeSpan.FromMinutes(1);
        await rig.Paper(Receipt(1005, "1.500", "0.500", "2.000"));
        Assert.Equal(rig.Slips[3].Url, rig.Slips[4].Url, "a reprint without internet");
        rig.Cfg.Update(_ => { });

        var again = Till(folder: rig.Folder);
        await again.Paper(Receipt(1005, "1.500", "0.500", "2.000"));
        Assert.Equal(rig.Slips[3].Url, again.Slips[0].Url, "a reprint after the program started again");
        await again.Paper(Receipt(1006, "1.500", "0.500", "2.000"));
        Assert.True(again.Slips[1].Url != again.Slips[0].Url && rig.Slips.All(s => s.Url != again.Slips[1].Url), "the next sale has its own");
        await again.Agent.FlushQueueAsync();
        Assert.Equal(0, again.Queue.Snapshot().Count(i => i.Type == "receipt"), "what waited was sent");
        var seqs = rig.Bodies("/receipt").Concat(again.Bodies("/receipt")).GroupBy(b => b.GetProperty("invoiceNo").GetString()).Where(g => g.Select(b => b.GetProperty("seq").GetInt64()).Distinct().Count() > 1).ToList();
        Assert.Equal(0, seqs.Count, "one number for each sale, however often it was sent");
    }
}
