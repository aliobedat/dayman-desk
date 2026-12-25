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
        /// document first (HeldSlip).
        /// </summary>
        public long Went;
        public bool Ours, Read;
        /// <summary>A printer command: it does not come between a receipt and its slip.</summary>
        public bool Nothing;
    }

    sealed class PrinterQueue
    {
        public string Name = "", Driver = "";
        public IntPtr Handle, Change;
        /// <summary>The shop itself keeps printed documents: its jobs stay.</summary>
        public bool KeptJobs;
        public bool First = true;
        /// <summary>«Advanced printing features» are off on it now.</summary>
        public bool RawOnly;
        /// <summary>The last job before they were switched on (-1: nothing to watch), and the job that then came with its text.</summary>
        public long SwitchedAt = -1;
        public uint Drawn;
        /// <summary>How the last slip went: as ESC/POS bytes, or drawn by the driver.</summary>
        public bool? SlipRaw;
        /// <summary>Guards Jobs, Next and LastGone. Never held while something prints.</summary>
        public readonly object Lock = new();
        public readonly Dictionary<uint, Known> Jobs = new();
        public long Next;
        /// <summary>How many papers began to print, and the last of them (Known.Went) that left the queue.</summary>
        public long Went, LastGone;
        /// <summary>The slips begun, by number (known before Windows shows their name), and whose they are.</summary>
        public readonly Dictionary<uint, SpoolJob> Slips = new();
        /// <summary>Drawn slips that have their place and are still empty: each is drawn when its receipt begins to print.</summary>
        public readonly List<HeldSlip> Held = new();
        /// <summary>The jobs handed on (number and time sent), newest last: a paper is read once, whatever Windows' lists say later.</summary>
        public readonly List<(uint Id, long Submitted)> Handed = new();
    }

    /// <summary>
    /// Windows prints a drawn document whose page is written and that is not closed yet before everything that waits, when the
    /// printer becomes free in that moment («start printing immediately»; desk/tests/SpoolE2E/Probe.cs shows it without Desk, on
    /// Server 2022, 2025 and Windows 11). An empty document never jumps. So a drawn slip takes its place empty and is drawn only
    /// when nothing but its own receipt is before it. Slips of ESC/POS bytes never jump and are written at once.
    /// </summary>
    sealed class HeldSlip
    {
        public SlipJob Job = null!;
        public uint Id;
        public SpoolJob Receipt = null!;
        public Known Of = null!;
        public int Taken;
    }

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

    /// <summary>Raised on the watcher's thread, per printer in print order. Must return at once.</summary>
    public event Action<SpoolJob>? JobRead;
    /// <summary>A slip that had its place (PlaceSlip said true) did not come out after all: a newer paper went before it.</summary>
    public event Action<SpoolJob>? SlipLost;
    /// <summary>A printer was found, lost or changed.</summary>
    public event Action? Changed;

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
                if (first || printersAt.Elapsed >= PrintersEvery)
                {
                    printersAt.Restart();
                    FindPrinters();
                    first = false;
                }
                var queues = _queues.Values.ToList();
                foreach (var q in queues) if (!Look(q)) { Drop(q); first = true; }
                // The first 60 printers wake the thread at once, any other within a second.
                var waiting = queues.Where(q => q.Change != IntPtr.Zero).Take(60).ToList();
                var handles = new[] { _stop.SafeWaitHandle.DangerousGetHandle() }.Concat(waiting.Select(q => q.Change)).ToArray();
                int hit = SpoolNative.Wait(handles, 1000);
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
            List<HeldSlip> held;
            lock (q.Lock) { held = q.Held.ToList(); q.Held.Clear(); }
            foreach (var s in held) Lose(q, s, "the program stops");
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
    /// (the setup), every printer on this PC that prints paper, a newly plugged one too.
    /// </summary>
    void FindPrinters()
    {
        var all = SpoolNative.LocalPrinters();
        FollowNames(all);
        var receipts = _cfg.Read(c => c.ReceiptPrinters.ToList());
        foreach (var p in all)
        {
            if (receipts.Count > 0 && !_all && !receipts.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) { LetGo(p.Name); continue; }
            if (QueueFilter.Skip(p.Name, p.Port, p.Driver) is { } why) { Once($"queue: «{p.Name}» not read: {why}"); continue; }
            _queues.TryGetValue(p.Name, out var q);
            const uint need = SpoolNative.AttrKeepPrinted;
            bool rawOnly = (p.Attributes & SpoolNative.AttrRawOnly) != 0;
            bool ready = (p.Attributes & (need | SpoolNative.AttrDirect)) == need && !(rawOnly && KeepsText(p.Name) == true);
            if (q != null) q.RawOnly = rawOnly;
            if (q != null && q.Handle != IntPtr.Zero && ready) continue;
            IntPtr h = IntPtr.Zero;
            try
            {
                h = SpoolNative.Open(p.Name);
                bool armed = Arm(h, p, ready);
                if (q == null)
                {
                    bool kept = _cfg.Read(c => c.Listened.FirstOrDefault(x => x.Name == p.Name)?.KeptJobs ?? true);
                    q = new PrinterQueue { Name = p.Name, KeptJobs = kept, RawOnly = rawOnly };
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
            if (!both && _queues.TryGetValue(old, out var q)) { Drop(q); _queues.Remove(old); }
        }
        // (Its own port may have changed under the same name.)
        var places = now.Where(p => _cfg.Read(c => (c.ReceiptPrinters.Contains(p.Name) || c.Listened.Any(l => l.Name == p.Name)) && !(c.PrinterPlaces.TryGetValue(p.Name, out var at) && at == p.Port + "|" + p.Driver))).ToList();
        if (places.Count > 0) _cfg.Update(c => { foreach (var p in places) c.PrinterPlaces[p.Name] = p.Port + "|" + p.Driver; });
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
                ReadJob(q, j, k);
                k.Read = true;
            }
            WatchSwitch(q, j, k);
            if (j.Finished && (k.Ours || (k.Read && !q.KeptJobs))) SpoolNative.Delete(q.Handle, j.Id);
        }
        WatchSlips(q, jobs);
        return true;
    }

    /// <summary>Slips whose receipt began to print are drawn; one that waits behind a newer paper is taken back before it comes out there.</summary>
    void WatchSlips(PrinterQueue q, List<SpoolNative.Job> jobs)
    {
        List<HeldSlip> now, gone;
        var late = new List<(uint Id, SpoolJob Receipt)>();
        lock (q.Lock)
        {
            now = q.Held.Where(s => s.Of.Begun).ToList();
            // It left the queue and was never seen on the printer: cancelled there.
            gone = q.Held.Where(s => !s.Of.Begun && !q.Jobs.Values.Contains(s.Of)).ToList();
            q.Held.RemoveAll(s => now.Contains(s) || gone.Contains(s));
            // (Slips that are written and wait.)
            foreach (var j in jobs.Where(j => q.Slips.ContainsKey(j.Id) && !j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete | SpoolNative.Spooling | SpoolNative.Deleting)))
            {
                var receipt = q.Slips[j.Id];
                if (AnotherWent(q, receipt)) { late.Add((j.Id, receipt)); continue; }
                // Its receipt was printed before its turn: the slip goes to the front as well.
                if (receipt.Of is Known { Went: > 0 } && jobs.Where(o => Paper(q, o)).Select(o => o.Position).DefaultIfEmpty(uint.MaxValue).Min() is var first && first < j.Position) SpoolNative.Move(q.Handle, j.Id, first);
            }
        }
        foreach (var s in now) _ = Task.Run(() => Draw(q, s));
        foreach (var s in gone) Lose(q, s, "its receipt was cancelled");
        foreach (var (id, receipt) in late)
        {
            if (!SpoolNative.Delete(q.Handle, id)) continue;
            lock (q.Lock) q.Slips.Remove(id);
            _log.Warn($"slip: Windows printed another paper before slip {id}: taken back");
            Lost(receipt);
        }
    }

    /// <summary>Another paper began after this receipt did. Under the queue's lock.</summary>
    static bool AnotherWent(PrinterQueue q, SpoolJob receipt) =>
        receipt.Of is Known { Went: > 0 and var went } && (q.LastGone > went || q.Jobs.Values.Any(k => !k.Ours && !k.Nothing && k.Read && k.Went > went));

    /// <summary>A paper that waits to be printed. Under the queue's lock.</summary>
    static bool Paper(PrinterQueue q, SpoolNative.Job j) =>
        !j.Ours && !j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete) && q.Jobs.TryGetValue(j.Id, out var k) && !k.Ours && !k.Nothing;

    void Lose(PrinterQueue q, HeldSlip s, string why)
    {
        if (Interlocked.Exchange(ref s.Taken, 1) == 1) return;
        s.Job.Dispose(); // (empty: nothing of it is printed)
        try
        {
            var h = SpoolNative.Open(q.Name);
            try { SpoolNative.Delete(h, s.Id); }
            finally { SpoolNative.Close(h); }
        }
        catch (Win32Exception) { }
        _log.Warn($"slip: {s.Id} for job {s.Receipt.Id} not printed: {why}");
        Lost(s.Receipt);
    }

    void Lost(SpoolJob receipt)
    {
        try { SlipLost?.Invoke(receipt); }
        catch (Exception ex) { _log.Error("slip lost handler: " + ex.Message); }
    }

    /// <summary>Its receipt is on the printer: the slip that holds the place after it is drawn now.</summary>
    void Draw(PrinterQueue q, HeldSlip s)
    {
        IntPtr h = IntPtr.Zero;
        string? why = null;
        try
        {
            h = SpoolNative.Open(q.Name);
            if (!Place(q, h, s.Receipt, s.Id)) why = "a newer paper went first";
            else if (!s.Job.Print()) why = "not written";
            else if (TooLate(q, h, s.Receipt, s.Id, out var mine)) why = "a newer paper went while it was drawn";
            else if (Interlocked.Exchange(ref s.Taken, 1) == 0)
            {
                s.Job.End();
                s.Job.Dispose();
                _log.Info($"slip: behind its receipt, {s.Receipt.Since.ElapsedMilliseconds} ms after it was read, drawn when it began to print (job {s.Receipt.Id}, slip {s.Id} at place {mine?.Position})");
                q.SlipRaw = false;
                return;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or ObjectDisposedException) { why = ex.Message; }
        finally { SpoolNative.Close(h); }
        Lose(q, s, why ?? "stopped");
    }

    void ReadJob(PrinterQueue q, SpoolNative.Job j, Known k)
    {
        if (q.Handed.Contains((j.Id, j.Submitted))) { _log.Warn($"queue: job {j.Id} on «{q.Name}» seen as new again: not read twice"); return; }
        var data = SpoolNative.Read(q.Handle, q.Name, j.Id);
        if (data == null) { _log.Warn($"queue: job {j.Id} on «{q.Name}» could not be read (over {SpoolNative.MaxJob >> 20} MB, or gone)"); return; }
        // A drawer kick or a status query right after a receipt must not stop its slip.
        if (data.Length < SmallestPaper || (j.Datatype.StartsWith("RAW", StringComparison.OrdinalIgnoreCase) && DeskAgent.PrintsNothing(data)))
        {
            lock (q.Lock) k.Nothing = true;
            return;
        }
        Interlocked.Exchange(ref _lastJobTicks, DateTimeOffset.UtcNow.UtcTicks);
        q.Handed.Add((j.Id, j.Submitted));
        if (q.Handed.Count > 500) q.Handed.RemoveRange(0, 250);
        try { JobRead?.Invoke(new SpoolJob { Printer = q.Name, Id = j.Id, Datatype = j.Datatype, Data = data, Order = k.Order, Of = k }); }
        catch (Exception ex) { _log.Error("queue: job handler: " + ex.Message); }
    }

    /// <summary>
    /// At start: jobs that printed while the program was closed are not read (removed unless the shop keeps its jobs), and a
    /// waiting receipt that has its slip behind it already is not read twice.
    /// </summary>
    static void SkipOld(PrinterQueue q, List<SpoolNative.Job> jobs)
    {
        lock (q.Lock)
            for (int i = 0; i < jobs.Count; i++)
                if (q.Jobs.TryGetValue(jobs[i].Id, out var k) && (jobs[i].Finished || (i + 1 < jobs.Count && jobs[i + 1].Ours))) k.Read = true;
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
                if (!q.Jobs.TryGetValue(j.Id, out var k)) q.Jobs[j.Id] = k = new Known { Order = ++q.Next, Submitted = j.Submitted };
                if (j.Ours || q.Slips.ContainsKey(j.Id)) k.Ours = true; // Windows lists a job a moment before it has its name
                if (!j.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete)) continue;
                k.Begun = true;
                if (!k.Ours && k.Went == 0) k.Went = ++q.Went;
            }
        }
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

    // ---------- the slip ----------

    volatile PrinterQueue[] _live = Array.Empty<PrinterQueue>();

    PrinterQueue? Find(string printer) => _live.FirstOrDefault(q => q.Name == printer);

    /// <summary>
    /// Prints a slip right behind its receipt: the slip's job is moved to the place after the receipt before it holds
    /// anything to print. False, with nothing of ours left in the queue, when a newer paper is on the printer already or
    /// Windows did not put the slip there.
    /// </summary>
    public bool PlaceSlip(SpoolJob receipt, Slip slip)
    {
        var q = Find(receipt.Printer);
        if (q == null) return false;
        IntPtr h = IntPtr.Zero;
        uint id = 0;
        SlipJob? job = null;
        try
        {
            h = SpoolNative.Open(receipt.Printer);
            bool raw = GoesRaw(q, slip);
            if (TooLate(q, h, receipt, 0, out _)) { _log.Info("slip: a newer paper is on the printer: not printed"); return false; }
            job = raw ? new RawSlipJob(receipt.Printer, slip) : _slips.Drawn(receipt.Printer, slip);
            id = job.Begin();
            if (id == 0) { _log.Warn("slip: the printer did not take it"); return false; }
            lock (q.Lock) q.Slips[id] = receipt;
            if (!Place(q, h, receipt, id)) return false;
            if (!raw)
            {
                var held = new HeldSlip { Job = job, Id = id, Receipt = receipt };
                bool waits;
                lock (q.Lock)
                {
                    waits = q.Jobs.TryGetValue(receipt.Id, out var of) && of.Order == receipt.Order && !of.Begun;
                    if (waits) { held.Of = of!; q.Held.Add(held); }
                }
                if (waits)
                {
                    _log.Info($"slip: {id} has its place behind job {receipt.Id}, drawn when that prints");
                    (id, job) = (0, null);
                    return true;
                }
            }
            if (!job.Print()) { _log.Warn("slip: not written"); return false; }
            if (TooLate(q, h, receipt, id, out _)) { _log.Info("slip: a newer paper went while it was written: not printed"); return false; }
            job.End();
            // Windows could have begun a newer paper while the slip was written: then the slip waits behind it, and goes.
            if (TooLate(q, h, receipt, id, out var mine) && mine is { } m && !m.Has(SpoolNative.Printing | SpoolNative.Printed | SpoolNative.Complete))
            {
                _log.Warn("slip: a newer paper went first: taken back");
                return false;
            }
            id = 0;
            q.SlipRaw = raw;
            _log.Info($"slip: behind its receipt, {receipt.Since.ElapsedMilliseconds} ms after it was read (job {receipt.Id}, slip {mine?.Id} at place {mine?.Position})");
            return true;
        }
        catch (Win32Exception ex) { _log.Error("slip: " + ex.Message); return false; }
        finally
        {
            if (id != 0) SpoolNative.Delete(h, id);
            job?.Dispose();
            SpoolNative.Close(h);
        }
    }

    /// <summary>As the owner found it works, else ESC/POS bytes when the POS or the driver speaks them.</summary>
    bool GoesRaw(PrinterQueue q, Slip slip) =>
        _cfg.Read(c => c.SlipWay.TryGetValue(q.Name, out var way) ? way : (bool?)null) ?? (slip.Raw || _slips.SpeaksEscPos(q.Name, q.Driver));

    /// <summary>The owner saw no slip: this one again, now, the other way, which the printer keeps.</summary>
    public bool PrintOtherWay(string printer, Slip slip)
    {
        var q = Find(printer);
        if (q == null) return false;
        bool raw = !(q.SlipRaw ?? GoesRaw(q, slip)); // (the driver may have told its language only after that slip)
        _cfg.Update(c => c.SlipWay[printer] = raw);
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

    /// <summary>Another paper began to print after this receipt did (or is gone from the queue already).</summary>
    static bool TooLate(PrinterQueue q, IntPtr h, SpoolJob receipt, uint slip, out SpoolNative.Job? mine)
    {
        for (int i = 0; ; i++)
        {
            // An answer that took long is old news on a busy PC, and a slip under another receipt is the worst thing: asked again.
            var asked = System.Diagnostics.Stopwatch.StartNew();
            var jobs = Listed(q, h);
            for (int again = 0; again < 3 && asked.ElapsedMilliseconds > 8; again++)
            {
                asked.Restart();
                jobs = Listed(q, h);
            }
            mine = jobs.FirstOrDefault(j => j.Id == slip);
            bool unread;
            lock (q.Lock)
            {
                if (receipt.Of is not Known { Went: > 0 and var went }) return false; // not printed yet: its slip waits behind it, whatever else goes first
                if (q.LastGone > went) return true;
                var newer = q.Jobs.Values.Where(k => !k.Ours && !k.Nothing && k.Went > went).ToList();
                if (newer.Count == 0) return false;
                unread = newer.All(k => !k.Read);
            }
            // Not read yet: maybe only a drawer kick. The listener reads it within milliseconds.
            if (!unread || i == 10) return true;
            Thread.Sleep(10);
        }
    }

    bool Place(PrinterQueue q, IntPtr h, SpoolJob receipt, uint slip)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (TooLate(q, h, receipt, slip, out _)) { _log.Info("slip: a newer paper went first: taken back"); return false; }
            var jobs = SpoolNative.Jobs(h);
            var mine = jobs.FirstOrDefault(j => j.Id == slip);
            if (mine == null) return false;
            var me = jobs.FirstOrDefault(j => j.Id == receipt.Id && !j.Finished);
            // Where the slip belongs: behind the receipt, or, when it printed, in front of everything that waits.
            // (A receipt that Windows printed before its turn leaves older ones waiting before the slip.)
            bool went;
            lock (q.Lock) went = receipt.Of is Known { Went: > 0 };
            var waiting = jobs.Where(j => j.Id != slip && j.Id != receipt.Id && !j.Finished && !j.Ours && !j.Has(SpoolNative.Printing) && (went || me == null || j.Position > me.Position)).ToList();
            bool behind = me == null || mine.Position > me.Position;
            if ((behind || went) && waiting.All(j => j.Position > mine.Position)) return true;
            uint to = waiting.Count > 0 && (went || me == null) ? waiting.Min(j => j.Position) : me != null ? me.Position + 1 : mine.Position;
            if (!SpoolNative.Move(h, slip, to)) _log.Warn("slip: not moved: " + new Win32Exception().Message);
        }
        _log.Warn("slip: Windows did not put it behind its receipt: taken back");
        return false;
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
        foreach (var j in SpoolNative.Jobs(h)) if (j.Finished && (j.Ours || !l.KeptJobs)) SpoolNative.Delete(h, j.Id);
    }

    /// <summary>True only when Windows answers and this printer is not there.</summary>
    static bool Missing(string name)
    {
        try { return SpoolNative.LocalPrinters() is { Count: > 0 } all && !all.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); }
        catch (Win32Exception) { return false; }
    }
}
