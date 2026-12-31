using System.Diagnostics;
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
/// wrong clock, or the server itself. Nothing here sends anything about the shop.
/// All questions are asked at once and the answers taken when the time is up: with the router on and the internet off, one
/// DNS question alone keeps Windows busy for 12 s, and no answer is then the answer.
/// </summary>
static class DoctorNet
{
    /// <summary>One call; and all of them together (the doctor's own limit is above it).</summary>
    const int Limit = 6000, Together = 10_000;

    /// <summary>One question on its own thread. One that comes too late is left behind.</summary>
    sealed class Ask<T>
    {
        readonly Thread _thread;
        T _answer = default!;
        volatile bool _done;

        public Ask(Func<T> question)
        {
            _thread = new Thread(() => { try { _answer = question(); _done = true; } catch (Exception) { } }) { IsBackground = true, Name = "doctor network" };
            _thread.Start();
        }

        public T By(Stopwatch since, int limit, T otherwise) => _thread.Join(Math.Max(1, limit - (int)since.ElapsedMilliseconds)) && _done ? _answer : otherwise;
    }

    public static void Read(PcFacts f, string serverUrl)
    {
        f.Proxy = ProxyName();
        f.NetworkUp = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up
            && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            && n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any)));
        var host = new Uri(serverUrl).Host;

        var clock = Stopwatch.StartNew();
        var server = new Ask<Answer>(() => Get(serverUrl + "/heartbeat"));
        // (The program's own calls take the proxy too when the straight way fails: ProxyFallback.)
        var proxy = f.Proxy == null ? null : new Ask<Answer>(() => Get(serverUrl + "/heartbeat", way: WebRequest.GetSystemWebProxy()));
        // The usual case: the server answers (anything: this address only takes POST), and nothing else matters.
        if (Took(server.By(clock, 2500, new Answer()))) return;

        var internet = new Ask<bool?>(Internet);
        var dns = new Ask<bool>(() => Resolves(host));
        var raw = new Ask<bool>(() => Connects("1.1.1.1", 443));
        var raw2 = new Ask<bool>(() => Connects("8.8.8.8", 53));
        var plain = new Ask<Answer>(() => Get("http://" + host + "/")); // the server's clock, even while HTTPS fails for ours
        var tls = new Ask<(string State, string? Issuer)>(() => Tls(host));
        if (proxy != null && Took(proxy.By(clock, Together, new Answer()))) return;
        if (Took(server.By(clock, Together, new Answer()))) return;
        bool? open = internet.By(clock, Together, false);
        f.Internet = open;
        f.LoginPage = open == null;
        f.DnsOk = dns.By(clock, Together, false);
        f.RawInternet = raw.By(clock, Together, false) || raw2.By(clock, Together, false);
        // Only over the open internet: a login page or a router answers for everybody, with a clock of its own.
        if (open == true) f.ServerNow ??= plain.By(clock, Together, new Answer()).Date;
        (f.Tls, f.TlsIssuer) = tls.By(clock, Together, ("failed", null));
        f.MissingRoots = Roots.Missing();

        bool Took(Answer a)
        {
            f.ServerStatus = a.Status;
            f.ServerNow = a.Date;
            f.ServerOk = a.Status is > 0 and < 500;
            return f.ServerOk == true;
        }
    }

    /// <summary>True: the open internet. Null: somebody else answers (a login page). False: nobody does.</summary>
    static bool? Internet()
    {
        var a = Get("http://www.msftconnecttest.com/connecttest.txt", 4000);
        if (a.Status == 200 && a.Body.StartsWith("Microsoft Connect Test", StringComparison.Ordinal)) return true;
        if (a.Status is >= 200 and < 400) return null;
        // Blocked by a company, or down: another well-known page that answers with an empty 204.
        return Get("http://connectivitycheck.gstatic.com/generate_204", 4000).Status == 204;
    }

    /// <summary>What a web server said (Status 0: nothing).</summary>
    sealed class Answer
    {
        public int Status;
        public DateTimeOffset? Date;
        public string Body = "";
    }

    static Answer Get(string url, int limit = Limit, IWebProxy? way = null)
    {
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Proxy = way; // null: straight, as the program's own calls (WO-116b)
            if (way != null) req.UseDefaultCredentials = true;
            req.AllowAutoRedirect = false;
            req.Timeout = req.ReadWriteTimeout = limit;
            req.UserAgent = "DaymanDesk/" + Runtime.Version;
            req.KeepAlive = false;
            using var res = (HttpWebResponse)req.GetResponse();
            return Take(res);
        }
        catch (WebException ex) when (ex.Response is HttpWebResponse r) { using (r) return Take(r); }
        catch (Exception ex) when (ex is WebException or IOException or InvalidOperationException) { return new Answer(); }
    }

    static Answer Take(HttpWebResponse r)
    {
        var a = new Answer { Status = (int)r.StatusCode };
        try
        {
            using var s = r.GetResponseStream();
            var buf = new byte[256];
            int n = s?.Read(buf, 0, buf.Length) ?? 0;
            a.Body = System.Text.Encoding.ASCII.GetString(buf, 0, n);
        }
        catch (Exception ex) when (ex is IOException or WebException) { }
        a.Date = DateTimeOffset.TryParse(r.Headers["Date"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        return a;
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
    static (string State, string? Issuer) Tls(string host)
    {
        string state = "failed";
        string? issuer = null;
        try
        {
            using var c = new TcpClient();
            if (!c.ConnectAsync(host, 443).Wait(4000)) return (state, null);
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
        return (state, issuer);
    }

    /// <summary>The company name (O=), else the common name, of a certificate's issuer.</summary>
    static string? Name(string dn)
    {
        foreach (var key in new[] { "O=", "CN=" })
            foreach (var part in dn.Split(','))
                if (part.TrimStart().StartsWith(key, StringComparison.Ordinal)) return part.Trim().Substring(key.Length).Trim('"', ' ');
        return null;
    }

    /// <summary>The way through the proxy of this Windows user, null when he has none.</summary>
    public static HttpMessageHandler? ThroughProxy()
    {
        if (ProxyName() == null) return null;
        var proxy = WebRequest.GetSystemWebProxy();
        proxy.Credentials = CredentialCache.DefaultCredentials; // a company's proxy asks who is there
        return new HttpClientHandler { UseProxy = true, Proxy = proxy };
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
