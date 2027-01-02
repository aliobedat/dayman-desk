using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>WO-89: several printers, TCP/IP printers, «وضع الشبكة», kitchen tickets, image receipts, unknown formats.</summary>
public static class AnyPosTests
{
    const string Claim = "https://daymanjo.com/c/shop/s/K7Q2M9XP";

    // ---------- fakes ----------

    sealed class FakeQueue : IRawQueue
    {
        public readonly ConcurrentQueue<(string queue, byte[] data, string doc)> Writes = new();
        public bool Fail;
        /// <summary>WO-105: how long writing a QR slip takes (a job arriving meanwhile must wait for it).</summary>
        public int SlowSlipMs;
        public void Write(string queue, byte[] data, string docName)
        {
            if (Fail) throw new IOException("queue paused");
            if (docName == "Dayman QR" && SlowSlipMs > 0) Thread.Sleep(SlowSlipMs);
            Writes.Enqueue((queue, data, docName));
        }
        public List<byte[]> To(string queue) => Writes.Where(w => w.queue == queue).Select(w => w.data).ToList();
    }

    /// <summary>A RAW TCP printer on 127.0.0.1: one job per connection; answers <see cref="Reply"/> on connect.</summary>
    sealed class FakePrinter : IDisposable
    {
        readonly TcpListener _l = new(IPAddress.Loopback, 0);
        public readonly ConcurrentQueue<byte[]> Jobs = new();
        public byte[]? Reply;
        public int Port => ((IPEndPoint)_l.LocalEndpoint).Port;

        public FakePrinter() { _l.Start(); _ = Loop(); }

        async Task Loop()
        {
            while (true)
            {
                TcpClient c;
                try { c = await _l.AcceptTcpClientAsync(); } catch { return; }
                _ = Task.Run(async () =>
                {
                    using (c)
                    {
                        var s = c.GetStream();
                        if (Reply != null) await s.WriteAsync(Reply);
                        var ms = new MemoryStream();
                        var b = new byte[8192];
                        try { int n; while ((n = await s.ReadAsync(b)) > 0) ms.Write(b, 0, n); } catch { }
                        Jobs.Enqueue(ms.ToArray());
                    }
                });
            }
        }

        public void Dispose() => _l.Stop();
    }

    sealed class FakeOcr : IOcr
    {
        public Func<MonoBitmap, IReadOnlyList<string>?> Read = _ => null;
        public readonly List<MonoBitmap> Seen = new();
        /// <summary>Null: reads perfectly (WO-139: the value the last page read showed).</summary>
        public Func<MonoBitmap, string, string?>? ReadLine;
        IReadOnlyList<string>? _last;
        /// <summary>WO-105: how long one page read takes.</summary>
        public int DelayMs;
        public async Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image)
        {
            lock (Seen) Seen.Add(image);
            if (DelayMs > 0) await Task.Delay(DelayMs);
            var r = Read(image);
            if (r != null && image.Height >= 100) _last = r;
            return r == null ? null : (IReadOnlyList<OcrLine>)r.Select((t, i) => new OcrLine(t, i * 10, i * 10 + 8)).ToList();
        }
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult<IReadOnlyList<OcrLine>?>(null); // WO-139: no block read
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) =>
            Task.FromResult(ReadLine != null ? ReadLine(crop, allowedChars) : PerfectLine.Of(_last, allowedChars));
        public string? LanguageTag { get; set; }
        public string? Failure { get; set; }
    }

    /// <summary>A shell with three Windows printers: USB, a Standard TCP/IP (RAW) network printer, and COM.</summary>
    sealed class MultiShell : IShell
    {
        public readonly Dictionary<string, string> Ports = new() { ["POS-80"] = "USB001", ["Bar"] = "IP_192.168.1.50", ["Kitchen"] = "COM3" };
        public readonly List<string> Scripts = new();
        public Func<string, ShellResult?> Override = _ => null;

        public ShellResult Run(string s)
        {
            Scripts.Add(s);
            var o = Override(s);
            if (o != null) return o;
            if (s == PrinterSetup.ListScript)
                return new ShellResult(0, string.Join("\n", Ports.Select(p => p.Key == "Bar"
                    ? $"{p.Key}\t{p.Value}\tEPSON TM-T20\t192.168.1.50\t9100\t1"
                    : $"{p.Key}\t{p.Value}\tPOS Driver\t\t0\t0")), "");
            var m = Regex.Match(s, @"\$_\.Name -eq '(.*?)' \}\); if \(\$p\.Count -ne 1\) \{ throw 'printer not found' \}; \$p\[0\]\.PortName$");
            if (m.Success) return new ShellResult(0, Ports[m.Groups[1].Value], "");
            m = Regex.Match(s, @"\$_\.Name -eq '(.*?)' \}\); if .*\$p\[0\]\.PortName = '(.*)'; \[void\]\$p\[0\]\.Put\(\)$");
            if (m.Success) Ports[m.Groups[1].Value] = m.Groups[2].Value;
            return new ShellResult(0, "", "");
        }
    }

    sealed class Rig
    {
        public readonly FakeHandler Http = new();
        public readonly List<byte[]> Printed = new();
        public readonly ConfigStore Cfg;
        public readonly DeskAgent Agent;
        public readonly FakeOcr Ocr = new();
        public readonly List<FieldConfirmation> Asked = new();
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-11-20T10:00:00+03:00");
        public Func<long, byte[], bool>? PrintIfCurrent;

        public Rig(bool confirmed = true)
        {
            var dir = Tmp.Dir();
            Cfg = new ConfigStore(Path.Combine(dir, "config.json"));
            Cfg.Update(c => { c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.FieldsConfirmed = confirmed; });
            Agent = new DeskAgent(Cfg, new DeskApiClient(new HttpClient(Http), "https://t/api/desk"),
                new OfflineQueue(Path.Combine(dir, "queue.json")), new RollingLog(Path.Combine(dir, "logs")),
                (seq, b) => { if (PrintIfCurrent != null) return PrintIfCurrent(seq, b); Printed.Add(b); return true; }, "1.1.0", () => Now, Ocr);
            Agent.ConfirmationNeeded += p => Asked.Add(p);
            Http.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("/receipt")
                ? FakeHandler.Json(200, "{\"code\":\"K7Q2M9XP\",\"claimUrl\":\"" + Claim + "\",\"expiresAt\":\"x\",\"already\":false}")
                : new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        public List<string> Calls(string path) => Http.Calls.Where(c => c.req.RequestUri!.AbsolutePath.EndsWith(path)).Select(c => c.body).ToList();
        public List<string> ReportKinds => Calls("/report").Select(b => JsonDocument.Parse(b).RootElement.GetProperty("kind").GetString()!).ToList();
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    static void Send(int port, byte[] data)
    {
        using var c = new TcpClient();
        c.Connect(IPAddress.Loopback, port);
        c.GetStream().Write(data);
    }

    static async Task<T> Within<T>(Task<T> t, int ms = 10_000)
    {
        if (await Task.WhenAny(t, Task.Delay(ms)) != t) throw new AssertException("timed out");
        return await t;
    }

    static async Task Until(Func<bool> cond, string what, int ms = 10_000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (!cond())
        {
            if (DateTime.UtcNow > end) throw new AssertException("timed out: " + what);
            await Task.Delay(20);
        }
    }

    static PrinterRoute Win(string name, int port, string? directHost = null, int directPort = 0) => new()
    {
        PrinterName = name, OriginalPort = "USB001", RawQueueName = DeskConfig.RawQueueFor(name), ListenPort = port,
        DirectHost = directHost, DirectPort = directPort,
    };

    // ---------- 1. several printers: routing ----------

    /// <summary>WO-110: a boxed table hides the total; the read without the table's lines finds it, letters kept.</summary>
    public static async Task TestBoxedTableTotalReadWithoutRules()
    {
        var m = new MonoBitmap(576, 200);
        void Px(int x, int y) => m.Pixels[y * 576 + x] = 1;
        for (int x = 20; x < 556; x++) for (int w = 0; w < 3; w++) { Px(x, 10 + w); Px(x, 187 + w); }
        for (int y = 10; y < 190; y++) for (int w = 0; w < 3; w++) { Px(20 + w, y); Px(553 + w, y); Px(300 + w, y); }
        for (int y = 60; y < 90; y++) Px(100, y);           // a tall letter (alef), 30 dots
        for (int x = 120; x < 200; x++) Px(x, 100);         // a letter's baseline stroke, 80 dots
        var bare = m.WithoutRules();
        Assert.True(!bare[20, 10] && !bare[300, 50] && !bare[554, 100], "table lines removed");
        Assert.True(bare[100, 70] && bare[150, 100], "letters kept");
        var ocr = new FakeOcr { Read = b => b[300, 50] ? new[] { "رقم الفاتورة 64" } : new[] { "رقم الفاتورة 64", "المجموع الكلي 3.50" } };
        var lines = await OcrText.ReadReceiptAsync(ocr, m, null, null);
        Assert.Equal(3.50m, ReceiptExtractor.Extract(lines!, ocr: true).Total, "total from the read without rules");
        Assert.Equal(2, ocr.Seen.Count, "two page reads");
    }

    /// <summary>WO-123: a boxed total (short box sides) loses its box; a letter of the same height stays.</summary>
    public static void TestBoxedTotalSidesRemoved()
    {
        var m = new MonoBitmap(576, 120);
        void Px(int x, int y) => m.Pixels[y * 576 + x] = 1;
        for (int x = 40; x < 540; x++) for (int w = 0; w < 4; w++) { Px(x, 40 + w); Px(x, 76 + w); }   // top and bottom of the box
        for (int y = 44; y < 76; y++) for (int w = 0; w < 4; w++) { Px(40 + w, y); Px(536 + w, y); }   // its sides, 32 dots
        for (int y = 46; y < 74; y++) Px(300, y);                                                     // a letter inside, 28 dots
        var bare = m.WithoutRules();
        Assert.True(!bare[41, 60] && !bare[537, 60] && !bare[200, 41], "box removed");
        Assert.True(bare[300, 60], "letter kept");
    }

    /// <summary>WO-125: a boxed total is found as a box, and its inside cropped on a white margin.</summary>
    public static void TestBoxFoundAndCropped()
    {
        var m = new MonoBitmap(576, 140);
        void Px(int x, int y) => m.Pixels[y * 576 + x] = 1;
        for (int x = 40; x < 540; x++) for (int w = 0; w < 3; w++) { Px(x, 40 + w); Px(x, 100 + w); }
        for (int y = 40; y < 103; y++) for (int w = 0; w < 3; w++) { Px(40 + w, y); Px(537 + w, y); }
        for (int x = 100; x < 140; x++) Px(x, 70);
        var boxes = m.Boxes();
        Assert.Equal(1, boxes.Count, "one box");
        var (l, t, r, b) = boxes[0];
        Assert.True(l > 42 && r < 537 && t > 42 && b < 100, "inside the lines");
        var crop = m.Crop(l, t, r, b, 24);
        Assert.Equal(r - l + 1 + 48, crop.Width, "margin");
        Assert.True(crop[100 - l + 24, 70 - t + 24], "content kept");
    }

    /// <summary>WO-128: a bar with white text is found and inverted; bars without text are blanked as before.</summary>
    public static void TestDarkBandsFoundAndInverted()
    {
        var m = new MonoBitmap(576, 130);
        void Px(int x, int y) => m.Pixels[y * 576 + x] = 1;
        for (int y = 20; y < 60; y++) for (int x = 10; x < 566; x++) Px(x, y);            // a bar 40 rows tall
        for (int y = 30; y < 50; y++) for (int x = 200; x < 380; x++) m.Pixels[y * 576 + x] = 0;   // its white text
        for (int y = 80; y < 86; y++) for (int x = 10; x < 566; x++) Px(x, y);            // a thick rule, 6 rows
        for (int y = 100; y < 120; y++) for (int x = 10; x < 566; x++) Px(x, y);          // a solid bar, no text
        var bands = m.DarkBands();
        Assert.Equal(3, bands.Count, "three bars");
        Assert.True(bands[0].HasText && !bands[1].HasText && !bands[2].HasText, "only the first holds text");
        Assert.True(bands[0].Left == 10 && bands[0].Right == 565 && bands[0].Top == 20 && bands[0].Bottom == 59, "bar rectangle");
        var crop = m.InvertedCrop(10, 20, 565, 59, 16);
        Assert.True(crop[200 - 10 + 16, 30 - 20 + 16] && !crop[20 - 10 + 16, 22 - 20 + 16] && !crop[2, 2], "text black, bar and margin white");
        var bare = m.WithoutRules();
        Assert.True(bare[250, 40] && !bare[20, 25], "text bar inverted in place");
        Assert.True(!bare[300, 82] && !bare[300, 110], "bars without text blanked");
        var inv = m.WithTextBarsInverted();
        Assert.True(inv[250, 40] && !inv[20, 25] && inv[300, 110], "only the text bar inverted");
    }

    /// <summary>WO-128: a bar's white text is read on its own, inverted, and its lines take its place in the page.</summary>
    public static async Task TestDarkBandReadInsertedInOrder()
    {
        var m = new MonoBitmap(576, 100);
        for (int y = 20; y < 60; y++) for (int x = 10; x < 566; x++) m.Pixels[y * 576 + x] = 1;
        for (int y = 30; y < 50; y++) for (int x = 200; x < 380; x++) m.Pixels[y * 576 + x] = 0;
        var ocr = new FakeOcr
        {
            // The page: one line per 10 rows (FakeOcr), rows 20 to 59 being the bar's garbage.
            Read = b => b.Width == 576 + 32 - 20 ? new[] { "فاتورة رقم 835" }
                : new[] { "مطعم الحنيني", "التاريخ", "~~~", "###", "@@@", "%%%", "المجموع 5.000" },
        };
        var lines = await OcrText.ReadReceiptAsync(ocr, m, null, null);
        Assert.Equal("مطعم الحنيني|التاريخ|فاتورة رقم 835|المجموع 5.000", string.Join("|", lines!), "bar line in order");
        var crop = ocr.Seen.Single(b => b.Width == 576 + 32 - 20);
        Assert.True(crop[250 - 10 + 16, 40 - 20 + 16], "read inverted");
    }

    /// <summary>WO-128: small print (short text lines) is read at 2x then 3x; normal print at 1x then 2x.</summary>
    public static async Task TestSmallPrintReadAt2xThen3x()
    {
        foreach (var (rows, pageWidth, k) in new[] { (10, 1152, 3), (24, 576, 2) })
        {
            var m = new MonoBitmap(576, 200);
            for (int top = 5; top + rows < 200; top += rows + 8)
                for (int y = top; y < top + rows; y++) for (int x = 100; x < 400; x += 3) m.Pixels[y * 576 + x] = 1;
            Assert.Equal(rows, m.TextLineHeight(), "line height");
            var page = new[] { "رقم الفاتورة 64", "المجموع الكلي 3.50" };
            var rowReads = new List<int>();
            var ocr = new FakeOcr { Read = _ => page, ReadLine = (crop, chars) => { rowReads.Add(crop.Width); return PerfectLine.Of(page, chars); } };
            await OcrText.ReadTwiceAsync(ocr, m, null, null);
            // WO-139: one page read; the invoice and total rows read again at the bigger scale.
            Assert.Equal(pageWidth, ocr.Seen.Select(b => b.Width).Single(), "page read width");
            // The rows on a white margin, scaled k times (576 columns plus the margin); small print also tight (WO-138).
            Assert.True(rowReads.All(w => w % k == 0 && w >= 576 * k && w < 640 * k), "row reads at " + k + "x: " + string.Join(",", rowReads));
            Assert.Equal(k == 3 ? 4 : 2, rowReads.Count, "row reads");
        }
    }

    /// <summary>WO-128: small print whose 3x page would pass the memory cap is read at 1x then 2x, and logged.</summary>
    public static async Task TestSmallPrintOverCapReadAt2x()
    {
        int height = (int)(OcrText.MaxScaledPixels / (576 * 9)) + 10;
        var m = new MonoBitmap(576, height);
        for (int top = 5; top + 10 < height; top += 18)
            for (int y = top; y < top + 10; y++) for (int x = 100; x < 400; x += 3) m.Pixels[y * 576 + x] = 1;
        var page = new[] { "رقم الفاتورة 64", "المجموع الكلي 3.50" };
        var rows = new List<int>();
        var ocr = new FakeOcr { Read = _ => page, ReadLine = (crop, chars) => { rows.Add(crop.Width); return PerfectLine.Of(page, chars); } };
        var logged = new List<string>();
        await OcrText.ReadTwiceAsync(ocr, m, null, null, log: logged.Add);
        Assert.Equal(576, ocr.Seen.Select(b => b.Width).Single(), "page read width");
        Assert.True(rows.All(w => w % 2 == 0 && w > 1152 && w < 1280), "row reads at 2x: " + string.Join(",", rows));
        Assert.Equal(1, logged.Count, "logged once");
    }

    /// <summary>WO-128: clean small Arabic print (strokes with 1-dot letter dots, a 1-dot decimal point) is not despeckled.</summary>
    public static void TestDespeckleKeepsCleanSmallPrint()
    {
        var m = new MonoBitmap(576, 400);
        for (int line = 0; line < 20; line++)
        {
            int y = 10 + line * 19;
            for (int r = 0; r < 3; r++) for (int x = 100; x < 300; x++) m.Pixels[(y + r) * 576 + x] = 1;   // letter bodies
            for (int x = 104; x < 300; x += 18) m.Pixels[(y - 3) * 576 + x] = 1;                            // 11 letter dots
            m.Pixels[(y + 2) * 576 + 320] = 1;                                                              // a decimal point
        }
        var d = m.Despeckled();
        Assert.True(ReferenceEquals(m, d), "clean page unchanged (220 dots, about 2% of its black)");
        Assert.True(d[320, 12] && d[104, 7], "decimal point and letter dot kept");
    }

    /// <summary>WO-128: a dithered page loses its lone dots and dot pairs; a clean page keeps every dot.</summary>
    public static void TestDespeckleDitheredOnly()
    {
        var m = new MonoBitmap(576, 120);
        for (int y = 2; y < 60; y += 4) for (int x = 2; x < 576; x += 4) m.Pixels[y * 576 + x] = 1;   // dither specks
        m.Pixels[80 * 576 + 100] = m.Pixels[80 * 576 + 101] = 1;                                       // a dot pair
        for (int y = 90; y < 93; y++) for (int x = 200; x < 203; x++) m.Pixels[y * 576 + x] = 1;       // a 3x3 dot
        for (int x = 300; x < 400; x++) m.Pixels[100 * 576 + x] = 1;                                   // a stroke
        var d = m.Despeckled();
        Assert.True(!d[2, 2] && !d[100, 80] && !d[101, 80], "specks and pair removed");
        Assert.True(d[201, 91] && d[350, 100], "dot and stroke kept");
        var clean = new MonoBitmap(576, 120);
        clean.Pixels[50 * 576 + 50] = 1;
        for (int x = 300; x < 400; x++) clean.Pixels[100 * 576 + x] = 1;
        Assert.True(ReferenceEquals(clean, clean.Despeckled()), "clean page unchanged");
    }

    /// <summary>WO-111: the 2x page loses the total; the two lines read again at 2x confirm it, or refuse a different value.</summary>
    public static async Task TestTwoxPageLossCheckedOnItsLines()
    {
        var m = new MonoBitmap(576, 100);
        foreach (var (lineTotal, agree) in new[] { ("3.50", true), ("8.50", false) })
        {
            var ocr = new FakeOcr
            {
                Read = b => b.Width == 576 ? new[] { "رقم الفاتورة 64", "المجموع الكلي 3.50" } : new[] { "رقم الفاتورة 64" },
                ReadLine = (crop, chars) => crop.Width == 576 ? null : chars.Contains('#') ? "64" : lineTotal,
            };
            var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, m, null, null);
            var a = ReceiptExtractor.Extract(first!, ocr: true);
            var b = ReceiptExtractor.Extract(second!, ocr: true);
            Assert.Equal(agree, ReceiptExtractor.SameRead(a, b), "reads agree when the 2x lines say " + lineTotal);
        }
    }

    /// <summary>WO-116b: a first read with no invoice number and no total (not a receipt) skips the 2x read.</summary>
    public static async Task TestNoReceiptSkipsTwoxRead()
    {
        var m = new MonoBitmap(576, 100);
        var ocr = new FakeOcr { Read = _ => new[] { "طاولة 4", "شاورما عربي" } };
        var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, m, null, null);
        Assert.True(ocr.Seen.All(b => b.Width == 576), "no 2x page read");
        Assert.True(first!.SequenceEqual(second!), "the first read stands as the second");
    }

    public static async Task TestEachPrinterHasItsOwnListenerAndQrGoesToIt()
    {
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => throw new AssertException("no fallback"));
        var jobs = new ConcurrentQueue<ForwardedJob>();
        server.JobForwarded += j => jobs.Enqueue(j);
        var a = Win("POS-80", FreePort());
        var b = Win("Bar", FreePort());
        Assert.True(server.Start(a) && server.Start(b), "both listen");
        try
        {
            Send(a.ListenPort, Encoding.ASCII.GetBytes("receipt A ........"));
            await Until(() => jobs.Count == 1, "job A");
            Send(b.ListenPort, Encoding.ASCII.GetBytes("receipt B ........"));
            await Until(() => jobs.Count == 2, "job B");
            var ja = jobs.First(j => j.Route.PrinterName == "POS-80");
            var jb = jobs.First(j => j.Route.PrinterName == "Bar");
            Assert.Equal("receipt A ........", Encoding.ASCII.GetString(q.To(DeskConfig.RawQueueFor("POS-80")).Single()), "A forwarded to A's raw queue");
            Assert.Equal("receipt B ........", Encoding.ASCII.GetString(q.To(DeskConfig.RawQueueFor("Bar")).Single()), "B forwarded to B's raw queue");
            Assert.True(ja.Seq != jb.Seq, "sequences unique across printers");

            // A job on B does not stop A's QR: the slip goes to A's printer.
            Assert.True(server.PrintIfCurrent(ja.Seq, Encoding.ASCII.GetBytes("QR A")), "A still current");
            Assert.Equal(2, q.To(DeskConfig.RawQueueFor("POS-80")).Count, "QR on A");
            Assert.Equal(1, q.To(DeskConfig.RawQueueFor("Bar")).Count, "nothing extra on B");
            // A newer job on A: A's old QR must not print under it.
            Send(a.ListenPort, Encoding.ASCII.GetBytes("receipt A2 ......."));
            await Until(() => jobs.Count == 3, "job A2");
            Assert.True(!server.PrintIfCurrent(ja.Seq, Encoding.ASCII.GetBytes("late QR")), "stale QR refused");
            Assert.True(server.PrintIfCurrent(jb.Seq, Encoding.ASCII.GetBytes("QR B")), "B still current");
            Assert.Equal("QR B", Encoding.ASCII.GetString(q.To(DeskConfig.RawQueueFor("Bar")).Last()), "QR on B");
        }
        finally { server.StopAll(); }
        Assert.True(!server.Running, "stopped");
    }

    public static async Task TestReceiptOnSecondPrinterGetsItsQrThere()
    {
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => { });
        var rig = new Rig();
        rig.PrintIfCurrent = server.PrintIfCurrent;
        var done = new ConcurrentQueue<Task<ReceiptRecord>>();
        server.JobForwarded += j => done.Enqueue(rig.Agent.ProcessJobAsync(j.Data, j.ForwardMs, j.Seq, j.PrinterUnreachable));
        var a = Win("POS-80", FreePort());
        var b = Win("Bar", FreePort());
        server.Start(a); server.Start(b);
        try
        {
            Send(b.ListenPort, Receipts.Cp1256(Receipts.Arabic));
            await Until(() => done.Count == 1, "processed");
            var rec = await Within(done.Single());
            Assert.True(rec.QrPrinted, "qr printed: " + rec.Status);
            Assert.Equal(0, q.To(DeskConfig.RawQueueFor("POS-80")).Count, "nothing on the other printer");
            var onB = q.To(DeskConfig.RawQueueFor("Bar"));
            Assert.Equal(2, onB.Count, "receipt then QR on the same printer");
            Assert.True(Convert.ToHexString(onB[1]).Contains(Convert.ToHexString(Encoding.ASCII.GetBytes(Claim))), "slip carries the claim url");
        }
        finally { server.StopAll(); }
    }

    public static async Task TestRawQueueFailureFallsBack()
    {
        var q = new FakeQueue { Fail = true };
        var failed = new TaskCompletionSource<(PrinterRoute, byte[])>();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (r, d) => failed.TrySetResult((r, d)));
        var a = Win("POS-80", FreePort());
        server.Start(a);
        try
        {
            Send(a.ListenPort, Encoding.ASCII.GetBytes("receipt"));
            var (route, data) = await Within(failed.Task);
            Assert.Equal("POS-80", route.PrinterName, "the failed printer");
            Assert.Equal("receipt", Encoding.ASCII.GetString(data), "the job handed back to print directly");
        }
        finally { server.StopAll(); }
    }

    // ---------- 2. TCP/IP printers ----------

    public static async Task TestTcpIpPrinterGetsTheJobDirectly()
    {
        using var printer = new FakePrinter();
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => { });
        var jobs = new ConcurrentQueue<ForwardedJob>();
        server.JobForwarded += j => jobs.Enqueue(j);
        var r = Win("Bar", FreePort(), "127.0.0.1", printer.Port);
        server.Start(r);
        try
        {
            Send(r.ListenPort, Encoding.ASCII.GetBytes("network receipt ..."));
            await Until(() => jobs.Count == 1 && printer.Jobs.Count == 1, "direct job");
            Assert.Equal("network receipt ...", Encoding.ASCII.GetString(printer.Jobs.Single()), "printer got the bytes");
            Assert.Equal(0, q.Writes.Count, "spooler not used");
            Assert.True(!jobs.Single().PrinterUnreachable, "reachable");
            Assert.True(server.PrintIfCurrent(jobs.Single().Seq, Encoding.ASCII.GetBytes("QR")), "qr");
            await Until(() => printer.Jobs.Count == 2, "qr on the network printer");
        }
        finally { server.StopAll(); }
    }

    public static async Task TestUnreachableTcpIpPrinterQueuesInSpoolerWithoutQr()
    {
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => throw new AssertException("no fallback"));
        var rig = new Rig();
        rig.PrintIfCurrent = server.PrintIfCurrent;
        var done = new ConcurrentQueue<Task<ReceiptRecord>>();
        server.JobForwarded += j => done.Enqueue(rig.Agent.ProcessJobAsync(j.Data, j.ForwardMs, j.Seq, j.PrinterUnreachable));
        var r = Win("Bar", FreePort(), "127.0.0.1", FreePort()); // nothing listens there
        server.Start(r);
        try
        {
            Send(r.ListenPort, Receipts.Cp1256(Receipts.Arabic));
            await Until(() => done.Count == 1, "processed", 15_000);
            var rec = await Within(done.Single());
            Assert.Equal(1, q.To(DeskConfig.RawQueueFor("Bar")).Count, "the job waits in the spooler queue on the real port");
            Assert.True(!rec.QrPrinted && !rec.Registered, "no qr: " + rec.Status);
            Assert.Equal(0, rig.Calls("/receipt").Count, "not registered");
            Assert.Equal(Problems.PrinterUnreachable, rig.Cfg.Current.LastProblem, "problem shown");
            Assert.True(rig.ReportKinds.Contains("other"), "reported");
        }
        finally { server.StopAll(); }
    }

    // ---------- 3. «وضع الشبكة» ----------

    static PrinterRoute Lan(int listen, int printer) => new() { Lan = true, ListenPort = listen, DirectHost = "127.0.0.1", DirectPort = printer };

    public static async Task TestNetworkModeProxiesBothWaysAndCapturesTheJob()
    {
        using var printer = new FakePrinter { Reply = new byte[] { 0x12 } }; // a status byte
        var server = new PassThroughServer(new FakeQueue(), new RollingLog(Tmp.Dir()), (_, _) => { }, IPAddress.Loopback);
        var jobs = new ConcurrentQueue<ForwardedJob>();
        server.JobForwarded += j => jobs.Enqueue(j);
        var r = Lan(FreePort(), printer.Port);
        Assert.True(server.Start(r), "listens");
        try
        {
            using (var pos = new TcpClient())
            {
                pos.Connect(IPAddress.Loopback, r.ListenPort);
                var s = pos.GetStream();
                var status = new byte[1];
                s.ReadTimeout = 5000;
                Assert.Equal(1, s.Read(status, 0, 1), "the POS gets the printer's answer");
                Assert.Equal((byte)0x12, status[0], "status byte");
                s.Write(Receipts.Cp1256(Receipts.Arabic));
            }
            await Until(() => jobs.Count == 1 && printer.Jobs.Count == 1, "proxied");
            Assert.True(printer.Jobs.Single().SequenceEqual(Receipts.Cp1256(Receipts.Arabic)), "printer got every byte");
            Assert.True(jobs.Single().Data.SequenceEqual(Receipts.Cp1256(Receipts.Arabic)), "captured for analysis");
            Assert.True(server.PrintIfCurrent(jobs.Single().Seq, Encoding.ASCII.GetBytes("QR")), "qr");
            await Until(() => printer.Jobs.Count == 2, "qr on the real printer");

            // A status query alone (DLE EOT 1) is not a print job.
            using (var pos = new TcpClient())
            {
                pos.Connect(IPAddress.Loopback, r.ListenPort);
                pos.GetStream().Write(new byte[] { 0x10, 0x04, 0x01 });
            }
            await Until(() => printer.Jobs.Count == 3, "query proxied");
            await Task.Delay(200);
            Assert.Equal(1, jobs.Count, "no job for a status query");
        }
        finally { server.StopAll(); }
    }

    public static async Task TestNetworkModePrinterDownRefusesThePos()
    {
        var server = new PassThroughServer(new FakeQueue(), new RollingLog(Tmp.Dir()), (_, _) => { }, IPAddress.Loopback);
        var down = new TaskCompletionSource<string>();
        server.PrinterUnreachable += (_, why) => down.TrySetResult(why);
        var r = Lan(FreePort(), FreePort());
        server.Start(r);
        try
        {
            using var pos = new TcpClient();
            pos.Connect(IPAddress.Loopback, r.ListenPort);
            await Within(down.Task, 15_000);
            var s = pos.GetStream();
            s.ReadTimeout = 5000;
            bool closed;
            try { closed = s.Read(new byte[1], 0, 1) == 0; } catch (IOException) { closed = true; }
            Assert.True(closed, "the POS sees the printer as unreachable");
        }
        finally { server.StopAll(); }
    }

    public static void TestNetworkValidation()
    {
        var none = new List<PrinterRoute>();
        var local = new[] { "192.168.1.20" };
        Assert.Equal<string?>(null, PassThroughServer.ValidateNetwork("192.168.1.50", 9100, 9100, none, local), "valid");
        Assert.True(PassThroughServer.ValidateNetwork("printer", 9100, 9100, none, local) != null, "ip only");
        Assert.True(PassThroughServer.ValidateNetwork("192.168.1", 9100, 9100, none, local) != null, "four parts");
        Assert.True(PassThroughServer.ValidateNetwork("192.168.1.20", 9100, 9100, none, local) != null, "not this PC");
        Assert.True(PassThroughServer.ValidateNetwork("127.0.0.1", 9100, 9100, none, local) != null, "not loopback");
        Assert.True(PassThroughServer.ValidateNetwork("192.168.1.50", 80, 9100, none, local) != null, "port range");
        var msg = PassThroughServer.ValidateNetwork("192.168.1.50", 9100, 9100, new List<PrinterRoute> { Win("POS-80", 9100) }, local);
        Assert.True(msg != null && msg.Contains("9101"), "port of a printer refused, a free one suggested: " + msg);
        Assert.True(Firewall.AddScript(9100).Contains("localport=9100 remoteip=localsubnet"), "firewall: this port, local subnet only");
        Assert.True(Firewall.RemoveScript.Contains("delete rule name=DaymanDeskNetwork"), "firewall removal");
    }

    // ---------- 1. several printers: install, watchdog, uninstall ----------

    public static void TestInstallSeveralPrinters()
    {
        var sh = new MultiShell();
        var store = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        var started = new List<int>();
        var setup = new PrinterSetup(sh, null);
        setup.Install(store, new[] { "POS-80", "Bar" }, r => { started.Add(r.ListenPort); return true; });
        var c = store.Current;
        Assert.True(c.Active, "active");
        Assert.Equal(2, c.Printers.Count, "two routes");
        Assert.Equal("DAYMAN_9100", sh.Ports["POS-80"], "first on 9100");
        Assert.Equal("DAYMAN_9101", sh.Ports["Bar"], "second on 9101");
        Assert.Equal("COM3", sh.Ports["Kitchen"], "unchecked printer untouched");
        Assert.True(started.SequenceEqual(new[] { 9100, 9101 }), "a listener per printer");
        var bar = c.Printers.Single(r => r.PrinterName == "Bar");
        Assert.Equal("192.168.1.50", bar.DirectHost, "TCP/IP printer forwarded directly");
        Assert.Equal(9100, bar.DirectPort, "its RAW port");
        Assert.Equal<string?>(null, c.Printers.Single(r => r.PrinterName == "POS-80").DirectHost, "USB printer via its raw queue");
        Assert.True(sh.Scripts.Any(s => s == PrinterSetup.AddQueueScript(DeskConfig.RawQueueFor("Bar"), "IP_192.168.1.50")), "Bar's spooler fallback on its real port");
        Assert.True(sh.Scripts.Any(s => s == PrinterSetup.AddTcpPortScript("DAYMAN_9101", 9101)), "second tcp port");
        Assert.Equal("POS-80", c.PrinterName, "v1.0 mirror is the 9100 printer");

        // The watchdog restores only the printer whose listener is gone.
        var log = new RollingLog(Tmp.Dir());
        Assert.True(Watchdog.Run(c, setup, p => p == 9100, log), "one restored");
        Assert.Equal("DAYMAN_9100", sh.Ports["POS-80"], "listening printer kept");
        Assert.Equal("IP_192.168.1.50", sh.Ports["Bar"], "dead listener's printer restored");

        setup.Assign(c, _ => true);
        Assert.Equal("DAYMAN_9101", sh.Ports["Bar"], "assigned again at start");
        bool threw = false;
        try { setup.Install(store, new[] { "POS-80" }, _ => true); } catch (SetupException) { threw = true; }
        Assert.True(threw, "a different set while running needs a stop first");

        store.Update(x => x.Network.Enabled = true);
        setup.Uninstall(store);
        Assert.Equal("USB001", sh.Ports["POS-80"], "restored");
        Assert.Equal("IP_192.168.1.50", sh.Ports["Bar"], "restored");
        Assert.True(sh.Scripts.Contains(PrinterSetup.RemoveQueueScript(DeskConfig.RawQueueFor("POS-80"))) && sh.Scripts.Contains(PrinterSetup.RemoveQueueScript(DeskConfig.RawQueueFor("Bar"))), "raw queues removed");
        Assert.True(!sh.Scripts.Any(s => s.Contains("advfirewall")), "printers only: the firewall is not touched");
        Assert.True(!store.Current.Active && store.Current.Network.Enabled, "off; network mode left to StopAndRestore");
    }

    public static void TestInstallRollbackLeavesNetworkMode()
    {
        var sh = new MultiShell();
        sh.Override = s => s.StartsWith(PrinterSetup.GetPortScript("Bar").Replace("$p[0].PortName", "")) && s.Contains("PortName = 'DAYMAN_") ? new ShellResult(1, "", "driver refuses") : null;
        var store = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        store.Update(c => { c.Network.Enabled = true; c.Network.ListenPort = 9100; c.Network.PrinterHost = "192.168.1.60"; });
        try { new PrinterSetup(sh, null).Install(store, new[] { "POS-80", "Bar" }, _ => true); } catch (SetupException) { }
        Assert.Equal("USB001", sh.Ports["POS-80"], "printers rolled back");
        Assert.True(store.Current.Network.Enabled, "network mode still on");
        Assert.True(!sh.Scripts.Any(s => s.Contains("advfirewall")), "firewall rule kept");
    }

    public static void TestWatchdogRestartsNetworkMode()
    {
        var c = new DeskConfig();
        Assert.True(!Watchdog.NetworkDown(c, _ => false), "off: nothing to do");
        c.Network.Enabled = true; c.Network.PrinterHost = "192.168.1.60"; c.Network.ListenPort = 9100;
        Assert.True(Watchdog.NetworkDown(c, _ => false), "on and nothing listens");
        Assert.True(!Watchdog.NetworkDown(c, p => p == 9100), "listening");
        Assert.Equal(@"& schtasks.exe /Run /TN '\DaymanDesk\Tray'", ScheduledTasks.StartTrayScript(), "starts the tray task");
    }

    public static void TestNetworkModeAcceptsOnlyLocalAddresses()
    {
        foreach (var ok in new[] { "10.0.0.5", "172.16.0.1", "172.31.255.9", "192.168.1.20", "169.254.3.4", "127.0.0.1", "::ffff:192.168.1.20", "::1" })
            Assert.True(PassThroughServer.IsPrivate(IPAddress.Parse(ok)), "local " + ok);
        foreach (var bad in new[] { "8.8.8.8", "172.32.0.1", "172.15.0.1", "192.169.1.1", "100.64.0.1", "2001:db8::1" })
            Assert.True(!PassThroughServer.IsPrivate(IPAddress.Parse(bad)), "refused " + bad);
    }

    public static async Task TestOcrReadsMustAgree()
    {
        // WO-139: the total's row read at 2x (digits, then the whole row) gives a different total: no QR.
        var rig = new Rig();
        rig.Ocr.Read = b => b.Width > 600 ? OcrReceipt.Select(l => l.Replace("٦ ٫ ٦٧٠", "٨ ٫ ٦٧٠")).ToArray() : OcrReceipt;
        rig.Ocr.ReadLine = (_, chars) => chars.Contains('A') ? "10432" : "8.670";
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(!rec.QrPrinted && rig.Calls("/receipt").Count == 0, "different totals: not registered: " + rec.Status);
        Assert.Equal(Problems.ImageUnreadable, rig.Cfg.Current.LastProblem, "problem shown");

        // The 2x read sees a different invoice number: no QR.
        var rig2 = new Rig();
        rig2.Ocr.Read = b => b.Width > 600 ? OcrReceipt.Select(l => l.Replace("١٠٤٣٢", "١٠٤٨٢")).ToArray() : OcrReceipt;
        rig2.Ocr.ReadLine = (_, chars) => chars.Contains('A') ? "10482" : "6.670";
        await rig2.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.Equal(0, rig2.Calls("/receipt").Count, "different invoice numbers: not registered");

        // The second read fails: no QR.
        var rig3 = new Rig();
        rig3.Ocr.Read = b => b.Width > 600 ? Array.Empty<string>() : OcrReceipt;
        rig3.Ocr.ReadLine = (_, _) => "";
        await rig3.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.Equal(0, rig3.Calls("/receipt").Count, "one read only: not registered");

        // WO-139, 2 of 3: the digits read misreads the total, the whole row read gives the page's total: registered.
        var rig4 = new Rig();
        rig4.Ocr.Read = _ => OcrReceipt;
        rig4.Ocr.ReadLine = (_, chars) => chars.Contains('A') ? "10432" : "8.670";
        var r4 = await rig4.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(r4.QrPrinted && rig4.Calls("/receipt").Count == 1, "page and row read agree: " + r4.Status);
        Assert.Equal(2, rig4.Ocr.Seen.Count, "the page, then the total's whole row");
        Assert.True(rig4.Ocr.Seen[1].Width > 1152 && rig4.Ocr.Seen[1].Width < 1280, "the row at 2x on a margin: " + rig4.Ocr.Seen[1].Width);
        Assert.True(rig4.Ocr.Seen[1].Height < 100, "a row, not a page: " + rig4.Ocr.Seen[1].Height);
    }

    public static void TestInstallFailureRestoresEveryPrinter()
    {
        var sh = new MultiShell();
        sh.Override = s => s.StartsWith(PrinterSetup.GetPortScript("Bar").Replace("$p[0].PortName", "")) && s.Contains("PortName = 'DAYMAN_") ? new ShellResult(1, "", "driver refuses") : null;
        var store = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        bool threw = false;
        try { new PrinterSetup(sh, null).Install(store, new[] { "POS-80", "Bar" }, _ => true); }
        catch (SetupException ex) { threw = true; Assert.True(ex.Arabic.Contains("Bar"), "names the printer"); }
        Assert.True(threw, "threw");
        Assert.Equal("USB001", sh.Ports["POS-80"], "the first printer, already moved, is restored");
        Assert.Equal("IP_192.168.1.50", sh.Ports["Bar"], "the second untouched");
        Assert.True(!store.Current.Active, "inactive");
    }

    public static void TestPortsSkipNetworkMode()
    {
        var sh = new MultiShell();
        var store = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        store.Update(c => { c.Network.Enabled = true; c.Network.ListenPort = 9100; c.Network.PrinterHost = "192.168.1.60"; });
        new PrinterSetup(sh, null).Install(store, new[] { "POS-80", "Kitchen" }, _ => true);
        Assert.True(store.Current.Printers.Select(r => r.ListenPort).SequenceEqual(new[] { 9101, 9102 }), "9100 belongs to network mode");
    }

    public static void TestV10ConfigBecomesFirstRoute()
    {
        var path = Path.Combine(Tmp.Dir(), "config.json");
        File.WriteAllText(path, "{\"printerName\":\"POS-80\",\"originalPort\":\"USB001\",\"originalDriver\":\"d\",\"rawQueueName\":\"Dayman Raw (POS-80)\",\"active\":true}");
        var c = new ConfigStore(path).Current;
        Assert.Equal(1, c.Printers.Count, "one route");
        Assert.Equal("POS-80", c.Printers[0].PrinterName, "printer");
        Assert.Equal("USB001", c.Printers[0].OriginalPort, "original port");
        Assert.Equal(9100, c.Printers[0].ListenPort, "9100");
        Assert.Equal("DAYMAN_9100", c.Printers[0].TcpPortName, "port name");
        Assert.True(!c.Network.Enabled, "network mode off by default");
    }

    // ---------- 4. kitchen tickets ----------

    public static async Task TestKitchenTicketIsForwardedAndNothingElse()
    {
        foreach (bool confirmed in new[] { false, true })
        {
            var rig = new Rig(confirmed);
            var kitchen = Receipts.Cp1256(new[] { "طلب مطبخ", "طاولة 4", "2 شاورما عربي", "1 بيبسي", "بدون بصل" });
            var rec = await rig.Agent.ProcessJobAsync(kitchen, 5, 1);
            Assert.True(rec.NonReceipt, "not a receipt");
            Assert.True(!rec.QrPrinted, "no qr");
            Assert.Equal(0, rig.Http.Calls.Count, "no receipt, no report");
            Assert.Equal(0, rig.Asked.Count, "never opens «تأكيد الحقول»");
            Assert.Equal(0, rig.Cfg.Current.TodayReceipts + rig.Cfg.Current.TodayNotRegistered, "not counted");
            Assert.Equal<string?>(null, rig.Cfg.Current.LastProblem, "not a problem");

            var english = Receipts.Ascii(new[] { "KITCHEN", "Table 4", "2 x Burger", "1 x Cola 0.500" });
            Assert.True((await rig.Agent.ProcessJobAsync(english, 5, 1)).NonReceipt, "English kitchen ticket with a price");
        }
        var order = new Rig();
        var rec2 = await order.Agent.ProcessJobAsync(Receipts.Ascii(new[] { "ORDER 17", "Table 4", "2 x Burger", "1 x Cola" }), 5, 1);
        Assert.True(rec2.NonReceipt && order.Http.Calls.Count == 0, "no total, no invoice: not a receipt");
        // A real receipt with a confident total is never a kitchen ticket.
        var real = new Rig();
        var rec3 = await real.Agent.ProcessJobAsync(Receipts.Cp1256(Receipts.Arabic), 5, 1);
        Assert.True(!rec3.NonReceipt && rec3.QrPrinted, "receipt");
    }

    public static void TestNonReceiptRules()
    {
        ExtractResult E(params string[] l) => ReceiptExtractor.Extract(l);
        string[] kitchen = { "المطبخ", "2 شاورما", "Invoice No: 55" };
        Assert.True(ReceiptExtractor.IsNonReceipt(kitchen, E(kitchen)), "marker, no total");
        string[] withTotal = { "Kitchen copy", "Invoice No: 55", "Grand Total 5.000" };
        Assert.True(!ReceiptExtractor.IsNonReceipt(withTotal, E(withTotal)), "a confident total wins over a marker");
        string[] noTotal = { "Invoice No: 55", "2 x Burger" };
        Assert.True(!ReceiptExtractor.IsNonReceipt(noTotal, E(noTotal)), "invoice read: a receipt we failed to read");
        string[] prices = { "Welcome", "Burger 2.500", "Thanks" };
        Assert.True(!ReceiptExtractor.IsNonReceipt(prices, E(prices)), "prices without a readable total: a reading failure, reported");
        string[] noDecimals = { "ORDER 17", "Table 4", "2 x Burger" };
        Assert.True(ReceiptExtractor.IsNonReceipt(noDecimals, E(noDecimals)), "no decimal amount at all: not a receipt");
    }

    public static async Task TestPricesWithoutTotalAreReported()
    {
        var rig = new Rig();
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Ascii(new[] { "JAMRA", "Burger 2.500", "Cola 0.500", "Thank you" }), 5, 1);
        Assert.True(!rec.NonReceipt && !rec.QrPrinted, "a receipt we could not read");
        Assert.Equal(Problems.ParseFailed, rig.Cfg.Current.LastProblem, "problem shown");
        Assert.True(rig.ReportKinds.Contains("parse_failed"), "reported");
    }

    // ---------- 5. image receipts ----------

    public static void TestGsV0DecodesToBitmap()
    {
        // 16 x 3 dots: row 0 = left 8 black, row 1 = alternating, row 2 = last dot only.
        var job = new List<byte> { 0x1B, 0x40, 0x1D, 0x76, 0x30, 0x00, 2, 0, 3, 0, 0xFF, 0x00, 0xAA, 0xAA, 0x00, 0x01 };
        job.AddRange(Enumerable.Repeat((byte)0, 64)); // padding so the analyser sees an image
        var bmp = RasterDecoder.Decode(job.ToArray())!;
        Assert.Equal(16, bmp.Width, "width");
        Assert.Equal(3, bmp.Height, "height");
        Assert.True(Enumerable.Range(0, 8).All(x => bmp[x, 0]) && Enumerable.Range(8, 8).All(x => !bmp[x, 0]), "row 0");
        Assert.True(bmp[0, 1] && !bmp[1, 1] && bmp[2, 1] && bmp[14, 1] && !bmp[15, 1], "row 1");
        Assert.True(bmp[15, 2] && bmp.Pixels.Skip(32).Take(15).All(p => p == 0), "row 2");

        // m = 3: double width and height.
        var big = RasterDecoder.Decode(new byte[] { 0x1D, 0x76, 0x30, 0x03, 1, 0, 1, 0, 0x80 })!;
        Assert.Equal(16, big.Width, "scaled width");
        Assert.Equal(2, big.Height, "scaled height");
        Assert.True(big[0, 0] && big[1, 0] && big[0, 1] && big[1, 1] && !big[2, 0], "one dot becomes 2x2");
    }

    public static void TestEscStarAndGraphicsDecodeAndStack()
    {
        var job = new List<byte>();
        // ESC * 33: 24-dot band, 2 columns; column 0 top dot, column 1 bottom dot.
        job.AddRange(new byte[] { 0x1B, 0x2A, 33, 2, 0, 0x80, 0, 0, 0, 0, 0x01 });
        job.Add(0x0A);
        // ESC * 0: 8-dot single density, 1 column with the top dot: 2 wide and 3 high per dot.
        job.AddRange(new byte[] { 0x1B, 0x2A, 0, 1, 0, 0x80 });
        // GS ( L function 112: 10 x 2 dots, then function 50 prints it.
        var data = new byte[] { 0xC0, 0x00, 0x00, 0x40 };
        int len = 10 + data.Length;
        job.AddRange(new byte[] { 0x1D, 0x28, 0x4C, (byte)len, 0, 0x30, 0x70, 0x30, 1, 1, 0x31, 10, 0, 2, 0 });
        job.AddRange(data);
        job.AddRange(new byte[] { 0x1D, 0x28, 0x4C, 0x02, 0x00, 0x30, 0x32 });
        var p = EscPosParser.Parse(job.ToArray());
        Assert.Equal(3, p.RasterPieces.Count, "three image commands");
        var bmp = RasterDecoder.Decode(job.ToArray())!;
        Assert.Equal(10, bmp.Width, "widest piece");
        Assert.Equal(24 + 24 + 2, bmp.Height, "stacked: 24-dot band, 8 dots x 3, 2 rows");
        Assert.True(bmp[0, 0] && !bmp[1, 0] && bmp[1, 23] && !bmp[0, 23], "ESC * 33 columns");
        Assert.True(bmp[0, 24] && bmp[1, 24] && bmp[0, 26] && !bmp[0, 27] && !bmp[2, 24], "ESC * 0 scaled 2 x 3");
        Assert.True(bmp[0, 48] && bmp[1, 48] && !bmp[2, 48] && bmp[9, 49] && !bmp[8, 49], "GS ( L raster");
    }

    public static void TestSplitForOcrCutsOnBlankRows()
    {
        var bmp = new MonoBitmap(8, 100);
        for (int y = 0; y < 100; y++) if (y % 10 < 7) bmp.Pixels[y * 8] = 1; // text lines of 7 rows, 3 blank rows
        var parts = bmp.SplitForOcr(45);
        Assert.Equal(100, parts.Sum(x => x.Height), "every row kept");
        Assert.True(parts.All(x => x.Height <= 45), "within the OCR limit");
        Assert.True(parts.Take(parts.Count - 1).All(x => x.BlankRow(x.Height - 1)), "cuts on blank rows");
        Assert.Equal(1, bmp.SplitForOcr(100).Count, "short image in one piece");
    }

    public static void TestExtractorOnOcrNoise()
    {
        var lines = OcrText.Clean(new[]
        {
            "مطعم جمرة", "رقم الفاتورة : ١٠٤٣٢", "شاورما عربي ٢ ٥٫٠٠٠", "المجموع ٥ ٫ ٧٥٠", "الإجمالي : ٦ . ٦٧٠ د.أ", "  ", "شكرا لزيارتكم",
        });
        Assert.Equal(6, lines.Count, "blank OCR lines dropped");
        Assert.Equal("الإجمالي : 6.670 د.أ", lines[4], "digits, separator and spaces cleaned");
        var e = ReceiptExtractor.Extract(lines, ocr: true);
        Assert.Equal("10432", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(6.670m, e.Total, "total");
        Assert.True(e.Confidence >= DeskAgent.MinConfidence, "confident " + e.Confidence);

        // OCR dropped the point: 6670 must never become the total.
        var lost = ReceiptExtractor.Extract(OcrText.Clean(new[] { "Invoice No: 77", "Grand Total 6670" }), ocr: true);
        Assert.Equal<decimal?>(null, lost.Total, "integer total refused in OCR text");
        Assert.Equal<decimal?>(6670m, ReceiptExtractor.Extract(new[] { "Invoice No: 77", "Grand Total 6670" }).Total, "printed text keeps integers");
        // «1 250.000»: 1250 or 250? Refused.
        var split = ReceiptExtractor.Extract(OcrText.Clean(new[] { "Invoice No: 77", "Grand Total 1 250.000" }), ocr: true);
        Assert.Equal<decimal?>(null, split.Total, "ambiguous digit groups refused");
        // A quantity and a price stay two numbers.
        Assert.Equal("شاورما عربي 2 5.000", lines[2], "quantity not glued to the price");
    }

    static string[] OcrReceipt => new[]
    {
        "مطعم جمرة", "رقم الفاتورة: ١٠٤٣٢", "شاورما عربي 2 5.000", "الضريبة 16%: 0.920", "الإجمالي: ٦ ٫ ٦٧٠ د.أ", "شكرا لزيارتكم",
    };

    public static async Task TestImageReceiptReadByOcrRegisters()
    {
        var rig = new Rig();
        rig.Ocr.Read = _ => OcrReceipt;
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        // WO-139: one page read; its invoice and total rows read again (2x) instead of a second page read.
        Assert.Equal(1, rig.Ocr.Seen.Count, "one page read");
        Assert.Equal(576, rig.Ocr.Seen[0].Width, "OCR got the decoded bitmap (72 bytes x 8)");
        Assert.Equal(400, rig.Ocr.Seen[0].Height, "400 rows");
        Assert.True(rec.OcrMs != null, "the OCR time is on the record");
        Assert.True(rec.QrPrinted, "qr printed: " + rec.Status);
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("image", doc.RootElement.GetProperty("kind").GetString(), "kind image");
        Assert.Equal("10432", doc.RootElement.GetProperty("invoiceNo").GetString(), "invoice");
        Assert.Equal("6.670", doc.RootElement.GetProperty("amount").GetString(), "amount");
        Assert.Equal(1, rig.Cfg.Current.TodayQr, "counted");
    }

    // ---------- WO-105: image receipts print a pool QR before the OCR ----------

    const string PoolBase = "https://daymanjo.com/c/shop/s/";
    static readonly string[] KitchenOcr = { "JMRA", "تذكرة المطبخ", "رقم الطلب: INV-20261126-00009", "Onion Rings 1" };

    /// <summary>A rig with a pool, whose /receipt answers the code it was sent; receipts are 400 rows, kitchen tickets 150.</summary>
    static Rig PoolRig(int learnedHeight, params string[] pool)
    {
        var rig = new Rig();
        rig.Cfg.Update(c =>
        {
            c.CodePool = pool.Select(x => new PoolCode { Code = x, Until = rig.Now + DeskAgent.PoolLifetime }).ToList();
            c.ClaimBase = PoolBase;
            c.ImageReceiptMinHeight = learnedHeight;
            c.ImageOtherMaxHeight = learnedHeight > 0 ? 150 : 0;
        });
        // Kitchen tickets are 150 rows (300 in the 2x read); receipts 400 or 280.
        rig.Ocr.Read = b => b.Height == 150 || b.Height == 300 ? KitchenOcr : OcrReceipt;
        rig.Http.Respond = (r, body) =>
        {
            if (!r.RequestUri!.AbsolutePath.EndsWith("/receipt")) return new HttpResponseMessage(HttpStatusCode.NoContent);
            using var d = JsonDocument.Parse(body);
            var code = d.RootElement.TryGetProperty("code", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "SRVRC0DE11";
            return FakeHandler.Json(200, $"{{\"code\":\"{code}\",\"claimUrl\":\"{PoolBase}{code}\",\"expiresAt\":\"x\",\"already\":false}}");
        };
        return rig;
    }

    public static async Task TestTheWatchGivesNothingOnANetworkTill()
    {
        var rig = PoolRig(400, "K7Q2M9XP0A");
        rig.Cfg.Update(c => c.Watching = true);
        var picture = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(picture.Watched && !picture.QrPrinted && !picture.Registered && rig.Printed.Count == 0, picture.Status);
        Assert.Equal(1, rig.Cfg.Current.CodePool.Count, "no code is spent");
        Assert.True(!rig.Http.Calls.Any(c => c.req.RequestUri!.AbsolutePath.EndsWith("/receipt")), "nothing is registered");
        rig.Cfg.Update(c => c.Watching = false);
        Assert.True((await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 2)).QrPrinted, "and after the watch it does");
    }

    static bool HasUrl(byte[] b, string url) => Convert.ToHexString(b).Contains(Convert.ToHexString(Encoding.ASCII.GetBytes(url)));

    /// <summary>
    /// The live Jamra case on one printer: a receipt, then 300 ms later its kitchen ticket, while the OCR takes 1.5 s per
    /// read and writing the slip takes 400 ms. The slip goes right after the receipt; the kitchen ticket, arriving while
    /// the slip is written, waits for it and prints after it; the pool code is then bound to the receipt.
    /// </summary>
    public static async Task TestImageReceiptPrintsPoolQrBeforeTheNextJob()
    {
        var q = new FakeQueue { SlowSlipMs = 400 };
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => { });
        var rig = PoolRig(400, "K7Q2M9XP0A", "K7Q2M9XP0B");
        rig.Ocr.DelayMs = 1500;
        rig.PrintIfCurrent = server.PrintIfCurrent;
        var done = new ConcurrentQueue<Task<ReceiptRecord>>();
        server.JobForwarded += j => done.Enqueue(rig.Agent.ProcessJobAsync(j.Data, j.ForwardMs, j.Seq, j.PrinterUnreachable));
        var a = Win("POS-80", FreePort());
        server.Start(a);
        try
        {
            var receipt = Receipts.Raster();
            var kitchen = Receipts.Raster(150);
            Send(a.ListenPort, receipt);
            await Task.Delay(300);
            Send(a.ListenPort, kitchen);
            await Until(() => done.Count == 2, "both processed");
            var recs = await Within(Task.WhenAll(done), 20_000);
            var printed = q.To(DeskConfig.RawQueueFor("POS-80"));
            Assert.Equal(3, printed.Count, "receipt, slip, kitchen ticket");
            Assert.True(printed[0].SequenceEqual(receipt), "the receipt first, untouched");
            Assert.True(HasUrl(printed[1], PoolBase + "K7Q2M9XP0A"), "then the pool slip");
            Assert.True(printed[2].SequenceEqual(kitchen), "the kitchen ticket after the slip");
            var rec = recs.Single(r => !r.NonReceipt);
            Assert.True(rec.QrPrinted && rec.Registered, rec.Status);
            Assert.True(recs.Single(r => r.NonReceipt).Status.Contains("ليست فاتورة"), "kitchen ticket: no QR");
            using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
            Assert.Equal("K7Q2M9XP0A", doc.RootElement.GetProperty("code").GetString(), "binds the printed code");
            Assert.Equal("10432", doc.RootElement.GetProperty("invoiceNo").GetString(), "invoice from the OCR");
            Assert.Equal("6.670", doc.RootElement.GetProperty("amount").GetString(), "amount from the OCR");
            Assert.Equal("K7Q2M9XP0A", rig.Cfg.Current.PrintedCodes["2026-11-20|10432|6670"], "remembered for a reprint");
        }
        finally { server.StopAll(); }
    }

    /// <summary>Heights are learned from the OCR; before that, or with an empty pool, image receipts go as before.</summary>
    public static async Task TestImageReceiptHeightsLearnedAndFallback()
    {
        var rig = PoolRig(0, "K7Q2M9XP0A");
        var first = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(first.QrPrinted && first.Registered, first.Status);
        Assert.Equal(1, rig.Printed.Count, "one slip, after the OCR (nothing learned yet)");
        Assert.Equal(400, rig.Cfg.Current.ImageReceiptMinHeight, "receipt height learned");
        var k = await rig.Agent.ProcessJobAsync(Receipts.Raster(150), 5, 2);
        Assert.True(k.NonReceipt && rig.Printed.Count == 1, "kitchen ticket: no slip");
        Assert.Equal(150, rig.Cfg.Current.ImageOtherMaxHeight, "non-receipt height learned");
        // A kitchen ticket that is not taller than the receipts gets no slip before the OCR.
        rig.Cfg.Update(c => c.CodePool = new() { new PoolCode { Code = "K7Q2M9XP0B", Until = rig.Now + DeskAgent.PoolLifetime } });
        await rig.Agent.ProcessJobAsync(Receipts.Raster(150), 5, 3);
        Assert.Equal(1, rig.Printed.Count, "still no slip");
        // An instant slip whose OCR then fails: the code is printed, never bound, and the status says so.
        rig.Ocr.Read = _ => new[] { "JMRA", "شكرا" };
        var bad = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 4);
        Assert.Equal(2, rig.Printed.Count, "slip printed before the OCR");
        Assert.True(!bad.Registered && bad.Status.Contains("QR المطبوع لا يعمل"), bad.Status);
        // Empty pool: as before (the receipt waits for /receipt, then prints the server's code).
        rig.Ocr.Read = _ => OcrReceipt;
        rig.Now = rig.Now.AddMinutes(1);
        var later = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 5);
        Assert.True(later.Registered && later.QrPrinted, later.Status);
        Assert.Equal(3, rig.Printed.Count, "slip after the OCR");
    }

    /// <summary>
    /// WO-106 (Jamra on 2.5.2): a receipt shorter than the first one still gets its slip before the OCR, once a kitchen
    /// ticket taught the non-receipt height (the gate is 1.5x the tallest non-receipt, not the shortest receipt).
    /// </summary>
    public static async Task TestShorterReceiptStillGetsInstantQr()
    {
        var rig = PoolRig(0, "K7Q2M9XP0A", "K7Q2M9XP0B");
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);           // the first, 400 rows: QR after the OCR
        await rig.Agent.ProcessJobAsync(Receipts.Raster(150), 5, 2);        // its kitchen ticket
        Assert.Equal(400, rig.Cfg.Current.ImageReceiptMinHeight, "receipt height");
        Assert.Equal(150, rig.Cfg.Current.ImageOtherMaxHeight, "kitchen height");
        int printedBefore = rig.Printed.Count;
        int printedAtOcr = -1;
        rig.Ocr.Read = b => { if (printedAtOcr < 0) printedAtOcr = rig.Printed.Count; return b.Height == 150 || b.Height == 300 ? KitchenOcr : OcrReceipt; };
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(280), 5, 3); // a shorter receipt (fewer items)
        Assert.Equal(printedBefore + 1, printedAtOcr, "slip printed before the OCR started");
        Assert.True(rec.QrPrinted && rec.Registered, rec.Status);
        Assert.True(HasUrl(rig.Printed.Last(), PoolBase), "a pool slip");
        Assert.Equal(printedBefore + 1, rig.Printed.Count, "one slip only");
        // Below the gate, or with an empty pool, the row says why no QR came before the OCR.
        rig.Cfg.Update(c => c.CodePool.Clear());
        rig.PrintIfCurrent = (_, _) => false; // the kitchen ticket came first: the late slip does not print
        var late = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 4);
        Assert.True(late.Status.Contains("لا أكواد جاهزة"), late.Status);
    }

    // ---------- WO-127: an image receipt sent in two jobs ----------

    /// <summary>One GS v 0 picture of noise, xBytes wide and y rows; optionally ESC @ before it and a cut after it.</summary>
    static byte[] RasterPart(int y, bool init, bool cut, int xBytes = 72, int seed = 7)
    {
        var o = new List<byte>();
        if (init) o.AddRange(new byte[] { 0x1B, 0x40 });
        o.AddRange(new byte[] { 0x1D, 0x76, 0x30, 0x00, (byte)xBytes, 0, (byte)(y & 0xFF), (byte)(y >> 8) });
        var rnd = new Random(seed);
        for (int i = 0; i < xBytes * y; i++) o.Add((byte)(rnd.Next(4) == 0 ? rnd.Next(256) : 0));
        if (cut) o.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 });
        return o.ToArray();
    }

    /// <summary>A rig whose printer prints a slip only for the last job forwarded (as PassThroughServer.PrintIfCurrent).</summary>
    static (Rig rig, Action<long> forward) LaneRig(params string[] pool)
    {
        var rig = PoolRig(400, pool);
        long lastSeq = 0;
        rig.PrintIfCurrent = (seq, b) => { lock (rig.Printed) { if (seq != Interlocked.Read(ref lastSeq)) return false; rig.Printed.Add(b); return true; } };
        return (rig, s => Interlocked.Exchange(ref lastSeq, s));
    }

    /// <summary>
    /// Al-Hunaini (2.5.16): the header (ESC @, no cut) and 800 ms later the body (cut at the end): one receipt, one QR
    /// after the body, one OCR of the merged picture (header rows then body rows), one record and one binding.
    /// </summary>
    public static async Task TestImageReceiptInTwoJobsIsOneReceipt()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        var header = RasterPart(200, init: true, cut: false, seed: 1);
        var body = RasterPart(250, init: false, cut: true, seed: 2);
        // The OCR finds the invoice and the total only on the whole picture (the header alone has no total).
        rig.Ocr.Read = b => b.Height == 450 || b.Height == 900 ? OcrReceipt : new[] { "مطعم جمرة", "رقم الفاتورة: ١٠٤٣٢" };
        forward(1);
        var first = rig.Agent.ProcessJobAsync(header, 5, 1, printer: "POS-80");
        await Task.Delay(800);
        Assert.Equal(0, rig.Printed.Count, "no slip between the header and the body");
        Assert.Equal(0, rig.Ocr.Seen.Count, "the header alone is not read");
        forward(2);
        var second = rig.Agent.ProcessJobAsync(body, 5, 2, printer: "POS-80");
        var recs = await Within(Task.WhenAll(first, second));
        Assert.True(ReferenceEquals(recs[0], recs[1]), "one record");
        Assert.True(recs[0].QrPrinted && recs[0].Registered, recs[0].Status);
        Assert.Equal(1, rig.Printed.Count, "one slip");
        Assert.True(HasUrl(rig.Printed[0], PoolBase + "K7Q2M9XP0A"), "the pool slip");
        Assert.Equal(1, rig.Ocr.Seen.Count, "one OCR of the whole picture");
        var pic = rig.Ocr.Seen[0];
        Assert.Equal(450, pic.Height, "header rows + body rows");
        var h = RasterDecoder.Decode(header)!;
        var b = RasterDecoder.Decode(body)!;
        // WO-128: the random dots read as dithered print, so the OCR sees the joined picture despeckled.
        var joined = new MonoBitmap(h.Width, h.Height + b.Height, h.Pixels.Concat(b.Pixels).ToArray()).Despeckled();
        Assert.True(pic.Pixels.SequenceEqual(joined.Pixels), "header on top, body below");
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("K7Q2M9XP0A", doc.RootElement.GetProperty("code").GetString(), "binds the printed code");
        Assert.Equal("10432", doc.RootElement.GetProperty("invoiceNo").GetString(), "invoice");
        Assert.Equal("6.670", doc.RootElement.GetProperty("amount").GetString(), "total");
        Assert.Equal(1, rig.Cfg.Current.TodayReceipts, "counted once");
        Assert.Equal(0, rig.Cfg.Current.VoidCodes.Count, "nothing to void");
    }

    /// <summary>WO-127: a job with a cut after its picture is whole: its slip prints at once, before the OCR.</summary>
    public static async Task TestImageReceiptWithCutPrintsQrAtOnce()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A");
        int printedAtOcr = -1;
        rig.Ocr.Read = b => { if (printedAtOcr < 0) printedAtOcr = rig.Printed.Count; return OcrReceipt; };
        forward(1);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1, printer: "POS-80");
        Assert.True(sw.ElapsedMilliseconds < 2000, "not held: " + sw.ElapsedMilliseconds + " ms");
        Assert.Equal(1, printedAtOcr, "slip printed before the OCR");
        Assert.True(rec.QrPrinted && rec.Registered, rec.Status);
    }

    /// <summary>WO-127: an image job without a cut and nothing after it: processed alone once the window passes.</summary>
    public static async Task TestImageReceiptWithoutCutAloneAfterWindow()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A");
        rig.Ocr.Read = _ => OcrReceipt;
        forward(1);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var job = rig.Agent.ProcessJobAsync(RasterPart(400, init: true, cut: false), 5, 1, printer: "POS-80");
        await Task.Delay(1500);
        Assert.Equal(0, rig.Printed.Count, "held inside the window");
        var rec = await Within(job);
        Assert.True(sw.ElapsedMilliseconds >= DeskAgent.PartWindow.TotalMilliseconds - 100, "after the window: " + sw.ElapsedMilliseconds + " ms");
        Assert.True(rec.QrPrinted && rec.Registered, rec.Status);
        Assert.Equal(1, rig.Printed.Count, "one slip");
        Assert.Equal(400, rig.Ocr.Seen[0].Height, "its own picture");
    }

    /// <summary>
    /// WO-127: a next job of another width, or one starting with ESC @, is not a continuation: the held receipt is
    /// processed alone (its slip no longer prints, a newer job reached the printer), then the new job as usual.
    /// </summary>
    public static async Task TestOtherJobInsideWindowIsNotMerged()
    {
        foreach (var next in new[] { RasterPart(150, init: false, cut: true, xBytes: 64, seed: 2), Receipts.Ascii(new[] { "KITCHEN ORDER 17", "Table 4", "2 x Burger" }) })
        {
            var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
            rig.Ocr.Read = b => b.Height == 150 || b.Height == 300 ? KitchenOcr : OcrReceipt;
            forward(1);
            var first = rig.Agent.ProcessJobAsync(RasterPart(400, init: true, cut: false, seed: 1), 5, 1, printer: "POS-80");
            await Task.Delay(300);
            forward(2);
            var second = rig.Agent.ProcessJobAsync(next, 5, 2, printer: "POS-80");
            var recs = await Within(Task.WhenAll(first, second));
            Assert.True(!ReferenceEquals(recs[0], recs[1]), "two records");
            // WO-139: the pages only (a row read again is a small crop).
            Assert.True(rig.Ocr.Seen.Where(p => p.Height >= 100).All(p => p.Height is 400 or 800 or 150 or 300), "never merged");
            Assert.True(!recs[0].QrPrinted, "the held receipt's slip does not print after a newer job: " + recs[0].Status);
            Assert.True(recs[1].NonReceipt, "the next job (a kitchen ticket) handled on its own");
            Assert.Equal(0, rig.Printed.Count, "no slip");
        }
    }

    /// <summary>WO-127: a receipt with a cut, then its kitchen ticket (with or without ESC @) 300 ms later: never merged.</summary>
    public static async Task TestKitchenTicketAfterCutReceiptUnchanged()
    {
        foreach (var init in new[] { false, true }) await KitchenAfterCut(init);
    }

    static async Task KitchenAfterCut(bool init)
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        forward(1);
        var receipt = rig.Agent.ProcessJobAsync(RasterPart(400, init: true, cut: true, seed: 1), 5, 1, printer: "POS-80");
        await Task.Delay(300);
        Assert.Equal(1, rig.Printed.Count, "the receipt's slip printed before the kitchen ticket");
        forward(2);
        var kitchen = rig.Agent.ProcessJobAsync(RasterPart(150, init: init, cut: true, seed: 2), 5, 2, printer: "POS-80");
        var recs = await Within(Task.WhenAll(receipt, kitchen));
        Assert.True(recs[0].QrPrinted && recs[0].Registered, recs[0].Status);
        Assert.True(recs[1].NonReceipt, "kitchen ticket on its own");
        Assert.True(rig.Ocr.Seen.All(p => p.Height is 400 or 800 or 150 or 300), "never merged");
        Assert.Equal(1, rig.Printed.Count, "one slip");
    }

    /// <summary>WO-127: ESC i and ESC m (Epson partial cuts) end a receipt like GS V.</summary>
    public static void TestEscPartialCutsAreCuts()
    {
        foreach (byte c in new byte[] { (byte)'i', (byte)'m' })
        {
            var job = RasterPart(200, init: true, cut: false).Concat(new byte[] { 0x0A, 0x1B, c }).ToArray();
            Assert.True(ReceiptAnalyzer.Analyze(job).CutAtEnd, "ESC " + (char)c);
        }
        Assert.True(!ReceiptAnalyzer.Analyze(RasterPart(200, init: true, cut: false)).CutAtEnd, "no cut");
    }

    /// <summary>WO-127: Windows drivers start every job with ESC @: an image body that does is still merged after an uncut header.</summary>
    public static async Task TestImageBodyStartingWithInitIsMerged()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        rig.Ocr.Read = b => b.Height == 450 || b.Height == 900 ? OcrReceipt : new[] { "مطعم جمرة" };
        forward(1);
        var first = rig.Agent.ProcessJobAsync(RasterPart(200, init: true, cut: false, seed: 1), 5, 1, printer: "POS-80");
        await Task.Delay(800);
        forward(2);
        var second = rig.Agent.ProcessJobAsync(RasterPart(250, init: true, cut: true, seed: 2), 5, 2, printer: "POS-80");
        var recs = await Within(Task.WhenAll(first, second));
        Assert.True(ReferenceEquals(recs[0], recs[1]), "one record");
        Assert.True(recs[0].QrPrinted && recs[0].Registered, recs[0].Status);
        Assert.Equal(450, rig.Ocr.Seen[0].Height, "header and body merged");
        Assert.Equal(1, rig.Printed.Count, "one slip");
    }

    /// <summary>WO-127: a route's jobs reach the handler in seq order even when the first one's handler is slow.</summary>
    public static async Task TestRouteJobsHandledInSeqOrder()
    {
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => throw new AssertException("no fallback"));
        var order = new ConcurrentQueue<long>();
        int calls = 0;
        server.JobForwarded += j =>
        {
            if (j.Route.PrinterName == "POS-80" && Interlocked.Increment(ref calls) == 1) Thread.Sleep(500); // a busy thread pool
            order.Enqueue(j.Seq);
        };
        var a = Win("POS-80", FreePort());
        var b = Win("Bar", FreePort());
        Assert.True(server.Start(a) && server.Start(b), "both listen");
        try
        {
            Send(a.ListenPort, RasterPart(200, init: true, cut: false, seed: 1));
            await Task.Delay(100);
            Send(a.ListenPort, RasterPart(250, init: true, cut: true, seed: 2));
            await Task.Delay(100);
            Send(b.ListenPort, Encoding.ASCII.GetBytes("receipt B ........"));
            await Until(() => order.Count == 3, "three jobs");
            var seqs = order.ToArray();
            Assert.True(seqs[0] == 3, "another route is not held up: " + string.Join(",", seqs));
            Assert.True(seqs[1] < seqs[2], "header before body: " + string.Join(",", seqs));
        }
        finally { server.StopAll(); }
    }

    /// <summary>WO-127: merged-picture OCR lines: the fake puts line i at rows i*10..i*10+8, so lines 20+ fall in a 200-row header's body.</summary>
    static string[] TwoPartLines(string[] header, string[] body) =>
        header.Concat(Enumerable.Repeat("", 20 - header.Length)).Concat(body).ToArray();

    static async Task<(Rig rig, ReceiptRecord rec)> MergedReceipt(string[] header, string[] body)
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        var merged = TwoPartLines(header, body);
        rig.Ocr.Read = b => b.Height == 450 || b.Height == 900 ? merged : new[] { "مطعم جمرة" };
        forward(1);
        var first = rig.Agent.ProcessJobAsync(RasterPart(200, init: true, cut: false, seed: 1), 5, 1, printer: "POS-80");
        await Task.Delay(500);
        forward(2);
        var second = rig.Agent.ProcessJobAsync(RasterPart(250, init: true, cut: true, seed: 2), 5, 2, printer: "POS-80");
        var recs = await Within(Task.WhenAll(first, second));
        Assert.True(ReferenceEquals(recs[0], recs[1]), "one record");
        return (rig, recs[0]);
    }

    /// <summary>WO-127: two different uncut receipts joined into one: never registered, the printed instant code is voided.</summary>
    public static async Task TestMergedPartsWithDifferentValuesNotRegistered()
    {
        var (rig, rec) = await MergedReceipt(
            new[] { "مطعم جمرة", "رقم الفاتورة: 10432", "شاورما عربي 2 5.000", "الإجمالي: 6.670 د.أ" },
            new[] { "مطعم جمرة", "رقم الفاتورة: 10433", "برجر 1 9.500", "الإجمالي: 9.500 د.أ" });
        Assert.True(!rec.Registered && rec.Status.Contains("وصلت فاتورتان معاً: سجّلها الكاشير يدوياً"), rec.Status);
        Assert.Equal(1, rig.Printed.Count, "the instant slip had printed");
        Assert.Equal(0, rig.Calls("/receipt").Count, "nothing bound");
        Assert.True(rig.Cfg.Current.VoidCodes.Contains("K7Q2M9XP0A"), "printed code voided");
    }

    /// <summary>WO-127: a customer copy and a merchant copy of one receipt joined: same values, registered once.</summary>
    public static async Task TestMergedPartsWithEqualValuesRegister()
    {
        var copy = new[] { "مطعم جمرة", "رقم الفاتورة: 10432", "شاورما عربي 2 5.000", "الإجمالي: 6.670 د.أ" };
        var (rig, rec) = await MergedReceipt(copy, copy);
        Assert.True(rec.Registered && rec.QrPrinted, rec.Status);
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("10432", doc.RootElement.GetProperty("invoiceNo").GetString(), "invoice");
        Assert.Equal(0, rig.Cfg.Current.VoidCodes.Count, "nothing to void");
    }

    /// <summary>WO-128 review: a weak fallback total (0.4, a currency line) in the header part is no second receipt.</summary>
    public static async Task TestMergedPartsWeakHeaderTotalStillRegisters()
    {
        var (rig, rec) = await MergedReceipt(
            new[] { "مطعم جمرة", "رقم الفاتورة: 10432", "رسوم التوصيل 1.000 د.أ" },
            new[] { "شاورما عربي 2 5.000", "الإجمالي: 6.670 د.أ" });
        Assert.True(rec.Registered && rec.QrPrinted, rec.Status);
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("6.670", doc.RootElement.GetProperty("amount").GetString(), "total");
        Assert.Equal(0, rig.Cfg.Current.VoidCodes.Count, "nothing to void");
    }

    /// <summary>WO-127: a drawer kick (a printer command over 16 bytes) between the header and the body does not break the hold.</summary>
    public static async Task TestDrawerKickBetweenPartsStillMerged()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        rig.Ocr.Read = b => b.Height == 450 || b.Height == 900 ? OcrReceipt : new[] { "مطعم جمرة" };
        forward(1);
        var first = rig.Agent.ProcessJobAsync(RasterPart(200, init: true, cut: false, seed: 1), 5, 1, printer: "POS-80");
        await Task.Delay(300);
        var kickBytes = Enumerable.Range(0, 4).SelectMany(_ => new byte[] { 0x1B, 0x70, 0x00, 0x19, 0xFA }).ToArray();
        forward(2);
        var kick = await Within(rig.Agent.ProcessJobAsync(kickBytes, 5, 2, printedNothing: () => forward(1), printer: "POS-80"));
        Assert.True(kick.NonReceipt, kick.Status);
        await Task.Delay(300);
        forward(3);
        var second = rig.Agent.ProcessJobAsync(RasterPart(250, init: false, cut: true, seed: 2), 5, 3, printer: "POS-80");
        var recs = await Within(Task.WhenAll(first, second));
        Assert.True(ReferenceEquals(recs[0], recs[1]), "one record");
        Assert.True(recs[0].QrPrinted && recs[0].Registered, recs[0].Status);
        Assert.Equal(450, rig.Ocr.Seen[0].Height, "header and body merged");
        Assert.Equal(1, rig.Printed.Count, "one slip");
    }

    /// <summary>WO-127 + WO-118: the POS prints the two-part receipt twice: the copy's merged picture matches, no fresh code.</summary>
    public static async Task TestTwoCopiesOfMergedReceiptOneQr()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        rig.Ocr.Read = b => b.Height == 450 || b.Height == 900 ? OcrReceipt : new[] { "مطعم جمرة" };
        long seq = 0;
        async Task<ReceiptRecord> Copy()
        {
            forward(++seq);
            var h = rig.Agent.ProcessJobAsync(RasterPart(200, init: true, cut: false, seed: 1), 5, seq, printer: "POS-80");
            await Task.Delay(500);
            forward(++seq);
            var b = rig.Agent.ProcessJobAsync(RasterPart(250, init: false, cut: true, seed: 2), 5, seq, printer: "POS-80");
            return (await Within(Task.WhenAll(h, b)))[0];
        }
        var one = await Copy();
        rig.Now += TimeSpan.FromSeconds(5);
        var two = await Copy();
        Assert.True(one.QrPrinted && one.Registered, one.Status);
        Assert.True(rig.Printed.All(b => !HasUrl(b, PoolBase + "K7Q2M9XP0B")), "no fresh code for the copy");
        Assert.Equal("K7Q2M9XP0B", rig.Cfg.Current.CodePool.Single().Code, "the second code stays in the pool");
        Assert.True(rig.Calls("/receipt").All(b => b.Contains("K7Q2M9XP0A")), "both bind the first copy's code");
        Assert.True(!two.Status.Contains("لا يعمل"), two.Status);
        Assert.Equal(0, rig.Cfg.Current.VoidCodes.Count, "nothing to void");
    }

    /// <summary>WO-127: a text receipt in two jobs (header without a cut, body with it): one receipt, invoice and total from both.</summary>
    public static async Task TestTextReceiptInTwoJobsIsOneReceipt()
    {
        var rig = new Rig();
        var header = new List<byte> { 0x1B, 0x40 };
        header.AddRange(Encoding.ASCII.GetBytes("JAMRA RESTAURANT\nInvoice No: 10432\nCashier: Ali\n"));
        var body = new List<byte>(Encoding.ASCII.GetBytes("Burger 2 5.000\nCola 1.670\nGrand Total 6.670\nThank you\n"));
        body.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 });
        var first = rig.Agent.ProcessJobAsync(header.ToArray(), 5, 1, printer: "POS-80");
        await Task.Delay(500);
        Assert.Equal(0, rig.Calls("/receipt").Count, "the header alone is held");
        var second = rig.Agent.ProcessJobAsync(body.ToArray(), 5, 2, printer: "POS-80");
        var recs = await Within(Task.WhenAll(first, second));
        Assert.True(ReferenceEquals(recs[0], recs[1]), "one record");
        Assert.True(recs[0].QrPrinted, recs[0].Status);
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("10432", doc.RootElement.GetProperty("invoiceNo").GetString(), "invoice from the header");
        Assert.Equal("6.670", doc.RootElement.GetProperty("amount").GetString(), "total from the body");
    }

    /// <summary>WO-127: an uncut text receipt whose total is read is complete: QR at once; an ESC @ kitchen ticket after it changes nothing.</summary>
    public static async Task TestUncutTextReceiptWithTotalNotHeld()
    {
        var (rig, forward) = LaneRig("K7Q2M9XP0A", "K7Q2M9XP0B");
        var receipt = new List<byte> { 0x1B, 0x40 };
        receipt.AddRange(Encoding.ASCII.GetBytes("JAMRA RESTAURANT\nInvoice No: 10432\nBurger 2 5.000\nCola 1.670\nGrand Total 6.670\n"));
        forward(1);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var rec = await Within(rig.Agent.ProcessJobAsync(receipt.ToArray(), 5, 1, printer: "POS-80"));
        Assert.True(sw.ElapsedMilliseconds < 2000, "not held: " + sw.ElapsedMilliseconds + " ms");
        Assert.True(rec.QrPrinted, rec.Status);
        Assert.Equal(1, rig.Printed.Count, "slip printed at once");
        var kitchen = new List<byte> { 0x1B, 0x40 };
        kitchen.AddRange(Encoding.ASCII.GetBytes("KITCHEN ORDER 17\nTable 4\n2 x Burger\n"));
        forward(2);
        var k = await Within(rig.Agent.ProcessJobAsync(kitchen.ToArray(), 5, 2, printer: "POS-80"));
        Assert.True(rec.QrPrinted && !k.QrPrinted, k.Status);
        Assert.Equal(1, rig.Printed.Count, "still one slip");
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("10432", doc.RootElement.GetProperty("invoiceNo").GetString(), "the receipt alone");
    }

    /// <summary>WO-105: two OCR reads agree on normalized values; an OCR label one letter off still matches.</summary>
    public static void TestOcrReadsCompareNormalized()
    {
        var a = new ExtractResult { InvoiceNo = "INV-20261126-00007", Total = 2.5m };
        var b = new ExtractResult { InvoiceNo = "\u200fINV-20261126-00007.", Total = 2.500m };
        Assert.True(ReceiptExtractor.SameRead(a, b), "trailing dot, RLM, 2.5 = 2.500");
        Assert.True(!ReceiptExtractor.SameRead(a, new ExtractResult { InvoiceNo = "INV-20261126-00001", Total = 2.5m }), "another invoice");
        Assert.True(!ReceiptExtractor.SameRead(a, new ExtractResult { InvoiceNo = "INV-20261126-00007" }), "a value only one read has");
        var page = new[] { "INV-20261126-00009 :# الفاتورة", "رقم الطلب: 9", "المجموع الفرعي 1.25", "الإجمالي د.ا 1.25", "المدفوع: 1.25" };
        var inv = ReceiptExtractor.LearnInvoice(page, 0)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(page, 2)!.Value.field;
        var other = new[] { "INV-20261126-00009 :# \u200fالفاثورة\u200e", "رقم الطلب: 9", "المجموعح الفرعي 1.25", "الإجمالي ددا 1.25", "المدفوع: 1.5" };
        var e = ReceiptExtractor.Extract(other, inv, tot, ocr: true);
        Assert.Equal("INV-20261126-00009", e.InvoiceNo, "invoice through the near label");
        Assert.Equal(1.25m, e.Total, "total from المجموع الفرعي");
        Assert.True(e.Confidence >= DeskAgent.MinConfidence, "learned confidence");
        var text = ReceiptExtractor.Extract(other, inv, tot, ocr: false);
        Assert.True(text.InvoiceConfidence < DeskAgent.MinConfidence, "text receipts keep the exact label");
    }

    /// <summary>WO-104: a large bold total the page read loses («الإجمالي 0 د.أ») is read again on its own line crop.</summary>
    public static async Task TestOcrTotalLineReadAgain()
    {
        var rig = new Rig();
        var lost = OcrReceipt.Select(l => l.StartsWith("الإجمالي") ? "الإجمالي 0 د.أ" : l).ToArray();
        rig.Ocr.Read = _ => lost;
        var asked = new List<string>();
        rig.Ocr.ReadLine = (crop, chars) => { asked.Add(chars); return chars.Contains('A') ? "10432" : "6.670"; };
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        // WO-139: the page's total line (its value lost) read on its own, then the invoice and total rows at 2x.
        Assert.Equal(3, asked.Count, "the lost total line, then the two rows: " + string.Join(" ", asked));
        Assert.True(rec.QrPrinted, "qr printed: " + rec.Status);
        using var doc = JsonDocument.Parse(rig.Calls("/receipt").Single());
        Assert.Equal("6.670", doc.RootElement.GetProperty("amount").GetString(), "amount from the line read");

        Assert.Equal("رقم الفاتورة: INV-71", ReceiptExtractor.MergeLineRead("رقم الفاتورة: INV-71", "Ixl INV-77 7", total: false), "a page token is kept");
        Assert.Equal("رقم الفاتورة: INV-777", ReceiptExtractor.MergeLineRead("رقم الفاتورة:", "Ixl INV-777 7", total: false), "a lost invoice taken from the line read");
        Assert.Equal("Thanks", ReceiptExtractor.MergeLineRead("Thanks", "77", total: false), "junk digits never become an invoice");
        Assert.Equal("Total 12.500", ReceiptExtractor.MergeLineRead("Total 12.500", "42.500", total: true), "a page amount is kept");
        Assert.Equal("Total 0 JOD", ReceiptExtractor.MergeLineRead("Total 0 JOD", "7", total: true), "no decimal amount: page kept");
    }

    public static async Task TestImageReceiptConfirmationThenRegisters()
    {
        var rig = new Rig(confirmed: false);
        rig.Ocr.Read = _ => OcrReceipt;
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.Equal(0, rig.Calls("/receipt").Count, "not before the owner confirms");
        var p = rig.Asked.Single();
        Assert.True(p.FromImage, "confirmation from OCR text");
        Assert.Equal("10432", p.InvoiceNo, "detected invoice");
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, p.InvoiceLine, p.TotalLine), "confirmed");
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(rec.QrPrinted, "registered after confirmation: " + rec.Status);
    }

    /// <summary>
    /// Al-Hunaini (Desk 2.5.18, Dec 2026): the invoice number is printed alone, with no label, above the item table's header,
    /// under a daily queue number (a white-on-black bar) and the cashier line. The lines exactly as the shop's «تأكيد الحقول»
    /// showed them (fixture values, no customer data). The owner picks «5683» and the total; later receipts register.
    /// </summary>
    static string[] Hunaini(string queue, string invoice, string total, string kind = "سفري", bool joined = false) =>
        new[] { "ed |", "download.jpg", "الهنيني", "11:27:55PM 12/11/2026", "الكاشير مسائي", queue }
            .Concat(kind.Length > 0 ? new[] { kind } : Array.Empty<string>())
            .Concat(joined ? new[] { invoice + " السلعة السعر الكمية المجموع" } : new[] { invoice, "السلعة السعر الكمية المجموع" })
            .Concat(new[] { "مياه صغير " + total + " 1.00 " + total, "المجموع " + total }).ToArray();

    public static async Task TestUnlabeledInvoiceAboveTableHeaderLearned()
    {
        var rig = new Rig(confirmed: false);
        var first = Hunaini("133", "5683", "0.25", kind: "");
        rig.Ocr.Read = _ => first;
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        var p = rig.Asked.Single();
        int inv = Array.IndexOf(first, "5683"), tot = Array.IndexOf(first, "المجموع 0.25");
        Assert.Equal(tot, p.TotalLine, "the total line is detected");
        Assert.Equal<string?>(null, ReceiptExtractor.InvoiceLineProblem(p.Lines, inv), "the window accepts the bare invoice line");
        Assert.Equal("5683", ReceiptExtractor.LearnInvoice(p.Lines, inv)!.Value.value, "and shows its value");
        // The queue number under the cashier line is another field's: never learned by «الكاشير».
        Assert.True(ReceiptExtractor.InvoiceLineProblem(p.Lines, Array.IndexOf(first, "133")) != null, "queue number refused");
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, inv, tot), "confirmed");
        Assert.True(rig.Cfg.Current.LearnedInvoice!.ValueAbove, "learned by the line under it");

        async Task<ReceiptRecord> Next(string[] lines) { rig.Ocr.Read = _ => lines; return await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1); }
        var rec = await Next(Hunaini("134", "5684", "1.350"));
        Assert.True(rec.QrPrinted, "later receipt registers: " + rec.Status);
        rec = await Next(Hunaini("135", "5685", "4.500", kind: "محلي", joined: true));
        Assert.True(rec.QrPrinted, "dine-in, the OCR joined the number to the header: " + rec.Status);
        var sent = rig.Calls("/receipt").Select(b => JsonDocument.Parse(b).RootElement.GetProperty("invoiceNo").GetString()).ToList();
        Assert.True(sent.SequenceEqual(new[] { "5684", "5685" }), "invoice numbers sent: " + string.Join(",", sent));
        // The invoice line lost by the OCR: the queue number right above the header is never taken for it.
        rec = await Next(Hunaini("136", "", "2.000", kind: "").Where(l => l.Length > 0).ToArray());
        Assert.True(!rec.QrPrinted && rig.Calls("/receipt").Count == 2, "no QR without the invoice number: " + rec.Status);
    }

    /// <summary>
    /// Al-Hunaini on 2.5.19 (Dec 2026): confirmed on a clean read of the table header, the next receipt's header came back
    /// with one word misread (Tesseract on the real layout: «السعر» read «pall»), so the learned anchor (the whole line
    /// within 3 letters) missed: total read, invoice «-», no QR. Most of the header's words now find it; the value rules stay.
    /// </summary>
    public static async Task TestUnlabeledInvoiceAnchorSurvivesMisreadHeaderWord()
    {
        var rig = new Rig(confirmed: false);
        var first = Hunaini("133", "5683", "0.25", kind: "");
        rig.Ocr.Read = _ => first;
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        var p = rig.Asked.Single();
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, Array.IndexOf(first, "5683"), Array.IndexOf(first, "المجموع 0.25")), "confirmed");

        // The receipt as read with the table header misread; joined: the OCR put the number on the header line.
        string[] Garbled(string queue, string invoice, string total, string header, bool joined = false) =>
            new[] { "ed |", "download.jpg", "الهنيني", "11:27:55PM 12/11/2026", "الكاشير مسائي", queue, "سفري" }
                .Concat(joined ? new[] { invoice + " " + header } : new[] { invoice, header })
                .Concat(new[] { "مياه صغير " + total + " 1.00 " + total, "المجموع " + total }).Where(l => l.Length > 0).ToArray();
        async Task<ReceiptRecord> Next(string[] lines) { rig.Ocr.Read = _ => lines; return await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1); }

        var rec = await Next(Garbled("134", "5684", "1.150", "السلعة pall الكمية المجموع"));
        Assert.True(rec.QrPrinted, "one header word misread, number on its own line: " + rec.Status);
        rec = await Next(Garbled("135", "5685", "2.500", "لسلعة السعر الكميه المجموحع", joined: true));
        Assert.True(rec.QrPrinted, "header letters off and the number joined to it: " + rec.Status);
        // Only two of the header's four words: not the anchor (never a guess).
        rec = await Next(Garbled("136", "5686", "3.000", "paul asLuwJl الكمية المجموع"));
        Assert.True(!rec.QrPrinted, "half the header is not the anchor: " + rec.Status);
        // The queue number right above a misread header, the invoice line lost: never taken (fewer digits).
        rec = await Next(Garbled("137", "", "2.000", "السلعة pall الكمية المجموع"));
        Assert.True(!rec.QrPrinted, "no QR without the invoice number: " + rec.Status);
        var sent = rig.Calls("/receipt").Select(b => JsonDocument.Parse(b).RootElement.GetProperty("invoiceNo").GetString()).ToList();
        Assert.True(sent.SequenceEqual(new[] { "5684", "5685" }), "invoice numbers sent: " + string.Join(",", sent));
    }

    public static async Task TestUnlabeledInvoiceThreeWordAnchorNeedsAllWords()
    {
        var rig = new Rig(confirmed: false);
        string[] R(string invoice, string total, string header) =>
            new[] { "مطعم", "11:27:55PM 12/11/2026", "الكاشير مسائي", invoice, header, "مياه صغير " + total + " 1.00 " + total, "المجموع " + total };
        var first = R("5683", "0.25", "السلعة السعر المجموع");
        rig.Ocr.Read = _ => first;
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        var p = rig.Asked.Single();
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, Array.IndexOf(first, "5683"), Array.IndexOf(first, "المجموع 0.25")), "confirmed");
        rig.Ocr.Read = _ => R("5684", "1.150", "السلعة pall المجموع");
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(!rec.QrPrinted, "two of a three-word header is not the anchor: " + rec.Status);
        rig.Ocr.Read = _ => R("5685", "2.500", "السلعه السعر المجموع");
        rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(rec.QrPrinted, "all three words (one letter off) is the anchor: " + rec.Status);
    }

    public static async Task TestImageReceiptDoubtfulTotalNoQr()
    {
        var rig = new Rig();
        rig.Ocr.Read = _ => new[] { "مطعم جمرة", "رقم الفاتورة: 10432", "الإجمالي: 6670" };
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(!rec.QrPrinted && rig.Calls("/receipt").Count == 0, "no wrong QR: " + rec.Status);
        Assert.Equal(Problems.ImageUnreadable, rig.Cfg.Current.LastProblem, "problem shown");
        Assert.True(rig.ReportKinds.Contains("parse_failed"), "reported");
    }

    public static async Task TestImageReceiptWithoutOcrLanguage()
    {
        var rig = new Rig();
        rig.Ocr.Read = _ => null;
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(!rec.QrPrinted && rig.Calls("/receipt").Count == 0, "no qr");
        Assert.Equal(Problems.OcrUnavailable, rig.Cfg.Current.LastProblem, "says what is missing");
        Assert.True(OcrLanguages.InstallScript().Contains("Language.OCR~~~ar-SA~0.0.1.0") && OcrLanguages.InstallScript().Contains("Add-WindowsCapability"), "installer adds Arabic OCR");
    }

    // ---------- 6. unknown formats ----------

    public static async Task TestUnknownFormatReportedOncePerFormatPerDay()
    {
        var rig = new Rig();
        for (int i = 0; i < 3; i++)
        {
            var rec = await rig.Agent.ProcessJobAsync(Receipts.Garbage(5), 5, 1);
            Assert.True(!rec.QrPrinted && rec.Kind == ReceiptKind.Unknown, "unknown, no qr");
        }
        Assert.Equal(1, rig.ReportKinds.Count(k => k == "unknown_format"), "one report for three receipts");
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nInvoice No 5 Total 3.000 lots of text here to pass the length\n");
        await rig.Agent.ProcessJobAsync(pdf, 5, 1);
        await rig.Agent.ProcessJobAsync(pdf, 5, 1);
        Assert.Equal(2, rig.ReportKinds.Count(k => k == "unknown_format"), "a second format: one more report");
        Assert.True(rig.Calls("/report").Last().Contains("format pdf"), "the format is named");
        rig.Now = rig.Now.AddDays(1);
        await rig.Agent.ProcessJobAsync(Receipts.Garbage(5), 5, 1);
        Assert.Equal(3, rig.ReportKinds.Count(k => k == "unknown_format"), "again the next day");
        Assert.Equal(1, rig.Cfg.Current.TodayNotRegistered, "still counted as a receipt that did not register");
    }

    // ---------- WO-91: field audit ----------

    public static async Task TestTinyJobKeepsTheQrAndIsNotAnalysed()
    {
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => throw new AssertException("no fallback"));
        var jobs = new ConcurrentQueue<ForwardedJob>();
        server.JobForwarded += j => jobs.Enqueue(j);
        var a = Win("POS-80", FreePort());
        server.Start(a);
        try
        {
            Send(a.ListenPort, Encoding.ASCII.GetBytes("receipt A ........"));
            await Until(() => jobs.Count == 1, "receipt");
            Send(a.ListenPort, new byte[] { 0x1B, 0x70, 0x00, 0x19, 0xFA }); // ESC p: open the cash drawer
            await Until(() => q.To(DeskConfig.RawQueueFor("POS-80")).Count == 2, "drawer kick forwarded");
            await Task.Delay(100);
            Assert.Equal(1, jobs.Count, "the drawer kick is not a job");
            Assert.True(server.PrintIfCurrent(jobs.Single().Seq, Encoding.ASCII.GetBytes("QR A")), "the receipt's QR still prints");
        }
        finally { server.StopAll(); }
    }

    public static async Task TestShortUnknownJobIsNotAReceipt()
    {
        var rig = new Rig();
        var rec = await rig.Agent.ProcessJobAsync(new byte[] { 0x1B, 0x40, 0x1D, 0x72, 0x01, 0x10, 0x04, 0x01, 0x1B, 0x40, 0x0A, 0x0A, 0x0A, 0x0A, 0x1D, 0x56, 0x00 }, 5, 1);
        Assert.True(rec.NonReceipt && !rec.QrPrinted, "not a receipt: " + rec.Status);
        Assert.Equal(0, rig.Cfg.Current.TodayReceipts, "not counted");
        Assert.Equal(0, rig.ReportKinds.Count, "no report");
    }

    public static async Task TestSampleAndSlowReportsGoAfterTheSlip()
    {
        var rig = new Rig();
        rig.Cfg.Update(c => c.SamplesSent = 0);
        var order = new List<string>();
        rig.PrintIfCurrent = (_, _) => { lock (order) order.Add("slip"); return true; };
        var inner = rig.Http.Respond;
        rig.Http.Respond = (r, b) => { lock (order) order.Add(r.RequestUri!.AbsolutePath.EndsWith("/report") ? "report" : "receipt"); return inner(r, b); };
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Cp1256(Receipts.Arabic), 450, 1);
        Assert.True(rec.QrPrinted, "qr: " + rec.Status);
        int slip = order.IndexOf("slip"), firstReport = order.IndexOf("report");
        Assert.True(slip >= 0 && firstReport > slip, "slip before the sample and slow-forward reports: " + string.Join(",", order));
        Assert.True(rig.ReportKinds.Contains("sample") && rig.ReportKinds.Contains("slow_forward"), "both still sent");
    }

    public static async Task TestOcrLanguageChangeAsksAgain()
    {
        var rig = new Rig(confirmed: false);
        var reconfirm = 0;
        rig.Agent.ReconfirmNeeded += () => reconfirm++;
        rig.Ocr.Read = _ => OcrReceipt;
        rig.Ocr.LanguageTag = "en-US";
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        var p = rig.Asked.Single();
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, p.InvoiceLine, p.TotalLine), "confirmed under English OCR");
        Assert.Equal("en-US", rig.Cfg.Current.FieldsOcrLanguage, "language stored with the fields");
        Assert.True((await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1)).QrPrinted, "same language: registers");

        rig.Ocr.LanguageTag = "ar-SA"; // Arabic OCR arrived from Windows Update
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(!rec.QrPrinted && !rig.Cfg.Current.FieldsConfirmed, "fields dropped, no qr: " + rec.Status);
        Assert.Equal(1, reconfirm, "the owner is told");
        Assert.Equal(2, rig.Asked.Count, "the window opens on this receipt");
    }

    public static void TestPairCodeUsesTheServerAlphabet()
    {
        Assert.Equal<string?>(null, DeskAgent.PairCodeProblem(" ab3cd9 "), "case-insensitive, trimmed");
        Assert.True(DeskAgent.PairCodeProblem("AB1CD9") != null, "1 is not in the alphabet");
        Assert.True(DeskAgent.PairCodeProblem("ABCDE") != null, "length");
        Assert.True(DeskAgent.PairCodeProblem("شسيبلا")!.Contains("Alt+Shift"), "Arabic keyboard named");
    }

    public static void TestUnsupportedPrintersRefused()
    {
        Assert.True(new PrinterInfo("Microsoft Print to PDF", "PORTPROMPT:", "Microsoft Print To PDF").Unsupported != null, "pdf");
        Assert.True(new PrinterInfo("Microsoft XPS Document Writer", "XPSPort:", "Microsoft XPS Document Writer v4").Unsupported != null, "xps");
        Assert.True(new PrinterInfo("OneNote (Desktop)", "nul:", "Send to Microsoft OneNote 16 Driver").Unsupported != null, "onenote");
        Assert.True(new PrinterInfo("Fax", "SHRFAX:", "Microsoft Shared Fax Driver").Unsupported != null, "fax");
        Assert.True(new PrinterInfo(@"\\CASHIER2\POS-80", @"\\CASHIER2\POS-80", "POS Driver").Unsupported != null, "shared");
        var file = new PrinterInfo("Generic", "FILE:", "Generic / Text Only");
        Assert.True(file.Unsupported == null && file.FilePort, "FILE: allowed with a note");
        Assert.True(new PrinterInfo("POS-80", "USB001", "POS-80 Driver").Unsupported == null, "a receipt printer");

        var sh = new FakeShell();
        var store = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        try { new PrinterSetup(sh, null).Install(store, new[] { "Microsoft Print to PDF" }, _ => true); throw new AssertException("install accepted a pdf printer"); }
        catch (SetupException ex) { Assert.True(ex.Arabic.Contains("لا تصلح"), "refused: " + ex.Arabic); }
        Assert.True(!sh.Scripts.Any(s => s.Contains(".Put()") && s.Contains("$p[0].PortName =")), "nothing moved");
    }

    public static void TestDeletedPrinterIsNothingToRestore()
    {
        var sh = new MultiShell();
        sh.Override = s => s == PrinterSetup.GetPortScript("Gone") ? new ShellResult(1, "", "not found")
            : s.Contains("'missing'") && s.Contains("'Gone'") ? new ShellResult(0, "missing", "") : null;
        var setup = new PrinterSetup(sh, null);
        Assert.True(!setup.Restore(new PrinterRoute { PrinterName = "Gone", OriginalPort = "USB002", ListenPort = 9100 }), "deleted: no throw");
        sh.Override = s => s == PrinterSetup.GetPortScript("Gone") ? new ShellResult(1, "", "rpc error") : null;
        try { setup.Restore(new PrinterRoute { PrinterName = "Gone", OriginalPort = "USB002", ListenPort = 9100 }); throw new AssertException("unreadable port accepted"); }
        catch (SetupException) { }
    }

    public static void TestStoppedSpoolerIsNotAMissingPrinter()
    {
        var sh = new MultiShell();
        string spooler = "Running";
        sh.Override = s => s == PrinterSetup.GetPortScript("POS-80") ? new ShellResult(1, "", "spooler not running")
            : s.StartsWith("if ((Get-Service") ? new ShellResult(0, spooler == "Running" ? "missing" : "spooler", "") : null;
        Assert.True(PrinterSetup.MissingScript("POS-80").Contains("Get-Service -Name Spooler") && PrinterSetup.MissingScript("POS-80").Contains("-ErrorAction Stop"), "script checks the spooler");
        var setup = new PrinterSetup(sh, null);
        var route = new PrinterRoute { PrinterName = "POS-80", OriginalPort = "USB001", ListenPort = 9100 };
        spooler = "Stopped";
        try { setup.Restore(route); throw new AssertException("a stopped spooler counted as a deleted printer"); }
        catch (SetupException) { }
        Assert.True(!setup.SkippedMissing, "nothing skipped");
        spooler = "Running";
        Assert.True(!setup.Restore(route) && setup.SkippedMissing, "deleted while the spooler runs: skipped, and said so");
    }

    public static async Task TestPrinterCommandKeepsThePreviousQrPending()
    {
        var q = new FakeQueue();
        var server = new PassThroughServer(q, new RollingLog(Tmp.Dir()), (_, _) => throw new AssertException("no fallback"));
        var jobs = new ConcurrentQueue<ForwardedJob>();
        server.JobForwarded += j => jobs.Enqueue(j);
        var a = Win("POS-80", FreePort());
        server.Start(a);
        try
        {
            Send(a.ListenPort, Encoding.ASCII.GetBytes("receipt A ........"));
            await Until(() => jobs.Count == 1, "receipt");
            var ja = jobs.Single();
            // 20 bytes of commands (init, status, feed, cut): 16 or more, so it is a job until analysed.
            var cmd = new byte[] { 0x1B, 0x40, 0x1D, 0x72, 0x01, 0x10, 0x04, 0x01, 0x1B, 0x40, 0x0A, 0x0A, 0x0A, 0x0A, 0x1D, 0x56, 0x00, 0x1B, 0x40, 0x0A };
            Send(a.ListenPort, cmd);
            await Until(() => jobs.Count == 2, "command job");
            var jc = jobs.Last();
            Assert.True(!server.PrintIfCurrent(ja.Seq, Encoding.ASCII.GetBytes("QR")), "before the analysis the receipt is not current");

            var rig = new Rig();
            bool released = false;
            var rec = await rig.Agent.ProcessJobAsync(jc.Data, 5, jc.Seq, printedNothing: () => { released = true; server.Release(jc.Seq, jc.PrevSeq); });
            Assert.True(rec.NonReceipt && released, "a printer command, released: " + rec.Status);
            Assert.True(server.PrintIfCurrent(ja.Seq, Encoding.ASCII.GetBytes("QR A")), "the previous receipt's QR still prints");

            bool kitchenReleased = false;
            var kitchen = await rig.Agent.ProcessJobAsync(Receipts.Cp1256(new[] { "طلب مطبخ", "شاورما عربي 2", "طاولة 4" }), 5, 99, printedNothing: () => kitchenReleased = true);
            Assert.True(kitchen.NonReceipt && !kitchenReleased, "a kitchen ticket printed paper: never released");
        }
        finally { server.StopAll(); }
    }

    public static async Task TestPreV122ImageFieldsAdoptTheCurrentOcrLanguage()
    {
        var rig = new Rig(confirmed: false);
        rig.Ocr.Read = _ => OcrReceipt;
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        var p = rig.Asked.Single();
        rig.Agent.ConfirmFields(p, p.InvoiceLine, p.TotalLine);
        Assert.True(rig.Cfg.Current.FieldsOcrLanguage == null, "no engine language known (a 1.2.1 config)");
        int reconfirm = 0;
        rig.Agent.ReconfirmNeeded += () => reconfirm++;
        rig.Ocr.LanguageTag = "ar-SA";
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.True(rec.QrPrinted && reconfirm == 0, "no forced reconfirm: " + rec.Status);
        Assert.Equal("ar-SA", rig.Cfg.Current.FieldsOcrLanguage, "language recorded on the first read");
        rig.Ocr.LanguageTag = "en-US";
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.Equal(1, reconfirm, "a later change still asks again");
    }

    // ---------- WO-118 ----------

    /// <summary>The POS prints two copies of one image receipt: the second takes no pool code, the first copy's code stands.</summary>
    public static async Task TestSecondCopyOfImageReceiptTakesNoPoolCode()
    {
        var rig = PoolRig(400, "K7Q2M9XP0A", "K7Q2M9XP0B");
        rig.Ocr.Read = _ => OcrReceipt;
        var first = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1, printer: "POS-80");
        rig.Now += TimeSpan.FromSeconds(5);
        var second = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 2, printer: "POS-80");
        Assert.True(first.QrPrinted && first.Registered, first.Status);
        Assert.True(rig.Printed.All(b => !HasUrl(b, PoolBase + "K7Q2M9XP0B")), "no fresh code for the copy");
        Assert.Equal("K7Q2M9XP0B", rig.Cfg.Current.CodePool.Single().Code, "the second code stays in the pool");
        Assert.True(rig.Calls("/receipt").All(b => b.Contains("K7Q2M9XP0A")), "both bind the first copy's code");
        Assert.True(!second.Status.Contains("لا يعمل"), second.Status);
        Assert.Equal(0, rig.Cfg.Current.VoidCodes.Count, "nothing to void");
        // Another printer, or after 60 s, is a new receipt.
        rig.Now += TimeSpan.FromSeconds(61);
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 3, printer: "POS-80");
        Assert.True(rig.Printed.Any(b => HasUrl(b, PoolBase + "K7Q2M9XP0B")), "later: an instant qr again");
    }

    /// <summary>An instant QR whose picture turns out unreadable (or not a receipt) is reported for voiding.</summary>
    public static async Task TestUnboundInstantCodeIsVoided()
    {
        var rig = PoolRig(400, "K7Q2M9XP0A", "K7Q2M9XP0B");
        rig.Ocr.Read = _ => new[] { "مطعم جمرة", "شكرا لزيارتكم" };
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1, printer: "POS-80");
        Assert.True(rec.QrPrinted == false && !rec.Registered, rec.Status);
        Assert.True(rig.Printed.Any(b => HasUrl(b, PoolBase + "K7Q2M9XP0A")), "the instant slip printed");
        Assert.Equal("K7Q2M9XP0A", rig.Cfg.Current.VoidCodes.Single(), "reported for voiding");
        Assert.Equal(0, rig.Calls("/receipt").Count, "never bound");
    }

    /// <summary>An instant QR on an amount out of range: the binding is still sent, so the server voids the code.</summary>
    public static async Task TestOutOfRangeInstantCodeIsSentForVoiding()
    {
        var rig = PoolRig(400, "K7Q2M9XP0A");
        rig.Ocr.Read = _ => new[] { "مطعم جمرة", "رقم الفاتورة: ١٠٤٣٢", "الإجمالي: 0.500 د.أ", "شكرا لزيارتكم" };
        rig.Http.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("/receipt")
            ? FakeHandler.Json(422, "{\"error\":\"OUT_OF_RANGE\"}") : new HttpResponseMessage(HttpStatusCode.NoContent);
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1, printer: "POS-80");
        Assert.True(rig.Calls("/receipt").Single().Contains("K7Q2M9XP0A"), "binding sent with the printed code");
        Assert.True(rec.Status.Contains("المبلغ خارج الحد"), rec.Status);
        Assert.Equal(0, rig.Cfg.Current.VoidCodes.Count, "the server voids it on its refusal");
    }

    // ---------- WO-135: installation and first-day failures ----------

    static (MultiShell sh, ConfigStore store, PrinterSetup setup) Installed(params string[] printers) => InstalledAt(Path.Combine(Tmp.Dir(), "config.json"), printers);

    static (MultiShell sh, ConfigStore store, PrinterSetup setup) InstalledAt(string path, params string[] printers)
    {
        var sh = new MultiShell();
        var store = new ConfigStore(path);
        var setup = new PrinterSetup(sh, null);
        setup.Install(store, printers, _ => true);
        return (sh, store, setup);
    }

    /// <summary>The printer was renamed while on its DAYMAN port: its old name answers «missing».</summary>
    static void Rename(MultiShell sh, string from, string to)
    {
        sh.Ports[to] = sh.Ports[from];
        sh.Ports.Remove(from);
        sh.Override = s => s == PrinterSetup.GetPortScript(from) ? new ShellResult(1, "", "printer not found")
            : s == PrinterSetup.MissingScript(from) ? new ShellResult(0, "missing", "") : null;
    }

    public static void TestRenamedPrinterIsRestoredByPort()
    {
        var (sh, store, setup) = Installed("POS-80");
        Rename(sh, "POS-80", "POS-80 (Copy 1)");
        setup.SkippedMissing = false;
        Assert.True(setup.Restore(store.Current), "restored by its port");
        Assert.Equal("USB001", sh.Ports["POS-80 (Copy 1)"], "back on its original port");
        Assert.Equal("POS-80 (Copy 1)", store.Current.Printers[0].PrinterName, "the route takes the new name");
        Assert.True(!setup.SkippedMissing, "not a deleted printer");

        // The watchdog (nothing listening) and «إيقاف» find it the same way.
        var (sh2, store2, setup2) = Installed("POS-80");
        Rename(sh2, "POS-80", "Receipt");
        Assert.True(Watchdog.Run(store2.Current, setup2, _ => false, new RollingLog(Tmp.Dir())), "watchdog restored it");
        Assert.Equal("USB001", sh2.Ports["Receipt"], "watchdog: original port");
        var path3 = Path.Combine(Tmp.Dir(), "config.json");
        var (sh3, store3, setup3) = InstalledAt(path3, "POS-80");
        Rename(sh3, "POS-80", "Receipt");
        setup3.Uninstall(store3);
        Assert.Equal("USB001", sh3.Ports["Receipt"], "uninstall: original port");
        Assert.True(!store3.Current.Active, "uninstalled");
        Assert.Equal("Receipt", new ConfigStore(path3).Current.Printers[0].PrinterName, "the new name saved");
    }

    public static void TestDeletedPrinterWithNothingOnItsPortIsStillSkipped()
    {
        var (sh, store, setup) = Installed("POS-80");
        sh.Ports.Remove("POS-80");
        sh.Override = s => s == PrinterSetup.GetPortScript("POS-80") ? new ShellResult(1, "", "printer not found")
            : s == PrinterSetup.MissingScript("POS-80") ? new ShellResult(0, "missing", "") : null;
        setup.SkippedMissing = false;
        Assert.True(!setup.Restore(store.Current), "nothing to restore");
        Assert.True(setup.SkippedMissing, "said so (the watchdog keeps watching)");
        Assert.Equal("POS-80", store.Current.Printers[0].PrinterName, "name kept");
    }

    public static void TestWatchdogTaskRestoresWithoutTheExe()
    {
        const string exe = @"C:\Program Files\DaymanDesk\DaymanDesk.exe";
        var xml = ScheduledTasks.WatchdogXml(exe, new DateTime(2026, 12, 11, 9, 0, 0));
        int orphan = xml.IndexOf("<Command>cmd.exe</Command>", StringComparison.Ordinal);
        int watchdog = xml.IndexOf("<Arguments>--watchdog</Arguments>", StringComparison.Ordinal);
        Assert.True(orphan > 0 && watchdog > orphan, "the cmd action runs first, then the exe");
        var args = ScheduledTasks.OrphanRestoreArgs(exe);
        Assert.True(args.StartsWith("/c if not exist \"" + exe + "\" powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ", StringComparison.Ordinal), args);
        Assert.True(xml.Contains("<Arguments>/c if not exist &quot;" + exe + "&quot; powershell.exe"), "escaped in the XML");
        var script = Encoding.Unicode.GetString(Convert.FromBase64String(args.Substring(args.LastIndexOf(' ') + 1)));
        Assert.Equal(ScheduledTasks.OrphanRestoreScript + "\n" + ScheduledTasks.KeptJobsScript, script, "encoded script");
        foreach (var part in new[] { "Get-WmiObject Win32_Printer", "$p.PortName -like 'DAYMAN_*'", "'Dayman Raw (' + $p.Name + ')'", "StartsWith($n, [StringComparison]::Ordinal)",
                     "$p.PortName = $raw[0].PortName; [void]$p.Put()", "$p.KeepPrintedJobs = $false", "['listened']" })
            Assert.True(script.Contains(part), "script: " + part);
        Assert.True(args.Length < 7500, "cmd.exe takes 8191 characters: " + args.Length);
        // Both raw queue names (1.0 and now) start with what the script looks for.
        Assert.True(DeskConfig.RawQueueFor("POS-80").StartsWith("Dayman Raw (POS-80)", StringComparison.Ordinal), "raw queue name");
        Assert.True(ScheduledTasks.WatchdogScript(exe).Contains("powershell.exe -NoProfile"), "in the created task");
        Assert.True(!ScheduledTasks.TrayXml(exe, @"PC\ali").Contains("cmd.exe"), "the tray task runs only the exe");
    }

    public static void TestPortDriftBecomesTheOriginalPort()
    {
        var (sh, store, setup) = Installed("POS-80", "Bar");
        var c = store.Current;
        sh.Ports["POS-80"] = "USB002"; // re-plugged: Windows moved the queue
        sh.Ports["Bar"] = "IP_192.168.1.51"; // the printer got a new address
        var changes = new List<string>();
        Assert.True(setup.Assign(c, _ => true, (r, ch) => changes.Add(r.PrinterName + ": " + ch)), "assigned");
        Assert.Equal("DAYMAN_9100", sh.Ports["POS-80"], "back on its dayman port");
        Assert.Equal("USB002", c.Printers.Single(r => r.PrinterName == "POS-80").OriginalPort, "new original port");
        Assert.Equal("USB002", sh.Ports[DeskConfig.RawQueueFor("POS-80")], "raw queue moved to it");
        var bar = c.Printers.Single(r => r.PrinterName == "Bar");
        Assert.Equal("IP_192.168.1.51", bar.OriginalPort, "bar's new port");
        Assert.Equal<string?>(null, bar.DirectHost, "the old direct address is dropped: forward via the raw queue");
        Assert.True(changes.SequenceEqual(new[] { "POS-80: USB001 -> USB002", "Bar: IP_192.168.1.50 -> IP_192.168.1.51" }), string.Join("; ", changes));

        // Moved back to its own original port: assigned again, nothing else changes.
        changes.Clear();
        sh.Ports["POS-80"] = "USB002";
        Assert.True(setup.Assign(c, _ => true, (r, ch) => changes.Add(ch)), "assigned again");
        Assert.True(changes.Count == 0, "no drift");
        Assert.True(!setup.Assign(c, _ => true, (r, ch) => changes.Add(ch)), "nothing to do");

        // A restore afterwards uses the new original port.
        setup.Uninstall(store);
        Assert.Equal("USB002", sh.Ports["POS-80"], "restored to the new port");
    }

    public static void TestWrongClockIsNamed()
    {
        var build = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.True(DeskAgent.BuildDate != null, "the build day is in the assembly");
        Assert.Equal("01.01.2020", DeskAgent.WrongClock(new DateTimeOffset(2020, 1, 1, 10, 0, 0, TimeSpan.FromHours(3)), build), "before the build");
        Assert.Equal<string?>(null, DeskAgent.WrongClock(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero), build), "plausible");
        Assert.Equal<string?>(null, DeskAgent.WrongClock(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero), build), "a day of slack");
        Assert.Equal<string?>(null, DeskAgent.WrongClock(new DateTimeOffset(2028, 1, 1, 0, 0, 0, TimeSpan.Zero), build), "later is never claimed (an old build)");
        Assert.Equal<string?>(null, DeskAgent.WrongClock(new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), null), "no build day: never claimed");
        Assert.True(Problems.Describe(Problems.ClockWrong, "01.01.2020").StartsWith("تاريخ الجهاز خاطئ (01.01.2020). صحّح التاريخ والساعة من Windows"), "arabic");
        // With a correct clock a network failure is still «no connection».
        Assert.True(DeskAgent.PairError(new ApiResult<PairResponse> { Error = "NETWORK" }).StartsWith("لا يوجد اتصال"), "offline");
    }

    public static void TestSetupFailureNamesTheAntivirus()
    {
        Assert.True(PrinterSetup.AntivirusScript.Contains(@"root\SecurityCenter2") && PrinterSetup.AntivirusScript.Contains("AntiVirusProduct"), "wmi query");
        var hint = PrinterSetup.AntivirusHint("Kaspersky Endpoint Security");
        Assert.True(hint.Contains("(Kaspersky Endpoint Security)") && hint.Contains(@"C:\Program Files\DaymanDesk") && hint.Contains(@"C:\ProgramData\DaymanDesk"), hint);
        Assert.True(!PrinterSetup.AntivirusHint(null).Contains("("), "unnamed");

        var sh = new FakeShell();
        sh.Override = s => s == PrinterSetup.AntivirusScript ? new ShellResult(0, "ESET Security\n", "")
            : s.Contains("Win32_TCPIPPrinterPort'") ? new ShellResult(1, "", "access denied") : null;
        try { new PrinterSetup(sh, null).Install(new ConfigStore(Path.Combine(Tmp.Dir(), "config.json")), new[] { "POS-80" }, _ => true); throw new AssertException("no failure"); }
        catch (SetupException ex) { Assert.True(ex.Arabic.Contains("9100") && ex.Arabic.Contains("(ESET Security)") && ex.Arabic.Contains(@"C:\ProgramData\DaymanDesk"), ex.Arabic); }
        Assert.Equal("USB001", sh.Port, "rolled back");

        var ocr = Problems.Describe(Problems.OcrUnavailable, "تعذّر تحميل ملفات قراءة الصور (x). " + hint);
        Assert.True(ocr.Contains("لا تعمل على هذا الجهاز") && ocr.Contains("Kaspersky"), "ocr failure and hint in «آخر مشكلة»");
    }

    public static async Task TestOcrFailureGoesToTheProblem()
    {
        var rig = new Rig();
        rig.Ocr.Read = _ => null;
        rig.Ocr.Failure = "تعذّر تحميل ملفات قراءة الصور (tesseract50.dll). إن كان برنامج الحماية يمنع دايماً ديسك";
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        Assert.Equal(Problems.OcrUnavailable, rig.Cfg.Current.LastProblem, "problem");
        Assert.True(Problems.Describe(rig.Cfg.Current.LastProblem, rig.Cfg.Current.LastProblemDetail).Contains("tesseract50.dll"), "with why");
    }

    public static async Task TestLongProblemTextStaysUnderTheServerCap()
    {
        var rig = new Rig();
        var detail = "تعذّر تحميل ملفات قراءة الصور (DllNotFoundException). " + PrinterSetup.AntivirusHint("Kaspersky Endpoint Security for Windows, Windows Defender");
        rig.Agent.SetProblem(Problems.OcrUnavailable, detail);
        Assert.True(Problems.Describe(Problems.OcrUnavailable, detail).Length > 300, "a long problem");
        rig.Http.Respond = (_, _) => FakeHandler.Json(200, "{}");
        await rig.Agent.HeartbeatAsync();
        var text = JsonDocument.Parse(rig.Calls("/heartbeat").Last()).RootElement.GetProperty("lastProblemText").GetString()!;
        Assert.True(text.Length <= 400, "lastProblemText " + text.Length + " chars (server max 400)");
        // The real OCR failure (type name only) with the hint fits whole.
        Assert.True(Problems.Describe(Problems.OcrUnavailable, "تعذّر تحميل ملفات قراءة الصور (DllNotFoundException). " + PrinterSetup.AntivirusHint("ESET Security")).Length <= 400, "fits");
    }

    public static void TestNetworkAddressChange()
    {
        var n = new NetworkSettings { Enabled = true, PrinterHost = "192.168.1.60", PcAddress = "192.168.1.20" };
        Assert.Equal<string?>(null, n.AddressMoved(new[] { "10.0.0.4", "192.168.1.20" }), "still has it");
        Assert.Equal("192.168.1.20|192.168.1.33", n.AddressMoved(new[] { "192.168.1.33" }), "moved");
        Assert.Equal<string?>(null, n.AddressMoved(Array.Empty<string>()), "no network: not claimed");
        n.Enabled = false;
        Assert.Equal<string?>(null, n.AddressMoved(new[] { "192.168.1.33" }), "off");
        Assert.Equal("تغيّر عنوان هذا الجهاز من 192.168.1.20 إلى 192.168.1.33. غيّر عنوان الطابعة في جهاز الكاشير إلى 192.168.1.33.",
            Problems.Describe(Problems.AddressChanged, "192.168.1.20|192.168.1.33"), "arabic");
    }

    public static void TestTakenPortTriesTheNextTen()
    {
        var sh = new FakeShell();
        var setup = new PrinterSetup(sh, null);
        var route = new PrinterRoute { PrinterName = "POS-80", ListenPort = 9100 };
        var tried = new List<int>();
        Assert.True(setup.Listen(route, new[] { 9101 }, r => { tried.Add(r.ListenPort); return r.ListenPort == 9102; }), "found one");
        Assert.True(tried.SequenceEqual(new[] { 9100, 9102 }), "9101 belongs to another route: " + string.Join(",", tried));
        Assert.Equal(9102, route.ListenPort, "route moved");
        Assert.True(sh.Scripts.Contains(PrinterSetup.AddTcpPortScript("DAYMAN_9102", 9102)) && !sh.Scripts.Any(s => s.Contains("'DAYMAN_9101'")), "its port created");

        tried.Clear();
        var r2 = new PrinterRoute { PrinterName = "POS-80", ListenPort = 9100 };
        Assert.True(!setup.Listen(r2, Array.Empty<int>(), r => { tried.Add(r.ListenPort); return false; }), "all taken");
        Assert.Equal(11, tried.Count, "9100 and the next 10");
        Assert.Equal(9100, r2.ListenPort, "port kept");

        // At «تشغيل»: 9100 taken by another program, the printer goes to DAYMAN_9101.
        var path = Path.Combine(Tmp.Dir(), "config.json");
        var store = new ConfigStore(path);
        new PrinterSetup(sh, null).Install(store, new[] { "POS-80" }, r => r.ListenPort != 9100);
        Assert.Equal("DAYMAN_9101", sh.Port, "printer on the free port");
        Assert.Equal(9101, store.Current.Printers[0].ListenPort, "saved");
        Assert.Equal(9101, new ConfigStore(path).Current.Printers[0].ListenPort, "on disk");
    }

    // ---- WO-138: no wrong value sent (bench DANGERs) and a safer «تأكيد الحقول» ----

    static MonoBitmap SmallPrint()
    {
        var m = new MonoBitmap(576, 200);
        for (int top = 5; top + 10 < 200; top += 18)
            for (int y = top; y < top + 10; y++) for (int x = 100; x < 400; x += 3) m.Pixels[y * 576 + x] = 1;
        return m;
    }

    /// <summary>WO-138: small print misread one invoice digit the same way twice (3094 -> 3004): its own line read decides.</summary>
    public static async Task TestSmallPrintInvoiceLineReadMustAgree()
    {
        var page = new[] { "رقم الفاتورة 3004", "المجموع الكلي 3.50" };
        foreach (var (line, agree) in new[] { ("3094", false), ((string?)null, false), ("3004", true) })
        {
            var ocr = new FakeOcr { Read = _ => page, ReadLine = (_, chars) => chars.Contains('A') ? line : "3.50" };
            var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, SmallPrint(), null, null);
            bool same = ReceiptExtractor.SameRead(ReceiptExtractor.Extract(first!, ocr: true), ReceiptExtractor.Extract(second!, ocr: true));
            Assert.Equal(agree, same, "line read " + (line ?? "none"));
        }
    }

    /// <summary>WO-138, OCR: an invoice number with fewer digits than every recent one is a lost digit (2742 read 274).</summary>
    public static void TestInvoiceWithFewerDigitsThanRecentRefused()
    {
        string[] Lines(string inv) => new[] { "رقم الفاتورة: " + inv, "المجموع: 0.600" };
        bool Far(string inv, params string[] recent) => ReceiptExtractor.Extract(Lines(inv), ocr: true, recentInvoices: recent).InvoiceFar;
        bool Ok(string inv, params string[] recent) => ReceiptExtractor.Extract(Lines(inv), ocr: true, recentInvoices: recent).InvoiceConfidence >= DeskAgent.MinConfidence;
        var recent = new[] { "2740", "2741" };
        var e = ReceiptExtractor.Extract(Lines("274"), ocr: true, recentInvoices: recent);
        Assert.True(e.InvoiceConfidence < DeskAgent.MinConfidence && e.InvoiceFar, "a lost digit is refused (and remembered)");
        Assert.True(Ok("2742", recent), "the next number passes");
        Assert.True(Ok("02742", recent), "a leading zero is no digit lost");
        // A daily order number that resets: one receipt refused, then the remembered one lets the day go on.
        Assert.True(Far("1", "98", "99"), "reset refused once");
        Assert.True(Ok("2", "98", "99", "1"), "then accepted");
        // A digit misread the same way in every read (3094 read 3004): below every recent number of its length, close.
        Assert.True(Far("3004", "3088", "3092", "3093"), "3094 read 3004 after 3093");
        Assert.True(Ok("3093", "3092", "3093"), "a second copy");
        Assert.True(Ok("3094", "3092", "3093", "3095"), "a table paid after a later takeaway");
        Assert.True(Ok("3088", "3088", "3090", "3092", "3093"), "a reprint of an older invoice");
        // Long (date-embedded) numbers keep no check.
        Assert.True(Ok("202612110001", "202612100457"), "long numbers");
    }

    /// <summary>WO-138: the fewer-digits and misread-below rules are OCR only; a text receipt has no digit misreads.</summary>
    public static void TestTextReceiptNeverRefusedAsMisread()
    {
        string[] Lines(string inv) => new[] { "رقم الفاتورة: " + inv, "المجموع: 0.600" };
        foreach (var (inv, recent) in new[] { ("274", new[] { "2740", "2741" }), ("3004", new[] { "3092", "3093" }), ("1", new[] { "98", "99" }) })
            Assert.True(ReceiptExtractor.Extract(Lines(inv), recentInvoices: recent).InvoiceConfidence >= DeskAgent.MinConfidence, "text " + inv);
        Assert.True(ReceiptExtractor.Extract(Lines("90000"), recentInvoices: new[] { "3093" }).InvoiceFar, "a far jump still is (WO-129)");
    }

    /// <summary>WO-138, OCR: two tills with close counters on ONE printer route interleave freely.</summary>
    public static void TestCloseInterleavedSeriesOnOnePrinter()
    {
        var seen = new List<string> { "3049", "3019" };
        foreach (var inv in new[] { "3050", "3020", "3051", "3021", "3052", "3022", "3053" })
        {
            var e = ReceiptExtractor.Extract(new[] { "رقم الفاتورة: " + inv, "المجموع: 1.250" }, ocr: true, recentInvoices: seen.ToArray());
            Assert.True(e.InvoiceConfidence >= DeskAgent.MinConfidence && !e.InvoiceFar, inv + " after " + string.Join(",", seen));
            seen.Add(inv);
        }
    }

    /// <summary>
    /// WO-138: two tills with their own counters. On one printer, series far apart (5683.., 8120..) interleave freely; on two
    /// printers, even close series (5683.., 5900..) do, as each printer route keeps its own recent numbers.
    /// </summary>
    public static async Task TestTwoTillSeriesBothRegister()
    {
        Assert.True(ReceiptExtractor.Extract(new[] { "رقم الفاتورة: 5684", "المجموع: 1.000" }, recentInvoices: new[] { "5683", "8120" }).InvoiceConfidence >= DeskAgent.MinConfidence, "another series is no misread");
        string[] R(string inv, string total) => new[] { "مطعم الوادي", "رقم الفاتورة: " + inv, "شاورما 1 " + total, "المجموع: " + total };
        foreach (var (series, printers) in new[] { (new[] { "5683", "8120", "5684", "8121", "5685", "8122" }, new[] { "POS" }),
                                                   (new[] { "5683", "5900", "5684", "5901", "5685", "5902" }, new[] { "A", "B" }) })
        {
            var rig = new Rig(confirmed: false);
            await rig.Agent.ProcessJobAsync(Receipts.Utf8(R(series[0], "1.000")), 5, 1, printer: printers[0]);
            Assert.Equal<string?>(null, rig.Agent.ConfirmFields(rig.Asked.Single(), 1, 3), "confirmed");
            for (int i = 1; i < series.Length; i++)
            {
                rig.Now = rig.Now.AddMinutes(2);
                var rec = await rig.Agent.ProcessJobAsync(Receipts.Utf8(R(series[i], $"{i}.250")), 5, i + 1, printer: printers[i % printers.Length]);
                Assert.True(rec.QrPrinted, $"{series[i]} on {printers[i % printers.Length]}: {rec.Status}");
            }
        }
    }

    /// <summary>WO-138: «تأكيد الحقول» never learns the change, the payment, a subtotal or a tax line as the total.</summary>
    public static async Task TestConfirmRefusesChangePaidSubtotalTaxAsTotal()
    {
        var lines = new[]
        {
            "مطعم الوادي", "رقم الفاتورة: 1001", "المجموع الفرعي: 4.310", "الضريبة 16%: 0.690", "الإجمالي شامل الضريبة: 5.000",
            "نقداً: 10.000", "الباقي: 5.000", "المدفوع: 10.000", "Cash Tendered 10.000", "الياقي 5.000", "المبلغ", "5.000",
        };
        foreach (var bad in new[] { 2, 3, 5, 6, 7, 8, 9 })
            Assert.True(ReceiptExtractor.TotalLineProblem(lines, bad)?.Contains("ليس المجموع النهائي") == true, "refused: " + lines[bad]);
        Assert.Equal<string?>(null, ReceiptExtractor.TotalLineProblem(lines, 4), "a tax-inclusive total is the total");
        Assert.Equal<string?>(null, ReceiptExtractor.TotalLineProblem(lines, 11), "an amount under its label");
        Assert.True(ReceiptExtractor.TotalLineProblem(new[] { "رقم الفاتورة: 1", "الباقي", "5.000" }, 2) != null, "the label above counts");

        var rig = new Rig(confirmed: false);
        await rig.Agent.ProcessJobAsync(Receipts.Utf8(lines), 5, 1);
        var p = rig.Asked.Single();
        Assert.True(rig.Agent.ConfirmFields(p, 1, Array.IndexOf(p.Lines.ToArray(), "الباقي: 5.000"))?.Contains("ليس المجموع النهائي") == true, "ConfirmFields refuses it");
        Assert.True(!rig.Cfg.Current.FieldsConfirmed, "nothing stored");
    }

    /// <summary>WO-138: a bare number whose labelled copy is on the receipt is not the line to learn.</summary>
    public static void TestConfirmRefusesBareCopyOfLabelledInvoice()
    {
        var lines = new[] { "مطعم الوادي", "رقم الفاتورة: 5683", "5683", "المجموع 1.000" };
        Assert.True(ReceiptExtractor.InvoiceLineProblem(lines, 2)?.Contains("مطبوع مع عنوانه") == true, "bare copy refused");
        Assert.Equal<string?>(null, ReceiptExtractor.InvoiceLineProblem(lines, 1), "the labelled line is accepted");
        Assert.Equal<string?>(null, ReceiptExtractor.InvoiceLineProblem(new[] { "رقم الفاتورة:", "5683", "المجموع 1.000" }, 1), "value under its label");
    }

    /// <summary>WO-138: an invoice number printed on the date line with its own label is learned and found again.</summary>
    public static async Task TestLabelledInvoiceOnDateLine()
    {
        string[] R(string date, string time, string inv, string total) =>
            new[] { "مطعم الوادي", $"التاريخ: {date} {time}  رقم الفاتورة: {inv}", "شاورما 1 " + total, "المجموع: " + total };
        var rig = new Rig(confirmed: false);
        await rig.Agent.ProcessJobAsync(Receipts.Utf8(R("11/12/2026", "09:07", "1234", "5.000")), 5, 1);
        var p = rig.Asked.Single();
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, 1, 3), "confirmed");
        rig.Now = rig.Now.AddMinutes(5);
        var rec = await rig.Agent.ProcessJobAsync(Receipts.Utf8(R("12/12/2026", "21:45", "1240", "7.250")), 5, 2);
        Assert.True(rec.QrPrinted, "registers: " + rec.Status);
        Assert.Equal("1240", JsonDocument.Parse(rig.Calls("/receipt").Single()).RootElement.GetProperty("invoiceNo").GetString(), "the invoice, not the date");
    }

    /// <summary>
    /// WO-138: the pilot shop's labels as one OCR read misspelled them («الفاثورة», «الإجمالي 1.15 د.ا») are stored as printed
    /// and without the currency; later receipts read correctly still register.
    /// </summary>
    public static async Task TestOcrConfirmationStoresCanonicalLabels()
    {
        Assert.Equal("الفاتوره", ReceiptExtractor.CanonicalLabel("الفاثوره", total: false), "invoice label");
        Assert.Equal("الاجمالي", ReceiptExtractor.CanonicalLabel("الاجمالي د ا", total: true), "total label");
        Assert.Equal("رقم الطلب", ReceiptExtractor.CanonicalLabel("رقم الطلب", total: false), "a label as printed is kept");
        string[] R(string label, string inv, string total, string cur) => new[]
        {
            "فاتورة", "FIRE", $"INV-20261211-{inv} :# {label}", "رقم الطلب: " + int.Parse(inv), "التاريخ: 2026/12/11",
            $"Fries 1 {total} {total}", "المجموع الفرعي " + total, $"الإجمالي {total} {cur}", "المدفوع: " + total,
        };
        var rig = new Rig(confirmed: false);
        var first = R("الفاثورة", "00008", "1.15", "د.ا");
        rig.Ocr.Read = _ => first;
        await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 1);
        var p = rig.Asked.Single();
        Assert.Equal<string?>(null, rig.Agent.ConfirmFields(p, 2, 7), "confirmed");
        Assert.Equal("الفاتوره", rig.Cfg.Current.LearnedInvoice!.Label, "invoice label as printed");
        Assert.Equal("الاجمالي", rig.Cfg.Current.LearnedTotal!.Label, "total label without the currency");
        foreach (var (inv, total, cur) in new[] { ("00009", "2.50", "د.ا"), ("00010", "1.25", "دءا") })
        {
            rig.Now = rig.Now.AddMinutes(5);
            var lines = R("الفاتورة", inv, total, cur);
            rig.Ocr.Read = _ => lines;
            var rec = await rig.Agent.ProcessJobAsync(Receipts.Raster(), 5, 2);
            Assert.True(rec.QrPrinted && rec.InvoiceNo == "INV-20261211-" + inv && rec.Total == decimal.Parse(total), $"{inv}: {rec.Status}");
        }
    }

    // ---------- WO-139: rows from word boxes, row re-reads (2 of 3), block read, labels 2 letters off ----------

    /// <summary>WO-139: an OCR that reads the page as given lines (with their boxes) and a row crop as the given row.</summary>
    sealed class BoxOcr : IOcr
    {
        public Func<MonoBitmap, IReadOnlyList<OcrLine>?> Page = _ => null;
        public Func<MonoBitmap, IReadOnlyList<OcrLine>?> Block = _ => null;
        public Func<MonoBitmap, string, string?> Line = (_, _) => null;
        public int Pages, Blocks, Lines;
        public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image) { Pages++; return Task.FromResult(Page(image)); }
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) { Blocks++; return Task.FromResult(Block(image)); }
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) { Lines++; return Task.FromResult(Line(crop, allowedChars)); }
        public string? LanguageTag => "test";
        public string? Failure => null;
    }

    static OcrLine At(string text, int top, int left, int right) => new(text, top, top + 18, null, left, right);

    /// <summary>A 576 x 400 page with a few inked rows (normal print, not small).</summary>
    static MonoBitmap Page400()
    {
        var m = new MonoBitmap(576, 400);
        for (int top = 20; top + 24 < 400; top += 40)
            for (int y = top; y < top + 24; y++) for (int x = 100; x < 400; x += 3) m.Pixels[y * 576 + x] = 1;
        return m;
    }

    public static void TestJoinRowsPutsLabelAndValueBack()
    {
        // Tesseract read the labels (right) and the values (left) as two columns: one row again, label first (RTL).
        var split = new List<OcrLine>
        {
            At("رقم الفاتورة:", 100, 400, 560), At("التاريخ:", 140, 450, 560), At("المجموع:", 300, 460, 560),
            At("2067", 101, 20, 80), At("11/12/2026", 141, 20, 140), At("5.600", 299, 20, 90),
        };
        var rows = OcrText.JoinRows(split).Select(l => l.Text).ToList();
        Assert.Equal("رقم الفاتورة: 2067|التاريخ: 11/12/2026|المجموع: 5.600", string.Join("|", rows), "rows top to bottom");
        // An English row reads left to right.
        Assert.Equal("Total 5.600", OcrText.JoinRows(new[] { At("5.600", 10, 400, 500), At("Total", 11, 20, 100) }).Single().Text, "LTR row");
        // Lines that overlap by less than half their height are two rows; lines that share columns are two rows.
        Assert.Equal(2, OcrText.JoinRows(new[] { At("المجموع:", 100, 400, 560), At("5.600", 112, 20, 90) }).Count, "stacked lines");
        Assert.Equal(2, OcrText.JoinRows(new[] { At("المجموع:", 100, 300, 560), At("5.600", 102, 200, 320) }).Count, "overlapping columns");
        // A reader without boxes: the lines as they came.
        var plain = new[] { new OcrLine("b", 50, 60), new OcrLine("a", 10, 20) };
        Assert.Equal("b|a", string.Join("|", OcrText.JoinRows(plain).Select(l => l.Text)), "no boxes: unchanged");
    }

    public static async Task TestSplitColumnsReadAsRowsRegister()
    {
        // The page read splits every row; the invoice and the total are found on the rows put back together, and the
        // rows read again (2x, digits only) give the same values: both reads agree.
        var ocr = new BoxOcr
        {
            Page = m => m.Height == 400 ? new List<OcrLine>
            {
                At("رقم الفاتورة:", 40, 400, 560), At("المجموع:", 300, 460, 560), At("شكرا لزيارتكم", 340, 300, 560),
                At("10432", 41, 20, 90), At("6.670", 301, 20, 90),
            } : null,
            Line = (_, chars) => chars.Contains('A') ? "10432" : "6.670",
        };
        var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        var a = ReceiptExtractor.Extract(first!, ocr: true);
        Assert.Equal("10432", a.InvoiceNo, "invoice on its row");
        Assert.Equal<decimal?>(6.670m, a.Total, "total on its row");
        Assert.True(ReceiptExtractor.SameRead(a, ReceiptExtractor.Extract(second!, ocr: true)), "agree");
        Assert.Equal(1, ocr.Pages, "one page read");
        Assert.Equal(2, ocr.Lines, "two row reads");
        Assert.Equal(0, ocr.Blocks, "no block read");
    }

    public static async Task TestBlockReadWhenColumnsLoseALabel()
    {
        // The column read dropped «المجموع:» (the value alone): the page is read again as one block, row by row.
        var ocr = new BoxOcr
        {
            Page = m => m.Height == 400 ? new List<OcrLine> { At("رقم الفاتورة: 10432", 40, 20, 560), At("6.670", 301, 20, 90) } : null,
            Block = m => m.Height == 400 ? new List<OcrLine> { At("رقم الفاتورة: 10432", 40, 20, 560), At("المجموع: 6.670", 300, 20, 560) } : null,
            Line = (_, chars) => chars.Contains('A') ? "10432" : "6.670",
        };
        var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        var a = ReceiptExtractor.Extract(first!, ocr: true);
        Assert.True(a.InvoiceNo == "10432" && a.Total == 6.670m, "from the block read: " + string.Join(" | ", first!));
        Assert.True(ReceiptExtractor.SameRead(a, ReceiptExtractor.Extract(second!, ocr: true)), "agree");
        Assert.Equal(1, ocr.Blocks, "one block read");

        // A kitchen ticket (neither field) is never read again.
        var kitchen = new BoxOcr { Page = _ => new List<OcrLine> { At("تذكرة المطبخ", 40, 20, 560), At("2 x Burger", 80, 20, 300) } };
        await OcrText.ReadTwiceAsync(kitchen, Page400(), null, null);
        Assert.Equal(0, kitchen.Blocks, "no block read for a kitchen ticket");
        Assert.Equal(0, kitchen.Lines, "no row read for a kitchen ticket");
    }

    static readonly List<OcrLine> MisreadPage = new()
    {
        At("رقم الفاتورة: 1/04", 40, 20, 560), At("عصير 1 1.750 1.750", 100, 20, 560), At("سلطة 1 1.200 1.200", 140, 20, 560),
        At("المجموع: 2.950", 300, 20, 560),
    };

    public static async Task TestRowReadsCorrectOnlyANonDigit()
    {
        // The page read «1/04»; the digits read and the whole row read both give «1704»: a digit where the page read a
        // non-digit is corrected, and the receipt goes with 1704.
        var ocr = new BoxOcr
        {
            Page = m => m.Height == 400 ? MisreadPage : new List<OcrLine> { At("رقم الفاتورة: 1704", 4, 20, 1100) },
            Line = (_, chars) => chars.Contains('A') ? "1704" : "2.950",
        };
        var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        var a = ReceiptExtractor.Extract(first!, ocr: true);
        Assert.Equal("1704", a.InvoiceNo, "corrected");
        Assert.True(ReceiptExtractor.SameRead(a, ReceiptExtractor.Extract(second!, ocr: true)), "agree");

        // Only one re-read gives 1704 (the whole row says «1/04»): no correction, no QR.
        ocr.Page = m => m.Height == 400 ? MisreadPage : new List<OcrLine> { At("رقم الفاتورة: 1/94", 4, 20, 1100) };
        (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        Assert.Equal(0, second!.Count, "no second read: no QR");

        // A digit read as another digit is never corrected, even when both re-reads agree (10432 vs 10482).
        var digits = new List<OcrLine> { At("رقم الفاتورة: 10432", 40, 20, 560), At("المجموع: 2.950", 300, 20, 560) };
        ocr.Page = m => m.Height == 400 ? digits : new List<OcrLine> { At("رقم الفاتورة: 10482", 4, 20, 1100) };
        ocr.Line = (_, chars) => chars.Contains('A') ? "10482" : "2.950";
        (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        Assert.Equal(0, second!.Count, "digit for digit: no QR");
    }

    public static async Task TestRowReadsCorrectATotalOnlyWhenItemsAddUp()
    {
        // The page read the total «2.0»; both re-reads give 2.950, and the items (1.750 + 1.200) add up to it: corrected.
        var page = MisreadPage.Select(l => l.Text.StartsWith("المجموع") ? At("المجموع: 2.0", 300, 20, 560) : l.Text.Contains("1/04") ? At("رقم الفاتورة: 1704", 40, 20, 560) : l).ToList();
        var ocr = new BoxOcr
        {
            Page = m => m.Height == 400 ? page : new List<OcrLine> { At("المجموع: 2.950", 4, 20, 1100) },
            Line = (_, chars) => chars.Contains('A') ? "1704" : "2.950",
        };
        var (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        var a = ReceiptExtractor.Extract(first!, ocr: true);
        Assert.Equal<decimal?>(2.950m, a.Total, "corrected total: " + string.Join(" | ", first!));
        Assert.True(ReceiptExtractor.SameRead(a, ReceiptExtractor.Extract(second!, ocr: true)), "agree");

        // The items do not add up to the re-reads' amount: no correction, no QR.
        ocr.Line = (_, chars) => chars.Contains('A') ? "1704" : "2.850";
        ocr.Page = m => m.Height == 400 ? page : new List<OcrLine> { At("المجموع: 2.850", 4, 20, 1100) };
        (first, second, _) = await OcrText.ReadTwiceAsync(ocr, Page400(), null, null);
        Assert.Equal(0, second!.Count, "items do not add up: no QR");
    }

    public static async Task TestSmallPrintTotalNeedsItsDigitsRead()
    {
        // Small print (lines under 18 rows): the Arabic whole-row read never decides; the digits read must give the total.
        var m = new MonoBitmap(576, 200);
        for (int top = 5; top + 10 < 200; top += 18)
            for (int y = top; y < top + 10; y++) for (int x = 100; x < 400; x += 3) m.Pixels[y * 576 + x] = 1;
        var ocr = new BoxOcr
        {
            Page = b => b.Height == 400 ? new List<OcrLine> { At("رقم الفاتورة: 2250", 40, 20, 1100), At("المجموع 5.40", 300, 20, 1100) }
                : new List<OcrLine> { At("المجموع 5.40", 4, 20, 1700) },
            Line = (_, chars) => chars.Contains('A') ? "2250" : "5.30",
        };
        var (_, second, _) = await OcrText.ReadTwiceAsync(ocr, m, null, null);
        Assert.Equal(0, second!.Count, "the digits read gives 5.30: no QR");
        Assert.Equal(1, ocr.Pages, "no whole-row read on small print");

        // The page and the digits read on a margin give 1467; the tight crop (as WO-138 read it) gives 1367: no QR.
        ocr.Page = b => b.Height == 400 ? new List<OcrLine> { At("حلويات السلطان", 10, 20, 1100), At("رقم الفاتورة: 1467", 40, 20, 1100), At("الاجمالي: 7.800", 300, 20, 1100) } : null;
        ocr.Line = (crop, chars) => !chars.Contains('A') ? "7.800" : crop.Width == 576 * 3 ? "1367" : "1467";
        (_, second, _) = await OcrText.ReadTwiceAsync(ocr, m, null, null);
        Assert.Equal(0, second!.Count, "the two digit reads disagree: no QR");
        ocr.Line = (_, chars) => chars.Contains('A') ? "1467" : "7.800";
        (_, second, _) = await OcrText.ReadTwiceAsync(ocr, m, null, null);
        Assert.True(second!.Count > 0, "both digit reads agree: the reads agree");
    }

    public static void TestLabelTwoLettersOffNeedsPlaceAndArithmetic()
    {
        var learnedOn = new[] { "مطعم الوادي", "رقم الفاتورة: 1695", "حمص 1 1.250 1.250", "المجموع: 1.250", "الباقي 0.750" };
        var inv = ReceiptExtractor.LearnInvoice(learnedOn, 1)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(learnedOn, 3)!.Value.field;
        // «رفم القانورة»: three letters off as read, the same letter skeleton; at its place, the items add up: learned confidence.
        var read = new[] { "مطعم الوادي", "رفم القانورة: 1734", "حمص 2 1.250 2.500", "المجموع: 2.500", "الباقي 2.500" };
        var e = ReceiptExtractor.Extract(read, inv, tot, ocr: true);
        Assert.True(e.InvoiceNo == "1734" && e.InvoiceConfidence >= DeskAgent.MinConfidence, $"loose invoice label: {e.InvoiceNo} {e.InvoiceConfidence}");
        // The items do not add up: below MinConfidence.
        var noSum = read.Select(l => l.StartsWith("حمص") ? "حمص 2 1.250 2.000" : l).ToArray();
        e = ReceiptExtractor.Extract(noSum, inv, tot, ocr: true);
        Assert.True(e.InvoiceConfidence < DeskAgent.MinConfidence, "no arithmetic: " + e.InvoiceConfidence);
        // Far from its place (5 lines lower): not the learned label.
        var moved = new[] { "مطعم الوادي", "a", "b", "c", "d", "e", "رفم القانورة: 1734", "حمص 2 1.250 2.500", "المجموع: 2.500" };
        e = ReceiptExtractor.Extract(moved, inv, tot, ocr: true);
        Assert.True(e.InvoiceConfidence < DeskAgent.MinConfidence, "moved: " + e.InvoiceConfidence);
        // Text receipts never: the labels are exact there.
        e = ReceiptExtractor.Extract(read, inv, tot, ocr: false);
        Assert.True(e.InvoiceConfidence < DeskAgent.MinConfidence, "text: " + e.InvoiceConfidence);

        // A total label two letters off («المحموخ»): only when the items add up to it, never on «الباقي».
        var learnedTot = ReceiptExtractor.LearnTotal(new[] { "رقم الفاتورة: 1695", "حمص 1 1.250 1.250", "المجموع 1.250", "شكرا" }, 2)!.Value.field;
        e = ReceiptExtractor.Extract(new[] { "رقم الفاتورة: 1700", "حمص 2 1.250 2.500", "المحموخ 2.500", "شكرا" }, null, learnedTot, ocr: true);
        Assert.True(e.Total == 2.500m && e.TotalConfidence >= DeskAgent.MinConfidence, $"loose total: {e.Total} {e.TotalConfidence}");
        e = ReceiptExtractor.Extract(new[] { "رقم الفاتورة: 1700", "حمص 2 1.250 2.400", "المحموخ 2.500", "شكرا" }, null, learnedTot, ocr: true);
        Assert.True(e.TotalConfidence < DeskAgent.MinConfidence, "loose total without the sum: " + e.TotalConfidence);
    }

    public static void TestValueUnderLabelNeverFromALabelledLine()
    {
        // A split confirmation read: the owner picked the bare «INV-…» line under «الفاتورة #:» (value on the next line).
        var learnedOn = new[] { "فاتورة", "الفاتورة #:", "INV-20261211-00004", "رقم الطلب: 4", "الإجمالي 1.30" };
        var inv = ReceiptExtractor.LearnInvoice(learnedOn, 2)!.Value.field;
        Assert.True(inv.ValueOnNextLine, "learned under its label");
        // A later read with the number joined to its label and the order number under it: never the order number.
        var later = new[] { "فاتورة", "الفاتورة #:", "رقم الطلب: 13", "الإجمالي 3.25" };
        var e = ReceiptExtractor.Extract(later, inv, null, ocr: true);
        Assert.True(e.InvoiceNo != "13" || e.InvoiceConfidence < DeskAgent.MinConfidence, $"order number sent as the invoice: {e.InvoiceNo} {e.InvoiceConfidence}");
        // The bare number under the label still reads.
        e = ReceiptExtractor.Extract(new[] { "فاتورة", "الفاتورة #:", "INV-20261211-00014", "رقم الطلب: 13", "الإجمالي 3.25" }, inv, null, ocr: true);
        Assert.True(e.InvoiceNo == "INV-20261211-00014" && e.InvoiceConfidence >= DeskAgent.MinConfidence, $"bare value: {e.InvoiceNo} {e.InvoiceConfidence}");
    }
}
