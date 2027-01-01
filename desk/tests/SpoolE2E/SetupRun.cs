using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DaymanDesk.App;

namespace DaymanDesk.E2E;

/// <summary>
/// Args: "setup" and the path of DaymanDeskSetup-&lt;CODE&gt;.exe. The owner's whole life with Desk 3 on a real Windows: he opens
/// the file, prints two receipts, answers one question, and removes the program again. The buttons are really pressed.
/// </summary>
static partial class Program
{
    const string Till = "E2E TILL", NoSlip = "لم تخرج الورقة أو لا تُمسح";
    static readonly string Installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DaymanDesk");

    static int SetupRun(string setup)
    {
        string code = Path.GetFileNameWithoutExtension(setup).Split('-')[1].Split(' ')[0];
        _server = new FakeServer(8199);
        var paper = new FakePrinter(9160, 50_000);
        Eyes.Open();
        Ps("Add-PrinterDriver -Name 'Generic / Text Only'");
        AddPrinter(Till, "Generic / Text Only", 9160);
        Set(Till, SpoolNative.AttrDirect); // the shop's own setting: it must come back at the end
        var before = Attributes();
        // Nothing of Desk is on this PC but the address of the test's server.
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url }));

        // desk.yml left an older Desk there (a file of version 2.5.22 that knows no --setup).
        string exe = Path.Combine(Installed, "DaymanDesk.exe");
        Check("an old Desk is on this PC", FileVersionInfo.GetVersionInfo(exe).FileMajorPart == 2);
        var clock = Stopwatch.StartNew();
        Process.Start(new ProcessStartInfo(setup) { UseShellExecute = false });
        Check("the code in the file's name paired the till", Until(120, () => _server.Of("/pair").Count > 0)
            && _server.Of("/pair")[0].GetProperty("code").GetString() == code && _server.Of("/pair")[0].GetProperty("deviceName").GetString() == Environment.MachineName);
        Say($"   from opening the file to paired: {clock.Elapsed.TotalSeconds:0.0} s");
        Check("it listens and says so", Until(60, () => Stages().Contains("listening")), string.Join(" ", Stages()));
        Check("the old Desk was replaced", FileVersionInfo.GetVersionInfo(exe).FileMajorPart >= 3);
        Say($"   from opening the file to listening: {clock.Elapsed.TotalSeconds:0.0} s");
        Check("the printer is read", Until(20, () => (Attributes()[Till] & 0x102) == 0x100), Show(Attributes()));
        Shot("e2e-waiting");

        Check("the doctor looked at the PC before the first receipt", Until(60, () => _server.Of("/heartbeat").Any(b => b.TryGetProperty("doctor", out _))));
        Say("   doctor: " + string.Join(" | ", _server.Of("/heartbeat").Where(b => b.TryGetProperty("doctor", out _)).Select(b => b.GetProperty("doctor").ToString()).Distinct()));

        // The printer is paused, as somebody left it: the receipts are read, no paper comes out.
        Ps($"(Get-WmiObject Win32_Printer | Where-Object {{ $_.Name -eq '{Till}' }}).Pause() | Out-Null");
        int one = Print(Till);
        Thread.Sleep(3000);
        int two = Print(Till);
        Check("two receipts were read, and it asks whether they are his", Until(40, () => Stages().Contains("first_sale") && Button("نعم، صحيحة") != IntPtr.Zero), string.Join(" ", Stages()));
        Check("nothing of them was sent before his answer", _server.Of("/receipt").Count == 0 && _server.Of("/fields").Count == 0);
        Shot("e2e-confirm");
        Press("نعم، صحيحة");
        Check("then the newest one is registered", Until(20, () => _server.Of("/receipt").Count == 1) && _server.Of("/receipt")[0].GetProperty("invoiceNo").GetString() == two.ToString());
        Say($"   from opening the file to two receipts read (3 s between them): {clock.Elapsed.TotalSeconds:0.0} s");
        Check("no paper yet", paper.Bytes.Length == 0);
        Check("it asks about the slip", Until(20, () => Button(NoSlip) != IntPtr.Zero));
        Shot("e2e-ask");
        Press(NoSlip);
        Settle(paper);
        Expect("the doctor started the paused printer again: receipts and slips came out", Till, paper, $"R{one} R{two} Q{two}");
        Check("it asks again", Until(30, () => Button(NoSlip) != IntPtr.Zero));
        Press(NoSlip);
        Check("the slip came again another way", Until(60, () => paper.Bytes.Length > 0), "no paper");
        Settle(paper);
        paper.Tear();
        Check("and it asks again", Until(30, () => Button(NoSlip) != IntPtr.Zero));
        Shot("e2e-repaired");
        Check("the setup is not over by itself", !Stages().Contains("qr_printed"));
        Type("0000");
        Press("تأكيد");
        Check("other digits are not taken", Until(10, () => Label("الرقم غير مطابق")) && !Stages().Contains("qr_printed"));
        Check("the check slip was scanned", Until(20, () => Eyes.Check != null), Eyes.Last);
        int calls = _server.Of("/receipt").Count;
        Type(Eyes.Check ?? "");
        Press("تأكيد");
        Check("the server knows the setup is done", Until(20, () => Stages().Contains("qr_printed")), string.Join(" ", Stages()));
        Check("the check gave no points and no receipt", _server.Of("/receipt").Count == calls);
        Shot("e2e-ready");
        Say("   stages: " + string.Join(" ", Stages()));

        // The file opened a second time: the running program takes it, nothing is paired twice.
        var again = Process.Start(new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--setup " + code) { UseShellExecute = false })!;
        Check("a second start ends at once", again.WaitForExit(30_000) && again.ExitCode == 0);
        Check("paired once", _server.Of("/pair").Count == 1);
        Check("the tasks are there", HasTask("Tray") && HasTask("Watchdog"));
        Check("and it asks nothing", Button("نعم") == IntPtr.Zero);
        Check("it is in the Start menu under its Arabic name", Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "دايماً*.lnk").Length == 1);

        // The setup file of another shop on this PC: a question first, and never one shop's receipt for the other's customer.
        const string other = "B7Q2M9XP2T";
        Process.Start(new ProcessStartInfo(exe, "--setup " + other) { UseShellExecute = false });
        Check("another shop's file: it asks", Until(30, () => Button("نعم") != IntPtr.Zero && Button("لا") != IntPtr.Zero));
        Shot("e2e-other-shop");
        Press("لا");
        Thread.Sleep(3000);
        int kept = Print(Till);
        Settle(paper);
        Check("no: this shop goes on", _server.Of("/pair").Count == 1 && _server.Of("/receipt").Last().GetProperty("invoiceNo").GetString() == kept.ToString() && TokenOf("/receipt") == "e2e", TokenOf("/receipt"));
        paper.Tear();
        // A receipt of this shop waits (our server is down for receipts) when the PC goes to the other shop.
        _server.NoReceipts = true;
        int waits = Print(Till);
        Settle(paper);
        paper.Tear();
        Process.Start(new ProcessStartInfo(exe, "--setup " + other) { UseShellExecute = false });
        if (Until(30, () => Button("نعم") != IntPtr.Zero)) Press("نعم");
        Check("yes: it pairs with the other shop", Until(40, () => Button("ربط الجهاز بمحل E2E 2") != IntPtr.Zero) && _server.Of("/pair").Last().GetProperty("code").GetString() == other);
        Check("the receipt that waits was not given to anybody", _server.Of("/receipt").All(r => r.GetProperty("invoiceNo").GetString() != waits.ToString()));
        _server.NoReceipts = false;
        Check("and starts from the two receipts", Until(20, () => Button("ننتظر أول فاتورة…") != IntPtr.Zero));
        Shot("e2e-other-shop-paired");
        Print(Till);
        Thread.Sleep(3000);
        int moved = Print(Till);
        Check("the other shop's owner is asked too", Until(40, () => Button("نعم، صحيحة") != IntPtr.Zero));
        Press("نعم، صحيحة");
        Settle(paper);
        Check("the first shop's receipt went to the first shop", Until(90, () => _server.Sold.Contains(("e2e", waits.ToString()))) && !_server.Sold.Contains(("e2e2", waits.ToString())), string.Join(" ", _server.Sold));
        Check("the next receipt is the other shop's", Until(20, () => _server.Sold.Contains(("e2e2", moved.ToString()))) && !_server.Sold.Contains(("e2e", moved.ToString())), TokenOf("/receipt"));
        paper.Tear();

        // «إزالة» as Windows' list of programs starts it.
        Process.Start(new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--uninstall") { UseShellExecute = false });
        Check("it asks before removing", Until(30, () => Button("نعم") != IntPtr.Zero));
        Shot("e2e-remove");
        Press("نعم");
        Check("it says what it did", Until(60, () => Button("حسناً") != IntPtr.Zero));
        Shot("e2e-removed");
        Press("حسناً");
        Check("the program ended", Until(30, () => Process.GetProcessesByName("DaymanDesk").Length == 0));
        Check("the printer is as it was", Attributes().All(a => before[a.Key] == a.Value), $"was {Show(before)}\n        now {Show(Attributes())}");
        Check("no task, no folder, no shortcut, no entry", Until(20, () => !HasTask("Tray") && !HasTask("Watchdog") && !Directory.Exists(Installed) && !Directory.Exists(Data))
            && Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "دايماً*").Length == 0
            && Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DaymanDesk") == null,
            $"tasks {HasTask("Tray")} {HasTask("Watchdog")}, program {Directory.Exists(Installed)}, data {Directory.Exists(Data)}");
        int last = Print(Till);
        Settle(paper);
        Expect("printing goes on without Desk", Till, paper, "R" + last);
        Interrupted(setup, code, paper);
        if (_failed > 0 && File.Exists(Path.Combine(Data, "logs", "desk.log"))) foreach (var l in File.ReadLines(Path.Combine(Data, "logs", "desk.log"))) Say(l);
        Ps($"Remove-Printer -Name '{Till}'");
        Say($"===== setup: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// The same PC again, and nothing goes well: our server does not answer, the window says so, the owner restarts the PC.
    /// The setup goes on by itself with the same code.
    /// </summary>
    static void Interrupted(string setup, string code, FakePrinter paper)
    {
        Say("== a setup that is interrupted");
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = "http://127.0.0.1:8198/api/desk" }));
        Process.Start(new ProcessStartInfo(setup) { UseShellExecute = false });
        Check("without the server it waits and says why", Until(90, () => Button("الإنترنت يعمل، لكن خادم دايماً لا يُفتح من هذه الشبكة") != IntPtr.Zero));
        Shot("e2e-no-server");
        KillDesk();
        _server = new FakeServer(8198) { PairDelayMs = 6000 };
        // As the logon task starts it after the restart. The server is slow, and the owner opens the file once more.
        var tray = new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--tray") { UseShellExecute = false };
        Process.Start(tray);
        Check("the window is back and pairs", Until(30, () => Button("نربط الجهاز بمحلك") != IntPtr.Zero));
        Process.Start(new ProcessStartInfo(setup) { UseShellExecute = false });
        Check("after the restart it pairs with the same code", Until(60, () => _server.Of("/pair").Count > 0) && _server.Of("/pair")[0].GetProperty("code").GetString() == code);
        Check("and listens", Until(40, () => Stages().Contains("listening")), string.Join(" ", Stages()));
        Check("the file opened twice tried the code once", _server.Of("/pair").Count == 1 && Button("اكتب رمز الربط") == IntPtr.Zero);
        // The PC is restarted before the two receipts: the setup is not over, so its window comes back.
        KillDesk();
        Process.Start(tray);
        Check("the window is there for the owner", Until(20, () => Button("اطبع فاتورتين من برنامج الكاشير") != IntPtr.Zero));
        var clock = Stopwatch.StartNew();
        Check("a minute without a receipt: it says what to do", Until(90, () => Button("لم تصل أي فاتورة إلى Windows") != IntPtr.Zero));
        Say($"   after {clock.Elapsed.TotalSeconds:0} s");
        Shot("e2e-no-paper");

        // Receipts whose numbers the reader can only guess: the owner is asked, shows the line of the number, and his slip comes out.
        static string[] Odd(int no, string price) => new[] { "TAILOR AND SONS", "University Street", no.ToString(), "Suit made to measure", "Price " + price, "Thank you" };
        paper.Tear();
        Raw(Till, "POS", Lines(Odd(5001, "35.000")));
        Thread.Sleep(5000);
        Raw(Till, "POS", Lines(Odd(5002, "20.000")));
        Check("not sure of the numbers: it asks the owner", Until(40, () => Button("لا، غير صحيحة") != IntPtr.Zero));
        Shot("e2e-numbers");
        Press("لا، غير صحيحة");
        Check("it shows the receipt's lines", Until(20, () => LineList() != IntPtr.Zero));
        Thread.Sleep(500);
        SendMessage(LineList(), 0x186 /* LB_SETCURSEL */, new IntPtr(2), IntPtr.Zero);
        PostMessage(LineList(), 0x100 /* WM_KEYDOWN */, new IntPtr(13), new IntPtr(0x1C0001));
        Shot("e2e-lines");
        Press("حفظ");
        Check("the server gets the numbers he showed", Until(40, () => _server.Of("/receipt").Any(r => r.GetProperty("invoiceNo").GetString() == "5002" && r.GetProperty("amount").GetString() == "20.000")));
        // (The check slip comes right after his slip: its digits are read before the paper is torn off.)
        string? digits = null;
        Check("then it asks for the digits of the check slip", Until(30, () => Button(NoSlip) != IntPtr.Zero) && Until(30, () => (digits = Eyes.CheckOf(paper)) != null));
        Settle(paper);
        Expect("no slip on a guess, and the newest receipt's slip once he has shown it", Till, paper, "R5001 R5002 Q5002");
        Type(digits ?? "");
        paper.Tear();
        Press("تأكيد");
        Check("and is ready", Until(20, () => Stages().Contains("qr_printed")));
        var slip = Stopwatch.StartNew();
        Raw(Till, "POS", Lines(Odd(5003, "15.500")));
        if (Until(20, () => paper.Order().Contains("Q5003"))) Say($"   from sending a receipt to its slip on paper: {slip.Elapsed.TotalSeconds:0.0} s");
        Settle(paper);
        Expect("the next receipt by itself", Till, paper, "R5003 Q5003");
        Check("with its own numbers", _server.Of("/receipt").Any(r => r.GetProperty("invoiceNo").GetString() == "5003" && r.GetProperty("amount").GetString() == "15.500"));
        Process.Start(new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--uninstall") { UseShellExecute = false });
        if (Until(30, () => Button("نعم") != IntPtr.Zero)) Press("نعم");
        if (Until(60, () => Button("حسناً") != IntPtr.Zero)) Press("حسناً");
        Check("removed again", Until(40, () => !HasTask("Tray") && !Directory.Exists(Installed) && !Directory.Exists(Data)));
    }

    /// <summary>The device token of the last call: whose shop it went to.</summary>
    static string TokenOf(string path) => _server.Tokens.LastOrDefault(t => t.Path == path).Token ?? "-";

    static List<string> Stages() => _server.Of("/heartbeat").Select(b => b.TryGetProperty("setupStage", out var s) ? s.GetString() ?? "" : "").Where(s => s.Length > 0).Distinct().ToList();

    static bool HasTask(string name)
    {
        using var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \\DaymanDesk\\{name}") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    // ---------- the window ----------

    /// <summary>A visible, enabled button of the program by its text, or zero.</summary>
    static IntPtr Button(string text)
    {
        var ids = Process.GetProcessesByName("DaymanDesk").Select(p => p.Id).ToHashSet();
        IntPtr found = IntPtr.Zero;
        EnumWindows((w, _) =>
        {
            GetWindowThreadProcessId(w, out int id);
            if (!ids.Contains(id) || !IsWindowVisible(w)) return true;
            EnumChildWindows(w, (c, _) =>
            {
                var sb = new StringBuilder(200);
                GetWindowText(c, sb, 200);
                if (sb.ToString().Replace("\u206F", "") == text && // (the window puts U+206F before digits)
                     IsWindowVisible(c) && IsWindowEnabled(c)) found = c;
                return found == IntPtr.Zero;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>A text somewhere in the program's windows.</summary>
    static bool Label(string part)
    {
        var ids = Process.GetProcessesByName("DaymanDesk").Select(p => p.Id).ToHashSet();
        bool found = false;
        EnumWindows((w, _) =>
        {
            GetWindowThreadProcessId(w, out int id);
            if (!ids.Contains(id) || !IsWindowVisible(w)) return true;
            EnumChildWindows(w, (c, _) =>
            {
                var sb = new StringBuilder(1000);
                GetWindowText(c, sb, 1000);
                found |= IsWindowVisible(c) && sb.ToString().Replace("\u206F", "").Contains(part);
                return !found;
            }, IntPtr.Zero);
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>The list of a receipt's lines, when that window is open.</summary>
    static IntPtr LineList()
    {
        var ids = Process.GetProcessesByName("DaymanDesk").Select(p => p.Id).ToHashSet();
        IntPtr found = IntPtr.Zero;
        EnumWindows((w, _) =>
        {
            GetWindowThreadProcessId(w, out int id);
            var title = new StringBuilder(100);
            GetWindowText(w, title, 100);
            if (!ids.Contains(id) || !IsWindowVisible(w) || title.ToString() != "أرقام الفاتورة") return true;
            EnumChildWindows(w, (c, _) =>
            {
                var cls = new StringBuilder(200);
                GetClassName(c, cls, 200);
                if (cls.ToString().Contains("LISTBOX", StringComparison.OrdinalIgnoreCase)) found = c;
                return found == IntPtr.Zero;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Into the box of four digits.</summary>
    static void Type(string digits)
    {
        var ids = Process.GetProcessesByName("DaymanDesk").Select(p => p.Id).ToHashSet();
        EnumWindows((w, _) =>
        {
            GetWindowThreadProcessId(w, out int id);
            if (ids.Contains(id) && IsWindowVisible(w))
                EnumChildWindows(w, (c, _) =>
                {
                    var cls = new StringBuilder(200);
                    GetClassName(c, cls, 200);
                    if (cls.ToString().Contains("EDIT", StringComparison.OrdinalIgnoreCase) && IsWindowVisible(c)) SendMessage(c, 0x0C /* WM_SETTEXT */, IntPtr.Zero, digits);
                    return true;
                }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        Thread.Sleep(300);
    }

    static void Press(string text) => PostMessage(Button(text), 0xF5 /* BM_CLICK */, IntPtr.Zero, IntPtr.Zero);

    /// <summary>The screen into the log (review only).</summary>
    static void Shot(string name)
    {
        try
        {
            Thread.Sleep(1500);
            var b = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
            using var bmp = new Bitmap(b.Width, b.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(0, 0, 0, 0, bmp.Size);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            string s = Convert.ToBase64String(ms.ToArray());
            for (int i = 0; i < s.Length; i += 3000) Say($"SHOT {name}.png {s.Substring(i, Math.Min(3000, s.Length - i))}");
        }
        catch (Exception ex) { Say($"   no picture of {name}: {ex.Message}"); }
    }

    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr w, EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder s, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder s, int max);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr w, int m, IntPtr a, IntPtr b);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr w, int m, IntPtr a, string b);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w, int m, IntPtr a, IntPtr b);
}
