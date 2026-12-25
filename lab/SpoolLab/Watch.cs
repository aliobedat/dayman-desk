using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

// Lab only: how fast a job can be read after it is spooled, whether our own slip prints right after it, and what is left behind.
static class Watch
{
    [DllImport("winspool.drv", SetLastError = true)] static extern IntPtr FindFirstPrinterChangeNotification(IntPtr h, uint f, uint o, IntPtr p);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool FindNextPrinterChangeNotification(IntPtr c, out uint ch, IntPtr o, IntPtr i);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);

    public static int Run(string printer, string mode, int seconds)
    {
        var def = new P.PRINTER_DEFAULTS { DesiredAccess = 0x000F000C };
        if (!P.OpenPrinter(printer, out var h, ref def)) { Console.WriteLine("open: " + new Win32Exception().Message); return 1; }
        var ch = FindFirstPrinterChangeNotification(h, 0x0000FF00, 0, IntPtr.Zero);
        Console.WriteLine($"watching {printer}, notification {ch}, mode {mode}");
        bool prio = mode == "slip99", pos = mode == "slippos"; if (prio || pos) mode = "slip";
        var sw = Stopwatch.StartNew(); var seen = new HashSet<uint>(); int order = 0; var first = new Dictionary<uint, double>();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            uint r = WaitForSingleObject(ch, 250);
            if (r == 0) FindNextPrinterChangeNotification(ch, out _, IntPtr.Zero, IntPtr.Zero);
            foreach (var j in Jobs(h))
            {
                double t = sw.Elapsed.TotalMilliseconds;
                if (!first.ContainsKey(j.JobId)) { first[j.JobId] = t; Console.WriteLine($"[{t:0}] job {j.JobId} «{j.pDocument}» {j.pDatatype} first seen, status 0x{j.Status:x} pos {j.Position} prio {j.Priority}"); }
                if ((j.Status & 0x8) != 0) continue; // still spooling
                if (seen.Add(j.JobId))
                {
                    var data = Program2.ReadJob(printer, j.JobId, out var err);
                    double t2 = sw.Elapsed.TotalMilliseconds;
                    Console.WriteLine($"[{t2:0}] job {j.JobId} «{j.pDocument}» read {(data == null ? "FAILED " + err : data.Length + " B")} in {t2 - t:0} ms, status 0x{j.Status:x}");
                    if (mode == "slip" && data != null && !j.pDocument.StartsWith("Dayman"))
                    {
                        var b = Encoding.ASCII.GetBytes($"QR for {j.pDocument} #{++order}\n");
                        P.OpenPrinter0(printer, out var hp, IntPtr.Zero);
                        int id = P.StartDocPrinter(hp, 1, new P.DOC_INFO_1 { pDocName = "Dayman QR " + j.JobId, pDataType = "RAW" });
                        if (prio) Raise(hp, (uint)id);
                        if (pos) Place(h, (uint)id, j.JobId, sw);
                        P.StartPagePrinter(hp); P.WritePrinter(hp, b, b.Length, out _); P.EndPagePrinter(hp); P.EndDocPrinter(hp); P.ClosePrinter(hp);
                        Console.WriteLine($"[{sw.Elapsed.TotalMilliseconds:0}] slip job {id} queued");
                    }
                }
                if ((j.Status & 0x80) != 0) // printed: we asked Windows to keep it, so we remove it
                {
                    bool ok = P.SetJob(h, j.JobId, 0, IntPtr.Zero, 5);
                    Console.WriteLine($"[{sw.Elapsed.TotalMilliseconds:0}] job {j.JobId} printed, removed {ok}");
                }
            }
        }
        Console.WriteLine($"left in the queue: {Jobs(h).Count}");
        return 0;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetJob(IntPtr h, uint id, uint level, IntPtr p, uint cb, out uint need);
    // The slip goes right behind its own receipt; if a newer job is already on paper, it is too late and it is cancelled.
    static void Place(IntPtr h, uint slip, uint receipt, Stopwatch sw)
    {
        var q = Jobs(h).Where(x => (x.Status & 0x80) == 0).OrderBy(x => x.Position).ToList();
        var me = q.FirstOrDefault(x => x.JobId == receipt); var busy = q.FirstOrDefault(x => (x.Status & 0x10) != 0);
        uint at = me.JobId == receipt ? me.Position + 1 : busy.JobId == 0 ? 1u : 0u;
        Console.WriteLine($"[{sw.Elapsed.TotalMilliseconds:0}] place slip {slip} for {receipt}: queue {string.Join(" ", q.Select(x => $"{x.JobId}@{x.Position}{((x.Status & 0x10) != 0 ? "*" : "")}"))} -> position {at}");
        if (at == 0) { P.SetJob(h, slip, 0, IntPtr.Zero, 5); Console.WriteLine($"   too late: slip {slip} cancelled"); return; }
        GetJob(h, slip, 1, IntPtr.Zero, 0, out uint need);
        var mem = Marshal.AllocHGlobal((int)need + 512);
        if (!GetJob(h, slip, 1, mem, need + 512, out _)) { Console.WriteLine("getjob: " + new Win32Exception().Message); return; }
        var j = (P.JOB_INFO_1)Marshal.PtrToStructure(mem, typeof(P.JOB_INFO_1)); j.Position = at;
        var m2 = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(P.JOB_INFO_1))); Marshal.StructureToPtr(j, m2, false);
        if (!P.SetJob(h, slip, 1, m2, 0)) Console.WriteLine("place: " + new Win32Exception().Message);
    }
    static void Raise(IntPtr h, uint id)
    {
        GetJob(h, id, 1, IntPtr.Zero, 0, out uint need);
        var mem = Marshal.AllocHGlobal((int)need + 512);
        if (GetJob(h, id, 1, mem, need + 512, out _))
        {
            var j = (P.JOB_INFO_1)Marshal.PtrToStructure(mem, typeof(P.JOB_INFO_1)); j.Priority = 99; j.Position = 0;
            var m2 = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(P.JOB_INFO_1))); Marshal.StructureToPtr(j, m2, false);
            if (!P.SetJob(h, id, 1, m2, 0)) Console.WriteLine("raise: " + new Win32Exception().Message);
        }
        else Console.WriteLine("getjob: " + new Win32Exception().Message);
    }

    static List<P.JOB_INFO_1> Jobs(IntPtr h)
    {
        var l = new List<P.JOB_INFO_1>();
        P.EnumJobs(h, 0, 200, 1, IntPtr.Zero, 0, out uint need, out _);
        if (need == 0) return l;
        var mem = Marshal.AllocHGlobal((int)need + 4096);
        if (P.EnumJobs(h, 0, 200, 1, mem, need + 4096, out _, out uint n))
            for (int i = 0; i < n; i++) l.Add((P.JOB_INFO_1)Marshal.PtrToStructure(mem + i * Marshal.SizeOf(typeof(P.JOB_INFO_1)), typeof(P.JOB_INFO_1)));
        Marshal.FreeHGlobal(mem);
        return l;
    }
}

static class Program2 { public static byte[] ReadJob(string p, uint id, out string err) => Program.ReadJob(p, id, out err); }

// Lab only: does a raw socket (SIO_RCVALL, no driver) see what this PC sends to a printer's IP?
static class Sniff
{
    public static int Run(string host, int port)
    {
        var ip = Dns.GetHostAddresses(host).First(a => a.AddressFamily == AddressFamily.InterNetwork);
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        probe.Connect(ip, 9);
        var local = ((IPEndPoint)probe.LocalEndPoint).Address;
        using var raw = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.IP);
        raw.Bind(new IPEndPoint(local, 0)); raw.ReceiveBufferSize = 1 << 20;
        raw.IOControl(unchecked((int)0x98000001), BitConverter.GetBytes(1), new byte[4]);
        int outPk = 0, inPk = 0; var got = new StringBuilder(); bool stop = false;
        var th = new Thread(() =>
        {
            var b = new byte[65536]; raw.ReceiveTimeout = 500;
            while (!stop)
            {
                int n; try { n = raw.Receive(b); } catch { continue; }
                int ihl = (b[0] & 15) * 4; if (b[9] != 6) continue;
                var src = new IPAddress(new[] { b[12], b[13], b[14], b[15] }); var dst = new IPAddress(new[] { b[16], b[17], b[18], b[19] });
                int dp = b[ihl + 2] << 8 | b[ihl + 3], sp = b[ihl] << 8 | b[ihl + 1], off = ihl + (b[ihl + 12] >> 4) * 4;
                if (dst.Equals(ip) && dp == port) { outPk++; got.Append(Encoding.ASCII.GetString(b, off, n - off)); }
                if (src.Equals(ip) && sp == port) inPk++;
            }
        });
        th.Start(); Thread.Sleep(500);
        try { using var c = new TcpClient(); c.Connect(ip, port); var d = Encoding.ASCII.GetBytes("GET / HTTP/1.0\r\nX-Receipt: TOTAL 12.750\r\n\r\n"); c.GetStream().Write(d, 0, d.Length); c.GetStream().Read(new byte[1000], 0, 1000); } catch (Exception ex) { Console.WriteLine("connect: " + ex.Message); }
        Thread.Sleep(1500); stop = true; th.Join();
        Console.WriteLine($"sniff {local} -> {ip}:{port}: outgoing {outPk} packets, incoming {inPk}; saw the payload: {got.ToString().Contains("TOTAL 12.750")}");
        return 0;
    }
}

// Lab only: a network receipt printer that takes bytes slowly, as paper does, and says in which order things came out.
static class SlowPrinter
{
    public static int Run(int port, int bytesPerSecond, int seconds)
    {
        var l = new TcpListener(IPAddress.Loopback, port); l.Server.ReceiveBufferSize = 4096; l.Start();
        var sw = Stopwatch.StartNew(); var all = new StringBuilder();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            if (!l.Pending()) { Thread.Sleep(20); continue; }
            using var c = l.AcceptTcpClient(); c.ReceiveBufferSize = 4096; var s = c.GetStream(); s.ReadTimeout = 15000;
            var b = new byte[Math.Max(256, bytesPerSecond / 20)]; int n, total = 0; var one = new StringBuilder();
            try { while ((n = s.Read(b, 0, b.Length)) > 0) { one.Append(Encoding.ASCII.GetString(b, 0, n)); total += n; Thread.Sleep(1000 * n / bytesPerSecond); } } catch (Exception ex) { Console.WriteLine("printer read: " + ex.GetType().Name); }
            var names = System.Text.RegularExpressions.Regex.Matches(one.ToString(), @"<<(.*?)>>|QR for (\S+)").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value);
            Console.WriteLine($"   PAPER [{sw.Elapsed.TotalMilliseconds:0}] {total} B: {string.Join(" ", names)}");
        }
        return 0;
    }

    public static int Burst(string printer, int count, int size, int gapMs)
    {
        for (int i = 1; i <= count; i++)
        {
            var b = Encoding.ASCII.GetBytes($"<<RECEIPT{i}>>" + new string('x', size) + "\n");
            P.OpenPrinter0(printer, out var h, IntPtr.Zero);
            P.StartDocPrinter(h, 1, new P.DOC_INFO_1 { pDocName = "RECEIPT" + i, pDataType = "RAW" });
            P.StartPagePrinter(h); P.WritePrinter(h, b, b.Length, out _); P.EndPagePrinter(h); P.EndDocPrinter(h); P.ClosePrinter(h);
            if (gapMs > 0) Thread.Sleep(gapMs);
        }
        return 0;
    }
}
