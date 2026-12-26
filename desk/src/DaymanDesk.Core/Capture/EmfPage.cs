namespace DaymanDesk.Core;

/// <summary>x' = x*A + y*C + E, y' = x*B + y*D + F.</summary>
internal readonly struct Matrix
{
    public Matrix(double a, double b, double c, double d, double e, double f) { A = a; B = b; C = c; D = d; E = e; F = f; }
    public readonly double A, B, C, D, E, F;
    public static readonly Matrix One = new(1, 0, 0, 1, 0, 0);
    public OutlinePoint Map(double x, double y) => new(x * A + y * C + E, x * B + y * D + F);
    /// <summary>First this, then the other.</summary>
    public Matrix Then(Matrix m) => new(A * m.A + B * m.C, A * m.B + B * m.D, C * m.A + D * m.C, C * m.B + D * m.D, E * m.A + F * m.C + m.E, E * m.B + F * m.D + m.F);
    public Box Map(Box b)
    {
        OutlinePoint p = Map(b.L, b.T), q = Map(b.R, b.T), r = Map(b.L, b.B), s = Map(b.R, b.B);
        return new Box(Math.Min(Math.Min(p.X, q.X), Math.Min(r.X, s.X)), Math.Min(Math.Min(p.Y, q.Y), Math.Min(r.Y, s.Y)),
            Math.Max(Math.Max(p.X, q.X), Math.Max(r.X, s.X)), Math.Max(Math.Max(p.Y, q.Y), Math.Max(r.Y, s.Y)));
    }
    /// <summary>The direction a line of text takes: 0 right, 1 down, 2 left, 3 up, -1 slanted (more than about 3 degrees).</summary>
    public static int Turned(double x, double y)
    {
        double far = Math.Max(Math.Abs(x), Math.Abs(y)), near = Math.Min(Math.Abs(x), Math.Abs(y));
        if (!(far > 0) || near > 0.05 * far) return -1;
        return Math.Abs(x) >= Math.Abs(y) ? x > 0 ? 0 : 2 : y > 0 ? 1 : 3;
    }
}

/// <summary>Plays one EMF page ([MS-EMF]) without drawing it: follows the state that says where each thing stands. Text is in EmfText.cs.</summary>
internal sealed partial class EmfPage
{
    /// <summary>A null color: a pattern we do not know.</summary>
    sealed class BrushObject { public uint? Color; public bool None; }

    sealed class State
    {
        public Matrix World = Matrix.One;
        public int Map = 1;
        public double WinX, WinY, WinW = 1, WinH = 1, PortX, PortY, PortW = 1, PortH = 1;
        public double X, Y;
        public uint Align, TextColor, BackColor = 0xFFFFFF;
        public bool Opaque = true, RightToLeft, EvenOdd = true;
        public FontObject Font = new();
        public BrushObject Brush = new() { Color = 0xFFFFFF };
        /// <summary>Null: no clip.</summary>
        public List<Box>? Clip;
        public State Copy() => (State)MemberwiseClone();
    }

    const int MaxSaves = 2000, MaxClip = 2000;

    readonly byte[] _d;
    readonly int _at, _end;
    readonly Dictionary<string, TrueTypeFont> _fonts;
    readonly IGlyphMap _glyphs;
    readonly SpoolPaper _paper = new();
    readonly Dictionary<uint, object> _objects = new();
    readonly Stack<State> _saved = new();
    State _s = new();
    double _mmX = 1, _mmY = 1; // device units in a millimetre
    List<List<OutlinePoint>>? _path, _ready;

    public EmfPage(byte[] d, int at, int end, Dictionary<string, TrueTypeFont> fonts, IGlyphMap glyphs)
    { _d = d; _at = at; _end = end; _fonts = fonts; _glyphs = glyphs; }

    uint U(int o) => SpoolReader.U32(_d, o);
    int I(int o) => (int)U(o);
    double F(int o) { float f = BitConverter.ToSingle(_d, o); return float.IsNaN(f) || float.IsInfinity(f) ? 0 : f; }
    int S(int o) => (short)(_d[o] | _d[o + 1] << 8);

    public static bool IsEmf(byte[] d, int at) =>
        at >= 0 && at + 88 <= d.Length && SpoolReader.U32(d, at) == 1 && SpoolReader.U32(d, at + 4) >= 88 && SpoolReader.U32(d, at + 40) == 0x464D4520;

    /// <summary>A page whose size is not written yet: does it already hold text, a path or a picture?</summary>
    public static bool HasDrawing(byte[] d, int at)
    {
        for (long p = at; p + 8 <= d.Length;)
        {
            uint type = SpoolReader.U32(d, (int)p), size = SpoolReader.U32(d, (int)p + 4);
            if (type is 0 or > 122 || size < 8) return false;
            if (type is 62 or 63 or 76 or 77 or 80 or 81 or 83 or 84 or 96 or 97 or 108) return true;
            p += size;
        }
        return false;
    }

    /// <summary>The page read, and its own EMF file added to files.</summary>
    public SpoolPaper Read(List<byte[]> files)
    {
        uint head = U(_at + 4), bytes = U(_at + 48);
        if (bytes < head || bytes > _end - _at || head > bytes) throw new SpoolReader.BadJobException("emf: a page is cut");
        int end = _at + (int)bytes;
        _paper.Width = I(_at + 72); _paper.Height = I(_at + 76);
        double mmW = I(_at + 80), mmH = I(_at + 84);
        if (_paper.Width > 0 && mmW > 0) _mmX = _paper.Width / mmW;
        if (_paper.Height > 0 && mmH > 0) _mmY = _paper.Height / mmH;
        if (Stock(13) is FontObject f) _s.Font = f;

        int p = _at + (int)head;
        // The fonts a page carries come after its text.
        for (long q = p; q + 8 <= end && U((int)q + 4) is >= 8 and var n; q += n) if (U((int)q) == 70 && q + n <= end) Comment((int)q, (int)n);
        for (bool done = false; !done;)
        {
            if (p + 8 > end) throw new SpoolReader.BadJobException("emf: a page without its end");
            uint type = U(p), size = U(p + 4);
            if (size < 8 || (size & 3) != 0 || size > end - p) throw new SpoolReader.BadJobException("emf: a broken record");
            if (type == 14) done = true;
            else Record(type, p, (int)size);
            p += (int)size;
        }
        var file = new byte[bytes];
        Array.Copy(_d, _at, file, 0, file.Length);
        files.Add(file);
        _paper.Settle();
        return _paper;
    }

    // ---------------------------------------------------------------- records

    /// <summary>The fixed part of each record we read; a shorter one is broken.</summary>
    static readonly int[] Least = Sizes();
    static int[] Sizes()
    {
        var least = new int[128];
        void L(int bytes, params int[] types) { foreach (int t in types) least[t] = bytes; }
        L(12, 17, 18, 19, 22, 24, 25, 34, 37, 40, 67, 115);
        L(16, 9, 10, 11, 12, 26, 27, 54, 75);
        L(24, 29, 30, 31, 32, 39, 43);
        L(28, 2, 3, 4, 5, 6, 56, 85, 86, 87, 88, 89, 92);
        L(32, 7, 8, 35, 90, 91);
        L(36, 36, 108);
        L(40, 78, 79, 96, 97, 114, 116);
        L(64, 71);
        L(76, 80, 83, 84);
        L(80, 81);
        L(100, 76, 77);
        L(104, 82);
        return least;
    }

    void Record(uint type, int p, int size)
    {
        if (type >= Least.Length) return;
        if (size < Least[type]) throw new SpoolReader.BadJobException("emf: a short record");
        switch (type)
        {
            case 9: _s.WinW = I(p + 8); _s.WinH = I(p + 12); break;
            case 10: _s.WinX = I(p + 8); _s.WinY = I(p + 12); break;
            case 11: _s.PortW = I(p + 8); _s.PortH = I(p + 12); break;
            case 12: _s.PortX = I(p + 8); _s.PortY = I(p + 12); break;
            case 31: Scale(ref _s.PortW, ref _s.PortH, p); break;
            case 32: Scale(ref _s.WinW, ref _s.WinH, p); break;
            case 17: _s.Map = I(p + 8); break;
            case 18: _s.Opaque = U(p + 8) != 1; break;
            case 19: _s.EvenOdd = U(p + 8) != 2; break;
            case 22: _s.Align = U(p + 8); break;
            case 24: _s.TextColor = U(p + 8) & 0xFFFFFF; break;
            case 25: _s.BackColor = U(p + 8) & 0xFFFFFF; break;
            case 115: _s.RightToLeft = U(p + 8) != uint.MaxValue && (U(p + 8) & 1) != 0; break;
            case 33: if (_saved.Count >= MaxSaves) throw new SpoolReader.BadJobException("emf: too many saved states"); _saved.Push(_s.Copy()); break;
            case 34: Restore(I(p + 8)); break;
            case 35: _s.World = Xform(p + 8); break;
            case 36:
                uint mode = U(p + 32);
                _s.World = mode == 1 ? Matrix.One : mode == 2 ? Xform(p + 8).Then(_s.World) : mode == 3 ? _s.World.Then(Xform(p + 8)) : mode == 4 ? Xform(p + 8) : _s.World;
                break;

            case 37: Select(U(p + 8)); break;
            case 39: _objects[U(p + 8)] = Brush(U(p + 12), U(p + 16)); break;
            case 38: case 93: case 94: case 95: _objects.Remove(U(p + 8)); break; // a pen, a pattern brush: the number holds no color or font of ours
            case 40: _objects.Remove(U(p + 8)); break;
            case 82: _objects[U(p + 8)] = ReadFont(p + 12); break;

            case 26: MoveClip(I(p + 8), I(p + 12)); break;
            case 29: Exclude(MapBox(p + 8)); break;
            case 30: Clip(new List<Box> { MapBox(p + 8) }, 1); break;
            case 67: if (_ready != null) { Clip(new List<Box> { SpoolPaper.Bounds(_ready) }, U(p + 8)); _ready = null; } break;
            case 75: Region(p, size); break;

            case 59: _path = new(); _ready = null; break;
            case 60: _ready = _path; _path = null; break;
            case 68: _path = _ready = null; break;
            case 62: case 63: if (_ready != null) { Shape(_ready); _ready = null; } break;
            case 64: _ready = null; break;

            case 27: _s.X = I(p + 8); _s.Y = I(p + 12); _path?.Add(new() { Map(_s.X, _s.Y) }); break;
            case 54: LineTo(I(p + 8), I(p + 12)); break;
            case 2: case 3: case 4: case 5: case 6: Poly((int)type, p, size, false); break;
            case 85: case 86: case 87: case 88: case 89: Poly((int)type - 83, p, size, true); break;
            case 7: case 8: PolyPoly(type == 8, p, size, false); break;
            case 90: case 91: PolyPoly(type == 91, p, size, true); break;
            case 56: case 92: PolyDraw(p, size, type == 92); break;
            case 43: Rectangle(MapBox(p + 8)); break;
            case 71: FillRegion(p, size); break;

            case 76: case 77: Bits(p, size, U(p + 40), U(p + 84), U(p + 88), U(p + 92), U(p + 96), false); break;
            case 81: Bits(p, size, U(p + 68), U(p + 48), U(p + 52), U(p + 56), U(p + 60), true); break;
            case 80: Picture(MapSize(I(p + 24), I(p + 28), I(p + 40), I(p + 44)), p, size, U(p + 48), U(p + 52), U(p + 56), U(p + 60)); break;
            case 78: case 79: case 114: case 116: Picture(MapSize(I(p + 24), I(p + 28), I(p + 32), I(p + 36)), p, size, 0, 0, 0, 0); break;

            case 83: case 84: Text(p, size, p + 36, type == 84); break;
            case 96: case 97:
                uint n = Math.Min(U(p + 36), (uint)(size - 40) / 40);
                for (int i = 0; i < n; i++) Text(p, size, p + 40 + i * 40, type == 97);
                break;
            case 108: SmallText(p, size); break;
        }
    }

    void Scale(ref double w, ref double h, int p)
    {
        if (I(p + 12) != 0) w = w * I(p + 8) / I(p + 12);
        if (I(p + 20) != 0) h = h * I(p + 16) / I(p + 20);
    }

    void Restore(int n)
    {
        int back = n < 0 ? -n : _saved.Count - n + 1;
        if (n == 0 || n == int.MinValue || back > _saved.Count) return;
        for (; back > 0; back--) _s = _saved.Pop();
    }

    Matrix Xform(int o) => new(F(o), F(o + 4), F(o + 8), F(o + 12), F(o + 16), F(o + 20));

    // ---------------------------------------------------------------- places

    Matrix ToDevice()
    {
        double sx = 1, sy = 1;
        switch (_s.Map)
        {
            case 2: sx = _mmX / 10; sy = -_mmY / 10; break;
            case 3: sx = _mmX / 100; sy = -_mmY / 100; break;
            case 4: sx = _mmX * 0.254; sy = -_mmY * 0.254; break;
            case 5: sx = _mmX * 0.0254; sy = -_mmY * 0.0254; break;
            case 6: sx = _mmX * 25.4 / 1440; sy = -_mmY * 25.4 / 1440; break;
            case 7: case 8:
                sx = _s.WinW == 0 ? 1 : _s.PortW / _s.WinW; sy = _s.WinH == 0 ? 1 : _s.PortH / _s.WinH;
                if (_s.Map == 7)
                {
                    // Isotropic: both axes take the smaller scale (measured in millimetres).
                    double k = Math.Min(Math.Abs(sx) / _mmX, Math.Abs(sy) / _mmY);
                    sx = Math.Sign(sx) * k * _mmX; sy = Math.Sign(sy) * k * _mmY;
                }
                break;
        }
        var m = _s.World.Then(new Matrix(sx, 0, 0, sy, _s.PortX - _s.WinX * sx, _s.PortY - _s.WinY * sy));
        return _s.RightToLeft ? m.Then(new Matrix(-1, 0, 0, 1, _paper.Width - 1, 0)) : m;
    }

    OutlinePoint Map(double x, double y) => ToDevice().Map(x, y);
    Box MapBox(int o) => ToDevice().Map(new Box(I(o), I(o + 4), I(o + 8), I(o + 12)));
    Box MapSize(double x, double y, double w, double h) => ToDevice().Map(new Box(x, y, x + w, y + h));

    // ---------------------------------------------------------------- objects

    object? Object(uint h) => (h & 0x80000000) != 0 ? Stock((int)(h & 0xFF)) : _objects.TryGetValue(h, out var x) ? x : null;

    void Select(uint h)
    {
        var o = Object(h);
        if (o is FontObject f) _s.Font = f;
        else if (o is BrushObject b) _s.Brush = b;
    }

    static readonly uint[] StockGray = { 0xFFFFFF, 0xC0C0C0, 0x808080, 0x404040, 0x000000 };

    object? Stock(int i)
    {
        if (i < 5) return new BrushObject { Color = StockGray[i] };
        if (i == 5) return new BrushObject { None = true };
        if (i == 18) return new BrushObject { Color = 0xFFFFFF };
        if (i is < 10 or > 17 or 15) return null;
        uint key = 0x80000000 | (uint)i;
        if (_objects.TryGetValue(key, out var made)) return made;
        return _objects[key] = Named(new SpoolFont { Face = i is 10 or 11 or 16 ? "Courier" : "System", Height = -(int)Math.Max(1, Math.Round(_mmY * 3.5)), Weight = 400 }, 0);
    }

    static BrushObject Brush(uint style, uint color) => style == 0 ? new() { Color = color & 0xFFFFFF } : style == 1 ? new() { None = true } : new();

    // ---------------------------------------------------------------- clip

    /// <summary>Region modes: 1 and, 2 or, 3 xor, 4 without, 5 replace.</summary>
    void Clip(List<Box> boxes, uint mode)
    {
        if (boxes.Count > MaxClip) boxes = Whole(boxes);
        if (mode == 5) _s.Clip = boxes;
        else if (mode is 2 or 3) { if (_s.Clip != null) _s.Clip = _s.Clip.Count + boxes.Count > MaxClip ? null : _s.Clip.Concat(boxes).ToList(); }
        else if (mode == 4) { if (boxes.Count <= 50) foreach (var b in boxes) Exclude(b); }
        else if (_s.Clip == null) _s.Clip = boxes;
        else
        {
            if ((long)_s.Clip.Count * boxes.Count > MaxClip) boxes = Whole(boxes);
            _s.Clip = _s.Clip.SelectMany(a => boxes.Select(b => a.And(b))).Where(b => !b.Empty).ToList();
        }
    }

    static List<Box> Whole(List<Box> boxes) => new() { boxes.Aggregate(Box.None, (a, b) => a.Or(b)) };

    void MoveClip(double x, double y)
    {
        var (o, q) = (Map(0, 0), Map(x, y));
        _s.Clip = _s.Clip?.Select(b => new Box(b.L + q.X - o.X, b.T + q.Y - o.Y, b.R + q.X - o.X, b.B + q.Y - o.Y)).ToList();
    }

    void Exclude(Box x)
    {
        var from = _s.Clip ?? new List<Box> { new(-1e8, -1e8, 1e8, 1e8) };
        if (x.Empty || from.Count > MaxClip) return;
        _s.Clip = from.SelectMany(b => b.And(x).Empty ? new[] { b } : new[]
        {
            new Box(b.L, b.T, b.R, x.T), new Box(b.L, x.B, b.R, b.B),
            new Box(b.L, Math.Max(b.T, x.T), x.L, Math.Min(b.B, x.B)), new Box(x.R, Math.Max(b.T, x.T), b.R, Math.Min(b.B, x.B)),
        }).Where(b => !b.Empty).ToList();
    }

    void Region(int p, int size)
    {
        uint mode = U(p + 12), bytes = U(p + 8);
        if (bytes < 32 || size < 48) { if (mode == 5) _s.Clip = null; return; }
        Clip(Rects(p + 16, p + size), mode);
    }

    List<Box> Rects(int o, int end)
    {
        uint n = Math.Min(U(o + 8), (uint)Math.Max(0, end - o - 32) / 16);
        var list = new List<Box>();
        for (int i = 0, r = o + 32; i < n; i++, r += 16) list.Add(new Box(I(r), I(r + 4), I(r + 8), I(r + 12)));
        return list;
    }

    bool InClip(double x, double y)
    {
        if (_s.Clip == null) return true;
        foreach (var b in _s.Clip) if (b.Has(x, y)) return true;
        return false;
    }

    Box Clipped(Box b)
    {
        if (_s.Clip == null) return b;
        var all = Box.None;
        foreach (var c in _s.Clip) if (c.And(b) is { Empty: false } x) all = all.Or(x);
        return all;
    }

    // ---------------------------------------------------------------- shapes and pictures

    // A pattern brush counts as black ink.
    void Shape(List<List<OutlinePoint>> contours)
    {
        if (_path != null) { _path.AddRange(contours); return; }
        contours.RemoveAll(c => c.Count < 3);
        if (_s.Brush.None || contours.Count == 0) return;
        var b = SpoolPaper.Bounds(contours);
        if (InClip((b.L + b.R) / 2, (b.T + b.B) / 2)) _paper.AddShape(contours, _s.EvenOdd, _s.Brush.Color ?? 0);
    }

    void Rectangle(Box b)
    {
        if (_path == null) b = Clipped(b);
        if (!b.Empty) Shape(new() { new() { new(b.L, b.T), new(b.R, b.T), new(b.R, b.B), new(b.L, b.B) } });
    }

    void LineTo(double x, double y)
    {
        if (_path != null)
        {
            if (_path.Count == 0) _path.Add(new() { Map(_s.X, _s.Y) });
            _path[_path.Count - 1].Add(Map(x, y));
        }
        (_s.X, _s.Y) = (x, y);
    }

    void CurveTo(double x1, double y1, double x2, double y2, double x, double y)
    {
        if (_path != null)
        {
            if (_path.Count == 0) _path.Add(new() { Map(_s.X, _s.Y) });
            var m = ToDevice();
            Curve(_path[_path.Count - 1], m.Map(_s.X, _s.Y), m.Map(x1, y1), m.Map(x2, y2), m.Map(x, y));
        }
        (_s.X, _s.Y) = (x, y);
    }

    /// <summary>A Bezier curve as a few short lines, more for a longer curve.</summary>
    public static void Curve(List<OutlinePoint> to, OutlinePoint a, OutlinePoint b, OutlinePoint c, OutlinePoint d)
    {
        double len = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y) + Math.Abs(c.X - b.X) + Math.Abs(c.Y - b.Y) + Math.Abs(d.X - c.X) + Math.Abs(d.Y - c.Y);
        int n = len < 3 ? 1 : len < 12 ? 2 : len < 40 ? 4 : 8;
        for (int i = 1; i < n; i++)
        {
            double t = i / (double)n, s = 1 - t, p = s * s * s, q = 3 * s * s * t, r = 3 * s * t * t, u = t * t * t;
            to.Add(new OutlinePoint(p * a.X + q * b.X + r * c.X + u * d.X, p * a.Y + q * b.Y + r * c.Y + u * d.Y));
        }
        to.Add(d);
    }

    /// <summary>2 curve, 3 polygon, 4 line, 5 curve from here, 6 line from here; small: 16-bit points.</summary>
    void Poly(int kind, int p, int size, bool small)
    {
        int n = (int)Math.Min(U(p + 24), (uint)(size - 28) / (small ? 4u : 8u)), o = p + 28;
        (double X, double Y) At(int i) => small ? (S(o + i * 4), S(o + i * 4 + 2)) : (I(o + i * 8), I(o + i * 8 + 4));
        if (n == 0) return;
        if (kind == 3)
        {
            var m = ToDevice();
            Shape(new() { Enumerable.Range(0, n).Select(i => { var (x, y) = At(i); return m.Map(x, y); }).ToList() });
            return;
        }
        if (_path == null && kind is 2 or 4) return;
        int k = 0;
        var (cx, cy) = (_s.X, _s.Y);
        if (kind is 2 or 4) { (_s.X, _s.Y) = At(k++); _path?.Add(new() { Map(_s.X, _s.Y) }); }
        if (kind is 4 or 6) for (; k < n; k++) { var (x, y) = At(k); LineTo(x, y); }
        else for (; k + 2 < n; k += 3) { var (a, b, c) = (At(k), At(k + 1), At(k + 2)); CurveTo(a.X, a.Y, b.X, b.Y, c.X, c.Y); }
        if (kind is 2 or 4) (_s.X, _s.Y) = (cx, cy);
    }

    void PolyPoly(bool filled, int p, int size, bool small)
    {
        if (!filled && _path == null) return;
        int groups = (int)Math.Min(U(p + 24), (uint)(size - 32) / 4), o = p + 32 + groups * 4, wide = small ? 4 : 8;
        var m = ToDevice();
        var all = new List<List<OutlinePoint>>();
        for (int g = 0; g < groups; g++)
        {
            uint n = U(p + 32 + g * 4);
            if (n > (uint)(p + size - o) / (uint)wide) return;
            var c = new List<OutlinePoint>((int)n);
            for (int i = 0; i < n; i++, o += wide) c.Add(small ? m.Map(S(o), S(o + 2)) : m.Map(I(o), I(o + 4)));
            all.Add(c);
        }
        Shape(all);
    }

    void PolyDraw(int p, int size, bool small)
    {
        int wide = small ? 4 : 8, n = (int)Math.Min(U(p + 24), (uint)(size - 28) / (uint)(wide + 1)), o = p + 28, t = o + n * wide;
        (double X, double Y) At(int i) => small ? (S(o + i * 4), S(o + i * 4 + 2)) : (I(o + i * 8), I(o + i * 8 + 4));
        for (int i = 0; i < n; i++)
        {
            int k = _d[t + i] & 6;
            var (x, y) = At(i);
            if (k == 6) { (_s.X, _s.Y) = (x, y); _path?.Add(new() { Map(x, y) }); }
            else if (k == 2) LineTo(x, y);
            else if (k == 4 && i + 2 < n) { var (b, c) = (At(i + 1), At(i + 2)); CurveTo(x, y, b.X, b.Y, c.X, c.Y); i += 2; }
        }
    }

    void FillRegion(int p, int size)
    {
        if (Object(U(p + 28)) is BrushObject { Color: { } color })
            foreach (var r in Rects(p + 32, p + size)) _paper.AddSolid(Clipped(r), color);
    }

    // BITBLT, STRETCHBLT and STRETCHDIBITS: a picture, or without one a plain area in the brush's color.
    void Bits(int p, int size, uint rop, uint offInfo, uint sizeInfo, uint offBits, uint sizeBits, bool dib)
    {
        var to = dib ? MapSize(I(p + 24), I(p + 28), I(p + 72), I(p + 76)) : MapSize(I(p + 24), I(p + 28), I(p + 32), I(p + 36));
        if (sizeInfo > 0) { Picture(to, p, size, offInfo, sizeInfo, offBits, sizeBits); return; }
        uint? color = rop switch { 0x00F00021 => _s.Brush.None ? null : _s.Brush.Color, 0x00000042 => 0x000000, 0x00FF0062 => 0xFFFFFF, _ => null };
        if (color is { } c) _paper.AddSolid(Clipped(to), c);
    }

    void Picture(Box to, int p, int size, uint offInfo, uint sizeInfo, uint offBits, uint sizeBits)
    {
        to = Clipped(to);
        if (to.Empty) return;
        var bits = offInfo > 0 && offBits > 0 && offInfo + (long)sizeInfo <= size && offBits + (long)sizeBits <= size
            ? CodeFinder.Bitmap(_d, p + (int)offInfo, (int)sizeInfo, p + (int)offBits, (int)sizeBits) : null;
        if (bits is { Blank: true }) return;
        _paper.AddPicture(to);
        if (bits == null || CodeFinder.InPicture(bits) is not { } c) return;
        double sx = (to.R - to.L) / bits.Width, sy = (to.B - to.T) / bits.Height;
        _paper.Codes.Add(new CodePlace { Qr = c.Qr, Text = CodeReader.Of(bits), X = to.L + c.Box.L * sx, Y = to.T + c.Box.T * sy, Width = (c.Box.R - c.Box.L) * sx, Height = (c.Box.B - c.Box.T) * sy });
    }
}
