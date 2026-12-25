using System.Globalization;

namespace DaymanDesk.ReceiptLab;

/// <summary>The bench on trial: a pretended reader makes each kind of mistake, and the papers say what their truth says.</summary>
public static class SelfTest
{
    public static int Run(int hidden)
    {
        int failed = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) failed++; }

        var want = new Dictionary<string, Bad>
        {
            ["total"] = Bad.Total, ["number"] = Bad.Number, ["cut"] = Bad.NumberCut, ["notsale"] = Bad.NotSale, ["old"] = Bad.Old,
            ["clash"] = Bad.Clash, ["split"] = Bad.Split, ["throw"] = Bad.Threw, ["mutate"] = Bad.Mutated,
        };
        foreach (var kind in FakeReader.Kinds)
        {
            var b = new Bench { Shops = 300, Papers = 30, Reader = new FakeReader(kind), Show = 0, Limit = 0, Hidden = hidden };
            var all = b.Run();
            var bad = all.SelectMany(s => s.Papers).GroupBy(v => v.Bad).ToDictionary(g => g.Key, g => g.Count());
            b.Out = TextWriter.Null;
            int code = b.Report(all, 0);
            string counts = string.Join(" ", bad.OrderBy(q => q.Key).Select(q => q.Key + "=" + q.Value));
            if (want.TryGetValue(kind, out var w)) Check(bad.GetValueOrDefault(w) > 0 && code == 1 && bad.Keys.All(k => k == Bad.None || k == w || (kind == "clash" && k == Bad.Split) || (kind == "cut" && k == Bad.Number)), $"fake {kind}: {counts}");
            else Check(bad.Keys.All(k => k == Bad.None) && code == 0, $"fake {kind}: {counts}");
        }

        // The same seed prints the same paper.
        string Text(int seed) { var s = new Bench { Hidden = hidden }.Open(seed); return string.Join("\n", Enumerable.Range(0, 8).SelectMany(_ => s.Next().Page.Lines)); }
        Check(Enumerable.Range(1, 40).All(i => Text(i) == Text(i)), "a seed always prints the same papers");

        // Every truth stands on its paper: the total and the number, in the shop's own writing.
        int sales = 0, noTotal = 0, noNumber = 0;
        for (int seed = 1; seed <= 1500; seed++)
        {
            var shop = new Bench { Hidden = hidden }.Open(seed);
            if (shop.Path.Way == Way.Ocr) continue;
            for (int i = 0; i < 6; i++)
            {
                var p = shop.Next();
                if (p.Truth.Kind != Kind.Sale) continue;
                sales++;
                string all = string.Join("\n", p.Sheet.Rows.SelectMany(r => r.Cells.Select(c => c.Text)));
                if (!all.Contains(p.Style.M.Plain(p.Truth.Total)) && !all.Contains(p.Truth.Total.ToString("0.###", CultureInfo.InvariantCulture).TrimStart(p.Truth.Total < 1 ? '0' : '-'))) { if (noTotal++ < 3) Console.WriteLine($"     no total on paper: shop {seed} {Bench.Say(p.Truth)}"); }
                if (p.Truth.Numbers.Count > 0 && !all.Contains(p.Style.D(p.Truth.Numbers[0])) && !all.Contains(p.Truth.Numbers[0])) { if (noNumber++ < 3) Console.WriteLine($"     no number on paper: shop {seed} {Bench.Say(p.Truth)}"); }
            }
        }
        Check(noTotal == 0 && noNumber == 0, $"{sales} sales print their total and number ({noTotal} and {noNumber} do not)");
        Console.WriteLine(failed == 0 ? "SELFTEST OK" : $"SELFTEST FAILED {failed}");
        return failed == 0 ? 0 : 1;
    }
}
