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
    const string Till = "E2E TILL";
    static readonly string Installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DaymanDesk");

    static int SetupRun(string setup)
    {
        string code = Path.GetFileNameWithoutExtension(setup).Split('-')[1].Split(' ')[0];
        _server = new FakeServer(8199);
        var paper = new FakePrinter(9160, 50_000);
        Ps("Add-PrinterDriver -Name 'Generic / Text Only'");
        AddPrinter(Till, "Generic / Text Only", 9160);
        Set(Till, SpoolNative.AttrDirect); // the shop's own setting: it must come back at the end
        var before = Attributes();
        // Nothing of Desk is on this PC but the address of the test's server.
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url }));

        var clock = Stopwatch.StartNew();
        Process.Start(new ProcessStartInfo(setup) { UseShellExecute = false });
        Check("the code in the file's name paired the till", Until(120, () => _server.Of("/pair").Count > 0)
            && _server.Of("/pair")[0].GetProperty("code").GetString() == code && _server.Of("/pair")[0].GetProperty("deviceName").GetString() == Environment.MachineName);
        Check("it listens and says so", Until(60, () => Stages().Contains("listening")), string.Join(" ", Stages()));
        Say($"   from opening the file to listening: {clock.Elapsed.TotalSeconds:0} s");
        Check("the printer is read", Until(20, () => (Attributes()[Till] & 0x102) == 0x100), Show(Attributes()));
        Shot("e2e-waiting");

        Check("the doctor looked at the PC before the first receipt", Until(60, () => _server.Of("/heartbeat").Any(b => b.TryGetProperty("doctor", out _))));
        Say("   doctor: " + string.Join(" | ", _server.Of("/heartbeat").Where(b => b.TryGetProperty("doctor", out _)).Select(b => b.GetProperty("doctor").ToString()).Distinct()));

        // The printer is paused, as somebody left it: the receipts are read, no paper comes out.
        Ps($"(Get-WmiObject Win32_Printer | Where-Object {{ $_.Name -eq '{Till}' }}).Pause() | Out-Null");
        int one = Print(Till);
        Thread.Sleep(3000);
        int two = Print(Till);
        Check("two receipts were read", Until(40, () => _server.Of("/receipt").Count >= 2 && Stages().Contains("first_sale")), string.Join(" ", Stages()));
        Check("no paper yet", paper.Bytes.Length == 0);
        Check("it asks about the slip", Until(20, () => Button("لا، لم تخرج") != IntPtr.Zero));
        Shot("e2e-ask");
        Press("لا، لم تخرج");
        Settle(paper);
        Expect("the doctor started the paused printer again: receipts and slips came out", paper, $"R{one} Q{one} R{two} Q{two}");
        Check("it asks again", Until(30, () => Button("لا، لم تخرج") != IntPtr.Zero));
        Press("لا، لم تخرج");
        Check("the slip came again another way", Until(60, () => paper.Bytes.Length > 0), "no paper");
        Settle(paper);
        paper.Tear();
        Check("and it asks again", Until(30, () => Button("نعم، خرجت") != IntPtr.Zero));
        Shot("e2e-repaired");
        Press("نعم، خرجت");
        Check("the server knows the setup is done", Until(20, () => Stages().Contains("qr_printed")), string.Join(" ", Stages()));
        Shot("e2e-ready");
        Say("   stages: " + string.Join(" ", Stages()));

        // The file opened a second time: the running program takes it, nothing is paired twice.
        var again = Process.Start(new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--setup " + code) { UseShellExecute = false })!;
        Check("a second start ends at once", again.WaitForExit(30_000) && again.ExitCode == 0);
        Check("paired once", _server.Of("/pair").Count == 1);
        Check("the tasks are there", HasTask("Tray") && HasTask("Watchdog"));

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
        Expect("printing goes on without Desk", paper, "R" + last);
        Interrupted(setup, code);
        if (_failed > 0 && File.Exists(Path.Combine(Data, "logs", "desk.log"))) foreach (var l in File.ReadLines(Path.Combine(Data, "logs", "desk.log"))) Say(l);
        Ps($"Remove-Printer -Name '{Till}'");
        Say($"===== setup: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// The same PC again, and nothing goes well: our server does not answer, the window says so, the owner restarts the PC.
    /// The setup goes on by itself with the same code.
    /// </summary>
    static void Interrupted(string setup, string code)
    {
        Say("== a setup that is interrupted");
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = "http://127.0.0.1:8198/api/desk" }));
        Process.Start(new ProcessStartInfo(setup) { UseShellExecute = false });
        Check("without the server it waits and says why", Until(90, () => Button("الإنترنت يعمل، لكن خادم دايماً لا يُفتح من هذه الشبكة") != IntPtr.Zero));
        Shot("e2e-no-server");
        KillDesk();
        _server = new FakeServer(8198);
        // As the logon task starts it after the restart.
        Process.Start(new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--tray") { UseShellExecute = false });
        Check("after the restart it pairs with the same code", Until(60, () => _server.Of("/pair").Count > 0) && _server.Of("/pair")[0].GetProperty("code").GetString() == code);
        Check("and listens", Until(40, () => Stages().Contains("listening")), string.Join(" ", Stages()));
        Check("the window is there for the owner", Until(20, () => Button("اطبع فاتورتين من برنامج الكاشير") != IntPtr.Zero));
        var clock = Stopwatch.StartNew();
        Check("a minute without a receipt: it says what to do", Until(90, () => Button("لم تصل أي فاتورة إلى Windows") != IntPtr.Zero));
        Say($"   after {clock.Elapsed.TotalSeconds:0} s");
        Shot("e2e-no-paper");
        Process.Start(new ProcessStartInfo(Path.Combine(Installed, "DaymanDesk.exe"), "--uninstall") { UseShellExecute = false });
        if (Until(30, () => Button("نعم") != IntPtr.Zero)) Press("نعم");
        if (Until(60, () => Button("حسناً") != IntPtr.Zero)) Press("حسناً");
        Check("removed again", Until(40, () => !HasTask("Tray") && !Directory.Exists(Installed) && !Directory.Exists(Data)));
    }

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
                if (sb.ToString() == text && IsWindowVisible(c) && IsWindowEnabled(c)) found = c;
                return found == IntPtr.Zero;
            }, IntPtr.Zero);
            return found == IntPtr.Zero;
        }, IntPtr.Zero);
        return found;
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
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w, int m, IntPtr a, IntPtr b);
}
