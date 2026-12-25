using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Where the way to our server breaks: no cable, a login page, no internet, DNS, a proxy, someone else's certificate, a
/// wrong clock, or the server itself. Every call has its own time limit; nothing here sends anything about the shop.
/// </summary>
static class DoctorNet
{
    const int Limit = 6000;

    public static void Read(PcFacts f, string serverUrl)
    {
        f.Proxy = ProxyName();
        f.NetworkUp = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up
            && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)));
        var host = new Uri(serverUrl).Host;

        // The usual case first: the server answers (any answer: this address only takes POST), and nothing else matters.
        var (status, date, _, _) = Get(serverUrl + "/heartbeat");
        f.ServerStatus = status;
        f.ServerNow = date;
        f.ServerOk = status is > 0 and < 500;
        if (f.ServerOk == true) return;

        Parallel.Invoke(
            () => Internet(f),
            () => f.DnsOk = Resolves(host),
            () => f.RawInternet = Connects("1.1.1.1", 443) || Connects("8.8.8.8", 53),
            () => { if (f.ServerNow == null) f.ServerNow = Get("http://" + host + "/").Date; }, // the clock, even while HTTPS fails for it
            () => Tls(f, host));
        f.MissingRoots = Roots.Missing();
    }

    static void Internet(PcFacts f)
    {
        var (status, _, body, _) = Get("http://www.msftconnecttest.com/connecttest.txt");
        if (status == 200 && body.StartsWith("Microsoft Connect Test", StringComparison.Ordinal)) f.Internet = true;
        else if (status is >= 200 and < 400) f.LoginPage = true;
        // Blocked by a company, or down: another well-known page that answers with an empty 204.
        else f.Internet = Get("http://connectivitycheck.gstatic.com/generate_204").Status == 204;
    }

    static (int Status, DateTimeOffset? Date, string Body, string Error) Get(string url)
    {
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = null; // as the program's own calls (WO-116b)
            req.AllowAutoRedirect = false;
            req.Timeout = req.ReadWriteTimeout = Limit;
            req.UserAgent = "DaymanDesk/" + Runtime.Version;
            req.KeepAlive = false;
            using var res = (HttpWebResponse)req.GetResponse();
            return Take(res);
        }
        catch (WebException ex) when (ex.Response is HttpWebResponse r) { using (r) return Take(r); }
        catch (Exception ex) when (ex is WebException or IOException or InvalidOperationException) { return (0, null, "", ex.Message); }
    }

    static (int, DateTimeOffset?, string, string) Take(HttpWebResponse r)
    {
        string body = "";
        try
        {
            using var s = r.GetResponseStream();
            var buf = new byte[256];
            int n = s?.Read(buf, 0, buf.Length) ?? 0;
            body = System.Text.Encoding.ASCII.GetString(buf, 0, n);
        }
        catch (Exception ex) when (ex is IOException or WebException) { }
        DateTimeOffset? date = DateTimeOffset.TryParse(r.Headers["Date"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        return ((int)r.StatusCode, date, body, "");
    }

    static bool Resolves(string host)
    {
        try { var t = Dns.GetHostAddressesAsync(host); return t.Wait(Limit) && t.Result.Length > 0; }
        catch (AggregateException) { return false; }
    }

    static bool Connects(string address, int port)
    {
        using var c = new TcpClient();
        try { return c.ConnectAsync(address, port).Wait(4000) && c.Connected; }
        catch (AggregateException) { return false; }
    }

    /// <summary>Whose certificate stands in front of our server's name.</summary>
    static void Tls(PcFacts f, string host)
    {
        string state = "failed";
        string? issuer = null;
        try
        {
            using var c = new TcpClient();
            if (!c.ConnectAsync(host, 443).Wait(4000)) return;
            c.ReceiveTimeout = c.SendTimeout = Limit;
            using var ssl = new SslStream(c.GetStream(), false, (_, cert, chain, errors) =>
            {
                if (errors == SslPolicyErrors.None) { state = ""; return true; }
                var x = cert as X509Certificate2 ?? (cert != null ? new X509Certificate2(cert) : null);
                issuer = x == null ? null : Name(x.Issuer);
                bool time = chain?.ChainStatus.Any(s => (s.Status & X509ChainStatusFlags.NotTimeValid) != 0) == true;
                bool ours = x != null && (x.Issuer.Contains("Let's Encrypt") || x.Issuer.Contains("ISRG") || x.Issuer.Contains("ZeroSSL"));
                state = !ours ? "other" : time ? "time" : "root";
                if (ours) issuer = null;
                return false;
            });
            ssl.AuthenticateAsClient(host, null, SslProtocols.Tls12, false);
        }
        catch (Exception ex) when (ex is AggregateException or AuthenticationException or IOException or SocketException or InvalidOperationException) { }
        finally { f.Tls = state; f.TlsIssuer = issuer; }
    }

    /// <summary>The company name (O=), else the common name, of a certificate's issuer.</summary>
    static string? Name(string dn)
    {
        foreach (var key in new[] { "O=", "CN=" })
            foreach (var part in dn.Split(','))
                if (part.TrimStart().StartsWith(key, StringComparison.Ordinal)) return part.Trim().Substring(key.Length).Trim('"', ' ');
        return null;
    }

    /// <summary>The proxy Windows was told to use (only that there is one matters; its address is never sent).</summary>
    static string? ProxyName()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
        if (k?.GetValue("ProxyEnable") is 1 && k.GetValue("ProxyServer") is string { Length: > 0 }) return "manual";
        return k?.GetValue("AutoConfigURL") is string { Length: > 0 } ? "script" : null;
    }
}

/// <summary>
/// WO-103: an old Windows 7 store lacks the roots of the server's certificate. When elevated, they are added from the
/// embedded files (SHA-256 checked), as DaymanDeskSetup does.
/// </summary>
static class Roots
{
    static readonly (string Name, string File, string Sha1, string Sha256)[] All =
    {
        ("ISRG Root X1", "certs/isrg-root-x1.der", "CABD2A79A1076A31F21D253635CB039D4329A5E8", "96BCEC06264976F37460779ACF28C5A7CFE8A3C0AAE11A8FFCEE05C0BDDF08C6"),
        ("ISRG Root X2", "certs/isrg-root-x2.der", "BDB1B93CD5978D45C6261455F8DB95C75AD153AF", "69729B8E15A86EFC177A57AFB7171DFC64ADD28C2FCA8CF1507E34453CCB1470"),
    };

    static X509Store Store(OpenFlags flags)
    {
        var s = new X509Store(StoreName.Root, StoreLocation.LocalMachine);
        s.Open(flags);
        return s;
    }

    static bool Has(X509Store s, string sha1) => s.Certificates.Find(X509FindType.FindByThumbprint, sha1, false).Count > 0;

    public static List<string> Missing()
    {
        using var s = Store(OpenFlags.ReadOnly);
        return All.Where(r => !Has(s, r.Sha1)).Select(r => r.Name).ToList();
    }

    /// <summary>Adds the missing ones. False when Windows refused (not an administrator, a locked store).</summary>
    public static bool Add()
    {
        try
        {
            using var s = Store(OpenFlags.ReadWrite);
            foreach (var r in All.Where(r => !Has(s, r.Sha1)))
            {
                using var res = typeof(Roots).Assembly.GetManifestResourceStream(r.File);
                if (res == null) return false;
                using var ms = new MemoryStream();
                res.CopyTo(ms);
                var der = ms.ToArray();
                using var sha = System.Security.Cryptography.SHA256.Create();
                if (BitConverter.ToString(sha.ComputeHash(der)).Replace("-", "") != r.Sha256) return false;
                s.Add(new X509Certificate2(der));
            }
            return true;
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
        catch (System.Security.SecurityException) { return false; }
    }
}
