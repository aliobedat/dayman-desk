namespace DaymanDesk.Core;

/// <summary>
/// The second way: a web font that is not on this PC. All fonts draw a digit in nearly the same way, so the digits are read by
/// what the fonts of the PC agree on: laid in one box, the nearest digit must be much nearer than any other, two different shapes
/// cannot be one digit, and size and foot line must fit the numbers around. What does not pass stays unsure.
/// </summary>
public static partial class OutlineReader
{
    /// <summary>The distance between two lines as a part of the digit's height: a digit of another font, and clearly this one.</summary>
    const double Possible = 0.15, Good = 0.1, Ratio = 1.45;
    /// <summary>The font name of a letter read so, and the height of a digit in a usual font, in em.</summary>
    internal const string ByAgreement = "consensus";
    internal const double DigitHeight = 0.72;

    sealed class Guess
    {
        public Kind Kind = null!;
        /// <summary>Each character with its distance, the nearest first.</summary>
        public List<(char C, double D, FaceChar Ref, Face Face)> All = new();
        public char Digit;
        public bool Sure;
        /// <summary>Its neighbours are letters.</summary>
        public bool Letter;
        public string Rivals = "";
        public FaceChar Ref = null!;
        public Face Face = null!;
    }

    static int ByConsensus(List<Item> items, OutlineFonts fonts, double usual)
    {
        var open = items.Where(i => i.Letter == null).ToList();
        var kinds = open.Where(i => Tall(i, usual)).Select(i => i.Kind).Distinct().ToList();
        if (kinds.Count == 0 || kinds.Count > 400) return 0;
        var guesses = Guesses(kinds, fonts);
        Company(items, guesses, usual);
        Exclude(guesses.Values.Where(g => g.Digit != 0).ToList());

        // A small round letter is not as high as the digits of its line: there a nought it is, though not a sure one.
        foreach (var i in open)
            if (guesses.TryGetValue(i.Kind, out var g) && g.Digit == 0 && !g.Letter && g.All.FirstOrDefault(x => x.C is >= '0' and <= '9') is { Ref: not null, D: <= Possible } z
                && open.Any(o => guesses.TryGetValue(o.Kind, out var d) && d.Sure && SameLine(o.G, i.G)))
            { g.Digit = z.C; g.Ref = z.Ref; g.Face = z.Face; g.Sure = false; g.Rivals = g.All[0].C.ToString(); }

        // The numbers: digits side by side, with the marks between them.
        var digits = open.Where(i => guesses.TryGetValue(i.Kind, out var g) && g.Digit != 0).OrderBy(i => i.G.X).ToList();
        var words = new List<List<Item>>();
        foreach (var i in digits)
        {
            var w = words.LastOrDefault(w => w[w.Count - 1] is var p && SameLine(p.G, i.G) && Gap(p.G, i.G) < 0.6 * i.G.Height);
            if (w == null) words.Add(new List<Item> { i }); else w.Add(i);
        }
        var numbers = words.Where(w => w.Count > 1).ToList();
        int read = 0;
        foreach (var w in words)
        {
            // Alone and not of the size of a digit beside it: a mark.
            if (w.Count == 1 && w[0].G is var one && digits.Where(d => d != w[0] && Gap(d.G, one) < 0.6 * d.G.Height && one.Height < 0.7 * d.G.Height
                && w[0].Mid > d.G.Y && w[0].Mid < d.G.Y + 1.4 * d.G.Height).Any()) continue;
            foreach (var i in w)
            {
                var g = guesses[i.Kind];
                // One digit alone must stand like the numbers of its row, or it may be a letter that looks like one.
                bool stands = w.Count > 1 || numbers.Any(n => SameLine(n[0].G, i.G));
                double k = i.G.Height / g.Ref.Shape.H, pen = i.G.X + i.G.Width / 2 - k * (g.Ref.Shape.L + g.Ref.Shape.R) / 2;
                i.Letter = new OutlineLetter
                {
                    Char = g.Digit, X0 = pen, X1 = pen + k * g.Ref.Advance, Foot = i.G.Y + i.G.Height, Em = k, Bold = g.Face.Bold, Font = ByAgreement,
                    Score = 0.5, Sure = g.Sure && stands, Rivals = g.Rivals, Shape = i.G,
                };
                read++;
            }
        }
        foreach (var i in open.Where(i => i.Letter == null))
        {
            var near = digits.Where(d => i.Mid > d.G.Y - 0.2 * d.G.Height && i.Mid < d.G.Y + 1.4 * d.G.Height).OrderBy(d => Gap(d.G, i.G)).FirstOrDefault();
            if (near?.Letter != null && Gap(near.G, i.G) < 0.6 * near.G.Height && (i.Letter = Mark(i.G, near.G, near.Letter)) != null)
            {
                // Old-style figures hang below the line: what is a point there and what a comma cannot be told.
                if (digits.Any(d => d != near && Gap(d.G, i.G) < 0.6 * d.G.Height && d.Mid > near.G.Y && d.Mid < near.G.Y + near.G.Height && !SameLine(d.G, near.G))) { i.Letter.Sure = false; i.Letter.Rivals = "?"; }
                read++; continue;
            }
            if (!guesses.TryGetValue(i.Kind, out var g) || g.All.Count == 0 || g.All[0].D > Good) continue;
            // A letter; it is sure when no digit is near it, so that its word is known to be no number.
            var (c, off, r, f) = g.Letter ? g.All.First(x => !(x.C is >= '0' and <= '9')) : g.All[0];
            bool letter = g.Letter || !g.All.Any(x => x.C is >= '0' and <= '9' && x.D < Ratio * off);
            if (c is >= '0' and <= '9' || off > Possible) continue;
            double k = i.G.Height / r.Shape.H, pen = i.G.X + i.G.Width / 2 - k * (r.Shape.L + r.Shape.R) / 2;
            i.Letter = new OutlineLetter { Char = c, X0 = pen, X1 = pen + k * r.Advance, Foot = i.G.Y - k * r.Shape.T, Em = k, Bold = f.Bold, Font = ByAgreement, Score = 0.4, Sure = letter, Rivals = letter && !g.Letter ? "" : "0", Shape = i.G };
            read++;
        }
        return read;
    }

    static bool Tall(Item i, double usual) => !i.Kind.Shape.Box && i.G.Height >= 0.4 * usual && i.G.Height <= 4 * usual;

    static bool SameLine(GlyphOutline a, GlyphOutline b)
    {
        double h = Math.Min(a.Height, b.Height), dot = 1.1 + 0.05 * h;
        return Math.Abs(a.Height - b.Height) <= dot && Math.Abs(a.Y + a.Height - b.Y - b.Height) <= dot;
    }

    /// <summary>A small shape beside a digit: a point stands on the foot line, a comma hangs below it, a dash is at half height.</summary>
    static OutlineLetter? Mark(GlyphOutline g, GlyphOutline digit, OutlineLetter by)
    {
        double h = digit.Height, foot = digit.Y + h, below = g.Y + g.Height - foot, above = foot - g.Y;
        char c; bool sure = true;
        if (g.Contours.Count == 1 && g.Width <= 0.45 * h && above <= 0.36 * h && above > 0 && below < 0.45 * h)
        {
            double point = 0.04 * h + 0.75, comma = 0.09 * h + 0.75;
            c = below <= (point + comma) / 2 ? '.' : ',';
            sure = below <= point ? g.Height < 1.6 * g.Width + 1 && g.Width < 1.6 * g.Height + 1 : below >= comma && above > 0.05 * h;
        }
        else if (g.Contours.Count == 1 && g.Height <= 0.22 * h && g.Width >= 1.4 * g.Height && g.Width >= 0.2 * h && g.Width <= 0.95 * h && above > 0.25 * h && above < 0.65 * h) c = '-';
        else if (g.Contours.Count == 2 && g.Width <= 0.3 * h && Math.Abs(below) <= 0.04 * h + 0.75 && above > 0.45 * h && above < 0.9 * h && Dots(g)) c = ':';
        else return null;
        double em = by.Em, side = 0.09 * em;
        return new OutlineLetter { Char = c, X0 = g.X - side, X1 = g.X + g.Width + side, Foot = by.Foot, Em = em, Bold = by.Bold, Font = ByAgreement, Score = 0.5, Sure = sure, Rivals = sure ? "" : c == '.' ? "," : ".", Shape = g };
    }

    static bool Dots(GlyphOutline g)
    {
        var (a, b) = (new OutlineShape(new[] { g.Contours[0] }), new OutlineShape(new[] { g.Contours[1] }));
        return Math.Abs(a.H - b.H) <= 1.5 && Math.Abs(a.W - b.W) <= 1.5 && Math.Abs(a.L - b.L) <= 1.5 && Math.Max(a.T, b.T) > Math.Min(a.B, b.B);
    }

    // ---------------------------------------------------------------- which digit a shape is

    static Dictionary<Kind, Guess> Guesses(List<Kind> kinds, OutlineFonts fonts)
    {
        var probes = fonts.Probes();
        var digits = probes.SelectMany(f => f.Chars.Where(c => c.C is >= '0' and <= '9').Select(c => (Face: f, Char: c))).ToList();
        // The faces nearest to this font say what its letters look like: a shape must be a digit rather than one of them.
        var like = new Dictionary<Face, double>();
        var ink = new Dictionary<Kind, List<(char C, double D, FaceChar Ref, Face Face)>>();
        foreach (var k in kinds)
        {
            var found = Compare(k, digits);
            ink[k] = found.Best;
            foreach (var (f, a) in found.Faces) like[f] = (like.TryGetValue(f, out var o) ? o : 0) + a;
        }
        var order = like.OrderByDescending(x => x.Value).Select(x => x.Key.Family).Distinct().ToList();
        var letters = order.Take(8).Concat(probes.Where(f => f.Chars.Any(c => c.C == '\uFEE3')).Select(f => f.Family).Distinct().Take(3)).Distinct()
            .SelectMany(f => probes.Where(p => p.Family == f)).Select(fonts.Whole)
            .SelectMany(f => f.Chars.Where(c => !(c.C is >= '0' and <= '9') && !c.Shape.Box && c.C is < '\u00C0' or >= '\uFE80' and <= '\uFEFC').Select(c => (Face: f, Char: c))).ToList();

        var guesses = new Dictionary<Kind, Guess>();
        foreach (var k in kinds)
        {
            var g = new Guess { Kind = k };
            g.All = ink[k].Concat(Compare(k, letters).Best).OrderBy(x => x.D).ToList();
            guesses[k] = g;
            var ds = g.All.Where(x => x.C is >= '0' and <= '9').ToList();
            if (ds.Count == 0 || ds[0].D > Possible) continue;
            var other = g.All.FirstOrDefault(x => !(x.C is >= '0' and <= '9'));
            // A letter that is clearly nearer: not a digit.
            if (other.Ref != null && other.D * 1.25 < ds[0].D) continue;
            g.Digit = ds[0].C; g.Ref = ds[0].Ref; g.Face = ds[0].Face;
            var rivals = ds.Skip(1).Where(x => x.D < Ratio * ds[0].D).Select(x => x.C);
            g.Rivals = string.Concat(rivals.Concat(g.All.Where(x => !(x.C is >= '0' and <= '9') && x.D < Ratio * ds[0].D).Select(x => x.C)).Distinct());
            g.Sure = g.Rivals == "" && ds[0].D <= Good;
        }
        return guesses;
    }

    /// <summary>A shape that mostly stands against letters is a letter (O, l, S), however much it looks like a digit.</summary>
    static void Company(List<Item> items, Dictionary<Kind, Guess> guesses, double usual)
    {
        // An upright rectangle as high as a letter is an I, an l or an alef in every font; a 1 never is.
        bool Bar(Item i) => i.Kind.Shape.Box && i.G.Height >= 0.4 * usual && i.G.Height > 2.5 * i.G.Width;
        var tall = items.Where(i => Tall(i, usual) || Bar(i)).OrderBy(i => i.G.X).ToList();
        var score = new Dictionary<Guess, int>();
        int Says(Item i) => i.Letter != null ? IsDigit(i.Letter.Char) ? 1 : -1 : Bar(i) ? -1 : !guesses.TryGetValue(i.Kind, out var g) || g.All.Count == 0 ? 0 : g.Digit != 0 ? 1 : g.All[0].D <= Good && !g.All.Any(x => x.C is >= '0' and <= '9' && x.D < Ratio * g.All[0].D) ? -1 : 0;
        for (int a = 0; a < tall.Count; a++)
            for (int b = a + 1; b < tall.Count && tall[b].G.X < tall[a].G.X + tall[a].G.Width + 0.35 * tall[a].G.Height; b++)
            {
                var (p, q) = (tall[a], tall[b]);
                if (p.Mid < q.G.Y || p.Mid > q.G.Y + q.G.Height || Gap(p.G, q.G) > 0.35 * Math.Min(p.G.Height, q.G.Height)) continue;
                foreach (var (i, o) in new[] { (p, q), (q, p) })
                    if (i.Letter == null && guesses.TryGetValue(i.Kind, out var g) && g.Digit != 0) score[g] = (score.TryGetValue(g, out var n) ? n : 0) + Says(o);
            }
        foreach (var g in score.Where(s => s.Value < 0).Select(s => s.Key))
        {
            var letter = g.All.FirstOrDefault(x => !(x.C is >= '0' and <= '9'));
            if (letter.Ref != null && letter.D < Ratio * g.All.First(x => x.C == g.Digit).D) { g.Digit = '\0'; g.Letter = true; }
            else { g.Sure = false; g.Rivals += "?"; }
        }
    }

    /// <summary>A page has one shape for a digit (and its bold one): two unlike shapes are not one digit, and a digit already found is no rival.</summary>
    static void Exclude(List<Guess> digits)
    {
        bool Unlike(Guess a, Guess b)
        {
            var (s, t) = (a.Kind.Shape, b.Kind.Shape);
            return s.Contours != t.Contours || s.Centred(t, s.H / t.H, s.H) > 1.5 + 0.09 * s.H;
        }
        var sure = digits.Where(g => g.Sure).ToList();
        foreach (var g in digits.Where(g => !g.Sure && g.All.First(x => x.C == g.Digit).D <= Possible))
        {
            if (sure.Any(s => s.Digit == g.Digit && Unlike(s, g))) { g.Rivals += g.Rivals == "" ? "?" : ""; continue; }
            double d = g.All.First(x => x.C == g.Digit).D;
            g.Rivals = string.Concat(g.Rivals.Where(c => !(c is >= '0' and <= '9') || g.All.First(x => x.C == c).D < 1.15 * d || !sure.Any(s => s.Digit == c && Unlike(s, g))));
            g.Sure = g.Rivals == "";
        }
        foreach (var a in sure)
            foreach (var b in sure)
                if (a.Digit == b.Digit && a != b && Unlike(a, b)) { a.Sure = b.Sure = false; a.Rivals = b.Rivals = "?"; }
    }

    /// <summary>The nearest drawings of each character: first by shared ink in one box, then line to line.</summary>
    static (List<(char C, double D, FaceChar Ref, Face Face)> Best, List<(Face, double)> Faces) Compare(Kind k, List<(Face Face, FaceChar Char)> refs)
    {
        var s = k.Shape; var box = s.Boxed();
        double wide = s.W / s.H;
        var seen = new List<(Face Face, FaceChar Char, double Ink)>();
        var faces = new Dictionary<Face, double>();
        foreach (var (f, c) in refs)
        {
            double w = c.Shape.W / c.Shape.H / wide;
            if (c.Shape.Contours != s.Contours || w > 1.35 || w < 0.74) continue;
            double a = box.Alike(c.Shape.Boxed());
            if (a < 0.4) continue;
            seen.Add((f, c, a));
            if (!faces.TryGetValue(f, out var o) || a > o) faces[f] = a;
        }
        var best = new List<(char C, double D, FaceChar Ref, Face Face)>();
        double top = seen.Count == 0 ? 0 : seen.Max(x => x.Ink);
        foreach (var g in seen.GroupBy(x => x.Char.C))
        {
            var near = g.OrderByDescending(x => x.Ink).Take(3).ToList();
            if (near[0].Ink < top - 0.25) continue;
            var ds = near.Select(x => (x, D: box.Stretched(wide).Distance(x.Char.Shape.Boxed().Stretched(wide), 1, 0, 0, 0.4))).OrderBy(x => x.D).ToList();
            // One font alone is not an agreement.
            best.Add((g.Key, ds.Average(x => x.D) + (ds.Count < 3 ? 0.02 : 0), ds[0].x.Char, ds[0].x.Face));
        }
        return (best, faces.Select(x => (x.Key, x.Value)).ToList());
    }
}
