using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DaymanDesk.Core;

/// <summary>Reads an XPS package (what a v4 driver keeps in the queue, and what WPF prints): each FixedPage as letters with places.</summary>
internal sealed class XpsReader
{
    const int MaxPart = 48_000_000, MaxAll = 160_000_000, MaxDepth = 100, MaxPages = 200;

    readonly Dictionary<string, List<ZipArchiveEntry>> _parts = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TrueTypeFont?> _fonts = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string, ushort), string> _seen = new();
    readonly IGlyphMap _glyphs;
    long _read;
    SpoolPaper _paper = new();
    string _page = "";

    XpsReader(IGlyphMap glyphs) => _glyphs = glyphs;

    public static List<SpoolPaper> Pages(byte[] job, IGlyphMap glyphs)
    {
        using var zip = new ZipArchive(new MemoryStream(job, 0, End(job)), ZipArchiveMode.Read);
        var x = new XpsReader(glyphs);
        // A part may be cut into pieces between the others: name/[0].piece ... name/[n].last.piece.
        foreach (var group in zip.Entries.GroupBy(e => PieceOf(e.FullName, out _), StringComparer.OrdinalIgnoreCase))
        {
            var list = group.OrderBy(e => { PieceOf(e.FullName, out int n); return n; }).ToList();
            if (list[0].FullName.EndsWith(".piece", StringComparison.OrdinalIgnoreCase) && !list[list.Count - 1].FullName.EndsWith(".last.piece", StringComparison.OrdinalIgnoreCase))
                throw new SpoolReader.BadJobException("xps: a part is not finished");
            x._parts[group.Key.TrimStart('/')] = list;
        }
        var pages = x.PageNames();
        if (pages.Count == 0) throw new SpoolReader.BadJobException("xps: no page");
        if (pages.Count > MaxPages) throw new SpoolReader.BadJobException("xps: too many pages for a receipt");
        return pages.Select(x.Read).ToList();
    }

    // The package may have zeros after its end (the queue's file grows in steps).
    static int End(byte[] d)
    {
        for (int i = d.Length - 22; i >= 0; i--)
        {
            if (d[i] != 0x50 || d[i + 1] != 0x4B || d[i + 2] != 5 || d[i + 3] != 6) continue;
            int end = i + 22 + (d[i + 20] | d[i + 21] << 8);
            for (int k = end; k < d.Length; k++) if (d[k] != 0) return d.Length;
            return Math.Min(end, d.Length);
        }
        return d.Length;
    }

    static string PieceOf(string name, out int number)
    {
        number = 0;
        int cut = name.LastIndexOf("/[", StringComparison.Ordinal);
        if (cut < 0 || !name.EndsWith(".piece", StringComparison.OrdinalIgnoreCase)) return name;
        int end = name.IndexOf(']', cut);
        return end > 0 && int.TryParse(name.Substring(cut + 2, end - cut - 2), NumberStyles.None, CultureInfo.InvariantCulture, out number) ? name.Substring(0, cut) : name;
    }

    byte[]? Part(string name)
    {
        if (!_parts.TryGetValue(name.TrimStart('/'), out var list)) return null;
        var to = new MemoryStream();
        var buf = new byte[65536];
        foreach (var e in list)
        {
            using var s = e.Open();
            for (int n; (n = s.Read(buf, 0, buf.Length)) > 0;)
            {
                to.Write(buf, 0, n);
                if (to.Length > MaxPart || (_read += n) > MaxAll) throw new SpoolReader.BadJobException("xps: too big for a receipt");
            }
        }
        return to.ToArray();
    }

    XElement? Xml(string name)
    {
        if (Part(name) is not { } bytes) return null;
        using var r = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true });
        return XElement.Load(r);
    }

    static string? Get(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

    // The pages in the order the documents list them.
    List<string> PageNames()
    {
        var pages = new List<string>();
        foreach (var seq in _parts.Keys.Where(k => k.EndsWith(".fdseq", StringComparison.OrdinalIgnoreCase)).Take(1).ToList())
            foreach (var doc in Sources(seq, "DocumentReference")) pages.AddRange(Sources(doc, "PageContent"));
        foreach (var p in pages) if (!_parts.ContainsKey(p)) throw new SpoolReader.BadJobException("xps: a page is missing");
        if (pages.Count == 0) pages = _parts.Keys.Where(k => k.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).ToList();
        return pages;
    }

    List<string> Sources(string part, string element) =>
        (Xml(part) ?? throw new SpoolReader.BadJobException("xps: a part is missing")).Elements().Where(e => e.Name.LocalName == element).Select(e => Resolve(part, Get(e, "Source") ?? "")).ToList();

    static string Resolve(string from, string to)
    {
        to = Uri.UnescapeDataString(to);
        if (to.StartsWith("/")) return to.TrimStart('/');
        var path = from.Split('/').ToList();
        path.RemoveAt(path.Count - 1);
        foreach (var s in to.Split('/'))
            if (s == "..") { if (path.Count > 0) path.RemoveAt(path.Count - 1); }
            else if (s != "." && s.Length > 0) path.Add(s);
        return string.Join("/", path);
    }

    SpoolPaper Read(string name)
    {
        _paper = new SpoolPaper();
        _page = name;
        var root = Xml(name) ?? throw new SpoolReader.BadJobException("xps: a page is missing");
        _paper.Width = Number(Get(root, "Width"), 0);
        _paper.Height = Number(Get(root, "Height"), 0);
        Children(root, Matrix.One, null, new List<XElement>(), 0);
        _paper.Settle();
        return _paper;
    }

    // ---------------------------------------------------------------- elements

    void Children(XElement e, Matrix m, Box? clip, List<XElement> shelves, int depth)
    {
        if (depth > MaxDepth) throw new SpoolReader.BadJobException("xps: nested too deep");
        var shelf = e.Elements().FirstOrDefault(x => x.Name.LocalName == e.Name.LocalName + ".Resources");
        if (shelf != null) shelves = new List<XElement>(shelves) { shelf };
        foreach (var c in e.Elements())
        {
            string kind = c.Name.LocalName;
            if (kind is not ("Canvas" or "Glyphs" or "Path")) continue;
            if (Number(Get(c, "Opacity"), 1) < 0.05) continue;
            var own = Transform(c, shelves).Then(m);
            var seen = clip;
            if (Property(c, "Clip", shelves) is { } g && Geometry(g, own, out _) is var area && (area.Count > 0 || Get(c, "Clip") is { Length: > 0 }))
            {
                var b = SpoolPaper.Bounds(area);
                seen = clip is { } old ? old.And(b) : b;
            }
            if (seen is { Empty: true }) continue;
            if (kind == "Canvas") Children(c, own, seen, shelves, depth + 1);
            else if (kind == "Glyphs") Glyphs(c, own, seen, shelves);
            else Path(c, own, seen, shelves);
        }
    }

    /// <summary>A property written as an attribute, as a child element, or as a named resource: the text or the element it holds.</summary>
    object? Property(XElement e, string name, List<XElement> shelves)
    {
        if (Get(e, name) is { } text)
        {
            if (!text.StartsWith("{StaticResource", StringComparison.Ordinal)) return text;
            string key = text.Substring(15).Trim(' ', '}');
            for (int i = shelves.Count - 1; i >= 0; i--)
                foreach (var x in shelves[i].Elements().SelectMany(d => d.Name.LocalName == "ResourceDictionary" ? Dictionary(d) : new[] { d }))
                    if (x.Attributes().Any(a => a.Name.LocalName == "Key" && a.Value == key)) return x;
            throw new SpoolReader.BadJobException("xps: a resource is missing"); // a letter, or the place of one: never read without it
        }
        return e.Elements().FirstOrDefault(x => x.Name.LocalName == e.Name.LocalName + "." + name)?.Elements().FirstOrDefault();
    }

    readonly Dictionary<string, List<XElement>> _dictionaries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a dictionary holds: itself, or the part it names. Windows puts there every shape a page draws more than once.</summary>
    IEnumerable<XElement> Dictionary(XElement d)
    {
        if (Get(d, "Source") is not { Length: > 0 } source) return d.Elements();
        string part = Resolve(_page, source);
        if (!_dictionaries.TryGetValue(part, out var items))
            _dictionaries[part] = items = (Xml(part) ?? throw new SpoolReader.BadJobException("xps: a part is missing")).Elements().ToList();
        return items;
    }

    Matrix Transform(XElement e, List<XElement> shelves) => Property(e, e.Name.LocalName is "PathGeometry" or "ImageBrush" ? "Transform" : "RenderTransform", shelves) switch
    {
        string s => ParseMatrix(s),
        XElement x => ParseMatrix(Get(x, "Matrix") ?? ""),
        _ => Matrix.One,
    };

    static Matrix ParseMatrix(string s)
    {
        var n = Numbers(s);
        return n.Count == 6 ? new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]) : Matrix.One;
    }

    static double Number(string? s, double or) => s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : or;

    static List<double> Numbers(string s) => s.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => Number(x, 0)).ToList();

    /// <summary>The color of a brush (0xBBGGRR, as in EMF), null when nothing is painted. A brush we do not know is ink.</summary>
    uint? Ink(object? brush, List<XElement> shelves)
    {
        if (brush is XElement x)
        {
            if (Number(Get(x, "Opacity"), 1) < 0.05) return null;
            if (x.Name.LocalName != "SolidColorBrush") return 0;
            brush = Property(x, "Color", shelves);
        }
        if (brush is not string s) return brush == null ? null : 0;
        s = s.Trim();
        if (s.StartsWith("#", StringComparison.Ordinal) && s.Length is 7 or 9 && uint.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint c))
            return s.Length == 9 && c >> 24 < 13 ? null : (c & 0xFF) << 16 | (c & 0xFF00) | (c >> 16 & 0xFF);
        if (s.StartsWith("sc#", StringComparison.Ordinal) && Numbers(s.Substring(3)) is var n && n.Count is 3 or 4)
        {
            if (n.Count == 4 && n[0] < 0.05) return null;
            uint C(double v) => (uint)(255 * Math.Pow(Math.Min(1, Math.Max(0, v)), 1 / 2.2));
            return C(n[n.Count - 3]) | C(n[n.Count - 2]) << 8 | C(n[n.Count - 1]) << 16;
        }
        return 0;
    }

    void Path(XElement e, Matrix m, Box? clip, List<XElement> shelves)
    {
        if (Property(e, "Data", shelves) is not { } data) return;
        var fill = Property(e, "Fill", shelves);
        if (fill == null) return; // only a line
        var shape = Geometry(data, m, out bool evenOdd);
        shape.RemoveAll(c => c.Count < 3);
        if (shape.Count == 0) return;
        var box = SpoolPaper.Bounds(shape);
        if (clip is { } k) box = box.And(k);
        if (box.Empty) return;
        if (fill is XElement { Name.LocalName: "ImageBrush" or "VisualBrush" } brush)
        {
            _paper.AddPicture(box);
            if (brush.Name.LocalName == "ImageBrush") Picture(brush, m, shelves);
            return;
        }
        if (Ink(fill, shelves) is not { } color) return;
        if (SpoolPaper.IsRectangle(shape)) _paper.AddSolid(box, color);
        else if (clip is not { } q || q.Has((box.L + box.R) / 2, (box.T + box.B) / 2)) _paper.AddShape(shape, evenOdd, color);
    }

    /// <summary>
    /// The file of a picture and the place its viewport puts it. Only one that stands straight and whole: a tile, a part of a
    /// picture or a turned one is counted, and stays unread.
    /// </summary>
    void Picture(XElement brush, Matrix m, List<XElement> shelves)
    {
        string source = Get(brush, "ImageSource") ?? "";
        if (source.StartsWith("{ColorConvertedBitmap", StringComparison.Ordinal)) source = source.Substring(21).Trim(' ', '}').Split(' ')[0];
        List<double> port = Numbers(Get(brush, "Viewport") ?? ""), view = Numbers(Get(brush, "Viewbox") ?? "");
        var to = Transform(brush, shelves).Then(m);
        if (source.Length == 0 || port.Count != 4 || view.Count == 4 && (view[0] > 0.5 || view[1] > 0.5) || Get(brush, "TileMode") is { } tile && tile != "None" || Matrix.Turned(to.A, to.B) != 0 || to.D <= 0) return;
        string part = Resolve(_page, source);
        if (!_files.TryGetValue(part, out var file)) _files[part] = file = Part(part);
        var at = to.Map(new Box(port[0], port[1], port[0] + port[2], port[1] + port[3]));
        if (file != null) _paper.Files.Add(new PagePicture(file, at.L, at.T, at.R - at.L, at.B - at.T));
    }

    readonly Dictionary<string, byte[]?> _files = new(StringComparer.OrdinalIgnoreCase);

    // ---------------------------------------------------------------- geometry

    List<List<OutlinePoint>> Geometry(object data, Matrix m, out bool evenOdd)
    {
        var to = new List<List<OutlinePoint>>();
        evenOdd = true;
        if (data is string s) { Figures(s, m, to, ref evenOdd); return to; }
        var e = (XElement)data;
        m = Transform(e, new List<XElement>()).Then(m);
        if (Get(e, "FillRule") is "NonZero") evenOdd = false;
        if (Get(e, "Figures") is { } f) { Figures(f, m, to, ref evenOdd); return to; }
        foreach (var fig in e.Elements().Where(x => x.Name.LocalName == "PathFigure"))
        {
            var at = Numbers(Get(fig, "StartPoint") ?? "");
            if (at.Count < 2) continue;
            var c = new List<OutlinePoint> { m.Map(at[0], at[1]) };
            to.Add(c);
            foreach (var seg in fig.Elements())
            {
                var n = Numbers(Get(seg, "Points") ?? Get(seg, "Point") ?? "");
                var p = Enumerable.Range(0, n.Count / 2).Select(i => m.Map(n[i * 2], n[i * 2 + 1])).ToList();
                if (seg.Name.LocalName == "PolyBezierSegment") for (int i = 0; i + 2 < p.Count; i += 3) EmfPage.Curve(c, c[c.Count - 1], p[i], p[i + 1], p[i + 2]);
                else if (seg.Name.LocalName == "PolyQuadraticBezierSegment") for (int i = 0; i + 1 < p.Count; i += 2) Quad(c, p[i], p[i + 1]);
                else c.AddRange(p);
            }
        }
        return to;
    }

    static void Quad(List<OutlinePoint> to, OutlinePoint q, OutlinePoint d)
    {
        var a = to[to.Count - 1];
        EmfPage.Curve(to, a, new(a.X + (q.X - a.X) * 2 / 3, a.Y + (q.Y - a.Y) * 2 / 3), new(d.X + (q.X - d.X) * 2 / 3, d.Y + (q.Y - d.Y) * 2 / 3), d);
    }

    // "F1 M 9.6,19.2 L 82.56,19.2 ... z": letters are commands, small ones relative; a command stays for the numbers after it.
    static void Figures(string s, Matrix m, List<List<OutlinePoint>> to, ref bool evenOdd)
    {
        double x = 0, y = 0, sx = 0, sy = 0, hx = 0, hy = 0; // the pen, the start of the figure, the last handle
        char cmd = ' ', last = ' ';
        var a = new double[7];
        List<OutlinePoint>? c = null;
        int i = 0;
        bool Next(ref double v)
        {
            while (i < s.Length && (s[i] == ',' || char.IsWhiteSpace(s[i]))) i++;
            int from = i;
            if (i < s.Length && s[i] is '-' or '+') i++;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] is 'e' or 'E' || s[i] is '-' or '+' && s[i - 1] is 'e' or 'E')) i++;
            if (i == from) return false;
            v = Number(s.Substring(from, i - from), 0);
            return true;
        }
        while (true)
        {
            while (i < s.Length && (s[i] == ',' || char.IsWhiteSpace(s[i]))) i++;
            if (i >= s.Length) return;
            if (char.IsLetter(s[i])) { last = cmd; cmd = s[i++]; }
            char up = char.ToUpperInvariant(cmd);
            bool rel = cmd != up;
            if (up == 'Z') { (x, y) = (sx, sy); c = null; if (i < s.Length && !char.IsLetter(s[i]) && !char.IsWhiteSpace(s[i])) return; continue; }
            int need = up switch { 'F' or 'H' or 'V' => 1, 'M' or 'L' => 2, 'Q' or 'S' => 4, 'C' => 6, 'A' => 7, _ => 0 };
            if (need == 0) return;
            for (int k = 0; k < need; k++) if (!Next(ref a[k])) return;
            if (up == 'F') { evenOdd = a[0] == 0; continue; }
            double ox = rel ? x : 0, oy = rel ? y : 0;
            if (up == 'M')
            {
                (x, y) = (sx, sy) = (ox + a[0], oy + a[1]);
                to.Add(c = new() { m.Map(x, y) });
                cmd = rel ? 'l' : 'L';
                continue;
            }
            if (c == null) to.Add(c = new() { m.Map(x, y) });
            var (px, py) = (x, y);
            switch (up)
            {
                case 'H': x = ox + a[0]; c.Add(m.Map(x, y)); break;
                case 'V': y = oy + a[0]; c.Add(m.Map(x, y)); break;
                case 'L': (x, y) = (ox + a[0], oy + a[1]); c.Add(m.Map(x, y)); break;
                case 'A': (x, y) = (ox + a[5], oy + a[6]); c.Add(m.Map(x, y)); break; // an arc as its chord: no letter is drawn with it
                case 'Q': (x, y) = (ox + a[2], oy + a[3]); Quad(c, m.Map(ox + a[0], oy + a[1]), m.Map(x, y)); break;
                case 'C':
                    (hx, hy) = (ox + a[2], oy + a[3]); (x, y) = (ox + a[4], oy + a[5]);
                    EmfPage.Curve(c, m.Map(px, py), m.Map(ox + a[0], oy + a[1]), m.Map(hx, hy), m.Map(x, y));
                    break;
                case 'S':
                    var first = char.ToUpperInvariant(last) is 'C' or 'S' ? m.Map(2 * px - hx, 2 * py - hy) : m.Map(px, py);
                    (hx, hy) = (ox + a[0], oy + a[1]); (x, y) = (ox + a[2], oy + a[3]);
                    EmfPage.Curve(c, m.Map(px, py), first, m.Map(hx, hy), m.Map(x, y));
                    break;
            }
            last = cmd;
        }
    }

    // ---------------------------------------------------------------- text

    struct Glyph { public ushort? Number; public double Step, Right, Up; public string Text; }

    void Glyphs(XElement e, Matrix m, Box? clip, List<XElement> shelves)
    {
        if (Ink(Property(e, "Fill", shelves), shelves) is not { } color) return;
        string uri = Get(e, "FontUri") ?? "";
        int part = uri.IndexOf('#');
        var font = Font(Resolve(_page, part < 0 ? uri : uri.Substring(0, part)));
        double em = Number(Get(e, "FontRenderingEmSize"), 0), x = Number(Get(e, "OriginX"), 0), y = Number(Get(e, "OriginY"), 0);
        double kx = Math.Sqrt(m.A * m.A + m.B * m.B), ky = Math.Sqrt(m.C * m.C + m.D * m.D);
        int turned = Matrix.Turned(m.A, m.B);
        bool rtl = (int)Number(Get(e, "BidiLevel"), 0) % 2 == 1;
        string look = Get(e, "StyleSimulations") ?? "", text = Get(e, "UnicodeString") ?? "", family = font?.Family ?? "";
        if (text.StartsWith("{}", StringComparison.Ordinal)) text = text.Substring(2);
        bool bold = look.IndexOf("Bold", StringComparison.Ordinal) >= 0 || font?.Weight >= 600;
        var ask = new SpoolFont { Face = family, Height = -100, Weight = font?.Weight ?? 400, Charset = 1 };
        int run = _paper.NewRun();
        foreach (var g in Parse(Get(e, "Indices") ?? "", text, font))
        {
            double own = (g.Number is { } n ? font?.Width(n) : null) ?? double.NaN;
            if (own == 0 && g.Text.Length > 0 && char.IsLetterOrDigit(g.Text[0])) own = double.NaN; // a glyph left out of the font's subset
            double step = double.IsNaN(g.Step) ? double.IsNaN(own) ? LetterWidths.Typical(g.Text.Length > 0 ? g.Text : "0") : own : g.Step;
            // How wide the letter itself is, whatever the step to the next: a wide step is a gap the eye sees.
            double wide = (double.IsNaN(own) ? step : own) * em, left = rtl ? x - g.Right * em - wide : x + g.Right * em, foot = y - g.Up * em;
            x += (rtl ? -step : step) * em;
            string s = Character(g, font, ask);
            if (s.Length == 0 || s[0] is >= '\uE000' and <= '\uF8FF') continue;
            var at = m.Map(left, foot);
            var mid = m.Map(left + wide / 2, foot - 0.36 * em);
            if (clip is { } c && !c.Has(mid.X, mid.Y)) continue;
            _paper.Add(new Letter { Text = s, X = at.X, Foot = at.Y, Width = wide * kx, Em = em * ky, Turned = turned, Font = family + (bold ? "|b" : ""), Bold = bold, Run = run, Color = color });
        }
    }

    // What the glyph is in its own font is what the paper shows; the string beside it says the letter where two languages share one
    // (a Persian and an Arabic yeh), and where the font is silent.
    string Character(Glyph g, TrueTypeFont? font, SpoolFont ask)
    {
        if (g.Number is { } n)
        {
            bool letter = g.Text.Length == 1 && SpoolRows.IsRtl(g.Text[0]);
            if (font?.CharOf(n) is { } own && !(letter && SpoolRows.IsRtl(own)) && (g.Text.Length <= 1 || own >= '\uFB00')) return own.ToString();
            if (g.Text.Length > 0) return g.Text;
            if (_seen.TryGetValue((ask.Face, n), out var known)) return known;
            char? c = null;
            try { if (ask.Face.Length > 0) c = _glyphs.CharOf(ask, n); } catch { }
            return _seen[(ask.Face, n)] = c is null or '\0' ? Letter.Hole : c.Value.ToString();
        }
        return g.Text;
    }

    // "(2:1)991,55,,;20": characters:glyphs of a cluster, glyph number, step and shift in hundredths of em. All of it may be left out.
    static List<Glyph> Parse(string indices, string text, TrueTypeFont? font)
    {
        var to = new List<Glyph>();
        int at = 0, more = 0;
        if (indices.Length > 0)
            foreach (var one in indices.Split(';'))
            {
                string s = one.Trim();
                int chars = 1, glyphs = 1;
                if (s.StartsWith("(", StringComparison.Ordinal) && s.IndexOf(')') is > 0 and var end)
                {
                    var pair = s.Substring(1, end - 1).Split(':');
                    chars = Math.Max(1, (int)Number(pair[0], 1));
                    glyphs = pair.Length > 1 ? Math.Max(1, (int)Number(pair[1], 1)) : 1;
                    s = s.Substring(end + 1);
                }
                var f = s.Split(',');
                var g = new Glyph { Step = double.NaN, Text = "" };
                if (more > 0) more--; // the other glyphs of a cluster: their characters are with its first
                else
                {
                    int take = Math.Min(chars, text.Length - at);
                    if (take > 0) { g.Text = text.Substring(at, take); at += take; }
                    more = glyphs - 1;
                }
                if (ushort.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n)) g.Number = n;
                else if (g.Text.Length > 0) g.Number = font?.GlyphOf(g.Text[0]);
                else if (one.Length == 0 && at >= text.Length) continue;
                if (f.Length > 1 && f[1].Length > 0) g.Step = Number(f[1], 0) / 100;
                if (f.Length > 2) g.Right = Number(f[2], 0) / 100;
                if (f.Length > 3) g.Up = Number(f[3], 0) / 100;
                to.Add(g);
            }
        for (; at < text.Length; at++) to.Add(new Glyph { Step = double.NaN, Text = text[at].ToString(), Number = font?.GlyphOf(text[at]) });
        return to;
    }

    TrueTypeFont? Font(string name)
    {
        if (_fonts.TryGetValue(name, out var f)) return f;
        var d = Part(name);
        if (d != null && name.EndsWith(".odttf", StringComparison.OrdinalIgnoreCase)) Uncover(d, name);
        return _fonts[name] = d == null ? null : TrueTypeFont.Load(d, 0, d.Length);
    }

    // An .odttf has its first 32 bytes XORed with the GUID in its name, read from the end.
    static void Uncover(byte[] d, string name)
    {
        string file = name.Substring(name.LastIndexOf('/') + 1);
        var hex = new StringBuilder();
        foreach (char c in file.Substring(0, file.LastIndexOf('.'))) if (Uri.IsHexDigit(c)) hex.Append(c);
        if (hex.Length != 32 || d.Length < 32) return;
        for (int i = 0; i < 32; i++) d[i] ^= Convert.ToByte(hex.ToString(30 - i % 16 * 2, 2), 16);
    }
}
