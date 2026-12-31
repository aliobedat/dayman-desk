using System.Net;
using System.Text;
using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3 finds out by itself what is different on this PC (docs/ADAPT.md).</summary>
public static class AdaptTests
{
    // ---------- the self-check ----------

    static int _no = 100;
    static Task<ReceiptRecord> Sell(PaperTests.Rig rig) { rig.Now += TimeSpan.FromMinutes(1); return rig.Paper("SALE x", "INVOICE " + ++_no, "TOTAL " + (_no % 90 + 1) + ".250"); }
    static List<string> Said(PaperTests.Rig rig) => rig.Bodies("/report").Select(b => b.GetProperty("message").GetString()!).Where(m => m.StartsWith("self-check")).ToList();
    static async Task Until(Func<bool> done, string what) { for (int i = 0; i < 200 && !done(); i++) await Task.Delay(10); Assert.True(done(), what); }

    /// <summary>The slips stop coming: the first remedy does not help and is taken back, the second does and stays, and we hear one sentence.</summary>
    public static async Task TestTheShopHealsItself()
    {
        var rig = new PaperTests.Rig();
        var did = new List<string>();
        rig.Agent.Repairs = new()
        {
            new Remedy("nothing_to_do", null, _ => { did.Add("looked"); return Task.FromResult(false); }),
            new Remedy("another_cause", new[] { DeskAgent.Missed.Unreadable }, _ => { did.Add("WRONG"); return Task.FromResult(true); }),
            new Remedy("first", null, p => { did.Add("first " + p); return Task.FromResult(true); }, _ => did.Add("first back")),
            new Remedy("second", new[] { DeskAgent.Missed.Late }, _ => { did.Add("second"); rig.TooLate = false; return Task.FromResult(true); }, _ => did.Add("WRONG back")),
        };
        DeskConfig c() => rig.Cfg.Current;
        for (int i = 0; i < 110; i++) await Sell(rig);
        Assert.True(c().Care.UsualPapers == 50 && c().Care.UsualMissed == 0 && did.Count == 0, "all is as usual");
        rig.TooLate = true;
        for (int i = 0; i < 60 && did.Count < 5; i++) { await Sell(rig); await Task.Delay(c().Care.Cause != null && c().Care.Trial == null ? 100 : 0); }
        Assert.Equal("looked,first XP-80,first back,looked,second", string.Join(",", did));
        await Until(() => c().Care.Trial == "second", "it is being tried");
        for (int i = 0; i < SelfCare.TrialPapers; i++) await Sell(rig);
        await Until(() => Said(rig).Count == 1, "we hear of it");
        Assert.True(Said(rig)[0].Contains("(late)") && Said(rig)[0].EndsWith("second helped, now 0 of 15 without") && !Said(rig)[0].Contains("XP-80"), Said(rig)[0]);
        Assert.True(c().Care is { Cause: null, Trial: null, RestUntil: null }, "and it goes on watching");
    }

    /// <summary>No remedy helps: one report with the cause, then quiet for a week. An update begins again.</summary>
    public static void TestWhatCannotBeHealedIsToldOnce()
    {
        var care = new SelfCare();
        var now = DateTimeOffset.Parse("2026-12-31T12:00:00+03:00");
        SelfCare.Step Add(string why, int n = 1, string version = "3.0.0", int ms = 100)
        {
            var step = SelfCare.Step.None;
            for (int i = 0; i < n && step == SelfCare.Step.None; i++) step = care.Add(new Outcome { Why = why, Printer = i % 5 == 0 ? "B" : "A", Ms = ms }, version, now);
            return step;
        }
        // A new shop where nothing works needs no «usual».
        Assert.Equal(SelfCare.Step.None, Add("unsure_total", 19));
        Assert.Equal(SelfCare.Step.Fell, Add("unsure_total"));
        Assert.True(care.Cause == "unsure_total" && care.Printer == "A" && care.Told().Contains("100%") && care.Told().Contains("not known"), care.Told());
        Assert.Equal(SelfCare.Step.Fell, Add("unsure_total"), "closed before the remedy: it is asked for again");
        care.Begin("x");
        Assert.True(JsonSerializer.Deserialize<SelfCare>(JsonSerializer.Serialize(care))!.Trial == "x", "a restart goes on with the trial");
        Assert.Equal(SelfCare.Step.DidNot, Add("unsure_total", 8), "over as soon as it cannot get well");
        care.End(healed: false, now);
        Assert.Equal(SelfCare.Step.None, Add("unsure_total", 200), "quiet");
        Assert.Equal(0, care.UsualPapers, "a bad week is not what is usual");
        now += SelfCare.Rest;
        Assert.Equal(SelfCare.Step.Fell, Add("unsure_total", 1), "a week later once more");
        care.End(healed: false, now);
        Assert.Equal(SelfCare.Step.Fell, Add("unsure_total", 20, "3.0.1"), "an update is judged by itself");
    }

    /// <summary>A shop with one bad paper in ten is left alone; when it is one in three, it is not. A PC that became slow is seen too.</summary>
    public static void TestUsualAndWorse()
    {
        var random = new Random(3);
        var now = DateTimeOffset.UtcNow;
        int alarms = 0;
        var care = new SelfCare();
        SelfCare.Step One(double bad, int ms = 200, string version = "3.0.0") => care.Add(new Outcome { Why = random.NextDouble() < bad ? "unsure_number" : "", Printer = "A", Ms = ms }, version, now);
        for (int i = 0; i < 3000; i++) if (One(0.1) == SelfCare.Step.Fell) { alarms++; care.End(true, now); }
        Assert.True(alarms <= 2, alarms + " false alarms in 3000 receipts");
        int took = 0;
        while (One(0.35) != SelfCare.Step.Fell && took < 300) took++;
        Assert.True(took < 60, "seen after " + took);
        care.End(true, now);
        for (int i = 0; i < 61; i++) One(0);
        took = 0;
        while (One(0, 6000) != SelfCare.Step.Fell && took < 100) took++;
        Assert.True(care.Cause == SelfCare.Slow && took < 60, "slow: " + care.Cause + " after " + took);
        care.Begin("second_reader_off");
        for (int i = 1; i < SelfCare.TrialPapers; i++) Assert.Equal(SelfCare.Step.None, One(0));
        Assert.Equal(SelfCare.Step.Helped, One(0));
    }

    // ---------- the second reader ----------

    sealed class SlowOcr : IOcr
    {
        public int Asked;
        public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image) { Asked++; return Task.FromResult<IReadOnlyList<OcrLine>?>(new[] { new OcrLine("abc", 0, 20, Array.Empty<(int, int)>()) }); }
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult<IReadOnlyList<OcrLine>?>(null);
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult<string?>(null);
        public string? LanguageTag => null;
        public string? Failure => null;
    }

    public static async Task TestAReaderThatNeverHelpsIsAskedRarely()
    {
        var s = new SecondReader();
        for (int i = 0; i < 200; i++) { Assert.True(s.Ask(), "quick: it costs nothing"); s.Tell(false, 300); }
        for (int i = 0; i < 20; i++) s.Tell(false, 5000);
        Assert.Equal(3, Enumerable.Range(0, 30).Count(_ => s.Ask()));
        s.Tell(true, 5000);
        Assert.True(s.Ask() && !s.Resting, "it helped once: every paper again");

        if (PrintLetters.Shipped == null) return;
        var ocr = new SlowOcr();
        var rig = new PaperTests.Rig(ocr);
        for (int i = 0; i < 2; i++) await rig.Job("p", PaperTests.Raw(Receipts.Raster(400 + i)));
        Assert.Equal(2, ocr.Asked);
        Assert.Equal(2, rig.Cfg.Current.SecondReaders.Values.Sum(x => x.InVain));
        rig.Cfg.Update(c => { foreach (var x in c.SecondReaders.Values) (x.InVain, x.Ms) = (SecondReader.Useless, 4000); });
        for (int i = 0; i < 10; i++) await rig.Job("p", PaperTests.Raw(Receipts.Raster(410 + i)));
        Assert.Equal(3, ocr.Asked, "one of ten");
    }

    // ---------- the slip ----------

    public static void TestTheOtherWayAfterTwoRefusals()
    {
        var cfg = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        bool Way(bool usual, bool other = true) => cfg.Read(c => SlipWays.Choose(c, "Till", usual, other));
        Assert.True(Way(true) && !Way(false), "the usual way");
        SlipWays.Tell(cfg, "Till", raw: false, ok: false);
        Assert.True(!Way(false), "once is an accident");
        SlipWays.Tell(cfg, "Till", raw: false, ok: false);
        Assert.True(Way(false) && !Way(false, other: false), "twice: bytes, where the printer is known to speak them");
        Assert.True(Way(true), "and only this way is out");
        SlipWays.Tell(cfg, "Till", raw: true, ok: false);
        SlipWays.Tell(cfg, "Till", raw: true, ok: false);
        Assert.True(!Way(false) && Way(true), "both fail: as usual, it is the printer");
        Assert.True(SlipWays.Tell(cfg, "Till", raw: false, ok: true) && !SlipWays.Tell(cfg, "Till", raw: false, ok: true) && !cfg.Current.SlipFails.ContainsKey("Till|drawn"), "one that printed clears it");
    }

    public static void TestTheSlipStandsWhereThePaperIs()
    {
        const int dpi = 203;
        static int Mm(double mm) => (int)(dpi * mm / 25.4);
        var (x, w) = SlipWays.Area(576, dpi, null);
        Assert.True(x <= 1 && w >= 574, $"an 80 mm driver: {x} {w}");
        Assert.Equal((x, w), SlipWays.Area(576, dpi, (0.02, 0.97)), "whose receipts fill it");
        // A driver with an A4 page over a roll: the receipts stand at the left.
        (x, w) = SlipWays.Area(Mm(200), dpi, (0.01, 0.35));
        Assert.True(x < Mm(6) && x + w <= Mm(71), $"A4: {x} {w}");
        (x, w) = SlipWays.Area(Mm(200), dpi, null);
        Assert.True(x > Mm(60), "nothing known: the middle, as before");
        // 58 mm paper under an 80 mm driver.
        (x, w) = SlipWays.Area(576, dpi, (0, 0.66));
        Assert.True(x + w <= 384 && w >= Mm(40), $"58 mm: {x} {w}");
        (x, w) = SlipWays.Area(576, dpi, (0, 0.3));
        Assert.True(x == 0 && w >= Mm(39), "never narrower than a QR needs");
    }

    static int Size(byte[] slip) { for (int i = 0; i + 7 < slip.Length; i++) if (slip[i] == 0x1D && slip[i + 1] == 0x28 && slip[i + 2] == 0x6B && slip[i + 5] == 0x31 && slip[i + 6] == 0x43) return slip[i + 7]; return 0; }

    public static void TestAQrIsNeverWiderThanTheHead()
    {
        string Url(int length) => "https://daymanjo.com/c/shop/r/".PadRight(length, 'A');
        foreach (int length in new[] { 60, 150, 180, 213, 230, 251, 300, 420 })
            foreach (int head in new[] { 0, 320, 360, 384, 576 })
            {
                int size = Size(QrReceipt.Build(Url(length), null, null, head: head)), modules = QrCode.Encode(Encoding.ASCII.GetBytes(Url(length))).GetLength(0);
                Assert.True(size is >= 3 and <= 6 && size * modules <= (head is 0 or 576 ? 384 : head), $"{length} bytes on {head} dots: {size} x {modules}");
            }
        Assert.Equal(6, Size(QrReceipt.Build(Url(180), null, null)), "the usual slip is as it was");
    }

    public static async Task TestTheReceiptsSayWhereThePaperIs()
    {
        var rig = new PaperTests.Rig();
        async Task<Slip> Sale(double right)
        {
            Slip? slip = null;
            var lines = new[] { "SALE x", "INVOICE " + ++_no, "TOTAL 2.250", "one", "two" };
            var page = new ReceiptPage(lines.Select((l, i) => new TextRun(l, 20, 40 * i, right - 20, 20)), "emf", true, 1600);
            var rec = await rig.Agent.ProcessPaperAsync("XP-80", () => new SpoolContent { Kind = SpoolKind.Page, Page = page }, s => { slip = s; return true; });
            Assert.True(rec.QrPrinted, rec.Status);
            return slip!;
        }
        Assert.Equal((20.0 / 1600, 0.25), (await Sale(400)).Ink!.Value, "the first one says it already");
        await Sale(560);
        Assert.Equal((20.0 / 1600, 0.35), (await Sale(400)).Ink!.Value, "the widest of them");
    }

    // ---------- another driver, a proxy, a printer set offline ----------

    public static void TestAnotherDriverIsFoundOutAgain()
    {
        var c = new DeskConfig();
        void Known() { c.SlipWay["Till"] = true; c.SlipFails["Till|raw"] = 2; c.KeepsText["Till"] = false; c.Ink["Till"] = new[] { 0.0, 0.5 }; c.Memories["Till"] = new ReaderMemory(); }
        Known();
        c.Placed("Till", "USB001", "XP-80");
        c.Placed("Till", "USB002", "XP-80");
        Assert.True(c.SlipWay.Count == 1 && c.PrinterPlaces["Till"] == "USB002|XP-80", "another cable changes nothing");
        c.Placed("Till", "USB002", "POS-80 v2");
        Assert.True(c.SlipWay.Count + c.SlipFails.Count + c.KeepsText.Count + c.Ink.Count == 0 && c.Memories.Count == 1, "what was the old driver's is found out again, the receipts are known");
        Known();
        c.Listened.Add(new ListenedPrinter { Name = "Till", RawOnly = true });
        c.Placed("Till", "USB002", "XP-80");
        Assert.True(!c.KeepsText["Till"], "a change of ours that is not taken back yet stays known");
    }

    public static async Task TestTheProxyIsTakenWhenTheStraightWayIsShut()
    {
        bool shut = true, broken = false, late = false;
        HttpResponseMessage Direct() => shut ? late ? throw new OperationCanceledException() : FakeHandler.Offline() : FakeHandler.Json(200, "{}");
        var direct = new FakeHandler { Respond = (_, _) => Direct() };
        var proxy = new FakeHandler { Respond = (_, _) => broken ? FakeHandler.Offline() : FakeHandler.Json(200, "{}") };
        FakeHandler? windows = null;
        var said = new List<bool>();
        var way = new ProxyFallback(direct, () => windows);
        way.Changed += said.Add;
        var http = new HttpClient(way);
        async Task<bool> Ok() { try { return (await http.PostAsync("https://t/x", new StringContent("body"))).StatusCode == HttpStatusCode.OK; } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { return false; } }
        Assert.True(!await Ok() && direct.Calls.Count == 1, "no proxy in Windows: as before");
        windows = proxy;
        Assert.True(await Ok() && proxy.Calls.Single().body == "body", "through the proxy, the same call");
        Assert.True(await Ok() && direct.Calls.Count == 2 && proxy.Calls.Count == 2, "and it stays there");
        (broken, shut) = (true, false);
        Assert.True(await Ok() && await Ok() && proxy.Calls.Count == 3, "back when that one fails");
        Assert.Equal("True,False", string.Join(",", said));
        (broken, shut, late) = (false, true, true);
        Assert.True(!await Ok() && await Ok(), "no answer in time: the next call takes the other way");
    }

    public static void TestAPrinterSetOfflineIsPutBackOnce()
    {
        PcFacts Pc(Action<PrinterFact> change)
        {
            var p = new PrinterFact { Name = "XP-80", Driver = "XP-80", Port = "USB001", Default = true, Offline = true };
            change(p);
            return new PcFacts { PcNow = DateTimeOffset.UtcNow, Spooler = "running", Listening = true, Printers = new() { p } };
        }
        Finding Of(Action<PrinterFact> change) => Doctor.First(Doctor.Examine(Pc(change)))!;
        Assert.True(Of(p => p.SetOffline = true) is { Id: Doctor.PrinterOffline, WhenFixed: not null }, "Windows' own switch: put back");
        Assert.True(Of(p => (p.SetOffline, p.Resumed) = (true, true)).WhenFixed == null, "again: somebody means it");
        Assert.True(Of(_ => { }).WhenFixed == null, "really off: the owner is told");
    }
}
