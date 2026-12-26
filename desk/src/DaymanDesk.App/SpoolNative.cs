using System.ComponentModel;
using System.Runtime.InteropServices;

namespace DaymanDesk.App;

/// <summary>Desk 3: the few winspool calls the queue listener needs. No WMI, no PowerShell. Every handle is closed by its caller.</summary>
static class SpoolNative
{
    public const uint AttrDirect = 0x2, AttrKeepPrinted = 0x100, AttrRawOnly = 0x1000;
    public const uint Paused = 0x1, Error = 0x2, Deleting = 0x4, Spooling = 0x8, Printing = 0x10, Offline = 0x20, PaperOut = 0x40, Printed = 0x80,
        Deleted = 0x100, Blocked = 0x200, UserIntervention = 0x400, Restart = 0x800, Complete = 0x1000;
    const uint AllAccess = 0x000F000C, ChangeJob = 0x0000FF00, ControlPause = 1, ControlResume = 2, ControlDelete = 5, EnumLocal = 2, EnumConnections = 4;
    /// <summary>A bigger job is no receipt: it is left alone.</summary>
    public const int MaxJob = 32 << 20;
    /// <summary>Of a shop that keeps its printed documents, this many are looked through for new ones.</summary>
    const uint MostJobs = 10_000;

    public sealed class Printer
    {
        public string Name = "", Port = "", Driver = "";
        public uint Attributes;
    }

    public sealed class Job
    {
        public uint Id, Status, Position;
        public string Document = "", Datatype = "";
        /// <summary>When it was sent: with Id, tells a job from a later one that got the same number after a spooler restart.</summary>
        public long Submitted;
        public bool Has(uint flags) => (Status & flags) != 0;
        /// <summary>It printed, and nothing is wrong with it.</summary>
        public bool Finished => Has(Printed | Complete) && !Has(Paused | Error | Deleting | Spooling | Printing | Offline | PaperOut | Blocked | UserIntervention | Restart);
        public bool Ours => Document.StartsWith(SlipName, StringComparison.Ordinal);
    }

    /// <summary>The name of every document of ours in a queue (LanguageName: the page a driver draws into a file, see DriverSlip).</summary>
    public const string SlipName = "Dayman QR", LanguageName = SlipName + " (test, no paper)";

    // ---------- printers ----------

    public static IntPtr Open(string printer)
    {
        var d = new PRINTER_DEFAULTS { DesiredAccess = AllAccess };
        return OpenPrinter(printer, out var h, ref d) ? h : throw Last("OpenPrinter");
    }

    public static void Close(IntPtr h) { if (h != IntPtr.Zero) ClosePrinter(h); }

    public static Win32Exception Last(string what) { int e = Marshal.GetLastWin32Error(); return new Win32Exception(e, what + ": " + e); }

    /// <summary>The printers of this PC, with their port and driver.</summary>
    public static List<Printer> LocalPrinters()
    {
        var list = new List<Printer>();
        Enum(EnumLocal, 2, (p, i) =>
        {
            var x = Marshal.PtrToStructure<PRINTER_INFO_2>(p + i * Marshal.SizeOf<PRINTER_INFO_2>());
            list.Add(new Printer { Name = Str(x.pPrinterName), Port = Str(x.pPortName), Driver = Str(x.pDriverName), Attributes = x.Attributes });
        });
        return list;
    }

    /// <summary>The names of this user's connections to printers of other PCs (\\PC\printer); asks no other PC.</summary>
    public static List<string> Connections()
    {
        var list = new List<string>();
        int size = IntPtr.Size == 8 ? 24 : 12; // PRINTER_INFO_4: name, server, attributes
        Enum(EnumConnections, 4, (p, i) => list.Add(Str(Marshal.ReadIntPtr(p, i * size))));
        return list;
    }

    static void Enum(uint flags, uint level, Action<IntPtr, int> each)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            EnumPrinters(flags, null, level, IntPtr.Zero, 0, out uint need, out _);
            var mem = Marshal.AllocHGlobal((int)need + 1024);
            try
            {
                if (EnumPrinters(flags, null, level, mem, need + 1024, out _, out uint n))
                {
                    for (int i = 0; i < n; i++) each(mem, i);
                    return;
                }
                if (Marshal.GetLastWin32Error() != 122) throw Last("EnumPrinters"); // 122: it grew meanwhile
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
    }

    public static uint Attributes(IntPtr h) => WithPrinter(h, 5, p => (uint)Marshal.ReadInt32(p, IntPtr.Size * 2));

    /// <summary>
    /// Changes a printer's attributes and nothing else, then reads them back. Level 5 holds only the port, the attributes and
    /// two timeouts; a spooler that ignores it gets level 2 without a security descriptor (it then stays as it is).
    /// </summary>
    public static void SetAttributes(IntPtr h, uint attributes)
    {
        if (Attributes(h) == attributes) return;
        WithPrinter(h, 5, p => { Marshal.WriteInt32(p, IntPtr.Size * 2, (int)attributes); return SetPrinter(h, 5, p, 0); });
        if (Attributes(h) == attributes) return;
        bool ok = WithPrinter(h, 2, p =>
        {
            Marshal.WriteInt32(p, IntPtr.Size * 13, (int)attributes);
            Marshal.WriteIntPtr(p, IntPtr.Size * 12, IntPtr.Zero);
            return SetPrinter(h, 2, p, 0);
        });
        if (!ok) throw Last("SetPrinter");
        if (Attributes(h) != attributes) throw new Win32Exception(0, "SetPrinter: the attributes did not change");
    }

    static T WithPrinter<T>(IntPtr h, uint level, Func<IntPtr, T> use)
    {
        GetPrinter(h, level, IntPtr.Zero, 0, out uint need);
        if (need == 0) throw Last("GetPrinter");
        var mem = Marshal.AllocHGlobal((int)need + 256);
        try { return GetPrinter(h, level, mem, need + 256, out _) ? use(mem) : throw Last("GetPrinter"); }
        finally { Marshal.FreeHGlobal(mem); }
    }

    // ---------- jobs ----------

    /// <summary>The jobs of a queue in print order. Throws when the spooler does not answer (it was restarted: open the printer again).</summary>
    public static List<Job> Jobs(IntPtr h)
    {
        for (int attempt = 0; ; attempt++)
        {
            EnumJobs(h, 0, MostJobs, 1, IntPtr.Zero, 0, out uint need, out _);
            var mem = Marshal.AllocHGlobal((int)need + 4096);
            try
            {
                if (EnumJobs(h, 0, MostJobs, 1, mem, need + 4096, out _, out uint n))
                {
                    var list = new List<Job>((int)n);
                    int size = Marshal.SizeOf<JOB_INFO_1>();
                    for (int i = 0; i < n; i++)
                    {
                        var j = Marshal.PtrToStructure<JOB_INFO_1>(mem + i * size);
                        list.Add(new Job
                        {
                            Id = j.JobId, Status = j.Status, Position = j.Position, Document = Str(j.pDocument), Datatype = Str(j.pDatatype),
                            Submitted = j.TimeA * 397 ^ j.TimeB,
                        });
                    }
                    return list;
                }
                if (Marshal.GetLastWin32Error() != 122 || attempt == 2) throw Last("EnumJobs");
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
    }

    public static bool Delete(IntPtr h, uint job) => SetJob(h, job, 0, IntPtr.Zero, ControlDelete);

    /// <summary>A paused job is passed over: the next one prints at once (measured: Probe.cs, «hold»).</summary>
    public static bool Pause(IntPtr h, uint job) => SetJob(h, job, 0, IntPtr.Zero, ControlPause);
    public static bool Resume(IntPtr h, uint job) => SetJob(h, job, 0, IntPtr.Zero, ControlResume);

    /// <summary>Moves a job in the queue: everything else of it stays.</summary>
    public static bool Move(IntPtr h, uint job, uint position)
    {
        GetJob(h, job, 1, IntPtr.Zero, 0, out uint need);
        if (need == 0) return false;
        var mem = Marshal.AllocHGlobal((int)need + 256);
        try
        {
            if (!GetJob(h, job, 1, mem, need + 256, out _)) return false;
            Marshal.WriteInt32(mem, (int)Marshal.OffsetOf<JOB_INFO_1>(nameof(JOB_INFO_1.Position)), (int)position);
            return SetJob(h, job, 1, mem, 0);
        }
        finally { Marshal.FreeHGlobal(mem); }
    }

    /// <summary>
    /// What a spooled job holds, or null (too big, or already gone). A file read while its job prints may be longer than the
    /// job, filled with zeros: the job's own size says where it ends.
    /// </summary>
    public static byte[]? Read(IntPtr printer, string name, uint job)
    {
        long size = 0;
        GetJob(printer, job, 2, IntPtr.Zero, 0, out uint need);
        if (need > 0)
        {
            var mem = Marshal.AllocHGlobal((int)need + 256);
            try
            {
                if (GetJob(printer, job, 2, mem, need + 256, out _))
                    size = (uint)Marshal.ReadInt32(mem, (int)Marshal.OffsetOf<JOB_INFO_2>(nameof(JOB_INFO_2.Size)));
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
        if (size > MaxJob) return null;
        if (!OpenPrinterRead($"{name},Job {job}", out var h, IntPtr.Zero)) return null;
        try
        {
            using var ms = new MemoryStream();
            var buf = new byte[64 * 1024];
            while (ReadPrinter(h, buf, buf.Length, out int n) && n > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > MaxJob) return null;
            }
            if (ms.Length == 0) return null;
            var data = ms.ToArray();
            if (size <= 0 || size >= data.Length) return data;
            for (long i = size; i < data.Length; i++) if (data[i] != 0) return data;
            Array.Resize(ref data, (int)size);
            return data;
        }
        finally { ClosePrinter(h); }
    }

    // ---------- waiting ----------

    public static IntPtr Notify(IntPtr h)
    {
        var c = FindFirstPrinterChangeNotification(h, ChangeJob, 0, IntPtr.Zero);
        return c == new IntPtr(-1) ? IntPtr.Zero : c;
    }

    public static bool NotifyAgain(IntPtr change) => FindNextPrinterChangeNotification(change, out _, IntPtr.Zero, IntPtr.Zero);
    public static void NotifyEnd(IntPtr change) { if (change != IntPtr.Zero) FindClosePrinterChangeNotification(change); }

    /// <summary>The index of the first signalled handle, or -1 after ms.</summary>
    public static int Wait(IntPtr[] handles, uint ms)
    {
        uint r = WaitForMultipleObjects((uint)handles.Length, handles, false, ms);
        return r < handles.Length ? (int)r : -1;
    }

    // ---------- printing a slip ----------

    public static uint StartRaw(IntPtr h, string name) => StartDocPrinter(h, 1, new DOC_INFO_1 { pDocName = name, pDataType = "RAW" });

    public static bool WriteRaw(IntPtr h, byte[] data)
    {
        if (!StartPagePrinter(h)) return false;
        for (int at = 0; at < data.Length;)
        {
            var part = at == 0 ? data : data.Skip(at).ToArray();
            if (!WritePrinter(h, part, part.Length, out int n) || n <= 0) return false;
            at += n;
        }
        return EndPagePrinter(h);
    }

    public static void EndRaw(IntPtr h) => EndDocPrinter(h);

    static string Str(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p) ?? "";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PRINTER_DEFAULTS { public IntPtr pDatatype, pDevMode; public uint DesiredAccess; }

    [StructLayout(LayoutKind.Sequential)]
    struct PRINTER_INFO_2
    {
        public IntPtr pServerName, pPrinterName, pShareName, pPortName, pDriverName, pComment, pLocation, pDevMode, pSepFile, pPrintProcessor, pDatatype,
            pParameters, pSecurityDescriptor;
        public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, cJobs, AveragePPM;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JOB_INFO_1
    {
        public uint JobId;
        public IntPtr pPrinterName, pMachineName, pUserName, pDocument, pDatatype, pStatus;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        /// <summary>SYSTEMTIME Submitted, as two numbers (4-byte fields keep its alignment).</summary>
        public uint Time1, Time2, Time3, Time4;
        public readonly long TimeA => (long)Time1 << 32 | Time2;
        public readonly long TimeB => (long)Time3 << 32 | Time4;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct JOB_INFO_2
    {
        public uint JobId;
        public IntPtr pPrinterName, pMachineName, pUserName, pDocument, pNotifyName, pDatatype, pPrintProcessor, pParameters, pDriverName, pDevMode, pStatus,
            pSecurityDescriptor;
        public uint Status, Priority, Position, StartTime, UntilTime, TotalPages, Size;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    sealed class DOC_INFO_1
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocName = "";
        [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDataType = "RAW";
    }

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool OpenPrinter(string name, out IntPtr h, ref PRINTER_DEFAULTS d);
    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool OpenPrinterRead(string name, out IntPtr h, IntPtr d);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr p, uint cb, out uint needed, out uint returned);
    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true)] static extern bool GetPrinter(IntPtr h, uint level, IntPtr p, uint cb, out uint needed);
    [DllImport("winspool.drv", EntryPoint = "SetPrinterW", SetLastError = true)] static extern bool SetPrinter(IntPtr h, uint level, IntPtr p, uint command);
    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", SetLastError = true)]
    static extern bool EnumJobs(IntPtr h, uint first, uint count, uint level, IntPtr p, uint cb, out uint needed, out uint returned);
    [DllImport("winspool.drv", EntryPoint = "GetJobW", SetLastError = true)] static extern bool GetJob(IntPtr h, uint id, uint level, IntPtr p, uint cb, out uint needed);
    [DllImport("winspool.drv", EntryPoint = "SetJobW", SetLastError = true)] static extern bool SetJob(IntPtr h, uint id, uint level, IntPtr p, uint command);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ReadPrinter(IntPtr h, byte[] b, int n, out int read);
    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern uint StartDocPrinter(IntPtr h, int level, [In] DOC_INFO_1 di);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool EndDocPrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool StartPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool EndPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool WritePrinter(IntPtr h, byte[] b, int n, out int written);
    [DllImport("winspool.drv", SetLastError = true)] static extern IntPtr FindFirstPrinterChangeNotification(IntPtr h, uint filter, uint options, IntPtr fields);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool FindNextPrinterChangeNotification(IntPtr change, out uint what, IntPtr options, IntPtr info);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool FindClosePrinterChangeNotification(IntPtr change);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint ms);
}
