using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3 on any till (docs/COMPATIBILITY.md): how a POS may send one sale to its printers.</summary>
public static class CompatTests
{
    static string[] Sale(int no, string total = "2.000", string item = "1.500", string rest = "0.500") => new[] { "CORNER GRILL HOUSE", "King Street 12, Amman", "Invoice No: " + no, "Date: 25/12/2026 17:30", "Burger   " + item, "Cola   " + rest, "TOTAL JOD   " + total, "Cash   " + total, "Thank you" };
    static readonly string[] Kitchen = { "KITCHEN ORDER 55", "Table 4", "2 x Burger no onion", "1 x Cola" };
    static readonly string Cut = "\u001dV\u0042\0";
    static SpoolContent Bytes(params string[] parts) => PaperTests.Raw(Encoding.ASCII.GetBytes("\u001b@" + string.Concat(parts)));
    static string T(string[] lines) => string.Join("\n", lines) + "\n\n\n" + Cut;

    static async Task<PaperTests.Rig> Till(params string[] more)
    {
        var rig = new PaperTests.Rig(confirmed: false);
        rig.Agent.ReadPage = SmartReader.Read;
        foreach (var p in new[] { "XP-80" }.Concat(more))
            rig.Agent.ConfirmPapers(new[] { await rig.Job("a", PaperTests.Page(Sale(1001)), p), await rig.Job("b", PaperTests.Page(Sale(1002, "3.000", "2.500")), p) });
        rig.Now += TimeSpan.FromMinutes(5);
        return rig;
    }

    static string Url(PaperTests.Rig rig) => string.Join(",", rig.Slips.Select(s => s.Url).Distinct());
    static async Task Wait(Func<bool> done, string what) { for (int i = 0; i < 100 && !done(); i++) await Task.Delay(20); Assert.True(done(), what); }

    /// <summary>One job with everything in it, as bytes with cuts between and as one drawn document.</summary>
    static IEnumerable<SpoolContent> OneJob(params string[][] papers) => new[] { Bytes(papers.Select(T).ToArray()), PaperTests.Page(papers.SelectMany(p => p).ToArray()) };

    /// <summary>Bixolon's Windows driver (seen on a real SRP-350plusV job, 1 Jan 2027): its greeting, then the picture packed in bands.</summary>
    public static void TestBixolonPackedPicture()
    {
        const int wide = 71, high = 246;
        var rows = new byte[wide * high * 2];
        for (int i = 0; i < rows.Length; i++) rows[i] = (i / 7 % 5) switch { 0 => 0xFF, 1 => (byte)(i * 31 % 254 + 1), _ => 0 };
        var job = new List<byte> { 0x1B, 0x1D, 0x5D, 0x1C, 0x7A, 0x12 };
        job.AddRange(Encoding.ASCII.GetBytes("BIXOL\u001dVBONPRINTER\u001b@\u001b=\u0001\0\0\0\0"));
        for (int band = 0; band < 2; band++)
        {
            job.AddRange(new byte[] { 8, (byte)'C', (byte)'R', 0, 0, 0, 0, 0, wide * 8 & 255, wide * 8 >> 8, high, 0 });
            for (int i = band * wide * high, end = i + wide * high; i < end;)
            {
                byte b = rows[i];
                int n = 1;
                if (b is 0 or 0xFF) while (i + n < end && n < 255 && rows[i + n] == b) n++;
                job.Add(b);
                if (b is 0 or 0xFF) job.Add((byte)n);
                i += n;
            }
            job.AddRange(new byte[] { 8, (byte)'C', (byte)'R', 0xFF, 0, 0, 0, 0 });
        }
        var whole = job.ToArray();
        var parsed = EscPosParser.Parse(whole);
        Assert.True(!parsed.Star && !parsed.HasCut && parsed.TextBytes == 0, "the greeting is no command and no text");
        var picture = RasterDecoder.Decode(whole, parsed)!;
        Assert.Equal(wide * 8, picture.Width);
        Assert.Equal(high * 2, picture.Height);
        for (int i = 0; i < rows.Length * 8; i++) if (picture.Pixels[i] != (rows[i / 8] >> 7 - i % 8 & 1)) throw new Exception("dot " + i);
        Assert.True(RasterDecoder.Decode(whole.Take(1000).ToArray()) == null, "a cut off picture is none");
    }

    /// <summary>A ticket for the cook that never says «kitchen»: an order number, things, counts, and no price.</summary>
    public static void TestAnOrderWithoutPricesIsTheCooks()
    {
        ReadResult Read(params string[] lines) => SmartReader.Read(ReceiptPage.FromLines(lines, "emf"), new ReaderMemory(), new DateTime(2026, 12, 25, 17, 31, 0));
        Assert.Equal(PaperKind.Kitchen, Read("مطعم الساحة", "طلب #24", "تاريخ الطباعة 2026-12-25 17:30", "الصنف   العدد", "وجبة شاورما   1", "بطاطا مقلية   1", "عدد الأصناف   2", "شكرا لزيارتكم").Kind);
        Assert.True(Read("مطعم الساحة", "طلب #24", "2026-12-25 17:30", "الصنف   العدد   السعر", "وجبة شاورما   1   3.500", "بطاطا مقلية   1   1.000", "الإجمالي   4.500", "نقدي   4.500").Kind == PaperKind.Sale, "with prices it is a sale");
    }

    public static async Task TestTwoCopiesInOneJobAreOneSale()
    {
        foreach (var job in OneJob(Sale(1003), Sale(1003)).Concat(OneJob(Sale(1003).Append("CUSTOMER COPY").ToArray(), Sale(1003).Append("MERCHANT COPY").ToArray())))
        {
            var rig = await Till();
            var rec = await rig.Job("copies", job);
            Assert.True(rec.QrPrinted && rec.InvoiceNo == "1003" && rec.Total == 2m && rig.Slips.Count == 1, rec.Status);
        }
    }

    /// <summary>A POS that sends every row as a job of its own: one receipt, one slip, behind the last row.</summary>
    public static async Task TestAReceiptSentRowByRow()
    {
        foreach (bool bytes in new[] { false, true })
        {
            var rig = await Till();
            async Task<ReceiptRecord[]> Print(int no, int from = 0)
            {
                var rows = Sale(no).Skip(from).Append("Thank you").ToArray();
                var all = new List<Task<ReceiptRecord>>();
                if (bytes) all.Add(rig.Job("start", PaperTests.Raw(new byte[] { 0x1b, (byte)'@' })));
                for (int i = 0; i < rows.Length; i++)
                {
                    all.Add(rig.Job(no + " row " + i, bytes ? PaperTests.Raw(Encoding.ASCII.GetBytes(rows[i] + "\n")) : PaperTests.Page(rows[i])));
                    await Task.Delay(30);
                }
                return await Task.WhenAll(all);
            }
            var got = await Print(1003);
            Assert.True(got.Distinct().Count() == 1 && got[0].QrPrinted && got[0].InvoiceNo == "1003" && got[0].Total == 2m, $"bytes {bytes}: {got[^1].Status}");
            Assert.Equal("1003 row " + (Sale(1003).Length), string.Join(",", rig.Slips.Select(s => s.After)), "behind the last row");
            // Two customers in one breath: nothing is better than one's code under the other's receipt.
            int had = rig.Slips.Count;
            var two = Print(1004);
            await two;
            Assert.Equal(had + 1, rig.Slips.Count, "the next customer has his own");
            var both = await Task.WhenAll(Print(1005), Print(1006));
            Assert.True(rig.Slips.Skip(had + 1).All(s => s.Invoice is null), "mixed rows give nothing: " + string.Join(",", rig.Slips.Select(s => s.Invoice)));
            // A whole receipt right behind some lost rows is read as always.
            var torn = rig.Job("torn", PaperTests.Page("Coffee"));
            var whole = rig.Job("whole", PaperTests.Page(Sale(1007)));
            Assert.True(!(await torn).QrPrinted && (await whole).QrPrinted, "the whole one");
        }
    }

    /// <summary>The cook's ticket behind the receipt in the same job: the slip comes behind both (Ali, 31 Dec 2026).</summary>
    public static async Task TestKitchenTicketBehindTheReceiptInOneJob()
    {
        string[] ar = { "مطعم الزاوية", "رقم الفاتورة 1003", "التاريخ 25/12/2026 17:30", "برغر لحم   1.500", "كولا   0.500", "المجموع الكلي   2.000 دينار", "شكرا لزيارتكم" }, cook = { "طلب مطبخ رقم 55", "طاولة 4", "2 برغر بدون بصل", "1 كولا" };
        foreach (var job in OneJob(Sale(1003), Kitchen).Concat(OneJob(Sale(1003), Sale(1003), Kitchen)))
        {
            var rig = await Till();
            var rec = await rig.Job("both", job);
            Assert.True(rec.QrPrinted && rec.InvoiceNo == "1003" && rec.Total == 2m && rig.Slips.Count == 1, rec.Status);
        }
        var own = new PaperTests.Rig();
        own.Agent.ReadPage = SmartReader.Read;
        Assert.True((await own.Job("ar", PaperTests.Page(ar.Concat(cook).ToArray()))).QrPrinted, "in Arabic");
    }

    /// <summary>The cook's ticket is its own job and was faster than the slip: the slip goes behind it, once. Never behind another sale.</summary>
    public static async Task TestTheSlipGoesBehindAFasterKitchenTicket()
    {
        var rig = await Till();
        int had = rig.Slips.Count;
        rig.Refuse = "receipt";
        var sale = rig.Job("receipt", PaperTests.Page(Sale(1003)));
        var ticket = rig.Job("ticket", PaperTests.Page(Kitchen));
        Assert.True((await sale).QrPrinted && !(await ticket).QrPrinted, (await sale).Status);
        Assert.Equal("ticket", string.Join(",", rig.Slips.Skip(had).Select(s => s.After)));
        // It had its place and lost it to the ticket a moment later.
        await rig.Job("second", PaperTests.Page(Sale(1004)));
        await rig.Job("its ticket", PaperTests.Page(Kitchen));
        rig.Agent.SlipLost("XP-80");
        Assert.Equal("ticket,second,its ticket", string.Join(",", rig.Slips.Skip(had).Select(s => s.After)));
        Assert.Equal(rig.Slips[^2].Url, rig.Slips[^1].Url);
        // Another sale went first: no slip for this one.
        rig.Refuse = "third";
        var third = rig.Job("third", PaperTests.Page(Sale(1005)));
        var fourth = rig.Job("fourth", PaperTests.Page(Sale(1006)));
        Assert.True(!(await third).QrPrinted && (await fourth).QrPrinted, "never behind another customer's receipt");
        Assert.Equal("fourth", rig.Slips[^1].After);
    }

    /// <summary>The ticket first and the receipt last, or a word about the kitchen at the foot of a receipt: the slip comes as always.</summary>
    public static async Task TestTheReceiptLastInItsJobKeepsItsSlip()
    {
        foreach (var job in OneJob(Kitchen, Sale(1003))
            .Concat(OneJob(Sale(1003).Concat(new[] { "Our kitchen", "is open until 12", "Call 0790000000" }).ToArray()))
            .Concat(OneJob(Sale(1003).Concat(new[] { "مطبخنا مفتوح", "حتى الساعة 12", "شكرا لكم" }).ToArray())))
        {
            var rig = await Till();
            var rec = await rig.Job("receipt", job);
            Assert.True(rec.QrPrinted && rec.InvoiceNo == "1003" && rec.Total == 2m, rec.Status);
        }
    }

    /// <summary>Two receipts in one job (a day printed again): it gave the number of the first with the total of the second.</summary>
    public static async Task TestTwoSalesInOneJobGiveNothing()
    {
        foreach (var job in OneJob(Sale(1003), Sale(1004, "4.000", "3.500")))
        {
            var rig = await Till();
            var rec = await rig.Job("two", job);
            Assert.True(!rec.QrPrinted && !rec.Registered && rig.Slips.Count == 0 && rec.Missed == DeskAgent.Missed.Several, rec.Status);
            Assert.True((await rig.Job("next", PaperTests.Page(Sale(1005)))).QrPrinted, "the next one as always");
        }
    }

    public static async Task TestOneSaleOnTwoPrintersIsOneCode()
    {
        var rig = await Till("Second");
        await rig.Job("a", PaperTests.Page(Sale(1003)));
        await rig.Job("b", PaperTests.Page(Sale(1003)), "Second");
        Assert.True(rig.Slips.Count == 2 && !Url(rig).Contains(','), "both papers carry the same code");

        // One printer knows the printed number, the other goes by the program's own mark.
        foreach (bool madeFirst in new[] { true, false })
        {
            rig = await Till("Second");
            int n = 0;
            rig.Agent.ReadPage = (page, memory, now) =>
            {
                var r = SmartReader.Read(page, memory, now);
                return new ReadResult { Kind = r.Kind, Total = r.Total, TotalCertain = true, TotalRow = r.TotalRow, InvoiceNo = (n == 0) == madeFirst ? "M9M15B8" + r.InvoiceNo : r.InvoiceNo, InvoiceMade = (n == 0) == madeFirst, InvoiceCertain = true, InvoiceRow = r.InvoiceRow };
            };
            await rig.Job("a", PaperTests.Page(Sale(1003)));
            n = 1;
            await rig.Job("b", PaperTests.Page(Sale(1003)), "Second");
            Assert.True(rig.Slips.Count == 2 && !Url(rig).Contains(','), "one sale, one code");
            Assert.Equal(1, rig.Bodies("/receipt").Select(b => b.GetProperty("invoiceNo").GetString()).Distinct().Count());
            await rig.Job("c", PaperTests.Page(Sale(1004)), "Second");
            Assert.True(Url(rig).Contains(','), "the next sale of the same amount has its own");
        }
    }

    /// <summary>A Star printer's own commands: a slip in ESC/POS bytes would come out as letters, so its driver draws it.</summary>
    public static async Task TestAStarPrinterGetsADrawnSlip()
    {
        foreach (var (star, head) in new[] { (false, "\u001b@\u001b!\0"), (true, "\u001b@\u001b\u001dt\u0020"), (true, "\u001b@\u001b\u001eF\0") })
        {
            var rig = await Till();
            Slip? slip = null;
            var rec = await rig.Agent.ProcessPaperAsync("XP-80", () => PaperTests.Raw(Encoding.ASCII.GetBytes(head + T(Sale(1003)))), s => { slip = s; return true; });
            Assert.True(rec.QrPrinted && slip!.Raw == !star, (star ? "Star: " : "ESC/POS: ") + rec.Status);
        }
    }

    // ---------- another printer in the till's place ----------

    public static void TestWhichPrintersAreRead()
    {
        string[] now = { "XP-80", "HP" };
        var c = new DeskConfig();
        Assert.True(now.All(p => c.Reads(p, now)), "the setup: every printer");
        c.ReceiptPrinters.Add("XP-80");
        Assert.True(c.Reads("xp-80", now) && !c.Reads("HP", now), "then only the confirmed one");
        c.KnownPrinters = now.ToList();
        Assert.True(!c.Reads("HP", now) && c.Reads("POS-58", now.Append("POS-58").ToArray()), "and one that is new on this PC");
        Assert.True(c.Reads("HP", new[] { "HP" }), "the confirmed one is gone: whichever took its place");
    }

    /// <summary>The till's printer broke and another one prints its receipts: after two sales it is known, and the second has its slip.</summary>
    public static async Task TestAReplacedPrinterIsFollowed()
    {
        var rig = await Till();
        await rig.Job("a", PaperTests.Page(Sale(1003)));
        rig.Now += TimeSpan.FromMinutes(5);
        var one = await rig.Job("b", PaperTests.Page(Sale(1004, "4.000", "3.500")), "POS-58");
        Assert.True(one.Unconfirmed && !one.QrPrinted, "the first one could be anything");
        Assert.True(!(await rig.Job("b", PaperTests.Page(Sale(1004, "4.000", "3.500")), "POS-58")).QrPrinted, "the same one again proves nothing");
        var two = await rig.Job("c", PaperTests.Page(Sale(1005, "5.000", "4.500")), "POS-58");
        Assert.True(two.QrPrinted && !two.Unconfirmed && two.InvoiceNo == "1005", two.Status);
        Assert.Equal("XP-80,POS-58", string.Join(",", rig.Cfg.Current.ReceiptPrinters));
        Assert.True((await rig.Job("d", PaperTests.Page(Sale(1006)), "POS-58")).QrPrinted, "and so on");
    }

    /// <summary>The kitchen's new printer repeats every receipt; an office printer prints other documents; the owner adds one himself.</summary>
    public static async Task TestWhatIsNotFollowed()
    {
        var rig = await Till();
        for (int i = 0; i < 4; i++)
        {
            // (Its paper may come before the receipt or after it.)
            if (i % 2 == 0) await rig.Job("k", PaperTests.Page(Sale(1003 + i)), "Cook");
            Assert.True((await rig.Job("r", PaperTests.Page(Sale(1003 + i)))).QrPrinted, "the till's own");
            if (i % 2 == 1) await rig.Job("k", PaperTests.Page(Sale(1003 + i)), "Cook");
            rig.Now += TimeSpan.FromMinutes(1);
        }
        rig.Cfg.Update(c => c.KnownPrinters = new List<string> { "XP-80" });
        foreach (var (name, lines) in ReceiptPrinterTests.Others) await rig.Job(name, PaperTests.Page(lines), "HP");
        Assert.Equal("XP-80", string.Join(",", rig.Cfg.Current.ReceiptPrinters));
        Assert.True(rig.Cfg.Current.KnownPrinters!.Contains("HP") && !rig.Cfg.Current.KnownPrinters.Contains("Cook"), "an office printer is let go");
        rig.Agent.AddingPrinter = true;
        for (int i = 0; i < 3; i++) await rig.Job("n", PaperTests.Page(Sale(1010 + i)), "New");
        Assert.Equal("XP-80", string.Join(",", rig.Cfg.Current.ReceiptPrinters), "his yes is asked for");
    }

    // ---------- queues, ports and what cannot be done ----------

    public static void TestQueuesAndTheirPorts()
    {
        string me = Environment.MachineName;
        foreach (var port in new[] { "USB001", "COM3:", "LPT1:", "192.168.1.50", "IP_192.168.1.50", "WSD-4f0e", "http://192.168.1.9:631/ipp", "ESDPRT001", "BTH001", "TMUSB001", "USB001,USB002" })
            Assert.Equal(null, QueueFilter.Skip("Till", port, "XP-80"), port);
        foreach (var (name, port, driver) in new[] { ("Easy", "TS004", "Remote Desktop Easy Print"), ("EPSON TM-T20 (redirected 2)", "TS001", "EPSON TM-T20") })
        {
            Assert.True(QueueFilter.Skip(name, port, driver)!.StartsWith("redirected") && new PrinterFact { Name = name, Port = port, Driver = driver } is { Redirected: true, Real: false }, name);
        }
        foreach (var own in new[] { @"\\localhost\till", @"\\127.0.0.1\till", @"\\" + me + @"\till" })
        {
            Assert.Equal(null, QueueFilter.SharedFrom(own), "this PC is no other PC: " + own);
            Assert.True(QueueFilter.Skip("Loop", own, "Generic / Text Only")!.StartsWith("no paper"), "read once, in the queue it goes to");
        }
        Assert.Equal("CASHIER2", QueueFilter.SharedFrom(@"\\CASHIER2\till"));
        Assert.Equal("shared from PC CASHIER2", QueueFilter.Skip("Till", @"\\CASHIER2\till", "XP-80"));
        Assert.True(QueueFilter.Pool("USB001,USB002") && !QueueFilter.Pool("USB001"), "a pool");
    }

    public static void TestTheDoctorSaysWhatCannotBeDone()
    {
        PcFacts Pc(params PrinterFact[] printers) => new() { PcNow = DateTimeOffset.UtcNow, Spooler = "running", Listening = true, Printers = printers.ToList() };
        PrinterFact Till(string port = "USB001") => new() { Name = "XP-80", Driver = "XP-80", Port = port, Default = true };
        void Says(PcFacts f, string id, params string[] words)
        {
            var x = Doctor.First(Doctor.Examine(f));
            Assert.Equal(id, x?.Id, string.Join(" ", words));
            foreach (var w in words) Assert.True((x!.Title + " " + x.Next).Contains(w), $"{id} says «{w}»: {x.Title} {x.Next}");
        }
        Says(Pc(new PrinterFact { Name = "XP-80 (redirected 2)", Port = "TS001", Driver = "Remote Desktop Easy Print", Default = true }), Doctor.PrinterShared, "Remote Desktop", "الجهاز الموصولة به الطابعة");
        Says(Pc(Till("USB001,USB002")), Doctor.PrinterError, "Enable printer pooling");
        var tablet = Pc(Till());
        tablet.NoPaper = true;
        Says(tablet, Doctor.NoPaper, "تابلت", "وضع الشبكة");
        tablet.NetworkPrinting.Add("FoodPos");
        Says(tablet, Doctor.PosBypasses, "FoodPos", "وضع الشبكة");
    }

    /// <summary>An evening cashier with his own Windows account (an administrator): the program starts for him too. A refusal of that task stops nothing.</summary>
    public static void TestAnotherWindowsAccount()
    {
        var xml = ScheduledTasks.TrayOthersXml(@"C:\x\DaymanDesk.exe");
        Assert.True(xml.Contains("<LogonTrigger><Enabled>") && xml.Contains("<GroupId>S-1-5-32-544</GroupId>") && !xml.Contains("UserId") && xml.Contains("--tray"), xml);
        var sh = new FakeShell { Override = s => s.Contains(ScheduledTasks.TrayOthers) ? new ShellResult(1, "", "refused") : null };
        ScheduledTasks.Register(sh, @"C:\x\DaymanDesk.exe", @"PC\ali");
        Assert.Equal(3, sh.Scripts.Count);
        Assert.True(ScheduledTasks.RemoveScript().Contains(ScheduledTasks.TrayOthers), "it goes with the others");
    }
}
