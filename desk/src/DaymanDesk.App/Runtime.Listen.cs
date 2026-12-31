using System.Diagnostics;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>Desk 3: the program over the Windows print queues (DeskConfig.Listen) instead of over the printers' ports.</summary>
sealed partial class Runtime
{
    public readonly SpoolWatcher Queues;
    readonly GdiGlyphMap _glyphs = new();
    /// <summary>Listing the fonts and their letters takes a second or two: only for a till that prints from a browser.</summary>
    readonly Lazy<OutlineFonts> _fonts = new(() => new OutlineFonts(new GdiFontOutlines()));
    /// <summary>A bigger job (a page with pictures) is not kept in samples: 200 of them would fill an old PC's disk.</summary>
    const int MaxSample = 1 << 20;

    /// <summary>When the last receipt passed, whichever way.</summary>
    public DateTimeOffset? LastJobAt
    {
        get
        {
            var (a, b) = (Server.LastJobAt, Queues.LastJobAt);
            return a == null ? b : b == null || a > b ? a : b;
        }
    }

    /// <summary>
    /// Reads every printer of this PC from now on. A shop on ports is moved: its printers go back to their own ports first,
    /// confirmed (throws SetupException otherwise, and stays on ports). Printing goes on all the time.
    /// </summary>
    public void Listen()
    {
        Installer.EnsureInstalled(Shell, Log);
        MigrateToken();
        if (Cfg.Current.Active)
        {
            lock (_ports) Setup.Uninstall(Cfg);
            foreach (var r in Cfg.Current.Printers.ToList()) Server.Stop(r.Id);
            // The printers he chose for the ports are his receipt printers.
            Cfg.Update(c => { c.ReceiptPrinters = c.ReceiptPrinters.Union(c.Printers.Select(p => p.PrinterName).OfType<string>()).ToList(); c.Printers.Clear(); });
        }
        Cfg.Update(c => c.Listen = true);
        StartListening();
        Agent.ClearProblem(Problems.ForwardFailed, Problems.ListenerBusy, Problems.RestoreFailed, Problems.UpdateInstallFailed);
        StateChanged?.Invoke();
    }

    void StartListening()
    {
        if (_exited) return;
        Cfg.Update(c => { c.RestoredAtExit = false; c.OwnerExited = false; });
        Queues.Start();
        _ = Task.Run(() => { try { PictureText.Warm(); } catch (Exception ex) { Log.Warn("letters: " + ex.GetType().Name); } });
        if (Cfg.Read(c => c.Shapes.Count > 0)) _ = Task.Run(() =>
        {
            try { while (!_fonts.Value.Prepare(TimeSpan.FromMilliseconds(200))) Thread.Sleep(100); }
            catch (Exception ex) { Log.Warn("fonts: " + ex.Message); }
        });
    }

    /// <summary>Stops reading and puts the printers' settings back. False when one is not confirmed (kept for the next try).</summary>
    bool StopListening()
    {
        Queues.Stop();
        try { return SpoolWatcher.Disarm(Cfg, Log); }
        catch (Exception ex) { Log.Error("queue: disarm: " + ex.Message); return false; }
    }

    /// <summary>On the listener's thread: handed to the agent, which reads each printer's papers in turn.</summary>
    void OnQueueJob(SpoolJob j)
    {
        var at = Amman.Now;
        var read = Agent.ProcessPaperAsync(j.Printer, () => ReadSpool(j), slip => Place(j, slip), form => Queues.Seen(j, form));
        if (j.Data.Length > MaxSample) return;
        // Only what looks like this shop's own receipts, from a printer the owner confirmed: no other document stays on the disk.
        _ = read.ContinueWith(t =>
        {
            if (t.Result is not { NonReceipt: false, Unconfirmed: false, Result: { Total: not null, Unlike: false } }) return;
            try { Samples.Save(j.Data, at); }
            catch (Exception ex) { Log.Warn("sample save: " + ex.Message); }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    /// <summary>A RAW job holds the printer's own bytes, except an XPS document (a zip) on its way to a newer driver.</summary>
    SpoolContent ReadSpool(SpoolJob j) =>
        j.Datatype.Equals("RAW", StringComparison.OrdinalIgnoreCase) && !(j.Data[0] == 'P' && j.Data[1] == 'K')
            ? new SpoolContent { Kind = SpoolKind.Raw, Raw = j.Data, Why = "raw" } : SpoolReader.Read(j.Data, _glyphs);

    bool Place(SpoolJob j, Slip slip)
    {
        _lastSlip = Tuple.Create(j.Printer, slip);
        try { return Queues.PlaceSlip(j, slip); }
        catch (Exception ex)
        {
            Log.Error("qr print failed: " + ex.Message);
            Agent.SetProblem(Problems.QrPrintFailed);
            return false;
        }
    }

    // ---------- the watchdog task, as SYSTEM, every minute ----------

    /// <summary>
    /// The program should be reading the queues and is not running: it is started again, and the printed jobs Windows kept
    /// for it go. After the owner's «خروج» nothing is started; settings that were not put back then are.
    /// </summary>
    public static void WatchQueues(ConfigStore store, Func<RollingLog> openLog)
    {
        var cfg = store.Current;
        if ((!cfg.Listen && cfg.Listened.Count == 0) || ProgramRuns()) return;
        var log = openLog();
        if (!cfg.Listen || cfg.OwnerExited) { SpoolWatcher.Disarm(store, log, save: false); return; }
        log.Warn("watchdog: the program is not reading the print queues, starting the tray task");
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", "/Run /TN \"" + ScheduledTasks.Folder + ScheduledTasks.Tray + "\"")
            { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit(20_000);
            for (int i = 0; i < 20 && !ProgramRuns(); i++) Thread.Sleep(250); // no longer than needed: while this runs, Windows starts the task no second time
            // Another account is signed in: its own task (Windows starts nothing for a user who is not there).
            if (!ProgramRuns())
                using (var other = Process.Start(new ProcessStartInfo("schtasks.exe", "/Run /TN \"" + ScheduledTasks.Folder + ScheduledTasks.TrayOthers + "\"") { UseShellExecute = false, CreateNoWindow = true }))
                    other?.WaitForExit(20_000);
        }
        catch (Exception ex) { log.Error("watchdog: " + ex.Message); }
        SpoolWatcher.Clean(store, log);
    }

    internal static bool ProgramRuns()
    {
        try
        {
            if (!Mutex.TryOpenExisting(Program.SingleName, out var m)) return false;
            m.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return true; }
    }
}
