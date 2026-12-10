using System.Text;

namespace DaymanDesk.Core;

/// <summary>Turns printed text into one comparable form: base Arabic letters, Latin digits, lower-case Latin.</summary>
public static class TextNormalizer
{
    public static string Normalize(string s, bool lower = true)
    {
        // NFKC folds Arabic presentation forms (CP864 prints those) to base letters and the
        // lam-alef ligatures to two letters.
        string k;
        try { k = s.Normalize(NormalizationForm.FormKC); }
        catch (ArgumentException)
        {
            // Some code pages decode bytes to non-characters that ICU refuses; drop them.
            var clean = new StringBuilder(s.Length);
            foreach (char ch in s) if (!char.IsSurrogate(ch) && ch != '\uFFFE' && ch != '\uFFFF' && !(ch >= '\uFDD0' && ch <= '\uFDEF')) clean.Append(ch);
            try { k = clean.ToString().Normalize(NormalizationForm.FormKC); }
            catch (ArgumentException) { k = clean.ToString(); }
        }
        var sb = new StringBuilder(k.Length);
        for (int i = 0; i < k.Length; i++)
        {
            char c = k[i];
            if (c >= '٠' && c <= '٩') c = (char)('0' + (c - '٠'));
            else if (c >= '۰' && c <= '۹') c = (char)('0' + (c - '۰'));
            else if (c == '٫') c = '.';          // Arabic decimal separator
            // WO-129: the Arabic thousands separator between digits is dropped when a decimal separator in the same number
            // proves it («١٬٢٥٠٫٥٠٠» is 1250.500). Alone («٢٬٧٥٠»: 2750, or 2.750 on a printer that uses it as the decimal
            // mark) it is kept as '٬', and ReceiptExtractor reads no amount from the line.
            else if (c == '٬' && i > 0 && i + 1 < k.Length && IsAnyDigit(k[i - 1]) && IsAnyDigit(k[i + 1]))
            {
                if (HasDecimalMark(k, i)) continue;
            }
            else if (c == '٬' || c == '،') c = ','; // Arabic thousands separator elsewhere, Arabic comma
            else if (c == ' ' || c == ' ') c = ' '; // WO-129: thin and narrow no-break spaces
            else if (c == '٪') c = '%';
            else if (c == 'أ' || c == 'إ' || c == 'آ' || c == 'ٱ') c = 'ا'; // alef forms
            else if (c == 'ى') c = 'ي';      // alef maqsura -> yeh
            else if (c == 'ة') c = 'ه';      // teh marbuta -> heh
            else if (c == 'ـ' || IsBidiMark(c)) continue; // tatweel; WO-105: RTL/LTR marks an OCR adds to some reads only
            else if (c >= 'ً' && c <= 'ْ') continue; // harakat
            else if (c == ' ') c = ' ';
            else if (lower) c = char.ToLowerInvariant(c);
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>WO-129: the number around position i (digits and separators) holds a decimal mark ('٫' or '.').</summary>
    static bool HasDecimalMark(string k, int i)
    {
        static bool Part(char c) => IsAnyDigit(c) || c == '٬' || c == '٫' || c == '.' || c == ',';
        int a = i, b = i;
        while (a > 0 && Part(k[a - 1])) a--;
        while (b + 1 < k.Length && Part(k[b + 1])) b++;
        for (int j = a; j <= b; j++) if (k[j] == '٫' || k[j] == '.') return true;
        return false;
    }

    static bool IsAnyDigit(char c) => (c >= '0' && c <= '9') || (c >= '٠' && c <= '٩') || (c >= '۰' && c <= '۹');

    /// <summary>Reverses a string by UTF-16 unit (enough for Arabic and Latin; no surrogates expected on receipts).</summary>
    public static string Reverse(string s)
    {
        var a = s.ToCharArray();
        Array.Reverse(a);
        return new string(a);
    }

    /// <summary>Invisible direction marks (LRM, RLM, ALM, embeddings, isolates).</summary>
    public static bool IsBidiMark(char c) =>
        c == '‎' || c == '‏' || c == '؜' || (c >= '‪' && c <= '‮') || (c >= '⁦' && c <= '⁩');

    public static bool IsArabicLetter(char c) =>
        (c >= 'ء' && c <= 'ي') || (c >= 'ﹰ' && c <= 'ﻼ') || (c >= 'ﭐ' && c <= '﷿');
}
