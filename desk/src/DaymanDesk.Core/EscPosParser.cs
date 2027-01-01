namespace DaymanDesk.Core;

public enum RasterFormat { GsV0, EscStar, Graphics }

/// <summary>
/// One complete image command of the job (WO-89), for RasterDecoder. Offset/Length: the image bits in the job.
/// GsV0: WidthBytes x Height rows. EscStar: Width columns of BandBytes bytes (8 or 24 dots). Graphics (GS ( L /
/// GS 8 L function 112): Width x Height dots, rows of (Width + 7) / 8 bytes. Mode: GS v 0 m, ESC * m, or the
/// GS ( L tone byte a.
/// </summary>
public sealed record RasterPiece(RasterFormat Format, int Offset, int Length, int Width, int Height, int Mode, int ScaleX, int ScaleY)
{
    /// <summary>The rows, when the job holds them packed (then Offset is where they start in here); null: they are the job's own bytes.</summary>
    public byte[]? Unpacked { get; init; }
    /// <summary>Where its command stands in the job.</summary>
    public int At { get; init; }
    /// <summary>Its place on the paper in dots; Align: 1 in the middle of it, 2 at its right end (then X does not count).</summary>
    public int X { get; init; }
    public int Y { get; init; }
    public int Align { get; init; }
    /// <summary>The paper feed right behind it, when that feed was added to the Y of what follows.</summary>
    public int Feed { get; set; }
}

/// <summary>
/// Letters the printer prints with its own font, where they stand on the paper, in dots. Many tills and drivers send the Arabic as
/// pictures and the numbers beside it like this. At: where they stand in the job. Align: as of a RasterPiece.
/// </summary>
public sealed record PrintedText(string Text, int At, int X, int Y, int Width, int Height, int Align);

/// <summary>Where the head stands on the paper, as the job moves it. In dots.</summary>
internal sealed class PaperHead
{
    /// <summary>A longer feed tells nothing more, and a page of blank paper must not make the picture too large to read.</summary>
    const int Longest = 120;
    public int Left, X, Y, Align, Spacing = 30, Pending, Bottom;
    /// <summary>The job moved the head along the line since the last picture.</summary>
    public bool Moved;
    /// <summary>GS U B (Xprinter's driver): a feed right behind a picture holds the picture's own rows.</summary>
    public bool Bands;
    /// <summary>The height of the picture printed last, when nothing but it came since.</summary>
    public int Just;
    /// <summary>Nothing was printed since the paper's start or a cut: a feed is its margin.</summary>
    public bool Fresh = true;
    /// <summary>The printer's own letters: how many dots each takes (a small font, GS ! and ESC !, ESC SP).</summary>
    public int Wide = 1, Tall = 1, Gap;
    public bool Small;
    readonly System.Text.StringBuilder _said = new();
    int _at, _from;

    /// <summary>One more letter of the printer's own font at the head.</summary>
    public void Letter(byte b, int at)
    {
        if (_said.Length == 0) (_at, _from) = (at, X);
        _said.Append((char)b);
        X += ((Small ? 9 : 12) + Gap) * Wide;
        Fresh = false;
        Just = 0;
    }

    /// <summary>The letters since the last command are one piece (of each, where two spaces part them).</summary>
    public void Said(ParsedJob job)
    {
        if (_said.Length == 0) return;
        string s = _said.ToString();
        _said.Clear();
        if (s.Any(c => c >= 0x80)) job.PrintedOther = true;
        int cell = ((Small ? 9 : 12) + Gap) * Wide, tall = (Small ? 17 : 24) * Tall;
        foreach (System.Text.RegularExpressions.Match m in Apart.Matches(s))
            job.Printed.Add(new PrintedText(m.Value, _at + m.Index, Left + _from + m.Index * cell, Y, m.Length * cell, tall, Left == 0 && _from == 0 && m.Length == s.Trim().Length ? Align : 0));
        Bottom = Math.Max(Bottom, Y + tall);
    }
    static readonly System.Text.RegularExpressions.Regex Apart = new(@"\S+(?: \S+)*", System.Text.RegularExpressions.RegexOptions.Compiled);

    public RasterPiece Place(ParsedJob job, RasterPiece p, int at, bool inLine)
    {
        int w = (p.Format == RasterFormat.GsV0 ? p.Width * 8 : p.Width) * p.ScaleX, h = p.Height * p.ScaleY;
        if (!inLine) Print();
        // (A picture wider than what is left of the paper begins a line of its own, whatever the job forgot to say.)
        else if (Pending > 0 && Left + X + w > RasterDecoder.MaxWidth) Print();
        var placed = p with { At = at, X = Left + (inLine ? X : 0), Y = Y, Align = Left == 0 && (!inLine || X == 0) ? Align : 0 };
        job.RasterPieces.Add(placed);
        Bottom = Math.Max(Bottom, Y + h);
        Fresh = false;
        Moved = false;
        if (inLine) { X += w; Pending = Math.Max(Pending, h); Just = 0; }
        else { Y += h; X = 0; Just = h; }
        return placed;
    }

    /// <summary>What stands in the line buffer is printed, and the paper moves on by its height.</summary>
    public void Print() { Y += Pending; Pending = 0; X = 0; }

    /// <summary>Prints the line and feeds n dots from where it began.</summary>
    public void Feed(ParsedJob job, int n, bool line)
    {
        int own = Pending;
        if (own > 0) { Y += own; n = line && n - own <= 10 ? 0 : Math.Max(0, n - own); Pending = 0; }
        else if (Bands && Just > 0) n = Math.Max(0, n - Just);
        X = 0;
        n = Math.Min(n, Longest);
        if (!Fresh && n > 0)
        {
            Y += n;
            if (Just > 0) job.RasterPieces[job.RasterPieces.Count - 1].Feed = n;
        }
        Just = 0;
    }

    /// <summary>A cut, or the printer set back to its start: what was fed since the last picture is margin.</summary>
    public void Start() { Print(); Y = Bottom; Fresh = true; Just = 0; }

    public void Reset() { Start(); (Left, Align, Spacing, Bands, Wide, Tall, Gap, Small) = (0, 0, 30, false, 1, 1, 0, false); }
}

/// <summary>The raw result of walking an ESC/POS byte stream: text bytes per line, with every command removed.</summary>
public sealed class ParsedJob
{
    public List<byte[]> Lines { get; } = new();
    /// <summary>Printable bytes (>= 0x20) that were not part of a command.</summary>
    public int TextBytes { get; set; }
    /// <summary>Control bytes (< 0x20) that are neither a known command prefix nor a line control.</summary>
    public int UnknownControls { get; set; }
    /// <summary>Desk 3: what the job asks the printer itself to print as a QR code or a barcode.</summary>
    public List<string> Codes { get; } = new();
    public int RasterCommands { get; set; }
    public int RasterBytes { get; set; }
    /// <summary>The last ESC t n seen (character code table), if any.</summary>
    public int? CodeTable { get; set; }
    public bool HasCut { get; set; }

    internal void Code(ReadOnlySpan<byte> data, bool code128 = false)
    {
        if (Codes.Count >= 12) return;
        var b = data.ToArray();
        if (code128 && b.Length > 2 && b[0] == '{')
        {
            // «{B» and «{A» name the set of letters; in «{C» a byte is two digits.
            var s = new System.Text.StringBuilder();
            char set = 'B';
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i] == '{' && i + 1 < b.Length) { i++; if (b[i] is (byte)'A' or (byte)'B' or (byte)'C') set = (char)b[i]; else if (b[i] == '{') s.Append('{'); }
                else if (set == 'C') s.Append(b[i].ToString("00"));
                else s.Append((char)b[i]);
            }
            Codes.Add(s.ToString());
            return;
        }
        try { Codes.Add(new System.Text.UTF8Encoding(false, true).GetString(b)); }
        catch (ArgumentException) { }
    }
    /// <summary>WO-127: where the last GS V cut starts (-1: none).</summary>
    public int LastCutOffset { get; set; } = -1;
    /// <summary>WO-127: where the last printable text byte is (-1: none).</summary>
    public int LastTextOffset { get; set; } = -1;
    /// <summary>The stream starts like PCL, PostScript, PDF or a ZIP/XPS package, not ESC/POS.</summary>
    public bool ForeignFormat { get; set; }
    public int TotalBytes { get; set; }
    /// <summary>Image commands whose declared size runs past the end of the job (noise, not a real image).</summary>
    public int TruncatedRaster { get; set; }
    /// <summary>WO-134: inside Star Line-mode raster (ESC * r A … ESC * r B), where «b n1 n2 data» is one row.</summary>
    public bool StarRaster { get; set; }
    /// <summary>It holds commands only Star printers have (ESC GS, ESC RS, ESC * r).</summary>
    public bool Star { get; set; }
    internal PaperHead Head { get; } = new();
    /// <summary>Pictures the job stored in the printer under a key, to print them later.</summary>
    internal Dictionary<string, RasterPiece> Stored { get; } = new(StringComparer.Ordinal);
    /// <summary>The complete image commands, in print order.</summary>
    public List<RasterPiece> RasterPieces { get; } = new();
    /// <summary>What the printer's own font prints, in print order.</summary>
    public List<PrintedText> Printed { get; } = new();
    /// <summary>Some of it is not plain Latin: its letters are not known here.</summary>
    public bool PrintedOther { get; set; }

    /// <returns>True when the declared payload is complete in the job.</returns>
    internal bool Raster(long declared, long available)
    {
        if (declared <= 0) return false;
        if (declared > available) { TruncatedRaster++; return false; }
        RasterCommands++;
        RasterBytes += (int)declared;
        return true;
    }
}

/// <summary>
/// Walks an ESC/POS job. It knows the length of the common Epson-compatible commands so that their
/// parameters and image payloads never leak into the text. Unknown commands are assumed to take one
/// parameter byte.
/// </summary>
public static class EscPosParser
{
    const byte ESC = 0x1B, GS = 0x1D, FS = 0x1C, DLE = 0x10;

    public static ParsedJob Parse(ReadOnlySpan<byte> d)
    {
        var job = new ParsedJob { TotalBytes = d.Length };
        job.ForeignFormat = IsForeign(d);
        var line = new List<byte>(64);
        int i = Greeting(d);

        void EndLine()
        {
            job.Lines.Add(line.ToArray());
            line.Clear();
        }

        while (i < d.Length)
        {
            byte b = d[i];
            if (job.StarRaster && b is (byte)'b' or (byte)'k' && job.StarRaster && i + 2 < d.Length)
            {
                // WO-134: Star raster row: b n1 n2, then n1 + 256 n2 bytes of one dot row (MSB left), like a 1-row GS v 0.
                int k = d[i + 1] | (d[i + 2] << 8);
                // (k: the same row without the feed.)
                if (job.Raster(k, d.Length - (i + 3))) job.Head.Place(job, new RasterPiece(RasterFormat.GsV0, i + 3, k, k, 1, 0, 1, 1), i, inLine: false);
                else if (k == 0 && b == (byte)'b') job.Head.Feed(job, 1, line: false);
                if (b == (byte)'k' && k > 0) job.Head.Y--;
                i = Math.Min(d.Length, i + 3 + k);
                continue;
            }
            if (b >= 0x20)
            {
                line.Add(b);
                job.TextBytes++;
                job.LastTextOffset = i;
                job.Head.Letter(b, i);
                i++;
                continue;
            }
            job.Head.Said(job);
            switch (b)
            {
                case 0x0A: // LF
                case 0x0C: // FF
                    EndLine();
                    job.Head.Feed(job, job.Head.Spacing, line: true);
                    i++;
                    break;
                case 0x0D: // CR: a CR LF pair is one line end
                    if (i + 1 < d.Length && d[i + 1] == 0x0A) { i++; job.Head.Feed(job, job.Head.Spacing, line: true); }
                    EndLine();
                    i++;
                    break;
                case 0x09: // HT
                    line.Add(0x20);
                    job.Head.X = (job.Head.X / 96 + 1) * 96;
                    i++;
                    break;
                case ESC:
                    i = Esc(d, i, job, EndLine);
                    break;
                case GS:
                    i = Gs(d, i, job);
                    break;
                case FS:
                    i = Fs(d, i, job);
                    break;
                case DLE:
                    i = Dle(d, i);
                    break;
                case 0x08 when i + 3 < d.Length && d[i + 1] == (byte)'C' && d[i + 2] == (byte)'R':
                    i = Packed(d, i, job);
                    break;
                // BS V n (cut), BS M n (font), BS ^ P n (power): Bixolon's and some others'.
                case 0x08 when i + 1 < d.Length && d[i + 1] is (byte)'V' or (byte)'M' or (byte)'^':
                    if (d[i + 1] == (byte)'V') { job.HasCut = true; job.LastCutOffset = i; job.Head.Start(); }
                    i = Skip(d, i, d[i + 1] == (byte)'^' ? 4 : 3);
                    break;
                case 0x00:
                    i++; // NUL padding is common and harmless
                    break;
                default:
                    job.UnknownControls++;
                    i++;
                    break;
            }
        }
        job.Head.Said(job);
        if (line.Count > 0) EndLine();
        return job;
    }

    /// <summary>
    /// Bixolon's Windows driver greets the printer with «BIXOLONPRINTER», other bytes strewn among its letters from job to job
    /// (1B 1D x 1C 7A n ..., up to the ESC @ after it). They look like a cut and like a Star printer's commands, and are neither.
    /// </summary>
    static int Greeting(ReadOnlySpan<byte> d)
    {
        if (d.Length < 32 || d[0] != ESC || d[1] != GS || d[3] != FS || d[4] != (byte)'z') return 0;
        for (int i = 6; i < 48 && i + 1 < d.Length; i++) if (d[i] == ESC && d[i + 1] == (byte)'@') return i;
        return 0;
    }

    /// <summary>
    /// Bixolon's packed picture: 08 'C' 'R' 0, x and y (16 bits each), width in dots, height in rows, then the rows with every run
    /// of blank or black bytes as the byte and how often it stands. 08 'C' 'R' FF and four bytes end a band.
    /// </summary>
    static int Packed(ReadOnlySpan<byte> d, int i, ParsedJob job)
    {
        if (d[i + 3] != 0) return Skip(d, i, 8);
        if (i + 12 > d.Length) return d.Length;
        int x = d[i + 4] | d[i + 5] << 8, w = d[i + 8] | d[i + 9] << 8, h = d[i + 10] | d[i + 11] << 8, wide = (w + 7) / 8, p = i + 12;
        if (x != 0 || w is 0 or > RasterDecoder.MaxWidth || h is 0 or > RasterDecoder.MaxHeight) return Skip(d, i, 12);
        var rows = new byte[wide * h];
        int at = 0;
        while (at < rows.Length && p < d.Length)
        {
            byte b = d[p++];
            if (b is not (0x00 or 0xFF)) { rows[at++] = b; continue; }
            if (p >= d.Length) break;
            int n = Math.Min(d[p++], rows.Length - at);
            if (b != 0) rows.AsSpan(at, n).Fill(b);
            at += n;
        }
        if (at < rows.Length) { job.TruncatedRaster++; return p; }
        job.Raster(rows.Length, rows.Length);
        job.Head.Place(job, new RasterPiece(RasterFormat.GsV0, 0, rows.Length, wide, h, 0, 1, 1) { Unpacked = rows }, i, inLine: false);
        return p;
    }

    static bool IsForeign(ReadOnlySpan<byte> d)
    {
        static bool Starts(ReadOnlySpan<byte> s, string p)
        {
            if (s.Length < p.Length) return false;
            for (int k = 0; k < p.Length; k++) if (s[k] != (byte)p[k]) return false;
            return true;
        }
        return Starts(d, "%!PS") || Starts(d, "%PDF") || Starts(d, "PK\u0003\u0004")
            || Starts(d, "\u001B%-12345X") || Starts(d, "\u001BE\u001B");
    }

    static int Skip(ReadOnlySpan<byte> d, int i, int n) => Math.Min(d.Length, i + n);

    static int Esc(ReadOnlySpan<byte> d, int i, ParsedJob job, Action endLine)
    {
        if (i + 1 >= d.Length) return d.Length;
        byte c = d[i + 1];
        int p = i + 2; // first parameter
        int one = p < d.Length ? d[p] : 0, two = p + 1 < d.Length ? one | d[p + 1] << 8 : one;
        var head = job.Head;
        switch ((char)c)
        {
            case 'i': case 'm': // WO-127: Epson partial cut, a cut like GS V
                job.HasCut = true;
                job.LastCutOffset = i;
                head.Start();
                return p;
            case '@':
                head.Reset();
                return p;
            case '!' when !job.Star: (head.Small, head.Tall, head.Wide) = ((one & 1) != 0, (one & 16) != 0 ? 2 : 1, (one & 32) != 0 ? 2 : 1); return Skip(d, p, 1);
            case 'M' when !job.Star: head.Small = one is 1 or 49; return Skip(d, p, 1);
            case ' ' when !job.Star: head.Gap = one; return Skip(d, p, 1);
            case '2': head.Spacing = 30; return p;
            case '3': head.Spacing = one; return Skip(d, p, 1);
            case '0': head.Spacing = 24; return p; // (1/8 inch, 3 mm on a Star; it has no parameter)
            // Star's line mode: 8 and 24 dot columns (K, L, X) and rows (k) of a picture. On other printers ESC K and ESC L are something else.
            case 'K' or 'L' when job.Star && p + 1 < d.Length:
                return Columns(d, i, p + 2, two, 1, c == 'K' ? 3 : 1, 3, job);
            case 'X' when p + 1 < d.Length && two is > 0 and <= 1024 && (job.Star || Ends(d, p + 2 + two * 3)):
                return Columns(d, i, p + 2, two, 3, 1, 1, job);
            case 'k' when p + 1 < d.Length && d[p + 1] == 0 && one is > 0 and <= 128 && (job.Star || Ends(d, p + 2 + one * 24)):
                if (job.Raster(one * 24, d.Length - (p + 2))) head.Place(job, new RasterPiece(RasterFormat.GsV0, p + 2, one * 24, one, 24, 0, 1, 1), i, inLine: true);
                return Skip(d, p + 2, one * 24);
            case 'L': case 'S': case '<':
                return p;
            case 'd' when job.Star: // Star: a cut
                job.HasCut = true;
                job.LastCutOffset = i;
                endLine();
                head.Start();
                return Skip(d, p, 1);
            case 'd': // print and feed n lines
                endLine();
                head.Feed(job, one * head.Spacing, line: false);
                return Skip(d, p, 1);
            case 'J': // print and feed n dots
                endLine();
                head.Feed(job, job.Star ? one * 2 : one, line: false);
                return Skip(d, p, 1);
            case 'a' when job.Star:
                head.Feed(job, one * head.Spacing, line: false);
                return Skip(d, p, 1);
            case 'a':
                if (head.Pending == 0) head.Align = one is 1 or 49 ? 1 : one is 2 or 50 ? 2 : 0;
                return Skip(d, p, 1);
            case '(': // ESC ( fn pL pH data (beeper and others of late printers)
                return p + 2 < d.Length ? Skip(d, p + 3, d[p + 1] | d[p + 2] << 8) : d.Length;
            case 't':
                if (p < d.Length) job.CodeTable = d[p];
                return Skip(d, p, 1);
            case '$':
                if (two <= RasterDecoder.MaxWidth) (head.X, head.Moved) = (two, true);
                return Skip(d, p, 2);
            case '\\':
                head.X = Math.Max(0, Math.Min(RasterDecoder.MaxWidth, head.X + (short)two));
                head.Moved = true;
                return Skip(d, p, 2);
            case 'c': // ESC c 3 n / ESC c 4 n / ESC c 5 n
                return Skip(d, p, 2);
            case 'p': // pulse: m t1 t2
                return Skip(d, p, 3);
            case 'B': // beeper on many clones: n t
                return Skip(d, p, 2);
            case 'W':
                return Skip(d, p, 8);
            case 'D': // tab stops, NUL-terminated
                while (p < d.Length && d[p] != 0) p++;
                return Math.Min(d.Length, p + 1);
            case '*' when p < d.Length && d[p] == (byte)'r': // WO-134: Star Line-mode raster commands, ESC * r X
            {
                job.Star = true;
                if (p + 1 >= d.Length) return d.Length;
                char x = (char)d[p + 1];
                if (x == 'A') { job.StarRaster = true; return p + 2; }
                if (x == 'B') { job.StarRaster = false; return p + 2; }
                if (x == 'R' || x == 'C') return p + 2;
                int q = p + 2, down = 0; // P, e, Q, m l, m r, T, F, E, Y: parameters up to a NUL
                while (q < d.Length && d[q] != 0) { if (d[q] is >= (byte)'0' and <= (byte)'9' && down < 10000) down = down * 10 + d[q] - '0'; q++; }
                if (x == 'Y') head.Feed(job, down, line: false); // n rows down
                return Math.Min(d.Length, q + 1);
            }
            case '\x1e': // ESC RS: Star commands of one parameter (F: font, a: status, C: code table)
                job.Star = true;
                return Skip(d, p, 2);
            case '\x1d': // ESC GS: Star commands
            {
                job.Star = true;
                if (p < d.Length && d[p] == (byte)'S' && p + 6 < d.Length)
                {
                    // WO-134: StarPRNT raster ESC GS S m xL xH yL yH n data (x bytes by y rows, MSB left), like GS v 0.
                    int x = d[p + 2] | (d[p + 3] << 8), y = d[p + 4] | (d[p + 5] << 8);
                    long bytes = (long)x * y; // up to 65535 x 65535: an int would overflow and skip backwards
                    if (job.Raster(bytes, d.Length - (p + 7))) head.Place(job, new RasterPiece(RasterFormat.GsV0, p + 7, (int)bytes, x, y, 0, 1, 1), i, inLine: false);
                    return bytes > d.Length - (p + 7) ? d.Length : p + 7 + (int)bytes;
                }
                if (p < d.Length && d[p] is (byte)'t' or (byte)'a') return Skip(d, p, 2); // Star code page ESC GS t n, alignment ESC GS a n
                if (p + 2 < d.Length && d[p] == (byte)'A') { head.X = Math.Min(RasterDecoder.MaxWidth, d[p + 1] | d[p + 2] << 8); return Skip(d, p, 3); }
                return Skip(d, p, 1);
            }
            case '*': // bit image: m nL nH data
            {
                if (p + 2 >= d.Length) return d.Length;
                int m = d[p];
                int n = d[p + 1] | (d[p + 2] << 8);
                int k = m == 32 || m == 33 ? 3 : 1;
                int bytes = n * k;
                if (job.Raster(bytes, d.Length - (p + 3)))
                    head.Place(job, new RasterPiece(RasterFormat.EscStar, p + 3, bytes, n, 8 * k, m,
                        m == 0 || m == 32 ? 2 : 1, k == 1 ? 3 : 1), i, inLine: true); // single density is half width; 8-dot bands are 1/3 height
                return Skip(d, p + 3, bytes);
            }
            case '&': // user-defined characters: y c1 c2 [x d1..d(y*x)]...
            {
                if (p + 2 >= d.Length) return d.Length;
                int y = d[p], c1 = d[p + 1], c2 = d[p + 2];
                int q = p + 3;
                for (int k = c1; k <= c2 && q < d.Length; k++)
                {
                    int x = d[q];
                    q += 1 + y * x;
                }
                return Math.Min(d.Length, q);
            }
            case 'V':
                // Some printers use ESC V n for rotation, a few use it to cut; treat as 1 param.
                return Skip(d, p, 1);
            default:
                // '!', '-', 'E', 'G', 'M', 'a', 'R', '{', '3', ' ', 'r', 'U', 'T', ... : one parameter
                return Skip(d, p, 1);
        }
    }

    static int Gs(ReadOnlySpan<byte> d, int i, ParsedJob job)
    {
        if (i + 1 >= d.Length) return d.Length;
        byte c = d[i + 1];
        int p = i + 2;
        switch ((char)c)
        {
            case 'V': // cut: m [n]
            {
                job.HasCut = true;
                job.LastCutOffset = i;
                job.Head.Start();
                if (p >= d.Length) return d.Length;
                int m = d[p];
                return Skip(d, p, (m == 0 || m == 1 || m == 48 || m == 49) ? 1 : 2);
            }
            case 'v': // GS v 0 m xL xH yL yH data
            {
                if (p + 5 >= d.Length) return d.Length;
                int x = d[p + 2] | (d[p + 3] << 8);
                int y = d[p + 4] | (d[p + 5] << 8);
                long bytes = (long)x * y; // up to 65535 x 65535: an int would overflow and skip backwards
                int m = d[p + 1];
                if (job.Raster(bytes, d.Length - (p + 6)))
                    job.Head.Place(job, new RasterPiece(RasterFormat.GsV0, p + 6, (int)bytes, x, y, m, (m & 1) != 0 ? 2 : 1, (m & 2) != 0 ? 2 : 1), i, inLine: false);
                return bytes > d.Length - (p + 6) ? d.Length : p + 6 + (int)bytes;
            }
            case '(': // GS ( fn pL pH data
            {
                if (p + 2 >= d.Length) return d.Length;
                byte fn = d[p];
                int len = d[p + 1] | (d[p + 2] << 8);
                if (fn == (byte)'L' && job.Raster(len, d.Length - (p + 3))) Graphics(d, i, p + 3, len, job);
                // GS ( k pL pH 49 80 48 data: the content of a QR code (48 to 50: PDF417, QR, others).
                if (fn == (byte)'k' && len > 3 && len <= 4000 && p + 3 + len <= d.Length && d[p + 4] == 80 && d[p + 5] == 48) job.Code(d.Slice(p + 6, len - 3));
                return Skip(d, p + 3, len);
            }
            case '8': // GS 8 L p1 p2 p3 p4 data
            {
                if (p + 4 >= d.Length) return d.Length;
                long len = (long)d[p + 1] + ((long)d[p + 2] << 8) + ((long)d[p + 3] << 16) + ((long)d[p + 4] << 24);
                if (job.Raster(len, d.Length - (p + 5))) Graphics(d, i, p + 5, (int)len, job);
                return (int)Math.Min(d.Length, p + 5 + len);
            }
            case '*': // define downloaded bit image: x y data(x*y*8)
            {
                if (p + 1 >= d.Length) return d.Length;
                int bytes = d[p] * d[p + 1] * 8;
                if (job.Raster(bytes, d.Length - (p + 2))) job.Stored["*"] = new RasterPiece(RasterFormat.EscStar, p + 2, bytes, d[p] * 8, d[p + 1] * 8, 0, 1, 1);
                return Skip(d, p + 2, bytes);
            }
            case '/': // print it
            {
                int m = p < d.Length ? d[p] & 3 : 0;
                if (job.Stored.TryGetValue("*", out var kept)) job.Head.Place(job, kept with { ScaleX = (m & 1) + 1, ScaleY = (m >> 1) + 1 }, i, inLine: false);
                return Skip(d, p, 1);
            }
            case 'Q' when p + 5 < d.Length && d[p] == (byte)'0': // GS Q 0 m xL xH yL yH data: columns of y bytes
            {
                int x = d[p + 2] | d[p + 3] << 8, y = d[p + 4] | d[p + 5] << 8, m = d[p + 1];
                long bytes = (long)x * y;
                if (job.Raster(bytes, d.Length - (p + 6))) job.Head.Place(job, new RasterPiece(RasterFormat.EscStar, p + 6, (int)bytes, x, y * 8, m, (m & 1) + 1, (m >> 1 & 1) + 1), i, inLine: false);
                return (int)Math.Min(d.Length, p + 6 + bytes);
            }
            case 'U' when p < d.Length && d[p] == (byte)'B': // Xprinter's driver: GS U B 1 24, then bands of 24 rows, each with ESC J 24 behind it
                job.Head.Bands = p + 1 < d.Length && d[p + 1] != 0;
                return Skip(d, p, 3);
            case 'k': // barcode
            {
                if (p >= d.Length) return d.Length;
                int m = d[p];
                if (m <= 6)
                {
                    int q = p + 1;
                    while (q < d.Length && d[q] != 0) q++;
                    if (q < d.Length && q - p is > 1 and < 100) job.Code(d.Slice(p + 1, q - p - 1));
                    return Math.Min(d.Length, q + 1);
                }
                if (p + 1 >= d.Length) return d.Length;
                if (d[p + 1] is > 0 and < 100 && p + 2 + d[p + 1] <= d.Length) job.Code(d.Slice(p + 2, d[p + 1]), code128: m == 73);
                return Skip(d, p + 2, d[p + 1]);
            }
            case 'L' when p + 1 < d.Length:
                job.Head.Left = Math.Min(RasterDecoder.MaxWidth, d[p] | d[p + 1] << 8);
                return Skip(d, p, 2);
            case 'L': case 'W': case 'P': case '$': case '\\':
                return Skip(d, p, 2);
            case '!' when p < d.Length:
                (job.Head.Wide, job.Head.Tall) = ((d[p] >> 4 & 7) + 1, (d[p] & 7) + 1);
                return Skip(d, p, 1);
            default:
                // '!', 'B', 'H', 'f', 'h', 'w', 'a', 'b', 'r', 'I', 'T', '/', ... : one parameter
                return Skip(d, p, 1);
        }
    }

    /// <summary>A picture of columns (k bytes each), one of the line's pieces.</summary>
    static int Columns(ReadOnlySpan<byte> d, int i, int p, int n, int k, int scaleX, int scaleY, ParsedJob job)
    {
        if (job.Raster((long)n * k, d.Length - p)) job.Head.Place(job, new RasterPiece(RasterFormat.EscStar, p, n * k, n, 8 * k, 0, scaleX, scaleY), i, inLine: true);
        return Skip(d, p, n * k);
    }

    /// <summary>A command or the job's end stands where the data would be over: then it was data.</summary>
    static bool Ends(ReadOnlySpan<byte> d, int at) => at == d.Length || at < d.Length && d[at] is 0x0A or 0x0D or ESC or GS;

    /// <summary>
    /// GS ( L / GS 8 L body: m fn ... Function 112 stores rows, 113 columns (a bx by c xL xH yL yH data) in the line, 50 prints them; 67 and
    /// 83 keep a picture under a key (a kc1 kc2 b xL xH yL yH c data), 69 and 85 print it. Only monochrome (a = 48).
    /// </summary>
    static void Graphics(ReadOnlySpan<byte> d, int i, int start, int len, ParsedJob job)
    {
        if (len < 2) return;
        int fn = d[start + 1];
        if (fn is 2 or 50) { job.Head.Print(); return; }
        if (fn is 69 or 85)
        {
            if (len >= 6 && job.Stored.TryGetValue(Key(d, start + 2, fn == 85), out var kept)) job.Head.Place(job, kept with { ScaleX = d[start + 4] == 2 ? 2 : 1, ScaleY = d[start + 5] == 2 ? 2 : 1 }, i, inLine: false);
            return;
        }
        if (len < 11 || fn is not (112 or 113 or 67 or 83) || d[start + 2] != 48) return;
        int x = d[start + 6] | d[start + 7] << 8, y = d[start + 8] | d[start + 9] << 8, tall = (y + 7) / 8;
        bool columns = fn == 113, keep = fn is 67 or 83;
        long bytes = columns ? (long)x * tall : (long)((x + 7) / 8) * y;
        int from = start + (keep ? 11 : 10);
        if (x <= 0 || y <= 0 || bytes > len - (from - start)) return;
        var piece = new RasterPiece(columns ? RasterFormat.EscStar : RasterFormat.Graphics, from, (int)bytes, x, columns ? tall * 8 : y, 48, 1, 1);
        if (keep) { job.Stored[Key(d, start + 3, fn == 83)] = piece; return; }
        // (Several without a print between them stand one under the other, unless the job moved the head.)
        if (job.Head.Pending > 0 && !job.Head.Moved) job.Head.Print();
        job.Head.Place(job, piece with { ScaleX = d[start + 3] == 2 ? 2 : 1, ScaleY = d[start + 4] == 2 ? 2 : 1 }, i, inLine: true);
    }

    static string Key(ReadOnlySpan<byte> d, int at, bool download) => (download ? "d" : "n") + (char)d[at] + (char)d[at + 1];

    static int Fs(ReadOnlySpan<byte> d, int i, ParsedJob job)
    {
        if (i + 1 >= d.Length) return d.Length;
        char c = (char)d[i + 1];
        int p = i + 2;
        switch (c)
        {
            case '&' or '.': return p;
            case '(' when p + 2 < d.Length: return Skip(d, p + 3, d[p + 1] | d[p + 2] << 8);
            case 'q' when p < d.Length: // pictures kept in the printer: n, then each xL xH yL yH and x columns of 8 by y bytes
            {
                int n = d[p++];
                for (int k = 1; k <= n && p + 3 < d.Length; k++)
                {
                    int x = d[p] | d[p + 1] << 8, y = d[p + 2] | d[p + 3] << 8;
                    long bytes = (long)x * y * 8;
                    if (!job.Raster(bytes, d.Length - (p + 4))) return d.Length;
                    job.Stored["q" + k] = new RasterPiece(RasterFormat.EscStar, p + 4, (int)bytes, x * 8, y * 8, 0, 1, 1);
                    p += 4 + (int)bytes;
                }
                return Math.Min(d.Length, p);
            }
            case 'p' when p + 1 < d.Length:
                if (job.Stored.TryGetValue("q" + d[p], out var kept)) job.Head.Place(job, kept with { ScaleX = (d[p + 1] & 1) + 1, ScaleY = (d[p + 1] >> 1 & 1) + 1 }, i, inLine: false);
                return Skip(d, p, 2);
            case 'S': return Skip(d, p, 2);
            default: return Skip(d, p, 1);
        }
    }

    static int Dle(ReadOnlySpan<byte> d, int i)
    {
        if (i + 1 >= d.Length) return d.Length;
        byte c = d[i + 1];
        int p = i + 2;
        if (c == 0x14) return Skip(d, p, 3); // DLE DC4 fn m t
        if (c == 0x04 || c == 0x05) return Skip(d, p, 1);
        return p;
    }
}
