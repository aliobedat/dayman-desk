using System.IO;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Printing;
using System.Runtime.InteropServices;
using System.Text;

// Lab only: prints one known receipt in many ways through the real Windows spooler, reads each job back from the
// spooler («name,Job N») and says what can be read of it before the driver turns it into dots.
static class P
{
    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool OpenPrinter(string n, out IntPtr h, ref PRINTER_DEFAULTS d);
    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool OpenPrinter0(string n, out IntPtr h, IntPtr d);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct PRINTER_DEFAULTS { public string pDatatype; public IntPtr pDevMode; public uint DesiredAccess; }
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool ReadPrinter(IntPtr h, byte[] b, int n, out int read);
    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool EnumJobs(IntPtr h, uint first, uint n, uint level, IntPtr p, uint cb, out uint needed, out uint returned);
    [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool SetJob(IntPtr h, uint id, uint level, IntPtr p, uint cmd);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct JOB_INFO_1
    {
        public uint JobId; public string pPrinterName, pMachineName, pUserName, pDocument, pDatatype, pStatus;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        public ushort y, m, dw, d, h, mi, s, ms;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public class DOC_INFO_1 { public string pDocName; public string pOutputFile; public string pDataType; }
    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern int StartDocPrinter(IntPtr h, int level, [In] DOC_INFO_1 di);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool EndDocPrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool StartPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool EndPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] public static extern bool WritePrinter(IntPtr h, byte[] b, int n, out int w);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool TextOutW(IntPtr dc, int x, int y, string s, int n);
    [DllImport("gdi32.dll", CharSet = CharSet.Ansi, SetLastError = true)] public static extern bool TextOutA(IntPtr dc, int x, int y, byte[] s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern int DrawTextW(IntPtr dc, string s, int n, ref RECT r, uint f);
    public struct RECT { public int l, t, r, b; }
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] public static extern uint SetTextAlign(IntPtr dc, uint f);
}

static class Program
{
    static readonly string[] Receipt =
    {
        "مطعم التجربة", "رقم الفاتورة: 10432", "التاريخ 25/12/2026 18:02", "شاورما عربي   2   1.750   3.500",
        "بطاطا كبيرة   1   1.250   1.250", "Pepsi   3   0.500   1.500", "المجموع          6.250 دينار", "نقداً 10.000   الباقي 3.750", "شكراً لزيارتكم",
    };

    [STAThread]
    static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string cmd = a[0], printer = a[1];
        switch (cmd)
        {
            case "gdiplus": PrintDoc(printer, "gdiplus", (g, y, s) => g.DrawString(s, new Font("Tahoma", 10), Brushes.Black, 280, y, new StringFormat(StringFormatFlags.DirectionRightToLeft))); break;
            case "gdiplus-ltr": PrintDoc(printer, "gdiplus-ltr", (g, y, s) => g.DrawString(s, new Font("Arial", 10, FontStyle.Bold), Brushes.Black, 10, y)); break;
            case "textrenderer": PrintDoc(printer, "textrenderer", (g, y, s) => System.Windows.Forms.TextRenderer.DrawText(g, s, new Font("Tahoma", 10), new Point(10, (int)y), Color.Black, System.Windows.Forms.TextFormatFlags.RightToLeft)); break;
            case "textout": PrintDoc(printer, "textout", (g, y, s) => Dc(g, dc => { P.TextOutW(dc, 30, (int)(y * 6), s, s.Length); })); break;
            case "drawtext": PrintDoc(printer, "drawtext", (g, y, s) => Dc(g, dc => { var r = new P.RECT { l = 0, t = (int)(y * 6), r = 1700, b = (int)(y * 6) + 200 }; P.DrawTextW(dc, s, s.Length, ref r, 0x20000 | 2); })); break;
            case "bitmap": PrintDoc(printer, "bitmap", null); break;
            case "wpf": Wpf(printer); break;
            case "raw": Raw(printer); break;
            case "read": return Read(printer, a[2]);
        }
        return 0;
    }

    static void Dc(Graphics g, Action<IntPtr> f)
    {
        var dc = g.GetHdc();
        using var font = new Font("Arial", 40);
        var h = font.ToHfont(); var old = P.SelectObject(dc, h);
        try { f(dc); } finally { P.SelectObject(dc, old); g.ReleaseHdc(dc); }
    }

    static void PrintDoc(string printer, string name, Action<Graphics, float, string> line)
    {
        using var d = new PrintDocument { DocumentName = name, PrintController = new StandardPrintController() };
        d.PrinterSettings.PrinterName = printer;
        if (!d.PrinterSettings.IsValid) throw new Exception("printer not valid: " + printer);
        d.PrintPage += (_, e) =>
        {
            float y = 10;
            if (line == null)
            {
                using var b = new Bitmap(576, 480);
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); foreach (var s in Receipt) { g.DrawString(s, new Font("Tahoma", 16), Brushes.Black, 10, y); y += 45; } }
                e.Graphics.DrawImage(b, 0, 0);
                return;
            }
            foreach (var s in Receipt) { line(e.Graphics, y, s); y += 20; }
        };
        d.Print();
    }

    static void Wpf(string printer)
    {
        var q = new System.Printing.LocalPrintServer().GetPrintQueue(printer);
        var w = System.Printing.PrintQueue.CreateXpsDocumentWriter(q);
        var p = new System.Windows.Controls.StackPanel { FlowDirection = System.Windows.FlowDirection.RightToLeft, Width = 280 };
        foreach (var s in Receipt) p.Children.Add(new System.Windows.Controls.TextBlock { Text = s, FontSize = 13, FontFamily = new System.Windows.Media.FontFamily("Tahoma") });
        p.Measure(new System.Windows.Size(280, 1000)); p.Arrange(new System.Windows.Rect(0, 0, 280, 1000)); p.UpdateLayout();
        w.Write(p);
    }

    static void Raw(string printer)
    {
        var ms = new MemoryStream();
        void B(params byte[] x) => ms.Write(x, 0, x.Length);
        B(0x1b, 0x40, 0x1b, 0x74, 0x16);
        var enc = Encoding.GetEncoding(864);
        foreach (var s in Receipt) { var b = enc.GetBytes(s); B(b); B(0x0a); }
        B(0x1d, 0x56, 0x42, 0x00);
        var data = ms.ToArray();
        if (!P.OpenPrinter0(printer, out var h, IntPtr.Zero)) throw new Win32Exception();
        P.StartDocPrinter(h, 1, new P.DOC_INFO_1 { pDocName = "raw", pDataType = "RAW" });
        P.StartPagePrinter(h); P.WritePrinter(h, data, data.Length, out _); P.EndPagePrinter(h); P.EndDocPrinter(h); P.ClosePrinter(h);
    }

    static int Read(string printer, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var def = new P.PRINTER_DEFAULTS { DesiredAccess = 0x000F000C }; // PRINTER_ALL_ACCESS
        if (!P.OpenPrinter(printer, out var h, ref def)) { Console.WriteLine("open: " + new Win32Exception().Message); return 1; }
        P.EnumJobs(h, 0, 100, 1, IntPtr.Zero, 0, out uint need, out _);
        var mem = Marshal.AllocHGlobal((int)Math.Max(need, 16));
        P.EnumJobs(h, 0, 100, 1, mem, need, out _, out uint n);
        Console.WriteLine($"## {printer}: {n} jobs");
        int size = Marshal.SizeOf(typeof(P.JOB_INFO_1));
        for (int i = 0; i < n; i++)
        {
            var j = (P.JOB_INFO_1)Marshal.PtrToStructure(mem + i * size, typeof(P.JOB_INFO_1));
            Console.WriteLine($"job {j.JobId} doc «{j.pDocument}» type {j.pDatatype} status 0x{j.Status:x} pages {j.TotalPages}/{j.PagesPrinted}");
            var data = ReadJob(printer, j.JobId, out var err);
            if (data == null) { Console.WriteLine("  read failed: " + err); continue; }
            File.WriteAllBytes(Path.Combine(outDir, $"{j.pDocument}.spl".Replace('/', '_').Replace('\\', '_').Replace(':', '_')), data);
            Console.WriteLine($"  {data.Length} bytes, head {BitConverter.ToString(data, 0, Math.Min(24, data.Length))}");
            try { Spool.Describe(data); } catch (Exception ex) { Console.WriteLine("  parse: " + ex); }
        }
        P.ClosePrinter(h);
        return 0;
    }

    static byte[] ReadJob(string printer, uint id, out string err)
    {
        err = null;
        if (!P.OpenPrinter0($"{printer},Job {id}", out var h, IntPtr.Zero)) { err = "open job: " + new Win32Exception().Message; return null; }
        var ms = new MemoryStream(); var buf = new byte[65536];
        while (true)
        {
            if (!P.ReadPrinter(h, buf, buf.Length, out int r)) { err = "read: " + new Win32Exception().Message; break; }
            if (r == 0) break;
            ms.Write(buf, 0, r);
        }
        P.ClosePrinter(h);
        return ms.Length > 0 ? ms.ToArray() : null;
    }
}
