using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3: every finding of the doctor, the order of causes, its repairs, and the three lines of the setup.</summary>
public static class DoctorTests
{
    static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    static PrinterFact Till(Action<PrinterFact>? change = null)
    {
        var p = new PrinterFact { Name = "XP-80C", Driver = "XP-80C", Port = "USB001", Default = true };
        change?.Invoke(p);
        return p;
    }

    static PrinterFact Pdf() => new() { Name = "Microsoft Print to PDF", Driver = "Microsoft Print To PDF", Port = "PORTPROMPT:" };

    static PcFacts Healthy(Action<PcFacts>? change = null)
    {
        var f = new PcFacts
        {
            Windows = new Version(10, 0, 19045), Admin = true, NetRelease = 533320, FreeMb = 50_000, Installed = true, ExeFound = true,
            Antivirus = { "Windows Defender" }, ServerOk = true, ServerStatus = 405, NetworkUp = true, Internet = true, DnsOk = true,
            PcNow = Now, ServerNow = Now, Build = new DateTime(2026, 12, 25), Spooler = "running", Listening = true,
            Printers = new List<PrinterFact> { Till(), Pdf() },
        };
        change?.Invoke(f);
        return f;
    }

    static void Offline(PcFacts f) { f.ServerOk = false; f.ServerStatus = 0; f.ServerNow = null; }

    /// <summary>The first problem of a healthy PC with one thing changed.</summary>
    static Finding? First(Action<PcFacts> change) => Doctor.First(Doctor.Examine(Healthy(change)));

    /// <param name="cause">Part of the English detail: several causes share one id of the server.</param>
    static void Expect(string id, Action<PcFacts> change, string? says = null, string? cause = null)
    {
        var f = First(change);
        Assert.Equal(id, f?.Id, id);
        if (cause != null) Assert.True(f!.Detail.Contains(cause), $"{id} because of «{cause}»: {f.Detail}");
        Assert.True(f!.Next.Length > 0 && f.Title.Length > 0, id + " says what to do");
        Assert.True(Regex.IsMatch(f.Id, "^[a-z_]{1,40}$"), id + " is a wire id");
        Assert.True(!Regex.IsMatch(f.Title + f.Next, "[٠-٩—]"), id + " Latin digits, no dash");
        if (says != null) Assert.True((f.Title + f.Next).Contains(says), $"{id} names «{says}»: {f.Title} {f.Next}");
    }

    public static void TestHealthyPcHasNoFinding()
    {
        var all = Doctor.Examine(Healthy());
        Assert.True(all.All(x => x.State == FindingState.Ok), string.Join(", ", Doctor.Ids(all)));
        Assert.Equal(0, Doctor.Ids(all).Count, "no ids");
        // Waiting is not a problem of the PC while nothing is known: a probe that failed gives no finding.
        Assert.Equal(0, Doctor.Ids(Doctor.Examine(new PcFacts { PcNow = Now })).Count, "nothing known, nothing claimed");
        // An office printer that is off, or an unused old queue, is nobody's problem.
        Assert.Equal(null, First(f => f.Printers!.Add(new PrinterFact { Name = "HP LaserJet", Driver = "HP", Port = "WSD-1", Offline = true })), "unused printer off");
        Assert.Equal(null, First(f => { f.Printers![0].Used = true; f.Printers[0].Default = false; f.Printers.Add(Till(p => { p.Name = "HP"; p.Offline = true; })); }), "default printer off, receipts elsewhere");
    }

    public static void TestWindowsAndProgram()
    {
        Expect(Doctor.WindowsOld, f => f.Windows = new Version(6, 0, 6002));
        Expect(Doctor.WindowsOld, f => f.Windows = new Version(6, 1, 7600));
        Expect(Doctor.WindowsOld, f => f.Windows = new Version(6, 2, 9200));
        Assert.Equal(null, First(f => { f.Windows = new Version(6, 1, 7601); f.ServicePack = 1; }), "windows 7 sp1");
        Expect(Doctor.WindowsS, f => f.SMode = true);
        Expect(Doctor.NetMissing, f => f.NetRelease = 461814);
        Expect(Doctor.NoAdmin, f => f.Admin = false);
        Expect(Doctor.DiskFull, f => f.FreeMb = 120);
        Expect(Doctor.Antivirus, f => { f.ExeFound = false; f.Antivirus.Add("Avast Antivirus"); }, "Avast Antivirus");
        Expect(Doctor.Antivirus, f => f.Blocked = "copy denied", "Windows Defender");
        Expect(Doctor.Antivirus, f => { f.Blocked = "copy denied"; f.Antivirus.Clear(); }, "برنامج الحماية");
        Assert.Equal(null, First(f => { f.Installed = false; f.ExeFound = false; }), "not installed yet");
    }

    public static void TestInternetToldApart()
    {
        Expect(Doctor.NoInternet, f => { Offline(f); f.NetworkUp = false; f.Internet = false; }, cause: "no network");
        Expect(Doctor.LoginPage, f => { Offline(f); f.LoginPage = true; f.Internet = null; });
        Expect(Doctor.NoInternet, f => { Offline(f); f.Internet = false; f.DnsOk = false; f.RawInternet = false; }, cause: "no answer");
        Expect(Doctor.DnsBroken, f => { Offline(f); f.Internet = false; f.DnsOk = false; f.RawInternet = true; });
        Expect(Doctor.DnsBroken, f => { Offline(f); f.DnsOk = false; });
        Expect(Doctor.ProxyNeeded, f => { Offline(f); f.Internet = false; f.Proxy = "10.0.0.1:8080"; });
        Expect(Doctor.Tls, f => { Offline(f); f.Tls = "root"; f.MissingRoots.Add("ISRG Root X1"); }, cause: "missing: ISRG Root X1");
        Expect(Doctor.Tls, f => { Offline(f); f.Tls = "other"; f.TlsIssuer = "Kaspersky Anti-Virus Personal Root"; f.MissingRoots.Add("ISRG Root X2"); }, "Kaspersky");
        Expect(Doctor.Tls, f => { Offline(f); f.Tls = "root"; }, cause: "certificate from");
        Expect(Doctor.ServerDown, f => { Offline(f); f.ServerStatus = 502; }, cause: "answered 502");
        Expect(Doctor.ServerDown, f => { Offline(f); f.Tls = "failed"; }, cause: "not reached");
        Assert.True(!Doctor.Examine(Healthy(f => { Offline(f); f.Proxy = "10.0.0.1:8080"; f.Internet = false; })).Any(x => x.Detail.Contains("10.0.0.1")), "no address in the detail");
    }

    public static void TestClock()
    {
        Expect(Doctor.ClockWrong, f => f.ServerNow = Now.AddDays(3), "10.01.2027");
        // HTTPS fails for a wrong clock: the clock is the cause, whatever the certificate says.
        Expect(Doctor.ClockWrong, f => { Offline(f); f.PcNow = new DateTimeOffset(2010, 1, 1, 0, 0, 0, TimeSpan.Zero); f.Tls = "time"; f.MissingRoots.Add("x"); });
        Assert.Equal(null, First(f => f.ServerNow = Now.AddHours(3)), "a wrong time zone is corrected by the program");
    }

    public static void TestQueueAndPrinters()
    {
        Expect(Doctor.SpoolerOff, f => { f.Spooler = "stopped"; f.Printers = new(); });
        Expect(Doctor.SpoolerOff, f => f.Spooler = "disabled");
        Expect(Doctor.SpoolerOff, f => f.Spooler = "missing", cause: "no spooler service");
        Expect(Doctor.PrinterDirect, f => f.Printers![0].Direct = true, "XP-80C");
        Expect(Doctor.PrinterError, f => f.Printers![0].Paused = true, "XP-80C", "paused");
        Expect(Doctor.NoPrinter, f => f.Printers = new());
        Expect(Doctor.NoPrinter, f => f.Printers = new() { Pdf(), new PrinterFact { Name = "AnyDesk Printer", Driver = "AnyDesk v4 Printer Driver", Port = "AD_Port" } }, "PDF", "virtual");
        Expect(Doctor.PrinterShared, f => f.Printers = new() { Pdf(), new PrinterFact { Name = @"\\KASHIER2\XP-80C", OtherPc = "KASHIER2", Default = true } }, "KASHIER2");
        Expect(Doctor.PrinterShared, f => { f.NoPaper = true; f.Printers = new() { Till(p => p.Default = false), new PrinterFact { Name = @"\\KASHIER2\XP-80C", OtherPc = "KASHIER2", Default = true } }; }, "KASHIER2");
        Expect(Doctor.PrinterError, f => { f.Printers![0].PaperOut = true; f.Printers[0].Offline = true; f.Printers[0].Waiting = 3; }, cause: "paper out");
        Expect(Doctor.PrinterOffline, f => { f.Printers![0].Offline = true; f.Printers[0].Waiting = 3; f.Printers[0].OldestMinutes = 9; });
        Expect(Doctor.PrinterError, f => f.Printers![0].Error = true, cause: "error state");
        Expect(Doctor.QueueStuck, f => { f.Printers![0].Waiting = 3; f.Printers[0].OldestMinutes = 9; });
        Assert.Equal(null, First(f => { f.Printers![0].Waiting = 1; f.Printers[0].OldestMinutes = 0.1; }), "a job that is printing now");
        Expect(Doctor.QrNotPrinted, f => f.SlipFailed = true);
    }

    /// <summary>What the shop set on purpose stays: only the receipt printer is started again, once, and nothing changes before Desk listens.</summary>
    public static void TestWhatTheShopSetStays()
    {
        Assert.Equal(null, First(f => { f.Listening = false; f.Printers![0].Direct = true; }), "printing directly is nobody's problem before we listen");
        Assert.Equal(null, First(f => f.Printers!.Add(Till(p => { p.Name = "HP"; p.Default = false; p.Paused = true; }))), "another printer is paused: the shop's own business");
        Assert.Equal(null, First(f => { f.Printers![0].Used = true; f.Printers.Add(Till(p => { p.Name = "HP"; p.Default = true; p.Waiting = 2; p.Paused = true; })); }), "receipts come through another one");
        Assert.True(First(f => f.Printers![0].Paused = true)!.WhenFixed != null, "the receipt printer is started again");
        var twice = First(f => { f.Printers![0].Paused = true; f.Printers[0].Resumed = true; })!;
        Assert.True(twice.WhenFixed == null && twice.Id == Doctor.PrinterError && twice.Next.Length > 0, "paused again after that: said, not undone");
        Assert.Equal("XP-80C", string.Join(",", Doctor.Ours(new[] { Till(p => p.Used = true), Till(p => { p.Name = "HP"; p.Waiting = 1; }), Pdf() }).Select(p => p.Name)), "the printers that are ours");
    }

    public static void TestWhichSetupIsOpen()
    {
        var c = new DeskConfig { Listen = true, DeviceToken = "t", SetupStage = SetupSteps.Listening, PairedCode = "K7Q2M9XP2T" };
        Assert.True(SetupSteps.Unfinished(c), "a restart before the two receipts: the window comes back");
        c.SetupStage = SetupSteps.QrPrinted;
        Assert.True(!SetupSteps.Unfinished(c), "done");
        c.SetupStage = SetupSteps.FirstSale; c.QrEnabled = false;
        Assert.True(!SetupSteps.Unfinished(c), "the owner switched the QR off: no slip to wait for");
        Assert.True(!SetupSteps.Unfinished(new DeskConfig { DeviceToken = "t", Active = true }), "a 2.x shop has no setup");
        Assert.True(!SetupSteps.OtherShop(c, null) && !SetupSteps.OtherShop(c, "k7q2m-9xp2t"), "the same file again asks nothing");
        Assert.True(SetupSteps.OtherShop(c, "B7Q2M9XP2T"), "another code asks");
        Assert.True(SetupSteps.OtherShop(new DeskConfig { DeviceToken = "t" }, "B7Q2M9XP2T"), "a 2.x shop too");
        Assert.True(!SetupSteps.OtherShop(new DeskConfig(), "B7Q2M9XP2T"), "not paired: nothing to ask");
    }

    public static void TestOldDesk()
    {
        // Its raw queue knows the printer's own port: repaired. Without it nobody does: explained.
        Expect(Doctor.TwoDesks, f => { f.Printers![0].Port = "DAYMAN_9100"; f.Printers.Add(new PrinterFact { Name = "Dayman Raw (XP-80C) - لا تختر هذه الطابعة", Port = "USB001" }); }, cause: "2 old queues");
        Expect(Doctor.TwoDesks, f => f.Printers!.Add(new PrinterFact { Name = "Dayman Raw (XP-80C)", Port = "USB001" }), cause: "1 old queues");
        Expect(Doctor.TwoDesks, f => f.Printers![0].Port = "DAYMAN_9100", "XP-80C", "original unknown");
        Assert.Equal(null, First(f => { f.Listening = false; f.Printers![0].Port = "DAYMAN_9100"; }), "a shop on ports works like this");
    }

    public static void TestPosPrintsPastWindows()
    {
        Expect(Doctor.PosBypasses, f => { f.NoPaper = true; f.NetworkPrinting.Add("FoodPos"); }, "XP-80C", "network printing by");
        Expect(Doctor.PosBypasses, f => { f.NoPaper = true; f.NetworkPrinting.Add("FoodPos"); f.Printers = new(); }, "FoodPos"); // no printer in Windows is the symptom
        Expect(Doctor.PosBypasses, f => { f.NoPaper = true; f.Opos.Add("POSPrinter"); f.Serial.Add("COM3|RetailPos"); }, "RetailPos", "opos");
        Expect(Doctor.PosBypasses, f => { f.NoPaper = true; f.Serial.Add("COM3|OldPos"); }, "COM3", "serial");
        Expect(Doctor.NoPaper, f => f.NoPaper = true, "XP-80C");
        Assert.Equal(0, Doctor.Ids(Doctor.Examine(Healthy(f => f.NoPaper = true))).Count, "waiting for a receipt is no fault of the PC: the server hears only the stage");
        Assert.Equal(null, First(f => { f.Opos.Add("POSPrinter"); f.Serial.Add("COM3|Scale"); f.NetworkPrinting.Add("x"); }), "receipts come: a scale on COM3 is no problem");
    }

    public static void TestReadingAndRestart()
    {
        Expect(Doctor.OcrBroken, f => { f.PrintsPictures = true; f.OcrFailure = "dll"; });
        Assert.Equal(null, First(f => f.OcrFailure = "dll"), "a shop that prints text needs no OCR");
        Expect(Doctor.Unreadable, f => f.Unread = 3);
        Assert.Equal(null, First(f => f.Unread = 2), "two may be an accident");
        Expect(Doctor.Unreadable, f => f.NotSales = 3, cause: "none a sale");
        Expect(Doctor.TasksMissing, f => f.BadTasks.Add("Tray"));
        Expect(Doctor.NoAdmin, f => { f.OtherAccount = "cashier"; f.BadTasks.Add("Tray"); }, "cashier", "not an administrator");
        Assert.True(!Doctor.Examine(Healthy(f => f.OtherAccount = "cashier")).Any(x => x.Detail.Contains("cashier")), "the account's name stays on the till");
        Expect(Doctor.ResetOnRestart, f => f.Freezers.Add("Deep Freeze"), "Deep Freeze");
        Assert.Equal(null, First(f => { f.Freezers.Add("Deep Freeze"); f.SurvivedRestart = true; }), "our files are kept");
    }

    /// <summary>The first real cause, not its symptoms.</summary>
    public static void TestOrderOfCauses()
    {
        var all = Doctor.Examine(Healthy(f =>
        {
            f.ExeFound = false; Offline(f); f.PcNow = new DateTimeOffset(2010, 1, 1, 0, 0, 0, TimeSpan.Zero); f.Tls = "time";
            f.Spooler = "stopped"; f.Printers = new(); f.NoPaper = true; f.BadTasks.Add("Tray");
        }));
        Assert.Equal("antivirus,clock_wrong,spooler_off,tasks_missing", string.Join(",", Doctor.Ids(all)), "one cause per area, in order");
        Assert.Equal(Doctor.WindowsOld, First(f => { f.Windows = new Version(6, 0); Offline(f); f.Printers = new(); })?.Id, "windows first");
        // A stopped queue hides the printers, never the other way round.
        Assert.True(!Doctor.Ids(Doctor.Examine(Healthy(f => { f.Spooler = "stopped"; f.Printers = new(); f.NoPaper = true; }))).Contains(Doctor.NoPrinter), "no symptom");
    }

    sealed class FakePc : IDoctorPc
    {
        public PcFacts Facts = Healthy();
        public readonly List<string> Fixes = new();
        public HashSet<string> Refuses = new();
        public PcFacts Collect() => Facts;
        public bool Fix(string id, PcFacts facts)
        {
            Fixes.Add(id);
            if (Refuses.Contains(id)) return false;
            switch (id)
            {
                case Doctor.SpoolerOff: facts.Spooler = "running"; facts.Printers = new() { Till(p => p.Paused = true) }; break;
                case Doctor.PrinterError: facts.Printers![0].Paused = false; break;
                case Doctor.TasksMissing: facts.BadTasks.Clear(); break;
                case Doctor.ClockWrong: facts.PcNow = Now; facts.ServerNow = Now; facts.ServerOk = true; break;
            }
            return true;
        }
    }

    public static void TestRepairs()
    {
        // The paused printer shows only once the spooler runs: a second round repairs it too.
        var pc = new FakePc { Facts = Healthy(f => { f.Spooler = "disabled"; f.Printers = new(); f.BadTasks.Add("Watchdog"); f.ServerNow = Now.AddDays(-40); }) };
        var found = Doctor.Run(pc);
        Assert.Equal(null, Doctor.First(found), "all repaired");
        var done = found.Where(x => x.State == FindingState.Fixed).ToList();
        Assert.Equal("clock_wrong,printer_error,spooler_off,tasks_missing", string.Join(",", done.Select(x => x.Id).OrderBy(x => x, StringComparer.Ordinal)), "what it repaired");
        Assert.True(done.All(x => x.Title.Length > 0 && x.Next.Length == 0), "says what was done, asks nothing");

        // A repair that does not help is tried once, then explained.
        var stubborn = new FakePc { Facts = Healthy(f => f.Spooler = "stopped"), Refuses = { Doctor.SpoolerOff } };
        found = Doctor.Run(stubborn);
        Assert.Equal(Doctor.SpoolerOff, Doctor.First(found)?.Id, "explained");
        Assert.Equal(1, stubborn.Fixes.Count, "tried once");
        // Only looking: nothing is touched.
        var look = new FakePc { Facts = Healthy(f => f.Spooler = "stopped") };
        Doctor.Run(look, repair: false);
        Assert.Equal(0, look.Fixes.Count, "look only");
    }

    public static void TestReportHasNoPersonalData()
    {
        var found = Doctor.Examine(Healthy(f => { f.NoPaper = true; f.NetworkPrinting.Add("FoodPos"); }));
        var text = Doctor.Report(found, "3.0.0", "Windows 10.0.19045 x64", "محل تجريبي", SetupSteps.Listening, Now);
        Assert.True(Doctor.Report(found, "3.0.0", "w", null, null, Now, "task_logon").Contains("install refused: task_logon"), "what the install stopped at");
        Assert.True(!text.Contains("install"), "and nothing of it when it went well");
        Assert.True(text.Contains("pos_bypasses_windows: network printing by: FoodPos") && text.Contains("3.0.0") && text.Contains("listening") && text.Contains("ok: windows"), text);
        Assert.True(text.Length < 1500, "short");
    }

    public static void TestQuietDay()
    {
        var up = Now.AddHours(-6);
        Assert.True(Doctor.QuietTooLong(Now.AddHours(-30), Now, up), "yesterday had papers, six hours open today, none");
        Assert.True(!Doctor.QuietTooLong(Now.AddHours(-20), Now, up), "last evening is not long ago");
        Assert.True(!Doctor.QuietTooLong(Now.AddHours(-30), Now, Now.AddHours(-1)), "just opened");
        Assert.True(!Doctor.QuietTooLong(null, Now, up), "never had papers");
    }

    // ---------- the setup's three lines ----------

    /// <summary>A slip comes out only when the reader is sure.</summary>
    static ReceiptRecord Sale(string? invoice, decimal? total, bool qr = false, bool? sure = null, int second = 0) => new()
    { At = DateTimeOffset.UnixEpoch.AddSeconds(second),
        InvoiceNo = invoice, Total = total, QrPrinted = qr,
        Result = new ReadResult { Kind = PaperKind.Sale, Total = total, InvoiceNo = invoice, TotalCertain = sure ?? qr, InvoiceCertain = sure ?? qr },
    };

    public static void TestSetupSteps()
    {
        var s = new SetupSteps();
        Assert.Equal(SetupSteps.FirstPaper, s.Paper(new ReceiptRecord { NonReceipt = true }), "a kitchen ticket is a paper");
        Assert.Equal(SetupSteps.FirstPaper, s.Paper(Sale("7", null)), "unread");
        var bills = new SetupSteps();
        ReceiptRecord Bill() => new() { NonReceipt = true, Total = 5m, Page = ReceiptPage.FromLines(new[] { "PRO FORMA", "TOTAL 5.000" }), Result = new ReadResult { Kind = PaperKind.PreBill, Total = 5m } };
        bills.Paper(Bill()); bills.Paper(Bill());
        Assert.True(bills.NotSales == 2 && bills.Unread == null && bills.ToCorrect == null, "a pre-bill is no receipt nobody can read: its lines are never offered");
        bills.Paper(Sale("8", 5m, qr: true));
        Assert.Equal(0, bills.NotSales, "a sale came");
        var lost = new SetupSteps();
        var blank = new ReceiptRecord { Page = ReceiptPage.FromLines(new[] { "BARBER", "Haircut", "Thank you" }), Result = new ReadResult { Kind = PaperKind.Other }, NonReceipt = true };
        lost.Paper(blank);
        Assert.True(lost.Unread == blank && lost.ToCorrect == blank && lost.NotSales == 0, "no total and no word of what it is: the owner shows the lines");
        lost.Paper(new ReceiptRecord { Page = ReceiptPage.FromLines(new[] { " " }), Result = new ReadResult(), NonReceipt = true });
        Assert.True(lost.Unread == null, "a sheet with nothing on it is no receipt to show");
        Assert.Equal(SetupSteps.FirstSale, s.Paper(Sale("101", 5m)), "first sale");
        s.Paper(Sale("101", 5m, second: 3));
        Assert.True(!s.Repeated && s.Sales.Count == 1, "the till's own second copy: nobody printed the wrong thing");
        s.Paper(Sale("101", 5m, second: 60));
        Assert.True(s.Repeated && s.Sales.Count == 1, "the same receipt again is not the second");
        s.Paper(Sale("101", 3.5m));
        Assert.True(s.SalesDone && !s.Repeated, "the same number on another total is a number read wrong: both are shown");
        Assert.True(s.AskNumbers && !s.AskQr && !s.OneMore, "read, but not sure (no slip): are the numbers right?");
        s.Accept();
        Assert.True(s.OneMore && !s.AskNumbers, "accepted, and still no slip: the next receipt brings it");
        var plain = new SetupSteps();
        plain.Paper(Sale("1", 1m, sure: true)); plain.Paper(Sale("2", 2m, sure: true));
        Assert.True(plain.OneMore && !plain.AskNumbers, "sure of both, and yet no slip (a newer paper was on the printer): nothing to ask, one more");
        s.Paper(Sale("103", 4m, qr: true));
        Assert.True(s.AskQr && s.Sales.Count == 2 && s.Sales[1].InvoiceNo == "103", "asks once the slip was sent");
        s.Answer(false);
        Assert.True(!s.AskQr && !s.SlipFailed && !s.OneMore && !s.AskNumbers, "the other way is tried");
        s.SlipPrinted();
        Assert.True(s.AskQr, "asks again");
        s.Answer(false);
        s.Paper(Sale("104", 4m, qr: true));
        Assert.True(s.SlipFailed && !s.AskQr && !s.Finished, "twice no: the doctor, never a third question");
        var t = new SetupSteps();
        t.Paper(Sale("1", 1m, qr: true)); t.Paper(Sale("2", 2m, qr: true));
        Assert.True(t.AskQr, "ask");
        t.Answer(true);
        Assert.True(t.Finished && !t.AskQr, "done");
        // The owner closed the window and works: slips he never answered for prove nothing.
        var quiet = new SetupSteps();
        for (int i = 1; i <= 50; i++) quiet.Paper(Sale("" + i, i, qr: true));
        Assert.True(quiet.AskQr && !quiet.Finished, "silence is no yes");
        quiet.Answer(false);
        quiet.Answer(false);
        Assert.True(quiet.SlipFailed && !quiet.AskQr, "both ways refused");
        quiet.CheckAgain();
        Assert.True(quiet.AskQr && !quiet.SlipFailed && quiet.Sales.Count == 2, "the check begins again where it was");
    }

    public static async Task TestStageAndDoctorOnTheHeartbeat()
    {
        var dir = Tmp.Dir();
        var cfg = new ConfigStore(Path.Combine(dir, "config.json"));
        cfg.Update(c => c.DeviceToken = "t");
        var h = new FakeHandler { Respond = (_, _) => FakeHandler.Json(200, "{\"serverTime\":\"\",\"qrEnabled\":true,\"codeValidityDays\":2}") };
        var agent = new DeskAgent(cfg, new DeskApiClient(new HttpClient(h), "https://example.test/api/desk"),
            new OfflineQueue(Path.Combine(dir, "q.json")), new RollingLog(dir), (_, _) => true, "3.0.0");
        await agent.HeartbeatAsync();
        Assert.True(!h.Calls[0].body.Contains("setupStage") && !h.Calls[0].body.Contains("doctor"), "a 2.x shop sends neither: " + h.Calls[0].body);
        Assert.True(SetupSteps.Advance(cfg, SetupSteps.FirstSale), "forward");
        Assert.True(!SetupSteps.Advance(cfg, SetupSteps.Listening), "never back");
        cfg.Update(c => c.Doctor = new List<string> { Doctor.PrinterOffline });
        h.Calls.Clear();
        await agent.HeartbeatAsync();
        Assert.True(h.Calls[0].body.Contains("\"setupStage\":\"first_sale\"") && h.Calls[0].body.Contains("\"doctor\":[\"printer_offline\"]"), h.Calls[0].body);
        cfg.Update(c => c.Doctor = new List<string>());
        h.Calls.Clear();
        await agent.HeartbeatAsync();
        Assert.True(h.Calls[0].body.Contains("\"doctor\":[]"), "well again clears it");
    }

    /// <summary>The ids of the contract (docs/desk-api.md v1.6): one the server has no text for tells the owner nothing.</summary>
    public static void TestIdsAreTheContracts()
    {
        var known = ("windows_old windows_s_mode no_admin disk_full antivirus no_internet dns captive_portal proxy tls server_down clock_wrong no_printer " +
            "printer_offline printer_error printer_shared printer_direct spooler_off queue_stuck pos_bypasses_windows reset_on_restart ocr_broken two_desks " +
            "qr_not_printed unreadable_receipts").Split(' ');
        var ours = typeof(Doctor).GetFields().Where(f => f.IsLiteral && f.FieldType == typeof(string)).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Equal("net_missing,no_paper,tasks_missing", string.Join(",", ours.Except(known).OrderBy(x => x, StringComparer.Ordinal)), "only these are not in the contract");
        Assert.Equal("", string.Join(",", known.Except(ours)), "every id of the contract is used");
        Assert.Equal(known.Length + 3, ours.Count, "no id twice");
    }

    public static void TestInstallCodeLength()
    {
        Assert.Equal(null, DeskAgent.PairCodeProblem("abcdef"), "6");
        Assert.Equal(null, DeskAgent.PairCodeProblem("ABCDEFGHJK"), "10");
        Assert.Equal(null, DeskAgent.PairCodeProblem(" ab2cd-ef3gh "), "as the dashboard shows it");
        Assert.Equal("AB2CDEF3GH", DeskAgent.CleanPairCode(" ab2cd-ef3 gh "), "sent clean");
        Assert.True(DeskAgent.PairCodeProblem("ABCDEFG") != null && DeskAgent.PairCodeProblem("ABCDE0") != null, "7, or a letter the server never uses");
    }
}
