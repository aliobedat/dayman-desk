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
        // WO-129: an order number only where no invoice label is found (every invoice label is tried first).
        new("رقم الطلب", 0.8, false), new("رقم طلب", 0.8, false), new("طلب رقم", 0.8, true), new("طلب #", 0.8, true),
        new("order no", 0.8, false), new("order number", 0.8, false), new("order #", 0.8, false),
        new("#", 0.7, false, LineStart: true), // below MinConfidence: «#2 Burger» is an item
        // Still no bare «رقم», «bill» or «order»: they also label table, cashier and queue numbers.
    };

    // WO-129: ordered by weight; the first label found on a line is its label. The weight ranks the label: the final
    // payable amount (grand, net, due) above a plain total.
    static readonly Label[] TotalLabels =
    {
        new("grand total", 1.0, false), new("total due", 0.95, false), new("amount due", 0.95, false),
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

    static readonly string[] SubtotalWords = { "subtotal", "sub total", "sub-total", "فرعي", "قبل", "before" };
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
        IReadOnlyCollection<string>? recentInvoices = null)
    {
        var lines = rawLines.Select(l => new Line(l)).ToList();
        var inv = learnedInvoice != null ? ApplyInvoice(lines, learnedInvoice, ocr) : (null, 0, null);
        if (inv.value == null)
        {
            inv = FindInvoice(lines);
            if (learnedInvoice != null) inv.conf = Math.Min(inv.conf, UnmatchedLearnedCap);
        }
        var tot = learnedTotal != null ? ApplyTotal(lines, learnedTotal, ocr) : (null, 0, null, -1);
        bool totUnmatched = false;
        if (tot.value == null)
        {
            tot = FindTotal(lines, ocr);
            totUnmatched = learnedTotal != null;
        }
        // WO-129: the item lines confirm or contradict the total; they never choose it.
        if (tot.value != null && tot.idx >= 0)
        {
            int sum = CheckSum(lines, tot.idx, tot.value.Value);
            if (sum > 0) tot.conf = Math.Min(1.0, tot.conf + SumBonus);
            else if (sum < 0) tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
        }
        // After the bonus: a heuristic total where the owner's confirmed line is missing stays below MinConfidence.
        if (totUnmatched) tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
        // WO-91: shapes only count together. Both fields learned by shape and both matched, or neither counts.
        bool anyShape = !string.IsNullOrEmpty(learnedInvoice?.Shape) || !string.IsNullOrEmpty(learnedTotal?.Shape);
        bool bothShape = !string.IsNullOrEmpty(learnedInvoice?.Shape) && !string.IsNullOrEmpty(learnedTotal?.Shape);
        if (anyShape && !(bothShape && inv.conf >= LearnedConfidence && tot.conf >= LearnedConfidence))
        {
            inv.conf = Math.Min(inv.conf, UnmatchedLearnedCap);
            tot.conf = Math.Min(tot.conf, UnmatchedLearnedCap);
        }
        // WO-129: the learned field still chooses the value; a number far from this device's recent ones is not trusted.
        bool far = inv.value != null && FarFromRecent(inv.value, recentInvoices);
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
    public static decimal? AmountOf(string raw) => PickAmount(new Line(raw).Fwd).amount;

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
        if (label == null && shape == null) return null;
        return (new LearnedField
        {
            Label = label ?? "", Shape = shape, ValueOnNextLine = next, Position = labelIndex, TokenIndex = ti,
            Neighbor = shape != null ? InvoiceNeighbor(lines.Select(ShapeKey).ToList(), labelIndex) : null,
        }, tokens[ti]);
    }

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
        if (LearnInvoice(lines, index) == null) return "لا يستطيع البرنامج تمييز سطر رقم الفاتورة هذا في الفواتير التالية: لا عنوان فيه ولا في السطر الذي فوقه. اختر السطر الذي يظهر فيه رقم الفاتورة مع عنوانه.";
        return null;
    }

    /// <summary>The reason «تأكيد الحقول» refuses a line for the total, or null when it can be learned.</summary>
    public static string? TotalLineProblem(IReadOnlyList<string> lines, int index)
    {
        if (index < 0 || index >= lines.Count) return "اضغط أولاً على سطر المجموع في الفاتورة.";
        if (AmountOf(lines[index]) == null) return "السطر المختار للمجموع لا يحوي مبلغاً. اختر السطر الذي يظهر فيه المجموع النهائي.";
        if (LearnTotal(lines, index) == null) return "لا يستطيع البرنامج تمييز سطر المجموع هذا في الفواتير التالية: لا عنوان فيه ولا في السطر الذي فوقه. اختر السطر الذي يظهر فيه المجموع مع عنوانه.";
        return null;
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
        return hits.OrderBy(i => Math.Abs((fromBottom ? lines.Count - 1 - i : i) - f.Position));
    }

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
            foreach (int i in hits) if ((f.ValueOnNextLine ? i + 1 : i) < lines.Count) set.Add(f.ValueOnNextLine ? i + 1 : i);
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
                && InvoiceLabels.Any(l => Find(line.Fwd, l).idx >= 0 || Find(line.Rev, l).idx >= 0)) Labelled(inv, i);
            string excl = ForExclude(both);
            if (!ContainsAny(excl, TotalExclude) && (ContainsAny(both, InclusiveWords) || !ContainsAny(excl, TaxWords))
                && TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || Find(line.Rev, l).idx >= 0)) Labelled(tot, i);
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
    public static string MergeLineRead(string page, string read, bool total)
    {
        if (total)
        {
            if (DecimalRx.IsMatch(page)) return page;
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
            if (vi >= lines.Count) continue;
            var tokens = TokensWithDecimals(lines[vi].Cased, 0, lines[vi].Cased.Length);
            if (tokens.Count == 0) continue;
            var v = f.TokenIndex < tokens.Count ? tokens[f.TokenIndex] : tokens[^1];
            return (v, LearnedConfidence, lines[i].Raw);
        }
        return (null, 0, null);
    }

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
            if (vi >= lines.Count) continue;
            var (amount, _) = PickAmount(lines[vi].Fwd, ocr);
            if (amount != null) return (amount, LearnedConfidence, lines[i].Raw, i);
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
            string post = l.Text.Length <= 3 && l.Text.All(c => c >= 'a' && c <= 'z') ? @"(?![\p{L}\d\-/_])" : @"(?![\p{L}])";
            return new Regex(pre + body + post, RegexOptions.Compiled);
        });
        var m = rx.Match(s);
        return m.Success ? (m.Index, m.Length) : (-1, 0);
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<Label, Regex> LabelRegexes = new();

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
        return TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || Find(line.Rev, l).idx >= 0);
    }

    static bool ContainsAny(string s, string[] words) => words.Any(w => s.Contains(w, StringComparison.Ordinal));

    static (string? value, double conf, string? line) FindInvoice(List<Line> lines)
    {
        foreach (var label in InvoiceLabels)
        {
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                if (ContainsAny(line.Fwd, InvoiceExclude) || ContainsAny(line.Rev, InvoiceExclude)) continue;

                var (fi, fl) = Find(line.Fwd, label);
                if (fi >= 0)
                {
                    // Logical order: the value follows the label; else anything on the line.
                    var v = FirstToken(line.Cased, fi + fl, line.Fwd.Length) ?? LastToken(line.Cased, 0, fi);
                    if (v != null) return (v, label.Weight, line.Raw);
                    // WO-129: never the number of a phone, tax or cashier line below the label.
                    if (li + 1 < lines.Count && !ContainsAny(lines[li + 1].Fwd, InvoiceExclude) && !ContainsAny(lines[li + 1].Rev, InvoiceExclude))
                    {
                        var next = FirstToken(lines[li + 1].Cased, 0, lines[li + 1].Cased.Length);
                        if (next != null) return (next, label.Weight * 0.8, line.Raw);
                    }
                    continue;
                }
                var (ri, rl) = Find(line.Rev, label);
                if (ri >= 0)
                {
                    // Visual order: the reversed label sits right of its value in the printed line.
                    int start = Math.Max(0, line.Fwd.Length - ri - rl);
                    var v = LastToken(line.Cased, 0, start) ?? FirstToken(line.Cased, Math.Min(line.Fwd.Length, line.Fwd.Length - ri), line.Fwd.Length);
                    if (v != null) return (v, label.Weight * 0.95, line.Raw);
                    // WO-129: the value on the next line, as in logical order.
                    if (li + 1 < lines.Count && !ContainsAny(lines[li + 1].Fwd, InvoiceExclude) && !ContainsAny(lines[li + 1].Rev, InvoiceExclude))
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
    static (decimal? value, double conf, string? line, int idx) FindTotal(List<Line> lines, bool ocr)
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
                if (Find(line.Fwd, label).idx >= 0 || Find(line.Rev, label).idx >= 0) { rank = label.Weight; break; }
            }
            if (rank == 0) continue;
            if (inclusive || ContainsAny(both, AfterWords)) rank = Math.Min(1.0, rank + 0.05);

            var (amount, hasDecimals) = PickAmount(line.Fwd, ocr);
            if (amount == null && li + 1 < lines.Count && !HasLetters(lines[li + 1].Key))
            {
                // The value alone on the next line (a currency name at most), never another labelled line.
                (amount, hasDecimals) = PickAmount(lines[li + 1].Fwd, ocr);
                rank *= 0.85;
            }
            if (amount == null) continue;
            if (!hasDecimals) rank *= 0.8;
            double conf = ContainsAny(both, CurrencyWords) ? Math.Min(1.0, rank + 0.05) : rank;
            cands.Add((amount.Value, Math.Round(rank, 3), conf, li));
        }
        if (cands.Count > 0)
        {
            double top = cands.Max(c => c.rank);
            var tops = cands.Where(c => c.rank == top).ToList();
            if (tops.Select(c => c.amount).Distinct().Count() > 1) return (null, 0, null, -1);
            // The same amount on several lines: the best read, the lower line on a tie (the grand total is printed last).
            var pick = tops.OrderByDescending(c => c.conf).ThenByDescending(c => c.idx).First();
            return (pick.amount, Math.Round(pick.conf, 2), lines[pick.idx].Raw, pick.idx);
        }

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

    static (decimal? amount, bool hasDecimals) PickAmount(string s, bool ocr = false)
    {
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
            else { if (bestInt == null || val > bestInt) bestInt = val; }
        }
        if (bestDec != null) return (bestDec, true);
        if (fils)
        {
            // Whole fils only, and never beside a dinar amount it could belong to (read either way round).
            bool dinar = ContainsAny(s, CurrencyWords) || ContainsAny(TextNormalizer.Reverse(s), CurrencyWords);
            return bestInt != null && !dinar ? (bestInt / 1000m, true) : (null, false);
        }
        return ocr ? (null, false) : (bestInt, false);
    }

    /// <summary>WO-129: the line's tolerance for the arithmetic check (half a fils above JOD's rounding).</summary>
    const decimal SumTolerance = 0.005m;
    /// <summary>WO-129: how much a total confirmed by its item lines gains.</summary>
    const double SumBonus = 0.1;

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
        int count = 0;
        for (int i = 0; i < totalIdx; i++)
        {
            var line = lines[i];
            string both = line.Fwd + " | " + line.Rev;
            string excl = ForExclude(both);
            if (AmbiguousSeparatorRx.IsMatch(line.Fwd)) return 0;
            var nums = Numbers(PercentRx.Replace(line.Fwd, " "));
            bool hasDec = nums.Any(n => n.dec);
            bool totalLike = TotalLabels.Any(l => Find(line.Fwd, l).idx >= 0 || Find(line.Rev, l).idx >= 0);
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
            if (ContainsAny(excl, TotalExclude) || !hasDec) continue;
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
        }
        if (count == 0) return 0;
        bool adds = Math.Abs(items - discount + tax - total) <= SumTolerance || Math.Abs(items - discount - total) <= SumTolerance;
        return adds ? 1 : -1;
    }

    /// <summary>WO-129: the amounts of a line (dates and times skipped), each with whether it has decimals.</summary>
    static List<(decimal value, bool dec)> Numbers(string s)
    {
        var list = new List<(decimal, bool)>();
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

    /// <summary>WO-129: from this value (8 digits) an invoice number takes no part in the drift check.</summary>
    const long LongInvoice = 10_000_000;

    /// <summary>WO-129: how many recent invoice numbers a device keeps (DeskConfig.RecentInvoices).</summary>
    public const int RecentInvoiceCount = 20;

    /// <summary>
    /// WO-129: a numeric invoice number more than InvoiceDrift from every numeric recent one. False when either has
    /// letters or there is no numeric recent one.
    /// </summary>
    static bool FarFromRecent(string invoice, IReadOnlyCollection<string>? recent)
    {
        if (recent == null || !AsNumber(CleanInvoice(invoice), out long n) || n >= LongInvoice) return false;
        bool any = false;
        foreach (var r in recent)
        {
            // An invoice with 8 digits or more often embeds the date (2026121000xx) and jumps daily: no drift check.
            if (!AsNumber(r, out long m) || m >= LongInvoice) continue;
            any = true;
            if (Math.Abs(n - m) <= InvoiceDrift) return false;
        }
        return any;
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

    /// <summary>
    /// WO-89: a print that is not a receipt (a kitchen or order ticket on the same printer), forwarded and nothing
    /// else: no QR, no report, not a failure. Only without a confidently read total, and only with a kitchen marker
    /// or with no decimal amount at all. A print with prices, or with a confidently read invoice number, is a receipt
    /// (if it is not read, a reading failure, reported).
    /// </summary>
    public static bool IsNonReceipt(IReadOnlyList<string> lines, ExtractResult? e)
    {
        if (e == null) return true;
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
        string t = token.Trim().Trim('.', ',');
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
