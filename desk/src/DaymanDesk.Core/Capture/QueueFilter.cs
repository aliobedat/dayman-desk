namespace DaymanDesk.Core;

/// <summary>Desk 3: which Windows printers the program reads: every one that puts ink on paper from this PC.</summary>
public static class QueueFilter
{
    static readonly string[] NotPaper =
    {
        "PDF", "XPS Document Writer", "OneNote", "Fax", "Image Writer", "Send To Kindle", "Snagit",
        "TeamViewer", "AnyDesk", "RustDesk", "Splashtop", "Remote Desktop Easy Print", "Citrix", "ThinPrint", "Remote Printer", "RemotePC", "LogMeIn",
    };

    /// <summary>Why this printer is left alone (for the log), or null.</summary>
    public static string? Skip(string name, string port, string driver)
    {
        string p = port.Trim();
        bool PortIs(string s) => p.StartsWith(s, StringComparison.OrdinalIgnoreCase);
        if (SharedFrom(name, port) is { } pc) return "shared from PC " + pc;
        if (name.StartsWith("Dayman Raw", StringComparison.Ordinal) || DeskConfig.IsDaymanPort(p)) return "ours";
        if (PortIs("PORTPROMPT:") || PortIs("FILE:") || PortIs("XPSPort:") || PortIs("SHRFAX:") || PortIs("nul") || PortIs("Microsoft.Office.OneNote")) return "no paper (port)";
        foreach (var w in NotPaper)
            if (driver.Contains(w, StringComparison.OrdinalIgnoreCase) || name.Contains(w, StringComparison.OrdinalIgnoreCase)) return "no paper";
        return null;
    }

    /// <summary>The PC a printer belongs to when it is a connection (\\PC\printer): the program must run there.</summary>
    public static string? SharedFrom(string name, string port = "")
    {
        string s = name.StartsWith(@"\\", StringComparison.Ordinal) ? name : port.Trim();
        if (!s.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        int end = s.IndexOf('\\', 2);
        return end < 0 ? s.Substring(2) : s.Substring(2, end - 2);
    }
}
