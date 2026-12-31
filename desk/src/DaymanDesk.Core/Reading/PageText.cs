using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>What one piece of a printed row is.</summary>
internal enum TokenKind { Word, Number, Percent, Date, Time, Code, Mark }

/// <summary>One word, number or code of a row, with its place on the paper.</summary>
internal sealed class Token
{
    public TokenKind Kind;
    /// <summary>Folded text, letter case kept (an invoice number is sent as printed).</summary>
    public string Text = "";
    /// <summary>Word: its comparable form. Else "".</summary>
    public string Canon = "";
    public int Row;
    /// <summary>Its row in ReceiptPage.Rows (a row of the reader may join two of those).</summary>
    public int PageRow;
    public double X, Right, Height;
    public bool Bold;
    /// <summary>Its digits are what the paper shows: they come from the print job, or were read from the picture without doubt.</summary>
    public bool Sure;
    /// <summary>It may be a part of a number.</summary>
    public bool Torn;
    /// <summary>Number: letters or a currency are glued to it or stand right beside it («RM5.00», «5.00SR»).</summary>
    public bool Currency;
    /// <summary>The decimals of the currency glued to its end («3.500JD»: 3), -1 when none is.</summary>
    public int Coins = -1;
    /// <summary>Number: part of «2 x 5.00», «7.90*3», «@1.75».</summary>
    public bool Factor;
    /// <summary>Number: a weight or size («1.25L», «0.350 kg»), never money.</summary>
    public bool Unit;
    public bool Negative;
    /// <summary>Mark '#' or «№» stands right before it.</summary>
    public bool Hash;
    /// <summary>Number: the first of its groups is parted by a space («1 234,50», or a quantity and a price: «2 500,00»).</summary>
    public bool Spaced;
    /// <summary>It stands in brackets among words («Total (VAT 5% included 7.00)»): a remark inside a label.</summary>
    public bool Remark;
    /// <summary>Number: joined from two cells, the large unit's and the small one's (Coins).</summary>
    public bool Cells;
    public double Center => (X + Right) / 2;
    public override string ToString() => Kind + ":" + Text;
}

/// <summary>One printed row cut into tokens, in reading order.</summary>
internal sealed class TextRow
{
    public int Index;
    public bool Rtl;
    public double Top, Height;
    public List<Token> Tokens = new();
    public string Text = "";
    /// <summary>The row's text without its numbers: the same on every receipt of the same program.</summary>
    public string Static = "";
    public bool HasWords => Tokens.Any(t => t.Kind == TokenKind.Word);
}

/// <summary>Cuts a page into words and numbers, whatever its alphabet and digits.</summary>
internal static class PageText
{
    /// <summary>repair: puts right what a print path did to the letters (TextRepair), null to read them as they came.</summary>
    public static List<TextRow> Read(ReceiptPage page, Func<string, string>? repair = null)
    {
        var from = new Dictionary<TextRun, int>();
        for (int i = 0; i < page.Rows.Count; i++) foreach (var r in page.Rows[i]) from[r] = i;
        var groups = Group(page.Runs);
        var rows = new List<TextRow>(groups.Count);
        int[] lean = groups.Select(g => Lean(g, repair)).ToArray();
        // A row of numbers only runs the way the page does: in an Arabic table the line's total is its leftmost number.
        bool rtlPage = lean.Count(l => l > 0) > lean.Count(l => l < 0);
        for (int i = 0; i < groups.Count; i++)
        {
            var runs = groups[i];
            var row = new TextRow { Index = i, Top = runs.Min(r => r.Y), Height = runs.Max(r => r.Height) };
            row.Rtl = lean[i] > 0 || lean[i] == 0 && rtlPage;
            var texts = new List<string>();
            var pieces = Join(runs, repair, from);
            if (row.Rtl) pieces.Reverse();
            foreach (var piece in pieces)
            {
                Cut(piece, row);
                texts.Add(piece.Text);
            }
            Neighbours(row);
            row.Text = string.Join("  ", texts);
            row.Static = StaticKey(row.Text);
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>
    /// The runs of each printed line. Two runs are on one line when they share half of the smaller one's height and stand
    /// side by side: a large total and its small label on one baseline, a number whose box is lower than its word's.
    /// Lines of dashes belong to no line. A text drawn twice to look bold counts once.
    /// </summary>
    static List<List<TextRun>> Group(IReadOnlyList<TextRun> all)
    {
        var rows = new List<List<TextRun>>();
        foreach (var r in all.Where(r => !Ruler(r.Text)).OrderBy(r => r.Middle))
        {
            List<TextRun>? best = null;
            double most = 0;
            bool twice = false;
            for (int i = rows.Count - 1; i >= 0 && i >= rows.Count - 4 && !twice; i--)
            {
                double sum = 0;
                bool clash = false;
                foreach (var m in rows[i])
                {
                    double low = Math.Min(r.Height, m.Height), share = (Math.Min(r.Y + r.Height, m.Y + m.Height) - Math.Max(r.Y, m.Y)) / (low > 0 ? low : 1);
                    double side = Math.Min(r.Right, m.Right) - Math.Max(r.X, m.X), narrow = Math.Min(r.Width, m.Width);
                    if (share > 0.7 && side > 0.8 * narrow && r.Text == m.Text) { twice = true; break; }
                    if (share > 0.2 && side > 0.3 * narrow) clash = true;
                    sum += share;
                }
                double fit = sum / rows[i].Count;
                if (!clash && !twice && fit >= 0.5 && fit > most) { best = rows[i]; most = fit; }
            }
            if (twice) continue;
            if (best != null) best.Add(r); else rows.Add(new List<TextRun> { r });
        }
        rows.RemoveAll(row => !row.Any(r => r.Text.Any(char.IsLetterOrDigit)));
        foreach (var row in rows) row.Sort((a, b) => a.X.CompareTo(b.X));
        return rows.OrderBy(r => r.Average(x => x.Middle)).ToList();
    }

    /// <summary>A line drawn with characters. A lone comma or minus sign is a part of a number sent in pieces.</summary>
    static bool Ruler(string s)
    {
        int n = 0;
        foreach (char c in s) { if (char.IsLetterOrDigit(c)) return false; if (c != ' ') n++; }
        return n != 1 && n != 2;
    }

    /// <summary>1 when a row's letters run right to left, -1 left to right, 0 when it has none but a currency or an «x».</summary>
    static int Lean(List<TextRun> runs, Func<string, string>? repair)
    {
        int rtl = 0, ltr = 0;
        foreach (var r in runs)
        {
            string t = repair == null ? r.Text : repair(r.Text);
            int a = t.Count(IsRtl), b = t.Count(c => char.IsLetter(c) && !IsRtl(c));
            rtl += a;
            if (b > 3 || b > 1 && !Lexicon.IsCurrency(new string(t.Where(char.IsLetter).ToArray()))) ltr += b;
        }
        return rtl > ltr ? 1 : ltr > 0 ? -1 : 0;
    }

    /// <summary>Folded text with the place of each of its letters.</summary>
    sealed class Piece
    {
        public string Text = "";
        public double[] Left = Array.Empty<double>(), Right = Array.Empty<double>();
        public double Height;
        public bool Bold, HasRtl, HasLtr, Sure, Torn;
        public int PageRow;
        public double X => Left.Length == 0 ? 0 : Left.Min();
        public double End => Right.Length == 0 ? 0 : Right.Max();

        public static Piece Of(TextRun r, string text, int pageRow)
        {
            var p = new Piece { Text = text, Height = r.Height, Bold = r.Bold, PageRow = pageRow, Sure = r.Sure || !text.Any(char.IsDigit), Torn = r.Torn, HasRtl = text.Any(IsRtl), HasLtr = text.Any(c => char.IsLetterOrDigit(c) && !IsRtl(c)) };
            int rtl = text.Count(IsRtl), ltr = text.Count(c => char.IsLetter(c) && !IsRtl(c)), n = text.Length;
            double step = n == 0 ? 0 : r.Width / n;
            p.Left = new double[n];
            p.Right = new double[n];
            for (int i = 0; i < n; i++)
            {
                p.Left[i] = rtl > ltr ? r.Right - (i + 1) * step : r.X + i * step;
                p.Right[i] = p.Left[i] + step;
            }
            return p;
        }

        /// <summary>a, then b, in reading order.</summary>
        public static Piece Add(Piece a, Piece b, string between) => new()
        {
            Text = a.Text + between + b.Text,
            Left = a.Left.Concat(between.Select(_ => Math.Min(a.End, b.End))).Concat(b.Left).ToArray(),
            Right = a.Right.Concat(between.Select(_ => Math.Max(a.X, b.X))).Concat(b.Right).ToArray(),
            Height = Math.Max(a.Height, b.Height), Bold = a.Bold && b.Bold, Sure = a.Sure && b.Sure, Torn = a.Torn || b.Torn, HasRtl = a.HasRtl || b.HasRtl, HasLtr = a.HasLtr || b.HasLtr, PageRow = a.PageRow,
        };
    }

    /// <summary>
    /// The pieces of a row, left to right. A print path may send a word letter by letter: what touches is one piece, the
    /// parts of a number in the order of their places, Arabic ones from right to left. Digits a blank apart stay in one piece
    /// too («1 234,50»).
    /// </summary>
    static List<Piece> Join(List<TextRun> runs, Func<string, string>? repair, Dictionary<TextRun, int> from)
    {
        var all = new List<Piece>(runs.Count);
        foreach (var r in runs)
        {
            string t = Parted(Fold(repair == null ? r.Text : repair(r.Text)));
            if (t.Length > 400) t = t.Substring(0, 400); // no receipt has such a piece: garbage
            all.Add(Piece.Of(r, t, from.TryGetValue(r, out int pr) ? pr : 0));
        }
        if (all.Count < 2) return all;
        // Numbers and Latin first, then what touches an Arabic piece.
        foreach (bool arabic in new[] { false, true })
            for (int i = 0; i + 1 < all.Count;)
            {
                Piece a = all[i], b = all[i + 1];
                double gap = b.X - a.End, h = Math.Min(a.Height, b.Height);
                bool touch = gap < 0.13 * h && gap > -0.35 * h && Math.Max(a.Height, b.Height) < 1.6 * h && a.Text.Length > 0 && b.Text.Length > 0;
                bool digits = gap >= 0.13 * h && gap < 0.5 * h && a.Text.Length is > 0 and <= 7 && a.Text.Length > 0 && char.IsDigit(a.Text[a.Text.Length - 1]) && b.Text.Length >= 3 && b.Text.Take(3).All(char.IsDigit);
                bool mixed = a.HasRtl || b.HasRtl;
                if (!(mixed ? arabic && touch : touch || digits)) { i++; continue; }
                all[i] = mixed ? Piece.Add(b, a, "") : Piece.Add(a, b, touch ? "" : " ");
                all.RemoveAt(i + 1);
            }
        return all;
    }

    static readonly Regex DateThenTimeRx = new(@"(?<![\d/.\-])(\d{1,2}[/\-.]\d{1,2}[/\-.](?:20\d{2}|\d{2}))(?=(?:[01]?\d|2[0-3]):[0-5]\d)", RegexOptions.Compiled);
    static readonly Regex TimeThenDateRx = new(@"(?<![\d:])((?:[01]?\d|2[0-3]):[0-5]\d(?::[0-5]\d)?)(?=20\d{2}[/\-]\d{1,2}[/\-]\d{1,2}(?!\d)|\d{2}[/\-]\d{1,2}[/\-]20\d{2}(?!\d)|\d{2}[/\-]\d{2}[/\-]\d{2}(?!\d))", RegexOptions.Compiled);
    static readonly Regex TwoAmountsRx = new(@"(?<![\d.,٫/:\-])(\d{1,4}([.,٫])\d{3})(?:\2(?=\d{1,2}\2)|(?=\d))(\d{1,4}\2\d{3})(?![\d.,٫/:\-])", RegexOptions.Compiled);
    static readonly Regex TwoShortAmountsRx = new(@"(?<![\d.,٫/:\-])(\d{1,4}([.,٫])\d{2})(\d{2,4}\2\d{2})(?![\d.,٫/:\-])", RegexOptions.Compiled);
    static readonly Regex DotLeaderRx = new(@"(?<=\p{L}{4}\.)(?=\d+(?:,\d{3})*[.,]\d{2,3}(?!\d))", RegexOptions.Compiled);

    /// <summary>What a narrow paper sets without a blank: «29/04/2613:15», «16:02:522026/03/23», «TOTAL.7.400».</summary>
    static string Parted(string s)
    {
        // «4.60013.800», «6.750.3.375»: two amounts of neighbouring columns.
        if (s.Length > 7) s = TwoShortAmountsRx.Replace(TwoAmountsRx.Replace(s, "$1 $3"), "$1 $3");
        if (s.IndexOf(':') > 0) s = TimeThenDateRx.Replace(DateThenTimeRx.Replace(s, "$1 "), "$1 ");
        return s.IndexOf('.') > 0 ? DotLeaderRx.Replace(s, " ") : s;
    }

    static bool IsRtl(char c) => (c >= '\u0590' && c <= '\u08FF') || (c >= '\uFB1D' && c <= '\uFEFC');

    /// <summary>One comparable form for every alphabet: Latin digits, plain Latin letters, base Arabic letters. Case kept.</summary>
    public static string Fold(string s)
    {
        s = TextNormalizer.Normalize(s, lower: false);
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < 0x80) { sb.Append(c < ' ' ? ' ' : c); continue; }
            if (char.IsDigit(c)) { int d = CharUnicodeInfo.GetDecimalDigitValue(c); if (d >= 0) { sb.Append((char)('0' + d)); continue; } }
            switch (c)
            {
                case 'ی': case 'ې': case 'ے': case 'ێ': sb.Append('ي'); continue;
                case 'ک': case 'ڪ': sb.Append('ك'); continue;
                case 'ە': case 'ہ': case 'ۂ': case 'ۃ': case 'ھ': case 'ۀ': sb.Append('ه'); continue;
                case 'ڵ': sb.Append('ل'); continue;
                case 'ڕ': sb.Append('ر'); continue;
                case 'ۆ': case 'ۇ': case 'ؤ': sb.Append('و'); continue;
                case 'ß': sb.Append("ss"); continue;
                case 'ı': sb.Append('i'); continue;
                case 'ø': sb.Append('o'); continue;
                case 'Ø': sb.Append('O'); continue;
                case 'ł': sb.Append('l'); continue;
                // Vietnam's dong stands alone after its number.
                case 'đ': case 'Đ': sb.Append(i > 0 && char.IsLetter(s[i - 1]) || i + 1 < s.Length && char.IsLetter(s[i + 1]) ? c == 'đ' ? "d" : "D" : " vnd"); continue;
                case '円': sb.Append(" jpy "); continue;
                case '원': sb.Append(i > 0 && char.IsLetter(s[i - 1]) || i + 1 < s.Length && char.IsLetter(s[i + 1]) ? "원" : " krw "); continue;
                case '元': sb.Append(i > 0 && char.IsLetter(s[i - 1]) || i + 1 < s.Length && char.IsLetter(s[i + 1]) ? "元" : " cny "); continue;
                case 'æ': sb.Append("ae"); continue;
                case 'œ': sb.Append("oe"); continue;
                case 'ё': sb.Append('е'); continue;
                case 'Ё': sb.Append('Е'); continue;
                case '−': case '–': case '—': case '‐': case '‑': sb.Append('-'); continue;
                case '’': case '‘': case 'ʼ': case 'ʻ': case '´': case '`': sb.Append('\''); continue;
                case '×': case '✕': case '✖': sb.Append('x'); continue;
                case '。': sb.Append('.'); continue;
                case '°': case 'º': case 'ª': sb.Append('o'); continue;
                case '\u200C': case '\u200D': case '\uFEFF': case '\u200B': continue; // zero-width joiners split no word
            }
            if (char.IsWhiteSpace(c)) { sb.Append(' '); continue; }
            if ((c >= 0xC0 && c < 0x250) || (c >= 0x1E00 && c <= 0x1EFF))
            {
                string d = c.ToString().Normalize(NormalizationForm.FormD);
                sb.Append(d[0] == 'ı' ? 'i' : d[0]);
                continue;
            }
            if (c >= 0x300 && c <= 0x36F) continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>A word as the lexicon keeps it: lower case, without the Arabic article.</summary>
    public static string Canon(string w)
    {
        w = w.ToLowerInvariant();
        if (w.Length > 0 && w[0] >= '\u0600' && w[0] <= '\u06FF')
        {
            if (w.Length >= 6 && (w.StartsWith("وال", StringComparison.Ordinal) || w.StartsWith("بال", StringComparison.Ordinal))) return w.Substring(3);
            if (w.Length >= 5 && w.StartsWith("ال", StringComparison.Ordinal)) return w.Substring(2);
        }
        return w;
    }

    public static bool IsWordChar(char c)
    {
        if (c < 0x80) return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        if (char.IsLetter(c)) return true;
        var k = CharUnicodeInfo.GetUnicodeCategory(c);
        return k == UnicodeCategory.NonSpacingMark || k == UnicodeCategory.SpacingCombiningMark;
    }

    const string Signs = "$€£¥₩₹₺₽₫₦₱₪฿৳₴₸₾₵₡₲₭₮₼";
    static readonly string[] SignNames = "usd|eur|gbp|jpy|krw|inr|try|rub|vnd|ngn|php|ils|thb|bdt|uah|kzt|gel|ghs|crc|pyg|lak|mnt|azn".Split('|');

    static readonly Regex DateRx = new(@"^(\d{1,4})([-/.])(\d{1,2}|[A-Za-z]{3,9})\2(\d{1,4})", RegexOptions.Compiled);
    static readonly Regex TimeRx = new(@"^\d{1,2}:\d{2}(?::\d{2})?(?:\.\d+)?", RegexOptions.Compiled);
    /// <summary>A number with its separators. A space or an apostrophe separates only groups of exactly 3 digits.</summary>
    static readonly Regex NumberRx = new(@"^(?:\d{1,3}(?:[ ']\d{3})+(?!\d)(?:[.,]\d{1,3}(?!\d))?|\d+(?:[.,٬]\d+)*)", RegexOptions.Compiled);
    static readonly Regex CodeRx = new(@"^[A-Za-z0-9][A-Za-z0-9\-/_.\\]*", RegexOptions.Compiled);

    static readonly HashSet<string> Units = new(StringComparer.Ordinal)
    {
        "kg", "kgs", "g", "gm", "gr", "gms", "mg", "l", "lt", "ltr", "ml", "cl", "cm", "mm", "m", "oz", "lb", "lbs", "w", "v", "kw", "inch", "ft",
        "كغ", "كغم", "كجم", "غم", "مل", "لتر", "سم", "مم", "ملم", "كيلو", "غرام", "جرام", "كلغ",
    };

    /// <summary>A day, a month or a year («001-01-5022» is a code).</summary>
    static bool Day(string s) => s.Length <= 2 || s.Length == 4 && s[0] is '1' or '2' && string.CompareOrdinal(s, "1300") >= 0 && string.CompareOrdinal(s, "2700") < 0;

    static void Cut(Piece piece, TextRow row)
    {
        string s = piece.Text;
        int i = 0;
        // The brackets that hold words, as places in the text.
        var remarks = new List<(int from, int to)>();
        for (int a = s.IndexOf('('); a >= 0; a = s.IndexOf('(', a + 1))
            if (s.IndexOf(')', a) is var z && z > a && s.Substring(a, z - a).Any(char.IsLetter)) remarks.Add((a, z));
        Token Add(TokenKind kind, int a, int b, string? text = null)
        {
            double x = double.MaxValue, right = double.MinValue;
            for (int k = a; k < b; k++) { x = Math.Min(x, piece.Left[k]); right = Math.Max(right, piece.Right[k]); }
            var t = new Token { Kind = kind, Text = text ?? s.Substring(a, b - a), Row = row.Index, PageRow = piece.PageRow, X = x, Right = right, Height = piece.Height, Bold = piece.Bold, Sure = piece.Sure, Torn = piece.Torn };
            if (kind == TokenKind.Word) t.Canon = Canon(t.Text);
            t.Remark = remarks.Any(r => r.from < a && a < r.to);
            row.Tokens.Add(t);
            return t;
        }
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '#' || c == '№') { Add(TokenKind.Mark, i, i + 1, "#"); i++; continue; }
            if (c >= 0x80 || c == '$')
            {
                int sign = Signs.IndexOf(c);
                if (sign >= 0)
                {
                    Add(TokenKind.Word, i, i + 1, SignNames[sign]).Canon = SignNames[sign];
                    if (i + 1 < s.Length && char.IsDigit(s[i + 1])) row.Tokens[row.Tokens.Count - 1].Currency = true;
                    i++;
                    continue;
                }
            }
            if (c < 0x80 && char.IsLetterOrDigit(c) && (i == 0 || !IsWordChar(s[i - 1]) && !char.IsDigit(s[i - 1]) && s[i - 1] != '.' && s[i - 1] != ',') && Code(s, i) is var n0 && n0 > 0)
            { Add(TokenKind.Code, i, i + n0); i += n0; continue; }
            // «so'm»: Uzbekistan's money.
            if (c is 's' or 'S' && i + 3 < s.Length && s[i + 2] == '\'' && s[i + 1] is 'o' or 'O' && s[i + 3] is 'm' or 'M' && (i + 4 >= s.Length || !IsWordChar(s[i + 4])) && (i == 0 || !IsWordChar(s[i - 1])))
            { Add(TokenKind.Word, i, i + 4, "uzs"); i += 4; continue; }
            if (IsWordChar(c))
            {
                int b = i;
                while (b < s.Length && IsWordChar(s[b])) b++;
                if (b == i + 1 && Dotted(s, i) is var (end, joined) && end > b)
                {
                    // «د.ا», «L.E.», «T.V.A.» are one word. Its digits may be glued («د.ا5.000»).
                    Add(TokenKind.Word, i, end, joined).Canon = joined.ToLowerInvariant();
                    if (end < s.Length && char.IsDigit(s[end])) row.Tokens[row.Tokens.Count - 1].Currency = true;
                    i = end;
                    continue;
                }
                if (c == 'T' && b == i + 1 && TimeRx.IsMatch(s.Substring(b, Math.Min(10, s.Length - b)))) { i = b; continue; } // «2026-12-25T12:07»
                bool digitNext = b < s.Length && s[b] >= '0' && s[b] <= '9';
                bool dashDigit = b + 1 < s.Length && (s[b] == '-' || s[b] == '/') && char.IsDigit(s[b + 1]);
                // «INV-2291», «A12», «CS00031663» are one code; «RM80.90», «x2», «رقم12» are a word beside a number.
                if ((digitNext || dashDigit) && c < 0x80 && !NumberWord(s.Substring(i, b - i)) && !MoneyAt(s, b, s.Substring(i, b - i)))
                {
                    var m = CodeRx.Match(s.Substring(i));
                    int e = i + m.Value.TrimEnd('.', '-', '/', '_', '\\').Length;
                    if (e > b) { Add(TokenKind.Code, i, e); i = e; continue; }
                }
                foreach (var (a2, b2) in Camel(s, i, b)) Add(TokenKind.Word, a2, b2);
                if (digitNext) row.Tokens[row.Tokens.Count - 1].Currency = true; // glued to the number after it
                i = b;
                continue;
            }
            if (c >= '0' && c <= '9')
            {
                string rest = s.Substring(i, Math.Min(60, s.Length - i));
                var time = TimeRx.Match(rest);
                if (time.Success) { Add(TokenKind.Time, i, i + time.Length); i += time.Length; continue; }
                var date = DateRx.Match(rest);
                if (date.Success && Day(date.Groups[1].Value) && Day(date.Groups[4].Value) && (date.Groups[2].Value != "." || date.Groups[1].Length == 4 || date.Groups[4].Length == 4 || (date.Groups[1].Length <= 2 && date.Groups[4].Length == 2 && date.Groups[3].Length == 2))
                    && !(date.Length < rest.Length && char.IsDigit(rest[date.Length])))
                { Add(TokenKind.Date, i, i + date.Length); i += date.Length; continue; }
                var n = NumberRx.Match(rest);
                int e = i + n.Length;
                char next = e < s.Length ? s[e] : ' ';
                // «12/480», «9034915A», «0001-000123»: a code, unless it is a factor, a currency or a tax letter after an amount.
                if ((next == '-' || next == '/' || next == '_') && e + 1 < s.Length && char.IsLetterOrDigit(s[e + 1]) && !(n.Value.IndexOfAny(Seps) > 0 && !char.IsDigit(s[e + 1])) && !(n.Value.IndexOfAny(Seps) > 0 && next != '-'))
                {
                    var m = CodeRx.Match(rest);
                    int ce = i + m.Value.TrimEnd('.', '-', '/', '_', '\\').Length;
                    if (ce > e) { Add(TokenKind.Code, i, ce); i = ce; continue; }
                }
                if (next == '%' || (next == ' ' && e + 1 < s.Length && s[e + 1] == '%')) { Add(TokenKind.Percent, i, e); i = next == '%' ? e + 1 : e + 2; continue; }
                if ((i > 0 && s[i - 1] == '%') || (i > 1 && s[i - 1] == ' ' && s[i - 2] == '%' && (i < 3 || !char.IsDigit(s[i - 3])))) { Add(TokenKind.Percent, i, e); i = e; continue; }
                string tail = "";
                if (IsWordChar(next)) { int w = e; while (w < s.Length && IsWordChar(s[w])) w++; tail = s.Substring(e, w - e); if (w < s.Length && char.IsDigit(s[w]) && tail.ToLowerInvariant() != "x") tail += "9"; }
                bool dec = n.Value.IndexOfAny(Seps) > 0;
                if (tail.Length > 0 && !dec && tail.ToLowerInvariant() != "x" && tail[0] < 0x80 && !Lexicon.IsCurrency(tail) && !Units.Contains(tail.ToLowerInvariant()))
                {
                    var m = CodeRx.Match(rest);
                    if (m.Length > n.Length) { int ce = i + m.Value.TrimEnd('.', '-', '/', '_', '\\').Length; Add(TokenKind.Code, i, ce); i = ce; continue; }
                }
                var t = Add(TokenKind.Number, i, e);
                t.Hash = i > 0 && s[i - 1] == '#';
                t.Unit = tail.Length > 0 && Units.Contains(tail.ToLowerInvariant());
                // «5.00JD», «80.91SR», «7.90 T»: a currency, or a tax letter after decimals.
                t.Coins = Lexicon.CurrencyDecimals(tail);
                t.Currency = t.Coins >= 0 || (dec && tail.Length is 1 or 2 && !t.Unit && tail.ToLowerInvariant() != "x");
                t.Factor = next == '*' && e + 1 < s.Length && char.IsDigit(s[e + 1]) || next == 'x' || next == 'X' || (i > 0 && (s[i - 1] == '*' && i > 1 && char.IsDigit(s[i - 2]) || s[i - 1] == '@' || ((s[i - 1] == 'x' || s[i - 1] == 'X') && (i < 2 || !IsWordChar(s[i - 2])))));
                t.Spaced = n.Value.IndexOf(' ') > 0;
                t.Negative = Minus(s, i, e);
                i = e;
                continue;
            }
            // «.01», «RM .90»: an amount printed without its zero (never the end of «No.12» or «3.x.50»).
            if (c == '.' && i + 2 < s.Length && char.IsDigit(s[i + 1]) && char.IsDigit(s[i + 2]) && (i == 0 || !char.IsLetterOrDigit(s[i - 1]) && s[i - 1] != '.' || Lexicon.IsCurrency(LastWord(s, i))))
            {
                int e = i + 1;
                while (e < s.Length && char.IsDigit(s[e])) e++;
                // «Rs.116», «Rp.50»: the dot ends the currency's short name.
                bool name = i > 0 && IsWordChar(s[i - 1]) && LastWord(s, i).ToLowerInvariant() is var cur && (cur is "rs" or "rp" or "tk" or "dh" or "dhs" or "fr" or "kr" or "bs" || Lexicon.CurrencyDecimals(cur) != e - i - 1);
                if (!name && e - i <= 4 && (e >= s.Length || s[e] != '.' && s[e] != ','))
                {
                    var t = Add(TokenKind.Number, i, e, "0" + s.Substring(i, e - i));
                    t.Negative = Minus(s, i, e);
                    i = e;
                    continue;
                }
            }
            i++;
        }
    }

    public static readonly char[] Seps = { '.', ',', '٬' };

    static readonly Regex ChunkRx = new(@"\G[A-Za-z0-9]+(?:[-/_\\.][A-Za-z0-9]+)*", RegexOptions.Compiled);
    static readonly Regex FactorRx = new(@"^(?:\d+[xX]|[xX]\d{1,3}|\d+(?:[.,]\d+)?[xX]\d+(?:[.,]\d+)?)$", RegexOptions.Compiled);
    /// <summary>An amount with letters glued to it: «RM5.00», «16.850K.D», «Rs.116».</summary>
    static readonly Regex AmountRx = new(@"^((?:[A-Za-z]{1,3}\.){0,3}[A-Za-z]{0,5})(\d[\d.,]*?)((?:[A-Za-z]\.){0,3}[A-Za-z]{0,5})$", RegexOptions.Compiled);

    /// <summary>
    /// The length of the code that starts at i («INV-2291», «LE95P0E9», «5X27BST0»), 0 when it is a word, a number, an amount
    /// with a currency or a tax letter («RM5.00», «80.91SR»), a weight («1.5L») or a factor («2x5.00»).
    /// </summary>
    static int Code(string s, int i)
    {
        var m = ChunkRx.Match(s, i);
        string chunk = m.Value;
        if (chunk.Length > 45 || !chunk.Any(char.IsDigit) || !chunk.Any(char.IsLetter) || FactorRx.IsMatch(chunk)) return 0;
        if (chunk[0] == 'T' && TimeRx.IsMatch(s.Substring(i + 1, Math.Min(10, s.Length - i - 1))) || DateRx.IsMatch(chunk)) return 0;
        // «82.075-R.O», «5.000-JD»: an amount with its minus behind it.
        if (chunk.IndexOf('-') is var m0 && m0 > 0 && GluedMoneyRx.IsMatch(chunk.Substring(0, m0)) && Lexicon.IsCurrency(chunk.Substring(m0 + 1).Replace(".", ""))) return 0;
        int end = i + chunk.Length;
        if (end < s.Length && (IsWordChar(s[end]) || s[end] == ',' && end + 1 < s.Length && char.IsDigit(s[end + 1]))) return 0;
        var a = AmountRx.Match(chunk);
        if (a.Success)
        {
            string before = a.Groups[1].Value.Replace(".", ""), number = a.Groups[2].Value, after = a.Groups[3].Value.Replace(".", "");
            bool dotted = a.Groups[1].Value.EndsWith(".", StringComparison.Ordinal);
            bool dec = number.IndexOfAny(Seps) > 0, zero = number[0] == '0' && number.Length > 1 && char.IsDigit(number[1]);
            if (NumberWord(before)) return 0;
            if (dec && !zero && after.Length <= 3) return 0;
            if (!dec && !zero && before.Length == 0 && (Lexicon.IsCurrency(after) || Units.Contains(after.ToLowerInvariant()))) return 0;
            if (!dec && !zero && after.Length == 0 && Lexicon.CurrencyDecimals(before) is var d && d >= 0 && number.Length <= (d == 0 || dotted ? 9 : 3)) return 0;
        }
        // Words with a number between dots or slashes («S.No.1», «Qty/2») are no code.
        if (chunk.Split('.', '/').Length > 1 && chunk.Split('.', '/').Count(x => x.Any(char.IsDigit)) * 2 < chunk.Split('.', '/').Length) return 0;
        return chunk.Length;
    }

    /// <summary>«No0012», «Nr12»: the word and its number («№0012» folds to it).</summary>
    static bool NumberWord(string w) => w is "No" or "NO" or "no" or "Nr" or "NR" or "Num" or "NUM" or "Nro" or "NRO";

    static readonly Regex GluedMoneyRx = new(@"^\d{1,3}(?:[.,]\d{3})*[.,]\d{2,3}$", RegexOptions.Compiled);

    /// <summary>The digits at b are an amount after a currency or a label glued to it, not the rest of a code.</summary>
    static bool MoneyAt(string s, int b, string word)
    {
        if (b >= s.Length || !char.IsDigit(s[b])) return false;
        if (word is "x" or "X") return true;
        var m = NumberRx.Match(s.Substring(b, Math.Min(40, s.Length - b)));
        int e = b + m.Length, dec = Lexicon.CurrencyDecimals(word);
        // «RM5.00», «TL50», «RP15000» are money; «SR0012345», «KD1001», «R000110133» are codes.
        if (dec >= 0) return m.Value.IndexOfAny(Seps) > 0 || (m.Value[0] != '0' && m.Length <= (dec == 0 ? 9 : 3)) || m.Value == "0";
        return GluedMoneyRx.IsMatch(m.Value) && (e >= s.Length || !IsWordChar(s[e]) && s[e] != '-');
    }

    /// <summary>Single letters parted by dots, from a: where they end, and the letters.</summary>
    static (int end, string joined) Dotted(string s, int a)
    {
        var sb = new StringBuilder().Append(s[a]);
        int i = a + 1;
        while (i + 1 < s.Length && s[i] == '.' && char.IsLetter(s[i + 1]) && (i + 2 >= s.Length || !IsWordChar(s[i + 2]))) { sb.Append(s[i + 1]); i += 2; }
        if (sb.Length > 1 && i < s.Length && s[i] == '.') i++;
        string joined = sb.ToString();
        // «أ.د» for «د.أ»: turned round by the print path.
        if (joined.Length == 2 && !Lexicon.IsCurrency(joined) && Lexicon.IsCurrency(new string(new[] { joined[1], joined[0] }))) joined = new string(new[] { joined[1], joined[0] });
        return (i, joined);
    }

    /// <summary>«GrandTotal» is two words; «TOTAL» and «Total» are one.</summary>
    static IEnumerable<(int, int)> Camel(string s, int a, int b)
    {
        int start = a;
        for (int i = a + 1; i < b; i++)
            if (s[i] >= 'A' && s[i] <= 'Z' && s[i - 1] >= 'a' && s[i - 1] <= 'z') { yield return (start, i); start = i; }
        yield return (start, b);
    }

    /// <summary>«-3.000», «- 3.000», «3.000-», «(3.000)», «RM-3.00»: negative. A run of leader dashes is not a minus.</summary>
    static bool Minus(string s, int a, int e)
    {
        char At(int i) => i >= 0 && i < s.Length ? s[i] : ' ';
        int p = a - 1;
        while (p >= 0 && (s[p] == ' ' || s[p] == '$' || s[p] == '€' || s[p] == '£' || s[p] == '₹')) p--;
        if (At(p) == '-' && At(p - 1) != '-' && !(At(p - 1) == ' ' && At(p - 2) == '-') && !char.IsLetterOrDigit(At(p - 1))
            && !(p > 1 && p < a - 1 && At(p - 1) == ' ' && (IsWordChar(At(p - 2)) || "%)]#.*".IndexOf(At(p - 2)) >= 0))) return true; // «Total - 5.00», «Tax 5% - 0.56»: a leader
        if (At(a - 1) == '-' && IsWordChar(At(a - 2))) return Lexicon.IsCurrency(LastWord(s, a - 1));
        if (At(e) == '-' && IsWordChar(At(e + 1)) && s.Substring(e + 1).Split(' ')[0].Replace(".", "") is var after && Lexicon.IsCurrency(after)) return true;
        if (At(e) == '-' && At(e + 1) != '-' && !char.IsLetterOrDigit(At(e + 1)) && !(At(e + 1) == ' ' && At(e + 2) == '-')) return true;
        // In an Arabic line the brackets come out turned: «)132.00(».
        return (At(a - 1) == '(' && At(e) == ')' || At(a - 1) == ')' && At(e) == '(') && s.IndexOfAny(Seps, a, e - a) > 0;
    }

    static string LastWord(string s, int end)
    {
        int a = end;
        while (a > 0 && IsWordChar(s[a - 1])) a--;
        return s.Substring(a, end - a);
    }

    /// <summary>What only the neighbours tell: a currency or a unit standing apart, «2 x 5.00», «12 31 00».</summary>
    static void Neighbours(TextRow row)
    {
        var t = row.Tokens;
        for (int i = 0; i < t.Count; i++)
        {
            if (t[i].Kind != TokenKind.Number) continue;
            if (i > 0 && t[i - 1].Kind == TokenKind.Mark) t[i].Hash = true;
            if (i > 0 && t[i - 1].Kind == TokenKind.Word)
            {
                if (t[i - 1].Currency || Lexicon.IsCurrency(t[i - 1].Text)) t[i].Currency = true;
                if (t[i - 1].Canon == "x") t[i].Factor = true;
            }
            if (i + 1 < t.Count && t[i + 1].Kind == TokenKind.Word)
            {
                // «(QTY 4)  RM 41.45»: a currency right before another number is that number's.
                bool next = i + 2 < t.Count && t[i + 2].Kind == TokenKind.Number && Gap(t[i + 1], t[i + 2]) <= Gap(t[i], t[i + 1]) + 0.01;
                if (!next && Lexicon.IsCurrency(t[i + 1].Text) && Gap(t[i], t[i + 1]) < 3 * t[i].Height)
                {
                    // «500 جم» is grams in an item's name, «61.00 جم» Egyptian pounds.
                    if (t[i + 1].Canon == "جم" && t[i].Text.IndexOfAny(Seps) < 0 && i + 2 < t.Count) t[i].Unit = true; else t[i].Currency = true;
                }
                if (t[i + 1].Canon == "x") t[i].Factor = true;
                if (Units.Contains(t[i + 1].Canon) && t[i + 1].Canon.Length > 1 && t[i + 1].X - t[i].Right < 2 * t[i].Height) t[i].Unit = true;
            }
        }
    }

    public static double Gap(Token a, Token b) => Math.Max(b.X - a.Right, a.X - b.Right);

    static readonly Regex Digits = new(@"[A-Za-z]*\d[\w.,:/\-٬']*", RegexOptions.Compiled);

    /// <summary>
    /// The row without its numbers, codes, dates and times. With letters: its words. Without (a driver that turned every
    /// letter into '?' or '.'): its shape, each number a '9'.
    /// </summary>
    public static string StaticKey(string folded)
    {
        string s = Digits.Replace(folded, "9").ToLowerInvariant();
        var words = new StringBuilder();
        int letters = 0;
        foreach (char c in s)
        {
            if (IsWordChar(c)) { words.Append(c); letters++; }
            else if (words.Length > 0 && words[words.Length - 1] != ' ') words.Append(' ');
        }
        string key = letters >= 2 ? words.ToString().Trim() : string.Join(" ", s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        if (letters >= 2)
        {
            var kept = key.Split(' ').Where(w => !Lexicon.IsCurrency(w) && w != "am" && w != "pm" && w != "ص" && w != "م").ToArray();
            key = kept.Length > 0 ? string.Join(" ", kept) : key;
        }
        return key.Length > 60 ? key.Substring(0, 60) : key;
    }
}
