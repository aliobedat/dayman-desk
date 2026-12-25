using System.Text;

namespace DaymanDesk.Core;

/// <summary>One letter read from its outline, where it stands.</summary>
public sealed class OutlineLetter
{
    /// <summary>The character as the eye sees it (Arabic in its shaped form); '?' when it could not be read.</summary>
    public char Char { get; internal set; } = '?';
    /// <summary>The two ends of its foot line (pen positions), in the unit of the outlines.</summary>
    public double X0 { get; internal set; }
    public double X1 { get; internal set; }
    public double Foot { get; internal set; }
    public double Em { get; internal set; }
    public bool Bold { get; internal set; }
    public string Font { get; internal set; } = "";
    /// <summary>1: the font's own shape to the dot. 0: not read.</summary>
    public double Score { get; internal set; }
    /// <summary>No other character comes near this shape.</summary>
    public bool Sure { get; internal set; }
    /// <summary>A digit the font of its line does not have: its neighbours cannot make it sure.</summary>
    internal bool Foreign;
    /// <summary>The other characters this shape may be, when it is not sure.</summary>
    public string Rivals { get; internal set; } = "";
    public GlyphOutline Shape { get; internal set; } = null!;
}

public sealed class OutlineReading
{
    public IReadOnlyList<OutlineLetter> Letters { get; internal set; } = Array.Empty<OutlineLetter>();
    /// <summary>Every digit and every separator was matched far better than any other character: no number is in doubt.</summary>
    public bool Exact { get; internal set; }
    /// <summary>The letters in rows, for SmartReader.</summary>
    public ReceiptPage Page(double width = 0) => PlacedChar.ToPage(Letters.Select(l => new PlacedChar
    {
        Text = l.Char == '?' && l.Score == 0 ? "\uFFFD" : l.Char.ToString(), X = l.X0, Foot = l.Foot, Width = l.X1 - l.X0, Em = l.Em, Bold = l.Bold,
    }), "outline", Exact, width);
    /// <summary>For logs: counts and font names, never content.</summary>
    public string Why { get; internal set; } = "";
}

/// <summary>
/// Desk 3: reads a page whose letters are drawn as outlines (Chrome, Edge). The outline of a letter is exact, so it is compared
/// with the outlines of the fonts on the same PC: first the font of the page is found, then every shape must lie on one character
/// of it, in the size and on the foot line of its neighbours, within the rounding of the printer's dots. Never throws.
/// </summary>
public static partial class OutlineReader
{
    /// <summary>How far, in dots, the rounding to dots can move a line of a shape of this height, and how much further any other character must be.</summary>
    static double Near(double height) => 1.25 + 0.008 * Math.Min(height, 100);
    static double Clear(double height) => 0.4 + 0.006 * Math.Min(height, 100) + 0.06 * Math.Max(0, Math.Min(18 - height, 6));
    /// <summary>The foot line and the middle of a shape are known to about half a dot.</summary>
    const double Half = 0.6;
    const int MostFaces = 6;
    /// <summary>The height of the digits, in dots, from which a page may be exact: 11 pixels of a web page on a receipt printer.</summary>
    const double Least = 15.5;

    sealed class Kind { public OutlineShape Shape = null!; public GlyphOutline First = null!; public int Count; public List<Fit> Fits = new(); }
    /// <summary>One shape of the page: G is it in dots, Source as it was given.</summary>
    sealed class Item
    {
        public Kind Kind = null!;
        public GlyphOutline G = null!, Source = null!;
        /// <summary>How much wider the browser made it, to look bold (Thin).</summary>
        public double Thick;
        /// <summary>A digit of the page's own font in a number that this font could not read to its end.</summary>
        public bool Broken;
        public OutlineLetter? Letter;
        OutlineShape? _own;
        /// <summary>Its own points, not those of the first shape of its kind, which were rounded another way.</summary>
        public OutlineShape Own => _own ??= Kind.First == G ? Kind.Shape : new OutlineShape(G.Contours);
        public double Mid => G.Y + G.Height / 2;
    }
    /// <summary>A shape lies on this character of this face at this size; Foot is the foot line below the shape's top.</summary>
    struct Fit { public Face Face; public FaceChar Char; public double K, Foot, D; }
    /// <summary>A face at a size on a foot line, as the shapes around agree.</summary>
    sealed class Place
    {
        public Face Face = null!;
        public double K, Foot;
        public int Votes;
        double _n, _r, _y, _rr, _ry;

        public void Vote(Fit f, double top, double bottom)
        {
            K += (f.K - K) / (Votes + 1); Foot += (top + f.Foot - Foot) / (Votes + 1);
            Votes++;
            foreach (var (r, y) in new[] { (f.Char.Shape.T, top), (f.Char.Shape.B, bottom) }) { _n++; _r += r; _y += y; _rr += r * r; _ry += r * y; }
        }

        /// <summary>The size and the foot line that suit the tops and bottoms of all its shapes best: each of them alone is a dot wrong.</summary>
        public void Fit()
        {
            double spread = _n * _rr - _r * _r;
            if (Votes < 3 || spread < 0.05 * _n * _n) return;
            double k = (_n * _ry - _r * _y) / spread, foot = (_y - k * _r) / _n;
            if (Math.Abs(k - K) * 0.7 < 2 && Math.Abs(foot - Foot) < 2) (K, Foot) = (k, foot);
        }
    }

    /// <summary>
    /// Reads a print job whose Kind is Picture and that has Outlines. The one to call from the program: a job cut by the edge of the
    /// paper is never exact.
    /// </summary>
    public static OutlineReading Read(SpoolContent job, OutlineFonts fonts, OutlineMemory? learned = null)
    {
        var r = ReadShapes(job.Outlines, fonts, learned);
        if (job.Cut) { r.Exact = false; r.Why += "; cut by the edge of the paper"; }
        return r;
    }

    /// <summary>Shapes alone, for the tests: it cannot know that a job was cut, so the program calls Read.</summary>
    public static OutlineReading ReadShapes(IReadOnlyList<GlyphOutline> outlines, OutlineFonts fonts, OutlineMemory? learned = null)
    {
        try { return Run(outlines, fonts, learned); }
        catch (Exception ex) { return new OutlineReading { Why = "outlines: " + ex.GetType().Name }; }
    }

    static OutlineReading Run(IReadOnlyList<GlyphOutline> outlines, OutlineFonts fonts, OutlineMemory? learned)
    {
        var items = Letters(outlines, out double usual);
        if (items.Count == 0) return new OutlineReading { Why = "no letters" };
        // From here on everything is counted in dots of the printer: that is what the points were rounded to.
        double dot = Dot(items, usual);
        usual /= dot;
        // Far below Least: it could not be exact, and tiny shapes look like everything and take seconds.
        if (usual < 9) return new OutlineReading { Why = $"{items.Count} shapes, too small to read: letters {usual:0} dots high" };
        Thin(items);
        foreach (var i in items) i.G = Scaled(i.G, 1 / dot);
        var kinds = Kinds(items);

        var faces = Faces(kinds, fonts, usual);
        if (faces.Count > 0) ByPlace(items, usual);
        Coherent(items);
        int known = items.Count(i => i.Letter != null);
        int guessed = ByConsensus(items, fonts, learned, usual);

        items.RemoveAll(Ruled(items).Contains);
        var letters = items.Select(i => i.Letter ?? Unread(i)).ToList();
        ByNeighbours(items, letters);
        string doubt = Doubt(items, letters, fonts);
        Sizes(letters);
        for (int i = 0; i < letters.Count; i++)
        {
            var l = letters[i];
            l.X0 *= dot; l.X1 *= dot; l.Foot *= dot; l.Em *= dot; l.Shape = items[i].Source; l.Bold |= items[i].Thick > 0;
        }
        // The rows are built from places alone: a number must come out of them as it stands here.
        if (doubt == "" && !Same(words: Words(letters).Select(w => string.Concat(w.Select(l => l.Char))), rows: new OutlineReading { Letters = letters }.Page().Runs.Select(r => r.Text))) doubt = "a number joined or cut in its row";
        return new OutlineReading
        {
            Letters = letters,
            Exact = doubt == "",
            Why = $"{items.Count} shapes, {kinds.Count} different, {known} by font ({string.Join(", ", faces.Select(f => f.Family + (f.Bold ? " bold" : "")).Distinct())}), {guessed} by consensus" + (doubt == "" ? "" : "; " + doubt),
        };
    }

    static bool Same(IEnumerable<string> words, IEnumerable<string> rows)
    {
        static string Plain(string s) => string.Concat(s.Select(c => IsDigit(c) && c > '9' ? (char)('0' + (c & 0xF)) : Look(c)));
        static List<string> Of(IEnumerable<string> all) => all.SelectMany(s => Figures.Matches(Plain(s)).Cast<System.Text.RegularExpressions.Match>()).Select(m => m.Value).OrderBy(v => v, StringComparer.Ordinal).ToList();
        return Of(words).SequenceEqual(Of(rows));
    }

    static readonly System.Text.RegularExpressions.Regex Figures = new("[0-9](?:[0-9.,:/-]*[0-9])?", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// The step between two dots in the unit of the page: what the ways between the first points of all contours have in common (the
    /// points along a curve lie between dots). A page that was not rounded, or very finely, is taken at a hundredth of a letter's
    /// height: the curves themselves are no better.
    /// </summary>
    static double Dot(List<Item> items, double usual)
    {
        double small = 1e-3 * usual;
        double Common(Func<OutlinePoint, double> at)
        {
            var v = items.SelectMany(i => i.Source.Contours).Where(c => c.Count > 0).Select(c => at(c[0])).OrderBy(x => x).ToList();
            double step = 0;
            for (int i = 1; i < v.Count; i++)
                for (double way = v[i] - v[i - 1]; way > small && step - way < step - small;)
                {
                    if (step == 0) step = way;
                    double rest = way < step ? step % way : way % step;
                    if (way < step) step = way;
                    way = rest > step - small ? 0 : rest;
                }
            return step;
        }
        return Math.Max(Math.Max(Common(p => p.X), Common(p => p.Y)), usual / 100);
    }

    /// <summary>
    /// A font without a bold face is made bold by the browser: it draws the line of the letter with a pen, and then the letter itself.
    /// The path then holds two contours of the pen's line for each contour of the letter, and last the letter as it is in the font:
    /// that is what is read. A point or an alef is only a larger box; it loses what its neighbour gained.
    /// </summary>
    static void Thin(List<Item> items)
    {
        foreach (var i in items)
        {
            int n = i.Source.Contours.Count, k = n / 3;
            if (n < 3 || n % 3 != 0) continue;
            var own = new GlyphOutline(i.Source.Contours.Skip(2 * k).ToList(), i.Source.EvenOdd);
            double l = own.X - i.Source.X, r = i.Source.Width - own.Width - l, t = own.Y - i.Source.Y, b = i.Source.Height - own.Height - t, all = i.Source.Height + i.Source.Width;
            double least = Math.Min(Math.Min(l, r), Math.Min(t, b)), most = Math.Max(Math.Max(l, r), Math.Max(t, b));
            if (least < -1e-6 * all || most <= 0 || most > 0.06 * all) continue;
            (i.G, i.Thick) = (own, (l + r + t + b) / 2);
        }
        if (!items.Any(i => i.Thick > 0)) return;
        var tall = items.Where(i => !IsBox(i.Source)).ToList();
        foreach (var i in items.Where(i => IsBox(i.Source)))
        {
            var g = i.Source;
            var near = tall.Where(a => i.Mid > a.G.Y - 0.6 * a.G.Height && i.Mid < a.G.Y + 1.6 * a.G.Height).OrderBy(a => Gap(a.G, g)).FirstOrDefault();
            double e = (near?.Thick ?? 0) / 2;
            if (e <= 0 || Gap(near!.G, g) > 2 * near.G.Height || g.Width <= 2.5 * e || g.Height <= 2.5 * e) continue;
            OutlinePoint P(double x, double y) => new(x, y);
            i.G = new GlyphOutline(new[] { (IReadOnlyList<OutlinePoint>)new[] { P(g.X + e, g.Y + e), P(g.X + g.Width - e, g.Y + e), P(g.X + g.Width - e, g.Y + g.Height - e), P(g.X + e, g.Y + g.Height - e) } }, g.EvenOdd);
            i.Thick = near.Thick;
        }
    }

    static GlyphOutline Scaled(GlyphOutline g, double k) => Math.Abs(k - 1) < 1e-9 ? g : new GlyphOutline(g.Contours.Select(c =>
        (IReadOnlyList<OutlinePoint>)c.Select(p => new OutlinePoint(p.X * k, p.Y * k)).ToList()).ToList(), g.EvenOdd);

    /// <summary>The size of a letter is measured to a dot; letters of nearly one size are of one size.</summary>
    static void Sizes(List<OutlineLetter> letters)
    {
        var all = letters.Where(l => l.Score > 0).OrderBy(l => l.Em).ToList();
        for (int from = 0, to; from < all.Count; from = to)
        {
            for (to = from; to < all.Count && all[to].Em <= 1.05 * all[from].Em; to++) { }
            double em = all.GetRange(from, to - from).Average(l => l.Em);
            for (int i = from; i < to; i++) all[i].Em = em;
        }
    }

    static OutlineLetter Unread(Item i) => new() { X0 = i.G.X, X1 = i.G.X + i.G.Width, Foot = i.G.Y + i.G.Height, Em = i.G.Height / 0.72, Shape = i.G };

    // ---------------------------------------------------------------- what is a letter at all

    static List<Item> Letters(IReadOnlyList<GlyphOutline> outlines, out double usual)
    {
        var items = new List<Item>();
        usual = 0;
        var heights = outlines.Where(g => g.Width > 0 && g.Height > 2 && !IsBox(g)).Select(g => g.Height).OrderBy(h => h).ToList();
        if (heights.Count == 0) return items;
        double u = usual = heights[heights.Count / 2];
        var modules = Modules(outlines);
        foreach (var g in outlines)
        {
            if (!(g.Width > 0 && g.Height > 0) || modules.Contains(g)) continue;
            if (g.Height > 8 * u || g.Width > 12 * u) continue;                       // a logo, a frame
            if (IsBox(g) && (g.Width > 4 * u || g.Height > 4 * u)) continue;          // a drawn rule
            items.Add(new Item { G = g, Source = g });
        }
        return items;
    }

    /// <summary>A rule made of characters or small boxes (-----, =====, dashes): nothing on its line was read, and one shape is there again and again.</summary>
    static HashSet<Item> Ruled(List<Item> items)
    {
        var rules = new HashSet<Item>();
        foreach (var same in items.Where(i => i.Letter == null).GroupBy(i => (i.Kind, Math.Round(i.G.Y))).Where(g => g.Count() >= 6))
        {
            var one = same.First();
            if (!items.Any(i => i.Letter != null && i.G.Y < one.G.Y + one.G.Height && i.G.Y + i.G.Height > one.G.Y)) rules.UnionWith(same);
        }
        return rules;
    }

    static bool IsBox(GlyphOutline g) => g.Contours.Count == 1 && g.Contours[0].Count is 4 or 5 && g.Contours[0].All(p =>
        (p.X == g.X || p.X == g.X + g.Width) && (p.Y == g.Y || p.Y == g.Y + g.Height));

    /// <summary>The squares of a QR code: many of one size, most of them side by side with another and under one.</summary>
    static HashSet<GlyphOutline> Modules(IReadOnlyList<GlyphOutline> outlines)
    {
        var found = new HashSet<GlyphOutline>();
        foreach (var same in outlines.Where(g => IsBox(g) && Math.Abs(g.Width - g.Height) <= 1.01 && g.Width > 1).GroupBy(g => (int)Math.Round((g.Width + g.Height) / 4)))
        {
            if (same.Count() < 60) continue;
            double side = same.Average(g => g.Width);
            var at = new HashSet<(int, int)>(same.Select(g => ((int)Math.Round(g.X / side), (int)Math.Round(g.Y / side))));
            var beside = at.Where(p => at.Contains((p.Item1 + 1, p.Item2)) || at.Contains((p.Item1 - 1, p.Item2))).ToList();
            var above = at.Where(p => at.Contains((p.Item1, p.Item2 + 1)) || at.Contains((p.Item1, p.Item2 - 1))).ToList();
            if (beside.Count * 2 <= at.Count || above.Count * 2 <= at.Count) continue;
            // Only where the code is: a point of a number may be as large.
            var code = beside.Concat(above).ToList();
            double l = side * (code.Min(p => p.Item1) - 1), r = side * (code.Max(p => p.Item1) + 1), t = side * (code.Min(p => p.Item2) - 1), b = side * (code.Max(p => p.Item2) + 1);
            found.UnionWith(same.Where(g => g.X >= l && g.X <= r && g.Y >= t && g.Y <= b));
        }
        return found;
    }

    /// <summary>The same letter printed twice differs only by the rounding of each point: it is matched once.</summary>
    static List<Kind> Kinds(List<Item> items)
    {
        var by = new Dictionary<int, List<Kind>>();
        var all = new List<Kind>();
        foreach (var i in items)
        {
            int sign = i.G.Contours.Count;
            foreach (var c in i.G.Contours) sign = sign * 31 + c.Count;
            if (!by.TryGetValue(sign, out var list)) by[sign] = list = new List<Kind>();
            var k = list.FirstOrDefault(x => SameShape(x.First, i.G));
            if (k == null) { k = new Kind { First = i.G, Shape = new OutlineShape(i.G.Contours) }; list.Add(k); all.Add(k); }
            k.Count++;
            i.Kind = k;
        }
        return all;
    }

    static bool SameShape(GlyphOutline a, GlyphOutline b)
    {
        const double dot = 1.01;
        if (Math.Abs(a.Width - b.Width) > dot || Math.Abs(a.Height - b.Height) > dot) return false;
        for (int c = 0; c < a.Contours.Count; c++)
            for (int i = 0; i < a.Contours[c].Count; i++)
            {
                var (p, q) = (a.Contours[c][i], b.Contours[c][i]);
                if (Math.Abs(p.X - a.X - (q.X - b.X)) > dot || Math.Abs(p.Y - a.Y - (q.Y - b.Y)) > dot) return false;
            }
        return true;
    }

    // ---------------------------------------------------------------- the fonts of the page

    /// <summary>The faces that explain the page, best first; every shape then knows each of their characters it lies on.</summary>
    static List<Face> Faces(List<Kind> kinds, OutlineFonts fonts, double usual)
    {
        var chosen = new List<Face>();
        var open = kinds.Where(k => !k.Shape.Box && k.Shape.H >= 0.4 * usual && k.Shape.H <= 4 * usual).OrderByDescending(k => k.Count).Take(150).ToList();
        void Take(Face f)
        {
            chosen.Add(f);
            foreach (var k in kinds.Where(k => !k.Shape.Box)) Lie(k, f, k.Fits);
        }

        // Each family is compared once; then the one that explains the most of what is still open is taken, again and again.
        var probes = fonts.Probes();
        var far = probes.Select(f => open.Select(k => Nearest(k, f)).ToArray()).ToList();
        var tried = new HashSet<string>();
        var left = Enumerable.Range(0, open.Count).ToList();
        while (chosen.Count < MostFaces && left.Count > 0)
        {
            int best = -1; double gain = 0, off = 0;
            for (int f = 0; f < probes.Count; f++)
            {
                if (tried.Contains(probes[f].Family)) continue;
                double g = 0, d = 0;
                foreach (int k in left) if (!double.IsNaN(far[f][k])) { int w = Math.Min(open[k].Count, 4); g += w; d += w * far[f][k]; }
                if (g > gain || g == gain && g > 0 && d < off) (best, gain, off) = (f, g, d);
            }
            if (best < 0 || gain < 3) break;
            tried.Add(probes[best].Family);
            foreach (var f in probes.Where(p => p.Family == probes[best].Family).OrderBy(p => p.Bold != probes[best].Bold).ToList()) Take(fonts.Whole(f));
            if (left.RemoveAll(k => open[k].Fits.Count > 0) == 0) break;
        }
        return chosen;
    }

    /// <summary>How far, in dots, a shape is from the nearest character of a face, NaN when it lies on none.</summary>
    static double Nearest(Kind k, Face f)
    {
        var s = k.Shape;
        double near = Near(s.H), limit = near;
        foreach (var c in f.Chars)
            if (Size(s, c.Shape) is > 0 and var z) near = Math.Min(near, s.Centred(c.Shape, z, near));
        return near < limit ? near : double.NaN;
    }

    /// <summary>How much larger a shape is than a character, when both have the same proportions, else 0.</summary>
    static double Size(OutlineShape s, OutlineShape r)
    {
        if (r.Box || r.Contours != s.Contours) return 0;
        double z = r.H >= r.W ? s.H / r.H : s.W / r.W;
        return Math.Abs(r.W * z - s.W) > 1.05 + r.W / r.H || Math.Abs(r.H * z - s.H) > 1.05 + r.H / r.W ? 0 : z;
    }

    /// <summary>The characters of a face this shape lies on when both are drawn to one size.</summary>
    static void Lie(Kind k, Face f, List<Fit> to)
    {
        var s = k.Shape;
        double limit = Near(s.H) + (f.Learned ? 0.5 : 0);
        foreach (var c in f.Chars)
        {
            var r = c.Shape;
            double z = Size(s, r);
            if (z == 0) continue;
            double d = s.Centred(r, z, limit);
            if (d < limit) to.Add(new Fit { Face = f, Char = c, K = z, D = d, Foot = s.H / 2 - z * (r.T + r.B) / 2 });
        }
    }

    // ---------------------------------------------------------------- every shape in its place

    static void ByPlace(List<Item> items, double usual)
    {
        var anchors = items.Where(i => i.Kind.Fits.Count > 0 && i.G.Height >= 0.4 * usual).OrderBy(i => i.G.X).ToList();
        foreach (var i in items)
        {
            var places = new List<Place>();
            var near = anchors.Where(a => i.Mid > a.G.Y - 0.6 * a.G.Height && i.Mid < a.G.Y + 1.6 * a.G.Height)
                .OrderBy(a => Gap(a.G, i.G)).Take(10);
            foreach (var a in near)
            {
                var voted = new HashSet<Place>();
                foreach (var f in a.Kind.Fits)
                {
                    double foot = a.G.Y + f.Foot;
                    var p = places.FirstOrDefault(p => p.Face == f.Face && Math.Abs(p.K - f.K) * 0.7 <= 1.2 && Math.Abs(p.Foot - foot) <= 1.4);
                    if (p == null) places.Add(p = new Place { Face = f.Face, K = f.K, Foot = foot });
                    if (voted.Add(p)) p.Vote(f, a.G.Y, a.G.Y + a.G.Height);
                }
            }
            places = places.OrderByDescending(p => p.Votes).ToList();
            foreach (var p in places) p.Fit();
            foreach (var p in places)
                if ((i.Letter = At(i, p)) != null) break;
            if (i.Letter == null) foreach (var p in places)
                if ((i.Letter = Vowel(i, p)) != null) break;
        }
    }

    /// <summary>
    /// A number is printed in one font. When its digits were explained by a patchwork of fonts (the real one is not on this PC and
    /// each of the others has a few letters like it), what these fonts read is dropped, but for the Arabic letters, and the consensus
    /// reads it. A font that reads whole numbers alone is the real one; a page may have two.
    /// </summary>
    static void Coherent(List<Item> items)
    {
        var all = items.Select(i => i.Letter ?? Unread(i)).ToList();
        var holes = Beside(all).Select(h => h.Shape).ToList();
        var good = new Dictionary<string, int>(); var bad = new Dictionary<string, int>();
        foreach (var w in Words(all).Where(w => w.Count > 1))
        {
            var digits = w.Where(l => IsDigit(l.Char)).ToList();
            if (digits.Count == 0) continue;
            bool whole = w.Where(l => IsDigit(l.Char) || IsMark(l.Char) || l.Char < 0x250).All(l => l.Font == digits[0].Font)
                && !holes.Any(h => digits.Any(d => Math.Abs(d.Foot - h.Y - h.Height) < 0.9 * d.Em && Gap(d.Shape, h) < 0.35 * d.Em));
            foreach (var f in w.Select(l => l.Font).Distinct())
                (whole ? good : bad)[f] = ((whole ? good : bad).TryGetValue(f, out var n) ? n : 0) + digits.Count;
        }
        foreach (var i in items)
            if (i.Letter is { } l && bad.TryGetValue(l.Font, out var b) && b * 4 > (good.TryGetValue(l.Font, out var g) ? g : 0)
                && !(char.IsLetter(l.Char) && l.Char > '\u0600' && l.Sure)) i.Letter = null;
        // A number is read by one font to its end or by none: a digit beside a hole, or beside a digit of another font, is dropped too.
        var figures = items.Where(i => i.G.Height > 0 && !(i.Letter is { } l && char.IsLetter(l.Char) && !IsDigit(l.Char))).ToList();
        for (bool more = true; more;)
        {
            more = false;
            foreach (var i in figures.Where(i => i.Letter is { } l && (IsDigit(l.Char) || IsMark(l.Char))))
                if (figures.Any(o => o != i && o.Letter?.Font != i.Letter!.Font && Gap(o.G, i.G) < 0.25 * i.Letter.Em && o.G.Y < i.Letter.Foot + 0.1 * i.Letter.Em
                    && o.G.Y + o.G.Height > i.Letter.Foot - 0.36 * i.Letter.Em && (o.Letter != null || o.G.Height < 1.2 * i.Letter.Em)))
                {
                    // This font reads whole numbers elsewhere: whatever broke this one is not of it.
                    i.Broken = good.ContainsKey(i.Letter.Font);
                    i.Letter = null; more = true;
                }
        }
    }

    static double Gap(GlyphOutline a, GlyphOutline b) => Math.Max(0, Math.Max(a.X - (b.X + b.Width), b.X - (a.X + a.Width)));

    /// <summary>The character of a face that lies on a shape at this size on this foot line.</summary>
    static OutlineLetter? At(Item i, Place p)
    {
        var s = i.Own;
        double clear = Clear(s.H), limit = Near(s.H), wide = limit + clear;
        double top = i.G.Y - p.Foot, mid = (s.L + s.R) / 2;
        var found = new List<(FaceChar C, double D)>();
        foreach (var c in p.Face.Chars)
        {
            var r = c.Shape;
            if (r.Contours != s.Contours || Math.Abs(r.T * p.K - top) > wide || Math.Abs(r.B * p.K - top - s.H) > wide || Math.Abs(r.W * p.K - s.W) > wide + 0.5) continue;
            // A point and a comma differ by a dot or two in small print: both edges must be where the font has them.
            if (Look(c.C) is '.' or ',' && (Math.Abs(r.T * p.K - top) > 1.1 || Math.Abs(r.B * p.K - top - s.H) > 1.1)) continue;
            double x = mid - p.K * (r.L + r.R) / 2, y = s.T - top;
            if (s.Distance(r, p.K, x, y, wide + Half) >= wide + Half) continue;
            double d = s.Settled(r, p.K, x, y, Half, wide);
            if (d < wide) found.Add((c, d));
        }
        if (found.Count == 0) return null;
        var (best, d1) = found.OrderBy(f => f.D).First();
        if (d1 >= limit) return null;
        // Drawn exactly alike: the one that comes first in the list of characters.
        best = found.First(f => f.D <= d1 + 0.05 || f.D < limit && Look(f.C.C) == Look(best.C)).C;
        string rivals = string.Concat(found.Where(f => f.D - d1 < clear && !Alike(f.C.C, best.C)).Select(f => f.C.C).Distinct());
        double pen = i.G.X + s.W / 2 - p.K * (best.Shape.L + best.Shape.R) / 2;
        return new OutlineLetter
        {
            Char = best.C, X0 = pen, X1 = pen + p.K * best.Advance, Foot = p.Foot, Em = p.K, Bold = p.Face.Bold, Font = p.Face.Family,
            Score = 1 - 0.5 * d1 / wide, Sure = rivals == "" && p.Votes > 1, Rivals = rivals, Shape = i.G,
        };
    }

    /// <summary>
    /// An Arabic vowel mark stands where its letter carries it, wholly above the small letters or wholly under the line: a point or
    /// a comma never does.
    /// </summary>
    static OutlineLetter? Vowel(Item i, Place p)
    {
        var s = i.Own;
        if (!(p.Foot - i.G.Y - s.H > 0.3 * p.K || i.G.Y > p.Foot + 0.05 * p.K) || s.H > 0.5 * p.K) return null;
        foreach (var c in p.Face.Chars.Where(c => IsVowel(c.C)))
            if (Math.Abs(c.Shape.W * p.K - s.W) < 1.6 && Math.Abs(c.Shape.H * p.K - s.H) < 1.6 && s.Centred(c.Shape, p.K, Near(s.H)) < Near(s.H))
                return new OutlineLetter { Char = c.C, X0 = i.G.X, X1 = i.G.X, Foot = p.Foot, Em = p.K, Bold = p.Face.Bold, Font = p.Face.Family, Score = 0.7, Sure = true, Shape = i.G };
        return null;
    }

    static bool IsVowel(char c) => c is >= '\u064B' and <= '\u0652' or >= '\uFE70' and <= '\uFE7F';

    /// <summary>Two forms of one character (an Arabic letter shaped or not), or two marks that look and mean the same.</summary>
    static bool Alike(char a, char b) => a == b || Look(a) == Look(b) || a.ToString().Normalize(NormalizationForm.FormKC) == b.ToString().Normalize(NormalizationForm.FormKC);

    static char Look(char c) => c switch
    {
        '\u2013' or '\u2014' => '-', '\u066B' or '\u066C' or '\u060C' => ',', '\u2019' => '\'',
        >= '\u06F0' and <= '\u06F9' => (char)(c - 0x90),   // Persian and Arabic digits: most are drawn alike and mean the same
        _ => c,
    };

    // ---------------------------------------------------------------- what the neighbours say

    /// <summary>
    /// A shape two characters share (0 and O, 5 and S in small print, 1 and l) is what its word is: a digit among sure digits, a
    /// letter among sure letters. Between two digits, or a point and a comma, the neighbours say nothing: it stays in doubt.
    /// </summary>
    static void ByNeighbours(List<Item> items, List<OutlineLetter> letters)
    {
        var settled = new HashSet<OutlineLetter>();
        foreach (var word in Words(letters))
        {
            // The Arabic one is the bar of a Latin I.
            if (word.Count(l => l.Sure && l.Char < '\u0250' && char.IsLetter(l.Char)) >= 2) foreach (var l in word.Where(l => l.Char is '\u0661' or '\u06F1')) l.Char = 'I';
            if (word.All(l => l.Sure)) continue;
            bool latin = word.Any(l => l.Sure && l.Char is >= '0' and <= '9'), arabic = word.Any(l => l.Sure && IsDigit(l.Char) && l.Char > '9');
            bool text = word.Any(l => l.Sure && char.IsLetter(l.Char));
            // 0.000: nothing but zeros that look like the letter O, with a point and two or more after it.
            if (!latin && !arabic && !text && word.Count >= 4 && word.Count(l => l.Sure && l.Char is '.' or ',') == 1 && word[word.Count - 1].Char is >= '0' and <= '9'
                && word[word.Count - 2].Char is >= '0' and <= '9' && word.All(l => l.Char is '.' or ',' or >= '0' and <= '9')) latin = true;
            if (latin && arabic || (latin || arabic) && text || !(latin || arabic || text)) continue;
            foreach (var l in word.Where(l => !l.Sure && !l.Foreign && l.Rivals != ""))
            {
                var can = (l.Char + l.Rivals).Where(c => text ? char.IsLetter(c) : IsMark(c) || IsDigit(c) && c > '9' == arabic).ToList();
                // An alef, an l and an I are one bar in many fonts: the letters around say which script it is.
                if (text && can.Contains('l') && can.Contains('I'))
                {
                    bool small = word.Any(o => o.Sure && char.IsLower(o.Char)), first = word[0] == l;
                    can.Remove(small && !first ? 'I' : 'l');
                }
                if (text) can = can.OrderByDescending(c => word.Count(o => o.Sure && char.IsLetter(o.Char) && o.Char > '\u0590' == c > '\u0590')).ToList();
                if (text ? can.Count == 0 : can.Count != 1) continue;
                l.Char = can[0]; l.Rivals = ""; l.Sure = true; settled.Add(l);
            }
        }
        // The same shape, settled in two numbers, is that digit where it stands alone too.
        foreach (var k in items.Where(i => i.Letter != null).GroupBy(i => i.Kind))
        {
            var known = k.Where(i => settled.Contains(i.Letter!) && IsDigit(i.Letter!.Char)).ToList();
            if (known.Count < 2 || known.Any(i => i.Letter!.Char != known[0].Letter!.Char) || k.Any(i => i.Letter!.Sure && !IsDigit(i.Letter.Char))) continue;
            foreach (var i in k.Where(i => !i.Letter!.Sure && !i.Letter.Foreign && i.Letter.Char == known[0].Letter!.Char && !i.Letter.Rivals.Any(IsDigit))) { i.Letter!.Sure = true; i.Letter.Rivals = ""; }
        }
    }

    /// <summary>Letters that stand one after the other without a space.</summary>
    internal static List<List<OutlineLetter>> Words(IEnumerable<OutlineLetter> letters)
    {
        var words = new List<List<OutlineLetter>>();
        foreach (var l in letters.Where(l => l.Char != '?' && !IsVowel(l.Char)).OrderBy(l => l.X0))
        {
            var w = words.LastOrDefault(w => w[w.Count - 1] is var p && Math.Abs(p.Foot - l.Foot) < 0.15 * l.Em && Math.Abs(l.X0 - p.X1) < 0.14 * l.Em);
            if (w == null) words.Add(new List<OutlineLetter> { l }); else w.Add(l);
        }
        return words;
    }

    // ---------------------------------------------------------------- is any number in doubt

    static bool IsDigit(char c) => c is (>= '0' and <= '9') or (>= '\u0660' and <= '\u0669') or (>= '\u06F0' and <= '\u06F9');
    static bool IsMark(char c) => c is '.' or ',' or '-' or ':' or '/' or '\'' or '\u066B' or '\u066C';

    static string Doubt(List<Item> items, List<OutlineLetter> letters, OutlineFonts fonts)
    {
        int digits = letters.Count(l => IsDigit(l.Char));
        if (digits == 0) return "no digits";
        // In very small print a wrong font passes for the right one: no page is exact there.
        double tall = Middle(items.Where(i => i.Letter is { } l && IsDigit(l.Char)).Select(i => i.G.Height));
        if (tall < Least) return $"digits only {tall:0} dots high";
        // A mark counts where it touches a digit.
        var words = Words(letters).Where(w => w.Any(l => IsDigit(l.Char))).ToList();
        int unsure = words.Sum(w => w.Count(l => l.Sure ? l.Rivals != "" : (l.Char + l.Rivals).Any(c => IsDigit(c) || IsMark(c))));
        if (unsure > 0) return $"{unsure} digits or marks not sure";
        int beside = Beside(letters).Count();
        beside += items.Count(i => i.Letter == null && i.Kind.Fits.Any(f => IsDigit(f.Char.C)));
        if (beside > 0) return $"{beside} unread shapes beside numbers";
        // Unread shapes side by side, as wide and high as digits and on one line: perhaps a number in another font.
        var blind = items.Where(i => i.Letter == null && !i.Kind.Shape.Box && i.G.Width > 0.35 * i.G.Height && i.G.Width < i.G.Height).OrderBy(i => i.G.X).ToList();
        int side = blind.Count(a => blind.Any(b => b != a && SameLine(a.G, b.G) && Gap(a.G, b.G) < 0.5 * a.G.Height));
        if (side > 1) return $"{side} unread shapes that may be digits";
        int odd = Steps(words);
        if (odd > 0) return $"{odd} gaps between digits that are neither none nor a space";
        int other = Otherwise(items, words, fonts) + Mixed(items, words);
        return other > 0 ? $"{other} shapes that another font has for another digit" : "";
    }

    /// <summary>
    /// The steps of the right font put digits side by side or a space apart. A gap between the two says that the letters are of
    /// another font: then a number may fall in two, or two become one.
    /// </summary>
    static int Steps(List<List<OutlineLetter>> words)
    {
        var all = words.SelectMany(w => w).Where(l => (IsDigit(l.Char) || IsMark(l.Char)) && l.Font != ByAgreement).OrderBy(l => l.X0).ToList();
        int odd = 0;
        for (int a = 0; a < all.Count; a++)
        {
            var next = all.Skip(a + 1).FirstOrDefault(l => Math.Abs(l.Foot - all[a].Foot) < 0.15 * l.Em);
            if (next != null && next.X0 - all[a].X1 is var gap && gap > 0.04 * next.Em + 1 && gap < 0.17 * next.Em) odd++;
        }
        return odd;
    }

    /// <summary>
    /// Digits that lie nearer to another digit of some font than to what they were read as, and letters alone, beside a number or after
    /// an x (x5), as high as its digits, that some font has as a digit (its 1 is the l of another).
    /// </summary>
    static int Otherwise(List<Item> items, List<List<OutlineLetter>> words, OutlineFonts fonts)
    {
        var digits = fonts.Probes().SelectMany(f => f.Chars.Where(c => c.C is >= '0' and <= '9')).ToList();
        var inNumber = new HashSet<OutlineLetter>(words.SelectMany(w => w));
        var letters = items.Where(i => i.Letter is { } l && l.Font != ByAgreement && !i.Kind.Shape.Box).ToList();
        var figures = letters.Where(i => i.Letter!.Char is >= '0' and <= '9').ToList();
        var alone = new HashSet<OutlineLetter>(Words(letters.Select(i => i.Letter!)).Where(w => w.Count(l => char.IsLetter(l.Char) && l.Char is not ('x' or 'X')) < 2).SelectMany(w => w));
        var seen = new Dictionary<(Kind, char), bool>();
        int count = 0;
        foreach (var i in letters)
        {
            char c = i.Letter!.Char;
            bool figure = c is >= '0' and <= '9';
            if (!figure && (c > '\u0250' || !(alone.Contains(i.Letter) || inNumber.Contains(i.Letter)) || !figures.Any(f => SameLine(f.G, i.G)))) continue;
            if (!seen.TryGetValue((i.Kind, c), out bool may))
            {
                double near = figure ? digits.Where(d => d.C == c).Select(d => Far(i.Kind.Shape, d.Shape)).DefaultIfEmpty(9).Min() : Near(i.G.Height);
                seen[(i.Kind, c)] = may = digits.Any(d => d.C != c && Far(i.Kind.Shape, d.Shape) < near);
            }
            if (may) count++;
        }
        return count;
    }

    /// <summary>Letters that look like a digit, right beside a digit or its point, as high as a digit and on its foot line: the O of X1O is a nought.</summary>
    static int Mixed(List<Item> items, List<List<OutlineLetter>> words)
    {
        var figures = items.Where(i => i.Letter is { } l && IsDigit(l.Char)).ToList();
        var marks = new HashSet<OutlineLetter>(words.SelectMany(w => w).Where(l => IsMark(l.Char)));
        var near = figures.Concat(items.Where(i => i.Letter != null && marks.Contains(i.Letter))).ToList();
        return items.Count(i => i.Letter is { } l && "OoQDCclIiSsBZzGgqbTtJ|!".IndexOf(l.Char) >= 0 && figures.Any(f => SameLine(f.G, i.G))
            && near.Any(f => Gap(f.G, i.G) < (IsMark(f.Letter!.Char) ? 0.45 : 0.35) * i.G.Height && f.Mid > i.G.Y && f.Mid < i.G.Y + 1.2 * i.G.Height));
    }

    static double Far(OutlineShape s, OutlineShape r)
    {
        double near = Near(s.H), z = Size(s, r);
        return z == 0 || s.Centred(r, z, near) is var d && d >= near ? 9 : d;
    }

    /// <summary>
    /// An unread shape that touches a number may be a digit, its point or its sign. One wholly above the middle of the digits is
    /// none of these, unless it stands between two digits (a thousands mark).
    /// </summary>
    static IEnumerable<OutlineLetter> Beside(List<OutlineLetter> letters)
    {
        var nums = Words(letters).Where(w => w.Any(l => IsDigit(l.Char))).SelectMany(w => w.Where(l => IsDigit(l.Char) || IsMark(l.Char))).ToList();
        foreach (var l in letters.Where(l => l.Score == 0))
        {
            double top = l.Shape.Y, bottom = top + l.Shape.Height;
            var near = nums.Where(n => top < n.Foot + 0.3 * n.Em && bottom > n.Foot - 0.9 * n.Em && Gap(l.Shape, n.Shape) < 0.35 * n.Em).ToList();
            if (near.Count == 0) continue;
            double mid = l.Shape.X + l.Shape.Width / 2;
            bool between = near.Any(n => n.Shape.X + n.Shape.Width / 2 < mid) && near.Any(n => n.Shape.X + n.Shape.Width / 2 > mid);
            if (between || near.Any(n => bottom > n.Foot - 0.36 * n.Em)) yield return l;
        }
    }
}
