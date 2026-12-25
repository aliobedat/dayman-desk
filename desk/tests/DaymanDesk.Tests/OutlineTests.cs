using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>
/// Desk 3: letters drawn as outlines. A real Chrome job (fixtures/spool/jobs.zip, an invented shop), pages built here at the sizes of
/// receipt printers, and the outlines of seven Windows fonts recorded on a Windows machine (fixtures/outline/fonts.txt.gz).
/// </summary>
public static class OutlineTests
{
    static readonly RecordedOutlines Fonts = new(Fixture("outline", "fonts.txt.gz"));
    static readonly OutlineFonts All = Prepared(Fonts.Families.ToArray());

    static string Fixture(params string[] path)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "fixtures", "spool", "jobs.zip"))) d = d.Parent;
        return Path.Combine(new[] { d!.FullName, "fixtures" }.Concat(path).ToArray());
    }

    /// <summary>
    /// Outlines recorded with GdiFontOutlines (OutlineLab record): "F family|bold", then a line per character: code, step and contours in
    /// thousandths of an em, the first point of a contour and then the way to each next one.
    /// </summary>
    sealed class RecordedOutlines : IFontOutlines
    {
        readonly Dictionary<(string, bool), Dictionary<char, FontGlyph>> _all = new();
        readonly string[] _only;

        public RecordedOutlines(string file)
        {
            using var r = new StreamReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress));
            Dictionary<char, FontGlyph>? face = null;
            for (string? l; (l = r.ReadLine()) != null;)
            {
                var p = l.Split(' ', 3);
                if (l.StartsWith("F ")) { var f = l[2..].Split('|'); _all[(f[0], f[1] == "1")] = face = new(); continue; }
                face![(char)Convert.ToInt32(p[0], 16)] = new FontGlyph(p[2].Split(';').Select(c =>
                {
                    var v = c.Split(' ').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                    int x = 0, y = 0;
                    return (IReadOnlyList<OutlinePoint>)Enumerable.Range(0, v.Length / 2).Select(i => new OutlinePoint((x += v[2 * i]) / 1000.0, (y += v[2 * i + 1]) / 1000.0)).ToList();
                }).ToList(), int.Parse(p[1], CultureInfo.InvariantCulture) / 1000.0);
            }
            _only = _all.Keys.Select(k => k.Item1).Distinct().ToArray();
        }

        RecordedOutlines(RecordedOutlines all, string[] only) { _all = all._all; _only = only; }
        public RecordedOutlines Only(string[] families) => new(this, families);
        public IReadOnlyList<string> Families => _only;
        public IReadOnlyDictionary<char, FontGlyph> Glyphs(string family, bool bold, string chars) =>
            _all.TryGetValue((family, bold), out var f) ? chars.Distinct().Where(f.ContainsKey).ToDictionary(c => c, c => f[c]) : new Dictionary<char, FontGlyph>();
    }

    static OutlineFonts Prepared(params string[] families)
    {
        var f = new OutlineFonts(Fonts.Only(families));
        Assert.True(f.Prepare(TimeSpan.FromMinutes(1)), "prepared");
        return f;
    }

    static OutlineFonts Without(string family) => Prepared(Fonts.Families.Where(f => f != family).ToArray());

    // ---------------------------------------------------------------- pages built here

    /// <summary>Text lines set in a recorded font, every point rounded to the dots of the printer.</summary>
    sealed class Paper
    {
        public readonly List<GlyphOutline> Shapes = new();
        double _y;
        readonly Random _r;
        public Paper(int seed) { _r = new Random(seed); }

        public Paper Line(string font, bool bold, double em, string text)
        {
            _y += 1.4 * em + _r.NextDouble();
            double x = 20 + _r.NextDouble();
            foreach (var c in text)
            {
                if (c == ' ') { x += Fonts.Glyphs(font, bold, ".")['.'].Advance * em; continue; }   // as wide as a point in nearly every font
                var g = Fonts.Glyphs(font, bold, c.ToString())[c];
                Add(g, x, _y, em);
                x += g.Advance * em;
            }
            return this;
        }

        public void Add(FontGlyph g, double x, double y, double em) => Shapes.Add(new GlyphOutline(g.Contours.Select(c =>
            (IReadOnlyList<OutlinePoint>)c.Select(p => new OutlinePoint(Math.Round(x + p.X * em), Math.Round(y + p.Y * em))).ToList()).ToList(), false));
    }

    static readonly string[] Receipt =
    {
        "Invoice No: 10432", "25/12/2026 18:02", "Chicken Wrap 2 1.750 3.500", "Large Fries 1 1.250 1.250", "Pepsi 3 0.500 1.500", "Water 6 0.350 2.100", "Subtotal 8.350", "Tel 0791234567",
    };

    static Paper Make(string font, double em, int seed)
    {
        var p = new Paper(seed);
        foreach (var l in Receipt) p.Line(font, false, em, l);
        return p.Line(font, true, em * 1.3, "TOTAL 1,048.350");
    }

    static List<string> Numbers(IEnumerable<string> lines) =>
        lines.SelectMany(l => Regex.Matches(l, "[0-9](?:[0-9.,:/]*[0-9])?").Select(m => m.Value)).OrderBy(x => x, StringComparer.Ordinal).ToList();

    static string Unsure(OutlineReading r) => r.Why + ": " + string.Join(" ", r.Letters.Where(l => !l.Sure).Select(l => $"{l.Char}~{l.Rivals}"));

    static readonly string Printed = string.Join(" ", Numbers(Receipt.Append("TOTAL 1,048.350")));

    static SpoolContent Chrome()
    {
        using var z = ZipFile.OpenRead(Fixture("spool", "jobs.zip"));
        using var s = z.GetEntry("chrome.spl")!.Open();
        var m = new MemoryStream(); s.CopyTo(m);
        return SpoolReader.Read(m.ToArray(), new NoGlyphs());
    }
    sealed class NoGlyphs : IGlyphMap { public char? CharOf(SpoolFont font, ushort glyph) => null; }

    // ---------------------------------------------------------------- tests

    public static void TestOutlineChromeWithItsFont()
    {
        var c = Chrome();
        Assert.Equal(SpoolKind.Picture, c.Kind);
        var r = OutlineReader.Read(c.Outlines, All);
        var page = r.Page();
        var text = string.Join("\n", page.Lines);
        Assert.True(r.Exact && page.Exact, "exact: " + r.Why);
        foreach (var s in new[] { "مطعم التجربة", "رقم الفاتورة: 10432", "شاورما عربي", "Pepsi", "1.750", "3.500", "0.500", "1.500", "المجموع 6.250 دينار" })
            Assert.True(text.Contains(s), $"«{s}» in:\n{text}");
        Assert.Equal(0, r.Letters.Count(l => l.Char == '?'), "unread shapes");
    }

    public static void TestOutlineChromeWithoutItsFont()
    {
        var r = OutlineReader.Read(Chrome().Outlines, Without("Tahoma"));
        var text = string.Join("\n", r.Page().Lines);
        foreach (var s in new[] { "10432", "1.750", "3.500", "0.500", "1.500", "6.250" }) Assert.True(text.Contains(s), $"«{s}» in:\n{text}\n{r.Why}");
    }

    public static void TestOutlineEveryFontAndSize()
    {
        foreach (var font in Fonts.Families)
            foreach (var em in new[] { 25.0, 28, 34, 50, 75 })   // 9 to 27 points at 203 dots an inch, or 12 px at 600
                for (int seed = 0; seed < 3; seed++)
                {
                    var r = OutlineReader.Read(Make(font, em, seed).Shapes, All);
                    var got = string.Join(" ", Numbers(r.Page().Lines));
                    Assert.True(!r.Exact || got == Printed, $"{font} {em}: exact but {got}");
                    if (em > 30) Assert.True(r.Exact, $"{font} {em}: {Unsure(r)}");
                    Assert.Equal(Printed, got, $"{font} {em}");
                }
    }

    /// <summary>A web font: the page's font is not on the PC. What the reader is sure of must be right.</summary>
    public static void TestOutlineUnknownFont()
    {
        int exact = 0, pages = 0;
        foreach (var font in Fonts.Families)
        {
            var others = Without(font);
            foreach (var em in new[] { 25.0, 38, 75 })
            {
                var r = OutlineReader.Read(Make(font, em, 7).Shapes, others);
                pages++; if (r.Exact) exact++;
                if (r.Exact) Assert.Equal(Printed, string.Join(" ", Numbers(r.Page().Lines)), $"{font} {em}, {r.Why}");
            }
        }
        Console.WriteLine($"     unknown font: {exact} of {pages} pages exact");
    }

    /// <summary>A shape half way between two characters is nobody's: the page is not exact.</summary>
    public static void TestOutlineBetweenTwoCharacters()
    {
        foreach (var (a, b) in new[] { ('.', ','), ('1', '7'), ('5', '3'), ('2', '7'), ('0', 'O') })
        {
            var from = Fonts.Glyphs("Tahoma", false, a.ToString())[a];
            var to = Fonts.Glyphs("Tahoma", false, b.ToString())[b];
            for (double part = 0.4; part < 0.65; part += 0.1)
            {
                var p = Make("Tahoma", 50, 3);
                // Each point of the first outline goes a part of the way to the nearest point of the second.
                var mixed = from.Contours.Select(c => (IReadOnlyList<OutlinePoint>)c.Select(q =>
                {
                    var n = to.Contours.SelectMany(x => x).OrderBy(x => (x.X - q.X) * (x.X - q.X) + (x.Y - q.Y) * (x.Y - q.Y)).First();
                    return new OutlinePoint(q.X + part * (n.X - q.X), q.Y + part * (n.Y - q.Y));
                }).ToList()).ToList();
                p.Line("Tahoma", false, 50, "Change 10.");
                var last = p.Shapes[^1];
                p.Add(new FontGlyph(mixed, 0.5), last.X + 16, last.Y + last.Height, 50);
                var r = OutlineReader.Read(p.Shapes, All);
                Assert.True(!r.Exact, $"between {a} and {b} at {part:0.0} was taken for sure: {r.Letters[^1].Char}");
            }
        }
    }

    /// <summary>Rules, frames, a logo and the squares of a QR code are not letters.</summary>
    public static void TestOutlineDrawingsAreNotLetters()
    {
        var p = Make("Arial", 50, 5);
        void Box(double x, double y, double w, double h) => p.Shapes.Add(new GlyphOutline(new[] { (IReadOnlyList<OutlinePoint>)new[] { new OutlinePoint(x, y), new OutlinePoint(x + w, y), new OutlinePoint(x + w, y + h), new OutlinePoint(x, y + h) } }, false));
        Box(0, 300, 900, 3); Box(0, 0, 4, 900); Box(20, 420, 700, 60);
        var r = new Random(1);
        for (int y = 0; y < 25; y++) for (int x = 0; x < 25; x++) if (r.Next(2) == 0) Box(200 + 8 * x, 1000 + 8 * y, 8, 8);
        p.Shapes.Add(new GlyphOutline(new[] { (IReadOnlyList<OutlinePoint>)Enumerable.Range(0, 40).Select(i => new OutlinePoint(1500 + 400 * Math.Cos(i / 6.4), 500 + 400 * Math.Sin(i / 6.4))).ToList() }, false));
        var read = OutlineReader.Read(p.Shapes, All);
        Assert.True(read.Exact, read.Why);
        Assert.Equal(Printed, string.Join(" ", Numbers(read.Page().Lines)));
        Assert.Equal(0, read.Letters.Count(l => l.Char == '?'), "unread shapes");
    }

    public static void TestOutlineGarbageNeverThrows()
    {
        Assert.True(!OutlineReader.Read(Array.Empty<GlyphOutline>(), All).Exact, "nothing");
        var r = new Random(11);
        double Any() => r.Next(12) switch { 0 => double.NaN, 1 => double.PositiveInfinity, 2 => -1e300, 3 => 0, _ => r.NextDouble() * 300 };
        for (int n = 0; n < 60; n++)
        {
            var shapes = Enumerable.Range(0, r.Next(1, 200)).Select(_ => new GlyphOutline(Enumerable.Range(0, r.Next(0, 4)).Select(_ =>
                (IReadOnlyList<OutlinePoint>)Enumerable.Range(0, r.Next(0, 30)).Select(_ => n % 2 == 0 ? new OutlinePoint(Any(), Any()) : new OutlinePoint(r.Next(300), r.Next(300))).ToList()).ToList(), r.Next(2) == 0)).ToList();
            var read = OutlineReader.Read(shapes, All);
            Assert.True(!read.Exact, "garbage taken for an exact page: " + read.Why);
            _ = read.Page();
        }
    }

    /// <summary>A web font's shapes, proved by the arithmetic of a few papers, are read as this shop's own afterwards, also after a restart.</summary>
    public static void TestOutlineMemory()
    {
        var others = Without("Verdana");
        var memory = new OutlineMemory();
        for (int seed = 0; seed < 3; seed++)
        {
            var r = OutlineReader.Read(Make("Verdana", 38, seed).Shapes, others, memory);
            memory.Learn(r, new[] { 1048.350m, 1.750m, 3.500m, 2.100m, 8.350m });
        }
        var json = JsonSerializer.Serialize(memory);
        Assert.True(memory.Shapes.Count is > 6 and < 60, $"{memory.Shapes.Count} shapes");
        Assert.True(json.Length < 60_000, $"{json.Length} characters of JSON");
        var back = JsonSerializer.Deserialize<OutlineMemory>(json)!;
        var read = OutlineReader.Read(Make("Verdana", 38, 9).Shapes, others, back);
        Assert.Equal(Printed, string.Join(" ", Numbers(read.Page().Lines)), read.Why);
        Assert.True(read.Letters.Count(l => l.Font == "learned") > 40, read.Why);
        // Amounts nobody proved teach nothing.
        Assert.True(!new OutlineMemory().Learn(read, new[] { 77.777m }), "learned without a proof");
    }
}
