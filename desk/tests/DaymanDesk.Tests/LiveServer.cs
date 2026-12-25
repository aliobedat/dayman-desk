using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.Tests;

/// <summary>
/// The program against a real server of the other repository, with made-up receipts:
/// DaymanDesk.Tests --server http://localhost:3000 &lt;pairing code&gt;. It pairs, reads two receipts, prints and opens the check
/// slip, sells one receipt with a signed QR and opens that too. Not one of the tests: it needs that server.
/// </summary>
static class LiveServer
{
    public static async Task<int> Run(string server, string code)
    {
        var http = new HttpClient();
        var cfg = new ConfigStore(Path.Combine(Tmp.Dir(), "config.json"));
        string dir = Tmp.Dir();
        cfg.Update(c => c.Listen = true);
        var agent = new DeskAgent(cfg, new DeskApiClient(http, server + "/api/desk"), new OfflineQueue(Path.Combine(dir, "queue.json")), new RollingLog(Path.Combine(dir, "logs")),
            (_, _) => throw new InvalidOperationException("the port path is not used"), "3.0.0") { ReadPage = SmartReader.Read };

        var paired = await agent.PairAsync(code, "كاشير 1");
        Check(paired.Ok, "paired: " + paired);
        await agent.EnsureKeyAsync();
        await agent.RefillPoolAsync();
        Check(DeskAgent.ValidClaimBase(cfg.Current.ClaimBase) && cfg.Current.KeyRegistered, "key and link");

        var slips = new List<Slip>();
        Task<ReceiptRecord> Paper(int no, string total) => agent.ProcessPaperAsync("XP-80", () => PaperTests.Page("CORNER GRILL HOUSE", "Invoice No: " + no,
            "Date: " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"), "Burger   " + total, "TOTAL JOD   " + total, "Thank you"), s => { slips.Add(s); return true; });
        int first = Random.Shared.Next(10_000, 90_000);
        ReceiptRecord one = await Paper(first, "2.000"), two = await Paper(first + 1, "3.250");
        Check(slips.Count == 0, "nothing before the owner's yes");
        agent.ConfirmPapers(new[] { one, two });
        var (slip, number) = agent.CheckSlip(two)!.Value;
        string page = await Open(slip.Url);
        Check(page.Contains(">" + number + "<"), "the page shows the program's digits " + number);
        Check(page.Contains("3.250 دينار") && page.Contains((first + 1).ToString()) && page.Contains("كاشير 1") && page.Contains("فحص، بلا نقاط"), "the amount, the invoice and the device");
        string other = agent.CheckSlip(two)!.Value.Number;
        Check(!page.Contains(">" + other + "<") || other == number, "each slip its own digits");

        var sold = await Paper(first + 2, "4.500");
        await agent.SendWaitingAsync(TimeSpan.FromSeconds(20));
        Check(sold.QrPrinted && slips.Count == 1 && slips[0].Url.Contains("/r/"), "a sale after it: " + sold.Status);
        Check(!(await Open(slips[0].Url)).Contains("بلا نقاط"), "whose QR opens the shop's claim page");
        Check((await Open(slips[0].Url.Replace("/r/", "/k/"))).Contains("غير معروفة"), "and is no check slip");
        Console.WriteLine("LIVE PASS");
        return 0;

        // The server prints its public address; here it answers on this one.
        async Task<string> Open(string url)
        {
            var res = await http.GetAsync(server + new Uri(url).PathAndQuery);
            Check(res.IsSuccessStatusCode, "page " + (int)res.StatusCode);
            return Regex.Replace(await res.Content.ReadAsStringAsync(), "<!-- -->", "");
        }
    }

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        if (!ok) Environment.Exit(1);
    }
}
