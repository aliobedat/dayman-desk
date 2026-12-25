using System.Diagnostics;
using System.Text;

namespace DaymanDesk.Core;

public sealed record ShellResult(int ExitCode, string Stdout, string Stderr)
{
    public bool Ok => ExitCode == 0;
}

public interface IShell
{
    ShellResult Run(string script);
}

/// <summary>
/// Runs Windows PowerShell with the script passed as -EncodedCommand (no quoting problems). WO-95: every script works
/// on PowerShell 2.0 (Windows 7) to 5.1: WMI, netsh and schtasks only, no cmdlet of Windows 8 or later.
/// </summary>
public sealed class PowerShellShell : IShell
{
    readonly RollingLog? _log;
    readonly int _timeoutMs;
    /// <param name="timeoutMs">90 s for printer changes; longer only for downloads (the OCR languages).</param>
    public PowerShellShell(RollingLog? log, int timeoutMs = 90_000) { _log = log; _timeoutMs = timeoutMs; }

    public const string Prelude =
        "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8;\n";

    public ShellResult Run(string script)
    {
        _log?.Info("ps> " + script.Replace("\n", " ; "));
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(Prelude + script));
        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        try
        {
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(_timeoutMs))
            {
                try { p.Kill(); } catch { }
                _log?.Error("ps timeout");
                return new ShellResult(-1, "", "timeout");
            }
            var r = new ShellResult(p.ExitCode, outTask.Result.Trim(), errTask.Result.Trim());
            if (r.Ok) _log?.Info("ps ok" + (r.Stdout.Length > 0 ? ": " + Trunc(r.Stdout) : ""));
            else _log?.Error($"ps exit {r.ExitCode}: {Trunc(r.Stderr)}");
            return r;
        }
        catch (Exception ex)
        {
            _log?.Error("ps start failed: " + ex.Message);
            return new ShellResult(-1, "", ex.Message);
        }
    }

    static string Trunc(string s) => s.Length > 600 ? s[..600] + "..." : s;
}

/// <summary>A Windows printer queue. Host/PortNumber/Protocol: its port when it is a Standard TCP/IP port (1 = RAW).</summary>
public sealed record PrinterInfo(string Name, string PortName, string DriverName, string? Host = null, int PortNumber = 0, int Protocol = 0)
{
    public bool RawTcp => !string.IsNullOrWhiteSpace(Host) && PortNumber > 0 && Protocol == 1;

    /// <summary>
    /// WO-91: why this queue can never be a receipt printer (PDF/XPS writers, OneNote, fax, a shared printer of another
    /// PC, the nul port), or null. The list shows it with this note and «تشغيل» refuses it.
    /// </summary>
    public string? Unsupported
    {
        get
        {
            string port = PortName.Trim(), name = Name, driver = DriverName;
            if (name.StartsWith(@"\\", StringComparison.Ordinal) || port.StartsWith(@"\\", StringComparison.Ordinal))
                return "طابعة مشتركة من جهاز آخر: ثبّت البرنامج على الجهاز الموصولة به";
            if (port.StartsWith("PORTPROMPT:", StringComparison.OrdinalIgnoreCase) || port.StartsWith("XPSPort:", StringComparison.OrdinalIgnoreCase)
                || driver.Contains("PDF", StringComparison.OrdinalIgnoreCase) || driver.Contains("XPS", StringComparison.OrdinalIgnoreCase))
                return "تحفظ ملفاً ولا تطبع ورقاً";
            if (name.Contains("OneNote", StringComparison.OrdinalIgnoreCase) || driver.Contains("OneNote", StringComparison.OrdinalIgnoreCase))
                return "OneNote ليست طابعة";
            if (port.StartsWith("SHRFAX:", StringComparison.OrdinalIgnoreCase) || driver.Contains("Fax", StringComparison.OrdinalIgnoreCase))
                return "فاكس ليس طابعة فواتير";
            if (port.Equals("nul:", StringComparison.OrdinalIgnoreCase) || port.Equals("nul", StringComparison.OrdinalIgnoreCase))
                return "لا منفذ لها";
            return null;
        }
    }

    /// <summary>The FILE: port prints to a file: allowed (for tests on an office PC), with a note.</summary>
    public bool FilePort => PortName.Trim().Equals("FILE:", StringComparison.OrdinalIgnoreCase);
}

public sealed class SetupException : Exception
{
    public SetupException(string arabic, string? detail = null, string id = "setup") : base(arabic + (detail != null ? "\n" + detail : "")) { Arabic = arabic; Id = id; }
    public string Arabic { get; }
    /// <summary>What was refused, in a word, for the owner's report to us.</summary>
    public string Id { get; }
}

/// <summary>
/// The port switch, per receipt printer (WO-89): each POS printer goes to DAYMAN_&lt;port&gt; (127.0.0.1:port), a raw
/// queue keeps its original port. Every change can be undone with Restore/Uninstall, and Install undoes itself on
/// any failure.
/// </summary>
public sealed class PrinterSetup
{
    public const string GenericDriver = "Generic / Text Only";
    public const string FirewallRule = "DaymanDeskNetwork";
    readonly IShell _sh;
    readonly RollingLog? _log;

    public PrinterSetup(IShell sh, RollingLog? log) { _sh = sh; _log = log; }

    /// <summary>A PowerShell single-quoted literal. PowerShell also treats curly quotes as quotes.</summary>
    public static string Q(string s)
    {
        var sb = new StringBuilder("'");
        foreach (char c in s)
        {
            if (c == '\'' || c == '‘' || c == '’' || c == '‚' || c == '‛') sb.Append(c);
            sb.Append(c);
        }
        return sb.Append('\'').ToString();
    }

    /// <summary>
    /// Every queue with its port, one tab-separated line each (PowerShell 2.0 has no ConvertTo-Json): name, port,
    /// driver, and for a Standard TCP/IP port its host, port number and protocol (1 = RAW).
    /// </summary>
    public const string ListScript =
        "$tp = @{}; Get-WmiObject Win32_TCPIPPrinterPort | ForEach-Object { $tp[$_.Name] = $_ }\n" +
        "Get-WmiObject Win32_Printer | ForEach-Object { $q = $tp[$_.PortName]; " +
        "@($_.Name, $_.PortName, $_.DriverName, [string]$q.HostAddress, [string][int]$q.PortNumber, [string][int]$q.Protocol) -join \"`t\" }";

    /// <summary>$p: the one queue with this exact name (WMI, no WQL escaping), else the script fails.</summary>
    static string Printer(string name) =>
        $"$p = @(Get-WmiObject Win32_Printer | Where-Object {{ $_.Name -eq {Q(name)} }}); if ($p.Count -ne 1) {{ throw 'printer not found' }}; ";

    public static string GetPortScript(string printer) => Printer(printer) + "$p[0].PortName";

    public static string SetPortScript(string printer, string port) =>
        Printer(printer) + $"$p[0].PortName = {Q(port)}; [void]$p[0].Put()";

    /// <summary>A WMI class with its privileges on (adding drivers, queues and ports needs them).</summary>
    static string Cls(string name) => $"$c = [wmiclass]'{name}'; $c.Scope.Options.EnablePrivileges = $true; ";

    public static string AddDriverScript() =>
        $"if (-not @(Get-WmiObject Win32_PrinterDriver | Where-Object {{ $_.Name -like {Q(GenericDriver + ",*")} }}).Count) {{ " +
        Cls("Win32_PrinterDriver") + $"$d = $c.CreateInstance(); $d.Name = {Q(GenericDriver)}; $r = $c.AddPrinterDriver($d); " +
        "if ($r.ReturnValue -ne 0) { throw \"AddPrinterDriver $($r.ReturnValue)\" } }";

    public static string AddQueueScript(string name, string port) =>
        $"if (-not @(Get-WmiObject Win32_Printer | Where-Object {{ $_.Name -eq {Q(name)} }}).Count) {{ " +
        Cls("Win32_Printer") + $"$n = $c.CreateInstance(); $n.DeviceID = {Q(name)}; $n.DriverName = {Q(GenericDriver)}; " +
        $"$n.PortName = {Q(port)}; $n.Network = $false; $n.Shared = $false; [void]$n.Put() }}";

    public static string AddTcpPortScript(string name, int port) =>
        $"if (-not @(Get-WmiObject Win32_TCPIPPrinterPort | Where-Object {{ $_.Name -eq {Q(name)} }}).Count) {{ " +
        Cls("Win32_TCPIPPrinterPort") + $"$n = $c.CreateInstance(); $n.Name = {Q(name)}; $n.Protocol = 1; " +
        $"$n.HostAddress = '127.0.0.1'; $n.PortNumber = {port.ToString(System.Globalization.CultureInfo.InvariantCulture)}; $n.SNMPEnabled = $false; [void]$n.Put() }}";

    public List<PrinterInfo> ListPrinters()
    {
        var r = _sh.Run(ListScript);
        if (!r.Ok) throw new SetupException("تعذّرت قراءة قائمة الطابعات.", r.Stderr);
        return ParsePrinters(r.Stdout);
    }

    /// <summary>The lines of ListScript.</summary>
    public static List<PrinterInfo> ParsePrinters(string text)
    {
        var list = new List<PrinterInfo>();
        foreach (var line in (text ?? "").Split('\n'))
        {
            var f = line.TrimEnd('\r').Split('\t');
            if (f.Length < 3 || f[0].Length == 0) continue;
            string F(int i) => i < f.Length ? f[i].Trim() : "";
            int N(int i) => int.TryParse(F(i), out var n) ? n : 0;
            list.Add(new PrinterInfo(f[0], F(1), F(2), F(3).Length > 0 ? F(3) : null, N(4), N(5)));
        }
        return list;
    }

    public string? GetPort(string printer)
    {
        var r = _sh.Run(GetPortScript(printer));
        return r.Ok ? r.Stdout.Trim() : null;
    }

    /// <summary>
    /// WO-91: true only when Windows answers that the printer does not exist (deleted after the install), as opposed
    /// to a port that could not be read (then the restore is not confirmed).
    /// </summary>
    public bool Missing(string printer)
    {
        // A stopped spooler lists no printer at all: that is «unreadable», never «missing».
        var r = _sh.Run(MissingScript(printer));
        bool missing = r.Ok && r.Stdout.Trim() == "missing";
        if (missing) SkippedMissing = true;
        return missing;
    }

    public static string MissingScript(string printer) =>
        "if ((Get-Service -Name Spooler).Status -ne 'Running') { 'spooler' } " +
        $"elseif (@(Get-WmiObject Win32_Printer -ErrorAction Stop | ForEach-Object {{ $_.Name }}) -contains {Q(printer)}) {{ 'present' }} else {{ 'missing' }}";

    /// <summary>WO-91: a restore since the last reset skipped a printer deleted from Windows (the watchdog keeps watching).</summary>
    public bool SkippedMissing { get; set; }

    /// <summary>The smallest listen port from 9100 that is not taken.</summary>
    public static int FreePort(IEnumerable<int> taken)
    {
        var t = new HashSet<int>(taken);
        int p = DeskConfig.ListenPort;
        while (t.Contains(p)) p++;
        return p;
    }

    /// <summary>
    /// Installs the interception for every printer in <paramref name="printers"/>. <paramref name="startListener"/>
    /// must start the route's 127.0.0.1 listener and return true before its POS printer is moved to it.
    /// All or nothing: any failure restores every printer.
    /// </summary>
    public void Install(ConfigStore store, IReadOnlyList<string> printers, Func<PrinterRoute, bool> startListener)
    {
        var names = printers.Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        if (names.Count == 0) throw new SetupException("اختر طابعة فواتير واحدة على الأقل.");
        var cfg = store.Current;
        var old = cfg.Printers.ToList();
        if (cfg.Active && !old.Select(r => r.PrinterName ?? "").OrderBy(x => x).SequenceEqual(names.OrderBy(x => x)))
            throw new SetupException("دايماً ديسك يعمل على طابعات أخرى. أوقفه أولاً من «إيقاف وإرجاع الطابعة».");
        // A printer of an earlier set that is still on a DAYMAN port would lose its original port if dropped.
        foreach (var r in old.Where(r => r.PrinterName != null && !names.Contains(r.PrinterName)))
            if (DeskConfig.IsDaymanPort(GetPort(r.PrinterName!)))
                throw new SetupException($"الطابعة «{r.PrinterName}» ما زالت موجّهة لدايماً ديسك. اضغط «إيقاف وإرجاع الطابعة» أولاً.");

        var list = ListPrinters();
        var taken = new List<int>();
        if (cfg.Network.Enabled) taken.Add(cfg.Network.ListenPort);
        var routes = new List<PrinterRoute>();
        foreach (var name in names)
        {
            var p = list.FirstOrDefault(x => x.Name == name) ?? throw new SetupException($"لم تُوجد الطابعة «{name}».");
            if (p.Name.StartsWith("Dayman Raw (", StringComparison.Ordinal))
                throw new SetupException("اختر طابعة الفواتير نفسها، لا طابعة دايماً.");
            if (p.Unsupported is { } why)
                throw new SetupException($"«{name}» لا تصلح طابعةَ فواتير ({why}). اختر طابعة الفواتير الحقيقية.");
            if (p.FilePort) _log?.Warn($"install: «{name}» prints to FILE: (a test setup, not a shop printer)");
            var known = old.FirstOrDefault(r => r.PrinterName == name);
            PrinterRoute route;
            if (DeskConfig.IsDaymanPort(p.PortName))
            {
                if (known == null || string.IsNullOrEmpty(known.OriginalPort))
                    throw new SetupException($"الطابعة «{name}» موجّهة لدايماً ديسك ولا يُعرف منفذها الأصلي. أعد منفذها يدوياً من إعدادات الطابعة.");
                route = known;
            }
            else
            {
                route = new PrinterRoute
                {
                    PrinterName = name, OriginalPort = p.PortName, OriginalDriver = p.DriverName, RawQueueName = DeskConfig.RawQueueFor(name),
                    DirectHost = p.RawTcp ? p.Host!.Trim() : null, DirectPort = p.RawTcp ? p.PortNumber : 0,
                    ListenPort = known?.ListenPort ?? 0,
                };
            }
            if (route.ListenPort == 0 || taken.Contains(route.ListenPort)) route.ListenPort = FreePort(taken);
            taken.Add(route.ListenPort);
            routes.Add(route);
        }
        // Saved before any change: Restore and the watchdog need every original port.
        store.Update(c => c.Printers = routes);
        _log?.Info("install: " + string.Join(", ", routes.Select(r => $"{r.OriginalPort} ({r.OriginalDriver}) -> {r.TcpPortName}{(r.DirectHost != null ? " direct" : "")}")));
        foreach (var r in old.Where(r => r.RawQueueName != null && !names.Contains(r.PrinterName ?? "")))
            _sh.Run(RemoveQueueScript(r.RawQueueName!)); // an earlier set's raw queue; its printer is already restored

        try
        {
            Must(AddDriverScript(), "تعذّر تثبيت تعريف Generic / Text Only.");
            foreach (var r in routes)
            {
                Must(AddQueueScript(r.RawQueueName!, r.OriginalPort!), $"تعذّر إنشاء طابعة دايماً على المنفذ الأصلي للطابعة «{r.PrinterName}».");
                Must(AddTcpPortScript(r.TcpPortName, r.ListenPort), $"تعذّر إنشاء المنفذ 127.0.0.1:{r.ListenPort}.");
            }
            foreach (var r in routes)
            {
                int wanted = r.ListenPort;
                if (!Listen(r, taken, startListener))
                    throw new SetupException($"المنفذ {wanted} على هذا الجهاز مستخدم من برنامج آخر.");
                taken.Add(r.ListenPort);
            }
            // Moving the POS printers is the last step, once every listener runs.
            foreach (var r in routes)
                Must(SetPortScript(r.PrinterName!, r.TcpPortName),
                    $"تعذّر توجيه الطابعة «{r.PrinterName}» إلى دايماً ديسك.");
            store.Update(c => c.Active = true);
            _log?.Info("install: done");
        }
        catch (Exception ex)
        {
            _log?.Error("install failed, rolling back: " + ex.Message);
            try { Uninstall(store); } catch (Exception rex) { _log?.Error("rollback failed: " + rex.Message); }
            // WO-135: a refused step is most often the antivirus: name it and the folders to exclude.
            string hint = AntivirusHint(AntivirusNames(_sh));
            if (ex is SetupException se) throw new SetupException(se.Arabic + "\n\n" + hint);
            throw new SetupException("حدث خطأ أثناء التشغيل وأُعيدت الطابعات كما كانت.\n\n" + hint, ex.Message);
        }
    }

    /// <summary>
    /// WO-135: starts the route's listener; when another program holds its port, tries the next 10 ports not in
    /// <paramref name="taken"/>, each with its DAYMAN_&lt;port&gt; TCP port created first. The route keeps the port
    /// that worked (changed in place; the caller saves the config and moves the printer to it).
    /// </summary>
    public bool Listen(PrinterRoute route, IEnumerable<int> taken, Func<PrinterRoute, bool> start)
    {
        if (start(route)) return true;
        int first = route.ListenPort;
        var used = new HashSet<int>(taken);
        for (int p = first + 1; p <= first + 10; p++)
        {
            if (used.Contains(p) || !_sh.Run(AddTcpPortScript(DeskConfig.PortNameFor(p), p)).Ok) continue;
            route.ListenPort = p;
            if (start(route)) { _log?.Warn($"port {first} is taken by another program: «{route.PrinterName}» listens on {p}"); return true; }
        }
        route.ListenPort = first;
        return false;
    }

    /// <summary>WO-135: the antivirus products Windows knows (Security Center; none on Windows Server), comma-separated.</summary>
    public const string AntivirusScript =
        "@(Get-WmiObject -Namespace root\\SecurityCenter2 -Class AntiVirusProduct | ForEach-Object { $_.displayName }) -join ', '";

    public static string? AntivirusNames(IShell sh)
    {
        var r = sh.Run(AntivirusScript);
        var names = r.Ok ? r.Stdout.Trim() : "";
        return names.Length > 0 ? names : null;
    }

    /// <summary>WO-135: what to do when the antivirus blocks the program, naming it when known.</summary>
    public static string AntivirusHint(string? names) =>
        $"إن كان برنامج الحماية{(names != null ? $" ({names})" : "")} يمنع دايماً ديسك فأضف هذين المجلدين إلى استثناءاته ثم أعد المحاولة: "
        + @"C:\Program Files\DaymanDesk و C:\ProgramData\DaymanDesk";

    public static string RemoveQueueScript(string raw) =>
        $"Get-WmiObject Win32_Printer | Where-Object {{ $_.Name -eq {Q(raw)} }} | ForEach-Object {{ $_.Delete() }}";

    void Must(string script, string arabic)
    {
        var r = _sh.Run(script);
        if (!r.Ok) throw new SetupException(arabic, r.Stderr);
    }

    /// <summary>
    /// Puts the route's POS printer back on its original port if it is on a DAYMAN port, and confirms it by reading
    /// the port again. Returns true if it changed it. Throws when the port cannot be read or is not the original after.
    /// </summary>
    public bool Restore(PrinterRoute route)
    {
        if (route.Lan || string.IsNullOrEmpty(route.PrinterName) || string.IsNullOrEmpty(route.OriginalPort)) return false;
        var port = GetPort(route.PrinterName);
        if (port == null)
        {
            bool skipped = SkippedMissing;
            if (Missing(route.PrinterName))
            {
                if (RestoreByPort(route)) { SkippedMissing = skipped; return true; }
                _log?.Warn($"printer «{route.PrinterName}» no longer exists: nothing to restore");
                return false;
            }
        }
        if (port == null) throw new SetupException($"تعذّرت قراءة منفذ الطابعة «{route.PrinterName}»، فلم نتأكد من إرجاعها.");
        if (!DeskConfig.IsDaymanPort(port)) return false;
        var r = _sh.Run(SetPortScript(route.PrinterName, route.OriginalPort));
        if (!r.Ok) throw new SetupException("تعذّر إرجاع الطابعة إلى منفذها الأصلي: " + route.OriginalPort, r.Stderr);
        var after = GetPort(route.PrinterName);
        if (after != route.OriginalPort)
            throw new SetupException("لم نتأكد من إرجاع الطابعة إلى منفذها الأصلي: " + route.OriginalPort, "port now: " + (after ?? "unreadable"));
        _log?.Info("restored original port " + route.OriginalPort);
        return true;
    }

    /// <summary>
    /// WO-135: the route's printer name is gone (renamed by a technician or a driver reinstall). Every queue still on the
    /// route's DAYMAN port goes back to the original port, confirmed, and the route takes the first one's name.
    /// </summary>
    bool RestoreByPort(PrinterRoute route)
    {
        var onPort = ListPrinters().Where(p => p.PortName == route.TcpPortName && !p.Name.StartsWith("Dayman Raw (", StringComparison.Ordinal)).ToList();
        if (onPort.Count == 0) return false;
        foreach (var p in onPort)
        {
            var r = _sh.Run(SetPortScript(p.Name, route.OriginalPort!));
            if (!r.Ok || GetPort(p.Name) != route.OriginalPort)
                throw new SetupException($"لم نتأكد من إرجاع الطابعة «{p.Name}» إلى منفذها الأصلي: " + route.OriginalPort, r.Stderr);
            _log?.Warn($"printer «{route.PrinterName}» renamed to «{p.Name}»: found on {route.TcpPortName}, original port {route.OriginalPort} restored");
        }
        route.PrinterName = onPort[0].Name;
        return true;
    }

    /// <summary>Restores every printer, trying all of them; throws the first failure after the last one was tried.</summary>
    public bool Restore(DeskConfig cfg)
    {
        bool any = false;
        SetupException? first = null;
        foreach (var r in cfg.Printers.ToList())
        {
            try { any |= Restore(r); }
            catch (SetupException ex) { first ??= ex; _log?.Error("restore " + r.PrinterName + ": " + ex.Message); }
        }
        if (first != null) throw first;
        return any;
    }

    /// <summary>
    /// Moves each POS printer whose listener runs to its DAYMAN port. WO-135: a printer found on another real port than
    /// its OriginalPort (USB re-plugged as USB002, a driver reinstall, Windows Update) keeps that port as its original:
    /// the raw queue moves to it first, and <paramref name="portChanged"/> gets "old -> new" (the route is changed in
    /// place; the caller saves the config).
    /// </summary>
    public bool Assign(DeskConfig cfg, Func<PrinterRoute, bool> listening, Action<PrinterRoute, string>? portChanged = null)
    {
        if (!cfg.Active) return false;
        bool any = false;
        // WO-135: one PowerShell for every printer's port (it runs at each heartbeat); a missing name is skipped.
        var ports = new Dictionary<string, string>();
        foreach (var p in ListPrinters()) ports[p.Name] = p.PortName;
        foreach (var route in cfg.Printers.ToList())
        {
            if (string.IsNullOrEmpty(route.PrinterName) || !listening(route)) continue;
            if (!ports.TryGetValue(route.PrinterName, out var port) || port == route.TcpPortName) continue;
            if (!DeskConfig.IsDaymanPort(port) && !string.IsNullOrEmpty(route.OriginalPort) && port != route.OriginalPort)
            {
                if (route.RawQueueName != null)
                {
                    var q = _sh.Run(SetPortScript(route.RawQueueName, port));
                    if (!q.Ok) throw new SetupException($"تعذّر نقل طابعة دايماً إلى المنفذ الجديد للطابعة «{route.PrinterName}» ({port}).", q.Stderr);
                }
                string change = $"{route.OriginalPort} -> {port}";
                _log?.Warn($"printer «{route.PrinterName}» moved to another port: {change}");
                route.OriginalPort = port;
                // The old direct TCP/IP address no longer is this printer: forward through the raw queue on the new port.
                route.DirectHost = null; route.DirectPort = 0;
                portChanged?.Invoke(route, change);
            }
            var r = _sh.Run(SetPortScript(route.PrinterName, route.TcpPortName));
            if (!r.Ok) throw new SetupException($"تعذّر توجيه الطابعة «{route.PrinterName}» إلى دايماً ديسك.", r.Stderr);
            _log?.Info("assigned " + route.TcpPortName);
            any = true;
        }
        return any;
    }

    /// <summary>
    /// Restores every printer port and, only once all are confirmed, removes the raw queues and the DAYMAN ports.
    /// Printers only: «وضع الشبكة» (its listener and firewall rule) is left as it is, so an install rollback never
    /// touches it. Throws (and leaves everything in place) when a restore is not confirmed. Safe to run twice.
    /// </summary>
    public void Uninstall(ConfigStore store)
    {
        var cfg = store.Current;
        Restore(cfg);
        foreach (var r in cfg.Printers.Where(r => !string.IsNullOrEmpty(r.PrinterName) && !string.IsNullOrEmpty(r.OriginalPort)))
        {
            var port = GetPort(r.PrinterName!);
            if (port == null && Missing(r.PrinterName!)) continue; // deleted from Windows: nothing to restore
            if (port == null || DeskConfig.IsDaymanPort(port))
                throw new SetupException("لم نتأكد من إرجاع الطابعة إلى منفذها الأصلي: " + r.OriginalPort);
        }
        foreach (var r in cfg.Printers.Where(r => !string.IsNullOrEmpty(r.RawQueueName)))
            _sh.Run(RemoveQueueScript(r.RawQueueName!));
        _sh.Run("$used = @(Get-WmiObject Win32_Printer | ForEach-Object { $_.PortName }); " +
                "Get-WmiObject Win32_TCPIPPrinterPort | Where-Object { $_.Name -like 'DAYMAN_*' -and $used -notcontains $_.Name } | " +
                "ForEach-Object { Start-Sleep -Seconds 2; $_.Delete() }");
        store.Update(c => c.Active = false);
    }
}

/// <summary>
/// The inbound rule of «وضع الشبكة»: TCP on its port, from the local subnet only. WO-95: netsh advfirewall (Windows 7 to
/// 11); the removal also deletes the rule 1.x made with New-NetFirewallRule (its display name).
/// </summary>
public static class Firewall
{
    public static readonly string RemoveScript =
        $"& netsh advfirewall firewall delete rule name={PrinterSetup.FirewallRule} | Out-Null; " +
        "& netsh advfirewall firewall delete rule 'name=Dayman Desk network mode' | Out-Null; $global:LASTEXITCODE = 0";

    public static string AddScript(int port) =>
        RemoveScript + "\n" +
        $"& netsh advfirewall firewall add rule name={PrinterSetup.FirewallRule} dir=in action=allow protocol=TCP localport={port.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
        "remoteip=localsubnet profile=any | Out-Null\n" +
        "if ($LASTEXITCODE -ne 0) { throw \"netsh $LASTEXITCODE\" }";
}

/// <summary>The Windows OCR languages (WO-89): Arabic for the labels, English as the fallback (digits still read).</summary>
public static class OcrLanguages
{
    public static readonly string[] Capabilities = { "Language.OCR~~~ar-SA~0.0.1.0", "Language.OCR~~~en-US~0.0.1.0" };

    /// <summary>Adds each missing capability; prints one line per capability; exit 1 when an add failed.</summary>
    public static string InstallScript() =>
        "$failed = $false; $out = @()\n" +
        "foreach ($n in @(" + string.Join(", ", Capabilities.Select(PrinterSetup.Q)) + ")) {\n" +
        "  try {\n" +
        "    $c = Get-WindowsCapability -Online -Name $n\n" +
        "    if ($c.State -eq 'Installed') { $out += \"$n present\" } else { Add-WindowsCapability -Online -Name $n | Out-Null; $out += \"$n added\" }\n" +
        "  } catch { $failed = $true; $out += \"$n failed: $($_.Exception.Message)\" }\n" +
        "}\n" +
        "$out -join '; '\n" +
        "if ($failed) { exit 1 }";
}

/// <summary>The once-a-minute safety net: a POS printer left on its DAYMAN port with nothing listening goes back.</summary>
public static class Watchdog
{
    public static bool Run(DeskConfig cfg, PrinterSetup setup, bool listening, RollingLog log) => Run(cfg, setup, _ => listening, log);

    /// <summary>«وضع الشبكة» is on but nothing listens on its port (the program is not running).</summary>
    public static bool NetworkDown(DeskConfig cfg, Func<int, bool> listening) =>
        cfg.Network.Enabled && !string.IsNullOrEmpty(cfg.Network.PrinterHost) && !listening(cfg.Network.ListenPort);

    /// <summary>Restores each route whose port has no listener. Throws (after trying all) when a restore is not confirmed.</summary>
    public static bool Run(DeskConfig cfg, PrinterSetup setup, Func<int, bool> listening, RollingLog log)
    {
        bool any = false;
        SetupException? first = null;
        foreach (var r in cfg.Printers)
        {
            if (string.IsNullOrEmpty(r.PrinterName) || listening(r.ListenPort)) continue;
            try
            {
                if (setup.Restore(r))
                {
                    log.Warn($"watchdog: nothing listens on {r.ListenPort}, original port restored");
                    any = true;
                }
            }
            catch (SetupException ex) { first ??= ex; }
        }
        if (first != null) throw first;
        return any;
    }
}
