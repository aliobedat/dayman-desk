using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3: papers of the Windows print queue, from what the job holds to the slip and the server, with a simple reader.</summary>
public static class PaperTests
{
    const string Base = "https://daymanjo.com/c/shop/s/";

    /// <summary>Certain with one TOTAL and one INVOICE row; what SmartReader will say, without its work.</summary>
    static ReadResult Simple(ReceiptPage page, ReaderMemory memory, DateTime now)
    {
        string all = string.Join("\n", page.Lines);
        if (all.Contains("REFUND")) return new ReadResult { Kind = PaperKind.Refund };
        if (all.Contains("KITCHEN")) return new ReadResult { Kind = PaperKind.Kitchen };
        int Row(string word) => page.Lines.ToList().FindIndex(l => l.Contains(word));
        int t = Row("TOTAL"), i = Row("INVOICE");
        var total = t < 0 ? null : Regex.Match(page.Lines[t], @"\d+\.\d+") is { Success: true } m ? decimal.Parse(m.Value, CultureInfo.InvariantCulture) : (decimal?)null;
        string? inv = i < 0 ? null : Regex.Match(page.Lines[i], @"\d+").Value;
        bool sale = all.Contains("SALE");
        return new ReadResult
        {
            Kind = sale ? PaperKind.Sale : PaperKind.Unknown, Total = total, TotalCertain = total != null && sale, TotalRow = t, InvoiceNo = inv,
            InvoiceCertain = inv != null, InvoiceRow = i, Old = all.Contains("YESTERDAY"),
        };
    }

    internal sealed class Rig
    {
        public readonly FakeHandler Http = new();
        public readonly List<(string Url, string? Invoice, string After)> Slips = new();
        public readonly ConfigStore Cfg;
        public readonly DeskAgent Agent;
        public readonly OfflineQueue Queue;
        public bool Offline, TooLate;
        /// <summary>The job whose slip is refused: another paper went first.</summary>
        public string? Refuse;
        public readonly string Folder;
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-12-25T18:00:00+03:00");

        /// <param name="confirmed">The owner has said that XP-80 prints his receipts.</param>
        public Rig(IOcr? ocr = null, bool key = true, bool confirmed = true, string? folder = null, WatchLog? watch = null, CaseBook? cases = null, DayBook? days = null)
        {
            // (An existing folder: the program started again.)
            var dir = Folder = folder ?? Tmp.Dir();
            Cfg = new ConfigStore(Path.Combine(dir, "config.json"));
            if (folder == null) Cfg.Update(c =>
            {
                c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.ClaimBase = Base; c.Listen = true;
                if (confirmed) c.ReceiptPrinters.Add("XP-80");
                if (key) { c.SignKeyProtected = DeskSigner.CreateKey().Item1; c.DeviceNumber = 3; c.KeyRegistered = true; }
            });
            Queue = new OfflineQueue(Path.Combine(dir, "queue.json"), () => Now);
            Agent = new DeskAgent(Cfg, new DeskApiClient(new HttpClient(Http), "https://t/api/desk"), Queue, new RollingLog(Path.Combine(dir, "logs")),
                (_, _) => throw new InvalidOperationException("the port path is not used"), "3.0.0", () => Now, ocr) { ReadPage = Simple, Watch = watch, Cases = cases, Days = days };
            Http.Respond = (r, _) =>
            {
                if (Offline) return FakeHandler.Offline();
                var path = r.RequestUri!.AbsolutePath;
                return path.EndsWith("/receipt") ? FakeHandler.Json(200, $"{{\"code\":\"SRVRC0DE11\",\"claimUrl\":\"{Base}SRVRC0DE11\",\"expiresAt\":\"x\",\"already\":false}}")
                    : path.EndsWith("/codes") ? FakeHandler.Json(404, "{}") : new HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
            };
        }

        public Task<ReceiptRecord> Paper(params string[] lines) => Job(lines[0], Page(lines));
        public Task<ReceiptRecord> Job(string name, SpoolContent content, string printer = "XP-80", Action<PaperForm>? form = null) =>
            Agent.ProcessPaperAsync(printer, () => content, s => { if (TooLate || name == Refuse) return false; lock (Slips) Slips.Add((s.Url, s.InvoiceNo, name)); return true; }, form);

        public List<JsonElement> Bodies(string path)
        {
            lock (Http.Calls) return Http.Calls.Where(c => c.req.RequestUri!.AbsolutePath.EndsWith(path)).Select(c => JsonDocument.Parse(c.body).RootElement.Clone()).ToList();
        }
    }

    internal static SpoolContent Page(params string[] lines) => new() { Kind = SpoolKind.Page, Page = ReceiptPage.FromLines(lines, "emf"), Why = "emf 1 page" };
    internal static SpoolContent Raw(byte[] b) => new() { Kind = SpoolKind.Raw, Raw = b };

    public static async Task TestCertainPaperGetsASignedSlipAndIsRegistered()
    {
        var rig = new Rig();
        var rec = await rig.Paper("SALE one", "INVOICE 501", "TOTAL 6.670");
        Assert.True(rec.QrPrinted && rec.Registered, rec.Status);
        Assert.Equal("501", rig.Slips.Single().Invoice);
        var body = rig.Bodies("/receipt").Single();
        Assert.Equal("6.670", body.GetProperty("amount").GetString());
        Assert.Equal("501", body.GetProperty("invoiceNo").GetString());
        Assert.Equal("text", body.GetProperty("kind").GetString());
        Assert.Equal(1L, body.GetProperty("seq").GetInt64());
        // The same invoice again a little later, a reprint someone asked for: the same QR, no new number.
        rig.Now += TimeSpan.FromMinutes(1);
        await rig.Paper("SALE one", "INVOICE 501", "TOTAL 6.670");
        Assert.Equal(rig.Slips[0].Url, rig.Slips[1].Url, "reprint");
        Assert.Equal(2L, rig.Cfg.Current.NextSeq);
        Assert.Equal(2, rig.Cfg.Current.TodayQr);
    }

    /// <summary>A POS that prints two copies of each receipt: one sale, one slip, whatever the printer's speed.</summary>
    /// <summary>A receipt below the shop's own limit: no slip, no call, and no problem; at the limit it is as any other.</summary>
    public static async Task TestASmallReceiptGetsNoSlip()
    {
        var rig = new Rig();
        var rec = await rig.Paper("SALE one", "INVOICE 501", "TOTAL 0.750");
        Assert.True(!rec.QrPrinted && !rec.Registered && rec.Missed == null, rec.Status);
        rig.Cfg.Update(c => c.QrFrom = 2m);
        rec = await rig.Paper("SALE two", "INVOICE 502", "TOTAL 1.990");
        Assert.True(!rec.QrPrinted && rec.Missed == null, rec.Status);
        Assert.Equal(0, rig.Slips.Count, "no slip");
        Assert.Equal(0, rig.Bodies("/receipt").Count, "nothing sent");
        Assert.Equal(0, rig.Cfg.Current.TodayNotRegistered, "no receipt is missing");
        Assert.True(rig.Cfg.Current.LastProblem == null, rig.Cfg.Current.LastProblem ?? "");
        rec = await rig.Paper("SALE three", "INVOICE 503", "TOTAL 2.000");
        Assert.True(rec.QrPrinted && rec.Registered, rec.Status);
    }

    public static async Task TestTwoCopiesAreOneReceipt()
    {
        var rig = new Rig();
        for (int i = 1; i <= 3; i++)
            for (int copy = 1; copy <= 2; copy++)
            {
                var rec = await rig.Paper("SALE", "INVOICE " + (500 + i), $"TOTAL {i}.250");
                Assert.True(rec.QrPrinted == (copy == 1) && rec.Copy == (copy == 2), $"sale {i} copy {copy}: {rec.Status}");
                rig.Now += TimeSpan.FromSeconds(2);
            }
        Assert.Equal("501,502,503", string.Join(",", rig.Slips.Select(s => s.Invoice)));
        Assert.Equal(3, rig.Bodies("/receipt").Count);
        Assert.Equal(3, rig.Cfg.Current.TodayReceipts);
        Assert.Equal(3, rig.Cfg.Current.TodayQr);
        Assert.Equal(0, rig.Cfg.Current.TodayNotRegistered);
        // Two sales of the same amount are two sales.
        await rig.Paper("SALE", "INVOICE 504", "TOTAL 3.250");
        Assert.Equal(4, rig.Slips.Count);
    }

    /// <summary>The first copy's slip had no place (the copy went before it): the copy carries it. The same when it is taken back a moment later.</summary>
    public static async Task TestTheCopyCarriesTheSlipOfTheFirst()
    {
        var rig = new Rig { TooLate = true };
        Assert.True(!(await rig.Paper("SALE", "INVOICE 1", "TOTAL 1.250")).QrPrinted, "no place");
        rig.TooLate = false;
        Assert.True((await rig.Paper("SALE", "INVOICE 1", "TOTAL 1.250")).QrPrinted, "the copy");
        await rig.Paper("SALE", "INVOICE 2", "TOTAL 2.000");
        await rig.Paper("SALE", "INVOICE 2", "TOTAL 2.000");
        Assert.Equal(2, rig.Slips.Count);
        rig.Agent.SlipLost("XP-80");
        Assert.Equal(3, rig.Slips.Count);
        Assert.Equal(rig.Slips[1].Url, rig.Slips[2].Url);
        Assert.Equal(2, rig.Cfg.Current.TodayQr);
        // Without a copy a lost slip is a customer without a QR.
        await rig.Paper("SALE", "INVOICE 3", "TOTAL 2.000");
        rig.Agent.SlipLost("XP-80");
        Assert.Equal(4, rig.Slips.Count);
        Assert.Equal(2, rig.Cfg.Current.TodayQr);
    }

    /// <summary>Sold before midnight, printed again after it: the code it had. The next evening the same number and total is a new sale.</summary>
    public static async Task TestAReprintAfterMidnightKeepsItsCode()
    {
        var rig = new Rig { Now = DateTimeOffset.Parse("2026-12-31T23:50:00+03:00") };
        await rig.Paper("SALE", "INVOICE 9", "TOTAL 4.000");
        rig.Now = DateTimeOffset.Parse("2027-01-01T00:15:00+03:00");
        await rig.Paper("SALE", "INVOICE 9", "TOTAL 4.000");
        Assert.Equal(rig.Slips[0].Url, rig.Slips[1].Url, "a reprint after midnight");
        await rig.Paper("SALE", "INVOICE 10", "TOTAL 4.000");
        Assert.True(rig.Slips[2].Url != rig.Slips[0].Url, "another sale");
        rig.Now = DateTimeOffset.Parse("2027-01-01T20:00:00+03:00");
        await rig.Paper("SALE", "INVOICE 9", "TOTAL 4.000");
        Assert.True(rig.Slips[3].Url != rig.Slips[0].Url, "numbers began again: a new sale");
    }

    /// <summary>A page of a filter or of a server being changed is no answer of ours: nothing is forgotten.</summary>
    public static async Task TestAForeignRefusalLosesNoReceipt()
    {
        var rig = new Rig();
        var ours = rig.Http.Respond;
        rig.Http.Respond = (r, b) => new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) { Content = new StringContent("<html>blocked</html>") };
        var rec = await rig.Paper("SALE", "INVOICE 9", "TOTAL 4.000");
        Assert.True(rec.QrPrinted, rec.Status);
        await rig.Agent.FlushQueueAsync();
        Assert.Equal(1, rig.Queue.Snapshot().Count(i => i.Type == "receipt"), "it waits");
        rig.Http.Respond = ours;
        await rig.Agent.FlushQueueAsync();
        Assert.Equal(0, rig.Queue.Snapshot().Count(i => i.Type == "receipt"), "and is sent");
    }

    /// <summary>A PC whose clock said 2009: its receipts are sent once the clock is right.</summary>
    public static async Task TestReceiptsOfAWrongClockAreSent()
    {
        var rig = new Rig { Offline = true, Now = DateTimeOffset.Parse("2009-01-01T10:00:00+03:00") };
        await rig.Paper("SALE", "INVOICE 9", "TOTAL 4.000");
        rig.Now = DateTimeOffset.Parse("2026-12-30T10:00:00+03:00");
        rig.Offline = false;
        await rig.Agent.FlushQueueAsync();
        Assert.Equal("9", rig.Bodies("/receipt").Last().GetProperty("invoiceNo").GetString());
        Assert.Equal(0, rig.Queue.Snapshot().Count(i => i.Type == "receipt"));
    }

    /// <summary>A network printer that breaks off in the middle: the receipt is never sent whole a second time. One that takes nothing: the spooler has it.</summary>
    public static async Task TestAReceiptCutOffIsNotPrintedTwice()
    {
        foreach (bool begun in new[] { true, false })
        {
            var printer = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            printer.Start();
            int port = ((System.Net.IPEndPoint)printer.LocalEndpoint).Port;
            if (!begun) printer.Stop();
            var cut = begun ? Task.Run(async () =>
            {
                using var c = await printer.AcceptTcpClientAsync();
                var b = new byte[64 * 1024];
                for (int n = 0; n < 300_000;) n += await c.GetStream().ReadAsync(b, 0, b.Length);
                c.LingerState = new System.Net.Sockets.LingerOption(true, 0);
            }) : Task.CompletedTask;
            Exception? told = null;
            try { PassThroughServer.SendDirect("127.0.0.1", port, new byte[12_000_000]); }
            catch (Exception ex) { told = ex; }
            await cut;
            printer.Stop();
            Assert.True(told != null && told is PassThroughServer.PartlySentException == begun, $"begun {begun}: {told?.GetType().Name}");
        }
    }

    public static async Task TestRawTextGoesThroughTheAnalyzer()
    {
        var rig = new Rig();
        var rec = await rig.Job("raw", Raw(Receipts.Ascii(new[] { "SALE in a small shop", "INVOICE 77", "TOTAL 12.500" })));
        Assert.True(rec.QrPrinted, rec.Status);
        Assert.Equal("12.500", rig.Bodies("/receipt").Single().GetProperty("amount").GetString());
    }

    public static async Task TestPapersOfOnePrinterStayInOrder()
    {
        var rig = new Rig();
        var all = new List<Task<ReceiptRecord>>();
        for (int i = 1; i <= 6; i++)
        {
            string name = "SALE " + i;
            var content = Page(name, "INVOICE " + (100 + i), $"TOTAL {i}.000");
            int wait = (7 - i) * 15;
            all.Add(rig.Agent.ProcessPaperAsync("XP-80", () => { Thread.Sleep(wait); return content; },
                s => { lock (rig.Slips) rig.Slips.Add((s.Url, s.InvoiceNo, name)); return true; }));
        }
        await Task.WhenAll(all);
        Assert.Equal("101,102,103,104,105,106", string.Join(",", rig.Slips.Select(s => s.Invoice)));
    }

    public static async Task TestNotASaleGetsNothing()
    {
        var rig = new Rig();
        foreach (var lines in new[] { new[] { "REFUND", "INVOICE 9", "TOTAL 5.000" }, new[] { "KITCHEN", "INVOICE 9" }, new[] { "Dear Sir", "this is a letter" } })
        {
            var rec = await rig.Paper(lines);
            Assert.True(rec.NonReceipt && !rec.QrPrinted, lines[0] + ": " + rec.Status);
        }
        var old = await rig.Paper("SALE YESTERDAY", "INVOICE 9", "TOTAL 5.000");
        Assert.True(!old.QrPrinted && !old.Registered, old.Status);
        Assert.Equal(0, rig.Slips.Count);
        Assert.Equal(0, rig.Bodies("/receipt").Count);
        Assert.Equal(0, rig.Cfg.Current.TodayNotRegistered);
    }

    public static async Task TestDrawerKickPrintsNothing()
    {
        var rig = new Rig();
        PaperForm? form = null;
        var rec = await rig.Job("kick", Raw(new byte[] { 0x1B, 0x40, 0x1B, 0x70, 0, 25, 250, 0x1B, 0x40, 0x1B, 0x70, 1, 25, 250, 0x1B, 0x40, 0x0A, 0x0A }), form: f => form = f);
        Assert.True(form == PaperForm.Nothing && rec.NonReceipt, rec.Status);
    }

    public static async Task TestTwoJobsReadAsOneReceipt()
    {
        var rig = new Rig();
        var head = rig.Paper("SALE head", "INVOICE 40");
        await Task.Delay(100);
        var body = rig.Paper("body", "TOTAL 3.000");
        var rec = await body;
        Assert.True(rec.QrPrinted, rec.Status);
        Assert.True(ReferenceEquals(rec, await head), "one receipt");
        Assert.Equal("body", rig.Slips.Single().After, "the slip goes behind the second job");
        Assert.Equal(1, rig.Cfg.Current.TodayReceipts);
    }

    public static async Task TestAnUnsurePaperNeverTakesTheNextReceipt()
    {
        var rig = new Rig();
        var unsure = rig.Paper("SALE torn", "INVOICE 40");
        var good = rig.Paper("SALE good", "INVOICE 41", "TOTAL 3.000");
        Assert.True(!(await unsure).QrPrinted, "the first stays unsure");
        Assert.True((await good).QrPrinted, "the second is its own sale");
        Assert.Equal("41", rig.Slips.Single().Invoice);
        // Two numbers: two receipts, never one.
        var a = rig.Paper("SALE a", "INVOICE 42");
        var b = rig.Paper("INVOICE 43", "TOTAL 9.000");
        await Task.WhenAll(a, b);
        Assert.Equal(1, rig.Slips.Count);
    }

    public static async Task TestAloneAfterThreeSeconds()
    {
        var rig = new Rig();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rec = await rig.Paper("SALE torn", "INVOICE 40");
        Assert.True(!rec.QrPrinted && watch.ElapsedMilliseconds >= 2900, $"{watch.ElapsedMilliseconds} ms");
        Assert.Equal(Problems.ParseFailed, rig.Cfg.Current.LastProblem);
        Assert.Equal(1, rig.Cfg.Current.TodayNotRegistered);
        var report = rig.Bodies("/report").Single();
        var sample = Encoding.UTF8.GetString(Convert.FromBase64String(report.GetProperty("sample").GetString()!));
        Assert.True(sample.StartsWith("page emf") && sample.Contains("0,2,10,1:INVOICE 40"), sample);
    }

    public static async Task TestTooLateIsRegisteredWithoutAQr()
    {
        var rig = new Rig { TooLate = true };
        var rec = await rig.Paper("SALE one", "INVOICE 501", "TOTAL 6.670");
        Assert.True(!rec.QrPrinted && rec.Registered, rec.Status);
    }

    public static async Task TestOfflinePrintsAndQueues()
    {
        var rig = new Rig { Offline = true };
        var rec = await rig.Paper("SALE one", "INVOICE 501", "TOTAL 6.670");
        Assert.True(rec.QrPrinted && !rec.Registered, rec.Status);
        Assert.Equal(1, rig.Queue.Snapshot().Count(i => i.Type == "receipt"));
    }

    public static async Task TestAThrowingReaderNeverStopsThePrinterLane()
    {
        var rig = new Rig();
        var bad = rig.Agent.ProcessPaperAsync("XP-80", () => throw new InvalidDataException("broken"), _ => true);
        Assert.True(!(await bad).QrPrinted, "no qr");
        Assert.True((await rig.Paper("SALE one", "INVOICE 501", "TOTAL 6.670")).QrPrinted, "the next paper is read");
    }

    sealed class TwoReads : IOcr
    {
        public string[] First = Array.Empty<string>(), Second = Array.Empty<string>();
        static IReadOnlyList<OcrLine>? Lines(string[] l) => l.Select((t, i) => new OcrLine(t, i * 40, i * 40 + 24, null, 10, 10 + t.Length * 12)).ToList();
        public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image) => Task.FromResult(Lines(First));
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult(Lines(Second));
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult<string?>(null);
        public string? LanguageTag => "test";
        public string? Failure => null;
    }

    public static async Task TestAPictureNeedsTwoEqualReadings()
    {
        var ocr = new TwoReads { First = new[] { "SALE", "INVOICE 88", "TOTAL 5.400" }, Second = new[] { "SALE", "INVOICE 88", "TOTAL 5.300" } };
        var rig = new Rig(ocr);
        rig.Agent.RenderMetafile = _ => { var m = new MonoBitmap(576, 200); for (int i = 0; i < 4000; i++) m.Pixels[i * 7 + 576 * 40] = 1; return m; };
        var picture = new SpoolContent { Kind = SpoolKind.Picture, Metafiles = new[] { new byte[1], new byte[1] } };
        var rec = await rig.Job("p", picture);
        Assert.True(!rec.QrPrinted, rec.Status);
        ocr.Second = ocr.First;
        rec = await rig.Job("p", picture);
        Assert.True(rec.QrPrinted, rec.Status);
        Assert.Equal("image", rig.Bodies("/receipt").Single().GetProperty("kind").GetString());
    }

    public static async Task TestThreeUnsurePapersAskTheOwnerAndTeachTheReader()
    {
        var rig = new Rig();
        for (int i = 0; i < 3; i++) await rig.Paper("SALE", "NUMBER 7" + i, "phone 0791234567", "SUM 4.250");
        var fields = rig.Bodies("/fields").Single();
        Assert.True(!fields.ToString().Contains("0791234567"), "phone hidden");
        Assert.Equal(4, fields.GetProperty("lines").GetArrayLength());
        Assert.True(rig.Agent.ApplyOwnerFields(new FieldsChoice(fields.GetProperty("sampleId").GetString()!, 1, 0)) != null, "a row without a number is refused");
        await rig.Agent.SendFieldsAsync();
        fields = rig.Bodies("/fields").Last();
        Assert.Equal(null, rig.Agent.ApplyOwnerFields(new FieldsChoice(fields.GetProperty("sampleId").GetString()!, 1, 3)));
        Assert.True(rig.Agent.PendingConfirmation == null, "answered");
    }

    public static async Task TestShadowCountsAndChangesNothing()
    {
        var rig = new Rig();
        rig.Agent.ReadPage = (page, _, _) => new ReadResult { Kind = PaperKind.Sale, Total = 11.600m, TotalCertain = true, InvoiceNo = "INV-2291", InvoiceCertain = true };
        // The port path prints through its own callback, so this agent has one that throws: no slip may come from the shadow.
        rig.Cfg.Update(c => { c.FieldsConfirmed = true; c.QrEnabled = false; });
        await rig.Agent.ProcessJobAsync(Receipts.Ascii(Receipts.English), 5, 1, printer: "XP-80");
        Assert.Equal(1, rig.Cfg.Current.ShadowSame);
        await rig.Agent.ProcessJobAsync(Receipts.Cp864(Receipts.Arabic), 5, 2, printer: "XP-80");
        Assert.Equal(1, rig.Cfg.Current.ShadowDifferent);
        Assert.Equal(2, rig.Bodies("/receipt").Count, "only the port path registers");
        rig.Now = rig.Now.AddDays(1);
        await rig.Agent.ProcessJobAsync(Receipts.Ascii(Receipts.English), 5, 3, printer: "XP-80");
        var report = rig.Bodies("/report").Single(b => b.GetProperty("message").GetString()!.StartsWith("shadow"));
        Assert.Equal("shadow 2026-12-25: same 1, different 1, only new 0, only old 0", report.GetProperty("message").GetString());
        Assert.Equal(1, rig.Cfg.Current.ShadowSame, "a new day starts from zero");
    }

    /// <summary>
    /// The real reader on two invented tills, as ESC/POS and as text with places: after two papers every sale is certain, with
    /// its own total and number; a kitchen ticket and a letter between them get nothing.
    /// </summary>
    public static async Task TestRealReaderKnowsATillAfterTwoPapers()
    {
        foreach (bool arabic in new[] { false, true })
            foreach (bool raw in new[] { true, false })
            {
                var rig = new Rig();
                rig.Agent.ReadPage = SmartReader.Read;
                string till = $"{(arabic ? "arabic" : "english")} {(raw ? "escpos" : "drawn")}";
                for (int no = 1001; no <= 1012; no++)
                {
                    rig.Now = rig.Now.AddMinutes(3);
                    var sale = arabic ? E2E.Shops.Arabic(no, rig.Now.DateTime) : E2E.Shops.English(no, rig.Now.DateTime);
                    var rec = await rig.Job("s" + no, raw ? Raw(arabic ? Receipts.Cp864(sale.Lines(fromRight: true)) : Receipts.Ascii(sale.Lines())) : Drawn(sale));
                    if (Environment.GetEnvironmentVariable("SHOW") == "1") Console.WriteLine($"{till} {no}: total {rec.Total} of {sale.Total}, number {rec.InvoiceNo}, {rec.Status}");
                    if (rec.QrPrinted || no > 1002)
                    {
                        Assert.True(rec.QrPrinted, $"{till} {no}: {rec.Status}");
                        Assert.Equal(sale.Total, rec.Total!.Value, $"{till} {no} total");
                        Assert.Equal(no.ToString(), rec.InvoiceNo, $"{till} {no} number");
                    }
                    if (no != 1006) continue;
                    Assert.True(!(await rig.Paper("KITCHEN ORDER 55", "2 x Burger no onion please", "1 x Cola")).QrPrinted, till + " kitchen");
                    Assert.True(!(await rig.Paper("Dear Sir,", "your order of 12/12/2026 for 45.000 is on its way.", "Regards")).QrPrinted, till + " letter");
                }
            }
    }

    /// <summary>A till that sends the head and the body as two jobs: one sale with the head's number, never one without it.</summary>
    public static async Task TestRealReaderJoinsTwoHalves()
    {
        foreach (bool arabic in new[] { false, true })
            foreach (int cut in new[] { 3, 4 })
            {
                var rig = new Rig();
                rig.Agent.ReadPage = SmartReader.Read;
                for (int no = 1001; no <= 1010; no++)
                {
                    rig.Now = rig.Now.AddMinutes(3);
                    var sale = arabic ? E2E.Shops.Arabic(no, rig.Now.DateTime) : E2E.Shops.English(no, rig.Now.DateTime);
                    var lines = sale.Lines(fromRight: arabic);
                    byte[] Half(IEnumerable<string> l) => arabic ? Receipts.Cp864(l.ToArray()) : Receipts.Ascii(l.ToArray());
                    string what = $"{(arabic ? "arabic" : "english")} cut {cut} {no}";
                    if (no < 1005) { await rig.Job("whole " + no, Raw(Half(lines))); continue; }
                    var head = rig.Job("head " + no, Raw(Half(lines.Take(cut))));
                    var rec = await rig.Job("body " + no, Raw(Half(lines.Skip(cut))));
                    if (Environment.GetEnvironmentVariable("SHOW") == "1") Console.WriteLine($"{what}: total {rec.Total} of {sale.Total}, number {rec.InvoiceNo}, {rec.Status}");
                    Assert.True(rec.QrPrinted, what + ": " + rec.Status);
                    Assert.Equal(sale.Total, rec.Total!.Value, what);
                    Assert.Equal(no.ToString(), rec.InvoiceNo, what);
                    Assert.True(ReferenceEquals(rec, await head), what + ": one receipt");
                }
            }
    }

    /// <summary>One Arabic receipt, however its bytes are written, is the same paper.</summary>
    public static void TestArabicEscPosIsReadAsTheEyeSeesIt()
    {
        var at = DateTime.Parse("2026-12-25T18:02:00", CultureInfo.InvariantCulture);
        var lines = E2E.Shops.Arabic(1003, at).Lines(fromRight: true);
        // The words of each row: where «:» stands beside a number is the POS's own habit.
        static string Words(ReceiptPage p) => string.Join("\n", p.Lines.Select(l => string.Join(" ", l.Split(' ', ':').Where(w => w.Length > 0).OrderBy(w => w, StringComparer.Ordinal))));
        string want = Words(Drawn(E2E.Shops.Arabic(1003, at)).Page!);
        foreach (var (name, job) in new[]
        {
            ("864 shaped and turned", Receipts.Cp864(lines)), ("1256 turned", Receipts.Cp1256(lines, visual: true)),
            ("1256 in reading order", Receipts.Cp1256(lines)), ("utf-8 in reading order", Receipts.Utf8(lines)),
        })
        {
            var page = EscPosText.ToPage(ReceiptAnalyzer.Analyze(job).Lines);
            Assert.Equal(want, Words(page), name);
            var row = page.Rows.Single(r => r.Any(x => x.Text.Contains("شاورما")));
            Assert.Equal("1.750|1.750|1|شاورما عربي", string.Join("|", row.Select(x => x.Text)), name + ": the columns");
            Assert.Equal("escpos", page.Source);
        }
    }

    /// <summary>A sale as a POS draws it: each piece at its own place.</summary>
    static SpoolContent Drawn(E2E.Sale sale) => new()
    {
        Kind = SpoolKind.Page, Why = "emf 1 page",
        Page = new ReceiptPage(sale.Rows.SelectMany((r, y) => r.Select(p => new TextRun(p.Text, (p.Column >= 0 ? p.Column : 42 + p.Column + 1 - p.Text.Length) * 10, y * 30, p.Text.Length * 10, 20))),
            "emf", exact: true, 420),
    };

    /// <summary>The first bytes real drivers send (lab, 25 Dec 2026), and the languages a slip must be drawn for.</summary>
    public static void TestPrinterLanguage()
    {
        static byte[] A(string s) => Encoding.ASCII.GetBytes(s);
        static byte[] H(string hex, int more = 3000) => Convert.FromHexString(hex.Replace(" ", "")).Concat(Receipts.Garbage(5, more)).ToArray();
        Assert.True(PrinterLanguage.IsEscPos(Receipts.Raster()), "GS v 0");
        Assert.True(PrinterLanguage.IsEscPos(A("  Dayman 123\r\n\f")), "text only driver");
        foreach (var (name, page) in new[]
        {
            ("PCL", A("\u001b%-12345X@PJL")), ("PostScript", A("%!PS-Adobe-3.0")), ("XPS", A("PK\u0003\u0004")), ("nothing", Array.Empty<byte>()),
            ("Star raster", A("\u001b@\u001b*rA\u001b*rB")),
            ("Star POP10", H("1B 40 1B 1E 41 01 1B 1D 03 03 00 00 1B 1D 74 20 1B 30 1B 1E 43 30")),
            ("Xprinter XP-B1", H("53 45 54 20 52 45 53 50 4F 4E 53 45 20 22 31 30 22 2C 4F 4E 0D 0A 43 4E 5F 53 45 4E 44 49 44 20 31 30 2C 62 69 74 6D 61 70 0D 0A 00")),
            ("RP-800", H("1F 9A 40 53 74 61 72 74 20 51 44 43 4D 44 0A 1C 74 1F 9C 40 53 74 61 72 74 20 46 54 43 4D 44 0A 1A 01 07 00 00 06 05")),
            ("Fujitsu FP-1000", H("1D 65 75 45 00 1D 65 75 43 01 1B 3D 01 1D 50 CB CB 1B 52 00 1B 74 00 1D 65 79 1D 65 78 00 1B 4A 1F 1D 65 76 04 20 2C")),
            ("label printer", A("SIZE 102 mm,152 mm\r\nREFERENCE 0,0\r\nTEXT 1,1,\"Dayman 123\"\r\n")), ("ZPL", A("^XA\r\n~SD15\r\n^FO0,0^GFB,126672")),
        }) Assert.True(!PrinterLanguage.IsEscPos(page), name);
    }

    /// <summary>The size of each version, and the known penalty-free parts; the whole code is read back by a camera library in the lab.</summary>
    public static void TestQrCodeShape()
    {
        var q = QrCode.Encode(Encoding.ASCII.GetBytes("https://daymanjo.com/c/shop/s/K7Q2M9XP0A"));
        int n = q.GetLength(0);
        Assert.Equal(29, n, "version 3 holds 42 bytes");
        Assert.True(q[0, 0] && !q[1, 1] && q[3, 3] && !q[7, 7] && q[n - 1, 0] && q[0, n - 1], "finders");
        Assert.True(q[8, n - 8], "the dark module");
        Assert.Equal(57, QrCode.Encode(new byte[200]).GetLength(0), "version 9 holds 180 bytes, 10 holds 213");
    }
}
