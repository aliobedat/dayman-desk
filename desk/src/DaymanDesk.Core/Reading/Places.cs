namespace DaymanDesk.Core;

/// <summary>Where the total stands on one printer's papers, by the static text of its row and of the row above.</summary>
internal static class Places
{
    const int Most = 12;

    /// <summary>
    /// How far a place is believed without any arithmetic: the owner showed it and no paper said otherwise (3), it held the
    /// proven total on two papers and was not wrong since (2), or it was the best guess on six papers in a row (1).
    /// </summary>
    public static int Trust(LearnedPlace p) => p.Taught && p.Losses == 0 ? 3 : p.Wins >= 2 && p.Losses * 5 <= p.Wins ? 2 : p.Guesses >= 6 && p.Losses == 0 ? 1 : 0;

    /// <summary>The text of a row tells it («IRR» beside an amount does not).</summary>
    public static bool Worded(string key) => key.Split(' ').Any(w => w.Count(char.IsLetter) >= 2 && !Lexicon.IsCurrency(w));

    /// <summary>The amount at the place this shop's papers were seen to hold the total, null when none of the places is on this paper.</summary>
    public static (Amount amount, LearnedPlace place)? Find(Sheet s, ReaderMemory memory)
    {
        (Amount amount, LearnedPlace place)? best = null;
        foreach (var p in memory.Totals)
        {
            if (At(s, p) is not { } a || !SameLayout(s, p)) continue;
            // A «TOTAL» that loses whenever a «NET» is printed too: the one that never lost stands.
            if (best is { } b && Order(b.place, p) <= 0) continue;
            best = (a, p);
        }
        return best;
    }

    static int Order(LearnedPlace a, LearnedPlace b)
    {
        if (Trust(a) != Trust(b)) return Trust(b).CompareTo(Trust(a));
        double x = (double)a.Losses / (a.Wins + a.Losses + 1), y = (double)b.Losses / (b.Wins + b.Losses + 1);
        return Math.Abs(x - y) > 0.05 ? x.CompareTo(y) : b.Wins.CompareTo(a.Wins);
    }

    /// <summary>Half of the static rows of the paper it was learned on are here too; of those common to several papers, two thirds.</summary>
    static bool SameLayout(Sheet s, LearnedPlace p)
    {
        if (p.Layout.Length == 0) return true;
        var here = new HashSet<string>(Marks(s));
        var there = p.Layout.Split(' ');
        int both = there.Count(here.Contains);
        return !s.Exact || (p.Wins + p.Guesses >= 2 ? both * 3 >= there.Length * 2 : both * 2 >= there.Length);
    }

    /// <summary>How much of a known sale's rows this paper has too (of the two sales that are known best), 1 when none is known yet.</summary>
    public static double Alike(Sheet s, ReaderMemory memory)
    {
        var known = memory.Totals.Where(p => p.Layout.Length > 0 && (p.Taught || p.Wins >= 2)).Select(p => p.Layout.Split(' ')).OrderByDescending(l => l.Length).ToList();
        if (known.Count == 0) return 1;
        var here = new HashSet<string>(Marks(s));
        return known.Where(l => l.Length * 2 >= known[0].Length).Max(l => (double)l.Count(here.Contains) / l.Length);
    }

    /// <summary>The rows whose text is the same on every paper (letters without a price), each as four letters and digits.</summary>
    static IEnumerable<string> Marks(Sheet s)
    {
        foreach (var row in s.Rows)
        {
            if (row.Static.Length < 3 || s.ByRow[row.Index].Any(a => a.Role == Role.None) || row.Index >= s.FirstItem && row.Index <= s.ItemsEnd && s.FirstItem >= 0) continue;
            yield return Mark(row.Static);
        }
    }

    static string Mark(string text)
    {
        uint h = 2166136261;
        foreach (char c in text) { h ^= c; h *= 16777619; }
        return (h % 1679616).ToString("x", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>How much of a design's rows this paper has.</summary>
    public static double Alike(Sheet s, string layout)
    {
        var there = layout.Split(' ');
        var here = new HashSet<string>(Marks(s));
        return there.Length == 0 ? 0 : (double)there.Count(here.Contains) / there.Length;
    }

    /// <summary>
    /// A row above the items that says no word of receipts («مطعم الندى», not «فاتورة ضريبية» or «Tel») stands on the known papers
    /// too: the shop's name or its address.
    /// </summary>
    public static bool SameName(Sheet s, ReaderMemory memory)
    {
        var known = new HashSet<string>(memory.Totals.Where(p => p.Taught || p.Wins >= 2).SelectMany(p => p.Layout.Split(' ')));
        int head = s.FirstItem >= 0 ? s.FirstItem : s.Rows.Count / 3;
        for (int r = 0; r < head && r < s.Rows.Count; r++)
        {
            var row = s.Rows[r];
            if (row.Static.Count(char.IsLetter) < 5 || !known.Contains(Mark(row.Static))) continue;
            var own = Enumerable.Range(0, row.Tokens.Count).Where(i => row.Tokens[i].Kind == TokenKind.Word && row.Tokens[i].Canon.Length >= 3 && !s.Hits[r].Any(h => h.From <= i && i <= h.To));
            if (own.Any()) return true;
        }
        return false;
    }

    /// <summary>The place of this paper's proven total, known from now on as one that three sales had.</summary>
    public static bool Adopt(Sheet s, ReaderMemory memory, TotalFound total)
    {
        if (total.SheetRow < 0) return false;
        Learn(s, memory, total.Value, total.SheetRow);
        foreach (var p in memory.Totals)
            if (At(s, p) is { } a && a.Row == total.SheetRow && Alike(s, p.Layout) >= 0.6) { p.Wins = Math.Max(p.Wins, 2); return true; }
        return false;
    }

    public static string LayoutOf(Sheet s) => string.Join(" ", Marks(s).Distinct().Take(16));

    /// <summary>What the paper has in common with those before: the names of its items fall out.</summary>
    static string LayoutOf(Sheet s, LearnedPlace p) => Common(s, p.Layout);

    public static string Common(Sheet s, string layout)
    {
        var here = new HashSet<string>(Marks(s));
        var both = layout.Split(' ').Where(here.Contains).ToList();
        return both.Count >= 2 ? string.Join(" ", both) : LayoutOf(s);
    }

    /// <summary>A paper that proves nothing: the place of the best guess, which counts when it goes on being it.</summary>
    public static void Guess(Sheet s, ReaderMemory memory, long value, int row)
    {
        LearnedPlace? mine = null;
        foreach (var p in memory.Totals)
        {
            if (At(s, p) is not { } a) continue;
            if (a.Units != value) { p.Guesses = 0; continue; }
            if (mine == null || a.Row == row) mine = p;
        }
        if (mine == null) memory.Totals.Add(mine = New(s, row, value));
        decimal amount = value / 1000m;
        if (mine.Last != amount) mine.Guesses = Math.Min(mine.Guesses + 1, 50);
        mine.Last = amount;
        mine.Idle = 0;
        mine.Layout = LayoutOf(s, mine);
        Trim(memory);
    }

    static LearnedPlace New(Sheet s, int row, long value) => new()
    {
        Nth = NthOf(s, row, value), Key = s.Rows[row].Static, Above = AboveOf(s, row), Below = BelowOf(s, row), FromEnd = s.Rows.Count - 1 - row,
        Turn = Enumerable.Range(row + 1, s.Rows.Count - 1 - row).Count(r => s.ByRow[r].Count > 0 && s.Rows[r].Static == s.Rows[row].Static), Tail = TailOf(s, row),
    };

    /// <summary>How many rows with money stand under this one.</summary>
    static int TailOf(Sheet s, int row) => Enumerable.Range(row + 1, s.Rows.Count - 1 - row).Count(r => s.ByRow[r].Count > 0);

    static void Trim(ReaderMemory memory)
    {
        while (memory.Totals.Count > Most) memory.Totals.Remove(memory.Totals.OrderBy(p => p.Taught ? 1 : 0).ThenByDescending(p => p.Idle).First());
    }

    public static Amount? At(Sheet s, LearnedPlace p)
    {
        bool words = Worded(p.Key);
        var rows = new List<int>();
        for (int r = 0; r < s.Rows.Count; r++) if (Pick(s, r, p.Taught, p.Nth) != null && Same(s, s.Rows[r].Static, p.Key)) rows.Add(r);
        if (rows.Count == 0) return null;
        var all = rows;
        int FromEnd(int r) => s.Rows.Count - 1 - r;
        // A row of numbers only is told by the rows around it; without words there too, by how far from the end it stands. A row
        // of lost letters («???????: 5.600») by its shape, when no other row has it.
        if (!words && !(rows.Count == 1 && p.Key.Count(c => c != ' ' && c != '9') >= 4))
        {
            rows = rows.Where(r => p.Above.Length > 0 ? Same(s, AboveOf(s, r), p.Above) : FromEnd(r) == p.FromEnd && Same(s, BelowOf(s, r), p.Below)).ToList();
            // Under the items, whose names change: by the amounts that stand below it.
            if (rows.Count == 0 && p.Tail is { } tail) rows = all.Where(r => TailOf(s, r) == tail).ToList();
        }
        else if (rows.Count > 1 && rows.Any(r => Same(s, AboveOf(s, r), p.Above))) rows = rows.Where(r => Same(s, AboveOf(s, r), p.Above)).ToList();
        if (rows.Count == 0) return null;
        return Pick(s, rows.OrderBy(r => Math.Abs(all.Count - 1 - all.IndexOf(r) - p.Turn)).ThenBy(r => Math.Abs(FromEnd(r) - p.FromEnd)).First(), p.Taught, p.Nth);
    }

    /// <summary>The amounts a row may give. One in brackets, or with more of the label after it, is a remark when another stands alone.</summary>
    static List<Amount> Of(Sheet s, int r)
    {
        var l = s.ByRow[r].Where(a => a.Units > 0 && !a.Negative).ToList();
        if (l.Count < 2) return l;
        var t = s.Rows[r].Tokens;
        var alone = l.Where(a => !a.Token.Remark && !(t.Take(a.At).Any(Label) && t.Skip(a.At + 1).Any(Label))).ToList();
        return alone.Count > 0 ? alone : l;
        static bool Label(Token x) => x.Kind == TokenKind.Word && x.Canon.Length > 1 && !Lexicon.IsCurrency(x.Text);
    }

    /// <summary>How many amounts of the row stand after this value.</summary>
    static int NthOf(Sheet s, int r, long value)
    {
        var l = Of(s, r);
        int i = l.FindLastIndex(a => a.Units == value);
        return i < 0 ? -1 : l.Count - 1 - i;
    }

    /// <summary>The amount a total's row gives: the nth from its end; for a new place the one its total word names, else the last.</summary>
    public static Amount? Pick(Sheet s, int r, bool any = false, int nth = -1)
    {
        var l = Of(s, r);
        if (s.Costs(r) is { } costs) return costs;
        if (nth > 0 && nth < l.Count) return l[l.Count - 1 - nth];
        if (nth == 0 && l.Count > 0) return l[l.Count - 1];
        if (l.Count == 0 && any) l = s.Numbers[r].Where(a => a.Units > 0 && !a.Negative && !a.Token.Unit).ToList();
        return l.Count == 0 ? null : l.FirstOrDefault(a => a.Role is Role.Grand) ?? l.FirstOrDefault(a => a.Role is Role.Total && !a.Borrowed) ?? l[l.Count - 1];
    }

    public static string AboveOf(Sheet s, int r)
    {
        for (int i = r - 1; i >= 0 && i >= r - 3; i--) if (s.Rows[i].Static.Count(char.IsLetter) >= 2) return s.Rows[i].Static;
        return "";
    }

    static string BelowOf(Sheet s, int r) => r + 1 < s.Rows.Count ? s.Rows[r + 1].Static : "";

    /// <summary>A trusted place that holds a negative amount on this paper, or a zero: no sale.</summary>
    public static bool Negative(Sheet s, ReaderMemory memory) =>
        memory.Totals.Any(p => Trust(p) >= 2 && Worded(p.Key) && s.Rows.Any(r => Same(s, r.Static, p.Key) && s.ByRow[r.Index].Any(a => a.Negative) && !s.ByRow[r.Index].Any(a => !a.Negative && a.Units > 0)));

    /// <summary>The amount the owner means by pointing at a row: the one he was shown, else as for any total's row.</summary>
    public static Amount? Shown(Sheet s, int r, decimal? value) =>
        value is { } v && s.ByRow[r].LastOrDefault(a => a.Value == v) is { } a0 ? a0 : Pick(s, r, true);

    /// <summary>The same static text; read by OCR, one letter in six may differ.</summary>
    public static bool Same(Sheet s, string a, string b) => a == b || !s.Exact && a.Length >= 5 && Distance(a, b, a.Length / 6 + 1) <= a.Length / 6 + 1;

    internal static int Distance(string a, string b, int max)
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

    /// <summary>The same amount stands on another row below the items.</summary>
    static bool Twin(Sheet s, Amount a) => s.Amounts.Any(b => b.Money && b.Units == a.Units && b.Row != a.Row && b.Row > s.ItemsEnd);

    /// <summary>A paper whose own arithmetic proved its total: the places on it win or lose, a new one is added.</summary>
    public static void Learn(Sheet s, ReaderMemory memory, long value, int row, bool taught = false)
    {
        bool known = false;
        foreach (var p in memory.Totals.ToList())
        {
            if (At(s, p) is not { } a) { p.Idle++; continue; }
            p.Idle = 0;
            if (a.Units == value) { p.Twin &= Twin(s, a); p.Wins = Math.Min(p.Wins + 1, 50); p.FromEnd = s.Rows.Count - 1 - a.Row; p.Layout = LayoutOf(s, p); if (a.Row == row) known = true; }
            else { p.Losses++; if (p.Losses >= 3 && p.Losses > p.Wins || taught) memory.Totals.Remove(p); }
        }
        if (!known)
        {
            var p = New(s, row, value);
            (p.Wins, p.Taught, p.Layout, p.Twin) = (1, taught, LayoutOf(s), At(s, p) is { } a && Twin(s, a));
            memory.Totals.Add(p);
        }
        else if (taught) foreach (var p in memory.Totals.Where(p => At(s, p)?.Row == row)) p.Taught = true;
        Trim(memory);
    }
}
