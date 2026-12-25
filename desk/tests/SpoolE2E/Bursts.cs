using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.App;

namespace DaymanDesk.E2E;

/// <summary>Args: "bursts", the program, and how many. Receipts drawn right after each other, again and again: whose slip comes out where.</summary>
static partial class Program
{
    static int Bursts(string exe, int rounds)
    {
        const string till = "E2E BURST";
        _exe = exe;
        _raw = false;
        _server = new FakeServer(8199);
        var paper = new FakePrinter(9170, 60_000);
        Ps($"Add-PrinterDriver -Name '{V4}'");
        AddPrinter(till, V4, 9170);
        Directory.CreateDirectory(Data);

        Say("== without Desk: twelve documents, sent one after another");
        Burst(till, paper, Math.Max(4, rounds / 2), 12, desk: false);

        File.WriteAllText(Path.Combine(Data, "config.json"), JsonSerializer.Serialize(new { serverUrl = _server.Url, deviceToken = "e2e", deviceName = "E2E", shopName = "E2E", listen = true, receiptPrinters = new[] { till } }));
        StartDesk();
        Check("the printer is read", Until(60, () => (Attributes()[till] & 0x100) != 0 && _server.Of("/codes").Count > 0));
        Learn(till, paper);
        Documents(till);
        Say("== with Desk: six receipts");
        Burst(till, paper, rounds, 6, desk: true);
        KillDesk();
        Say($"===== {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static void Burst(string till, FakePrinter paper, int rounds, int count, bool desk)
    {
        for (int round = 0; round < rounds; round++)
        {
            int gap = new[] { 40, 40, 0, 40, 80 }[round % 5];
            var sent = new List<int>();
            _queue.Clear();
            using (Watch(till))
            {
                for (int i = 0; i < count; i++) { sent.Add(Print(till)); Thread.Sleep(gap); }
                Settle(paper);
            }
            _log.Clear();
            Logged(desk ? 2 * count : count, () => Documents(till));
            // «POS 1010 #35 16.045 112321 B»: its number in the queue tells which slip it is.
            var order = _log.Select(l => Regex.Match(l, @"^(.*) #(\d+) ")).Where(m => m.Success).Select(m => (Name: m.Groups[1].Value, Id: int.Parse(m.Groups[2].Value))).ToList();
            var slips = new Dictionary<int, int>();
            if (desk)
                using (var f = new FileStream(Path.Combine(Data, "logs", "desk.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    foreach (Match m in Regex.Matches(new StreamReader(f).ReadToEnd(), @"\(job (\d+), slip (\d+) at")) slips[int.Parse(m.Groups[2].Value)] = int.Parse(m.Groups[1].Value);
            var names = order.Where(o => o.Name.StartsWith("POS ")).GroupBy(o => o.Id).ToDictionary(g => g.Key, g => g.First().Name[4..]);
            string got = string.Join(" ", order.Select(o => o.Name.StartsWith("POS ") ? "R" + o.Name[4..] : "Q" + (slips.TryGetValue(o.Id, out int r) && names.TryGetValue(r, out var n) ? n : "?")));
            string want = string.Join(" ", sent.Select(n => desk ? $"R{n} Q{n}" : $"R{n}"));
            Check($"{(desk ? "with" : "without")} Desk, round {round}, {gap} ms", got == want, $"want {want}\n        got  {got}\n        log  {string.Join(", ", _log)}\n        paper {paper.Jobs()}");
            if (got != want) foreach (var l in _queue) Say("        queue " + l);
            paper.Jobs();
            paper.Tear();
        }
    }
}
