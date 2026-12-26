namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: a picture of a receipt as text with places, without a page OCR. A till's picture is drawn by a program: its lines are
/// straight, its letters are whole. So the ink itself gives the rows and the pieces between the gaps, and each piece is read alone
/// (PrintLetters): a total stays beside its label, and a letter that touches the next row does not spoil it.
/// </summary>
public static class PictureText
{
    /// <summary>One connected shape of ink.</summary>
    sealed class Spot
    {
        public int Left, Top, Right, Bottom, Ink;
        public List<(int Y, int From, int To)> Runs = new();
        public int High => Bottom - Top + 1;
        public int Wide => Right - Left + 1;
    }

    sealed class Row { public double Top, Bottom; public List<Spot> Spots = new(); }

    /// <summary>One piece of ink in a row, with room for how the row is high.</summary>
    public sealed class Piece
    {
        public int Left, Top, Right, Bottom, RowTop, RowBottom;
        public byte[] Ink = Array.Empty<byte>();
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
        public int Row;
    }

    /// <summary>A digit weaker than this in either look is a guess.</summary>
    public const float Least = 0.9f;

    /// <summary>
    /// The page as the letters say it; null without them. Every piece is looked at twice: with the room of its row, and alone, where
    /// it is a little larger. A number is sure when both looks give the same digits and signs, and every one of them clearly.
    /// </summary>
    public static ReceiptPage? Read(MonoBitmap image, PrintLetters? letters = null, IEnumerable<string>? codes = null)
    {
        letters ??= PrintLetters.Shipped;
        if (letters == null) return null;
        var runs = new List<TextRun>();
        foreach (var p in Pieces(image))
        {
            int row = p.RowBottom - p.RowTop + 1, above = Math.Max(0, p.Top - p.RowTop);
            var a = Look(letters, p, above, Math.Max(p.Height, (int)(0.75 * row)));
            string text = Logical(a.Text);
            bool sure = false;
            if (a.Text.Any(char.IsDigit))
            {
                var b = Look(letters, p, above, Math.Max(p.Height, row / 2));
                sure = Digits(a.Text) == Digits(b.Text) && Clear(a) && Clear(b);
                if (!sure && Weakest(b) > Weakest(a)) text = Logical(b.Text);
            }
            if (text.Length > 0) runs.Add(new TextRun(text, p.Left, p.RowTop, p.Width, Math.Max(1, row)) { Sure = sure });
        }
        return new ReceiptPage(runs, "ocr", exact: false, image.Width, codes);
    }

    static PrintLetters.Said Look(PrintLetters letters, Piece p, int above, int high)
    {
        int up = Math.Min(high - p.Height, above);
        var ink = new byte[p.Width * high];
        Array.Copy(p.Ink, 0, ink, up * p.Width, p.Ink.Length);
        return Spaced(letters.Read(ink, p.Width, high), p);
    }

    /// <summary>
    /// A space inside a number is told by the places of its digits, not by their looks: they stand at equal steps, and a thin «1»
    /// has white around it («872 1»). It is dropped where the step is a digit's own, and put where a step is much longer.
    /// </summary>
    static PrintLetters.Said Spaced(PrintLetters.Said s, Piece p)
    {
        var steps = new List<float>();
        for (int i = 1; i < s.Text.Length; i++) if (char.IsDigit(s.Text[i]) && char.IsDigit(s.Text[i - 1])) steps.Add(s.At[i] - s.At[i - 1]);
        if (steps.Count < 2) return s;
        steps.Sort();
        float step = steps[steps.Count / 2];
        var text = new System.Text.StringBuilder();
        List<float> sure = new(), at = new();
        void Put(char c, float p, float x) { text.Append(c); sure.Add(p); at.Add(x); }
        for (int i = 0; i < s.Text.Length; i++)
        {
            char c = s.Text[i];
            if (c == ' ' && i > 0 && i + 1 < s.Text.Length)
            {
                char a = s.Text[i - 1], b = s.Text[i + 1];
                bool code = char.IsDigit(a) && char.IsDigit(b) || a == '1' && b is >= 'A' and <= 'Z' || b == '1' && a is >= 'A' and <= 'Z';
                if (code && s.At[i + 1] - s.At[i - 1] < 1.3f * step) continue;
            }
            if (i > 0 && c != ' ' && s.Text[i - 1] is var last && last != ' ')
            {
                bool digits = char.IsDigit(c) && char.IsDigit(last), edge = char.IsDigit(c) != char.IsDigit(last) && char.IsLetterOrDigit(c) && char.IsLetterOrDigit(last);
                // «#23112 Cash»: white as wide as a space between a digit and a letter.
                if (digits && s.At[i] - s.At[i - 1] > 1.6f * step || edge && White(p, s.At[i - 1], s.At[i]) > (c is '1' or 'I' or 'l' || last is '1' or 'I' or 'l' ? 0.5 : 0.35) * step * 1.6 * p.Width)
                    Put(' ', s.Sure[i], (s.At[i] + s.At[i - 1]) / 2);
            }
            Put(c, s.Sure[i], s.At[i]);
        }
        return new PrintLetters.Said(text.ToString(), sure.ToArray(), at.ToArray());
    }

    /// <summary>The widest white, in dots, between two places of a piece.</summary>
    static int White(Piece p, float from, float to)
    {
        int most = 0, now = 0;
        for (int x = Math.Max(0, (int)(from * p.Width)); x < Math.Min(p.Width, (int)(to * p.Width) + 1); x++)
        {
            bool ink = false;
            for (int y = 0; y < p.Height && !ink; y++) ink = p.Ink[y * p.Width + x] != 0;
            now = ink ? 0 : now + 1;
            most = Math.Max(most, now);
        }
        return most;
    }

    static string Digits(string s) => new(s.Where(c => c != ' ').SkipWhile(c => !char.IsDigit(c)).ToArray());
    static bool Clear(PrintLetters.Said s) => Weakest(s) >= Least;
    /// <summary>The weakest of its digits, and of the signs and letters that touch one.</summary>
    static float Weakest(PrintLetters.Said s)
    {
        float least = 1;
        for (int i = 0; i < s.Text.Length; i++)
            if (char.IsDigit(s.Text[i]) || s.Text[i] != ' ' && (i > 0 && char.IsDigit(s.Text[i - 1]) || i + 1 < s.Text.Length && char.IsDigit(s.Text[i + 1]))) least = Math.Min(least, s.Sure[i]);
        return least;
    }

    static string Logical(string seen)
    {
        var units = seen.Trim().Select(c => new Unit(c.ToString())).ToList();
        return units.Count == 0 ? "" : VisualText.Read(units, rowRtl: units.Any(u => u.Kind == UnitKind.Rtl));
    }

    /// <summary>The pieces of the page, row by row, left to right.</summary>
    public static List<Piece> Pieces(MonoBitmap image)
    {
        var page = image.Despeckled().WithoutRules();
        var spots = Spots(page).Where(s => s.High <= 160 && !(s.High <= 3 && s.Wide > 60)).ToList();
        var pieces = new List<Piece>();
        if (spots.Count == 0) return pieces;
        var rows = Rows(spots);
        int number = 0;
        foreach (var row in rows)
        {
            int top = (int)row.Top, bottom = (int)row.Bottom, high = bottom - top + 1;
            var part = new List<Spot>();
            int right = 0;
            void Close()
            {
                if (part.Count > 0 && Of(part, top, bottom, number) is { } p) pieces.Add(p);
                part = new List<Spot>();
            }
            foreach (var s in WithoutLeaders(row.Spots, high))
            {
                if (part.Count > 0 && s.Left - right > 0.8 * high) Close();
                if (part.Count == 0) right = s.Right;
                part.Add(s);
                right = Math.Max(right, s.Right);
            }
            Close();
            number++;
        }
        return pieces;
    }

    /// <summary>The row's shapes from left to right, without the dots or dashes that only lead the eye from a label to its amount.</summary>
    static List<Spot> WithoutLeaders(List<Spot> spots, int high)
    {
        var all = spots.OrderBy(s => s.Left).ToList();
        var small = all.Where(s => s.High <= 0.35 * high && s.Wide <= 0.7 * high).ToList();
        var gone = new HashSet<Spot>();
        for (int i = 0; i + 5 < small.Count;)
        {
            int end = i + 1;
            double gap = small[i + 1].Left - small[i].Left;
            while (end < small.Count && Math.Abs(small[end].Left - small[end - 1].Left - gap) <= Math.Max(1.5, 0.25 * gap) && Math.Abs(small[end].Bottom - small[i].Bottom) <= Math.Max(1, 0.08 * high)
                && Math.Abs(small[end].Wide - small[i].Wide) <= Math.Max(1, 0.4 * small[i].Wide)) end++;
            if (end - i >= 5) for (int k = i; k < end; k++) gone.Add(small[k]);
            i = Math.Max(i + 1, end - 1);
        }
        return gone.Count == 0 ? all : all.Where(s => !gone.Contains(s)).ToList();
    }

    static Piece? Of(List<Spot> part, int rowTop, int rowBottom, int row)
    {
        var p = new Piece { Left = part.Min(s => s.Left), Right = part.Max(s => s.Right), Top = part.Min(s => s.Top), Bottom = part.Max(s => s.Bottom), RowTop = rowTop, RowBottom = rowBottom, Row = row };
        if (p.Width < 2 && p.Height < 4) return null;
        p.Ink = new byte[p.Width * p.Height];
        foreach (var s in part)
            foreach (var (y, from, to) in s.Runs)
                for (int x = from; x <= to; x++) p.Ink[(y - p.Top) * p.Width + x - p.Left] = 1;
        return p;
    }

    /// <summary>Letters stand on a row: the tall shapes make the rows, dots and signs join the row they are in or nearest to.</summary>
    static List<Row> Rows(List<Spot> spots)
    {
        var tall = spots.Select(s => s.High).OrderBy(h => h).ToList();
        // Dots of letters are many: the usual height is that of the shapes which carry most of the ink.
        var weighed = spots.OrderBy(s => s.High).ToList();
        long half = weighed.Sum(s => (long)s.Ink) / 2, sum = 0;
        double usual = 1;
        foreach (var s in weighed) { sum += s.Ink; if (sum >= half) { usual = s.High; break; } }
        var rows = new List<Row>();
        foreach (var s in spots.Where(s => s.High >= 0.55 * usual).OrderBy(s => s.Top + s.Bottom))
        {
            // The row whose band it shares most: at least half of the smaller one.
            Row? best = null;
            double most = 0.5;
            foreach (var r in rows)
            {
                double shared = (Math.Min(r.Bottom, s.Bottom) - Math.Max(r.Top, s.Top) + 1) / Math.Min(r.Bottom - r.Top + 1, s.High);
                if (shared > most) { most = shared; best = r; }
            }
            if (best == null) { rows.Add(new Row { Top = s.Top, Bottom = s.Bottom, Spots = { s } }); continue; }
            best.Spots.Add(s);
            // One tall tail (a letter that goes under the line) must not pull the band down to the next row.
            best.Top = Middle(best.Spots, x => x.Top);
            best.Bottom = Middle(best.Spots, x => x.Bottom);
        }
        foreach (var r in rows) { r.Top = r.Spots.Min(x => Math.Max(x.Top, r.Top - 0.5 * usual)); r.Bottom = r.Spots.Max(x => Math.Min(x.Bottom, r.Bottom + 0.4 * usual)); }
        foreach (var s in spots.Where(s => s.High < 0.55 * usual))
        {
            Row? best = null;
            double near = 0.6 * usual;
            foreach (var r in rows)
            {
                double mid = (s.Top + s.Bottom) / 2.0, away = Math.Max(0, Math.Max(r.Top - mid, mid - r.Bottom));
                // It belongs to letters near it, not to the far end of another row.
                int side = r.Spots.Min(x => Math.Max(0, Math.Max(x.Left - s.Right, s.Left - x.Right)));
                double cost = away + Math.Min(side, 4 * usual) * 0.1;
                if (cost < near) { near = cost; best = r; }
            }
            if (best != null) best.Spots.Add(s);
        }
        foreach (var r in rows) { r.Top = Math.Min(r.Top, r.Spots.Min(x => Math.Max(x.Top, r.Top - 0.35 * usual))); r.Bottom = Math.Max(r.Bottom, r.Spots.Max(x => Math.Min(x.Bottom, r.Bottom + 0.25 * usual))); }
        return rows.OrderBy(r => r.Top).ToList();
    }

    static double Middle(List<Spot> spots, Func<Spot, int> of) { var v = spots.Select(of).OrderBy(x => x).ToList(); return v[v.Count / 2]; }

    /// <summary>The connected shapes of ink, corners included.</summary>
    static List<Spot> Spots(MonoBitmap m)
    {
        var up = new List<int>(); // the tree of joined runs
        int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var runs = new List<(int Y, int From, int To)>();
        int before = 0, beforeEnd = 0;
        for (int y = 0; y < m.Height; y++)
        {
            int start = runs.Count, o = y * m.Width, k = before;
            for (int x = 0; x < m.Width;)
            {
                if (m.Pixels[o + x] == 0) { x++; continue; }
                int from = x;
                while (x < m.Width && m.Pixels[o + x] != 0) x++;
                int me = runs.Count;
                runs.Add((y, from, x - 1));
                up.Add(me);
                while (k < beforeEnd && runs[k].To < from - 1) k++;
                for (int j = k; j < beforeEnd && runs[j].From <= x; j++) up[Root(j)] = Root(me);
            }
            before = start;
            beforeEnd = runs.Count;
        }
        var all = new Dictionary<int, Spot>();
        for (int i = 0; i < runs.Count; i++)
        {
            int root = Root(i);
            var (y, from, to) = runs[i];
            if (!all.TryGetValue(root, out var s)) all[root] = s = new Spot { Left = from, Right = to, Top = y, Bottom = y };
            s.Left = Math.Min(s.Left, from);
            s.Right = Math.Max(s.Right, to);
            s.Bottom = Math.Max(s.Bottom, y);
            s.Top = Math.Min(s.Top, y);
            s.Ink += to - from + 1;
            s.Runs.Add(runs[i]);
        }
        return all.Values.ToList();
    }
}
