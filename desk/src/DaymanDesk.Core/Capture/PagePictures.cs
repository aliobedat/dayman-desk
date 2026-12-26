using System.IO.Compression;

namespace DaymanDesk.Core;

/// <summary>A bitmap file a page draws (XPS keeps them as files), and where it stands, in the page's unit.</summary>
public sealed class PagePicture
{
    public PagePicture(byte[] file, double x, double y, double width, double height) { File = file; X = x; Y = y; Width = width; Height = height; }
    public byte[] File { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
}

/// <summary>Desk 3: a page that draws its receipt as pictures (many POS programs do), as one black and white picture for the reader.</summary>
public static class PagePictures
{
    const long MaxPixels = 12_000_000;

    /// <summary>The pictures, and the drawn letters among them, in their places, as large as the pictures are. Null when one cannot be read: a part of the paper would be missing.</summary>
    /// <param name="decode">Reads the kinds of files that are no PNG (JPEG, TIFF); null when there is no such reader.</param>
    public static MonoBitmap? Draw(IReadOnlyList<PagePicture> pictures, IReadOnlyList<GlyphOutline> outlines, Func<byte[], MonoBitmap?>? decode)
    {
        var all = new List<(PagePicture At, MonoBitmap Dots)>();
        foreach (var p in pictures)
        {
            if (!(p.Width > 0 && p.Height > 0)) continue;
            var dots = Png(p.File) ?? decode?.Invoke(p.File);
            if (dots == null) return null;
            all.Add((p, dots));
        }
        if (all.Count == 0) return null;
        double left = all.Min(a => a.At.X), top = all.Min(a => a.At.Y), right = all.Max(a => a.At.X + a.At.Width), bottom = all.Max(a => a.At.Y + a.At.Height);
        foreach (var o in outlines) { left = Math.Min(left, o.X); top = Math.Min(top, o.Y); right = Math.Max(right, o.X + o.Width); bottom = Math.Max(bottom, o.Y + o.Height); }
        // The largest picture keeps its own dots: a scaled one has uneven letters.
        var main = all.OrderByDescending(a => a.At.Width * a.At.Height).First();
        double k = Math.Min(main.Dots.Width / main.At.Width, Math.Sqrt(MaxPixels / ((right - left) * (bottom - top))));
        var m = new MonoBitmap(Math.Max(1, (int)Math.Ceiling((right - left) * k)), Math.Max(1, (int)Math.Ceiling((bottom - top) * k)));
        foreach (var (at, dots) in all)
        {
            int x0 = (int)Math.Round((at.X - left) * k), y0 = (int)Math.Round((at.Y - top) * k), w = (int)Math.Round(at.Width * k), h = (int)Math.Round(at.Height * k);
            for (int y = 0; y < h && y0 + y < m.Height; y++)
            {
                int from = Math.Min(dots.Height - 1, (int)((y + 0.5) * dots.Height / h)) * dots.Width;
                for (int x = 0; x < w && x0 + x < m.Width; x++) m.Pixels[(y0 + y) * m.Width + x0 + x] = dots.Pixels[from + Math.Min(dots.Width - 1, (int)((x + 0.5) * dots.Width / w))];
            }
        }
        OutlineRaster.Fill(m, outlines, k, -left * k, -top * k);
        return m;
    }

    /// <summary>A PNG file as black and white dots (what is clear lies on white paper), or null when it is none or a kind no printer driver writes.</summary>
    public static MonoBitmap? Png(byte[] f)
    {
        if (f.Length < 45 || f[0] != 0x89 || f[1] != 'P' || f[2] != 'N' || f[3] != 'G') return null;
        int U(int o) => f[o] << 24 | f[o + 1] << 16 | f[o + 2] << 8 | f[o + 3];
        int w = 0, h = 0, depth = 0, color = 0;
        byte[] palette = Array.Empty<byte>(), clear = Array.Empty<byte>();
        var packed = new MemoryStream();
        for (int p = 8; p + 12 <= f.Length;)
        {
            int n = U(p);
            if (n < 0 || p + 12L + n > f.Length) return null;
            string kind = System.Text.Encoding.ASCII.GetString(f, p + 4, 4);
            int at = p + 8;
            if (kind == "IHDR")
            {
                (w, h, depth, color) = (U(at), U(at + 4), f[at + 8], f[at + 9]);
                if (f[at + 12] != 0) return null; // sent in seven passes: for web pages
            }
            else if (kind == "PLTE") { palette = new byte[n]; Array.Copy(f, at, palette, 0, n); }
            else if (kind == "tRNS") { clear = new byte[n]; Array.Copy(f, at, clear, 0, n); }
            else if (kind == "IDAT") packed.Write(f, at, n);
            else if (kind == "IEND") break;
            p += 12 + n;
        }
        int parts = color switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => 0 };
        if (parts == 0 || w <= 0 || h <= 0 || (long)w * h > 60_000_000 || depth is not (1 or 2 or 4 or 8 or 16) || depth < 8 && parts > 1 || packed.Length < 6) return null;
        int row = (int)(((long)w * parts * depth + 7) / 8), step = Math.Max(1, parts * depth / 8);
        byte[] now = new byte[row], before = new byte[row];
        var m = new MonoBitmap(w, h);
        packed.Position = 2; // the zlib head
        using var z = new DeflateStream(packed, CompressionMode.Decompress);
        bool Fill(byte[] to) { for (int at = 0, n; at < to.Length; at += n) if ((n = z.Read(to, at, to.Length - at)) <= 0) return false; return true; }
        var filter = new byte[1];
        for (int y = 0; y < h; y++)
        {
            if (!Fill(filter) || !Fill(now)) return null;
            for (int i = 0; i < row; i++)
            {
                int a = i >= step ? now[i - step] : 0, b = before[i], c = i >= step ? before[i - step] : 0;
                now[i] += (byte)(filter[0] switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0 });
            }
            for (int x = 0; x < w; x++)
            {
                int light, alpha = 255;
                if (depth < 8)
                {
                    int v = now[x * depth / 8] >> (8 - depth - x * depth % 8) & (1 << depth) - 1;
                    if (color == 3) { light = Light(v * 3, palette); alpha = v < clear.Length ? clear[v] : 255; }
                    else light = v * 255 / ((1 << depth) - 1);
                }
                else
                {
                    int o = x * step, wide = depth / 8;
                    if (color == 3) { light = Light(now[o] * 3, palette); alpha = now[o] < clear.Length ? clear[now[o]] : 255; }
                    else
                    {
                        light = color is 2 or 6 ? (now[o] * 30 + now[o + wide] * 59 + now[o + 2 * wide] * 11) / 100 : now[o];
                        if (color is 4 or 6) alpha = now[o + (parts - 1) * wide];
                    }
                }
                if (light * alpha / 255 + 255 - alpha < 128) m.Pixels[y * w + x] = 1;
            }
            (now, before) = (before, now);
        }
        return m;
    }

    static int Light(int o, byte[] rgb) => o + 2 < rgb.Length ? (rgb[o] * 30 + rgb[o + 1] * 59 + rgb[o + 2] * 11) / 100 : 255;
    static int Paeth(int a, int b, int c) { int p = a + b - c, x = Math.Abs(p - a), y = Math.Abs(p - b), z = Math.Abs(p - c); return x <= y && x <= z ? a : y <= z ? b : c; }
}
