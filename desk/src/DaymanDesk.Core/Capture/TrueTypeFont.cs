using System.Text;

namespace DaymanDesk.Core;

/// <summary>The little a print job needs of a font it carries: which character a glyph is, and how wide it stands.</summary>
internal sealed class TrueTypeFont
{
    readonly byte[] _d;
    readonly int _at;
    readonly int _end;
    readonly Dictionary<ushort, char> _chars = new();
    readonly Dictionary<char, ushort> _glyphs = new();
    readonly Dictionary<ushort, int> _slot = new(); // A "delta" font keeps only some glyphs: glyph number to its place in hmtx.
    int _hmtx, _hmtxLen, _wide, _unit = 1000, _work;

    public string Family { get; private set; } = "";
    public int Weight { get; private set; } = 400;

    TrueTypeFont(byte[] d, int at, int end) { _d = d; _at = at; _end = end; }

    /// <summary>Null when the bytes are not a font we can read.</summary>
    public static TrueTypeFont? Load(byte[] d, int at, int end)
    {
        try
        {
            var f = new TrueTypeFont(d, at, end);
            return f.Parse() ? f : null;
        }
        catch (IndexOutOfRangeException) { return null; }
    }

    /// <summary>The font inside a spool font record: its file starts within the first bytes, after a few numbers.</summary>
    public static void Collect(byte[] d, int at, int end, Dictionary<string, TrueTypeFont> fonts)
    {
        for (int p = at; p + 12 < end && p <= at + 64; p += 4)
            if (Load(d, p, end) is { } f && f.Family.Length > 0) { fonts[f.Family] = f; return; }
    }

    public char? CharOf(ushort glyph) => _chars.TryGetValue(glyph, out var c) ? c : null;
    public ushort? GlyphOf(char c) => _glyphs.TryGetValue(c, out var g) ? g : null;

    /// <summary>The advance of a glyph in em, or null.</summary>
    public double? Width(ushort glyph)
    {
        int i = glyph;
        if (_slot.Count > 0) { if (!_slot.TryGetValue(glyph, out i)) return null; }
        if (_wide == 0) return null;
        int o = Math.Min(i, _wide - 1) * 4;
        return o + 2 > _hmtxLen ? null : U16(_hmtx + o) / (double)_unit;
    }

    int U16(int o) => o < _at || o + 2 > _end ? throw new IndexOutOfRangeException() : _d[o] << 8 | _d[o + 1];
    uint U32(int o) => (uint)U16(o) << 16 | (uint)U16(o + 2);

    bool Parse()
    {
        uint head = U32(_at);
        int font = _at;
        if (head == 0x74746366) { font = _at + (int)Math.Min(U32(_at + 12), int.MaxValue / 2); head = U32(font); } // a collection: its first font
        if (head != 0x00010000 && head != 0x4F54544F && head != 0x74727565) return false;
        var t = new Dictionary<uint, (int At, int Len)>();
        int n = U16(font + 4);
        for (int i = 0; i < n; i++)
        {
            int r = font + 12 + i * 16;
            uint o = U32(r + 8), len = U32(r + 12);
            if (o < _end - _at) t[U32(r)] = (_at + (int)o, (int)Math.Min(len, _end - _at - o));
        }
        if (t.TryGetValue(Tag("head"), out var h) && U16(h.At + 18) is > 0 and var unit) _unit = unit;
        if (t.TryGetValue(Tag("OS/2"), out var os) && U16(os.At + 4) is >= 100 and <= 1000 and var w) Weight = w;
        if (t.TryGetValue(Tag("hhea"), out var hh) && t.TryGetValue(Tag("hmtx"), out var hm)) { _wide = U16(hh.At + 34); (_hmtx, _hmtxLen) = hm; }
        if (t.TryGetValue(Tag("dttf"), out var dt))
        {
            int k = U16(dt.At + 16);
            for (int i = 0; i < k; i++) _slot[(ushort)U16(dt.At + 18 + i * 2)] = i;
        }
        if (t.TryGetValue(Tag("name"), out var nm)) Family = Name(nm.At);
        if (t.TryGetValue(Tag("cmap"), out var cm)) Cmap(cm.At);
        return true;
    }

    static uint Tag(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);

    string Name(int at)
    {
        int n = U16(at + 2), text = at + U16(at + 4);
        for (int i = 0; i < n; i++)
        {
            int r = at + 6 + i * 12;
            if (U16(r) != 3 || U16(r + 6) != 1) continue;
            int len = U16(r + 8), o = text + U16(r + 10);
            var sb = new StringBuilder();
            for (int k = 0; k + 1 < len; k += 2) sb.Append((char)U16(o + k));
            return sb.ToString();
        }
        return "";
    }

    void Cmap(int at)
    {
        int n = U16(at + 2);
        for (int i = 0; i < n; i++)
        {
            int platform = U16(at + 4 + i * 8), enc = U16(at + 6 + i * 8), o = at + (int)Math.Min(U32(at + 8 + i * 8), int.MaxValue / 2);
            if (platform != 0 && !(platform == 3 && enc is 1 or 10)) continue; // Unicode only: not symbols, not Mac Roman
            try { Subtable(o); } catch (IndexOutOfRangeException) { }
        }
    }

    void Subtable(int o)
    {
        int format = U16(o);
        if (format == 4)
        {
            int seg = U16(o + 6) / 2, ends = o + 14, starts = ends + seg * 2 + 2, deltas = starts + seg * 2, offs = deltas + seg * 2;
            for (int s = 0; s < seg; s++)
            {
                int from = U16(starts + s * 2), to = U16(ends + s * 2), delta = U16(deltas + s * 2), off = U16(offs + s * 2);
                for (int c = from; c <= to && c != 0xFFFF; c++)
                {
                    int g = off == 0 ? c : U16(offs + s * 2 + off + (c - from) * 2);
                    if (g != 0) Add(c, (ushort)(g + delta));
                }
            }
        }
        else if (format == 6)
        {
            int first = U16(o + 6), count = U16(o + 8);
            for (int i = 0; i < count; i++) Add(first + i, (ushort)U16(o + 10 + i * 2));
        }
        else if (format == 12)
        {
            uint groups = Math.Min(U32(o + 12), 0x10000);
            for (int i = 0; i < groups; i++)
            {
                uint from = U32(o + 16 + i * 12), to = Math.Min(U32(o + 20 + i * 12), 0xFFFF), g = U32(o + 24 + i * 12);
                for (uint c = from; c <= to; c++) Add((int)c, (ushort)(g + (c - from)));
            }
        }
    }

    void Add(int c, ushort glyph)
    {
        if (++_work > 300_000) throw new IndexOutOfRangeException(); // a broken table that repeats itself
        if (glyph == 0 || c < 0x20 || c > 0xFFFF) return;
        if (!_glyphs.ContainsKey((char)c)) _glyphs[(char)c] = glyph;
        // One glyph for several characters: the plain one (a space, not a hard space; an Arabic yeh, not the Persian one that looks the same).
        if (!_chars.TryGetValue(glyph, out var o) || Rank(c) < Rank(o)) _chars[glyph] = (char)c;
    }

    static int Rank(int c) => c < 0x0660 ? 0 : c is >= 0xFE70 and <= 0xFEFC ? 1 : 2;
}
