using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DaymanDesk.App;

namespace DaymanDesk.E2E;

/// <summary>
/// Args: the path of DaymanDesk.exe, and "real" when it holds the real spool reader and SmartReader (drawn receipts are then
/// printed too). Exit 0 when every check passed.
/// </summary>
static partial class Program
{
    const string Slow = "E2E SLOW", Direct = "E2E DIRECT", New = "E2E NEW", V3 = "E2E V3", V4 = "E2E V4";
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DaymanDesk");
    static string _exe = "";
    static bool _real;
    static int _failed, _passed;
    static FakeServer _server = null!;
    static int _invoice = 1000;

    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (Environment.GetEnvironmentVariable("CI") != "true") { Console.WriteLine("CI only"); return 2; }
        if (args[0] == "setup") return SetupRun(Path.GetFullPath(args[1]));
        if (args[0] == "doctor") return DoctorRun(Path.GetFullPath(args[1]));
        _exe = Path.GetFullPath(args[0]);
        _real = args.Contains("real");
        _server = new FakeServer(8199);
        var slow = new FakePrinter(9155, 6000);
        var fast = new FakePrinter(9156, 200_000);
        var fresh = new FakePrinter(9157, 20_000);
        var drawn3 = new FakePrinter(9158, 2_000_000);
        var drawn4 = new FakePrinter(9159, 2_000_000);
        bool generic = Ps("Add-PrinterDriver -Name 'Generic / Text Only'") == 0;
        bool v3 = Ps("Add-PrinterDriver -Name 'MS Publisher Imagesetter'") == 0;
        bool v4 = Ps("Add-PrinterDriver -Name 'Microsoft PCL6 Class Driver'") == 0;
        string text = generic ? "Generic / Text Only" : "Microsoft PCL6 Class Driver";
        Say($"drivers: text only {generic}, v3 {v3}, v4 {v4}");
        AddPrinter(Slow, text, 9155);
        AddPrinter(Direct, text, 9156);
        if (v3) AddPrinter(V3, "MS Publisher Imagesetter", 9158);
        if (v4) AddPrinter(V4, "Microsoft PCL6 Class Driver", 9159);
        SetDirect(Direct);
        var before = Attributes();
        Say("before: " + Show(before));

        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url, deviceToken = "e2e", deviceName = "E2E", shopName = "E2E", listen = true }));
        StartDesk();
        Check("the listener reads every printer", Until(30, () => Attributes().Where(a => a.Key.StartsWith("E2E")).All(a => (a.Value & 0x102) == 0x100)), Show(Attributes()));
        Check("the program paired itself with its key and codes", Until(60, () => _server.Of("/key").Count > 0 && _server.Of("/codes").Count > 0));
        Thread.Sleep(2000);

        // One receipt, then a drawer kick at once, then the same receipt again.
        int one = Print(Slow);
        Raw(Slow, "kick", new byte[] { 0x1B, 0x70, 0, 25, 250 });
        Settle(slow);
        Expect("one receipt", slow, $"R{one} Q{one}");
        Print(Slow, one);
        Settle(slow);
        Expect("the same receipt again", slow, $"R{one} Q{one}");
        Check("a reprint keeps its number", _server.Of("/receipt").TakeLast(2).Select(r => r.GetProperty("seq").GetInt64()).Distinct().Count() == 1);

        foreach (var (printer, paper, name) in new[] { (Slow, slow, "slow printer"), (Direct, fast, "fast printer, was set to print directly") })
            foreach (int gap in new[] { 0, 40 })
            {
                var sent = new List<int>();
                for (int i = 0; i < 6; i++) { sent.Add(Print(printer)); Thread.Sleep(gap); }
                Settle(paper);
                Expect($"six receipts {gap} ms apart, {name}", paper, string.Join(" ", sent.Select(i => $"R{i} Q{i}")), mayMiss: printer == Direct);
            }

        int before1 = Print(Slow);
        Raw(Slow, "kitchen", Lines("KITCHEN ORDER 55", "2 x Burger no onion please", "1 x Cola"));
        int after1 = Print(Slow);
        Settle(slow);
        Expect("a kitchen ticket between two receipts", slow, $"R{before1} Q{before1} K R{after1} Q{after1}");

        // The two halves of one receipt as two jobs.
        int half = ++_invoice;
        Raw(Slow, "head", Lines(Receipt(half).Take(3).ToArray()));
        Raw(Slow, "body", Lines(Receipt(half).Skip(3).ToArray()));
        Settle(slow, 6000);
        Expect("a receipt sent as two jobs", slow, $"R{half} Q{half}");

        AddPrinter(New, text, 9157);
        Check("a printer added now is read too", Until(15, () => Attributes().TryGetValue(New, out var a) && (a & 0x102) == 0x100));
        int onNew = Print(New);
        Settle(fresh);
        Expect("a receipt on it", fresh, $"R{onNew} Q{onNew}");

        if (_real)
        {
            foreach (var (printer, paper) in new[] { (V3, drawn3), (V4, drawn4) })
            {
                if (!Attributes().ContainsKey(printer)) continue;
                foreach (var way in new[] { "gdiplus", "gdi" }) Drawn(printer, paper, way);
            }
        }

        Ps("Restart-Service Spooler -Force");
        Thread.Sleep(4000);
        int restarted = Print(Slow);
        Settle(slow);
        Expect("after a spooler restart", slow, $"R{restarted} Q{restarted}");
        Empty("nothing is left in any queue");

        // The program dies: printing goes on, Windows keeps the jobs, the watchdog task brings the program back.
        KillDesk();
        var alone = new[] { Print(Slow), Print(Slow), Print(Slow) };
        Settle(slow);
        Expect("three receipts with the program dead", slow, string.Join(" ", alone.Select(i => "R" + i)));
        Run("schtasks.exe", "/Run /TN \\DaymanDesk\\Watchdog");
        Check("the watchdog task starts the program again", Until(90, () => Process.GetProcessesByName("DaymanDesk").Any(p => p.SessionId != 0 || p.MainModule?.FileName != null) && LogHas("start v", 2)));
        Empty("the finished jobs are gone");
        Thread.Sleep(5000);
        int again = Print(Slow);
        Settle(slow);
        Expect("a receipt after it came back", slow, $"R{again} Q{again}");
        Empty("nothing is left in any queue");

        // Windows shuts down (the same way out as «خروج»): every printer is as it was.
        EndSession();
        var was = before.Concat(new[] { new KeyValuePair<string, uint>(New, before[Slow]) }).ToDictionary(x => x.Key, x => x.Value);
        Check("every printer is as it was", Until(20, () => Attributes().All(a => was[a.Key] == a.Value)), "now " + Show(Attributes()));
        Check("nothing of it is recorded any more", !File.ReadAllText(Path.Combine(Data, "config.json")).Contains("\"keptJobs\""));
        KillDesk();
        int last = Print(Slow);
        Settle(slow);
        Expect("printing without the program", slow, "R" + last);
        Empty("and Windows keeps nothing");

        // Exactly the receipts that were printed, with their own total.
        var wrong = _server.Of("/receipt").Where(r => r.GetProperty("amount").GetString() != Total(int.Parse(r.GetProperty("invoiceNo").GetString()!)).ToString("0.000")).ToList();
        Check("the server got only right totals", wrong.Count == 0 && _server.Of("/receipt").Count > 20, $"{_server.Of("/receipt").Count} receipts, wrong: {string.Join(" ", wrong)}");
        Say($"reports: {string.Join(" | ", _server.Of("/report").Select(r => r.GetProperty("level").GetString() + " " + r.GetProperty("message").GetString()).Distinct().Take(20))}");
        Say("===== desk.log");
        foreach (var l in File.ReadLines(Path.Combine(Data, "logs", "desk.log"))) Say(l);
        Say($"===== {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    // ---------- receipts ----------

    static decimal Total(int invoice) => 3.5m + invoice % 7;
    static string Now() => DateTime.Now.ToString("dd/MM/yyyy HH:mm");

    static string[] Receipt(int invoice)
    {
        decimal extra = invoice % 7;
        var l = new List<string> { "TEST SALE MARKET", "INVOICE " + invoice, Now(), "Burger 2 x 1.500  3.000", "Cola 1 x 0.500  0.500" };
        if (extra > 0) l.Add($"Pizza 1 x {extra:0.000}  {extra:0.000}");
        l.AddRange(Enumerable.Range(1, 12).Select(i => $"note {i}: please keep this receipt for returns"));
        l.AddRange(new[] { $"TOTAL {Total(invoice):0.000}", $"CASH {Total(invoice) + 5:0.000}", "CHANGE 5.000", "Thank you" });
        return l.ToArray();
    }

    static byte[] Lines(params string[] lines) =>
        Encoding.ASCII.GetBytes("\u001b@" + string.Join("\n", lines) + "\n\n\n").Concat(new byte[] { 0x1D, 0x56, 0x42, 0 }).ToArray();

    /// <summary>A receipt as ESC/POS text; its number.</summary>
    static int Print(string printer, int invoice = 0)
    {
        if (invoice == 0) invoice = ++_invoice;
        Raw(printer, "POS receipt", Lines(Receipt(invoice)));
        return invoice;
    }

    static void Raw(string printer, string name, byte[] data)
    {
        var h = SpoolNative.Open(printer);
        SpoolNative.StartRaw(h, name);
        SpoolNative.WriteRaw(h, data);
        SpoolNative.EndRaw(h);
        SpoolNative.Close(h);
    }

    /// <summary>A receipt drawn by the POS through the driver, and the slip drawn behind it.</summary>
    static void Drawn(string printer, FakePrinter paper, string way)
    {
        int invoice = ++_invoice, calls = _server.Of("/receipt").Count;
        using var d = new PrintDocument { DocumentName = "POS " + invoice, PrintController = new StandardPrintController() };
        d.PrinterSettings.PrinterName = printer;
        d.PrintPage += (_, e) =>
        {
            float y = 10;
            foreach (var s in Receipt(invoice))
            {
                if (way == "gdiplus") e.Graphics!.DrawString(s, new Font("Arial", 10), Brushes.Black, 10, y);
                else System.Windows.Forms.TextRenderer.DrawText(e.Graphics!, s, new Font("Tahoma", 10), new Point(10, (int)y), Color.Black);
                y += 20;
            }
        };
        d.Print();
        bool got = Until(30, () => _server.Of("/receipt").Count > calls);
        Settle(paper);
        var r = got ? _server.Of("/receipt").Last() : default;
        Check($"a receipt drawn with {way} on {printer}", got && r.GetProperty("invoiceNo").GetString() == invoice.ToString() && r.GetProperty("amount").GetString() == Total(invoice).ToString("0.000"),
            got ? r.ToString() : "not registered");
        string all = Encoding.Latin1.GetString(paper.Bytes);
        int a = all.IndexOf("POS " + invoice, StringComparison.Ordinal), b = all.LastIndexOf("Dayman QR", StringComparison.Ordinal);
        Say($"   {printer}: {paper.Bytes.Length} B, the receipt's name at {a}, the slip's at {b}, {string.Join(" ", paper.Order())}");
        if (printer == V3) Check($"its slip came out behind it ({way})", a >= 0 && b > a);
        paper.Tear();
    }

    // ---------- checks ----------

    static void Expect(string what, FakePrinter paper, string want, bool mayMiss = false)
    {
        string got = string.Join(" ", paper.Order());
        bool ok = got == want;
        if (!ok && mayMiss)
        {
            // A printer faster than the program: a slip may be missing, never under another receipt.
            var o = paper.Order();
            ok = o.Where(x => x[0] == 'R').SequenceEqual(want.Split(' ').Where(x => x[0] == 'R'))
                && o.Select((x, i) => x[0] != 'Q' || (i > 0 && o[i - 1] == "R" + x[1..])).All(x => x);
            if (ok) what += $" ({o.Count(x => x[0] == 'Q')} of {want.Split(' ').Count(x => x[0] == 'Q')} slips)";
        }
        Check(what, ok, $"want {want}\n        got  {got}");
        paper.Tear();
    }

    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) _passed++; else _failed++;
        Say((ok ? "PASS " : "FAIL ") + what + (ok || detail.Length == 0 ? "" : "\n        " + detail));
    }

    static void Empty(string what)
    {
        string left = "";
        bool ok = Until(15, () => (left = Left()).Length == 0);
        Check(what, ok, left);
    }

    static string Left() => string.Join(", ", SpoolNative.LocalPrinters().SelectMany(p =>
    {
        var h = SpoolNative.Open(p.Name);
        try { return SpoolNative.Jobs(h).Select(j => $"{p.Name}: {j.Id} «{j.Document}» 0x{j.Status:x}").ToList(); }
        finally { SpoolNative.Close(h); }
    }));

    /// <summary>Waits until the paper stopped growing for a while.</summary>
    static void Settle(FakePrinter paper, int quietMs = 3500)
    {
        int size = -1;
        var quiet = Stopwatch.StartNew();
        var all = Stopwatch.StartNew();
        while (all.Elapsed.TotalSeconds < 60 && (size <= 0 || quiet.ElapsedMilliseconds < quietMs))
        {
            int now = paper.Bytes.Length;
            if (now != size) { size = now; quiet.Restart(); }
            Thread.Sleep(50);
        }
    }

    static bool Until(int seconds, Func<bool> ready)
    {
        for (var w = Stopwatch.StartNew(); w.Elapsed.TotalSeconds < seconds; Thread.Sleep(200))
            try { if (ready()) return true; } catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception) { }
        return false;
    }

    static void Say(string s) { Console.WriteLine(s); Console.Out.Flush(); }

    // ---------- Windows ----------

    static void AddPrinter(string name, string driver, int port)
    {
        Ps($"Add-PrinterPort -Name 'E2E{port}' -PrinterHostAddress 127.0.0.1 -PortNumber {port}");
        if (Ps($"Add-Printer -Name '{name}' -DriverName '{driver}' -PortName 'E2E{port}'") != 0) Check("add " + name, false);
    }

    static void SetDirect(string name)
    {
        var h = SpoolNative.Open(name);
        try { SpoolNative.SetAttributes(h, SpoolNative.Attributes(h) | SpoolNative.AttrDirect); }
        catch (System.ComponentModel.Win32Exception ex) { Say("   print directly: not on this driver: " + ex.Message); }
        SpoolNative.Close(h);
    }

    static Dictionary<string, uint> Attributes() => SpoolNative.LocalPrinters().ToDictionary(p => p.Name, p => p.Attributes);
    static string Show(Dictionary<string, uint> a) => string.Join(", ", a.Select(x => $"{x.Key} 0x{x.Value:x}"));

    static int Ps(string script) => Run("powershell.exe", "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; " + script + "\"");

    static int Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var o = p.StandardOutput.ReadToEndAsync();
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) Say($"   {exe} {args[..Math.Min(args.Length, 120)]}: exit {p.ExitCode} {err.Split('\n')[0]}");
        return p.ExitCode;
    }

    static void StartDesk() => Process.Start(new ProcessStartInfo(_exe, "--tray") { UseShellExecute = false });

    static void KillDesk()
    {
        foreach (var p in Process.GetProcessesByName("DaymanDesk")) { p.Kill(); p.WaitForExit(); }
    }

    static bool LogHas(string text, int times)
    {
        using var f = new FileStream(Path.Combine(Data, "logs", "desk.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(f).ReadToEnd().Split(text).Length > times;
    }

    static void EndSession()
    {
        var ids = Process.GetProcessesByName("DaymanDesk").Select(p => p.Id).ToHashSet();
        EnumWindows((w, _) =>
        {
            GetWindowThreadProcessId(w, out int id);
            if (ids.Contains(id))
            {
                SendMessageTimeout(w, 0x11, IntPtr.Zero, IntPtr.Zero, 2, 20000, out _); // WM_QUERYENDSESSION
                SendMessageTimeout(w, 0x16, new IntPtr(1), IntPtr.Zero, 2, 20000, out _); // WM_ENDSESSION
            }
            return true;
        }, IntPtr.Zero);
    }

    delegate bool EnumProc(IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr w, out int id);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr w, uint m, IntPtr a, IntPtr b, uint flags, uint ms, out IntPtr r);
}
