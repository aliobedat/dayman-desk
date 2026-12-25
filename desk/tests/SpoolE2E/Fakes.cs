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
    public List<JsonElement> Of(string path) => Calls.Where(c => c.Path == path).Select(c => c.Body).ToList();

    void Serve()
    {
        while (true)
        {
            var c = _http.GetContext();
            string path = c.Request.Url!.AbsolutePath.Replace("/api/desk", "");
            using var reader = new StreamReader(c.Request.InputStream, Encoding.UTF8);
            string text = reader.ReadToEnd();
            var body = JsonDocument.Parse(text.Length == 0 ? "{}" : text).RootElement.Clone();
            string? answer = path switch
            {
                "/pair" => """{"token":"e2e","shopName":"E2E","stampMode":"spend","codeValidityDays":2,"qrEnabled":true,"deviceNumber":7}""",
                "/key" => """{"deviceNumber":7}""",
                "/codes" => $$"""{"codes":[{{string.Join(",", Enumerable.Range(0, body.TryGetProperty("count", out var n) ? n.GetInt32() : 0).Select(_ => $"\"P{++_codes:000000000}\""))}}],"claimBase":"{{ClaimBase}}","voided":0}""",
                "/receipt" => $$"""{"code":"SRVRC0DE11","claimUrl":"{{ClaimBase}}SRVRC0DE11","expiresAt":"2030-01-01T00:00:00Z","already":false}""",
                "/heartbeat" => $$"""{"serverTime":"{{DateTime.UtcNow:yyyy-MM-dd'T'HH:mm:ss'Z'}}","qrEnabled":true,"codeValidityDays":2}""",
                _ => null,
            };
            Calls.Enqueue((path, body));
            c.Response.StatusCode = answer == null ? 204 : 200;
            if (answer != null)
            {
                var b = Encoding.UTF8.GetBytes(answer);
                c.Response.ContentType = "application/json";
                c.Response.OutputStream.Write(b, 0, b.Length);
            }
            c.Response.Close();
        }
    }
}

/// <summary>A network receipt printer that takes bytes as slowly as paper does, and keeps them in the order they came.</summary>
sealed class FakePrinter
{
    readonly MemoryStream _paper = new();
    public int BytesPerSecond { get; set; }
    long _last = Environment.TickCount64;

    public FakePrinter(int port, int bytesPerSecond)
    {
        BytesPerSecond = bytesPerSecond;
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Server.ReceiveBufferSize = 4096;
        l.Start();
        new Thread(() =>
        {
            while (true)
            {
                using var c = l.AcceptTcpClient();
                c.ReceiveBufferSize = 4096;
                try { Take(c.GetStream()); } catch (IOException) { }
            }
        }) { IsBackground = true }.Start();
    }

    void Take(NetworkStream s)
    {
        var b = new byte[Math.Max(256, BytesPerSecond / 20)];
        int n, all = 0;
        var from = DateTime.Now;
        while ((n = s.Read(b, 0, b.Length)) > 0)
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

    /// <summary>The invoice number inside a signed QR (docs/desk-api.md: 13 bytes, then the number).</summary>
    static string InvoiceOf(string payload)
    {
        string s = payload.Replace('-', '+').Replace('_', '/');
        var b = Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
        return Encoding.UTF8.GetString(b, 13, b.Length - 13);
    }
}
