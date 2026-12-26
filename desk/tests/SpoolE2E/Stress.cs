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
    static int Stress(string exe, bool onlyBusy = false)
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
        bool burn = onlyBusy;
        void Burn() { for (int i = 0; i < Environment.ProcessorCount * 2; i++) new Thread(() => { while (Volatile.Read(ref burn)) { } }) { IsBackground = true }.Start(); }
        // One receipt at a time: from the till's print until it has left the printer. The mean and the worst of so many.
        void Alone(string what)
        {
            foreach (var t in tills.Where(t => t.Name is "E2E S2" or "E2E S4"))
            {
                _raw = t.Raw;
                var took = new List<double>();
                for (int i = 0; i < 8; i++)
                {
                    var clock = Stopwatch.StartNew();
                    Print(t.Name);
                    Until(300, () => Jobs(t.Name).All(j => j.Ours || j.Finished));
                    took.Add(clock.Elapsed.TotalSeconds);
                    Until(300, () => Jobs(t.Name).Count == 0);
                }
                Settle(t.Paper, 2500);
                Order(t.Name, t.Paper);
                t.Paper.Tear();
                Say($"RECEIPT {what}, {t.Speed}: {took.Average():0.0} s on average, {took.Max():0.0} s at most");
            }
        }
        if (onlyBusy)
        {
            Burn();
            Alone("without Desk, every processor busy");
            Volatile.Write(ref burn, false);
        }
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url, deviceToken = "e2e", deviceName = "E2E", shopName = "E2E", listen = true, receiptPrinters = tills.Select(t => t.Name).ToArray() }));
        StartDesk();
        Check("the printers are read", Until(60, () => tills.All(t => (Attributes()[t.Name] & 0x100) != 0) && _server.Of("/codes").Count > 0));
        foreach (var t in tills) { _raw = t.Raw; Learn(t.Name, t.Paper); Order(t.Name, t.Paper); t.Paper.Tear(); }

        int wrong = 0, normal = 0, normalSlips = 0, busy = 0, busySlips = 0;
        List<int> Measure(List<(string Name, FakePrinter Paper, bool Raw, string Speed)> on, string what, int gap, int count, bool usual)
        {
            string log = DeskLog();
            int calls = _server.Sold.Count;
            var sent = on.ToDictionary(t => t.Name, _ => new List<int>());
            for (int i = 0; i < count; i++)
            {
                foreach (var t in on) { _raw = t.Raw; sent[t.Name].Add(Print(t.Name)); }
                Thread.Sleep(gap);
            }
            Until(900, () => on.All(t => Jobs(t.Name).Count == 0));
            foreach (var t in on)
            {
                _raw = t.Raw;
                Settle(t.Paper, 2500);
                var order = t.Raw ? Order(t.Name, t.Paper) : Logged(2 * count, () => Order(t.Name, t.Paper));
                t.Paper.Tear();
                // A receipt has its slip when the QR right behind it carries its own number and amount; the same slip twice counts once.
                var mine = Enumerable.Range(1, Math.Max(0, order.Count - 1)).Where(i => order[i][0] == 'Q' && order[i - 1] == "R" + order[i][1..]).Select(i => order[i]).ToList();
                int all = order.Count(x => x[0] == 'Q'), slips = mine.Distinct().Count(), twice = order.Where(x => x[0] == 'Q').GroupBy(x => x).Sum(g => g.Count() - 1), under = all - slips - twice;
                Until(60, () => sent[t.Name].All(no => _server.Sold.Skip(calls).Any(s => s.Invoice == no.ToString())));
                int registered = _server.Sold.Skip(calls).Select(s => s.Invoice).Distinct().Count(no => sent[t.Name].Contains(int.Parse(no)));
                bool came = sent[t.Name].All(no => order.Count(x => x == "R" + no) == 1);
                var why = Regex.Matches(DeskLog()[Math.Min(log.Length, DeskLog().Length)..], @"slip: (?:\d+ )?for job \d+ not printed: ([^\r\n]*)")
                    .Select(m => m.Groups[1].Value).GroupBy(x => x).Select(g => $"{g.Key} x{g.Count()}");
                string name = $"{t.Speed}{(what.Length > 0 ? ", " + what : "")}";
                Say($"COVERAGE | {name} | {gap} ms apart | {count} receipts | registered {registered} | right slips {slips} ({100.0 * slips / count:0.0}%) | missing {count - slips} | wrong {under} | twice {twice} | {string.Join("; ", why)}");
                Check($"{name}, {gap} ms: every receipt came out once, no slip under another one or twice", under == 0 && twice == 0 && came, string.Join(" ", order.Take(80)));
                wrong += under;
                if (usual) { normal += count; normalSlips += slips; } else { busy += count; busySlips += slips; }
            }
            return sent.Values.SelectMany(x => x).ToList();
        }

        if (!onlyBusy)
        {
        // (On the slowest one a receipt with its slip takes several seconds: customers come no faster.)
        foreach (var t in tills)
            foreach (var (gap, count) in t.Name == "E2E S1" ? new[] { (0, 12), (50, 12), (250, 12), (6000, 50) } : new[] { (0, 24), (50, 24), (250, 40), (1000, t.Raw ? 100 : 60) }) Measure(new() { t }, "", gap, count, usual: gap >= 1000);
        Measure(tills, "all printers at once", 1000, 20, usual: true);
        var two = tills.Where(t => t.Speed.EndsWith("1 s a receipt") || t.Speed == "text, 0.1 s").ToList();
        Shops.Same = true;
        Measure(two, "all the same amount", 1000, 20, usual: true);
        Measure(two, "all the same amount", 50, 12, usual: false);
        Shops.Same = false;
        _server.NoReceipts = true;
        var back = Task.Run(() => { Thread.Sleep(45_000); _server.NoReceipts = false; });
        var waited = Measure(two, "our server down", 1000, 20, usual: true);
        back.Wait();
        var clock = Stopwatch.StartNew();
        Check("the server is back: every receipt that waited is registered, once", Until(420, () => waited.All(no => _server.Sold.Any(s => s.Invoice == no.ToString()))) && _server.Sold.Where(s => waited.Contains(int.Parse(s.Invoice))).GroupBy(s => s.Invoice).All(g => g.Count() == 1));
        Say($"   {clock.Elapsed.TotalSeconds:0} s after it came back");
        }
        else
        {
            // Twice as many threads that only burn time as there are processors, before with Desk as without it: is a receipt held up by it?
            Volatile.Write(ref burn, true);
            Burn();
            Alone("with Desk, every processor busy");
            var drawn = tills.Where(t => t.Name is "E2E S2" or "E2E S4").ToList();
            Measure(drawn, "every processor busy", 1000, 20, usual: false);
            Measure(drawn, "every processor busy", 50, 12, usual: false);
            Volatile.Write(ref burn, false);
        }
        KillDesk();
        Say($"COVERAGE normal use (a second or more between receipts): {normalSlips} of {normal} ({100.0 * normalSlips / Math.Max(1, normal):0.00}%), wrong {wrong}");
        Say($"COVERAGE under pressure: {busySlips} of {busy} ({100.0 * busySlips / busy:0.00}%)");
        if (!onlyBusy) Check("normal use: at least 99.5% of the receipts have their slip", normalSlips >= 0.995 * normal);
        Say($"===== {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static string DeskLog()
    {
        using var f = new FileStream(Path.Combine(Data, "logs", "desk.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return new StreamReader(f).ReadToEnd();
    }
}
