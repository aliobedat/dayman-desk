namespace DaymanDesk.Core;

/// <summary>Desk 3: which Windows printers the program reads: every one that puts ink on paper from this PC.</summary>
public static class QueueFilter
{
    static readonly string[] NotPaper =
    {
        "PDF", "XPS Document Writer", "OneNote", "Fax", "Image Writer", "Send To Kindle", "Snagit",
        "TeamViewer", "AnyDesk", "RustDesk", "Splashtop", "Remote Printer", "RemotePC", "LogMeIn",
    };

    /// <summary>Why this printer is left alone (for the log), or null.</summary>
    public static string? Skip(string name, string port, string driver)
    {
        string p = port.Trim();
        bool PortIs(string s) => p.StartsWith(s, StringComparison.OrdinalIgnoreCase);
        // «\\THISPC\till» as a port: the job goes on to another queue of this PC and is read there, once.
        if (Host(p) is { } to && IsThisPc(to)) return "no paper (hands its jobs to another printer of this PC)";
        if (SharedFrom(name, port) is { } pc) return "shared from PC " + pc;
        if (Redirected(name, p, driver)) return "redirected from the PC in front of the user";
        if (name.StartsWith("Dayman Raw", StringComparison.Ordinal) || DeskConfig.IsDaymanPort(p)) return "ours";
        if (PortIs("PORTPROMPT:") || PortIs("FILE:") || PortIs("XPSPort:") || PortIs("SHRFAX:") || PortIs("nul") || PortIs("Microsoft.Office.OneNote")) return "no paper (port)";
        foreach (var w in NotPaper)
            if (driver.Contains(w, StringComparison.OrdinalIgnoreCase) || name.Contains(w, StringComparison.OrdinalIgnoreCase)) return "no paper";
        return null;
    }

    /// <summary>The PC a printer belongs to when it is a connection (\\PC\printer): the program must run there.</summary>
    public static string? SharedFrom(string name, string port = "")
    {
        var pc = Host(name) ?? Host(port.Trim());
        return pc == null || IsThisPc(pc) ? null : pc;
    }

    static string? Host(string s)
    {
        if (!s.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        int end = s.IndexOf('\\', 2);
        return end < 0 ? s.Substring(2) : s.Substring(2, end - 2);
    }

    /// <summary>A POS often prints on «\\localhost\till» or by this PC's own name: its queue is here.</summary>
    public static bool IsThisPc(string host) => host is "." or "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The printer of the PC the user sits at, seen from the PC he works on from afar (Remote Desktop, Citrix): it has another name in
    /// every session, and each job is printed once more by a queue of that PC, where the program belongs.
    /// </summary>
    public static bool Redirected(string name, string port, string driver)
    {
        string p = port.Trim();
        return (p.Length > 2 && p.StartsWith("TS", StringComparison.Ordinal) && p.Skip(2).All(char.IsDigit))
            || new[] { "Remote Desktop Easy Print", "Citrix", "ThinPrint" }.Any(w => driver.Contains(w, StringComparison.OrdinalIgnoreCase) || name.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>One queue on several ports: Windows gives each job to whichever printer is free, so a slip may come out of another one than its receipt.</summary>
    public static bool Pool(string port) => port.Contains(',');
}
