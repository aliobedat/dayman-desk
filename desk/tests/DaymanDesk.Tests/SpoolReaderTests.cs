using System.IO.Compression;
using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3: jobs of a real Windows print queue (fixtures/spool/jobs.zip, printed by the lab, an invented shop) and EMF pages built here.</summary>
public static class SpoolReaderTests
{
    static readonly Dictionary<string, byte[]> Jobs = Load();

    static Dictionary<string, byte[]> Load()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "fixtures", "spool", "jobs.zip"))) d = d.Parent;
        using var z = ZipFile.OpenRead(Path.Combine(d!.FullName, "fixtures", "spool", "jobs.zip"));
        return z.Entries.ToDictionary(e => e.Name, e => { using var s = e.Open(); var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); });
    }

    /// <summary>The glyph tables the lab recorded with GetGlyphIndices, per font.</summary>
    sealed class Glyphs : IGlyphMap
    {
        readonly Dictionary<string, Dictionary<ushort, char>> _t = new(StringComparer.OrdinalIgnoreCase);
        public Glyphs(string windows)
        {
            foreach (var line in Encoding.UTF8.GetString(Jobs[windows + "-glyphs.txt"]).Split('\n'))
                if (line.IndexOf(": ") is > 0 and var i)
                    _t[line[..i]] = line[(i + 2)..].Split(' ').Select(x => x.Split(':')).Where(x => x.Length == 2).ToDictionary(x => Convert.ToUInt16(x[0], 16), x => (char)Convert.ToInt32(x[1], 16));
        }
        public char? CharOf(SpoolFont f, ushort g) => _t.TryGetValue(f.Face, out var t) && t.TryGetValue(g, out var c) ? c : null;
    }

    static readonly Dictionary<string, Glyphs> Maps = new() { ["2022"] = new("2022"), ["2025"] = new("2025") };

    static SpoolContent Read(string job) => SpoolReader.Read(Jobs[job + ".spl"], Maps[job.StartsWith("2025") ? "2025" : "2022"]);

    /// <summary>The rows exactly; SHOW=1 in the environment prints every job as it is read.</summary>
    static void Same(string[] rows, SpoolContent c, string what)
    {
        if (Environment.GetEnvironmentVariable("SHOW") == "1") Console.WriteLine($"== {what} {c.Kind} {c.Why}\n   {string.Join("\n   ", c.Page?.Lines ?? Array.Empty<string>())}");
        Assert.Equal(SpoolKind.Page, c.Kind, what + " " + c.Why);
        Assert.Equal(string.Join("\n", rows), string.Join("\n", c.Page!.Lines), what);
    }

    static readonly string[] Receipt =
    {
        "مطعم التجربة", "رقم الفاتورة: 10432", "التاريخ 25/12/2026 18:02", "شاورما عربي  2  1.750  3.500", "بطاطا كبيرة  1  1.250  1.250",
        "Pepsi  3  0.500  1.500", "المجموع  6.250 دينار", "نقدا 10.000  الباقي 3.750", "شكرا لزيارتكم",
    };

    // ---------------------------------------------------------------- real jobs

    /// <summary>A piece seen before is told from memory: the same answer, for each piece its own, and the memory stays small.</summary>
    public static void TestPiecesAreRememberedByTheirDots()
    {
        var letters = PrintLetters.Shipped!;
        using var again = typeof(PrintLetters).Assembly.GetManifestResourceStream("letters.bin")!;
        var fresh = new PrintLetters(again);
        var r = new Random(5);
        var pieces = Enumerable.Range(0, 1700).Select(i => Enumerable.Range(0, 24 * 20).Select(_ => (byte)(r.Next(3) == 0 ? 1 : 0)).ToArray()).ToList();
        var first = pieces.Select(p => letters.Read(p, 24, 20)).ToList();
        for (int i = 0; i < pieces.Count; i += 40)
        {
            var (a, b, c) = (first[i], letters.Read(pieces[i], 24, 20), fresh.Read(pieces[i], 24, 20));
            Assert.True(a.Text == b.Text && a.Text == c.Text && a.Sure.SequenceEqual(b.Sure) && a.Sure.SequenceEqual(c.Sure) && a.At.SequenceEqual(c.At), "piece " + i);
        }
        PictureText.Warm();
    }

    public static void TestSpoolSamePaperFromEveryProgram()
    {
        int n = 0;
        foreach (var job in Jobs.Keys.Where(k => k.EndsWith(".spl")).Select(k => k[..^4]))
        {
            string mode = job[(job.IndexOf("-v", StringComparison.Ordinal) + 4)..];
            if (mode is "gdiplus" or "gdiplus-ltr" or "textrenderer" or "textout" or "drawtext" or "ansi1256" or "wpf" || job.Contains("v3-metafile"))
            {
                var c = Read(job);
                Same(Receipt, c, job);
                Assert.Equal(job.Contains("-v3-") ? "emf" : "xps", c.Page!.Source, job);
                Assert.True(c.Page.Exact, job);
                Assert.Equal(job.Contains("-v3-") ? 1 : 0, c.Metafiles.Count, job);
                Assert.Equal(mode == "gdiplus-ltr", c.Page.Runs.All(r => r.Bold), job + " bold");
                n++;
            }
            else if (mode == "html") Same(new[] { "html  Page 1 of 1" }.Concat(Receipt).Append("about:blank  12/25/2026").ToArray(), Read(job), job);
            else if (mode == "java") Same(new[] { Receipt[0], Receipt[1], Receipt[3], Receipt[5], Receipt[6] }, Read(job), job);
        }
        Assert.True(n >= 25, "jobs read: " + n);
    }

    public static void TestSpoolAmountsInTheirPlace()
    {
        // The same columns on both drivers: the pieces of the item rows from the left, at the same share of the paper's text width.
        double[] Places(string job)
        {
            var p = Read(job).Page!;
            double left = p.Runs.Min(r => r.X), wide = p.Runs.Max(r => r.Right) - left;
            int row = p.Lines.ToList().FindIndex(l => l.StartsWith("شاورما"));
            Assert.Equal("3.500|1.750|2|شاورما عربي", string.Join("|", p.Rows[row].Select(r => r.Text)), job);
            Assert.Equal("6.250 دينار|المجموع", string.Join("|", p.Rows[row + 3].Select(r => r.Text)), job);
            return p.Rows[row].Concat(p.Rows[row + 1]).SelectMany(r => new[] { (r.X - left) / wide, (r.Right - left) / wide }).ToArray();
        }
        foreach (var mode in new[] { "gdiplus", "gdiplus-ltr", "textout", "drawtext", "ansi1256", "html" })
        {
            var (a, b) = (Places("2022-v3-" + mode), Places("2022-v4-" + mode));
            for (int i = 0; i < a.Length; i++) Assert.True(Math.Abs(a[i] - b[i]) < 0.02, $"{mode} edge {i}: {a[i]:0.000} {b[i]:0.000}");
        }
    }

    public static void TestSpoolPicturesAndOutlines()
    {
        foreach (var job in new[] { "2022-v3-bitmap", "2025-v3-bitmap", "2022-v4-bitmap", "2022-v4-metafile" })
        {
            var c = Read(job);
            Assert.Equal(SpoolKind.Picture, c.Kind, job);
            Assert.True(c.Pictures > 0 && c.Page == null, job);
        }
        var chrome = Read("chrome");
        Assert.Equal(SpoolKind.Picture, chrome.Kind, "chrome");
        Assert.Equal(1, chrome.Metafiles.Count);
        // 116 paths, and the letters that are plain rectangles («.», «ا»): PATCOPY areas in a chrome job.
        Assert.Equal(128, chrome.Outlines.Count, "chrome outlines");
        Assert.True(chrome.Outlines.Count(o => o.Width is > 8 and < 13 && o.Height is > 10 and < 15 && o.Contours[0].Count == 4) == 5, "chrome points: " + string.Join(" ", chrome.Outlines.Where(o => o.Contours.Count == 1 && o.Contours[0].Count == 4).Select(o => $"{o.Width}x{o.Height}")));
        Assert.True(chrome.Outlines.All(o => o.X >= 0 && o.X + o.Width <= 5100 && o.Height > 0), "chrome places");
    }

    /// <summary>Chrome on a v4 driver (an invented sale): Windows puts each shape drawn more than once in a dictionary beside the page.</summary>
    public static void TestSpoolXpsSharedShapes()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "fixtures", "spool", "chrome-v4.xps"))) d = d.Parent;
        var job = File.ReadAllBytes(Path.Combine(d!.FullName, "fixtures", "spool", "chrome-v4.xps"));
        var c = SpoolReader.Read(job, new NoGlyphs());
        Assert.Equal(SpoolKind.Picture, c.Kind, c.Why);
        Assert.Equal(145, c.Outlines.Count, "122 of them are written on the page itself");
        // Without the dictionary letters are missing: such a page is not read at all.
        var without = new MemoryStream();
        using (var from = new ZipArchive(new MemoryStream(job)))
        using (var to = new ZipArchive(without, ZipArchiveMode.Create, true))
            foreach (var e in from.Entries.Where(e => !e.FullName.EndsWith(".dict", StringComparison.Ordinal)))
                using (var a = e.Open()) using (var b = to.CreateEntry(e.FullName).Open()) a.CopyTo(b);
        Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(without.ToArray(), new NoGlyphs()).Kind);
    }

    // ---------------------------------------------------------------- pages built here

    sealed class NoGlyphs : IGlyphMap { public char? CharOf(SpoolFont f, ushort g) => null; }

    /// <summary>Writes the few EMF records these tests need.</summary>
    sealed class Emf
    {
        readonly MemoryStream _m = new();
        int _records = 1;
        uint _next = 1;
        public int W = 576, H = 2000;

        public Emf Rec(uint type, params object[] v)
        {
            var b = new MemoryStream();
            foreach (var x in v)
            {
                var y = x switch { int i => BitConverter.GetBytes(i), uint u => BitConverter.GetBytes(u), short s => BitConverter.GetBytes(s), float f => BitConverter.GetBytes(f), byte[] a => a, _ => throw new Exception() };
                b.Write(y, 0, y.Length);
            }
            while (b.Length % 4 != 0) b.WriteByte(0);
            _m.Write(BitConverter.GetBytes(type)); _m.Write(BitConverter.GetBytes((int)b.Length + 8)); _m.Write(b.ToArray());
            _records++;
            return this;
        }

        public Emf Font(int height = -20, int weight = 400, byte charset = 0, int escapement = 0, string face = "Tahoma")
        {
            var name = new byte[64]; Encoding.Unicode.GetBytes(face).CopyTo(name, 0);
            Rec(82, _next, height, 0, escapement, escapement, weight, new byte[] { 0, 0, 0, charset, 0, 0, 0, 0 }, name);
            return Rec(37, _next++);
        }
        public Emf Brush(uint color) { Rec(39, _next, 0, color, 0); return Rec(37, _next++); }
        public Emf Align(uint a) => Rec(22, a);
        public Emf Color(uint c) => Rec(24, c);
        public Emf Area(int x, int y, int w, int h) => Rec(76, 0, 0, -1, -1, x, y, w, h, 0x00F00021, 0, 0, new byte[24], 0, 0, 0, 0, 0, 0);
        public Emf World(uint mode, float a, float b, float c, float d, float e, float f) => Rec(36, a, b, c, d, e, f, mode);

        /// <summary>A string with 11 units a letter (or the steps given).</summary>
        public Emf Text(int x, int y, string s, uint options = 0, int step = 11, int[]? steps = null, int[]? rect = null) => Codes(84, x, y, Encoding.Unicode.GetBytes(s), s.Length, options, step, steps, rect);
        public Emf Ansi(int x, int y, byte[] s, int step = 11) => Codes(83, x, y, s, s.Length, 0, step, null, null);
        Emf Codes(uint type, int x, int y, byte[] s, int n, uint options, int step, int[]? steps, int[]? rect)
        {
            int pad = (s.Length + 3) / 4 * 4;
            var body = new byte[pad]; s.CopyTo(body, 0);
            var r = rect ?? new[] { 0, 0, -1, -1 };
            return Rec(type, 0, 0, -1, -1, 1, 1f, 1f, x, y, n, 76, options, r[0], r[1], r[2], r[3], 76 + pad, body, (steps ?? Enumerable.Repeat(step, n).ToArray()).SelectMany(BitConverter.GetBytes).ToArray());
        }
        public Emf Small(int x, int y, string s) => Rec(108, x, y, s.Length, 0x100, 1, 1f, 1f, Encoding.Unicode.GetBytes(s));

        public byte[] Bytes()
        {
            Rec(14, 0, 16, 20);
            var body = _m.ToArray();
            var h = new MemoryStream();
            foreach (var v in new[] { 1, 108, 0, 0, W, H, 0, 0, W * 100 / 8, H * 100 / 8, 0x464D4520, 0x10000, 108 + body.Length, _records, 2, 0, 0, 0, W, H, W / 8, H / 8, 0, 0, 0, W * 125, H * 125 }) h.Write(BitConverter.GetBytes(v));
            h.Write(body);
            return h.ToArray();
        }

        public SpoolContent Read() => SpoolReader.Read(Spool(Bytes()), new NoGlyphs());
    }

    /// <summary>A spool file of these pages.</summary>
    static byte[] Spool(params byte[][] pages)
    {
        var m = new MemoryStream();
        void I(params int[] v) { foreach (int x in v) m.Write(BitConverter.GetBytes(x)); }
        I(0x10000, 16, 0, 0);
        foreach (var p in pages) { int at = (int)m.Length; I(0x0C, p.Length); m.Write(p); I(0x0E, 8, (int)m.Length - at, 0); }
        return m.ToArray();
    }

    static string Rows(SpoolContent c) => string.Join("|", c.Page?.Lines ?? Array.Empty<string>());

    public static void TestSpoolWhatTheEyeSees()
    {
        // White on white, under a later white area, clipped away and off the paper: not there. White on black: there.
        var c = new Emf().Font().Rec(18, 1).Text(10, 0, "Total 6.250")
            .Color(0xFFFFFF).Text(10, 40, "9.999").Brush(0).Area(0, 80, 300, 30).Text(10, 83, "7.500").Color(0)
            .Text(10, 120, "1.111").Brush(0xFFFFFF).Area(0, 115, 300, 40)
            .Rec(33).Rec(30, 0, 0, 5, 5).Text(10, 160, "2.222").Rec(34, -1)
            .Text(10, 200, "3.333", 0x4, rect: new[] { 0, 0, 0, 0 })
            .Text(700, 240, "4.444").Text(10, 280, "8.000").Read();
        Assert.Equal("Total 6.250|7.500|8.000", Rows(c));

        // An opaque text over an older one replaces it.
        Assert.Equal("5.000", Rows(new Emf().Font().Text(10, 0, "4.750").Text(10, 0, "5.000").Read()));
        // Transparent, both stay: nobody can read that, and it is no number.
        Assert.True(!System.Text.RegularExpressions.Regex.IsMatch(Rows(new Emf().Font().Rec(18, 1).Text(10, 0, "4.750").Text(12, 0, "5.000").Read()), @"\d\.\d"), "two texts on one place");
        // Bold made by printing twice.
        c = new Emf().Font().Rec(18, 1).Text(10, 0, "11.100").Text(11, 0, "11.100").Read();
        Assert.Equal("11.100", Rows(c)); Assert.True(c.Page!.Runs[0].Bold, "printed twice is bold");
        Assert.True(new Emf().Font(weight: 700).Text(10, 0, "11.100").Read().Page!.Runs[0].Bold, "bold font");
        // A line drawn through or under with characters.
        Assert.Equal("6.250", Rows(new Emf().Font().Rec(18, 1).Text(10, 0, "6.250").Text(10, 0, "_____").Read()));
    }

    public static void TestSpoolPlaces()
    {
        string At(Emf e) { var r = e.Read().Page!.Runs[0]; return $"{r.Text} {r.X:0} {r.Right:0} {r.Y + r.Height:0} {r.Height:0}"; }
        // Foot line: baseline alignment (24). A letter is 0.72 em high.
        Assert.Equal("6.250 100 155 300 14", At(new Emf().Font().Align(24).Text(100, 300, "6.250")));
        Assert.Equal("6.250 45 100 300 14", At(new Emf().Font().Align(24 | 2).Text(100, 300, "6.250")));
        Assert.Equal("6.250 73 128 300 14", At(new Emf().Font().Align(24 | 6).Text(100, 300, "6.250")));
        // The pen: MOVETOEX, then each text goes on where the last one ended.
        Assert.Equal("Total 6.250 100 221 300 14", At(new Emf().Font().Align(24 | 1).Rec(27, 100, 300).Text(0, 0, "Total ").Text(0, 0, "6.250")));
        // Window and viewport: 2 device units a unit, moved.
        Assert.Equal("6.250 200 310 600 29", At(new Emf().Font().Align(24).Rec(17, 8).Rec(9, 100, 100).Rec(11, 200, 200).Rec(10, 10, 10).Rec(12, 20, 20).Text(100, 300, "6.250")));
        // Tenths of a millimetre, y up: 8 device units a millimetre.
        Assert.Equal("6.250 80 124 240 12", At(new Emf().Font(-20).Align(24).Rec(17, 2).Text(100, -300, "6.250")));
        // World transforms: set, both multiplications, reset by RESTOREDC.
        Assert.Equal("6.250 210 320 610 29", At(new Emf().Font().Align(24).World(4, 1, 0, 0, 1, 5, 5).World(3, 2, 0, 0, 2, 0, 0).Text(100, 300, "6.250")));
        Assert.Equal("6.250 205 315 605 29", At(new Emf().Font().Align(24).World(4, 1, 0, 0, 1, 5, 5).World(2, 2, 0, 0, 2, 0, 0).Text(100, 300, "6.250")));
        Assert.Equal("6.250 100 155 300 14", At(new Emf().Font().Align(24).Rec(33).World(4, 3, 0, 0, 3, 0, 0).Font(-90, 700).Rec(34, -1).Text(100, 300, "6.250")));
        // A page printed sideways, by the font or by the transform, reads as if it stood.
        Assert.Equal("Total 6.250|Cash 7.000", Rows(new Emf().Font(escapement: 900).Align(24).Text(100, 900, "Total 6.250").Text(140, 900, "Cash 7.000").Read()));
        Assert.Equal("Total 6.250|Cash 7.000", Rows(new Emf().Font().Align(24).World(4, 0, 1, -1, 0, 500, 0).Text(100, 100, "Total 6.250").Text(100, 140, "Cash 7.000").Read()));
        // A mirrored drawing (SetLayout): places from the right, the text itself not mirrored.
        Assert.Equal("6.250 420 475 300 14", At(new Emf().Font().Align(24).Rec(115, 1).Text(100, 300, "6.250")));
        // POLYTEXTOUT: one record, two texts.
        var s = Encoding.Unicode.GetBytes("6.25");
        var dx = new[] { 11, 11, 11, 11 }.SelectMany(BitConverter.GetBytes).ToArray();
        Assert.Equal("6.25|6.25", Rows(new Emf().Font().Rec(97, 0, 0, -1, -1, 1, 1f, 1f, 2, 10, 10, 4, 120, 0, 0, 0, -1, -1, 128, 10, 60, 4, 120, 0, 0, 0, -1, -1, 128, s, dx).Read()));
    }

    /// <summary>The order Windows draws a string in, for a font of 11 units a letter: what a program that reverses text itself sends.</summary>
    static string Drawn(string logical)
    {
        var words = logical.Split(' ').Reverse().Select(w => w.Any(TextNormalizer.IsArabicLetter) ? TextNormalizer.Reverse(w) : w);
        return string.Join(" ", words);
    }

    public static void TestSpoolOneTextHoweverSent()
    {
        foreach (var row in new[] { "المجموع 6.250 دينار", "الخصم -1.500", "نسبة 16%", "رقم الفاتورة: 10432", "لا إله", "الهاتف 079-1234567", "Coca Cola علبة كبيرة جدا 330" })
        {
            // A sign before a number in a right-to-left string is printed after it: the row says what is printed.
            string want = row.Contains('%') ? "نسبة %16" : row == "الخصم -1.500" ? "الخصم 1.500-" : row, got;
            // Sent in reading order with the right-to-left flag: Windows orders it.
            got = Rows(new Emf().Font().Text(10, 10, row, 0x80).Read());
            if (row.StartsWith("الهاتف")) { Assert.Equal("الهاتف 1234567-079", got); continue; } // so Windows prints it, and so the eye sees it
            Assert.Equal(want, got, "logical");
            if (row.Contains("Coca") || row.Contains('-') || row.Contains('%') || row.Length < 8) continue;
            string v = Drawn(row);
            Assert.Equal(row, Rows(new Emf().Font().Text(10, 10, v, 0x1000).Read()), "reversed by the program");
            // Letter by letter, from the right and from the left, with no word about the widths; spaces not sent.
            Emf Letters(bool right, bool small)
            {
                var e = new Emf().Font().Rec(18, 1);
                foreach (int i in right ? Enumerable.Range(0, v.Length).Reverse() : Enumerable.Range(0, v.Length))
                    if (v[i] != ' ') _ = small ? e.Small(10 + i * 11, 10, v[i].ToString()) : e.Text(10 + i * 11, 10, v[i].ToString());
                return e;
            }
            foreach (var right in new[] { true, false }) Assert.Equal(row, Rows(Letters(right, false).Read()), "letter by letter");
            Assert.Equal(row, Rows(Letters(false, true).Read()), "letter by letter without widths");
        }
        // Old programs: bytes in the code page of the font.
        ReceiptAnalyzer.EnsureCodePages();
        Assert.Equal("المجموع 6.250", Rows(new Emf().Font(charset: 178).Ansi(10, 10, Encoding.GetEncoding(1256).GetBytes("المجموع 6.250")).Read()));
        // Shaped letters and a ligature by their own characters.
        Assert.Equal("سلام 5", Rows(new Emf().Font().Text(10, 10, "5 \uFEE1\uFEFC\uFEB3", 0x1000).Read()));
        // Arabic digits stand as printed.
        Assert.Equal("المجموع ٦٫٢٥٠", Rows(new Emf().Font().Text(10, 10, "المجموع ٦٫٢٥٠", 0x80).Read()));
        // Brackets turn with the text.
        Assert.Equal("شاي (كبير) 1.000", Rows(new Emf().Font().Text(10, 10, "شاي (كبير) 1.000", 0x80).Read()));
        Assert.Equal("المبلغ (1.000)", Rows(new Emf().Font().Text(10, 10, "المبلغ (1.000)", 0x80).Read()));
    }

    public static void TestSpoolGapsBetweenNumbers()
    {
        // The jump to the next column is inside the string: a wide step after a digit is a gap, never a digit that is wide.
        Assert.Equal("Tea  2  3.500", Rows(new Emf().Font().Text(10, 10, "Tea23.500", steps: new[] { 11, 11, 80, 90, 11, 6, 11, 11, 11 }).Read()));
        Assert.Equal("2  3.500", Rows(new Emf().Font().Text(10, 10, "23.500", steps: new[] { 40, 11, 6, 11, 11, 11 }).Read()));
        // Letters with no widths, each number placed by itself.
        Assert.Equal("Tea  2  1.750  3.500", Rows(new Emf().Font().Small(10, 10, "Tea").Small(200, 10, "2").Small(260, 10, "1.750").Small(340, 10, "3.500").Read()));
        // A font whose 1 is narrow.
        Assert.Equal("2  1.111  5.200", Rows(new Emf().Font().Text(10, 10, "21.1115.200", steps: new[] { 40, 7, 5, 7, 7, 40, 11, 5, 11, 11, 11 }).Read()));
        // One string, one letter apart: stays one number, also in a font of fixed width and with letters spaced out.
        Assert.Equal("Total 1.750", Rows(new Emf().Font(face: "Courier New").Text(10, 10, "Total 1.750", step: 12).Read()));
        Assert.Equal("Total  1.750", Rows(new Emf().Font(face: "Courier New").Text(10, 10, "Total  1.750", step: 12).Read()));
        Assert.Equal("1.750", Rows(new Emf().Font().Text(10, 10, "1.750", steps: new[] { 13, 8, 13, 13, 13 }).Read()));
        // Thousands written with a space keep their order beside Arabic words; two numbers do not become one.
        Assert.Equal("المجموع 12 500.000", Rows(new Emf().Font().Text(10, 10, "12 500.000 عومجملا", 0x1000).Read()));
        Assert.Equal("شاي 2 1.750", Rows(new Emf().Font().Text(10, 10, "1.750 2 ياش", 0x1000).Read()));
        // Big and small letters on one foot line are one row.
        Assert.Equal("Total 6.250 JD", Rows(new Emf().Font().Align(24).Text(10, 100, "Total ").Font(-40, 700).Text(76, 100, "6.250", steps: new[] { 22, 11, 22, 22, 22 }).Font().Text(181, 100, "JD").Read()));
    }

    public static void TestSpoolPagesAndEndings()
    {
        byte[] a = new Emf().Font().Text(10, 10, "Tea 1.000").Text(10, 1900, "Page 1").Bytes(), b = new Emf().Font().Text(10, 10, "Total 1.000").Bytes();
        var c = SpoolReader.Read(Spool(a, b), new NoGlyphs());
        Assert.Equal("Tea 1.000|Page 1|Total 1.000", Rows(c));
        Assert.Equal(2, c.Metafiles.Count);
        Assert.True(c.Metafiles[1].SequenceEqual(b), "the page's own file");
        var job = Spool(a, b);
        Assert.Equal("Tea 1.000|Page 1|Total 1.000", Rows(SpoolReader.Read(job.Concat(new byte[65536 - job.Length]).ToArray(), new NoGlyphs())), "zeros after the end");
        // A page just begun, its size not yet written: empty it is no page; with text on it the job is not finished.
        var open = job.Concat(new byte[] { 0x0C, 0, 0, 0, 0, 0, 0, 0 }).ToArray();
        byte[] begun = new Emf().Font().Bytes(), half = new Emf().Font().Text(10, 10, "Discount").Bytes();
        Assert.Equal(SpoolKind.Page, SpoolReader.Read(open.Concat(begun).Concat(new byte[5000]).ToArray(), new NoGlyphs()).Kind);
        Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(open.Concat(half).Concat(new byte[5000]).ToArray(), new NoGlyphs()).Kind);
        // Cut anywhere inside a page: nothing, for the total may be in what is missing.
        for (int n = 1; n < a.Length + 24; n += 7) Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(job[..n], new NoGlyphs()).Kind, "cut at " + n);

        Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(Array.Empty<byte>(), new NoGlyphs()).Kind);
        Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(new byte[5000], new NoGlyphs()).Kind);
        var raw = Encoding.ASCII.GetBytes("\x1b@Total 6.250\n\x1dV\0");
        c = SpoolReader.Read(raw, new NoGlyphs());
        Assert.Equal(SpoolKind.Raw, c.Kind); Assert.True(ReferenceEquals(raw, c.Raw), "raw bytes");
    }

    /// <summary>A 24-bit picture on the page; dark says which dots are ink.</summary>
    static Emf Picture(Emf e, int x, int y, int w, int h, int cols, int rows, Func<int, int, bool> dark)
    {
        int stride = (cols * 3 + 3) / 4 * 4;
        var bits = Enumerable.Repeat((byte)255, stride * rows).ToArray();
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) if (dark(c, r)) for (int k = 0; k < 3; k++) bits[(rows - 1 - r) * stride + c * 3 + k] = 0;
        return e.Rec(81, 0, 0, -1, -1, x, y, 0, 0, cols, rows, 80, 40, 120, bits.Length, 0, 0x00CC0020, w, h, 40, cols, rows, (short)1, (short)24, 0, bits.Length, 0, 0, 0, 0, bits);
    }

    static Emf Words(Emf e, int rows) { e.Font(); for (int i = 0; i < rows; i++) e.Text(10, 300 + i * 30, $"Item number {i}  1.000  {i}.500"); return e; }

    // The three corner squares of a QR of 25 dots, the rest at random.
    static bool[,] FakeQr()
    {
        var rnd = new Random(5); var q = new bool[25, 25];
        for (int y = 0; y < 25; y++) for (int x = 0; x < 25; x++) q[y, x] = rnd.Next(2) == 0;
        foreach (var (cx, cy) in new[] { (0, 0), (18, 0), (0, 18) })
            for (int y = 0; y < 7; y++) for (int x = 0; x < 7; x++) q[cy + y, cx + x] = Math.Max(Math.Abs(x - 3), Math.Abs(y - 3)) != 2;
        return q;
    }

    public static void TestSpoolPagePictureAndCodes()
    {
        var q = FakeQr();
        // A logo beside text is still text; a page drawn as a picture with only its number as characters is not.
        var c = Words(Picture(new Emf(), 100, 0, 300, 200, 30, 20, (x, y) => (x + y) % 3 == 0), 10).Read();
        Assert.Equal(SpoolKind.Page, c.Kind, c.Why); Assert.Equal(1, c.Pictures); Assert.Equal(0, c.Codes.Count);
        c = Picture(new Emf(), 0, 0, 576, 900, 144, 225, (x, y) => (x * 7 + y * 3) % 5 == 0).Font().Text(200, 1000, "Page 1").Read();
        Assert.Equal(SpoolKind.Picture, c.Kind, c.Why); Assert.Equal("Page 1", Rows(c));
        // A picture behind the text.
        c = Words(Picture(new Emf { H = 2000 }, 0, 0, 576, 2000, 144, 100, (x, y) => (x + y) % 9 == 0), 12).Read();
        Assert.Equal(SpoolKind.Page, c.Kind, c.Why); Assert.Equal(12, c.Page!.Rows.Count);
        // An empty picture is nothing.
        Assert.Equal(0, Picture(new Emf(), 0, 0, 576, 900, 40, 40, (_, _) => false).Read().Pictures);
        // A QR as a picture with a white edge, and as small squares: only its place. However big, it does not make the page a picture.
        c = Words(Picture(new Emf(), 100, 0, 290, 290, 145, 145, (x, y) => x is >= 10 and < 135 && y is >= 10 and < 135 && q[(y - 10) / 5, (x - 10) / 5]), 3).Read();
        Assert.Equal(SpoolKind.Page, c.Kind, c.Why); Assert.Equal(1, c.Codes.Count, "qr picture");
        Assert.True(c.Codes[0].Qr && Math.Abs(c.Codes[0].X - 120) < 1 && Math.Abs(c.Codes[0].Width - 250) < 1, $"qr at {c.Codes[0].X} {c.Codes[0].Width}");
        var e = Words(new Emf(), 3).Brush(0);
        for (int y = 0; y < 25; y++) for (int x = 0; x < 25; x++) if (q[y, x]) e.Area(100 + x * 6, 20 + y * 6, 6, 6);
        c = e.Read();
        Assert.Equal(SpoolKind.Page, c.Kind, c.Why); Assert.True(c.Codes.Count == 1 && c.Codes[0].Qr && c.Codes[0].Width == 150, "qr squares");
        // Bars.
        e = Words(new Emf(), 3).Brush(0);
        for (int i = 0; i < 30; i++) e.Area(100 + i * 7, 20, 2 + i % 3, 60);
        c = e.Read();
        Assert.True(c.Codes.Count == 1 && !c.Codes[0].Qr, "bars");
    }

    public static void TestSpoolOutlineShapes()
    {
        // A path with a hole (two contours), a point as an area, and a white path nobody sees.
        var e = new Emf().Brush(0).Rec(59).Rec(27, 10, 10).Rec(54, 30, 10).Rec(54, 30, 50).Rec(54, 10, 50).Rec(61).Rec(27, 15, 15).Rec(88, 0, 0, 0, 0, 3, (short)15, (short)45, (short)25, (short)45, (short)25, (short)15).Rec(61).Rec(60).Rec(62, 0, 0, 0, 0)
            .Area(40, 46, 4, 4).Brush(0xFFFFFF).Rec(59).Rec(27, 60, 10).Rec(54, 80, 10).Rec(54, 70, 50).Rec(61).Rec(60).Rec(62, 0, 0, 0, 0);
        var c = e.Read();
        Assert.Equal(2, c.Outlines.Count);
        Assert.Equal(2, c.Outlines[0].Contours.Count);
        Assert.True(c.Outlines[0] is { X: 10, Y: 10, Width: 20, Height: 40, EvenOdd: true }, "box of the path");
        Assert.True(c.Outlines[1] is { X: 40, Y: 46, Width: 4, Height: 4 }, "the point");
        Assert.Equal(SpoolKind.Picture, c.Kind);

        // The row builder others call with letters they recognised, ink widths unknown.
        var page = PlacedChar.ToPage("6.250 JD".Select((ch, i) => new PlacedChar { Text = ch.ToString(), X = 10 + i * 11, Foot = 100, Em = 20 }).Where(x => x.Text != " "), "outline", false, 576);
        Assert.Equal("6.250 JD", page.Lines[0]); Assert.True(!page.Exact && page.Width == 576, "page");
    }

    // ---------------------------------------------------------------- XPS built here

    /// <summary>A package of one page, its font the one inside a real job.</summary>
    static byte[] Xps(string page, bool list = true, string? fontName = null)
    {
        const string ns = "xmlns=\"http://schemas.microsoft.com/xps/2005/06\"";
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] b) { using var s = z.CreateEntry(name).Open(); s.Write(b); }
            void Xml(string name, string x) => Add(name, Encoding.UTF8.GetBytes(x));
            if (list)
            {
                Xml("F.fdseq", $"<FixedDocumentSequence {ns}><DocumentReference Source=\"/D/1/F.fdoc\"/></FixedDocumentSequence>");
                Xml("D/1/F.fdoc/[1].last.piece", "/></FixedDocument>");
                Xml("D/1/F.fdoc/[0].piece", $"<FixedDocument {ns}><PageContent Source=\"Pages/1.fpage\"");
            }
            Xml("D/1/Pages/1.fpage", $"<FixedPage Width=\"300\" Height=\"900\" {ns} xmlns:x=\"http://schemas.microsoft.com/xps/2005/06/resourcedictionary-key\">{page}</FixedPage>");
            using var real = new ZipArchive(new MemoryStream(Jobs["2022-v4-wpf.spl"]));
            var font = new MemoryStream();
            foreach (var e in real.Entries.Where(e => e.FullName.Contains(".ODTTF")).OrderBy(e => e.FullName)) { using var s = e.Open(); s.CopyTo(font); }
            Add(fontName ?? "D/R/2dc0ecb1-9b6a-4325-ad82-99f70a82882b.odttf", font.ToArray());
        }
        return m.ToArray();
    }

    static string Run(string attributes, int y, string fill = "#000000") =>
        $"<Glyphs FontUri=\"../../R/2dc0ecb1-9b6a-4325-ad82-99f70a82882b.odttf\" FontRenderingEmSize=\"13\" OriginX=\"20\" OriginY=\"{y}\" Fill=\"{fill}\" {attributes}/>";

    public static void TestSpoolXpsPages()
    {
        string Rows(string page) => SpoolReaderTests.Rows(SpoolReader.Read(Xps(page), new NoGlyphs()));
        // Glyph numbers alone: the font in the job says what they are (3 is a space, 17 a point).
        Assert.Equal("1.250 6", Rows(Run("Indices=\"20;17;21;24;19;3;25\"", 30)));
        Assert.Equal("مطعم", Rows(Run("Indices=\"996;972;964;995\"", 30)));
        // The glyph is what is printed, whatever the string beside it says.
        Assert.Equal("1.250", Rows(Run("Indices=\"20;17;21;24;19\" UnicodeString=\"9.250\"", 30)));
        // Two characters in one glyph, right to left.
        Assert.Equal("سلام", Rows(Run("BidiLevel=\"1\" Indices=\"947;(2:1)1020;995\" UnicodeString=\"سلام\"", 30).Replace("OriginX=\"20\"", "OriginX=\"200\"")));
        // White, transparent, clipped, covered: not there. White on a dark area: there. A brush by name, a nested transform.
        Assert.Equal("7.500|4.000", Rows(Run("UnicodeString=\"1.111\"", 30, "#FFFFFF") + Run("UnicodeString=\"1.111\"", 60, "#00000000") + Run("UnicodeString=\"1.111\" Clip=\"M 0,0 L 5,0 5,5 0,5 z\"", 90)
            + Run("UnicodeString=\"1.111\"", 120) + "<Path Data=\"M 0,100 H 300 V 130 H 0 Z\" Fill=\"#FFFFFFFF\"/>"
            + "<Path Data=\"m 0,140 l 300,0 0,30 -300,0 z\" Fill=\"#FF000000\"/>" + Run("UnicodeString=\"7.500\"", 160, "#FFFFFF")
            + "<Canvas><Canvas.Resources><SolidColorBrush x:Key=\"b\" Color=\"#FF101010\"/></Canvas.Resources><Canvas RenderTransform=\"2,0,0,2,0,100\">" + Run("UnicodeString=\"4.000\"", 60, "{StaticResource b}") + "</Canvas></Canvas>"));
        // Letters as paths, and a picture.
        var c = SpoolReader.Read(Xps("<Path Fill=\"#000000\" Data=\"F1 M 10,10 C 20,0 30,0 40,10 S 60,20 70,10 Q 80,40 40,50 Z M 20,20 l 10,0 v 10 z\"/><Path Data=\"M 0,100 L 300,100 300,500 0,500 z\"><Path.Fill><ImageBrush ImageSource=\"/i.png\" Viewport=\"0,100,300,400\"/></Path.Fill></Path>"), new NoGlyphs());
        Assert.Equal(SpoolKind.Picture, c.Kind, c.Why); Assert.Equal(1, c.Outlines.Count); Assert.Equal(2, c.Outlines[0].Contours.Count); Assert.Equal(1, c.Pictures);
        // Without its lists the pages are found by their names; a listed page that is not there makes the job unreadable.
        Assert.Equal("1.250", SpoolReaderTests.Rows(SpoolReader.Read(Xps(Run("UnicodeString=\"1.250\"", 30), false), new NoGlyphs())));
        // Without its font the string is still there; without both, holes.
        Assert.Equal("1.250", SpoolReaderTests.Rows(SpoolReader.Read(Xps(Run("UnicodeString=\"1.250\"", 30), true, "x.odttf"), new NoGlyphs())));
        Assert.Equal(SpoolKind.Picture, SpoolReader.Read(Xps(Run("Indices=\"20;17;21\"", 30), true, "x.odttf"), new NoGlyphs()).Kind);
        // Zeros after the end; a job cut short.
        var job = Xps(Run("UnicodeString=\"1.250\"", 30));
        Assert.Equal("1.250", SpoolReaderTests.Rows(SpoolReader.Read(job.Concat(new byte[90_000]).ToArray(), new NoGlyphs())));
        for (int n = 4; n < job.Length; n += 9973) Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(job[..n], new NoGlyphs()).Kind);
        // Nested without end, and a part that unpacks to far too much.
        Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(Xps(string.Concat(Enumerable.Repeat("<Canvas>", 20_000)) + string.Concat(Enumerable.Repeat("</Canvas>", 20_000))), new NoGlyphs()).Kind);
        Assert.Equal(SpoolKind.Unreadable, SpoolReader.Read(Xps(new string(' ', 60_000_000)), new NoGlyphs()).Kind);
    }

    public static void TestSpoolBrokenXpsParts()
    {
        // The damage inside the parts, where the zip's own checks do not see it: the page's XML and the font.
        var rnd = new Random(7);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string page = Run("BidiLevel=\"1\" Indices=\";983;994,55;(2:1)3,,20,5;29\" UnicodeString=\"رقم : \"", 30) + Run("UnicodeString=\"10432\" Clip=\"M 0,0 L 300,0 300,300 0,300 z\"", 60)
            + "<Canvas RenderTransform=\"1,0,0,1,5,5\"><Path Data=\"F1 M 1,1 C 2,2 3,3 4,4 L 9,9 A 1,1 0 0 1 4,4 z\" Fill=\"#FF000000\"/></Canvas>";
        for (int i = 0; i < 400; i++)
        {
            var p = page.ToCharArray();
            for (int k = rnd.Next(1, 12); k > 0; k--) p[rnd.Next(p.Length)] = " 0123456789-.,;:()eEMLCZzx#\""[rnd.Next(28)];
            SpoolReader.Read(Xps(new string(p)), new NoGlyphs());
            if (clock.Elapsed.TotalSeconds > 40) break;
        }
        Assert.True(clock.Elapsed.TotalSeconds < 60, "slow");
    }

    // ---------------------------------------------------------------- broken jobs

    public static void TestSpoolBrokenJobsNeverThrow()
    {
        var rnd = new Random(20261225);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double worst = 0; string slow = "";
        int read = 0;
        var small = Jobs.Where(j => j.Key.EndsWith(".spl") && !j.Key.Contains("-v4-")).Concat(Jobs.Where(j => j.Key is "2022-v4-wpf.spl" or "2022-v4-bitmap.spl")).ToList();
        foreach (var (name, job) in small)
        {
            int times = name.Contains("-v4-") ? 60 : job.Length > 150_000 ? 40 : 220;
            // Damage most often falls in the first pages of the file, where the records are.
            int size = Array.FindLastIndex(job, b => b != 0) + 1;
            for (int i = 0; i < times; i++)
            {
                var d = (byte[])job.Clone();
                int cuts = 1 << rnd.Next(7);
                for (int k = 0; k < cuts; k++)
                    switch (rnd.Next(4))
                    {
                        case 0: d[rnd.Next(size)] = (byte)rnd.Next(256); break;
                        case 1: d[rnd.Next(size)] ^= (byte)(1 << rnd.Next(8)); break;
                        case 2: BitConverter.GetBytes(rnd.Next(2) == 0 ? -1 : int.MaxValue - rnd.Next(64)).CopyTo(d, rnd.Next(size - 4) & ~3); break;
                        default: Array.Clear(d, rnd.Next(size - 8), 8); break;
                    }
                if (rnd.Next(3) == 0) d = d[..rnd.Next(1, d.Length)];
                double t = clock.Elapsed.TotalMilliseconds;
                var c = SpoolReader.Read(d, Maps["2022"]);
                t = clock.Elapsed.TotalMilliseconds - t;
                if (t > worst) (worst, slow) = (t, name + " " + c.Why);
                if (c.Kind == SpoolKind.Page) read++;
                Assert.True(c.Kind != SpoolKind.Page || c.Page != null, "a page without text");
            }
        }
        Console.WriteLine($"  broken jobs in {clock.Elapsed.TotalSeconds:0.0} s, slowest {worst:0} ms ({slow}), {read} still read as pages");
        Assert.True(worst < 5000, "slow: " + slow);
        Assert.True(SpoolReader.Read(null!, null!).Kind == SpoolKind.Unreadable, "null");
        Assert.True(SpoolReader.Read(Jobs["2022-v3-gdiplus.spl"], null!).Kind == SpoolKind.Picture, "no glyph map: holes, never an exception");
    }

    public static void TestSpoolBigJobs()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // 8 MB: a big picture under the text, a long paper, a page of tiny outlines and areas.
        var c = Words(Picture(new Emf(), 100, 0, 200, 200, 1650, 1650, (x, y) => (x ^ y) % 7 == 0), 40).Read();
        Assert.Equal(SpoolKind.Page, c.Kind, c.Why);
        double a = clock.Elapsed.TotalSeconds; clock.Restart();
        var e = new Emf { H = 2_000_000 }.Font();
        for (int i = 0; i < 4000; i++) e.Text(10, i * 30, $"Item number {i % 100}").Text(300, i * 30, $"{i % 90}.500");
        c = e.Read();
        Assert.Equal(4000, c.Page!.Rows.Count); Assert.Equal("Item number 7  7.500", c.Page.Lines[7]);
        double b = clock.Elapsed.TotalSeconds; clock.Restart();
        e = new Emf().Brush(0);
        for (int i = 0; i < 80_000; i++) e.Area(i % 500, i / 500 * 9, 3, 7);
        c = e.Read();
        Assert.True(c.Outlines.Count == 80_000, c.Why);
        double d = clock.Elapsed.TotalSeconds; clock.Restart();
        // Far more letters than a receipt has: refused, not worked on.
        e = new Emf().Font();
        for (int i = 0; i < 60; i++) e.Text(0, i, new string('1', 2000), step: 0);
        Assert.Equal(SpoolKind.Unreadable, e.Read().Kind);
        double f = clock.Elapsed.TotalSeconds;
        Console.WriteLine($"  8 MB picture {a:0.0} s, 4000 rows {b:0.0} s, 80000 areas {d:0.0} s, too many letters {f:0.0} s");
        Assert.True(Math.Max(Math.Max(a, b), Math.Max(d, f)) < 10, "slow");
    }
}
