using System.ComponentModel;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>A job read from a printer's queue.</summary>
sealed class SpoolJob
{
    public string Printer = "";
    public uint Id;
    public string Datatype = "";
    public byte[] Data = Array.Empty<byte>();
    /// <summary>Since it was read.</summary>
    public readonly System.Diagnostics.Stopwatch Since = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>Its place among the papers this printer was sent.</summary>
    public long Order;
    /// <summary>What the watcher knows of it, also after it left the queue.</summary>
    internal object? Of;
}

/// <summary>
/// Desk 3: listens to the Windows print queues. Windows keeps each job a moment after it printed (KEEPPRINTEDJOBS); it is
/// read as soon as it is spooled, and removed once it printed. Nothing stands between the POS and the printer: with this
/// program closed, printing is what it was. One thread, on notifications and a 1 s poll.
/// </summary>
sealed class SpoolWatcher : IDisposable
{
    static readonly TimeSpan PrintersEvery = TimeSpan.FromSeconds(5);
    /// <summary>A shorter ESC/POS job is a drawer kick or a status query, never paper.</summary>
    const int SmallestPaper = 16;

    sealed class Known
    {
        public long Order, Submitted;
        /// <summary>It is, or was, on the printer.</summary>
        public bool Begun;
        /// <summary>
        /// Which paper of this printer it was to begin (0: not yet). Not the order they were sent in: Windows itself may print a later
        /// document first (QueuedSlip).
        /// </summary>
        public long Went;
        public bool Ours, Read;
        /// <summary>When it was seen first, and seen on the printer (Environment.TickCount).</summary>
        public int SeenAt = Environment.TickCount, BeganAt;
        public bool Ended;
        /// <summary>How often it could not be read.</summary>
        public int Tries;
        /// <summary>A printer command: it does not come between a receipt and its slip.</summary>
        public bool Nothing;
    }

    sealed class PrinterQueue
    {
        public string Name = "", Formerly = "", Driver = "";
        public IntPtr Handle, Change;
        /// <summary>The shop itself keeps printed documents: its jobs stay.</summary>
        public bool KeptJobs;
        /// <summary>Several printers behind this queue: no slip can be sure to come out where its receipt did.</summary>
        public bool Pool;
        public bool First = true;
        /// <summary>«Advanced printing features» are off on it now.</summary>
        public bool RawOnly;
        /// <summary>The last job before they were switched on (-1: nothing to watch), and the job that then came with its text.</summary>
        public long SwitchedAt = -1;
        public uint Drawn;
        /// <summary>How the last slip went: as ESC/POS bytes, or drawn by the driver.</summary>
        public bool? SlipRaw;
        /// <summary>A slip that went this way stopped with an error: it counts once a paper of the till has printed after it.</summary>
        public bool? Troubled;
        public long TroubledAt;
        /// <summary>Guards Jobs, Next and LastGone. Never held while something prints.</summary>
        public readonly object Lock = new();
        public readonly Dictionary<uint, Known> Jobs = new();
        public long Next;
        /// <summary>How many papers began to print, and the last of them (Known.Went) that left the queue.</summary>
        public long Went, LastGone;
        /// <summary>The slips begun, by number (known before Windows shows their name).</summary>
        public readonly Dictionary<uint, QueuedSlip> Slips = new();
        /// <summary>A slip could not be decided on now: look again at once, not in a second.</summary>
        public volatile bool Soon;
        /// <summary>How long the last papers were on the printer, in milliseconds, and when this PC was last too slow for it (0: never).</summary>
        public readonly Queue<(Known Paper, int Ms)> Took = new();
        public int SlowAt;
        /// <summary>The last papers that came.</summary>
        public readonly Queue<Known> Newest = new();
        /// <summary>The jobs handed on (number and time sent), newest last: a paper is read once, whatever Windows' lists say later.</summary>
        public readonly List<(uint Id, long Submitted)> Handed = new();
    }

    /// <summary>
    /// A slip waits paused in the queue, written to its end, and is let go only when nothing can come between it and its receipt
    /// (Decide). Windows passes a paused job over at once, so it holds nobody up, and it can always be taken back: that is why a
    /// slip that would be too late never comes out under another receipt.
    /// Its place in the queue alone is not enough: when the printer becomes free, Windows prints a drawn document whose page is
    /// written and that is not closed yet before everything that waits («start printing immediately»; desk/tests/SpoolE2E/Probe.cs
    /// shows it without Desk, on Server 2022, 2025 and Windows 11). Jobs of bytes never jump.
    /// </summary>
    sealed class QueuedSlip
    {
        public uint Id;
        public SpoolJob Receipt = null!;
        public Known Of = null!;
        /// <summary>Milliseconds after its receipt was read: when it was asked for, and when it was written and closed.</summary>
        public long AskedAt, WrittenAt;
        /// <summary>Written and closed; let go; and whether PlaceSlip said yes to it already.</summary>
        public bool Ready, Free, Told;
        /// <summary>It came out under another paper after all.</summary>
        public bool Wrong;
        /// <summary>Why it was taken back.</summary>
        public string? Lost;
        public int Moves;
        /// <summary>It went as bytes. Since when it stands with an error (0: it does not), and whether it printed.</summary>
        public bool Raw;
        public int ErrorAt;
        public bool Came;
    }

    /// <summary>
    /// A slip that Windows refuses to print («blocked»: its driver cannot) is taken away after the first of these, one with an error on the
    /// printer after the second, in milliseconds: the till's next paper waits behind it.
    /// </summary>
    const int BlockedFor = 3000, ErrorFor = 30_000;

    readonly ConfigStore _cfg;
    readonly RollingLog _log;
    readonly DriverSlip _slips;
    readonly ManualResetEvent _stop = new(false);
    readonly Dictionary<string, PrinterQueue> _queues = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _told = new();
    volatile string[] _names = Array.Empty<string>();
    volatile string[] _shared = Array.Empty<string>();
    Thread? _thread;
    long _lastJobTicks;
    /// <summary>Look for the printers now.</summary>
    bool _find;

    /// <summary>Raised on the watcher's thread, per printer in print order. Must return at once.</summary>
    public event Action<SpoolJob>? JobRead;
    /// <summary>A slip that had its place (PlaceSlip said true) did not come out after all: a newer paper went before it.</summary>
    public event Action<SpoolJob>? SlipLost;
    /// <summary>A printer was found, lost or changed.</summary>
    public event Action? Changed;
    /// <summary>The slips of a printer go the other way from now on (English, no name of it).</summary>
    public event Action<string>? Adapted;

    public SpoolWatcher(ConfigStore cfg, RollingLog log, DriverSlip slips) { _cfg = cfg; _log = log; _slips = slips; }

    public bool Running => _thread != null;
    /// <summary>The printers being read.</summary>
    public IReadOnlyList<string> Printers => _names;
    /// <summary>The PCs whose shared printers this user prints to: the program must run there.</summary>
    public IReadOnlyList<string> SharedFrom => _shared;
    public DateTimeOffset? LastJobAt => Interlocked.Read(ref _lastJobTicks) is long t && t > 0 ? new DateTimeOffset(t, TimeSpan.Zero) : null;

    public void Start()
    {
        if (_thread != null) return;
        _stop.Reset();
        _thread = new Thread(Run) { IsBackground = true, Name = "queue", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Stops reading. The printers stay as they are (see Disarm).</summary>
    public void Stop()
    {
        var t = _thread;
        if (t == null) return;
        _stop.Set();
        if (!t.Join(5000)) _log.Warn("queue: the listener did not stop in 5 s");
        _thread = null;
        _names = Array.Empty<string>();
    }

    public void Dispose() => Stop();

    // ---------- the listening thread ----------

    void Run()
    {
        var printersAt = System.Diagnostics.Stopwatch.StartNew();
        bool first = true;
        while (true)
        {
            try
            {
                if (first || _find || printersAt.Elapsed >= PrintersEvery)
                {
                    _find = false;
                    printersAt.Restart();
                    FindPrinters();
                    first = false;
                }
                var queues = _queues.Values.ToList();
                foreach (var q in queues) if (!Look(q)) { Drop(q); first = true; }
                // The first 60 printers wake the thread at once, any other within a second.
                var waiting = queues.Where(q => q.Change != IntPtr.Zero).Take(60).ToList();
                var handles = new[] { _stop.SafeWaitHandle.DangerousGetHandle() }.Concat(waiting.Select(q => q.Change)).ToArray();
                int hit = SpoolNative.Wait(handles, _find || queues.Any(q => q.Soon) ? 10u : 1000u);
                if (hit == 0) break;
                if (hit > 0) SpoolNative.NotifyAgain(waiting[hit - 1].Change); // asked again before looking: nothing is missed
            }
            catch (Exception ex)
            {
                // The spooler stopped, or a driver misbehaves: printing is not ours to stop, look again in a second.
                Once("queue: " + ex.Message);
                foreach (var q in _queues.Values.ToList()) Drop(q);
                first = true;
                if (_stop.WaitOne(1000)) break;
            }
        }
        foreach (var q in _queues.Values.ToList())
        {
            TakeBack(q);
            Drop(q);
        }
        _queues.Clear();
        _live = Array.Empty<PrinterQueue>();
    }

    /// <summary>Closes a queue's handles; what is known of its jobs stays for when it answers again.</summary>
    void Drop(PrinterQueue q)
    {
        SpoolNative.NotifyEnd(q.Change);
        SpoolNative.Close(q.Handle);
        q.Change = q.Handle = IntPtr.Zero;
    }

    void Once(string message)
    {
        if (_told.Count > 200) _told.Clear();
        if (_told.Add(message)) _log.Warn(message);
    }

    /// <summary>While the owner adds a printer: all are read again until he confirmed it. Nothing of the others is kept or sent.</summary>
    public bool All { get => _all; set => _all = value; }
    volatile bool _all;

    /// <summary>
    /// The printers the owner confirmed are read, and no other: an office printer is as it was before Desk. Until he confirmed one
    /// (the setup), every printer on this PC that prints paper, a newly plugged one too. Afterwards also one that is new on this PC, or
    /// all when his own are gone: the till's printer may have been replaced (DeskConfig.Reads, DeskAgent.FollowTheTill).
    /// </summary>
    void FindPrinters()
    {
        var all = SpoolNative.LocalPrinters();
        FollowNames(all);
        var here = all.Select(p => p.Name).ToList();
        if (here.Count > 0 && _cfg.Read(c => c.ReceiptPrinters.Count > 0 && c.KnownPrinters == null)) _cfg.Update(c => c.KnownPrinters = here.ToList());
        foreach (var p in all)
        {
            if (!_all && !_cfg.Read(c => c.Reads(p.Name, here))) { LetGo(p.Name); continue; }
            if (QueueFilter.Skip(p.Name, p.Port, p.Driver) is { } why && !(QueueFilter.Redirected(p.Name, p.Port, p.Driver) && _cfg.Read(c => c.ReceiptPrinters.Contains(p.Name)))) { Once($"queue: «{p.Name}» not read: {why}"); continue; }
            _queues.TryGetValue(p.Name, out var q);
            const uint need = SpoolNative.AttrKeepPrinted;
            bool rawOnly = (p.Attributes & SpoolNative.AttrRawOnly) != 0;
            bool ready = (p.Attributes & (need | SpoolNative.AttrDirect)) == need && !(rawOnly && KeepsText(p.Name) == true);
            if (q != null) (q.RawOnly, q.Pool) = (rawOnly, QueueFilter.Pool(p.Port));
            if (q != null && q.Handle != IntPtr.Zero && ready) continue;
            IntPtr h = IntPtr.Zero;
            try
            {
                h = SpoolNative.Open(p.Name);
                bool armed = Arm(h, p, ready);
                if (q == null)
                {
                    bool kept = _cfg.Read(c => c.Listened.FirstOrDefault(x => x.Name == p.Name)?.KeptJobs ?? true);
                    q = new PrinterQueue { Name = p.Name, KeptJobs = kept, RawOnly = rawOnly, Pool = QueueFilter.Pool(p.Port) };
                    _log.Info($"queue: reading «{p.Name}» ({p.Driver}, {p.Port})" + (armed ? "" : ", its settings were ready"));
                }
                else if (q.Handle != IntPtr.Zero) continue;
                q.Driver = p.Driver;
                if (KeepsText(p.Name) == null && _cfg.Read(c => c.Listened.Any(x => x.Name == p.Name && x.RawOnly))) q.SwitchedAt = 0; // stopped in between
                q.Change = SpoolNative.Notify(h); // before the first look
                q.Handle = h;
                h = IntPtr.Zero;
                _queues[p.Name] = q;
            }
            catch (Win32Exception ex) { Once($"queue: «{p.Name}» cannot be read: {ex.Message}"); }
            finally { SpoolNative.Close(h); }
        }
        foreach (var gone in _queues.Values.Where(q => !all.Any(p => p.Name.Equals(q.Name, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            Drop(gone);
            _queues.Remove(gone.Name);
            _log.Info($"queue: «{gone.Name}» is gone");
        }
        _live = _queues.Values.ToArray();
        var names = _queues.Values.Where(q => q.Handle != IntPtr.Zero).Select(q => q.Name).ToArray();
        string[] shared;
        try { shared = SpoolNative.Connections().Concat(all.Select(p => p.Port)).Select(n => QueueFilter.SharedFrom(n)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); }
        catch (Win32Exception) { shared = _shared; }
        if (names.SequenceEqual(_names) && shared.SequenceEqual(_shared)) return;
        foreach (var pc in shared.Except(_shared)) _log.Info("queue: a printer shared from PC " + pc + ": the program must run there");
        (_names, _shared) = (names, shared);
        Changed?.Invoke();
    }

    /// <summary>A printer of ours that Windows calls otherwise now is still ours: its papers are read on, and its settings go back at the end.</summary>
    void FollowNames(List<SpoolNative.Printer> all)
    {
        var now = all.Select(p => (p.Name, p.Port, p.Driver)).ToList();
        foreach (var (old, name, both) in _cfg.Read(c => c.Moved(now)))
        {
            _cfg.Update(c => c.Follow(old, name, both));
            _log.Info($"queue: «{old}» is " + (both ? "also " : "now ") + $"«{name}»");
            if (both || !_queues.TryGetValue(old, out var q)) continue;
            _queues.Remove(old);
            // The same queue under another name: its handle stays good, and nothing that is known of its jobs is lost.
            if (_queues.ContainsKey(name)) Drop(q); else { (q.Name, q.Formerly) = (name, old); _queues[name] = q; }
        }
        // (Its own port may have changed under the same name.)
        var places = now.Where(p => _cfg.Read(c => (c.ReceiptPrinters.Contains(p.Name) || c.Listened.Any(l => l.Name == p.Name)) && !(c.PrinterPlaces.TryGetValue(p.Name, out var at) && at == p.Port + "|" + p.Driver))).ToList();
        if (places.Count > 0) _cfg.Update(c => { foreach (var p in places) c.Placed(p.Name, p.Port, p.Driver); });
    }

    /// <summary>A printer that is not (or no longer) read goes back to how it was; one that does not answer is tried again at the next look.</summary>
    void LetGo(string printer)
    {
        if (_queues.TryGetValue(printer, out var q))
        {
            Drop(q);
            _queues.Remove(printer);
            _log.Info($"queue: «{printer}» prints no receipts: not read");
        }
        if (_cfg.Read(c => c.Listened.Any(x => x.Name.Equals(printer, StringComparison.OrdinalIgnoreCase)))) Disarm(_cfg, _log, only: printer);
    }

    /// <summary>
    /// Keep printed jobs, never print directly. How the printer was is saved first, once: Disarm puts back exactly that,
    /// also after a crash between the two.
    /// </summary>
    bool Arm(IntPtr h, SpoolNative.Printer p, bool ready)
    {
        if (!_cfg.Read(c => c.Listened.Any(x => x.Name == p.Name)))
        {
            if (ready) return false; // the shop's own setting: nothing to change, nothing to put back
            Record(_cfg, p.Name, p.Attributes);
        }
        if (ready) return true;
        uint a = (SpoolNative.Attributes(h) & ~SpoolNative.AttrDirect) | SpoolNative.AttrKeepPrinted;
        if ((a & SpoolNative.AttrRawOnly) != 0 && KeepsText(p.Name) == true)
        {
            _cfg.Update(c => { foreach (var l in c.Listened.Where(x => x.Name == p.Name)) l.RawOnly = true; });
            a &= ~SpoolNative.AttrRawOnly;
        }
        SpoolNative.SetAttributes(h, a);
        return true;
    }

    /// <summary>How a printer was, on disk before anything about it is changed. Once: later changes are ours.</summary>
    static void Record(ConfigStore cfg, string printer, uint attributes) => cfg.Update(c =>
    {
        if (c.Listened.Any(x => x.Name == printer)) return;
        c.Listened.Add(new ListenedPrinter { Name = printer, KeptJobs = (attributes & SpoolNative.AttrKeepPrinted) != 0, Direct = (attributes & SpoolNative.AttrDirect) != 0 });
    });

    /// <summary>The doctor on our support's call, while no program reads this printer: never printed directly again, and recorded for Disarm.</summary>
    public static void Arm(ConfigStore cfg, string printer)
    {
        var h = SpoolNative.Open(printer);
        try
        {
            uint a = SpoolNative.Attributes(h);
            Record(cfg, printer, a);
            SpoolNative.SetAttributes(h, a & ~SpoolNative.AttrDirect);
        }
        finally { SpoolNative.Close(h); }
    }

    bool? KeepsText(string printer) => _cfg.Read(c => c.KeepsText.TryGetValue(printer, out var yes) ? yes : (bool?)null);

    /// <summary>One look at a queue: new jobs are read and handed on, printed ones removed. False: the spooler does not answer.</summary>
    bool Look(PrinterQueue q)
    {
        if (q.Handle == IntPtr.Zero) return false;
        List<SpoolNative.Job> jobs;
        try { jobs = Listed(q, q.Handle); }
        catch (Win32Exception ex) { Once($"queue: «{q.Name}»: {ex.Message}"); return false; }
        if (q.First) SkipOld(q, jobs);
        q.First = false;
        foreach (var j in jobs)
        {
            Known k;
            lock (q.Lock) if (!q.Jobs.TryGetValue(j.Id, out k!)) continue;
            if (!k.Ours && !k.Read)
            {
                if (j.Has(SpoolNative.Spooling))
                {
                    if (j.Has(SpoolNative.Printing)) break; // it prints while it is written: the ones behind it come after it
                    continue;
                }
                if (j.Has(SpoolNative.Deleting | SpoolNative.Deleted)) { k.Read = true; continue; }
                // The printer may have just got another name: look for it now, and read again.
                if (!ReadJob(q, j, k) && ++k.Tries < 20) { _find = true; break; }
                k.Read = true;
            }
            WatchSwitch(q, j, k);
            WatchSlip(q, j, k);
            if (j.Finished && (k.Ours || (k.Read && !q.KeptJobs))) SpoolNative.Delete(q.Handle, j.Id);
        }
        try { foreach (var s in Tend(q, q.Handle)) Lost(s); }
        catch (Win32Exception ex) { Once($"queue: «{q.Name}»: {ex.Message}"); return false; }
        return true;
    }

    /// <summary>
    /// Lets slips go, holds them again or takes them back, by one look at the queue that is no older than a few milliseconds
    /// (an older one is asked for again). Both threads come here; the lock is held, nothing prints under it. The slips taken back
    /// that PlaceSlip had said yes to.
    /// </summary>
    List<SpoolJob> Tend(PrinterQueue q, IntPtr h)
    {
        // Between the look and the word to Windows nothing else should get this processor.
        var me = Thread.CurrentThread;
        var usual = me.Priority;
        me.Priority = ThreadPriority.Highest;
        try { return TendNow(q, h); }
        finally { me.Priority = usual; }
    }

    List<SpoolJob> TendNow(PrinterQueue q, IntPtr h)
    {
        var lost = new List<SpoolJob>();
        var said = new List<string>();
        lock (q.Lock)
        {
            q.Soon = false;
            for (int look = 0; q.Slips.Values.Any(s => s.Ready); look++)
            {
                if (look == 8) { q.Soon = true; break; } // a busy PC: the slips wait
                var asked = System.Diagnostics.Stopwatch.StartNew();
                var jobs = Listed(q, h);
                bool again = false;
                foreach (var s in q.Slips.Values.Where(s => s.Ready).ToList())
                {
                    if (jobs.FirstOrDefault(j => j.Id == s.Id) is not { } mine) continue;
                    if (mine.Has(SpoolNative.Printed | SpoolNative.Complete)) continue;
                    if (mine.Has(SpoolNative.Printing))
                    {
                        // One printer prints one job at a time: whatever began after the receipt began before this slip.
                        if (!s.Wrong && Decide(q, jobs, s).Late != null)
                        {
                            s.Wrong = true;
                            said.Add($"slip: {s.Id} for job {s.Receipt.Id} not printed: IT CAME OUT UNDER ANOTHER PAPER");
                            SpoolNative.Delete(h, s.Id); // what is not on the paper yet
                            if (s.Told) lost.Add(s.Receipt); else s.Lost = "under another paper";
                            continue;
                        }
                        // Held again in the moment it began: a job paused on the printer would stop it.
                        if (mine.Has(SpoolNative.Paused)) SpoolNative.Resume(h, s.Id);
                        continue;
                    }
                    var (go, why) = Decide(q, jobs, s);
                    if (why == null && go && !s.Free && !Sure(q, s, asked.ElapsedMilliseconds)) { go = false; q.Soon = true; }
                    if (why == null && go && !InPlace(q, jobs, s, mine, out uint to))
                    {
                        if (++s.Moves > 5) why = "Windows did not put it behind its receipt";
                        else { SpoolNative.Move(h, s.Id, to); again = true; break; }
                    }
                    if (why != null)
                    {
                        SpoolNative.Delete(h, s.Id);
                        q.Slips.Remove(s.Id);
                        s.Lost = why;
                        said.Add($"slip: {s.Id} for job {s.Receipt.Id} not printed: {why} ({Times(q, s)})");
                        if (s.Told) lost.Add(s.Receipt);
                    }
                    else if (go != s.Free)
                    {
                        asked.Restart();
                        if (go ? SpoolNative.Resume(h, s.Id) : SpoolNative.Pause(h, s.Id)) s.Free = go;
                        if (asked.ElapsedMilliseconds > Fresh(q)) q.SlowAt = Environment.TickCount | 1;
                        if (go) said.Add($"slip: behind its receipt, {s.Receipt.Since.ElapsedMilliseconds} ms after it was read (job {s.Receipt.Id}, slip {s.Id} at place {mine.Position})");
                        again = true; // seen once more: what came in that moment
                        break;
                    }
                }
                if (!again) break;
            }
        }
        foreach (var m in said) if (m.Contains(" not printed: ")) _log.Warn(m); else _log.Info(m);
        return lost;
    }

    /// <summary>Why a slip was too late: this PC's own part, and how long the printer gave it.</summary>
    static string Times(PrinterQueue q, QueuedSlip s) =>
        $"asked {s.AskedAt}, written {s.WrittenAt}, now {s.Receipt.Since.ElapsedMilliseconds} ms after it was read; its receipt was on the printer {(q.Took.FirstOrDefault(t => t.Paper == s.Of) is { Paper: not null } t ? t.Ms.ToString() : "?")} ms";

    /// <summary>
    /// How old a look at the queue may be, in milliseconds: a paper must not begin and end meanwhile. Half the quickest of
    /// the last papers; a printer that swallows its papers at once, or is not known yet, leaves next to nothing.
    /// </summary>
    static int Fresh(PrinterQueue q) => // (a drawer kick is no paper)
        Math.Min(100, Math.Max(8, q.Took.Where(t => !t.Paper.Nothing).Select(t => t.Ms).DefaultIfEmpty(0).Min() / 2));

    /// <summary>
    /// Whether this PC is quick enough for this printer to be sure that no other paper went since the look. While papers come close
    /// together and Windows has just answered late, a slip is not let go: better none than one under another receipt. When no other
    /// paper is about, there is nothing to be mixed up with.
    /// </summary>
    static bool Sure(PrinterQueue q, QueuedSlip s, long age)
    {
        int now = Environment.TickCount;
        if (age > Fresh(q)) q.SlowAt = now | 1;
        bool alone = q.Jobs.Values.All(k => k == s.Of || k.Ours || k.Nothing || k.Ended) && q.Newest.All(k => k == s.Of || k.Nothing || now - k.SeenAt > 1000);
        // (Alone for a moment first: papers that belong together come within some tens of milliseconds.)
        return q.SlowAt == 0 || now - q.SlowAt > 10_000 || (alone && now - s.Of.SeenAt > 300);
    }

    /// <summary>
    /// Whether nothing can print between this slip and its receipt now, or why it is too late for good. Not sure: it waits.
    /// Under the queue's lock.
    /// </summary>
    static (bool Go, string? Late) Decide(PrinterQueue q, List<SpoolNative.Job> jobs, QueuedSlip s)
    {
        var of = s.Of;
        // (Windows keeps what it printed until we remove it: one that is gone and never began was deleted there.)
        if (!of.Begun && !q.Jobs.Values.Contains(of)) return (false, "its receipt was cancelled");
        if (of.Went > 0)
        {
            var after = q.Jobs.Values.Where(k => !k.Ours && !k.Nothing && k.Went > of.Went).ToList();
            if (q.LastGone > of.Went || after.Any(k => k.Read)) return (false, "a newer paper went first");
            if (after.Count > 0) return (false, null); // not read yet: maybe only a drawer kick
        }
        var receipt = jobs.FirstOrDefault(j => q.Jobs.TryGetValue(j.Id, out var k) && k == of);
        bool printed = of.Went > 0 && (receipt == null || receipt.Has(SpoolNative.Printed | SpoolNative.Complete));
        var others = jobs.Where(j => Paper(q, j)).ToList();
        // Its receipt has printed: a slip let go before that is the next one and stays free. For another it is too late when a paper
        // waits complete (that one goes in this moment), not when it is still empty.
        if (printed) return (s.Free || others.All(j => j.Has(SpoolNative.Spooling | SpoolNative.Paused)), null);
        // It prints, or waits: only a drawn document that is still open can come between.
        return (others.All(j => !j.Has(SpoolNative.Spooling) || Bytes(j)) && (of.Went > 0 || Bytes(receipt)), null);
    }

    static bool Bytes(SpoolNative.Job? j) => j != null && j.Datatype.StartsWith("RAW", StringComparison.OrdinalIgnoreCase);

    /// <summary>A paper that waits to be printed. Under the queue's lock.</summary>
    static bool Paper(PrinterQueue q, SpoolNative.Job j) =>
        !j.Ours && !j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete | SpoolNative.Deleting) && q.Jobs.TryGetValue(j.Id, out var k) && !k.Ours && !k.Nothing;

    /// <summary>
    /// Behind its receipt and before everything that waits after it. A receipt that Windows printed before its turn leaves older
    /// ones waiting: then the slip goes before them too.
    /// </summary>
    static bool InPlace(PrinterQueue q, List<SpoolNative.Job> jobs, QueuedSlip s, SpoolNative.Job mine, out uint to)
    {
        var me = jobs.FirstOrDefault(j => q.Jobs.TryGetValue(j.Id, out var k) && k == s.Of && !j.Finished);
        bool went = s.Of.Went > 0 || me == null;
        var waiting = jobs.Where(j => Paper(q, j) && j != me && (went || j.Position > me!.Position)).ToList();
        to = waiting.Count > 0 && went ? waiting.Min(j => j.Position) : me != null ? me.Position + 1 : mine.Position;
        return (went || mine.Position > me!.Position) && waiting.All(j => j.Position > mine.Position);
    }

    /// <summary>
    /// The program stops: the slips that wait would wait for ever, and nobody would watch over those let go (a till's open document could
    /// still go before one). Only what is on the printer comes out.
    /// </summary>
    void TakeBack(PrinterQueue q)
    {
        List<QueuedSlip> back = new();
        lock (q.Lock)
        {
            if (q.Handle == IntPtr.Zero || q.Slips.Count == 0) return;
            try
            {
                foreach (var j in SpoolNative.Jobs(q.Handle))
                {
                    if (!q.Slips.TryGetValue(j.Id, out var s) || j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete)) continue;
                    SpoolNative.Delete(q.Handle, j.Id);
                    q.Slips.Remove(j.Id);
                    s.Lost = "the program stops";
                    back.Add(s);
                }
            }
            catch (Win32Exception) { } // the watchdog cleans up
        }
        foreach (var s in back) if (s.Told) Lost(s.Receipt);
    }

    void Lost(SpoolJob receipt)
    {
        try { SlipLost?.Invoke(receipt); }
        catch (Exception ex) { _log.Error("slip lost handler: " + ex.Message); }
    }

    /// <summary>False: Windows did not give its data.</summary>
    bool ReadJob(PrinterQueue q, SpoolNative.Job j, Known k)
    {
        if (q.Handed.Contains((j.Id, j.Submitted))) { _log.Warn($"queue: job {j.Id} on «{q.Name}» seen as new again: not read twice"); return true; }
        var data = SpoolNative.Read(q.Handle, q.Name, j.Id);
        if (data == null)
        {
            if (k.Tries is 0 or 19) _log.Warn($"queue: job {j.Id} on «{q.Name}» could not be read (over {SpoolNative.MaxJob >> 20} MB, or gone)" + (k.Tries == 0 ? ": again" : ""));
            return false;
        }
        // A drawer kick or a status query right after a receipt must not stop its slip.
        if (data.Length < SmallestPaper || (j.Datatype.StartsWith("RAW", StringComparison.OrdinalIgnoreCase) && DeskAgent.PrintsNothing(data)))
        {
            lock (q.Lock) k.Nothing = true;
            return true;
        }
        Interlocked.Exchange(ref _lastJobTicks, DateTimeOffset.UtcNow.UtcTicks);
        q.Handed.Add((j.Id, j.Submitted));
        if (q.Handed.Count > 500) q.Handed.RemoveRange(0, 250);
        try { JobRead?.Invoke(new SpoolJob { Printer = q.Name, Id = j.Id, Datatype = j.Datatype, Data = data, Order = k.Order, Of = k }); }
        catch (Exception ex) { _log.Error("queue: job handler: " + ex.Message); }
        return true;
    }

    /// <summary>
    /// At start: jobs that printed while the program was closed are not read (removed unless the shop keeps its jobs). Slips that a
    /// killed program left waiting go: a receipt that has not printed yet is read again and gets its slip, the same one, watched over.
    /// </summary>
    static void SkipOld(PrinterQueue q, List<SpoolNative.Job> jobs)
    {
        foreach (var old in jobs.Where(j => j.Ours && !j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete)).ToList()) { SpoolNative.Delete(q.Handle, old.Id); jobs.Remove(old); }
        // One of ours that was paused in the moment it began to print holds the printer until it goes on.
        foreach (var j in jobs.Where(j => j.Ours && j.Has(SpoolNative.Printing) && j.Has(SpoolNative.Paused))) SpoolNative.Resume(q.Handle, j.Id);
        lock (q.Lock)
            foreach (var j in jobs) if (j.Finished && q.Jobs.TryGetValue(j.Id, out var k)) k.Read = true;
    }

    /// <summary>
    /// The jobs of a queue, asked for and noted as one step: two threads look at it, and an older list noted after a newer one
    /// would make a receipt «gone» and then new again (read twice, two slips).
    /// </summary>
    static List<SpoolNative.Job> Listed(PrinterQueue q, IntPtr h)
    {
        lock (q.Lock)
        {
            var jobs = SpoolNative.Jobs(h);
            Note(q, jobs);
            return jobs;
        }
    }

    /// <summary>Remembers which jobs are there and which began to print, in the order they came.</summary>
    static void Note(PrinterQueue q, List<SpoolNative.Job> jobs)
    {
        lock (q.Lock)
        {
            // Those that left first: they went before the ones that are on the printer now.
            foreach (var left in q.Jobs.Where(x => !jobs.Any(j => j.Id == x.Key && j.Submitted == x.Value.Submitted)).OrderBy(x => x.Value.Went == 0 ? long.MaxValue : x.Value.Went).ThenBy(x => x.Value.Order).ToList())
            {
                Gone(q, left.Value);
                q.Slips.Remove(left.Key);
                q.Jobs.Remove(left.Key);
            }
            foreach (var j in jobs)
            {
                if (!q.Jobs.TryGetValue(j.Id, out var k))
                {
                    q.Jobs[j.Id] = k = new Known { Order = ++q.Next, Submitted = j.Submitted };
                    if (!j.Ours && !q.Slips.ContainsKey(j.Id)) q.Newest.Enqueue(k);
                    if (q.Newest.Count > 5) q.Newest.Dequeue();
                }
                if (j.Ours || q.Slips.ContainsKey(j.Id)) k.Ours = true; // Windows lists a job a moment before it has its name
                if (!j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete)) continue;
                if (!k.Begun) k.BeganAt = Environment.TickCount;
                k.Begun = true;
                if (!k.Ours && !k.Ended && j.Has(SpoolNative.Printed | SpoolNative.Complete)) Ended(q, k);
                if (!k.Ours && k.Went == 0) k.Went = ++q.Went;
            }
        }
    }

    static void Ended(PrinterQueue q, Known k)
    {
        k.Ended = true;
        q.Took.Enqueue((k, Environment.TickCount - k.BeganAt));
        if (q.Took.Count > 10) q.Took.Dequeue();
    }

    static void Gone(PrinterQueue q, Known k)
    {
        // A job seen waiting and then gone may have printed between two looks, or been cancelled: taken as printed.
        // One never read was gone before it was spooled: nothing of it came out.
        if (k.Ours || k.Nothing || !(k.Begun || k.Read)) return;
        if (k.Went == 0) k.Went = ++q.Went;
        q.LastGone = Math.Max(q.LastGone, k.Went);
    }

    // ---------- what a job turned out to be ----------

    /// <summary>
    /// Told by the agent. A printer command does not count as a paper. On a printer with «advanced printing features» off,
    /// drawn jobs reach the queue as the driver's own bytes: they are switched on once, so the next job keeps its text, and
    /// put back for good when that does not help or the printer stops on such a job. A POS that sends text itself is left alone.
    /// </summary>
    public void Seen(SpoolJob job, PaperForm form)
    {
        var q = Find(job.Printer);
        if (q == null) return;
        if (form == PaperForm.Nothing)
        {
            lock (q.Lock) if (q.Jobs.TryGetValue(job.Id, out var k) && k.Order == job.Order) k.Nothing = true;
            return;
        }
        if (KeepsText(q.Name) != null) return;
        lock (_rawOnly)
        {
            if (!Switched(q))
            {
                if (q.RawOnly && form == PaperForm.RawText) _cfg.Update(c => c.KeepsText[q.Name] = false);
                else if (q.RawOnly && form == PaperForm.RawDrawn) SwitchRawOnly(q, keepsText: true, "drawn jobs come without their text");
                return;
            }
            if (job.Order <= q.SwitchedAt) return; // sent before the switch
            if (form is PaperForm.Drawing) { q.Drawn = job.Id; return; } // proven when it printed (Look)
            SwitchRawOnly(q, keepsText: false, "its jobs still come without text");
        }
    }

    readonly object _rawOnly = new();

    /// <summary>The features were off and the program switched them on.</summary>
    bool Switched(PrinterQueue q) => _cfg.Read(c => c.Listened.Any(x => x.Name == q.Name && x.RawOnly));

    void SwitchRawOnly(PrinterQueue q, bool keepsText, string why)
    {
        IntPtr h = IntPtr.Zero;
        try
        {
            h = SpoolNative.Open(q.Name);
            uint a = SpoolNative.Attributes(h);
            lock (q.Lock) q.SwitchedAt = q.Next;
            if (keepsText) Record(q, true);
            else _cfg.Update(c => c.KeepsText[q.Name] = false); // first: whatever happens, not tried again
            SpoolNative.SetAttributes(h, keepsText ? a & ~SpoolNative.AttrRawOnly : a | SpoolNative.AttrRawOnly);
            if (!keepsText) Record(q, false);
            _log.Info($"queue: «{q.Name}»: advanced printing features {(keepsText ? "on" : "off again")}: {why}");
        }
        catch (Win32Exception ex) { _log.Warn($"queue: «{q.Name}»: advanced printing features not changed: {ex.Message}"); }
        finally { SpoolNative.Close(h); }
    }

    /// <summary>Whether the features go off again when the printer is put back; one that needed no change until now gets its record here.</summary>
    void Record(PrinterQueue q, bool rawOnly) => _cfg.Update(c =>
    {
        var l = c.Listened.FirstOrDefault(x => x.Name == q.Name);
        if (l == null) c.Listened.Add(l = new ListenedPrinter { Name = q.Name, KeptJobs = true });
        l.RawOnly = rawOnly;
    });

    /// <summary>After the switch: the first drawn job printed (it stays), or the printer stopped on one (put back).</summary>
    void WatchSwitch(PrinterQueue q, SpoolNative.Job j, Known k)
    {
        if (q.SwitchedAt < 0 || k.Order <= q.SwitchedAt || k.Ours) return;
        if (j.Has(SpoolNative.Error | SpoolNative.Blocked))
        {
            q.SwitchedAt = -1;
            lock (_rawOnly) if (KeepsText(q.Name) == null && Switched(q)) SwitchRawOnly(q, keepsText: false, "a job failed");
        }
        else if (j.Finished && q.Drawn == j.Id) { q.SwitchedAt = -1; _cfg.Update(c => c.KeepsText[q.Name] = true); }
    }

    /// <summary>
    /// What became of a slip: printed, or stopped with an error of its own. Then it goes, nothing of the till waits for it. (Out of paper,
    /// off or open is the printer's, not the slip's: Windows says so, and the slip waits as every paper does.)
    /// </summary>
    void WatchSlip(PrinterQueue q, SpoolNative.Job j, Known k)
    {
        if (!k.Ours)
        {
            if (j.Has(SpoolNative.Error | SpoolNative.Blocked)) q.Troubled = null; // the printer's trouble
            else if (j.Finished && q.Troubled is { } way && k.Order > q.TroubledAt) { q.Troubled = null; Tell(q, way, ok: false); }
            return;
        }
        QueuedSlip? s;
        lock (q.Lock) q.Slips.TryGetValue(j.Id, out s);
        if (s == null || s.Came) return;
        if (j.Finished) { s.Came = true; q.Troubled = null; Tell(q, s.Raw, ok: true); return; }
        bool blocked = j.Has(SpoolNative.Blocked);
        if (!blocked && !(j.Has(SpoolNative.Error) && j.Has(SpoolNative.Printing)) || j.Has(SpoolNative.PaperOut | SpoolNative.Offline | SpoolNative.UserIntervention | SpoolNative.Deleting)) { s.ErrorAt = 0; return; }
        if (s.ErrorAt == 0) s.ErrorAt = Environment.TickCount | 1;
        if (Environment.TickCount - s.ErrorAt < (blocked ? BlockedFor : ErrorFor)) return;
        _log.Warn($"slip: {j.Id} for job {s.Receipt.Id} stopped on the printer ({(blocked ? "blocked" : "error")}): taken away");
        s.Came = true; // looked at no more
        SpoolNative.Delete(q.Handle, j.Id);
        (q.Troubled, q.TroubledAt) = (s.Raw, k.Order);
        if (s.Told) Lost(s.Receipt);
    }

    void Tell(PrinterQueue q, bool raw, bool ok)
    {
        if (!SlipWays.Tell(_cfg, q.Name, raw, ok) || ok) return;
        _log.Warn($"slip: «{q.Name}» did not take a slip " + (raw ? "as bytes" : "drawn by its driver"));
    }

    // ---------- the slip ----------

    volatile PrinterQueue[] _live = Array.Empty<PrinterQueue>();

    PrinterQueue? Find(string printer) => _live.FirstOrDefault(q => q.Name == printer) ?? _live.FirstOrDefault(q => q.Formerly == printer);

    /// <summary>
    /// Puts a slip in the queue behind its receipt, where it waits until nothing can come between them (QueuedSlip). False, with
    /// nothing of ours left in the queue, when a newer paper went already. One that is taken back later is told by SlipLost.
    /// </summary>
    public bool PlaceSlip(SpoolJob receipt, Slip slip)
    {
        var q = Find(receipt.Printer);
        if (q == null || receipt.Of is not Known of) return false;
        if (q.Pool) { Once($"slip: «{q.Name}» prints on several ports: no slips on it"); return false; }
        bool raw = GoesRaw(q, slip);
        if (Place(q, of, receipt, slip, raw) is { } placed) return placed;
        // Windows or the driver refused it before anything was printed: the other way, now, where the printer is known to take it.
        Tell(q, raw, ok: false);
        if (!OtherWay(q, slip, raw)) return false;
        if (Place(q, of, receipt, slip, !raw) is { } other) return other;
        Tell(q, !raw, ok: false); // both: the printer, or Windows
        return false;
    }

    /// <summary>Null: it was refused, and nothing of it is left in the queue.</summary>
    bool? Place(PrinterQueue q, Known of, SpoolJob receipt, Slip slip, bool raw)
    {
        IntPtr h = IntPtr.Zero;
        SlipJob? job = null;
        var mine = new QueuedSlip { Receipt = receipt, Of = of, Raw = raw, AskedAt = receipt.Since.ElapsedMilliseconds };
        try
        {
            h = SpoolNative.Open(q.Name);
            lock (q.Lock)
            {
                var jobs = Listed(q, h);
                if (Decide(q, jobs, mine).Late is { } late) { _log.Info($"slip: for job {receipt.Id} not printed: {late} ({Times(q, mine)})"); return false; }
            }
            job = raw ? new RawSlipJob(q.Name, slip) : _slips.Drawn(q.Name, slip);
            uint id = job.Begin();
            if (id == 0) { _log.Warn("slip: the printer did not take it"); return null; }
            lock (q.Lock) { mine.Id = id; q.Slips[id] = mine; }
            // Paused while it is still empty: from its first page on it could be printed at any moment.
            if (!SpoolNative.Pause(h, id)) { _log.Warn("slip: could not wait in the queue: " + new Win32Exception().Message); return false; }
            if (!job.Print()) { _log.Warn("slip: not written"); return null; }
            job.End();
            q.SlipRaw = raw;
            mine.WrittenAt = receipt.Since.ElapsedMilliseconds;
            lock (q.Lock) mine.Ready = true;
            foreach (var other in Tend(q, h)) Lost(other);
            lock (q.Lock) return mine.Told = mine.Lost == null;
        }
        catch (Win32Exception ex) { _log.Error("slip: " + ex.Message); return mine.Ready ? false : null; } // (written: it may come out yet)
        finally
        {
            if (mine.Id != 0 && !mine.Told && mine.Lost == null)
            {
                lock (q.Lock) { q.Slips.Remove(mine.Id); mine.Lost = "not written"; }
                SpoolNative.Delete(h, mine.Id);
            }
            job?.Dispose();
            SpoolNative.Close(h);
        }
    }

    /// <summary>As the owner found it works, else ESC/POS bytes when the POS or the driver speaks them; the other way after that one failed (SlipWays).</summary>
    bool GoesRaw(PrinterQueue q, Slip slip)
    {
        bool usual = _cfg.Read(c => c.SlipWay.TryGetValue(q.Name, out var way) ? way : (bool?)null) ?? (slip.Raw || _slips.SpeaksEscPos(q.Name, q.Driver));
        if (_cfg.Read(c => c.SlipFails.Count == 0)) return usual;
        bool other = OtherWay(q, slip, usual), goes = _cfg.Read(c => SlipWays.Choose(c, q.Name, usual, other));
        if (goes != usual && q.SlipRaw == usual)
        {
            string how = "slips go " + (goes ? "as bytes" : "through the driver") + " now, the other way was refused";
            _log.Info($"slip: «{q.Name}»: {how}");
            Adapted?.Invoke(how);
        }
        return goes;
    }

    /// <summary>Whether this printer is known to take a slip the other way too: letters all over the paper are worse than no slip.</summary>
    bool OtherWay(PrinterQueue q, Slip slip, bool raw) => raw ? !DriverSlip.TextOnly(q.Driver) : slip.Raw || _slips.SpeaksEscPos(q.Name, q.Driver);

    /// <summary>The owner saw no slip: this one again, now, the other way, which the printer keeps.</summary>
    public bool PrintOtherWay(string printer, Slip slip)
    {
        var q = Find(printer);
        if (q == null) return false;
        bool raw = !(q.SlipRaw ?? GoesRaw(q, slip)); // (the driver may have told its language only after that slip)
        _cfg.Update(c => { c.SlipWay[printer] = raw; c.SlipFails.Remove(printer + "|raw"); c.SlipFails.Remove(printer + "|drawn"); });
        _log.Info($"slip: «{printer}»: no paper came out, now " + (raw ? "as ESC/POS bytes" : "drawn by its driver"));
        return Alone(printer, slip, raw);
    }

    /// <summary>A slip that belongs behind no receipt (the setup's check slip), as slips of this printer go.</summary>
    public bool PrintAlone(string printer, Slip slip)
    {
        var q = Find(printer);
        if (q == null) return false;
        bool raw = GoesRaw(q, slip);
        if (!Alone(printer, slip, raw)) return false;
        q.SlipRaw = raw;
        return true;
    }

    bool Alone(string printer, Slip slip, bool raw)
    {
        using SlipJob job = raw ? new RawSlipJob(printer, slip) : _slips.Drawn(printer, slip);
        if (job.Begin() == 0 || !job.Print()) return false;
        job.End();
        return true;
    }

    // ---------- putting the printers back ----------

    /// <summary>
    /// Every printer the program changed goes back to exactly how it was, and no job of ours or kept for us stays. True when
    /// all are confirmed; one that did not answer stays recorded for the next try.
    /// </summary>
    /// <param name="save">False for the watchdog, which never writes the config.</param>
    /// <param name="only">One printer, not all.</param>
    public static bool Disarm(ConfigStore cfg, RollingLog log, bool save = true, string? only = null)
    {
        bool all = true;
        foreach (var l in cfg.Read(c => c.Listened.Where(x => only == null || x.Name.Equals(only, StringComparison.OrdinalIgnoreCase)).ToList()))
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                try { h = SpoolNative.Open(l.Name); }
                catch (Win32Exception) when (Missing(l.Name)) { log.Info($"queue: «{l.Name}» was deleted from Windows"); Forget(l); continue; }
                foreach (var j in SpoolNative.Jobs(h)) if (j.Ours && !j.Has(SpoolNative.Printing)) SpoolNative.Delete(h, j.Id);
                uint a = SpoolNative.Attributes(h) & ~(SpoolNative.AttrKeepPrinted | SpoolNative.AttrDirect);
                if (l.KeptJobs) a |= SpoolNative.AttrKeepPrinted;
                if (l.Direct) a |= SpoolNative.AttrDirect;
                if (l.RawOnly) a |= SpoolNative.AttrRawOnly;
                Clean(h, l);
                SpoolNative.SetAttributes(h, a);
                Clean(h, l); // printed between the two
                log.Info($"queue: «{l.Name}» is as it was");
                Forget(l);
            }
            catch (Win32Exception ex) { all = false; log.Error($"queue: «{l.Name}» not put back: {ex.Message}"); }
            finally { SpoolNative.Close(h); }
        }
        return all;
        void Forget(ListenedPrinter l) { if (save) cfg.Update(c => c.Listened.RemoveAll(x => x.Name == l.Name)); }
    }

    /// <summary>For the watchdog while the program is not running: printed jobs Windows kept for it go.</summary>
    public static void Clean(ConfigStore cfg, RollingLog log)
    {
        foreach (var l in cfg.Current.Listened)
        {
            IntPtr h = IntPtr.Zero;
            try { h = SpoolNative.Open(l.Name); Clean(h, l); }
            catch (Win32Exception ex) { log.Warn($"queue: «{l.Name}» not cleaned: {ex.Message}"); }
            finally { SpoolNative.Close(h); }
        }
    }

    static void Clean(IntPtr h, ListenedPrinter l)
    {
        foreach (var j in SpoolNative.Jobs(h))
            if (j.Ours && !j.Finished && j.Has(SpoolNative.Printing) && j.Has(SpoolNative.Paused)) SpoolNative.Resume(h, j.Id);
            else if ((j.Finished && (j.Ours || !l.KeptJobs)) || (j.Ours && j.Has(SpoolNative.Paused) && !j.Has(SpoolNative.Printing))) SpoolNative.Delete(h, j.Id);
    }

    /// <summary>True only when Windows answers and this printer is not there.</summary>
    static bool Missing(string name)
    {
        try { return SpoolNative.LocalPrinters() is { Count: > 0 } all && !all.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); }
        catch (Win32Exception) { return false; }
    }
}
