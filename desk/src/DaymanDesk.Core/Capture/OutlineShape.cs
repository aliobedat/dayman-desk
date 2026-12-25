namespace DaymanDesk.Core;

/// <summary>A character of a font: closed contours in em, y down, 0 on the foot line, x from the pen; Advance is the pen's step.</summary>
public sealed class FontGlyph
{
    public FontGlyph(IReadOnlyList<IReadOnlyList<OutlinePoint>> contours, double advance) { Contours = contours; Advance = advance; }
    public IReadOnlyList<IReadOnlyList<OutlinePoint>> Contours { get; }
    public double Advance { get; }
}

/// <summary>The fonts of this PC (GDI in the program, recorded outlines in tests). May be called from any thread.</summary>
public interface IFontOutlines
{
    IReadOnlyList<string> Families { get; }
    /// <summary>The characters asked for that the font really has, in one call; the others are left out.</summary>
    IReadOnlyDictionary<char, FontGlyph> Glyphs(string family, bool bold, string chars);
}

/// <summary>A drawn shape ready to be compared: a small bit mask for a quick look, its line for the exact distance.</summary>
internal sealed class OutlineShape
{
    public const int Side = 48;
    const int Words = Side * Side / 64;

    public readonly double L, T, R, B;
    public double W => R - L;
    public double H => B - T;
    public readonly int Contours;
    /// <summary>One upright rectangle: a dot, a dash, an alef, an l, or a drawn line.</summary>
    public readonly bool Box;
    readonly double[] _x0, _y0, _x1, _y1;   // the sides of all contours
    readonly double[] _px, _py;             // points along them, in a mixed order so that a wrong shape is refused early
    readonly IReadOnlyList<IReadOnlyList<OutlinePoint>> _source = Array.Empty<IReadOnlyList<OutlinePoint>>();
    ulong[]? _mask;
    int _ink;
    OutlineShape? _boxed, _wide, _seen;
    double _wideBy;

    public OutlineShape(IReadOnlyList<IReadOnlyList<OutlinePoint>> contours)
    {
        _source = contours;
        var x0 = new List<double>(); var y0 = new List<double>(); var x1 = new List<double>(); var y1 = new List<double>();
        double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
        bool upright = true;
        foreach (var c in contours)
        {
            if (c.Count < 3) continue;
            Contours++;
            for (int i = 0; i < c.Count; i++)
            {
                var (p, q) = (c[i], c[(i + 1) % c.Count]);
                l = Math.Min(l, p.X); r = Math.Max(r, p.X); t = Math.Min(t, p.Y); b = Math.Max(b, p.Y);
                if (p.X == q.X && p.Y == q.Y) continue;
                if (p.X != q.X && p.Y != q.Y) upright = false;
                x0.Add(p.X); y0.Add(p.Y); x1.Add(q.X); y1.Add(q.Y);
            }
        }
        if (x0.Count == 0) { l = t = r = b = 0; }
        (L, T, R, B) = (l, t, r, b);
        (_x0, _y0, _x1, _y1) = (x0.ToArray(), y0.ToArray(), x1.ToArray(), y1.ToArray());
        Box = Contours == 1 && upright && _x0.Length == 4;
        (_px, _py) = Along();
    }

    /// <summary>The sides alone, made wider and moved: enough to measure distances.</summary>
    OutlineShape(double[] x0, double[] y0, double[] x1, double[] y1, int contours, double width)
    {
        (_x0, _y0, _x1, _y1) = (Array.ConvertAll(x0, v => v * width), y0, Array.ConvertAll(x1, v => v * width), y1);
        if (_x0.Length > 0) (L, T, R, B) = (Math.Min(_x0.Min(), _x1.Min()), Math.Min(y0.Min(), y1.Min()), Math.Max(_x0.Max(), _x1.Max()), Math.Max(y0.Max(), y1.Max()));
        Contours = contours;
        (_px, _py) = Along();
    }

    (double[], double[]) Along()
    {
        double step = Math.Max(Math.Max(W, H) / 16, 1e-9);
        var pts = new List<(double x, double y)>();
        for (int i = 0; i < _x0.Length; i++)
        {
            double dx = _x1[i] - _x0[i], dy = _y1[i] - _y0[i];
            int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(dx * dx + dy * dy) / step));
            for (int k = 0; k < n; k++) pts.Add((_x0[i] + dx * k / n, _y0[i] + dy * k / n));
        }
        var (px, py) = (new double[pts.Count], new double[pts.Count]);
        int at = 0;
        for (int start = 0; start < 11; start++)
            for (int i = start; i < pts.Count; i += 11) { (px[at], py[at]) = pts[i]; at++; }
        return (px, py);
    }

    /// <summary>
    /// How far the two lines are from each other at their worst point, this shape in its own unit and the other one k times
    /// larger and moved by dx, dy. Stops at the limit. A letter rounded to the dots of the printer stays within one dot.
    /// </summary>
    public double Distance(OutlineShape o, double k, double dx, double dy, double limit)
    {
        double worst = OneWay(_px, _py, 1 / k, -dx / k, -dy / k, o, limit / k) * k;
        if (worst >= limit) return limit;
        return Math.Min(limit, Math.Max(worst, OneWay(o._px, o._py, k, dx, dy, this, limit)));
    }

    /// <summary>The same with the two boxes laid middle on middle.</summary>
    public double Centred(OutlineShape o, double k, double limit) =>
        Distance(o, k, (L + R) / 2 - k * (o.L + o.R) / 2, (T + B) / 2 - k * (o.T + o.B) / 2, limit);

    /// <summary>The same shape filling a box of height 1 and width 1: how heavy or narrow a font is no longer matters much.</summary>
    public OutlineShape Boxed() => _boxed ??= new OutlineShape(_source.Select(c =>
        (IReadOnlyList<OutlinePoint>)c.Select(p => new OutlinePoint((p.X - L) / W, (p.Y - T) / H)).ToList()).ToList());

    /// <summary>A boxed shape at another width, without the lines nobody sees.</summary>
    public OutlineShape Stretched(double width)
    {
        if (_wide == null || Math.Abs(_wideBy - width) > 1e-9) (_wide, _wideBy) = (new OutlineShape(Seen()._x0, Seen()._y0, Seen()._x1, Seen()._y1, Seen().Contours, width), width);
        return _wide;
    }

    /// <summary>
    /// Fonts of the new kind (one file for all weights) draw a letter as strokes that lie over each other: their lines inside the ink
    /// are not seen on paper and are left out here, and Contours counts what the eye sees.
    /// </summary>
    public OutlineShape Seen()
    {
        if (_seen != null) return _seen;
        if (!Overlapping()) return _seen = this;
        double step = Math.Max(W, H) / 40, aside = Math.Max(W, H) / 1000;
        var x0 = new List<double>(); var y0 = new List<double>(); var x1 = new List<double>(); var y1 = new List<double>();
        for (int i = 0; i < _x0.Length; i++)
        {
            double dx = _x1[i] - _x0[i], dy = _y1[i] - _y0[i], len = Math.Sqrt(dx * dx + dy * dy);
            int n = Math.Max(1, (int)Math.Ceiling(len / step));
            for (int k = 0; k < n; k++)
            {
                double mx = _x0[i] + dx * (k + 0.5) / n, my = _y0[i] + dy * (k + 0.5) / n, nx = -dy / len * aside, ny = dx / len * aside;
                if (Inked(mx + nx, my + ny) == Inked(mx - nx, my - ny)) continue;
                x0.Add(_x0[i] + dx * k / n); y0.Add(_y0[i] + dy * k / n); x1.Add(_x0[i] + dx * (k + 1) / n); y1.Add(_y0[i] + dy * (k + 1) / n);
            }
        }
        return _seen = x0.Count == 0 ? this : new OutlineShape(x0.ToArray(), y0.ToArray(), x1.ToArray(), y1.ToArray(), Loops(), 1);
    }

    /// <summary>Two contours that both add ink over each other, or one that runs over itself (it turns around more than once).</summary>
    bool Overlapping()
    {
        var c = _source.Where(p => p.Count > 2).Select(p =>
        {
            double area = 0, turn = 0, wx = p[0].X - p[p.Count - 1].X, wy = p[0].Y - p[p.Count - 1].Y;
            for (int i = 0; i < p.Count; i++)
            {
                var (a, b) = (p[i], p[(i + 1) % p.Count]);
                double x = b.X - a.X, y = b.Y - a.Y;
                area += a.X * b.Y - b.X * a.Y;
                if (x == 0 && y == 0) continue;
                if (wx != 0 || wy != 0) turn += Math.Atan2(wx * y - wy * x, wx * x + wy * y);
                (wx, wy) = (x, y);
            }
            return (Way: Math.Sign(area), Turns: Math.Abs(turn) / (2 * Math.PI), L: p.Min(q => q.X), T: p.Min(q => q.Y), R: p.Max(q => q.X), B: p.Max(q => q.Y));
        }).ToList();
        if (c.Any(p => p.Turns > 1.5)) return true;
        for (int i = 0; i < c.Count; i++)
            for (int j = i + 1; j < c.Count; j++)
                if (c[i].Way == c[j].Way && Math.Min(c[i].R, c[j].R) > Math.Max(c[i].L, c[j].L) && Math.Min(c[i].B, c[j].B) > Math.Max(c[i].T, c[j].T)) return true;
        return false;
    }

    bool Inked(double x, double y)
    {
        int wind = 0;
        for (int i = 0; i < _x0.Length; i++)
            if (_y0[i] <= y != _y1[i] <= y && _x0[i] + (y - _y0[i]) / (_y1[i] - _y0[i]) * (_x1[i] - _x0[i]) > x) wind += _y0[i] < _y1[i] ? 1 : -1;
        return wind != 0;
    }

    /// <summary>The pieces of ink and the holes in them, counted on the mask.</summary>
    int Loops()
    {
        var m = Mask();
        const int n = Side + 2;
        var ink = new bool[n * n];
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++) ink[(y + 1) * n + x + 1] = (m[(y * Side + x) >> 6] >> ((y * Side + x) & 63) & 1) != 0;
        var done = new bool[n * n];
        var next = new Stack<int>();
        int loops = -1;   // the paper around the letter is not a hole
        for (int s = 0; s < n * n; s++)
        {
            if (done[s]) continue;
            loops++;
            done[s] = true; next.Push(s);
            while (next.Count > 0)
            {
                int at = next.Pop(), ax = at % n, ay = at / n;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        // Ink is joined over a corner, paper is not.
                        if (dx != 0 && dy != 0 && !ink[s]) continue;
                        int x = ax + dx, y = ay + dy, to = y * n + x;
                        if (x < 0 || y < 0 || x >= n || y >= n || done[to] || ink[to] != ink[s]) continue;
                        done[to] = true; next.Push(to);
                    }
            }
        }
        return loops;
    }

    /// <summary>The same after the other shape was moved, by at most a part of a dot, to where the two lines agree best on the whole.</summary>
    public double Settled(OutlineShape o, double k, double dx, double dy, double most, double limit)
    {
        double sx = 0, sy = 0;
        int near = 0;
        for (int i = 0; i < _px.Length; i++)
        {
            double x = (_px[i] - dx) / k, y = (_py[i] - dy) / k;
            var (ex, ey) = o.Way(x, y, ref near);
            sx += ex; sy += ey;
        }
        double n = Math.Max(1, _px.Length);
        return Distance(o, k, dx + Math.Max(-most, Math.Min(most, sx * k / n)), dy + Math.Max(-most, Math.Min(most, sy * k / n)), limit);
    }

    // From the nearest point of the line to x, y.
    (double X, double Y) Way(double x, double y, ref int near)
    {
        double best = double.MaxValue, wx = 0, wy = 0;
        for (int n = 0, j = near; n < _x0.Length; n++, j = j + 1 == _x0.Length ? 0 : j + 1)
        {
            double ax = _x1[j] - _x0[j], ay = _y1[j] - _y0[j], bx = x - _x0[j], by = y - _y0[j];
            double t = (ax * bx + ay * by) / (ax * ax + ay * ay);
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double ex = bx - t * ax, ey = by - t * ay, d = ex * ex + ey * ey;
            if (d < best) { best = d; near = j; wx = ex; wy = ey; }
        }
        return (wx, wy);
    }

    static double OneWay(double[] px, double[] py, double k, double dx, double dy, OutlineShape to, double limit)
    {
        double worst = 0, stop = limit * limit;
        var (x0, y0, x1, y1) = (to._x0, to._y0, to._x1, to._y1);
        int near = 0;
        for (int i = 0; i < px.Length; i++)
        {
            double x = px[i] * k + dx, y = py[i] * k + dy, best = double.MaxValue;
            // The side that was nearest to the last point is often near to this one too: start there.
            for (int n = 0, j = near; n < x0.Length; n++, j = j + 1 == x0.Length ? 0 : j + 1)
            {
                double ax = x1[j] - x0[j], ay = y1[j] - y0[j], bx = x - x0[j], by = y - y0[j];
                double t = (ax * bx + ay * by) / (ax * ax + ay * ay);
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double ex = bx - t * ax, ey = by - t * ay, d = ex * ex + ey * ey;
                if (d < best) { best = d; near = j; if (best <= worst) break; }
            }
            if (best > worst) { worst = best; if (worst >= stop) return limit; }
        }
        return Math.Sqrt(worst);
    }

    /// <summary>The ink two shapes share, 0 to 1, both drawn to the same size.</summary>
    public double Alike(OutlineShape o)
    {
        var (a, b) = (Mask(), o.Mask());
        int both = 0;
        for (int i = 0; i < Words; i++) both += Count(a[i] & b[i]);
        int any = _ink + o._ink - both;
        return any == 0 ? 0 : both / (double)any;
    }

    static int Count(ulong v)
    {
        v -= (v >> 1) & 0x5555555555555555;
        v = (v & 0x3333333333333333) + ((v >> 2) & 0x3333333333333333);
        return (int)((((v + (v >> 4)) & 0x0F0F0F0F0F0F0F0F) * 0x0101010101010101) >> 56);
    }

    ulong[] Mask()
    {
        if (_mask != null) return _mask;
        var m = new ulong[Words];
        int ink = 0;
        double k = Side / Math.Max(Math.Max(W, H), 1e-9), ox = (Side - W * k) / 2 - L * k, oy = (Side - H * k) / 2 - T * k;
        var cut = new List<(double x, int way)>();
        for (int row = 0; row < Side; row++)
        {
            double y = (row + 0.5 - oy) / k;
            cut.Clear();
            for (int i = 0; i < _x0.Length; i++)
                if (_y0[i] <= y != _y1[i] <= y)
                    cut.Add(((_x0[i] + (y - _y0[i]) / (_y1[i] - _y0[i]) * (_x1[i] - _x0[i])) * k + ox, _y0[i] < _y1[i] ? 1 : -1));
            cut.Sort((p, q) => p.x.CompareTo(q.x));
            int wind = 0;
            for (int i = 0; i + 1 < cut.Count; i++)
            {
                wind += cut[i].way;
                if (wind == 0) continue;
                for (int x = Math.Max(0, (int)Math.Ceiling(cut[i].x - 0.5)); x < Math.Min(Side, cut[i + 1].x - 0.5); x++)
                {
                    int bit = row * Side + x;
                    if ((m[bit >> 6] >> (bit & 63) & 1) == 0) { m[bit >> 6] |= 1UL << (bit & 63); ink++; }
                }
            }
        }
        _ink = ink;
        return _mask = m;
    }
}
