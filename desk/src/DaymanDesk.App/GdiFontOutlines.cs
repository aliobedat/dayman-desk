using System.Runtime.InteropServices;
using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Desk 3: the letters of the fonts installed on this PC as outlines, straight from Windows (GetGlyphOutline, without hinting: the
/// same lines Chrome and Edge print). Only asked by OutlineFonts, which keeps what it got.
/// </summary>
sealed class GdiFontOutlines : IFontOutlines
{
    /// <summary>The size the letters are asked in: most fonts are drawn on a grid of 2048 or 1000.</summary>
    const int Em = 2048;
    readonly List<string> _families = List();

    public IReadOnlyList<string> Families => _families;

    public IReadOnlyDictionary<char, FontGlyph> Glyphs(string family, bool bold, string chars)
    {
        var found = new Dictionary<char, FontGlyph>();
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return found;
        var font = CreateFontIndirectW(new LogFont { Height = -Em, Weight = bold ? 700 : 400, Charset = DefaultCharset, FaceName = family });
        var old = SelectObject(dc, font);
        try
        {
            // A family that is gone gets another font from Windows: that would not be its letters.
            var face = new StringBuilder(64);
            GetTextFaceW(dc, face.Capacity, face);
            if (!string.Equals(face.ToString(), family, StringComparison.OrdinalIgnoreCase)) return found;
            var glyphs = new ushort[chars.Length];
            if (GetGlyphIndicesW(dc, chars, chars.Length, glyphs, MarkMissing) == GdiError) return found;
            var one = new Mat2 { M11 = 0x10000, M22 = 0x10000 };
            var buffer = new byte[16384];
            for (int i = 0; i < chars.Length; i++)
            {
                if (glyphs[i] == 0xFFFF || found.ContainsKey(chars[i])) continue;
                uint n = GetGlyphOutlineW(dc, glyphs[i], Native | ByGlyph | Unhinted, out var m, (uint)buffer.Length, buffer, ref one);
                if (n == GdiError)
                {
                    n = GetGlyphOutlineW(dc, glyphs[i], Native | ByGlyph | Unhinted, out m, 0, null, ref one);
                    if (n == GdiError || n == 0 || n > 1 << 22) continue;
                    buffer = new byte[n];
                    n = GetGlyphOutlineW(dc, glyphs[i], Native | ByGlyph | Unhinted, out m, n, buffer, ref one);
                    if (n == GdiError) continue;
                }
                var contours = Contours(buffer, (int)n);
                if (contours.Count > 0 || chars[i] == ' ') found[chars[i]] = new FontGlyph(contours, m.CellIncX / (double)Em);
            }
        }
        finally { SelectObject(dc, old); DeleteObject(font); DeleteDC(dc); }
        return found;
    }

    // TTPOLYGONHEADER (size, type, first point), then TTPOLYCURVE pieces (kind, count, points) of 16.16 numbers, y up.
    static List<IReadOnlyList<OutlinePoint>> Contours(byte[] d, int length)
    {
        var all = new List<IReadOnlyList<OutlinePoint>>();
        double Fix(int o) => (BitConverter.ToInt16(d, o + 2) + BitConverter.ToUInt16(d, o) / 65536.0) / Em;
        OutlinePoint At(int o) => new(Fix(o), -Fix(o + 4));
        for (int o = 0; o + 16 <= length;)
        {
            int end = Math.Min(length, o + BitConverter.ToInt32(d, o));
            if (end <= o) break;
            var c = new List<OutlinePoint> { At(o + 8) };
            for (int p = o + 16; p + 4 <= end;)
            {
                int kind = BitConverter.ToUInt16(d, p), n = BitConverter.ToUInt16(d, p + 2);
                p += 4;
                if (p + 8 * n > end) break;
                if (kind == 1) for (int i = 0; i < n; i++) c.Add(At(p + 8 * i));
                else if (kind == 2)
                    for (int i = 0; i + 1 < n; i++)
                    {
                        var (q, e) = (At(p + 8 * i), At(p + 8 * (i + 1)));
                        if (i + 2 < n) e = new OutlinePoint((q.X + e.X) / 2, (q.Y + e.Y) / 2);
                        Curve(c, q, q, e, quadratic: true);
                    }
                else for (int i = 0; i + 2 < n; i += 3) Curve(c, At(p + 8 * i), At(p + 8 * (i + 1)), At(p + 8 * (i + 2)), quadratic: false);
                p += 8 * n;
            }
            if (c.Count > 2) all.Add(c);
            o = end;
        }
        return all;
    }

    static void Curve(List<OutlinePoint> to, OutlinePoint a, OutlinePoint b, OutlinePoint end, bool quadratic)
    {
        var from = to[to.Count - 1];
        int steps = quadratic ? 4 : 6;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps, u = 1 - t;
            to.Add(quadratic
                ? new OutlinePoint(u * u * from.X + 2 * u * t * a.X + t * t * end.X, u * u * from.Y + 2 * u * t * a.Y + t * t * end.Y)
                : new OutlinePoint(u * u * u * from.X + 3 * u * u * t * a.X + 3 * u * t * t * b.X + t * t * t * end.X,
                                   u * u * u * from.Y + 3 * u * u * t * a.Y + 3 * u * t * t * b.Y + t * t * t * end.Y));
        }
    }

    /// <summary>Every family with outlines; not the symbol fonts, whose digits are pictures, nor the turned copies of Asian fonts (@).</summary>
    static List<string> List()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var dc = CreateCompatibleDC(IntPtr.Zero);
        try
        {
            EnumProc each = (font, metric, type, _) =>
            {
                var f = (LogFont)Marshal.PtrToStructure(font, typeof(LogFont));
                bool outlines = (type & 4) != 0 || (Marshal.ReadInt32(metric, 60) & 0x60000) != 0;
                if (outlines && f.Charset != SymbolCharset && !f.FaceName.StartsWith("@") && f.FaceName.Length > 0) names.Add(f.FaceName);
                return 1;
            };
            EnumFontFamiliesExW(dc, new LogFont { Charset = DefaultCharset, FaceName = "" }, each, IntPtr.Zero, 0);
            GC.KeepAlive(each);
        }
        finally { DeleteDC(dc); }
        return names.ToList();
    }

    const byte DefaultCharset = 1, SymbolCharset = 2;
    const uint MarkMissing = 1, GdiError = 0xFFFFFFFF, Native = 2, ByGlyph = 0x80, Unhinted = 0x100;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    sealed class LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, Charset, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FaceName = "";
    }

    [StructLayout(LayoutKind.Sequential)] struct GlyphMetrics { public uint BoxX, BoxY; public int OriginX, OriginY; public short CellIncX, CellIncY; }
    [StructLayout(LayoutKind.Sequential)] struct Mat2 { public int M11, M12, M21, M22; }
    delegate int EnumProc(IntPtr font, IntPtr metric, uint type, IntPtr data);

    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontIndirectW([In] LogFont f);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int GetTextFaceW(IntPtr dc, int n, StringBuilder s);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern uint GetGlyphIndicesW(IntPtr dc, string s, int n, [Out] ushort[] g, uint flags);
    [DllImport("gdi32.dll")] static extern uint GetGlyphOutlineW(IntPtr dc, uint ch, uint format, out GlyphMetrics m, uint size, [Out] byte[]? buffer, ref Mat2 mat);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int EnumFontFamiliesExW(IntPtr dc, [In] LogFont f, EnumProc each, IntPtr data, uint flags);
}
