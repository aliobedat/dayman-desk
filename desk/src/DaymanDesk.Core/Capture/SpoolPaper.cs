namespace DaymanDesk.Core;

internal readonly struct Box
{
    public Box(double l, double t, double r, double b) { L = l; T = t; R = r; B = b; }
    public readonly double L, T, R, B;
    public static readonly Box None = new(double.MaxValue, double.MaxValue, double.MinValue, double.MinValue);
    public bool Empty => !(R > L && B > T);
    public double Area => Empty ? 0 : (R - L) * (B - T);
    public bool Has(double x, double y) => x >= L && x <= R && y >= T && y <= B;
    public Box And(Box o) => new(Math.Max(L, o.L), Math.Max(T, o.T), Math.Min(R, o.R), Math.Min(B, o.B));
    public Box Or(Box o) => new(Math.Min(L, o.L), Math.Min(T, o.T), Math.Max(R, o.R), Math.Max(B, o.B));
}

/// <summary>One letter where it stands: one end of its foot line, and its width.</summary>
internal sealed class Letter
{
    /// <summary>The height of a capital letter or a digit, in em.</summary>
    public const double Cap = 0.72;
    public const string Hole = "\uFFFD";

    /// <summary>What it reads (a ligature: two characters, in reading order); Hole when the font does not say.</summary>
    public string Text = "";
    /// <summary>The left end of the letter on the line it stands on.</summary>
    public double X, Foot;
    /// <summary>NaN when the job does not say it, until Settle().</summary>
    public double Width = double.NaN;
    /// <summary>
    /// The job gave the place of the string only, not of its letters: until Settle(), X is that place, the same for the whole run,
    /// and Hold says which part of the string stands on it: 0 its left end, 1 its right end, 2 its middle.
    /// </summary>
    public bool Loose;
    public int Hold;
    /// <summary>The width is learned or guessed, not the job's.</summary>
    public bool Guess;
    public double Em;
    /// <summary>0 upright, 1 the line runs down the page, 2 upside down, 3 up the page, -1 slanted.</summary>
    public int Turned;
    public string Font = "";
    public bool Bold;
    public int Run, Order;
    public uint Color;

    public double Right => X + Width;
    public double Height => Cap * Em;
    public double Top => Foot - Height;
    public double Middle => Foot - Height / 2;
    public bool Digit => Text.Length == 1 && char.IsDigit(Text[0]);
}

/// <summary>
/// What a page draws, in device units, y down, collected in drawing order by EmfPage or XpsReader. Settle() then keeps what the
/// eye sees: not covered, not white on white, not printed twice, inside the paper; and finds every letter's left end and width.
/// </summary>
internal sealed class SpoolPaper
{
    const int MaxLetters = 100_000, MaxPoints = 1_500_000, MaxShapes = 200_000;

    readonly struct Fill
    {
        public Fill(Box b, uint c, int o, bool known) { Box = b; Color = c; Order = o; Known = known; }
        public readonly Box Box; public readonly uint Color; public readonly int Order;
        /// <summary>False: a picture or a shape, whose color under a letter we do not know.</summary>
        public readonly bool Known;
    }

    sealed class Shape { public List<List<OutlinePoint>> Contours = new(); public bool EvenOdd; public uint Color; public int Order; }

    public double Width, Height;
    public readonly List<Letter> Letters = new();
    public readonly List<GlyphOutline> Outlines = new();
    public readonly List<CodePlace> Codes = new();
    /// <summary>The files of the pictures, where the job has them as files (XPS).</summary>
    public readonly List<PagePicture> Files = new();
    readonly List<Box> _pictures = new();
    readonly List<Fill> _fills = new();
    readonly List<Shape> _shapes = new();
    int _order, _run, _points;

    public int Pictures => _pictures.Count;
    public int Hidden { get; private set; }
    /// <summary>A part of what a browser drew lies off the paper: a number at the edge may be only its first half.</summary>
    public bool Cut { get; private set; }
    public int Holes => Letters.Count(l => l.Text == Letter.Hole);

    public int NewRun() => ++_run;

    public void Add(Letter l)
    {
        if (!(Math.Abs(l.X) < 1e7 && Math.Abs(l.Foot) < 1e7 && l.Em > 0 && l.Em < 1e6) || Math.Abs(l.Width) > 1e7) { Hidden++; return; }
        if (Letters.Count >= MaxLetters) throw new SpoolReader.BadJobException("too many letters for a receipt");
        l.Order = _order++;
        Letters.Add(l);
    }

    /// <summary>A solid area: it hides what is under it and is the background of what comes on it.</summary>
    public void AddFill(Box b, uint color) => AddFill(b, color, true);

    /// <summary>A solid area that was drawn: an outline too, for Chrome draws the letters that are plain rectangles so («.», «-», «ا»).</summary>
    public void AddSolid(Box b, uint color)
    {
        if (!b.Empty) AddShape(new() { new() { new(b.L, b.T), new(b.R, b.T), new(b.R, b.B), new(b.L, b.B) } }, false, color);
    }

    void AddFill(Box b, uint color, bool known)
    {
        if (b.Empty) return;
        if (_fills.Count >= MaxShapes) throw new SpoolReader.BadJobException("too many shapes for a receipt");
        _fills.Add(new Fill(b, color, _order++, known));
    }

    public void AddPicture(Box b)
    {
        if (b.Empty) return;
        AddFill(b, 0, false);
        // Twice at one place is one picture (a mask, then the picture).
        if (_pictures.Count > 0 && _pictures[_pictures.Count - 1] is var p && Math.Abs(p.L - b.L) + Math.Abs(p.T - b.T) + Math.Abs(p.R - b.R) + Math.Abs(p.B - b.B) < 4) return;
        _pictures.Add(b);
    }

    public void AddShape(List<List<OutlinePoint>> contours, bool evenOdd, uint color)
    {
        int n = contours.Sum(c => c.Count);
        if (n < 3) return;
        if ((_points += n) > MaxPoints || _shapes.Count >= MaxShapes) throw new SpoolReader.BadJobException("too many outlines for a receipt");
        _shapes.Add(new Shape { Contours = contours, EvenOdd = evenOdd, Color = color, Order = _order });
        AddFill(Bounds(contours), color, IsRectangle(contours));
    }

    /// <summary>One upright rectangle.</summary>
    public static bool IsRectangle(List<List<OutlinePoint>> contours)
    {
        if (contours.Count != 1) return false;
        var c = contours[0];
        int n = c.Count == 5 && c[0].X == c[4].X && c[0].Y == c[4].Y ? 4 : c.Count;
        if (n != 4) return false;
        for (int i = 0; i < 4; i++)
        {
            var (a, b) = (c[i], c[(i + 1) % 4]);
            if (Math.Abs(a.X - b.X) > 0.01 && Math.Abs(a.Y - b.Y) > 0.01) return false;
        }
        return true;
    }

    public static Box Bounds(List<List<OutlinePoint>> contours)
    {
        var b = Box.None;
        foreach (var c in contours) foreach (var p in c) b = b.Or(new Box(p.X, p.Y, p.X, p.Y));
        return b;
    }

    // ---------------------------------------------------------------- after the page is read

    public void Settle()
    {
        Turn();
        LetterWidths.Settle(Letters);
        Visible();
        Twice();
        FindCodes();
        _fills.Clear();
        _shapes.Clear();
    }

    // A page printed sideways or upside down is turned so that most of its letters stand upright; a letter in another direction is left out.
    void Turn()
    {
        var count = new int[4];
        foreach (var l in Letters) if (l.Turned >= 0) count[l.Turned]++;
        int main = Array.IndexOf(count, count.Max());
        Hidden += Letters.RemoveAll(l => l.Turned != main);
        if (main == 0) return;
        double w = Width, h = Height;
        OutlinePoint P(double x, double y) => main == 1 ? new(y, w - x) : main == 2 ? new(w - x, h - y) : new(h - y, x);
        Box B(Box b) { var (p, q) = (P(b.L, b.T), P(b.R, b.B)); return new Box(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Max(p.X, q.X), Math.Max(p.Y, q.Y)); }
        foreach (var l in Letters) { var p = P(l.X, l.Foot); l.X = p.X; l.Foot = p.Y; }
        for (int i = 0; i < _fills.Count; i++) _fills[i] = new Fill(B(_fills[i].Box), _fills[i].Color, _fills[i].Order, _fills[i].Known);
        for (int i = 0; i < _pictures.Count; i++) _pictures[i] = B(_pictures[i]);
        foreach (var s in _shapes) foreach (var c in s.Contours) for (int i = 0; i < c.Count; i++) c[i] = P(c[i].X, c[i].Y);
        if (main != 2) (Width, Height) = (Height, Width);
    }

    void Visible()
    {
        // The last solid area over a point says what the eye sees there: later than the letter, it hides it; earlier, it is its background.
        const int cells = 256;
        var all = Letters.Aggregate(Box.None, (b, l) => b.Or(new Box(l.X, l.Middle, l.X, l.Middle)));
        foreach (var s in _shapes) all = all.Or(Bounds(s.Contours));
        if (all.L > all.R) return;
        double stepX = Math.Max((all.R - all.L) / cells, 1e-3), stepY = Math.Max((all.B - all.T) / cells, 1e-3);
        int Cell(double v, double from, double step) => (int)Math.Min(cells, Math.Max(0, (v - from) / step));
        var small = new List<Fill>?[(cells + 1) * (cells + 1)];
        var big = new List<Fill>();
        foreach (var f in _fills)
        {
            int l = Cell(f.Box.L, all.L, stepX), r = Cell(f.Box.R, all.L, stepX), t = Cell(f.Box.T, all.T, stepY), b = Cell(f.Box.B, all.T, stepY);
            if ((r - l + 1) * (b - t + 1) > 400) { big.Add(f); continue; }
            for (int y = t; y <= b; y++) for (int x = l; x <= r; x++) (small[y * (cells + 1) + x] ??= new()).Add(f);
        }
        long work = 0;
        bool Seen(double x, double y, double tall, uint color, int order, bool shape)
        {
            uint back = 0xFFFFFF;
            var here = small[Cell(y, all.T, stepY) * (cells + 1) + Cell(x, all.L, stepX)];
            for (int i = (here?.Count ?? 0) - 1, k = big.Count - 1; i >= 0 || k >= 0;)
            {
                if (++work > 100_000_000) throw new SpoolReader.BadJobException("too many shapes for a receipt");
                var f = k < 0 || i >= 0 && here![i].Order > big[k].Order ? here![i--] : big[k--];
                if (f.Order == order || !f.Box.Has(x, y)) continue;
                if (f.Order > order) { if (f.Known && !(shape && f.Color == color)) return false; continue; } // ink over a drawn shape of the same ink only joins it
                if (!f.Known) { if (Math.Min(f.Box.R - f.Box.L, f.Box.B - f.Box.T) < tall) continue; return true; }
                if (shape && f.Color == color && f.Box.B - f.Box.T <= 3 * tall) continue;
                back = f.Color;
                break;
            }
            return Math.Abs(Light(color) - Light(back)) >= 40;
        }
        Hidden += Letters.RemoveAll(l => !Seen(l.X + l.Width / 2, l.Middle, l.Height, l.Color, l.Order, false));
        // Text off the paper, unless the size of the paper is plainly not the one it was drawn for.
        if (Width > 0 && Height > 0)
        {
            bool Off(Letter l) => l.X + l.Width / 2 < 0 || l.X + l.Width / 2 > Width || l.Middle < 0 || l.Middle > Height;
            int off = Letters.Count(Off);
            if (off > 0 && off * 2 < Letters.Count) Hidden += Letters.RemoveAll(l => Off(l));
        }
        foreach (var s in _shapes)
        {
            var b = Bounds(s.Contours);
            // Off the paper Windows keeps the letters of a browser but drops its rectangles, the points of numbers among them: 1.750 would be 1750.
            if (Width > 0 && Height > 0)
            {
                if (b.L < -2 || b.T < -2 || b.R > Width + 2 || b.B > Height + 2) Cut = true;
                if ((b.L + b.R) / 2 < 0 || (b.L + b.R) / 2 > Width || (b.T + b.B) / 2 < 0 || (b.T + b.B) / 2 > Height) { Hidden++; continue; }
            }
            // The area over the middle of a letter with a hole («0») is its own bounding box: only solid rectangles hide an outline.
            if (Seen((b.L + b.R) / 2, (b.T + b.B) / 2, b.B - b.T, s.Color, s.Order, true) && !(b.Area > 0.25 * Width * Height && Width > 0))
                Outlines.Add(new GlyphOutline(s.Contours, s.EvenOdd));
        }
    }

    static double Light(uint c) => 0.3 * (c & 0xFF) + 0.59 * (c >> 8 & 0xFF) + 0.11 * (c >> 16 & 0xFF);

    // Bold made by printing the same text again a dot aside, or a text sent twice: one letter.
    void Twice()
    {
        var seen = new Dictionary<(string, long, long), List<Letter>>();
        Letters.RemoveAll(l =>
        {
            double cell = 0.3 * l.Em;
            long cx = (long)Math.Round(l.X / cell), cy = (long)Math.Round(l.Foot / cell);
            for (long x = cx - 1; x <= cx + 1; x++)
                for (long y = cy - 1; y <= cy + 1; y++)
                    if (seen.TryGetValue((l.Text, x, y), out var near))
                        foreach (var o in near)
                        {
                            double far = Math.Max(Math.Abs(o.X - l.X), Math.Abs(o.Foot - l.Foot));
                            if (Math.Abs(o.Em - l.Em) > 0.2 * l.Em || far > (o.Run == l.Run ? 0.02 * l.Em : Math.Min(0.15 * l.Em, 0.45 * l.Width))) continue;
                            if (far > 0.01 * l.Em) o.Bold = true;
                            return true;
                        }
            if (!seen.TryGetValue((l.Text, cx, cy), out var list)) seen[(l.Text, cx, cy)] = list = new();
            list.Add(l);
            return false;
        });
    }

    // A code drawn as small dark squares (a QR) or bars, not as a picture.
    void FindCodes()
    {
        var dark = _fills.Where(f => f.Known && Light(f.Color) < 128).Select(f => f.Box).ToList();
        if (CodeFinder.Qr(dark, out var grid) is { } q) Codes.Add(new CodePlace { Qr = true, Text = CodeReader.Qr(grid!), X = q.L, Y = q.T, Width = q.R - q.L, Height = q.B - q.T });
        else if (CodeFinder.Bars(dark, out var widths) is { } b) Codes.Add(new CodePlace { Text = CodeReader.Bars(widths!), X = b.L, Y = b.T, Width = b.R - b.L, Height = b.B - b.T });
    }

    // ---------------------------------------------------------------- pages into one paper

    public static SpoolPaper Join(List<SpoolPaper> pages)
    {
        if (pages.Count == 1) return pages[0];
        var all = new SpoolPaper();
        double end = 0;
        foreach (var p in pages)
        {
            var b = p.Letters.Aggregate(Box.None, (a, l) => a.Or(new Box(l.X, l.Top, l.Right, l.Foot)));
            foreach (var o in p.Outlines) b = b.Or(new Box(o.X, o.Y, o.X + o.Width, o.Y + o.Height));
            foreach (var o in p._pictures) b = b.Or(o);
            foreach (var o in p.Codes) b = b.Or(new Box(o.X, o.Y, o.X + o.Width, o.Y + o.Height));
            all.Cut |= p.Cut;
            if (b.Empty) { all.Hidden += p.Hidden; continue; }
            // The first page keeps its places; the next begins one line under the end of the one before it.
            double line = p.Letters.Count > 0 ? 1.6 * p.Letters.Max(l => l.Height) : 0, dy = all.Width == 0 ? 0 : end + line - b.T;
            int run = all._run;
            foreach (var l in p.Letters) { l.Foot += dy; l.Run += run; all.Letters.Add(l); }
            foreach (var o in p.Outlines) all.Outlines.Add(new GlyphOutline(o.Contours.Select(c => (IReadOnlyList<OutlinePoint>)c.Select(q => new OutlinePoint(q.X, q.Y + dy)).ToList()).ToList(), o.EvenOdd));
            foreach (var o in p._pictures) all._pictures.Add(new Box(o.L, o.T + dy, o.R, o.B + dy));
            foreach (var o in p.Files) all.Files.Add(new PagePicture(o.File, o.X, o.Y + dy, o.Width, o.Height));
            foreach (var o in p.Codes) all.Codes.Add(new CodePlace { Qr = o.Qr, Text = o.Text, X = o.X, Y = o.Y + dy, Width = o.Width, Height = o.Height });
            all._run += p._run;
            all.Hidden += p.Hidden;
            all.Width = Math.Max(all.Width, Math.Max(p.Width, 1));
            end = b.B + dy;
        }
        return all;
    }

    public ReceiptPage Page(string source, bool exact = true) => new(SpoolRows.Runs(Letters), source, exact, Width, Codes.Where(c => c.Text != null).Select(c => c.Text!));

    /// <summary>
    /// The characters cover the paper: they are the text. Not so when it is drawn as pictures or outlines and only a page number or a
    /// heading is characters, or when a third of the letters has no character in its font.
    /// </summary>
    public bool IsText
    {
        get
        {
            int n = Letters.Count, holes = Holes;
            if (n == 0 || holes * 3 > n) return false;
            // The band a line of text takes, against the pictures (a code is not text) and the letter-sized outlines.
            double text = Letters.Sum(l => l.Width * l.Height * 1.8), picture = 0;
            int looked = 0;
            foreach (var p in _pictures)
                // Not a code, nor a faint picture behind the text.
                if (!(n >= 60 && p.Area > text && looked++ < 50 && Letters.Count(l => p.Has(l.X + l.Width / 2, l.Middle)) * 2 > n) && !Codes.Any(c => c.X < p.R && p.L < c.X + c.Width && c.Y < p.B && p.T < c.Y + c.Height))
                    picture += (Width > 0 && Height > 0 ? p.And(new Box(0, 0, Width, Height)) : p).Area;
            double tall = 3 * Letters.Max(l => l.Height);
            int outlines = Outlines.Count(o => o.Height <= tall && o.Width <= 2 * tall && o.Contours.Sum(c => c.Count) > 5);
            return outlines * 3 <= n && text >= 0.35 * picture;
        }
    }
}
