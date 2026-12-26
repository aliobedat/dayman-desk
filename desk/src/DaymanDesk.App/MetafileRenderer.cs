using System.Runtime.InteropServices;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Desk 3: draws a page of a print job (a standard EMF file) large and clean in black and white for the OCR: letters about
/// 30 to 40 dots high, where the printer's own picture has 20.
/// </summary>
static class MetafileRenderer
{
    const int WantedLine = 36, Margin = 16;
    const long MaxPixels = 12_000_000;
    /// <summary>Darker than this (0 black, 255 white) is ink: pale grey text too.</summary>
    const int Ink = 170;

    /// <summary>Null when the bytes are no metafile, or it draws nothing.</summary>
    public static MonoBitmap? Render(byte[] emf)
    {
        var meta = SetEnhMetaFileBits((uint)emf.Length, emf);
        if (meta == IntPtr.Zero) return null;
        try
        {
            var head = new byte[100]; // ENHMETAHEADER up to szlMicrometers
            if (GetEnhMetaFileHeader(meta, (uint)head.Length, head) == 0) return null;
            int I(int at) => BitConverter.ToInt32(head, at);
            // rclBounds: what is drawn, in the device's dots; rclFrame: the page, in 0.01 mm; the device in dots and mm.
            double left = I(8), top = I(12), right = I(16) + 1.0, bottom = I(20) + 1.0;
            double perMmX = I(72) / (double)Math.Max(1, I(80)), perMmY = I(76) / (double)Math.Max(1, I(84));
            if (right <= left || bottom <= top || perMmX <= 0 || perMmY <= 0) return null;
            double wMm = (right - left) / perMmX, hMm = (bottom - top) / perMmY;
            if (wMm > 1000 || hMm > 5000) return null;
            double most = Math.Sqrt(MaxPixels / (wMm * hMm)), scale = Math.Min(300 / 25.4, most); // dots per mm: 300 dpi first
            var m = Draw(scale);
            int line = m?.TextLineHeight() ?? 0;
            if (m == null || line <= 0 || line is >= 28 and <= 48) return m;
            double better = Math.Min(scale * Math.Max(0.4, Math.Min(4, WantedLine / (double)line)), most);
            return Math.Abs(better / scale - 1) < 0.1 ? m : Draw(better) ?? m;

            MonoBitmap? Draw(double perMm)
            {
                int w = (int)Math.Ceiling(wMm * perMm) + 2 * Margin, h = (int)Math.Ceiling(hMm * perMm) + 2 * Margin;
                double x0 = Margin - left / perMmX * perMm, y0 = Margin - top / perMmY * perMm;
                var to = new RECT
                {
                    Left = Round(x0 + I(24) / 100.0 * perMm), Top = Round(y0 + I(28) / 100.0 * perMm),
                    Right = Round(x0 + I(32) / 100.0 * perMm), Bottom = Round(y0 + I(36) / 100.0 * perMm),
                };
                return Play(meta, w, h, to);
            }
        }
        finally { DeleteEnhMetaFile(meta); }
    }

    /// <summary>A picture file of an XPS page (JPEG, TIFF, BMP) in black and white; null when Windows cannot read it.</summary>
    public static MonoBitmap? Picture(byte[] file)
    {
        try
        {
            using var from = new System.Drawing.Bitmap(new MemoryStream(file));
            if ((long)from.Width * from.Height > 4 * MaxPixels) return null;
            using var bmp = new System.Drawing.Bitmap(from.Width, from.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.Clear(System.Drawing.Color.White);
                g.DrawImage(from, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, from.Width, from.Height, System.Drawing.GraphicsUnit.Pixel);
            }
            var bits = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
            var o = new MonoBitmap(bmp.Width, bmp.Height);
            var row = new byte[bmp.Width * 4];
            for (int y = 0; y < bmp.Height; y++)
            {
                Marshal.Copy(new IntPtr(bits.Scan0.ToInt64() + (long)y * bits.Stride), row, 0, row.Length);
                for (int x = 0; x < bmp.Width; x++) if ((row[x * 4] * 11 + row[x * 4 + 1] * 59 + row[x * 4 + 2] * 30) / 100 < 128) o.Pixels[y * bmp.Width + x] = 1;
            }
            bmp.UnlockBits(bits);
            return o;
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or OutOfMemoryException) { return null; } // GDI+ says «out of memory» for a file it does not know
    }

    static int Round(double v) => (int)Math.Round(v);

    static MonoBitmap? Play(IntPtr meta, int w, int h, RECT to)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var info = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var bmp = CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);
        if (bmp == IntPtr.Zero) { DeleteDC(dc); return null; }
        var old = SelectObject(dc, bmp);
        try
        {
            PatBlt(dc, 0, 0, w, h, 0x00FF0062); // white
            PlayEnhMetaFile(dc, meta, ref to); // false when a record is not supported: the rest is drawn
            GdiFlush();
            var o = new MonoBitmap(w, h);
            var row = new byte[w * 4];
            bool any = false;
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(new IntPtr(bits.ToInt64() + (long)y * w * 4), row, 0, row.Length);
                for (int x = 0; x < w; x++)
                    if ((row[x * 4] * 11 + row[x * 4 + 1] * 59 + row[x * 4 + 2] * 30) / 100 < Ink) { o.Pixels[y * w + x] = 1; any = true; }
            }
            return any ? o : null;
        }
        finally { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFO
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant, color;
    }

    [DllImport("gdi32.dll")] static extern IntPtr SetEnhMetaFileBits(uint size, byte[] data);
    [DllImport("gdi32.dll")] static extern uint GetEnhMetaFileHeader(IntPtr meta, uint size, [Out] byte[] header);
    [DllImport("gdi32.dll")] static extern bool PlayEnhMetaFile(IntPtr dc, IntPtr meta, ref RECT to);
    [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr meta);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint rop);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
}
