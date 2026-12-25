namespace DaymanDesk.Core;

/// <summary>Where the total stands on one printer's papers, by the static text of its row and of the row above.</summary>
internal static class Places
{
    const int Most = 12;

    /// <summary>The amount at the place this shop's papers were seen to hold the total, null when none of the places is on this paper.</summary>
    public static (Amount amount, LearnedPlace place)? Find(Sheet s, ReaderMemory memory)
    {
        (Amount amount, LearnedPlace place)? best = null;
        foreach (var p in memory.Totals)
        {
            if (At(s, p) is not { } a) continue;
            // A «TOTAL» that loses whenever a «NET» is printed too: the one that never lost stands.
            if (best is { } b && Order(b.place, p) <= 0) continue;
            best = (a, p);
        }
        return best;
    }

    static int Order(LearnedPlace a, LearnedPlace b)
    {
        if (a.Taught != b.Taught) return a.Taught ? -1 : 1;
        double x = (double)a.Losses / (a.Wins + a.Losses + 1), y = (double)b.Losses / (b.Wins + b.Losses + 1);
        return Math.Abs(x - y) > 0.05 ? x.CompareTo(y) : b.Wins.CompareTo(a.Wins);
    }

    public static Amount? At(Sheet s, LearnedPlace p)
    {
        bool words = p.Key.Count(char.IsLetter) >= 2;
        var rows = new List<int>();
        for (int r = 0; r < s.Rows.Count; r++) if (Pick(s, r, p.Taught) != null && Same(s, s.Rows[r].Static, p.Key)) rows.Add(r);
        if (rows.Count == 0) return null;
        int FromEnd(int r) => s.Rows.Count - 1 - r;
        // A row of numbers only is told by the row above it, or by how far from the end it stands; a row of lost letters
        // («???????: 5.600») by its shape, when no other row has it.
        if (!words && !(rows.Count == 1 && p.Key.Count(c => c != ' ' && c != '9') >= 4)) rows = rows.Where(r => p.Above.Length > 0 && Same(s, AboveOf(s, r), p.Above) || FromEnd(r) == p.FromEnd).ToList();
        else if (rows.Count > 1 && rows.Any(r => Same(s, AboveOf(s, r), p.Above))) rows = rows.Where(r => Same(s, AboveOf(s, r), p.Above)).ToList();
        if (rows.Count == 0) return null;
        return Pick(s, rows.OrderBy(r => Math.Abs(FromEnd(r) - p.FromEnd)).First(), p.Taught);
    }

    /// <summary>The amount a total's row gives: the one its total word names, else the last one.</summary>
    public static Amount? Pick(Sheet s, int r, bool any = false)
    {
        var l = s.ByRow[r].Where(a => a.Units > 0 && !a.Negative).ToList();
        if (l.Count == 0 && any) l = s.Amounts.Where(a => a.Row == r && a.Units > 0 && !a.Token.Unit).ToList();
        return l.Count == 0 ? null : l.FirstOrDefault(a => a.Role is Role.Grand) ?? l.FirstOrDefault(a => a.Role is Role.Total && !a.Borrowed) ?? l[l.Count - 1];
    }

    public static string AboveOf(Sheet s, int r)
    {
        for (int i = r - 1; i >= 0 && i >= r - 3; i--) if (s.Rows[i].Static.Count(char.IsLetter) >= 2) return s.Rows[i].Static;
        return "";
    }

    /// <summary>The same static text; read by OCR, one letter in six may differ.</summary>
    public static bool Same(Sheet s, string a, string b) => a == b || !s.Exact && a.Length >= 5 && Distance(a, b, a.Length / 6 + 1) <= a.Length / 6 + 1;

    static int Distance(string a, string b, int max)
    {
        if (Math.Abs(a.Length - b.Length) > max) return max + 1;
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) prev[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++) cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>A paper whose own arithmetic proved its total: the places on it win or lose, a new one is added.</summary>
    public static void Learn(Sheet s, ReaderMemory memory, long value, int row, bool taught = false)
    {
        bool known = false;
        foreach (var p in memory.Totals.ToList())
        {
            if (At(s, p) is not { } a) { p.Idle++; continue; }
            p.Idle = 0;
            if (a.Units == value) { p.Wins = Math.Min(p.Wins + 1, 50); p.FromEnd = s.Rows.Count - 1 - a.Row; if (a.Row == row) known = true; }
            else { p.Losses++; if (p.Losses >= 3 && p.Losses > p.Wins || taught) memory.Totals.Remove(p); }
        }
        if (!known)
            memory.Totals.Add(new LearnedPlace { Key = s.Rows[row].Static, Above = AboveOf(s, row), FromEnd = s.Rows.Count - 1 - row, Wins = 1, Taught = taught });
        else if (taught) foreach (var p in memory.Totals.Where(p => At(s, p)?.Row == row)) p.Taught = true;
        while (memory.Totals.Count > Most) memory.Totals.Remove(memory.Totals.OrderBy(p => p.Taught ? 1 : 0).ThenByDescending(p => p.Idle).First());
    }
}
