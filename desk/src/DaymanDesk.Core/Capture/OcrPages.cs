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

    /// <summary>The page as the OCR read it. k: how much larger its picture was than the receipt's.</summary>
    public static ReceiptPage Of(IReadOnlyList<OcrLine> lines, double k, double width) =>
        new(lines.SelectMany(l => Pieces(l, l.Words)).Select(p => Run(p, k)), "ocr", exact: false, width);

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
    public static async Task<ReceiptPage?> NumbersAgainAsync(IOcr ocr, MonoBitmap image, IReadOnlyList<OcrLine> lines, int k, int scale)
    {
        if (lines.Count == 0 || lines.Any(l => l.Words.Count == 0 || l.Text.Any(c => c is >= '\u0660' and <= '\u0669' or >= '\u06F0' and <= '\u06F9'))) return null;
        var pieces = new List<Piece>();
        foreach (var row in Rows(lines))
        {
            int top = row.Min(l => l.Top) / k, bottom = Math.Min(image.Height - 1, row.Max(l => l.Bottom) / k), h = bottom - top;
            if (h < 5) continue;
            foreach (var l in row) pieces.AddRange(Pieces(l, l.Words.Where(w => !HasDigit(w.Text) && w.Text.Any(char.IsLetter)).ToList()));
            var letters = row.SelectMany(l => l.Words).Where(w => !HasDigit(w.Text) && w.Text.Any(char.IsLetter)).ToList();
            var codes = row.SelectMany(l => l.Words).Where(w => HasDigit(w.Text) && HasLatin(w.Text)).ToList();
            var strip = Strip(image, top, bottom, letters.Select(w => (w.Left / k - 1, w.Right / k + 1)));
            foreach (var (left, right) in Ink(strip, Math.Max(3, h / 2)))
            {
                bool code = codes.Any(w => w.Left / k < right && w.Right / k > left);
                int margin = Math.Max(4, h / 2);
                var read = await ocr.ReadLineAsync(strip.Crop(left, 0, right, strip.Height - 1, margin).Scale(scale), code ? CodeChars : NumberChars).ConfigureAwait(false);
                string text = Clean(read ?? "");
                if (HasDigit(text)) pieces.Add(new Piece { Text = text, Left = left * k, Right = (right + 1) * k, Top = row.Min(l => l.Top), Bottom = row.Max(l => l.Bottom) });
            }
        }
        return new ReceiptPage(pieces.Select(p => Run(p, k)), "ocr", exact: false, image.Width);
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
