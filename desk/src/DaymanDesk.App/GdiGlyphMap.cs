using System.Runtime.InteropServices;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Desk 3: a print job often holds a font's glyph numbers, not characters. The same font on the same PC gives the same
/// numbers, so each character receipts use is asked for its number once per font, and the table is read backwards.
/// </summary>
sealed class GdiGlyphMap : IGlyphMap
{
    /// <summary>
    /// First the plain letters, then the shaped Arabic forms: a glyph both share is given as the plain letter. Latin and its
    /// European and Turkish letters, Arabic with Persian and Urdu, punctuation, currency, Cyrillic, Greek, Devanagari, Bengali digits.
    /// </summary>
    static readonly (int From, int To)[] Ranges =
    {
        (0x20, 0x7E), (0xA0, 0x17F), (0x192, 0x192), (0x218, 0x21B), (0x600, 0x6FF), (0x750, 0x77F), (0x2010, 0x2044), (0x20A0, 0x20C0), (0x2100, 0x2122),
        (0x2190, 0x2193), (0x2212, 0x2215), (0x2500, 0x256C), (0x2580, 0x25CF), (0x400, 0x45F), (0x490, 0x4BF), (0x370, 0x3CE), (0x900, 0x97F), (0x9E6, 0x9EF),
        (0xFB50, 0xFBFF), (0xFD3E, 0xFD3F), (0xFDF0, 0xFDFC), (0xFE70, 0xFEFC),
    };

    readonly Dictionary<string, Dictionary<ushort, char>> _fonts = new();

    public char? CharOf(SpoolFont font, ushort glyph)
    {
        string key = $"{font.Face}|{font.Weight}|{font.Italic}|{font.Charset}";
        Dictionary<ushort, char>? map;
        lock (_fonts)
        {
            if (!_fonts.TryGetValue(key, out map))
            {
                if (_fonts.Count > 200) _fonts.Clear();
                _fonts[key] = map = Build(font);
            }
        }
        return map.TryGetValue(glyph, out var c) ? c : null;
    }

    static Dictionary<ushort, char> Build(SpoolFont font)
    {
        var map = new Dictionary<ushort, char>();
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var h = CreateFont(font.Height == 0 ? -32 : font.Height, 0, 0, 0, font.Weight, font.Italic ? 1u : 0, 0, 0, font.Charset, 0, 0, 0, 0, font.Face);
        var old = SelectObject(dc, h);
        try
        {
            foreach (var (from, to) in Ranges)
            {
                var chars = Enumerable.Range(from, to - from + 1).Select(c => (char)c).ToArray();
                var glyphs = new ushort[chars.Length];
                if (GetGlyphIndices(dc, chars, chars.Length, glyphs, 1) == uint.MaxValue) continue; // 1: 0xFFFF for a character the font has not
                for (int i = 0; i < chars.Length; i++)
                    if (glyphs[i] != 0xFFFF && !map.ContainsKey(glyphs[i])) map[glyphs[i]] = chars[i];
            }
        }
        finally { SelectObject(dc, old); DeleteObject(h); DeleteDC(dc); }
        return map;
    }

    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll", EntryPoint = "GetGlyphIndicesW", CharSet = CharSet.Unicode)]
    static extern uint GetGlyphIndices(IntPtr dc, char[] text, int count, [Out] ushort[] glyphs, uint flags);
    [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut,
        uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitch, string face);
}
