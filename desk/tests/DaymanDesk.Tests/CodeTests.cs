using System.IO.Compression;
using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>Desk 3: QR codes and barcodes are read, not only seen; and pictures inside an XPS page. Every code here is invented.</summary>
public static class CodeTests
{
    static readonly DateTime Now = new(2026, 12, 25, 18, 5, 0);

    static MonoBitmap Picture(bool[,] qr, int dot, int left = 40, int top = 30, int width = 576, int height = 0)
    {
        int n = qr.GetLength(0);
        var m = new MonoBitmap(width, height > 0 ? height : n * dot + 2 * top);
        for (int y = 0; y < n * dot; y++) for (int x = 0; x < n * dot; x++) if (qr[x / dot, y / dot]) m.Pixels[(top + y) * width + left + x] = 1;
        return m;
    }

    static string Tax(string seller, string number, string time, string total, string tax)
    {
        var b = new List<byte>();
        foreach (var (tag, value) in new[] { (1, seller), (2, number), (3, time), (4, total), (5, tax) }) { var v = Encoding.UTF8.GetBytes(value); b.Add((byte)tag); b.Add((byte)v.Length); b.AddRange(v); }
        return Convert.ToBase64String(b.ToArray());
    }

    static readonly string Zatca = Tax("مؤسسة الواحة", "310122393500003", "2026-12-25T15:00:00Z", "57.50", "7.50");

    public static void TestQrInAPictureIsRead()
    {
        foreach (int length in new[] { 5, 40, 120, 300, 600 })
            foreach (int dot in new[] { 2, 3, 5 })
            {
                string text = "https://e.example/?t=" + new string('7', length);
                var qr = QrCode.Encode(Encoding.UTF8.GetBytes(text));
                if (qr.GetLength(0) * dot > 520) continue;
                var found = CodeReader.InPicture(Picture(qr, dot));
                Assert.Equal(1, found.Count, $"{length} letters, {dot} dots");
                Assert.Equal(text, found[0].Text, $"{length} letters, {dot} dots");
                Assert.True(Math.Abs(found[0].Left - 40) <= 1 && Math.Abs(found[0].Bottom - 30 - qr.GetLength(0) * dot) <= 2, "its place");
            }
        Assert.Equal(0, CodeReader.InPicture(new MonoBitmap(576, 300)).Count, "white paper");
    }

    public static void TestQrWithALogoOverIt()
    {
        var qr = QrCode.Encode(Encoding.UTF8.GetBytes(Zatca));
        int n = qr.GetLength(0);
        for (int y = n / 2 - 2; y <= n / 2 + 2; y++) for (int x = n / 2 - 2; x <= n / 2 + 2; x++) qr[x, y] = true;
        Assert.Equal(Zatca, CodeReader.InPicture(Picture(qr, 4)).Single().Text, "repaired");
        // Too much is gone: it says nothing, never something else.
        for (int y = 9; y < n; y++) for (int x = 9; x < n - 9; x++) qr[x, y] = true;
        Assert.True(CodeReader.InPicture(Picture(qr, 4)).All(f => f.Text == null), "ruined");
    }

    /// <summary>Code 128 (set B) as widths of bars and spaces.</summary>
    static List<int> Bars128(string s)
    {
        var table = (string)typeof(CodeReader).GetField("Widths128", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        var v = new List<int> { 104 };
        v.AddRange(s.Select(c => c - 32));
        v.Add((104 + s.Select((c, i) => (i + 1) * (c - 32)).Sum()) % 103);
        return v.SelectMany(c => table.Substring(c * 6, 6).Select(w => w - '0')).Concat(new[] { 2, 3, 3, 1, 1, 1, 2 }).ToList();
    }

    public static void TestBarcodeInAPictureIsRead()
    {
        var m = new MonoBitmap(576, 100);
        int x = 30;
        bool dark = true;
        foreach (int w in Bars128("INV-004417"))
        {
            if (dark) for (int y = 20; y < 70; y++) for (int i = 0; i < 2 * w; i++) m.Pixels[y * 576 + x + i] = 1;
            x += 2 * w;
            dark = !dark;
        }
        var f = CodeReader.InPicture(m).Single();
        Assert.Equal("INV-004417", f.Text, "code 128");
        Assert.True(!f.Qr && f.Top <= 21 && f.Bottom >= 68, "its place");
        m.Pixels[45 * 576 + 41] ^= 1; // one row is damaged, the others say the same
        Assert.Equal("INV-004417", CodeReader.InPicture(m).Single().Text, "code 128 with a speck");
    }

    public static void TestCodesOfAnEscPosJob()
    {
        var job = new List<byte>();
        void Say(string s) => job.AddRange(Encoding.ASCII.GetBytes(s));
        Say("CORNER DELI\nReceipt 5519\n25/12/2026 18:00\nCoffee 57.50\nAmount 57.50\n");
        var data = Encoding.ASCII.GetBytes(Zatca);
        job.AddRange(new byte[] { 0x1D, (byte)'(', (byte)'k', (byte)((data.Length + 3) & 255), (byte)((data.Length + 3) >> 8), 49, 80, 48 });
        job.AddRange(data);
        job.AddRange(new byte[] { 0x1D, (byte)'(', (byte)'k', 3, 0, 49, 81, 48 });
        job.AddRange(new byte[] { 0x1D, (byte)'k', 73, 8, (byte)'{', (byte)'B' }); Say("005519");
        job.AddRange(new byte[] { 0x1D, (byte)'k', 4 }); Say("ABC-12\0");
        Say("\nThank you\n");
        var a = ReceiptAnalyzer.Analyze(job.ToArray());
        Assert.Equal(Zatca + "|005519|ABC-12", string.Join("|", a.Codes), "the codes");
        Assert.True(a.Lines.All(l => !l.Contains("ABC-12")), "they are no text");
        var r = SmartReader.Read(EscPosText.ToPage(a.Lines, a.Codes), new ReaderMemory(), Now);
        Assert.True(r.Certain && r.Total == 57.50m && r.InvoiceNo == "5519", $"{r.Total} {r.TotalWhy} {r.InvoiceNo}");
    }

    /// <summary>A code is no sale: a payment QR on a bill to come, a link with an amount on an advertisement, a code of another sale.</summary>
    public static void TestACodeAloneIsNoSale()
    {
        ReadResult Read(string code, params string[] lines) => SmartReader.Read(new ReceiptPage(ReceiptPage.FromLines(lines).Runs, "emf", true, 0, new[] { code }), new ReaderMemory(), Now);
        Assert.True(!Read("https://pay.example/q?no=88&amount=50.00", "CORNER DELI", "Follow us", "50.00").Certain, "an advertisement");
        Assert.True(!Read(Zatca, "CORNER DELI", "57.50").Certain, "a tax code and a bare amount");
        Assert.True(!Read("https://pay.example/q?no=88&amount=12.00", "CORNER DELI", "PRO FORMA", "Bill No 88", "25/12/2026 18:00", "Soup 2 5.25 10.50", "Tea 1 1.50 1.50", "Total 12.00").Certain, "a bill before the payment");
        Assert.True(!Read(Zatca, "CORNER DELI", "Refund", "Receipt 88", "25/12/2026 18:00", "Coffee 57.50", "Total 57.50").Certain, "a refund");
        Assert.True(!Read(Zatca, "CORNER DELI", "Receipt 88", "25/12/2026 18:00", "Coffee 47.50", "Amount 47.50").Certain, "a code of another sale");
    }

    // ---------------------------------------------------------------- a picture in an XPS page

    static byte[] Png(MonoBitmap m, bool color)
    {
        var raw = new MemoryStream();
        for (int y = 0; y < m.Height; y++)
        {
            raw.WriteByte((byte)(color && y % 2 == 1 ? 1 : 0)); // every other row against its left neighbour
            if (color)
                for (int x = 0; x < m.Width; x++)
                {
                    int v = m[x, y] ? 20 : 250, left = y % 2 == 1 && x > 0 ? m[x - 1, y] ? 20 : 250 : 0;
                    for (int i = 0; i < 3; i++) raw.WriteByte((byte)(v - left));
                }
            else
                for (int x = 0; x < m.Width; x += 8) { int b = 0; for (int i = 0; i < 8; i++) if (x + i >= m.Width || !m[x + i, y]) b |= 128 >> i; raw.WriteByte((byte)b); }
        }
        var packed = new MemoryStream();
        packed.WriteByte(0x78); packed.WriteByte(1);
        using (var z = new DeflateStream(packed, CompressionLevel.Fastest, true)) z.Write(raw.ToArray());
        packed.Write(new byte[4]);
        var o = new MemoryStream();
        void U(int v) { foreach (int s in new[] { 24, 16, 8, 0 }) o.WriteByte((byte)(v >> s)); }
        void Part(string kind, byte[] data) { U(data.Length); o.Write(Encoding.ASCII.GetBytes(kind)); o.Write(data); U(0); }
        o.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
        Part("IHDR", new byte[] { 0, 0, (byte)(m.Width >> 8), (byte)m.Width, 0, 0, (byte)(m.Height >> 8), (byte)m.Height, (byte)(color ? 8 : 1), (byte)(color ? 2 : 0), 0, 0, 0 });
        Part("IDAT", packed.ToArray());
        Part("IEND", Array.Empty<byte>());
        return o.ToArray();
    }

    static byte[] Xps(params (byte[] File, string Port, string More)[] pictures)
    {
        const string ns = "xmlns=\"http://schemas.microsoft.com/xps/2005/06\"";
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] b) { using var s = z.CreateEntry(name).Open(); s.Write(b); }
            var page = new StringBuilder();
            for (int i = 0; i < pictures.Length; i++)
            {
                Add($"D/1/R/{i}.png", pictures[i].File);
                var p = pictures[i].Port.Split(',').Select(int.Parse).ToArray();
                page.Append($"<Path Data=\"M {p[0]},{p[1]} L {p[0] + p[2]},{p[1]} {p[0] + p[2]},{p[1] + p[3]} {p[0]},{p[1] + p[3]} z\"><Path.Fill><ImageBrush ImageSource=\"../R/{i}.png\" ViewboxUnits=\"Absolute\" ViewportUnits=\"Absolute\" Viewport=\"{pictures[i].Port}\" {pictures[i].More}/></Path.Fill></Path>");
            }
            Add("D/1/Pages/1.fpage", Encoding.UTF8.GetBytes($"<FixedPage Width=\"300\" Height=\"900\" {ns}>{page}</FixedPage>"));
        }
        return m.ToArray();
    }

    sealed class Blank : IGlyphMap { public char? CharOf(SpoolFont font, ushort glyph) => null; }

    public static void TestPicturesOfAnXpsPage()
    {
        // The receipt sent in two bands, as many programs do; the QR lies across both.
        var whole = Picture(QrCode.Encode(Encoding.UTF8.GetBytes(Zatca)), 6);
        int cut = 100;
        foreach (bool color in new[] { false, true })
        {
            byte[] top = Png(whole.Rows(0, cut), color), rest = Png(whole.Rows(cut, whole.Height - cut), color);
            Assert.True(PagePictures.Png(top)!.Pixels.SequenceEqual(whole.Rows(0, cut).Pixels), "png " + color);
            var c = SpoolReader.Read(Xps((top, "0,0,288,50", "Viewbox=\"0,0,576,100\""), (rest, $"0,50,288,{(whole.Height - cut) / 2}", "Viewbox=\"0,0,576,300\"")), new Blank());
            Assert.True(c.Kind == SpoolKind.Picture && c.Pictures == 2 && c.Files.Count == 2, c.Why);
            var drawn = PagePictures.Draw(c.Files, c.Outlines, null)!;
            Assert.Equal(576, drawn.Width, "its own dots");
            Assert.Equal(Zatca, CodeReader.InPicture(drawn).Single().Text, "the code across two pictures");
        }
        // A part of a picture is not guessed, and a file we cannot read leaves the whole page unread.
        var some = SpoolReader.Read(Xps((Png(whole, false), "0,0,288,150", "Viewbox=\"0,40,576,300\"")), new Blank());
        Assert.True(some.Pictures == 1 && some.Files.Count == 0, "a part of a picture");
        Assert.True(PagePictures.Draw(new[] { new PagePicture(Png(whole, false), 0, 0, 288, 150), new PagePicture(new byte[] { 0xFF, 0xD8, 0, 1 }, 0, 150, 288, 150) }, Array.Empty<GlyphOutline>(), null) == null, "a jpeg without a decoder");
        var cutFile = Png(whole, true);
        foreach (int n in new[] { 0, 10, 40, cutFile.Length / 2 }) Assert.True(PagePictures.Png(cutFile.Take(n).ToArray()) == null, "a file cut at " + n);
    }
}
