using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>The printers as the doctor needs them, straight from winspool (no PowerShell), and the two repairs of a queue.</summary>
static class DoctorPrinters
{
    const uint EnumLocal = 2, EnumConnections = 4;
    const uint Direct = 0x2, WorkOffline = 0x400;
    // PRINTER_STATUS_*
    const uint StPaused = 0x1, StError = 0x2, StJam = 0x8, StPaperOut = 0x10, StPaperProblem = 0x40, StOffline = 0x80, StBinFull = 0x800,
        StNotAvailable = 0x1000, StUser = 0x100000, StDoorOpen = 0x400000;
    // JOB_STATUS_*
    const uint JobError = 0x2, JobOffline = 0x20, JobPaperOut = 0x40, JobPrinted = 0x80, JobDeleted = 0x100, JobUser = 0x400, JobComplete = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    struct PRINTER_INFO_2
    {
        public IntPtr ServerName, PrinterName, ShareName, PortName, DriverName, Comment, Location, DevMode, SepFile, PrintProcessor, Datatype, Parameters, Security;
        public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, Jobs, AveragePPM;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PRINTER_INFO_4 { public IntPtr PrinterName, ServerName; public uint Attributes; }

    [StructLayout(LayoutKind.Sequential)]
    struct PRINTER_INFO_5 { public IntPtr PrinterName, PortName; public uint Attributes, DeviceNotSelectedTimeout, TransmissionRetryTimeout; }

    [StructLayout(LayoutKind.Sequential)]
    struct JOB_INFO_1
    {
        public uint JobId;
        public IntPtr PrinterName, MachineName, UserName, Document, Datatype, StatusText;
        public uint Status, Priority, Position, TotalPages, PagesPrinted;
        public SYSTEMTIME Submitted;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEMTIME { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Ms; }

    [StructLayout(LayoutKind.Sequential)]
    struct PRINTER_DEFAULTS { public IntPtr Datatype, DevMode; public uint Access; }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr buf, int size, out int needed, out int returned);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool OpenPrinter(string name, out IntPtr h, ref PRINTER_DEFAULTS access);

    [DllImport("winspool.drv", SetLastError = true)]
    static extern bool ClosePrinter(IntPtr h);

    [DllImport("winspool.drv", EntryPoint = "EnumJobsW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool EnumJobs(IntPtr h, uint first, uint count, uint level, IntPtr buf, int size, out int needed, out int returned);

    [DllImport("winspool.drv", EntryPoint = "GetPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool GetPrinter(IntPtr h, uint level, IntPtr buf, int size, out int needed);

    [DllImport("winspool.drv", EntryPoint = "SetPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetPrinter(IntPtr h, uint level, IntPtr info, uint command);

    [DllImport("winspool.drv", EntryPoint = "GetDefaultPrinterW", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool GetDefaultPrinter(StringBuilder? name, ref int size);

    static string S(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p) ?? "";

    /// <summary>Every printer of this PC, and the ones it uses from other PCs (their names only: asking those PCs may hang).</summary>
    public static List<PrinterFact> List(Func<string, bool> used)
    {
        var list = new List<PrinterFact>();
        string def = Default();
        Enum(EnumLocal, 2, (p, i) =>
        {
            var x = Marshal.PtrToStructure<PRINTER_INFO_2>(p + i * Marshal.SizeOf<PRINTER_INFO_2>());
            string name = S(x.PrinterName), server = S(x.ServerName).Trim('\\');
            list.Add(new PrinterFact
            {
                Name = name, Driver = S(x.DriverName), Port = S(x.PortName), OtherPc = server.Length > 0 ? server : ShareOwner(name) ?? ShareOwner(S(x.PortName)),
                Default = name == def, Used = used(name), Direct = (x.Attributes & Direct) != 0, Paused = (x.Status & StPaused) != 0,
                Offline = (x.Attributes & WorkOffline) != 0 || (x.Status & (StOffline | StNotAvailable)) != 0,
                PaperOut = (x.Status & (StPaperOut | StPaperProblem)) != 0,
                Error = (x.Status & (StError | StJam | StBinFull | StUser | StDoorOpen)) != 0,
                Waiting = (int)x.Jobs,
            });
        });
        Enum(EnumConnections, 4, (p, i) =>
        {
            var x = Marshal.PtrToStructure<PRINTER_INFO_4>(p + i * Marshal.SizeOf<PRINTER_INFO_4>());
            string name = S(x.PrinterName), server = S(x.ServerName).Trim('\\');
            if (list.Any(l => l.Name == name)) return;
            list.Add(new PrinterFact { Name = name, OtherPc = server.Length > 0 ? server : ShareOwner(name) ?? "?", Default = name == def });
        });
        foreach (var f in list.Where(f => f.OtherPc == null && f.Waiting > 0)) Jobs(f);
        return list;
    }

    /// <summary>«\\PC\printer» -> PC. A shared printer added as a local port (\\PC\share) has it in the port.</summary>
    static string? ShareOwner(string s) => s.StartsWith(@"\\", StringComparison.Ordinal) && s.Length > 3 ? s.Substring(2).Split('\\')[0] : null;

    static string Default()
    {
        int n = 0;
        GetDefaultPrinter(null, ref n);
        if (n <= 0) return "";
        var sb = new StringBuilder(n);
        return GetDefaultPrinter(sb, ref n) ? sb.ToString() : "";
    }

    static void Enum(uint flags, uint level, Action<IntPtr, int> each)
    {
        EnumPrinters(flags, null, level, IntPtr.Zero, 0, out int needed, out _);
        if (needed <= 0) return;
        var buf = Marshal.AllocHGlobal(needed);
        try
        {
            if (!EnumPrinters(flags, null, level, buf, needed, out _, out int n)) throw new Win32Exception(Marshal.GetLastWin32Error(), "EnumPrinters");
            for (int i = 0; i < n; i++) each(buf, i);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>What still waits: jobs already printed and kept in the queue do not count. A waiting job also tells why.</summary>
    static void Jobs(PrinterFact f)
    {
        var h = Open(f.Name, 0x8 /* PRINTER_ACCESS_USE */);
        IntPtr buf = IntPtr.Zero;
        try
        {
            EnumJobs(h, 0, 200, 1, IntPtr.Zero, 0, out int needed, out _);
            f.Waiting = 0;
            if (needed <= 0) return;
            buf = Marshal.AllocHGlobal(needed);
            if (!EnumJobs(h, 0, 200, 1, buf, needed, out _, out int n)) return;
            for (int i = 0; i < n; i++)
            {
                var j = Marshal.PtrToStructure<JOB_INFO_1>(buf + i * Marshal.SizeOf<JOB_INFO_1>());
                if ((j.Status & (JobPrinted | JobDeleted | JobComplete)) != 0) continue;
                f.Waiting++;
                f.Offline |= (j.Status & JobOffline) != 0;
                f.PaperOut |= (j.Status & JobPaperOut) != 0;
                f.Error |= (j.Status & (JobError | JobUser)) != 0;
                try
                {
                    var t = j.Submitted;
                    var at = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Utc);
                    f.OldestMinutes = Math.Max(f.OldestMinutes, (DateTime.UtcNow - at).TotalMinutes);
                }
                catch (ArgumentOutOfRangeException) { }
            }
        }
        finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); ClosePrinter(h); }
    }

    static IntPtr Open(string name, uint access)
    {
        var d = new PRINTER_DEFAULTS { Access = access };
        return OpenPrinter(name, out var h, ref d) ? h : throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenPrinter");
    }

    const uint Administer = 0xF000C; // PRINTER_ALL_ACCESS

    public static void Resume(string name)
    {
        var h = Open(name, Administer);
        try { if (!SetPrinter(h, 0, IntPtr.Zero, 2 /* PRINTER_CONTROL_RESUME */)) throw new Win32Exception(Marshal.GetLastWin32Error(), "resume"); }
        finally { ClosePrinter(h); }
    }

    /// <summary>«Print directly to the printer» off: jobs go through the queue again.</summary>
    public static void SpoolJobs(string name)
    {
        var h = Open(name, Administer);
        IntPtr buf = IntPtr.Zero;
        try
        {
            GetPrinter(h, 5, IntPtr.Zero, 0, out int needed);
            buf = Marshal.AllocHGlobal(Math.Max(needed, 64));
            if (!GetPrinter(h, 5, buf, Math.Max(needed, 64), out _)) throw new Win32Exception(Marshal.GetLastWin32Error(), "GetPrinter");
            var x = Marshal.PtrToStructure<PRINTER_INFO_5>(buf);
            x.Attributes &= ~Direct;
            Marshal.StructureToPtr(x, buf, false);
            if (!SetPrinter(h, 5, buf, 0)) throw new Win32Exception(Marshal.GetLastWin32Error(), "SetPrinter");
        }
        finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); ClosePrinter(h); }
    }
}
