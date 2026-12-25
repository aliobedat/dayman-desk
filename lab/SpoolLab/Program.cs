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

static partial class Program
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
            case "metafile": Meta(printer); break;
            case "ansi1256": Ansi(printer); break;
            case "html": Html(printer); break;
            case "watch": return Watch.Run(printer, a[2], int.Parse(a[3]));
            case "sniff": return Sniff.Run(a[1], int.Parse(a[2]));
            case "slowprinter": return SlowPrinter.Run(int.Parse(a[1]), int.Parse(a[2]), int.Parse(a[3]));
            case "burst": return SlowPrinter.Burst(printer, int.Parse(a[2]), int.Parse(a[3]), int.Parse(a[4]));
            case "dump": return Dump(printer);
            case "glyphs": foreach (var f in a.Skip(1)) Console.WriteLine($"GLYPHS {f}: " + Spool.Table(f)); return 0;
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

    // The newest job as gzip + base64 in the log, to study it on another machine.
    static int Dump(string printer)
    {
        P.OpenPrinter0(printer, out var h, IntPtr.Zero);
        P.EnumJobs(h, 0, 200, 1, IntPtr.Zero, 0, out uint need, out _);
        if (need == 0) { Console.WriteLine("no job"); return 1; }
        var mem = Marshal.AllocHGlobal((int)need + 4096); P.EnumJobs(h, 0, 200, 1, mem, need + 4096, out _, out uint n);
        var j = (P.JOB_INFO_1)Marshal.PtrToStructure(mem + ((int)n - 1) * Marshal.SizeOf(typeof(P.JOB_INFO_1)), typeof(P.JOB_INFO_1));
        var d = ReadJob(printer, j.JobId, out _);
        using var ms = new MemoryStream(); using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal)) gz.Write(d, 0, d.Length);
        var b64 = Convert.ToBase64String(ms.ToArray());
        Console.WriteLine($"DUMP {j.pDocument} {d.Length}");
        for (int i = 0; i < b64.Length; i += 2000) Console.WriteLine("D64 " + b64.Substring(i, Math.Min(2000, b64.Length - i)));
        Console.WriteLine("DUMPEND");
        return 0;
    }

    // The usual way an RDLC report prints silently: the page is an EMF, played on the printer.
    static void Meta(string printer)
    {
        var ms = new MemoryStream();
        using (var bmp = new Bitmap(10, 10)) using (var g0 = Graphics.FromImage(bmp))
        {
            var hdc = g0.GetHdc();
            using (var mf = new System.Drawing.Imaging.Metafile(ms, hdc, System.Drawing.Imaging.EmfType.EmfPlusDual))
            using (var g = Graphics.FromImage(mf)) { float y = 10; foreach (var s in Receipt) { g.DrawString(s, new Font("Tahoma", 10), Brushes.Black, 10, y); y += 20; } }
            g0.ReleaseHdc(hdc);
        }
        ms.Position = 0;
        using var m = new System.Drawing.Imaging.Metafile(ms);
        using var d = new PrintDocument { DocumentName = "metafile", PrintController = new StandardPrintController() };
        d.PrinterSettings.PrinterName = printer;
        d.PrintPage += (_, e) => e.Graphics.DrawImage(m, 0, 0);
        d.Print();
    }

    // An old VB6 / Delphi POS: ANSI text in code page 1256 with an Arabic-charset font.
    static void Ansi(string printer)
    {
        using var d = new PrintDocument { DocumentName = "ansi1256", PrintController = new StandardPrintController() };
        d.PrinterSettings.PrinterName = printer;
        d.PrintPage += (_, e) =>
        {
            var dc = e.Graphics.GetHdc();
            var f = CreateFontW(50, 0, 0, 0, 400, 0, 0, 0, 178, 0, 0, 0, 0, "Arial");
            var old = P.SelectObject(dc, f); int y = 60;
            foreach (var s in Receipt) { var b = Encoding.GetEncoding(1256).GetBytes(s); P.TextOutA(dc, 30, y, b, b.Length); y += 120; }
            P.SelectObject(dc, old); e.Graphics.ReleaseHdc(dc);
        };
        d.Print();
    }
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFontW(int h, int w, int e, int o, int wt, uint i, uint u, uint s, uint cs, uint op, uint cp, uint q, uint pf, string face);

    // A POS whose receipt is an HTML page in the Internet Explorer control, printed with no dialog.
    static void Html(string printer)
    {
        SetDefaultPrinter(printer);
        using var form = new System.Windows.Forms.Form { ShowInTaskbar = false, WindowState = System.Windows.Forms.FormWindowState.Minimized };
        var w = new System.Windows.Forms.WebBrowser { Dock = System.Windows.Forms.DockStyle.Fill, ScriptErrorsSuppressed = true };
        form.Controls.Add(w);
        var end = new System.Windows.Forms.Timer { Interval = 9000 };
        end.Tick += (_, _) => System.Windows.Forms.Application.Exit();
        w.DocumentCompleted += (_, _) => { w.Print(); end.Start(); };
        w.DocumentText = "<html><head><meta charset='utf-8'><title>html</title></head><body dir='rtl' style='font:12px Tahoma'>" + string.Join("", Receipt.Select(x => "<div>" + x.Replace("   ", "&nbsp;&nbsp; ") + "</div>")) + "</body></html>";
        System.Windows.Forms.Application.Run(form);
    }
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool SetDefaultPrinter(string n);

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

    public static byte[] ReadJob(string printer, uint id, out string err)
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
