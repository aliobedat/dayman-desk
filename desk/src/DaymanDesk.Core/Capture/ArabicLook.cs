namespace DaymanDesk.Core;

/// <summary>
/// How much a run of letters looks like Arabic as it is written: which letter follows which, which one begins a word and which ends
/// one, counted once over the reader's own words of receipts. It tells a wrong code page («كظبخ» for «مطبخ») and a turned line
/// («بيردت» for «تدريب») on words that nobody listed.
/// </summary>
internal static class ArabicLook
{
    /// <summary>The 28 letters and their forms as one number each, 0 the edge of a word.</summary>
    const string Letters = "\0اأإآبتثجحخدذرزسشصضطظعغفقكلمنهويءئؤةى";
    static readonly double[,] Follows = Count();

    static double[,] Count()
    {
        int n = Letters.Length;
        var c = new double[n, n];
        foreach (var line in LexiconData.Words.Split('\n'))
        {
            string l = line.Trim();
            if (!l.StartsWith("ar ", StringComparison.Ordinal)) continue;
            foreach (var w in Words(l)) for (int i = 0; i <= w.Length; i++) c[i == 0 ? 0 : At(w[i - 1]), i == w.Length ? 0 : At(w[i])]++;
        }
        for (int a = 0; a < n; a++)
        {
            double all = 0;
            for (int b = 0; b < n; b++) all += c[a, b] += 0.3;
            for (int b = 0; b < n; b++) c[a, b] = Math.Log(c[a, b] / all * n);
        }
        return c;
    }

    static int At(char c) => Math.Max(0, Letters.IndexOf(c));

    /// <summary>The words of three Arabic letters or more, shaped letters as plain ones.</summary>
    static IEnumerable<string> Words(string text)
    {
        int from = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool letter = i < text.Length && TextNormalizer.IsArabicLetter(text[i]);
            if (letter && from < 0) from = i;
            if (letter || from < 0) continue;
            string w = string.Concat(text.Substring(from, i - from).Select(c => SpoolRows.Fold(c.ToString())));
            if (w.Length >= 3) yield return w;
            from = -1;
        }
    }

    static double Of(string w, bool turned)
    {
        double sum = 0;
        for (int i = 0; i <= w.Length; i++)
        {
            int a = i == 0 ? 0 : At(turned ? w[w.Length - i] : w[i - 1]), b = i == w.Length ? 0 : At(turned ? w[w.Length - 1 - i] : w[i]);
            sum += Follows[a, b];
        }
        return sum;
    }

    /// <summary>Above 0: the words stand as they are read; below: turned. Each different word counts once.</summary>
    public static double Forward(IEnumerable<string> lines) =>
        lines.SelectMany(Words).Distinct().Sum(w => Of(w, false) - Of(w, true));

    /// <summary>How well the words fit, whichever way they stand: higher is better, about 0 for letters thrown together.</summary>
    public static double Fit(string text)
    {
        double one = 0, other = 0;
        foreach (var w in Words(text).Distinct().Take(200)) { one += Of(w, false); other += Of(w, true); }
        return Math.Max(one, other);
    }
}
