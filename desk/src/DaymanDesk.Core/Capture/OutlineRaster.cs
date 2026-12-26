namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: the drawn letters of a page as a black and white picture for the OCR, about 34 dots high. Only for a job without
/// metafiles to play (XPS, from the newer drivers).
/// </summary>
public static class OutlineRaster
{
    const int Margin = 16, WantedLetter = 34;
    const long MaxPixels = 12_000_000;

    public static MonoBitmap? Draw(IReadOnlyList<GlyphOutline> outlines)
    {
        var heights = outlines.Where(o => o.Width > 0 && o.Height > 0).Select(o => o.Height).OrderBy(h => h).ToList();
        if (heights.Count < 20) return null;
        double left = outlines.Min(o => o.X), top = outlines.Min(o => o.Y), w = outlines.Max(o => o.X + o.Width) - left, h = outlines.Max(o => o.Y + o.Height) - top;
        if (!(w > 0 && h > 0)) return null;
        // The usual letter: dots and marks are half of the shapes at most.
        double k = Math.Min(WantedLetter / heights[heights.Count * 2 / 3], Math.Sqrt(MaxPixels / (w * h)));
        var m = new MonoBitmap((int)(w * k) + 2 * Margin, (int)(h * k) + 2 * Margin);
        Fill(m, outlines, k, Margin - left * k, Margin - top * k);
        return m;
    }

    internal static void Fill(MonoBitmap m, IReadOnlyList<GlyphOutline> outlines, double k, double dx, double dy) { foreach (var o in outlines) Fill(m, o, k, dx, dy); }

    /// <summary>Row by row, at the middle of each: the dots between two sides of the shape.</summary>
    static void Fill(MonoBitmap m, GlyphOutline o, double k, double dx, double dy)
    {
        var cuts = new List<(double X, int Turn)>();
        int y1 = Math.Min(m.Height - 1, (int)Math.Ceiling((o.Y + o.Height) * k + dy));
        for (int y = Math.Max(0, (int)Math.Floor(o.Y * k + dy)); y <= y1; y++)
        {
            double at = (y + 0.5 - dy) / k;
            cuts.Clear();
            foreach (var c in o.Contours)
                for (int i = 0; i < c.Count; i++)
                {
                    var (a, b) = (c[i], c[(i + 1) % c.Count]);
                    if (a.Y <= at == b.Y <= at) continue;
                    cuts.Add((a.X + (at - a.Y) / (b.Y - a.Y) * (b.X - a.X), b.Y > a.Y ? 1 : -1));
                }
            cuts.Sort((a, b) => a.X.CompareTo(b.X));
            int inside = 0;
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                inside = o.EvenOdd ? 1 - inside : inside + cuts[i].Turn;
                if (inside == 0) continue;
                int x0 = Math.Max(0, (int)Math.Round(cuts[i].X * k + dx)), x1 = Math.Min(m.Width, (int)Math.Round(cuts[i + 1].X * k + dx));
                for (int x = x0; x < x1; x++) m.Pixels[y * m.Width + x] = 1;
            }
        }
    }
}
