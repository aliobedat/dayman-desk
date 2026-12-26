using DaymanDesk.Core;

namespace DaymanDesk.Tests;

public static class DetectionTests
{
    static void ArabicReceipt(byte[] job, int expectedCp)
    {
        var a = ReceiptAnalyzer.Analyze(job);
        Assert.Equal(ReceiptKind.Text, a.Kind, "kind");
        Assert.Equal<int?>(expectedCp, a.CodePage, "code page");
        var e = ReceiptExtractor.Extract(a.Lines);
        Assert.Equal("10432", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(6.670m, e.Total, "total");
        Assert.True(e.Confidence >= 0.75, "confidence " + e.Confidence);
    }

    /// <summary>2.5.23, field: a POS that prints a quarter dinar as «.25»: it was read 25 and gave 25 points.</summary>
    public static void TestAmountWithoutItsZero()
    {
        foreach (bool ocr in new[] { false, true })
        {
            decimal? T(string line, params string[] more) => ReceiptExtractor.Extract(new[] { "فاتورة رقم: 5521", "شاي  1  .25" }.Append(line).Concat(more).ToList(), ocr: ocr).Total;
            Assert.Equal<decimal?>(0.25m, T("المجموع: .25"), "المجموع: .25");
            Assert.Equal<decimal?>(0.25m, T("المجموع    ,25"), "comma");
            Assert.Equal<decimal?>(0.250m, T("Total .250 JD"), "Total .250");
            Assert.Equal<decimal?>(0.5m, T("الإجمالي .5"), "one digit");
            Assert.Equal<decimal?>(0.75m, T("المجموع: ٫٧٥"), "Arabic digits and mark");
            Assert.Equal<decimal?>(0.25m, T("المجموع", ".25"), "on the next line");
            Assert.Equal<decimal?>(null, T("Total JD.25"), "0.25 or 25: no amount");
            Assert.Equal<decimal?>(null, T("المجموع: 25."), "0.25 turned round, or 25: no amount");
            Assert.Equal<decimal?>(null, T("المجموع: 25.", "10.00"), "nor the number under it");
            Assert.Equal<decimal?>(25.25m, T("المجموع: 25.25"), "unchanged");
            Assert.Equal<decimal?>(1250.5m, T("Total 1,250.500"), "unchanged thousands");
        }
        Assert.Equal<decimal?>(25m, ReceiptExtractor.Extract(new[] { "فاتورة رقم: 5521", "المجموع: 25" }).Total, "whole dinars in text stay");
        var mixed = ReceiptExtractor.Extract(new[] { "فاتورة رقم: 5521", "كيك  1  2  2", "شاي  1  .25  .25", "المجموع: 2.25" });
        Assert.Equal<decimal?>(2.25m, mixed.Total, "a whole-dinar item beside a quarter");
        Assert.True(mixed.Confidence >= DeskAgent.MinConfidence, "and it is certain: " + mixed.Confidence);
        Assert.Equal<decimal?>(null, ReceiptExtractor.Extract(new[] { "Invoice No: 77", "Total JD1.25", "Discount JD1.00", "Grand Total JD.25" }).Total, "an unclear total never falls back to another line");
        // Confirmed fields read it the same way.
        var lines = new[] { "فاتورة رقم: 5521", "شاي  1  .25", "المجموع: .25" };
        Assert.Equal<decimal?>(0.25m, ReceiptExtractor.LearnTotal(lines, 2)?.value, "learned");
        Assert.Equal<decimal?>(0.25m, ReceiptExtractor.AmountOf("المجموع: .25"), "shown in the confirmation");
    }

    /// <summary>2.5.24, field (Talla): two copies of one receipt on one paper, read from a picture.</summary>
    public static void TestTwoCopiesOnOnePaper()
    {
        string[] Copy(string second = "2.50") => new[] { "رقم الفاتورة 49", "تاريخ الفاتورة 26/12/2026 الوقت 21:57", "المستخدم صباحي", "وصف المادة الكمية السعر الأجمالي",
            "شاورما 1.00 1.50 1.50", "مياه 4.00 0.25 1.00", "المجموع الكلي " + second, "خدمة التوصيل : 0780000000" };
        var two = Copy().Concat(Copy()).ToArray();
        var inv = ReceiptExtractor.LearnInvoice(two, 0)!.Value.field; var tot = ReceiptExtractor.LearnTotal(two, 14)!.Value.field;
        var e = ReceiptExtractor.Extract(two, inv, tot, ocr: true);
        Assert.Equal("49", e.InvoiceNo, "invoice"); Assert.Equal<decimal?>(2.50m, e.Total, "one total, not both copies");
        Assert.True(e.TotalConfidence >= DeskAgent.MinConfidence && e.InvoiceConfidence >= DeskAgent.MinConfidence, "certain: " + e.TotalConfidence);
        // The first copy's total misread, or the last one: no proof of two copies, so no certain total.
        foreach (var bad in new[] { Copy("2.80").Concat(Copy()).ToArray(), Copy().Concat(Copy("2.80")).ToArray() })
            Assert.True(ReceiptExtractor.Extract(bad, inv, tot, ocr: true).TotalConfidence < DeskAgent.MinConfidence, "copies that disagree");
        Assert.Equal<decimal?>(null, ReceiptExtractor.AmountOf("AS 025 المجموع"), "0.25 that lost its point is not 25");
        Assert.True(ReceiptExtractor.TotalLineProblem(new[] { "رقم الفاتورة 49", "AS 025 المجموع" }, 1) != null, "and cannot be confirmed");
    }

    public static void TestCp864VisualReceipt()
    {
        var job = Receipts.Cp864(Receipts.Arabic);
        ArabicReceipt(job, 864);
        Assert.Equal<int?>(22, ReceiptAnalyzer.Analyze(job).CodeTable, "code table");
    }

    public static void TestCp1256LogicalReceipt() => ArabicReceipt(Receipts.Cp1256(Receipts.Arabic), 1256);

    public static void TestCp1256VisualReceipt() => ArabicReceipt(Receipts.Cp1256(Receipts.Arabic, visual: true), 1256);

    public static void TestUtf8Receipt() => ArabicReceipt(Receipts.Utf8(Receipts.Arabic), 65001);

    public static void TestCp720Receipt()
    {
        var job = Receipts.Job(Receipts.Arabic.Select(l => ReceiptAnalyzer.GetDecoder(720).GetBytes(l.Replace('إ', 'ا'))));
        ArabicReceipt(job, 720);
    }

    public static void TestEnglishReceipt()
    {
        var a = ReceiptAnalyzer.Analyze(Receipts.Ascii(Receipts.English));
        Assert.Equal(ReceiptKind.Text, a.Kind, "kind");
        Assert.Equal<int?>(null, a.CodePage, "no arabic code page");
        Assert.Equal("Latin", a.EncodingName, "encoding");
        var e = ReceiptExtractor.Extract(a.Lines);
        Assert.Equal("INV-2291", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(11.600m, e.Total, "total");
    }

    public static void TestRasterReceipt()
    {
        var a = ReceiptAnalyzer.Analyze(Receipts.Raster());
        Assert.Equal(ReceiptKind.Image, a.Kind, "kind");
        Assert.True(a.HasRaster && a.HasCut, "raster and cut");
    }

    public static void TestEscStarRaster()
    {
        var o = new List<byte> { 0x1B, 0x40 };
        for (int band = 0; band < 30; band++)
        {
            o.AddRange(new byte[] { 0x1B, 0x2A, 33, 0x40, 0x02 }); // 576 columns x 3 bytes
            o.AddRange(Enumerable.Repeat((byte)0x0A, 576 * 3)); // payload full of LF bytes: must not become lines
            o.Add(0x0A);
        }
        var a = ReceiptAnalyzer.Analyze(o.ToArray());
        Assert.Equal(ReceiptKind.Image, a.Kind, "kind");
    }

    public static void TestTextReceiptWithLogo()
    {
        var logo = new List<byte> { 0x1D, 0x76, 0x30, 0x00, 48, 0, 100, 0 };
        logo.AddRange(Receipts.Garbage(3, 48 * 100));
        var job = logo.Concat(Receipts.Cp1256(Receipts.Arabic)).ToArray();
        var a = ReceiptAnalyzer.Analyze(job);
        Assert.Equal(ReceiptKind.Text, a.Kind, "kind");
        Assert.True(a.HasRaster, "has logo");
        Assert.Equal("10432", ReceiptExtractor.Extract(a.Lines).InvoiceNo, "invoice");
    }

    public static void TestGarbageIsUnknown()
    {
        for (int seed = 1; seed <= 40; seed++)
            Assert.Equal(ReceiptKind.Unknown, ReceiptAnalyzer.Analyze(Receipts.Garbage(seed)).Kind, "seed " + seed);
    }

    public static void TestForeignFormatIsUnknown()
    {
        var pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7\nInvoice No 5 Total 3.000 lots of text here to pass the length\n");
        Assert.Equal(ReceiptKind.Unknown, ReceiptAnalyzer.Analyze(pdf).Kind, "pdf");
        Assert.Equal(ReceiptKind.Unknown, ReceiptAnalyzer.Analyze(Array.Empty<byte>()).Kind, "empty");
    }

    public static void TestCommandsDoNotLeakIntoText()
    {
        var job = Receipts.Ascii(new[] { "Invoice No: 77", "Total 1.500" }).ToList();
        // a QR (GS ( k) whose payload looks like text
        var url = System.Text.Encoding.ASCII.GetBytes("https://daymanjo.com/c/x/s/ABCDEFGH");
        job.InsertRange(2, new byte[] { 0x1D, 0x28, 0x6B, (byte)(url.Length + 3), 0, 0x31, 0x50, 0x30 }.Concat(url));
        var p = EscPosParser.Parse(job.ToArray());
        var text = string.Join("\n", p.Lines.Select(l => System.Text.Encoding.ASCII.GetString(l)));
        Assert.True(!text.Contains("daymanjo"), "qr payload leaked: " + text);
        Assert.True(text.Contains("Invoice No: 77"), "text kept");
    }
}

public static class ExtractionTests
{
    static ExtractResult X(params string[] lines) => ReceiptExtractor.Extract(lines);

    public static void TestEnglishLabels()
    {
        var e = X("Bill # 55", "Sub Total 3.000", "Net 4.000");
        Assert.Equal("55", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(4m, e.Total, "total");
    }

    public static void TestCommaDecimal()
    {
        var e = X("Inv no 9001", "Total: 7,250");
        Assert.Equal("9001", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(7.25m, e.Total, "total");
    }

    public static void TestArabicIndicDigits()
    {
        var e = X("رقم الفاتورة ٥٥٢١", "المطلوب ١٢٫٥٠٠ د.أ");
        Assert.Equal("5521", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(12.5m, e.Total, "total");
        Assert.True(e.TotalConfidence >= 0.95, "currency boost");
    }

    public static void TestFatooraRaqam()
    {
        var e = X("فاتورة رقم 778", "عدد الأصناف 3", "الصافي 3.5 دينار");
        Assert.Equal("778", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(3.5m, e.Total, "total");
    }

    public static void TestPhoneAndTaxNumberAreNotInvoice()
    {
        var e = X("الرقم الضريبي 4455667", "هاتف 0791234567", "فاتورة 31", "الإجمالي شامل الضريبة 9.000");
        Assert.Equal("31", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(9m, e.Total, "inclusive total kept");
    }

    public static void TestGrandTotalBeatsTotal()
    {
        var e = X("Invoice 12", "Total 10.000", "Discount 1.000", "Grand Total 9.000", "Cash 10.000", "Change 1.000");
        Assert.Equal<decimal?>(9m, e.Total, "total");
    }

    public static void TestThousands()
    {
        var e = X("Invoice No 1", "Total 1,250.750");
        Assert.Equal<decimal?>(1250.75m, e.Total, "total");
    }

    public static void TestValueOnNextLine()
    {
        var e = X("رقم الفاتورة", "A-77", "المجموع", "15.000");
        Assert.Equal("A-77", e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(15m, e.Total, "total");
        Assert.True(e.Confidence < 0.95, "lower confidence");
    }

    public static void TestOrderNumberIsNotInvoice()
    {
        // WO-129: an order number is a label now, but every invoice label comes first; a bare «Bill» is no label.
        var e = X("رقم الطلب 17", "Order no 17", "Bill 17", "رقم الفاتورة 1001", "Total 5.000");
        Assert.Equal<string?>("1001", e.InvoiceNo, "the invoice label beats the order number");
        Assert.Equal<string?>(null, X("Bill 17", "Total 5.000").InvoiceNo, "bare bill is no label");
    }

    public static void TestNothingFound()
    {
        var e = X("Welcome", "Thank you");
        Assert.Equal<string?>(null, e.InvoiceNo, "invoice");
        Assert.Equal<decimal?>(null, e.Total, "total");
        Assert.Equal(0.0, e.Confidence, "confidence");
    }

    public static void TestParseAmount()
    {
        void P(string s, decimal? v) => Assert.Equal(v, ReceiptExtractor.ParseAmount(s).value, s);
        P("12.500", 12.5m); P("12,500", 12.5m); P("1.250,750", 1250.75m); P("1,250,000", 1250000m);
        P("12", 12m); P("0.75", 0.75m); P("1.2345", null); P("1,25,0", null);
    }
}

public static class QrTests
{
    public static void TestQrBytes()
    {
        const string url = "https://daymanjo.com/c/abc/s/K7Q2M9XP";
        var b = QrReceipt.Build(url, 864, 22);
        var hex = Convert.ToHexString(b);
        Assert.True(!hex.StartsWith("1B40"), "no ESC @");
        Assert.True(hex.Contains("1D286B040031413200"), "model 2");
        Assert.True(hex.Contains("1D286B03003143" + "06"), "size 6");
        Assert.True(hex.Contains("1D286B0300314531"), "error M");
        int len = url.Length + 3;
        Assert.True(hex.Contains("1D286B" + len.ToString("X2") + "00315030" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(url))), "store");
        Assert.True(hex.Contains("1D286B0300315130"), "print");
        Assert.True(hex.Contains("1B7416"), "code table re-sent");
        Assert.True(hex.EndsWith("1D564200"), "cut at the end");
        // WO-101 layout: centre, code table, line, bold caption, QR, small footer, back to normal text.
        var caption = Convert.ToHexString(ArabicPrintEncoder.Encode(QrReceipt.FixedCaption, 864));
        var line = Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(QrReceipt.Separator));
        Assert.True(hex.StartsWith("1B61011B7416" + line + "0A" + "1B2108" + caption + "1B21000A1D286B"), "line and bold caption over the QR");
        var footer = Convert.ToHexString(ArabicPrintEncoder.Encode(QrReceipt.Footer, 864));
        Assert.True(hex.EndsWith("1D286B03003151300A" + "1B2101" + footer + "1B21000A" + "1B61001B64041D564200"), "small footer after the QR");
        Assert.True(hex.IndexOf("1D286B0300315130", StringComparison.Ordinal) > hex.IndexOf(caption, StringComparison.Ordinal), "caption before the QR");
    }

    public static void TestCaptionRoundTrips()
    {
        foreach (int cp in new[] { 864, 720, 1256 })
        {
            Assert.True(!ArabicPrintEncoder.Encode(QrReceipt.Footer, cp).Contains((byte)'?'), "footer encodable in " + cp);
            const string caption = QrReceipt.FixedCaption;
            var bytes = ArabicPrintEncoder.Encode(caption, cp);
            Assert.True(!bytes.Contains((byte)'?'), "unencodable glyph in " + cp + ": " + caption);
            var back = ReceiptAnalyzer.GetDecoder(cp).GetString(bytes);
            var logical = TextNormalizer.Normalize(TextNormalizer.Reverse(back));
            Assert.Equal(TextNormalizer.Normalize(caption), logical, "caption " + cp);
        }
    }

    // WO-113: one fixed caption on every slip.
    public static void TestCaptionFixed()
    {
        const string c = QrReceipt.FixedCaption;
        var slip = Convert.ToHexString(QrReceipt.Build("https://daymanjo.com/c/abc/s/K7Q2M9XP", 864, 22));
        Assert.True(slip.Contains("1B2108" + Convert.ToHexString(ArabicPrintEncoder.Encode(c, 864)) + "1B2100"), "fixed caption on the slip");
    }

    // WO-115: an image-receipt shop (no code page) gets the caption as a picture from the App.
    public static void TestCaptionPictureWithoutCodePage()
    {
        var pic = new byte[] { 0x1D, 0x76, 0x30, 0x00, 0x01, 0x00, 0x01, 0x00, 0xAA };
        string? drawn = null;
        QrReceipt.RasterText = t => { drawn = t; return pic; };
        try
        {
            var slip = Convert.ToHexString(QrReceipt.Build("https://daymanjo.com/c/abc/s/K7Q2M9XP", null, null));
            Assert.Equal(QrReceipt.FixedCaption, drawn, "caption drawn");
            Assert.True(slip.IndexOf(Convert.ToHexString(pic), StringComparison.Ordinal) is int i && i > 0
                && i < slip.IndexOf("1D286B0300315130", StringComparison.Ordinal), "picture before the QR");
            drawn = null;
            QrReceipt.Build("https://daymanjo.com/c/abc/s/K7Q2M9XP", 864, 22);
            Assert.True(drawn == null, "text caption when the code page is known");
            // WO-131: a failing picture is logged (type only) and the slip still prints, without the caption.
            string? logged = null;
            QrReceipt.Log = m => logged = m;
            QrReceipt.RasterText = _ => throw new InvalidOperationException("gdi");
            var bare = Convert.ToHexString(QrReceipt.Build("https://daymanjo.com/c/abc/s/K7Q2M9XP", null, null));
            Assert.Equal("qr caption picture failed: InvalidOperationException", logged, "failure logged");
            Assert.True(bare.Contains("1D286B0300315130"), "slip still has the QR");
        }
        finally { QrReceipt.RasterText = null; QrReceipt.Log = null; }
    }

    // WO-107: no invoice or amount line in any code page, nor in ASCII; the footer follows the QR.
    public static void TestQrNoInvoiceLine()
    {
        const string url = "https://daymanjo.com/c/abc/s/K7Q2M9XP";
        foreach (int cp in new[] { 864, 720, 1256, 65001 })
        {
            var slip = Convert.ToHexString(QrReceipt.Build(url, cp, 22));
            Assert.True(slip.Contains("1D286B03003151300A1B2101"), "footer right under the QR in " + cp);
        }
        var plain = System.Text.Encoding.ASCII.GetString(QrReceipt.Build(url, null, null));
        Assert.True(!plain.Contains("12.500") && !plain.Contains("JOD"), "no ascii amount line");
        Assert.True(plain.Contains("Dayman") && !plain.Contains("\u001B!\u0008"), "ascii footer, no Arabic caption");
    }

    public static void TestQrRejectsBadUrl()
    {
        bool threw = false;
        try { QrReceipt.Build("https://x/م", 864, null); } catch (ArgumentException) { threw = true; }
        Assert.True(threw, "non-ascii url refused");
    }
}

/// <summary>WO-133: documents that are never a sale, negative totals, reversed digits and misread OCR totals never register.</summary>
public static class NonSaleTests
{
    static string Row(string label, string amount) => label + new string(' ', Math.Max(1, 40 - label.Length - amount.Length)) + amount;

    static ExtractResult Text(byte[] job, out IReadOnlyList<string> lines)
    {
        var a = ReceiptAnalyzer.Analyze(job);
        Assert.Equal(ReceiptKind.Text, a.Kind, "kind");
        lines = a.Lines;
        return ReceiptExtractor.Extract(a.Lines);
    }

    static void NonSale(string[] doc, string kind, string what)
    {
        foreach (var job in new[] { Receipts.Cp864(doc), Receipts.Cp1256(doc), Receipts.Utf8(doc) })
        {
            var e = Text(job, out var lines);
            Assert.Equal(kind, ReceiptExtractor.NonSaleKind(lines), what + ": kind");
            Assert.True(ReceiptExtractor.IsNonReceipt(lines, e), what + ": not a receipt");
        }
    }

    static void Sale(string[] doc, string inv, decimal total, string what)
    {
        foreach (var job in new[] { Receipts.Cp864(doc), Receipts.Cp1256(doc), Receipts.Utf8(doc) })
        {
            var e = Text(job, out var lines);
            Assert.Equal<string?>(null, ReceiptExtractor.NonSaleKind(lines), what + ": kind");
            Assert.True(!ReceiptExtractor.IsNonReceipt(lines, e), what + ": a receipt");
            Assert.Equal(inv, e.InvoiceNo, what + ": invoice");
            Assert.Equal<decimal?>(total, e.Total, what + ": total");
            Assert.True(e.Confidence >= DeskAgent.MinConfidence, what + ": confidence " + e.Confidence);
        }
    }

    static string[] Shop(string head, string inv, string total, params string[] tail) =>
        new[] { "سوبرماركت النور", head, "رقم الفاتورة: " + inv, "التاريخ: 11/12/2026  18:05", Row("شاي الغزالين  1", "3.000"), Row("الإجمالي:", total) }
            .Where(l => l.Length > 0).Concat(tail).ToArray();

    public static void TestRefundsAreNotSales()
    {
        NonSale(Shop("فاتورة مرتجع", "26516", "3.000 د.أ", Row("المبلغ المسترد", "3.000")), ReceiptExtractor.Refund, "مرتجع");
        NonSale(Shop("مرتجع عن فاتورة رقم 26515", "26516", "-3.000"), ReceiptExtractor.Refund, "مرتجع عن فاتورة");
        NonSale(Shop("مرتجع المبيعات", "26516", "11.600"), ReceiptExtractor.Refund, "مرتجع المبيعات");
        NonSale(Shop("فاتورة المرتجع", "26516", "11.600"), ReceiptExtractor.Refund, "فاتورة المرتجع");
        NonSale(Shop("فاتورة مرتجعات", "26516", "11.600"), ReceiptExtractor.Refund, "فاتورة مرتجعات");
        NonSale(Shop("مردودات مبيعات", "26516", "11.600"), ReceiptExtractor.Refund, "مردودات مبيعات");
        NonSale(Shop("إشعار دائن", "26516", "3.000"), ReceiptExtractor.Refund, "إشعار دائن");
        NonSale(Shop("استرجاع", "26516", "3.000"), ReceiptExtractor.Refund, "استرجاع");
        NonSale(new[] { "SMART MART", "*** REFUND ***", "Invoice No: 90413", Row("Total", "-7.500 JD") }, ReceiptExtractor.Refund, "REFUND");
        NonSale(new[] { "SMART MART", "RETURN", "Invoice No: 90413", Row("Total", "7.500 JD") }, ReceiptExtractor.Refund, "RETURN");
        NonSale(new[] { "SMART MART", "CREDIT NOTE", "Invoice No: 90413", Row("Total", "7.500 JD") }, ReceiptExtractor.Refund, "Credit Note");
        NonSale(new[] { "SMART MART", "Refund No: 90413", Row("Total", "7.500 JD") }, ReceiptExtractor.Refund, "Refund No");
        NonSale(new[] { "SMART MART", "Return No. 90413", Row("Total", "7.500 JD") }, ReceiptExtractor.Refund, "Return No.");
        NonSale(new[] { "SMART MART", "Return Invoice No 90413", Row("Total", "7.500 JD") }, ReceiptExtractor.Refund, "Return Invoice No");
    }

    public static void TestRefundWithLearnedTotalLabel()
    {
        // The shop's total label is «المبلغ» (not a standard label): the learned total line places the header.
        var sale = new[] { "رقم الفاتورة: 26515", "المبلغ: 5.000" };
        var inv = ReceiptExtractor.LearnInvoice(sale, 0)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(sale, 1)!.Value.field;
        var refund = new[] { "فاتورة مرتجع", "رقم الفاتورة: 26516", "المبلغ: 3.000" };
        var e = ReceiptExtractor.Extract(refund, inv, tot);
        Assert.Equal<decimal?>(3.000m, e.Total, "learned total read");
        Assert.True(ReceiptExtractor.IsNonReceipt(refund, e), "a refund under a learned label");
    }

    public static void TestSaleFootersAreNotRefunds()
    {
        Sale(Shop("", "26515", "3.000", "No refunds or exchanges"), "26515", 3.000m, "no refunds");
        Sale(Shop("", "26515", "3.000", "سياسة الإرجاع خلال 14 يوم"), "26515", 3.000m, "سياسة الإرجاع");
        Sale(Shop("", "26515", "3.000", "Return policy: within 7 days"), "26515", 3.000m, "return policy");
        Sale(Shop("", "26515", "3.000", "البضاعة المباعة لا ترد ولا تستبدل"), "26515", 3.000m, "لا ترد");
        // A refund word on a sale's own lines: the change, a zero refund line, an item, a footer below the total.
        Sale(Shop("", "26515", "3.000", Row("Cash", "10.250"), Row("Cash Return", "7.250")), "26515", 3.000m, "Cash Return");
        Sale(Shop("", "26515", "3.000", Row("Total Refund", "0.000")), "26515", 3.000m, "Total Refund 0.000");
        Sale(new[] { "سوبرماركت النور", "رقم الفاتورة: 26515", Row("شاي الغزالين  1", "3.000"), Row("شاي مرتجع", "1.000"), Row("الإجمالي:", "4.000") },
            "26515", 4.000m, "item «شاي مرتجع»");
        Sale(Shop("", "26515", "3.000", "Thank you, please return again"), "26515", 3.000m, "please return again");
        // The same policy lines printed in the header, above the total.
        Sale(Shop("No refunds or exchanges", "26515", "3.000"), "26515", 3.000m, "header no refunds");
        Sale(Shop("Items not refundable", "26515", "3.000"), "26515", 3.000m, "header not refundable");
        Sale(Shop("Non-refundable", "26515", "3.000"), "26515", 3.000m, "header non-refundable");
        Sale(Shop("No return", "26515", "3.000"), "26515", 3.000m, "header no return");
        Sale(Shop("البضاعة المباعة لا ترد", "26515", "3.000"), "26515", 3.000m, "header لا ترد");
        Sale(Shop("مرتجع: لا تستبدل", "26515", "3.000"), "26515", 3.000m, "header لا تستبدل");
        Sale(Shop("لا يسترد المبلغ", "26515", "3.000"), "26515", 3.000m, "header لا يسترد");
    }

    public static void TestHijriDatesAndDottedTimesAreNotReversed()
    {
        Sale(new[] { "سوبرماركت النور", "رقم الفاتورة: 26515", "التاريخ: 1448/06/10 هـ", Row("الإجمالي:", "3.000") }, "26515", 3.000m, "Hijri");
        Sale(new[] { "SMART MART", "Invoice No: 26515", "05.12.2026 09.30", Row("Total", "3.000") }, "26515", 3.000m, "dotted date and time");
    }

    public static void TestReportsAreNotSales()
    {
        NonSale(Shop("تقرير نهاية اليوم Z", "26515", "1215.750 د.أ"), ReceiptExtractor.Report, "Z same template");
        NonSale(new[] { "سوبرماركت النور", "من فاتورة رقم: 26401", "إلى فاتورة رقم: 26515", Row("الإجمالي", "1203.750") }, ReceiptExtractor.Report, "من فاتورة رقم");
        NonSale(Shop("إغلاق الوردية", "26515", "1203.750"), ReceiptExtractor.Report, "إغلاق الوردية");
        NonSale(new[] { "SMART MART", "X REPORT - SHIFT CLOSE", "Last Invoice No: 4471", Row("Net Total", "1203.750") }, ReceiptExtractor.Report, "X report");
        NonSale(new[] { "SMART MART", "Z REPORT", "Invoice No: 4471", Row("Total", "1203.750") }, ReceiptExtractor.Report, "Z REPORT");
        NonSale(new[] { "SMART MART", "End of Day", "Invoice No: 4471", Row("Total", "1203.750") }, ReceiptExtractor.Report, "End of Day");
    }

    public static void TestPreBillsAreNotSales()
    {
        NonSale(Shop("فاتورة مبدئية", "3321", "22.000"), ReceiptExtractor.PreBill, "فاتورة مبدئية");
        NonSale(Shop("غير مدفوعة", "3321", "22.000"), ReceiptExtractor.PreBill, "غير مدفوعة");
        NonSale(new[] { "SUFRA", "PRO-FORMA", "Bill No: 3321", Row("Total", "22.000") }, ReceiptExtractor.PreBill, "pro-forma");
        NonSale(new[] { "SUFRA", "CHECK", "Bill No: 3321", Row("Total", "22.000") }, ReceiptExtractor.PreBill, "CHECK before payment");
        // A check title with its payment is the paid bill; «Check No» on a paid bill is a number, not a pre-bill.
        Sale(new[] { "SUFRA", "CHECK", "Bill No: 3321", Row("Total", "22.000"), Row("Cash", "22.000") }, "3321", 22.000m, "CHECK paid");
        Sale(new[] { "مطعم سفرة", "CHECK", "رقم الفاتورة: 3321", Row("الإجمالي", "22.000"), "الدفع: كاش" }, "3321", 22.000m, "CHECK paid «كاش»");
        Sale(new[] { "SUFRA", "Check No: 3321   Bill No: 3321", Row("Total", "20.000") }, "3321", 20.000m, "Check No");
    }

    public static void TestNegativeTotalIsNeverPositive()
    {
        foreach (var t in new[] { "-3.000", "3.000-", "(3.000)", "- 3.000", "−3.000" })
        {
            var e = ReceiptExtractor.Extract(new[] { "Invoice No: 26516", Row("Total", t + " JD") });
            Assert.Equal<decimal?>(null, e.Total, "total " + t);
        }
        var r = ReceiptExtractor.Extract(new[] { "Invoice No: 26516", "Total", "-3.000" });
        Assert.Equal<decimal?>(null, r.Total, "negative on the next line");
        var leader = ReceiptExtractor.Extract(new[] { "Invoice No: 26516", "Total ---------- 3.000 JD" });
        Assert.Equal<decimal?>(3.000m, leader.Total, "leader dashes are not a minus");
    }

    public static void TestReversedDigitsGiveNoTotal()
    {
        // The POS reversed whole lines, digits too: 12.750 printed as «057.21», 26515 as «51562» (bench case A09).
        var doc = Shop("", "26515", "12.750 د.أ", Row("نقداً:", "20.000"), Row("الباقي:", "7.250"));
        var reversed = doc.Select(l => new string(l.Reverse().ToArray())).ToArray();
        var e = Text(Receipts.Cp1256(reversed), out _);
        Assert.Equal<decimal?>(null, e.Total, "reversed: no total");
        Sale(doc, "26515", 12.750m, "as printed");
    }

    public static void TestOcrTotalOneDigitOffIsRefused()
    {
        // Odoo render read with «1,725.00» as «1,725.68»: subtotal + tax disagree, the card line is one digit off.
        var p10 = new[] { "Ticket No: 263-1-000001", "Subtotal $ 1,560.06", "Tax 18% $ 225.08", "Total $ 1,725.68", "Card $ 1,725.08" };
        var e = ReceiptExtractor.Extract(p10, ocr: true);
        Assert.True(e.Total == null || e.TotalConfidence < DeskAgent.MinConfidence, "misread total refused: " + e.TotalConfidence);
        // A misread service line, but cash minus change confirms the total: kept.
        var cafe = new[] { "Invoice No: 4471", "Subtotal 6.500", "Service 10% 8.650", "Tax 16% 1.144", "Total 8.294 JD", "Cash 20.000", "Change 11.706" };
        var c = ReceiptExtractor.Extract(cafe, ocr: true);
        Assert.Equal<decimal?>(8.294m, c.Total, "cafe total");
        Assert.True(c.TotalConfidence >= DeskAgent.MinConfidence, "cafe confidence " + c.TotalConfidence);
    }

    public static void TestReversedLatinWordIsNoLabel()
    {
        // Photo read «ten Tea 27,00 LE»: «ten» reversed is «net», which must not make 27.000 the total (bench P07).
        var e = ReceiptExtractor.Extract(new[] { "Check No: 101", "ten Tea 27,00 LE 1", "Tet", "840.14 La" }, ocr: true);
        Assert.True(e.Total != 27.000m || e.TotalConfidence < DeskAgent.MinConfidence, "27.000 taken as the total at " + e.TotalConfidence);
    }

    static (DeskAgent agent, FakeHandler http, ConfigStore cfg, List<long> slips) Agent(IOcr? ocr = null)
    {
        var dir = Tmp.Dir();
        var now = DateTimeOffset.Parse("2026-12-11T18:00:00+03:00");
        var http = new FakeHandler();
        var cfg = new ConfigStore(Path.Combine(dir, "config.json"));
        cfg.Update(c =>
        {
            c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.FieldsConfirmed = true; c.ClaimBase = "https://daymanjo.com/c/shop/s/";
            c.CodePool = new() { new PoolCode { Code = "K7Q2M9XPA0", Until = now + DeskAgent.PoolLifetime } };
            c.ImageReceiptMinHeight = 300;
        });
        var slips = new List<long>();
        var agent = new DeskAgent(cfg, new DeskApiClient(new HttpClient(http), "https://t/api/desk"), new OfflineQueue(Path.Combine(dir, "q.json")),
            new RollingLog(Path.Combine(dir, "logs")), (seq, _) => { slips.Add(seq); return true; }, "2.5.0", () => now, ocr);
        return (agent, http, cfg, slips);
    }

    sealed class LinesOcr : IOcr
    {
        public string? Failure => null;
        public string[] Lines = Array.Empty<string>();
        public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image) =>
            Task.FromResult<IReadOnlyList<OcrLine>?>(Lines.Select((t, i) => new OcrLine(t, i * 10, i * 10 + 8)).ToList());
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult<IReadOnlyList<OcrLine>?>(null); // WO-139: no block read
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult(PerfectLine.Of(Lines, allowedChars));
        public string? LanguageTag => "test";
    }

    public static async Task TestAgentNeverRegistersNonSales()
    {
        var (agent, http, _, slips) = Agent();
        var r = await agent.ProcessJobAsync(Receipts.Cp864(Shop("تقرير نهاية اليوم Z", "26515", "1215.750 د.أ")), 5, 1, printer: "POS");
        Assert.True(r.NonReceipt && !r.QrPrinted && r.Status.Contains("تقرير"), "Z report: " + r.Status);
        r = await agent.ProcessJobAsync(Receipts.Ascii(new[] { "SMART MART", "*** REFUND ***", "Invoice No: 90413", Row("Total", "7.500 JD") }), 5, 2, printer: "POS");
        Assert.True(r.NonReceipt && !r.QrPrinted && r.Status.Contains("مرتجع"), "refund: " + r.Status);
        Assert.True(!http.Calls.Any(c => c.req.RequestUri!.AbsolutePath.EndsWith("/receipt")), "nothing sent to /receipt");
        Assert.Equal(0, slips.Count, "no slip");
    }

    public static async Task TestImageRefundVoidsItsInstantQr()
    {
        var ocr = new LinesOcr { Lines = Shop("فاتورة مرتجع", "26516", "3.000 د.أ") };
        var (agent, http, cfg, slips) = Agent(ocr);
        var r = await agent.ProcessJobAsync(Receipts.Raster(400), 5, 1, printer: "POS");
        Assert.Equal(1, slips.Count, "the instant slip printed before the OCR");
        Assert.True(r.NonReceipt && r.Status.Contains("مرتجع"), "status: " + r.Status);
        Assert.True(cfg.Current.VoidCodes.Contains("K7Q2M9XPA0"), "the printed code is voided");
        Assert.True(!http.Calls.Any(c => c.req.RequestUri!.AbsolutePath.EndsWith("/receipt")), "nothing sent to /receipt");
        Assert.Equal(0, cfg.Current.ImageOtherMaxHeight, "a refund never teaches the not-a-receipt height");
    }
}

/// <summary>WO-134: the SAFE-MISS causes of the receipt bench, fixed without weakening a safety rule.</summary>
public static class MissTests
{
    public static void TestLearnedTotalIgnoresCurrencyNoise()
    {
        // The owner confirmed «الإجمالي: 13.750 i.>» (OCR of «د.أ»); the next read gives «… La».
        var learnedOn = new[] { "Invoice No: 26514", "الإجمالي: 13.750 i.>" };
        var inv = ReceiptExtractor.LearnInvoice(learnedOn, 0)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(learnedOn, 1)!.Value.field;
        var e = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", "الإجمالي: 12.750 La" }, inv, tot, ocr: true);
        Assert.Equal<decimal?>(12.750m, e.Total, "total");
        Assert.True(e.TotalConfidence >= DeskAgent.MinConfidence, "confidence " + e.TotalConfidence);
        var cur = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", "الإجمالي: 12.750 دءأ" }, inv, tot, ocr: true);
        Assert.True(cur.Total == 12.750m && cur.TotalConfidence >= DeskAgent.MinConfidence, "«دءأ» is the currency one letter off");
        // Another label is still another label.
        var other = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", "الإجمالي العام: 12.750 La" }, inv, tot, ocr: true);
        Assert.True(other.TotalConfidence < ReceiptExtractor.LearnedConfidence, "«الإجمالي العام» is not the learned label");
    }

    public static void TestLearnedTotalNeverMatchesSubtotalOrTax()
    {
        var learnedOn = new[] { "Invoice No: 26514", "Total: 13.750 i.>" };
        var inv = ReceiptExtractor.LearnInvoice(learnedOn, 0)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(learnedOn, 1)!.Value.field;
        var ok = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", "Total: 12.750 La" }, inv, tot, ocr: true);
        Assert.Equal<decimal?>(12.750m, ok.Total, "the learned «Total» with other noise");
        foreach (var line in new[] { "Sub Total: 11.000", "Total VAT: 1.750", "Total Tax: 1.750", "Total Qty: 3.000", "Total Cash: 20.000" })
        {
            var e = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", line }, inv, tot, ocr: true);
            Assert.True(e.TotalConfidence < ReceiptExtractor.LearnedConfidence, "«" + line + "» is not the learned «Total»");
        }
        // A short word in front is part of the label: «S.Total» is a subtotal, learned or not.
        var plainTot = ReceiptExtractor.LearnTotal(new[] { "Invoice No: 26514", "Total 13.750" }, 1)!.Value.field;
        foreach (var s in new[] { "S.Total 9.000", "S/Total 9.000", "S.Total 9.000 JD", "S Total 9.000" })
        {
            var e = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", s, "VAT 1.440", "Totai 10.440" }, inv, plainTot, ocr: true);
            Assert.True(e.Total != 9.000m || e.TotalConfidence < DeskAgent.MinConfidence, "«" + s + "» taken as the learned «Total» at " + e.TotalConfidence);
        }
        foreach (var s in new[] { "S.Total 9.000", "S/Total 9.000", "S. Total 9.000" })
        {
            var e = ReceiptExtractor.Extract(new[] { "Invoice No: 26515", s, "VAT 1.440" });
            Assert.True(e.Total != 9.000m || e.TotalConfidence < DeskAgent.MinConfidence, "heuristics refuse «" + s + "»");
        }
    }

    public static void TestOcrLabelOneLetterOff()
    {
        var e = ReceiptExtractor.Extract(new[] { "رقم الغاتورة: 26515", "الاحمالى: 12.750" }, ocr: true);
        Assert.Equal("26515", e.InvoiceNo, "invoice through «الغاتورة»");
        Assert.Equal<decimal?>(12.750m, e.Total, "total through «الاحمالى»");
        Assert.True(e.Confidence >= DeskAgent.MinConfidence, "confidence " + e.Confidence);
        var text = ReceiptExtractor.Extract(new[] { "رقم الغاتورة: 26515", "الاحمالى: 12.750" });
        Assert.Equal<string?>(null, text.InvoiceNo, "text receipts keep exact labels");
        var item = ReceiptExtractor.Extract(new[] { "مياه قارورة 1 0.500", "Total 0.500" }, ocr: true);
        Assert.Equal<string?>(null, item.InvoiceNo, "a short word one letter off a label is not a label");
        var latin = ReceiptExtractor.Extract(new[] { "Invoise No: 4471", "Total 1.500" }, ocr: true);
        Assert.Equal<string?>(null, latin.InvoiceNo, "Latin labels are never fuzzy");
    }
    static void Inv(string expected, params string[] lines)
    {
        var e = ReceiptExtractor.Extract(lines.Append("Total 9.500").ToArray());
        Assert.Equal<string?>(expected, e.InvoiceNo, string.Join(" / ", lines));
        if (expected != null) Assert.True(e.InvoiceConfidence >= DeskAgent.MinConfidence, "confidence " + e.InvoiceConfidence + " for " + lines[0]);
    }

    public static void TestMoreInvoiceLabels()
    {
        Inv("119457", "رقم البون: 119457");
        Inv("119457", "البون 119457");
        Inv("11784733", "Transaction #: 11784733");
        Inv("11784733", "Trans # 11784733");
        Inv("263-1-000001", "Ticket 263-1-000001");
        Inv("F-397335438", "Order #F-397335438");
        Inv("26515", "فاتورة مبيعات", "الرقم: 26515");
        // Bare «الرقم» only as the whole label of its line.
        Inv(null, "الرقم الضريبي: 0123456");
        Inv(null, "الرقم الوطني 9871234567");
        var visual = ReceiptAnalyzer.Analyze(Receipts.Cp864(new[] { "فاتورة مبيعات", "الرقم: 26515", "المطلوب    9.500" }));
        Assert.Equal("26515", ReceiptExtractor.Extract(visual.Lines).InvoiceNo, "bare «الرقم» in CP864 visual order");
        // The new labels never outrank a printed invoice label; a bare «trans» is no label.
        Inv("26515", "فاتورة: 26515", "Transaction # 99887766");
        Inv("26515", "Transaction # 99887766", "فاتورة: 26515");
        Inv("26515", "Ticket No: 12", "Invoice: 26515");
        Inv("26515", "Trans Ref 77123", "Inv 26515");
        Inv(null, "Trans Ref 77123");
    }

    public static void TestFuzzyLabelsNeverTakeLookalikes()
    {
        foreach (var line in new[] { "رقم الزبون: 5544", "زبون رقم 5544" })
            Assert.Equal<string?>(null, ReceiptExtractor.Extract(new[] { line, "Total 9.500" }, ocr: true).InvoiceNo, "«" + line + "» is not «رقم البون»");
        var e = ReceiptExtractor.Extract(new[] { "رقم الفاتورة: 26515", "الرصيد المالي 120.000", "الاحمالى: 12.750" }, ocr: true);
        Assert.Equal<decimal?>(12.750m, e.Total, "«المالي» is not «اجمالي»");
        var alone = ReceiptExtractor.Extract(new[] { "رقم الفاتورة: 26515", "الرصيد المالي 120.000" }, ocr: true);
        Assert.True(alone.Total != 120.000m || alone.TotalConfidence < DeskAgent.MinConfidence, "«الرصيد المالي» is no total");
    }
    static byte[] Picture(int rows, int blankTail = 0)
    {
        var o = new List<byte> { 0x1B, 0x40, 0x1D, 0x76, 0x30, 0x00, 72, 0, (byte)((rows + blankTail) & 0xFF), (byte)((rows + blankTail) >> 8) };
        var rnd = new Random(rows);
        for (int i = 0; i < 72 * rows; i++) o.Add((byte)(rnd.Next(4) == 0 ? rnd.Next(1, 256) : 0));
        o.AddRange(new byte[72 * blankTail]);
        o.AddRange(new byte[] { 0x1D, 0x56, 0x42, 0x00 });
        return o.ToArray();
    }

    public static void TestLongBlankTailIsTrimmed()
    {
        var m = RasterDecoder.Decode(Picture(300, 25900));
        Assert.True(m != null, "a 26200-row page decodes");
        Assert.Equal(300 + RasterDecoder.BlankTailKeep, m!.Height, "the blank tail keeps 32 rows");
        Assert.Equal(300 + 150, RasterDecoder.Decode(Picture(300, 150))!.Height, "a short blank tail is kept whole");
    }

    sealed class PageOcr : IOcr
    {
        public string? Failure => null;
        public Func<int, string[]?> ByHeight = _ => null;
        IReadOnlyList<string>? _last;
        public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image)
        {
            var r = ByHeight(image.Width > 576 ? image.Height / 2 : image.Height);
            if (r != null && image.Height >= 100) _last = r;
            return Task.FromResult<IReadOnlyList<OcrLine>?>((r ?? Array.Empty<string>()).Select((t, i) => new OcrLine(t, i * 10, i * 10 + 8)).ToList());
        }
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult<IReadOnlyList<OcrLine>?>(null); // WO-139: no block read
        public Func<string, string?>? Line; // WO-139: a row read other than the page's value
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult(Line != null ? Line(allowedChars) : PerfectLine.Of(_last, allowedChars));
        public string? LanguageTag => "test";
    }

    static (DeskAgent, FakeHandler) PageAgent(PageOcr ocr, Action<ConfigStore>? config = null)
    {
        var dir = Tmp.Dir();
        var http = new FakeHandler();
        http.Respond = (r, body) => r.RequestUri!.AbsolutePath.EndsWith("/receipt")
            ? FakeHandler.Json(200, "{\"code\":\"SRVRC0DE11\",\"claimUrl\":\"https://daymanjo.com/c/shop/s/SRVRC0DE11\",\"expiresAt\":\"x\",\"already\":false}")
            : FakeHandler.Json(200, "{}");
        var cfg = new ConfigStore(Path.Combine(dir, "config.json"));
        cfg.Update(c => { c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.FieldsConfirmed = true; c.ClaimBase = "https://daymanjo.com/c/shop/s/"; });
        config?.Invoke(cfg);
        var agent = new DeskAgent(cfg, new DeskApiClient(new HttpClient(http), "https://t/api/desk"), new OfflineQueue(Path.Combine(dir, "q.json")),
            new RollingLog(Path.Combine(dir, "logs")), (_, _) => true, "2.5.0", () => DateTimeOffset.Parse("2026-12-11T18:00:00+03:00"), ocr);
        return (agent, http);
    }

    /// <summary>2.5.24, field: the picture read lost the total's point on every receipt («المجموع الكلي 125» for 1.25), two copies on one paper.</summary>
    static string[] LostPoint(string item, string total, string no = "50") => new[] { "عين الباشا - الشارع الرئيسي", "رقم الفاتورة " + no, "تاريخ الفاتورة 26/12/2026 2206 ll ai", "المستخدم صباحي",
        "ضف التمادةا ast ani الأجماني", item, "المجموع الكلي " + total, "خدمة التوصيل : 818188+5اء", "دقائق الانتظار اغتنمها بالأستغفار" };

    public static async Task TestLostPointComesBackFromTheItems()
    {
        var one = LostPoint("مياه |1.25 |0.25 |5.00", "125");
        foreach (var page in new[] { one, one.Concat(one).ToArray() })
        {
            var ocr = new PageOcr { ByHeight = _ => page };
            var (agent, http) = PageAgent(ocr);
            await agent.ProcessJobAsync(Picture(900), 5, 1, printer: "POS");
            Assert.Equal(1, Sent(http).Count, "registered once, " + page.Length + " lines");
            Assert.True(Sent(http)[0].Contains("1.25") && !Sent(http)[0].Contains("125.0") && Sent(http)[0].Contains("\"50\""), "1.25 on 50: " + Sent(http)[0]);
        }
        // The confirmation shows and learns the repaired amount.
        {
            var (agent, _) = PageAgent(new PageOcr { ByHeight = _ => one.Concat(one).ToArray() }, c => c.Update(x => x.FieldsConfirmed = false));
            await agent.ProcessJobAsync(Picture(900), 5, 1, printer: "POS");
            var p = agent.PendingConfirmation!;
            Assert.Equal<decimal?>(1.25m, p.Total, "the window's total");
            Assert.Equal<string?>(null, agent.ConfirmFields(p, p.InvoiceLine, p.TotalLine), "it saves");
        }
        // Without the proof nothing registers: an item misread, no item with its price, another total.
        foreach (var bad in new[] { LostPoint("مياه |1.26 |0.25 |5.00", "125"), LostPoint("مياه", "125"), LostPoint("مياه |1.25 |0.25 |5.00", "135"), LostPoint("مياه |1.25 |0.25 |5.00", "1250 125") })
        {
            var (agent, http) = PageAgent(new PageOcr { ByHeight = _ => bad });
            await agent.ProcessJobAsync(Picture(900), 5, 1, printer: "POS");
            Assert.Equal(0, Sent(http).Count, "no proof, no receipt: " + bad[5] + " / " + bad[6]);
        }
    }

    static List<string> Sent(FakeHandler http) => http.Calls.Where(c => c.req.RequestUri!.AbsolutePath.EndsWith("/receipt")).Select(c => c.body).ToList();

    public static async Task TestBrowserPagesSentAsJobsAreJoined()
    {
        var ocr = new PageOcr { ByHeight = h => h == 1600 ? new[] { "سوبرماركت النور", "رقم الفاتورة: 26515", "خبز عربي 1 0.700" }
            : h == 400 ? new[] { "حليب 1 12.050", "الإجمالي: 12.750 د.أ" } : null };
        var (agent, http) = PageAgent(ocr);
        var p1 = agent.ProcessJobAsync(Picture(1600), 5, 1, printer: "POS");
        await Task.Delay(300);
        var p2 = agent.ProcessJobAsync(Picture(400), 5, 2, printer: "POS");
        var r = await Task.WhenAll(p1, p2);
        var sent = Sent(http);
        Assert.Equal(1, sent.Count, "one registration");
        Assert.True(sent[0].Contains("\"invoiceNo\":\"26515\"") && sent[0].Contains("\"amount\":\"12.750\""), "joined values: " + sent[0]);
        Assert.True(r[0].NonReceipt && r[0].Status.Contains("الصفحة الأولى"), "page 1: " + r[0].Status);
    }

    public static async Task TestBrowserPagesMisreadRegistersNothing()
    {
        // WO-139: each page found one field; every read but the page read gives another value (26516 / 12.150): the
        // pages still join, and nothing registers (each page's one field is re-read with the 2-of-3 rule).
        var ocr = new PageOcr
        {
            ByHeight = h => h == 1600 ? new[] { "سوبرماركت النور", "رقم الفاتورة: 26515", "خبز عربي 1 0.700" }
                : h == 400 ? new[] { "حليب 1 12.050", "الإجمالي: 12.750 د.أ" } : new[] { "رقم الفاتورة: 26516", "الإجمالي: 12.150 د.أ" },
            Line = chars => chars.Contains('A') ? "26516" : "12.150",
        };
        var (agent, http) = PageAgent(ocr);
        var p1 = agent.ProcessJobAsync(Picture(1600), 5, 1, printer: "POS");
        await Task.Delay(300);
        var p2 = agent.ProcessJobAsync(Picture(400), 5, 2, printer: "POS");
        var r = await Task.WhenAll(p1, p2);
        Assert.Equal(0, Sent(http).Count, "a misread page registers nothing: " + string.Join(" | ", Sent(http)));
        Assert.True(r[0].NonReceipt, "page 1 still joined: " + r[0].Status);
    }

    public static async Task TestFieldsConfirmedDuringOcrRegisterNothing()
    {
        // WO-139: the owner confirms the fields while a receipt is read: the values the newer config extracts (5120) were
        // never re-read; only the values ReadTwiceAsync verified (26515 / 4.000) may register.
        var page = new[] { "رقم الطلب: 5120", "رقم الفاتورة: 26515", "الإجمالي: 4.000 د.أ" };
        ConfigStore? cfg = null;
        var ocr = new PageOcr { ByHeight = h => h == 600 ? page : null };
        ocr.Line = chars =>
        {
            cfg!.Update(c => c.LearnedInvoice = ReceiptExtractor.LearnInvoice(page, 0)!.Value.field);
            return chars.Contains('A') ? "26515" : "4.000";
        };
        var (agent, http) = PageAgent(ocr, c => cfg = c);
        Assert.Equal("26515", ReceiptExtractor.Extract(page, ocr: true).InvoiceNo, "before the confirmation");
        Assert.Equal("5120", ReceiptExtractor.Extract(page, ReceiptExtractor.LearnInvoice(page, 0)!.Value.field, null, ocr: true).InvoiceNo, "after it");
        await agent.ProcessJobAsync(Picture(600), 5, 1, printer: "POS");
        Assert.Equal(0, Sent(http).Count, "an unverified value registers nothing: " + string.Join(" | ", Sent(http)));

        // Control: without the confirmation during the OCR, the verified values register.
        ocr.Line = chars => chars.Contains('A') ? "26515" : "4.000";
        var (agent2, http2) = PageAgent(ocr);
        await agent2.ProcessJobAsync(Picture(600), 5, 1, printer: "POS");
        Assert.True(Sent(http2).Count == 1 && Sent(http2)[0].Contains("\"invoiceNo\":\"26515\""), "verified values register: " + string.Join(" | ", Sent(http2)));
    }

    public static async Task TestNoInstantQrBetweenBrowserPages()
    {
        var ocr = new PageOcr { ByHeight = h => h == 2000 ? new[] { "سوبرماركت النور", "رقم الفاتورة: 26515", "خبز عربي 1 0.700" }
            : h == 500 ? new[] { "حليب 1 12.050", "الإجمالي: 12.750 د.أ" } : null };
        var dir = Tmp.Dir();
        var now = DateTimeOffset.Parse("2026-12-11T18:00:00+03:00");
        var http = new FakeHandler();
        var cfg = new ConfigStore(Path.Combine(dir, "config.json"));
        cfg.Update(c =>
        {
            c.DeviceToken = "tok"; c.SamplesSent = DeskAgent.FirstSamples; c.FieldsConfirmed = true; c.ClaimBase = "https://daymanjo.com/c/shop/s/";
            c.CodePool = new[] { "K7Q2M9XPA0", "K7Q2M9XPA2" }.Select(x => new PoolCode { Code = x, Until = now + DeskAgent.PoolLifetime }).ToList();
            c.ImageReceiptMinHeight = 300;
        });
        var slips = new List<long>();
        var agent = new DeskAgent(cfg, new DeskApiClient(new HttpClient(http), "https://t/api/desk"), new OfflineQueue(Path.Combine(dir, "q.json")),
            new RollingLog(Path.Combine(dir, "logs")), (seq, _) => { lock (slips) slips.Add(seq); return true; }, "2.5.0", () => now, ocr);
        var p1 = agent.ProcessJobAsync(Picture(2000), 5, 1, printer: "POS");
        await Task.Delay(300);
        var p2 = agent.ProcessJobAsync(Picture(400, blankTail: 100), 5, 2, printer: "POS");
        await Task.WhenAll(p1, p2);
        Assert.True(!slips.Contains(1), "no instant QR after page 1 (its ink reaches the bottom edge)");
        Assert.True(slips.Contains(2), "the last page's instant QR prints");
        Assert.Equal(0, cfg.Current.VoidCodes.Count, "no dead code between the pages");

        // A tight-cropped receipt (ink to its bottom edge, shorter than a page) keeps its instant QR.
        slips.Clear();
        ocr.ByHeight = h => h == 600 ? new[] { "رقم الفاتورة: 26517", "الإجمالي: 4.000 د.أ" } : null;
        await agent.ProcessJobAsync(Picture(600), 5, 3, printer: "POS2");
        Assert.True(slips.Contains(3), "a tight-cropped receipt prints its instant QR");
    }

    public static async Task TestTwoReceiptPagesAreNotJoined()
    {
        // The next picture carries its own invoice number: another receipt, never joined.
        var ocr = new PageOcr { ByHeight = h => h == 1600 ? new[] { "رقم الفاتورة: 26515", "خبز عربي 1 0.700" }
            : h == 400 ? new[] { "رقم الفاتورة: 26516", "الإجمالي: 3.000 د.أ" } : null };
        var (agent, http) = PageAgent(ocr);
        var p1 = agent.ProcessJobAsync(Picture(1600), 5, 1, printer: "POS");
        await Task.Delay(300);
        var p2 = agent.ProcessJobAsync(Picture(400), 5, 2, printer: "POS");
        await Task.WhenAll(p1, p2);
        var sent = Sent(http);
        Assert.Equal(1, sent.Count, "only the second receipt registers");
        Assert.True(sent[0].Contains("\"invoiceNo\":\"26516\"") && sent[0].Contains("\"amount\":\"3.000\""), "values: " + sent[0]);
    }
    public static void TestGeneralTotalAfterDeliveryFee()
    {
        foreach (var job in new[] { Receipts.Cp864(Delivery), Receipts.Cp1256(Delivery) })
        {
            var e = ReceiptExtractor.Extract(ReceiptAnalyzer.Analyze(job).Lines);
            Assert.Equal<decimal?>(74.500m, e.Total, "«الإجمالي العام» wins");
            Assert.True(e.Confidence >= DeskAgent.MinConfidence, "confidence " + e.Confidence);
        }
    }

    static readonly string[] Delivery =
    {
        "مطعم الريم - توصيل", "رقم الطلب: 5120", "شاورما عائلي  3        45.000", "مشاوي مشكلة  1         22.500",
        "الإجمالي                67.500", "رسوم التوصيل             7.000", "الإجمالي العام          74.500",
    };
    static MonoBitmap Checker(int w, int h)
    {
        var m = new MonoBitmap(w, h);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if ((x / 8 + y / 8) % 2 == 0) m.Pixels[y * w + x] = 1;
        return m;
    }

    static byte[] Rows(MonoBitmap m, int y)
    {
        var o = new byte[(m.Width + 7) / 8];
        for (int x = 0; x < m.Width; x++) if (m[x, y]) o[x / 8] |= (byte)(0x80 >> (x % 8));
        return o;
    }

    public static void TestStarRasterDecodes()
    {
        var m = Checker(576, 120);
        var o = new List<byte> { 0x1B, 0x40 };
        o.AddRange(System.Text.Encoding.ASCII.GetBytes("\x1b*rR\x1b*rA\x1b*rP0\0"));
        for (int y = 0; y < m.Height; y++) { o.AddRange(new byte[] { (byte)'b', 72, 0 }); o.AddRange(Rows(m, y)); }
        o.AddRange(System.Text.Encoding.ASCII.GetBytes("\x1b*re1\0\x1b*rB"));
        Same(m, o.ToArray(), "Star Line-mode raster");

        var p = new List<byte> { 0x1B, 0x40, 0x1B, 0x1D, 0x53, 1, 72, 0, 120, 0, 0 };
        for (int y = 0; y < m.Height; y++) p.AddRange(Rows(m, y));
        Same(m, p.ToArray(), "StarPRNT raster");
    }

    static void Same(MonoBitmap want, byte[] job, string what)
    {
        var a = ReceiptAnalyzer.Analyze(job);
        Assert.Equal(ReceiptKind.Image, a.Kind, what + ": kind");
        var got = RasterDecoder.Decode(job);
        Assert.True(got != null && got.Width == want.Width && got.Height == want.Height && got.Pixels.SequenceEqual(want.Pixels), what + ": picture");
    }

    public static void TestStarCodePageCommandIsNotText()
    {
        var job = new List<byte> { 0x1B, 0x40, 0x1B, 0x1D, 0x74, 14 };
        job.AddRange(System.Text.Encoding.ASCII.GetBytes("Invoice No: 4471\nTotal 9.500\n"));
        Assert.Equal(0, EscPosParser.Parse(job.ToArray()).UnknownControls, "ESC GS t n is a command");
    }
    public static void TestHugeRasterSizesFinishFast()
    {
        // x * y past int.MaxValue (65535 x 65535 wraps to -131071): the parser must never step backwards.
        var pad = Enumerable.Repeat((byte)'A', 140000).ToArray();
        foreach (var head in new[] { new byte[] { 0x1B, 0x1D, 0x53, 1, 0xFF, 0xFF, 0xFF, 0xFF, 0 }, new byte[] { 0x1D, 0x76, 0x30, 0, 0xFF, 0xFF, 0xFF, 0xFF },
            new byte[] { 0x1B, 0x1D, 0x53, 1, 0xFF, 0xFF, 0x01, 0x80, 0 }, new byte[] { 0x1D, 0x76, 0x30, 0, 0x00, 0x80, 0x00, 0x80 } })
        {
            var job = pad.Concat(head).Concat(new byte[64]).ToArray();
            var t = Task.Run(() => (EscPosParser.Parse(job), ReceiptAnalyzer.Analyze(job)));
            Assert.True(t.Wait(TimeSpan.FromSeconds(5)), "parse of malformed raster sizes finishes");
            Assert.Equal(0, t.Result.Item1.RasterPieces.Count, "no raster piece past the end");
        }
    }

    sealed class HeaderLostOcr : IOcr
    {
        public string? Failure => null;
        public int Page = 400;
        public Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image)
        {
            int k = image.Height / Page; // 1x or 2x page
            IReadOnlyList<OcrLine> r = image.Height % Page == 0 && k is 1 or 2
                ? new[] { new OcrLine("الإجمالي: 12.750", 300 * k, 320 * k) }          // the page read drops the header
                : new[] { new OcrLine("رقم الفاتورة: 26515", 10, 30) };                 // the header band read alone
            return Task.FromResult<IReadOnlyList<OcrLine>?>(r);
        }
        // WO-139: the rows read again on their own read right.
        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Task.FromResult<IReadOnlyList<OcrLine>?>(null); // WO-139: no block read
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Task.FromResult<string?>(allowedChars.Contains('A') ? "26515" : "12.750");
        public string? LanguageTag => "test";
    }

    public static async Task TestHeaderBlockLostByThePageIsReadAlone()
    {
        var m = new MonoBitmap(576, 400);
        var rnd = new Random(3);
        for (int y = 0; y < 340; y++) for (int x = 0; x < 576; x++) if (rnd.Next(5) == 0) m.Pixels[y * 576 + x] = 1;
        var (first, second, _) = await OcrText.ReadTwiceAsync(new HeaderLostOcr(), m, null, null);
        var a = ReceiptExtractor.Extract(first!, ocr: true);
        var b = ReceiptExtractor.Extract(second!, ocr: true);
        Assert.Equal("26515", a.InvoiceNo, "header read alone");
        Assert.True(ReceiptExtractor.SameRead(a, b), "both reads");
        Assert.Equal<decimal?>(12.750m, a.Total, "total");
    }
}





