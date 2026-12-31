using System.Collections.Concurrent;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>What only the running program knows, given to the doctor.</summary>
sealed class DoctorHints
{
    /// <summary>We wait for a receipt and none came.</summary>
    public bool NoPaper { get; set; }
    /// <summary>Why our own install step was refused (English), when it was.</summary>
    public string? Blocked { get; set; }
    public string? OcrFailure { get; set; }
    public bool SlipFailed { get; set; }
    /// <summary>Receipts in a row whose numbers were not certain.</summary>
    public int Unread { get; set; }
    public int NotSales { get; set; }
    public List<string> NetworkPrinting { get; set; } = new();
    /// <summary>Paused printers this program started again: once each.</summary>
    public HashSet<string> Resumed { get; } = new();
}

/// <summary>
/// The PC for the doctor (Core/Doctor.cs decides): facts through Windows APIs, services and the registry, WMI only for the
/// antivirus names. The probes run side by side, each with a time limit: one that hangs is left behind and named in TimedOut.
/// </summary>
sealed class DoctorPc : IDoctorPc
{
    readonly ConfigStore _store;
    readonly DeskConfig _cfg;
    readonly RollingLog _log;
    readonly IShell _shell;
    readonly Func<DoctorHints> _hints;
    readonly bool _listens, _reads;

    /// <param name="listens">This PC is meant to listen to the print queues.</param>
    /// <param name="reads">This process reads them itself (SpoolWatcher).</param>
    public DoctorPc(ConfigStore store, RollingLog log, IShell shell, Func<DoctorHints> hints, bool listens, bool reads)
    { _store = store; _cfg = store.Current; _log = log; _shell = shell; _hints = hints; _listens = listens; _reads = reads; }

    public PcFacts Collect()
    {
        var hints = _hints();
        var f = new PcFacts
        {
            Installed = _cfg.Listen || _cfg.Active || _cfg.Network.Enabled, Listening = _listens, Build = DeskAgent.BuildDate,
            NoPaper = hints.NoPaper, Blocked = hints.Blocked, OcrFailure = hints.OcrFailure, SlipFailed = hints.SlipFailed, Unread = hints.Unread, NotSales = hints.NotSales,
            PrintsPictures = _cfg.LastPrintKind == "image", NetworkPrinting = hints.NetworkPrinting,
        };
        // Each probe fills its own part, so one left behind never changes what the doctor already read.
        PcFacts net = new(), pc = new(), queue = new(), pos = new();
        var serial = new ConcurrentBag<string>();
        var av = new List<string>();
        var probes = new List<Probe>
        {
            new("windows", 5000, () => ReadWindows(pc)),
            new("tasks", 6000, () => pc.BadTasks = BadTasks()),
            new("services", 5000, () => ReadServices(queue)),
            new("printers", 7000, () => queue.Printers = DoctorPrinters.List(name => _cfg.SalePrinters.Contains(name))),
            new("antivirus", 7000, () => { foreach (var a in Antivirus()) av.Add(a); }),
            new("network", 14000, () => DoctorNet.Read(net, _cfg.ServerUrl)),
        };
        if (hints.NoPaper)
        {
            probes.Add(new Probe("opos", 3000, () => pos.Opos = PosWatch.Opos()));
            probes.Add(new Probe("serial", 5000, () => PosWatch.SerialHolders(serial)));
        }
        foreach (var p in probes) p.Start();
        foreach (var p in probes) p.Wait(_log, f.TimedOut);
        bool Ok(string name) => !f.TimedOut.Contains(name);

        if (Ok("windows"))
        {
            f.Windows = pc.Windows; f.ServicePack = pc.ServicePack; f.SMode = pc.SMode; f.NetRelease = pc.NetRelease; f.Admin = pc.Admin; f.FreeMb = pc.FreeMb;
            f.OtherAccount = pc.OtherAccount;
            f.ExeFound = pc.ExeFound; f.SurvivedRestart = pc.SurvivedRestart;
        }
        if (Ok("tasks")) f.BadTasks = pc.BadTasks;
        if (Ok("services")) { f.Spooler = queue.Spooler; f.Freezers = queue.Freezers; }
        if (Ok("printers")) f.Printers = queue.Printers;
        foreach (var p in f.Printers ?? new List<PrinterFact>()) p.Resumed = hints.Resumed.Contains(p.Name);
        if (Ok("antivirus")) f.Antivirus = av;
        if (Ok("network"))
        {
            f.ServerOk = net.ServerOk; f.ServerStatus = net.ServerStatus; f.ServerNow = net.ServerNow; f.NetworkUp = net.NetworkUp; f.Internet = net.Internet;
            f.LoginPage = net.LoginPage; f.DnsOk = net.DnsOk; f.RawInternet = net.RawInternet; f.Proxy = net.Proxy; f.Tls = net.Tls; f.TlsIssuer = net.TlsIssuer;
            f.MissingRoots = net.MissingRoots;
        }
        if (Ok("opos")) f.Opos = pos.Opos;
        f.Serial = serial.ToList();
        f.PcNow = DateTimeOffset.UtcNow;
        return f;
    }

    /// <summary>One question to Windows on its own thread: a hung call never holds the window or the program's end.</summary>
    sealed class Probe
    {
        readonly string _name;
        readonly int _limit;
        readonly Thread _thread;
        readonly Stopwatch _since = new();
        Exception? _error;

        public Probe(string name, int limit, Action read)
        {
            _name = name; _limit = limit;
            _thread = new Thread(() => { try { read(); } catch (Exception ex) { _error = ex; } }) { IsBackground = true, Name = "doctor " + name };
        }

        public void Start() { _since.Start(); _thread.Start(); }

        public void Wait(RollingLog log, List<string> failed)
        {
            bool done = _thread.Join(Math.Max(1, _limit - (int)_since.ElapsedMilliseconds));
            if (done && _error == null) return;
            failed.Add(_name);
            log.Warn($"doctor: {_name} " + (done ? "failed: " + _error!.GetType().Name + " " + _error.Message : $"gave no answer in {_limit} ms"));
        }
    }

    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

    /// <summary>
    /// The Windows account the till is signed in with, when it is not the one this program runs as: somebody typed an
    /// administrator's password for it, so after a restart Windows cannot start the program for the cashier.
    /// </summary>
    static string? OtherAccount()
    {
        var name = Installer.SessionUser()?.Name;
        return name == null || name.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase) || Environment.UserName.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    public static DateTime StartedUtc => DateTime.UtcNow - TimeSpan.FromMilliseconds(GetTickCount64());

    static void ReadWindows(PcFacts f)
    {
        var os = Environment.OSVersion;
        f.Windows = os.Version;
        f.ServicePack = int.TryParse(new string(os.ServicePack.Where(char.IsDigit).ToArray()), out int sp) ? sp : 0;
        using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
        using (var ci = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CI\Policy")) f.SMode = ci?.GetValue("SkuPolicyRequired") is 1;
        using (var net = hklm.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full")) f.NetRelease = net?.GetValue("Release") as int?;
        using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
            f.Admin = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        f.OtherAccount = OtherAccount();
        f.FreeMb = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace >> 20;
        f.ExeFound = File.Exists(Installer.InstalledExe);
        f.SurvivedRestart = Directory.Exists(Installer.InstallDir) && Directory.GetCreationTimeUtc(Installer.InstallDir) < StartedUtc;
    }

    /// <summary>The scheduled tasks that are missing or switched off (their XML from schtasks: the same in every language).</summary>
    static List<string> BadTasks()
    {
        var bad = new List<string>();
        foreach (var name in new[] { ScheduledTasks.Tray, ScheduledTasks.Watchdog })
        {
            var (code, xml) = Tool("schtasks.exe", $"/Query /TN \"{ScheduledTasks.Folder}{name}\" /XML", 5000);
            if (code == null) continue; // no answer: nothing claimed
            if (code != 0 || xml.IndexOf("<Enabled>false</Enabled>", StringComparison.OrdinalIgnoreCase) >= 0) bad.Add(name);
        }
        return bad;
    }

    /// <summary>Names of programs that undo every change at a restart, as their services and drivers are called.</summary>
    static readonly string[] FreezerNames = { "Deep Freeze", "DeepFrz", "DFServ", "Reboot Restore", "RollBack Rx", "Shadow Defender", "Time Freeze", "Drive Vaccine", "Returnil", "SmartShield", "Clean Slate", "HDGuard", "Windows SteadyState" };

    static void ReadServices(PcFacts f)
    {
        var all = ServiceController.GetServices();
        var spooler = all.FirstOrDefault(s => s.ServiceName.Equals("Spooler", StringComparison.OrdinalIgnoreCase));
        f.Spooler = spooler == null ? "missing" : spooler.StartType == ServiceStartMode.Disabled ? "disabled"
            : spooler.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending ? "running" : "stopped";
        foreach (var s in all.Concat(ServiceController.GetDevices()))
            using (s)
            {
                var hit = FreezerNames.FirstOrDefault(n => s.ServiceName.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0 || s.DisplayName.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);
                if (hit != null) hit = hit is "DeepFrz" or "DFServ" ? "Deep Freeze" : hit;
                if (hit != null && !f.Freezers.Contains(hit)) f.Freezers.Add(hit);
            }
        // Windows' own filter (tills with an "IoT" or "Embedded" Windows).
        try
        {
            foreach (var o in Wmi(@"root\standardcimv2\embedded", "SELECT CurrentEnabled FROM UWF_Filter"))
                if (o["CurrentEnabled"] is true) f.Freezers.Add("Unified Write Filter");
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { } // not on this Windows
    }

    /// <summary>The antivirus programs that are on (Security Center; none on Windows Server).</summary>
    static IEnumerable<string> Antivirus()
    {
        var list = new List<(string Name, bool On)>();
        try
        {
            foreach (var o in Wmi(@"root\SecurityCenter2", "SELECT displayName, productState FROM AntiVirusProduct"))
                list.Add((o["displayName"] as string ?? "", ((Convert.ToUInt32(o["productState"] ?? 0u) >> 12) & 0xF) == 1));
        }
        catch (ManagementException) { }
        var on = list.Where(x => x.On && x.Name.Length > 0).ToList();
        return (on.Count > 0 ? on : list.Where(x => x.Name.Length > 0)).Select(x => x.Name).Distinct();
    }

    static IEnumerable<ManagementBaseObject> Wmi(string scope, string query)
    {
        using var s = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(5), ReturnImmediately = true });
        foreach (var o in s.Get()) yield return o;
    }

    /// <summary>A Windows tool with its output and a time limit. Code null: it did not answer.</summary>
    static (int? Code, string Out) Tool(string exe, string args, int limit)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(limit)) { try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } return (null, ""); }
        return (p.ExitCode, o.Wait(1000) ? o.Result : "");
    }

    // ---------- repairs ----------

    public bool Fix(string id, PcFacts f)
    {
        try
        {
            bool ok = Repair(id, f);
            _log.Info($"doctor: repair {id} " + (ok ? "done" : "refused"));
            return ok;
        }
        catch (Exception ex)
        {
            _log.Warn($"doctor: repair {id} failed: {ex.GetType().Name} {ex.Message}");
            return false;
        }
    }

    bool Repair(string id, PcFacts f)
    {
        switch (id)
        {
            case Doctor.SpoolerOff:
                if (f.Spooler == "disabled" && Tool("sc.exe", "config Spooler start= auto", 5000).Code != 0) return false;
                using (var s = new ServiceController("Spooler"))
                {
                    s.Start();
                    s.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                }
                return true;
            case Doctor.PrinterDirect:
                // The program's watcher does it within 5 s, and remembers how the printer was for «إزالة». (--doctor --repair on
                // our support's call: the same record, the watchdog puts it back when the program does not listen.)
                if (_reads) { Thread.Sleep(6000); return true; }
                foreach (var p in f.Printers!.Where(p => p.Real && p.Direct)) SpoolWatcher.Arm(_store, p.Name);
                return true;
            case Doctor.PrinterError:
                foreach (var p in Doctor.Ours(f.Printers!).Where(p => p.Paused && !p.Resumed))
                {
                    _hints().Resumed.Add(p.Name);
                    DoctorPrinters.Resume(p.Name);
                }
                return true;
            case Doctor.PrinterOffline:
                foreach (var p in Doctor.Ours(f.Printers!).Where(p => p.SetOffline && !p.Resumed))
                {
                    _hints().Resumed.Add(p.Name);
                    DoctorPrinters.BackOnline(p.Name);
                }
                return true;
            case Doctor.TasksMissing:
                if (!File.Exists(Installer.InstalledExe)) return false;
                ScheduledTasks.Register(_shell, Installer.InstalledExe, Installer.TillUser);
                return true;
            case Doctor.Tls:
                return Roots.Add();
            case Doctor.ClockWrong:
                return SyncClock(_store);
            case Doctor.TwoDesks:
                return _shell.Run(ScheduledTasks.OrphanRestoreScript + "\n" + OldDeskScript).Ok;
        }
        return false;
    }

    const string W32TimeConfig = @"SYSTEM\CurrentControlSet\Services\W32Time\Config";

    /// <summary>
    /// Windows' own time service asks the internet. By itself it refuses to move the clock by more than 15 hours, and a till
    /// with a dead battery starts every morning years ago: that limit is lifted for this one time. What it was is on disk first,
    /// so a program killed in between puts it back at its next start (RestoreClockLimits).
    /// </summary>
    static bool SyncClock(ConfigStore store)
    {
        using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(W32TimeConfig, writable: true);
        var limits = new[] { "MaxPosPhaseCorrection", "MaxNegPhaseCorrection" }.Where(n => k?.GetValue(n) is int).ToDictionary(n => n, n => (int)k!.GetValue(n)!);
        if (limits.Count > 0 && store.Current.ClockLimits == null) store.Update(c => c.ClockLimits = limits);
        Tool("sc.exe", "start W32Time", 4000); // already running is fine
        try
        {
            foreach (var l in limits) k!.SetValue(l.Key, -1, Microsoft.Win32.RegistryValueKind.DWord); // 0xFFFFFFFF: any
            Tool("w32tm.exe", "/config /update", 4000);
            // Just started, the service may not have found its time servers yet: a second try finds them.
            return Tool("w32tm.exe", "/resync /force", 6000).Code == 0 || Tool("w32tm.exe", "/resync /rediscover", 8000).Code == 0;
        }
        finally { RestoreClockLimits(store); }
    }

    /// <summary>Puts Windows' limits for its clock back as they were before SyncClock (nothing to do: the usual case).</summary>
    public static void RestoreClockLimits(ConfigStore store)
    {
        if (store.Current.ClockLimits is not { } limits) return;
        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(W32TimeConfig, writable: true))
            if (k != null) foreach (var l in limits) k.SetValue(l.Key, l.Value, Microsoft.Win32.RegistryValueKind.DWord);
        store.Update(c => c.ClockLimits = null);
        Tool("w32tm.exe", "/config /update", 4000);
    }

    /// <summary>After every printer is back on its own port: the raw queues and DAYMAN ports of Desk 1 and 2 go.</summary>
    const string OldDeskScript =
        "$left = @(Get-WmiObject Win32_Printer | Where-Object { $_.PortName -like 'DAYMAN_*' -and $_.Name -notlike 'Dayman Raw (*' })\n" +
        "if ($left.Count -gt 0) { throw 'a printer is still on a dayman port' }\n" +
        "Get-WmiObject Win32_Printer | Where-Object { $_.Name -like 'Dayman Raw (*' } | ForEach-Object { $_.Delete() }\n" +
        "Start-Sleep -Seconds 2\n" +
        "Get-WmiObject Win32_TCPIPPrinterPort | Where-Object { $_.Name -like 'DAYMAN_*' } | ForEach-Object { try { $_.Delete() } catch { } }";

    public static string WindowsName => $"Windows {Environment.OSVersion.Version} {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}";

    /// <summary>
    /// `DaymanDesk.exe --doctor &lt;out.json&gt; [--repair] [--no-paper] [--listen]`: one examination written to a file, for CI and for
    /// our support on a call. Nothing is changed without --repair.
    /// </summary>
    public static int Command(string outFile, string[] args)
    {
        var watch = Stopwatch.StartNew();
        var log = new RollingLog(Path.Combine(Path.GetTempPath(), "dayman-doctor"));
        ConfigStore store;
        try { store = new ConfigStore(Path.Combine(Runtime.DataDir, "config.json"), migrateNow: false) { MemoryOnly = Runtime.ProgramRuns() }; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { store = new ConfigStore(Path.Combine(Path.GetTempPath(), "dayman-doctor", "config.json")); }
        using var watchPos = args.Contains("--no-paper") ? new PosWatch() : null;
        if (watchPos != null) Thread.Sleep(3000);
        var hints = new DoctorHints { NoPaper = watchPos != null, NetworkPrinting = watchPos?.Programs ?? new List<string>() };
        var pc = new DoctorPc(store, log, new PowerShellShell(log, 20_000), () => hints, store.Current.Listen || args.Contains("--listen"), reads: false);
        PcFacts? last = null;
        var found = Doctor.Run(new Remember(pc, f => last = f), args.Contains("--repair"));
        File.WriteAllText(outFile, JsonSerializer.Serialize(new
        {
            ms = watch.ElapsedMilliseconds, version = Runtime.Version, windows = WindowsName, timedOut = last!.TimedOut, problems = Doctor.Ids(found),
            findings = found.Select(x => new { id = x.Id, state = x.State.ToString().ToLowerInvariant(), title = x.Title, next = x.Next, detail = x.Detail }),
            printers = last.Printers?.Select(p => new { p.Name, p.Port, p.Real, p.Virtual, p.Direct, p.Paused, p.Offline, p.Error, p.PaperOut, p.Waiting, p.Default }),
            facts = new { last.Spooler, last.ServerOk, last.ServerStatus, last.Internet, last.DnsOk, last.NetworkUp, last.Tls, last.NetRelease, last.FreeMb, last.Antivirus, last.Freezers, last.NetworkPrinting, last.Opos, last.Serial, last.SurvivedRestart },
        }, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return 0;
    }

    sealed class Remember : IDoctorPc
    {
        readonly IDoctorPc _pc;
        readonly Action<PcFacts> _seen;
        public Remember(IDoctorPc pc, Action<PcFacts> seen) { _pc = pc; _seen = seen; }
        public PcFacts Collect() { var f = _pc.Collect(); _seen(f); return f; }
        public bool Fix(string id, PcFacts facts) => _pc.Fix(id, facts);
    }
}
