namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: a picture of a receipt as text with places, from what the OCR gives. A receipt is columns: each word goes where it
/// stands, and every number is read a second time on its own (digits only, the letters around it blanked), because a page read
/// in Arabic and English often loses the digits beside an Arabic word.
/// </summary>
public static class OcrPages
{
    const string NumberChars = "0123456789.,:/-%";
    const string CodeChars = "0123456789.,-/_#ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>«9660273», «INV-0283». Where letters stand among the digits («KA6B9LKX») two readers take the same A for an 8.</summary>
    static readonly System.Text.RegularExpressions.Regex PlainRx = new(@"^(?:[A-Za-z]{1,5}[-/_.]?)?[0-9]+$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Letters of a page on its head are seen less clearly than this (0.70 to 0.87 in the lab); an upright one's mostly above 0.95.</summary>
    const double Upright = 0.9;

    /// <summary>
    /// Readings of a picture until two agree on a certain sale: the page as a column of lines, its numbers again one by one, then
    /// both once more as one block at another size.
    /// </summary>
    /// <param name="agreed">Takes one reading; true when that is enough.</param>
    /// <param name="printed">What the job holds as letters beside the picture: it belongs to every reading.</param>
    public static async Task ReadAsync(IOcr? ocr, MonoBitmap bmp, Func<ReceiptPage?, bool> agreed, PrintLetters? letters = null, DigitMemory? known = null, IReadOnlyList<TextRun>? printed = null)
    {
        if (printed is { Count: > 0 }) { var all = agreed; agreed = page => all(page?.With(printed)); }
        letters ??= PrintLetters.Shipped;
        var found = CodeReader.InPicture(bmp);
        var codes = found.Where(f => f.Text != null).Select(f => f.Text!).ToList();
        bmp = CodeReader.Without(bmp, found);
        if (letters != null)
        {
            var seen = PictureText.Look(bmp, letters, known);
            if (seen != null && seen.Clear < Upright && printed is not { Count: > 0 })
            {
                // Some printers are set to print the paper from its foot to its head.
                var turned = bmp.Turned();
                var other = PictureText.Look(turned, letters, known);
                if (other != null && other.Clear > seen.Clear + 0.08) (bmp, seen) = (turned, other);
            }
            if (agreed(seen?.Page(codes))) return;
            if (letters == PrintLetters.Shipped && PrintLetters.Second is { } second)
            {
                var again = PictureText.Look(bmp, second, known);
                if (agreed(again?.Page(codes)) || agreed(PictureText.Seen.Together(seen, again, codes))) return;
            }
        }
        if (ocr == null) return;
        var clean = bmp.Despeckled();
        int h = clean.TextLineHeight();
        var (k, k2) = h is > 0 and < OcrText.SmallLine ? (2, 3) : h is > 0 and < 28 ? (1, 2) : (1, 1);
        if ((long)clean.Width * k2 * clean.Height * k2 > OcrText.MaxScaledPixels) (k, k2) = (1, 1);
        var lines = await ocr.ReadAsync(k == 1 ? clean : clean.Scale(k)).ConfigureAwait(false);
        if (lines == null || agreed(Of(lines, k, bmp.Width, codes)) || agreed(await NumbersAgainAsync(ocr, clean, lines, k, k2, codes).ConfigureAwait(false))) return;
        lines = await ocr.ReadBlockAsync(k2 == 1 ? clean : clean.Scale(k2)).ConfigureAwait(false);
        if (lines != null && !agreed(Of(lines, k2, bmp.Width, codes)) && !agreed(await NumbersAgainAsync(ocr, clean, lines, k2, k2 + 1, codes).ConfigureAwait(false)))
            agreed(await NumbersAgainAsync(ocr, clean, lines, k2, k2, codes).ConfigureAwait(false));
    }

    /// <summary>Certain, and nothing to win by another reading: a mark in the place of a printed number has one more reader look at that number.</summary>
    public static bool Enough(ReadResult r, int readings) => r.Certain && (r.Printed == null || readings >= 2);

    public const string Disagree = "the readings do not agree";

    /// <summary>
    /// What several readings of one picture say together: certain only when one is, its digits are clear or others see the same amount and number, and none is sure of something else. The best one
    /// becomes the first of the list. first: what the first one says.
    /// </summary>
    public static ReadResult Judge(List<ReceiptPage> readings, ReadResult first, Func<ReceiptPage, ReadResult> read)
    {
        var all = readings.Select((p, i) => (Page: p, Says: i == 0 ? first : read(p))).ToList();
        // (One with the printed number goes before one that had to make a mark.)
        int at = all.FindIndex(x => x.Says.Certain && !x.Says.InvoiceMade);
        if (at < 0) at = all.FindIndex(x => x.Says.Certain);
        if (at < 0)
        {
            // Nobody is certain alone, but the sums prove the total for two readers, and both see the same number under the same label.
            foreach (var x in all.Where(x => Agreed(x.Says)))
                if (all.Any(y => y.Page != x.Page && Agreed(y.Says) && y.Says.Total == x.Says.Total && y.Says.InvoiceNo == x.Says.InvoiceNo)
                    && !all.Any(y => y.Says.Kind is PaperKind.Refund or PaperKind.PreBill || y.Says.Old || y.Says.TotalCertain && y.Says.Total != x.Says.Total))
                {
                    readings.Remove(x.Page);
                    readings.Insert(0, x.Page);
                    return Numbered(x.Says, x.Says.InvoiceNo!);
                }
            return first;
        }
        static bool Agreed(ReadResult r) => r.Kind == PaperKind.Sale && r.TotalCertain && !r.Old && !r.InvoiceMade && !r.InvoiceCertain && r.InvoiceNo is { } no && Plain(no) && r.InvoiceWhy == NumberReader.Once;
        var best = all[at];
        readings.Remove(best.Page);
        readings.Insert(0, best.Page);
        var others = all.Where((_, i) => i != at).Select(x => x.Says).ToList();
        bool made = best.Says.InvoiceMade;
        // (One reader saw «مرتجع» where the best one saw nothing: no sale.)
        bool Against(ReadResult r) => r.Kind is PaperKind.Refund or PaperKind.PreBill || r.TotalCertain && r.Total != best.Says.Total
            || r.InvoiceCertain && r.InvoiceNo != best.Says.InvoiceNo && !(NumberReader.OwnNames && (r.InvoiceMade || made));
        // Two sums of the paper give the total: then another reading that sees the same amount and one that sees the same number are enough,
        // they need not prove it by themselves. One sum («1 x 9000 = 9000», a zero lost twice) is not: two readings lose the same digit.
        bool backed = best.Says.Clear || others.Any(r => r.Certain) || best.Says.Solid >= 2 && others.Any(r => r.Total == best.Says.Total) && (made ? others.All(r => r.InvoiceMade || r.InvoiceNo == null) : others.Any(r => r.InvoiceNo == best.Says.InvoiceNo));
        // Every reader has had its say and none is sure of anything else: the paper's own proof stands.
        backed |= best.Page.Done && (made || best.Says.InvoiceSure);
        if (backed && !others.Any(Against)) return made && best.Says.Printed is { } printed && Plain(printed) && others.Any(r => r.Printed == printed) && others.All(r => r.Printed == printed) ? Numbered(best.Says, printed) : best.Says;
        return new ReadResult
        {
            Kind = best.Says.Kind, Total = best.Says.Total, TotalRow = best.Says.TotalRow, InvoiceNo = best.Says.InvoiceNo, InvoiceRow = best.Says.InvoiceRow,
            InvoiceMade = best.Says.InvoiceMade, PrintedTime = best.Says.PrintedTime, TotalWhy = Disagree, InvoiceWhy = Disagree, Name = best.Says.Name, Currency = best.Says.Currency,
        };
    }

    static bool Plain(string no) => no.Count(char.IsDigit) >= 4 && PlainRx.IsMatch(no);

    /// <summary>The sale by its printed number: every reader saw the same one under its label.</summary>
    static ReadResult Numbered(ReadResult r, string number) => new()
    {
        Kind = r.Kind, Total = r.Total, TotalCertain = true, TotalWhy = r.TotalWhy, TotalRow = r.TotalRow, InvoiceNo = number, InvoiceCertain = true,
        InvoiceWhy = "label, two readers see the same", InvoiceRow = r.InvoiceRow, PrintedTime = r.PrintedTime, Solid = r.Solid, Clear = r.Clear, Name = r.Name, Currency = r.Currency,
    };

    /// <summary>The page as the OCR read it. k: how much larger its picture was than the receipt's.</summary>
    public static ReceiptPage Of(IReadOnlyList<OcrLine> lines, double k, double width, IEnumerable<string>? codes = null) =>
        new(lines.SelectMany(l => Pieces(l, l.Words)).Select(p => Run(p, k)), "ocr", exact: false, width, codes);

    sealed class Piece { public string Text = ""; public double Left, Right, Top, Bottom; }

    static TextRun Run(Piece p, double k) => new(p.Text, p.Left / k, p.Top / k, Math.Max(1, p.Right - p.Left) / k, Math.Max(1, p.Bottom - p.Top) / k);

    static string Clean(string s) => OcrText.Clean(new[] { s }).FirstOrDefault() ?? "";

    /// <summary>The words of a line put together where only a space is between them; a line without its words stays whole.</summary>
    static IEnumerable<Piece> Pieces(OcrLine l, IReadOnlyList<OcrWord> words)
    {
        double h = Math.Max(1, l.Bottom - l.Top);
        if (l.Words.Count == 0)
        {
            string whole = Clean(l.Text);
            if (whole.Length > 0) yield return new Piece { Text = whole, Left = l.Left, Right = l.Right > l.Left ? l.Right : l.Left + whole.Length * h / 2, Top = l.Top, Bottom = l.Bottom };
            yield break;
        }
        var part = new List<OcrWord>();
        for (int i = 0; i <= words.Count; i++)
        {
            // Words come in reading order: from the right in an Arabic line.
            if (part.Count > 0 && (i == words.Count || Math.Max(words[i].Left - part[part.Count - 1].Right, part[part.Count - 1].Left - words[i].Right) > 0.8 * h))
            {
                string text = Clean(string.Join(" ", part.Select(w => w.Text)));
                if (text.Length > 0) yield return new Piece { Text = text, Left = part.Min(w => w.Left), Right = part.Max(w => w.Right), Top = l.Top, Bottom = l.Bottom };
                part.Clear();
            }
            if (i < words.Count) part.Add(words[i]);
        }
    }

    static bool HasDigit(string s) => s.Any(c => c is >= '0' and <= '9');
    static bool HasLatin(string s) => s.Any(c => c < 0x250 && char.IsLetter(c));

    /// <summary>
    /// The same page with every number read again: in each row the words without a digit are blanked, and what ink is left,
    /// piece by piece, is read as digits only. Null when it cannot be done (the OCR gives no words, or the digits are Arabic).
    /// </summary>
    /// <param name="image">The receipt; the lines were read on it k times larger.</param>
    /// <param name="scale">How much larger each piece is read.</param>
    public static async Task<ReceiptPage?> NumbersAgainAsync(IOcr ocr, MonoBitmap image, IReadOnlyList<OcrLine> lines, int k, int scale, IEnumerable<string>? codes = null)
    {
        if (lines.Count == 0 || lines.Any(l => l.Words.Count == 0 || l.Text.Any(c => c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9'))) return null;
        var pieces = new List<Piece>();
        foreach (var row in Rows(lines))
        {
            int top = row.Min(l => l.Top) / k, bottom = Math.Min(image.Height - 1, row.Max(l => l.Bottom) / k), h = bottom - top;
            if (h < 5) continue;
            foreach (var l in row) pieces.AddRange(Pieces(l, l.Words.Where(w => !HasDigit(w.Text) && w.Text.Any(char.IsLetter)).ToList()));
            var letters = row.SelectMany(l => l.Words).Where(w => !HasDigit(w.Text) && w.Text.Any(char.IsLetter)).ToList();
            var mixed = row.SelectMany(l => l.Words).Where(w => HasDigit(w.Text) && HasLatin(w.Text)).ToList();
            var strip = Strip(image, top, bottom, letters.Select(w => (w.Left / k - 1, w.Right / k + 1)));
            foreach (var (left, right) in Ink(strip, Math.Max(3, h / 2)))
            {
                bool code = mixed.Any(w => w.Left / k < right && w.Right / k > left);
                int margin = Math.Max(4, h / 2);
                var read = await ocr.ReadLineAsync(strip.Crop(left, 0, right, strip.Height - 1, margin).Scale(scale), code ? CodeChars : NumberChars).ConfigureAwait(false);
                string text = Clean(read ?? "");
                if (HasDigit(text)) pieces.Add(new Piece { Text = text, Left = left * k, Right = (right + 1) * k, Top = row.Min(l => l.Top), Bottom = row.Max(l => l.Bottom) });
            }
        }
        return new ReceiptPage(pieces.Select(p => Run(p, k)), "ocr", exact: false, image.Width, codes);
    }

    /// <summary>The OCR's lines by printed row: it often reads a receipt's labels and its amounts as two columns.</summary>
    static List<List<OcrLine>> Rows(IReadOnlyList<OcrLine> lines)
    {
        var rows = new List<List<OcrLine>>();
        foreach (var l in lines.OrderBy(l => l.Top + l.Bottom))
        {
            var last = rows.LastOrDefault();
            if (last != null && Math.Min(last.Max(x => x.Bottom), l.Bottom) - Math.Max(last.Min(x => x.Top), l.Top) > 0.5 * Math.Min(l.Bottom - l.Top, last.Max(x => x.Bottom) - last.Min(x => x.Top))) last.Add(l);
            else rows.Add(new List<OcrLine> { l });
        }
        return rows;
    }

    static MonoBitmap Strip(MonoBitmap image, int top, int bottom, IEnumerable<(int Left, int Right)> blank)
    {
        var s = image.Crop(0, Math.Max(0, top), image.Width - 1, bottom, 0);
        foreach (var (left, right) in blank)
            for (int y = 0; y < s.Height; y++)
                for (int x = Math.Max(0, left); x <= Math.Min(s.Width - 1, right); x++) s.Pixels[y * s.Width + x] = 0;
        return s;
    }

    /// <summary>The pieces of ink in a strip with at least gap empty columns between them; not a drawn line, nor specks.</summary>
    static IEnumerable<(int Left, int Right)> Ink(MonoBitmap s, int gap)
    {
        var column = new bool[s.Width];
        for (int y = 0; y < s.Height; y++) for (int x = 0; x < s.Width; x++) if (s.Pixels[y * s.Width + x] != 0) column[x] = true;
        for (int x = 0; x < s.Width; x++)
        {
            if (!column[x]) continue;
            int end = x;
            for (int i = x + 1; i < s.Width && i - end <= gap; i++) if (column[i]) end = i;
            int first = s.Height, last = -1;
            for (int y = 0; y < s.Height; y++) for (int i = x; i <= end; i++) if (s.Pixels[y * s.Width + i] != 0) { first = Math.Min(first, y); last = y; break; }
            if (last - first >= 0.35 * s.Height && end - x >= 2) yield return (x, end);
            x = end;
        }
    }
}
