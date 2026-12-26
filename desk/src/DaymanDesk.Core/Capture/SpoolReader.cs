namespace DaymanDesk.Core;

/// <summary>The font a metafile asks for (LOGFONT): the same request on the same PC gives the same glyph numbers.</summary>
public sealed class SpoolFont
{
    public string Face { get; init; } = "";
    public int Height { get; init; }
    public int Weight { get; init; }
    public bool Italic { get; init; }
    public byte Charset { get; init; }
}

/// <summary>Turns a font's glyph numbers into characters (GDI on the shop's PC; a recorded table in tests).</summary>
public interface IGlyphMap
{
    /// <summary>The character of a glyph, or null when the font has none for it.</summary>
    char? CharOf(SpoolFont font, ushort glyph);
}

public enum SpoolKind
{
    /// <summary>Bytes for the printer itself (ESC/POS): the path Desk has had since 1.0.</summary>
    Raw,
    /// <summary>Text with places.</summary>
    Page,
    /// <summary>Drawn without characters (a bitmap, letters as outlines): Metafiles must be rendered and read by OCR.</summary>
    Picture,
    /// <summary>A format we do not know, or a broken job.</summary>
    Unreadable,
}

/// <summary>One filled path of the drawing (Chrome and Edge print each letter so): polygons in the unit of the page's runs, y down.</summary>
public sealed class GlyphOutline
{
    public GlyphOutline(IReadOnlyList<IReadOnlyList<OutlinePoint>> contours, bool evenOdd)
    {
        Contours = contours;
        EvenOdd = evenOdd;
        double l = double.MaxValue, t = double.MaxValue, r = double.MinValue, b = double.MinValue;
        foreach (var c in contours)
            foreach (var p in c) { l = Math.Min(l, p.X); t = Math.Min(t, p.Y); r = Math.Max(r, p.X); b = Math.Max(b, p.Y); }
        X = l; Y = t; Width = r - l; Height = b - t;
    }

    /// <summary>Closed contours (the last point joins the first), curves already cut into short lines.</summary>
    public IReadOnlyList<IReadOnlyList<OutlinePoint>> Contours { get; }
    /// <summary>The holes: even-odd rule, or else nonzero winding.</summary>
    public bool EvenOdd { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
}

public readonly struct OutlinePoint
{
    public OutlinePoint(double x, double y) { X = x; Y = y; }
    public double X { get; }
    public double Y { get; }
}

/// <summary>A QR code or barcode seen in the drawing: where it is, and what it says.</summary>
public sealed class CodePlace
{
    public bool Qr { get; init; }
    /// <summary>Null when it could not be read.</summary>
    public string? Text { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
}

/// <summary>What one print job in the Windows queue holds.</summary>
public sealed class SpoolContent
{
    public SpoolKind Kind { get; init; }
    public byte[]? Raw { get; init; }
    /// <summary>All pages of the job as one paper, top to bottom. With Kind Picture: the few characters there are, or null.</summary>
    public ReceiptPage? Page { get; init; }
    /// <summary>The job's pages as standard EMF files (never for XPS), to render when Kind is Picture.</summary>
    public IReadOnlyList<byte[]> Metafiles { get; init; } = Array.Empty<byte[]>();
    /// <summary>The visible filled paths, in drawing order, in the same unit and place as Page.</summary>
    public IReadOnlyList<GlyphOutline> Outlines { get; init; } = Array.Empty<GlyphOutline>();
    /// <summary>A part of the outlines lies off the paper and was left out: no number of the page is certain.</summary>
    public bool Cut { get; init; }
    /// <summary>How many bitmaps the pages draw.</summary>
    public int Pictures { get; init; }
    /// <summary>The pictures themselves, when there are no metafiles to play (XPS).</summary>
    public IReadOnlyList<PagePicture> Files { get; init; } = Array.Empty<PagePicture>();
    public IReadOnlyList<CodePlace> Codes { get; init; } = Array.Empty<CodePlace>();
    /// <summary>For logs and reports: format, counts, never content.</summary>
    public string Why { get; init; } = "";
}

/// <summary>Desk 3: reads a job taken from the Windows queue ([MS-EMFSPOOL] with [MS-EMF] pages, XPS, or RAW). Never throws.</summary>
public static class SpoolReader
{
    /// <summary>A job too big, cut or malformed for its format. The whole job is then Unreadable: part of a paper may lack its total.</summary>
    internal sealed class BadJobException : Exception { public BadJobException(string why) : base(why) { } }

    public static SpoolContent Read(byte[] job, IGlyphMap glyphs)
    {
        try
        {
            if (job == null || job.Length == 0) return Bad("empty");
            if (StartsWith(job, 0x50, 0x4B, 0x03, 0x04)) return Finish("xps", XpsReader.Pages(job, glyphs), Array.Empty<byte[]>());
            if (EmfPage.IsEmf(job, 0)) return Emf(new List<(int, int)> { (0, job.Length) }, job, new Dictionary<string, TrueTypeFont>(), glyphs);
            if (StartsWith(job, 0, 0, 1, 0)) return job.Length >= 16 && U32(job, 4) is >= 16 and < 0x10000 ? Spool(job, glyphs) : Bad("emf: a broken header");
            if (Array.TrueForAll(job, b => b == 0)) return Bad("only zeros");
            return new SpoolContent { Kind = SpoolKind.Raw, Raw = job, Why = $"raw {job.Length} bytes" };
        }
        catch (BadJobException ex) { return Bad(ex.Message); }
        catch (Exception ex) { return Bad(ex.GetType().Name); }
    }

    static SpoolContent Bad(string why) => new() { Kind = SpoolKind.Unreadable, Why = why };

    static bool StartsWith(byte[] d, params byte[] head)
    {
        if (d.Length < head.Length) return false;
        for (int i = 0; i < head.Length; i++) if (d[i] != head[i]) return false;
        return true;
    }

    internal static uint U32(byte[] d, int o) => (uint)(d[o] | d[o + 1] << 8 | d[o + 2] << 16 | d[o + 3] << 24);

    // The records of a spool file. A page is written as EMRI_METAFILE_DATA (0x0C), and at its end an EXT record (0x0D, or 0x0E
    // for black and white) points back to it: the data records in their order are the pages.
    static SpoolContent Spool(byte[] d, IGlyphMap glyphs)
    {
        var pages = new List<(int At, int End)>();
        var fonts = new Dictionary<string, TrueTypeFont>(StringComparer.OrdinalIgnoreCase);
        long p = U32(d, 4);
        while (p + 8 <= d.Length)
        {
            uint type = U32(d, (int)p), size = U32(d, (int)p + 4);
            // The file is written in 64 KB steps: zeros after the last record.
            if (type == 0 || type > 0x15) break;
            int at = (int)p + 8;
            bool page = type is 0x01 or 0x09 or 0x0A or 0x0B or 0x0C;
            if (page && size == 0)
            {
                // The size is filled in when the page ends: a page just begun. Empty, the job simply ended; with text on it, it is not finished.
                if (EmfPage.HasDrawing(d, at)) throw new BadJobException("emf: a page is still being written");
                break;
            }
            if (at + (long)size > d.Length) throw new BadJobException("emf: cut in a record");
            int end = at + (int)size;
            if (page)
            {
                if (!EmfPage.IsEmf(d, at)) throw new BadJobException("emf: a page without its header");
                pages.Add((at, end));
            }
            else if (type is 0x02 or 0x07 or 0x08) TrueTypeFont.Collect(d, at, end, fonts);
            p = end;
        }
        if (pages.Count == 0) throw new BadJobException("emf: no page");
        return Emf(pages, d, fonts, glyphs);
    }

    static SpoolContent Emf(List<(int At, int End)> pages, byte[] d, Dictionary<string, TrueTypeFont> fonts, IGlyphMap glyphs)
    {
        var papers = new List<SpoolPaper>();
        var files = new List<byte[]>();
        foreach (var (at, end) in pages) papers.Add(new EmfPage(d, at, end, fonts, glyphs).Read(files));
        return Finish("emf", papers, files);
    }

    static SpoolContent Finish(string source, List<SpoolPaper> papers, IReadOnlyList<byte[]> files)
    {
        var all = SpoolPaper.Join(papers);
        var page = all.Page(source);
        var kind = all.IsText ? SpoolKind.Page : SpoolKind.Picture;
        return new SpoolContent
        {
            Kind = kind, Page = page.Runs.Count > 0 ? page : null, Metafiles = files, Outlines = all.Outlines, Cut = all.Cut, Pictures = all.Pictures, Files = all.Files, Codes = all.Codes,
            Why = $"{source}: {papers.Count} pages, {all.Letters.Count} letters, {all.Holes} unknown, {all.Hidden} hidden, {all.Outlines.Count} outlines, {all.Pictures} pictures, {all.Codes.Count} codes" + (all.Cut ? ", cut by the edge of the paper" : ""),
        };
    }
}
