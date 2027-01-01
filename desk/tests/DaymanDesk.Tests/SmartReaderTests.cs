using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>D3-1: the universal receipt reader. Every receipt here is invented.</summary>
public static class SmartReaderTests
{
    static readonly DateTime Now = new(2026, 12, 25, 18, 5, 0);

    static ReceiptPage Page(params string[] lines) => ReceiptPage.FromLines(lines);
    static ReceiptPage Ocr(params string[] lines) => ReceiptPage.FromLines(lines, "ocr", exact: false);
    static ReceiptPage WithCode(string code, params string[] lines) =>
        new(ReceiptPage.FromLines(lines).Runs, "emf", true, 0, new[] { code });

    static ReadResult Read(ReceiptPage p, ReaderMemory? m = null, DateTime? now = null) => SmartReader.Read(p, m ?? new ReaderMemory(), now ?? Now);

    static void Sure(decimal total, string? no, ReceiptPage p, string what, ReaderMemory? m = null, DateTime? now = null)
    {
        var r = Read(p, m, now);
        string say = $"{what} [{r.Kind} {r.Total} {r.TotalWhy} | {r.InvoiceNo} {r.InvoiceWhy}{(r.Old ? " old" : "")}]";
        Assert.Equal<decimal?>(total, r.Total, say);
        Assert.True(r.TotalCertain, say + " total certain");
        if (no != null) { Assert.Equal(no, r.InvoiceNo, say); Assert.True(!r.InvoiceMade, say + " not made"); }
        Assert.True(r.Certain, say + " certain");
    }

    static void NotSure(ReceiptPage p, string what, ReaderMemory? m = null, DateTime? now = null)
    {
        var r = Read(p, m, now);
        Assert.True(!r.Certain, $"{what}: must not be certain [{r.Kind} {r.Total} {r.TotalWhy} | {r.InvoiceNo} {r.InvoiceWhy}]");
    }

    // ---- Evidence ----

    public static void TestItemsAddUpToTheTotal()
    {
        Sure(5.750m, "10432", Page("مطعم الزيتونة", "رقم الفاتورة: 10432", "التاريخ: 25/12/2026  18:02", "شاورما عربي   2   2.500   5.000", "بيبسي   1   0.750   0.750", "المجموع: 5.750", "شكرا لزيارتكم"), "arabic items");
        Sure(23.70m, "INV-2291", Page("CORNER DELI", "Invoice No: INV-2291", "25/12/2026 18:02", "Bagel   3   2.40   7.20", "Soup    2   5.25  10.50", "Tea     4   1.50   6.00", "Total             23.70"), "english items");
    }

    public static void TestTaxServiceAndDiscountLeadToThePayableTotal()
    {
        Sure(11.600m, "77", Page("Invoice No 77", "25/12/2026 18:00", "Burger  2  4.000  8.000", "Cola    2  1.000  2.000", "Subtotal   10.000", "Sales tax 16%   1.600", "Grand Total   11.600 JOD"), "tax on top");
        Sure(22.77m, "501", Page("Bill No: 501  25/12/2026 18:00", "Pasta  1  12.00  12.00", "Pizza  1  11.00  11.00", "Sub Total  23.00", "Discount 10%  -2.30", "Service charge 10%  2.07", "Total  22.77"), "discount and service");
        Sure(8.500m, "12", Page("فاتورة رقم 12", "2026/12/25 17:59", "منسف  1  7.000  7.000", "المجموع  7.000", "التوصيل  1.500", "الصافي المطلوب  8.500"), "delivery");
    }

    public static void TestTaxInsideThePrices() =>
        Sure(42.90m, "R000117", Page("TAX INVOICE", "Receipt No R000117", "25-12-26 14:49", "Socks 1 X 9.50  9.50", "Belt 1 X 22.90  22.90", "Hat 1 X 10.50  10.50", "ITEM(S) : 3", "TOTAL INCL. GST@6%  RM 42.90", "CASH  RM 50.00", "CHANGE  RM 7.10", "GST @6% INCLUDED IN TOTAL  RM 2.43"), "tax inside");

    public static void TestCashRounding()
    {
        Sure(80.90m, "CS00031", Page("DOC NO CS00031", "DATE 25/12/2026", "Seat cover  1  80.91  80.91", "TOTAL SALES (EXCLUDING GST) : 80.91", "ROUNDING  -0.01", "TOTAL SALES (INCLUSIVE OF GST) : 80.90", "CASH : 100.00", "CHANGE : 19.10"), "printed rounding");
        Sure(102.40m, "10803", Page("CHK 10803", "25/12/2026 18:40", "Juice 1 12.95 12.95", "Chips 1 16.95 16.95", "Bowl 1 57.90 57.90", "SUBTOTAL 87.80", "10% SRV CHG 8.78", "GST @6% 5.81", "TOTAL: 102.39", "0.01", "TOTAL 102.40"), "rounding without a word");
        Sure(12.35m, "881", Page("Invoice 881", "25/12/2026 10:00", "Pencil 1 1.49 1.49", "Marker 1 5.89 5.89", "Ruler 1 4.99 4.99", "TOTAL 12.37", "ROUNDING ADJUSTMENT -0.02", "CASH 50.00", "CHANGE 37.65"), "the payable total printed nowhere");
    }

    public static void TestPaymentsProveTheTotal()
    {
        Sure(16.670m, "9", Page("فاتورة رقم: 9", "25/12/2026 18:01", "المجموع: 16.670", "نقدا: 20.000", "الباقي: 3.330"), "paid less change");
        Sure(31.45m, "4410", Page("Invoice # 4410", "25/12/2026 18:01", "TOTAL 31.45", "CASH 20.00", "VISA 11.45"), "two payments");
    }

    static string Tlv(params (int tag, string value)[] tags)
    {
        var b = new List<byte>();
        foreach (var (tag, value) in tags) { var v = Encoding.UTF8.GetBytes(value); b.Add((byte)tag); b.Add((byte)v.Length); b.AddRange(v); }
        return Convert.ToBase64String(b.ToArray());
    }

    public static void TestTaxQrCodes()
    {
        string[] bare = { "مؤسسة الواحة", "فاتورة ضريبية مبسطة رقم 5519", "25/12/2026 18:00", "قهوة  57.50", "المبلغ 57.50" };
        Sure(57.50m, "5519", WithCode(Tlv((1, "Oasis"), (2, "310122393500003"), (3, "2026-12-25T15:00:00Z"), (4, "57.50"), (5, "7.50")), bare), "zatca");
        Sure(57.50m, "5519", WithCode(Tlv((1, "Oasis"), (2, "310122393500003"), (9, "x"), (4, "57.5"), (5, "7.50"), (200, "?")), bare), "unknown tags");
        Sure(120.00m, "A-88", WithCode("https://tax.example/q?no=A-88&s=120.00&t=20261225T1800", "Receipt A-88", "25/12/2026 18:00", "Lamp 120.00", "120.00"), "a url with the amount");
        // A code that says another amount than the paper proves nothing about it.
        NotSure(WithCode(Tlv((1, "Oasis"), (2, "310122393500003"), (3, "2026-12-25T15:00:00Z"), (4, "99.00"), (5, "7.50")), bare), "code of another sale");
        foreach (var junk in new[] { "", "AAAA", "====", "{", "{\"a\":", "http://x?&&==", "A:*B:", new string('Q', 9000), "AQ==", "\u0001\u0002" }) Read(WithCode(junk, bare));
    }

    public static void TestBarcodeThatIsAlsoPrinted()
    {
        var r = Read(WithCode("0072215", "CORNER DELI", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00", "0072215"));
        Assert.Equal("0072215", r.InvoiceNo, "barcode number");
        Assert.True(r.Certain, "barcode certain " + r.InvoiceWhy);
    }

    /// <summary>«25,000», «25.000», «25,000.00», «٢٥٬٠٠٠»: what the marks mean is the shop's habit, told by its own paper.</summary>
    public static void TestThousandsAndFractions()
    {
        // Iraq: no fractions, whichever mark parts the thousands.
        foreach (var (a, b, t, paid, rest) in new[] { ("10,000", "15,000", "25,000", "50,000", "25,000"), ("10.000", "15.000", "25.000", "50.000", "25.000"), ("١٠٬٠٠٠", "١٥٬٠٠٠", "٢٥٬٠٠٠", "٥٠٬٠٠٠", "٢٥٬٠٠٠"), ("١٠,٠٠٠", "١٥,٠٠٠", "٢٥,٠٠٠", "٥٠,٠٠٠", "٢٥,٠٠٠") })
        {
            Sure(25000m, "7712", Page("مطعم دجلة", "فاتورة رقم 7712", "25/12/2026 18:00", "كباب  " + a, "مشويات  " + b, "المجموع الكلي  " + t + " د.ع", "نقدا  " + paid, "الباقي  " + rest), "iraq " + t);
            Sure(25000m, "7712", Page("DIJLA GRILL", "Invoice No 7712", "25/12/2026 18:00", "Kebab  " + a, "Grill  " + b, "Total  " + t + " IQD", "Cash  " + paid, "Change  " + rest), "iraq in english " + t);
        }
        // Jordan: three decimals. The Emirates and Saudi Arabia: two.
        Sure(25.000m, "7712", Page("مطعم الندى", "فاتورة رقم 7712", "25/12/2026 18:00", "كباب  10.000", "مشويات  15.000", "المجموع الكلي  25.000 د.أ", "نقدا  50.000", "الباقي  25.000"), "jordan");
        Sure(25.000m, "7712", Page("مطعم الندى", "فاتورة رقم 7712", "25/12/2026 18:00", "كباب  ١٠٫٠٠٠", "مشويات  ١٥٫٠٠٠", "المجموع الكلي  ٢٥٫٠٠٠ دينار اردني", "نقدا  ٥٠٫٠٠٠", "الباقي  ٢٥٫٠٠٠"), "jordan, arabic digits");
        Sure(25000.00m, "7712", Page("PALM JEWELS", "Tax Invoice 7712", "25/12/2026 18:00", "Ring  10,000.00", "Chain  15,000.00", "Total AED  25,000.00", "Visa  25,000.00"), "emirates");
        Sure(26250.00m, "7712", Page("PALM JEWELS", "Tax Invoice 7712", "25/12/2026 18:00", "Ring  10,000.00", "Chain  15,000.00", "Sub Total  25,000.00", "VAT 5%  1,250.00", "Total AED  26,250.00", "Visa  26,250.00"), "emirates with tax");
        Sure(1250.500m, "7712", Page("مطعم الندى", "فاتورة رقم 7712", "25/12/2026 18:00", "حجز قاعة  1,200.000", "ضيافة  50.500", "المجموع  1,250.500 JOD", "نقدا  1,250.500"), "jordan with thousands");
        // No currency on the paper: the shop's own scale decides (the program starts with dinars of three decimals, and learns another).
        var open = Page("GRILL", "Invoice No 7712", "25/12/2026 18:00", "Kebab  10,000", "Grill  15,000", "Total  25,000");
        Sure(25000m, "7712", open, "no currency", new ReaderMemory { Decimals = 0 });
        Sure(25.000m, "7712", open, "no currency, a shop in Jordan", new ReaderMemory { Decimals = 3 });
    }

    /// <summary>Every amount of the foot is told from the total, in either language.</summary>
    public static void TestTheFootOfAReceipt()
    {
        Sure(27.840m, "7712", Page("مطعم الندى", "رقم الطلب 91", "فاتورة رقم 7712", "25/12/2026 18:00", "كباب  2  5.000  10.000", "مشويات  1  20.000  20.000", "المجموع الفرعي  30.000", "خصم 20%  6.000", "ضريبة المبيعات 16%  3.840", "الإجمالي  27.840", "المدفوع  50.000", "الباقي  22.160"), "arabic");
        Sure(26.46m, "INV-7712", Page("PALM CAFE", "Order No 91", "Invoice No INV-7712", "25/12/2026 18:00", "Latte  2  9.00  18.00", "Cake  1  10.00  10.00", "Sub Total  28.00", "Discount  2.80", "VAT 5%  1.26", "Grand Total  26.46", "Cash  30.00", "Change  3.54"), "english");
    }

    // ---- Traps ----

    public static void TestWordsThatLookLikeTheTotal()
    {
        string[] Foot(params string[] foot) => new[] { "Invoice No 300", "25/12/2026 11:00", "Rice 2 3.10 6.20", "Milk 3 1.45 4.35" }.Concat(foot).ToArray();
        Sure(10.55m, "300", Page(Foot("TOTAL QTY 5", "TOTAL 10.55")), "total qty");
        Sure(10.55m, "300", Page(Foot("TOTAL ITEMS 2", "TOTAL 10.55", "TOTAL SAVINGS 1.20")), "items and savings");
        Sure(9.55m, "300", Page(Foot("SUB TOTAL 10.55", "DISCOUNT 1.00", "TOTAL 9.55")), "sub total");
        Sure(11.18m, "300", Page(Foot("TOTAL EXCL. GST 10.55", "GST 6% 0.63", "TOTAL INCL. GST 11.18")), "excl and incl");
        Sure(25.10m, "300", Page("Invoice No 300", "25/12/2026 11:00", "Fan 1 25.10 25.10", "TOTAL 25.10", "TOTAL (INCLUDED GST 6%): 1.42"), "the tax inside named total");
        Sure(60.00m, "0042", Page("FİŞ NO 0042", "25/12/2026 11:00", "EKMEK  *12,00", "PEYNİR  *48,00", "TOPKDV  *5,45", "TOPLAM  *60,00", "NAKİT  *60,00"), "topkdv");
        Sure(24.00m, "188", Page("Facture n° 188", "25/12/2026 11:00", "Menu midi 2 x 10,00  20,00", "TOTAL HT  20,00 €", "TVA 20%  4,00 €", "TOTAL TTC  24,00 €"), "ht and ttc");
        Sure(118.900m, "71", Page("فاتورة رقم 71", "25/12/2026 11:00", "طاولة  1  102.500  102.500", "الإجمالي قبل الضريبة  102.500", "ضريبة المبيعات 16%  16.400", "الإجمالي  118.900"), "before tax");
    }

    public static void TestOtherNumbersAreNotTheInvoiceNumber()
    {
        Sure(5.000m, "3307", Page("هاتف 0791234567", "الرقم الضريبي 12345678", "رقم الطلب 17", "طاولة 5  الكاشير 2", "رقم الفاتورة 3307", "25/12/2026 18:00", "كنافة 2 2.500 5.000", "المجموع 5.000"), "arabic numbers");
        Sure(12.00m, "88123", Page("Tel: 06 555 1234", "VAT No: 300011112222003", "Order #45  Table 9", "Cashier: 12", "Invoice No: 88123", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00"), "english numbers");
        // Labels in one row, values under them.
        Sure(12.00m, "88124", Page("Date          Invoice No    Cashier", "25/12/2026    88124         Omar", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00"), "labels above values");
        // Only an order number: never taken for the invoice's, the number is made.
        var r = Read(Page("Order No 45", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00"));
        Assert.True(r.Certain && r.InvoiceMade, "order number only: made, got " + r.InvoiceNo + " " + r.InvoiceWhy);
    }

    // ---- One shop's papers ----

    static string[] Sale(int no, int minute, string label, params decimal[] prices)
    {
        var l = new List<string> { "BLUE DOOR BAKERY", "12 Harbour Street" };
        if (label.Length > 0 || no > 0) l.Add(label + (label.Length > 0 ? " " : "") + no.ToString(CultureInfo.InvariantCulture));
        l.Add("25/12/2026  " + new DateTime(2026, 12, 25, 9, 0, 0).AddMinutes(minute).ToString("HH:mm", CultureInfo.InvariantCulture));
        for (int i = 0; i < prices.Length; i++) l.Add($"Item {(char)('A' + i)}   1   {prices[i].ToString("0.00", CultureInfo.InvariantCulture)}   {prices[i].ToString("0.00", CultureInfo.InvariantCulture)}");
        l.Add("TOTAL   " + prices.Sum().ToString("0.00", CultureInfo.InvariantCulture));
        l.Add("Thank you");
        return l.ToArray();
    }

    static ReadResult Print(ReaderMemory m, string[] lines, DateTime? now = null)
    {
        var p = Page(lines);
        var r = Read(p, m, now);
        SmartReader.Remember(p, r, m, now ?? Now);
        return r;
    }

    public static void TestFirstPaperIsEnough()
    {
        var r = Print(new ReaderMemory(), Sale(1201, 5, "Invoice No", 3.25m, 1.40m));
        Assert.True(r.Certain, "the first paper " + r.TotalWhy + " " + r.InvoiceWhy);
        Assert.Equal("1201", r.InvoiceNo);
    }

    public static void TestNumberLearnedWithoutALabel()
    {
        var m = new ReaderMemory();
        for (int i = 0; i < 2; i++) { var r = Print(m, Sale(70155 + i, 5 + 7 * i, "", 3.25m + i, 1.40m)); Assert.True(r.InvoiceMade && r.Certain, "made at first " + r.InvoiceWhy); }
        for (int i = 2; i < 6; i++) Assert.Equal((70155 + i).ToString(CultureInfo.InvariantCulture), Print(m, Sale(70155 + i, 5 + 7 * i, "", 3.25m + i, 1.40m)).InvoiceNo, "paper " + (i + 1));
        // A reprint of the first paper keeps the number it was given then.
        var first = new ReaderMemory();
        string made = Print(first, Sale(70155, 5, "", 3.25m, 1.40m)).InvoiceNo!;
        for (int i = 1; i < 6; i++) Print(first, Sale(70155 + i, 5 + 7 * i, "", 3.25m + i, 1.40m));
        Assert.Equal(made, Print(first, Sale(70155, 5, "", 3.25m, 1.40m)).InvoiceNo, "reprint of the first paper");
    }

    public static void TestANumberThatNeverChangesIsDropped()
    {
        var m = new ReaderMemory();
        var seen = new HashSet<string>();
        for (int i = 0; i < 6; i++)
        {
            var r = Print(m, Sale(4401122, 5 + 7 * i, "Invoice No", 3.25m + i, 1.40m));
            if (i == 1) Assert.True(!r.Certain, "the number of the sale before is doubted");
            if (i >= 3) { Assert.True(r.Certain && r.InvoiceMade, "a constant number is dropped, paper " + (i + 1) + ": " + r.InvoiceNo + " " + r.InvoiceWhy); Assert.True(seen.Add(r.InvoiceNo!), "each sale its own number"); }
        }
    }

    public static void TestLayoutChangeIsLearnedAgain()
    {
        var m = new ReaderMemory();
        for (int i = 0; i < 6; i++) Print(m, Sale(100 + i, 5 + 7 * i, "Invoice No", 3.25m + i, 1.40m));
        int sure = 0;
        for (int i = 0; i < 6; i++)
        {
            var r = Print(m, new[] { "BLUE DOOR", $"Receipt number: 9{i:000}", $"Date: 2026-12-25 15:{10 + i}", "Bread x1  2.00", $"Cake x1  {4 + i}.50", $"Amount to pay  {6 + i}.50", "Come again" });
            if (r.Certain) { sure++; Assert.Equal<decimal?>(6.50m + i, r.Total); Assert.Equal($"9{i:000}", r.InvoiceNo); }
        }
        Assert.True(sure >= 5, "the new layout is read at once, sure " + sure);
    }

    public static void TestReprints()
    {
        var m = new ReaderMemory();
        var sale = Sale(1201, 5, "Invoice No", 3.25m, 1.40m);
        string no = Print(m, sale).InvoiceNo!;
        var copy = Print(m, new[] { "*** DUPLICATE ***" }.Concat(sale).ToArray());
        Assert.True(copy.Certain && copy.InvoiceNo == no, "today's reprint has its number " + copy.InvoiceNo);
        // Without a number: the made one is the same with and without the mark, another for another sale.
        var bare = new[] { "KIOSK", "25/12/2026 17:40", "Gum 2 0.50 1.00", "Water 1 0.75 0.75", "TOTAL 1.75" };
        string made = Read(Page(bare)).InvoiceNo!;
        Assert.Equal(made, Read(Page(bare.Concat(new[] { "REPRINT  25/12/2026 17:59" }).ToArray())).InvoiceNo, "made number of the reprint");
        Assert.True(made != Read(Page(bare.Select(l => l.Replace("17:40", "17:41")).ToArray())).InvoiceNo, "another sale, another number");
        // Yesterday's sale printed again today.
        var old = Read(Page(sale), m, Now.AddDays(1).AddHours(2));
        Assert.True(old.Old && !old.Certain, "yesterday's reprint is old");
        // A sale of the last minutes of the day, handled after midnight.
        Assert.True(Read(Page(sale.Select(l => l.Replace("09:05", "23:58")).ToArray()), null, new DateTime(2026, 12, 26, 0, 1, 0)).Certain, "midnight");
    }

    public static void TestDatesOfOtherCalendars()
    {
        string[] With(string date) => new[] { "Invoice No 5", date, "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00" };
        foreach (var d in new[] { "25/12/2026 18:00", "12/25/2026 6:00 PM", "2026-12-25T18:00:11", "25.12.26 18:00", "25 Dec 2026 18:00", "Dec 25, 2026 18:00", "٢٥/١٢/٢٠٢٦ ١٨:٠٠", "1405/10/04 18:00", "25 ديسمبر 2026 06:00 م", "25/12/2569 18:00", "25 Aralık 2026 18:00", "25 декабря 2026 18:00" })
        {
            var r = Read(Page(With(d)));
            Assert.Equal<DateTime?>(new DateTime(2026, 12, 25, 18, 0, 0), r.PrintedTime, d);
            Assert.True(!r.Old, d + " is today");
        }
        Assert.True(Read(Page(With("24/12/2026 18:00"))).Old, "yesterday");
        Assert.True(!Read(Page(With("25/12/2026 18:00").Concat(new[] { "Offer valid until 31/12/2026" }).ToArray())).Old, "an offer's date");
    }

    public static void TestPapersThatAreNotSales()
    {
        var m = new ReaderMemory();
        for (int i = 0; i < 4; i++) Print(m, Sale(1201 + i, 5 + i, "Invoice No", 3.25m + i, 1.40m));
        void Is(PaperKind kind, params string[] lines)
        {
            foreach (var memory in new[] { new ReaderMemory(), m })
            {
                var r = Read(Page(lines), memory);
                Assert.True(!r.Certain, kind + " must not be certain");
                if (kind != PaperKind.Unknown) Assert.Equal(kind, r.Kind, kind + " " + lines[0]);
            }
        }
        Is(PaperKind.Refund, "REFUND", "Invoice No 1300", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00");
        Is(PaperKind.Refund, "BLUE DOOR", "Invoice No 1300", "25/12/2026 18:00", "Soup 2 5.25 -10.50", "Tea 1 1.50 -1.50", "Total -12.00");
        Is(PaperKind.Refund, "فاتورة مرتجع", "رقم الفاتورة 88", "25/12/2026 18:00", "شاي 2 0.500 1.000", "المجموع 1.000");
        Is(PaperKind.Report, "Z REPORT", "25/12/2026 23:00", "Number of invoices 120", "Cash sales 410.00", "Card sales 220.00", "Net sales 630.00", "Cash in drawer 510.00");
        Is(PaperKind.Report, "تقرير نهاية اليوم", "عدد الفواتير 55", "نقدي 120.000", "فيزا 80.000", "إجمالي المبيعات 200.000");
        Is(PaperKind.Kitchen, "KITCHEN", "Order 14  Table 6", "2 x Soup", "1 x Tea");
        Is(PaperKind.PreBill, "PROFORMA", "Table 6", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00");
        Is(PaperKind.PreBill, "GUEST CHECK", "Table 6", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00");
        Is(PaperKind.Unknown, "MERCHANT 00123", "VISA **** 1234", "APPROVED", "AMOUNT 12.00", "AUTH CODE 991122");
        // A sale's own footer never makes it a refund.
        Sure(12.00m, "1300", Page("Invoice No 1300", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00", "No refund without receipt", "Exchange within 7 days"), "policy footer");
    }

    public static void TestAPreBillWithoutAWordIsKnownByItsMissingNumber()
    {
        var m = new ReaderMemory();
        for (int i = 0; i < 5; i++) Print(m, Sale(1201 + i, 5 + i, "Invoice No", 3.25m + i, 1.40m));
        NotSure(Page(Sale(0, 40, "", 3.25m, 1.40m)), "the shop's papers always carry a number", m);
    }

    public static void TestAPcWithAWrongClock()
    {
        var m = new ReaderMemory();
        var r = new ReadResult();
        for (int i = 0; i < 6; i++)
        {
            var now = new DateTime(2026, 12, 25, 9, 6 + i, 0);
            r = Print(m, Sale(1201 + i, 5 + i, "Invoice No", 3.25m + i, 1.40m).Select(l => l.Replace("25/12/2026", "03/01/2019")).ToArray(), now);
        }
        Assert.True(r.Certain, "a clock years off prints new sales all the same");
    }

    // ---- Numbers ----

    public static void TestWaysToPrintMoney()
    {
        void Is(decimal total, params string[] lines) => Sure(total, "9", Page(new[] { "Invoice No 9", "25/12/2026 18:00" }.Concat(lines).ToArray()), lines[lines.Length - 1]);
        Is(6.250m, "Tea 1 1.250 1.250 JOD", "Cake 2 2.500 5.000 JOD", "Total 6.250 JOD");
        Is(1250.00m, "Tisch 1 1.000,00 1.000,00", "Stuhl 1 250,00 250,00", "Summe 1.250,00 EUR");
        Is(1234.50m, "Table 1 1 000,50 1 000,50", "Chaise 1 234,00 234,00", "Total TTC 1 234,50 €");
        Is(12.500m, "شاي ٢ ٢٫٥٠٠ ٥٫٠٠٠", "كعك ٣ ٢٫٥٠٠ ٧٫٥٠٠", "المجموع ١٢٫٥٠٠");
        Is(1234.50m, "Uhr 1 1'000.50 1'000.50", "Band 1 234.00 234.00", "Total CHF 1'234.50");
        Is(12500m, "Nasi 1 10,000 10,000", "Teh 1 2,500 2,500", "TOTAL Rp 12,500");
        Is(12500m, "كباب 1 10,000 10,000", "شاي 1 2,500 2,500", "المجموع 12,500 د.ع");
        Is(38500m, "Almuerzo 2 16.500 33.000", "Gaseosa 1 5.500 5.500", "TOTAL A PAGAR $ 38.500", "Efectivo 50.000", "Cambio 11.500");
        Is(125000m, "Rice 2 1,00,000.00 2,00,000.00".Replace("2 1,00,000.00 2,00,000.00", "1 1,00,000.00 1,00,000.00"), "Oil 1 25,000.00 25,000.00", "Total Rs. 1,25,000.00");
        Is(7.5m, "Pen 2 2.5 5", "Ink 1 2.5 2.5", "Total $ 7.5");
    }

    public static void TestAmountsThatMayBeAThousandTimesMoreAreNeverSure()
    {
        // English words, no currency: Amman prints 12.500 for twelve and a half, Jakarta for twelve thousand five hundred.
        var p = Page("Invoice No 9", "25/12/2026 18:00", "Tea 1 2.500 2.500", "Cake 1 10.000 10.000", "Total 12.500");
        NotSure(p, "no currency");
        Sure(12.500m, "9", p, "a shop of three decimals", new ReaderMemory { Decimals = 3 });
        Sure(12500m, "9", p, "a shop of whole numbers", new ReaderMemory { Decimals = 0 });
        // One paper that shows it is enough for the next ones.
        var m = new ReaderMemory();
        Print(m, new[] { "Invoice No 8", "25/12/2026 17:00", "Tea 1 0.500 0.500", "Cake 1 10.000 10.000", "Total 10.500" });
        Sure(12.500m, "9", p, "learned from the paper before", m);
    }

    public static void TestLabelsLostByTheDriver()
    {
        string[] lines = { "???? ???????", "??? ????????: 10432", "???????: 25/12/2026  18:02", "?????? ????   2   2.375   4.750", "?????   1   0.850   0.850", "???????: 5.600", "????: 10.000", "??????: 4.400" };
        foreach (char c in new[] { '?', '.' })
        {
            var r = Read(Page(lines.Select(l => l.Replace('?', c)).ToArray()));
            Assert.Equal<decimal?>(5.600m, r.Total, "garbled with " + c + " " + r.TotalWhy);
            Assert.True(r.TotalCertain, "garbled: items and change agree");
        }
        // Without the payment one equation is not enough at first; the place is learned from the papers that prove it.
        var m = new ReaderMemory();
        ReadResult last = new();
        for (int i = 0; i < 5; i++)
        {
            decimal a = 2.375m + i, sum = a + 0.850m;
            var l = new List<string> { "???? ???????", "??? ????????: " + (10432 + i), $"???????: 25/12/2026  18:0{i}", $"?????? ????   1   {a:0.000}   {a:0.000}", "?????   1   0.850   0.850", $"???????: {sum:0.000}" };
            if (i < 4) { l.Add("????: 20.000"); l.Add($"??????: {20 - sum:0.000}"); }
            last = Print(m, l.ToArray());
        }
        Assert.True(last.Certain && last.Total == 7.225m, "learned place with one equation " + last.TotalWhy);
        Assert.Equal("10436", last.InvoiceNo, "the number learned by its growth " + last.InvoiceWhy);
    }

    public static void TestManyLanguages()
    {
        var r = new (string[] lines, decimal total, string no)[]
        {
            (new[] { "FATURA NO: 771", "25.12.2026 12:10", "Çay 2 x 15,00  30,00", "Simit 1 x 12,50  12,50", "ARA TOPLAM  42,50", "KDV %10  4,25", "GENEL TOPLAM  46,75" }, 46.75m, "771"),
            (new[] { "TICKET N° 5521", "25/12/2026 12:10", "Café 2 x 1,80  3,60", "Croissant 1,20", "TOTAL TTC  4,80 €", "ESPÈCES 5,00", "RENDU 0,20" }, 4.80m, "5521"),
            (new[] { "FACTURA SIMPLIFICADA Nº 1902", "Fecha 25/12/2026 12:10", "Caña 2 2,10 4,20", "Tapa 1 3,50 3,50", "TOTAL A PAGAR 7,70", "Efectivo 10,00", "Cambio 2,30" }, 7.70m, "1902"),
            (new[] { "FATURA SIMPLIFICADA N. 88/2026", "25-12-2026 12:10", "Bica 2 0,80 1,60", "Nata 1 1,30 1,30", "TOTAL 2,90 EUR", "Dinheiro 5,00", "Troco 2,10" }, 2.90m, "88/2026"),
            (new[] { "Rechnung Nr. 30017", "25.12.2026 12:10", "Kaffee 2 x 2,90  5,80", "Kuchen 1 x 3,60  3,60", "Zwischensumme 9,40", "Summe EUR 9,40", "Bar 10,00", "Rückgeld 0,60" }, 9.40m, "30017"),
            (new[] { "DOCUMENTO N. 0412-0021", "25/12/2026 12:10", "Pizza 2 7,50 15,00", "Acqua 1 1,50 1,50", "SUBTOTALE 16,50", "TOTALE COMPLESSIVO 16,50", "PAGAMENTO CONTANTE 20,00", "RESTO 3,50" }, 16.50m, "0412-0021"),
            (new[] { "شماره فاکتور: ۵۱۲", "۱۴۰۵/۱۰/۰۴ ۱۲:۱۰", "چای ۲ ۵۰,۰۰۰ ۱۰۰,۰۰۰", "کیک ۱ ۱۵۰,۰۰۰ ۱۵۰,۰۰۰", "جمع کل ۲۵۰,۰۰۰ ریال", "مبلغ قابل پرداخت ۲۵۰,۰۰۰ ریال" }, 250000m, "512"),
            (new[] { "رسید نمبر 8841", "25/12/2026 12:10", "چائے 2 60.00 120.00", "بسکٹ 1 45.00 45.00", "کل رقم 165.00", "نقد 200.00", "واپس 35.00" }, 165.00m, "8841"),
            (new[] { "ژمارەی پسوولە: 6120", "25/12/2026 12:10", "چا 2 500 1,000", "کێک 1 2,250 2,250", "کۆی گشتی 3,250 د.ع" }, 3250m, "6120"),
            (new[] { "No. Struk 00771", "25/12/2026 12:10", "Nasi goreng 2 25.000 50.000", "Es teh 2 6.500 13.000", "Subtotal 63.000", "Pajak 10% 6.300", "Total Bayar 69.300", "Tunai 100.000", "Kembali 30.700" }, 69300m, "00771"),
            (new[] { "बिल नंबर 45210", "25/12/2026 12:10", "चाय 2 15.00 30.00", "समोसा 4 12.00 48.00", "उप योग 78.00", "जीएसटी 5% 3.90", "कुल राशि 81.90" }, 81.90m, "45210"),
            (new[] { "ЧЕК № 3315", "25.12.2026 12:10", "Чай 2 x 45.00  90.00", "Пирог 1 x 120.00  120.00", "ИТОГО 210.00", "НАЛИЧНЫМИ 500.00", "СДАЧА 290.00" }, 210.00m, "3315"),
        };
        foreach (var (lines, total, no) in r) Sure(total, no, Page(lines), lines[0]);
    }

    // ---- OCR ----

    static readonly string[] Paper =
    {
        "BLUE DOOR BAKERY", "Invoice No: 10432", "25/12/2026 17:48", "Bagel   3   2.40   7.20", "Soup    2   5.25  10.50", "Juice   1   3.15   3.15",
        "Subtotal   20.85", "VAT 16%   3.34", "Grand Total   24.19", "Cash   30.00", "Change   5.81",
    };

    public static void TestOcrIsSureOnlyWithArithmeticAndTheExpectedNumber()
    {
        NotSure(Ocr(Paper), "a number read once by OCR");
        var m = new ReaderMemory();
        SmartReader.Remember(Page(Paper.Select(l => l.Replace("10432", "10431").Replace("17:48", "17:30")).ToArray()), new ReadResult(), m, Now);
        Sure(24.19m, "10432", Ocr(Paper), "the next number", m);
    }

    /// <summary>A picture whose «Invoice No» was read as «lnvaice Mo» has a number all the same: none is made for it with certainty.</summary>
    public static void TestAPictureWithAnUnreadLabelGetsNoMadeNumber()
    {
        string[] Sale(params string[] head) => new[] { "CORNER GRILL HOUSE" }.Concat(head)
            .Concat(new[] { "25/12/2026 17:48", "Falafel   2   1.500   3.000", "Shawarma   1   1.750   1.750", "TOTAL   4.750", "Cash   5.000", "Change   0.250" }).ToArray();
        NotSure(Ocr(Sale("lnvaice Mo: 1001")), "the label is misread");
        var r = Read(Ocr(Sale()));
        Assert.True(r.Certain && r.InvoiceMade, $"no number on the paper: one is made ({r.InvoiceWhy})");
    }

    /// <summary>Every digit of a paper replaced by every other one: never sure of a wrong total or number.</summary>
    public static void TestOneMisreadDigitNeverPasses()
    {
        var m = new ReaderMemory();
        for (int i = 3; i > 0; i--)
        {
            var p = Page(Paper.Select(l => l.Replace("10432", (10432 - i).ToString(CultureInfo.InvariantCulture)).Replace("17:48", "17:3" + (5 - i))).ToArray());
            SmartReader.Remember(p, Read(p, m), m, Now);
        }
        int sure = 0, all = 0;
        for (int l = 0; l < Paper.Length; l++)
            for (int i = 0; i < Paper[l].Length; i++)
            {
                if (!char.IsDigit(Paper[l][i])) continue;
                for (char d = '0'; d <= '9'; d++)
                {
                    if (d == Paper[l][i]) continue;
                    var lines = Paper.ToArray();
                    lines[l] = lines[l].Substring(0, i) + d + lines[l].Substring(i + 1);
                    var r = Read(Ocr(lines), m);
                    all++;
                    if (!r.Certain) continue;
                    sure++;
                    Assert.True(r.Total == 24.19m && r.InvoiceNo == "10432", $"«{lines[l]}» read as sure {r.Total} {r.InvoiceNo} ({r.TotalWhy}; {r.InvoiceWhy})");
                }
            }
        Assert.True(sure > all / 4, $"a misread elsewhere does not stop the paper: sure {sure} of {all}");
    }

    /// <summary>With the program's own mark a number may be in doubt, the money never: one misread digit gives no wrong total.</summary>
    public static void TestOneMisreadDigitNeverPassesWithTheOwnMark()
    {
        for (int l = 0; l < Paper.Length; l++)
            for (int i = 0; i < Paper[l].Length; i++)
                for (char d = '0'; char.IsDigit(Paper[l][i]) && d <= '9'; d++)
                {
                    var lines = Paper.ToArray();
                    lines[l] = lines[l].Substring(0, i) + d + lines[l].Substring(i + 1);
                    var r = Read(Ocr(lines), new ReaderMemory());
                    Assert.True(!r.Certain || r.Total == 24.19m && (r.InvoiceMade || r.InvoiceNo == "10432"), $"«{lines[l]}» read as sure {r.Total} {r.InvoiceNo} ({r.TotalWhy}; {r.InvoiceWhy})");
                }
    }

    /// <summary>«Receipt no 60-TAKE AWAY» is number 60; a branch's own letters stay.</summary>
    public static void TestTheWayOfTheSaleIsNoPartOfItsNumber()
    {
        string[] Way(string no) => new[] { "Harbour Fig", "RECEIPT NO " + no, "25/12/2026 17:48", "Leather Belt   1   76.25   76.25", "BALANCE DUE   76.25", "Cash   76.25" };
        foreach (var (printed, no) in new[] { ("60-TAKE AWAY", "60"), ("1060-DINE IN", "1060"), ("1060-DELIVERY", "1060"), ("1060-AMM", "1060-AMM") })
        {
            var r = Read(Page(Way(printed)));
            Assert.True(r.Certain && r.InvoiceNo == no, printed + ": " + r.InvoiceNo + " " + r.InvoiceWhy);
        }
    }

    /// <summary>A refund's title under an address with numbers and a phone is still the paper's title.</summary>
    public static void TestACreditNoteUnderAnAddress()
    {
        var note = new[] { "Sandgrouse MARKET", "1290 Elm Terrace, Suite 105", "Ph 0700 0000491", "CREDIT NOTE", "Invoice Date :  25-Dec-2026 15:00", "Description   Total", "Vitamin C 1000mg   13000", "Cough Syrup 120ml   54000", "6 x 9000", "Bill Total:   67000", "CASH   67000", "Change Due :   0" };
        Assert.True(Read(Page(note)).Kind == PaperKind.Refund, "a credit note");
        Assert.True(Read(Page(note.Where(l => l != "CREDIT NOTE").ToArray())).Kind == PaperKind.Sale, "without the title: a sale");
    }

    /// <summary>A picture's reader takes a point for a comma: eleven dinars are never eleven thousand.</summary>
    public static void TestAPointReadAsACommaIsNoThousand()
    {
        foreach (var cur in new[] { "K.D.", "JOD", "" })
        {
            var r = Read(Ocr("سوبرماركت", "فاتورة ضريبية رقم 1676", "25/12/2026 17:48", "كيبل شاحن   11,000", "الخصم   0,000", "المستحق   11.000" + cur, "فيزا   11.000", "الفكة   0,000"), new ReaderMemory { Decimals = 3 });
            Assert.True(r.Total == 11m, cur + ": " + r.Total + " " + r.TotalWhy);
        }
    }

    public static void TestOneDigitIsRepairedWhenEverythingElseAgrees()
    {
        var m = new ReaderMemory();
        SmartReader.Remember(Page(Paper.Select(l => l.Replace("10432", "10431").Replace("17:48", "17:30")).ToArray()), new ReadResult(), m, Now);
        Sure(24.19m, "10432", Ocr(Paper.Select(l => l.Replace("Grand Total   24.19", "Grand Total   24.79")).ToArray()), "the total's one digit repaired", m);
    }

    // ---- Teach ----

    public static void TestTeachALayoutThatProvesNothing()
    {
        string[] Bare(string no, string amount) => new[] { "~~~", no, "== ==", amount, "* * *" };
        var m = new ReaderMemory();
        for (int i = 0; i < 3; i++)
        {
            var p0 = Page(Bare((5510 + 7 * i).ToString(CultureInfo.InvariantCulture), $"{3 + i}.50"));
            var r0 = Read(p0, m);
            Assert.True(!r0.TotalCertain, "nothing proves a bare amount");
            SmartReader.Remember(p0, r0, m, Now);
        }
        var shown = Page(Bare("5600", "8.25"));
        Assert.True(!SmartReader.Teach(shown, 1, 0, m, Now), "a row without an amount is refused");
        Assert.True(!SmartReader.Teach(shown, 4, 3, m, Now), "a row without a number is refused");
        Assert.True(SmartReader.Teach(shown, 1, 3, m, Now), "taught");
        m = JsonSerializer.Deserialize<ReaderMemory>(JsonSerializer.Serialize(m))!;
        Sure(41.75m, "6100", Page(Bare("6100", "41.75")), "the taught places", m);
        // A paper of another layout is not read at those places.
        NotSure(Page("CASH COUNT", "notes 20", "coins 15", "sum 77.00", "by", "Omar", "signed"), "another paper", m);
    }

    public static void TestTeachIsOverruledOnlyByClearArithmetic()
    {
        var m = new ReaderMemory();
        var lines = Sale(1201, 5, "Invoice No", 3.25m, 1.40m);
        // He pointed at an item's row by mistake: the items, the total and the payment say otherwise.
        Assert.True(SmartReader.Teach(Page(lines), 2, 4, m, Now), "taught a wrong row");
        var r = Read(Page(Sale(1202, 9, "Invoice No", 2.15m, 6.40m).Concat(new[] { "CASH 10.00", "CHANGE 1.45" }).ToArray()), m);
        Assert.True(!(r.Certain && r.Total != 8.55m), "never sure of the item " + r.Total);
        // No number on the papers.
        var none = new ReaderMemory();
        Assert.True(SmartReader.Teach(Page(Sale(0, 5, "", 3.25m, 1.40m)), -1, 5, none, Now), "taught without a number");
        var q = Read(Page(Sale(0, 9, "", 2.15m, 6.40m)), none);
        Assert.True(q.Certain && q.InvoiceMade, "made number " + q.InvoiceWhy);
    }

    // ---- One form of a number ----

    public static void TestOneFormOfANumber()
    {
        void Is(string no, string line, string? why = null) => Sure(12.00m, no, Page("CORNER DELI", line, "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00"), why ?? line);
        foreach (var l in new[] { "Invoice No 1701", "Invoice No #1701", "Invoice #1701", "Invoice No. #1701", "Invoice №1701", "Invoice N°1701", "Invoice no.1701", "فاتورة رقم1701", "Invoice No:1701" }) Is("1701", l);
        Is("007010", "Invoice wydr.007010");
        Is("HD006796", "Invoice No HD006796");
        Is("INV-0283", "Invoice No: INV-0283");
        // The same paper has the same number whatever the reader learned in between.
        var m = new ReaderMemory();
        string[] Sale(int no) => new[] { "KIOSK", "wydr." + no.ToString("000000", CultureInfo.InvariantCulture), $"25/12/2026 17:{no % 60:00}", "Gum 2 0.50 1.00", $"Water 1 0.{no % 90 + 10} 0.{no % 90 + 10}", $"TOTAL 1.{no % 90 + 10}" };
        var given = new Dictionary<int, string>();
        for (int no = 7010; no < 7020; no++) given[no] = Print(m, Sale(no)).InvoiceNo!;
        Assert.Equal("007019", given[7019], "found by its growth");
        foreach (var x in given) Assert.Equal(x.Value, Read(Page(Sale(x.Key)), m).InvoiceNo, "reprint of " + x.Key);
        // A memory from before, with the label still on its numbers.
        m.Seen[m.Seen.Count - 1].No = "wydr.007019";
        Assert.Equal("007019", Read(Page(Sale(7019)), m).InvoiceNo, "an old memory");
    }

    public static void TestANumberInGroupsOfDigits()
    {
        string[] Sale(string no, int i) => new[] { "CORNER DELI", "Receipt No " + no, $"25/12/2026 18:{i:00}", $"Soup 2 {5 + i}.25 {10 + 2 * i}.50", "Tea 1 1.50 1.50", $"Total {12 + 2 * i}.00" };
        var m = new ReaderMemory();
        for (int i = 0; i < 6; i++) Assert.Equal("0191" + (6086 + i), Print(m, Sale($"0191 {6086 + i}", i)).InvoiceNo, "paper " + (i + 1));
        // The count of the guests is no part of it.
        Sure(12.00m, "1234", Page("CORNER DELI", "Check 1234 2 guests", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00", "VISA 12.00"), "guests");
        // A prefix far from the rest is never the number of a sale: it stays the same.
        var far = new ReaderMemory();
        for (int i = 0; i < 6; i++)
        {
            var r = Print(far, Sale($"0191      6{i}86", i));
            if (i > 0) Assert.True(!(r.Certain && r.InvoiceNo == "0191"), "the constant part, paper " + (i + 1));
        }
    }

    public static void TestASeriesWhosePartGrows()
    {
        var m = new ReaderMemory();
        string[] Sale(int no) => Paper.Select(l => l.Replace("10432", $"{no}/MALL/01").Replace("17:48", $"17:{no % 60:00}")).ToArray();
        for (int no = 78500; no < 78504; no++) { var p = Page(Sale(no)); SmartReader.Remember(p, Read(p, m), m, Now); }
        Sure(24.19m, "78504/MALL/01", Ocr(Sale(78504)), "OCR: the next one of the series", m);
        NotSure(Ocr(Sale(78594)), "OCR: a jump is a misread", m);
    }

    // ---- One thing by weight ----

    public static void TestScaleTickets()
    {
        string[] Ticket(params string[] rows) => new[] { "ملحمة الغزلان", "25/12/2026 18:02", "رقم الايصال 4471" }.Concat(rows).ToArray();
        Sure(11.875m, "4471", Page(Ticket("الوزن   سعر الكيلو   المبلغ", "1.250   9.500   11.875")), "weight, price, amount");
        Sure(11.875m, "4471", Page(Ticket("المبلغ   سعر الكيلو   الوزن", "11.875   9.500   1.250")), "amount first");
        Sure(11.875m, "4471", Page(Ticket("سعر الكيلو   المبلغ   الوزن", "9.500   11.875   1.250 كغم")), "amount in the middle");
        Sure(11.875m, "4471", Page(Ticket("لحم غنم", "الوزن: 1.250 كغم", "سعر الكيلو: 9.500", "القيمة: 11.875")), "under each other");
        Sure(9.48m, "88", Page("OLD MILL BUTCHER", "Ticket No 88", "25/12/2026 18:02", "Lamb leg   0.735 kg x 12.90   9.48"), "rounded to the coin");
        // Not a scale's: 3 x 0.500 = 1.500, and the total has the value of that 3.
        Sure(3.000m, "88", Page("CORNER HOUSE", "Invoice No 88", "25/12/2026 18:02", "Item   Qty   Price   Amount", "Burger   1   1.500   1.500", "Cola   3   0.500   1.500", "TOTAL   3.000"), "a sale of two items");
        // Not exact, or more than one: no total is printed.
        NotSure(Page("OLD MILL BUTCHER", "Ticket No 88", "25/12/2026 18:02", "Lamb leg   0.735 kg x 12.90   9.84"), "not the product");
        NotSure(Page("OLD MILL BUTCHER", "Ticket No 88", "25/12/2026 18:02", "Lamb   0.735 kg x 12.90   9.48", "Beef   1.200 kg x 11.00   13.20"), "two things and no total");
        NotSure(Page("OLD MILL BUTCHER", "Ticket No 88", "25/12/2026 18:02", "Lamb   0.735 kg x 12.90   9.48", "Total  31.60"), "another amount");
    }

    public static void TestThePriceOfAKiloIsNeverTheTotal()
    {
        // The same price in the same place on paper after paper, and even shown by mistake.
        string[] Ticket(int i, bool exact = true) => new[] { "OLD MILL BUTCHER", $"25/12/2026 17:{10 + i}", $"{(0.5m + 0.05m * i) * 12 + (exact ? 0 : 0.40m):0.00}   0.{50 + 5 * i}0   12.00" };
        var m = new ReaderMemory();
        for (int i = 0; i < 9; i++) { var r = Print(m, Ticket(i)); Assert.True(!r.TotalCertain || r.Total == (0.5m + 0.05m * i) * 12, "paper " + (i + 1) + " " + r.Total); }
        Assert.True(SmartReader.Teach(Page(Ticket(9)), -1, 2, m, Now), "shown");
        var last = Read(Page(Ticket(9)), m);
        Assert.True(last.TotalCertain && last.Total == 11.40m, "the shown row gives its amount " + last.Total);
    }

    // ---- Money in two columns ----

    public static void TestDinarsAndFilsInTwoColumns()
    {
        string[] Form(string head, params string[] rows) => new[] { "محلات البركة", "فاتورة رقم 5512", "25/12/2026 18:00", head }.Concat(rows).ToArray();
        Sure(3.600m, "5512", Page(Form("البيان        الكمية    دينار    فلس", "شاي              1         1       200", "سكر              2         2       400", "المجموع                    3       600")), "dinar then fils");
        Sure(3.600m, "5512", Page(Form("Item          Qty      Fils     JD", "Tea            1        200      1", "Sugar          2        400      2", "Total                   600      3")), "fils then dinar");
        Sure(12.050m, "5512", Page(Form("البيان       دينار   فلس     دينار   فلس", "قهوة  2       2      500      5      000", "كعك   3       2      350      7      050", "المجموع                     12      050")), "a price and an amount, each in two");
        Sure(14.75m, "5512", Page(Form("الصنف        ريال    هللة", "عصير          4      25", "فطيرة        10      50", "الاجمالي     14      75")), "two digits");
        Sure(5.200m, "5512", Page("محلات البركة", "فاتورة رقم 5512", "25/12/2026 18:00", "المبلغ المطلوب  5 دينار و 200 فلس", "نقدا  5 دينار و 200 فلس"), "in words");
    }

    public static void TestTwoColumnsWithoutAHeader()
    {
        // The header is lost: 600 adds up as well as 3.600, so neither is sure.
        string[] Form(int no, int a, int b) => new[]
        {
            "محلات البركة", "فاتورة رقم " + no, $"25/12/2026 18:{no % 60:00}", $"شاي        {a / 1000}    {a % 1000:000}", $"سكر        {b / 1000}    {b % 1000:000}", $"المجموع    {(a + b) / 1000}    {(a + b) % 1000:000}",
        };
        var m = new ReaderMemory();
        for (int i = 0; i < 9; i++) { var r = Print(m, Form(5510 + i, 1200 + 10 * i, 2400 + 25 * i)); Assert.True(!r.TotalCertain || r.Total == (3600 + 35 * i) / 1000m, "paper " + (i + 1) + " " + r.Total + " " + r.TotalWhy); }
        // Printed again in one piece.
        Sure(3.600m, "5512", Page(Form(5512, 1200, 2400).Append("نقدا   3.600").ToArray()), "whole on another row");
        // The owner shows the row: its two cells are one amount, there and on later papers.
        var shown = new ReaderMemory();
        Assert.True(SmartReader.Teach(Page(Form(5520, 1200, 2400)), 1, 5, shown, Now), "shown");
        shown = JsonSerializer.Deserialize<ReaderMemory>(JsonSerializer.Serialize(shown))!;
        Sure(8.050m, "5521", Page(Form(5521, 3750, 4300)), "the next paper", shown);
        // A shop of whole numbers whose total's row counts its things is no such form.
        var dinars = new ReaderMemory();
        string[] Whole(int no, int q) => new[] { "كشك النهر", "فاتورة رقم " + no, $"25/12/2026 18:{no % 60:00}", $"{q * 250}    250    {q}    شاي", $"{q * 250}    {q}    المجموع" };
        Assert.True(SmartReader.Teach(Page(Whole(70, 2)), 1, 4, dinars, Now), "shown a whole number");
        Sure(750m, "71", Page(Whole(71, 3)), "three things of 250", dinars);
    }

    // ---- After the total ----

    public static void TestWhatIsTakenOffAfterTheTotal()
    {
        string[] Foot(params string[] foot) => new[] { "Invoice No 300", "25/12/2026 11:00", "Syrup 2 3.10 6.20", "Drops 3 1.45 4.35" }.Concat(foot).ToArray();
        Sure(2.11m, "300", Page(Foot("TOTAL 10.55", "INSURANCE 80% -8.44", "PATIENT PAYS 2.11")), "insurance");
        Sure(5.55m, "300", Page(Foot("TOTAL 10.55", "Voucher -5.00", "Amount due 5.55", "Cash 10.00", "Change 4.45")), "voucher");
        Sure(7.55m, "300", Page(Foot("TOTAL 10.55", "Deposit -3.00", "7.55")), "a deposit, the rest without a word");
        Sure(9.05m, "300", Page(Foot("TOTAL 10.55", "Club card -1.00", "Coupon -0.50", "To pay 9.05")), "two of them");
        Sure(9.55m, "300", Page(Foot("TOTAL 10.55", "Club card -1.00", "CASH 10.55", "CHANGE 1.00")), "what is left is printed nowhere");
        // Taken off, and nothing says what is left.
        NotSure(Page(Foot("TOTAL 10.55", "INSURANCE -8.44")), "no result");
        // What the customer saved is no part of it; neither is a part paid now.
        Sure(10.55m, "300", Page(Foot("TOTAL 10.55", "YOU SAVED 1.20")), "savings");
        Sure(10.55m, "300", Page(Foot("TOTAL 10.55", "CASH 6.00", "REMAINING 4.55")), "a part paid now");
    }

    public static void TestRowsAfterTheTotalThatAddToIt()
    {
        string[] Foot(params string[] foot) => new[] { "Invoice No 300", "25/12/2026 11:00", "Soup 2 5.00 10.00", "Fish 1 10.00 10.00" }.Concat(foot).ToArray();
        string[] tips = { "Suggested gratuity", "15%: Tip 3.30 Total 25.30", "18%: Tip 3.96 Total 25.96", "20%: Tip 4.40 Total 26.40" };
        Sure(22.00m, "300", Page(Foot(new[] { "Subtotal 20.00", "Tax 10% 2.00", "Total 22.00" }.Concat(tips).ToArray())), "tip ideas");
        Sure(22.00m, "300", Page(Foot(new[] { "Subtotal 20.00", "Tax 10% 2.00", "Total 22.00", "18%   3.96   25.96", "20%   4.40   26.40", "25%   5.50   27.50" })), "tip ideas without a word");
        Sure(20.00m, "300", Page(Foot("Total 20.00", "Previous balance 75.00", "New balance 95.00")), "a customer's balance");
        Sure(20.00m, "300", Page(Foot("Total 20.00", "Old account 75.00", "Now 95.00")), "a balance under other words");
        Sure(20.00m, "300", Page(Foot("Total USD 20.00", "Rate 0.92", "Total EUR 18.40")), "another currency");
        // No word can be read, and two amounts have an equation: neither is sure.
        NotSure(Page("~~~ 300", "25/12/2026 11:00", "~~~ 2 5.00 10.00", "~~~ 1 13.50 13.50", "~~ 23.50", "~~~~ 75.00", "~~~ 98.50"), "two sums");
        // Shown by the owner, with ideas for a tip under it.
        var m = new ReaderMemory();
        Assert.True(SmartReader.Teach(Page(Foot(new[] { "Subtotal 20.00", "Tax 10% 2.00", "Total 22.00" }.Concat(tips).ToArray())), 0, 6, m, Now), "shown");
        Sure(33.00m, "301", Page("Invoice No 301", "25/12/2026 11:05", "Soup 4 5.00 20.00", "Fish 1 10.00 10.00", "Subtotal 30.00", "Tax 10% 3.00", "Total 33.00", "Suggested gratuity", "15%: Tip 4.95 Total 37.95", "18%: Tip 5.94 Total 38.94", "20%: Tip 6.60 Total 39.60"), "the next one", m);
    }

    public static void TestAProductIsNoRate()
    {
        var m = new ReaderMemory();
        string[] Sale(string usd, string lbp) => new[] { "CEDAR KIOSK", "Receipt 88", "25/12/2026 18:00", $"Total {usd} USD", "Rate 89,500", $"{lbp} LBP" };
        var r = Read(Page(Sale("2.75", "246,125")));
        Assert.True(!(r.TotalCertain && r.Total == 246125m), "the other currency " + r.TotalWhy);
        Assert.True(SmartReader.Teach(Page(Sale("4.50", "402,750")), 1, 3, m, Now), "shown");
        var q = Read(Page(Sale("2.75", "246,125")), m);
        Assert.True(!(q.TotalCertain && q.Total != 2.75m), "against the shown row " + q.Total);
        // An item that is a product, and a total that is another amount.
        NotSure(Page("CEDAR KIOSK", "Receipt 88", "25/12/2026 18:00", "Nuts 0.250 12.00 3.00", "Total 8.00"), "another total");
    }

    public static void TestARemarkInsideALabel()
    {
        string[] Sale(int no, string tax, string total) => new[] { "CAR CARE", "Job " + no, $"25/12/2026 18:{no % 60:00}", $"Total charges (VAT 5% included {tax})   {total}", "Thank you" };
        var m = new ReaderMemory();
        Assert.True(SmartReader.Teach(Page(Sale(41, "7.00", "147.00")), 1, 3, m, Now), "shown");
        Sure(63.00m, "42", Page(Sale(42, "3.00", "63.00")), "the amount in its column", m);
        Assert.Equal<decimal?>(63.00m, Read(Page(Sale(42, "3.00", "63.00"))).Total, "without the owner");
    }

    public static void TestAShownPlaceNeverBeatsTheItemsAndThePayment()
    {
        // The last amount is the total on the papers he showed, the change on this one.
        var m = new ReaderMemory();
        Assert.True(SmartReader.Teach(Page("KIOSK", "4470  2026-12-25 17:01", "2.49 AAA  13073", "BBB  1500", "14573"), 1, 4, m, Now), "shown");
        Assert.True(SmartReader.Teach(Page("KIOSK", "4471  2026-12-25 17:11", "CCC  6750", "BBB  1500", "8250"), 1, 4, m, Now), "shown again");
        var r = Read(Page("KIOSK", "4472  2026-12-25 17:21", "2.49 AAA  13073", "1.832 DDD  2290", "BBB  1500", "CCC  6750", "23613", "50000", "26387"), m);
        Assert.True(!r.TotalCertain || r.Total == 23613m, "the change " + r.Total + " " + r.TotalWhy);
        Assert.Equal<decimal?>(23613m, r.Total, "the items' sum, paid less change");
    }

    /// <summary>Every other kind of paper against a shop whose owner confirmed two sales: never a sale.</summary>
    public static void TestOtherPapersOfAShopThatWasShown()
    {
        foreach (string heading in new[] { "", "DELIVERY ORDER", "PAYMENT VOUCHER" })
        {
            var m = new ReaderMemory();
            string[] Order(int i) => (heading == "" ? Array.Empty<string>() : new[] { heading }).Concat(Sale(1201 + i, 5 + i, "Invoice No", 3.25m + i, 1.40m)).ToArray();
            for (int i = 0; i < 2; i++) { var p = Page(Order(i)); SmartReader.Remember(p, Read(p, m), m, Now); Assert.True(SmartReader.Confirm(p, Read(p, m), m, Now), "confirmed " + heading); }
            for (int i = 2; i < 5; i++) { var r = Print(m, Order(i)); Assert.True(r.Certain && r.Total == 4.65m + i, heading + ": his sale, paper " + (i + 1) + " " + r.Kind + " " + r.TotalWhy); }
            void Never(params string[] lines) { var r = Read(Page(lines), m); Assert.True(!r.Certain, $"[{heading}] {lines[1]}: {r.Kind} {r.Total} {r.TotalWhy}"); }
            string shop = "BLUE DOOR BAKERY", street = "12 Harbour Street", day = "25/12/2026  21:00";
            Never(shop, "DAILY CLOSING", day, "Gross Sales   410.00", "Returns   10.00", "TOTAL   400.00", "Opening Balance   50.00", "Expected Cash   450.00");
            Never(shop, "SHIFT 2 SUMMARY", day, "Cash Sales   300.00", "Card Sales   100.00", "TOTAL   400.00", "Number of receipts 41");
            Never(shop, "Z REPORT", street, day, "Net sales 400.00", "TOTAL   400.00");
            Never(shop, "REFUND", street, "Invoice No 1301", day, "Item A   1   3.25   3.25", "TOTAL   3.25", "Thank you");
            Never(shop, "Exchange", street, "Invoice No 1302", "Original invoice 1201", day, "Item A   1   3.25   3.25", "TOTAL   3.25", "Thank you");
            Never(shop, "QUOTATION", street, "Invoice No 1303", day, "Item A   1   3.25   3.25", "TOTAL   3.25", "Thank you");
            Never(shop, "KITCHEN", "Order 14", day, "2 x Item A");
            Never("MID 000530021", "TID 81042037", day, "VISA DEBIT **** 6472", "TOTAL   4.65", "APPROVED 00", "RRN 122548099106", "CUSTOMER COPY");
            Never(shop, "CASH IN", day, "TOTAL   50.00");
        }
    }

    public static void TestWordsOfNoSaleOnTheShopsOwnSales()
    {
        // Each kind of such paper, twice confirmed by the owner: the same words are no sign against the next ones.
        var shops = new Func<int, string[]>[]
        {
            i => new[] { "HILL TOP GYM", "RECEIPT VOUCHER - SUBSCRIPTION", "Voucher No " + (3300 + i), $"25/12/2026 17:{10 + i}", $"Received {25 + i}.00", "Operation successful", "Approved" },
            i => new[] { "نادي القمة", "سند قبض اشتراك", "رقم السند " + (3300 + i), $"25/12/2026 17:{10 + i}", $"المبلغ المقبوض {25 + i}.500 دينار", "عملية ناجحة", "تمت الموافقة" },
            i => new[] { "PAPER MOON", "Sales Invoice No " + (700 + i), $"25/12/2026 17:{10 + i}", $"Book 1 {112 + 112 * i}.00 {112 + 112 * i}.00", $"TOTAL {112 + 112 * i}.00", $"CASH {112 + 112 * i}.00", $"VATable Sales {100 + 100 * i}.00", $"VAT Amount {12 + 12 * i}.00", "VAT-Exempt Sales 0.00", "Zero-Rated Sales 0.00", "Net Sales " + (100 + 100 * i) + ".00" },
            i => new[] { "PAPER MOON", "DELIVERY ORDER", "KITCHEN", "Order ticket", "Receipt No " + (700 + i), $"25/12/2026 17:{10 + i}", $"Soup 2 {5 + i}.00 {10 + 2 * i}.00", $"Tea 1 1.50 1.50", $"Total {11 + 2 * i}.50" },
        };
        foreach (var shop in shops)
        {
            var m = new ReaderMemory();
            for (int i = 0; i < 2; i++) { var p = Page(shop(i)); var r = Read(p, m); SmartReader.Remember(p, r, m, Now); Assert.True(SmartReader.Confirm(p, Read(p, m), m, Now), "confirmed " + shop(0)[1] + " " + r.Kind + " " + r.Total); }
            for (int i = 2; i < 5; i++) { var r = Print(m, shop(i)); Assert.True(r.Certain, $"{shop(0)[1]} paper {i + 1}: {r.Kind} {r.Total} {r.TotalWhy} | {r.InvoiceNo} {r.InvoiceWhy}"); }
            // A copy and a refund stay what they are, and a report of the day has none of its rows.
            var back = Read(Page(new[] { "REFUND" }.Concat(shop(7)).ToArray()), m);
            Assert.True(!back.Certain, "a refund on that paper");
            var day = Read(Page(shop(0)[0], "DAILY CLOSING", "25/12/2026 23:00", "Gross Sales 910.00", "Returns 10.00", "TOTAL 900.00", "Expected Cash 900.00"), m);
            Assert.True(!day.Certain, "the day's report " + day.Kind);
        }
        // The tax summary is no report without the owner either.
        Sure(112.00m, "700", Page(shops[2](0)), "a tax summary of sales");
    }

    public static void TestASumOfTaxesIsNoTotal()
    {
        var r = Read(Page("~~~~ 4410", "25/12/2026 11:00", "AAA 1 100.00 100.00", "BBB 2 15.00 30.00", "~~ A 23%   18.70", "~~ B 8%   2.22", "~~~~   20.92", "~~~~ ~~~   130.00"));
        Assert.True(!(r.TotalCertain && r.Total != 130.00m), "the taxes " + r.Total + " " + r.TotalWhy);
        Assert.Equal<decimal?>(130.00m, r.Total, "the items' sum");
    }

    public static void TestTwoEquationsWithoutAWordAreNotSure()
    {
        var p = new[] { "~~~", "25/12/2026 11:00", "AA 5.000", "BB 0.500", "CC 4.500", "12.500", "17.000", "د.ا" };
        NotSure(Page(p), "4.500 + 12.500 = 17.000 is no total");
        NotSure(Page("~~~", "25/12/2026 11:00", "AA 5.000", "BB 7.500", "12.500", "4.500", "17.000", "د.ا"), "the items' sum, then more");
    }

    public static void TestATaxTableRowIsOnlyAPart()
    {
        string[] Sale(params string[] foot) => new[] { "Invoice No 300", "25/12/2026 11:00", "Wine 1 100.00 100.00", "Bread 2 58.00 116.00", "Cheese 1 100.00 100.00" }.Concat(foot).ToArray();
        string[] table = { "Rate   Net   Tax   Gross", "25%   80.00   20.00   100.00", "12%   192.86   23.14   216.00" };
        Sure(316.00m, "300", Page(Sale(new[] { "To pay 316.00" }.Concat(table).ToArray())), "two rates");
        Sure(316.00m, "300", Page(Sale(new[] { "Zu zahlen 316.00" }.Concat(table).Concat(new[] { "Sum   272.86   43.14   316.00" }).ToArray())), "two rates and their sum");
        // Without the sum nothing makes a part of it the total.
        var r = Read(Page(new[] { "Invoice No 300", "25/12/2026 11:00", "???? 316.00" }.Concat(table).ToArray()));
        Assert.True(!(r.TotalCertain && r.Total != 316.00m), "never a row of the table " + r.Total + " " + r.TotalWhy);
    }

    // ---- What fresh shops taught ----

    public static void TestPapersThatOnlyLookLikeASale()
    {
        string[] Body(params string[] head) => new[] { "BLUE DOOR", "Table 6" }.Concat(head).Concat(new[] { "25/12/2026 18:00", "Item   Qty   Amount", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Subtotal 12.00", "Total 12.00" }).ToArray();
        NotSure(Page(Body("TABLE BILL NOT", "PAID")), "a heading over two rows");
        NotSure(Page(Body("GUEST CHECK").Append("Change 0.01").ToArray()), "a guest check that only names a change");
        NotSure(Page(Body().Append("THIS IS NOT A TAX RECEIPT").ToArray()), "it says so itself");
        NotSure(Page(Body("Refund note 88", "Original receipt 71")), "the number of another paper");
        NotSure(Page("مطعم الزيتونة", "كود الزبون 3497", "إرجاع بضاعة", "الفاتورة 5512", "25/12/2026 18:00", "رز 5 كغم 1 3000 3000", "الإجمالي 3000", "نقدا 3000"), "a refund's heading under a number");
        // A card's slip prints a total at the shop's own word.
        var m = new ReaderMemory();
        for (int i = 0; i < 4; i++) Print(m, Sale(1201 + i, 5 + i, "Invoice No", 3.25m + i, 1.40m));
        NotSure(Page("PURCHASE", "TERMINAL 81042037", "25/12/2026  09:30", "TOTAL   4.65", "CUSTOMER COPY"), "a card's slip", m);
    }

    public static void TestAPieceOfTheTotalIsNeverTheTotal()
    {
        NotSure(Ocr("BLUE DOOR", "Check # 77", "25/12/2026 18:00", "Lamp 4 24.00 96.00", "Bulb 1 28.00 28.00", "SUBTOTAL 124.00", "Tax 15% 18.60", "Total Amount 142 60", "Cash Paid 60.00", "Gift Card 82.60"), "the decimal mark was lost");
        // A stamp between two totals, a phone beside «us», a date that is a code.
        Sure(21.150m, "77", Page("Ticket no 77", "25/12/2026 18:00", "Rice 1 9.000 9.000 JOD", "Oil 1 12.050 12.050 JOD", "Total 21.050 JOD", "Seal 0.100 JOD", "GRAND TOTAL 21.150 JOD"), "a charge of any name between two totals");
        Sure(12.250m, "77", Page("Call us 3600 0058", "Invoice No 77", "25/12/2026 18:00", "Tea 1 0.750 0.750", "Rug 1 11.500 11.500", "Total 12.250"), "us is no dollar");
        Sure(12.00m, "001-01-5022", Page("Doc No 001-01-5022", "Transaction No 239577132", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00"), "a number like a date");
    }

    public static void TestTheSameThingsTwiceWithNoNumberAndNoTime()
    {
        // A reprint, or another customer who bought the same: nobody can tell, so only the first one gets a code.
        string[] paper = { "KIOSK", "25/12/2026", "Gum 2 0.50 1.00", "Water 1 0.75 0.75", "TOTAL 1.75" };
        var m = new ReaderMemory();
        Assert.True(Print(m, paper).Certain, "the first");
        Assert.True(!Print(m, paper).Certain, "the second");
    }

    // ---- Strength ----

    public static void TestMemoryStaysSmallAndSurvivesTheConfig()
    {
        var m = new ReaderMemory();
        for (int i = 0; i < 400; i++)
        {
            Print(m, Sale(1000 + i, i % 500, "Invoice No", 1.25m + i % 37, 2.40m).Concat(new[] { "Table " + i, "Guest " + (char)('a' + i % 26) + i, "Ref " + i * 7919 }).ToArray());
            if (i % 50 == 0) m = JsonSerializer.Deserialize<ReaderMemory>(JsonSerializer.Serialize(m))!;
        }
        Assert.True(JsonSerializer.Serialize(m).Length < 30_000, "memory " + JsonSerializer.Serialize(m).Length);
        Assert.True(Print(m, Sale(1400, 77, "Invoice No", 9.25m, 2.40m)).Certain, "still certain");
        string before = JsonSerializer.Serialize(m);
        Read(Page(Sale(1401, 78, "Invoice No", 9.25m, 2.40m)), m);
        Assert.Equal(before, JsonSerializer.Serialize(m), "Read never changes the memory");
    }

    /// <summary>«NO 53430» in the next column of the cashier's row: the cashier's number, or the sale's. What grows is the sale's.</summary>
    static ReceiptPage Beside(string no, string total, string time, bool exact = true) => new(new[]
    {
        new TextRun("زعتر الجبل", 200, 0, 150, 20), new TextRun("25/12/2026", 420, 30, 100, 20), new TextRun(time, 100, 30, 60, 20),
        new TextRun("الرقم الضريبي", 440, 60, 100, 20), new TextRun("18094031", 100, 60, 90, 20), new TextRun("الكاشير", 470, 90, 60, 20), new TextRun("NO", 180, 90, 25, 20), new TextRun(no, 100, 90, 60, 20),
        new TextRun("قهوة", 450, 120, 50, 20), new TextRun(total, 100, 120, 60, 20), new TextRun("المجموع", 450, 150, 70, 20), new TextRun(total, 100, 150, 60, 20), new TextRun("المدفوع", 450, 180, 70, 20), new TextRun(total, 100, 180, 60, 20),
    }, exact ? "emf" : "ocr", exact, 576);

    public static void TestANumberBesideTheCashierIsTheSalesOnceItGrows()
    {
        var m = new ReaderMemory { Decimals = 3 };
        string[] totals = { "2.540", "7.000", "4.500", "9.250" };
        for (int i = 0; i < 4; i++)
        {
            var page = Beside((53430 + i).ToString(), totals[i], "17:4" + i);
            var r = SmartReader.Read(page, m, Now);
            Assert.True(i < 2 ? !r.InvoiceCertain : r.Certain && r.InvoiceNo == (53430 + i).ToString(), $"paper {i + 1}: {r.InvoiceNo} {r.InvoiceCertain} {r.InvoiceWhy}");
            SmartReader.Remember(page, r, m, Now);
        }
        // A cashier's own number stays the same: never the sale's.
        m = new ReaderMemory { Decimals = 3 };
        for (int i = 0; i < 4; i++)
        {
            var page = Beside("20715", totals[i % 3], "17:4" + i);
            var r = SmartReader.Read(page, m, Now);
            Assert.True(r.InvoiceNo != "20715", "the cashier's number taken on paper " + (i + 1));
            SmartReader.Remember(page, r, m, Now);
        }
    }

    public static void TestWhatIsSetWithoutABlank()
    {
        foreach (var (line, hour) in new[] { ("Date 25/12/2618:05", 18), ("18:05:5225/12/2026", 18), ("Date 25/12/202618:05", 18), ("Date 2026-Dec-25 18:05", 18) })
        {
            var r = Read(Page("Invoice No 77", line, "Tea   2.500", "TOTAL.2.500", "CASH.10.000", "CHANGE.7.500"), new ReaderMemory { Decimals = 3 });
            Assert.True(r.Certain && r.Total == 2.5m && r.PrintedTime?.Hour == hour && r.PrintedTime?.Date == new DateTime(2026, 12, 25), $"{line}: {r.Kind} {r.Total} {r.TotalCertain} {r.InvoiceCertain} {r.TotalWhy} {r.InvoiceNo} {r.InvoiceWhy} {r.Old} {r.PrintedTime}");
        }
        // The only time of the paper stands under its own label, far from the day.
        var far = Read(Page("Pine Hardware", "TIME 6:05 PM", "SHIFT 1", "CUSTOMER ID 45492", "TILL 2", "INVOICE DATE 25/12/2026", "Tea   2.500", "TOTAL   2.500", "CASH   2.500"));
        Assert.True(far.PrintedTime == new DateTime(2026, 12, 25, 18, 5, 0), "time " + far.PrintedTime);
    }

    public static void TestADinarWithoutDecimalsIsNeverHalved()
    {
        var r = Read(Ocr("رقم الفاتورة ٧٧", "25/12/2026 18:00", "سلك  ٣٦.٠٠", "قلم  ١٤٫٥٠٠", "المجموع ٥٠٫٥٠٠ IQD", "المدفوع ٥٠٫٥٠٠ IQD"), new ReaderMemory { Decimals = 3 });
        Assert.True(!r.TotalCertain || r.Total == 50500, $"{r.Total} {r.TotalWhy}");
    }

    /// <summary>Field, 26 Dec 2026: a till that prints a picture, two copies on one paper, small amounts; the reading lost the point of the total only.</summary>
    static string[] SmallShop(string no, string price, string qty, string cost, string total, string time) => new[]
    {
        "مطعم الزاوية", "رقم الفاتورة   " + no, $"تاريخ الفاتورة   25/12/2026   الوقت   {time}", "المستخدم   صباحي", "وصف المادة   الكمية   السعر   الاجمالي",
        $"مياه   {qty}   {price}   {cost}", "المجموع الكلي   " + total, "خدمة التوصيل : 0780000000",
    };

    public static void TestATotalThatLostItsPointIsNoTotal()
    {
        foreach (bool copies in new[] { false, true })
        {
            // (The letters themselves are read without doubt.)
            ReceiptPage Paper(string[] first) => new(Ocr(copies ? first.Concat(first).ToArray() : first).Runs.Select(r => new TextRun(r.Text, r.X, r.Y, r.Width, r.Height, r.Bold) { Sure = true }), "ocr", false);
            ReaderMemory Shown()
            {
                var m = new ReaderMemory { Decimals = 3 };
                foreach (var p in new[] { SmallShop("49", "0.25", "1.00", "0.25", "0.25", "17:40"), SmallShop("50", "0.25", "5.00", "1.25", "1.25", "17:42") })
                {
                    var page = Paper(p);
                    Assert.True(SmartReader.Teach(page, 1, 6, m, Now), "the owner shows his rows");
                    SmartReader.Remember(page, SmartReader.Read(page, m, Now), m, Now);
                }
                return m;
            }
            string what = copies ? "two copies" : "one copy";
            foreach (var (price, qty, cost, total) in new[] { ("0.25", "1.00", "0.25", "0.25"), ("0.25", "5.00", "1.25", "1.25"), ("1.50", "2.00", "3.00", "3.00") })
            {
                var good = SmartReader.Read(Paper(SmallShop("51", price, qty, cost, total, "17:50")), Shown(), Now);
                Assert.True(good.Certain && good.Total == decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture) && good.InvoiceNo == "51", $"{what} {total}: {good.Total} {good.TotalWhy} {good.InvoiceNo}");
                var lost = SmallShop("51", price, qty, cost, total.Replace(".", ""), "17:50");
                var bad = SmartReader.Read(Paper(lost), Shown(), Now);
                Assert.True(!bad.TotalCertain, $"{what} {total} without its point: {bad.Total} {bad.TotalWhy}");
                // Every amount of the paper lost it.
                bad = SmartReader.Read(Paper(lost.Select((x, i) => i == 5 ? x.Replace(".", "") : x).ToArray()), Shown(), Now);
                Assert.True(!bad.TotalCertain, $"{what} {total}, no point at all: {bad.Total} {bad.TotalWhy}");
            }
            // The letters are sure and the items say something else.
            var other = SmartReader.Read(Paper(SmallShop("51", "0.25", "5.00", "1.25", "7.25", "17:50")), Shown(), Now);
            Assert.True(!other.TotalCertain, $"{what}: 7.25 over 1.25: {other.TotalWhy}");
        }
    }

    public static void TestAShopCalledKitchen()
    {
        Assert.True(Read(Page("Pine Hill Kitchen", "Invoice No 77", "25/12/2026 18:00", "Tea   0.250", "Total Due   0.250", "Credit Card   0.250")).Kind == PaperKind.Sale, "its name makes no kitchen ticket");
        Assert.True(!Read(Page("KITCHEN ORDER", "Order 77", "25/12/2026 18:00", "2 x Tea   0.250")).Certain, "a ticket for the cook");
    }

    /// <summary>What receipts drawn by Windows showed: headings that lost their blanks, a currency on a row of its own, columns that touch.</summary>
    public static void TestPicturesOfWindowsReceipts()
    {
        var now = new DateTime(2026, 8, 14, 19, 30, 0);
        ReadResult Say(int? decimals, params string[] lines) => SmartReader.Read(ReceiptPage.FromLines(lines, "ocr", exact: false), new ReaderMemory { Decimals = decimals }, now);
        string[] Paper(string head, string cur, string a, string b, string total) => new[] { head, "رقم الفاتورة  3309893", "التاريخ  14/08/2026", "الساعة  19:29", "العملة  " + cur, "كباب  2  " + a, "أرز  4  " + b, "المجموع الكلي  " + total, "المدفوع  " + total };
        foreach (var head in new[] { "حساب قبل الدفع", "حسابقبلالدفع", "حسا بقبلالدفع" }) Assert.Equal(PaperKind.PreBill, Say(3, Paper(head, "JOD", "0.125  0.250", "2.425  9.700", "9.950")).Kind, head);
        Assert.Equal(PaperKind.Report, Say(3, Paper("تقريرإغلاق", "JOD", "0.125  0.250", "2.425  9.700", "9.950")).Kind);
        Assert.Equal(PaperKind.Refund, Say(3, Paper("مرقجم مبيعات", "JOD", "0.125  0.250", "2.425  9.700", "9.950")).Kind);
        // The till's own memory says otherwise: the paper's currency decides.
        Assert.Equal(9.95m, Say(null, Paper("فاتورة بيع", "JOD", "3.125  6.250", "0.925  3.700", "9.950")).Total);
        Assert.Equal(9950m, Say(null, Paper("فاتورة بيع", "IQD", "3,125  6,250", "1,000  3,700", "9,950")).Total);
        // «4.60013.800», «6.750.3.375»: two columns read as one number.
        Assert.Equal(16.9m, Say(3, Paper("فاتورة بيع", "JOD", "4.60013.800", "3.1003.100", "16.900")).Total);
        Assert.Equal(9.8m, Say(3, Paper("فاتورة بيع", "JOD", "6.750.3.375", "3.050 3.050", "9.800")).Total);
    }

    /// <summary>«كمامة طبية» was read as «طلبية» misspelt: no pharmacy that sells masks got a slip. A return's misspelt heading still counts.</summary>
    public static void TestEverydayWordsStopNoSlip()
    {
        var now = new DateTime(2026, 8, 11, 20, 30, 0);
        PaperKind Kind(string head, string item) => SmartReader.Read(ReceiptPage.FromLines(new[] { "صيدلية الحي", head, "رقم الفاتورة  9705346", "التاريخ  11/08/2026", "الساعة  20:29", item, "13.750  2.750  x  5", "خبز", "1.000  1.000  x  1", "المجموع  14.750", "المدفوع  14.750" }, "ocr", exact: false), new ReaderMemory { Decimals = 3 }, now).Kind;
        foreach (var item in new[] { "كمامة طبية", "كنافة ملكية", "Craft", "جبنة قلبية", "ماء معدئي", "علبية حليب" }) Assert.Equal(PaperKind.Sale, Kind("إيصال دفع", item), item);
        foreach (var head in new[] { "مرتجع", "مرتفع", "مرتجع مبيعات", "** فاتورة ملعاء **" }) Assert.Equal(PaperKind.Refund, Kind(head, "خبز"), head);
        foreach (var head in new[] { "فاتورة مبدئية", "فاتورة مبدنية", "طلبية" }) Assert.Equal(PaperKind.PreBill, Kind(head, "خبز"), head);
    }

    /// <summary>What a picture makes of a label's marks: a colon read as «٠» before the number is no number, and the small l of «Sl-» is an I.</summary>
    public static void TestMarksOfALabelAreNoNumber()
    {
        var now = new DateTime(2026, 8, 11, 20, 30, 0);
        ReadResult Of(string number)
        {
            var page = ReceiptPage.FromLines(new[] { "بقالة الحي", "فاتورة ضريبية مبسطة", number, "التاريخ  11/08/2026", "الساعة  20:29", "شاي  13.750  2.750  x  5", "خبز  1.000  1.000  x  1", "المجموع  14.750", "المدفوع  14.750" }, "ocr", exact: false);
            return SmartReader.Read(new ReceiptPage(page.Runs.Select(r => new TextRun(r.Text, r.X, r.Y, r.Width, r.Height, r.Bold) { Sure = true }).ToList(), "ocr", exact: false), new ReaderMemory { Decimals = 3 }, now);
        }
        Assert.Equal("047573", Of("047573  ٠  رقم الفاتورة").InvoiceNo, "colon read as zero");
        Assert.Equal("SI-91131", Of("Invoice No  Sl-91131").InvoiceNo, "small l among capitals");
    }

    /// <summary>Two readers that prove the same total and see the same number, neither sure of its digits, are certain together. Not of a code of letters and digits, and not when one saw a refund.</summary>
    public static void TestTwoReadersSettleTheNumber()
    {
        var now = new DateTime(2026, 8, 11, 20, 30, 0);
        ReadResult Both(string a, string b, string head = "إيصال دفع")
        {
            ReceiptPage Page(string no, string title) => ReceiptPage.FromLines(new[] { "محل الحي", title, no + "  رقم الفاتورة", "التاريخ  11/08/2026", "المجموع  14.750", "المدفوع  20.000", "الباقي  5.250" }, "ocr", exact: false);
            var pages = new List<ReceiptPage> { Page(a, "إيصال دفع"), Page(b, head) };
            ReadResult Says(ReceiptPage p) => SmartReader.Read(p, new ReaderMemory { Decimals = 3 }, now);
            return OcrPages.Judge(pages, Says(pages[0]), Says);
        }
        var r = Both("9705346", "9705346");
        Assert.True(r.Certain && r.InvoiceNo == "9705346" && r.Total == 14.75m, $"the same number: {r.InvoiceWhy}, {r.TotalWhy}");
        Assert.True(!Both("9705346", "9705348").Certain, "two numbers");
        Assert.True(!Both("KA6B9LKX", "KA6B9LKX").Certain, "letters among digits");
        Assert.True(!Both("9705346", "9705346", "فاتورة مرتجع").Certain, "one saw a refund");
    }

    /// <summary>One printed mark read as «,» here and «٫» there: 77.664 was taken for 77664, for certain. Two marks in one number stay two.</summary>
    public static void TestOneMarkReadInTwoWaysIsOne()
    {
        string Of(params string[] texts) => string.Join(" ", PictureText.Mended(texts.Select((t, i) => new TextRun(t, 0, i * 20, 60, 12)).ToList()).Select(r => r.Text));
        Assert.Equal("٣٫٣٢٥ ٣٫٣٢٥ ٤٫٣٠٠ ٧٧٫٦٦٤", Of("٣,٣٢٥", "٣٫٣٢٥", "٤٫٣٠٠", "٧٧٫٦٦٤"), "one mark");
        Assert.Equal("٣٫٣٢٥ ٢٫٣٢٥ ٤٫٣٠٠ ١٥١٫٧٧٢", Of("٣٫٣٢٥", "٢٫٣٢٥", "٤٫٣٠٠", "١٥١٬٧٧٢"), "the third look of one mark");
        var lost = SmartReader.Read(ReceiptPage.FromLines(new[] { "محل الحي", "رقم الفاتورة  9705346", "التاريخ  11/08/2026", "شاي  13.750  2.750  x  5", "خبز  1.000  1.000  x  1", "المجموع  14,750", "المدفوع  20,000", "الباقي  5,250" }, "ocr", exact: false), new ReaderMemory(), new DateTime(2026, 8, 11, 20, 30, 0));
        Assert.True(!(lost.TotalCertain && lost.Total > 1000), $"a thousand times its worth: {lost.Total} {lost.TotalWhy}");
        Assert.Equal("١,٢٣٤٫٥٠٠ ٣٫٣٢٥ ٤٫٣٠٠ ٢,٥٠٠", Of("١,٢٣٤٫٥٠٠", "٣٫٣٢٥", "٤٫٣٠٠", "٢,٥٠٠"), "two marks");
        Assert.Equal("١,٢٥٠ ٣,٥٠٠", Of("١,٢٥٠", "٣,٥٠٠"), "thousands of dinars");
    }

    /// <summary>The discount's word was misread and the net amount too: what was paid less the change says that the total is not the end.</summary>
    public static void TestATotalThatWasLoweredBelow()
    {
        var now = new DateTime(2026, 8, 14, 14, 15, 0);
        ReadResult Say(params string[] foot) => SmartReader.Read(ReceiptPage.FromLines(new[] { "رقم الفاتورة  39239", "التاريخ  14/08/2026  14:14", "خاتم  2  42800.00  85600.00", "سلسلة  3  16750.00  50250.00", "المجموع  135850.00" }.Concat(foot).ToArray(), "ocr", exact: false), new ReaderMemory { Decimals = 2 }, now);
        Assert.True(Say().TotalCertain, "nothing below");
        ReadResult Lost(string total) => SmartReader.Read(ReceiptPage.FromLines(new[] { "رقم الفاتورة  81876", "التاريخ  14/08/2026  14:14", "كرسي  4  1150000  4600000", "طاولة  2  780.00  1560000", "وحدة  1  2350000  2350000", "المجموع  " + total, "الاجما  9701.40", "البافي  98.60" }, "ocr", exact: false), new ReaderMemory { Decimals = 2 }, now);
        Assert.True(!Lost("8510000").TotalCertain, "the mark was lost, its zeros were not");
        Assert.True(!Say("الخسم  13585.00", "نقي  122300.00", "الباقي  35.00").TotalCertain, "paid less change is less");
    }

    /// <summary>One reader is sure, another sees the same amount and number: enough. Another that is sure of something else: never.</summary>
    public static void TestAnotherReadingMayConfirm()
    {
        ReadResult R(decimal total, string no, bool sure, int solid = 2, bool made = false) => new() { Kind = PaperKind.Sale, Total = total, TotalCertain = sure, InvoiceNo = no, InvoiceCertain = sure, InvoiceMade = made, Solid = solid };
        bool Judge(params ReadResult[] says)
        {
            var pages = says.Select(_ => new ReceiptPage(Array.Empty<TextRun>(), "ocr", false)).ToList();
            var of = pages.Zip(says, (p, r) => (p, r)).ToDictionary(x => x.p, x => x.r);
            return OcrPages.Judge(pages.ToList(), says[0], p => of[p]).Certain;
        }
        Assert.True(!Judge(R(5, "12", true)), "one alone, its digits not clear");
        Assert.True(Judge(R(5, "12", true), R(5, "12", false)), "another sees the same");
        Assert.True(!Judge(R(5, "12", true, solid: 1), R(5, "12", false)), "one sum only: both may have lost the same digit");
        Assert.True(!Judge(R(5, "12", true), R(5, "13", false)), "another number");
        Assert.True(!Judge(R(5, "12", true), R(5, "12", false), R(6, "12", true)), "one is sure of another amount");
        Assert.True(!Judge(R(5, "M1", true, made: true), R(5, "12", false)), "a printed number was seen: read on before a mark is made");
        Assert.True(Judge(R(5, "M1", true, made: true), R(5, "M2", false, made: true)), "nobody sees a number");
    }

    /// <summary>The program's own mark for a sale whose number is in doubt (Ali, 30 Dec 2026): one sale, one name.</summary>
    public static void TestOwnMarkNamesASaleOnce()
    {
        ReadResult Next(ReaderMemory m, ReceiptPage p) { var r = SmartReader.Read(p, m, Now); SmartReader.Remember(p, r, m, Now); return r; }
        ReceiptPage Pic(string no, string total, string time) => Beside(no, total, time, exact: false);
        SmartReader.OwnNames = false;
        Assert.True(!Next(new ReaderMemory { Decimals = 3 }, Pic("53430", "2.540", "17:41")).Certain, "without it: no number, no QR");
        SmartReader.OwnNames = true;
        {
            var m = new ReaderMemory { Decimals = 3 };
            var a = Next(m, Pic("53430", "2.540", "17:41"));
            Assert.True(a.Certain && a.InvoiceMade, "a proven total and its minute: " + a.InvoiceWhy);
            Assert.Equal(a.InvoiceNo, Next(m, Pic("53430", "2.540", "17:41")).InvoiceNo);
            Assert.True(!Next(m, Pic("53430", "2.540", "17:55")).Certain, "a reprint with a new time never gets a second QR");
            Assert.True(!Next(m, Pic("S3430", "2.540", "17:58")).Certain, "nor one that reads otherwise");
            var other = Next(m, Pic("53431", "7.000", "17:59"));
            Assert.True(other.Certain && other.InvoiceNo != a.InvoiceNo, "another sale: " + other.InvoiceWhy);
            Assert.True(!Next(new ReaderMemory { Decimals = 3 }, Pic("53430", "2.540", "")).Certain, "the total alone names nothing");
        }
    }

    public static void TestLongPaperIsFast()
    {
        var lines = new List<string> { "Invoice No 77", "25/12/2026 18:00" };
        decimal sum = 0;
        for (int i = 0; i < 300; i++) { decimal p = 1.05m + i % 41; lines.Add($"Article number {i} of the shelf   1   {p:0.00}   {p:0.00}"); sum += p; }
        lines.Add($"TOTAL   {sum:0.00}");
        var page = Page(lines.ToArray());
        Read(page);
        // The best of some: other programs of the build machine cost time too.
        double best = double.MaxValue;
        for (int i = 0; i < 20; i++) { var w = Stopwatch.StartNew(); Read(page); best = Math.Min(best, w.Elapsed.TotalMilliseconds); }
        Assert.True(best < 100, $"300 rows in {best:0} ms");
        Sure(sum, "77", page, "300 rows");
    }

    public static void TestStrangeInputNeverThrows()
    {
        var rnd = new Random(7);
        const string bits = "0123456789.,-/#%()*xX:;=@ \tABCtotalجمعرقم٠١٢٫٬०१कुल№€$\u200F\u0301\uFFFE\uD83D\uDE00'\"\\|~";
        var m = new ReaderMemory();
        for (int n = 0; n < 1500; n++)
        {
            var runs = new List<TextRun>();
            for (int i = rnd.Next(0, 40); i > 0; i--)
            {
                var sb = new StringBuilder();
                for (int k = rnd.Next(0, 30); k > 0; k--) sb.Append(rnd.Next(3) == 0 ? " 12.50 TOTAL 7 25/12/2026"[rnd.Next(25)] : bits[rnd.Next(bits.Length)]);
                double Any() => rnd.Next(30) switch { 0 => 0, 1 => -5, 2 => 1e9, 3 => double.NaN, _ => rnd.Next(0, 400) };
                runs.Add(new TextRun(sb.ToString(), Any(), Any(), Any(), rnd.Next(20) == 0 ? Any() : rnd.Next(1, 30), rnd.Next(2) == 0));
            }
            var page = new ReceiptPage(runs, "emf", rnd.Next(2) == 0, 0, new[] { bits.Substring(rnd.Next(bits.Length)) });
            var r = SmartReader.Read(page, m, Now);
            Assert.True(!r.TotalWhy.StartsWith("reader error", StringComparison.Ordinal), "threw inside: " + r.TotalWhy + " at " + n);
            SmartReader.Remember(page, r, m, Now);
            if (page.Rows.Count > 0) SmartReader.Teach(page, rnd.Next(-1, page.Rows.Count), rnd.Next(page.Rows.Count), m, Now);
        }
        Assert.True(JsonSerializer.Serialize(m).Length < 50_000, "memory after noise " + JsonSerializer.Serialize(m).Length);
        Read(new ReceiptPage(Array.Empty<TextRun>(), "emf", true));
    }
}
