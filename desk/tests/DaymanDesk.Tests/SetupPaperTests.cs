using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>
/// Desk 3: the receipts of the setup, with the real reader: the owner sees the numbers, accepts them or shows their rows, and from
/// then on this till's papers are read there.
/// </summary>
public static class SetupPaperTests
{
    /// <summary>No word for a total and nothing to add up: the reader guesses it, and is not sure.</summary>
    static string[] Tailor(int no, string total) => new[] { "محل خياطة النور", "شارع الجامعة", $"سند {no}", "تفصيل ثوب", total, "شكرا لكم" };
    /// <summary>And a number without a word: on a first paper it could be anything.</summary>
    static string[] Bare(int no, string total) => new[] { "محل خياطة النور", "كاشير 3", $"{no}", "تفصيل ثوب", "الثمن " + total, "شكرا لكم" };

    internal sealed class Rig
    {
        const string Base = "https://daymanjo.com/c/shop/s/";
        public readonly FakeHandler Http = new();
        public readonly List<string> Slips = new();
        public readonly ConfigStore Cfg;
        public readonly DeskAgent Agent;
        public readonly OfflineQueue Queue;
        public readonly SetupSteps Steps = new();
        public bool TooLate;

        /// <param name="confirmed">False: the setup of a new shop, the owner has said nothing of this printer yet.</param>
        public Rig(bool confirmed = true)
        {
            var dir = Tmp.Dir();
            Cfg = new ConfigStore(Path.Combine(dir, "config.json"));
            Cfg.Update(c =>
            {
                c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.ClaimBase = Base; c.Listen = true;
                if (confirmed) c.ReceiptPrinters.Add("XP-80");
                c.SignKeyProtected = DeskSigner.CreateKey().Item1; c.DeviceNumber = 3; c.KeyRegistered = true;
            });
            Agent = new DeskAgent(Cfg, new DeskApiClient(new HttpClient(Http), "https://t/api/desk"), Queue = new OfflineQueue(Path.Combine(dir, "q.json")),
                new RollingLog(Path.Combine(dir, "logs")), (_, _) => false, "3.0.0", () => DateTimeOffset.Parse("2026-12-25T18:00:00+03:00"));
            Http.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("/receipt")
                ? FakeHandler.Json(200, $"{{\"code\":\"SRVRC0DE11\",\"claimUrl\":\"{Base}SRVRC0DE11\",\"expiresAt\":\"x\",\"already\":false}}")
                : r.RequestUri.AbsolutePath.EndsWith("/codes") ? FakeHandler.Json(404, "{}") : new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
        }

        public Task<ReceiptRecord> Paper(params string[] lines) => PaperOn("XP-80", lines);

        public async Task<ReceiptRecord> PaperOn(string printer, params string[] lines)
        {
            var content = new SpoolContent { Kind = SpoolKind.Page, Page = ReceiptPage.FromLines(lines, "emf"), Why = "emf" };
            var paper = Agent.ProcessPaperAsync(printer, () => content, s => { if (TooLate) return false; Slips.Add(s.InvoiceNo ?? "made"); return true; });
            // The till opens its drawer right after: an unsure paper then waits no 3 s for a second half.
            var drawer = Agent.ProcessPaperAsync(printer, () => new SpoolContent { Kind = SpoolKind.Raw, Raw = new byte[] { 0x1B, 0x70, 0, 25, 250 } }, _ => false);
            var rec = await paper;
            Steps.Paper(rec);
            await drawer;
            return rec;
        }

        /// <summary>«number total» of each receipt the server got.</summary>
        public string Server()
        {
            lock (Http.Calls) return string.Join(", ", Http.Calls.Where(c => c.req.RequestUri!.AbsolutePath.EndsWith("/receipt"))
                .Select(c => JsonDocument.Parse(c.body).RootElement).Select(b => b.GetProperty("invoiceNo").GetString() + " " + b.GetProperty("amount").GetString()));
        }

        /// <summary>What the reader knows of the printer (it learns right after the record is out).</summary>
        public ReaderMemory Memory()
        {
            for (int i = 0; i < 100; i++, Thread.Sleep(20))
                if (Cfg.Read(c => c.Memories.TryGetValue("XP-80", out var m) ? m : null) is { Sales: > 0 } known) return known;
            return Cfg.Current.Memories["XP-80"];
        }

        public string Shown() => string.Join(", ", Steps.Sales.Select(s => $"{(s.Result!.InvoiceMade ? "made" : s.InvoiceNo)} {s.Total:0.000}{(s.Result.Certain ? "" : "?")}"));

        /// <summary>As the window does after a correction or a «نعم، صحيحة».</summary>
        public async Task Settle()
        {
            if (Steps.Sales.LastOrDefault() is { Registered: false } last) Steps.Settled(last, await Agent.SettleAsync(last));
        }
    }

    public static async Task TestOwnerAcceptsNumbersTheReaderWasNotSureOf()
    {
        var rig = new Rig();
        await rig.Paper(Tailor(4471, "35.000"));
        await rig.Paper(Tailor(4472, "20.000"));
        Assert.Equal("4471 35.000?, 4472 20.000?", rig.Shown(), "read, not sure");
        Assert.True(rig.Slips.Count == 0 && rig.Steps.AskNumbers, "no slip on a guess: the owner is asked");

        rig.Agent.ConfirmPapers(rig.Steps.Sales);
        rig.Steps.Accept();
        await rig.Settle();
        Assert.Equal("4472", string.Join(",", rig.Slips), "the slip of the newest receipt comes out at once");
        Assert.Equal("4472 20.000", rig.Server(), "and it is registered");
        Assert.True(rig.Steps.AskQr, "now the question about the slip");

        var next = await rig.Paper(Tailor(4473, "15.500"));
        Assert.True(next.QrPrinted && next.Total == 15.5m && next.InvoiceNo == "4473", "from now on by itself: " + next.Status);
    }

    public static async Task TestAcceptingNeverSaysThatThePapersHaveNoNumber()
    {
        var rig = new Rig();
        await rig.Paper(Bare(4471, "35.000"));
        await rig.Paper(Bare(4472, "20.000"));
        Assert.Equal("made 35.000?, made 20.000?", rig.Shown(), "a bare number may be anything on the first papers");
        rig.Agent.ConfirmPapers(rig.Steps.Sales);
        Assert.True(!rig.Memory().TaughtNoNumber, "nobody said that there is none");
        var next = await rig.Paper(Bare(4473, "15.500"));
        Assert.True(next.QrPrinted && next.InvoiceNo == "4473", $"found by its growth: {next.InvoiceNo} {next.Status}");

        // The same receipt again: the reader knows its number from before and names no row. That is no «none» either.
        var other = new Rig();
        await other.Paper(Tailor(4471, "35.000"));
        await other.Paper(Tailor(4471, "35.000"));
        Assert.Equal(-1, other.Steps.Sales.Single().Result!.InvoiceRow);
        other.Agent.ConfirmPapers(other.Steps.Sales);
        Assert.True(!other.Memory().TaughtNoNumber, "a reprint");
    }

    public static async Task TestOwnerShowsTheTwoRows()
    {
        var rig = new Rig();
        var first = await rig.Paper(Bare(4471, "35.000"));
        // What he would get, as he taps: nothing is learned yet.
        var seen = rig.Agent.Try(first, 2, 4);
        Assert.True(seen.Total == 35m && seen.InvoiceNo == "4471" && seen.Certain, $"{seen.Total} {seen.InvoiceNo} {seen.TotalWhy} {seen.InvoiceWhy}");
        Assert.True(rig.Agent.Try(first, 2, 3).Total == null, "no amount on that row");
        Assert.True(rig.Agent.Try(first, 0, 4).InvoiceNo == null, "no number on that row");
        Assert.True(!rig.Memory().Totals.Any(t => t.Taught), "tapping teaches nothing");

        Assert.Equal(null, rig.Agent.TeachPaper(first, 2, 4), "learned");
        rig.Steps.Corrected(first, rig.Agent.ReadAgain);
        Assert.Equal("4471 35.000", rig.Shown(), "the paper itself is read again, not remembered as it was");
        await rig.Settle();
        Assert.Equal("4471", string.Join(",", rig.Slips), "its slip comes out");
        await rig.Paper(Bare(4472, "20.000"));
        Assert.Equal("4471 35.000, 4472 20.000", rig.Shown(), "the second one by itself");
        Assert.Equal("4471 35.000, 4472 20.000", rig.Server(), "and the server has both");
    }

    public static async Task TestACorrectionReadsTheOtherPaperAgain()
    {
        var rig = new Rig();
        await rig.Paper(Bare(4471, "35.000"));
        var second = await rig.Paper(Bare(4472, "20.000"));
        Assert.Equal(null, rig.Agent.TeachPaper(second, 2, 4));
        rig.Steps.Corrected(second, rig.Agent.ReadAgain);
        Assert.Equal("4471 35.000, 4472 20.000", rig.Shown(), "both papers with what he showed on one");
        await rig.Settle();
        Assert.Equal("4472", string.Join(",", rig.Slips), "only the newest gets a slip: it lies under its own receipt");
    }

    public static async Task TestPapersWithoutANumber()
    {
        var rig = new Rig();
        string[] Paper(string total) => new[] { "محل خياطة النور", "تفصيل ثوب", total, "شكرا لكم" };
        var first = await rig.Paper(Paper("35.000"));
        Assert.Equal(null, rig.Agent.TeachPaper(first, -1, 2), "«لا يوجد رقم على الفاتورة»");
        Assert.True(rig.Memory().TaughtNoNumber, "his own words");
        var next = await rig.Paper(Paper("20.000"));
        Assert.True(next.QrPrinted && next.Result!.InvoiceMade, next.Status);
    }

    public static async Task TestARowWithoutItsNumberIsRefused()
    {
        var rig = new Rig();
        var first = await rig.Paper(Bare(4471, "35.000"));
        Assert.True(rig.Agent.TeachPaper(first, 2, 3) != null, "no amount there");
        Assert.True(rig.Agent.TeachPaper(first, 5, 4) != null, "no number there");
        Assert.True(!rig.Memory().Totals.Any(t => t.Taught), "nothing learned");
    }

    /// <summary>Sure, and wrong (here: somebody showed a wrong row before): we hear of it, the slip that is out is called worthless.</summary>
    public static async Task TestACertainReceiptIsCorrected()
    {
        var rig = new Rig();
        string[] Two(int no, string deposit, string price) => new[] { "محل خياطة النور", $"سند {no}", "عربون", deposit, "تفصيل ثوب", price, "شكرا لكم" };
        var first = await rig.Paper(Two(4471, "5.000", "35.000"));
        Assert.Equal(null, rig.Agent.TeachPaper(first, 1, 3));
        // The reader itself now doubts such a paper, so one that is sure and wrong is put in its place.
        var real = rig.Agent.ReadPage;
        rig.Agent.ReadPage = (page, memory, now) =>
        {
            var r = real(page, memory, now);
            return new ReadResult { Kind = PaperKind.Sale, Total = 7m, TotalCertain = true, TotalRow = 3, InvoiceNo = r.InvoiceNo, InvoiceCertain = true, InvoiceRow = 1 };
        };
        var wrong = await rig.Paper(Two(4472, "7.000", "20.000"));
        rig.Agent.ReadPage = real;
        Assert.True(wrong.QrPrinted && wrong.Total == 7m, $"the deposit taken for the total: {wrong.Total} {wrong.Status}");

        Assert.Equal(null, rig.Agent.TeachPaper(wrong, 1, 5));
        rig.Steps.Corrected(wrong, rig.Agent.ReadAgain);
        Assert.Equal("4471 35.000, 4472 20.000", rig.Shown());
        Assert.True(rig.Steps.BadSlip && rig.Steps.OneMore && !rig.Steps.AskQr, "that slip is worthless: throw it away and print another receipt");
        lock (rig.Http.Calls)
            Assert.True(rig.Http.Calls.Any(c => c.req.RequestUri!.AbsolutePath.EndsWith("/report") && c.body.Contains("\"level\":\"error\"") && c.body.Contains("corrected a certain receipt")), "we are told");
        var next = await rig.Paper(Two(4473, "5.000", "15.500"));
        Assert.True(next.Total == 15.5m && next.QrPrinted && !rig.Steps.BadSlip && rig.Steps.AskQr, $"{next.Total} {next.Status}");
    }

    public static async Task TestANewerPaperKeepsTheSlipAway()
    {
        var rig = new Rig();
        await rig.Paper(Tailor(4471, "35.000"));
        await rig.Paper(Tailor(4472, "20.000"));
        rig.TooLate = true;
        rig.Agent.ConfirmPapers(rig.Steps.Sales);
        rig.Steps.Accept();
        await rig.Settle();
        Assert.True(rig.Slips.Count == 0 && rig.Steps.OneMore, "never under another receipt: the next one brings a slip");
        rig.TooLate = false;
        await rig.Paper(Tailor(4473, "15.500"));
        Assert.True(rig.Steps.AskQr, "and is asked about");
    }

    /// <summary>The pages of the setup's papers never reach the disk.</summary>
    public static async Task TestPagesStayInMemory()
    {
        var rig = new Rig();
        await rig.Paper(Tailor(4471, "35.000"));
        rig.Cfg.Update(_ => { });
        var disk = string.Join("\n", Directory.GetFiles(Path.GetDirectoryName(rig.Cfg.Path)!, "*", SearchOption.AllDirectories).Select(f => { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); return new StreamReader(s).ReadToEnd(); }));
        Assert.True(!disk.Contains("35.000") && !disk.Contains("شارع الجامعة") && !disk.Contains("شارع"), "neither its amounts nor its rows");
    }

    /// <summary>The PC goes to another shop while receipts of the first one still wait to be sent: they never reach the second.</summary>
    public static async Task TestAnotherShopGetsNothingOfTheFirst()
    {
        var rig = new Rig();
        rig.Cfg.Update(c => { c.ShopName = "الأول"; c.PairedCode = "K7Q2M9XP2T"; c.SetupStage = SetupSteps.QrPrinted; });
        var normal = rig.Http.Respond;
        rig.Http.Respond = (_, _) => FakeHandler.Offline();
        for (int no = 1; no <= 3; no++) await rig.Paper("STORE", "Invoice No: " + (700 + no), "Tea 2.000", "Coffee 3.000", "TOTAL 5.000");
        Assert.True(rig.Queue.Count > 0, "receipts wait for the network");
        Assert.True(rig.Memory().Sales > 0, "and the reader learned the shop's paper");
        rig.Cfg.Update(c => { c.SalePrinters.Add("XP-80"); c.TodayReceipts = 3; });

        int waiting = rig.Agent.WaitingReceipts;
        Assert.Equal(3, waiting);
        Assert.Equal(3, await rig.Agent.SendWaitingAsync(TimeSpan.Zero), "no internet: they are not sent");
        Assert.True(!rig.Agent.ForgetShop("B7Q2M9XP2T") && rig.Cfg.Current.Paired && rig.Cfg.Current.ShopName == "الأول" && rig.Agent.WaitingReceipts == 3, "and the shop is not left in silence");

        // The internet is back: they go to the first shop, with its token, before anything is forgotten.
        var first = new List<string>();
        rig.Http.Respond = (r, b) =>
        {
            if (r.RequestUri!.AbsolutePath.EndsWith("/receipt")) lock (first) first.Add(r.Headers.Authorization?.Parameter + " " + JsonDocument.Parse(b).RootElement.GetProperty("invoiceNo").GetString());
            return normal(r, b);
        };
        Assert.Equal(0, await rig.Agent.SendWaitingAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("tok 701, tok 702, tok 703", string.Join(", ", first), "all of them, as the first shop's");
        Assert.True(rig.Agent.ForgetShop("B7Q2M9XP2T"), "now it may go");
        var c = rig.Cfg.Current;
        Assert.True(!c.Paired && rig.Queue.Count == 0 && c.Memories.Count == 0 && c.SalePrinters.Count == 0 && c.ShopName == null && c.SetupStage == null && c.TodayReceipts == 0, "nothing of the first shop is left");
        Assert.Equal("B7Q2M9XP2T", c.SetupCode, "a restart now goes on with the new shop's code");
        rig.Queue.Enqueue("receipt", new { late = true }); // one that was on its way when the shop was forgotten
        var tokens = new List<string>();
        rig.Http.Respond = (r, b) =>
        {
            if (r.Headers.Authorization?.Parameter is { } t) lock (tokens) tokens.Add(r.RequestUri!.AbsolutePath + " " + t);
            return r.RequestUri!.AbsolutePath.EndsWith("/pair") ? FakeHandler.Json(200, """{"token":"tok2","shopName":"الثاني","codeValidityDays":2,"qrEnabled":true,"deviceNumber":4}""") : normal(r, b);
        };
        int before = rig.Http.Calls.Count;
        Assert.True((await rig.Agent.PairAsync("b7q2m-9xp2t", "PC")).Ok, "paired with the second");
        Assert.True(c.PairedCode == "B7Q2M9XP2T" && rig.Queue.Count == 0, "its code is remembered, the late receipt is gone");
        await rig.Agent.FlushQueueAsync();
        Assert.True(!rig.Agent.IsReceiptPrinter("XP-80"), "the second shop says for itself which printer is its");
        rig.Agent.ConfirmPrinter("XP-80");
        await rig.Paper("OTHER", "Invoice No: 41", "Tea 2.000", "Coffee 2.000", "TOTAL 4.000");
        lock (rig.Http.Calls)
            Assert.True(rig.Http.Calls.Skip(before).Where(x => x.req.RequestUri!.AbsolutePath.EndsWith("/receipt")).All(x => x.body.Contains("\"41\"")), "only the second shop's receipt");
        lock (tokens) Assert.True(tokens.Count > 0 && tokens.All(t => t.EndsWith(" tok2")), "with its own token: " + string.Join(", ", tokens));
    }

    /// <summary>A receipt printed in the last second before he leaves: it is finished and sent first.</summary>
    public static async Task TestThePaperInHandIsSentBeforeTheShopIsLeft()
    {
        var rig = new Rig();
        rig.Cfg.Update(c => c.ShopName = "الأول");
        var normal = rig.Http.Respond;
        rig.Http.Respond = (r, b) => { if (r.RequestUri!.AbsolutePath.EndsWith("/receipt")) Thread.Sleep(700); return normal(r, b); };
        var paper = rig.Paper("STORE", "Invoice No: 701", "Tea 2.000", "Coffee 3.000", "TOTAL 5.000");
        Assert.Equal(0, await rig.Agent.SendWaitingAsync(TimeSpan.FromSeconds(10)));
        Assert.True(paper.IsCompleted || (await paper).Registered, "finished");
        Assert.Equal("701 5.000", rig.Server());
    }

    /// <summary>He was told, and goes without them: they are dropped, never the next shop's.</summary>
    public static async Task TestTheOwnerMayGoWithoutThem()
    {
        var rig = new Rig();
        rig.Cfg.Update(c => c.ShopName = "الأول");
        rig.Http.Respond = (_, _) => FakeHandler.Offline();
        await rig.Paper("STORE", "Invoice No: 701", "Tea 2.000", "Coffee 3.000", "TOTAL 5.000");
        Assert.Equal(1, await rig.Agent.SendWaitingAsync(TimeSpan.Zero));
        Assert.True(rig.Agent.ForgetShop("B7Q2M9XP2T", drop: true) && rig.Queue.Count == 0 && !rig.Cfg.Current.Paired, "gone, as he chose");
    }

    /// <summary>The device was revoked with receipts waiting. Paired again: with the same shop they are sent, with another one never.</summary>
    public static async Task TestARevokedDevicesReceiptsStayItsShops()
    {
        foreach (var next in new[] { "الأول", "الثاني" })
        {
            var rig = new Rig();
            rig.Cfg.Update(c => c.ShopName = "الأول");
            var normal = rig.Http.Respond;
            rig.Http.Respond = (_, _) => FakeHandler.Offline();
            await rig.Paper("STORE", "Invoice No: 701", "Tea 2.000", "Coffee 3.000", "TOTAL 5.000");
            rig.Agent.ForgetPairing();
            int before = rig.Http.Calls.Count;
            rig.Http.Respond = (r, b) => r.RequestUri!.AbsolutePath.EndsWith("/pair") ? FakeHandler.Json(200, $$"""{"token":"tok2","shopName":"{{next}}","codeValidityDays":2,"qrEnabled":true,"deviceNumber":4}""") : normal(r, b);
            Assert.True((await rig.Agent.PairAsync("B7Q2M9XP2T", "PC")).Ok, "paired");
            await rig.Agent.FlushQueueAsync();
            int sent; lock (rig.Http.Calls) sent = rig.Http.Calls.Skip(before).Count(x => x.req.RequestUri!.AbsolutePath.EndsWith("/receipt"));
            Assert.Equal(next == "الأول" ? 1 : 0, sent, next);
            Assert.Equal(0, rig.Agent.WaitingReceipts);
        }
    }

    public static void TestConfigOfARunningProgramIsNeverWritten()
    {
        var path = Path.Combine(Tmp.Dir(), "config.json");
        new ConfigStore(path).Update(c => c.NextSeq = 50);
        var beside = new ConfigStore(path, migrateNow: false) { MemoryOnly = true };
        new ConfigStore(path).Update(c => c.NextSeq = 60);
        beside.Update(c => c.ClockLimits = new() { ["MaxPosPhaseCorrection"] = 54000 });
        Assert.True(beside.Current.ClockLimits != null && new ConfigStore(path).Current.NextSeq == 60, "a doctor beside the program changes nothing of its file");
    }
}
