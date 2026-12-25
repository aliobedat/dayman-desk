using System.Text;

namespace DaymanDesk.Core;

/// <summary>
/// Undoes what a print path does to letters: Arabic stored in the order it stands on the paper (backwards), Arabic or
/// Cyrillic of one code page shown in another («ÇáãÌãæÚ», «Ø§Ù„Ù…Ø¬Ù…ÙˆØ¹»). Digits are never touched.
/// </summary>
internal static class TextRepair
{
    /// <summary>The repairs worth trying on this page; the one that gives the most words of the lexicon is kept.</summary>
    public static IEnumerable<Func<string, string>> For(ReceiptPage page)
    {
        int rtl = 0, high = 0, letters = 0;
        foreach (var r in page.Runs)
            foreach (char c in r.Text)
            {
                if (IsRtl(c)) rtl++;
                else if (c >= 0x80 && (c <= 0xFF || c > 0x2000 && c < 0x2130 || c is >= '\u0152' and <= '\u0192' or '\u02C6' or '\u02DC')) high++;
                if (char.IsLetter(c)) letters++;
            }
        if (rtl >= 8) yield return Flip;
        if (high < 6 || high * 4 < letters) yield break;
        foreach (int cp in new[] { ReceiptAnalyzer.Utf8, ReceiptAnalyzer.Cp1256, 1251 }) yield return s => Recode(s, cp);
    }

    static bool IsRtl(char c) => c is >= '\u0590' and <= '\u08FF' and not (>= '٠' and <= '٩') and not (>= '۰' and <= '۹') and not '٫' and not '٬' or >= '\uFB1D' and <= '\uFEFC';

    /// <summary>The whole piece from its end, then each stretch without Arabic letters (numbers, Latin words) put right again.</summary>
    public static string Flip(string s)
    {
        if (!s.Any(IsRtl)) return s;
        var a = s.ToCharArray();
        Array.Reverse(a);
        for (int i = 0; i < a.Length; i++)
        {
            if (IsRtl(a[i]) || a[i] == ' ') continue;
            int j = i;
            while (j < a.Length && !IsRtl(a[j]) && !(a[j] == ' ' && !(j + 1 < a.Length && a[j + 1] < 0x250 && char.IsLetter(a[j + 1]) && char.IsLetter(a[j - 1])))) j++;
            Array.Reverse(a, i, j - i);
            i = j;
        }
        return new string(a);
    }

    static string Recode(string s, int cp)
    {
        if (s.All(c => c < 0x80)) return s;
        byte[] b = ReceiptAnalyzer.GetDecoder(1252).GetBytes(s);
        return ReceiptAnalyzer.GetDecoder(cp).GetString(b);
    }
}
