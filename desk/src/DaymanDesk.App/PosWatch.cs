using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace DaymanDesk.App;

/// <summary>
/// Catches a POS that prints past Windows: a program of this PC talking to a printer's network port (its connection lives
/// for a moment, so it is watched while we wait for the first receipt), one that holds a serial port, or OPOS printers.
/// It only looks: no port is opened, no byte is read.
/// </summary>
sealed class PosWatch : IDisposable
{
    readonly ConcurrentDictionary<string, bool> _seen = new();
    readonly System.Threading.Timer _timer;
    int _busy;

    public PosWatch() => _timer = new System.Threading.Timer(_ => Look(), null, 0, 250);

    public List<string> Programs => _seen.Keys.ToList();

    public void Dispose() => _timer.Dispose();

    void Look()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try { foreach (var name in NetworkPrinting()) _seen[name] = true; }
        catch (Exception) { } // the next look
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    // ---------- network ----------

    [StructLayout(LayoutKind.Sequential)]
    struct TcpRow { public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort, Pid; }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int tableClass, uint reserved);

    /// <summary>The programs connected right now to port 9100-9109 (raw) or 515 (LPR) of another device (never Windows' own spooler).</summary>
    public static List<string> NetworkPrinting()
    {
        var names = new List<string>();
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2 /* AF_INET */, 4 /* TCP_TABLE_OWNER_PID_CONNECTIONS */, 0);
        if (size <= 0) return names;
        size += 4096; // the table grows between the two calls
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, 2, 4, 0) != 0) return names;
            int n = Marshal.ReadInt32(buf);
            for (int i = 0; i < n; i++)
            {
                var r = Marshal.PtrToStructure<TcpRow>(buf + 4 + i * Marshal.SizeOf<TcpRow>());
                int port = (int)(((r.RemotePort & 0xFF) << 8) | ((r.RemotePort >> 8) & 0xFF));
                if ((port < 9100 || port > 9109) && port != 515 || (r.RemoteAddr & 0xFF) == 127 || r.Pid <= 4) continue;
                var name = ProgramName((int)r.Pid);
                if (name != null && !names.Contains(name)) names.Add(name);
            }
        }
        finally { Marshal.FreeHGlobal(buf); }
        return names;
    }

    /// <summary>The program as the owner knows it (its product name, else its file name); null for Windows and ourselves.</summary>
    static string? ProgramName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            string exe = p.ProcessName;
            if (pid == Self || exe.ToLowerInvariant() is "spoolsv" or "svchost" or "system" or "splwow64" or "printisolationhost" or "services" or "lsass") return null;
            string? title = null;
            try { title = p.MainModule?.FileVersionInfo.ProductName?.Trim(); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            return string.IsNullOrEmpty(title) || title!.Length > 40 || title.Contains("Windows") ? exe : title;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    static readonly int Self = Process.GetCurrentProcess().Id;

    // ---------- OPOS ----------

    /// <summary>The receipt printers registered for OPOS programs, in both registry views.</summary>
    public static List<string> Opos()
    {
        var names = new List<string>();
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
            using var k = hklm.OpenSubKey(@"SOFTWARE\OLEforRetail\ServiceOPOS\POSPrinter");
            foreach (var n in k?.GetSubKeyNames() ?? new string[0]) if (!names.Contains(n)) names.Add(n);
        }
        return names;
    }

    // ---------- serial ports ----------

    [StructLayout(LayoutKind.Sequential)]
    struct HandleEntry
    {
        public IntPtr Object, Pid, Handle;
        public uint Access;
        public ushort Trace, Type;
        public uint Attributes, Reserved;
    }

    [DllImport("ntdll.dll")] static extern uint NtQuerySystemInformation(int cls, IntPtr buf, int size, out int needed);
    [DllImport("ntdll.dll")] static extern uint NtQueryObject(IntPtr h, int cls, IntPtr buf, int size, out int needed);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DuplicateHandle(IntPtr from, IntPtr h, IntPtr to, out IntPtr copy, uint access, bool inherit, uint options);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern uint GetFileType(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int QueryDosDevice(string name, StringBuilder path, int max);

    /// <summary>
    /// "COM3|program" for each serial port a program holds open. Found among the open handles of the user's programs, so the
    /// port itself is never touched (opening it could take it from the POS). A handle's name query may block for ever on some
    /// pipes: the caller runs this with a time limit, and <paramref name="found"/> keeps what was seen until then.
    /// </summary>
    public static void SerialHolders(ConcurrentBag<string> found)
    {
        var ports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // \Device\Serial0 -> COM1
        // CI has no serial port: there another device stands in for one.
        var stand = Environment.GetEnvironmentVariable("CI") == "true" ? Environment.GetEnvironmentVariable("DAYMAN_TEST_COM") : null;
        foreach (var com in stand != null ? new[] { stand } : System.IO.Ports.SerialPort.GetPortNames())
        {
            var sb = new StringBuilder(512);
            if (QueryDosDevice(com, sb, sb.Capacity) > 0) ports[sb.ToString()] = com;
        }
        if (ports.Count == 0) return;
        int session = Process.GetCurrentProcess().SessionId;
        var programs = new Dictionary<int, IntPtr>();
        foreach (var p in Process.GetProcesses())
            using (p)
                try { if (p.SessionId == session && p.Id != Self) programs[p.Id] = IntPtr.Zero; } catch (InvalidOperationException) { }

        int size = 1 << 20;
        var buf = Marshal.AllocHGlobal(size);
        var name = Marshal.AllocHGlobal(2048);
        try
        {
            uint st;
            while ((st = NtQuerySystemInformation(64 /* SystemExtendedHandleInformation */, buf, size, out _)) == 0xC0000004 && size < 1 << 28)
            {
                Marshal.FreeHGlobal(buf);
                buf = Marshal.AllocHGlobal(size *= 2);
            }
            if (st != 0) return;
            long count = (long)Marshal.ReadIntPtr(buf);
            int each = Marshal.SizeOf<HandleEntry>();
            for (long i = 0; i < count; i++)
            {
                var e = Marshal.PtrToStructure<HandleEntry>(new IntPtr(buf.ToInt64() + 2 * IntPtr.Size + i * each));
                int pid = (int)e.Pid;
                // A serial port is opened to read and write; this also skips most of the pipes that block.
                if (!programs.TryGetValue(pid, out var proc) || (e.Access & 3) != 3) continue;
                if (proc == IntPtr.Zero) programs[pid] = proc = OpenProcess(0x40 /* DUP_HANDLE */, false, pid);
                if (proc == IntPtr.Zero) { programs.Remove(pid); continue; }
                if (!DuplicateHandle(proc, e.Handle, GetCurrentProcess(), out var h, 0, false, 2 /* same access */)) continue;
                try
                {
                    if (GetFileType(h) != 2 /* a character device */) continue;
                    if (NtQueryObject(h, 1 /* its name */, name, 2048, out _) != 0) continue;
                    int len = (ushort)Marshal.ReadInt16(name);
                    var str = Marshal.ReadIntPtr(name, IntPtr.Size);
                    if (len == 0 || str == IntPtr.Zero) continue;
                    if (ports.TryGetValue(Marshal.PtrToStringUni(str, len / 2), out var com) && ProgramName(pid) is { } program && !found.Contains(com + "|" + program))
                        found.Add(com + "|" + program);
                }
                finally { CloseHandle(h); }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
            Marshal.FreeHGlobal(name);
            foreach (var p in programs.Values) if (p != IntPtr.Zero) CloseHandle(p);
        }
    }
}
