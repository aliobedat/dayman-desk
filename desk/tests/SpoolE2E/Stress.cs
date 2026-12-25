using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.App;

namespace DaymanDesk.E2E;

/// <summary>
/// Args: "stress" and the program. How many receipts get their slip, by the speed of the printer and the time between two receipts;
/// apart from it, whether a slip ever lies under another receipt. Every slip is told by the invoice inside its QR.
/// </summary>
static partial class Program
{
    static int Stress(string exe)
    {
        _exe = exe;
        _server = new FakeServer(8199);
        Eyes.Open();
        bool text = Ps($"Add-PrinterDriver -Name '{TextDriver}'") == 0;
        Ps($"Add-PrinterDriver -Name '{V4}'");
        // A receipt is about 650 bytes of text, or 40 KB drawn: from two seconds on the printer to a few milliseconds.
        var tills = new List<(string Name, FakePrinter Paper, bool Raw, string Speed)>();
        void Till(string name, int port, bool raw, int speed, string say)
        {
            AddPrinter(name, raw ? TextDriver : V4, port);
            tills.Add((name, new FakePrinter(port, speed), raw, say));
        }
        if (text) { Till("E2E S1", 9181, true, 650, "text, 1 s a receipt"); Till("E2E S2", 9182, true, 6_500, "text, 0.1 s"); Till("E2E S3", 9183, true, 400_000, "text, at once"); }
        else Say("SKIP text: no text driver on this Windows");
        Till("E2E S4", 9184, false, 40_000, "drawn, 1 s a receipt"); Till("E2E S5", 9185, false, 1_000_000, "drawn, at once");
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url, deviceToken = "e2e", deviceName = "E2E", shopName = "E2E", listen = true, receiptPrinters = tills.Select(t => t.Name).ToArray() }));
        StartDesk();
        Check("the printers are read", Until(60, () => tills.All(t => (Attributes()[t.Name] & 0x100) != 0) && _server.Of("/codes").Count > 0));
        foreach (var t in tills) { _raw = t.Raw; Learn(t.Name, t.Paper); Order(t.Name, t.Paper); t.Paper.Tear(); }

        int wrong = 0, normal = 0, normalSlips = 0;
        foreach (var t in tills)
            foreach (var (gap, count) in new[] { (0, 24), (50, 24), (250, 40), (1000, t.Raw ? 100 : 60) })
            {
                _raw = t.Raw;
                string log = DeskLog();
                int calls = _server.Sold.Count;
                var sent = new List<int>();
                for (int i = 0; i < count; i++) { sent.Add(Print(t.Name)); Thread.Sleep(gap); }
                Until(240, () => Jobs(t.Name).Count == 0);
                Settle(t.Paper, 2500);
                var order = t.Raw ? Order(t.Name, t.Paper) : Logged(2 * count, () => Order(t.Name, t.Paper));
                t.Paper.Tear();
                int slips = order.Count(x => x[0] == 'Q'), under = Enumerable.Range(0, order.Count).Count(i => order[i][0] == 'Q' && (i == 0 || order[i - 1] != "R" + order[i][1..]));
                int registered = _server.Sold.Skip(calls).Select(s => s.Invoice).Distinct().Count(no => sent.Contains(int.Parse(no)));
                bool all = sent.All(no => order.Contains("R" + no));
                var why = Regex.Matches(DeskLog()[Math.Min(log.Length, DeskLog().Length)..], @"slip: (a newer paper[^\r\n:]*|Windows printed a newer paper|\d+ for job \d+ not printed: [^\r\n]*|Windows did not put it[^\r\n:]*|not written)")
                    .Select(m => Regex.Replace(m.Groups[1].Value, @"\d+ for job \d+ ", "")).GroupBy(x => x).Select(g => $"{g.Key} x{g.Count()}");
                Say($"COVERAGE | {t.Speed} | {gap} ms apart | {count} receipts | registered {registered} | slips {slips} ({100.0 * slips / count:0.0}%) | under another receipt {under} | {string.Join("; ", why)}");
                Check($"{t.Speed}, {gap} ms: every receipt came out, no slip under another one", under == 0 && all, string.Join(" ", order.Take(80)));
                wrong += under;
                if (gap >= 1000) { normal += count; normalSlips += slips; }
            }
        KillDesk();
        Say($"COVERAGE normal use (a second or more between receipts): {normalSlips} of {normal} ({100.0 * normalSlips / normal:0.00}%), wrong {wrong}");
        Check("normal use: at least 99.5% of the receipts have their slip", normalSlips >= 0.995 * normal);
        Say($"===== {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static string DeskLog()
    {
        using var f = new FileStream(Path.Combine(Data, "logs", "desk.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(f).ReadToEnd();
    }
}
