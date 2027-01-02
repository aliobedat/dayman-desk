using System.Globalization;
using System.Reflection;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>Owns the long-lived parts: config, log, listeners, agent, heartbeat.</summary>
sealed partial class Runtime : IDisposable
{
    public static string DataDir => _dataDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DaymanDesk");
    static string? _dataDir;

    /// <summary>WO-101: --screenshots (CI only) runs on a fresh temporary folder, never on a shop's ProgramData\DaymanDesk.</summary>
    public static void UseTempDataDir() =>
        _dataDir = Path.Combine(Path.GetTempPath(), "DaymanDesk-shots-" + Guid.NewGuid().ToString("N"));
    public static string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0";
    static readonly TimeSpan HeartbeatEvery = TimeSpan.FromMinutes(5);

    public readonly RollingLog Log;
    public readonly ConfigStore Cfg;
    public readonly SampleStore Samples;
    public readonly OfflineQueue Queue;
    public readonly IShell Shell;
    public readonly PrinterSetup Setup;
    public readonly PassThroughServer Server;
    public readonly TesseractOcr Ocr;
    /// <summary>The data folder is SYSTEM + Administrators only (WO-96: no auto-update otherwise).</summary>
    public readonly bool DataDirLocked;
    readonly HttpClient _http;
    System.Threading.Timer? _heartbeat;
    public DeskAgent Agent { get; private set; }
    /// <summary>What the self-check may repair in Windows, in this order (DeskAgent.Care.cs).</summary>
    public readonly List<Remedy> Repairs = new();

    public event Action<ReceiptRecord>? ReceiptProcessed;
    public event Action? StateChanged;
    public event Action<FieldConfirmation>? ConfirmationNeeded;
    public event Action<string, string>? UpdateAvailable;
    /// <summary>WO-96: a newer signed exe was downloaded and verified (version, path): the UI thread applies it.</summary>
    public event Action<string, string>? UpdateReady;
    /// <summary>WO-91: the OCR language changed and the learned fields were dropped.</summary>
    public event Action? ReconfirmNeeded;

    public Runtime()
    {
        Directory.CreateDirectory(DataDir);
        Log = new RollingLog(Path.Combine(DataDir, "logs"));
        bool locked = DataDirLocked = Installer.LockDataDir(Log); // before the token is ever written
        Cfg = OpenConfig(Log);
        Samples = new SampleStore(Path.Combine(DataDir, "samples"));
        Queue = new OfflineQueue(Path.Combine(DataDir, "queue.json"), log: Log);
        Shell = new PowerShellShell(Log);
        Setup = new PrinterSetup(Shell, Log);
        Ocr = new TesseractOcr(Log, locked);
        // WO-116b: no proxy auto-detection (offline on .NET Framework it blocks a pool thread on every call).
        // Where the straight way fails and Windows has a proxy, that one is taken.
        var way = new ProxyFallback(new HttpClientHandler { UseProxy = false }, DoctorNet.ThroughProxy);
        way.Changed += proxy => Log.Info("server: reached " + (proxy ? "through the proxy of Windows" : "directly"));
        _http = new HttpClient(way) { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DaymanDesk/" + Version);
        Server = new PassThroughServer(new WinspoolQueue(), Log, OnForwardFailed);
        Server.JobForwarded += OnJob;
        Server.PrinterUnreachable += OnNetworkPrinterUnreachable;
        Queues = new SpoolWatcher(Cfg, Log, new DriverSlip(Cfg, Log, DataDir));
        Queues.JobRead += OnQueueJob;
        // (Not on the watcher's thread: the slip may go behind the receipt's second copy, and that asks the watcher.)
        Queues.SlipLost += j => Task.Run(() => Agent.SlipLost(j.Printer));
        Queues.Changed += () => StateChanged?.Invoke();
        Queues.Adapted += what => _ = Agent.AdaptedAsync(what);
        Repairs.Add(new Remedy("reader_again", new[] { DeskAgent.Missed.Unreadable, DeskAgent.Missed.UnsureTotal, DeskAgent.Missed.UnsureNumber, DeskAgent.Missed.Error, SelfCare.Slow },
            _ => Ocr.RestartAsync()));
        // Before anything is read: a signed pack, or the program's own knowledge.
        Log.Info("engine: " + EnginePack.Start(EngineDir, Version));
        Agent = BuildAgent();
        if (Cfg.TokenUnreadable) Agent.SetProblem(Problems.TokenUnreadable);
    }

    /// <summary>
    /// config.json with the token sealed by DPAPI. A plain v0 token is sealed only by MigrateToken, once this
    /// version runs from Program Files: if the self-install fails, the old installed copy still reads it.
    /// </summary>
    public static ConfigStore OpenConfig(RollingLog log)
    {
        var store = new ConfigStore(Path.Combine(DataDir, "config.json"), new DpapiProtector(), migrateNow: false);
        if (store.LoadProblem != null) log.Error("config unreadable: " + store.LoadProblem);
        if (store.LoadedFromBackup) log.Warn("config.json unreadable: loaded config.json.bak");
        if (store.TokenUnreadable) log.Error("device token could not be opened (DPAPI): pair again");
        return store;
    }

    /// <summary>Seals a plain v0 token. Call only when this version is the installed one.</summary>
    void MigrateToken()
    {
        bool wasMigrated = Cfg.TokenMigrated;
        if (!Cfg.MigrateToken()) Log.Warn("device token not sealed yet (DPAPI failed): plain v0 token kept, retried on the next save");
        else if (Cfg.TokenMigrated && !wasMigrated) Log.Info("device token sealed with DPAPI (migrated from plain)");
    }

    DeskAgent BuildAgent()
    {
        // https only; the end-to-end test's own server on this PC is plain http.
        var url = Cfg.Current.ServerUrl;
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !(url.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) && Environment.GetEnvironmentVariable("CI") == "true")) url = DeskApiClient.DefaultBaseUrl;
        var a = new DeskAgent(Cfg, new DeskApiClient(_http, url), Queue, Log, PrintSlipIfCurrent, Version, ocr: Ocr) { RenderMetafile = MetafileRenderer.Render, DecodePicture = MetafileRenderer.Picture, Fonts = () => _fonts.Value, Repairs = Repairs,
            Watch = new WatchLog(WatchDir), Cases = new CaseBook(Path.Combine(DataDir, "cases")), Days = new DayBook(Path.Combine(DataDir, "days.json")), DriverOf = p => Cfg.Read(c => c.PrinterPlaces.TryGetValue(p, out var at) ? at.Substring(at.LastIndexOf('|') + 1) : "") };
        a.ReceiptProcessed += r => { ReceiptProcessed?.Invoke(r); StateChanged?.Invoke(); };
        a.ConfirmationNeeded += p => ConfirmationNeeded?.Invoke(p);
        a.UpdateAvailable += (v, u) => UpdateAvailable?.Invoke(v, u);
        a.EngineNamed += (v, u) => _ = EngineAsync(v, u);
        a.ReconfirmNeeded += () => { ReconfirmNeeded?.Invoke(); StateChanged?.Invoke(); };
        return a;
    }

    static string EngineDir => Path.Combine(DataDir, "engine");
    (string?, string?)? _engine;
    DateTimeOffset _engineNext = DateTimeOffset.MinValue;

    /// <summary>The pack that the server names comes here once, and waits for the next start; none named takes it back.</summary>
    async Task EngineAsync(string? version, string? url)
    {
        if (!DataDirLocked || _engine == (version, url) || DateTimeOffset.UtcNow < _engineNext) return;
        _engineNext = DateTimeOffset.UtcNow.AddHours(1);
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DaymanDesk/" + Version);
            if (await EnginePack.SyncAsync(http, EngineDir, version, url).ConfigureAwait(false) is { } what) Log.Info("engine: " + what);
            _engine = (version, url);
            _engineNext = DateTimeOffset.MinValue;
        }
        catch (Exception ex) { Log.Warn("engine: not fetched, again within the hour: " + ex.GetType().Name); }
    }

    /// <summary>What the watch wrote, a file a day.</summary>
    public string WatchDir => Path.Combine(DataDir, "watch");

    /// <summary>Only an absolute https URL; a new host means pairing again. Returns false when refused.</summary>
    public bool SetServerUrl(string url)
    {
        if (!Cfg.SetServerUrl(url)) return false;
        Agent = BuildAgent();
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>True while at least one Windows printer or «وضع الشبكة» runs through the program.</summary>
    public bool On => (Cfg.Current.Active && Cfg.Current.Printers.Any(r => Server.IsRunning(r.Id)))
        || (Cfg.Current.Network.Route() is { } n && Server.IsRunning(n.Id)) || Queues.Printers.Count > 0;

    /// <summary>
    /// At program start: listen first, then (if the owner left it on) point the POS printers at us. WO-116b: after an
    /// auto-update (<paramref name="updatedFrom"/>) the previous version is told as soon as we listen, before the PowerShell.
    /// </summary>
    public void Start(string? updatedFrom = null)
    {
        var cfg = Cfg.Current;
        Log.Info($"start v{Version}, {(cfg.Listen ? "listening" : "active " + cfg.Active)}, printers {cfg.Printers.Count}, network {cfg.Network.Enabled}, paired {cfg.Paired}");
        if (Installer.RunningInstalled) MigrateToken();
        try { DoctorPc.RestoreClockLimits(Cfg); }
        catch (Exception ex) { Log.Warn("clock limits: " + ex.Message); }
        if (cfg.Listen) StartListening(); // before the install below: no receipt is missed meanwhile
        if (cfg.Active || cfg.Network.Enabled || cfg.Listen)
        {
            // An update: the owner closed the old version and ran the new file from Downloads. Install it over the
            // old copy so the tasks start this version. A failure keeps the old copy and its tasks (still safe).
            if (!Installer.RunningInstalled)
            {
                // The watchdog runs the installed exe for under a second each minute: retry a locked file.
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        Installer.EnsureInstalled(Shell, Log);
                        Log.Info("update: installed this version to Program Files");
                        Agent.ClearProblem(Problems.UpdateInstallFailed);
                        MigrateToken();
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log.Error($"update install failed (attempt {attempt}): " + ex.Message);
                        if (attempt < 3) Thread.Sleep(3000);
                        // The owner sees why in the status window (he just ran the new file, so it is open).
                        else Agent.SetProblem(Problems.UpdateInstallFailed, ex is SetupException se ? se.Arabic : null);
                    }
                }
            }
            if (cfg.Active) ListenPrinters();
            StartNetwork();
        }
        if (updatedFrom != null) UpdatedFrom(updatedFrom);
        if (cfg.Active) AssignPrinters();
        _heartbeat = new System.Threading.Timer(_ => _ = SafeHeartbeat(), null, TimeSpan.FromSeconds(15), HeartbeatEvery);
        StateChanged?.Invoke();
    }

    /// <summary>Each Windows route: its listener first, then its POS printer. A busy port: that printer prints directly.</summary>
    void StartPrinters()
    {
        ListenPrinters();
        AssignPrinters();
    }

    void ListenPrinters()
    {
        var cfg = Cfg.Current;
        foreach (var r in cfg.Printers.ToList())
        {
            // WO-135: another program on the port: the next free one of 10 (the printer moves there in AssignPrinters).
            int before = r.ListenPort;
            var taken = cfg.Printers.Where(x => x != r).Select(x => x.ListenPort).ToList();
            if (cfg.Network.Enabled) taken.Add(cfg.Network.ListenPort);
            if (Setup.Listen(r, taken, Server.Start))
            {
                if (r.ListenPort != before) { Cfg.Update(_ => { }); _fallbackRoutes.Add(r); }
                continue;
            }
            Agent.SetProblem(Problems.ListenerBusy, r.ListenPort.ToString(CultureInfo.InvariantCulture));
            try { Setup.Restore(r); }
            catch (Exception ex) { Log.Error("restore: " + ex.Message); Agent.SetProblem(Problems.RestoreFailed); }
        }
    }

    void AssignPrinters()
    {
        // WO-91: before any printer points at us again, so the watchdog watches it.
        Cfg.Update(c => { c.RestoredAtExit = false; c.OwnerExited = false; });
        // WO-135: a printer left on the DAYMAN port another program now holds goes back to its own port.
        if (!KeepPorts(atStart: true))
            foreach (var r in _fallbackRoutes)
                try { Setup.Restore(r); } catch (Exception ex) { Log.Error("restore after a failed assign: " + ex.Message); }
        _fallbackRoutes.Clear();
    }

    /// <summary>WO-135: routes whose listener moved to another port at this start (their printer still points at the old one).</summary>
    readonly List<PrinterRoute> _fallbackRoutes = new();

    /// <summary>
    /// WO-135: one printer port change at a time: the heartbeat's Assign never moves a printer that «إيقاف», «خروج» or a
    /// failed forward just restored.
    /// </summary>
    readonly object _ports = new();
    bool _exited;

    void StartNetwork()
    {
        var route = Cfg.Current.Network.Route();
        if (route == null || Server.Start(route)) return;
        Agent.SetProblem(Problems.ListenerBusy, route.ListenPort.ToString(CultureInfo.InvariantCulture));
    }

    async Task SafeHeartbeat()
    {
        try
        {
            CheckAddress();
            if (Cfg.Current.Active && !Cfg.Current.OwnerExited) KeepPorts();
            var res = await Agent.HeartbeatAsync();
            StateChanged?.Invoke();
            if (res?.Ok == true)
            {
                AutoUpdate.AfterGoodHeartbeat(this);
                await AutoUpdate.TryAsync(this);
            }
        }
        catch (Exception ex) { Log.Error("heartbeat: " + ex.Message); }
    }

    /// <summary>
    /// Each POS printer on its DAYMAN port. WO-135: a printer that moved to another real port (USB re-plugged, a driver
    /// reinstall) keeps it as its original, saved and reported; at the heartbeat any change is reported (at start
    /// assigning is the normal case).
    /// </summary>
    /// <returns>False when the assign failed.</returns>
    bool KeepPorts(bool atStart = false)
    {
        var changes = new List<string>();
        try
        {
            bool moved;
            lock (_ports)
            {
                if (_exited || !Cfg.Current.Active || Cfg.Current.OwnerExited) return true;
                moved = Setup.Assign(Cfg.Current, r => Server.IsRunning(r.Id), (r, change) => changes.Add($"«{r.PrinterName}» {change}"));
                if (changes.Count > 0) Cfg.Update(_ => { }); // the routes were changed in place
            }
            if (changes.Count == 0 && (!moved || atStart)) return true;
            string what = changes.Count > 0 ? "port_changed: " + string.Join(", ", changes) : "port_changed: a printer was moved off its dayman port, assigned again";
            Log.Warn(what);
            _ = Agent.ReportAsync("warn", "other", what, force: true);
            StateChanged?.Invoke();
            return true;
        }
        catch (Exception ex) { Log.Error((atStart ? "assign at start: " : "assign at heartbeat: ") + ex.Message); return false; }
    }

    string? _addressReported;

    /// <summary>WO-135: «وضع الشبكة» is on and this PC's address changed: the cashier devices print to the old one.</summary>
    void CheckAddress()
    {
        var moved = Cfg.Current.Network.AddressMoved(PassThroughServer.LocalIPv4());
        if (moved == null) { _addressReported = null; Agent.ClearProblem(Problems.AddressChanged); return; }
        Agent.SetProblem(Problems.AddressChanged, moved);
        if (_addressReported == moved) return; // reported once per change
        _addressReported = moved;
        Log.Warn("network mode: this PC's address changed " + moved.Replace("|", " -> "));
        _ = Agent.ReportAsync("warn", "other", "address_changed: " + moved.Replace("|", " -> "), force: true);
        StateChanged?.Invoke();
    }

    public void RaiseUpdateReady(string version, string path)
    {
        if (UpdateReady == null) { try { File.Delete(path); File.Delete(path + ".sig"); } catch { } return; }
        UpdateReady.Invoke(version, path);
    }

    /// <summary>WO-96: before the hand-over: no heartbeat, no listener (the printers stay pointed at the ports).</summary>
    public void Suspend()
    {
        _heartbeat?.Dispose();
        _heartbeat = null;
        Server.StopAll();
        Queues.Stop();
    }

    /// <summary>WO-96: the hand-over was rolled back: listen again as at start.</summary>
    public void Resume()
    {
        if (Cfg.Current.Active) StartPrinters();
        if (Cfg.Current.Listen) StartListening();
        StartNetwork();
        _heartbeat ??= new System.Threading.Timer(_ => _ = SafeHeartbeat(), null, HeartbeatEvery, HeartbeatEvery);
        StateChanged?.Invoke();
    }

    /// <summary>WO-96: this process was started by the previous version: say so to it and in the window.</summary>
    public void UpdatedFrom(string previous)
    {
        Log.Info($"update: {previous} -> {Version}");
        Cfg.Update(c => { c.UpdatedTo = Version; c.UpdateVersion = null; c.UpdateUrl = null; });
        Agent.ClearProblem(Problems.UpdateInstallFailed);
        try { if (EventWaitHandle.TryOpenExisting(AutoUpdate.UpEvent, out var up)) using (up) up.Set(); }
        catch (Exception ex) { Log.Warn("update: signal failed: " + ex.Message); }
        // WO-135: an installed PC gets this version's task XML (the watchdog's restore without the exe). Best effort.
        try { ScheduledTasks.Register(Shell, Installer.InstalledExe, Installer.TillUser); Log.Info("update: scheduled tasks registered again"); }
        catch (Exception ex) { Log.Warn("update: scheduled tasks not registered again: " + ex.Message); }
        StateChanged?.Invoke();
    }

    public void Install(IReadOnlyList<string> printers)
    {
        Installer.EnsureInstalled(Shell, Log);
        MigrateToken();
        // A stopped earlier set may still listen on old ports: start clean (a running set keeps its ports).
        if (!Cfg.Current.Active) foreach (var r in Cfg.Current.Printers) Server.Stop(r.Id);
        Cfg.Update(c => { c.RestoredAtExit = false; c.OwnerExited = false; });
        lock (_ports) Setup.Install(Cfg, printers, r => Server.Start(r));
        Agent.ClearProblem(Problems.ForwardFailed, Problems.ListenerBusy, Problems.RestoreFailed, Problems.UpdateInstallFailed);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// «وضع الشبكة» on or off. On: validate, install the program (it must start at logon), open the firewall for the
    /// local subnet, then listen. Throws SetupException with the Arabic reason.
    /// </summary>
    public void SetNetworkMode(bool enabled, string? host, int listenPort, int printerPort)
    {
        // WO-91: validate before touching the running listener; a failure later puts the previous setting back.
        var previous = Cfg.Current.Network;
        var prev = (on: previous.Enabled, host: previous.PrinterHost, listen: previous.ListenPort, printer: previous.PrinterPort);
        if (enabled)
        {
            var routes = Cfg.Current.Active ? Cfg.Current.Printers : new List<PrinterRoute>();
            var err = PassThroughServer.ValidateNetwork(host, listenPort, printerPort, routes, PassThroughServer.LocalIPv4());
            if (err != null) { StateChanged?.Invoke(); throw new SetupException(err); }
        }
        try
        {
            Server.Stop(new PrinterRoute { Lan = true }.Id);
            if (!enabled)
            {
                Shell.Run(Firewall.RemoveScript);
                Cfg.Update(c => c.Network.Enabled = false);
                Agent.ClearProblem(Problems.PrinterUnreachable, Problems.ListenerBusy);
                return;
            }
            Installer.EnsureInstalled(Shell, Log);
            MigrateToken();
            var fw = Shell.Run(Firewall.AddScript(listenPort));
            if (!fw.Ok) throw new SetupException("تعذّر فتح المنفذ في جدار حماية Windows.", fw.Stderr);
            Cfg.Update(c =>
            {
                c.Network.Enabled = true; c.Network.PrinterHost = host!.Trim();
                c.Network.ListenPort = listenPort; c.Network.PrinterPort = printerPort;
                c.Network.PcAddress = PassThroughServer.LocalIPv4().FirstOrDefault(); // WO-135
            });
            if (!Server.Start(Cfg.Current.Network.Route()!))
                throw new SetupException($"المنفذ {listenPort} على هذا الجهاز مستخدم من برنامج آخر. اختر منفذاً آخر.");
            Agent.ClearProblem(Problems.ListenerBusy, Problems.AddressChanged);
            // WO-135: the cashier devices print through this PC: no sleep or hibernation on mains power. Best effort.
            var pw = Shell.Run("& powercfg.exe /change standby-timeout-ac 0; & powercfg.exe /change hibernate-timeout-ac 0");
            if (!pw.Ok) Log.Warn("powercfg failed: " + pw.Stderr);
        }
        catch (Exception) when (enabled)
        {
            RestoreNetwork(prev.on, prev.host, prev.listen, prev.printer);
            throw;
        }
        finally { StateChanged?.Invoke(); }
    }

    /// <summary>WO-91: puts «وضع الشبكة» back as it was before a failed change (its listener and firewall rule too).</summary>
    void RestoreNetwork(bool on, string? host, int listen, int printer)
    {
        try
        {
            Cfg.Update(c => { c.Network.Enabled = on; c.Network.PrinterHost = host; c.Network.ListenPort = listen; c.Network.PrinterPort = printer; });
            if (!on) { Shell.Run(Firewall.RemoveScript); return; }
            Shell.Run(Firewall.AddScript(listen));
            if (Cfg.Current.Network.Route() is { } r && !Server.Start(r))
                Agent.SetProblem(Problems.ListenerBusy, listen.ToString(CultureInfo.InvariantCulture));
            Log.Warn("network mode: change failed, previous setting restored");
        }
        catch (Exception ex) { Log.Error("network mode: restoring the previous setting failed: " + ex.Message); }
    }

    /// <summary>«تأكيد الحقول» from the window. Null on success, else the Arabic reason.</summary>
    public string? ConfirmFields(FieldConfirmation p, int invoiceLine, int totalLine)
    {
        var r = Agent.ConfirmFields(p, invoiceLine, totalLine);
        StateChanged?.Invoke();
        return r;
    }

    public void RequestReconfirm()
    {
        Agent.RequestReconfirm();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// «إيقاف وإرجاع الطابعة». Uninstall throws unless every original port is confirmed; only then the listeners
    /// stop and the tasks go. On a throw everything keeps running and the UI shows the error.
    /// </summary>
    public void StopAndRestore()
    {
        try
        {
            if (!StopListening())
            {
                if (Cfg.Current.Listen) Queues.Start();
                throw new SetupException("لم نتأكد من إرجاع إعدادات الطابعة كما كانت. تأكد أن خدمة الطباعة في Windows تعمل ثم أعد المحاولة.");
            }
            Cfg.Update(c => c.Listen = false);
            lock (_ports) Setup.Uninstall(Cfg);
            // «وضع الشبكة» goes too: listener, firewall rule, setting.
            Server.StopAll();
            Shell.Run(Firewall.RemoveScript);
            Cfg.Update(c => c.Network.Enabled = false);
            Installer.RemoveTasks(Shell);
        }
        finally { StateChanged?.Invoke(); }
    }

    /// <summary>
    /// Normal exit: the printers go back to their own ports; the next start re-assigns them. WO-116b: after a
    /// <paramref name="crash"/> RestoredAtExit stays false, so the watchdog starts the program again.
    /// </summary>
    public void ExitRestore(bool crash = false, bool owner = false)
    {
        _heartbeat?.Dispose();
        if (owner) try { Cfg.Update(c => c.OwnerExited = true); } catch (Exception ex) { Log.Error("exit flag: " + ex.Message); }
        StopListening();
        try
        {
            lock (_ports)
            {
                _exited = true;
                Setup.SkippedMissing = false;
                Setup.Restore(Cfg.Current);
                // WO-91: confirmed: the watchdog has nothing to restore until the next start (no PowerShell every minute).
                // A printer skipped as deleted keeps the watchdog watching (a spooler hiccup must never look like done).
                if (!crash && Cfg.Current.Printers.Count > 0 && !Setup.SkippedMissing) Cfg.Update(c => c.RestoredAtExit = true);
            }
        }
        catch (Exception ex) { Log.Error("restore at exit not confirmed (the watchdog will retry): " + ex.Message); }
        Server.StopAll();
        Log.Info("exit");
    }

    void OnJob(ForwardedJob j)
    {
        var at = Amman.Now;
        // WO-116b: runs to its first await, so the instant slip is printed before the sample is written.
        _ = Agent.ProcessJobAsync(j.Data, j.ForwardMs, j.Seq, j.PrinterUnreachable, () => Server.Release(j.Seq, j.PrevSeq), j.Route.Id);
        try { Samples.Save(j.Data, at); }
        catch (Exception ex) { Log.Warn("sample save: " + ex.Message); }
    }

    /// <summary>Prints the QR slip on the receipt's own printer, only if no job reached that printer after it.</summary>
    bool PrintSlipIfCurrent(long seq, byte[] slip)
    {
        try { return Server.PrintIfCurrent(seq, slip); }
        catch (Exception ex)
        {
            Log.Error("qr print failed: " + ex.Message);
            Agent.SetProblem(Problems.QrPrintFailed);
            return false;
        }
    }

    void OnNetworkPrinterUnreachable(PrinterRoute route, string why)
    {
        Agent.SetProblem(Problems.PrinterUnreachable, route.DirectHost);
        _ = Agent.ReportAsync("warn", "other", $"network-mode printer unreachable ({why}): the POS connection was refused");
        StateChanged?.Invoke();
    }

    /// <summary>
    /// A raw queue refused a job. Every printer goes back to its own port; the failed job prints directly on its
    /// printer if that restore is confirmed. A route whose restore is not confirmed stops listening, so the watchdog
    /// restores it within a minute. Windows interception stays off until the owner presses «تشغيل» again.
    /// </summary>
    void OnForwardFailed(PrinterRoute failed, byte[] data)
    {
        var cfg = Cfg.Current;
        bool restored = true;
        lock (_ports) // WO-135: off before the lock is released, so the heartbeat's Assign never moves them back
        {
            foreach (var r in cfg.Printers.ToList())
            {
                try { Setup.Restore(r); }
                catch (Exception ex)
                {
                    if (r.Id == failed.Id) restored = false;
                    Log.Error($"fallback restore of {r.PrinterName} not confirmed, stopping its listener for the watchdog: " + ex.Message);
                    Server.Stop(r.Id);
                }
            }
            Cfg.Update(c => c.Active = false);
        }
        if (restored && failed.PrinterName != null)
        {
            try
            {
                RawPrinter.Write(failed.PrinterName, data, "Dayman Desk (fallback)");
                Log.Warn("fallback: printer restored and job printed directly");
            }
            catch (Exception ex) { Log.Error("fallback print failed: " + ex.Message); }
        }
        Agent.SetProblem(restored ? Problems.ForwardFailed : Problems.RestoreFailed);
        _ = Agent.ReportAsync("error", "other", restored ? "forward failed: printers restored, job printed directly" : "forward failed: restore not confirmed, listener stopped");
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        _heartbeat?.Dispose();
        Queues.Dispose();
        _http.Dispose();
    }
}
