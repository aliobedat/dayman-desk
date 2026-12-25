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
    static double Clear(double height) => 0.4 + 0.006 * Math.Min(height, 100);
    /// <summary>The foot line is known to about half a dot.</summary>
    const double Half = 0.6;
    const int MostFaces = 6;

    sealed class Kind { public OutlineShape Shape = null!; public GlyphOutline First = null!; public int Count; public List<Fit> Fits = new(); }
    sealed class Item { public Kind Kind = null!; public GlyphOutline G = null!; public OutlineLetter? Letter; public double Mid => G.Y + G.Height / 2; }
    /// <summary>A shape lies on this character of this face at this size; Foot is the foot line below the shape's top.</summary>
    struct Fit { public Face Face; public FaceChar Char; public double K, Foot, D; }
    /// <summary>A face at a size on a foot line, as the shapes around agree.</summary>
    sealed class Place { public Face Face = null!; public double K, Foot; public int Votes; }

    public static OutlineReading Read(IReadOnlyList<GlyphOutline> outlines, OutlineFonts fonts, OutlineMemory? learned = null)
    {
        try { return Run(outlines, fonts, learned); }
        catch (Exception ex) { return new OutlineReading { Why = "outlines: " + ex.GetType().Name }; }
    }

    static OutlineReading Run(IReadOnlyList<GlyphOutline> outlines, OutlineFonts fonts, OutlineMemory? learned)
    {
        var items = Letters(outlines, out double usual);
        if (items.Count == 0) return new OutlineReading { Why = "no letters" };
        var kinds = Kinds(items);

        var faces = Faces(kinds, fonts, learned, usual);
        if (faces.Count > 0) ByPlace(items, usual);
        Coherent(items);
        int known = items.Count(i => i.Letter != null);
        int guessed = ByConsensus(items, fonts, usual);

        var letters = items.Select(i => i.Letter ?? Unread(i)).ToList();
        ByNeighbours(items, letters);
        string doubt = Doubt(items, letters);
        return new OutlineReading
        {
            Letters = letters,
            Exact = doubt == "",
            Why = $"{items.Count} shapes, {kinds.Count} different, {known} by font ({string.Join(", ", faces.Select(f => f.Family + (f.Bold ? " bold" : "")).Distinct())}), {guessed} by consensus" + (doubt == "" ? "" : "; " + doubt),
        };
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
            items.Add(new Item { G = g });
        }
        return items;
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
            int beside = at.Count(p => at.Contains((p.Item1 + 1, p.Item2)) || at.Contains((p.Item1 - 1, p.Item2)));
            int above = at.Count(p => at.Contains((p.Item1, p.Item2 + 1)) || at.Contains((p.Item1, p.Item2 - 1)));
            if (beside * 2 > at.Count && above * 2 > at.Count) found.UnionWith(same);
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
    static List<Face> Faces(List<Kind> kinds, OutlineFonts fonts, OutlineMemory? learned, double usual)
    {
        var chosen = new List<Face>();
        var open = kinds.Where(k => !k.Shape.Box && k.Shape.H >= 0.4 * usual && k.Shape.H <= 4 * usual).OrderByDescending(k => k.Count).Take(150).ToList();
        void Take(Face f)
        {
            chosen.Add(f);
            foreach (var k in kinds.Where(k => !k.Shape.Box)) Lie(k, f, k.Fits);
        }
        if (learned?.Face() is { } own) Take(own);
        open.RemoveAll(k => k.Fits.Count > 0);

        var probes = fonts.Probes();
        var lies = new List<Fit>();
        var tried = new HashSet<string>();
        while (chosen.Count < MostFaces && open.Count > 0)
        {
            Face? best = null; double gain = 0, far = 0;
            foreach (var f in probes)
            {
                if (tried.Contains(f.Family)) continue;
                double g = 0, d = 0;
                foreach (var k in open)
                {
                    lies.Clear(); Lie(k, f, lies);
                    if (lies.Count > 0) { int w = Math.Min(k.Count, 4); g += w; d += w * lies.Min(x => x.D); }
                }
                if (g > gain || (g == gain && g > 0 && d < far)) (best, gain, far) = (f, g, d);
            }
            if (best == null || gain < 3) break;
            tried.Add(best.Family);
            int before = open.Count;
            foreach (bool bold in new[] { best.Bold, !best.Bold })
            {
                var f = probes.FirstOrDefault(p => p.Family == best.Family && p.Bold == bold);
                if (f != null) Take(fonts.Whole(f));
            }
            open.RemoveAll(k => k.Fits.Count > 0);
            if (open.Count == before) break;
        }
        return chosen;
    }

    /// <summary>The characters of a face this shape lies on when both are drawn to one size.</summary>
    static void Lie(Kind k, Face f, List<Fit> to)
    {
        var s = k.Shape;
        double limit = Near(s.H) + (f.Learned ? 0.5 : 0);
        foreach (var c in f.Chars)
        {
            var r = c.Shape;
            if (r.Box || r.Contours != s.Contours) continue;
            double z = r.H >= r.W ? s.H / r.H : s.W / r.W;
            if (Math.Abs(r.W * z - s.W) > 1.05 + r.W / r.H || Math.Abs(r.H * z - s.H) > 1.05 + r.H / r.W) continue;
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
                    if (!voted.Add(p)) continue;
                    p.K += (f.K - p.K) / (p.Votes + 1); p.Foot += (foot - p.Foot) / (p.Votes + 1);
                    p.Votes++;
                }
            }
            foreach (var p in places.OrderByDescending(p => p.Votes))
                if ((i.Letter = At(i, p)) != null) break;
        }
    }

    /// <summary>
    /// The digits of a page are of one family. When the shapes were explained by a patchwork of fonts (the real one is not on this
    /// PC and each of the others has a few letters like it), only its Arabic letters are kept; the consensus reads the rest.
    /// </summary>
    static void Coherent(List<Item> items)
    {
        var letters = items.Where(i => i.Letter != null).Select(i => i.Letter!).ToList();
        var digits = letters.Where(l => IsDigit(l.Char)).ToList();
        if (digits.Count == 0) return;
        string main = digits.GroupBy(l => l.Font).OrderByDescending(g => g.Count()).First().Key;
        bool one = Words(letters).Where(w => w.Any(l => IsDigit(l.Char))).All(w => w.All(l => l.Font == main || !l.Sure && l.Rivals == ""));
        if (one && !Beside(items.Select(i => i.Letter ?? Unread(i)).ToList()).Any()) return;
        foreach (var i in items)
            if (i.Letter is { } l && !(l.Font == OutlineMemory.Name && l.Sure) && !(char.IsLetter(l.Char) && l.Char > '\u0600' && l.Sure)) i.Letter = null;
    }

    static double Gap(GlyphOutline a, GlyphOutline b) => Math.Max(0, Math.Max(a.X - (b.X + b.Width), b.X - (a.X + a.Width)));

    /// <summary>The character of a face that lies on a shape at this size on this foot line.</summary>
    static OutlineLetter? At(Item i, Place p)
    {
        var s = i.Kind.Shape;
        double clear = Clear(s.H), limit = Near(s.H) + (p.Face.Learned ? 0.5 : 0), wide = limit + clear;
        double top = i.G.Y - p.Foot, mid = (s.L + s.R) / 2;
        var found = new List<(FaceChar C, double D)>();
        foreach (var c in p.Face.Chars)
        {
            var r = c.Shape;
            if (Math.Abs(r.T * p.K - top) > wide || Math.Abs(r.B * p.K - top - s.H) > wide || Math.Abs(r.W * p.K - s.W) > wide + 0.5) continue;
            double y = (r.T + r.B) * p.K / 2, slip = Math.Max(-Half, Math.Min(Half, top + s.H / 2 - y));
            double d = s.Distance(r, p.K, mid - p.K * (r.L + r.R) / 2, s.T - top + slip, wide);
            if (d >= wide) continue;
            found.Add((c, d));
        }
        if (found.Count == 0) return null;
        var (best, d1) = found.OrderBy(f => f.D).First();
        if (d1 >= limit) return null;
        // Drawn exactly alike: the one that comes first in the list of characters.
        best = found.First(f => f.D <= d1 + 0.05).C;
        string rivals = string.Concat(found.Where(f => f.D - d1 < clear && !Alike(f.C.C, best.C)).Select(f => f.C.C).Distinct());
        double pen = i.G.X + s.W / 2 - p.K * (best.Shape.L + best.Shape.R) / 2;
        return new OutlineLetter
        {
            Char = best.C, X0 = pen, X1 = pen + p.K * best.Advance, Foot = p.Foot, Em = p.K, Bold = p.Face.Bold, Font = p.Face.Family,
            Score = 1 - 0.5 * d1 / wide, Sure = rivals == "" && p.Votes > 1, Rivals = rivals, Shape = i.G,
        };
    }

    /// <summary>Two forms of one character (an Arabic letter shaped or not), or two marks that look and mean the same.</summary>
    static bool Alike(char a, char b) => a == b || Look(a) == Look(b) || a.ToString().Normalize(NormalizationForm.FormKC) == b.ToString().Normalize(NormalizationForm.FormKC);

    static char Look(char c) => c switch { '\u2013' or '\u2014' => '-', '\u066B' or '\u066C' or '\u060C' => ',', '\u2019' => '\'', _ => c };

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
            if (word.All(l => l.Sure)) continue;
            bool latin = word.Any(l => l.Sure && l.Char is >= '0' and <= '9'), arabic = word.Any(l => l.Sure && IsDigit(l.Char) && l.Char > '9');
            bool text = word.Any(l => l.Sure && char.IsLetter(l.Char));
            // 0.000: nothing but zeros that look like the letter O, with a point and two or more after it.
            if (!latin && !arabic && !text && word.Count >= 4 && word.Count(l => l.Sure && l.Char is '.' or ',') == 1 && word[word.Count - 1].Char is >= '0' and <= '9'
                && word[word.Count - 2].Char is >= '0' and <= '9' && word.All(l => l.Char is '.' or ',' or >= '0' and <= '9')) latin = true;
            if (latin && arabic || (latin || arabic) && text || !(latin || arabic || text)) continue;
            foreach (var l in word.Where(l => !l.Sure && l.Rivals != ""))
            {
                var can = (l.Char + l.Rivals).Where(c => text ? char.IsLetter(c) : IsMark(c) || IsDigit(c) && c > '9' == arabic).ToList();
                if (text ? can.Count == 0 : can.Count != 1) continue;
                l.Char = can[0]; l.Rivals = ""; l.Sure = true; settled.Add(l);
            }
        }
        // The same shape, settled in two numbers, is that digit where it stands alone too.
        foreach (var k in items.Where(i => i.Letter != null).GroupBy(i => i.Kind))
        {
            var known = k.Where(i => settled.Contains(i.Letter!) && IsDigit(i.Letter!.Char)).ToList();
            if (known.Count < 2 || known.Any(i => i.Letter!.Char != known[0].Letter!.Char) || k.Any(i => i.Letter!.Sure && !IsDigit(i.Letter.Char))) continue;
            foreach (var i in k.Where(i => !i.Letter!.Sure && i.Letter.Char == known[0].Letter!.Char && !i.Letter.Rivals.Any(IsDigit))) { i.Letter!.Sure = true; i.Letter.Rivals = ""; }
        }
    }

    /// <summary>Letters that stand one after the other without a space.</summary>
    internal static List<List<OutlineLetter>> Words(IEnumerable<OutlineLetter> letters)
    {
        var words = new List<List<OutlineLetter>>();
        foreach (var l in letters.Where(l => l.Char != '?').OrderBy(l => l.X0))
        {
            var w = words.LastOrDefault(w => w[w.Count - 1] is var p && Math.Abs(p.Foot - l.Foot) < 0.15 * l.Em && Math.Abs(l.X0 - p.X1) < 0.14 * l.Em);
            if (w == null) words.Add(new List<OutlineLetter> { l }); else w.Add(l);
        }
        return words;
    }

    // ---------------------------------------------------------------- is any number in doubt

    static bool IsDigit(char c) => c is (>= '0' and <= '9') or (>= '\u0660' and <= '\u0669') or (>= '\u06F0' and <= '\u06F9');
    static bool IsMark(char c) => c is '.' or ',' or '-' or ':' or '/' or '\'' or '\u066B' or '\u066C';

    static string Doubt(List<Item> items, List<OutlineLetter> letters)
    {
        int digits = letters.Count(l => IsDigit(l.Char));
        if (digits == 0) return "no digits";
        // A mark counts where it touches a digit.
        var words = Words(letters).Where(w => w.Any(l => IsDigit(l.Char))).ToList();
        int unsure = words.Sum(w => w.Count(l => l.Sure ? l.Rivals != "" : IsDigit(l.Char) || IsMark(l.Char)));
        if (unsure > 0) return $"{unsure} digits or marks not sure";
        int beside = Beside(letters).Count();
        beside += items.Count(i => i.Letter == null && i.Kind.Fits.Any(f => IsDigit(f.Char.C)));
        return beside > 0 ? $"{beside} unread shapes beside numbers" : "";
    }

    /// <summary>An unread shape that touches a number may be a digit or its point.</summary>
    static IEnumerable<OutlineLetter> Beside(List<OutlineLetter> letters)
    {
        var nums = letters.Where(l => IsDigit(l.Char)).ToList();
        return letters.Where(l => l.Score == 0 && nums.Any(n => l.Shape.Y < n.Foot + 0.3 * n.Em && l.Shape.Y + l.Shape.Height > n.Foot - 0.9 * n.Em
            && Gap(l.Shape, n.Shape) < 0.35 * n.Em));
    }
}
