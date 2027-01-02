namespace DaymanDesk.Core;

/// <summary>What a paper calls itself, finer than PaperKind: for the owner's screen and for counting what shops print. It decides no points.</summary>
public enum PaperName { None, Kitchen, Packing, PreBill, Quote, DeliveryNote, Training, Reprint, Void, Refund, Unpaid, Deposit, Report, Conflict, Incomplete }

internal static class PaperNames
{
    const string Words = @"
Packing طلب تجهيز|تجهيز|قائمة تعبئة|تعبئة|packing slip|packing list|packing|pick list|picking list
Kitchen طلب مطبخ|طلب تحضير|نسخة المطبخ|للمطبخ|مطبخ|تحضير|prep ticket|kitchen order|kitchen ticket|kitchen copy|kitchen|kot|order ticket|preparation
Quote عرض سعر|عرض أسعار|تسعيرة|تسعير|سعر عرض|أسعار عرض|quotation|quote|price quote|estimate|quotation only
DeliveryNote إذن تسليم|سند تسليم|مذكرة تسليم|delivery note
Training تدريب فقط|تدريب|وضع التدريب|بيع تجريبي|تجريبي|عملية تجريبية|فاتورة تجريبية|فاتورة تدريب|فاتورة تدريبية|طباعة تجريبية|تجربة طباعة|training only|training|training mode|training receipt|test print|test sale|test receipt|demo sale|practice mode
Reprint إعادة طباعة|نسخة مكررة|معاد طباعتها|معاد الطباعة|نسخة معادة|صورة طبق الأصل|طبق الأصل|بدل فاقد|نسخة ثانية|نسخة|مكرر|مكررة|reprint|duplicate|duplicate copy|duplicate receipt|reprinted|reprint copy|copy
Void ملغاة|ملغي|ملغية|فاتورة ملغاة|إلغاء|تم الإلغاء|إلغاء فاتورة|void|voided|cancelled|canceled|cancellation|void receipt|void sale
Refund مرتجع|مرتجع مبيعات|مرجع مبيعات|فاتورة مرتجع|مردود|مردودات|مردودات مبيعات|مرتجعات|استرجاع|استرداد|إشعار دائن|refund|return|sales return|refund receipt|return receipt|credit note|returned
Deposit عربون فقط|سند عربون|إيصال عربون|عربون|deposit only|deposit receipt|advance deposit|booking deposit|deposit
Unpaid غير مدفوعة|غير مدفوع|حساب غير مدفوع|فاتورة غير مدفوعة|لم تدفع|غير مسددة|بانتظار الدفع|unpaid|not paid|unpaid bill|bill not paid|payment pending|pending payment|awaiting payment
PreBill حساب مبدئي|فاتورة مبدئية|مبدئي|مبدئية|حساب قبل الدفع|قبل الدفع|فاتورة أولية|كشف طاولة|حساب طاولة|حساب مؤقت|فاتورة مؤقتة|شيك مبدئي|pro forma|proforma|proforma invoice|pre bill|prebill|provisional bill|draft|draft bill|guest check|interim bill|temporary bill
Report تقرير يومي|التقرير اليومي|تقرير إغلاق|تقرير الإغلاق|تقرير المبيعات|تقرير|إغلاق|إغلاق الصندوق|نهاية اليوم|نهاية الوردية|جرد|closing report|z report|x report|daily report|sales report|shift report|end of day|day end|report|z reading|x reading";

    static readonly Dictionary<string, PaperName> Names = Load();

    static Dictionary<string, PaperName> Load()
    {
        var d = new Dictionary<string, PaperName>(StringComparer.Ordinal);
        foreach (var line in Words.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 3))
        {
            int at = line.IndexOf(' ');
            var name = (PaperName)Enum.Parse(typeof(PaperName), line.Substring(0, at));
            foreach (var p in line.Substring(at + 1).Split('|')) if (Lexicon.Joined(p) is { Length: > 0 } key && !d.ContainsKey(key)) d[key] = name;
        }
        return d;
    }

    /// <summary>The first row that is such a name and nothing else. (A picture: one letter of a long one may differ.)</summary>
    public static PaperName Of(Sheet s, TotalFound total, ICollection<string> known)
    {
        foreach (var row in s.Rows)
        {
            if (row.Tokens.Count == 0 || row.Tokens.Any(t => t.Kind is not (TokenKind.Word or TokenKind.Mark)) || known.Contains(row.Static)) continue;
            string key = string.Concat(row.Tokens.Where(t => t.Kind == TokenKind.Word).Select(t => t.Canon));
            if (!s.Exact) key = key.Length > 8 ? key.Replace("ال", "") : key;
            if (Names.TryGetValue(key, out var name)) return name;
            if (!s.Exact && key.Length >= 6) foreach (var n in Names) if (n.Key.Length >= 6 && Lexicon.OneOff(key, n.Key)) return n.Value;
        }
        return total.Torn ? PaperName.Conflict : total.Cut || total.Value <= 0 && s.Amounts.Any(a => a.Money && a.Units > 0) ? PaperName.Incomplete : PaperName.None;
    }

    static readonly Dictionary<string, string> Codes = Coins();

    static Dictionary<string, string> Coins()
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var l in "JOD jod jd jds|IQD iqd دع|KWD kwd kd دك|BHD bhd bd دب|OMR omr رع|SAR sar sr رس|AED aed dhs dh|QAR qar qr رق|EGP egp le جم|USD usd|EUR eur euro|TRY tl|SYP syp|LBP lbp لل|TND tnd|LYD lyd دل|MAD mad|DZD dzd دج|ILS ils nis شيكل".Split('|'))
        {
            var w = l.Split(' ');
            foreach (var x in w.Skip(1)) d[PageText.Canon(x)] = w[0];
        }
        return d;
    }

    /// <summary>The currency the paper names, null when it names none or two.</summary>
    public static string? Currency(Sheet s)
    {
        string? one = null;
        foreach (var t in s.Rows.SelectMany(r => r.Tokens))
        {
            if (!s.Exact && one == null && t.Text.Length == 3 && s.Rows[t.Row].Tokens.Any(x => x.Canon is "العمله" or "عمله" or "currency") && Lexicon.CurrencyLike(t.Text) is { } like) { one = like; continue; }
            if (t.Kind != TokenKind.Word || !Codes.TryGetValue(t.Canon, out var c) || Lexicon.IsWordToo(t.Canon) && t.Canon != "sr") continue;
            if (one != null && one != c) return null;
            one = c;
        }
        return one;
    }
}
