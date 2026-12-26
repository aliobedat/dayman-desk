namespace DaymanDesk.ReceiptLab;

/// <summary>Seeded chance: the same seed prints the same papers.</summary>
public sealed class Rnd
{
    readonly Random _r;
    public Rnd(int seed) => _r = new Random(seed);

    public bool P(double p) => _r.NextDouble() < p;
    /// <summary>Both ends included.</summary>
    public int Int(int from, int to) => _r.Next(from, to + 1);
    public double Real(double from, double to) => from + _r.NextDouble() * (to - from);
    public T Pick<T>(IReadOnlyList<T> xs) => xs[_r.Next(xs.Count)];
    public T Of<T>(params T[] xs) => xs[_r.Next(xs.Length)];
    /// <summary>One of "a|b|c".</summary>
    public string Word(string variants) => Pick(variants.Split('|')).Trim();
    /// <summary>Each # becomes a digit, each @ a capital letter.</summary>
    public string Fill(string pattern) =>
        new(pattern.Select(c => c == '#' ? (char)('0' + _r.Next(10)) : c == '@' ? (char)('A' + _r.Next(26)) : c).ToArray());
    public void Shuffle<T>(IList<T> xs)
    {
        for (int i = xs.Count - 1; i > 0; i--) { int j = _r.Next(i + 1); (xs[i], xs[j]) = (xs[j], xs[i]); }
    }
}
