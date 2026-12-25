using System.Diagnostics;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>Copies the exe to Program Files and registers the watchdog and logon tasks.</summary>
static class Installer
{
    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DaymanDesk");
    public static string InstalledExe => Path.Combine(InstallDir, "DaymanDesk.exe");

    public static bool RunningInstalled =>
        string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The SYSTEM task always points at Program Files, never at the download folder (a user could replace a
    /// file there and have it run as SYSTEM). If the copy fails, the install fails.
    /// </summary>
    public static void EnsureInstalled(IShell sh, RollingLog log)
    {
        string current = Application.ExecutablePath;
        if (!string.Equals(Path.GetFullPath(current), Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(InstallDir);
                File.Copy(current, InstalledExe, overwrite: true);
                log.Info("copied to " + InstalledExe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Error("copy to Program Files failed: " + ex.Message);
                throw new SetupException("تعذّر نسخ البرنامج إلى Program Files. إن كانت نسخة قديمة تعمل فأغلقها من الأيقونة بجانب الساعة ثم أعد المحاولة.", ex.Message);
            }
        }
        ScheduledTasks.Register(sh, InstalledExe, $"{Environment.UserDomainName}\\{Environment.UserName}");
        AddShortcut(sh, log);
    }

    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DaymanDesk";

    /// <summary>Desk 3: «دايماً ديسك» in Windows' list of programs, where an owner looks to remove one. Best effort.</summary>
    public static void AddUninstallEntry(RollingLog log)
    {
        try
        {
            using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Default);
            using var k = hklm.CreateSubKey(UninstallKey);
            k.SetValue("DisplayName", "دايماً ديسك");
            k.SetValue("DisplayVersion", Runtime.Version);
            k.SetValue("Publisher", "Dayman");
            k.SetValue("DisplayIcon", InstalledExe);
            k.SetValue("InstallLocation", InstallDir);
            k.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
            k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { log.Warn("uninstall entry: " + ex.Message); }
    }

    static void RemoveUninstallEntry()
    {
        try
        {
            using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Default);
            hklm.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    /// <summary>
    /// Desk 3: the end of an uninstall, after the printers, tasks and shortcut are as before Desk: the program's entry, its
    /// folder and its data (the pairing with it) go once this process has ended (a running exe cannot delete itself).
    /// </summary>
    public static void RemoveFiles()
    {
        RemoveUninstallEntry();
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            $"/c for /l %i in (1,1,30) do (ping -n 2 127.0.0.1 >nul & rd /s /q \"{InstallDir}\" 2>nul & rd /s /q \"{Runtime.DataDir}\" 2>nul " +
            $"& if not exist \"{InstallDir}\" if not exist \"{Runtime.DataDir}\" exit)")
        { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory });
    }

    public static void RemoveTasks(IShell sh)
    {
        ScheduledTasks.Remove(sh);
        try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>WO-91: «دايماً ديسك» in the Start menu of every user (the window is otherwise reachable only from the tray).</summary>
    static string ShortcutPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "دايماً ديسك.lnk");

    /// <summary>Best effort: a missing shortcut never fails the install.</summary>
    static void AddShortcut(IShell sh, RollingLog log)
    {
        var r = sh.Run($"$s = (New-Object -ComObject WScript.Shell).CreateShortcut({PrinterSetup.Q(ShortcutPath)}); " +
            $"$s.TargetPath = {PrinterSetup.Q(InstalledExe)}; $s.WorkingDirectory = {PrinterSetup.Q(InstallDir)}; $s.Save()");
        if (!r.Ok) log.Warn("start menu shortcut not created: " + r.Stderr);
    }

    /// <summary>
    /// The config holds the device token and the OCR folder holds native DLLs: only SYSTEM and Administrators may read
    /// or write the data folder. WO-95b: everything inside is reset to inherit that ACL and owned by Administrators (a
    /// file a user planted before keeps no rights of its own). False when any step failed (the OCR then stays off).
    /// </summary>
    public static bool LockDataDir(RollingLog log)
    {
        var dir = Runtime.DataDir;
        Directory.CreateDirectory(dir);
        bool ok = Icacls(log, $"\"{dir}\" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F");
        if (Directory.EnumerateFileSystemEntries(dir).Any()) ok &= Icacls(log, $"\"{Path.Combine(dir, "*")}\" /reset /T /C /Q");
        ok &= Icacls(log, $"\"{dir}\" /setowner *S-1-5-32-544 /T /C /Q");
        return ok;
    }

    static bool Icacls(RollingLog log, string args)
    {
        var psi = new ProcessStartInfo("icacls", args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        try
        {
            using var p = Process.Start(psi)!;
            var outTask = p.StandardOutput.ReadToEndAsync();
            string err = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(60_000)) { try { p.Kill(); } catch { } log.Warn("icacls timeout"); return false; }
            outTask.Wait();
            if (p.ExitCode != 0) { log.Warn($"icacls exit {p.ExitCode}: {err.Trim()}"); return false; }
            return true;
        }
        catch (Exception ex) { log.Error("icacls failed: " + ex.Message); return false; }
    }
}
