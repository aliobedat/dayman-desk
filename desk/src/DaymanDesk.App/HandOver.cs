using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// The program runs once. A second start (the setup file again, the Start menu, «إزالة» in Windows) hands its wish to the
/// running one and ends. The wish travels in a file of the locked data folder (it may hold a pairing code), never on a pipe
/// others can read.
/// </summary>
static class HandOver
{
    const string EventName = @"Global\DaymanDesk.Open";
    static string FilePath => Path.Combine(Runtime.DataDir, "open.txt");

    /// <summary>"show", "setup", "setup CODE" or "uninstall". False: nobody listens (an older version runs).</summary>
    public static bool Send(string wish)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(EventName, out var e)) return false;
            using (e)
            {
                File.WriteAllText(FilePath, wish);
                return e.Set();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static EventWaitHandle? _open;

    /// <summary>Calls <paramref name="wish"/> (on a pool thread) for each later start.</summary>
    public static void Listen(RollingLog log, Action<string> wish)
    {
        _open = new EventWaitHandle(false, EventResetMode.AutoReset, EventName); // kept for the life of the program
        ThreadPool.RegisterWaitForSingleObject(_open, (_, _) =>
        {
            string text = "show";
            try { text = File.ReadAllText(FilePath).Trim(); File.Delete(FilePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.Warn("second start: " + ex.GetType().Name); }
            wish(text);
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }
}
