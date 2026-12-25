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

    static int ByConsensus(List<Item> items, OutlineFonts fonts, OutlineMemory? learned, double usual)
    {
        var open = items.Where(i => i.Letter == null).ToList();
        var kinds = open.Where(i => Tall(i, usual)).Select(i => i.Kind).Distinct().ToList();
        if (kinds.Count == 0 || kinds.Count > 400) return 0;
        var guesses = Guesses(kinds, fonts);
        Company(items, guesses, usual);
        if (learned?.Face() is { } own) foreach (var g in guesses.Values.Where(g => g.Digit != 0 && !g.Sure)) Known(g, own);
        Exclude(guesses.Values.Where(g => g.Digit != 0).ToList());

        // A small round letter is not as high as the digits of its line: there a nought it is, though not a sure one.
        foreach (var i in open)
            if (guesses.TryGetValue(i.Kind, out var g) && g.Digit == 0 && !g.Letter && g.All.FirstOrDefault(x => x.C is >= '0' and <= '9') is { Ref: not null, D: <= Possible } z
                && open.Any(o => guesses.TryGetValue(o.Kind, out var d) && d.Sure && SameLine(o.G, i.G)))
            { g.Digit = z.C; g.Ref = z.Ref; g.Face = z.Face; g.Sure = false; g.Rivals = g.All[0].C.ToString(); }

        int read = 0;
        var numbers = Numbers(open, guesses);
        // Where a font of this PC reads the numbers of a line, a digit it does not know is not one of its digits.
        var byFont = items.Where(i => i.Letter is { } l && IsDigit(l.Char)).Select(i => i.G).ToList();
        var longer = numbers.Where(n => n.Count(x => x.Mark == null) > 1).Select(n => n.First(x => x.Mark == null).Item.G).ToList();
        foreach (var n in numbers)
        {
            var digits = n.Where(x => x.Mark == null).ToList();
            double h = Middle(digits.Select(x => x.Item.G.Height)), em = h / DigitHeight, foot = Middle(digits.Select(x => x.Item.G.Y + x.Item.G.Height));
            // One digit alone must stand like the numbers of its row, or it may be a letter that looks like one.
            bool stands = digits.Count > 1 || longer.Any(o => SameLine(o, digits[0].Item.G)), bold = digits.Count(x => guesses[x.Item.Kind].Face.Bold) * 2 > digits.Count;
            bool foreign = n.Any(x => x.Item.Broken) || byFont.Any(o => digits.Any(x => Math.Abs(x.Item.Mid - o.Y - o.Height / 2) <= 0.5 * o.Height));
            for (int i = 0; i < n.Count; i++)
            {
                var (item, mark) = n[i];
                var g = mark == null ? guesses[item.Kind] : null;
                // How wide the unknown font sets a digit is not known: the letters of one number touch each other half way.
                double left = i == 0 ? item.G.X - 0.06 * h : (n[i - 1].Item.G.X + n[i - 1].Item.G.Width + item.G.X) / 2;
                double right = i == n.Count - 1 ? item.G.X + item.G.Width + 0.06 * h : (item.G.X + item.G.Width + n[i + 1].Item.G.X) / 2;
                item.Letter = new OutlineLetter
                {
                    Char = g?.Digit ?? mark!.Value.C, X0 = left, X1 = right, Foot = foot, Em = em, Bold = bold, Font = ByAgreement, Score = 0.5,
                    Foreign = foreign, Sure = !foreign && (g != null ? g.Sure && stands : mark!.Value.Sure), Rivals = g != null ? g.Rivals : mark!.Value.Sure ? "" : mark.Value.C == '.' ? "," : ".", Shape = item.G,
                };
                read++;
            }
        }
        foreach (var i in open.Where(i => i.Letter == null))
        {
            if (!guesses.TryGetValue(i.Kind, out var g) || g.All.Count == 0 || g.All[0].D > Good) continue;
            // A letter; it is sure when no digit is near it, so that its word is known to be no number.
            var (c, off, r, f) = g.Letter ? g.All.First(x => !(x.C is >= '0' and <= '9')) : g.All[0];
            bool letter = g.Letter || !g.All.Any(x => x.C is >= '0' and <= '9' && x.D < Ratio * off);
            if (c is >= '0' and <= '9' || off > Possible) continue;
            // A sign beside a number that was not taken as one of its marks stays unread: the number is then in doubt.
            if (!char.IsLetter(c) && c != '%' && numbers.Any(n => n.Any(x => SameHeight(x.Item, i) && Gap(x.Item.G, i.G) < 0.35 * x.Item.G.Height))) continue;
            double k = i.G.Height / r.Shape.H, pen = i.G.X + i.G.Width / 2 - k * (r.Shape.L + r.Shape.R) / 2;
            i.Letter = new OutlineLetter { Char = c, X0 = pen, X1 = pen + k * r.Advance, Foot = i.G.Y - k * r.Shape.T, Em = k, Bold = f.Bold, Font = ByAgreement, Score = 0.4, Sure = letter, Rivals = letter && !g.Letter ? "" : "0", Shape = i.G };
            read++;
        }
        return read;
    }

    /// <summary>A digit the consensus was not sure of, but this shop's own papers have the same shape, proved, for the same digit and near no other.</summary>
    static void Known(Guess g, Face own)
    {
        var fits = new List<Fit>();
        Lie(g.Kind, own, fits);
        if (fits.Count == 0 || fits.Any(f => f.Char.C != g.Digit)) return;
        g.Sure = true; g.Rivals = "";
    }

    static bool SameHeight(Item digit, Item i) => i.G.Y < digit.G.Y + digit.G.Height && i.G.Y + i.G.Height > digit.G.Y;

    static double Middle(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }

    /// <summary>
    /// The numbers: digits side by side with the marks between them. The step from digit to digit is measured on the page itself
    /// (nearly every font has one for all ten): a space makes it half as long again, a mark is nearer than a digit.
    /// </summary>
    static List<List<(Item Item, (char C, bool Sure)? Mark)>> Numbers(List<Item> open, Dictionary<Kind, Guess> guesses)
    {
        bool Digit(Item i) => guesses.TryGetValue(i.Kind, out var g) && g.Digit != 0;
        static double Mid(Item i) => i.G.X + i.G.Width / 2;
        var digits = open.Where(Digit).OrderBy(i => i.G.X).ToList();
        var steps = new List<(double Step, bool Clean)>();
        for (int a = 0; a < digits.Count; a++)
            for (int b = a + 1; b < digits.Count && digits[b].G.X < digits[a].G.X + 2 * digits[a].G.Height; b++)
                if (SameLine(digits[a].G, digits[b].G) && Gap(digits[a].G, digits[b].G) < 0.6 * digits[a].G.Height)
                {
                    steps.Add(((Mid(digits[b]) - Mid(digits[a])) / digits[b].G.Height, guesses[digits[a].Kind].Digit != '1' && guesses[digits[b].Kind].Digit != '1' && Gap(digits[a].G, digits[b].G) < 0.35 * digits[a].G.Height));
                    break;
                }
        double step = steps.Count(s => s.Clean) >= 3 ? Middle(steps.Where(s => s.Clean).Select(s => s.Step)) : steps.Count > 0 ? Math.Min(0.85, Middle(steps.Select(s => s.Step))) : 0.77;

        var all = new List<List<(Item Item, (char C, bool Sure)? Mark)>>();
        foreach (var i in open.OrderBy(Mid))
        {
            bool digit = Digit(i), taken = false;
            for (int n = all.Count - 1; n >= 0 && !taken; n--)
            {
                var number = all[n];
                var (last, mark) = number[number.Count - 1];
                double way = Mid(i) - Mid(last);
                if (mark == null)
                {
                    double h = last.G.Height;
                    if (digit && SameLine(last.G, i.G))
                    {
                        // Between a step and a step with a space: nobody knows whether it is one number.
                        if (way > (step + 0.12) * h && way < (step + 0.23) * h) last.Broken = i.Broken = true;
                        if (way <= (step + 0.17) * h) { number.Add((i, null)); taken = true; }
                    }
                    if (!taken && way <= 1.08 * step * h && Mark(i.G, last.G) is { } m) { number.Add((i, m)); taken = true; }
                }
                else if (digit && way <= 1.08 * step * i.G.Height && Mark(last.G, i.G) is { } m && (number.Count == 1 || SameLine(number[number.Count - 2].Item.G, i.G)))
                {
                    // Old-style figures hang below the line: what is a point for one and a comma for the other is not sure.
                    number[number.Count - 1] = (last, m.C == mark.Value.C ? (m.C, m.Sure && mark.Value.Sure) : (mark.Value.C, false));
                    number.Add((i, null));
                    taken = true;
                }
            }
            if (taken) continue;
            // Something else close behind a digit: whatever follows, this number is not sure.
            if (!digit && all.LastOrDefault(n => n[n.Count - 1] is { Mark: null } e && i.Mid > e.Item.G.Y && i.Mid < e.Item.G.Y + 1.1 * e.Item.G.Height && Mid(i) > Mid(e.Item) && Gap(i.G, e.Item.G) < 0.25 * e.Item.G.Height
                && open.Any(o => Digit(o) && SameLine(o.G, e.Item.G) && Mid(o) > Mid(i) && Gap(o.G, i.G) < 0.25 * o.G.Height)) is { } broken) { broken.Add((i, ('?', false))); continue; }
            if (digit) all.Add(new() { (i, null) });
            // A mark before a number (a minus): it waits for its digit.
            else if (i.G.Contours.Count == 1) all.Add(new() { (i, ('-', true)) });
        }
        // A mark without a digit, or after the last one (a full stop, the colon of a label), is not a part of a number.
        foreach (var n in all) while (n.Count > 0 && n[n.Count - 1].Mark is { } m && (n.Count == 1 || m.C != '-')) n.RemoveAt(n.Count - 1);
        // Alone and not of the size of the digits around: no digit.
        return all.Where(n => n.Count > 0).ToList();
    }

    static bool Tall(Item i, double usual) => !i.Kind.Shape.Box && i.G.Height >= 0.4 * usual && i.G.Height <= 4 * usual;

    static bool SameLine(GlyphOutline a, GlyphOutline b)
    {
        double h = Math.Min(a.Height, b.Height), dot = 1.1 + 0.05 * h;
        return Math.Abs(a.Height - b.Height) <= dot && Math.Abs(a.Y + a.Height - b.Y - b.Height) <= dot;
    }

    /// <summary>A small shape beside a digit: a point stands on the foot line, a comma hangs below it, a dash is at half height.</summary>
    static (char C, bool Sure)? Mark(GlyphOutline g, GlyphOutline digit)
    {
        double h = digit.Height, foot = digit.Y + h, below = g.Y + g.Height - foot, above = foot - g.Y;
        if (g.Contours.Count == 1 && g.Width <= 0.45 * h && above <= 0.36 * h && above > 0 && below < 0.45 * h && below > -0.12 * h - 1)
        {
            double point = 0.04 * h + 0.75, comma = 0.09 * h + 0.75;
            return below <= (point + comma) / 2 ? ('.', below <= point && g.Height < 1.6 * g.Width + 1 && g.Width < 1.6 * g.Height + 1) : (',', below >= comma && above > 0.05 * h);
        }
        if (g.Contours.Count == 1 && g.Height <= 0.22 * h && g.Width >= 1.4 * g.Height && g.Width >= 0.2 * h && g.Width <= 0.95 * h && above > 0.25 * h && above < 0.65 * h) return ('-', true);
        if (g.Contours.Count == 2 && g.Width <= 0.3 * h && below <= 0.04 * h + 0.75 && below > -0.3 * h && above > 0.45 * h && above < 0.95 * h && Dots(g)) return (':', true);
        // A stroke as high as a digit or higher, leaning to the right.
        if (g.Contours.Count == 1 && g.Height >= 0.95 * h && g.Height <= 1.5 * h && g.Width >= 0.25 * h && g.Width <= 0.75 * h && Math.Abs(below) <= 0.3 * h && above >= 0.9 * h && Slash(g)) return ('/', true);
        return null;
    }

    static bool Slash(GlyphOutline g)
    {
        // Every point is near the line from the lower left to the upper right corner.
        double w = g.Width, h = g.Height, len = Math.Sqrt(w * w + h * h);
        return g.Contours[0].All(p => Math.Abs((p.X - g.X) * h + (p.Y - g.Y - h) * w) / len <= 0.22 * h);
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
            if (w > 1.35 || w < 0.74 || c.Shape.Boxed().Seen().Contours != box.Seen().Contours) continue;
            double a = box.Alike(c.Shape.Boxed());
            if (a < 0.4) continue;
            seen.Add((f, c, a));
            if (!faces.TryGetValue(f, out var o) || a > o) faces[f] = a;
        }
        var best = new List<(char C, double D, FaceChar Ref, Face Face)>();
        foreach (var near in seen.GroupBy(x => x.Char.C).Select(g => g.OrderByDescending(x => x.Ink).Take(3).ToList()).OrderByDescending(n => n[0].Ink).Take(10))
        {
            var ds = near.Select(x => (x, D: box.Stretched(wide).Distance(x.Char.Shape.Boxed().Stretched(wide), 1, 0, 0, 0.4))).OrderBy(x => x.D).ToList();
            // One font alone is not an agreement.
            best.Add((near[0].Char.C, ds.Average(x => x.D) + (ds.Count < 3 ? 0.02 : 0), ds[0].x.Char, ds[0].x.Face));
        }
        return (best, faces.Select(x => (x.Key, x.Value)).ToList());
    }
}
