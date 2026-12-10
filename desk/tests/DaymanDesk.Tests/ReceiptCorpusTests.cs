using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>
/// WO-129: a table-driven corpus of receipt templates. Every row runs as printed (logical order) and, when it holds
/// Arabic, also in visual order (ArabicPrintEncoder.ToVisual, what many POS programs send to the printer).
/// </summary>
public static class ReceiptCorpusTests
{
    static ExtractResult X(string[] lines, IReadOnlyCollection<string>? recent = null) => ReceiptExtractor.Extract(lines, recentInvoices: recent);

    static IEnumerable<(string how, string[] lines)> BothOrders(string[] lines)
    {
        yield return ("logical", lines);
        if (lines.Any(l => l.Any(TextNormalizer.IsArabicLetter)))
            yield return ("visual", lines.Select(Visual).ToArray());
    }

    /// <summary>ArabicPrintEncoder.ToVisual, with Arabic-Indic digits and separators kept left to right as bidi does.</summary>
    static string Visual(string s)
    {
        static bool Ltr(char c) => (c < 0x80 && char.IsLetterOrDigit(c)) || ".,:/%-+#@_".IndexOf(c) >= 0
            || (c >= '٠' && c <= '٩') || (c >= '۰' && c <= '۹') || c == '٫' || c == '٬';
        var rev = TextNormalizer.Reverse(s).ToCharArray();
        for (int i = 0; i < rev.Length; i++)
        {
            if (!Ltr(rev[i])) continue;
            int j = i;
            while (j + 1 < rev.Length && (Ltr(rev[j + 1]) || (rev[j + 1] == ' ' && j + 2 < rev.Length && Ltr(rev[j + 2])))) j++;
            Array.Reverse(rev, i, j - i + 1);
            i = j;
        }
        return new string(rev);
    }

    // (name, lines, expected total; null = no total)
    static readonly (string name, string[] lines, decimal? total)[] Totals =
    {
        // Labels, Arabic
        ("ajmali after tax", Receipts.Arabic, 6.670m),
        ("after discount", new[] { "المجموع 10.000", "الخصم 1.000", "الإجمالي بعد الخصم 9.000" }, 9.000m),
        ("mablagh ijmali", new[] { "المبلغ الإجمالي 12.500" }, 12.500m),
        ("majmoo kulli", new[] { "المجموع 10.000", "المجموع الكلي 11.000" }, 11.000m),
        ("mustahaq", new[] { "المبلغ المستحق 4.250" }, 4.250m),
        ("safi fatoora", new[] { "المجموع 4.000", "الخصم 0.250", "صافي الفاتورة 3.750" }, 3.750m),
        ("matloob", new[] { "المطلوب: 6.000" }, 6.000m),
        ("tatweel", new[] { "الاجمـــالي 5.500" }, 5.500m),
        ("alef maqsura", new[] { "إجمالى 5.500" }, 5.500m),
        ("al apart", new[] { "ال مجموع 2.000" }, 2.000m),
        ("spaces", new[] { "المجموع    الكلي   7.000" }, 7.000m),
        ("inclusive", new[] { "الإجمالي 10.000", "الضريبة 1.600", "الإجمالي شامل الضريبة 11.600" }, 11.600m),
        // Labels, English
        ("grand total", Receipts.English, 11.600m),
        ("grandtotal glued", new[] { "Total 10.000", "Tax 1.600", "GRANDTOTAL 11.600" }, 11.600m),
        ("net total", new[] { "Total 10.000", "Discount 1.000", "Net Total 9.000" }, 9.000m),
        ("amount due", new[] { "Total 10.000", "Amount Due 10.000" }, 10.000m),
        ("total due", new[] { "Total Due: 3.000" }, 3.000m),
        ("balance due", new[] { "Balance Due 3.000" }, 3.000m),
        ("bare balance is no total", new[] { "Balance 3.000" }, null),
        ("balance after cash is the change", new[] { "Cash 20.000", "Balance 15.000" }, null),
        ("balance beside the total", new[] { "Total 5.000", "Cash 20.000", "Balance 15.000" }, 5.000m),
        ("total incl vat", new[] { "Total 10.000", "VAT 16% 1.600", "Total incl. VAT 11.600" }, 11.600m),
        ("total after discount", new[] { "Total 10.000", "Discount 1.000", "Total after discount 9.000" }, 9.000m),
        // Mixed
        ("mixed", new[] { "Invoice No 77", "المجموع Total 8.250 JD" }, 8.250m),
        ("value next line", new[] { "الإجمالي", "8.250 JD" }, 8.250m),
        // Forbidden labels: never the payable amount
        ("subtotal only", new[] { "Subtotal 10.000" }, null),
        ("majmoo far3i only", new[] { "المجموع الفرعي 10.000" }, null),
        ("discount only", new[] { "Discount 1.000", "الخصم 1.000" }, null),
        ("tax only", new[] { "VAT 1.600", "الضريبة 1.600", "Tax 16% 1.600" }, null),
        ("cash only", new[] { "Cash 20.000", "نقداً 20.000", "المدفوع 20.000", "Paid 20.000" }, null),
        ("change only", new[] { "Change 8.400", "الباقي 3.330", "المتبقي للزبون 3.330" }, null),
        ("counts only", new[] { "عدد الأصناف 3", "Qty 4", "Total Qty 4", "مجموع الكميات 4", "Total items 3" }, null),
        ("total before discount", new[] { "الإجمالي قبل الخصم 10.000" }, null),
        ("total discount", new[] { "Total discount 1.000", "اجمالي الخصم 1.000" }, null),
        ("total tax", new[] { "Total tax 1.600", "اجمالي الضريبة 1.600" }, null),
        ("label next line is another label", new[] { "Total", "Tax 1.600" }, null),
        ("forbidden around total", new[] { "Subtotal 10.000", "Discount 1.000", "VAT 1.440", "Total 10.440", "Cash 20.000", "Change 9.560" }, 10.440m),
        // Equal rank, different amounts: no guess
        ("ambiguous totals", new[] { "Total 10.000", "Total 11.600" }, null),
        ("ambiguous ajmali", new[] { "الإجمالي 10.000", "الإجمالي 11.600" }, null),
        ("same amount twice", new[] { "Total 10.000", "Total 10.000 JD" }, 10.000m),
        // Number formats
        ("comma decimal", new[] { "Total 2,750" }, 2.750m),
        ("thousands and decimals", new[] { "Total 1,250.500" }, 1250.500m),
        ("european", new[] { "Total 1.250,500" }, 1250.500m),
        ("arabic-indic", new[] { "المجموع ٢٫٧٥٠" }, 2.750m),
        ("arabic-indic thousands", new[] { "المجموع ١٬٢٥٠٫٥٠٠" }, 1250.500m),
        ("lone arabic thousands separator", new[] { "المجموع ٢٬٧٥٠" }, null),
        ("lone arabic thousands separator with currency", new[] { "المجموع ٢٬٧٥٠ د.أ", "الإجمالي ١٬٥٠٠ دينار" }, null),
        ("arabic thousands with latin decimal", new[] { "المجموع 1٬250.500" }, 1250.500m),
        ("single comma stays decimal", new[] { "المجموع 2,750 د.أ" }, 2.750m),
        ("persian digits", new[] { "المجموع ۲٫۷۵۰" }, 2.750m),
        ("jd before", new[] { "Total JD 2.750" }, 2.750m),
        ("jod after", new[] { "Total 2.750 JOD" }, 2.750m),
        ("jd glued", new[] { "Total 2.750JD" }, 2.750m),
        ("da before", new[] { "المجموع د.أ 2.750" }, 2.750m),
        ("dinar after", new[] { "المجموع 2.750 دينار" }, 2.750m),
        ("fils", new[] { "المجموع 2750 فلس" }, 2.750m),
        ("fils english", new[] { "Total 2750 fils" }, 2.750m),
        ("dinar and fils", new[] { "المجموع 2 دينار و 750 فلس" }, 2.750m),
        ("currency fallback", new[] { "Thank you", "4.500 JOD" }, 4.500m),
    };

    public static void TestTotalCorpus()
    {
        foreach (var (name, lines, total) in Totals)
            foreach (var (how, l) in BothOrders(lines))
            {
                // The visual form of «2 دينار و 750 فلس» swaps the two numbers' words: only the logical one is supported.
                if (name == "dinar and fils" && how == "visual") continue;
                var e = X(l);
                Assert.Equal(total, e.Total, $"{name} ({how})");
            }
    }

    public static void TestPayableIsConfident()
    {
        foreach (var name in new[] { "after discount", "inclusive", "net total", "grand total", "safi fatoora", "mustahaq" })
        {
            var e = X(Totals.First(t => t.name == name).lines);
            Assert.True(e.TotalConfidence >= DeskAgent.MinConfidence, name + " " + e.TotalConfidence);
        }
    }

    // (name, lines, expected invoice; null = none)
    static readonly (string name, string[] lines, string? invoice)[] Invoices =
    {
        ("raqm al-fatoora", new[] { "رقم الفاتورة: 1001" }, "1001"),
        ("fatoora raqm", new[] { "فاتورة رقم 1001" }, "1001"),
        ("al-fatoora raqm", new[] { "الفاتورة رقم: 1001" }, "1001"),
        ("raqm al-talab", new[] { "رقم الطلب 55" }, "55"),
        ("al-talab hash", new[] { "الطلب # 55" }, "55"),
        ("order no", new[] { "Order No: 55" }, "55"),
        ("order hash", new[] { "Order #55" }, "55"),
        ("invoice hash", new[] { "Invoice # 1001" }, "1001"),
        ("invoice glued hash", new[] { "Invoice#1001" }, "1001"),
        ("inv", new[] { "Inv: 1001" }, "1001"),
        ("inv.no", new[] { "INV.NO 1001" }, "1001"),
        ("bill no", new[] { "Bill No 1001" }, "1001"),
        ("receipt no", new[] { "Receipt No. 1001" }, "1001"),
        ("bare hash", new[] { "#1001", "Total 5.000" }, "1001"),
        ("alnumeric value", new[] { "Invoice: INV-2291" }, "INV-2291"),
        ("value next line", new[] { "رقم الفاتورة", "A-77" }, "A-77"),
        ("invoice beats order", new[] { "رقم الطلب 17", "رقم الفاتورة 1001" }, "1001"),
        ("invoice with date", new[] { "رقم الفاتورة 1001  التاريخ 10/12/2026 12:30" }, "1001"),
        // Traps: never a date, time, phone, tax, cashier or table number
        ("date only", new[] { "Date 10/12/2026", "Time 12:30" }, null),
        ("phone below label", new[] { "رقم الفاتورة", "هاتف 0791234567" }, null),
        ("mobile as value", new[] { "Invoice No 0791234567" }, null),
        ("tax number", new[] { "الرقم الضريبي 123456", "Tax No 123456", "VAT # 123456" }, null),
        ("table", new[] { "Table # 5", "رقم الطاولة 7" }, null),
        ("cashier", new[] { "Cashier #3", "الكاشير 3", "User: 12" }, null),
        ("hash mid-line", new[] { "Burger #2  1.500" }, null),
        ("bare bill and order", new[] { "Bill 17", "Order 17" }, null),
        ("inv glued", new[] { "INV-2291" }, null),
    };

    public static void TestInvoiceCorpus()
    {
        foreach (var (name, lines, invoice) in Invoices)
            foreach (var (how, l) in BothOrders(lines))
                Assert.Equal(invoice, X(l).InvoiceNo, $"{name} ({how})");
    }

    static readonly string[] Recent = { "1000", "1001", "1002" };

    public static void TestHashItemIsNotConfidentInvoice()
    {
        var e = X(new[] { "#2 Burger 2.500", "Total 2.500" });
        Assert.True(e.InvoiceConfidence < DeskAgent.MinConfidence, "a line-start # is never confident " + e.InvoiceConfidence);
    }

    public static void TestDateEmbeddedInvoicesSkipDrift()
    {
        var daily = new[] { "202612090017", "202612090018" };
        Assert.True(X(new[] { "Invoice No 202612100001" }, daily).InvoiceConfidence >= DeskAgent.MinConfidence, "next day");
        Assert.True(!X(new[] { "Invoice No 202612100001" }, daily).InvoiceFar, "not far");
        Assert.True(X(new[] { "Invoice No 26121001" }, new[] { "26120901" }).InvoiceConfidence >= DeskAgent.MinConfidence, "8 digits");
        // Short numbers keep the check beside long ones.
        Assert.True(X(new[] { "Invoice No 90000" }, new[] { "202612090017", "1000" }).InvoiceFar, "short still checked");
    }

    public static void TestInvoicePlausibility()
    {
        var near = X(new[] { "رقم الفاتورة 1003", "Total 5.000" }, Recent);
        Assert.True(near.InvoiceConfidence >= DeskAgent.MinConfidence && !near.InvoiceFar, "near is fine");

        var edge = X(new[] { "رقم الفاتورة 6002", "Total 5.000" }, Recent);
        Assert.True(edge.InvoiceConfidence >= DeskAgent.MinConfidence, "exactly 5000 away is fine");

        var far = X(new[] { "رقم الفاتورة 6003", "Total 5.000" }, Recent);
        Assert.Equal("6003", far.InvoiceNo, "the value is kept");
        Assert.True(far.InvoiceConfidence < DeskAgent.MinConfidence, "far is refused " + far.InvoiceConfidence);
        Assert.True(far.InvoiceFar, "far flagged");

        var weak = X(new[] { "#99999" }, Recent);
        Assert.True(weak.InvoiceConfidence < DeskAgent.MinConfidence, "far");

        // Letters on either side, or no numeric history: no check.
        Assert.True(X(new[] { "Invoice No A-99999" }, Recent).InvoiceConfidence >= DeskAgent.MinConfidence, "letters");
        Assert.True(X(new[] { "Invoice No 99999" }, new[] { "A-1", "B-2" }).InvoiceConfidence >= DeskAgent.MinConfidence, "letter history");
        Assert.True(X(new[] { "Invoice No 99999" }, Array.Empty<string>()).InvoiceConfidence >= DeskAgent.MinConfidence, "no history");
        Assert.True(X(new[] { "Invoice No 99999" }).InvoiceConfidence >= DeskAgent.MinConfidence, "no history given");
        // Leading zeros are the same number.
        Assert.True(X(new[] { "Invoice No 001003" }, Recent).InvoiceConfidence >= DeskAgent.MinConfidence, "leading zeros");
    }

    public static void TestPlausibilityKeepsLearnedValue()
    {
        var lines = new[] { "شركة", "رقم الفاتورة 1003", "رقم الطلب 9", "Total 5.000" };
        var inv = ReceiptExtractor.LearnInvoice(lines, 1)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(lines, 3)!.Value.field;
        var ok = ReceiptExtractor.Extract(lines, inv, tot, recentInvoices: Recent);
        Assert.Equal("1003", ok.InvoiceNo, "learned");
        Assert.Equal(ReceiptExtractor.LearnedConfidence, ok.InvoiceConfidence, "learned confidence");

        var jump = new[] { "شركة", "رقم الفاتورة 87003", "رقم الطلب 9", "Total 5.000" };
        var e = ReceiptExtractor.Extract(jump, inv, tot, recentInvoices: Recent);
        Assert.Equal("87003", e.InvoiceNo, "the learned field still chooses the value");
        Assert.True(e.InvoiceConfidence < DeskAgent.MinConfidence && e.InvoiceFar, "a misread jump is not registered");
    }

    // (name, lines, +1 raised / 0 unchanged / -1 refused) for the arithmetic check; the total is the last labelled line.
    static readonly (string name, string[] lines, int effect)[] Sums =
    {
        ("items match", new[] { "Burger 2 2.500 5.000", "Pepsi 1 0.750 0.750", "Total 5.750" }, 1),
        ("items x match", new[] { "برجر 2 x 2.500 = 5.000", "بيبسي 1 x 0.750 = 0.750", "المجموع 5.750" }, 1),
        ("items discount tax", new[] { "Item A 2 5.000 10.000", "Discount 10% 1.000", "VAT 16% 1.440", "Total 10.440" }, 1),
        ("tax included", new[] { "Item A 1 10.000 10.000", "VAT included 1.379", "Total 10.000" }, 1),
        ("weight", new[] { "Cheese 0.355 2.990 1.061", "Total 1.061" }, 1),
        ("table two-line item", new[] { "برجر لحم", "2 x 2.500 5.000", "Total 5.000" }, 1),
        ("subtotal line skipped", new[] { "Item A 2 2.500 5.000", "Subtotal 5.000", "Discount 0.500", "Net Total 4.500" }, 1),
        ("contradiction", new[] { "Burger 2 2.500 5.000", "Pepsi 1 0.750 0.750", "Total 7.500" }, -1),
        ("contradiction arabic", new[] { "برجر 2 2.500 5.000", "بيبسي 1 0.750 0.750", "الإجمالي 57.500" }, -1),
        // An integer charge line is no amount line: the sum contradicts and the receipt is refused (fail-safe, documented).
        ("integer charge line", new[] { "Burger 2 2.500 5.000", "Delivery 1", "Total 6.000" }, -1),
        ("unknown charge line", new[] { "Burger 2 2.500 5.000", "Delivery 1.000", "Total 6.000" }, 0),
        ("unknown charge contradicts nothing", new[] { "Burger 2 2.500 5.000", "Service 1.000", "Total 9.000" }, 0),
        ("item without qty x price", new[] { "Burger 5.000", "Pepsi 2.000", "Total 9.000" }, 0),
        ("qty and total only", new[] { "Burger 2 5.000", "Total 9.000" }, 0),
        ("item line misread", new[] { "Burger 2 2.500 5.900", "Total 5.000" }, 0),
        ("discount without amount", new[] { "Item A 1 10.000 10.000", "Discount 10%", "Total 9.000" }, 0),
        ("tax without amount", new[] { "Item A 1 10.000 10.000", "VAT 16%", "Total 11.600" }, 0),
        ("no items", new[] { "Invoice 5", "Total 9.000" }, 0),
    };

    public static void TestArithmeticCorpus()
    {
        foreach (var (name, lines, effect) in Sums)
            foreach (var (how, l) in BothOrders(lines))
            {
                var e = X(l);
                // The same receipt without its item lines: the confidence the labels alone give.
                var labelsOnly = X(l.Where(x => ReceiptExtractor.HasTotalLabel(x)).ToArray());
                Assert.True(e.Total != null, $"{name} ({how}): the check never removes the total");
                Assert.Equal(labelsOnly.Total, e.Total, $"{name} ({how}): the check never picks the total");
                switch (effect)
                {
                    case 1: Assert.True(e.TotalConfidence > labelsOnly.TotalConfidence, $"{name} ({how}) raised {e.TotalConfidence}"); break;
                    case 0: Assert.Equal(labelsOnly.TotalConfidence, e.TotalConfidence, $"{name} ({how}) unchanged"); break;
                    default: Assert.True(e.TotalConfidence < DeskAgent.MinConfidence, $"{name} ({how}) refused {e.TotalConfidence}"); break;
                }
            }
    }

    public static void TestBonusNeverLiftsUnmatchedLearnedCap()
    {
        // Confirmed on «الصافي»; here that line is unreadable, the heuristic falls back to «المجموع», which the items match.
        var good = new[] { "رقم الفاتورة 1001", "Item 1 10.000 10.000", "المجموع 10.000", "خصم 1.000", "الصافي 9.000" };
        var inv = ReceiptExtractor.LearnInvoice(good, 0)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(good, 4)!.Value.field;
        var bad = new[] { "رقم الفاتورة 1002", "Item 1 10.000 10.000", "المجموع 10.000", "خصم 1.000", "%%%% 9.000" };
        var e = ReceiptExtractor.Extract(bad, inv, tot);
        Assert.Equal<decimal?>(10.000m, e.Total, "heuristic value");
        Assert.True(e.TotalConfidence < DeskAgent.MinConfidence, "capped after the bonus " + e.TotalConfidence);
    }

    public static void TestArithmeticRefusesLearnedTotal()
    {
        var good = new[] { "رقم الفاتورة 1001", "Burger 2 2.500 5.000", "Pepsi 1 0.750 0.750", "Total 5.750" };
        var inv = ReceiptExtractor.LearnInvoice(good, 0)!.Value.field;
        var tot = ReceiptExtractor.LearnTotal(good, 3)!.Value.field;
        Assert.True(ReceiptExtractor.Extract(good, inv, tot).TotalConfidence >= DeskAgent.MinConfidence, "matching learned total");
        var bad = new[] { "رقم الفاتورة 1002", "Burger 2 2.500 5.000", "Pepsi 1 0.750 0.750", "Total 8.750" };
        var e = ReceiptExtractor.Extract(bad, inv, tot);
        Assert.Equal<decimal?>(8.750m, e.Total, "learned value kept");
        Assert.True(e.TotalConfidence < DeskAgent.MinConfidence, "contradicted learned total is not registered");
    }
}
