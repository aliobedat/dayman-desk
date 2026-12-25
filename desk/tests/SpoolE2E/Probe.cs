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
    /// Args: "hold". Can a slip that is still empty keep its place after its receipt: does it get the printer before the next
    /// paper, and what happens to that paper? Three ways: open and empty, a printer command written, linked to its receipt
    /// (JOB_INFO_3); and with the slip taken back in the end.
    /// </summary>
    static int Hold()
    {
        const string till = "E2E HOLD", bytes = "E2E HOLD RAW";
        Ps($"Add-PrinterDriver -Name '{V4}'");
        var paper = new FakePrinter(9173, 60_000);
        AddPrinter(till, V4, 9173);
        FakePrinter? rawPaper = null;
        if (Ps($"Add-PrinterDriver -Name '{TextDriver}'") == 0) { rawPaper = new FakePrinter(9174, 1500); AddPrinter(bytes, TextDriver, 9174); }
        var text = Lines(Shops.English(1001, DateTime.Now).Lines());
        foreach (bool drawn in new[] { false, true })
            foreach (string way in new[] { "empty", "command", "linked", "linked while it prints" })
                foreach (bool back in new[] { false, true })
                {
                    if (drawn ? way == "command" : rawPaper == null) continue;
                    string printer = drawn ? till : bytes;
                    string name = $"{(drawn ? "drawn" : "bytes")}, {way}{(back ? ", taken back" : "")}";
                    Documents(printer);
                    _log.Clear();
                    _queue.Clear();
                    double nextBegan = 0, slipBegan = 0, first = 0;
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    using (Watch(printer))
                    {
                        void Doc(string n) { if (drawn) { using var d = new OpenDocument(printer, n); d.Page(); } else Raw(printer, n, text); }
                        Doc("P1"); Doc("P2");
                        var h = SpoolNative.Open(printer);
                        using var open = drawn ? new OpenDocument(printer, "SLIP") : null;
                        var r = drawn ? IntPtr.Zero : SpoolNative.Open(printer);
                        if (!drawn) SpoolNative.StartRaw(r, "SLIP");
                        if (way == "command") SpoolNative.WriteRaw(r, new byte[] { 27, 64 });
                        Doc("P3"); Doc("P4");
                        var jobs = Jobs(printer);
                        uint slip = jobs.First(j => j.Document == "SLIP").Id, receipt = jobs.First(j => j.Document == "P2").Id;
                        if (way == "linked while it prints") Until(20, () => Jobs(printer).FirstOrDefault(j => j.Id == receipt) is not { } p2 || p2.Has(SpoolNative.Printing));
                        if (way.StartsWith("linked"))
                        {
                            var link = new JOB_INFO_3 { JobId = receipt, NextJobId = slip };
                            Say($"        link {receipt} to {slip}: {(SetJob3(h, receipt, 3, ref link, 0) ? "ok" : "error " + Marshal.GetLastWin32Error())}");
                        }
                        // Until a second and a half after the receipt is gone.
                        while (clock.ElapsedMilliseconds < 25_000 && (first == 0 || clock.ElapsedMilliseconds < first + 1500))
                        {
                            var now = Jobs(printer);
                            double t = clock.Elapsed.TotalMilliseconds;
                            var p2 = now.FirstOrDefault(j => j.Id == receipt);
                            if (first == 0 && (p2 == null || p2.Finished)) first = t;
                            if (slipBegan == 0 && now.FirstOrDefault(j => j.Id == slip) is { } s && s.Has(SpoolNative.Printing)) slipBegan = t;
                            if (nextBegan == 0 && (now.FirstOrDefault(j => j.Document == "P3") is not { } p3 || p3.Has(SpoolNative.Printing) || p3.Finished)) nextBegan = t;
                            Thread.Sleep(3);
                        }
                        if (back) SpoolNative.Delete(h, slip);
                        else if (drawn) open!.Page(); else SpoolNative.WriteRaw(r, text);
                        if (drawn) open!.Dispose(); else { SpoolNative.EndRaw(r); SpoolNative.Close(r); }
                        bool empty = Until(40, () => Jobs(printer).Count == 0);
                        SpoolNative.Close(h);
                        if (!empty) { Say("        STUCK: " + string.Join(", ", Jobs(printer).Select(j => $"{j.Document} 0x{j.Status:x}"))); Ps($"Get-PrintJob -PrinterName '{printer}' | Remove-PrintJob"); Ps("Restart-Service Spooler -Force"); Thread.Sleep(2000); }
                    }
                    Logged(back ? 4 : 5, () => Documents(printer));
                    string At(double t) => t == 0 ? "never" : $"{t - first:0} ms";
                    Say($"HOLD {name}: {string.Join(" ", _log.Select(l => l.Split(' ')[0]))} | after its receipt left: slip on the printer {At(slipBegan)}, next paper {At(nextBegan)}");
                }
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct JOB_INFO_3 { public uint JobId, NextJobId, Reserved; }
    [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true)] static extern bool SetJob3(IntPtr h, uint id, uint level, ref JOB_INFO_3 info, uint command);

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
