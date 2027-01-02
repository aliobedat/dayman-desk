using DaymanDesk.Core;

namespace DaymanDesk.ReceiptLab;

/// <summary>The reader under test, as the program calls it.</summary>
public interface IReader
{
    object NewMemory();
    ReadResult Read(Paper p, object m);
    void Remember(Paper p, ReadResult r, object m);
    bool Teach(Paper p, int invoiceRow, int totalRow, object m) => false;
    bool Tell(Paper p, string? number, decimal total, object m) => false;
}

public sealed class RealReader : IReader
{
    public object NewMemory() => new ReaderMemory();
    public ReadResult Read(Paper p, object m) => SmartReader.Read(p.Page, (ReaderMemory)m, p.Now);
    public void Remember(Paper p, ReadResult r, object m) => SmartReader.Remember(p.Page, r, (ReaderMemory)m, p.Now);
    public bool Tell(Paper p, string? number, decimal total, object m) => SmartReader.Tell(p.Page, -1, number, -1, total, (ReaderMemory)m, p.Now) == Told.Done;
    public bool Teach(Paper p, int invoiceRow, int totalRow, object m) => SmartReader.Teach(p.Page, invoiceRow, totalRow, (ReaderMemory)m, p.Now);
}

public sealed class FakeMemory { public int Papers { get; set; } }

/// <summary>
/// Knows the truth and, except for "honest", now and then makes one kind of mistake: proves that the bench sees it.
/// </summary>
public sealed class FakeReader : IReader
{
    public static readonly string[] Kinds = { "honest", "unsure", "total", "number", "cut", "notsale", "old", "clash", "split", "throw", "mutate" };
    readonly string _kind;
    public FakeReader(string kind) { if (!Kinds.Contains(kind)) throw new ArgumentException("fake: " + string.Join(" ", Kinds)); _kind = kind; }

    public object NewMemory() => new FakeMemory();
    public void Remember(Paper p, ReadResult r, object m) => ((FakeMemory)m).Papers++;

    public ReadResult Read(Paper p, object m)
    {
        var t = p.Truth;
        int n = ((FakeMemory)m).Papers;
        bool slip = n % 7 == 3;
        if (_kind == "unsure") return new ReadResult();
        if (_kind == "throw" && slip) throw new InvalidOperationException("fake");
        if (_kind == "mutate") ((FakeMemory)m).Papers++;
        bool sale = t.Kind == Kind.Sale;
        if (_kind == "notsale" && !sale) sale = true;
        bool made = t.Numbers.Count == 0;
        // The made number of a paper without one: the same for its reprint, another for another sale.
        string no = made ? "M" + t.Content.Aggregate(17UL, (h, c) => h * 1099511628211UL + c) : t.Numbers[0];
        if (_kind == "number" && slip && !made) no = "9" + no;
        if (_kind == "cut" && !made && no.Length > 3) no = no.Substring(no.Length - 3);
        if (_kind == "clash" && made) no = "M" + n / 4;
        if (_kind == "split" && made && t.Reprint) no += "R";
        if (_kind == "split" && !made && t.Reprint && t.Numbers.Count > 1) no = t.Numbers[1];
        return new ReadResult
        {
            Kind = sale ? PaperKind.Sale : PaperKind.Other,
            Total = _kind == "total" && slip ? t.Total + 1 : t.Total, TotalCertain = true, TotalWhy = "fake " + _kind,
            InvoiceNo = no, InvoiceCertain = true, InvoiceMade = made, InvoiceWhy = "fake " + _kind,
            PrintedTime = t.HasDate && t.HasTime ? t.Time : null,
            Old = _kind != "old" && t.Old,
        };
    }
}
