using System.Globalization;

namespace DaymanDesk.E2E;

/// <summary>One invented sale: what is on it, and what the server must get.</summary>
public sealed class Sale
{
    public int No { get; init; }
    public decimal Total { get; init; }
    /// <summary>The rows, each a list of pieces with their column (0 to 41, a negative column: right edge at 42 + it).</summary>
    public List<(int Column, string Text)[]> Rows { get; } = new();

    /// <summary>The rows as 42 columns of text, for ESC/POS. fromRight: written from the right edge, as an Arabic line is typed.</summary>
    public string[] Lines(bool fromRight = false) => Rows.Select(r =>
    {
        var line = new char[42];
        for (int i = 0; i < 42; i++) line[i] = ' ';
        foreach (var (column, text) in r)
        {
            int at = column >= 0 ? column : 42 + column + 1 - text.Length;
            if (fromRight) at = 42 - at - text.Length;
            for (int i = 0; i < text.Length && at + i < 42; i++) line[at + i] = text[i];
        }
        return fromRight ? new string(line) : new string(line).TrimEnd(); // its end is the paper's left edge
    }).ToArray();
}

/// <summary>Invented tills with their own layout and words. The same number is always the same sale.</summary>
public static class Shops
{
    static readonly (string En, string Ar, decimal Price)[] Goods =
    {
        ("Burger", "برغر لحم", 1.500m), ("Cola", "كولا", 0.500m), ("Large fries", "بطاطا كبيرة", 1.250m), ("Falafel plate", "صحن فلافل", 2.350m),
        ("Water", "ماء", 0.350m), ("Shawarma", "شاورما عربي", 1.750m), ("Salad", "سلطة", 1.100m), ("Orange juice", "عصير برتقال", 0.900m),
    };

    /// <summary>Every customer buys the same.</summary>
    public static volatile bool Same;

    static List<(int Item, int Count)> Basket(int no)
    {
        if (Same) no = 7;
        var o = new List<(int, int)>();
        for (int i = 0; i < 2 + no % 4; i++) o.Add(((no * 3 + i * (1 + no % 3 * 2)) % Goods.Length, 1 + (no + i * 2) % 3));
        return o.GroupBy(x => x.Item1).Select(g => (g.Key, g.Sum(x => x.Item2))).ToList();
    }

    static string M(decimal v) => v.ToString("0.000", CultureInfo.InvariantCulture);
    static (int, string)[] Row(params (int, string)[] pieces) => pieces;

    /// <summary>An English till with tax on top, cash and change.</summary>
    public static Sale English(int no, DateTime at)
    {
        var basket = Basket(no);
        decimal net = basket.Sum(b => b.Count * Goods[b.Item].Price), tax = Math.Round(net * 0.16m, 3), total = net + tax, cash = Math.Ceiling(total / 5) * 5;
        var s = new Sale { No = no, Total = total };
        s.Rows.Add(Row((12, "CORNER GRILL HOUSE")));
        s.Rows.Add(Row((9, "King Street 12, Amman")));
        s.Rows.Add(Row((0, "Invoice No: " + no)));
        s.Rows.Add(Row((0, "Date: " + at.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))));
        s.Rows.Add(Row((0, "Item"), (20, "Qty"), (-12, "Price"), (-1, "Amount")));
        foreach (var (item, count) in basket)
            s.Rows.Add(Row((0, Goods[item].En), (21, count.ToString()), (-12, M(Goods[item].Price)), (-1, M(count * Goods[item].Price))));
        s.Rows.Add(Row((0, "Subtotal"), (-1, M(net))));
        s.Rows.Add(Row((0, "Tax 16%"), (-1, M(tax))));
        s.Rows.Add(Row((0, "TOTAL JOD"), (-1, M(total))));
        s.Rows.Add(Row((0, "Cash"), (-1, M(cash))));
        s.Rows.Add(Row((0, "Change"), (-1, M(cash - total))));
        s.Rows.Add(Row((9, "Thank you, see you soon")));
        return s;
    }

    /// <summary>An Arabic till: no tax line, the total only.</summary>
    public static Sale Arabic(int no, DateTime at)
    {
        var basket = Basket(no);
        decimal total = basket.Sum(b => b.Count * Goods[b.Item].Price);
        var s = new Sale { No = no, Total = total };
        s.Rows.Add(Row((14, "مطعم الزاوية")));
        s.Rows.Add(Row((-1, "رقم الفاتورة " + no)));
        s.Rows.Add(Row((-1, "التاريخ " + at.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))));
        s.Rows.Add(Row((-1, "الصنف"), (-20, "الكمية"), (-29, "السعر"), (0, "المجموع")));
        foreach (var (item, count) in basket)
            s.Rows.Add(Row((-1, Goods[item].Ar), (-22, count.ToString()), (-29, M(Goods[item].Price)), (0, M(count * Goods[item].Price))));
        s.Rows.Add(Row((-1, "المجموع الكلي"), (0, M(total) + " دينار")));
        s.Rows.Add(Row((14, "شكرا لزيارتكم")));
        return s;
    }
}
