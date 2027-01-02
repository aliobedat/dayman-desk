namespace DaymanDesk.Core;

/// <summary>What a printed word or phrase says about the number beside it, or about the whole paper.</summary>
internal enum Role
{
    None,
    // Amounts.
    Grand, Total, Net, Amount, Sub, Tax, Discount, Service, Round, Paid, Cash, Card, Change, Balance, Debt, Tip, Points,
    // Around amounts.
    Qty, Item, Incl, Excl, Summary,
    // Numbers of papers, and other numbers.
    InvoiceNo, ReceiptNo, SerialNo, InvoiceWord, ReceiptWord, No, Order, Other, Date, PrintTime,
    // The kind of paper.
    Copy, CustomerCopy, Refund, Policy, Report, Kitchen, PreBill, Check, Slip, Voucher,
    // «Original invoice 5028»: the number of another paper, the one that is given back.
    Origin,
}

/// <summary>One phrase of the lexicon found on a row: tokens From to To (inclusive).</summary>
internal readonly struct Hit
{
    public Hit(Role role, int from, int to) { Role = role; From = from; To = to; }
    public readonly Role Role;
    public readonly int From, To;
    public override string ToString() => Role + "[" + From + ".." + To + "]";
}

/// <summary>
/// The words of receipts in the languages of the shops, as data (LexiconData.cs). They are folded on loading the way the
/// page text is (PageText.Fold and Canon: no accents, no article ال, Persian and Kurdish letters as Arabic ones), and the
/// words of a phrase are joined, so «Sub-Total», «SUBTOTAL», «Sub Total» and «SubTotal» need one entry.
/// </summary>
internal static class Lexicon
{
    sealed class Phrase { public Role Role; public string Lang = ""; public int Words; public bool Shy; }

    static readonly Dictionary<string, List<Phrase>> Phrases = new(StringComparer.Ordinal);
    /// <summary>Every word of the lexicon with 5 letters or more, by length: what an OCR may have misread by one letter.</summary>
    static readonly Dictionary<int, List<string>> Words = new();
    static readonly HashSet<string> AllWords = new(StringComparer.Ordinal);
    /// <summary>The words that tell a paper is no sale: an OCR page may have lost one letter of a five-letter one too.</summary>
    static readonly HashSet<string> Alarms = new(StringComparer.Ordinal);
    /// <summary>The four-letter words of the lexicon: read right as they are.</summary>
    static readonly HashSet<string> Short = new(StringComparer.Ordinal);
    static readonly HashSet<string> Every = new(StringComparer.Ordinal);
    /// <summary>The words that only a total's phrases have («نهائي», «مستحق», «payable»).</summary>
    static readonly HashSet<string> Finals = new(StringComparer.Ordinal);
    /// <summary>The words that stand beside amounts.</summary>
    static readonly HashSet<string> Sums = new(StringComparer.Ordinal);
    const int MaxWords = 7;

    // Currencies by how many decimals they print (0: 12.500 is twelve thousand; 3: 12.500 is twelve and a half).
    static readonly HashSet<string> Money0 = Set("idr|rp|iqd|دع|لل|krw|jpy|vnd|clp|cop|pyg|irr|toman|تومان|lbp|syp|ugx|tzs|rwf|xof|xaf|fcfa|cfa|gnf|mga|uzs|won|yen|khr|lak|mmk|dong|gs|crc|mnt|تومن|vnđ|sum|soum|сум|сўм|amd|֏|đồng|đong|ريال ايراني");
    static readonly HashSet<string> Money3 = Set("jod|jd|jds|kwd|kd|bhd|bd|omr|ro|tnd|dt|lyd|دينار|دا|دك|دب|رع|دت|دل|فلس|fils");
    static readonly HashSet<string> Money2 = Set("usd|eur|euro|euros|gbp|sar|sr|aed|dhs|dh|qar|qr|egp|le|mad|dzd|da|try|tl|inr|rs|pkr|npr|lkr|bdt|tk|myr|rm|sgd|som|сом|php|thb|cny|rmb|hkd|twd|nt|aud|cad|nzd|zar|r|ngn|kes|ksh|ghs|mxn|brl|ars|pen|uyu|chf|sek|nok|dkk|pln|czk|huf|ron|bgn|rub|руб|р|uah|kzt|azn|gel|amd|ريال|درهم|جنيه|ليره|روپيه|روپے|रु|रुपये|us|jm|bs|etb|ils|nis|شيكل|يورو|دولار|جم|رس|رق|دج|دم|لس|ls|bam|rsd|mkd|mdl|byn|birr|soles|pesos");

    static readonly HashSet<string> WordsToo = Set("us|le|da|r|tk|nt|ls|try|mad|pen|won|gel|sum|som|gs|dt|sr|dh|am|ro|р|دا|دت|دم|رس");

    /// <summary>A currency's short name that is an ordinary word or an initial too.</summary>
    public static bool IsWordToo(string canon) => WordsToo.Contains(canon);

    static HashSet<string> Set(string s) => new(s.Split('|'), StringComparer.Ordinal);

    static Lexicon() => Build("");

    /// <summary>The lexicon with more phrases, in the form of LexiconData.Words: they come after its own, which they never change. Before anything is read.</summary>
    internal static void Build(string more)
    {
        foreach (var c in new System.Collections.IDictionary[] { Phrases, Words, Bones }) c.Clear();
        foreach (var c in new[] { AllWords, Alarms, Short, Every, Finals, Sums }) c.Clear();
        Others.Clear();
        string data = LexiconData.Words + "\n" + more;
        var shy = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines(LexiconData.Shy))
        {
            string lang = line.Substring(0, 2);
            foreach (var phrase in line.Substring(3).Split('|')) shy.Add(lang + string.Concat(SplitWords(phrase)));
        }
        foreach (var line in Lines(data))
        {
            var head = line.Split(new[] { ' ' }, 3);
            var role = (Role)Enum.Parse(typeof(Role), head[1]);
            foreach (var phrase in head[2].Split('|'))
            {
                var words = SplitWords(phrase);
                if (words.Count == 0) continue;
                string key = string.Concat(words);
                if (!Phrases.TryGetValue(key, out var list)) Phrases[key] = list = new List<Phrase>();
                // The first role listed in a language stands («subtotal», «sub total»: one phrase, of two words).
                if (list.FirstOrDefault(p => p.Lang == head[0]) is { } same) { same.Words = Math.Max(same.Words, words.Count); continue; }
                list.Add(new Phrase { Role = role, Lang = head[0], Words = words.Count, Shy = shy.Contains(head[0] + key) });
                if (role is Role.Refund or Role.Copy or Role.Report or Role.PreBill) foreach (var w in words) if (w.Length == 5) Alarms.Add(w);
                foreach (var w in words) { Every.Add(w); if (w.Length == 4) Short.Add(w); if (role is >= Role.Grand and <= Role.Balance) Sums.Add(w); }
                foreach (var w in words)
                    if (w.Length >= 5 && AllWords.Add(w)) { if (!Words.TryGetValue(w.Length, out var l)) Words[w.Length] = l = new(); l.Add(w); }
            }
        }
        Fill();
        var elsewhere = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in Lines(data))
        {
            var head = line.Split(new[] { ' ' }, 3);
            foreach (var w in head[2].Split('|').SelectMany(SplitWords).Where(w => w.Length >= 4)) if (head[1] is "Grand") Finals.Add(w); else if (head[1] is not ("Total" or "Net" or "Sub")) elsewhere.Add(w);
        }
        Finals.ExceptWith(elsewhere);
        foreach (var w in Alarms.Where(w => w[0] >= 0x80)) Bones[Bone(w)] = w;
    }

    static IEnumerable<string> Lines(string data) =>
        data.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 3);

    /// <summary>A phrase as the page's own rows are compared: folded, without articles and blanks.</summary>
    public static string Joined(string phrase) => string.Concat(SplitWords(phrase));

    static List<string> SplitWords(string phrase)
    {
        var r = new List<string>();
        string s = PageText.Fold(phrase);
        int i = 0;
        while (i < s.Length)
        {
            int a = i;
            while (i < s.Length && (PageText.IsWordChar(s[i]) || (s[i] >= '0' && s[i] <= '9'))) i++;
            if (i > a) r.Add(PageText.Canon(s.Substring(a, i - a)));
            else i++;
        }
        return r;
    }

    public static bool IsCurrency(string word) => CurrencyDecimals(word) >= 0;

    static readonly string[] Three = { "JOD", "IQD", "KWD", "BHD", "OMR", "SAR", "AED", "QAR", "EGP", "USD", "EUR", "SYP", "LBP", "TRY" };

    /// <summary>«I9D», «J0D» beside «العملة»: the currency's three letters with one read badly, null when it may be two of them.</summary>
    public static string? CurrencyLike(string text)
    {
        if (text.Length != 3 || IsCurrency(text)) return null;
        string t = text.ToUpperInvariant();
        var near = Three.Where(c => c.Zip(t, (a, b) => a == b ? 0 : 1).Sum() == 1).ToList();
        return near.Count == 1 ? near[0] : null;
    }

    /// <summary>How many decimals a currency word prints, -1 when it is none.</summary>
    public static int CurrencyDecimals(string word)
    {
        string w = PageText.Canon(word);
        return Money0.Contains(w) ? 0 : Money3.Contains(w) ? 3 : Money2.Contains(w) ? 2 : -1;
    }

    /// <summary>
    /// The phrases on each row, longest first, in reading order. Words far apart (two columns) make no phrase. langs: how
    /// many phrases of only that language the page shows. fuzzy: an OCR page, where a word of 5 letters or more may have
    /// one letter misread.
    /// </summary>
    public static List<Hit>[] Find(List<TextRow> rows, bool fuzzy, out Dictionary<string, int> langs)
    {
        var found = new List<(int row, Hit hit, List<Phrase> of)>();
        langs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var t = row.Tokens;
            var words = new string?[t.Count];
            for (int i = 0; i < t.Count; i++)
                words[i] = t[i].Kind == TokenKind.Word ? (fuzzy ? Nearest(t[i].Canon) : t[i].Canon)
                    : t[i].Kind != TokenKind.Code ? null : fuzzy ? Nearest(Undigit(t[i].Text)) : t[i].Text.Length <= 4 ? t[i].Text.ToLowerInvariant() : null;
            for (int i = 0; i < t.Count;)
            {
                if (words[i] == null) { i++; continue; }
                int best = 0;
                List<Phrase>? of = null;
                string key = "";
                bool letters = true;
                for (int n = 1; n <= MaxWords && i + n <= t.Count && words[i + n - 1] != null; n++)
                {
                    if (n > 1 && Gap(t[i + n - 2], t[i + n - 1]) > 2.6 * Math.Max(t[i].Height, t[i + n - 1].Height)) break;
                    key += words[i + n - 1];
                    letters &= words[i + n - 1]!.Length == 1;
                    if (!Phrases.TryGetValue(key, out var list))
                    {
                        // «المجموعالكلي»: a picture whose letters stand so close that no blank was seen.
                        if (!fuzzy || n > 3 || key.Length < 8 || Every.Contains(key) || key.IndexOf("ال", 2, StringComparison.Ordinal) < 0 || !Phrases.TryGetValue(key.Replace("ال", ""), out list)) continue;
                        if (list.FirstOrDefault(p => p.Words > 1) is { } glued) { best = n; of = new List<Phrase> { glued }; }
                        continue;
                    }
                    // «not a» is not «nota»: joined words match only a phrase of several words, or spelled letters («T.V.A»).
                    // (A picture's «مجمو ع», «السا عة»: pieces that are no words, and one word together.)
                    bool pieces = fuzzy && n is 2 or 3 && key.Length >= 5 && !Enumerable.Range(i, n).Any(k => words[k]!.Length > 1 && Every.Contains(words[k]!));
                    var ok = n == 1 || letters || pieces ? list : list.Where(p => p.Words > 1).ToList();
                    if (ok.Count > 0) { best = n; of = ok; }
                }
                if (best == 0) { i++; continue; }
                if (of!.Count == 1 && !of[0].Shy) langs[of[0].Lang] = langs.TryGetValue(of[0].Lang, out int c) ? c + 1 : 1;
                found.Add((row.Index, new Hit(of[0].Role, i, i + best - 1), of));
                i += best;
            }
        }
        var hits = new List<Hit>[rows.Count];
        for (int i = 0; i < hits.Length; i++) hits[i] = new List<Hit>();
        foreach (var (row, hit, of) in found)
        {
            // The meaning in the language the page speaks most. A word that is common in other languages needs its own.
            Phrase? p = null;
            int score = -1;
            foreach (var x in of)
            {
                int s = langs.TryGetValue(x.Lang, out int c) ? c : 0;
                if (x.Shy && s == 0) continue;
                if (s > score) { p = x; score = s; }
            }
            if (p != null) hits[row].Add(new Hit(p.Role, hit.From, hit.To));
        }
        return hits;
    }

    /// <summary>
    /// The phrases that tell a paper is no sale and that a narrow paper broke over two rows («TABLE BILL NOT / PAID»): the row
    /// they start on. Only rows without amounts.
    /// </summary>
    public static IEnumerable<(int row, Role role)> Broken(List<TextRow> rows)
    {
        for (int r = 0; r + 1 < rows.Count; r++)
        {
            List<Token> a = rows[r].Tokens, b = rows[r + 1].Tokens;
            if (a.Concat(b).Any(t => t.Kind != TokenKind.Word && t.Kind != TokenKind.Mark)) continue;
            for (int n = Math.Min(4, a.Count); n > 0; n--)
                for (int m = Math.Min(4, b.Count); m > 0; m--)
                {
                    if (!Phrases.TryGetValue(string.Concat(a.Skip(a.Count - n).Concat(b.Take(m)).Select(t => t.Canon)), out var of)) continue;
                    var p = of.FirstOrDefault(x => x.Words == n + m && x.Role is Role.PreBill or Role.Refund or Role.Report or Role.Slip or Role.Kitchen);
                    if (p != null) yield return (r, p.Role);
                }
        }
    }

    /// <summary>The phrases of two words or more that name another paper than a sale, without blanks and articles.</summary>
    static readonly List<(string Key, Role Role)> Others = new();
    static void Fill() => Others.AddRange(Phrases.SelectMany(p => p.Value.Where(x => x.Words >= 2 && x.Role is Role.PreBill or Role.Refund or Role.Report or Role.Slip or Role.Kitchen or Role.Copy).Select(x => (p.Key.Replace("ال", ""), x.Role))).Where(p => p.Item1.Length >= 7));

    /// <summary>What a whole row says when its blanks do not count: a phrase of two words or more that names another paper than a sale, one letter may differ.</summary>
    public static Role? Whole(List<Token> row)
    {
        // («الدفع» is kept as «دفع»: inside a glued word its «ال» stays, so it counts nowhere.)
        string s = string.Concat(row.Select(t => t.Canon)).Replace("ال", "");
        // «حسا قا الدف*»: a small print that lost more letters, no word of it known, but «دف» at its end. A wrong guess costs a slip, never points.
        if (s.Length >= 6 && row.Count >= 2 && s.IndexOf("دف", s.Length - 4, StringComparison.Ordinal) >= 0 && !row.Any(Spelled))
            foreach (var (key, role) in Others)
                if (role == Role.PreBill && key.Length >= 9 && key.EndsWith("دفع", StringComparison.Ordinal) && s[0] == key[0] && s[1] == key[1] && Places.Distance(s, key, key.Length * 2 / 5) <= key.Length * 2 / 5) return role;
        if (s.Length < 8 || s.Length > 30) return null;
        // («بيع تحريي»: a dot and a letter of «بيع تجريبي» lost. Letters of one shape count as one.)
        static string Bone(string w) => new(Lexicon.Bone(w).Select(c => c is 'ب' or 'ن' or 'ي' ? 'ت' : c).ToArray()); // a whole row speaks: the letters that only their dots tell apart count as one too
        string bone = Bone(s);
        foreach (var (key, role) in Others)
            if (Math.Abs(key.Length - s.Length) <= 1 && (key == s || OneOff(s, key) || Bone(key) is var k && (k == bone || OneOff(bone, k)))) return role;
        return null;
    }

    static double Gap(Token a, Token b) => Math.Max(b.X - a.Right, a.X - b.Right);

    /// <summary>OCR: «T0TAL», «T0TA1».</summary>
    static string Undigit(string code) =>
        PageText.Canon(code.Replace('0', 'o').Replace('1', 'l').Replace('5', 's').Replace('8', 'b'));

    /// <summary>A word of what is to be paid at the end, whatever stands beside it.</summary>
    public static bool Final(Token t) => t.Kind == TokenKind.Word && Finals.Contains(t.Canon);

    /// <summary>A word of receipts, or a currency: it tells nothing about whose paper it is.</summary>
    public static bool Knows(string word) { string c = PageText.Canon(PageText.Fold(word)); return Every.Contains(c) || IsCurrency(c); }

    /// <summary>The word is the lexicon's own, letter by letter.</summary>
    public static bool Spelled(Token t) => t.Kind != TokenKind.Word || Every.Contains(t.Canon);

    /// <summary>The alarm words by their bones: «ملعاء» is «ملغاة» whose dots a small print lost, two letters away.</summary>
    static readonly Dictionary<string, string> Bones = new(StringComparer.Ordinal);

    /// <summary>A word without what tells apart letters of one shape.</summary>
    static string Bone(string w) => new(w.Select(c => "غع ةه ءه ثت خح جح ذد زر شس ضص ظط".IndexOf(c) is var i && i >= 0 && i % 3 == 0 ? "غع ةه ءه ثت خح جح ذد زر شس ضص ظط"[i + 1] : c).ToArray());

    static readonly HashSet<string> Innocent = new(LexiconData.Innocent.Split('|').SelectMany(SplitWords), StringComparer.Ordinal);

    /// <summary>OCR: the lexicon word one letter away from this one, or the word itself.</summary>
    static string Nearest(string w)
    {
        if (Innocent.Contains(w)) return w;
        // «الخصمم»: one letter seen twice.
        if (w.Length is >= 4 and <= 20 && w[0] >= 0x80 && !Every.Contains(w))
            for (int i = 1; i < w.Length; i++) if (w[i] == w[i - 1] && w.Remove(i, 1) is var once && Every.Contains(once)) return once;
        if (w.Length >= 4 && w[0] is >= 'ء' and <= 'ي' && !Every.Contains(w))
        {
            // «للدفوع», «للجموع»: the «م» after the article, as some letters draw it, looks like a second «ل».
            if (w.StartsWith("لل", StringComparison.Ordinal) && "م" + w.Substring(2) is var m && Sums.Contains(m)) return m;
            // «لخصم», «لضريبة»: the first letter of the article was cut off at the edge.
            if (w[0] == 'ل' && Sums.Contains(w.Substring(1))) return w.Substring(1);
            // «الباقئي»: one letter too many inside a short word.
            if (w.Length == 5) for (int i = 1; i < 4; i++) if (w.Remove(i, 1) is var less && Sums.Contains(less)) return less;
        }
        if (w.Length == 4 && w[0] >= 0x80 && !Short.Contains(w)) foreach (var x in Alarms) if (OneOff(w, x)) return x;
        if (w.Length < 5 || w.Length > 20 || AllWords.Contains(w)) return w;
        if (w[0] >= 0x80 && Bones.TryGetValue(Bone(w), out var same)) return same;
        for (int d = 0; d < 3; d++)
        {
            int len = d == 0 ? w.Length : d == 1 ? w.Length + 1 : w.Length - 1;
            if (len >= 5 && Words.TryGetValue(len, out var list))
                foreach (var x in list) if (OneOff(w, x)) return x;
        }
        return w;
    }

    /// <summary>One letter changed, added or lost.</summary>
    public static bool OneOff(string a, string b)
    {
        if (a.Length > b.Length) (a, b) = (b, a);
        if (b.Length - a.Length > 1) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        int j = 0;
        while (j < a.Length - i && a[a.Length - 1 - j] == b[b.Length - 1 - j]) j++;
        return i + j >= b.Length - 1;
    }
}
