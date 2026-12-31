using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DaymanDesk.App;
using DaymanDesk.Core;

namespace DaymanDesk.E2E;

/// <summary>
/// The real program on the real Windows spooler. Arg: the path of DaymanDesk.exe. Ten invented tills print in their own way, and
/// everything that can go wrong with printing goes wrong once. Exit 0 when every check passed.
/// </summary>
static partial class Program
{
    const string Slow = "E2E SLOW", Direct = "E2E DIRECT", New = "E2E NEW", Renamed = "E2E NEW NAME", ArabicRaw = "E2E ARABIC", Office = "E2E OFFICE";
    const string TextDriver = "Generic / Text Only", V4 = "Microsoft PCL6 Class Driver";
    /// <summary>The classic driver: Windows' own, or a thermal printer's that was installed before (drivers.yml).</summary>
    static readonly bool Thermal = Environment.GetEnvironmentVariable("E2E_V3") is { Length: > 0 };
    static readonly string V3 = Environment.GetEnvironmentVariable("E2E_V3") is { Length: > 0 } d ? d : "MS Publisher Imagesetter";
    /// <summary>A shop's first papers: the reader may still be unsure of them, never wrong.</summary>
    const int Learning = 2;
    static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DaymanDesk");
    static readonly string Work = Path.Combine(Path.GetTempPath(), "dayman-e2e");
    static string _exe = "";
    /// <summary>
    /// This Windows prints a RAW job on the test's printers. Where it does not (Windows on ARM has only the PCL6 class driver, which
    /// refuses them with or without Desk), the same tills print the same receipts by drawing, and Windows' print log tells the order.
    /// </summary>
    static bool _raw = true;
    static int _failed, _passed, _skipped;
    static FakeServer _server = null!;
    /// <summary>Every sale printed: its number and what the server must get.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, decimal> Printed = new();
    /// <summary>What the receipt with this number cost.</summary>
    internal static decimal? Due(int no) => Printed.TryGetValue(no, out var total) ? total : null;
    static readonly Dictionary<string, int> Next = new();

    static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (Environment.GetEnvironmentVariable("CI") != "true") { Console.WriteLine("CI only"); return 2; }
        if (args[0] == "setup") return SetupRun(Path.GetFullPath(args[1]));
        if (args[0] is "stress" or "busy") return Stress(Path.GetFullPath(args[1]), args[0] == "busy");
        if (args[0] == "probe") return Probe();
        if (args[0] == "hold") return Hold();
        if (args[0] == "bursts") return Bursts(Path.GetFullPath(args[1]), int.Parse(args[2]));
        if (args[0] == "doctor") return DoctorRun(Path.GetFullPath(args[1]));
        _exe = Path.GetFullPath(args[0]);
        Eyes.Open();
        try { Run(); }
        catch (Exception ex) { Check("the test ran to its end", false, ex.ToString()); }
        finally { ShowLog(); }
        Say($"===== {_passed} passed, {_failed} failed, {_skipped} skipped (this Windows cannot run them)");
        return _failed == 0 ? 0 : 1;
    }

    static void ShowLog()
    {
        Say($"reports: {string.Join(" | ", _server.Of("/report").Select(r => r.GetProperty("level").GetString() + " " + r.GetProperty("message").GetString()).Distinct().Take(30))}");
        Say("===== desk.log");
        foreach (var f in new[] { "desk.1.log", "desk.log" }.Select(f => Path.Combine(Data, "logs", f)).Where(File.Exists))
            foreach (var l in File.ReadLines(f)) if (!l.Contains(" INFO ps> ") && !l.Contains(" INFO pool: ")) Say(l);
    }

    static void Run()
    {
        Directory.CreateDirectory(Work);
        _server = new FakeServer(8199);
        var slow = new FakePrinter(9155, 6000);
        var fast = new FakePrinter(9156, 200_000);
        var fresh = new FakePrinter(9157, 20_000);
        var arabic = new FakePrinter(9158, 20_000);
        var office = new FakePrinter(9159, 200_000);
        bool generic = Ps($"Add-PrinterDriver -Name '{TextDriver}'") == 0, v3 = Ps($"Add-PrinterDriver -Name '{V3}'") == 0, v4 = Ps($"Add-PrinterDriver -Name '{V4}'") == 0;
        string text = generic ? TextDriver : V4;
        Say($"{Environment.OSVersion.Version} {RuntimeInformation.OSArchitecture}; drivers: text only {generic}, v3 {v3}, v4 {v4}");
        AddPrinter(Slow, text, 9155);
        AddPrinter(Direct, text, 9156);
        AddPrinter(ArabicRaw, text, 9158);
        AddPrinter(Office, text, 9159);
        // How the tills that draw print, each on its own printer: way, driver, language, and whether «advanced printing features» are off.
        var tills = new List<DrawnTill>();
        void Till(string way, string driver, bool ar, bool rawOnly = false)
        {
            if (driver == V3 ? !v3 : !v4) return;
            var t = new DrawnTill { Name = $"E2E {way} {(driver == V3 ? "V3" : "V4")}{(rawOnly ? " RAWONLY" : "")}", Way = way, Arabic = ar, V3 = driver == V3, RawOnly = rawOnly, Port = 9160 + tills.Count };
            t.Paper = new FakePrinter(t.Port, t.V3 && Thermal ? 20_000 : 4_000_000); // (a slip in bytes is gone from the queue before the test sees it)
            AddPrinter(t.Name, driver, t.Port);
            tills.Add(t);
        }
        Till("gdiplus", V3, ar: false);
        Till("gdi", V3, ar: true);
        Till("gdiplus", V4, ar: true);
        Till("gdi", V4, ar: false);
        Till("gdiplus", V3, ar: false, rawOnly: true);
        Till("picture", V3, ar: false);
        if (Browser() != null) { if (!Thermal) Till("chrome", V3, ar: true); /* (its page is wider than this roll: refused, as it should be) */ Till("chrome", V4, ar: false); }
        Set(Direct, SpoolNative.AttrDirect);
        Set(Direct, SpoolNative.AttrRawOnly);
        foreach (var t in tills.Where(t => t.RawOnly)) Set(t.Name, SpoolNative.AttrRawOnly);
        var before = Attributes();
        Say("before: " + Show(before));

        // What this Windows prints on the test's printers, before Desk ever ran.
        Raw(Slow, "probe", Lines(new[] { "probe" }));
        _raw = Until(20, () => slow.Bytes.Length > 0);
        if (!_raw)
        {
            Skip("everything printed as RAW text", "this Windows refuses a RAW job on this driver, and Desk is not running yet. The same tills print by drawing instead");
            Diagnose(Slow);
            foreach (var p in new[] { slow, fast, fresh, arabic, office }) p.BytesPerSecond = 60_000; // a drawn page is 40 KB
            Draw(Slow, "gdiplus", false, "probe", Shops.English(1, DateTime.Now).Rows);
            Check("the test's printer prints a drawn page", Until(30, () => slow.Bytes.Length > 0));
        }
        Until(15, () => Left().Length == 0);
        slow.Tear();
        Say($"print log: {string.Join(", ", Documents(Slow))}");

        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url, deviceToken = "e2e", deviceName = "E2E", shopName = "E2E", listen = true,
            receiptPrinters = new[] { Slow, Direct, ArabicRaw, New }.Concat(tills.Select(t => t.Name)).ToArray() })); // all but the office's: the owner confirmed them
        StartDesk();
        Check("the listener reads every receipt printer", Until(40, () => Attributes().Where(a => a.Key.StartsWith("E2E") && a.Key != Office).All(a => (a.Value & 0x102) == 0x100)), Show(Attributes()));
        Check("the program paired itself with its key and codes", Until(60, () => _server.Of("/key").Count > 0 && _server.Of("/codes").Count > 0));
        Thread.Sleep(2000);

        Learn(Slow, slow); Learn(Direct, fast); Learn(ArabicRaw, arabic);

        // One receipt with a drawer kick right behind it, then the same receipt again.
        int one = Print(Slow);
        if (_raw) Raw(Slow, "kick", new byte[] { 0x1B, 0x70, 0, 25, 250 });
        else Skip("a drawer kick right behind a receipt", "it is a RAW job");
        Settle(slow);
        Expect("one receipt", Slow, slow, $"R{one} Q{one}");
        Print(Slow, one);
        Settle(slow);
        Expect("a second copy right behind it: no second slip", Slow, slow, $"R{one}");
        Thread.Sleep(31_000);
        Print(Slow, one);
        Settle(slow);
        Expect("the same receipt again, later", Slow, slow, $"R{one} Q{one}");
        Check("a reprint keeps its number", _server.Of("/receipt").TakeLast(2).Select(r => r.GetProperty("seq").GetInt64()).Distinct().Count() == 1);

        foreach (var (printer, paper, name) in new[] { (Slow, slow, "slow printer"), (Direct, fast, "fast printer, was set to print directly"), (ArabicRaw, arabic, "Arabic till") })
            foreach (int gap in new[] { 0, 40 })
            {
                var sent = new List<int>();
                using (Watch(printer))
                {
                    for (int i = 0; i < 6; i++) { sent.Add(Print(printer)); Thread.Sleep(gap); }
                    Settle(paper);
                }
                Expect($"six receipts {gap} ms apart, {name}", printer, paper, string.Join(" ", sent.Select(i => $"R{i} Q{i}")), mayMiss: printer != Slow || !_raw);
            }
        const string keeps = "a POS that sends its own text keeps «advanced printing features» off";
        if (_raw && (before[Direct] & SpoolNative.AttrRawOnly) != 0) Check(keeps, (Attributes()[Direct] & SpoolNative.AttrRawOnly) != 0);
        else Skip(keeps, "they cannot be switched off on this driver");

        int before1 = Print(Slow);
        var ticket = new[] { "KITCHEN ORDER 55", "2 x Burger no onion please", "1 x Cola" };
        if (_raw) Raw(Slow, "kitchen", Lines(ticket));
        else Draw(Slow, "gdiplus", false, "kitchen", ticket.Select(l => new[] { (0, l) }));
        int after1 = Print(Slow);
        Settle(slow);
        Expect("a kitchen ticket between two receipts", Slow, slow, $"R{before1} Q{before1} K R{after1} Q{after1}");

        // Another document whose numbers add up, with a number of its own, on the receipt printer: it prints, and that is all.
        var slip = new[] { "CORNER GRILL HOUSE", "Pay slip No: 77", "Omar Naser", "Basic salary          300.000", "Overtime               50.000", "Total                 350.000" };
        void PaySlip(string printer) { if (_raw) Raw(printer, "payslip", Lines(slip)); else Draw(printer, "gdiplus", false, "payslip", slip.Select(l => new[] { (0, l) })); }
        int calls = _server.Calls.Count;
        int before2 = Print(Slow);
        PaySlip(Slow);
        int after2 = Print(Slow);
        Settle(slow);
        Expect("a pay slip between two receipts", Slow, slow, $"R{before2} Q{before2} R{after2} Q{after2}");
        Check("nothing of the pay slip went to the server", !_server.Calls.Skip(calls).Any(c => Spoken(c.Body).Contains("350.0") || Spoken(c.Body).Contains("Omar")));

        // The office's printer: not touched, not read, nothing kept or sent.
        calls = _server.Calls.Count;
        int kept = Samples();
        for (int i = 0; i < 2; i++) { PaySlip(Office); Thread.Sleep(2500); }
        Until(30, () => office.Bytes.Length > 0);
        Settle(office);
        Check("the office printer's papers came out without a slip", office.Bytes.Length > 0 && !Encoding.ASCII.GetString(office.Bytes).Contains("/c/e2e"));
        Check("its settings were never touched", Attributes()[Office] == before[Office], Show(Attributes()));
        Check("nothing of them was sent or kept", Samples() == kept && !_server.Calls.Skip(calls).Any(c => c.Path is "/receipt" or "/report" or "/fields"), string.Join(" ", _server.Calls.Skip(calls).Select(c => c.Path)));

        // The two halves of one receipt as two jobs.
        var halves = NewSale(Slow);
        int half = halves.No;
        void Half(string name, Range part)
        {
            if (_raw) Raw(Slow, name, Lines(halves.Lines()[part]));
            else Draw(Slow, "gdiplus", false, name, halves.Rows.Take(part));
        }
        Half("head", ..4);
        Half("POS " + half, 4..);
        Settle(slow, 6000);
        Expect("a receipt sent as two jobs", Slow, slow, $"R{half} Q{half}");

        AddPrinter(New, text, 9157);
        Check("a printer added now is read too", Until(15, () => Attributes().TryGetValue(New, out var a) && (a & 0x102) == 0x100));
        Learn(New, fresh);
        int onNew = Print(New);
        Settle(fresh);
        Expect("a receipt on it", New, fresh, $"R{onNew} Q{onNew}");

        // The owner gives the printer another name in Windows: it stays his receipt printer.
        if (_raw)
        {
            Ps($"Rename-Printer -Name '{New}' -NewName '{Renamed}'");
            Check("the printer is read under its new name", Until(20, () => Attributes().TryGetValue(Renamed, out var a) && (a & 0x102) == 0x100));
            int after = Print(Renamed, onNew + 1);
            Settle(fresh);
            Expect("a receipt on the renamed printer", Renamed, fresh, $"R{after} Q{after}");
            Ps($"Rename-Printer -Name '{Renamed}' -NewName '{New}'");
            Check("and under the old one again", Until(20, () => Attributes().TryGetValue(New, out var a) && (a & 0x102) == 0x100));
            Thread.Sleep(6000);
        }

        foreach (var t in tills) DrawnSales(t, 6);

        // The printer is switched off in the middle of a sale and on again: nothing has to be done on the PC.
        slow.Off();
        int off1 = Print(Slow), off2 = Print(Slow);
        Thread.Sleep(12_000);
        slow.On();
        Until(90, () => _raw ? slow.Order().Count(o => o[0] == 'R') >= 2 : Left().Length == 0);
        Settle(slow, 6000);
        var back = Order(Slow, slow);
        Say("   after the printer was off for 12 s: " + string.Join(" ", back));
        Check("the printer was off: both receipts came out, no slip under another one", back.Contains("R" + off1) && back.Contains("R" + off2)
            && back.Select((x, i) => x[0] != 'Q' || (i > 0 && back[i - 1] == "R" + x[1..])).All(x => x), string.Join(" ", back));
        slow.Tear();
        int on = Print(Slow);
        Settle(slow);
        Expect("and the next receipt has its slip by itself", Slow, slow, $"R{on} Q{on}");

        Ps("Restart-Service Spooler -Force");
        Thread.Sleep(4000);
        int restarted = Print(Slow);
        Settle(slow);
        Expect("after a spooler restart", Slow, slow, $"R{restarted} Q{restarted}");
        Empty("nothing is left in any queue");

        // The program dies: printing goes on, Windows keeps the jobs, the watchdog task brings the program back.
        KillDesk();
        var alone = new[] { Print(Slow), Print(Slow), Print(Slow) };
        foreach (var i in alone) Printed.TryRemove(i, out _); // nobody reads them
        Settle(slow);
        Expect("three receipts with the program dead", Slow, slow, string.Join(" ", alone.Select(i => "R" + i)));
        // An antivirus takes the exe away: the task alone makes Windows stop keeping what is printed, and clears what it kept.
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DaymanDesk", "DaymanDesk.exe");
        Check("the exe can be taken away", Until(30, () => { try { File.Move(exe, exe + ".away"); return true; } catch (IOException) { return false; } }));
        Start("schtasks.exe", "/Run /TN \\DaymanDesk\\Watchdog");
        Check("without the exe no printer keeps printed jobs for us", Until(60, () => Attributes().All(a => (a.Value & 0x100) == (before.TryGetValue(a.Key, out var b) ? b & 0x100 : 0))), "now " + Show(Attributes()));
        Empty("and nothing is left in any queue");
        File.Move(exe + ".away", exe);
        Start("schtasks.exe", "/Run /TN \\DaymanDesk\\Watchdog");
        Check("the watchdog task starts the program again", Until(90, () => Process.GetProcessesByName("DaymanDesk").Length > 0 && LogHas("start v", 2)));
        Empty("the finished jobs are gone");
        Thread.Sleep(5000);
        int again = Print(Slow);
        Settle(slow);
        Expect("a receipt after it came back", Slow, slow, $"R{again} Q{again}");
        Empty("nothing is left in any queue");

        // Windows shuts down (the same way out as «خروج»): every printer is as it was.
        EndSession();
        var was = before.Concat(new[] { new KeyValuePair<string, uint>(New, before[ArabicRaw]) }).ToDictionary(x => x.Key, x => x.Value);
        Check("every printer is as it was", Until(20, () => Attributes().All(a => was[a.Key] == a.Value)), "now " + Show(Attributes()));
        Check("nothing of it is recorded any more", !File.ReadAllText(Path.Combine(Data, "config.json")).Contains("\"keptJobs\""));
        KillDesk();
        int last = Print(Slow);
        Printed.TryRemove(last, out _);
        Settle(slow);
        Expect("printing without the program", Slow, slow, "R" + last);
        Empty("and Windows keeps nothing");

        // Exactly the receipts that were printed, with their own total.
        var got = _server.Of("/receipt").Select(r => (No: r.GetProperty("invoiceNo").GetString()!, Amount: r.GetProperty("amount").GetString()!)).ToList();
        // (A picture whose number is in doubt goes by the program's own mark: its total is one of those printed.)
        var wrong = got.Where(r => r.No.StartsWith("M", StringComparison.Ordinal) ? !Printed.Values.Any(t => t.ToString("0.000") == r.Amount) : !int.TryParse(r.No, out int no) || !Printed.TryGetValue(no, out var total) || total.ToString("0.000") != r.Amount).ToList();
        Check($"the server got only right totals and numbers ({got.Count} receipts)", wrong.Count == 0 && got.Count > 20, "wrong: " + string.Join(" ", wrong));
    }

    /// <summary>A call's body with the rows it carries.</summary>
    static string Spoken(JsonElement body) => body.ToString() + (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("sample", out var s) && s.GetString() is { } b ? Encoding.UTF8.GetString(Convert.FromBase64String(b)) : "");
    static int Samples() => Directory.Exists(Path.Combine(Data, "samples")) ? Directory.GetFiles(Path.Combine(Data, "samples")).Length : 0;

    // ---------- sales ----------

    static Sale NewSale(string till, int no = 0)
    {
        if (!Next.ContainsKey(till)) Next[till] = 1000 * (Next.Count + 1);
        if (no == 0) no = ++Next[till];
        var s = IsArabic(till) ? Shops.Arabic(no, DateTime.Now) : Shops.English(no, DateTime.Now);
        Printed[no] = s.Total;
        return s;
    }

    static readonly HashSet<string> Arabic = new() { ArabicRaw };
    static bool IsArabic(string till) => Arabic.Contains(till);

    /// <summary>A receipt as the POS's own ESC/POS text (or drawn, where Windows prints no RAW job); its number.</summary>
    static int Print(string printer, int no = 0)
    {
        var s = NewSale(printer, no);
        if (!_raw) Draw(printer, "gdiplus", IsArabic(printer), "POS " + s.No, s.Rows);
        else Raw(printer, "POS " + s.No, IsArabic(printer) ? ArabicLines(s.Lines(fromRight: true)) : Lines(s.Lines()));
        return s.No;
    }

    static byte[] Lines(string[] lines) => Job(Encoding.ASCII.GetBytes(string.Join("\n", lines)));
    static byte[] ArabicLines(string[] lines) => Job(new byte[] { 0x1B, 0x74, 22 }.Concat(lines.SelectMany(l => ArabicPrintEncoder.Encode(l, ReceiptAnalyzer.Cp864).Append((byte)10))).ToArray());
    static byte[] Job(byte[] text) => new byte[] { 0x1B, 0x40 }.Concat(text).Concat(new byte[] { 10, 10, 10, 0x1D, 0x56, 0x42, 0 }).ToArray();

    static void Raw(string printer, string name, byte[] data)
    {
        var h = SpoolNative.Open(printer);
        SpoolNative.StartRaw(h, name);
        SpoolNative.WriteRaw(h, data);
        SpoolNative.EndRaw(h);
        SpoolNative.Close(h);
    }

    /// <summary>The first papers of a till: read at once or not, but never wrong.</summary>
    static void Learn(string printer, FakePrinter paper)
    {
        for (int i = 0; i < Learning; i++) { Print(printer); Thread.Sleep(4000); }
        Settle(paper);
        if (!_raw) Thread.Sleep(6000); // Windows' print log may be late, and how many slips came is not known
        Say($"   {printer}, its first papers: {string.Join(" ", Order(printer, paper))}");
        paper.Tear();
    }

    /// <summary>What came out of a printer since the last question: read from its paper, or (drawn) from Windows' print log.</summary>
    static List<string> Order(string printer, FakePrinter paper) => _raw ? paper.Order() : Printed307(printer).Select(d => d.Name == "Dayman QR" ? "Q" + Eyes.Of(d.Id) : Token(d.Name)).OfType<string>().ToList();

    /// <summary>Windows writes its print log a moment after the paper: asks again until so many lines came, 15 s at most. A line that never comes stays missing.</summary>
    static List<string> Logged(int count, Func<List<string>> more)
    {
        var all = more();
        for (var w = Stopwatch.StartNew(); all.Count < count && w.Elapsed.TotalSeconds < 15; all.AddRange(more())) Thread.Sleep(1000);
        return all;
    }

    static string? Token(string document) => document.StartsWith("POS ") ? "R" + document[4..] : document == "Dayman QR" ? "Q" : document == "kitchen" ? "K" : null;

    static readonly Dictionary<string, int> Seen = new();

    /// <summary>The names of the documents Windows printed on a printer since the last question, in their order (its own print log, event 307).</summary>
    static List<string> Documents(string printer) => Printed307(printer).Select(d => d.Name).ToList();

    static List<(string Name, int Id)> Printed307(string printer)
    {
        var all = Output("powershell.exe", "-NoProfile -NonInteractive -Command \"Get-WinEvent -FilterHashtable @{LogName='Microsoft-Windows-PrintService/Operational';Id=307} -Oldest -ErrorAction SilentlyContinue"
            + " | ForEach-Object { $p = ([xml]$_.ToXml()).Event.UserData.DocumentPrinted; $p.Param5 + '|' + $p.Param2 + '|' + $p.Param1 + ' ' + $_.TimeCreated.ToString('ss.fff') + ' ' + $p.Param7 + ' B' }\"")
            .Split('\n').Select(l => l.Trim().Split('|')).Where(p => p.Length == 3 && p[0] == printer).ToList();
        int from = Seen.TryGetValue(printer, out int n) ? n : 0;
        Seen[printer] = all.Count;
        _log.AddRange(all.Skip(from).Select(p => $"{p[1]} #{p[2]}"));
        return all.Skip(from).Select(p => (p[1], int.Parse(p[2].Split(' ')[0]))).ToList();
    }

    /// <summary>The lines of the print log since the last check, with job number, time and size, for a check that failed.</summary>
    static readonly List<string> _log = new();

    // ---------- tills that draw ----------

    sealed class DrawnTill
    {
        public string Name = "", Way = "";
        public bool Arabic, V3, RawOnly;
        public int Port;
        public FakePrinter Paper = null!;
    }

    /// <summary>Several sales on one till that draws them; all but the first ones must reach the server, each with its slip right behind it.</summary>
    static void DrawnSales(DrawnTill t, int count)
    {
        if (t.Arabic) Arabic.Add(t.Name);
        string what = $"{(t.Arabic ? "Arabic" : "English")} receipts drawn with {t.Way}, {(t.V3 ? "classic" : "class (v4)")} driver{(t.RawOnly ? ", advanced printing features off" : "")}";
        // With the features off the first job comes without its text: that one is lost, the next ones are learned.
        int free = Learning + (t.RawOnly ? 1 : 0);
        var sent = new List<int>();
        bool Got(int no) => _server.Of("/receipt").Any(r => r.GetProperty("invoiceNo").GetString() == no.ToString());
        void Sold(Sale s, int i) { sent.Add(s.No); if (i >= free) Until(20, () => Got(s.No)); else Until(8, () => Got(s.No)); Thread.Sleep(1500); }
        if (t.Way == "chrome")
        {
            var sales = Enumerable.Range(0, count).Select(_ => NewSale(t.Name)).ToList();
            var browser = Kiosk(t.Name, sales);
            for (int i = 0; i < count; i++) Sold(sales[i], i == 0 ? free : i);
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(browser))) try { p.Kill(true); } catch (Exception) { }
        }
        else for (int i = 0; i < count; i++) { var s = NewSale(t.Name); Draw(t.Name, t.Way, t.Arabic, "POS " + s.No, s.Rows); Sold(s, i); }

        var missing = sent.Skip(free).Where(no => !Got(no)).ToList();
        Check($"{what}: every sale after the first {free} is registered", missing.Count == 0, "missing " + string.Join(" ", missing));
        if (missing.Count > 0) Explain(count);
        Say($"   read from the first papers: {sent.Take(free).Count(Got)} of {free}");
        Settle(t.Paper);
        // Windows' print log tells the order, and the QR inside each slip's own document whose it is.
        var order = Logged(sent.Count + sent.Count(Got), () => Printed307(t.Name).Where(d => Token(d.Name) != null).Select(d => d.Name == "Dayman QR" ? "Q" + Eyes.Of(d.Id) : Token(d.Name)!).ToList());
        Say($"   printed: {string.Join(" ", order)} ({t.Paper.Bytes.Length} B on paper)");
        // (A paper whose number was still in doubt has the slip of the program's own mark: behind it, and behind no other.)
        bool right = order.Where(o => !o.StartsWith("QM", StringComparison.Ordinal)).SequenceEqual(sent.SelectMany(no => Got(no) ? new[] { "R" + no, "Q" + no } : new[] { "R" + no }))
            && order.Select((o, i) => (o, i)).Where(x => x.o.StartsWith("QM", StringComparison.Ordinal)).All(x => x.i > 0 && order[x.i - 1][0] == 'R' && !Got(int.Parse(order[x.i - 1].Substring(1))));
        Check($"{what}: each slip came out right behind its receipt", right, string.Join(" ", order));
        t.Paper.Tear();
    }

    /// <summary>What the parts make of a till's jobs when a sale was missed (invented receipts), and two of the jobs themselves for whoever repairs it.</summary>
    static void Explain(int count)
    {
        var fonts = new OutlineFonts(new GdiFontOutlines());
        while (!fonts.Prepare(TimeSpan.FromSeconds(2))) { }
        int dumps = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(Data, "samples"), "*.bin").OrderBy(f => f, StringComparer.Ordinal).TakeLast(count))
        {
            var job = File.ReadAllBytes(f);
            var c = SpoolReader.Read(job, new GdiGlyphMap());
            var read = c.Outlines.Count >= 20 ? OutlineReader.Read(c, fonts) : null;
            Say($"   job {Path.GetFileNameWithoutExtension(f)}: {c.Kind} {c.Why} {(read == null ? "" : (read.Exact ? "EXACT " : "in doubt ") + read.Why)}");
            foreach (var l in (read?.Page() ?? c.Page)?.Lines ?? Array.Empty<string>()) Say("      " + l);
            using var ms = new MemoryStream();
            using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) gz.Write(job, 0, job.Length);
            if (ms.Length > 80_000 || dumps++ >= 2) continue;
            var b64 = Convert.ToBase64String(ms.ToArray());
            Say($"DUMP {Path.GetFileNameWithoutExtension(f)} {job.Length}");
            for (int i = 0; i < b64.Length; i += 4000) Say("D64 " + b64.Substring(i, Math.Min(4000, b64.Length - i)));
            Say("DUMPEND");
        }
    }

    static void Draw(string printer, string way, bool arabic, string name, IEnumerable<(int Column, string Text)[]> sale)
    {
        var rows = sale.ToList();
        using var d = new PrintDocument { DocumentName = name, PrintController = new StandardPrintController() };
        d.PrinterSettings.PrinterName = printer;
        d.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            if (way == "picture")
            {
                using var b = new Bitmap(576, 60 + rows.Count * 34);
                using (var p = Graphics.FromImage(b))
                {
                    p.Clear(Color.White);
                    p.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
                    Pieces(rows, 13.5f, 34, (text, x, y, right) => { using var f = new Font("Arial", 22, GraphicsUnit.Pixel); p.DrawString(text, f, Brushes.Black, right ? x - p.MeasureString(text, f).Width : x, y); });
                }
                g.DrawImage(b, 0, 0, 280, 280 * b.Height / b.Width);
                return;
            }
            using var font = new Font(way == "gdiplus" ? "Arial" : "Tahoma", 9);
            Pieces(rows, 6.6f, 17, (text, x, y, right) =>
            {
                if (way == "gdiplus")
                    using (var f = new StringFormat(arabic ? StringFormatFlags.DirectionRightToLeft : 0) { Alignment = right != arabic ? StringAlignment.Far : StringAlignment.Near })
                        g.DrawString(text, font, Brushes.Black, x, y, f);
                else
                {
                    var flags = System.Windows.Forms.TextFormatFlags.NoPadding | (arabic ? System.Windows.Forms.TextFormatFlags.RightToLeft : 0);
                    int w = System.Windows.Forms.TextRenderer.MeasureText(g, text, font, Size.Empty, flags).Width;
                    System.Windows.Forms.TextRenderer.DrawText(g, text, font, new Point((int)(right ? x - w : x), (int)y), Color.Black, flags);
                }
            });
        };
        d.Print();
    }

    /// <summary>Each piece of a sale at its place: x is its left end, or its right end for a column that ends there.</summary>
    static void Pieces(List<(int Column, string Text)[]> rows, float column, float row, Action<string, float, float, bool> draw)
    {
        for (int y = 0; y < rows.Count; y++)
            foreach (var (c, text) in rows[y])
                draw(text, 4 + (c >= 0 ? c : 43 + c) * column, 6 + y * row, c < 0);
    }

    // ---------- a browser that prints without asking (--kiosk-printing), as cloud POS programs are set up ----------

    static string? Browser() => new[]
    {
        Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Google\Chrome\Application\chrome.exe"), Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe"),
        Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"),
    }.FirstOrDefault(File.Exists);

    static string Kiosk(string printer, List<Sale> sales)
    {
        var dir = Path.Combine(Work, printer.Replace(' ', '-'));
        Directory.CreateDirectory(dir);
        for (int i = 0; i < sales.Count; i++)
        {
            var s = sales[i];
            bool ar = IsArabic(printer);
            var b = new StringBuilder();
            foreach (var r in s.Rows)
            {
                b.Append("<div class=r>");
                foreach (var (c, text) in r) b.Append(c >= 0 ? $"<span style='left:{c * 0.52:0.##}em'>{text}</span>" : $"<span style='right:{(-1 - c) * 0.52:0.##}em'>{text}</span>");
                b.Append("</div>\n");
            }
            string next = i + 1 < sales.Count ? $"location.href='{i + 1}.html'" : "";
            File.WriteAllText(Path.Combine(dir, i + ".html"), $$"""
                <!doctype html><html><head><meta charset=utf-8><title>POS {{s.No}}</title><style>@page{margin:0}
                body{font:13px {{(ar ? "Tahoma" : "Arial")}};margin:60px;width:22em} .r{position:relative;height:1.5em} span{position:absolute;white-space:nowrap}{{(ar ? " span{direction:rtl}" : "")}}</style></head>
                <body>{{b}}<script>onload=()=>setTimeout(()=>{print();setTimeout(()=>{ {{next}} },7000)},300)</script></body></html>
                """, new UTF8Encoding(false));
        }
        SetDefaultPrinter(printer);
        string exe = Browser()!;
        Process.Start(new ProcessStartInfo(exe, $"--kiosk-printing --no-first-run --no-default-browser-check --disable-features=msEdgeWelcomePage --user-data-dir=\"{dir}\\profile\" \"{new Uri(Path.Combine(dir, "0.html"))}\"") { UseShellExecute = false });
        return exe;
    }

    // ---------- checks ----------

    static void Expect(string what, string printer, FakePrinter paper, string want, bool mayMiss = false)
    {
        if (!_raw)
        {
            // Every receipt that should have a slip was registered; the print log tells the order, not whose slip it is.
            var missing = want.Split(' ').Where(x => x[0] == 'Q').Select(x => x[1..]).Where(no => !Until(20, () => _server.Of("/receipt").Any(r => r.GetProperty("invoiceNo").GetString() == no))).ToList();
            Check(what + " (registered)", missing.Count == 0, "missing " + string.Join(" ", missing));
        }
        var order = _raw ? Order(printer, paper) : Logged(want.Split(' ').Length, () => Order(printer, paper));
        string got = string.Join(" ", order);
        bool ok = got == want;
        if (!ok && mayMiss)
        {
            // A printer faster than the program: a slip may be missing, never under another receipt.
            // (Drawn documents sent within milliseconds: Windows itself may print a later one first, see Probe.cs.)
            var receipts = want.Split(' ').Where(x => x[0] == 'R');
            ok = (_raw ? order.Where(x => x[0] == 'R').SequenceEqual(receipts) : order.Where(x => x[0] == 'R').OrderBy(x => x).SequenceEqual(receipts.OrderBy(x => x)))
                && order.Select((x, i) => x[0] != 'Q' || (i > 0 && order[i - 1][0] == 'R' && order[i - 1] == "R" + x[1..])).All(x => x);
            if (ok) what += $" ({order.Count(x => x[0] == 'Q')} of {want.Split(' ').Count(x => x[0] == 'Q')} slips)";
        }
        Check(what, ok, $"want {want}\n        got  {got}" + (_raw ? "" : $"\n        print log: {string.Join(", ", _log)}\n        paper: {paper.Jobs()}"));
        if (!ok) foreach (var l in _queue) Say("        queue " + l);
        _queue.Clear();
        _log.Clear();
        paper.Jobs();
        paper.Tear();
    }

    /// <summary>What Windows' queue held, each time it changed: place, number, slip or receipt, state (for an order that failed).</summary>
    static readonly List<string> _queue = new();

    static IDisposable Watch(string printer)
    {
        var stop = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            string last = "";
            for (; !stop.IsSet; Thread.Sleep(25))
                try
                {
                    var h = SpoolNative.Open(printer);
                    string now;
                    try { now = string.Join(" ", SpoolNative.Jobs(h).Select(j => $"{j.Position}:{(j.Ours ? "Q" : "R")}{j.Id}/{j.Status:x}")); }
                    finally { SpoolNative.Close(h); }
                    if (now != last && _queue.Count < 300) _queue.Add($"{DateTime.Now:ss.fff} {last = now}");
                }
                catch (System.ComponentModel.Win32Exception) { }
        }) { IsBackground = true };
        t.Start();
        return new Stopper(() => { stop.Set(); t.Join(); });
    }

    sealed class Stopper : IDisposable
    {
        readonly Action _stop;
        public Stopper(Action stop) => _stop = stop;
        public void Dispose() => _stop();
    }

    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) _passed++; else _failed++;
        Say((ok ? "PASS " : "FAIL ") + what + (ok || detail.Length == 0 ? "" : "\n        " + detail));
    }

    /// <summary>A check that this Windows cannot run, with or without Desk: said out loud, never counted as passed.</summary>
    static void Skip(string what, string why) { _skipped++; Say($"SKIP {what}: {why}"); }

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
        if (!_raw) { Thread.Sleep(quietMs); Until(120, () => Left().Length == 0); return; }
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

    static void Diagnose(string printer)
    {
        Say("   queue: " + Left());
        foreach (var script in new[]
        {
            $"Get-Printer -Name '{printer}' | Format-List Name,DriverName,PortName,PrinterStatus,JobCount,PrintProcessor | Out-String",
            "Get-PrinterPort | Where-Object Name -like 'E2E*' | Select-Object -First 1 | Format-List * | Out-String",
            "Get-WinEvent -LogName 'Microsoft-Windows-PrintService/Admin' -MaxEvents 8 -ErrorAction SilentlyContinue | Format-Table TimeCreated,Id,Message -Wrap | Out-String -Width 200",
        }) Say(Output("powershell.exe", "-NoProfile -NonInteractive -Command \"" + script + "\"").Trim());
    }

    static void Set(string name, uint attributes)
    {
        var h = SpoolNative.Open(name);
        try { SpoolNative.SetAttributes(h, SpoolNative.Attributes(h) | attributes); }
        catch (System.ComponentModel.Win32Exception ex) { Say($"   attributes 0x{attributes:x} not possible on «{name}»: {ex.Message}"); }
        SpoolNative.Close(h);
    }

    static Dictionary<string, uint> Attributes() => SpoolNative.LocalPrinters().ToDictionary(p => p.Name, p => p.Attributes);
    static string Show(Dictionary<string, uint> a) => string.Join(", ", a.Select(x => $"{x.Key} 0x{x.Value:x}"));

    static int Ps(string script) => Start("powershell.exe", "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; " + script + "\"");

    static int Start(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var o = p.StandardOutput.ReadToEndAsync();
        string err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) Say($"   {exe} {args[..Math.Min(args.Length, 120)]}: exit {p.ExitCode} {err.Split('\n')[0]}");
        return p.ExitCode;
    }

    static string Output(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true })!;
        string o = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return o;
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
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetDefaultPrinter(string name);
}
