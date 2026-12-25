using System.Text;

namespace DaymanDesk.Core;

/// <summary>The text records of an EMF page: every letter with its own place.</summary>
internal sealed partial class EmfPage
{
    sealed class FontObject
    {
        public SpoolFont Font = new();
        /// <summary>Degrees, against the clock.</summary>
        public double Turn;
        /// <summary>The font itself, when the job carries it.</summary>
        public TrueTypeFont? Inside;
        public string Key = "";
        public readonly Dictionary<ushort, string> Glyphs = new();
    }

    const uint OpaqueRect = 0x2, ClippedText = 0x4, GlyphIndex = 0x10, RtlReading = 0x80, NoRect = 0x100, SmallChars = 0x200, AsIs = 0x1000, WithY = 0x2000;
    const uint AlignMove = 1, AlignRight = 2, AlignCenter = 6, AlignBottom = 8, AlignFoot = 24, AlignRtl = 0x100;

    FontObject ReadFont(int o)
    {
        var face = new StringBuilder();
        for (int i = 0; i < 32; i++)
        {
            char c = (char)S(o + 28 + i * 2);
            if (c == 0) break;
            face.Append(c);
        }
        return Named(new SpoolFont { Face = face.ToString(), Height = I(o), Weight = I(o + 16), Italic = _d[o + 20] != 0, Charset = _d[o + 23] }, I(o + 8) / 10.0);
    }

    FontObject Named(SpoolFont f, double turn) => new()
    { Font = f, Turn = turn, Key = f.Face + "|" + f.Weight + (f.Italic ? "i" : "") };

    // A printer job may carry its fonts (WPF does) in a comment: spool identifier 0, "TONF", then spool font records.
    void Comment(int p, int size)
    {
        if (size < 36 || U(p + 12) != 0 || U(p + 16) != 0x544F4E46) return;
        for (long q = p + 20; q + 8 <= p + size;)
        {
            uint n = U((int)q + 4);
            if (n > p + size - q - 8) break;
            TrueTypeFont.Collect(_d, (int)q + 8, (int)(q + 8 + n), _fonts);
            q += 8 + (long)n;
        }
    }

    void Text(int p, int size, int t, bool wide)
    {
        uint n = U(t + 8), off = U(t + 12), options = U(t + 16), dx = U(t + 36);
        int unit = wide || (options & GlyphIndex) != 0 ? 2 : 1, step = (options & WithY) != 0 ? 8 : 4;
        if (n > (uint)size || n > 0 && (off < 36 || off + (long)n * unit > size)) throw new SpoolReader.BadJobException("emf: a text record is broken");
        double[]? steps = null;
        if (dx > 0 && dx + (long)n * step <= size)
        {
            steps = new double[n];
            for (int i = 0; i < n; i++) steps[i] = I(p + (int)dx + i * step);
        }
        // The box Windows measured: it knows how wide the rightmost letter is, which the steps do not always say.
        double right = t == p + 36 && I(p + 16) > Math.Max(0, I(p + 8)) ? I(p + 16) + 1 : double.NaN;
        Draw(Codes(p + (int)off, (int)n, unit), unit == 1, I(t), I(t + 4), options, new Box(I(t + 20), I(t + 24), I(t + 28), I(t + 32)), steps, right);
    }

    void SmallText(int p, int size)
    {
        uint n = U(p + 16), options = U(p + 20);
        bool rect = (options & NoRect) == 0;
        int o = 36 + (rect ? 16 : 0), unit = (options & SmallChars) != 0 ? 1 : 2;
        if (n > (uint)size || o + (long)n * unit > size) throw new SpoolReader.BadJobException("emf: a text record is broken");
        Draw(Codes(p + o, (int)n, unit), false, I(p + 8), I(p + 12), options, rect ? new Box(I(p + 36), I(p + 40), I(p + 44), I(p + 48)) : default, null, double.NaN);
    }

    ushort[] Codes(int o, int n, int unit)
    {
        var c = new ushort[n];
        for (int i = 0; i < n; i++) c[i] = unit == 2 ? (ushort)S(o + i * 2) : _d[o + i];
        return c;
    }

    string Glyph(FontObject f, ushort g)
    {
        if (f.Glyphs.TryGetValue(g, out var s)) return s;
        char? c = f.Inside?.CharOf(g);
        if (c == null) try { c = _glyphs.CharOf(f.Font, g); } catch { }
        return f.Glyphs[g] = c is null or '\0' ? Letter.Hole : c.Value.ToString();
    }

    static Encoding CodePage(byte charset) => ReceiptAnalyzer.GetDecoder(charset switch
    { 178 => 1256, 177 => 1255, 161 => 1253, 162 => 1254, 163 => 1258, 204 => 1251, 238 => 1250, 186 => 1257, 222 => 874, 128 => 932, 129 => 949, 134 => 936, 136 => 950, 255 => 437, _ => 1252 });

    /// <summary>The characters of a string from left to right as Windows draws them, and the step after each.</summary>
    string[] Characters(ushort[] codes, bool ansi, uint options, ref double[]? steps)
    {
        if ((options & GlyphIndex) != 0) { var f = _s.Font; return codes.Select(c => Glyph(f, c)).ToArray(); }
        byte charset = _s.Font.Font.Charset;
        string s = ansi ? CodePage(charset).GetString(codes.Select(c => (byte)c).ToArray()) : new string(codes.Select(c => (char)c).ToArray());
        if (s.Length != codes.Length && steps != null) steps = OnePerLetter(codes, charset, s.Length, steps);
        // A string in reading order: Windows orders it when it draws it, unless told that it is in order already.
        if ((options & AsIs) != 0 || !s.Any(SpoolRows.IsRtl)) return s.Select(c => c.ToString()).ToArray();
        var order = VisualText.Order(s, (options & RtlReading) != 0 || (_s.Align & AlignRtl) != 0, out var level);
        if (steps is { } old) steps = order.Select(i => old[i]).ToArray();
        return order.Select(i => (level[i] & 1) == 1 ? VisualText.Mirror(s[i].ToString()) : s[i].ToString()).ToArray();
    }

    // Two bytes for one letter (Chinese, Japanese): the steps of both.
    static double[] OnePerLetter(ushort[] codes, byte charset, int letters, double[] steps)
    {
        var d = new double[letters];
        for (int i = 0, k = 0; i < codes.Length && k < letters; i++, k++)
        {
            d[k] = steps[i];
            bool lead = codes[i] >= 0x81 && !(charset == 128 && codes[i] is >= 0xA0 and < 0xE0);
            if (lead && i + 1 < codes.Length) d[k] += steps[++i];
        }
        return d;
    }

    void Draw(ushort[] codes, bool ansi, double x, double y, uint options, Box rect, double[]? steps, double right)
    {
        var m = ToDevice();
        var clip = _s.Clip;
        if (_s.Font.Inside == null && _fonts.TryGetValue(_s.Font.Font.Face, out var inside)) _s.Font.Inside = inside;
        if ((options & ClippedText) != 0) Clip(new List<Box> { m.Map(rect) }, 1);
        if ((options & OpaqueRect) != 0) _paper.AddSolid(Clipped(m.Map(rect)), _s.BackColor);
        Line(Characters(codes, ansi, options, ref steps), (options & GlyphIndex) != 0 ? codes : null, m, x, y, steps, right);
        _s.Clip = clip;
    }

    void Line(string[] text, ushort[]? glyphs, Matrix m, double x, double y, double[]? steps, double right)
    {
        var font = _s.Font;
        int n = text.Length;
        // The direction of the line and the height of the letters, in device units.
        double turn = font.Turn * Math.PI / 180, ax = Math.Cos(turn), ay = -Math.Sin(turn);
        double kx = Math.Sqrt(m.A * m.A + m.B * m.B), ky = Math.Sqrt(m.C * m.C + m.D * m.D), dirX = m.A / Nonzero(kx), dirY = m.B / Nonzero(kx);
        if (_s.RightToLeft) (dirX, dirY) = (-dirX, -dirY);
        (dirX, dirY) = (dirX * ax - dirY * ay, dirX * ay + dirY * ax);
        double tall = font.Font.Height, em = tall == 0 ? 3.5 * _mmY : (tall < 0 ? -tall : tall / 1.2) * ky;
        bool move = (_s.Align & AlignMove) != 0;
        if (move) (x, y) = (_s.X, _s.Y);
        var at = m.Map(x, y);
        int turned = Matrix.Turned(dirX, dirY);

        // Left ends, and widths where they are said. GDI+ steps to the left through Arabic: a letter is as wide as the step that led to it.
        var left = new double[n];
        var width = new double[n];
        double pen = 0, low = 0, high = 0, digit = double.NaN;
        bool loose = steps == null;
        for (int i = 0; i < n; i++)
        {
            left[i] = pen;
            double own = (glyphs != null ? font.Inside?.Width(glyphs[i]) : null) is { } w ? w * em : double.NaN;
            double step = steps != null ? steps[i] * kx : double.IsNaN(own) ? LetterWidths.Typical(text[i]) * em : own;
            width[i] = loose ? own : step > 0 ? step : i > 0 && steps![i - 1] < 0 ? -steps[i - 1] * kx : step < 0 || i == n - 1 ? own : 0;
            if (char.IsDigit(text[i][0])) { if (!double.IsNaN(width[i])) digit = width[i]; else width[i] = digit; }
            // The letter no step measures is the rightmost: the box ends with it.
            if (double.IsNaN(width[i]) && turned == 0 && (_s.Align & AlignCenter) == 0 && right - (at.X + pen) is var rest && rest > 0.1 * em && rest < 1.3 * em) width[i] = rest;
            pen += step;
            low = Math.Min(low, pen); high = Math.Max(high, pen);
        }
        uint align = _s.Align & AlignCenter;
        if (_s.RightToLeft && align != AlignCenter) align ^= AlignRight;
        double shift = align == AlignCenter ? -pen / 2 : align == AlignRight ? -pen : 0;
        double down = (_s.Align & AlignFoot) == AlignFoot ? 0 : (_s.Align & AlignBottom) != 0 ? -0.21 * em : 0.93 * em;
        double footX = at.X + dirX * shift - dirY * down, footY = at.Y + dirY * shift + dirX * down;

        if (_s.Opaque && turned == 0 && (!loose || _s.BackColor != 0xFFFFFF))
            _paper.AddFill(Clipped(new Box(footX + low, footY - 0.93 * em, footX + high, footY + 0.2 * em)), _s.BackColor);
        int run = _paper.NewRun();
        bool symbols = font.Font.Charset == 2 && glyphs == null;
        for (int i = 0; i < n && !symbols; i++)
        {
            double lx = footX + dirX * left[i], ly = footY + dirY * left[i], half = (double.IsNaN(width[i]) ? 0.5 * em : width[i]) / 2;
            bool shown = !(text[i][0] is >= '\uE000' and <= '\uF8FF') && InClip(lx + dirX * half + dirY * 0.36 * em, ly + dirY * half - dirX * 0.36 * em);
            if (!shown && !loose) continue;
            _paper.Add(new Letter
            {
                Text = shown ? text[i] : " ", X = loose ? lx - dirX * (left[i] + shift) : lx, Foot = loose ? ly - dirY * (left[i] + shift) : ly, Width = width[i],
                Loose = loose, Hold = align == AlignCenter ? 2 : align == AlignRight ? 1 : 0, Em = em, Turned = turned, Font = font.Key,
                Bold = font.Font.Weight >= 600, Run = run, Color = _s.TextColor,
            });
        }
        if (move && align != AlignCenter)
        {
            double by = pen / Nonzero(kx) * ((_s.Align & AlignCenter) == AlignRight ? -1 : 1);
            _s.X = x + by * ax; _s.Y = y + by * ay;
        }
    }

    static double Nonzero(double v) => v == 0 ? 1 : v;
}
