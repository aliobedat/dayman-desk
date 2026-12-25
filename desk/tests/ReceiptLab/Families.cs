namespace DaymanDesk.ReceiptLab;

/// <summary>A kind of shop written by hand: a printing habit the random till does not have.</summary>
public sealed record Family(string Name, string Country, Func<int, double, Way?, Shop> Make);

/// <summary>Every kind of shop the bench can open.</summary>
public static class Families
{
    static readonly Family[] Public = Array.Empty<Family>();

    /// <summary>The families of the file given with -p:Hidden (class HiddenTemplates, field All); none in a normal build.</summary>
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
