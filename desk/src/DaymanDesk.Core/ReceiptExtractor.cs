using System.Globalization;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

public sealed class ExtractResult
{
    public string? InvoiceNo { get; init; }
    public decimal? Total { get; init; }
    public double InvoiceConfidence { get; init; }
    public double TotalConfidence { get; init; }
    /// <summary>The weaker of the two: a receipt is only as usable as its worst field.</summary>
    public double Confidence => Math.Min(InvoiceConfidence, TotalConfidence);
    public string? InvoiceLine { get; init; }
    public string? TotalLine { get; init; }
    /// <summary>
    /// WO-129: the invoice number was read confidently but is far from this device's recent ones, the only reason its
    /// confidence is below MinConfidence. DeskAgent still remembers it, so a real jump (a new year, a new POS) costs one receipt.
    /// </summary>
    public bool InvoiceFar { get; init; }
}

/// <summary>
/// One field the owner confirmed on the first receipt: the line's label (the line without its numbers) and where
/// the line sits. Applied first on later receipts; the heuristics only run when it does not match.
/// </summary>
public sealed class LearnedField
{
    /// <summary>ReceiptExtractor.LabelKey of the label line ("" when the field was learned by its shape).</summary>
    public string Label { get; set; } = "";
    /// <summary>
    /// WO-91: ReceiptExtractor.ShapeKey of the label line, set only when it had no letters (a driver or code page
    /// that turns every Arabic letter into '.'). Null in configs learned before 1.2.2 and for letter labels.
    /// </summary>
    public string? Shape { get; set; }
    /// <summary>
    /// WO-91, shape fields only: the shape of the line next to the field at confirmation (invoice: the line above its
    /// label; total: the line after its value; "" when there is none). A look-alike line elsewhere (a Z report, a
    /// refund) has other neighbours.
    /// </summary>
    public string? Neighbor { get; set; }
    /// <summary>The value is on the line after the label line (the label line holds no number).</summary>
    public bool ValueOnNextLine { get; set; }
    /// <summary>Invoice: line index from the top. Total: line index from the bottom.</summary>
    public int Position { get; set; }
    /// <summary>Invoice only: which number-like token of the value line (0 = first).</summary>
    public int TokenIndex { get; set; }
    /// <summary>
    /// Invoice only (Al-Hunaini hotfix): the value is an unlabeled number alone on the line just above the label line
    /// (a fixed line under it, such as the item table's header), or on the label line itself when the OCR joined them.
    /// </summary>
    public bool ValueAbove { get; set; }
    /// <summary>
    /// ValueAbove only: the digits of the confirmed number. A later number with fewer is another bare number (a daily
    /// queue number printed nearby), never this invoice number, which only grows.
    /// </summary>
    public int MinDigits { get; set; }
}

/// <summary>
/// Finds the invoice number and the total on decoded receipt lines. Each line is tried as printed and
/// reversed, because many POS programs send Arabic in visual (left-to-right) order to the printer.
/// </summary>
public static class ReceiptExtractor
{
    /// <param name="LineStart">WO-129: the label counts only at the start of the line (a bare «#»).</param>
    sealed record Label(string Text, double Weight, bool AllowAl, bool LineStart = false);

    // Labels are written normalized (see TextNormalizer): ة -> ه, أ/إ -> ا, ى -> ي, no tatweel. A space in a label
    // matches any run of spaces and dots, or none («Inv.No», «GrandTotal», «المجموع  الكلي»; WO-129).
    static readonly Label[] InvoiceLabels =
    {
        new("رقم الفاتوره", 0.95, false), new("فاتوره رقم", 0.95, true), new("رقم فاتوره", 0.95, false),
        new("invoice no", 0.95, false), new("invoice number", 0.95, false), new("invoice #", 0.95, false),
        new("inv no", 0.9, false), new("inv #", 0.9, false), new("bill no", 0.9, false), new("bill #", 0.9, false),
        new("bill number", 0.9, false), new("receipt no", 0.85, false), new("receipt #", 0.85, false),
        new("فاتوره", 0.8, true), new("invoice", 0.8, false), new("inv", 0.8, false),
        // WO-134: «رقم البون» (Egyptian/Levantine POS), «Transaction #», «Ticket» (Odoo), only where no invoice label is
        // printed: a receipt's «فاتورة: 26515» outranks its «Transaction # 99887766» or «Trans Ref 77123».
        new("رقم البون", 0.95, false), new("بون رقم", 0.9, false), new("البون", 0.8, false),
        new("transaction #", 0.9, false), new("transaction no", 0.9, false), new("trans #", 0.85, false), new("trans no", 0.85, false),
        new("ticket no", 0.9, false), new("ticket #", 0.9, false), new("ticket", 0.85, false), new("transaction", 0.8, false),
        // WO-129: an order number only where no invoice label is found (every invoice label is tried first).
        new("رقم الطلب", 0.8, false), new("رقم طلب", 0.8, false), new("طلب رقم", 0.8, true), new("طلب #", 0.8, true),
        new("order no", 0.8, false), new("order number", 0.8, false), new("order #", 0.8, false),
        // WO-134: a bare «الرقم» only as the whole label of its line («الرقم: 26515»), never «الرقم الضريبي».
        new("الرقم", 0.8, false, LineStart: true),
        new("#", 0.7, false, LineStart: true), // below MinConfidence: «#2 Burger» is an item
        // Still no bare «رقم», «bill» or «order»: they also label table, cashier and queue numbers.
    };

    // WO-129: ordered by weight; the first label found on a line is its label. The weight ranks the label: the final
    // payable amount (grand, net, due) above a plain total.
    static readonly Label[] TotalLabels =
    {
        new("grand total", 1.0, false),
        // WO-134: the final total after a delivery fee or service, ranked above the plain «الإجمالي» printed before it.
        new("اجمالي العام", 1.0, true), new("اجمالي النهائي", 1.0, true), new("مجموع النهائي", 1.0, true),
        new("total due", 0.95, false), new("amount due", 0.95, false),
        new("balance due", 0.95, false), new("net total", 0.95, false),
        new("مطلوب", 0.95, true), new("مستحق", 0.95, true), new("صافي", 0.95, true),
        new("مجموع الكلي", 0.9, true), new("اجمالي", 0.9, true), new("مجموع", 0.85, true),
        new("total", 0.8, false), new("net", 0.8, false),
        // No bare «balance»: after «Cash 20.000» it is often the change.
    };

    static readonly string[] InvoiceExclude =
    {
        "هاتف", "تلفون", "تليفون", "موبايل", "جوال", "phone", "tel", "mobile", "ضريب", "tax", "vat", "سجل",
        "cashier", "كاشير", "table", "طاوله", "terminal", "pos", "شارع", "مفوض",
        "user", "مستخدم", "shift", "ورديه", "موظف",
    };

    static readonly string[] SubtotalWords = { "subtotal", "sub total", "sub-total", "s.total", "s. total", "s/total", "فرعي", "قبل", "before" };
    static readonly string[] DiscountWords = { "خصم", "discount", "حسم" };

    static readonly string[] TotalExclude = SubtotalWords.Concat(DiscountWords).Concat(new[]
    {
        "عدد", "qty", "quantity", "كميه", "كميات", "items", "اصناف", "الباقي", "باقي", "متبقي", "change",
        "المدفوع", "مدفوع", "paid", "cash", "نقدا", "نقدي", "مستلم", "received", "tendered", "visa", "فيزا", "card", "بطاقه",
        "saving", "saved", "توفير", "وفرت", "points", "نقاط", "balance",
    }).ToArray();

    /// <summary>WO-129: phrases that hold an excluded word but name the payable amount («balance due»).</summary>
    static readonly string[] KeepPhrases = { "balance due" };

    /// <summary>WO-129: «after discount / after tax» name the final amount: these phrases never exclude a total line.</summary>
    static readonly string[] AfterWords = { "بعد الخصم", "بعد الحسم", "after discount", "after disc", "بعد الضريبه", "after tax", "after vat" };

    static readonly string[] TaxWords = { "ضريب", "tax", "vat" };
    static readonly string[] InclusiveWords = { "شامل", "incl", "with tax", "مع الضريب", "بعد الضريب", "after tax", "after vat" };
    static readonly string[] CurrencyWords = { "jod", "jd", "د.ا", "دينار", "دا" };
    static readonly string[] FilsWords = { "فلس", "fils" };

    static readonly Regex NumberRx = new(@"\d[\d.,]*\d|\d", RegexOptions.Compiled);
    static readonly Regex TokenRx = new(@"[A-Za-z0-9][A-Za-z0-9\-/_]*", RegexOptions.Compiled);
    static readonly Regex DateRx = new(@"^\d{1,4}[-/.]\d{1,2}[-/.]\d{1,4}$", RegexOptions.Compiled);
    static readonly Regex TimeRx = new(@"^\d{1,2}:\d{2}", RegexOptions.Compiled);
    static readonly Regex MobileRx = new(@"^(?:\+?962|00962|0)?7[789]\d{7}$", RegexOptions.Compiled);

    /// <summary>Confidence of a field found through the owner's confirmed label.</summary>
    public const double LearnedConfidence = 0.95;

    /// <summary>
    /// The heuristics' ceiling when the owner's confirmed label is missing on a receipt: below MinConfidence,
    /// so a line the owner corrected is never registered again by a heuristic guess.
    /// </summary>
    public const double UnmatchedLearnedCap = DeskAgent.MinConfidence - 0.05;

    /// <param name="fuzzy">WO-134, OCR: labels one letter off count (off: the labels exactly as before WO-134).</param>
    /// <param name="ocr">
    /// The lines come from OCR of an image receipt (WO-89): a total must have decimals (JOD prints 3; an OCR that
    /// dropped the point would read 6.670 as 6670), and an amount right after another digit group («1 250.000»:
    /// 1250 or 250?) is refused rather than guessed.
    /// </param>
    /// <param name="recentInvoices">
    /// WO-129: the invoice numbers this device read last (DeskConfig.RecentInvoices). A numeric invoice number more than
    /// InvoiceDrift away from every numeric one of them is refused (below MinConfidence; ExtractResult.InvoiceFar).
    /// </param>
    public static ExtractResult Extract(IReadOnlyList<string> rawLines, LearnedField? learnedInvoice = null, LearnedField? learnedTotal = null, bool ocr = false,
        IReadOnlyCollection<string>? recentInvoices = null, bool fuzzy = true)
    {
        var lines = rawLines.Select(l => new Line(l)).ToList();
        var inv = learnedInvoice != null ? ApplyInvoice(lines, learnedInvoice, ocr) : (null, 0, null);
        // WO-139, OCR: the learned label up to 2 letters off on its letter skeleton, at its place, with a plain number;
        // it stands only when the total below adds up (checked after the total).
        bool invLoose = false;
        if (inv.value == null && ocr && learnedInvoice != null && LooseInvoice(lines, learnedInvoice) is { } li) { inv = li; invLoose = true; }
        if (inv.value == null)
        {
            inv = FindInvoice(lines);
            // WO-134, OCR: a label one letter off («رقم الغاتورة») only when no label was found as printed.
            if (inv.value == null && ocr && fuzzy) inv = FindInvoice(lines, fuzzy: true);
            if (learnedInvoice != null) inv.conf = Math.Min(inv.conf, UnmatchedLearnedCap);
        }
        var tot = learnedTotal != null ? ApplyTotal(lines, learnedTotal, ocr) : (null, 0, null, -1);
        bool totUnmatched = false;
        // WO-139, OCR: the learned total label up to 2 letters off, at its place; it stands only when the items add up to it.
        if (tot.value == null && ocr && learnedTotal != null && LooseTotal(lines, learnedTotal) is { } lt)
        {
            if (CheckSum(lines, lt.idx, lt.value!.Value) > 0) tot = lt;
        }
        if (tot.value == null)
        {
            tot = FindTotal(lines, ocr, fuzzy);
            totUnmatched = learnedTotal != null;
        }
        // WO-133: a negative total (a refund) is never read as a positive one, and a receipt printed with its digits
        // reversed (the whole line reversed by the POS) gives no total rather than a wrong one.
        if (tot.value != null && (NegativeTotal(lines, tot.idx, tot.value.Value) || (!ocr && DigitsReversed(lines))))
            tot = (null, 0, null, -1);
        // WO-129: the item lines confirm or contradict the total; they never choose it.
        if (tot.value != null && tot.idx >= 0)
        {
            int sum = CheckSum(lines, tot.idx, tot.value.Value);
            if (sum > 0) tot.conf = Math.Min(1.0, tot.conf + SumBonus);
            else if (sum < 0) tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
            // WO-133, OCR only: a subtotal and its charges that do not add up to the total (a misread digit) refuse it.
            // A payment that equals the total (card, cash minus change) confirms it: then a component line was misread.
            // Refused only when another amount of the page is one digit off the total («1,725.08» beside «1,725.68»).
            if (ocr && Reconcile(lines, tot.idx, tot.value.Value) < 0 && !PaidAmount(lines, tot.value.Value) && OneDigitOff(lines, tot.idx, tot.value.Value))
                tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
        }
        // After the bonus: a heuristic total where the owner's confirmed line is missing stays below MinConfidence.
        if (totUnmatched) tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
        // WO-139: a loose invoice label stands only beside a total whose items add up (the arithmetic check agrees).
        if (invLoose && !(tot.value != null && tot.idx >= 0 && tot.conf >= DeskAgent.MinConfidence && CheckSum(lines, tot.idx, tot.value.Value) > 0))
        {
            inv = FindInvoice(lines);
            if (inv.value == null && fuzzy) inv = FindInvoice(lines, fuzzy: true);
            inv.conf = Math.Min(inv.conf, UnmatchedLearnedCap);
        }
        // WO-91: shapes only count together. Both fields learned by shape and both matched, or neither counts.
        bool anyShape = !string.IsNullOrEmpty(learnedInvoice?.Shape) || !string.IsNullOrEmpty(learnedTotal?.Shape);
        bool bothShape = !string.IsNullOrEmpty(learnedInvoice?.Shape) && !string.IsNullOrEmpty(learnedTotal?.Shape);
        if (anyShape && !(bothShape && inv.conf >= LearnedConfidence && tot.conf >= LearnedConfidence))
        {
            inv.conf = Math.Min(inv.conf, UnmatchedLearnedCap);
            tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
        }
        // WO-129: the learned field still chooses the value; a number far from this device's recent ones is not trusted.
        bool far = inv.value != null && FarFromRecent(inv.value, recentInvoices, ocr);
        bool farOnly = far && inv.conf >= DeskAgent.MinConfidence;
        if (far) inv.conf = Math.Min(inv.conf, UnmatchedLearnedCap);
        return new ExtractResult
        {
            InvoiceNo = inv.value,
            InvoiceFar = farOnly,
            InvoiceConfidence = inv.conf,
            InvoiceLine = inv.line,
            Total = tot.value,
            TotalConfidence = tot.conf,
            TotalLine = tot.line,
        };
    }

    /// <summary>
    /// A line reduced to its label: normalized, without digits, number punctuation or extra spaces. Two
    /// receipts of the same POS give the same key for the same label whatever the numbers on it. A printed
    /// time and its AM/PM (ص/م) are dropped too, so a label learned in the morning still matches at night.
    /// </summary>
    public static string LabelKey(string raw)
    {
        // Times and their AM/PM first, then whole Latin value tokens ("INV-2291", "A12"), so a letter
        // prefix of a number is not label.
        var n = AmPmRx.Replace(ClockRx.Replace(TextNormalizer.Normalize(raw), " "), " ");
        n = ValueTokenRx.Replace(n, " ");
        var sb = new System.Text.StringBuilder(n.Length);
        foreach (char c in n)
        {
            if (char.IsDigit(c) || LabelPunctuation.IndexOf(c) >= 0) sb.Append(' ');
            else sb.Append(c);
        }
        return string.Join(" ", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    const string LabelPunctuation = ".,:;#/\\-_*=|()[]%+٬";

    static readonly Regex ClockRx = new(@"\d{1,2}:\d{2}(?::\d{2})?", RegexOptions.Compiled);
    static readonly Regex AmPmRx = new(@"(?<![\p{L}])(?:a\.?m\.?|p\.?m\.?|ص|م)(?![\p{L}])", RegexOptions.Compiled);

    /// <summary>
    /// WO-91: a line without letters reduced to its shape: normalized, every number (and time) replaced by one '9',
    /// whitespace collapsed; punctuation, dots and garbled characters kept. «... ........: 1001» gives
    /// «... ........: 9» whatever the invoice number, so the same label of the same POS gives the same shape.
    /// </summary>
    public static string ShapeKey(string raw)
    {
        var n = NumberRx.Replace(ClockRx.Replace(TextNormalizer.Normalize(raw), "9"), "9");
        return string.Join(" ", n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A shape worth matching: at least two characters besides the numbers (never a bare number line).</summary>
    static bool UsableShape(string shape) => shape.Count(c => c != ' ' && c != '9') >= 2;

    static readonly Regex ValueTokenRx = new(@"[a-z0-9\-/_.,#]*[0-9][a-z0-9\-/_.,#]*", RegexOptions.Compiled);

    /// <summary>A usable label: at least two letters, and more than a currency name («2.000 JOD» has no label).</summary>
    static bool HasLetters(string key) =>
        key.Count(char.IsLetter) >= 2 && !key.Split(' ').All(w => CurrencyWords.Contains(w) || w == "د" || w == "ا");

    /// <summary>The invoice-number candidates on a line, in line order.</summary>
    public static IReadOnlyList<string> InvoiceTokens(string raw)
    {
        var l = new Line(raw);
        return TokensWithDecimals(l.Cased, 0, l.Cased.Length);
    }

    /// <summary>The amount a line would give as the total (the largest amount on it), or null.</summary>
    public static decimal? AmountOf(string raw, bool ocr = false) => PickAmount(new Line(raw).Fwd, ocr).amount;

    /// <summary>
    /// Learns the invoice field from the line the owner chose. A line without letters (only the number) takes
    /// its label from the line above. Returns null when the chosen line holds no invoice-like token.
    /// </summary>
    /// <param name="forceShape">WO-91: learn the shape even when the line has letters (the other field is a shape).</param>
    public static (LearnedField field, string value)? LearnInvoice(IReadOnlyList<string> lines, int index, string? preferredValue = null, bool forceShape = false)
    {
        if (index < 0 || index >= lines.Count) return null;
        var tokens = InvoiceTokens(lines[index]);
        if (tokens.Count == 0) return null;
        int ti = 0;
        if (preferredValue != null) { int k = tokens.ToList().IndexOf(preferredValue); if (k >= 0) ti = k; }
        var (label, shape, next, labelIndex) = LabelFor(lines, index, forceShape);
        bool above = false;
        if (!forceShape && BelowAnchor(lines, index, label != null && next) is { } below)
            (label, shape, next, labelIndex, above) = (below, null, false, index + 1, true);
        // A number under another field's label (cashier, phone, tax) is never learned by that label: it names a person
        // or a shift, not the invoice («الكاشير: مسائي» above a queue number).
        else if (label != null && next && Excluded(new Line(lines[index - 1]))) return null;
        if (label == null && shape == null) return null;
        return (new LearnedField
        {
            Label = label ?? "", Shape = shape, ValueOnNextLine = next, Position = labelIndex, TokenIndex = ti, ValueAbove = above,
            MinDigits = above ? tokens[ti].Count(char.IsDigit) : 0,
            Neighbor = shape != null ? InvoiceNeighbor(lines.Select(ShapeKey).ToList(), labelIndex) : null,
        }, tokens[ti]);
    }

    /// <summary>
    /// Al-Hunaini hotfix: the label key of the line under a chosen bare-number line, when that line is a fixed anchor (letters,
    /// no number, not another field's label, not an invoice label) and the line above names no invoice. Else null.
    /// </summary>
    static string? BelowAnchor(IReadOnlyList<string> lines, int index, bool labelAbove)
    {
        if (index + 1 >= lines.Count || !BareNumber(lines[index])) return null;
        // An invoice label above the number stays its label (the usual «رقم الفاتورة» over its value).
        if (labelAbove && !Excluded(new Line(lines[index - 1])) && IsInvoiceLabel(new Line(lines[index - 1]))) return null;
        var below = new Line(lines[index + 1]);
        if (!HasLetters(below.Key) || InvoiceTokens(below.Raw).Count > 0 || Excluded(below) || IsInvoiceLabel(below)) return null;
        return below.Key;
    }

    /// <summary>Al-Hunaini hotfix 2: the distinct words of a line key with 3 letters or more («السلعه», «المجموع»).</summary>
    static List<string> AnchorWords(string key) =>
        key.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(w => w.Count(char.IsLetter) >= 3).Distinct().ToList();

    static bool BareNumber(string raw) => !LabelKey(raw).Any(char.IsLetter) && InvoiceTokens(raw).Count == 1;

    static bool Excluded(Line l) => ContainsAny(l.Fwd, InvoiceExclude) || ContainsAny(l.Rev, InvoiceExclude);

    static bool IsInvoiceLabel(Line l) => InvoiceLabels.Any(lb => Find(l.Fwd, lb).idx >= 0 || FindRev(l, lb).idx >= 0);

    /// <summary>Learns the total field from the line the owner chose; null when it holds no amount.</summary>
    public static (LearnedField field, decimal value)? LearnTotal(IReadOnlyList<string> lines, int index, bool forceShape = false)
    {
        if (index < 0 || index >= lines.Count) return null;
        var amount = AmountOf(lines[index]);
        if (amount == null) return null;
        var (label, shape, next, labelIndex) = LabelFor(lines, index, forceShape);
        if (label == null && shape == null) return null;
        return (new LearnedField
        {
            Label = label ?? "", Shape = shape, ValueOnNextLine = next, Position = lines.Count - 1 - labelIndex,
            Neighbor = shape != null ? TotalNeighbor(lines.Select(ShapeKey).ToList(), labelIndex, next) : null,
        }, amount.Value);
    }

    /// <summary>The shape of the line above the invoice label, or "".</summary>
    static string InvoiceNeighbor(IReadOnlyList<string> shapes, int labelIndex) => labelIndex > 0 ? shapes[labelIndex - 1] : "";

    /// <summary>The shape of the line after the total's value, or "".</summary>
    static string TotalNeighbor(IReadOnlyList<string> shapes, int labelIndex, bool valueOnNext)
    {
        int n = labelIndex + (valueOnNext ? 2 : 1);
        return n < shapes.Count ? shapes[n] : "";
    }

    /// <summary>WO-91: a shape field may move this many lines (an extra item line, a longer header) and no more.</summary>
    public const int ShapeDrift = 2;

    /// <summary>
    /// The reason «تأكيد الحقول» refuses a line for the invoice number, or null when it can be learned. The window and
    /// DeskAgent.ConfirmFields both use it (WO-91: the window never shows a value that saving then refuses).
    /// </summary>
    public static string? InvoiceLineProblem(IReadOnlyList<string> lines, int index)
    {
        if (index < 0 || index >= lines.Count) return "اضغط أولاً على سطر رقم الفاتورة في الفاتورة.";
        if (InvoiceTokens(lines[index]).Count == 0) return "السطر المختار لرقم الفاتورة لا يحوي رقماً. اختر السطر الذي يظهر فيه رقم الفاتورة.";
        if (LabelledCopyElsewhere(lines, index)) return "رقم الفاتورة نفسه مطبوع مع عنوانه في سطر آخر من الفاتورة. اختر ذلك السطر الذي فيه العنوان والرقم معاً.";
        if (LearnInvoice(lines, index) == null) return "لا يستطيع البرنامج تمييز سطر رقم الفاتورة هذا في الفواتير التالية: لا عنوان له فيه ولا فوقه، ولا سطر ثابت تحته. اختر السطر الذي يظهر فيه رقم الفاتورة مع عنوانه، أو الرقم الذي فوق عناوين جدول الأصناف.";
        return null;
    }

    public const string TotalUnclear = "لم يقرأ البرنامج المجموع بوضوح في هذه الفاتورة، وقد تكون الفاصلة العشرية ضائعة. اضغط «لاحقاً» واطبع فاتورة أخرى بمبلغ مختلف.";

    /// <summary>The reason «تأكيد الحقول» refuses a line for the total, or null when it can be learned.</summary>
    public static string? TotalLineProblem(IReadOnlyList<string> lines, int index)
    {
        if (index < 0 || index >= lines.Count) return "اضغط أولاً على سطر المجموع في الفاتورة.";
        if (AmountOf(lines[index]) == null && lines[index].Any(char.IsDigit)) return TotalUnclear;
        if (AmountOf(lines[index]) == null) return "السطر المختار للمجموع لا يحوي مبلغاً. اختر السطر الذي يظهر فيه المجموع النهائي.";
        if (NotPayable(lines, index)) return "هذا السطر ليس المجموع النهائي: هو الباقي أو المدفوع أو النقد أو المجموع الفرعي أو الضريبة. اختر سطر المجموع الذي يدفعه الزبون.";
        if (LearnTotal(lines, index) == null) return "لا يستطيع البرنامج تمييز سطر المجموع هذا في الفواتير التالية: لا عنوان فيه ولا في السطر الذي فوقه. اختر السطر الذي يظهر فيه المجموع مع عنوانه.";
        return null;
    }

    /// <summary>
    /// WO-138: the chosen line is a bare number (no letters) and the same number is printed on another line with an
    /// invoice label (an OCR read that split the label from its value once): that labelled line is the one to learn.
    /// </summary>
    static bool LabelledCopyElsewhere(IReadOnlyList<string> lines, int index)
    {
        if (LabelKey(lines[index]).Any(char.IsLetter)) return false;
        var mine = InvoiceTokens(lines[index]).Select(CleanInvoice).Where(t => t.Any(char.IsDigit)).ToList();
        for (int j = 0; j < lines.Count; j++)
        {
            if (j == index) continue;
            var l = new Line(lines[j]);
            if (!Excluded(l) && IsInvoiceLabel(l) && InvoiceTokens(lines[j]).Any(t => mine.Contains(CleanInvoice(t)))) return true;
        }
        return false;
    }

    // WO-138: never the payable total («الباقي», «المدفوع», «نقداً», tendered, a subtotal, a discount, a tax line).
    static readonly string[] NotPayableWords = SubtotalWords.Concat(DiscountWords).Concat(new[]
    {
        "الباقي", "باقي", "متبقي", "change", "المدفوع", "مدفوع", "paid", "cash", "نقدا", "نقدي", "مستلم", "received", "tendered",
    }).ToArray();

    /// <summary>Arabic words of NotPayableWords (4 letters or more) also found on their letter skeleton (OCR: «الياقي»).</summary>
    static readonly string[] NotPayableSkeletons = NotPayableWords.Where(w => w.Length >= 4 && w.All(c => c >= '\u0621' && c <= '\u064A')).Select(Skeleton).ToArray();

    /// <summary>
    /// WO-138: the chosen total line (or the label line above it, when the amount is on the next line) names a change,
    /// payment, subtotal, discount or tax amount, not the payable total. «بعد الخصم», «شامل الضريبة» stay payable.
    /// </summary>
    static bool NotPayable(IReadOnlyList<string> lines, int index)
    {
        var (_, _, next, labelIndex) = LabelFor(lines, index);
        foreach (int i in next ? new[] { index, labelIndex } : new[] { index })
        {
            var l = new Line(lines[i]);
            string both = l.Fwd + " | " + l.Rev, excl = ForExclude(both);
            if (ContainsAny(excl, NotPayableWords) || (ContainsAny(excl, TaxWords) && !ContainsAny(both, InclusiveWords))) return true;
            if (l.Key.Split(' ').Any(w => w.Length >= 4 && NotPayableSkeletons.Any(k => Skeleton(w).Contains(k)))) return true;
        }
        return false;
    }

    /// <summary>
    /// WO-138, OCR confirmations: a learned label as printed, not as the OCR misread it on that one receipt. Each Arabic
    /// word that is one of the known labels' words on its letter skeleton («الفاثوره» for «الفاتوره») takes that word;
    /// a total label also loses its currency and short OCR noise («الاجمالي د ا» -> «الاجمالي»). Unchanged when
    /// nothing is left of it.
    /// </summary>
    public static string CanonicalLabel(string key, bool total)
    {
        var vocab = (total ? TotalLabels : InvoiceLabels).SelectMany(l => l.Text.Split(' '))
            .Where(w => w.Length >= 3 && w.All(c => c >= '\u0621' && c <= '\u064A')).SelectMany(w => new[] { w, "ال" + w }).Distinct().ToList();
        var words = key.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => vocab.Contains(w) ? w : vocab.FirstOrDefault(v => v.Length == w.Length && Skeleton(v) == Skeleton(w)) ?? w);
        var canon = string.Join(" ", words);
        if (!total) return canon;
        var core = CoreKey(canon);
        return core.Count(char.IsLetter) >= 4 ? core : canon;
    }

    /// <summary>
    /// The label of the chosen line: its letter label, else the letter label of the line above (value on the next
    /// line). WO-91: without letters on either, the chosen line's shape, else the shape of the line above.
    /// </summary>
    static (string? label, string? shape, bool next, int labelIndex) LabelFor(IReadOnlyList<string> lines, int index, bool forceShape = false)
    {
        var key = LabelKey(lines[index]);
        if (!forceShape && HasLetters(key)) return (key, null, false, index);
        if (!forceShape && index > 0)
        {
            var above = LabelKey(lines[index - 1]);
            if (HasLetters(above)) return (above, null, true, index - 1);
        }
        var shape = ShapeKey(lines[index]);
        if (UsableShape(shape)) return (null, shape, false, index);
        if (index > 0)
        {
            var aboveShape = ShapeKey(lines[index - 1]);
            if (UsableShape(aboveShape)) return (null, aboveShape, true, index - 1);
        }
        return (null, null, false, index);
    }

    /// <summary>
    /// WO-91: the lines with the learned shape, closest to the learned position first, and whether the closest one
    /// counts as a learned match: the only line of the receipt with that shape, within ShapeDrift lines of the learned
    /// position (invoice from the top, total from the bottom), with the same neighbouring line as at confirmation.
    /// Otherwise the closest only tells what the receipt probably says (logged and shown), below MinConfidence: no QR.
    /// </summary>
    static (List<int> hits, bool counts) ShapeMatches(List<Line> lines, LearnedField f, bool fromBottom)
    {
        var hits = new List<int>();
        for (int i = 0; i < lines.Count; i++) if (lines[i].Shape == f.Shape) hits.Add(i);
        int Pos(int i) => fromBottom ? lines.Count - 1 - i : i;
        var ordered = hits.OrderBy(i => Math.Abs(Pos(i) - f.Position)).ToList();
        if (hits.Count != 1 || f.Neighbor == null) return (ordered, false);
        int hit = hits[0];
        var shapes = lines.Select(l => l.Shape).ToList();
        string neighbor = fromBottom ? TotalNeighbor(shapes, hit, f.ValueOnNextLine) : InvoiceNeighbor(shapes, hit);
        return (ordered, Math.Abs(Pos(hit) - f.Position) <= ShapeDrift && neighbor == f.Neighbor);
    }

    /// <summary>
    /// The lines whose label is the learned one, closest to the learned position first. WO-105, OCR only: without an
    /// exact match, a label one OCR letter off («الفاثوره», «المجموعح الفرعي»; 1 edit per 7 letters) matches too.
    /// </summary>
    static IEnumerable<int> Matches(List<Line> lines, LearnedField f, bool fromBottom, bool ocr = false)
    {
        var hits = new List<int>();
        // LabelKey again: a label saved before a LabelKey change (e.g. with "pm" in it) still matches.
        var label = LabelKey(f.Label);
        for (int i = 0; i < lines.Count; i++) if (lines[i].Key == label) hits.Add(i);
        if (hits.Count == 0 && ocr && label.Length >= 6)
        {
            int max = Math.Max(1, label.Length / 7);
            for (int i = 0; i < lines.Count; i++) if (Edits(lines[i].Key, label, max) <= max) hits.Add(i);
        }
        // Al-Hunaini hotfix 2, OCR only: the anchor of an unlabeled invoice number is a line of several words (the item
        // table's header), and the OCR misreads a different word of it on each receipt («السعر» read «pall»). It matches
        // when most of its words are on the line, each as printed, on its letter skeleton, or one letter off. The value
        // rules in ApplyInvoice (a lone number above it or on it, MinDigits, the drift check, two reads) are unchanged.
        if (hits.Count == 0 && ocr && f.ValueAbove)
        {
            var want = AnchorWords(label);
            if (want.Count >= 3)
                for (int i = 0; i < lines.Count; i++)
                {
                    var have = AnchorWords(lines[i].Key);
                    int found = want.Count(w => have.Any(h => h == w || Skeleton(h) == Skeleton(w) || (w.Length >= 5 && Edits(h, w, 1) <= 1)));
                    if (found >= 3 && found * 2 > want.Count) hits.Add(i); // all of 3, 3 of 4, a majority above
                }
        }
        // WO-134, OCR only: the label's words without the currency and the short OCR noise around the amount
        // («الإجمالي: 13.750 i.>» learned, «الإجمالي: 12.750 La» read: both «الاجمالي»). A total never matches a line
        // with a subtotal, tax, quantity or payment word the learned label lacks («Sub Total», «Total VAT»). Only trailing
        // noise is dropped: a short word in front is part of the label («S.Total» is not «Total»).
        if (hits.Count == 0 && ocr)
        {
            var core = CoreKey(label);
            bool Excluded(string key) => fromBottom && TotalExclude.Concat(TaxWords).Any(w => key.Contains(w) && !label.Contains(w));
            if (core.Count(char.IsLetter) >= 4)
                for (int i = 0; i < lines.Count; i++)
                    if (CoreKey(lines[i].Key) == core && (lines[i].Key + " ").StartsWith(core + " ", StringComparison.Ordinal) && !Excluded(lines[i].Key)) hits.Add(i);
        }
        return hits.OrderBy(i => Math.Abs((fromBottom ? lines.Count - 1 - i : i) - f.Position));
    }


    /// <summary>WO-134: an Arabic letter's skeleton (its shape without dots), where OCR confuses ف/ق/غ, ب/ت/ن/ي, ج/ح/خ.</summary>
    static char Skeleton(char c) => c switch
    {
        'ت' or 'ث' or 'ن' or 'ي' or 'ئ' => 'ب', 'ج' or 'خ' => 'ح', 'ذ' => 'د', 'ز' => 'ر', 'ش' => 'س', 'ض' => 'ص',
        'ظ' => 'ط', 'غ' => 'ع', 'ق' => 'ف', 'ة' => 'ه', _ => c,
    };

    static string Skeleton(string s) => new string(s.Where(c => c != ' ').Select(Skeleton).ToArray());

    /// <summary>
    /// WO-134, OCR only: an Arabic label of at least 6 letters found one letter off (on the letter skeleton): «رقم الغاتورة»,
    /// «الاحمالى». Its words in a row of the line, the article ال optional where the label allows it. Never Latin
    /// labels, never amounts.
    /// </summary>
    static (int idx, int len) FuzzyFind(string s, Label label)
    {
        string text = label.Text;
        // «بون» labels never: «رقم الزبون» is one letter off «رقم البون».
        if (text.Any(c => c < '\u0621' || c > '\u064A' ? c != ' ' : false) || text.Count(c => c != ' ') < 6 || text.Contains("بون")) return (-1, 0);
        string target = Skeleton(text);
        int k = text.Split(' ').Length;
        var ws = WordRx.Matches(s).Cast<Match>().ToList();
        for (int i = 0; i + k <= ws.Count; i++)
        {
            string cand = string.Concat(ws.Skip(i).Take(k).Select(m => m.Value));
            if (cand.Any(c => c < '\u0621' || c > '\u064A')) continue;
            // The article is never the misread letter: «المالي» is not «اجمالي».
            bool al = label.AllowAl && cand.StartsWith("ال", StringComparison.Ordinal) && !text.StartsWith("ال", StringComparison.Ordinal);
            bool hit = Edits(Skeleton(al ? cand.Substring(2) : cand), target, 1) <= 1;
            if (hit) return (ws[i].Index, ws[i + k - 1].Index + ws[i + k - 1].Length - ws[i].Index);
        }
        return (-1, 0);
    }

    /// <summary>
    /// WO-134: a label key without its words of 1 or 2 letters (OCR noise, «د.ا») and its currency words, read one letter
    /// off too («دءا» for «د.أ»). «Sub», «VAT», «Qty» stay: «Sub Total» is not «Total».
    /// </summary>
    static string CoreKey(string key) =>
        string.Join(" ", key.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Count(char.IsLetter) > 2 && !CurrencyWords.Any(c => Edits(w, c, 1) <= 1)));

    /// <summary>Levenshtein distance, or more than max as soon as it is certain.</summary>
    static int Edits(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>
    /// WO-104: the lines of an OCR page worth reading again on their own: the value lines of the owner's confirmed
    /// fields, and every line labelled as an invoice number or a total (not excluded), with the next line when the
    /// label line holds no number.
    /// </summary>
    public static (ISet<int> invoice, ISet<int> total) FieldLines(IReadOnlyList<string> rawLines, LearnedField? learnedInvoice, LearnedField? learnedTotal)
    {
        var lines = rawLines.Select(l => new Line(l)).ToList();
        var inv = new HashSet<int>();
        var tot = new HashSet<int>();
        void Learned(HashSet<int> set, LearnedField? f, bool fromBottom)
        {
            if (f == null) return;
            var hits = !string.IsNullOrEmpty(f.Shape) ? ShapeMatches(lines, f, fromBottom).hits
                : !string.IsNullOrEmpty(f.Label) ? Matches(lines, f, fromBottom, ocr: true) : Enumerable.Empty<int>();
            foreach (int i in hits)
            {
                // The bare number above the anchor only: a re-read of the anchor line (its words blanked) adds nothing.
                if (f.ValueAbove) { if (i > 0) set.Add(i - 1); continue; }
                if ((f.ValueOnNextLine ? i + 1 : i) < lines.Count) set.Add(f.ValueOnNextLine ? i + 1 : i);
            }
        }
        Learned(inv, learnedInvoice, false);
        Learned(tot, learnedTotal, true);
        void Labelled(HashSet<int> set, int i)
        {
            set.Add(i);
            if (!lines[i].Fwd.Any(char.IsDigit) && i + 1 < lines.Count) set.Add(i + 1);
        }
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            string both = line.Fwd + " | " + line.Rev;
            if (!ContainsAny(line.Fwd, InvoiceExclude) && !ContainsAny(line.Rev, InvoiceExclude)
                && InvoiceLabels.Any(l => Find(line.Fwd, l).idx >= 0 || FindRev(line, l).idx >= 0)) Labelled(inv, i);
            string excl = ForExclude(both);
            if (!ContainsAny(excl, TotalExclude) && (ContainsAny(both, InclusiveWords) || !ContainsAny(excl, TaxWords))
                && TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || FindRev(line, l).idx >= 0)) Labelled(tot, i);
        }
        return (inv, tot);
    }

    /// <summary>
    /// WO-105: the two OCR reads of an image receipt agree: both found an invoice number and a total, the invoice numbers
    /// equal once trimmed of edge punctuation and direction marks, the totals equal to 3 decimals.
    /// </summary>
    public static bool SameRead(ExtractResult a, ExtractResult b) =>
        a.InvoiceNo != null && a.Total != null && b.InvoiceNo != null && b.Total != null
        && string.Equals(CleanInvoice(a.InvoiceNo), CleanInvoice(b.InvoiceNo), StringComparison.Ordinal) && CleanInvoice(a.InvoiceNo).Length > 0
        && Math.Round(a.Total.Value, 3) == Math.Round(b.Total.Value, 3);

    /// <summary>The invoice number as sent: edge punctuation and direction marks trimmed.</summary>
    public static string CleanInvoice(string s) =>
        new string(s.Where(c => !TextNormalizer.IsBidiMark(c)).ToArray()).Trim().Trim('.', ',', ':', ';', '-', '_', '/', '#');

    static readonly Regex DecimalRx =new(@"\d+[.,]\d{1,3}(?![\d.,])", RegexOptions.Compiled);

    /// <summary>
    /// WO-104: a page line completed by its own line read, only where the page lost the value (a read that was fine is
    /// never replaced: the line read may pick up a stray mark). Total: a page line without a decimal amount takes the
    /// line read's decimal amounts in place of its numbers. Invoice: a page line without an invoice-like token takes the
    /// line read's longest one when it has at least 3 digits.
    /// </summary>
    /// <summary>WO-139: MergeLineRead could change this page line (it has lost its value); otherwise its line read is skipped.</summary>
    public static bool LineReadMayAdd(string page, bool total) =>
        total ? !DecimalRx.IsMatch(WithZero(page)) : !InvoiceTokens(page).Any(t => t.Any(char.IsDigit));

    public static string MergeLineRead(string page, string read, bool total)
    {
        if (total)
        {
            if (DecimalRx.IsMatch(WithZero(page))) return page;
            var amounts = DecimalRx.Matches(read).Cast<Match>().Select(m => m.Value).ToList();
            if (amounts.Count == 0) return page;
            var rest = NumberRx.Replace(page, " ");
            return string.Join(" ", (rest + " " + string.Join(" ", amounts)).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }
        if (InvoiceTokens(page).Any(t => t.Any(char.IsDigit))) return page;
        var best = InvoiceTokens(read).Where(t => t.Count(char.IsDigit) >= 3).OrderByDescending(t => t.Length).FirstOrDefault();
        return best == null ? page : page + " " + best;
    }

    static (string? value, double conf, string? line) ApplyInvoice(List<Line> lines, LearnedField f, bool ocr)
    {
        if (f.ValueAbove)
        {
            if (string.IsNullOrEmpty(f.Label)) return (null, 0, null);
            bool Long(string v) => v.Count(char.IsDigit) >= f.MinDigits;
            foreach (int i in Matches(lines, f, fromBottom: false, ocr))
            {
                var own = TokensWithDecimals(lines[i].Cased, 0, lines[i].Cased.Length);
                // The OCR joined the number to its anchor line: only a lone all-digit number of 3 digits or more, never OCR noise.
                if (own.Count == 1 && own[0].Length >= 3 && own[0].All(char.IsDigit) && Long(own[0])) return (own[0], LearnedConfidence, lines[i].Raw);
                // The anchor line holds no number and the line above holds only the number.
                if (own.Count == 0 && i > 0 && BareNumber(lines[i - 1].Raw))
                {
                    var v = TokensWithDecimals(lines[i - 1].Cased, 0, lines[i - 1].Cased.Length)[0];
                    if (Long(v)) return (v, LearnedConfidence, lines[i - 1].Raw);
                }
            }
            return (null, 0, null);
        }
        if (!string.IsNullOrEmpty(f.Shape))
        {
            var (hits, counts) = ShapeMatches(lines, f, fromBottom: false);
            foreach (int i in hits)
            {
                int vi = f.ValueOnNextLine ? i + 1 : i;
                if (vi >= lines.Count) continue;
                var tokens = TokensWithDecimals(lines[vi].Cased, 0, lines[vi].Cased.Length);
                // The same value position, never another number of the line.
                if (f.TokenIndex >= tokens.Count) continue;
                return (tokens[f.TokenIndex], counts ? LearnedConfidence : UnmatchedLearnedCap, lines[i].Raw);
            }
            return (null, 0, null);
        }
        if (string.IsNullOrEmpty(f.Label)) return (null, 0, null);
        foreach (int i in Matches(lines, f, fromBottom: false, ocr))
        {
            int vi = f.ValueOnNextLine ? i + 1 : i;
            if (vi >= lines.Count || OwnLabel(lines, f, vi)) continue;
            var tokens = TokensWithDecimals(lines[vi].Cased, 0, lines[vi].Cased.Length);
            if (tokens.Count == 0) continue;
            var v = f.TokenIndex < tokens.Count ? tokens[f.TokenIndex] : tokens[^1];
            return (v, LearnedConfidence, lines[i].Raw);
        }
        return (null, 0, null);
    }

    /// <summary>
    /// WO-139: a value learned on the line under its label (that line had no label of its own at confirmation) is never
    /// read from a line that has one: «رقم الطلب: 13» under «الفاتورة #:» is the order number, not the invoice (a split
    /// confirmation read learned the bare «INV-…» line under its label).
    /// </summary>
    static bool OwnLabel(List<Line> lines, LearnedField f, int vi) => f.ValueOnNextLine && HasLetters(lines[vi].Key);

    /// <summary>WO-139: a learned label's letter skeleton is at most 2 letters off this line's (labels of 6 letters or more).</summary>
    static bool LooseLabel(Line line, LearnedField f)
    {
        if (string.IsNullOrEmpty(f.Label) || !string.IsNullOrEmpty(f.Shape) || f.ValueAbove) return false;
        string want = Skeleton(LabelKey(f.Label)), have = Skeleton(line.Key);
        return want.Count(char.IsLetter) >= 6 && have.Length > 0 && Edits(have, want, 2) <= 2;
    }

    /// <summary>
    /// WO-139, OCR: the invoice number under the learned label read up to 2 letters off («رفم القانورة» for «رقم الفاتورة»),
    /// only on a line within ShapeDrift of the learned place, its value a plain number of 3 digits or more.
    /// </summary>
    static (string? value, double conf, string? line)? LooseInvoice(List<Line> lines, LearnedField f)
    {
        for (int i = Math.Max(0, f.Position - ShapeDrift); i <= Math.Min(lines.Count - 1, f.Position + ShapeDrift); i++)
        {
            if (!LooseLabel(lines[i], f) || Excluded(lines[i])) continue;
            int vi = f.ValueOnNextLine ? i + 1 : i;
            if (vi >= lines.Count || OwnLabel(lines, f, vi)) continue;
            var tokens = TokensWithDecimals(lines[vi].Cased, 0, lines[vi].Cased.Length);
            if (tokens.Count == 0) continue;
            var v = f.TokenIndex < tokens.Count ? tokens[f.TokenIndex] : tokens[^1];
            if (v.Length >= 3 && v.All(char.IsDigit)) return (v, LearnedConfidence, lines[i].Raw);
        }
        return null;
    }

    /// <summary>WO-139, OCR: the total under the learned label read up to 2 letters off, within ShapeDrift of its place (from the bottom).</summary>
    static (decimal? value, double conf, string? line, int idx)? LooseTotal(List<Line> lines, LearnedField f)
    {
        var label = LabelKey(f.Label);
        for (int i = 0; i < lines.Count; i++)
        {
            if (Math.Abs(lines.Count - 1 - i - f.Position) > ShapeDrift || !LooseLabel(lines[i], f)) continue;
            // Never a subtotal, tax, quantity or payment line the learned label does not name.
            if (TotalExclude.Concat(TaxWords).Any(w => lines[i].Key.Contains(w) && !label.Contains(w))) continue;
            if (NotPayableSkeletons.Any(k => Skeleton(lines[i].Key).Contains(k) && !Skeleton(label).Contains(k))) continue;
            int vi = f.ValueOnNextLine ? i + 1 : i;
            if (vi >= lines.Count || OwnLabel(lines, f, vi)) continue;
            var (amount, _) = PickAmount(lines[vi].Fwd, true);
            if (amount != null) return (amount, LearnedConfidence, lines[i].Raw, i);
        }
        return null;
    }

    /// <summary>WO-139: the item lines above the total's line add up to this total (CheckSum is 1).</summary>
    public static bool TotalAddsUp(IReadOnlyList<string> rawLines, int totalIdx, decimal total) =>
        totalIdx >= 0 && totalIdx < rawLines.Count && CheckSum(rawLines.Select(l => new Line(l)).ToList(), totalIdx, total) > 0;

    static (decimal? value, double conf, string? line, int idx) ApplyTotal(List<Line> lines, LearnedField f, bool ocr)
    {
        if (!string.IsNullOrEmpty(f.Shape))
        {
            var (hits, counts) = ShapeMatches(lines, f, fromBottom: true);
            foreach (int i in hits)
            {
                int vi = f.ValueOnNextLine ? i + 1 : i;
                if (vi >= lines.Count) continue;
                var (amount, _) = PickAmount(lines[vi].Fwd, ocr);
                if (amount != null) return (amount, counts ? LearnedConfidence : UnmatchedLearnedCap, lines[i].Raw, i);
            }
            return (null, 0, null, -1);
        }
        if (string.IsNullOrEmpty(f.Label)) return (null, 0, null, -1);
        foreach (int i in Matches(lines, f, fromBottom: true, ocr))
        {
            int vi = f.ValueOnNextLine ? i + 1 : i;
            if (vi >= lines.Count || OwnLabel(lines, f, vi)) continue;
            var (amount, _) = PickAmount(lines[vi].Fwd, ocr);
            if (amount != null) return (amount, LearnedConfidence, lines[i].Raw, i);
            if (StraySeparatorRx.IsMatch(lines[vi].Fwd)) break;
        }
        return (null, 0, null, -1);
    }

    sealed class Line
    {
        public readonly string Raw, Fwd, Rev;
        /// <summary>Fwd with the original letter case, for values (same length as Fwd).</summary>
        public readonly string Cased;
        public readonly string Key, Shape;
        public Line(string raw)
        {
            Raw = raw;
            Key = LabelKey(raw);
            Shape = ShapeKey(raw);
            Fwd = TextNormalizer.Normalize(raw);
            Cased = TextNormalizer.Normalize(raw, lower: false);
            if (Cased.Length != Fwd.Length) Cased = Fwd;
            Rev = TextNormalizer.Normalize(TextNormalizer.Reverse(raw));
        }
    }

    /// <summary>Finds a label as a word (an Arabic label may carry the article ال). Returns index and length in s.</summary>
    static (int idx, int len) Find(string s, Label label)
    {
        var rx = LabelRegexes.GetOrAdd(label, l =>
        {
            // WO-129: «ال» may stand apart («ال مجموع»); a space in the label matches spaces and dots or nothing; a short
            // Latin label glued to a value is part of the value («INV-2291» has no label «inv»).
            string pre = l.LineStart ? @"^\s*" : @"(?<![\p{L}])" + (l.AllowAl ? @"(?:ال\s?)?" : "");
            string body = string.Join(@"[\s.]*", l.Text.Split(' ').Select(Regex.Escape));
            // WO-134: a label ending in «#» may be glued to a value with letters («Order #F-397335438»).
            string post = l.Text.EndsWith("#", StringComparison.Ordinal) ? "" : l.Text.Length <= 3 && l.Text.All(c => c >= 'a' && c <= 'z') ? @"(?![\p{L}\d\-/_])" : @"(?![\p{L}])";
            return new Regex(pre + body + post, RegexOptions.Compiled);
        });
        var m = rx.Match(s);
        return m.Success ? (m.Index, m.Length) : (-1, 0);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<Label, Regex> LabelRegexes = new();

    /// <summary>
    /// WO-133: a label in the reversed line. Only Arabic labels: Latin is never printed reversed, and a reversed Latin
    /// word can spell a label («ten» is «net»: «Tea 27,00» read as a total).
    /// </summary>
    static (int idx, int len) FindRev(Line line, Label label) =>
        label.Text.Any(c => c >= 'a' && c <= 'z') ? (-1, 0) : Find(line.Rev, label);

    /// <summary>WO-129: the line without its «after discount / after tax» phrases, for the exclusion lists.</summary>
    static string ForExclude(string both)
    {
        foreach (var w in AfterWords) both = both.Replace(w, " ");
        foreach (var w in KeepPhrases) both = both.Replace(w, " ");
        return both;
    }

    /// <summary>WO-123: the line carries a total label (المجموع, total…), read either way round.</summary>
    public static bool HasTotalLabel(string raw)
    {
        var line = new Line(raw);
        return TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || FindRev(line, l).idx >= 0);
    }

    static bool ContainsAny(string s, string[] words) => words.Any(w => s.Contains(w, StringComparison.Ordinal));

    static (string? value, double conf, string? line) FindInvoice(List<Line> lines, bool fuzzy = false)
    {
        // Fuzzy invoice labels have two words at least («رقم الفاتوره»): one word one letter off is too common («قاروره»).
        (int idx, int len) Fwd(Line l, Label label) => !fuzzy ? Find(l.Fwd, label) : label.Text.Contains(' ') ? FuzzyFind(l.Fwd, label) : (-1, 0);
        (int idx, int len) Rev(Line l, Label label) => fuzzy ? (-1, 0) : FindRev(l, label);
        foreach (var label in InvoiceLabels)
        {
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                if (ContainsAny(line.Fwd, InvoiceExclude) || ContainsAny(line.Rev, InvoiceExclude)) continue;
                if (label.Text == "الرقم" && line.Key != "الرقم" && LabelKey(TextNormalizer.Reverse(line.Raw)) != "الرقم") continue;

                var (fi, fl) = Fwd(line, label);
                if (fi >= 0)
                {
                    // Logical order: the value follows the label; else anything on the line.
                    var v = FirstToken(line.Cased, fi + fl, line.Fwd.Length) ?? LastToken(line.Cased, 0, fi);
                    if (v != null) return (v, label.Weight, line.Raw);
                    // WO-129: never the number of a phone, tax or cashier line below the label. WO-134: nor of a line
                    // with its own label («فاتورة مبيعات» above «الرقم: 26515»): the value line holds only the value.
                    if (li + 1 < lines.Count && !HasLetters(lines[li + 1].Key) && !ContainsAny(lines[li + 1].Fwd, InvoiceExclude) && !ContainsAny(lines[li + 1].Rev, InvoiceExclude))
                    {
                        var next = FirstToken(lines[li + 1].Cased, 0, lines[li + 1].Cased.Length);
                        if (next != null) return (next, label.Weight * 0.8, line.Raw);
                    }
                    continue;
                }
                var (ri, rl) = Rev(line, label);
                if (ri >= 0)
                {
                    // Visual order: the reversed label sits right of its value in the printed line.
                    int start = Math.Max(0, line.Fwd.Length - ri - rl);
                    var v = LastToken(line.Cased, 0, start) ?? FirstToken(line.Cased, Math.Min(line.Fwd.Length, line.Fwd.Length - ri), line.Fwd.Length);
                    if (v != null) return (v, label.Weight * 0.95, line.Raw);
                    // WO-129: the value on the next line, as in logical order.
                    if (li + 1 < lines.Count && !HasLetters(lines[li + 1].Key) && !ContainsAny(lines[li + 1].Fwd, InvoiceExclude) && !ContainsAny(lines[li + 1].Rev, InvoiceExclude))
                    {
                        var next = FirstToken(lines[li + 1].Cased, 0, lines[li + 1].Cased.Length);
                        if (next != null) return (next, label.Weight * 0.95 * 0.8, line.Raw);
                    }
                }
            }
        }
        return (null, 0, null);
    }

    static IEnumerable<string> Tokens(string s, int from, int to)
    {
        if (to <= from) yield break;
        foreach (Match m in TokenRx.Matches(s.Substring(from, to - from)))
        {
            string t = m.Value.Trim('-', '/', '_');
            if (t.Length == 0 || t.Length > 40) continue;
            if (!t.Any(char.IsDigit)) continue;
            if (DateRx.IsMatch(t) || TimeRx.IsMatch(t)) continue;
            if (MobileRx.IsMatch(t)) continue; // WO-129: a Jordanian mobile number is never an invoice number
            yield return t;
        }
    }

    static string? FirstToken(string s, int from, int to)
    {
        var all = TokensWithDecimals(s, from, to);
        return all.FirstOrDefault();
    }

    static string? LastToken(string s, int from, int to) => TokensWithDecimals(s, from, to).LastOrDefault();

    static List<string> TokensWithDecimals(string s, int from, int to)
    {
        // A token directly followed by ".ddd" or ":dd" is an amount or a time, not an invoice number.
        var list = new List<string>();
        if (to <= from) return list;
        string sub = s.Substring(from, to - from);
        foreach (Match m in TokenRx.Matches(sub))
        {
            int end = m.Index + m.Length;
            if (end < sub.Length && (sub[end] == '.' || sub[end] == ',' || sub[end] == ':') && end + 1 < sub.Length && char.IsDigit(sub[end + 1]))
                continue;
            if (m.Index > 0 && (sub[m.Index - 1] == '.' || sub[m.Index - 1] == ':') && m.Index > 1 && char.IsDigit(sub[m.Index - 2]))
                continue;
            list.AddRange(Tokens(sub, m.Index, end));
        }
        return list;
    }

    /// <summary>
    /// WO-129: every total-labelled line is a candidate, ranked by its label (the final payable amount above a plain
    /// total, «after discount / incl. tax» above the same label without) and by how it was read (value on the next line,
    /// no decimals). The best rank wins; two different amounts with the best rank give no total (a guess would be wrong
    /// half the time). Excluded: subtotal, discount, tax, paid, change, counts.
    /// </summary>
    static (decimal? value, double conf, string? line, int idx) FindTotal(List<Line> lines, bool ocr, bool fuzzy = true)
    {
        var cands = Candidates(lines, ocr, fuzzy: false);
        // WO-134, OCR: labels one letter off («الاحمالى») only when no total label was found as printed.
        if (cands.Count == 0 && ocr && fuzzy) cands = Candidates(lines, ocr, fuzzy: true);
        if (cands.Count > 0)
        {
            if (cands[0].idx < 0) return (null, 0, null, -1);
            double top = cands.Max(c => c.rank);
            var tops = cands.Where(c => c.rank == top).ToList();
            if (tops.Select(c => c.amount).Distinct().Count() > 1) return (null, 0, null, -1);
            // The same amount on several lines: the best read, the lower line on a tie (the grand total is printed last).
            var pick = tops.OrderByDescending(c => c.conf).ThenByDescending(c => c.idx).First();
            return (pick.amount, Math.Round(pick.conf, 2), lines[pick.idx].Raw, pick.idx);
        }
        return Fallback(lines, ocr);
    }

    static List<(decimal amount, double rank, double conf, int idx)> Candidates(List<Line> lines, bool ocr, bool fuzzy)
    {
        var cands = new List<(decimal amount, double rank, double conf, int idx)>();
        for (int li = 0; li < lines.Count; li++)
        {
            var line = lines[li];
            string both = line.Fwd + " | " + line.Rev;
            bool inclusive = ContainsAny(both, InclusiveWords);
            string excl = ForExclude(both);
            if (ContainsAny(excl, TotalExclude)) continue;
            if (!inclusive && ContainsAny(excl, TaxWords)) continue;

            double rank = 0;
            foreach (var label in TotalLabels)
            {
                if (fuzzy ? FuzzyFind(line.Fwd, label).idx >= 0 : Find(line.Fwd, label).idx >= 0 || FindRev(line, label).idx >= 0) { rank = label.Weight; break; }
            }
            if (rank == 0) continue;
            if (inclusive || ContainsAny(both, AfterWords)) rank = Math.Min(1.0, rank + 0.05);

            var (amount, hasDecimals) = PickAmount(line.Fwd, ocr);
            if (amount == null && li + 1 < lines.Count && !HasLetters(lines[li + 1].Key) && !StraySeparatorRx.IsMatch(line.Fwd))
            {
                // The value alone on the next line (a currency name at most), never another labelled line.
                (amount, hasDecimals) = PickAmount(lines[li + 1].Fwd, ocr);
                rank *= 0.85;
            }
            if (amount == null && StraySeparatorRx.IsMatch(line.Fwd)) return new() { (0m, 2, 0, -1) };
            if (amount == null) continue;
            if (!hasDecimals) rank *= 0.8;
            double conf = ContainsAny(both, CurrencyWords) ? Math.Min(1.0, rank + 0.05) : rank;
            cands.Add((amount.Value, Math.Round(rank, 3), conf, li));
        }
        return cands;
    }

    static (decimal? value, double conf, string? line, int idx) Fallback(List<Line> lines, bool ocr)
    {

        // Fallback (below MinConfidence): the largest amount on a line that names the currency, never an excluded line.
        decimal? best = null;
        int bestIdx = -1;
        for (int li = lines.Count - 1; li >= 0; li--)
        {
            var line = lines[li];
            string both = line.Fwd + " | " + line.Rev;
            if (!ContainsAny(both, CurrencyWords) || ContainsAny(ForExclude(both), TotalExclude) || ContainsAny(ForExclude(both), TaxWords)) continue;
            var (amount, _) = PickAmount(line.Fwd, ocr);
            if (amount != null && (best == null || amount > best)) { best = amount; bestIdx = li; }
        }
        return best != null ? (best, 0.4, lines[bestIdx].Raw, bestIdx) : (null, 0, null, -1);
    }

    static readonly Regex DigitGroupBefore = new(@"\d\s+$", RegexOptions.Compiled);
    static readonly Regex DinarFilsRx = new(@"(?<!\d)(\d{1,5})\s*(?:دينار|jod|jd|د\.ا)\s*(?:و\s*)?(\d{1,3})\s*(?:فلس|fils)", RegexOptions.Compiled);

    /// <summary>WO-129: a lone Arabic thousands separator between digits (TextNormalizer keeps it only then).</summary>
    static readonly Regex AmbiguousSeparatorRx = new(@"\d٬\d", RegexOptions.Compiled);

    /// <summary>2.5.23: an amount below one printed without its zero (« .25 », «,250»). Never the end of a longer number.</summary>
    static readonly Regex LeadSeparatorRx = new(@"(?<![\p{L}\d.,])[.,](?=\d{1,3}(?![\d.,]))", RegexOptions.Compiled);

    /// <summary>
    /// 2.5.23: a whole number with a stray separator: «JD.25» (0.25, or 25 after an abbreviation) and «25.» (.25 turned
    /// round by the POS, or 25). 100x or 1000x the points apart, so such a line gives no amount.
    /// </summary>
    static readonly Regex StraySeparatorRx = new(@"\p{L}[.,]\d{1,3}(?![\d.,])|(?<![\d.,])\d{1,3}[.,](?!\d)", RegexOptions.Compiled);

    /// <summary>2.5.23: «.25» is 0.25: the zero the POS left out is put back before the numbers are taken from a line.</summary>
    static string WithZero(string s) => LeadSeparatorRx.Replace(s, "0.");

    static (decimal? amount, bool hasDecimals) PickAmount(string s, bool ocr = false)
    {
        s = WithZero(s);
        // WO-129: «٢٬٧٥٠» is 2750 or 2.750 (a printer using ٬ as its decimal mark): 1000x the points apart, so no amount.
        if (AmbiguousSeparatorRx.IsMatch(s)) return (null, false);
        // WO-129: amounts in fils. «2 دينار و 750 فلس» is 2.750; «2750 فلس» (no dinar, no decimal amount) is 2.750.
        bool fils = ContainsAny(s, FilsWords) || ContainsAny(TextNormalizer.Reverse(s), FilsWords);
        if (fils)
        {
            var dm = DinarFilsRx.Match(s);
            if (dm.Success)
                return (decimal.Parse(dm.Groups[1].Value, CultureInfo.InvariantCulture) + decimal.Parse(dm.Groups[2].Value, CultureInfo.InvariantCulture) / 1000m, true);
        }
        decimal? bestDec = null, bestInt = null;
        foreach (Match m in NumberRx.Matches(s))
        {
            // OCR: «1 250.000» may be 1250 or a quantity and 250: on doubt the line gives no amount.
            if (ocr && DigitGroupBefore.IsMatch(s[..m.Index])) return (null, false);
            // Skip dates and times: a number glued to '/', ':' or '-' with another number.
            int end = m.Index + m.Length;
            if (end < s.Length && (s[end] == '/' || s[end] == ':') ) continue;
            if (m.Index > 0 && (s[m.Index - 1] == '/' || s[m.Index - 1] == ':')) continue;
            var (val, dec) = ParseAmount(m.Value);
            if (val == null || val <= 0 || val >= 100000) continue;
            if (dec) { if (bestDec == null || val > bestDec) bestDec = val; }
            // 2.5.24: «025» is 0.25 that lost its point (an image read), never 25.
            else if (m.Value.Length > 1 && m.Value[0] == '0') return (null, false);
            else { if (bestInt == null || val > bestInt) bestInt = val; }
        }
        if (bestDec != null) return (bestDec, true);
        if (fils)
        {
            // Whole fils only, and never beside a dinar amount it could belong to (read either way round).
            bool dinar = ContainsAny(s, CurrencyWords) || ContainsAny(TextNormalizer.Reverse(s), CurrencyWords);
            return bestInt != null && !dinar ? (bestInt / 1000m, true) : (null, false);
        }
        return ocr || StraySeparatorRx.IsMatch(s) ? (null, false) : (bestInt, false);
    }

    /// <summary>WO-129: the line's tolerance for the arithmetic check (half a fils above JOD's rounding).</summary>
    const decimal SumTolerance = 0.005m;
    /// <summary>WO-129: how much a total confirmed by its item lines gains.</summary>
    const double SumBonus = 0.1;

    static readonly Regex LostPointRx = new(@"(?<![\d.,:/\-])0\d{2,3}(?![\d.,:/\-])", RegexOptions.Compiled);
    static readonly Regex PercentRx = new(@"\d+(?:[.,]\d+)?\s*%|%\s*\d+(?:[.,]\d+)?", RegexOptions.Compiled);

    /// <summary>
    /// WO-129: the item lines above the total against the total. +1: they add up (items - discount + tax, or
    /// items - discount when the prices include the tax, within SumTolerance). -1: every amount line above the total
    /// is clearly read and they do not add up. 0: not clearly read (an item without qty x price = line total, an
    /// amount line of unknown meaning such as delivery or service, a discount or tax without its amount).
    /// An item line counts only when it proves itself: exactly three numbers, two of them multiplying to the third.
    /// A line without decimals is not an amount line («Delivery 1»): when it is a real charge the sum contradicts the
    /// total and the receipt is refused. Fail-safe on purpose (no total rather than a wrong one).
    /// </summary>
    static int CheckSum(List<Line> lines, int totalIdx, decimal total)
    {
        decimal items = 0, discount = 0, tax = 0;
        int count = 0, decItems = 0;
        for (int i = 0; i < totalIdx; i++)
        {
            var line = lines[i];
            string both = line.Fwd + " | " + line.Rev;
            string excl = ForExclude(both);
            if (AmbiguousSeparatorRx.IsMatch(line.Fwd)) return 0;
            var nums = Numbers(PercentRx.Replace(line.Fwd, " "));
            bool hasDec = nums.Any(n => n.dec);
            bool totalLike = TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || FindRev(line, l).idx >= 0);
            bool discountOrTax = ContainsAny(excl, DiscountWords) || ContainsAny(excl, TaxWords);
            // Another total (المجموع above الصافي, a total incl. tax) or a subtotal: neither an item nor a charge.
            if (ContainsAny(excl, SubtotalWords) || (totalLike && (ContainsAny(both, InclusiveWords) || !discountOrTax))) continue;
            if (ContainsAny(excl, DiscountWords))
            {
                if (!hasDec) return 0;
                discount += nums.Where(n => n.dec).Max(n => n.value);
                continue;
            }
            if (ContainsAny(both, TaxWords))
            {
                if (!hasDec) return 0;
                tax += nums.Where(n => n.dec).Max(n => n.value);
                continue;
            }
            bool whole = !hasDec && nums.Count == 3 && Enumerable.Range(0, 3).Any(z => nums[(z + 1) % 3].value * nums[(z + 2) % 3].value == nums[z].value);
            if (ContainsAny(excl, TotalExclude) || (!hasDec && !whole)) continue;
            if (LostPointRx.IsMatch(line.Fwd)) return 0; // «1.00 025 025»: an item amount that lost its point proves nothing
            if (nums.Count != 3) return 0;
            decimal? lineTotal = null;
            for (int z = 0; z < 3 && lineTotal == null; z++)
            {
                decimal x = nums[(z + 1) % 3].value, y = nums[(z + 2) % 3].value;
                if (Math.Abs(x * y - nums[z].value) <= SumTolerance) lineTotal = nums[z].value;
            }
            if (lineTotal == null) return 0;
            items += lineTotal.Value;
            count++;
            if (hasDec) decItems++;
        }
        if (count == 0) return 0;
        bool adds = Math.Abs(items - discount + tax - total) <= SumTolerance || Math.Abs(items - discount - total) <= SumTolerance;
        // 2.5.24: the POS sent the customer's and the shop's copy as one paper: the items stand above the last total once per
        // copy. As many equal totals as times the items hold the total: no contradiction (and no proof either).
        if (!adds)
        {
            int copies = 1 + Enumerable.Range(0, totalIdx).Count(i =>
                CoreKey(lines[i].Key) == CoreKey(lines[totalIdx].Key) && CoreKey(lines[i].Key).Length > 0
                && !ContainsAny(ForExclude(lines[i].Fwd + " | " + lines[i].Rev), TotalExclude)
                && PickAmount(lines[i].Fwd) is { hasDecimals: true, amount: decimal a } && Math.Abs(a - total) <= SumTolerance);
            decimal tol = SumTolerance * copies;
            if (copies > 1 && (Math.Abs(items - discount + tax - copies * total) <= tol || Math.Abs(items - discount - copies * total) <= tol)) return 0;
        }
        return adds ? 1 : decItems == 0 ? 0 : -1;
    }

    static readonly Regex PlainDigitsRx = new(@"(?<![\d.,/:])[0-9]{2,7}(?![\d.,/:])", RegexOptions.Compiled);

    /// <summary>
    /// 2.5.24, OCR: a total whose decimal point the picture read lost («المجموع الكلي 125» under «5.00 x 0.25 = 1.25») gets it
    /// back only from the receipt's own arithmetic: its item lines, each proving itself (quantity x price = amount), add up
    /// to exactly those digits with 2 or with 3 decimals. Without that proof the line stays as read (no total). Each copy of
    /// two on one paper is proved by its own items. Returns the lines changed (index to the value).
    /// </summary>
    public static Dictionary<int, decimal> RepairLostPoints(List<string> raw)
    {
        var done = new Dictionary<int, decimal>();
        int start = 0;
        for (int i = 0; i < raw.Count; i++)
        {
            var line = new Line(raw[i]);
            string excl = ForExclude(line.Fwd + " | " + line.Rev);
            if (!TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || FindRev(line, l).idx >= 0) || ContainsAny(excl, TotalExclude) || ContainsAny(excl, TaxWords)) continue;
            var nums = Numbers(line.Fwd);
            if (nums.Count == 0) continue; // a table header
            var at = PlainDigitsRx.Matches(raw[i]).Cast<Match>().ToList();
            if (nums.Count == 1 && !nums[0].dec && at.Count == 1 && !StraySeparatorRx.IsMatch(line.Fwd))
            {
                decimal digits = decimal.Parse(at[0].Value, CultureInfo.InvariantCulture);
                var proved = new HashSet<decimal>();
                foreach (int from in new[] { 0, start }.Distinct())
                {
                    var part = raw.Skip(from).Take(i - from + 1).Select(l => new Line(l)).ToList();
                    foreach (decimal unit in new[] { 100m, 1000m })
                        if (CheckSum(part, i - from, digits / unit) > 0) proved.Add(digits / unit);
                }
                if (proved.Count == 1)
                {
                    decimal v = proved.First();
                    raw[i] = raw[i].Substring(0, at[0].Index) + v.ToString("0.00#", CultureInfo.InvariantCulture) + raw[i].Substring(at[0].Index + at[0].Length);
                    done[i] = Math.Round(v, 3);
                }
            }
            start = i + 1;
        }
        return done;
    }

    /// <summary>2.5.24: this read gives a repaired total's digits, with or without its point (125 or 1.25 for 1.25).</summary>
    public static bool SameDigits(string read, decimal value)
    {
        var m = PlainDigitsRx.Matches(TextNormalizer.Normalize(read)).Cast<Match>().ToList();
        return m.Count == 1 && NumberRx.Matches(read).Count == 1 && decimal.Parse(m[0].Value, CultureInfo.InvariantCulture) is var d && (d == value * 100 || d == value * 1000);
    }

    /// <summary>WO-129: the amounts of a line (dates and times skipped), each with whether it has decimals.</summary>
    static List<(decimal value, bool dec)> Numbers(string s)
    {
        var list = new List<(decimal, bool)>();
        s = WithZero(s);
        foreach (Match m in NumberRx.Matches(s))
        {
            int end = m.Index + m.Length;
            if (end < s.Length && (s[end] == '/' || s[end] == ':')) continue;
            if (m.Index > 0 && (s[m.Index - 1] == '/' || s[m.Index - 1] == ':')) continue;
            var (val, dec) = ParseAmount(m.Value);
            if (val == null || val <= 0) continue;
            list.Add((val.Value, dec));
        }
        return list;
    }

    /// <summary>WO-129: a numeric invoice number may move this far from the device's recent ones.</summary>
    public const long InvoiceDrift = 5000;

    /// <summary>WO-138, OCR: how far below the nearest recent number of the same length an invoice number is taken for a misread.</summary>
    public const long MisreadBelow = 1000;

    /// <summary>WO-129: from this value (8 digits) an invoice number takes no part in the drift check.</summary>
    const long LongInvoice = 10_000_000;

    /// <summary>WO-129: how many recent invoice numbers a device keeps (DeskConfig.RecentInvoices).</summary>
    public const int RecentInvoiceCount = 20;

    /// <summary>
    /// WO-129: a numeric invoice number more than InvoiceDrift from every numeric recent one. WO-138, OCR only (a text
    /// receipt has no digit misreads): also one with fewer digits than every one of them (a lost digit: 2742 read 274), or
    /// one below every recent number of its length and at most MisreadBelow under the nearest (one digit misread the same
    /// way in every read: 3094 read 3004 after 3092, 3093). A table paid out of order, the other till's series among its
    /// own recent numbers, and a reprint of a remembered number are above at least one of them and pass. False when either
    /// has letters or there is no numeric recent one. A real jump, a daily reset or a reprint is remembered (InvoiceFar)
    /// and costs one receipt. The recent numbers are those of the receipt's printer route (DeskAgent).
    /// </summary>
    static bool FarFromRecent(string invoice, IReadOnlyCollection<string>? recent, bool ocr)
    {
        string own = CleanInvoice(invoice);
        if (recent == null || !AsNumber(own, out long n) || n >= LongInvoice) return false;
        bool any = false, near = false, shorter = true, belowAll = true;
        long nearest = long.MaxValue; // the smallest recent number of the same length (all above n when belowAll)
        int len = own.TrimStart('0').Length;
        foreach (var r in recent)
        {
            // An invoice with 8 digits or more often embeds the date (2026121000xx) and jumps daily: no drift check.
            if (!AsNumber(r, out long m) || m >= LongInvoice) continue;
            any = true;
            if (Math.Abs(n - m) <= InvoiceDrift) near = true;
            int rl = r.TrimStart('0').Length;
            if (len >= rl) shorter = false;
            if (rl != len) continue;
            if (m <= n) belowAll = false;
            else nearest = Math.Min(nearest, m);
        }
        if (!any) return false;
        if (!near) return true;
        if (!ocr) return false;
        return shorter || (belowAll && nearest != long.MaxValue && nearest - n <= MisreadBelow);
    }

    static bool AsNumber(string s, out long n)
    {
        n = 0;
        return s.Length > 0 && s.Length <= 18 && s.All(c => c >= '0' && c <= '9')
            && long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);
    }

    // Order tickets for the kitchen or the bar printed on the receipt printer (normalized forms).
    static readonly Label[] KitchenMarkers =
    {
        new("مطبخ", 1, true), new("تحضير", 1, true), new("طلب تحضير", 1, false), new("kitchen", 1, false),
        new("kot", 1, false), new("order ticket", 1, false),
    };

    public static bool HasKitchenMarker(IReadOnlyList<string> rawLines) =>
        rawLines.Select(l => new Line(l)).Any(l => KitchenMarkers.Any(k => Find(l.Fwd, k).idx >= 0 || Find(l.Rev, k).idx >= 0));

    /// <summary>WO-133: the kinds of documents that are never a sale (NonSaleKind).</summary>
    public const string Refund = "refund", Report = "report", PreBill = "prebill";

    // WO-133 (normalized forms). A refund word counts on a short line without a negation or a policy word, so a sale's
    // footer («No refunds», «Return policy», «الإرجاع خلال 14 يوم») never makes it a refund.
    static readonly Label[] RefundMarkers =
    {
        new("refund", 1, false), new("return", 1, false), new("credit note", 1, false), new("مرتجع", 1, true),
        new("مردود", 1, true), new("استرجاع", 1, true), new("ارجاع", 1, true), new("اشعار دائن", 1, false), new("مسترد", 1, true),
        new("مرتجعات", 1, true), new("مردودات", 1, true),
    };
    /// <summary>Whole words, matched on the line as read and reversed separately.</summary>
    static readonly string[] RefundNegations = { "policy", "within", "exchange", "سياسه", "خلال", "يمكن", "استبدال", "غير" };
    /// <summary>Negating phrases (a bare «no» would negate «Refund No: 90413»).</summary>
    static readonly Label[] RefundNegationPhrases =
    {
        new("no refund", 1, false), new("no refunds", 1, false), new("no return", 1, false), new("no returns", 1, false),
        new("not refundable", 1, false), new("non refundable", 1, false), new("non-refundable", 1, false), new("no exchange", 1, false),
        new("no exchanges", 1, false), new("not returnable", 1, false), new("non returnable", 1, false),
        new("لا يسترد", 1, false), new("لا تسترد", 1, false), new("لا يرد", 1, false), new("لا ترد", 1, false), new("لا يمكن", 1, false),
        new("لا تستبدل", 1, false), new("لا يستبدل", 1, false),
    };

    static readonly Label[] ReportMarkers =
    {
        new("z report", 1, false), new("x report", 1, false), new("z-report", 1, false), new("x-report", 1, false),
        new("z reading", 1, false), new("x reading", 1, false), new("end of day", 1, false), new("day end", 1, false),
        new("end of shift", 1, false), new("shift close", 1, false), new("close shift", 1, false), new("shift report", 1, false),
        new("shift end", 1, false), new("closing report", 1, false), new("last invoice", 1, false), new("first invoice", 1, false),
        new("تقرير", 1, true), new("اغلاق", 1, true), new("نهايه اليوم", 1, false), new("نهايه الورديه", 1, false),
        new("من فاتوره رقم", 1, false), new("الى فاتوره رقم", 1, false), new("اول فاتوره", 1, false), new("اخر فاتوره", 1, false),
    };

    static readonly Label[] PreBillMarkers =
    {
        new("فاتوره مبدئيه", 1, false), new("مبدئيه", 1, true), new("غير مدفوعه", 1, false), new("pre-bill", 1, false),
        new("pre bill", 1, false), new("proforma", 1, false), new("pro forma", 1, false), new("pro-forma", 1, false),
        new("unpaid", 1, false), new("not paid", 1, false),
    };

    /// <summary>WO-133: a «CHECK» / «Guest Check» title is a pre-bill only when no payment line follows.</summary>
    static readonly string[] PaymentWords = { "cash", "card", "visa", "paid", "tendered", "change", "نقدا", "مدفوع", "فيزا", "الباقي", "بطاقه", "مستلم", "كاش", "نقدي", "دفع" };

    /// <summary>
    /// WO-133: a document that is never a sale: a refund or return (Refund), a Z/X/shift/day-end report (Report), or a
    /// pre-bill printed before payment (PreBill). Null for anything else. Read both ways round (visual-order code pages).
    /// </summary>
    /// <param name="e">The receipt's extraction: its total line places the header when no total label is printed (a learned «المبلغ»).</param>
    public static string? NonSaleKind(IReadOnlyList<string> rawLines, ExtractResult? e = null)
    {
        var lines = rawLines.Select(l => new Line(l)).ToList();
        bool Has(Line l, Label[] markers) => markers.Any(k => Find(l.Fwd, k).idx >= 0 || Find(l.Rev, k).idx >= 0);
        // A refund word counts only in the header: a line without a decimal amount above the last total line («Cash Return
        // 7.250», «شاي مرتجع 1.000» and a footer «please return again» are a sale's lines).
        int lastTotal = -1;
        for (int i = 0; i < lines.Count; i++)
            if (TotalLabels.Any(k => Find(lines[i].Fwd, k).idx >= 0 || FindRev(lines[i], k).idx >= 0)) lastTotal = i;
        if (lastTotal < 0 && e?.TotalLine != null) lastTotal = rawLines.ToList().LastIndexOf(e.TotalLine);
        static bool Negated(string s) =>
            WordRx.Matches(s).Cast<Match>().Any(m => RefundNegations.Contains(m.Value)) || RefundNegationPhrases.Any(k => Find(s, k).idx >= 0);
        for (int i = 0; i < lastTotal; i++)
        {
            var l = lines[i];
            if (!Has(l, RefundMarkers) || Numbers(l.Fwd).Any(n => n.dec)) continue;
            int words = l.Fwd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetter));
            if (words <= 6 && !Negated(l.Fwd) && !Negated(l.Rev)) return Refund;
        }
        if (lines.Any(l => Has(l, ReportMarkers))) return Report;
        if (lines.Any(l => Has(l, PreBillMarkers))) return PreBill;
        bool checkTitle = lines.Any(l => new string(l.Fwd.Where(char.IsLetter).ToArray()) is "check" or "guestcheck");
        if (checkTitle && !lines.Any(l => ContainsAny(l.Fwd + " | " + l.Rev, PaymentWords))) return PreBill;
        return null;
    }

    /// <summary>
    /// WO-133: the total is printed negative on its line or the next («-3.000», «3.000-», «- 3.000», «(3.000)»). A run of
    /// leader dashes before or after the amount is not a minus sign.
    /// </summary>
    static bool NegativeTotal(List<Line> lines, int idx, decimal total)
    {
        if (idx < 0) return false;
        for (int li = idx; li <= Math.Min(idx + 1, lines.Count - 1); li++)
        {
            string s = WithZero(lines[li].Fwd.Replace('−', '-').Replace('–', '-'));
            foreach (Match m in NumberRx.Matches(s))
            {
                var (val, _) = ParseAmount(m.Value);
                if (val == null || Math.Round(val.Value, 3) != Math.Round(total, 3)) continue;
                int a = m.Index, e = a + m.Length;
                char At(int i) => i >= 0 && i < s.Length ? s[i] : ' ';
                bool lead = (At(a - 1) == '-' && At(a - 2) != '-' && !char.IsDigit(At(a - 2)))
                    || (At(a - 1) == ' ' && At(a - 2) == '-' && At(a - 3) != '-' && !char.IsLetterOrDigit(At(a - 3)));
                bool trail = At(e) == '-' && At(e + 1) != '-' && !char.IsDigit(At(e + 1));
                bool paren = s.Substring(0, a).TrimEnd().EndsWith("(", StringComparison.Ordinal) && s.Substring(e).TrimStart().StartsWith(")", StringComparison.Ordinal);
                if (lead || trail || paren) return true;
            }
        }
        return false;
    }

    static readonly Regex DateTokenRx = new(@"(?<![\d.,/])(\d{1,4})[/.](\d{1,2})[/.](\d{1,4})(?![\d/])", RegexOptions.Compiled);
    static readonly Regex TimeTokenRx = new(@"(?<![\d:.])(\d{1,2}):(\d{2})(?!\d)", RegexOptions.Compiled);
    static readonly Regex WordRx = new(@"\p{L}+", RegexOptions.Compiled);
    static readonly Regex DottedTimeRx = new(@"^(?:[01]\d|2[0-3])[.:][0-5]\d$", RegexOptions.Compiled);
    static readonly Regex LeadingZeroAmountRx = new(@"(?<![\d.,])0\d+[.,]\d+", RegexOptions.Compiled);

    /// <summary>
    /// WO-133: the POS reversed whole lines, digits included («057.21» for 12.750): a date with an impossible year
    /// («6202/21/11»), an impossible time («50:81»), or amounts with a leading zero («007.0», «052.1»). Text receipts
    /// only (an OCR read never reverses digits). Then no total is read: the reversal cannot be undone reliably.
    /// </summary>
    static bool DigitsReversed(List<Line> lines)
    {
        int zeros = 0;
        foreach (var l in lines)
        {
            foreach (Match m in DateTokenRx.Matches(l.Fwd))
                foreach (var g in new[] { m.Groups[1].Value, m.Groups[3].Value })
                {
                    if (g.Length != 4) continue;
                    int y = int.Parse(g, CultureInfo.InvariantCulture);
                    if (!(y >= 1900 && y <= 2099) && !(y >= 1300 && y <= 1500)) return true; // Gregorian or Hijri («1448/06/10 هـ»)
                }
            foreach (Match m in TimeTokenRx.Matches(l.Fwd))
                if (int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) > 23 || int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) > 59) return true;
            // Dates and dotted times («05.12.2026 09.30») are not amounts.
            string rest = DateTokenRx.Replace(l.Fwd, " ");
            zeros += LeadingZeroAmountRx.Matches(rest).Cast<Match>().Count(m => !DottedTimeRx.IsMatch(m.Value));
        }
        return zeros >= 2;
    }

    static readonly string[] ChargeWords = { "service", "خدمه", "delivery", "توصيل", "رسوم", "fee", "charge" };

    /// <summary>
    /// WO-133, OCR: the nearest subtotal line above the total, with the discount, tax and charge lines between them.
    /// -1 when every line between them is one of those and no sum of them (subtotal - discounts + taxes and charges,
    /// or with only one side) gives the total: a digit was misread («1,725.68» for 1,725.00). 0 otherwise.
    /// </summary>
    static int Reconcile(List<Line> lines, int totalIdx, decimal total)
    {
        int s = -1;
        decimal sub = 0;
        for (int i = totalIdx - 1; i >= 0; i--)
        {
            if (!ContainsAny(ForExclude(lines[i].Fwd + " | " + lines[i].Rev), SubtotalWords)) continue;
            var nums = Numbers(PercentRx.Replace(lines[i].Fwd, " ")).Where(n => n.dec).ToList();
            if (nums.Count == 0) return 0;
            s = i;
            sub = nums.Max(n => n.value);
            break;
        }
        if (s < 0 || Math.Abs(sub - total) <= SumTolerance) return 0;
        decimal minus = 0, plus = 0;
        for (int i = s + 1; i < totalIdx; i++)
        {
            string both = lines[i].Fwd + " | " + lines[i].Rev;
            var nums = Numbers(PercentRx.Replace(lines[i].Fwd, " ")).Where(n => n.dec).ToList();
            if (nums.Count == 0) continue;
            decimal v = nums.Max(n => n.value);
            if (ContainsAny(ForExclude(both), DiscountWords)) minus += v;
            else if (ContainsAny(both, TaxWords) || ContainsAny(both, ChargeWords)) { if (!ContainsAny(both, InclusiveWords)) plus += v; }
            else return 0;
        }
        foreach (var c in new[] { sub - minus + plus, sub + plus, sub - minus })
            if (Math.Abs(c - total) <= SumTolerance) return 0;
        return -1;
    }

    static readonly string[] CashWords = { "cash", "نقدا", "نقدي" }, ChangeWords = { "change", "الباقي", "باقي", "متبقي" },
        CardWords = { "card", "visa", "tendered", "فيزا", "بطاقه", "مدفوع", "paid" };

    /// <summary>WO-133, OCR: an amount on another line with the total's digit count that differs from it in one digit.</summary>
    static bool OneDigitOff(List<Line> lines, int totalIdx, decimal total)
    {
        string t = Math.Round(total, 3).ToString("0.000", CultureInfo.InvariantCulture).Replace(".", "");
        for (int i = 0; i < lines.Count; i++)
        {
            if (i == totalIdx) continue;
            foreach (var (v, dec) in Numbers(PercentRx.Replace(lines[i].Fwd, " ")))
            {
                if (!dec) continue;
                string o = Math.Round(v, 3).ToString("0.000", CultureInfo.InvariantCulture).Replace(".", "");
                if (o.Length == t.Length && o.Zip(t, (x, y) => x != y).Count(d => d) == 1) return true;
            }
        }
        return false;
    }

    /// <summary>WO-133: a card / paid line with the total's amount, or a cash line minus the change line equal to it.</summary>
    static bool PaidAmount(List<Line> lines, decimal total)
    {
        decimal? Amount(Line l) { var n = Numbers(PercentRx.Replace(l.Fwd, " ")).Where(x => x.dec).ToList(); return n.Count == 0 ? null : n.Max(x => x.value); }
        var cash = new List<decimal>(); var change = new List<decimal>();
        foreach (var l in lines)
        {
            string both = l.Fwd + " | " + l.Rev;
            if (Amount(l) is not decimal v) continue;
            if (ContainsAny(both, ChangeWords)) change.Add(v);
            else if (ContainsAny(both, CashWords)) cash.Add(v);
            else if (ContainsAny(both, CardWords) && Math.Abs(v - total) <= SumTolerance) return true;
        }
        return cash.Any(c => change.Any(r => Math.Abs(c - r - total) <= SumTolerance));
    }

    /// <summary>
    /// WO-89: a print that is not a receipt (a kitchen or order ticket on the same printer), forwarded and nothing
    /// else: no QR, no report, not a failure. Only without a confidently read total, and only with a kitchen marker
    /// or with no decimal amount at all. A print with prices, or with a confidently read invoice number, is a receipt
    /// (if it is not read, a reading failure, reported).
    /// </summary>
    public static bool IsNonReceipt(IReadOnlyList<string> lines, ExtractResult? e)
    {
        if (e == null) return true;
        // WO-133: a refund, a Z/X report or a pre-bill is never a sale, whatever its labels and amounts.
        if (NonSaleKind(lines, e) != null) return true;
        if (e.Total != null && e.TotalConfidence >= DeskAgent.MinConfidence) return false;
        if (HasKitchenMarker(lines)) return true;
        if (e.InvoiceNo != null && e.InvoiceConfidence >= DeskAgent.MinConfidence) return false;
        return !lines.Any(l => PickAmount(TextNormalizer.Normalize(l)).hasDecimals);
    }

    /// <summary>
    /// Parses "12.500", "12,500", "1,250.750", "1.250,750", "12.5", "12". A single comma with 1 to 3
    /// digits after it is a decimal comma (JOD has 3 decimals and shop receipts are small).
    /// </summary>
    public static (decimal? value, bool hasDecimals) ParseAmount(string token)
    {
        string t = token.Trim();
        // 2.5.23: «.25» is 0.25, never 25.
        if (t.Length is >= 2 and <= 4 && (t[0] == '.' || t[0] == ',') && t.Skip(1).All(c => c >= '0' && c <= '9')) t = "0" + t;
        t = t.Trim('.', ',');
        if (t.Length == 0) return (null, false);
        int dots = t.Count(c => c == '.'), commas = t.Count(c => c == ',');
        string intPart, frac = "";
        if (dots > 0 && commas > 0)
        {
            char dec = t.LastIndexOf('.') > t.LastIndexOf(',') ? '.' : ',';
            char thou = dec == '.' ? ',' : '.';
            if (t.Count(c => c == dec) != 1) return (null, false);
            var parts = t.Replace(thou.ToString(), "").Split(dec);
            intPart = parts[0]; frac = parts[1];
        }
        else if (dots + commas == 1)
        {
            var parts = t.Split(dots == 1 ? '.' : ',');
            intPart = parts[0]; frac = parts[1];
            if (frac.Length > 3) return (null, false);
        }
        else if (dots + commas > 1)
        {
            // "1,250,000" or "1.250.000": thousands only
            char sep = dots > 0 ? '.' : ',';
            var groups = t.Split(sep);
            if (groups.Skip(1).Any(g => g.Length != 3)) return (null, false);
            intPart = string.Concat(groups);
        }
        else intPart = t;

        if (frac.Length > 3 || intPart.Length == 0 || !intPart.All(char.IsDigit) || !frac.All(char.IsDigit))
            return (null, false);
        var s = frac.Length > 0 ? intPart + "." + frac : intPart;
        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            ? (v, frac.Length > 0)
            : (null, false);
    }
}
