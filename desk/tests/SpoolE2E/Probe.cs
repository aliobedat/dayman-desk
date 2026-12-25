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
