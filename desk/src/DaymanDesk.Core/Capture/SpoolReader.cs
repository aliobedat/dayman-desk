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

/// <summary>What one print job in the Windows queue holds.</summary>
public sealed class SpoolContent
{
    public SpoolKind Kind { get; init; }
    public byte[]? Raw { get; init; }
    /// <summary>All pages of the job as one paper, top to bottom.</summary>
    public ReceiptPage? Page { get; init; }
    /// <summary>The job's pages as standard EMF files, to render when Kind is Picture.</summary>
    public IReadOnlyList<byte[]> Metafiles { get; init; } = Array.Empty<byte[]>();
    /// <summary>For logs and reports: format, counts, never content.</summary>
    public string Why { get; init; } = "";
}

/// <summary>Desk 3: reads a job taken from the Windows queue ([MS-EMFSPOOL] with [MS-EMF] pages, XPS, or RAW). Never throws.</summary>
public static class SpoolReader
{
    public static SpoolContent Read(byte[] job, IGlyphMap glyphs) => new() { Kind = SpoolKind.Unreadable, Why = "not built yet" };
}
