using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using DaymanDesk.App;
using DaymanDesk.Core;

/// <summary>Lab only. gen: write receipts; read: read them back from a printer's queue and compare; record: this PC's outlines of a few fonts.</summary>
static class Lab
{
    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        switch (a[0])
        {
            case "gen": Receipts.Write(a[1], int.Parse(a[2]), a[3], int.Parse(a[4]), new GdiFontOutlines().Families); return 0;
            case "count": Console.WriteLine(Jobs(a[1]).Count); return 0;
            case "read": return Read(a[1], a[2], a[3], a[4]);
            case "record": return Record(a.Skip(1).ToArray());
            case "dump": foreach (var (id, doc) in Jobs(a[1])) if (ReadJob(a[1], id) is { } d) Dump($"{a[2]}-{doc}", d); return 0;
        }
        return 2;
    }

    static readonly Regex Number = new(@"[0-9](?:[0-9.,:/\-]*[0-9])?", RegexOptions.Compiled);

    public static IEnumerable<string> NumbersIn(string s)
    {
        var plain = string.Concat(s.Select(c => c is >= '\u0660' and <= '\u0669' ? (char)(c - '\u0660' + '0') : c == '\u066B' ? '.' : c == '\u066C' ? ',' : c));
        return Number.Matches(plain).Cast<Match>().Select(m => m.Value);
    }

    sealed class NoGlyphs : IGlyphMap { public char? CharOf(SpoolFont font, ushort glyph) => null; }

    sealed class Sum { public int Pages, Exact, Right, Missing, WrongExact, WrongUnsure; public double Ms; }

    static int Read(string printer, string truthFile, string name, string keep)
    {
        Directory.CreateDirectory(keep);
        var truth = File.ReadAllLines(truthFile).Select(l => l.Split('\t')).ToDictionary(l => l[0]);
        var sw = Stopwatch.StartNew();
        var source = new GdiFontOutlines();
        double list = sw.Elapsed.TotalMilliseconds;
        var fonts = new OutlineFonts(source);
        bool all = fonts.Prepare(TimeSpan.FromSeconds(2));
        Console.WriteLine($"FONTS {fonts.Families} families, listed in {list:0} ms, {fonts.Ready} prepared in {sw.Elapsed.TotalMilliseconds - list:0} ms{(all ? "" : " (time over)")}, {GC.GetTotalMemory(true) / 1e6:0} MB, {(Environment.Is64BitProcess ? "x64" : "x86")}");
        while (!fonts.Prepare(TimeSpan.FromSeconds(2))) { }
        var by = new SortedDictionary<string, Sum>(StringComparer.Ordinal);
        int dumped = 0;
        foreach (var (id, doc) in Jobs(printer))
        {
            if (!truth.TryGetValue(doc, out var t)) { Console.WriteLine($"  job «{doc}» is not a receipt"); continue; }
            var data = ReadJob(printer, id);
            if (data == null) { Console.WriteLine($"  {doc}: cannot read the job"); continue; }
            var job = SpoolReader.Read(data, new NoGlyphs());
            sw.Restart();
            var r = OutlineReader.Read(job.Outlines, fonts);
            var page = r.Page();
            double ms = sw.Elapsed.TotalMilliseconds;
            var want = t[4].Split(' ').ToList();
            var got = page.Runs.SelectMany(x => NumbersIn(x.Text)).ToList();
            var missing = new List<string>();
            foreach (var n in want) if (!got.Remove(n)) missing.Add(n);
            // What stays in got was not printed so: a wrong number, or a part of one with a hole.
            foreach (var key in new[] { $"{t[1]}", $"~{name} {t[2]} px", $"~~{name} all" })
            {
                if (!by.TryGetValue(key, out var s)) by[key] = s = new Sum();
                s.Pages++; s.Ms += ms; s.Right += want.Count - missing.Count; s.Missing += missing.Count;
                if (r.Exact) { s.Exact++; s.WrongExact += Math.Max(missing.Count, got.Count); } else s.WrongUnsure += got.Count;
            }
            bool bad = r.Exact ? missing.Count + got.Count > 0 : true;
            if (bad)
            {
                Console.WriteLine($"  {(r.Exact ? "WRONG " : "")}{doc} {t[1]} {t[2]}px {t[3]} [{job.Kind} {job.Why}] {r.Why}; missing {string.Join(" ", missing)}; extra {string.Join(" ", got)}; {string.Join(" ", r.Letters.Where(l => !l.Sure && l.Char is (>= '0' and <= '9') or '.' or ',' or '-' or ':').Select(l => $"{l.Char}~{l.Rivals}").Distinct().Take(8))}");
                File.WriteAllBytes(Path.Combine(keep, $"{name}-{doc}.spl"), data);
                if (r.Exact && dumped++ < 6) Dump($"{name}-{doc}", data);
            }
        }
        Console.WriteLine($"TABLE {name} on {printer}");
        foreach (var k in by) Console.WriteLine($"  {k.Key,-28} pages {k.Value.Pages,3} exact {k.Value.Exact,3} | numbers right {k.Value.Right,4}, unread {k.Value.Missing,3}, WRONG ON EXACT {k.Value.WrongExact}, other on unsure pages {k.Value.WrongUnsure,3} | {k.Value.Ms / k.Value.Pages:0} ms");
        return 0;
    }

    static void Dump(string name, byte[] data)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, true)) gz.Write(data, 0, data.Length);
        var b64 = Convert.ToBase64String(ms.ToArray());
        Console.WriteLine($"DUMP {name} {data.Length}");
        for (int i = 0; i < b64.Length; i += 4000) Console.WriteLine("D64 " + b64.Substring(i, Math.Min(4000, b64.Length - i)));
        Console.WriteLine("DUMPEND");
    }

    /// <summary>
    /// The outlines of fonts as short text, for the tests on a machine without them (fixtures/outline/fonts.txt.gz): "F family|bold",
    /// then per character its code, its step and its contours in thousandths of an em, each point as the way from the one before.
    /// </summary>
    static int Record(string[] families)
    {
        var chars = new StringBuilder(" ");
        for (char c = '!'; c <= '~'; c++) chars.Append(c);
        for (char c = '\u0660'; c <= '\u0669'; c++) chars.Append(c);
        for (char c = '\uFE70'; c <= '\uFEFC'; c++) chars.Append(c);
        chars.Append("\u064B\u064C\u064D\u0651");
        var source = new GdiFontOutlines();
        var sb = new StringBuilder();
        foreach (var f in families[0] == "all" ? source.Families : families)
            foreach (bool bold in new[] { false, true })
            {
                var g = source.Glyphs(f, bold, chars.ToString());
                if (g.Count == 0) continue;
                sb.Append($"F {f}|{(bold ? 1 : 0)}\n");
                foreach (var x in g.OrderBy(x => x.Key)) sb.Append($"{(int)x.Key:x} {Math.Round(x.Value.Advance * 1000)} {string.Join(";", x.Value.Contours.Select(Short).Where(c => c != ""))}\n");
            }
        Dump("fonts.txt", Encoding.UTF8.GetBytes(sb.ToString()));
        return 0;
    }

    static string Short(IReadOnlyList<OutlinePoint> contour)
    {
        var p = new List<(int X, int Y)>();
        foreach (var q in contour.Select(c => ((int)Math.Round(c.X * 1000), (int)Math.Round(c.Y * 1000)))) if (p.Count == 0 || p[p.Count - 1] != q) p.Add(q);
        if (p.Count > 1 && p[p.Count - 1] == p[0]) p.RemoveAt(p.Count - 1);
        if (p.Count < 3) return "";
        // A point that lies on the line between its neighbours says nothing (Douglas-Peucker, from the two ends of the shape).
        int n = p.Count, from = p.IndexOf(p.Min()), to = p.IndexOf(p.Max());
        if (from > to) (from, to) = (to, from);
        var keep = new SortedSet<int> { from, to };
        void Cut(int a, int b)
        {
            var (s, e) = (p[a % n], p[b % n]);
            double dx = e.X - s.X, dy = e.Y - s.Y, len = dx * dx + dy * dy, most = 0; int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                var q = p[i % n];
                double t = len == 0 ? 0 : Math.Max(0, Math.Min(1, ((q.X - s.X) * dx + (q.Y - s.Y) * dy) / len)), x = q.X - s.X - t * dx, y = q.Y - s.Y - t * dy;
                if (x * x + y * y > most) { most = x * x + y * y; at = i; }
            }
            if (most <= 0.5) return;
            Cut(a, at); keep.Add(at % n); Cut(at, b);
        }
        Cut(from, to); Cut(to, from + n);
        var left = keep.Select(i => p[i]).ToList();
        if (left.Count < 3) return "";
        return string.Join(" ", left.Select((q, i) => i == 0 ? $"{q.X} {q.Y}" : $"{q.X - left[i - 1].X} {q.Y - left[i - 1].Y}"));
    }

    // ---------------------------------------------------------------- the print queue

    static List<(uint Id, string Doc)> Jobs(string printer)
    {
        var all = new List<(uint, string)>();
        if (!OpenPrinterW(printer, out var h, IntPtr.Zero)) throw new Win32Exception();
        EnumJobsW(h, 0, 5000, 1, IntPtr.Zero, 0, out uint need, out _);
        if (need > 0)
        {
            var mem = Marshal.AllocHGlobal((int)need + 65536);
            if (EnumJobsW(h, 0, 5000, 1, mem, need + 65536, out _, out uint n))
                for (int i = 0; i < n; i++)
                {
                    var j = (JobInfo1)Marshal.PtrToStructure(mem + i * Marshal.SizeOf(typeof(JobInfo1)), typeof(JobInfo1));
                    all.Add((j.JobId, j.Document ?? ""));
                }
            Marshal.FreeHGlobal(mem);
        }
        ClosePrinter(h);
        return all;
    }

    static byte[]? ReadJob(string printer, uint id)
    {
        if (!OpenPrinterW($"{printer},Job {id}", out var h, IntPtr.Zero)) return null;
        var ms = new MemoryStream(); var buf = new byte[65536];
        while (ReadPrinter(h, buf, buf.Length, out int r) && r > 0) ms.Write(buf, 0, r);
        ClosePrinter(h);
        return ms.Length > 0 ? ms.ToArray() : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct JobInfo1
    {
        public uint JobId; public string Printer, Machine, User, Document, Datatype, Status;
        public uint StatusBits, Priority, Position, TotalPages, PagesPrinted;
        public ushort Y, M, Dw, D, H, Mi, S, Ms;
    }
    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool OpenPrinterW(string n, out IntPtr h, IntPtr d);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ReadPrinter(IntPtr h, byte[] b, int n, out int read);
    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool EnumJobsW(IntPtr h, uint first, uint n, uint level, IntPtr p, uint cb, out uint needed, out uint returned);
}
