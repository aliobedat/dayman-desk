using System.Runtime.InteropServices;
using DaymanDesk.App;

namespace DaymanDesk.E2E;

/// <summary>
/// Args: "probe". What Windows itself does, without Desk, when the printer becomes free while a newer document is still being
/// written and older ones wait: the cause of slips under another receipt, made to happen every time.
/// </summary>
static partial class Program
{
    static int Probe()
    {
        const string till = "E2E PROBE", bytes = "E2E PROBE RAW";
        _server = new FakeServer(8199);
        var paper = new FakePrinter(9171, 30_000);
        Ps($"Add-PrinterDriver -Name '{V4}'");
        AddPrinter(till, V4, 9171);
        FakePrinter? rawPaper = null;
        if (Ps($"Add-PrinterDriver -Name '{TextDriver}'") == 0) { rawPaper = new FakePrinter(9172, 1500); AddPrinter(bytes, TextDriver, 9172); }
        const uint queued = 1; // PRINTER_ATTRIBUTE_QUEUED: «start printing after the last page is spooled»
        foreach (var (name, printer, sheet, drawn, page, after) in new[]
        {
            ("drawn, its page written", till, paper, true, true, false), ("drawn, still empty", till, paper, true, false, false),
            ("drawn, its page written, «after the last page»", till, paper, true, true, true), ("drawn, still empty, «after the last page»", till, paper, true, false, true),
            ("bytes, written", bytes, rawPaper, false, true, false), ("bytes, still empty", bytes, rawPaper, false, false, false),
        })
        {
            if (sheet == null) { Say($"SKIP {name}: no text driver on this Windows"); continue; }
            var h = SpoolNative.Open(printer);
            uint a = SpoolNative.Attributes(h);
            SpoolNative.SetAttributes(h, after ? a | queued : a & ~queued);
            Say($"== {name} (attributes 0x{SpoolNative.Attributes(h):x})");
            SpoolNative.Close(h);
            for (int round = 0; round < 3; round++)
            {
                Documents(printer);
                _log.Clear();
                _queue.Clear();
                using (Watch(printer))
                {
                    var text = Lines(Shops.English(1001, DateTime.Now).Lines());
                    for (int i = 1; i <= 3; i++) if (drawn) using (var d = new OpenDocument(printer, "P" + i)) d.Page(); else Raw(printer, "P" + i, text);
                    // The fourth: open from now until the first one left the printer and a second more.
                    using var last = drawn ? new OpenDocument(printer, "P4") : null;
                    var r = drawn ? IntPtr.Zero : SpoolNative.Open(printer);
                    if (!drawn) SpoolNative.StartRaw(r, "P4");
                    if (page) { if (drawn) last!.Page(); else SpoolNative.WriteRaw(r, text); }
                    Until(20, () => Jobs(printer).Count(j => !j.Finished) <= 3);
                    Thread.Sleep(1000);
                    if (!page) { if (drawn) last!.Page(); else SpoolNative.WriteRaw(r, text); }
                    if (drawn) last!.Dispose(); else { SpoolNative.EndRaw(r); SpoolNative.Close(r); }
                    Until(60, () => Jobs(printer).Count == 0);
                }
                Logged(4, () => Documents(printer));
                string order = string.Join(" ", _log.Select(l => l.Split(' ')[0]));
                Say($"RESULT {name}: {order} {(order == "P1 P2 P3 P4" ? "in order" : "OUT OF ORDER")}");
                if (round == 0 && order != "P1 P2 P3 P4") foreach (var l in _queue) Say("        queue " + l);
            }
        }
        return 0;
    }

    /// <summary>
    /// Args: "hold". How a slip can wait after its receipt without ever coming out in a wrong place. Open and empty it never gets
    /// the printer, and linked to its receipt (JOB_INFO_3) Windows threw a drawn receipt away (measured 26 Dec 2026, on all three).
    /// Here: paused while it is written and after, and let go while its receipt waits, while it prints, or never.
    /// </summary>
    static int Hold()
    {
        const string till = "E2E HOLD", bytes = "E2E HOLD RAW";
        const uint pause = 1, resume = 2;
        Ps($"Add-PrinterDriver -Name '{V4}'");
        var paper = new FakePrinter(9173, 60_000);
        AddPrinter(till, V4, 9173);
        FakePrinter? rawPaper = null;
        if (Ps($"Add-PrinterDriver -Name '{TextDriver}'") == 0) { rawPaper = new FakePrinter(9174, 1500); AddPrinter(bytes, TextDriver, 9174); }
        var text = Lines(Shops.English(1001, DateTime.Now).Lines());
        int bad = 0;
        foreach (bool drawn in new[] { false, true })
            foreach (string go in new[] { "while its receipt waits", "while its receipt prints", "never" })
                for (int round = 0; round < 3; round++)
                {
                    if (!drawn && rawPaper == null) continue;
                    string printer = drawn ? till : bytes, name = $"{(drawn ? "drawn" : "bytes")}, let go {go}";
                    Documents(printer);
                    _log.Clear();
                    _queue.Clear();
                    double left = 0, next = 0, asked = 0;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    using (Watch(printer))
                    {
                        void Doc(string n) { if (drawn) { using var d = new OpenDocument(printer, n); d.Page(); } else Raw(printer, n, text); }
                        var h = SpoolNative.Open(printer);
                        Doc("P1"); Doc("P2");
                        uint slip;
                        if (drawn)
                        {
                            using var d = new OpenDocument(printer, "SLIP");
                            slip = Jobs(printer).First(j => j.Document == "SLIP").Id;
                            Check(name + ": paused", SetJobState(h, slip, 0, IntPtr.Zero, pause));
                            d.Page();
                        }
                        else
                        {
                            var r = SpoolNative.Open(printer);
                            slip = SpoolNative.StartRaw(r, "SLIP");
                            Check(name + ": paused", SetJobState(h, slip, 0, IntPtr.Zero, pause));
                            SpoolNative.WriteRaw(r, text);
                            SpoolNative.EndRaw(r);
                            SpoolNative.Close(r);
                        }
                        Doc("P3"); Doc("P4");
                        uint receipt = Jobs(printer).FirstOrDefault(j => j.Document == "P2")?.Id ?? 0;
                        if (go == "while its receipt prints") Until(20, () => !(Jobs(printer).FirstOrDefault(j => j.Id == receipt) is { } p && !p.Has(SpoolNative.Printing) && !p.Finished));
                        if (go != "never")
                        {
                            var timer = System.Diagnostics.Stopwatch.StartNew();
                            SetJobState(h, slip, 0, IntPtr.Zero, resume);
                            asked = timer.Elapsed.TotalMilliseconds;
                        }
                        while (clock.ElapsedMilliseconds < 25_000 && (left == 0 || clock.ElapsedMilliseconds < left + 1500))
                        {
                            var now = Jobs(printer);
                            double t = clock.Elapsed.TotalMilliseconds;
                            if (left == 0 && (now.FirstOrDefault(j => j.Id == receipt) is not { } p2 || p2.Finished)) left = t;
                            if (next == 0 && (now.FirstOrDefault(j => j.Document == "P3") is not { } p3 || p3.Has(SpoolNative.Printing) || p3.Finished)) next = t;
                            Thread.Sleep(3);
                        }
                        if (go == "never") SpoolNative.Delete(h, slip);
                        if (!Until(40, () => Jobs(printer).Count == 0)) Say("        STUCK: " + string.Join(", ", Jobs(printer).Select(j => $"{j.Document} 0x{j.Status:x}")));
                        SpoolNative.Close(h);
                    }
                    Logged(go == "never" ? 4 : 5, () => Documents(printer));
                    string order = string.Join(" ", _log.Select(l => l.Split(' ')[0]));
                    bool right = order == (go == "never" ? "P1 P2 P3 P4" : "P1 P2 SLIP P3 P4");
                    if (!right) bad++;
                    Say($"HOLD {name}: {order} {(right ? "right" : "WRONG")} | the next paper {next - left:0} ms after the receipt, letting go took {asked:0.0} ms");
                    if (!right) foreach (var l in _queue) Say("        queue " + l);
                }
        return bad == 0 ? 0 : 1;
    }

    [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true)] static extern bool SetJobState(IntPtr h, uint id, uint level, IntPtr info, uint command);

    static List<SpoolNative.Job> Jobs(string printer)
    {
        var h = SpoolNative.Open(printer);
        try { return SpoolNative.Jobs(h); }
        finally { SpoolNative.Close(h); }
    }

    /// <summary>A drawn document that stays open until it is disposed.</summary>
    sealed class OpenDocument : IDisposable
    {
        IntPtr _dc;
        public OpenDocument(string printer, string name)
        {
            _dc = CreateDC("WINSPOOL", printer, null, IntPtr.Zero);
            var info = new DOCINFO { cbSize = Marshal.SizeOf<DOCINFO>(), lpszDocName = name };
            if (_dc == IntPtr.Zero || StartDoc(_dc, ref info) <= 0) throw new InvalidOperationException("StartDoc " + Marshal.GetLastWin32Error());
        }

        public void Page()
        {
            StartPage(_dc);
            for (int y = 0; y < 14; y++) TextOut(_dc, 100, 100 + y * 120, "CORNER GRILL HOUSE 1234567890", 29);
            EndPage(_dc);
        }

        public void Dispose()
        {
            if (_dc == IntPtr.Zero) return;
            EndDoc(_dc);
            DeleteDC(_dc);
            _dc = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DOCINFO { public int cbSize; public string lpszDocName; public string? lpszOutput; public string? lpszDatatype; public uint fwType; }
    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateDC(string driver, string device, string? port, IntPtr mode);
    [DllImport("gdi32.dll", EntryPoint = "StartDocW", CharSet = CharSet.Unicode, SetLastError = true)] static extern int StartDoc(IntPtr dc, ref DOCINFO info);
    [DllImport("gdi32.dll")] static extern int StartPage(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int EndPage(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int EndDoc(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll", EntryPoint = "TextOutW", CharSet = CharSet.Unicode)] static extern bool TextOut(IntPtr dc, int x, int y, string s, int n);
}
