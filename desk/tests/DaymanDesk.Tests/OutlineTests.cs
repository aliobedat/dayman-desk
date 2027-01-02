using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>
/// Desk 3: letters drawn as outlines. A real Chrome job (fixtures/spool/jobs.zip, an invented shop), pages built here at the sizes of
/// receipt printers, and the outlines of free fonts only (fixtures/outline/free-fonts.txt.gz: Liberation Sans, Serif and Mono under the
/// SIL Open Font License 1.1, DejaVu Sans under its own free one). The fonts of Windows are Microsoft's: they are read from the PC, on
/// Windows only, never from here.
/// </summary>
public static class OutlineTests
{
    static readonly RecordedOutlines Fonts = new(Fixture("outline", "free-fonts.txt.gz"));
    static readonly OutlineFonts All = Prepared(Fonts.Families.ToArray());

    static string Fixture(params string[] path)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "fixtures", "spool", "jobs.zip"))) d = d.Parent;
        return Path.Combine(new[] { d!.FullName, "fixtures" }.Concat(path).ToArray());
    }

    /// <summary>
    /// "F family|bold", then a line per character: code, step and contours in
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

    /// <summary>The fonts of this PC, or null where it is not Windows: said aloud, for a skipped check is no passed one.</summary>
    static IFontOutlines? OfWindows(string test)
    {
        if (System.OperatingSystem.IsWindows()) return new DaymanDesk.App.GdiFontOutlines();
        Console.WriteLine($"     SKIPPED {test}: it needs the fonts of Windows");
        return null;
    }

    sealed class Some : IFontOutlines
    {
        readonly IFontOutlines _all;
        public Some(IFontOutlines all, Func<string, bool> keep) { _all = all; Families = all.Families.Where(keep).ToList(); }
        public IReadOnlyList<string> Families { get; }
        public IReadOnlyDictionary<char, FontGlyph> Glyphs(string family, bool bold, string chars) => _all.Glyphs(family, bold, chars);
    }

    static OutlineFonts Ready(IFontOutlines source)
    {
        var f = new OutlineFonts(source);
        Assert.True(f.Prepare(TimeSpan.FromMinutes(1)), "prepared");
        return f;
    }

    // ---------------------------------------------------------------- pages built here

    /// <summary>Text lines set in a recorded font, every point rounded to the dots of the printer.</summary>
    sealed class Paper
    {
        public readonly List<GlyphOutline> Shapes = new();
        double _y;
        readonly Random _r;
        readonly IFontOutlines _fonts;
        public Paper(int seed, IFontOutlines? fonts = null) { _r = new Random(seed); _fonts = fonts ?? Fonts; }

        public Paper Line(string font, bool bold, double em, string text)
        {
            _y += 1.4 * em + _r.NextDouble();
            double x = 20 + _r.NextDouble();
            foreach (var c in text)
            {
                if (c == ' ') { x += _fonts.Glyphs(font, bold, ".")['.'].Advance * em; continue; }   // as wide as a point in nearly every font
                var g = _fonts.Glyphs(font, bold, c.ToString())[c];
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

    static Paper Make(string font, double em, int seed, IFontOutlines? fonts = null)
    {
        var p = new Paper(seed, fonts);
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
        if (OfWindows("a Chrome job read with its own font") is not { } windows) return;
        var r = OutlineReader.Read(c, Ready(windows));
        var page = r.Page();
        var text = string.Join("\n", page.Lines);
        Assert.True(r.Exact && page.Exact, "exact: " + r.Why);
        foreach (var s in new[] { "مطعم التجربة", "رقم الفاتورة: 10432", "شاورما عربي", "Pepsi", "1.750", "3.500", "0.500", "1.500", "المجموع 6.250 دينار" })
            Assert.True(text.Contains(s), $"«{s}» in:\n{text}");
        Assert.Equal(0, r.Letters.Count(l => l.Char == '?'), "unread shapes");
    }

    public static void TestOutlineChromeWithoutItsFont()
    {
        // The free fonts are fonts it was not printed with, here and on Windows.
        var all = new List<OutlineFonts> { All };
        if (OfWindows("a Chrome job read by the other fonts of the PC") is { } windows) all.Add(Ready(new Some(windows, f => f != "Tahoma")));
        foreach (var fonts in all)
        {
            var r = OutlineReader.Read(Chrome(), fonts);
            var text = string.Join("\n", r.Page().Lines);
            if (fonts != All) Console.WriteLine($"     without Tahoma: {(r.Exact ? "exact" : "in doubt")}, {r.Why}");
            if (r.Exact) foreach (var s in new[] { "10432", "1.750", "3.500", "0.500", "1.500", "6.250" }) Assert.True(text.Contains(s), $"«{s}» in:\n{text}\n{r.Why}");
        }
    }

    public static void TestOutlineEveryFontAndSize()
    {
        foreach (var font in Fonts.Families)
            foreach (var em in new[] { 25.0, 28, 34, 50, 75 })   // 9 to 27 points at 203 dots an inch, or 12 px at 600
                for (int seed = 0; seed < 3; seed++)
                {
                    var r = OutlineReader.ReadShapes(Make(font, em, seed).Shapes, All);
                    var got = string.Join(" ", Numbers(r.Page().Lines));
                    Assert.True(!r.Exact || got == Printed, $"{font} {em}: exact but {got}");
                    if (em > 30) Assert.True(r.Exact, $"{font} {em}: {Unsure(r)}");
                    Assert.Equal(Printed, got, $"{font} {em}");
                }
    }

    /// <summary>The same with the fonts receipts are really printed in, drawn here from the PC's own outlines.</summary>
    public static void TestOutlineWindowsFonts()
    {
        if (OfWindows("pages in Tahoma, Arial and the like") is not { } windows) return;
        var all = Ready(windows);
        int exact = 0, pages = 0;
        foreach (var font in new[] { "Tahoma", "Arial", "Segoe UI", "Verdana", "Times New Roman", "Courier New", "Calibri" }.Where(windows.Families.Contains))
            foreach (var em in new[] { 25.0, 34, 50, 75 })
            {
                var r = OutlineReader.ReadShapes(Make(font, em, 4, windows).Shapes, all);
                var got = string.Join(" ", Numbers(r.Page().Lines));
                pages++; if (r.Exact) exact++;
                Assert.True(!r.Exact || got == Printed, $"{font} {em}: exact but {got}");
            }
        Console.WriteLine($"     fonts of Windows: {exact} of {pages} pages exact");
        Assert.True(exact * 10 >= pages * 7, $"only {exact} of {pages} exact");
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
                var r = OutlineReader.ReadShapes(Make(font, em, 7).Shapes, others);
                pages++; if (r.Exact) exact++;
                if (r.Exact) Assert.Equal(Printed, string.Join(" ", Numbers(r.Page().Lines)), $"{font} {em}, {r.Why}");
            }
        }
        Console.WriteLine($"     unknown font: {exact} of {pages} pages exact");
    }

    static List<OutlinePoint> Walk(IReadOnlyList<OutlinePoint> c)
    {
        int from = Enumerable.Range(0, c.Count).OrderBy(i => c[i].X + c[i].Y).First();
        var p = Enumerable.Range(0, c.Count + 1).Select(i => c[(from + i) % c.Count]).ToList();
        double Far(OutlinePoint a, OutlinePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        double all = Enumerable.Range(1, c.Count).Sum(i => Far(p[i - 1], p[i])), gone = 0;
        var to = new List<OutlinePoint>();
        for (int i = 1; i < p.Count; i++)
        {
            double len = Far(p[i - 1], p[i]);
            for (; to.Count < 200 && to.Count * all / 200 <= gone + len; ) { double t = len == 0 ? 0 : (to.Count * all / 200 - gone) / len; to.Add(new OutlinePoint(p[i - 1].X + t * (p[i].X - p[i - 1].X), p[i - 1].Y + t * (p[i].Y - p[i - 1].Y))); }
            gone += len;
        }
        while (to.Count < 200) to.Add(p[0]);
        return to;
    }

    /// <summary>A shape half way between two characters is nobody's: the page is not exact.</summary>
    public static void TestOutlineBetweenTwoCharacters()
    {
        foreach (var (a, b) in new[] { ('.', ','), ('1', '7'), ('5', '3'), ('2', '7'), ('0', 'O') })
        {
            var from = Fonts.Glyphs("Liberation Sans", false, a.ToString())[a];
            var to = Fonts.Glyphs("Liberation Sans", false, b.ToString())[b];
            for (double part = 0.35; part < 0.7; part += 0.1)
            {
                var p = Make("Liberation Sans", 50, 3);
                // Both lines walked at one pace from their upper left: each point stands between the two.
                var mixed = from.Contours.Select((c, k) => (IReadOnlyList<OutlinePoint>)Walk(c).Zip(Walk(to.Contours[k]), (q, r) =>
                    new OutlinePoint(q.X + part * (r.X - q.X), q.Y + part * (r.Y - q.Y))).ToList()).ToList();
                p.Line("Liberation Sans", false, 50, "Change 10.");
                var last = p.Shapes[^1];
                p.Add(new FontGlyph(mixed, 0.5), last.X + 16, last.Y + last.Height, 50);
                var r = OutlineReader.ReadShapes(p.Shapes, All);
                Assert.True(!r.Exact, $"between {a} and {b} at {part:0.0} was taken for sure: {r.Letters[^1].Char} by {r.Letters[^1].Font}");
            }
        }
    }

    /// <summary>Rules, frames, a logo and the squares of a QR code are not letters.</summary>
    public static void TestOutlineDrawingsAreNotLetters()
    {
        var p = Make("DejaVu Sans", 50, 5);
        void Box(double x, double y, double w, double h) => p.Shapes.Add(new GlyphOutline(new[] { (IReadOnlyList<OutlinePoint>)new[] { new OutlinePoint(x, y), new OutlinePoint(x + w, y), new OutlinePoint(x + w, y + h), new OutlinePoint(x, y + h) } }, false));
        Box(0, 300, 900, 3); Box(0, 0, 4, 900); Box(20, 420, 700, 60);
        var r = new Random(1);
        for (int y = 0; y < 25; y++) for (int x = 0; x < 25; x++) if (r.Next(2) == 0) Box(200 + 8 * x, 1000 + 8 * y, 8, 8);
        p.Shapes.Add(new GlyphOutline(new[] { (IReadOnlyList<OutlinePoint>)Enumerable.Range(0, 40).Select(i => new OutlinePoint(1500 + 400 * Math.Cos(i / 6.4), 500 + 400 * Math.Sin(i / 6.4))).ToList() }, false));
        var read = OutlineReader.ReadShapes(p.Shapes, All);
        Assert.True(read.Exact, read.Why);
        Assert.Equal(Printed, string.Join(" ", Numbers(read.Page().Lines)));
        Assert.Equal(0, read.Letters.Count(l => l.Char == '?'), "unread shapes");
    }

    /// <summary>A page wider than its paper: Windows drops the points off it and the edge halves numbers. Never exact.</summary>
    public static void TestOutlineCutByThePaper()
    {
        var whole = Chrome();
        Assert.True(!whole.Cut, "the real job fits its paper");
        var cut = new SpoolContent { Kind = SpoolKind.Picture, Outlines = whole.Outlines, Cut = true };
        var r = OutlineReader.Read(cut, All);
        Assert.True(!r.Exact && !r.Page().Exact, "a cut page was taken for exact");
        // The same job on a narrower paper: the spool reader sees it.
        using var z = ZipFile.OpenRead(Fixture("spool", "jobs.zip"));
        using var s = z.GetEntry("chrome.spl")!.Open();
        var m = new MemoryStream(); s.CopyTo(m);
        var job = m.ToArray();
        int page = Enumerable.Range(16, job.Length - 60).First(i => BitConverter.ToUInt32(job, i) == 1 && BitConverter.ToUInt32(job, i + 40) == 0x464D4520);
        BitConverter.GetBytes(BitConverter.ToInt32(job, page + 72) * 85 / 100).CopyTo(job, page + 72);
        var narrow = SpoolReader.Read(job, new NoGlyphs());
        Assert.True(narrow.Cut, "not seen: " + narrow.Why);
        Assert.True(!OutlineReader.Read(narrow, All).Exact, "exact although cut");
    }

    public static void TestOutlineGarbageNeverThrows()
    {
        Assert.True(!OutlineReader.ReadShapes(Array.Empty<GlyphOutline>(), All).Exact, "nothing");
        var r = new Random(11);
        double Any() => r.Next(12) switch { 0 => double.NaN, 1 => double.PositiveInfinity, 2 => -1e300, 3 => 0, _ => r.NextDouble() * 300 };
        for (int n = 0; n < 60; n++)
        {
            var shapes = Enumerable.Range(0, r.Next(1, 200)).Select(_ => new GlyphOutline(Enumerable.Range(0, r.Next(0, 4)).Select(_ =>
                (IReadOnlyList<OutlinePoint>)Enumerable.Range(0, r.Next(0, 30)).Select(_ => n % 2 == 0 ? new OutlinePoint(Any(), Any()) : new OutlinePoint(r.Next(300), r.Next(300))).ToList()).ToList(), r.Next(2) == 0)).ToList();
            var read = OutlineReader.ReadShapes(shapes, All);
            Assert.True(!read.Exact, "garbage taken for an exact page: " + read.Why);
            _ = read.Page();
        }
    }

    /// <summary>A web font's shapes, proved by the arithmetic of a few papers, are read as this shop's own afterwards, also after a restart.</summary>
    public static void TestOutlineMemory()
    {
        var others = Without("Liberation Sans");
        var memory = new OutlineMemory();
        for (int seed = 0; seed < 3; seed++)
        {
            var r = OutlineReader.ReadShapes(Make("Liberation Sans", 38, seed).Shapes, others, memory);
            memory.Learn(r, new[] { 1048.350m, 1.750m, 3.500m, 2.100m, 8.350m });
        }
        var json = JsonSerializer.Serialize(memory);
        Assert.True(memory.Shapes.Count is > 5 and < 60, $"{memory.Shapes.Count} shapes");
        Assert.True(json.Length < 60_000, $"{json.Length} characters of JSON");
        var back = JsonSerializer.Deserialize<OutlineMemory>(json)!;
        var paper = Make("Liberation Sans", 38, 9).Shapes;
        int before = OutlineReader.ReadShapes(paper, others).Letters.Count(l => l.Sure && l.Char is >= '0' and <= '9');
        var read = OutlineReader.ReadShapes(paper, others, back);
        Assert.Equal(Printed, string.Join(" ", Numbers(read.Page().Lines)), read.Why);
        int after = read.Letters.Count(l => l.Sure && l.Char is >= '0' and <= '9');
        Assert.True(after >= before && after > 60, $"{before} digits sure before, {after} after");
        // Amounts nobody proved teach nothing.
        Assert.True(!new OutlineMemory().Learn(read, new[] { 77.777m }), "learned without a proof");
    }
}
