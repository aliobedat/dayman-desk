using System.Text.RegularExpressions;
namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: a picture of a receipt as text with places, without a page OCR. A till's picture is drawn by a program: its lines are
/// straight, its letters are whole. So the ink itself gives the rows and the pieces between the gaps, and each piece is read alone
/// (PrintLetters): a total stays beside its label, and a letter that touches the next row does not spoil it.
/// </summary>
public static class PictureText
{
    sealed class Row { public double Top, Bottom; public List<Spot> Spots = new(); }

    /// <summary>One piece of ink in a row, with room for how the row is high.</summary>
    public sealed class Piece
    {
        public int Left, Top, Right, Bottom, RowTop, RowBottom;
        public byte[] Ink = Array.Empty<byte>();
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
        public int Row;
        internal List<Spot> Spots = new();
        /// <summary>White between two of its digits may be a space or may be none.</summary>
        internal bool Torn;
        internal Dictionary<Spot, Spot> Whole = new();
    }

    /// <summary>A digit weaker than this in either look is a guess.</summary>
    public const float Least = 0.75f;

    /// <summary>
    /// The page as the letters say it; null without them. Every piece is looked at twice: with the room of its row, and alone, where
    /// it is a little larger. A number is sure when both looks give the same digits and signs, and every one of them clearly.
    /// </summary>
    public static ReceiptPage? Read(MonoBitmap image, PrintLetters? letters = null, IEnumerable<string>? codes = null, DigitMemory? known = null) => Read(image, letters, codes, known, out _);

    /// <summary>clear: how clearly its letters were seen, from 0 to 1. A page that stands on its head is hardly ever above Upright.</summary>
    public static ReceiptPage? Read(MonoBitmap image, PrintLetters? letters, IEnumerable<string>? codes, DigitMemory? known, out double clear)
    {
        var seen = Look(image, letters, known);
        clear = seen?.Clear ?? 0;
        return seen?.Page(codes);
    }

    /// <summary>One piece as one reader saw it. Looks: its digits and signs in both looks; Whole: nothing in its ink speaks against them.</summary>
    internal sealed record Saw(Piece P, string Text, bool Number, bool Sure, bool Torn, bool Whole, float Least, string First, string Second);

    /// <summary>A picture as one reader saw it, piece by piece.</summary>
    public sealed class Seen
    {
        internal List<Saw> All = new();
        internal List<IReadOnlyList<DigitShapes.Glyph>> Numbers = new();
        internal double Width;
        public double Clear { get; internal set; }

        public ReceiptPage Page(IEnumerable<string>? codes) => Of(All, Numbers, Width, codes);

        /// <summary>
        /// What two readers say together, number by number: both looks of both give the same digits and signs, then they stand, however
        /// faint one of them was to one reader. Where they differ the clearer one is written, and nobody is sure.
        /// </summary>
        public static ReceiptPage? Together(Seen? one, Seen? two, IEnumerable<string>? codes)
        {
            if (one == null || two == null || one.All.Count != two.All.Count) return null;
            var all = one.All.Zip(two.All, (a, b) =>
            {
                if (!a.Number && !b.Number) return a.Least >= b.Least ? a : b;
                string digits = Digits(a.Text);
                bool same = a.Number && b.Number && digits == Digits(b.Text);
                bool four = same && a.First == a.Second && b.First == b.Second && a.First == b.First && digits == a.First && !a.Torn && !b.Torn && a.Whole && b.Whole && Math.Max(a.Least, b.Least) >= Least && Math.Min(a.Least, b.Least) >= Faint;
                return (a.Least >= b.Least ? a : b) with { Sure = same ? a.Sure || b.Sure || four : false, Torn = a.Torn || b.Torn };
            }).ToList();
            return Of(all, one.Numbers, one.Width, codes);
        }

        static ReceiptPage Of(List<Saw> all, List<IReadOnlyList<DigitShapes.Glyph>> numbers, double width, IEnumerable<string>? codes)
        {
            var runs = new List<TextRun>();
            foreach (var x in all)
            {
                string text = Logical(x.Text);
                if (text.Length > 0) runs.Add(new TextRun(text, x.P.Left, x.P.RowTop, x.P.Width, Math.Max(1, x.P.RowBottom - x.P.RowTop + 1)) { Sure = x.Sure && !GluedRx.IsMatch(text), Torn = x.Torn });
            }
            return new ReceiptPage(Mended(runs), "ocr", exact: false, width, codes) { Digits = numbers };
        }
    }

    static readonly System.Threading.Tasks.ParallelOptions Side = new() { MaxDegreeOfParallelism = Math.Min(4, Math.Max(2, Environment.ProcessorCount - 1)) };

    /// <summary>A digit fainter than this to one reader is not helped by the other.</summary>
    const float Faint = 0.4f;

    /// <summary>The picture as these letters see it; null without them.</summary>
    public static Seen? Look(MonoBitmap image, PrintLetters? letters, DigitMemory? known)
    {
        letters ??= PrintLetters.Shipped;
        if (letters == null) return null;
        var pieces = Pieces(image);
        var all = new (Piece P, PrintLetters.Said A, PrintLetters.Said? B, DigitShapes.Glyph?[] Shapes)[pieces.Count];
        // Each piece is read by itself: on two or more cores side by side, never on all of them where the till itself works.
        System.Threading.Tasks.Parallel.For(0, pieces.Count, Side, i =>
        {
            var p = pieces[i];
            int row = p.RowBottom - p.RowTop + 1, above = Math.Max(0, p.Top - p.RowTop);
            var a = Look(letters, p, above, Math.Max(p.Height, (int)(0.75 * row)));
            if (!a.Text.Any(char.IsDigit)) { all[i] = (p, a, null, Array.Empty<DigitShapes.Glyph?>()); return; }
            var b = Look(letters, p, above, Math.Max(p.Height, row / 2));
            if (Weakest(b) > Weakest(a) && Digits(a.Text) != Digits(b.Text)) (a, b) = (b, a);
            all[i] = (p, a, b, Shapes(p, a));
        });
        var result = new Seen { Width = image.Width };
        var each = all.SelectMany(x => x.A.Sure).ToList();
        if (each.Count > 0) result.Clear = each.Average();
        DigitShapes.Check(all.SelectMany(x => x.Shapes).Where(g => g != null).Select(g => g!).Concat(known?.Known() ?? Enumerable.Empty<DigitShapes.Glyph>()).ToList());
        foreach (var (p, a, b, shapes) in all)
        {
            if (b is not { } second)
            {
                result.All.Add(new Saw(p, a.Text, false, false, false, true, a.Sure.Length == 0 ? 0 : a.Sure.Average(), "", ""));
                continue;
            }
            var chars = a.Text.ToCharArray();
            var weak = (float[])a.Sure.Clone();
            bool backed = true;
            for (int i = 0; i < chars.Length; i++)
            {
                if (shapes[i] is { } g) (chars[i], weak[i]) = (g.Char, g.Sure);
                if (char.IsDigit(chars[i])) backed &= shapes[i] is { Backed: true };
            }
            string seen = new(chars);
            // Its numbers, for the shop's memory: digits with only marks between them, each on a shape of its own.
            for (int i = 0; i < chars.Length;)
            {
                if (!char.IsDigit(chars[i])) { i++; continue; }
                var number = new List<DigitShapes.Glyph?>();
                for (; i < chars.Length && (char.IsDigit(chars[i]) || chars[i] is '.' or ',' or '٫' or '٬'); i++) if (char.IsDigit(chars[i])) number.Add(shapes[i]);
                if (number.All(g => g != null)) result.Numbers.Add(number.Select(g => g!).ToList());
            }
            bool torn = p.Torn || Twofold(seen), whole = Whole(p, a);
            float least = Weakest(new PrintLetters.Said(seen, weak, a.At));
            bool sure = !torn && whole && least >= Least && (Digits(seen) == Digits(second.Text) ? backed || Clear(second) : false);
            result.All.Add(new Saw(p, seen, true, sure, torn, whole, least, Digits(a.Text), Digits(second.Text)));
        }
        return result;
    }

    static readonly Regex DotZeroRx = new(@"(?<=[٠-٩٫٬,]\.*)\.(?=[٠-٩٫٬.]|$)|(?<![٠-٩A-Za-zء-ي.])\.(?=[٠-٩٫])", RegexOptions.Compiled);
    /// <summary>«الرقم التسلسلي٤٤٠»: the label's own dot («التسلسلي. ٤٤») or a zero, nobody knows.</summary>
    static readonly Regex GluedRx = new(@"[ء-ي][٠-٩]+٠$", RegexOptions.Compiled);
    static readonly Regex IndicDotRx = new(@"(?<![٠-٩.])[٠-٩]{1,3}\.[٠-٩]{2,3}(?![٠-٩.])", RegexOptions.Compiled);
    static readonly Regex PointRx = new(@"[٠-٩]٫[٠-٩]", RegexOptions.Compiled);
    static readonly Regex CommaRx = new(@"(?<=(?<![٠-٩٫٬,.])[٠-٩]{1,3})[,٬](?=[٠-٩.]{2,3}(?![٠-٩٫٬,.]))", RegexOptions.Compiled);
    static readonly Regex BothRx = new(@"[٠-٩][,٬][٠-٩]{3}[,٬٫.]", RegexOptions.Compiled);
    static readonly Regex IndicMoneyRx = new(@"[٠-٩][٫,][٠-٩]{2,3}(?![٠-٩])", RegexOptions.Compiled);

    /// <summary>What only the whole page tells: which dots are zeros, and which letters are the lines of a table.</summary>
    public static List<TextRun> Mended(List<TextRun> runs)
    {
        // «٣,٣٢٥» beside «٧٧٫٦٦٤»: one mark, read in two ways. Told apart, one of them would part thousands and make 77.664 a 77664.
        // (Not where one number holds both, «١,٢٣٤٫٥٠٠»: there they are two marks.)
        int points = runs.Count(r => PointRx.IsMatch(r.Text)), commas = runs.Count(r => CommaRx.IsMatch(r.Text));
        if (commas > 0 && points >= 3 && points * 5 >= commas && !runs.Any(r => BothRx.IsMatch(r.Text)))
            runs = runs.Select(r => CommaRx.IsMatch(r.Text) ? new TextRun(CommaRx.Replace(r.Text, "٫"), r.X, r.Y, r.Width, r.Height, r.Bold) { Sure = r.Sure, Torn = r.Torn } : r).ToList();
        // «٣٣٧٢.٤٩» on a paper whose amounts are «٩٫٣٧٥»: its marks are «٫», so a dot among such digits is a «٠».
        // (Another till prints «٩.٣٧٥»: there the dot is the mark itself.)
        if (runs.Count(r => IndicMoneyRx.IsMatch(r.Text)) is >= 4 and var marks && marks >= 4 * runs.Count(r => IndicDotRx.IsMatch(r.Text)))
            runs = runs.Select(r => r.Text.IndexOf('.') >= 0 && r.Text.Any(c => c is >= '٠' and <= '٩') && !r.Text.Any(c => c is >= '0' and <= '9') && DotZeroRx.Replace(r.Text, "٠") is var t && t != r.Text
                ? new TextRun(t, r.X, r.Y, r.Width, r.Height, r.Bold) { Torn = r.Torn } : r).ToList();
        // The upright line between two columns is read as «I» in row after row. (Never a digit: a column of ones is one.)
        bool Line(TextRun r) => r.Text is "I" or "|" or "l" or "T" or "إ" or "ا" or "أ" or "J_" or "[" or "]" && r.Width < 0.8 * r.Height;
        var lines = runs.Where(Line).ToList();
        var drawn = lines.Where(a => lines.Count(b => Math.Abs(a.X + a.Width / 2 - b.X - b.Width / 2) < 5) >= 3).ToList();
        return drawn.Count < 3 ? runs : runs.Where(r => !drawn.Contains(r)).ToList();
    }

    /// <summary>Reads a few shapes that mean nothing, so that the first receipt of the day does not wait for the program to get ready.</summary>
    public static void Warm()
    {
        var m = new MonoBitmap(200, 60);
        for (int y = 20; y < 44; y++) for (int i = 0; i < 8; i++) for (int x = 0; x < 10; x++) if (x < 3 || y < 23 || (i + y) % 7 == 0) m.Pixels[y * 200 + 10 + i * 16 + x] = 1;
        Read(m);
    }

    /// <summary>Every shape as tall as a digit that stands among the digits was read as something, and none holds two digits read as one.</summary>
    static bool Whole(Piece p, PrintLetters.Said said)
    {
        var at = said.At.Select((x, i) => (X: p.Left + x * p.Width, Char: said.Text[i])).Where(c => c.Char != ' ').ToList();
        var digits = at.Where(c => char.IsDigit(c.Char)).ToList();
        var under = digits.Select(d => Under(p, d.X)).Where(s => s != null).Select(s => s!).ToList();
        if (under.Count == 0) return true;
        double high = under.Select(s => s.High).OrderBy(h => h).ElementAt(under.Count / 2), wide = under.Select(s => s.Wide).OrderBy(w => w).ElementAt(under.Count / 2);
        double from = digits.Min(d => d.X) - 1.2 * high, to = digits.Max(d => d.X) + 1.2 * high;
        foreach (var s in p.Spots.Select(q => p.Whole.TryGetValue(q, out var w) ? w : q).Distinct())
        {
            if (s.High < 0.6 * high || s.Right < from || s.Left > to) continue;
            int on = at.Count(c => s.Left - 1.5 <= c.X && c.X <= s.Right + 1.5);
            if (on == 0 || on == 1 && under.Contains(s) && s.Wide > 1.55 * wide && s.Wide > 0.95 * high) return false;
        }
        return true;
    }

    /// <summary>The shape at a place of a piece, with its broken parts: a thin «7» of light print may be a bar over a stroke.</summary>
    static Spot? Under(Piece p, double x)
    {
        // (The one it is in the middle of; a small part of a broken letter only when nothing taller is there.)
        var here = p.Spots.Where(q => q.Left - 1.5 <= x && x <= q.Right + 1.5).ToList();
        int tall = here.Count == 0 ? 0 : here.Max(q => q.High);
        var s = here.OrderBy(q => Math.Abs((q.Left + q.Right) / 2.0 - x) + (q.High * 2 < tall && q.Left <= x && x <= q.Right && here.Any(o => o.High == tall && o.Left <= x && x <= o.Right) ? 1000 : 0)).FirstOrDefault();
        if (s == null) return null;
        if (p.Whole.TryGetValue(s, out var whole)) return whole;
        var parts = p.Spots.Where(q => q == s || Math.Min(q.Right, s.Right) - Math.Max(q.Left, s.Left) + 1 >= 0.6 * Math.Min(q.Wide, s.Wide)).ToList();
        if (parts.Count > 1)
        {
            whole = new Spot { Left = parts.Min(q => q.Left), Right = parts.Max(q => q.Right), Top = parts.Min(q => q.Top), Bottom = parts.Max(q => q.Bottom), Ink = parts.Sum(q => q.Ink) };
            whole.Runs.AddRange(parts.SelectMany(q => q.Runs));
        }
        else whole = s;
        foreach (var q in parts) p.Whole[q] = whole;
        return whole;
    }

    /// <summary>For each digit of a piece the one shape it stands on, null when it shares it with another character.</summary>
    static DigitShapes.Glyph?[] Shapes(Piece p, PrintLetters.Said said)
    {
        var on = new Spot?[said.Text.Length];
        for (int i = 0; i < on.Length; i++)
        {
            if (said.Text[i] == ' ') continue;
            double x = p.Left + said.At[i] * p.Width;
            on[i] = Under(p, x);
        }
        return on.Select((s, i) =>
        {
            if (s == null || !char.IsDigit(said.Text[i]) || on.Count(o => o == s) > 1) return null;
            var g = new DigitShapes.Glyph { Char = said.Text[i], Sure = said.Sure[i], W = s.Wide, H = s.High, Black = s.Ink, Ink = new byte[s.Wide * s.High] };
            foreach (var (y, from, to) in s.Runs) for (int x = from; x <= to; x++) g.Ink[(y - s.Top) * s.Wide + x - s.Left] = 1;
            return g;
        }).ToArray();
    }

    static PrintLetters.Said Look(PrintLetters letters, Piece p, int above, int high)
    {
        int up = Math.Min(high - p.Height, above);
        var ink = new byte[p.Width * high];
        Array.Copy(p.Ink, 0, ink, up * p.Width, p.Ink.Length);
        return Spaced(Arabic(letters.Read(ink, p.Width, high), p), p);
    }

    static bool IsArabic(char c) => c is >= '٠' and <= '٩';

    /// <summary>
    /// Among Arabic digits a bar is «١», a «V» is «٧», and a dot is told by where it stands: «٠» in the middle of the digits' height,
    /// a point on their foot.
    /// </summary>
    static PrintLetters.Said Arabic(PrintLetters.Said s, Piece p)
    {
        Spot? On(int i) { double x = p.Left + s.At[i] * p.Width; return Under(p, x); }
        var full = Enumerable.Range(0, s.Text.Length).Where(i => s.Text[i] is >= '١' and <= '٩').Select(On).Where(q => q != null).Select(q => q!).ToList();
        if (full.Count == 0) return s;
        double top = full.Average(q => q.Top), foot = full.Average(q => q.Bottom), high = Math.Max(1, foot - top);
        var text = s.Text.ToCharArray();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool among = i > 0 && (IsArabic(text[i - 1]) || text[i - 1] is '٫' or '٬' or '.' or ',') || i + 1 < text.Length && (IsArabic(text[i + 1]) || text[i + 1] is '٫' or '٬' or '.' or ',') || text.Length <= 2;
            if (!among) continue;
            // («١QD» after a number is IQD.)
            if (c is 'I' or 'l' or 'i' or '|' or '1' or '١' && i + 2 < text.Length && text[i + 1] == 'Q' && text[i + 2] == 'D') text[i] = 'I';
            else if (c is 'I' or 'l' or 'i' or '|' or '1') text[i] = '١';
            else if (c == 'V') text[i] = '٧';
            else if (c is '٫' or '٬' && On(i) is { } mark && mark.High < 0.7 * high)
            {
                double at = ((mark.Top + mark.Bottom) / 2.0 - top) / high;
                if (at < 0.4) text[i] = '٬'; else if (at > 0.75) text[i] = '٫';
            }
            else if (c is '.' or '٠' && On(i) is { } dot && dot.High < 0.5 * high)
            {
                double at = ((dot.Top + dot.Bottom) / 2.0 - top) / high;
                if (at < 0.7) text[i] = '٠'; else if (at > 0.8) text[i] = '.';
            }
        }
        return new PrintLetters.Said(new string(text), s.Sure, s.At);
    }

    /// <summary>
    /// A space beside a digit is told by the white itself, measured against the height of the digits: a thin «1» and a small «٠» have
    /// more white around them than others, but less than a space («872 1» is 8721, «#23112Cash» two words).
    /// </summary>
    static PrintLetters.Said Spaced(PrintLetters.Said s, Piece p)
    {
        var highs = new List<int>();
        for (int i = 0; i < s.Text.Length; i++)
            if (char.IsDigit(s.Text[i]) && Under(p, p.Left + s.At[i] * p.Width) is { } on) highs.Add(on.High);
        if (highs.Count == 0) return s;
        // From middle to middle digits stand at one step, or at a shorter one beside a «1»: a space makes it half as long again.
        double Middle(int i) { double x = p.Left + s.At[i] * p.Width; return p.Spots.Where(q => q.Left - 1 <= x && x <= q.Right + 1 && q.Wide < 1.2 * q.High + 3).Select(q => (q.Left + q.Right) / 2.0).DefaultIfEmpty(x).First(); }
        var steps = new List<double>();
        for (int i = 0, last = -1; i < s.Text.Length; i++)
        {
            if (s.Text[i] == ' ') continue;
            if (last >= 0 && char.IsDigit(s.Text[i]) && char.IsDigit(s.Text[last])) steps.Add(Middle(i) - Middle(last));
            last = i;
        }
        steps.Sort();
        double step = steps.Count >= 2 ? steps[(int)(0.6 * (steps.Count - 1))] : 0;
        highs.Sort();
        double high = highs[(int)Math.Round(0.8 * (highs.Count - 1))];
        static bool Thin(char c) => c is '1' or '١' or '٠' or 'I' or 'l' or 'i' or 'ا';
        var text = new System.Text.StringBuilder();
        List<float> sure = new(), at = new();
        void Put(char c, float q, float x) { text.Append(c); sure.Add(q); at.Add(x); }
        for (int i = 0; i < s.Text.Length; i++)
        {
            char c = s.Text[i];
            int before = c == ' ' ? i - 1 : i, k = c == ' ' ? i + 1 : i; // the characters on both sides of a space, or of none
            if (c != ' ' && (i == 0 || s.Text[i - 1] == ' ')) { Put(c, s.Sure[i], s.At[i]); continue; }
            if (c != ' ') before = i - 1;
            if (before >= 0 && k < s.Text.Length)
            {
                char a = s.Text[before], b = s.Text[k];
                bool digits = char.IsDigit(a) && char.IsDigit(b), edge = char.IsDigit(a) != char.IsDigit(b) && char.IsLetterOrDigit(a) && char.IsLetterOrDigit(b);
                if (digits || edge && (c != ' ' || a is >= 'A' and <= 'Z' || b is >= 'A' and <= 'Z'))
                {
                    double white = White(p, s.At[before], s.At[k]) / high;
                    bool space = white >= (Thin(a) || Thin(b) ? 0.52 : 0.38) && (!digits || (step > 0 ? Middle(k) - Middle(before) >= 1.4 * step : white >= 0.7));
                    double steps1 = step > 0 ? (Middle(k) - Middle(before)) / step : 0;
                    if (digits && (step > 0 ? steps1 is > 1.28 and < 1.6 && white >= 0.36 : white is > 0.45 and < 1.1)) p.Torn = true;
                    if (c == ' ') { if (space || !digits && white >= 0.3) Put(c, s.Sure[i], s.At[i]); continue; }
                    if (space) Put(' ', s.Sure[i], (s.At[before] + s.At[k]) / 2);
                }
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

    /// <summary>
    /// What reads in two ways however clear its dots are: a code of mixed letters and digits with an «O», «0», «I» or «1» in it, both
    /// kinds of digits in one number, and three digits after a space (a thousand, or another number).
    /// </summary>
    static bool Twofold(string s)
    {
        foreach (var word in s.Split(' '))
        {
            int turns = 0;
            for (int i = 1; i < word.Length; i++) if (char.IsDigit(word[i]) && word[i - 1] is >= 'A' and <= 'z' && char.IsLetter(word[i - 1]) || char.IsDigit(word[i - 1]) && word[i] is >= 'A' and <= 'z' && char.IsLetter(word[i])) turns++;
            if (turns >= 2 && word.Any(c => c is 'O' or '0' or 'I' or 'l' or '1' or 'Q' or 'D') && !word.EndsWith("QD", StringComparison.Ordinal) && !word.EndsWith("JD", StringComparison.Ordinal)) return true;
            if (word.Any(IsArabic) && word.Any(c => c is >= '0' and <= '9')) return true;
        }
        for (int i = 1; i + 3 < s.Length; i++)
            if (s[i] == ' ' && char.IsDigit(s[i - 1]) && char.IsDigit(s[i + 1]) && char.IsDigit(s[i + 2]) && char.IsDigit(s[i + 3]) && !s.Skip(i + 4).SkipWhile(char.IsDigit).Take(1).Any(c => c is ':' or '/' or '-' or '.')) return true;
        return false;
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
        var spots = Spot.Of(PictureClean.Clean(image));
        double letter = Spot.Usual(spots);
        spots = spots.Where(s => s.High <= 160 && s.High <= 7 * letter && !(s.High <= 3 && s.Wide > 60)).ToList();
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
        var p = new Piece { Left = part.Min(s => s.Left), Right = part.Max(s => s.Right), Top = part.Min(s => s.Top), Bottom = part.Max(s => s.Bottom), RowTop = rowTop, RowBottom = rowBottom, Row = row, Spots = part };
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
        double usual = Spot.Usual(spots);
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
        // A letter that hangs under the line («ر», «و») began a row of its own: it stands in a gap of the row it hangs from.
        foreach (var r in rows.Where(r => r.Spots.Count <= 3).ToList())
        {
            var home = rows.Where(o => o != r && o.Spots.Count >= 3 * r.Spots.Count && Math.Min(o.Bottom, r.Bottom) - Math.Max(o.Top, r.Top) + 1 >= 0.35 * (r.Bottom - r.Top + 1)
                    && r.Spots.All(s => !o.Spots.Any(t => Math.Min(s.Right, t.Right) - Math.Max(s.Left, t.Left) + 1 > 0.4 * Math.Min(s.Wide, t.Wide)))
                    && r.Spots.All(s => o.Spots.Any(t => Math.Max(t.Left - s.Right, s.Left - t.Right) < usual)))
                .OrderByDescending(o => Math.Min(o.Bottom, r.Bottom) - Math.Max(o.Top, r.Top)).FirstOrDefault();
            if (home == null) continue;
            home.Spots.AddRange(r.Spots);
            rows.Remove(r);
        }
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
}
