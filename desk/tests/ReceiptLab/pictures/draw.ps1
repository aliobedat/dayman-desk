# Paints the papers of ReceiptLab -draw with Windows itself (GDI, as most POS programs do) and its own fonts, one bit per dot.
#   powershell -File draw.ps1 DIR
param([string]$Dir)
Add-Type -ReferencedAssemblies System.Drawing, System.Web.Extensions -TypeDefinition @'
using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Imaging; using System.Drawing.Text; using System.IO; using System.Linq; using System.Runtime.InteropServices; using System.Text; using System.Web.Script.Serialization;
public static class Paint
{
    static bool Arabic(string t) { return t.Any(c => c >= '\u0590' && c <= '\u08ff'); }
    public static void Run(string dir)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        string[] fonts = new[] { "Tahoma", "Arial", "Segoe UI", "Courier New", "Times New Roman", "Microsoft Sans Serif", "Simplified Arabic", "Calibri" }.Where(f => { using (var x = new Font(f, 10)) return x.Name == f; }).ToArray();
        Console.WriteLine("fonts: " + string.Join(", ", fonts));
        foreach (var line in File.ReadLines(Path.Combine(dir, "papers.jsonl")))
        {
            var p = (Dictionary<string, object>)json.DeserializeObject(line);
            int shop = Convert.ToInt32(p["shop"]), w = Convert.ToInt32(p["w"]);
            var r = new Random(shop * 31 + 7);
            string name = fonts[r.Next(fonts.Length)];
            bool bold = r.Next(5) == 0, smooth = r.Next(3) == 0;
            float size = new[] { 0.85f, 0.95f, 1f, 1.08f }[r.Next(4)];
            int width = w <= 32 ? 384 : 576;
            float col = (width - 12f) / w, h0 = col / 0.6f * 0.92f * size;
            var rows = ((object[])p["rows"]).Cast<Dictionary<string, object>>().ToList();
            using (var bmp = new Bitmap(width, (int)(rows.Sum(q => 1.45 * h0 * Convert.ToDouble(q["s"])) + 60), PixelFormat.Format24bppRgb))
            {
                float y = 10;
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.TextRenderingHint = smooth ? TextRenderingHint.AntiAliasGridFit : TextRenderingHint.SingleBitPerPixelGridFit;
                    foreach (var row in rows)
                    {
                        float h = h0 * Convert.ToSingle(row["s"]);
                        var cells = ((object[])row["c"]).Cast<object[]>().ToList();
                        if (cells.Count == 0) { y += 0.6f * h; continue; }
                        foreach (var c in cells)
                        {
                            string text = (string)c[0];
                            float at = Convert.ToSingle(c[1]) * col, box = Convert.ToSingle(c[2]) * col, s = h;
                            int al = Convert.ToInt32(c[3]);
                            using (var f = new StringFormat(StringFormat.GenericTypographic))
                            {
                                f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip;
                                if (Arabic(text)) f.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
                                Font font = null;
                                float n = 0;
                                for (int k = 0; k < 3; k++)
                                {
                                    if (font != null) font.Dispose();
                                    font = new Font(name, Math.Max(9, s), (bool)row["b"] || bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                                    n = g.MeasureString(text, font, 10000, f).Width;
                                    float room = cells.Count > 1 ? box : width - 12;
                                    if (al == 1 && cells.Count == 1 ? n <= width - 12 : n <= room * 1.02f) break;
                                    s *= Math.Max(0.5f, room / n);
                                }
                                float x = 6 + at + (al == 1 ? (box - n) / 2 : al == 2 ? box - n : 0);
                                if ((bool)p["rtl"]) x = width - x - n;
                                g.DrawString(text, font, Brushes.Black, Arabic(text) ? x + n : x, y + (h - s), f);
                                font.Dispose();
                            }
                        }
                        y += 1.42f * h;
                    }
                }
                int high = Math.Min(bmp.Height, (int)y + 20), stride = (width + 7) / 8;
                var d = bmp.LockBits(new Rectangle(0, 0, width, bmp.Height), ImageLockMode.ReadOnly, bmp.PixelFormat);
                var line1 = new byte[d.Stride];
                using (var o = File.Create(Path.Combine(dir, p["id"] + ".pbm")))
                {
                    var head = Encoding.ASCII.GetBytes("P4\n" + width + " " + high + "\n");
                    o.Write(head, 0, head.Length);
                    for (int i = 0; i < high; i++)
                    {
                        Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)i * d.Stride), line1, 0, d.Stride);
                        var bits = new byte[stride];
                        for (int x = 0; x < width; x++) if (line1[x * 3 + 1] < 128) bits[x >> 3] |= (byte)(128 >> (x & 7));
                        o.Write(bits, 0, stride);
                    }
                }
                bmp.UnlockBits(d);
            }
        }
    }
}
'@
[Paint]::Run($Dir)
