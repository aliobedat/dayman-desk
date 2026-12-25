using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DaymanDesk.E2E;

/// <summary>The Dayman server's /api/desk on 127.0.0.1 (docs/desk-api.md), as far as the program needs it.</summary>
sealed class FakeServer
{
    public const string ClaimBase = "https://daymanjo.com/c/e2e/s/";
    public readonly ConcurrentQueue<(string Path, JsonElement Body)> Calls = new();
    readonly HttpListener _http = new();
    int _codes;

    public FakeServer(int port)
    {
        Url = $"http://127.0.0.1:{port}/api/desk";
        _http.Prefixes.Add($"http://127.0.0.1:{port}/");
        _http.Start();
        new Thread(Serve) { IsBackground = true }.Start();
    }

    public string Url { get; }
    /// <summary>The device token each call came with, in the same order: whose shop it is.</summary>
    public readonly ConcurrentQueue<(string Path, string Token)> Tokens = new();
    /// <summary>Each receipt with the token it came with.</summary>
    public readonly ConcurrentQueue<(string Token, string Invoice)> Sold = new();
    /// <summary>A slow server, for a second start while the first one pairs.</summary>
    public volatile int PairDelayMs;
    /// <summary>Our server is down for receipts: they wait on the PC.</summary>
    public volatile bool NoReceipts;
    readonly List<string> _used = new();

    /// <summary>A code works once. The first pairs the shop «E2E», the next one «E2E 2».</summary>
    string? Pair(JsonElement body)
    {
        Thread.Sleep(PairDelayMs);
        string code = body.GetProperty("code").GetString()!;
        if (_used.Contains(code)) return null;
        _used.Add(code);
        string n = _used.Count == 1 ? "" : _used.Count.ToString();
        return $$"""{"token":"e2e{{n}}","shopName":"{{("E2E " + n).Trim()}}","stampMode":"spend","codeValidityDays":2,"qrEnabled":true,"deviceNumber":7}""";
    }

    public List<JsonElement> Of(string path) => Calls.Where(c => c.Path == path).Select(c => c.Body).ToList();

    void Serve()
    {
        // (A program that ends in the middle of a call must not end the test.)
        while (true)
            try { One(_http.GetContext()); }
            catch (Exception ex) when (ex is IOException or HttpListenerException) { }
    }

    void One(HttpListenerContext c)
    {
        string path = c.Request.Url!.AbsolutePath.Replace("/api/desk", "");
        using var reader = new StreamReader(c.Request.InputStream, Encoding.UTF8);
        string text = reader.ReadToEnd();
        var body = JsonDocument.Parse(text.Length == 0 ? "{}" : text).RootElement.Clone();
        if (NoReceipts && path == "/receipt") { c.Response.StatusCode = 503; c.Response.Close(); return; }
        string? answer = path switch
        {
            "/pair" => Pair(body),
            "/key" => """{"deviceNumber":7}""",
            "/codes" => $$"""{"codes":[{{string.Join(",", Enumerable.Range(0, body.TryGetProperty("count", out var n) ? n.GetInt32() : 0).Select(_ => $"\"P{++_codes:000000000}\""))}}],"claimBase":"{{ClaimBase}}","voided":0}""",
            "/receipt" => $$"""{"code":"SRVRC0DE11","claimUrl":"{{ClaimBase}}SRVRC0DE11","expiresAt":"2030-01-01T00:00:00Z","already":false}""",
            "/heartbeat" => $$"""{"serverTime":"{{DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss'Z'}}","qrEnabled":true,"codeValidityDays":2}""",
            _ => null,
        };
        if (path == "/receipt") Sold.Enqueue(((c.Request.Headers["Authorization"] ?? "").Replace("Bearer ", ""), body.GetProperty("invoiceNo").GetString()!));
        Calls.Enqueue((path, body));
        Tokens.Enqueue((path, (c.Request.Headers["Authorization"] ?? "").Replace("Bearer ", "")));
        bool used = path == "/pair" && answer == null;
        if (used) answer = """{"error":"CODE_NOT_FOUND"}""";
        c.Response.StatusCode = used ? 404 : answer == null ? 204 : 200;
        if (answer != null)
        {
            var b = Encoding.UTF8.GetBytes(answer);
            c.Response.ContentType = "application/json";
            c.Response.OutputStream.Write(b, 0, b.Length);
        }
        c.Response.Close();
    }
}

/// <summary>A network receipt printer that takes bytes as slowly as paper does, and keeps them in the order they came.</summary>
sealed class FakePrinter
{
    readonly MemoryStream _paper = new();
    public int BytesPerSecond { get; set; }
    long _last = Environment.TickCount64;

    volatile bool _off;
    TcpListener _listener;
    readonly int _port;
    /// <summary>Its switch: off, nothing answers on its port, and what came of a page in the middle is lost.</summary>
    public void Off() { _off = true; _listener.Stop(); }
    public void On() { _listener = new TcpListener(IPAddress.Loopback, _port); _listener.Server.ReceiveBufferSize = 4096; _listener.Start(); _off = false; }

    public FakePrinter(int port, int bytesPerSecond)
    {
        BytesPerSecond = bytesPerSecond;
        _port = port;
        _listener = null!;
        On();
        new Thread(() =>
        {
            while (true)
            {
                if (_off) { Thread.Sleep(20); continue; }
                try
                {
                    using var c = _listener.AcceptTcpClient();
                    c.ReceiveBufferSize = 4096;
                    Take(c.GetStream());
                }
                catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException) { }
            }
        }) { IsBackground = true }.Start();
    }

    void Take(NetworkStream s)
    {
        var b = new byte[Math.Max(256, BytesPerSecond / 20)];
        int n = 0, all = 0;
        var from = DateTime.Now;
        while (!_off && (n = s.Read(b, 0, b.Length)) > 0)
        {
            all += n;
            lock (_paper) _paper.Write(b, 0, n);
            Interlocked.Exchange(ref _last, Environment.TickCount64);
            Thread.Sleep(1000 * n / BytesPerSecond);
        }
        if (all > 0) lock (_paper) _jobs.Add($"{from:ss.fff}-{DateTime.Now:ss.fff} {all} B");
    }

    readonly List<string> _jobs = new();
    /// <summary>Each connection since the last question: Windows opens one per job.</summary>
    public string Jobs() { lock (_paper) { string s = string.Join(", ", _jobs); _jobs.Clear(); return s; } }

    public byte[] Bytes { get { lock (_paper) return _paper.ToArray(); } }
    public void Tear() { lock (_paper) _paper.SetLength(0); }

    /// <summary>
    /// What came out, in order: R12 (the receipt of invoice 12), Q12 (the slip whose signed QR is for invoice 12), K (a kitchen
    /// ticket), T:name for a page only known by its document's name (drawn through a driver).
    /// </summary>
    public List<string> Order()
    {
        var o = new List<string>();
        // The zeros between the letters of a wide text (a job's name in PCL) are left out. An Arabic till's number stands at the
        // left of its label: digits, a space, then letters of code page 864.
        string paper = Encoding.Latin1.GetString(Bytes.Where(b => b != 0).ToArray());
        foreach (Match m in Regex.Matches(paper, @"(?:Invoice No: |(?<=[\n ]))(\d{4,5})(?=\r?\n| [\x80-\xFF])|/c/e2e/r/([\w-]+)\.[\w-]+|/c/e2e/s/(\w+)|(KITCHEN ORDER)|((?:POS \d+|Dayman QR)(?=[^\w]))"))
        {
            string token = m.Groups[1].Success ? "R" + m.Groups[1].Value : m.Groups[2].Success ? "Q" + InvoiceOf(m.Groups[2].Value)
                : m.Groups[3].Success ? "S" : m.Groups[4].Success ? "K" : "T:" + m.Groups[5].Value;
            if (token[0] == 'T' && o.LastOrDefault() == token) continue; // a page says its name more than once
            o.Add(token);
        }
        return o;
    }

    /// <summary>How the paper begins, when nothing on it is known.</summary>
    public string Head() => "begins " + BitConverter.ToString(Bytes.Take(300).ToArray()).Replace("-", "");

    /// <summary>The invoice number inside a signed QR (docs/desk-api.md: 13 bytes, then the number), marked when its amount is not what that receipt cost.</summary>
    internal static string InvoiceOf(string payload)
    {
        string s = payload.Replace('-', '+').Replace('_', '/');
        var b = Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
        string no = Encoding.UTF8.GetString(b, 13, b.Length - 13);
        long fils = (long)b[7] << 24 | (long)b[8] << 16 | (long)b[9] << 8 | b[10];
        return int.TryParse(no, out int n) && Program.Due(n) is { } total && fils != (long)(total * 1000) ? $"{no}!{fils}" : no;
    }
}
