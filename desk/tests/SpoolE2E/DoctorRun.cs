using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace DaymanDesk.E2E;

/// <summary>
/// Args: "doctor" and the path of DaymanDesk.exe. A real Windows is broken in one way after another, and the doctor must name
/// each cause, in time, and repair what it says it repairs. On a runner only: it changes DNS, the clock and the hosts file.
/// </summary>
static partial class Program
{
    static readonly string Hosts = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");

    static int DoctorRun(string exe)
    {
        _exe = exe;
        string hosts = File.ReadAllText(Hosts);
        Sick("healthy but for a printer", "no_printer");

        // ---------- the way to our server ----------
        Ps($"New-NetFirewallRule -DisplayName 'e2e block' -Direction Outbound -Action Block -Program '{exe}' | Out-Null");
        Sick("the internet is off", "no_internet", "connection test: no answer");
        Ps("Remove-NetFirewallRule -DisplayName 'e2e block'");

        // The router answers, the names do not: Windows asks for 12 seconds before it gives up.
        const string cards = "Get-NetIPInterface -AddressFamily IPv4 -ConnectionState Connected | Where-Object InterfaceAlias -notlike '*Loopback*' | ForEach-Object { try { Set-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex ";
        Ps(cards + "-ServerAddresses 192.0.2.1 } catch { } }; Clear-DnsClientCache");
        Sick("no DNS", "dns", "internet answers by address only");
        Ps(cards + "-ResetServerAddresses } catch { } }; Clear-DnsClientCache");
        Check("the names are back", Until(30, () => Dns.GetHostAddresses("daymanjo.com").Length > 0));

        Ps("Stop-Service W3SVC -Force -ErrorAction SilentlyContinue");
        using (var page = new HttpListener())
        {
            page.Prefixes.Add("http://daymanjo.com:80/");
            page.Prefixes.Add("http://www.msftconnecttest.com:80/");
            page.Start();
            new Thread(() =>
            {
                try { while (true) { var c = page.GetContext(); c.Response.Redirect("http://login.example/"); c.Response.Close(); } }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
            }) { IsBackground = true }.Start();
            Point(hosts, "daymanjo.com", "www.msftconnecttest.com");
            Sick("a login page of the network", "captive_portal");
        }
        Point(hosts, "daymanjo.com");
        Sick("our server does not answer", "server_down", "server not reached");
        using (var down = Secure("CN=daymanjo.com, O=Avest Web Shield"))
            Sick("an antivirus opens the secure connection", "tls", "certificate from: Avest Web Shield");
        File.WriteAllText(Hosts, hosts);
        Ps("Clear-DnsClientCache");

        // ---------- a till years ago (a dead battery) ----------
        var real = DateTime.UtcNow;
        var since = Stopwatch.StartNew();
        // (A runner's host sets its clock right within seconds: not now. A till has only Windows' own time service.)
        Ps(@"Set-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Services\W32Time\TimeProviders\VMICTimeProvider Enabled 0 -ErrorAction SilentlyContinue; Stop-Service vmictimesync -Force -ErrorAction SilentlyContinue");
        Ps("Stop-Service W32Time; Set-Date -Date (Get-Date).AddDays(-900) | Out-Null");
        Sick("the clock is years off", "clock_wrong", "clock", repair: false);
        var r = Ask("--repair");
        Check("Windows was asked for the time, and has it", Fixed(r, "clock_wrong") && Math.Abs((DateTime.UtcNow - real - since.Elapsed).TotalMinutes) < 5, $"{DateTime.UtcNow:u} instead of {real + since.Elapsed:u}, {Ids(r)}");
        if (Math.Abs((DateTime.UtcNow - real - since.Elapsed).TotalMinutes) >= 5)
            Ps($"Set-Date -Date ([DateTime]::Parse('{(real + since.Elapsed).AddSeconds(2):yyyy-MM-ddTHH:mm:ssZ}').ToLocalTime()) | Out-Null");

        // ---------- the POS and the PC ----------
        // Not on every Windows 11.
        bool generic = Ps($"Add-PrinterDriver -Name '{TextDriver}'") == 0;
        if (!generic) Ps($"Add-PrinterDriver -Name '{V4}'");
        AddPrinter(Till, generic ? TextDriver : V4, 9161);
        Sick("a printer, and no receipt yet", "no_paper", args: "--no-paper", sent: false);
        Start("reg.exe", @"add HKLM\SOFTWARE\OLEforRetail\ServiceOPOS\POSPrinter\TILL /f /reg:32");
        Sick("a POS that prints with OPOS", "pos_bypasses_windows", "opos printers: 1", args: "--no-paper");
        Start("reg.exe", @"delete HKLM\SOFTWARE\OLEforRetail /f /reg:32");
        // No runner has a serial port: the NUL device stands in for one, held open by this program.
        Environment.SetEnvironmentVariable("DAYMAN_TEST_COM", "NUL");
        var port = CreateFile("NUL", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        Sick("a POS that holds a serial port", "pos_bypasses_windows", "NUL|SpoolE2E", args: "--no-paper");
        CloseHandle(port);
        Environment.SetEnvironmentVariable("DAYMAN_TEST_COM", null);
        Start("sc.exe", "create DFServ binPath= C:\\Windows\\System32\\cmd.exe start= demand DisplayName= DFServ");
        Sick("a PC that forgets everything", "reset_on_restart", "Deep Freeze");
        Start("sc.exe", "delete DFServ");

        // Installed and listening, its tasks deleted by some cleaner; then the program's own file. (ownerExited: the watchdog
        // task that comes back here does not start the program.)
        Directory.CreateDirectory(Installed);
        File.Copy(exe, Path.Combine(Installed, "DaymanDesk.exe"), true);
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { listen = true, ownerExited = true }));
        Sick("the tasks are gone", "tasks_missing", "Tray, Watchdog");
        r = Ask("--repair");
        Check("the tasks are back", Fixed(r, "tasks_missing") && HasTask("Tray") && HasTask("Watchdog"), Ids(r));
        Start("schtasks.exe", @"/Change /TN \DaymanDesk\Watchdog /DISABLE");
        Sick("one task is switched off", "tasks_missing", "tasks: Watchdog");
        r = Ask("--repair");
        Check("and on again", Fixed(r, "tasks_missing"), Ids(r));
        Start("schtasks.exe", @"/Delete /F /TN \DaymanDesk\Watchdog");
        Start("schtasks.exe", @"/Delete /F /TN \DaymanDesk\Tray");
        KillDesk();
        Directory.Delete(Installed, true);
        Sick("the program's file is gone", "antivirus", "installed exe is gone");
        Directory.Delete(Data, true);

        Ps($"Remove-Printer -Name '{Till}'");
        Say($"===== doctor: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>The doctor's first problem must be this one, for this reason, told in time.</summary>
    static void Sick(string what, string id, string cause = "", bool repair = false, string args = "", bool sent = true)
    {
        var clock = Stopwatch.StartNew();
        var r = Ask((repair ? "--repair " : "") + args);
        var first = r.GetProperty("findings").EnumerateArray().FirstOrDefault(f => f.GetProperty("state").GetString() == "problem");
        bool some = first.ValueKind == JsonValueKind.Object;
        string got = some ? first.GetProperty("id").GetString() + ": " + first.GetProperty("detail").GetString() : "nothing";
        bool ok = some && first.GetProperty("id").GetString() == id && first.GetProperty("detail").GetString()!.Contains(cause) && clock.Elapsed.TotalSeconds < 30
            && r.GetProperty("problems").EnumerateArray().Any(p => p.GetString() == id) == sent;
        Check($"{what}: {got} ({clock.Elapsed.TotalSeconds:0.0} s)", ok, $"want {id} {cause}\n        all  {Ids(r)}\n        {r.GetProperty("facts")}");
        if (some) Say($"       {first.GetProperty("title").GetString()}\n       {first.GetProperty("next").GetString()}");
    }

    static JsonElement Ask(string args)
    {
        string file = Path.Combine(Path.GetTempPath(), "doctor-e2e.json");
        File.Delete(file);
        using var p = Process.Start(new ProcessStartInfo(_exe, $"--doctor \"{file}\" {args}") { UseShellExecute = false })!;
        if (!p.WaitForExit(90_000)) { p.Kill(); Check("the doctor ends", false); }
        return JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone();
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint create, uint flags, IntPtr template);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static bool Fixed(JsonElement r, string id) => r.GetProperty("findings").EnumerateArray().Any(f => f.GetProperty("id").GetString() == id && f.GetProperty("state").GetString() == "fixed");

    static string Ids(JsonElement r) => string.Join(", ", r.GetProperty("findings").EnumerateArray().Where(f => f.GetProperty("state").GetString() != "ok")
        .Select(f => $"{f.GetProperty("id").GetString()} {f.GetProperty("state").GetString()} ({f.GetProperty("detail").GetString()})"));

    static void Point(string hosts, params string[] names)
    {
        File.WriteAllText(Hosts, hosts + "\r\n" + string.Join("\r\n", names.Select(n => "127.0.0.1 " + n)) + "\r\n");
        Ps("Clear-DnsClientCache");
    }

    /// <summary>Port 443 with a certificate of its own for our name, as an antivirus or a company does it.</summary>
    static TcpListener Secure(string issuer)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest(issuer, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("daymanjo.com");
        req.CertificateExtensions.Add(names.Build());
        using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var cert = new X509Certificate2(made.Export(X509ContentType.Pfx));
        var l = new TcpListener(IPAddress.Loopback, 443);
        l.Start();
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var c = await l.AcceptTcpClientAsync();
                    using var s = new SslStream(c.GetStream());
                    await s.AuthenticateAsServerAsync(cert);
                }
                catch (Exception ex) when (ex is IOException or AuthenticationException) { }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { return; }
            }
        });
        return l;
    }
}
