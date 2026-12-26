using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text;
using DaymanDesk.App;
using DaymanDesk.Core;

namespace DaymanDesk.E2E;

/// <summary>
/// Reads the QR of each drawn slip as a phone would: the slip's own document is taken from the Windows queue, painted, and its QR
/// decoded (ZXing). So a check knows whose slip came out, not only that one did.
/// </summary>
static class Eyes
{
    /// <summary>The slip's job number (they start again with the spooler) and the invoice inside its signed QR; "?" when it cannot be scanned.</summary>
    public static readonly ConcurrentDictionary<int, string> Invoice = new();
    /// <summary>The digits of the last check slip that was scanned, as its page would show them; and what was scanned last.</summary>
    public static volatile string? Check;
    public static volatile string Last = "";

    /// <summary>The same from the bytes on the paper of a printer that speaks ESC/POS.</summary>
    public static string? CheckOf(FakePrinter paper) =>
        System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(paper.Bytes), @"/k/([\w-]+\.[\w-]{86})").LastOrDefault() is { } m ? DeskSigner.CheckNumber(m.Groups[1].Value) : null;

    static readonly ConcurrentDictionary<string, long> Known = new();
    static readonly GdiGlyphMap Glyphs = new();

    static readonly BlockingCollection<(int Id, byte[] Data)> Seen = new();
    static int _scanning;
    /// <summary>The invoice inside a slip, once everything seen in the queue is scanned; "?" for a slip that was never seen there.</summary>
    public static string Of(int job)
    {
        while (Volatile.Read(ref _scanning) > 0) Thread.Sleep(10);
        return Invoice.TryGetValue(job, out var no) ? no : "?";
    }

    public static void Open()
    {
        new Thread(() => { foreach (var (id, data) in Seen.GetConsumingEnumerable()) { Invoice[id] = Scan(data); Interlocked.Decrement(ref _scanning); } }) { IsBackground = true }.Start();
        Watch();
    }

    static void Watch() => new Thread(() =>
    {
        for (; ; Thread.Sleep(15))
            try
            {
                foreach (var p in SpoolNative.LocalPrinters().Where(p => p.Name.StartsWith("E2E")))
                {
                    var h = SpoolNative.Open(p.Name);
                    try
                    {
                        foreach (var j in SpoolNative.Jobs(h).Where(j => j.Ours && !j.Has(SpoolNative.Spooling | SpoolNative.Deleting)))
                        {
                            if (Known.TryGetValue(p.Name + j.Id, out long at) && at == j.Submitted) continue;
                            if (SpoolNative.Read(h, p.Name, j.Id) is not { Length: > 200 } data) continue;
                            Known[p.Name + j.Id] = j.Submitted;
                            // Scanned on another thread: a code that takes a second to scan must not make this one miss the next slip.
                            Interlocked.Increment(ref _scanning);
                            Seen.Add(((int)j.Id, data));
                        }
                    }
                    finally { SpoolNative.Close(h); }
                }
            }
            catch (System.ComponentModel.Win32Exception) { }
    }) { IsBackground = true }.Start();

    static string Scan(byte[] job)
    {
        try
        {
            string? url = null;
            Last = "job of " + job.Length + " B";
            if (!(job[0] == 'P' && job[1] == 'K') && Encoding.Latin1.GetString(job) is var raw && System.Text.RegularExpressions.Regex.Match(raw, "/[rk]/") is { Success: true, Index: var i }) url = raw[(i - 40 < 0 ? 0 : i - 40)..Math.Min(raw.Length, i + 200)];
            else
            {
                var c = SpoolReader.Read(job, Glyphs);
                // (The last look takes the picture for nothing but a QR, square by square: about 1 of 300 perfect codes finds this reader blind
                // otherwise, while OpenCV reads it. Two such slips, taken from Windows, gave the right receipts.)
                foreach (var (picture, pure) in new[] { (1000, false), (1400, false), (700, false), (2000, false), (1000, true), (2000, true) }.SelectMany(t => Paint(c, t.Item1).Select(p => (p, t.Item2))))
                    using (picture)
                    {
                        if (url != null) continue;
                        var bits = picture.LockBits(new Rectangle(Point.Empty, picture.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        var b = new byte[bits.Stride * bits.Height];
                        System.Runtime.InteropServices.Marshal.Copy(bits.Scan0, b, 0, b.Length);
                        picture.UnlockBits(bits);
                        var reader = new ZXing.BarcodeReaderGeneric { Options = { TryHarder = true, PureBarcode = pure, PossibleFormats = new[] { ZXing.BarcodeFormat.QR_CODE } } };
                        url ??= reader.Decode(new ZXing.RGBLuminanceSource(b, picture.Width, picture.Height, ZXing.RGBLuminanceSource.BitmapFormat.BGRA32))?.Text;
                    }
                if (url == null) return $"?({c.Kind} {c.Why}, {c.Metafiles.Count} emf, {c.Outlines.Count} shapes, {c.Outlines.Count(o => o.EvenOdd)} even-odd: {Grid(c)})";
            }
            if (System.Text.RegularExpressions.Regex.Match(url, @"/k/([\w-]+\.[\w-]+)") is { Success: true } k) { Check = DeskSigner.CheckNumber(k.Groups[1].Value); return "check"; }
            Last = url;
            var m = System.Text.RegularExpressions.Regex.Match(url, @"/r/([\w-]+)\.");
            return m.Success ? FakePrinter.InvoiceOf(m.Groups[1].Value) : "?(" + url + ")";
        }
        catch (Exception ex) { return "?(" + ex.GetType().Name + " " + ex.Message + ")"; }
    }

    /// <summary>A QR nobody could scan, square by square, one hexadecimal number a row: to tell a broken slip from a test that sees badly.</summary>
    static string Grid(SpoolContent c)
    {
        if (c.Outlines.Count == 0) return "";
        double side = c.Outlines.Min(o => o.Height), left = c.Outlines.Min(o => o.X), top = c.Outlines.Min(o => o.Y), w = c.Outlines.Max(o => o.X + o.Width) - left;
        int n = (int)Math.Round(w / side);
        if (n is < 21 or > 177) return $"no grid ({w:0.#} by {side:0.#})";
        using var all = Paint(c, n * 10).Single();
        return n + ": " + string.Join(" ", Enumerable.Range(0, n).Select(y =>
            Enumerable.Range(0, n).Aggregate(System.Numerics.BigInteger.Zero, (bits, x) => bits * 2 + (all.GetPixel(105 + x * 10, 105 + y * 10).R < 128 ? 1 : 0)).ToString("x")));
    }

    static IEnumerable<Bitmap> Paint(SpoolContent c, int size)
    {
        foreach (var emf in c.Metafiles)
        {
            using var ms = new MemoryStream(emf);
            using var mf = new Metafile(ms);
            var b = new Bitmap(size, Math.Max(200, Math.Min(4000, size * mf.Height / Math.Max(1, mf.Width))));
            using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.DrawImage(mf, 0, 0, b.Width, b.Height); }
            yield return b;
        }
        if (c.Metafiles.Count > 0 || c.Outlines.Count == 0) yield break;
        double left = c.Outlines.Min(o => o.X), top = c.Outlines.Min(o => o.Y), w = c.Outlines.Max(o => o.X + o.Width) - left, h = c.Outlines.Max(o => o.Y + o.Height) - top;
        float k = (float)(size / Math.Max(w, h));
        var all = new Bitmap((int)(w * k) + 200, (int)(h * k) + 200);
        using (var g = Graphics.FromImage(all))
        {
            g.Clear(Color.White);
            foreach (var o in c.Outlines)
            {
                using var path = new GraphicsPath(o.EvenOdd ? FillMode.Alternate : FillMode.Winding); // as the file says it
                foreach (var contour in o.Contours.Where(p => p.Count >= 3)) path.AddPolygon(contour.Select(p => new PointF(100 + (float)(p.X - left) * k, 100 + (float)(p.Y - top) * k)).ToArray());
                g.FillPath(Brushes.Black, path);
            }
        }
        yield return all;
    }
}
