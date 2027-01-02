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

    /// <summary>
    /// One receipt as the drivers of thermal printers send it, by the makers' own command books: in bands, in columns, in halves side by
    /// side, without its blank rows, without its blank left side. Each must give the very same picture.
    /// </summary>
    public static void TestEveryWayADriverSendsAPicture()
    {
        const int W = 576, B = W / 8, H = 24 * 30;
        var px = new byte[W * H];
        for (int line = 0; line < 18; line++)
            for (int i = 0; i < 24; i++)
                for (int y = 0; y < 17; y++) for (int x = 0; x < 9; x++)
                    if ((i * 7 + line * 5 + x / 3 * 3 + y / 4) % 5 < 2 && (i + line) % 6 != 0) px[(line * 40 + 4 + y) * W + 40 + i * 20 + x] = 1;
        byte[] Rows(int y, int h, int from = 0, int to = B) => Enumerable.Range(y, h).SelectMany(r => Enumerable.Range(from, to - from).Select(c => (byte)Enumerable.Range(0, 8).Sum(k => px[r * W + c * 8 + k] << 7 - k))).ToArray();
        byte[] Cols(int y, int h, int from = 0, int to = W) => Enumerable.Range(from, to - from).SelectMany(x => Enumerable.Range(0, h / 8).Select(c => (byte)Enumerable.Range(0, 8).Sum(k => px[(y + c * 8 + k) * W + x] << 7 - k))).ToArray();
        bool Blank(int y, int h) => Rows(y, h).All(b => b == 0);
        byte[] P(params object[] parts) => parts.SelectMany(p => p switch { byte[] b => b, string t => Encoding.GetEncoding("ISO-8859-1").GetBytes(t), int n => new[] { (byte)n }, short n => new[] { (byte)n, (byte)(n >> 8) }, _ => throw new ArgumentException() }).ToArray();
        byte[] Bands(Func<int, byte[]> one, string head = "\u001b@", string foot = "\u001dV\u0042\0") => P(head, Enumerable.Range(0, H / 24).SelectMany(i => one(i * 24)).ToArray(), foot);
        byte[] Gs(int y, int h = 24) => P("\u001dv0\0", (short)B, (short)h, Rows(y, h));
        byte[] L(int fn, byte[] body) => P("\u001d8L", BitConverter.GetBytes(body.Length + 2), 48, fn, body);
        int first = Enumerable.Range(0, H).First(y => !Blank(y, 1)), last = Enumerable.Range(0, H).Last(y => !Blank(y, 1));
        var ways = new Dictionary<string, byte[]>
        {
            ["one picture"] = P("\u001b@", Gs(0, H), "\u001dV\u0042\0"),
            ["Xprinter: GS U B, each band with its own feed"] = Bands(y => P(Gs(y), "\u001bJ", 24), "\u001b@\u001dUB\u0001\u0018"),
            ["a copy of it without GS U B"] = Bands(y => P(Gs(y), "\u001bJ", 24)),
            ["Xprinter, blank bands as feeds"] = Bands(y => Blank(y, 24) ? P("\u001bJ", 24) : P(Gs(y), "\u001bJ", 24), "\u001b@\u001dUB\u0001\u0018"),
            ["rows, blank ones as feeds"] = P("\u001b@", Enumerable.Range(0, H).SelectMany(y => Blank(y, 1) ? P("\u001bJ", 1) : Gs(y, 1)).ToArray()),
            ["ESC * 33 and LF, spacing 24"] = Bands(y => P("\u001b*!", (short)W, Cols(y, 24), "\n"), "\u001b@\u001b3\u0018"),
            ["ESC * 33 and LF, the spacing forgotten"] = Bands(y => P("\u001b*!", (short)W, Cols(y, 24), "\n")),
            ["ESC * 33 and ESC J 24"] = Bands(y => P("\u001b*!", (short)W, Cols(y, 24), "\u001bJ", 24)),
            ["ESC * 33 in two halves"] = Bands(y => P("\u001b*!", (short)300, Cols(y, 24, 0, 300), "\u001b*!", (short)276, Cols(y, 24, 300, W), "\r\n"), "\u001b@\u001b3\u0018"),
            ["ESC $ over the blank left side"] = Bands(y => P("\u001b$", (short)40, "\u001b*!", (short)(W - 40), Cols(y, 24, 40), "\n"), "\u001b@\u001b3\u0018"),
            ["GS L margin"] = P("\u001b@\u001dL", (short)40, "\u001dv0\0", (short)(B - 5), (short)H, Rows(0, H, 5)),
            ["GS 8 L rows"] = Bands(y => P(L(112, P("0\u0001\u00011", (short)W, (short)24, Rows(y, 24))), "\u001d(L\u0002\u000002")),
            ["GS 8 L columns"] = Bands(y => P(L(113, P("0\u0001\u00011", (short)W, (short)24, Cols(y, 24))), "\u001d(L\u0002\u000002")),
            ["GS 8 L in two halves"] = Bands(y => P(L(112, P("0\u0001\u00011", (short)320, (short)24, Rows(y, 24, 0, 40))), "\u001b$", (short)320, L(112, P("0\u0001\u00011", (short)256, (short)24, Rows(y, 24, 40))), "\u001d(L\u0002\u000002")),
            ["stored under a key, then printed"] = P("\u001b@", L(83, P("0AB\u0001", (short)W, (short)H, "1", Rows(0, H))), "\u001d(L\u0006\00UAB\u0001\u0001"),
            ["GS * and GS /"] = Bands(y => P("\u001d*", 72, 3, Cols(y, 24), "\u001d/\0")),
            ["GS Q 0"] = Bands(y => P("\u001dQ0\0", (short)W, (short)3, Cols(y, 24))),
            ["FS q and FS p"] = P("\u001b@\u001cq\u0001", (short)72, (short)(H / 8), Cols(0, H), "\u001cp\u0001\0"),
            ["Star raster"] = P("\u001b@\u001b*rR\u001b*rA", Enumerable.Range(0, H).SelectMany(y => Blank(y, 1) ? P("\u001b*rY1\0") : P("b", (short)B, Rows(y, 1))).ToArray(), "\u001b*rB"),
            ["StarPRNT"] = Bands(y => P("\u001b\u001dS\u0001", (short)B, (short)24, 0, Rows(y, 24)), "\u001b@", "\u001bd\u0002"),
            ["Star line mode, columns"] = Bands(y => P("\u001bX", (short)W, Cols(y, 24), "\n"), "\u001b@\u001b0", "\u001bd\u0002"),
            ["Star line mode, rows"] = Bands(y => P("\u001bk", B, 0, Rows(y, 24), "\n"), "\u001b@\u001b0", "\u001bd\u0002"),
        };
        foreach (var (name, job) in ways)
        {
            var parsed = EscPosParser.Parse(job);
            var bmp = RasterDecoder.Decode(job, parsed) ?? throw new Exception(name + ": no picture");
            Assert.True(parsed.TextBytes == 0, name + ": no picture byte is taken for text, " + parsed.TextBytes);
            Assert.True(bmp.Width >= W - 8 && bmp.Width <= W + 8, name + ": width " + bmp.Width);
            // (A feed before the first picture is the paper's margin, and so is what comes after the last.)
            int top = Enumerable.Range(0, bmp.Height).First(y => !bmp.BlankRow(y)), wrong = 0;
            for (int y = first; y <= last; y++) for (int x = 0; x < W; x++)
                if (px[y * W + x] != (y - first + top < bmp.Height && x < bmp.Width ? bmp.Pixels[(y - first + top) * bmp.Width + x] : 0)) wrong++;
            Assert.Equal(0, wrong, name + ": dots that differ");
        }
    }

    /// <summary>
    /// The words as pictures and the numbers in the printer's own font, as tills of their own and Citizen's driver (with the font «15 cpi») send them:
    /// the numbers go beside their words, also where the driver puts them a line higher.
    /// </summary>
    public static void TestPrinterLettersBesidePictures()
    {
        byte[] P(params object[] parts) => parts.SelectMany(p => p switch { byte[] b => b, string t => Encoding.GetEncoding("ISO-8859-1").GetBytes(t), int n => new[] { (byte)n }, short n => new[] { (byte)n, (byte)(n >> 8) }, _ => throw new ArgumentException() }).ToArray();
        byte[] Word(int n) => Enumerable.Range(0, 200 * 3).Select(i => (byte)((i * 31 + n * 17) % 7 < 3 ? 0x3C : 0)).ToArray();
        string[] words = { "رقم الفاتورة", "شاورما دجاج", "بطاطا مقلية", "المجموع", "الخصم", "الإجمالي", "شكرا لزيارتكم" }, numbers = { "5022", "2.250", "1.500", "3.750", "0.500", "3.250" };
        foreach (bool higher in new[] { false, true })
        {
            var job = P("\u001b@", Enumerable.Range(0, 6).SelectMany(i => higher
                ? P("\u001b$", (short)4, numbers[i], "\0\u001bJ", 24, "\u001b$", (short)360, "\u001b*!", (short)200, Word(i), "\u001bJ", 24, "\u001bJ", 17)
                : P("\u001b$", (short)360, "\u001b*!", (short)200, Word(i), "\u001b$", (short)4, numbers[i], "\u001bJ", 34)).ToArray(), "\u001b$", (short)200, "\u001b*!", (short)200, Word(6), "\u001bJ", 24, "\u001dV\0");
            var bmp = RasterDecoder.Decode(job, EscPosParser.Parse(job), out var printed)!;
            Assert.Equal(string.Join(" ", numbers), string.Join(" ", printed.Select(t => t.Text)));
            Assert.True(printed.All(t => t.X == 4 && t.Sure) && printed[0].Width == 48, "where they stand");
            Assert.True(RasterDecoder.Beside(bmp, printed), "the words belong to them");
            // What the reader of pictures makes of the words.
            int row = higher ? 65 : 34;
            var page = new ReceiptPage(words.Select((w, i) => new TextRun(w, i == 6 ? 200 : 360, i * row + (higher && i < 6 ? 24 : 0), 200, 24) { Sure = true }), "ocr", exact: false, 576).With(printed);
            Assert.Equal(7, page.Rows.Count, "each number beside its word");
            var r = SmartReader.Read(page, new ReaderMemory { Decimals = 3 }, new DateTime(2027, 1, 1, 18, 10, 0));
            Assert.True(r.Certain && r.Total == 3.25m && r.InvoiceNo == "5022", $"{higher}: {r.Total} {r.TotalWhy} #{r.InvoiceNo} {r.InvoiceWhy}");
        }
        // Not plain which word a number belongs to: as far from the one above as from the one below. Then nothing is moved.
        var even = new ReceiptPage(words.Select((w, i) => new TextRun(w, 360, i * 60, 200, 24)), "ocr", exact: false, 576).With(numbers.Select((n, i) => new TextRun(n, 4, i * 60 + 30, 60, 24)).ToList());
        Assert.Equal(13, even.Rows.Count);
        // A logo over a receipt of letters stays a receipt of letters.
        var logo = P("\u001b@\u001ba\u0001\u001dv0\0", (short)20, (short)48, Enumerable.Repeat((byte)0x7E, 960).ToArray(), "\u001ba\0INVOICE 77\nCOFFEE      2.000\nTOTAL       2.000\n\u001dV\0");
        Assert.True(!RasterDecoder.Beside(RasterDecoder.Decode(logo, EscPosParser.Parse(logo), out var under)!, under) && under.Count >= 4, "a logo");
    }

    /// <summary>A narrow paper (58 mm) with its total white on a black band: the band is no letter, and the letters around it stay whole.</summary>
    public static void TestBlackBandOnNarrowPaper()
    {
        var m = new MonoBitmap(384, 400);
        void Box(int x, int y, int w, int h, byte ink) { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) m.Pixels[j * 384 + i] = ink; }
        void Letter(int x, int y, int k, byte ink) { Box(x, y, 3 * k, 24, ink); Box(x, y + 20, 14, 3, ink); Box(x + 11, y + 6, 3, 17, ink); }
        for (int row = 0; row < 7; row++) for (int i = 0; i < 9; i++) Letter(12 + i * 20, 10 + row * 34, 1, 1);
        Box(8, 260, 361, 61, 1);
        for (int i = 0; i < 6; i++) Letter(20 + i * 24, 280, 1, 0);
        var c = PictureClean.Clean(m);
        int Ink(int x, int y, int w, int h) { int n = 0; for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) n += c.Pixels[j * 384 + i]; return n; }
        Assert.Equal(0, Ink(250, 265, 100, 50), "the band is white now");
        Assert.True(Ink(20, 280, 3, 24) >= 60, "its letters are black");
        Assert.True(Ink(12, 10, 3, 24) >= 60, "the letters above are whole");
    }

    /// <summary>«حساب قبل الدفع» in a print so small that half of its letters were lost: no slip for a bill nobody has paid.</summary>
    public static void TestBrokenUnpaidHeading()
    {
        ReceiptPage Page(string heading) => new(new[] { ("شاورما بيوت الريف", ""), (heading, ""), ("رقم الفاتورة", "23096415"), ("التاريخ", "01/01/2027 18:02"), ("شاورما دجاج", "2.250"), ("بطاطا مقلية", "1.500"), ("المجموع الفرعي", "3.750"), ("الخصم", "0.500"), ("الإجمالي", "3.250") }
            .SelectMany((r, i) => new[] { new TextRun(r.Item1, 300, i * 34, 200, 24) { Sure = true }, new TextRun(r.Item2, 4, i * 34, 90, 24) { Sure = true } }).Where(r => r.Text != ""), "ocr", exact: false, 576);
        PaperKind Kind(string heading) => SmartReader.Read(Page(heading), new ReaderMemory { Decimals = 3 }, new DateTime(2027, 1, 1, 18, 10, 0)).Kind;
        Assert.Equal(PaperKind.PreBill, Kind("حسا قا الدف"));
        Assert.Equal(PaperKind.Sale, Kind("فاتورة مبيعات"));
        Assert.Equal(PaperKind.Sale, Kind("حسام قدري"));
    }

    /// <summary>A mark misread in one number must not make thousands of dinars («207.672» was 207672), nor dinars of Iraq's thousands.</summary>
    public static void TestOneBadMarkChangesNoScale()
    {
        ReadResult Read(string currency, int? shop, string[] a, string no = "24926598") => SmartReader.Read(new ReceiptPage(new[] { ("هواتف دار البستان", ""), ("الإيصال", no), ("التاريخ", "01/01/2027 18:02"), ("العملة", currency), ("بطارية متنقلة", a[0]), ("سماعة سلكية", a[1]), ("شاحن سريع", a[2]), ("المجموع الفرعي", a[3]), ("الخصم", a[4]), ("الإجمالي", a[5]), ("المدفوع", a[5]), ("الباقي", a[6]) }
            .SelectMany((r, i) => new[] { new TextRun(r.Item1, 300, i * 34, 200, 24) { Sure = true }, new TextRun(r.Item2, 4, i * 34, 90, 24) { Sure = true } }).Where(r => r.Text != ""), "ocr", exact: false, 576), new ReaderMemory { Decimals = shop }, new DateTime(2027, 1, 1, 18, 10, 0));
        var jod = Read("JOD", 3, new[] { "49.500", "1.0.450", "15.400", "75.350", "5.000", "70.350", "0.000" });
        Assert.True(!jod.Certain || jod.Total == 70.35m, $"{jod.Total}");
        var iqd = Read("IQD", 0, new[] { "6٫000", "1٫50", "2٫500", "10٫000", "1٫000", "9٫000", "0" });
        Assert.True(!iqd.Certain || iqd.Total == 9000m, $"{iqd.Total}");
        // A letter at the end of digits is a digit read badly: the sale goes by another name than «2452738o».
        var odd = Read("JOD", 3, new[] { "49.500", "10.450", "15.400", "75.350", "5.000", "70.350", "0.000" }, "2452738o");
        Assert.True(odd.Total == 70.35m && !(odd.InvoiceCertain && odd.InvoiceNo == "2452738o"), odd.InvoiceNo ?? "");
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
