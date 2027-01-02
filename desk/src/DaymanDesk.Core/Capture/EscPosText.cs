namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the text of an ESC/POS job as the eye sees it on the paper. A printer sets its letters from left to right, so an
/// Arabic POS sends them turned (and often already shaped); one with an Arabic printer sends them in reading order. Every
/// character is put in its column and the rows are read back like any other paper.
/// </summary>
public static class EscPosText
{
    public static ReceiptPage ToPage(IReadOnlyList<string> lines, IReadOnlyList<string>? codes = null)
    {
        var page = Page(lines);
        return codes is { Count: > 0 } ? new ReceiptPage(page.Runs, page.Source, page.Exact, page.Width, codes) : page;
    }

    static ReceiptPage Page(IReadOnlyList<string> lines)
    {
        if (!lines.Any(l => l.Any(TextNormalizer.IsArabicLetter))) return ReceiptPage.FromLines(lines, "escpos");
        bool reading = InReadingOrder(lines);
        int wide = lines.Max(l => l.Length);
        const double step = 10, em = 17, row = 30;
        var chars = new List<PlacedChar>();
        for (int y = 0; y < lines.Count; y++)
        {
            string s = lines[y];
            // Written from the right by the printer itself: the line starts at the right edge of the paper.
            bool rtl = reading && s.Count(TextNormalizer.IsArabicLetter) > s.Count(c => c < 0x250 && char.IsLetter(c));
            if (rtl) s = s.PadRight(wide);
            int[]? order = reading ? VisualText.Order(s, rtl, out _) : null;
            for (int x = 0; x < s.Length; x++)
            {
                char c = s[order == null ? x : order[x]];
                if (c != ' ' && !char.IsControl(c)) chars.Add(new PlacedChar { Text = c.ToString(), X = x * step, Foot = (y + 1) * row, Width = step, Em = em });
            }
        }
        return PlacedChar.ToPage(chars, "escpos", exact: true, wide * step);
    }

    /// <summary>
    /// How the words are written: «ال» stands at a word's beginning, «ة» and «ى» at its end, and a shaped word begins with a
    /// beginning form. Turned words show the opposite, and every word leans one way by its letters. Nothing to go by: turned, as nearly every printer needs it.
    /// </summary>
    static bool InReadingOrder(IReadOnlyList<string> lines)
    {
        int reading = 0, turned = 0;
        foreach (var line in lines)
            for (int i = 0; i < line.Length; i++)
            {
                if (!TextNormalizer.IsArabicLetter(line[i])) continue;
                int end = i;
                while (end + 1 < line.Length && TextNormalizer.IsArabicLetter(line[end + 1])) end++;
                if (end > i)
                {
                    // A beginning or middle form cannot be a word's last letter.
                    if (JoinsOn(line[i])) reading++;
                    if (JoinsOn(line[end])) turned++;
                    string w = string.Concat(line.Substring(i, end - i + 1).Select(c => SpoolRows.Fold(c.ToString())));
                    if (w.Length >= 4 && w.StartsWith("ال", StringComparison.Ordinal)) reading++;
                    if (w.Length >= 4 && w.EndsWith("لا", StringComparison.Ordinal)) turned++;
                    if (w.Length > 0 && w[w.Length - 1] is ('ة' or 'ى')) reading++;
                    if (w.Length > 0 && w[0] is ('ة' or 'ى')) turned++;
                }
                i = end;
            }
        // (A short paper without one «ال» on it: by how its words begin and end.)
        // (Letters that come shaped were made for a printer that turns nothing. Plain ones are joined by the printer itself, which then turns them too.)
        bool shaped = lines.Any(l => l.Any(c => c is >= '\uFB50' and <= '\uFEFC'));
        return 2 * (reading - turned) + ArabicLook.Forward(lines) > (shaped ? 1 : -4);
    }

    /// <summary>A shaped letter that is joined to the one after it (its beginning or middle form).</summary>
    static bool JoinsOn(char c)
    {
        if (c is < '\uFE80' or > '\uFEF4') return false;
        string f = SpoolRows.Fold(c.ToString());
        int first = c;
        while (first > 0xFE80 && SpoolRows.Fold(((char)(first - 1)).ToString()) == f) first--;
        return c - first >= 2;
    }
}
