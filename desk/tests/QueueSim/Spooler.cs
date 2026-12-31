using System.ComponentModel;

namespace DaymanDesk.App;

/// <summary>
/// An invented Windows spooler with one printer, for SpoolWatcher: it prints as desk/tests/SpoolE2E/Probe.cs measured on Server
/// 2022, 2025 and Windows 11. In the order of the queue, jobs that are paused or not closed passed over; but a drawn document that
/// is still open and has its page goes before all that waits. Every call of the program may freeze for a while (Freeze).
/// </summary>
static class SpoolNative
{
    public const uint AttrDirect = 0x2, AttrKeepPrinted = 0x100, AttrRawOnly = 0x1000;
    public const uint Paused = 0x1, Error = 0x2, Deleting = 0x4, Spooling = 0x8, Printing = 0x10, Offline = 0x20, PaperOut = 0x40, Printed = 0x80,
        Deleted = 0x100, Blocked = 0x200, UserIntervention = 0x400, Restart = 0x800, Complete = 0x1000;
    public const int MaxJob = 32 << 20;
    public const string SlipName = "Dayman QR", LanguageName = SlipName + " (test, no paper)";

    public sealed class Printer { public string Name = "", Port = "", Driver = ""; public uint Attributes; }

    public sealed class Job
    {
        public uint Id, Status, Position;
        public string Document = "", Datatype = "RAW";
        public long Submitted;
        public bool Has(uint flags) => (Status & flags) != 0;
        public bool Finished => Has(Printed | Complete) && !Has(Paused | Error | Deleting | Spooling | Printing | Offline | PaperOut | Blocked | UserIntervention | Restart);
        public bool Ours => Document.StartsWith(SlipName, StringComparison.Ordinal);
    }

    sealed class J { public uint Id, Status; public string Name = ""; public byte[] Data = Array.Empty<byte>(); public long Sent; public bool Page, Till; }

    static readonly object L = new();
    static readonly List<J> Queue = new();
    static readonly AutoResetEvent Changed = new(false), Work = new(false);
    static uint _id;
    [ThreadStatic] static uint _mine;

    static readonly Printer P = new() { Name = "Till", Port = "USB001", Driver = "Generic / Text Only" };
    /// <summary>What came out: a receipt's name, or "Q" and the text of the slip.</summary>
    public static readonly List<string> Paper = new();
    /// <summary>The till draws its receipts (else it sends bytes): how long until the page is there, and how long it stays open after.</summary>
    public static bool Drawn;
    public static int DrawMs, OpenMs, PrintMs;
    /// <summary>Windows takes this long from one job to the next.</summary>
    const int BetweenMs = 15;
    /// <summary>Milliseconds the program loses at this call.</summary>
    public static Func<int>? Freeze;
    /// <summary>Every so many slips one stops on the printer: with this status until it is deleted. Nothing of it comes out.</summary>
    public static int StopEvery;
    public static uint StopWith;
    static int _slipsSeen;
    /// <summary>Documents that went before older ones, and slips that were paused on the printer.</summary>
    public static int Jumped, Halted;

    static void Frozen() { if (Freeze?.Invoke() is int ms and > 0) Thread.Sleep(ms); }
    static J? Of(uint id) => Queue.FirstOrDefault(j => j.Id == id);
    static void Tell() { Changed.Set(); Work.Set(); }

    public static IntPtr Open(string name) => name == P.Name ? new IntPtr(7) : throw new Win32Exception(1801);
    public static void Close(IntPtr h) { }
    public static Win32Exception Last(string what) => new(5, what);
    public static List<Printer> LocalPrinters() { lock (L) return new() { new Printer { Name = P.Name, Port = P.Port, Driver = P.Driver, Attributes = P.Attributes } }; }
    public static List<string> Connections() => new();
    public static uint Attributes(IntPtr h) { lock (L) return P.Attributes; }
    public static void SetAttributes(IntPtr h, uint a) { lock (L) P.Attributes = a; }
    public static IntPtr Notify(IntPtr h) => new(9);
    public static bool NotifyAgain(IntPtr change) => true;
    public static void NotifyEnd(IntPtr change) { }
    // (The stop handle is not among those waited for: the wait is short.)
    public static int Wait(IntPtr[] handles, uint ms) => Stopping ? 0 : Changed.WaitOne((int)Math.Min(ms, 200)) ? 1 : -1;
    public static volatile bool Stopping;

    public static List<Job> Jobs(IntPtr h)
    {
        List<Job> r;
        lock (L) r = Queue.Select((j, i) => new Job { Id = j.Id, Status = j.Status, Position = (uint)i + 1, Document = j.Name, Submitted = j.Sent, Datatype = j.Till && Drawn ? "NT EMF 1.008" : "RAW" }).ToList();
        Frozen();
        return r;
    }

    public static byte[]? Read(IntPtr h, string name, uint id) { Thread.Sleep(1); lock (L) return name == P.Name ? Of(id)?.Data : null; }
    /// <summary>The owner gives the printer another name.</summary>
    public static void Rename(string name) { lock (L) P.Name = name; }
    public static bool Pause(IntPtr h, uint id) => Do(id, j => { if ((j.Status & Printing) != 0) Halted++; j.Status |= Paused; });
    public static bool Resume(IntPtr h, uint id) => Do(id, j => j.Status &= ~Paused);
    public static bool Delete(IntPtr h, uint id) => Do(id, j => { if ((j.Status & Printing) != 0) j.Status |= Deleting; else Queue.Remove(j); });
    public static bool Move(IntPtr h, uint id, uint position) => Do(id, j => { Queue.Remove(j); Queue.Insert((int)Math.Min(Queue.Count, position - 1), j); });

    static bool Do(uint id, Action<J> what)
    {
        Frozen();
        lock (L)
        {
            if (Of(id) is not { } j) return false;
            what(j);
        }
        Tell();
        Frozen();
        return true;
    }

    public static uint StartRaw(IntPtr h, string name)
    {
        lock (L) Queue.Add(new J { Id = _mine = ++_id, Name = name, Status = Spooling, Sent = _id });
        Tell();
        return _mine;
    }

    public static bool WriteRaw(IntPtr h, byte[] d) { lock (L) { if (Of(_mine) is not { } j) return false; j.Data = d; return true; } }
    public static void EndRaw(IntPtr h) { Frozen(); lock (L) if (Of(_mine) is { } j) j.Status &= ~Spooling; Tell(); }

    /// <summary>A till prints: it opens its document, draws the page, closes it.</summary>
    public static void Till(string name, byte[] data)
    {
        J j;
        lock (L) Queue.Add(j = new J { Id = ++_id, Name = name, Sent = _id, Till = true, Status = Drawn ? Spooling : 0, Data = Drawn ? Array.Empty<byte>() : data });
        Tell();
        if (!Drawn) return;
        Thread.Sleep(DrawMs);
        lock (L) { j.Page = true; j.Data = data; }
        Tell();
        Thread.Sleep(OpenMs);
        lock (L) j.Status &= ~Spooling;
        Tell();
    }

    /// <summary>A slip that a killed program left paused.</summary>
    public static void Leftover() { lock (L) Queue.Add(new J { Id = ++_id, Name = SlipName, Sent = _id, Status = Paused, Data = "0"u8.ToArray() }); Tell(); }

    /// <summary>Jobs that are not printed yet.</summary>
    public static int Waiting() { lock (L) return Queue.Count(j => (j.Status & Printed) == 0); }

    /// <summary>The printer's own thread.</summary>
    public static void Print()
    {
        while (true)
        {
            J? j;
            lock (L)
            {
                const uint no = Printed | Paused | Printing;
                j = Queue.FirstOrDefault(x => x.Till && x.Page && (x.Status & Spooling) != 0 && (x.Status & no) == 0);
                if (j != null && Queue.TakeWhile(x => x != j).Any(x => (x.Status & (no | Spooling)) == 0)) Jumped++;
                j ??= Queue.FirstOrDefault(x => (x.Status & (Spooling | no)) == 0);
                if (j != null) j.Status |= Printing;
            }
            if (j == null) { Work.WaitOne(1); continue; }
            if (StopEvery > 0 && j.Name == SlipName && ++_slipsSeen % StopEvery == 0)
            {
                lock (L) j.Status |= StopWith;
                Tell();
                while (true) { lock (L) if ((j.Status & Deleting) != 0) { Queue.Remove(j); break; } Thread.Sleep(5); }
                Tell();
                continue;
            }
            Tell();
            Thread.Sleep(PrintMs);
            while (true) { lock (L) if ((j.Status & (Spooling | Paused)) == 0) break; Thread.Sleep(1); }
            lock (L)
            {
                Paper.Add(j.Name == SlipName ? "Q" + System.Text.Encoding.ASCII.GetString(j.Data) : j.Name);
                j.Status = (j.Status & ~Printing) | Printed;
                if ((j.Status & Deleting) != 0) Queue.Remove(j);
            }
            Tell();
            Thread.Sleep(BetweenMs);
        }
    }
}
