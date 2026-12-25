namespace DaymanDesk.Core;

/// <summary>One character of one face, ready to compare.</summary>
internal sealed class FaceChar
{
    public char C;
    public OutlineShape Shape = null!;
    public double Advance;
}

/// <summary>A family, regular or bold.</summary>
internal sealed class Face
{
    public string Family = "";
    public bool Bold, Whole;
    /// <summary>Drawn on this shop's own papers and proved by their arithmetic (OutlineMemory), not a font of the PC.</summary>
    public bool Learned;
    public FaceChar[] Chars = Array.Empty<FaceChar>();
    public double DigitHeight;
}

/// <summary>
/// The faces of the PC as shapes, kept in memory. Every family gives a few characters to be recognised by (Prepare, in the
/// background); only a family that explains a page gives all of them.
/// </summary>
public sealed class OutlineFonts
{
    public const string Digits = "0123456789";
    /// <summary>Digits, the letters most common on receipts, and shaped Arabic letters: enough to say which font a page has.</summary>
    const string Probe = Digits + "aeinorstlTAEPS" + "\uFE94\uFEAE\uFEAA\uFEE3\uFEE7\uFEF3\uFECB\uFEDF\uFEE2\uFEEE\uFEB3\uFE91";
    internal static readonly string All = Build();

    static readonly string[] Common =
    {
        "Tahoma", "Arial", "Segoe UI", "Calibri", "Verdana", "Times New Roman", "Courier New", "Consolas", "Microsoft Sans Serif",
        "Trebuchet MS", "Segoe UI Semibold", "Traditional Arabic", "Simplified Arabic", "Cairo", "Tajawal", "Almarai", "Roboto", "Open Sans",
    };

    readonly IFontOutlines _source;
    readonly object _lock = new();
    readonly Dictionary<string, Face> _faces = new();
    readonly List<string> _order;
    int _ready;

    public OutlineFonts(IFontOutlines source)
    {
        _source = source;
        var have = source.Families.Distinct().ToList();
        _order = Common.Where(have.Contains).Concat(have.Where(f => !Common.Contains(f))).ToList();
    }

    public int Families => _order.Count;
    /// <summary>How many families Prepare has done.</summary>
    public int Ready => _ready;

    /// <summary>Loads the recognising characters of all families, the common ones first, until the time is over. Call again to go on.</summary>
    public bool Prepare(TimeSpan most)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (_ready < _order.Count)
        {
            if (sw.Elapsed > most) return false;
            lock (_lock)
            {
                if (_ready >= _order.Count) break;
                Get(_order[_ready], false, false); Get(_order[_ready], true, false);
                _ready++;
            }
        }
        return true;
    }

    internal List<Face> Probes()
    {
        lock (_lock) return _order.Take(_ready).SelectMany(f => new[] { Get(f, false, false), Get(f, true, false) }).Where(f => f.Chars.Length > 0).ToList();
    }

    internal Face Whole(Face f) { lock (_lock) return Get(f.Family, f.Bold, true); }

    Face Get(string family, bool bold, bool whole)
    {
        string key = (bold ? "b" : "r") + family;
        if (_faces.TryGetValue(key, out var f) && (f.Whole || !whole)) return f;
        IReadOnlyDictionary<char, FontGlyph> g;
        try { g = _source.Glyphs(family, bold, whole ? All : Probe); }
        catch { g = new Dictionary<char, FontGlyph>(); }
        return _faces[key] = Make(family, bold, whole, g);
    }

    internal static Face Make(string family, bool bold, bool whole, IReadOnlyDictionary<char, FontGlyph> g)
    {
        var chars = g.OrderBy(x => All.IndexOf(x.Key)).Select(x => new FaceChar { C = x.Key, Shape = new OutlineShape(x.Value.Contours), Advance = x.Value.Advance })
            .Where(x => x.Shape.Contours > 0 && x.Shape.W > 0 && x.Shape.H > 0).ToArray();
        var digits = chars.Where(x => x.C is >= '0' and <= '9').Select(x => x.Shape.H).OrderBy(h => h).ToList();
        return new Face { Family = family, Bold = bold, Whole = whole, Chars = chars, DigitHeight = digits.Count == 0 ? 0.7 : digits[digits.Count / 2] };
    }

    // The order matters: of two characters drawn exactly alike the first one is meant.
    static string Build()
    {
        var s = new System.Text.StringBuilder(Digits);
        for (char c = '!'; c <= '~'; c++) if (c is < '0' or > '9') s.Append(c);
        for (char c = '\u0660'; c <= '\u0669'; c++) s.Append(c);
        for (char c = '\u06F0'; c <= '\u06F9'; c++) s.Append(c);
        for (char c = '\uFE80'; c <= '\uFEFC'; c++) s.Append(c);
        for (char c = '\u064B'; c <= '\u0652'; c++) s.Append(c);
        s.Append("\uFB00\uFB01\uFB02\uFB03\uFB04\uFD3C\uFD3D\uFDF2\u060C\u061B\u061F\u066A\u066B\u066C\u00D7\u2013\u2014\u2022\u20AC\u00A3\u00A5\u00B0\u00B7\u2019\u201C\u201D\u2026\u20BA\u20B9");
        for (char c = '\u0621'; c <= '\u064A'; c++) if (c is < '\u063B' or > '\u0640') s.Append(c);
        for (char c = '\u00C0'; c <= '\u00FF'; c++) if (c != '\u00D7' && c != '\u00F7') s.Append(c);
        s.Append("\u011E\u011F\u0130\u0131\u015E\u015F\u0152\u0153");
        s.Append("\uFB56\uFB57\uFB58\uFB59\uFB7A\uFB7B\uFB7C\uFB7D\uFB8E\uFB8F\uFB90\uFB91\uFB92\uFB93\uFB94\uFB95\uFBFC\uFBFD\uFBFE\uFBFF");
        return s.ToString();
    }
}
