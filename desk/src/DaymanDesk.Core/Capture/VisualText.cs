using System.Globalization;
using System.Text;

namespace DaymanDesk.Core;

/// <summary>One place in a printed row: a letter, a sign, or the space between two words.</summary>
internal readonly struct Unit
{
    public Unit(string text) { Text = text; Kind = KindOf(text); }
    public readonly string Text;
    public readonly UnitKind Kind;
    public static readonly Unit Space = new(" ");

    static UnitKind KindOf(string s)
    {
        if (s == " ") return UnitKind.Space;
        foreach (char c in s)
        {
            if (char.IsDigit(c) || c == '\uFFFD') return UnitKind.Digit;
            if (SpoolRows.IsRtl(c)) return UnitKind.Rtl;
            if (char.IsLetter(c) || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark) return UnitKind.Ltr;
        }
        return UnitKind.Sign;
    }
}

internal enum UnitKind { Ltr, Rtl, Digit, Sign, Space }

/// <summary>Between the order letters stand in on the paper (left to right) and the order they are read in.</summary>
internal static class VisualText
{
    /// <summary>The text of one printed piece, its units left to right. rowRtl: the whole row reads from the right.</summary>
    public static string Read(List<Unit> u, bool rowRtl)
    {
        int rtl = u.Count(x => x.Kind == UnitKind.Rtl), ltr = u.Count(x => x.Kind == UnitKind.Ltr);
        var sb = new StringBuilder();
        if (rtl > ltr || rtl == ltr && rowRtl) FromRight(u, 0, u.Count, sb);
        else
            // A Latin piece: each Arabic part inside it, with the numbers between its words, is read from its right.
            for (int i = 0; i < u.Count;)
            {
                if (u[i].Kind != UnitKind.Rtl) { sb.Append(u[i++].Text); continue; }
                int end = i + 1;
                for (int k = i + 1; k < u.Count && u[k].Kind != UnitKind.Ltr; k++) if (u[k].Kind == UnitKind.Rtl) end = k + 1;
                FromRight(u, i, end, sb);
                i = end;
            }
        return sb.ToString().Trim();
    }

    static void FromRight(List<Unit> u, int from, int to, StringBuilder sb)
    {
        for (int i = to; i > from;)
        {
            if (u[i - 1].Kind is UnitKind.Rtl or UnitKind.Space or UnitKind.Sign && !Signed(u, from, i - 1, to))
            {
                sb.Append(Mirror(u[--i].Text));
                continue;
            }
            // A number, a date or a Latin part: found by its right end, written as it stands.
            int start = StartOf(u, from, i);
            for (int k = start; k < i; k++) sb.Append(u[k].Text);
            i = start;
        }
    }

    // A sign, a currency or a percent that touches a number belongs to it, unless it stands between the number and an Arabic letter.
    static bool Signed(List<Unit> u, int from, int i, int to)
    {
        if (u[i].Kind != UnitKind.Sign || !IsMoneySign(u[i].Text)) return false;
        bool Number(int k) => k >= from && k < to && u[k].Kind == UnitKind.Digit;
        bool Letter(int k) => k >= from && k < to && u[k].Kind == UnitKind.Rtl;
        return Number(i - 1) && !Letter(i + 1) || Number(i + 1) && !Letter(i - 1);
    }

    static bool IsMoneySign(string s) => s is "+" or "-" or "\u2212" or "%" or "\u066A" or "#" or "(" or ")" or "\u00B1" || s.Length == 1 && char.GetUnicodeCategory(s[0]) == UnicodeCategory.CurrencySymbol;

    static int StartOf(List<Unit> u, int from, int end)
    {
        // Walk left over everything written left to right.
        int start = end - 1;
        for (int i = end - 2; i >= from; i--)
        {
            var k = u[i].Kind;
            if (k == UnitKind.Rtl) break;
            if (k is UnitKind.Ltr or UnitKind.Digit)
            {
                bool gap = false;
                for (int j = i + 1; j < start; j++) gap |= u[j].Kind == UnitKind.Space;
                // Two numbers with a space between are two numbers, the right one first, unless Latin words hold them together
                // or they are the groups of one («12 500,000»).
                if (gap && !(k == UnitKind.Ltr || Left(u, from, i) || u[start].Kind == UnitKind.Ltr || Group(u, from, i, start, end))) break;
                start = i;
            }
        }
        // The sign that touches its left end.
        while (start > from && u[start].Kind != UnitKind.Sign && Signed(u, from, start - 1, end)) start--;
        return start;
    }

    // Latin letters stand to the left of this number in the same Latin part.
    static bool Left(List<Unit> u, int from, int i)
    {
        for (int end = Math.Max(from, i - 200); i >= end && u[i].Kind != UnitKind.Rtl; i--) if (u[i].Kind == UnitKind.Ltr) return true;
        return false;
    }

    // One to three digits, one space, three digits: a number written in groups.
    static bool Group(List<Unit> u, int from, int i, int start, int end)
    {
        if (start != i + 2) return false;
        int left = 0, right = 0;
        while (i - left >= from && u[i - left].Kind == UnitKind.Digit) left++;
        while (start + right < end && u[start + right].Kind == UnitKind.Digit) right++;
        return left is >= 1 and <= 3 && right == 3 && (i - left < from || u[i - left].Kind is UnitKind.Space or UnitKind.Rtl);
    }

    /// <summary>In a part read from the right a bracket is drawn turned.</summary>
    public static string Mirror(string s) => s switch { "(" => ")", ")" => "(", "[" => "]", "]" => "[", "{" => "}", "}" => "{", "<" => ">", ">" => "<", "«" => "»", "»" => "«", _ => s };

    /// <summary>
    /// The order Windows puts a string in when the job holds it in reading order: for each place from the left, the index of its
    /// character. The bidirectional rules (UAX 9) without embeddings, which receipts do not use. An odd level: read from the right.
    /// </summary>
    public static int[] Order(string s, bool rtl, out int[] level)
    {
        int n = s.Length, floor = rtl ? 1 : 0;
        var c = new char[n]; // L R A(rabic letter) E(uropean digit) N(Arabic digit) S(ign) T(erminator) C(ommon separator) O(ther) M(ark)
        for (int i = 0; i < n; i++) c[i] = Class(s[i]);
        char start = rtl ? 'R' : 'L', strong = start;
        for (int i = 0; i < n; i++)
        {
            if (c[i] == 'M') c[i] = i == 0 ? start : c[i - 1];
            if (c[i] is 'L' or 'R' or 'A') strong = c[i];
            else if (c[i] == 'E' && strong == 'A') c[i] = 'N';
        }
        for (int i = 0; i < n; i++) if (c[i] == 'A') c[i] = 'R';
        for (int i = 1; i + 1 < n; i++)
            if (c[i] == 'S' && c[i - 1] == 'E' && c[i + 1] == 'E') c[i] = 'E';
            else if (c[i] == 'C' && c[i - 1] == c[i + 1] && c[i - 1] is 'E' or 'N') c[i] = c[i - 1];
        for (int i = 0; i < n; i++)
            if (c[i] == 'T')
            {
                int end = i;
                while (end < n && c[end] == 'T') end++;
                bool number = i > 0 && c[i - 1] == 'E' || end < n && c[end] == 'E';
                for (; i < end; i++) c[i] = number ? 'E' : 'O';
                i--;
            }
        strong = start;
        for (int i = 0; i < n; i++)
        {
            if (c[i] is 'S' or 'C') c[i] = 'O';
            if (c[i] is 'L' or 'R') strong = c[i];
            else if (c[i] == 'E' && strong == 'L') c[i] = 'L';
        }
        for (int i = 0; i < n; i++)
            if (c[i] == 'O')
            {
                int end = i;
                while (end < n && c[end] == 'O') end++;
                char a = i == 0 ? start : c[i - 1] == 'L' ? 'L' : 'R', b = end == n ? start : c[end] == 'L' ? 'L' : 'R';
                for (; i < end; i++) c[i] = a == b ? a : start;
                i--;
            }
        level = new int[n];
        for (int i = 0; i < n; i++) level[i] = c[i] == 'R' ? 1 : c[i] == 'L' ? (rtl ? 2 : 0) : 2;
        for (int i = n - 1; i >= 0 && s[i] == ' '; i--) level[i] = floor;
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        for (int l = 2; l >= 1; l--)
            for (int i = 0; i < n; i++)
            {
                if (level[i] < l) continue;
                int end = i;
                while (end < n && level[end] >= l) end++;
                Array.Reverse(order, i, end - i);
                i = end;
            }
        return order;
    }

    static char Class(char c)
    {
        if (c >= '\u0660' && c <= '\u0669' || c == '\u066B' || c == '\u066C') return 'N';
        if (char.IsDigit(c)) return c < 0x700 ? 'E' : 'L';
        if (c is >= '\u0600' and <= '\u08FF' or >= '\uFB50' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC') return CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark ? 'M' : 'A';
        if (c is >= '\u0590' and <= '\u05FF' or >= '\uFB1D' and <= '\uFB4F') return 'R';
        if (c is '+' or '-' or '\u2212') return 'S';
        if (c is '.' or ',' or ':' or '/' or '\u00A0') return 'C';
        if (c is '#' or '%' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol) return 'T';
        if (char.IsLetter(c)) return 'L';
        return 'O';
    }
}
