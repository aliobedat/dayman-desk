using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Lab only: a quick look inside an EMF spool file ([MS-EMFSPOOL]) and the text records of its metafiles ([MS-EMF]).
static class Spool
{
    static uint U(byte[] d, long o) => BitConverter.ToUInt32(d, (int)o);
    static int I(byte[] d, long o) => BitConverter.ToInt32(d, (int)o);

    public static void Describe(byte[] d)
    {
        if (d.Length > 4 && d[0] == 'P' && d[1] == 'K') { Xps(d); return; }
        if (d.Length < 16 || U(d, 0) != 0x00010000) { Console.WriteLine("  not an EMF spool: " + Encoding.GetEncoding(864).GetString(d, 0, Math.Min(d.Length, 400)).Replace("\n", " | ")); return; }
        long p = U(d, 4);
        Console.WriteLine($"  EMFSPOOL header {p} bytes");
        while (p + 8 <= d.Length)
        {
            uint type = U(d, p), size = U(d, p + 4);
            Console.WriteLine($"  rec 0x{type:x} size {size} at {p}");
            // EMRI_METAFILE 1, EMRI_BW_METAFILE 0x0E.., EMRI_METAFILE_DATA 0x0C, EMRI_METAFILE_EXT 0x0D (an offset back)
            for (long q = p + 8; q + 44 < p + 8 + Math.Min(size, 64); q += 4)
                if (U(d, q) == 1 && q + 44 < d.Length && U(d, q + 40) == 0x464D4520) { Emf(d, q); break; }
            p += 8 + size;
        }
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontIndirectW(byte[] lf);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern uint GetGlyphIndicesW(IntPtr dc, string s, int n, ushort[] g, uint f);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int GetTextFaceW(IntPtr dc, int n, StringBuilder s);

    static Dictionary<ushort, char> Map(byte[] logfont, out string face)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        SelectObject(dc, CreateFontIndirectW(logfont));
        var sb = new StringBuilder(64); GetTextFaceW(dc, 64, sb); face = sb.ToString();
        var m = new Dictionary<ushort, char>();
        var all = new StringBuilder();
        for (int c = 0x20; c < 0x7f; c++) all.Append((char)c);
        for (int c = 0xFE70; c <= 0xFEFC; c++) all.Append((char)c);
        for (int c = 0x600; c <= 0x6FF; c++) all.Append((char)c);
        var s = all.ToString(); var g = new ushort[s.Length];
        GetGlyphIndicesW(dc, s, s.Length, g, 1);
        for (int i = 0; i < g.Length; i++) if (g[i] != 0xFFFF && !m.ContainsKey(g[i])) m[g[i]] = s[i];
        return m;
    }

    // A font's glyph -> character table, for tests on a machine without that font.
    public static string Table(string face)
    {
        var lf = new byte[92]; BitConverter.GetBytes(-40).CopyTo(lf, 0); BitConverter.GetBytes(400).CopyTo(lf, 16); lf[23] = 1;
        Encoding.Unicode.GetBytes(face).CopyTo(lf, 28);
        var m = Map(lf, out var got);
        return got + " " + string.Join(" ", m.OrderBy(k => k.Key).Select(k => $"{k.Key:x}:{(int)k.Value:x}"));
    }

    static void Emf(byte[] d, long o)
    {
        long end = o + U(d, o + 48);
        Console.WriteLine($"   EMF {U(d, o + 48)} bytes, {U(d, o + 52)} records");
        var counts = new SortedDictionary<uint, int>();
        var fonts = new Dictionary<uint, byte[]>(); byte[] cur = null; Dictionary<ushort, char> map = null; string face = "";
        long p = o;
        while (p + 8 <= Math.Min(end, d.Length))
        {
            uint t = U(d, p), n = U(d, p + 4);
            if (n < 8) break;
            counts[t] = counts.TryGetValue(t, out var c0) ? c0 + 1 : 1;
            if (t == 82) { var lf = new byte[92]; Array.Copy(d, p + 12, lf, 0, 92); fonts[U(d, p + 8)] = lf; }
            if (t == 37 && fonts.TryGetValue(U(d, p + 8), out var f)) { cur = f; map = Map(f, out face); }
            if (t == 84 || t == 83)
            {
                int x = I(d, p + 36), y = I(d, p + 40); uint cnt = U(d, p + 44), off = U(d, p + 48), opt = U(d, p + 52);
                var sb = new StringBuilder();
                for (int i = 0; i < cnt; i++)
                {
                    ushort u = BitConverter.ToUInt16(d, (int)(p + off + i * 2));
                    if ((opt & 0x10) != 0) sb.Append(map != null && map.TryGetValue(u, out var ch) ? ch : '?'); else sb.Append((char)u);
                }
                string s; try { s = sb.ToString().Normalize(NormalizationForm.FormKC); } catch { s = sb.ToString(); }
                Console.WriteLine($"   text ({x},{y}) opt 0x{opt:x} font «{face}» h {(cur == null ? 0 : BitConverter.ToInt32(cur, 0))}: {s}");
            }
            if (t == 108)
            {
                int x = I(d, p + 8), y = I(d, p + 12); uint cnt = U(d, p + 16), fl = U(d, p + 20);
                long off = 36 + ((fl & 0x100) != 0 ? 0 : 16);
                var sb = new StringBuilder();
                for (int i = 0; i < cnt; i++)
                {
                    ushort u = (fl & 0x200) != 0 ? d[p + off + i] : BitConverter.ToUInt16(d, (int)(p + off + i * 2));
                    if ((fl & 0x10) != 0) sb.Append(map != null && map.TryGetValue(u, out var ch) ? ch : '?'); else sb.Append((char)u);
                }
                Console.WriteLine($"   small ({x},{y}) fl 0x{fl:x} «{face}»: {sb}");
            }
            p += n;
        }
        Console.WriteLine("   records: " + string.Join(" ", counts.Select(k => $"{k.Key}x{k.Value}")));
    }

    static void Xps(byte[] d)
    {
        using var z = new System.IO.Compression.ZipArchive(new MemoryStream(d));
        foreach (var e in z.Entries)
        {
            Console.WriteLine($"   xps {e.FullName} {e.Length}");
            if (!e.FullName.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase)) continue;
            using var r = new StreamReader(e.Open()); var x = r.ReadToEnd();
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(x, "UnicodeString=\"([^\"]*)\"")) Console.WriteLine("    glyphs: " + m.Groups[1].Value);
            if (!x.Contains("UnicodeString")) Console.WriteLine("    no unicode: " + x.Substring(0, Math.Min(600, x.Length)));
        }
    }
}
