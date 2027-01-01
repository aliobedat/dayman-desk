using System.Text;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>A 1-bit image, one byte per pixel (1 = black), row-major.</summary>
public sealed class MonoBitmap
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public MonoBitmap(int width, int height, byte[]? pixels = null)
    {
        Width = width;
        Height = height;
        Pixels = pixels ?? new byte[width * height];
    }

    public bool this[int x, int y] => Pixels[y * Width + x] != 0;

    /// <summary>The other way up.</summary>
    public MonoBitmap Turned()
    {
        var p = (byte[])Pixels.Clone();
        Array.Reverse(p);
        return new MonoBitmap(Width, Height, p);
    }

    public bool BlankRow(int y)
    {
        int o = y * Width;
        for (int x = 0; x < Width; x++) if (Pixels[o + x] != 0) return false;
        return true;
    }

    /// <summary>Each dot becomes k x k (the second, independent OCR read of an image receipt; WO-128: 3x for small print).</summary>
    public MonoBitmap Scale(int k)
    {
        var o = new MonoBitmap(Width * k, Height * k);
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            if (Pixels[y * Width + x] == 0) continue;
            for (int sy = 0; sy < k; sy++)
                for (int sx = 0; sx < k; sx++) o.Pixels[(k * y + sy) * o.Width + k * x + sx] = 1;
        }
        return o;
    }

    /// <summary>
    /// WO-128: the solid dark bars of the page (white text on black: a shop name, an order number). A bar is a run of
    /// rows more than 60% black, runs joined across rows at least 30% black (the rows through its white text). It holds
    /// text when it is at least 8 rows tall and at least 2% of its rectangle is white.
    /// </summary>
    public IReadOnlyList<(int Left, int Top, int Right, int Bottom, bool HasText)> DarkBands()
    {
        var count = new int[Height];
        for (int y = 0; y < Height; y++)
        {
            int o = y * Width, n = 0;
            for (int x = 0; x < Width; x++) if (Pixels[o + x] != 0) n++;
            count[y] = n;
        }
        bool Dark(int y) => count[y] * 10 > Width * 6;
        var bands = new List<(int, int, int, int, bool)>();
        for (int y = 0; y < Height;)
        {
            if (!Dark(y)) { y++; continue; }
            int top = y, bottom = y;
            for (int z = y + 1; z < Height && count[z] * 10 >= Width * 3; z++) if (Dark(z)) bottom = z;
            y = bottom + 1;
            int left = Width, right = -1;
            for (int r = top; r <= bottom; r++)
            {
                if (!Dark(r)) continue;
                int o = r * Width, a = 0, b = Width - 1;
                while (Pixels[o + a] == 0) a++;
                while (Pixels[o + b] == 0) b--;
                left = Math.Min(left, a); right = Math.Max(right, b);
            }
            int white = 0;
            for (int r = top; r <= bottom; r++)
                for (int x = left; x <= right; x++) if (Pixels[r * Width + x] == 0) white++;
            bool text = bottom - top + 1 >= 8 && white * 50 >= (bottom - top + 1) * (right - left + 1);
            bands.Add((left, top, right, bottom, text));
        }
        return bands;
    }

    /// <summary>WO-128: a copy with each dark bar that holds text inverted in place (black text on white).</summary>
    public MonoBitmap WithTextBarsInverted()
    {
        var o = new MonoBitmap(Width, Height, (byte[])Pixels.Clone());
        foreach (var (l, t, r, b, text) in DarkBands())
            if (text) for (int y = t; y <= b; y++) for (int x = l; x <= r; x++) o.Pixels[y * Width + x] ^= 1;
        return o;
    }

    /// <summary>WO-128: a rectangle of the page inverted (white text on black becomes black on white), on a white margin.</summary>
    public MonoBitmap InvertedCrop(int left, int top, int right, int bottom, int margin)
    {
        var o = Crop(left, top, right, bottom, margin);
        for (int y = margin; y < o.Height - margin; y++)
            for (int x = margin; x < o.Width - margin; x++) o.Pixels[y * o.Width + x] ^= 1;
        return o;
    }

    /// <summary>WO-128: the typical height of a text line: the median run of inked rows 3 to 80 rows tall (0: none).</summary>
    public int TextLineHeight()
    {
        var runs = new List<int>();
        for (int y = 0; y < Height;)
        {
            if (BlankRow(y)) { y++; continue; }
            int s = y;
            while (y < Height && !BlankRow(y)) y++;
            if (y - s >= 3 && y - s <= 80) runs.Add(y - s);
        }
        if (runs.Count == 0) return 0;
        runs.Sort();
        return runs[runs.Count / 2];
    }

    /// <summary>
    /// WO-128: without isolated specks (a lone dot, or two touching dots with no other black around them), when the
    /// page is dithered (light or grey print): at least 200 specks and at least 10% of its black (measured: clean
    /// Arabic print 9 to 16 px 1.7-2.7%, dithered shading or a dithered logo 56-86%). Else this same image, so a clean
    /// page keeps every dot (a small decimal point, an Arabic letter's dots).
    /// </summary>
    public MonoBitmap Despeckled()
    {
        int Around(int x, int y, out int nx, out int ny)
        {
            int n = 0; nx = ny = -1;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if ((dx | dy) == 0 || xx < 0 || yy < 0 || xx >= Width || yy >= Height || Pixels[yy * Width + xx] == 0) continue;
                    n++; nx = xx; ny = yy;
                }
            return n;
        }
        var specks = new List<int>();
        int black = 0;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                if (Pixels[y * Width + x] == 0) continue;
                black++;
                int n = Around(x, y, out int nx, out int ny);
                if (n == 0 || (n == 1 && Around(nx, ny, out _, out _) == 1)) specks.Add(y * Width + x);
            }
        if (specks.Count < 200 || specks.Count * 10 < black) return this;
        var o = new MonoBitmap(Width, Height, (byte[])Pixels.Clone());
        foreach (int i in specks) o.Pixels[i] = 0;
        return o;
    }

    /// <summary>WO-104: the rows of one OCR line (a little padding), with the columns of its letter words blanked.</summary>
    public MonoBitmap LineCrop(OcrLine line)
    {
        int pad = Math.Max(2, (line.Bottom - line.Top) / 6);
        int y0 = Math.Max(0, line.Top - pad), y1 = Math.Min(Height, line.Bottom + pad);
        var o = Rows(y0, Math.Max(1, y1 - y0));
        foreach (var (left, right) in line.WordsWithoutDigits)
            for (int y = 0; y < o.Height; y++)
                for (int x = Math.Max(0, left - pad); x <= Math.Min(Width - 1, right + pad); x++) o.Pixels[y * Width + x] = 0;
        return o;
    }

    /// <summary>
    /// WO-110: a copy without the ruling lines of a boxed table (black runs of at least a third of the width across,
    /// or a twelfth of the width down). Tesseract drops a table's cells as a picture; without the lines it reads them.
    /// </summary>
    public MonoBitmap WithoutRules()
    {
        var o = new MonoBitmap(Width, Height, (byte[])Pixels.Clone());
        var rule = new bool[Width * Height];
        int across = Math.Max(64, Width / 3), down = Math.Max(40, Width / 12), side = Math.Max(8, Width / 64);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width;)
            {
                if (Pixels[y * Width + x] == 0) { x++; continue; }
                int s = x;
                while (x < Width && Pixels[y * Width + x] != 0) x++;
                if (x - s >= across) for (int i = s; i < x; i++) { o.Pixels[y * Width + i] = 0; rule[y * Width + i] = true; }
            }
        // A removed rule touching (x±1, y±1): a box side starts or ends on it.
        bool NearRule(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int yy = y + dy, xx = x + dx;
                    if (yy >= 0 && yy < Height && xx >= 0 && xx < Width && rule[yy * Width + xx]) return true;
                }
            return false;
        }
        for (int x = 0; x < Width; x++)
            for (int y = 0; y < Height;)
            {
                if (Pixels[y * Width + x] == 0) { y++; continue; }
                int s = y;
                while (y < Height && Pixels[y * Width + x] != 0) y++;
                // WO-123: also a short box side (a boxed total, Al-Hunaini) that joins a removed rule at both ends.
                bool boxSide = y - s >= side && NearRule(x, s - 1) && NearRule(x, y);
                if (y - s >= down || boxSide) for (int i = s; i < y; i++) o.Pixels[i * Width + x] = 0;
            }
        // WO-124: a solid black bar is blanked whole (the page around it reads). WO-128: a bar holding white text (a
        // shop name, an order number) is inverted in place instead, so its text reads as black on white.
        foreach (var (l, t, r, b, text) in DarkBands())
            for (int y = t; y <= b; y++)
                for (int x = 0; x < Width; x++)
                    o.Pixels[y * Width + x] = text && x >= l && x <= r ? (byte)(Pixels[y * Width + x] ^ 1) : (byte)0;
        return o;
    }

    /// <summary>
    /// WO-125: the insides of the boxes on the page (a boxed total): two long rules (at least half the width) a box
    /// height apart, joined by sides at both ends. Interior rectangles, a few dots inside the lines.
    /// </summary>
    public IReadOnlyList<(int Left, int Top, int Right, int Bottom)> Boxes()
    {
        // Each row's longest black run of at least half the width.
        var bands = new List<(int Top, int Bottom, int Left, int Right)>();
        for (int y = 0; y < Height; y++)
        {
            int bestL = -1, bestR = -1;
            for (int x = 0; x < Width;)
            {
                if (Pixels[y * Width + x] == 0) { x++; continue; }
                int s = x;
                while (x < Width && Pixels[y * Width + x] != 0) x++;
                if (x - s > bestR - bestL) { bestL = s; bestR = x - 1; }
            }
            if (bestL < 0 || (bestR - bestL + 1) * 2 < Width) continue;
            if (bands.Count > 0 && bands[^1].Bottom == y - 1)
            {
                var b = bands[^1];
                bands[^1] = (b.Top, y, Math.Min(b.Left, bestL), Math.Max(b.Right, bestR));
            }
            else bands.Add((y, y, bestL, bestR));
        }
        var boxes = new List<(int, int, int, int)>();
        for (int i = 0; i + 1 < bands.Count; i++)
        {
            var a = bands[i]; var b = bands[i + 1];
            int gap = b.Top - a.Bottom - 1;
            if (gap < 16 || gap > 160) continue;
            int left = Math.Max(a.Left, b.Left), right = Math.Min(a.Right, b.Right);
            if (right - left < Width / 2) continue;
            bool Side(int x0, int x1)
            {
                for (int x = Math.Max(0, x0); x <= Math.Min(Width - 1, x1); x++)
                {
                    int black = 0;
                    for (int y = a.Bottom + 1; y < b.Top; y++) if (Pixels[y * Width + x] != 0) black++;
                    if (black * 10 >= gap * 8) return true;
                }
                return false;
            }
            if (!Side(left - 2, left + 6) || !Side(right - 6, right + 2)) continue;
            int inL = left + 8, inR = right - 8, inT = a.Bottom + 3, inB = b.Top - 3;
            if (inR - inL > 40 && inB - inT > 10) boxes.Add((inL, inT, inR, inB));
        }
        return boxes;
    }

    /// <summary>WO-125: a rectangle of the page on a white margin (OCR reads a lone line best with room around it).</summary>
    public MonoBitmap Crop(int left, int top, int right, int bottom, int margin)
    {
        int w = right - left + 1, h = bottom - top + 1;
        var o = new MonoBitmap(w + 2 * margin, h + 2 * margin);
        for (int y = 0; y < h; y++)
            Array.Copy(Pixels, (top + y) * Width + left, o.Pixels, (margin + y) * o.Width + margin, w);
        return o;
    }

    public MonoBitmap Rows(int y0, int height)
    {
        var px = new byte[Width * height];
        Array.Copy(Pixels, y0 * Width, px, 0, px.Length);
        return new MonoBitmap(Width, height, px);
    }

    /// <summary>
    /// Slices of at most maxHeight rows for the OCR engine (Windows OCR refuses taller images). Each cut is on a blank
    /// row in the last quarter of the slice, so no text line is cut in two; without one it cuts at maxHeight.
    /// </summary>
    public IReadOnlyList<MonoBitmap> SplitForOcr(int maxHeight)
    {
        var parts = new List<MonoBitmap>();
        int y = 0;
        while (Height - y > maxHeight)
        {
            int cut = y + maxHeight;
            for (int c = y + maxHeight - 1; c >= y + maxHeight * 3 / 4; c--)
                if (BlankRow(c)) { cut = c + 1; break; }
            parts.Add(Rows(y, cut - y));
            y = cut;
        }
        if (Height - y > 0) parts.Add(Rows(y, Height - y));
        return parts;
    }
}

/// <summary>
/// One OCR line: its text, its rows in the image, the columns of its words that hold no digit (WO-104), and (WO-139) the
/// columns it spans, from its words' boxes (Left = Right = 0: not known).
/// </summary>
public sealed class OcrLine
{
    public OcrLine(string text, int top = 0, int bottom = 0, IReadOnlyList<(int Left, int Right)>? wordsWithoutDigits = null, int left = 0, int right = 0)
    {
        Text = text; Top = top; Bottom = bottom; Left = left; Right = right;
        WordsWithoutDigits = wordsWithoutDigits ?? Array.Empty<(int, int)>();
    }
    public string Text { get; }
    public int Top { get; }
    public int Bottom { get; }
    /// <summary>WO-139: the first and last column of the line's words (both 0 when the reader does not give them).</summary>
    public int Left { get; }
    public int Right { get; }
    public IReadOnlyList<(int Left, int Right)> WordsWithoutDigits { get; }
    /// <summary>Desk 3: the line's words in reading order with their columns (none when the reader does not give them).</summary>
    public IReadOnlyList<OcrWord> Words { get; init; } = Array.Empty<OcrWord>();
}

public readonly struct OcrWord
{
    public OcrWord(string text, int left, int right) { Text = text; Left = left; Right = right; }
    public string Text { get; }
    public int Left { get; }
    public int Right { get; }
}

/// <summary>Reads the text of an image receipt (Tesseract in the App; a fake in tests).</summary>
public interface IOcr
{
    /// <summary>The text lines top to bottom, or null when no OCR engine is available on this PC.</summary>
    Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image);
    /// <summary>
    /// WO-139: reads the image as one uniform block of text, row by row across the whole width (Tesseract PSM 6), with
    /// the same line boxes. Null when unavailable.
    /// </summary>
    Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image);
    /// <summary>WO-104: reads one line crop as a single line, English only, with only these characters. Null when unavailable.</summary>
    Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars);
    /// <summary>The recognizer language of the last read (WO-91: learned fields belong to it), or null.</summary>
    string? LanguageTag { get; }
    /// <summary>WO-135: why no engine loaded (Arabic, with what to do), shown in «آخر مشكلة»; null when unknown.</summary>
    string? Failure { get; }
}

/// <summary>
/// Rebuilds the printed picture of an image receipt from its ESC/POS raster commands (GS v 0, ESC *, GS ( L and
/// GS 8 L function 112 and others), each where the head stood on the paper (PaperHead), in square dots.
/// </summary>
public static class RasterDecoder
{
    public const int MaxWidth = 1024, MaxHeight = 20000;

    public static MonoBitmap? Decode(byte[] job) => Decode(job, EscPosParser.Parse(job));

    public static MonoBitmap? Decode(byte[] job, ParsedJob parsed) => Decode(job, parsed, out _);

    /// <param name="printed">What the printer's own font prints beside the pictures, in the picture's dots. Empty when some of its letters are not known.</param>
    public static MonoBitmap? Decode(byte[] job, ParsedJob parsed, out List<TextRun> printed)
    {
        var texts = new List<TextRun>();
        printed = texts;
        var pieces = parsed.RasterPieces;
        // A till whose driver sends its bands and feeds each one's own height behind it, as if the printer had not moved by itself:
        // then it does not (Xprinter's driver says so with GS U B; its copies may not).
        bool twice = pieces.Count(p => p.Feed > 0 && p.Feed == p.Height * p.ScaleY) is var own && own >= 3 && own >= 0.8 * (pieces.Count - 1);
        int page = WidthOf(parsed), height = 0, less = 0;
        var parts = new List<(MonoBitmap B, int X, int Y)>();
        int said = parsed.PrintedOther ? parsed.Printed.Count : 0;
        void Said(int until)
        {
            for (; said < parsed.Printed.Count && parsed.Printed[said].At < until; said++)
            {
                var t = parsed.Printed[said];
                int x = t.Align switch { 1 => Math.Max(0, (page - t.Width) / 2), 2 => Math.Max(0, page - t.Width), _ => t.X };
                texts.Add(new TextRun(t.Text, x, Math.Max(0, t.Y - less), t.Width, t.Height) { Sure = true });
            }
        }
        foreach (var piece in pieces)
        {
            Said(piece.At);
            var b = Piece(job, piece);
            if (b != null)
            {
                if (b.Width > MaxWidth) return null;
                int x = piece.Align switch { 1 => (page - b.Width) / 2, 2 => page - b.Width, _ => piece.X }, y = Math.Max(0, piece.Y - less);
                if (y + b.Height > MaxHeight) return null;
                parts.Add((b, x, y));
                height = Math.Max(height, y + b.Height);
                // (Piece cut a long blank end off it: what follows moves up.)
                less += piece.Height * piece.ScaleY - b.Height;
            }
            if (twice && piece.Feed == piece.Height * piece.ScaleY) less += piece.Feed;
        }
        Said(int.MaxValue);
        if (parts.Count == 0 || page <= 0 || height == 0) return null;
        int width = Math.Min(MaxWidth, page);
        var o = new MonoBitmap(width, height);
        foreach (var (b, x, y0) in parts)
            for (int y = 0; y < b.Height; y++)
                for (int i = 0; i < b.Width; i++) if (b.Pixels[y * b.Width + i] != 0 && x + i >= 0 && x + i < width) o.Pixels[(y0 + y) * width + x + i] = 1;
        return o;
    }

    /// <summary>The letters stand beside the pictures, in the same rows or each close to one (not a logo with a receipt of letters under it): only both together say anything.</summary>
    public static bool Beside(MonoBitmap picture, IReadOnlyList<TextRun> printed)
    {
        bool Ink(double top, double bottom)
        {
            int ink = 0;
            for (int y = Math.Max(0, (int)top); y < Math.Min(picture.Height, bottom); y++)
                for (int x = 0; x < picture.Width; x++) ink += picture.Pixels[y * picture.Width + x];
            return ink >= 40;
        }
        int same = printed.Count(t => Ink(t.Y, t.Y + t.Height)), close = printed.Count(t => Ink(t.Y - t.Height, t.Y + 2 * t.Height));
        return same >= 2 && same >= 0.3 * printed.Count || close >= 3 && close >= 0.7 * printed.Count;
    }

    /// <summary>WO-127: the width Decode gives the job's picture (0: no image).</summary>
    public static int WidthOf(ParsedJob parsed) =>
        parsed.RasterPieces.Select(p => (p.Align == 0 ? p.X : 0) + (p.Format == RasterFormat.GsV0 ? p.Width * 8 : p.Width) * p.ScaleX).DefaultIfEmpty(0).Max();

    static MonoBitmap? Piece(byte[] d, RasterPiece p)
    {
        int w, h;
        d = p.Unpacked ?? d;
        switch (p.Format)
        {
            case RasterFormat.GsV0: w = p.Width * 8; h = p.Height; break;
            case RasterFormat.EscStar: w = p.Width; h = p.Height; break;
            default: w = p.Width; h = p.Height; break;
        }
        if (w <= 0 || h <= 0 || (long)w * p.ScaleX > MaxWidth) return null;
        // WO-134: a long blank tail (a browser page of 297 mm or 3276 mm, a driver's paper length) keeps BlankTailKeep rows,
        // so the picture stays within MaxHeight and the OCR sees the receipt only. Counted before anything is allocated.
        int last = h - 1;
        while (last >= 0 && BlankSourceRow(d, p, w, last)) last--;
        if (h - 1 - last > BlankTail) h = Math.Max(1, last + 1 + BlankTailKeep);
        if ((long)h * p.ScaleY > MaxHeight) return null;
        var b = new MonoBitmap(w * p.ScaleX, h * p.ScaleY);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            if (!Bit(d, p, x, y)) continue;
            for (int sy = 0; sy < p.ScaleY; sy++)
            for (int sx = 0; sx < p.ScaleX; sx++)
                b.Pixels[(y * p.ScaleY + sy) * b.Width + x * p.ScaleX + sx] = 1;
        }
        return b;
    }

    /// <summary>WO-134: blank rows beyond this many at the end of an image command are cut to BlankTailKeep.</summary>
    public const int BlankTail = 200, BlankTailKeep = 32;

    static bool BlankSourceRow(byte[] d, RasterPiece p, int w, int y)
    {
        for (int x = 0; x < w; x++) if (Bit(d, p, x, y)) return false;
        return true;
    }

    static bool Bit(byte[] d, RasterPiece p, int x, int y)
    {
        int i, bit;
        switch (p.Format)
        {
            case RasterFormat.EscStar:
            {
                // Column-major: each column is BandBytes bytes top to bottom, bit 7 on top.
                int k = p.Height / 8;
                i = p.Offset + x * k + y / 8;
                bit = 7 - y % 8;
                break;
            }
            case RasterFormat.GsV0:
                i = p.Offset + y * p.Width + x / 8;
                bit = 7 - x % 8;
                break;
            default:
                i = p.Offset + y * ((p.Width + 7) / 8) + x / 8;
                bit = 7 - x % 8;
                break;
        }
        return i < d.Length && (d[i] >> bit & 1) != 0;
    }
}

/// <summary>
/// Cleans OCR lines before the extractor: Latin digits, «٫» as a decimal point, and no spaces around a decimal
/// separator between digits («6 . 670» -> «6.670»). Spaces between plain digit groups are kept («2 5.000» is a
/// quantity and a price); the extractor's OCR rule refuses such an amount rather than guess.
/// </summary>
public static class OcrText
{
    static readonly Regex AroundSeparator = new(@"(\d)\s*([.,])\s*(?=\d)", RegexOptions.Compiled);

    public static IReadOnlyList<string> Clean(IEnumerable<string> lines)
    {
        var o = new List<string>();
        foreach (var raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var s = CleanLine(raw);
            if (s.Length > 0) o.Add(s);
        }
        return o;
    }

    const string TotalChars = "0123456789.,-";
    const string InvoiceChars = "0123456789.,-/_#ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    /// <summary>
    /// WO-104: reads an image receipt: the page, then each line that holds the invoice number or the total (the
    /// owner's confirmed lines, else the labelled ones) again on its own crop, English only and as one line, with its
    /// letter words blanked. A large bold total («الإجمالي 1.50 د.ا») that the page read loses is read there
    /// (ReceiptExtractor.MergeLineRead: only a value the page lost is taken from it). Null when no OCR engine is available.
    /// </summary>
    public static async Task<IReadOnlyList<string>?> ReadReceiptAsync(IOcr ocr, MonoBitmap image, LearnedField? invoice, LearnedField? total) =>
        (await ReadPageAsync(ocr, image.Despeckled(), invoice, total).ConfigureAwait(false))?.Lines;

    /// <summary>One page read: its cleaned lines, the OCR lines they came from, and the image they were read on.</summary>
    sealed class PageRead
    {
        public PageRead(List<string> lines, List<OcrLine> kept, MonoBitmap image) { Lines = lines; Kept = kept; Image = image; }
        public List<string> Lines { get; }
        public List<OcrLine> Kept { get; }
        public MonoBitmap Image { get; }
        /// <summary>WO-128: read without the table's lines and boxes (WithoutRules).</summary>
        public bool Bare { get; set; }
    }

    /// <summary>WO-134: how many of the invoice number and the total a read finds (0 to 2).</summary>
    static int Found(IReadOnlyList<string> lines, LearnedField? invoice, LearnedField? total)
    {
        var e = ReceiptExtractor.Extract(lines, invoice, total, ocr: true);
        return (e.InvoiceNo != null ? 1 : 0) + (e.Total != null ? 1 : 0);
    }

    /// <summary>
    /// WO-134: the bands of inked rows (at least 24 rows tall) above the page read's first line, each read on its own and
    /// its lines put in front. Null when there is no such band.
    /// </summary>
    static async Task<PageRead?> FillGapsAsync(IOcr ocr, MonoBitmap image, PageRead read, LearnedField? invoice, LearnedField? total)
    {
        // Only above the first line read: the header block (shop, invoice number) is what Tesseract drops as a picture.
        int end = read.Kept.Count == 0 ? image.Height : Math.Max(0, read.Kept.Min(k => k.Top));
        var covered = new bool[image.Height];
        foreach (var k in read.Kept)
            for (int y = Math.Max(0, k.Top); y <= Math.Min(image.Height - 1, k.Bottom); y++) covered[y] = true;
        var bands = new List<(int Top, int Bottom)>();
        for (int y = 0; y < end;)
        {
            if (covered[y] || image.BlankRow(y)) { y++; continue; }
            int top = y, bottom = y, gap = 0;
            for (y++; y < end && !covered[y] && gap < 8; y++)
            {
                if (image.BlankRow(y)) gap++;
                else { gap = 0; bottom = y; }
            }
            if (bottom - top + 1 >= 24) bands.Add((top, bottom));
        }
        if (bands.Count == 0) return null;
        var pairs = read.Kept.Select((k, i) => (Line: k, Text: read.Lines[i])).ToList();
        foreach (var (t, b) in bands)
        {
            int y0 = Math.Max(0, t - 8), h = Math.Min(image.Height, b + 9) - y0;
            var part = await ReadOnceAsync(ocr, image.Rows(y0, h), invoice, total).ConfigureAwait(false);
            if (part == null) continue;
            for (int i = 0; i < part.Kept.Count; i++)
            {
                var k = part.Kept[i];
                pairs.Add((new OcrLine(k.Text, k.Top + y0, k.Bottom + y0, k.WordsWithoutDigits, k.Left, k.Right), part.Lines[i]));
            }
        }
        pairs = pairs.OrderBy(p => p.Line.Top).ToList();
        return new PageRead(pairs.Select(p => p.Text).ToList(), pairs.Select(p => p.Line).ToList(), read.Image);
    }

    static async Task<PageRead?> ReadPageAsync(IOcr ocr, MonoBitmap image, LearnedField? invoice, LearnedField? total)
    {
        var read = await ColumnsReadAsync(ocr, image, invoice, total).ConfigureAwait(false);
        // WO-139: a page read that found the invoice number or the total but not both confidently (Tesseract dropped a
        // label column: «المجموع:» gone, «4.950» alone) is read again as one block, row by row, and that read is kept
        // when it finds more. A page with neither (a kitchen ticket) is not read again.
        if (read == null || Confident(read.Lines, invoice, total) == 2 || Found(read.Lines, invoice, total) == 0) return read;
        var block = await ReadOnceAsync(ocr, image, invoice, total, block: true).ConfigureAwait(false);
        return block != null && Confident(block.Lines, invoice, total) > Confident(read.Lines, invoice, total) ? block : read;
    }

    /// <summary>WO-139: how many of the invoice number and the total a read finds at MinConfidence or above (0 to 2).</summary>
    static int Confident(IReadOnlyList<string> lines, LearnedField? invoice, LearnedField? total)
    {
        var e = ReceiptExtractor.Extract(lines, invoice, total, ocr: true);
        return (e.InvoiceNo != null && e.InvoiceConfidence >= DeskAgent.MinConfidence ? 1 : 0) + (e.Total != null && e.TotalConfidence >= DeskAgent.MinConfidence ? 1 : 0);
    }

    /// <summary>The page read as columns (Tesseract's single column mode), with WO-134/110/125's second looks.</summary>
    static async Task<PageRead?> ColumnsReadAsync(IOcr ocr, MonoBitmap image, LearnedField? invoice, LearnedField? total)
    {
        var read = await ReadOnceAsync(ocr, image, invoice, total).ConfigureAwait(false);
        // WO-134: text the page read left out (Tesseract took a block of lines for a picture) is read again on its own band.
        if (read != null && Found(read.Lines, invoice, total) == 1)
        {
            var filled = await FillGapsAsync(ocr, image, read, invoice, total).ConfigureAwait(false);
            if (filled != null && Found(filled.Lines, invoice, total) > Found(read.Lines, invoice, total)) read = filled;
        }
        // A table header («السلعة السعر الكمية المجموع») carries the label but no amount: only a labelled line WITH
        // an amount counts as a read total (WO-124).
        if (read == null || read.Lines.Any(l => ReceiptExtractor.HasTotalLabel(l) && ReceiptExtractor.AmountOf(l) != null)) return read;
        // WO-110/123: no total line read (no المجموع/total label anywhere): a boxed table or a boxed total hides it;
        // read again without the lines and boxes, and keep that read when it finds a labelled total line.
        var bare = await ReadOnceAsync(ocr, image.WithoutRules(), invoice, total).ConfigureAwait(false);
        if (bare == null) return read;
        bare.Bare = true;
        // WO-125: a boxed total (Al-Hunaini) is read on its own, inside its box, and replaces what the page made of it.
        bool boxed = false;
        var pairs = bare.Kept.Select((k, i) => (Line: k, Text: bare.Lines[i])).ToList();
        foreach (var (l, t, r, b) in image.Boxes())
        {
            var inside = await ocr.ReadAsync(image.Crop(l, t, r, b, 24)).ConfigureAwait(false);
            if (inside == null) continue;
            string text = CleanLine(string.Join(" ", inside.Where(x => !string.IsNullOrWhiteSpace(x.Text)).Select(x => x.Text)));
            if (text.Length == 0 || ReceiptExtractor.AmountOf(text) == null) continue;
            bool In((OcrLine Line, string Text) p) { int c = (p.Line.Top + p.Line.Bottom) / 2; return c >= t && c <= b; }
            int at = pairs.FindIndex(p => In(p));
            pairs.RemoveAll(p => In(p));
            if (at < 0) at = pairs.FindIndex(p => p.Line.Top > b);
            if (at < 0) at = pairs.Count;
            pairs.Insert(at, (new OcrLine(text, t, b), text));
            boxed = true;
        }
        if (boxed)
        {
            bare.Kept.Clear(); bare.Kept.AddRange(pairs.Select(p => p.Line));
            bare.Lines.Clear(); bare.Lines.AddRange(pairs.Select(p => p.Text));
            return bare;
        }
        if (bare.Lines.Any(l => ReceiptExtractor.HasTotalLabel(l) && ReceiptExtractor.AmountOf(l) != null)) return bare;
        return ReceiptExtractor.Extract(read.Lines, invoice, total, ocr: true).Total == null
            && ReceiptExtractor.Extract(bare.Lines, invoice, total, ocr: true).Total != null ? bare : read;
    }

    /// <summary>
    /// The reads of an image receipt. WO-139: one page read (as printed; small print at 2x), then the invoice number's row
    /// and the total's row read again on their own at a bigger scale (2x; small print 3x): first English digits only with
    /// the row's letter words blanked, and when that gives another value, the whole row (label and value) in Arabic and
    /// English. A field stands when 2 of the 3 reads give the page's value; on small print (WO-138) only when the
    /// digits-only read gives it (the Arabic reads of small print misread a digit alike). A page that found only one of
    /// the fields (a browser receipt's page, WO-134) has that one field re-read the same way. Second is the page's lines
    /// when every field the page found stands, empty when one does not (no QR), and the page's lines when the page found
    /// neither (nothing to register). Verified: the values that stood (null for a field the page did not find; null
    /// when nothing stood): DeskAgent registers only these values. First is null when no OCR engine is available.
    /// </summary>
    /// <param name="firstRows">WO-127: gets the middle row of each line of the first read (to map lines to a merged receipt's parts).</param>
    public static async Task<(IReadOnlyList<string>? First, IReadOnlyList<string>? Second, (string? Invoice, decimal? Total)? Verified)> ReadTwiceAsync(
        IOcr ocr, MonoBitmap image, LearnedField? invoice, LearnedField? total, Action<IReadOnlyList<int>>? firstRows = null, Action<string>? log = null)
    {
        // WO-128: dithered (light or grey) print loses its specks, once at 1x, so every read gets the same picture.
        image = image.Despeckled();
        // WO-128: small or thin print (text lines under SmallLine rows) is read at 2x, its rows again at 3x.
        int h = image.TextLineHeight();
        bool small = h > 0 && h < SmallLine;
        // WO-128: memory cap on old PCs: a 2x page of a 3x-sized picture over MaxScaledPixels is read as normal print.
        if (small && (long)image.Width * 3 * image.Height * 3 > MaxScaledPixels)
        {
            small = false;
            log?.Invoke($"ocr: small print but 3x is {image.Width * 3}x{image.Height * 3}: read at 1x and 2x");
        }
        var a = await ReadPageAsync(ocr, small ? image.Scale(2) : image, invoice, total).ConfigureAwait(false);
        if (a == null) return (null, null, null);
        firstRows?.Invoke(a.Kept.Select(k => (k.Top + k.Bottom) / 2 / (small ? 2 : 1)).ToList()); // WO-128: rows of the picture, not of the 2x page
        var ea = ReceiptExtractor.Extract(a.Lines, invoice, total, ocr: true);
        // WO-116b: without either value nothing registers, and no other read could make it.
        if (ea.InvoiceNo == null && ea.Total == null) return (a.Lines, a.Lines, null);
        string? want = ea.InvoiceNo == null ? null : ReceiptExtractor.CleanInvoice(ea.InvoiceNo);
        decimal? amount = ea.Total == null ? null : Math.Round(ea.Total.Value, 3);
        Func<string, bool> SameInvoice(string v) => r => ReceiptExtractor.InvoiceTokens(r).Any(t => ReceiptExtractor.CleanInvoice(t) == v);
        Func<string, bool> SameTotal(decimal v) => r => ReceiptExtractor.AmountOf(r) is decimal x && Math.Round(x, 3) == v;
        int vi = want == null ? -1 : ValueRow(a.Lines, ea.InvoiceLine, SameInvoice(want));
        int vt = amount == null ? -1 : ValueRow(a.Lines, ea.TotalLine, SameTotal(amount.Value));
        if ((want != null && vi < 0) || (amount != null && vt < 0)) return (a.Lines, Array.Empty<string>(), null);
        // The rows are cropped from the picture the page read used (its text bars inverted, its rules removed when it
        // needed that); small print from the 1x picture, its rows on the 2x page halved.
        var src = small ? (a.Bare ? image.WithoutRules() : image).WithTextBarsInverted() : a.Image;
        int div = small ? 2 : 1, k = small ? 3 : 2;
        var lines = a.Lines.ToList();
        // Invoice: the digits read gives the page's number, or (not small print, WO-138) the whole row does; or both
        // re-reads give one other number whose only difference is a digit where the page read a non-digit («1/04» read
        // «1704» twice). A digit read as another digit is never corrected: no read can tell which one is right.
        string? inv = null;
        if (want != null)
        {
            var ri = await RowReadAsync(ocr, src, div, k, a.Kept[vi], InvoiceChars, SameInvoice(want), whole: !small).ConfigureAwait(false);
            inv = (ri.Digits != null && SameInvoice(want)(ri.Digits)) || ri.Row.Any(SameInvoice(want)) ? want : null;
            if (inv == null && ri.Digits != null && OnlyInvoice(ri.Digits) is { } c && NonDigitMisread(want, c) && ri.Row.Any(SameInvoice(c)))
            {
                int at = lines[vi].LastIndexOf(want, StringComparison.Ordinal);
                if (at >= 0) { lines[vi] = lines[vi].Substring(0, at) + c + lines[vi].Substring(at + want.Length); inv = c; }
            }
        }
        decimal? tot = null;
        if (amount is decimal am && (want == null || inv != null))
        {
            // Total: the same (small print: the digits read only; the Arabic reads misread a boxed «5.30» as «5.40» alike);
            // a correction only when the receipt's item lines add up to the re-reads' amount.
            var rt = await RowReadAsync(ocr, src, div, k, a.Kept[vt], TotalChars, SameTotal(am), whole: !small).ConfigureAwait(false);
            if ((rt.Digits != null && SameTotal(am)(rt.Digits)) || rt.Row.Any(SameTotal(am))) tot = am;
            else if (rt.Digits != null && DecimalRx.IsMatch(rt.Digits) && ReceiptExtractor.AmountOf(rt.Digits) is decimal d
                && rt.Row.Any(SameTotal(Math.Round(d, 3))) && ReplaceAmount(lines[vt], am, Math.Round(d, 3)) is { } fixedLine)
            {
                var tried = lines.ToList();
                tried[vt] = fixedLine;
                int ti = ea.TotalLine == null ? -1 : a.Lines.IndexOf(ea.TotalLine);
                if (ReceiptExtractor.TotalAddsUp(tried, ti, Math.Round(d, 3))) { lines = tried; tot = Math.Round(d, 3); }
            }
        }
        if ((want == null || inv != null) && (amount == null || tot != null))
        {
            if (inv == want && tot == amount) return (a.Lines, a.Lines, (inv, tot));
            // A corrected value is sent only when the extractor reads exactly it from the corrected lines.
            var ec = ReceiptExtractor.Extract(lines, invoice, total, ocr: true);
            bool invOk = inv == null ? ec.InvoiceNo == null : ec.InvoiceNo != null && ReceiptExtractor.CleanInvoice(ec.InvoiceNo) == inv;
            bool totOk = tot == null ? ec.Total == null : ec.Total is decimal t && Math.Round(t, 3) == tot;
            if (invOk && totOk)
            {
                log?.Invoke("ocr: the page misread " + (inv != want ? "the invoice number" : "the total") + "; both row re-reads give the value");
                return (lines, lines, (inv, tot));
            }
        }
        bool invFailed = want != null && inv == null;
        log?.Invoke(small ? "ocr: small print, the " + (invFailed ? "invoice" : "total") + " line read on its own gives another value: no qr"
            : "ocr: the " + (invFailed ? "invoice" : "total") + " line read again gives another value: no qr");
        return (a.Lines, Array.Empty<string>(), null);
    }

    static readonly Regex DecimalRx = new(@"\d+[.,]\d{1,3}(?![\d.,])", RegexOptions.Compiled);
    static readonly Regex NumberRx = new(@"\d[\d.,]*\d|\d", RegexOptions.Compiled);

    /// <summary>WO-139: read is all digits and page is the same but for one character that is not a digit.</summary>
    static bool NonDigitMisread(string page, string read)
    {
        if (page.Length != read.Length || !read.All(char.IsDigit)) return false;
        var diff = Enumerable.Range(0, page.Length).Where(i => page[i] != read[i]).ToList();
        return diff.Count == 1 && !char.IsDigit(page[diff[0]]);
    }

    /// <summary>WO-139: the one invoice-like number (3 digits or more) of a digits-only row read, or null.</summary>
    static string? OnlyInvoice(string read)
    {
        var t = ReceiptExtractor.InvoiceTokens(read).Select(ReceiptExtractor.CleanInvoice).Where(x => x.Count(char.IsDigit) >= 3).Distinct().ToList();
        return t.Count == 1 ? t[0] : null;
    }

    /// <summary>WO-139: the line with its last number worth `from` replaced by `to` (3 decimals), or null when none is.</summary>
    static string? ReplaceAmount(string line, decimal from, decimal to)
    {
        var m = NumberRx.Matches(line).Cast<Match>().LastOrDefault(x => ReceiptExtractor.AmountOf(x.Value) is decimal v && Math.Round(v, 3) == from);
        return m == null ? null : line.Substring(0, m.Index) + to.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + line.Substring(m.Index + m.Length);
    }

    /// <summary>WO-139: the line holding a field's value: its label line, the next (value under the label) or the one above.</summary>
    static int ValueRow(List<string> lines, string? labelLine, Func<string, bool> holds)
    {
        int i = labelLine == null ? -1 : lines.IndexOf(labelLine);
        if (i < 0) return -1;
        foreach (int j in new[] { i, i + 1, i - 1 })
            if (j >= 0 && j < lines.Count && holds(lines[j])) return j;
        return -1;
    }

    /// <summary>
    /// WO-139: a page line's row read again at k times the picture (row coordinates divided by div first): English digits
    /// with its letter words blanked, then (whole) the whole row as Arabic and English, its lines put together. The
    /// whole-row read is skipped when the digits read gives the page's value. Without it (small print), the digits are
    /// read twice (on a margin and tight) and Digits gives the page's value only when both do.
    /// </summary>
    static async Task<(string? Digits, List<string> Row)> RowReadAsync(IOcr ocr, MonoBitmap src, int div, int k, OcrLine line, string chars, Func<string, bool> pageValue, bool whole)
    {
        var none = new List<string>();
        if (line.Bottom <= line.Top) return (null, none);
        int D(int v) => v / div;
        int U(int v) => (v + div - 1) / div;
        var at = new OcrLine(line.Text, D(line.Top), U(line.Bottom), line.WordsWithoutDigits.Select(w => (D(w.Left), U(w.Right))).ToList());
        // On a white margin of half the line's height: a tight crop misreads («2499» read «27AG9»).
        int margin = Math.Max(4, (at.Bottom - at.Top) / 2);
        var crop = src.LineCrop(at);
        var read = await ocr.ReadLineAsync(crop.Crop(0, 0, crop.Width - 1, crop.Height - 1, margin).Scale(k), chars).ConfigureAwait(false);
        string? digits = string.IsNullOrWhiteSpace(read) ? null : CleanLine(read!);
        if (!whole)
        {
            // Small print (WO-138): the digit is ambiguous at this size («1367» read «1467» by the page and one crop, «1367»
            // by the other): the tight crop (as WO-138 read it) must give the value too, or its read is the answer.
            if (digits == null || !pageValue(digits)) return (digits, none);
            var tight = await ocr.ReadLineAsync(crop.Scale(k), chars).ConfigureAwait(false);
            return (string.IsNullOrWhiteSpace(tight) ? null : CleanLine(tight!), none);
        }
        if (digits != null && pageValue(digits)) return (digits, none);
        int pad = Math.Max(2, (at.Bottom - at.Top) / 6), y0 = Math.Max(0, at.Top - pad), y1 = Math.Min(src.Height, at.Bottom + pad + 1);
        var row = await ocr.ReadAsync(src.Crop(0, y0, src.Width - 1, Math.Max(y0, y1 - 1), margin).Scale(k)).ConfigureAwait(false);
        return (digits, row == null ? none : JoinRows(row).Select(x => CleanLine(x.Text)).Where(x => x.Length > 0).ToList());
    }

    /// <summary>
    /// WO-139: the OCR lines with every line printed on the same row put together, top to bottom. Tesseract reads a
    /// receipt's labels (right) and values (left) as two columns on some reads: «المجموع:» and «5.600» come back as two
    /// lines from different places of the page. Lines are one row when they overlap by half the smaller one's height and
    /// share no column; their text goes right to left when the row holds Arabic, else left to right. A line without its
    /// columns (a reader that does not give them) stays alone; without any, the lines are returned as they are.
    /// </summary>
    public static List<OcrLine> JoinRows(IReadOnlyList<OcrLine> lines)
    {
        if (!lines.Any(Placed)) return lines.ToList();
        var rows = new List<List<OcrLine>>();
        foreach (var l in lines.OrderBy(l => l.Top))
        {
            var row = Placed(l) ? rows.FirstOrDefault(r => r.All(o => Placed(o) && SameRow(o, l))) : null;
            if (row != null) row.Add(l);
            else rows.Add(new List<OcrLine> { l });
        }
        return rows.Select(Join).OrderBy(l => l.Top).ToList();
    }

    static bool Placed(OcrLine l) => l.Right > l.Left && l.Bottom > l.Top;

    static bool SameRow(OcrLine a, OcrLine b)
    {
        int overlap = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        int height = Math.Min(a.Bottom - a.Top, b.Bottom - b.Top);
        return overlap * 2 >= height && (a.Right < b.Left || b.Right < a.Left);
    }

    static OcrLine Join(List<OcrLine> row)
    {
        if (row.Count == 1) return row[0];
        bool rtl = row.Any(l => l.Text.Any(c => c >= '\u0600' && c <= '\u06FF'));
        var ordered = rtl ? row.OrderByDescending(l => l.Left).ToList() : row.OrderBy(l => l.Left).ToList();
        return new OcrLine(string.Join(" ", ordered.Select(l => l.Text.Trim())), row.Min(l => l.Top), row.Max(l => l.Bottom),
            ordered.SelectMany(l => l.WordsWithoutDigits).ToList(), row.Min(l => l.Left), row.Max(l => l.Right));
    }

    /// <summary>WO-128: text lines shorter than this many rows are small print (read at 2x, then at 3x).</summary>
    public const int SmallLine = 18;

    /// <summary>WO-128: the largest 3x page read (pixels); a bigger one falls back to the 2x read.</summary>
    public const long MaxScaledPixels = 40_000_000;

    /// <summary>One line of the first read, read again on the bigger image (num/den times the first read's size).</summary>
    static async Task<string?> ReadLineAtAsync(IOcr ocr, MonoBitmap big, int num, int den, OcrLine line, string chars)
    {
        if (line.Bottom <= line.Top) return null;
        int S(int v) => v * num / den;
        var scaled = new OcrLine(line.Text, S(line.Top), S(line.Bottom), line.WordsWithoutDigits.Select(w => (S(w.Left), S(w.Right + 1) - 1)).ToList());
        var read = await ocr.ReadLineAsync(big.LineCrop(scaled), chars).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(read) ? null : CleanLine(read!);
    }

    static async Task<PageRead?> ReadOnceAsync(IOcr ocr, MonoBitmap image, LearnedField? invoice, LearnedField? total, bool block = false)
    {
        var raw = block ? await ocr.ReadBlockAsync(image).ConfigureAwait(false) : await ocr.ReadAsync(image).ConfigureAwait(false);
        if (raw == null) return null;
        var page = raw.ToList();
        // WO-128: each dark bar holding white text is read on its own, inverted, and its lines replace what the page
        // made of it. The rest of this read (line re-reads, the 2x/3x read) uses the page with those bars inverted.
        var bands = image.DarkBands().Where(x => x.HasText).ToList();
        foreach (var (l, t, r, b, _) in bands)
        {
            const int margin = 16;
            var inside = await ocr.ReadAsync(image.InvertedCrop(l, t, r, b, margin)).ConfigureAwait(false);
            var got = inside?.Where(x => !string.IsNullOrWhiteSpace(x.Text) && CleanLine(x.Text).Length > 0).ToList();
            if (got == null || got.Count == 0) continue;
            bool In(OcrLine x) { int c = (x.Top + x.Bottom) / 2; return c >= t && c <= b; }
            int at = page.FindIndex(In);
            page.RemoveAll(In);
            if (at < 0) at = page.FindIndex(x => x.Top > b);
            if (at < 0) at = page.Count;
            page.InsertRange(at, got.Select(x => new OcrLine(x.Text, Math.Max(t, x.Top - margin + t), Math.Min(b, x.Bottom - margin + t),
                x.WordsWithoutDigits.Select(w => (w.Left - margin + l, w.Right - margin + l)).ToList(), x.Left - margin + l, x.Right - margin + l)));
        }
        if (bands.Count > 0) image = image.WithTextBarsInverted();
        // WO-139: a label and its value printed apart on one row (Tesseract read them as two columns) are one line again.
        page = JoinRows(page);
        var kept = page.Where(l => !string.IsNullOrWhiteSpace(l.Text) && CleanLine(l.Text).Length > 0).ToList();
        var lines = kept.Select(l => CleanLine(l.Text)).ToList();
        var (invLines, totLines) = ReceiptExtractor.FieldLines(lines, invoice, total);
        foreach (int i in invLines.Union(totLines).OrderBy(i => i))
        {
            if (kept[i].Bottom <= kept[i].Top) continue;
            bool isTotal = totLines.Contains(i) && !invLines.Contains(i);
            // WO-139: a line whose value the page read has is never changed by its line read: not read (time on old PCs).
            if (!ReceiptExtractor.LineReadMayAdd(lines[i], isTotal)) continue;
            var read = await ocr.ReadLineAsync(image.LineCrop(kept[i]), isTotal ? TotalChars : InvoiceChars).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(read)) lines[i] = ReceiptExtractor.MergeLineRead(lines[i], CleanLine(read!), isTotal);
        }
        return new PageRead(lines, kept, image);
    }

    /// <summary>
    /// The CI self-test of an image receipt (WO-104/105), shared by the App (Tesseract) and tests: the owner's
    /// confirmation is played first (invoice = the first line holding invoiceHint; total = the first line holding
    /// totalHint, else the detected total line), then the two reads run as DeskAgent runs them. Ok: both reads give the
    /// same invoice number and total, or both say it is not a receipt.
    /// </summary>
    public static async Task<(string Report, bool Ok)> SelfTestAsync(IOcr ocr, MonoBitmap m, string? invoiceHint, string? totalHint)
    {
        var o = new StringBuilder();
        LearnedField? inv = null, tot = null;
        if (invoiceHint != null)
        {
            var seen = (await ReadReceiptAsync(ocr, m, null, null).ConfigureAwait(false) ?? Array.Empty<string>()).ToList();
            int li = seen.FindIndex(l => l.Contains(invoiceHint));
            int ti = totalHint != null ? seen.FindIndex(l => TextNormalizer.Normalize(l).Contains(TextNormalizer.Normalize(totalHint)))
                : seen.IndexOf(ReceiptExtractor.Extract(seen, ocr: true).TotalLine ?? "\0");
            inv = li >= 0 ? ReceiptExtractor.LearnInvoice(seen, li)?.field : null;
            tot = ti >= 0 ? ReceiptExtractor.LearnTotal(seen, ti)?.field : null;
            o.AppendLine($"confirmed: invoice line {li} {(inv != null ? "learned" : "not learned")}, total line {ti} {(tot != null ? "learned" : "not learned")}");
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (first, second, _) = await ReadTwiceAsync(ocr, m, inv, tot).ConfigureAwait(false);
        long t1 = sw.ElapsedMilliseconds, t2 = 0;
        if (first == null || second == null) { o.AppendLine("ocr unavailable"); return (o.ToString(), false); }
        var a = ReceiptExtractor.Extract(first, inv, tot, ocr: true);
        var b = ReceiptExtractor.Extract(second, inv, tot, ocr: true);
        bool na = ReceiptExtractor.IsNonReceipt(first, a), nb = ReceiptExtractor.IsNonReceipt(second, b);
        o.AppendLine("read 1 (" + t1 + " ms): " + string.Join(" | ", first));
        o.AppendLine("read 2 (" + t2 + " ms): " + string.Join(" | ", second));
        o.AppendLine($"read 1: invoice {a.InvoiceNo} ({a.InvoiceConfidence:0.00}) total {a.Total} ({a.TotalConfidence:0.00})");
        o.AppendLine($"read 2: invoice {b.InvoiceNo} ({b.InvoiceConfidence:0.00}) total {b.Total} ({b.TotalConfidence:0.00})");
        bool agree = ReceiptExtractor.SameRead(a, b);
        o.AppendLine($"invoice {a.InvoiceNo}/{b.InvoiceNo} total {a.Total}/{b.Total} agree {(agree ? "yes" : "no")}");
        o.AppendLine($"receipt {(na ? "no" : "yes")}/{(nb ? "no" : "yes")}");
        // As DeskAgent registers: the first read confident, the second the same values.
        bool ok = (na && nb) || (!na && !nb && agree && a.InvoiceConfidence >= DeskAgent.MinConfidence && a.TotalConfidence >= DeskAgent.MinConfidence);
        return (o.ToString(), ok);
    }

    static string CleanLine(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char ch in raw)
        {
            char c = ch;
            if (TextNormalizer.IsBidiMark(c)) continue;
            if (c >= '٠' && c <= '٩') c = (char)('0' + (c - '٠'));
            else if (c >= '۰' && c <= '۹') c = (char)('0' + (c - '۰'));
            else if (c == '٫') c = '.';
            else if (c == '٬') c = ',';
            sb.Append(c);
        }
        var s = AroundSeparator.Replace(sb.ToString(), "$1$2");
        return string.Join(" ", s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
    }
}
