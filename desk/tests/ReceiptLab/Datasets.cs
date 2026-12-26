using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DaymanDesk.Core;

namespace DaymanDesk.ReceiptLab;

/// <summary>Real receipts of public sets, in the form datasets/convert.py writes: each is one paper of a shop never seen before.</summary>
public static class Datasets
{
    sealed record Real(string Id, ReceiptPage Page, decimal Total, DateTime Now);

    /// <summary>exact: the text is taken as printed (the sets were typed by people), otherwise as an OCR reading.</summary>
    public static int Run(string file, bool exact, int show, double limit, IReader reader)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(file) + (exact ? "" : " as OCR");
        var all = File.ReadLines(file).Where(l => l.Length > 0).Select(l => Parse(l, exact)).ToList();
        int right = 0, rounded = 0, wrong = 0, guessed = 0, missed = 0, none = 0, number = 0, notSale = 0, threw = 0;
        var bad = new List<(Real, ReadResult)>();
        var close = new List<(Real, ReadResult)>();
        long ticks = 0, worst = 0;
        foreach (var x in all)
        {
            var paper = new Paper { Page = x.Page, Now = x.Now };
            ReadResult r;
            long t0 = Stopwatch.GetTimestamp();
            try { r = reader.Read(paper, reader.NewMemory()); }
            catch (Exception e) { threw++; Console.WriteLine($"  threw on {x.Id}: {e.GetType().Name} {e.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}"); continue; }
            long t = Stopwatch.GetTimestamp() - t0;
            ticks += t;
            worst = Math.Max(worst, t);
            // The sets give the total before cash rounding; the payable amount is the one after it.
            bool round = r.Total != x.Total && r.Total is decimal d && Math.Abs(d - x.Total) is > 0 and <= 0.05m && Prints(x.Page, Math.Abs(d - x.Total));
            bool same = r.Total == x.Total || round;
            if (r.InvoiceCertain) number++;
            if (r.Kind is not (PaperKind.Sale or PaperKind.Unknown)) notSale++;
            if (r.TotalCertain && r.Kind == PaperKind.Sale) { if (same) { right++; if (round) rounded++; } else { wrong++; bad.Add((x, r)); } }
            else if (r.Total == null) none++;
            else if (same) guessed++;
            else { missed++; close.Add((x, r)); }
        }
        string Pc(int n) => (100.0 * n / Math.Max(1, all.Count)).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        foreach (var (x, r) in bad.Take(show)) Print(x, r, "CERTAIN BUT WRONG");
        foreach (var (x, r) in close.Take(show / 3)) Print(x, r, "unsure, guessed wrong");
        double ms = 1000.0 / Stopwatch.Frequency;
        Console.WriteLine();
        Console.WriteLine($"DATASET {name}: receipts={all.Count} certain-right={right} ({Pc(right)}, {rounded} of them after rounding) certain-wrong={wrong} ({Pc(wrong)}) unsure-guess-right={guessed} ({Pc(guessed)}) unsure-guess-wrong={missed} ({Pc(missed)}) no-total={none} ({Pc(none)}) " +
            $"number-certain={number} taken-for-no-sale={notSale} threw={threw} ms-per-read={(ticks * ms / Math.Max(1, all.Count)).ToString("0.00", CultureInfo.InvariantCulture)} ms-worst={(worst * ms).ToString("0", CultureInfo.InvariantCulture)}");
        return 100.0 * (wrong + threw) / Math.Max(1, right + wrong + threw) > limit ? 1 : 0;
    }

    static bool Prints(ReceiptPage p, decimal v) => p.Runs.Any(q => MoneyStyle.ToLatin(q.Text).Contains(v.ToString("0.00", CultureInfo.InvariantCulture)));

    static Real Parse(string line, bool exact)
    {
        using var d = JsonDocument.Parse(line);
        var e = d.RootElement;
        var runs = e.GetProperty("runs").EnumerateArray().Select(q => new TextRun(q[4].GetString()!, q[0].GetDouble(), q[1].GetDouble(), q[2].GetDouble(), Math.Max(1, q[3].GetDouble()))).ToList();
        // The day it was printed, so that a reader does not call it an old reprint.
        var now = e.TryGetProperty("date", out var day) ? DateTime.ParseExact(day.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddHours(23) : new DateTime(2018, 6, 15, 23, 0, 0);
        return new Real(e.GetProperty("id").GetString()!, new ReceiptPage(runs, exact ? "emf" : "ocr", exact), decimal.Parse(e.GetProperty("total").GetString()!, CultureInfo.InvariantCulture), now);
    }

    static readonly Regex AmountRow = new(@"\d[.,]\s?\d{2,3}(?!\d)", RegexOptions.Compiled), Long = new(@"\d{7,}", RegexOptions.Compiled);

    /// <summary>Only the rows with amounts, long numbers hidden: enough to see why, nobody's data.</summary>
    static void Print(Real x, ReadResult r, string title)
    {
        Console.WriteLine();
        Console.WriteLine($"--- {title}: {x.Id} truth {x.Total.ToString(CultureInfo.InvariantCulture)} read {r.Total?.ToString(CultureInfo.InvariantCulture) ?? "-"} [{r.TotalWhy}]");
        for (int i = 0; i < x.Page.Lines.Count; i++)
            if (AmountRow.IsMatch(x.Page.Lines[i])) Console.WriteLine($"  {(i == r.TotalRow ? "T" : " ")}{i,3} | {Long.Replace(x.Page.Lines[i], "#######")}");
    }
}
