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
        Eyes.Open();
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
        Say($"COVERAGE bursts: {_drawn} receipts, {_slipsOut} slips, {_wrong} under another receipt");
        Say($"===== {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static int _drawn, _slipsOut, _wrong;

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
            // «POS 1010 #35 16.045 112321 B»: its number in the queue, and with it the QR that was scanned in that very document.
            var order = _log.Select(l => Regex.Match(l, @"^(.*) #(\d+) ")).Where(m => m.Success).Select(m => (Name: m.Groups[1].Value, Id: int.Parse(m.Groups[2].Value))).ToList();
            string got = string.Join(" ", order.Select(o => o.Name.StartsWith("POS ") ? "R" + o.Name[4..] : "Q" + (Eyes.Invoice.TryGetValue(o.Id, out var no) ? no : "?")));
            string want = string.Join(" ", sent.Select(n => desk ? $"R{n} Q{n}" : $"R{n}"));
            var came = got.Length == 0 ? Array.Empty<string>() : got.Split(' ');
            if (desk)
            {
                // The one thing that must never be: a slip after anything but its own receipt. A missing one is counted apart.
                int slips = came.Count(x => x[0] == 'Q'), under = Enumerable.Range(0, came.Length).Count(i => came[i][0] == 'Q' && (i == 0 || came[i - 1] != "R" + came[i][1..]));
                (_drawn, _slipsOut, _wrong) = (_drawn + count, _slipsOut + slips, _wrong + under);
                Check($"with Desk, round {round}, {gap} ms ({slips} of {count} slips)", under == 0 && came.Count(x => x[0] == 'R') == count, $"got  {got}\n        log  {string.Join(", ", _log)}");
                if (under > 0 || slips < count) foreach (var l in _queue) Say("        queue " + l);
            }
            else Say(got == want ? $"   without Desk, round {round}, {gap} ms: in order" : $"NOTE without Desk, round {round}, {gap} ms: Windows printed {got}");
            paper.Jobs();
            paper.Tear();
        }
    }
}
