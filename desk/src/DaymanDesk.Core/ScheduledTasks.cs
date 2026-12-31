using System.Security;

namespace DaymanDesk.Core;

/// <summary>
/// The two scheduled tasks. WO-95: schtasks.exe with a task XML (Windows 7 to 11), so that no time limit stops them and
/// they also run on a laptop on battery (plain schtasks /Create sets a 72-hour limit and "AC power only").
/// </summary>
public static class ScheduledTasks
{
    public const string Folder = @"\DaymanDesk\";
    public const string Watchdog = "Watchdog";
    public const string Tray = "Tray";
    /// <summary>The same for any other administrator who signs in: an evening cashier with his own Windows account.</summary>
    public const string TrayOthers = "TrayOthers";

    const string Settings =
        "<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>" +
        "<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><StartWhenAvailable>true</StartWhenAvailable>" +
        "<ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled></Settings>";

    static string Exec(string command, string args) =>
        $"<Exec><Command>{SecurityElement.Escape(command)}</Command><Arguments>{SecurityElement.Escape(args)}</Arguments></Exec>";

    static string Xml(string triggers, string principal, string actions) =>
        "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">" +
        $"<Triggers>{triggers}</Triggers><Principals><Principal id=\"Author\">{principal}<RunLevel>HighestAvailable</RunLevel></Principal></Principals>" +
        Settings + $"<Actions Context=\"Author\">{actions}</Actions></Task>";

    /// <summary>
    /// WO-135: run by the watchdog task only when the exe is gone (an antivirus quarantined it). Without the config: every
    /// printer on a DAYMAN_* port goes back to the port of its «Dayman Raw (&lt;name&gt;)» queue. PowerShell 2.0, WMI only.
    /// </summary>
    public const string OrphanRestoreScript =
        "$all = @(Get-WmiObject Win32_Printer)\n" +
        "foreach ($p in $all) { if ($p.PortName -like 'DAYMAN_*') { $n = 'Dayman Raw (' + $p.Name + ')'\n" +
        "  $raw = @($all | Where-Object { $_.Name.StartsWith($n, [StringComparison]::Ordinal) -and $_.PortName -notlike 'DAYMAN_*' })\n" +
        "  if ($raw.Count -gt 0) { try { $p.PortName = $raw[0].PortName; [void]$p.Put() } catch { } } } }";

    /// <summary>
    /// Desk 3, run after it: a printer that keeps its printed jobs for us stops keeping them, and the printed ones go: with nobody to remove them
    /// they would fill the disk, and then nothing prints. (Its names stand in the config; .NET 3.5 reads it on Windows 7.)
    /// </summary>
    public const string KeptJobsScript =
        "$all = @(Get-WmiObject Win32_Printer)\n" +
        "try { $f = Join-Path $env:ProgramData 'DaymanDesk\\config.json'\n" +
        "  if (Test-Path $f) { [void][Reflection.Assembly]::LoadWithPartialName('System.Web.Extensions')\n" +
        "    $s = New-Object Web.Script.Serialization.JavaScriptSerializer; $s.MaxJsonLength = 100000000\n" +
        "    foreach ($l in $s.DeserializeObject([IO.File]::ReadAllText($f))['listened']) { if (-not $l['keptJobs']) { $n = $l['name']\n" +
        "      foreach ($p in $all) { if ($p.Name -eq $n -and $p.KeepPrintedJobs) { $p.KeepPrintedJobs = $false; [void]$p.Put() } }\n" +
        "      foreach ($j in @(Get-WmiObject Win32_PrintJob)) { if ($j.Name.StartsWith($n + ', ') -and ($j.StatusMask -band 4224)) { $j.Delete() } } } } } } catch { }";

    /// <summary>The first watchdog action: cmd checks the exe, PowerShell runs both scripts (encoded: no quoting).</summary>
    public static string OrphanRestoreArgs(string exe) =>
        $"/c if not exist \"{exe}\" powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " +
        Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(OrphanRestoreScript + "\n" + KeptJobsScript));

    public static string WatchdogXml(string exe, DateTime start) =>
        Xml($"<TimeTrigger><StartBoundary>{start.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}</StartBoundary><Repetition><Interval>PT1M</Interval></Repetition><Enabled>true</Enabled></TimeTrigger>",
            "<UserId>S-1-5-18</UserId>", Exec("cmd.exe", OrphanRestoreArgs(exe)) + Exec(exe, "--watchdog"));

    public static string TrayXml(string exe, string user) =>
        Xml($"<LogonTrigger><UserId>{SecurityElement.Escape(user)}</UserId><Enabled>true</Enabled></LogonTrigger>",
            $"<UserId>{SecurityElement.Escape(user)}</UserId><LogonType>InteractiveToken</LogonType>", Exec(exe, "--tray"));

    /// <summary>At the logon of any member of Administrators, in his own session (a trigger without a user, a group as principal). Two at once: the program runs once.</summary>
    public static string TrayOthersXml(string exe) =>
        Xml("<LogonTrigger><Enabled>true</Enabled></LogonTrigger>", "<GroupId>S-1-5-32-544</GroupId>", Exec(exe, "--tray"));

    /// <summary>Writes the XML (UTF-16, as schtasks wants it) to a temp file and imports it, replacing the task.</summary>
    static string CreateScript(string name, string xml) =>
        $"$f = [IO.Path]::GetTempFileName(); [IO.File]::WriteAllText($f, {PrinterSetup.Q(xml)}, [Text.Encoding]::Unicode)\n" +
        // Continue: under Stop, Windows PowerShell turns a native stderr line into an exception before the exit code.
        $"$ErrorActionPreference = 'Continue'; $o = & schtasks.exe /Create /F /TN {PrinterSetup.Q(Folder + name)} /XML $f 2>&1; $e = $LASTEXITCODE; Remove-Item $f\n" +
        "if ($e -ne 0) { throw \"schtasks $e $o\" }";

    public static string WatchdogScript(string exe) => CreateScript(Watchdog, WatchdogXml(exe, DateTime.Now));

    public static string TrayScript(string exe, string user) => CreateScript(Tray, TrayXml(exe, user));

    /// <summary>The watchdog (SYSTEM) starts the logged-on user's tray task when «وضع الشبكة» has no listener.</summary>
    public static string StartTrayScript() => $"& schtasks.exe /Run /TN {PrinterSetup.Q(Folder + Tray)}";

    public static string RemoveScript() =>
        $"$ErrorActionPreference = 'Continue'; & schtasks.exe /Delete /F /TN {PrinterSetup.Q(Folder + Watchdog)} | Out-Null; " +
        $"& schtasks.exe /Delete /F /TN {PrinterSetup.Q(Folder + Tray)} | Out-Null; " +
        $"& schtasks.exe /Delete /F /TN {PrinterSetup.Q(Folder + TrayOthers)} | Out-Null; $global:LASTEXITCODE = 0";

    public static void Register(IShell sh, string exe, string user)
    {
        var w = sh.Run(WatchdogScript(exe));
        if (!w.Ok) throw new SetupException("تعذّر إنشاء مهمة الحماية (الحارس).", w.Stderr, "task_watchdog");
        var t = sh.Run(TrayScript(exe, user));
        if (!t.Ok) throw new SetupException("تعذّر إنشاء مهمة التشغيل عند الدخول.", t.Stderr, "task_logon");
        sh.Run(CreateScript(TrayOthers, TrayOthersXml(exe))); // best effort: most tills have one account
    }

    public static void Remove(IShell sh) => sh.Run(RemoveScript());
}
