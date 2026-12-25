namespace DaymanDesk.ReceiptLab;

/// <summary>A kind of shop written by hand: a printing habit the random till does not have.</summary>
public sealed record Family(string Name, string Country, Func<int, double, Way?, Shop> Make);

/// <summary>Every kind of shop the bench can open.</summary>
public static class Families
{
    static readonly Family[] Public =
    {
        new("us-diner", "US", (s, n, w) => new UsDiner(s, n, w)), new("tr-fiscal", "TR", (s, n, w) => new TrFiscal(s, n, w)),
        new("fr-ticket", "FR", (s, n, w) => new FrTicket(s, n, w)), new("sa-tax-invoice", "SA", (s, n, w) => new SaTax(s, n, w)),
        new("jo-grocer", "JO", (s, n, w) => new JoGrocer(s, n, w)), new("fuel", "AE", (s, n, w) => new Fuel(s, n, w)),
        new("in-gst", "IN", (s, n, w) => new InGst(s, n, w)), new("laundry", "KW", (s, n, w) => new Laundry(s, n, w)),
        new("big-order-number", "JO", (s, n, w) => new BigOrder(s, n, w)), new("no-words", "JO", (s, n, w) => new NoWords(s, n, w)),
        new("id-minimart", "ID", (s, n, w) => new IdMart(s, n, w)), new("a4-invoice", "AE", (s, n, w) => new WideInvoice(s, n, w)),
        new("my-kopitiam", "MY", (s, n, w) => new MyKopitiam(s, n, w)), new("parking", "GB", (s, n, w) => new Parking(s, n, w)),
        new("eg-restaurant", "EG", (s, n, w) => new EgRestaurant(s, n, w)),
        new("changed-template", "", (s, n, w) => new Changed(s, n, w)), new("two-programs", "", (s, n, w) => new TwoPrograms(s, n, w)),
    };

    /// <summary>The families of another file, built in with -p:Hidden=file (class HiddenTemplates, field All); none in a normal build.</summary>
    static readonly Family[] Secret = (Family[]?)typeof(Families).Assembly.GetType("DaymanDesk.ReceiptLab.HiddenTemplates")?.GetField("All")?.GetValue(null) ?? Array.Empty<Family>();

    static readonly string[] Weights = Country.All.SelectMany(c => Enumerable.Repeat(c.Iso, c.Iso switch { "JO" => 5, "SA" or "AE" or "KW" or "EG" or "IQ" => 2, _ => 1 })).ToArray();

    /// <summary>The shop of a seed. hidden: 0 public only, 1 all, 2 hidden only.</summary>
    public static Shop Open(int seed, double noise, Way? way, string? country, string? family, int hidden)
    {
        var r = new Rnd(unchecked(seed * 15485863 + 7));
        if (hidden > 0 && Secret.Length == 0) throw new InvalidOperationException("no hidden families in this build: -p:Hidden=<file>");
        var some = (hidden == 2 ? Secret : hidden == 1 ? Public.Concat(Secret) : Public)
            .Where(f => (country == null || f.Country == country) && (family == null || f.Name.Contains(family, StringComparison.OrdinalIgnoreCase))).ToList();
        bool random = hidden != 2 && family is null or "till" && (some.Count == 0 || r.P(hidden == 1 ? 0.5 : 0.75));
        if (!random && some.Count == 0) throw new InvalidOperationException("no such family");
        return random ? new Till(seed, Country.Of(country ?? r.Pick(Weights)), noise, way) : r.Pick(some).Make(seed, noise, way);
    }
}
