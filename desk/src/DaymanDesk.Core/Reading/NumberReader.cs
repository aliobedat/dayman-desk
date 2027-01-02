using System.Globalization;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>A number or code of the paper that may be the invoice number.</summary>
internal sealed class NumberCandidate
{
    public Token Token = null!;
    public string Text => Normal(Token.Text);
    /// <summary>What its label is worth: 4 an invoice number, 3 a receipt's, 1.6 a serial one, 0 no label, -1 another number.</summary>
    public double Rank;
    /// <summary>Its place on the paper by the static text around it: the same on every paper of the program.</summary>
    public string Key = "";
    /// <summary>Printed again elsewhere on the paper, or held by a barcode or a tax QR.</summary>
    public bool Twice;
    /// <summary>The number of an order, a table's or a counter's: a human reads it as such.</summary>
    public bool Order;
    /// <summary>A barcode or a tax QR holds it too.</summary>
    public bool Coded;
    /// <summary>«Cashier      NO 53430»: a number of its own in the next column, or the cashier's. Only what it does from paper to paper tells.</summary>
    public bool Open;
    public LearnedNumber? Learned;
    /// <summary>Too short for an invoice's under that label, on a picture.</summary>
    public bool Slight;

    /// <summary>
    /// The one form of a printed number, whatever found it: no blanks, no label glued to it by a mark or in another script
    /// («#1701», «wydr.007010», «رقم4755»). Latin letters glued without a mark are its own («HD006796», «INV-0283»).
    /// </summary>
    public static string Normal(string text)
    {
        string s = text.Replace(" ", "").TrimEnd('.', ':', '#', '-', '/', '_', '\\');
        int cut = NoRx.Match(s).Length;
        for (int i = 0; i < s.Length && !char.IsDigit(s[i]); i++) if (s[i] is '.' or ':' or '#' || s[i] >= 0x80) cut = i + 1;
        return cut < s.Length ? s.Substring(cut) : s;
    }

    /// <summary>«Order No-9-»: the label glued to its number.</summary>
    static readonly Regex NoRx = new(@"^(?:NO|No|no|NR|Nr|№)[-._/]+(?=\d)", RegexOptions.Compiled);

    /// <summary>The row its key names (LearnedNumber.Key without the place in the row).</summary>
    public static string RowOf(string key) => key.IndexOf('|') is var i && i >= 0 ? key.Substring(0, i) : key;

    /// <summary>The digits and the other letters of a number in turns: «0785/SARI/01» is 0785, /SARI/ and 01.</summary>
    static List<string> Parts(string text)
    {
        var r = new List<string>();
        for (int i = 0, a = 0; i < text.Length; i++)
            if (i + 1 == text.Length || char.IsDigit(text[i]) != char.IsDigit(text[i + 1]) || i - a >= 14) { r.Add(text.Substring(a, i + 1 - a)); a = i + 1; }
        return r;
    }

    /// <summary>How much b grew over a, null when they are not of one series: one group of digits differs, the rest is the same.</summary>
    public static long? Growth(string a, string b)
    {
        List<string> x = Parts(a), y = Parts(b);
        int at = -1;
        if (x.Count != y.Count) return null;
        for (int i = 0; i < x.Count; i++)
        {
            if (x[i] == y[i]) continue;
            if (at >= 0 || !char.IsDigit(x[i][0]) || !char.IsDigit(y[i][0])) return null;
            at = i;
        }
        return at < 0 ? 0 : long.Parse(y[at], NumberStyles.None, CultureInfo.InvariantCulture) - long.Parse(x[at], NumberStyles.None, CultureInfo.InvariantCulture);
    }
}

internal sealed class NumberFound
{
    public string? No;
    public bool Certain, Made, Sure;
    public string Why = "";
    public int Row = -1;
    /// <summary>The number as it was read, sure or not; and whether the sale goes by the program's own mark though a number may be printed.</summary>
    public string Raw = "";
    public bool Own, Unread;
    /// <summary>The number under its label that one reading alone did not make sure of, where the program's own mark went before it.</summary>
    public string? Printed;
    /// <summary>Greater than the number before it at its place: no older sale printed again.</summary>
    public bool Grows;
    /// <summary>The papers of this printer always carry a number, and this one does not.</summary>
    public bool Missing;
}

/// <summary>Finds the invoice number: by its label, by a code that repeats it, by what grew since the last papers, or makes one.</summary>
internal static class NumberReader
{
    /// <summary>The largest step between two sales of one till that still counts as growing.</summary>
    const long MaxStep = 50;

    /// <summary>Why a number under its label is not certain when only its digits are in doubt: a second reader that sees the same ones settles it.</summary>
    internal const string Once = "label, read by OCR once";

    /// <summary>
    /// A sale whose number is printed and not read for sure may go by the program's own mark of it (Ali, 30 Dec 2026). The lab
    /// measures without it too (-no-own). Known: the same sale typed by the cashier with its number is another one to the server.
    /// </summary>
    internal static bool OwnNames = true;

    public static NumberFound Read(Sheet s, ReaderMemory memory, CodeFacts codes, string content, TotalFound total, DayFound day, bool done = false)
    {
        var f = Printed(s, memory, codes, content, total, day);
        // «2452738o»: a letter that looks like a digit at the end of digits or among them is one read badly.
        if (!s.Exact && !f.Made && f.Certain && f.No is { } no && no.Count(char.IsDigit) >= 5 && no.Where(char.IsLetter).ToList() is { Count: 1 } odd && "oOlI".IndexOf(odd[0]) >= 0 && !char.IsLetter(no[0])) (f.Certain, f.Sure, f.Why) = (false, false, Once);
        if (!OwnNames) return f;
        f.Raw = f.Made ? Unnamed(s, memory, codes) : f.No + (f.Sure || s.Exact ? "!" : "");
        return Named(f, s, memory, content, total, day, done);
    }

    /// <summary>The numbers of the page that nothing explains, as they were read («!»: without doubt). A till prints the same dots again, so they read the same again, right or wrong.</summary>
    static string Unnamed(Sheet s, ReaderMemory memory, CodeFacts codes) =>
        string.Join(" ", Collect(s, codes).Where(c => (s.Exact ? c.Rank >= 0.9 : c.Rank > -1) && c.Text.Count(char.IsDigit) >= 3 && !memory.Numbers.Any(n => n.Key == c.Key && n.Changed == 0 && n.Same >= 1))
            .Select(c => c.Text + (s.Exact || c.Token.Sure ? "!" : "")).Distinct().OrderBy(t => t, StringComparer.Ordinal).Take(6));

    /// <summary>Another sale than the one before: a number of it, read without doubt on both, grew by a small step.</summary>
    static bool Later(string before, string now)
    {
        string[] a = before.Split(' '), b = now.Split(' ');
        // Random codes («4S7DYQKK», «Q10MRW9J»): half of the characters differ, which no misreading does.
        if (b.Any(y => y.Length >= 7 && y.Any(char.IsLetter) && !a.Contains(y) && a.Any(x => x.Length == y.Length && x.Any(char.IsLetter) && !b.Contains(x) && x.Zip(y, (p, q) => p == q ? 0 : 1).Sum() * 2 >= y.Length))) return true;
        return b.Any(y => y.EndsWith("!", StringComparison.Ordinal) && !a.Contains(y) && a.Any(x => x.EndsWith("!", StringComparison.Ordinal) && x.Length == y.Length && !b.Contains(x) && NumberCandidate.Growth(x.TrimEnd('!'), y.TrimEnd('!')) is > 0 and <= MaxStep));
    }

    /// <summary>
    /// One sale, one name. The same sale again (its total with its minute, or with its numbers as read) keeps the name it had. One
    /// that cannot be told from another gets none. A new one with a proven total and its own printed minute gets the program's mark
    /// when its number is in doubt. The total alone never names a sale.
    /// </summary>
    static NumberFound Named(NumberFound f, Sheet s, ReaderMemory memory, string content, TotalFound total, DayFound day, bool done)
    {
        if (!total.Certain) return f;
        bool numbered = f.Certain && !f.Made && (f.Sure || s.Exact), minute = s.Exact || day.HasTime;
        string date = day.Time?.Date.ToString("yyMMdd", CultureInfo.InvariantCulture) ?? "", raw = f.Raw;
        NumberFound Name(string no, bool made, string why, string? printed = null) => new() { Printed = printed, No = no, Certain = true, Made = made, Own = made, Sure = true, Raw = raw, Row = f.Row, Why = why };
        var same = memory.Seen.Where(p => p.Total == total.Value && p.Date == date).ToList();
        var before = same.LastOrDefault(p => raw.Length > 0 && p.Raw == raw && (s.Exact || p.Paper == content || raw.EndsWith("!", StringComparison.Ordinal) || raw.Count(char.IsDigit) >= 3) && (!f.Made || p.Paper == content || p.Made))
            ?? same.LastOrDefault(p => minute && p.Paper == content && !(numbered && p.Sure && !p.Made && p.No != f.No) && !Later(p.Raw, raw));
        if (before != null)
        {
            if (!before.Sure) return numbered ? f : Doubt("like a sale before that had none");
            // The same things on the same day: a reprint or another customer, unless the number under its label reads the same too.
            if (before.Made && !day.HasTime && !(before.Raw == raw && !f.Made && raw.Count(char.IsDigit) >= 4)) return f;
            // (Told only by numbers without a label, which may be the shop's own: the same sale again or another one, nobody knows.)
            if (before.Paper != content && before.Made && f.Made) return Doubt("like a sale before, at another time");
            return Name(before.No, before.Made, "the same sale as before");
        }
        // (Proven by the shop's series though not each digit of it is clear: the printed number is still the better name.)
        // (Unless every reader has read the paper and no two of them see the same clear digits.)
        if (f.Certain && (!f.Made || s.Exact) && !(done && !s.Exact && !f.Sure)) return f;
        if (!day.HasTime && !Alone() || f.Missing && (s.Exact || !f.Unread) || memory.TaughtNoNumber) return f;
        // The same amount as a sale of today: only a number that grew says that it is another one.
        if (!s.Exact && same.Any(p => p.Raw.Length > 0 && !Later(p.Raw, raw))) return Doubt("the same amount as a sale before, and nothing tells them apart");
        // The same amount on a paper whose day was not read, or was read when this one's was not: maybe this very sale printed again.
        if (!s.Exact && memory.Seen.Any(p => p.Total == total.Value && p.Made && p.Date.Length == 0 != (date.Length == 0))) return Doubt("the same amount as a sale before, one of them without its day");
        bool twin = same.Any(p => p.Paper == content);
        // (A picture's content is its total and its minute: without the minute the amounts of its items take part, never the total alone.)
        if (!day.HasTime) return Name("M" + PaperReader.Mark(content + "|" + string.Join("|", s.Amounts.Where(a => a.Money).Select(a => a.Units)) + "|" + raw), true, "own mark by its items: " + f.Why, f.Why == Once ? f.No : null);
        return Name("M" + content + (twin ? PaperReader.Mark(raw).Substring(0, 4) : ""), true, "own mark: " + f.Why, f.Why == Once ? f.No : null);
        // No minute was read: the mark is safe only for a sale that is like none before it, on a paper of today or of a till that prints no date.
        bool Alone() => !s.Exact && total.Best is { Word: >= 1.4 } b && b.Proofs.TryGetValue(ProofKind.Items, out var sold) && (sold.Plain || sold.Strength >= TotalReader.Enough) && s.Amounts.Where(a => a.Money && a.Units > 0 && a.Units != b.Value).Select(a => a.Units).Distinct().Count() >= 2 && (day.Printed ? !day.Old : !day.Label || f.Grows) && !memory.Seen.Any(p => p.Total == total.Value);
        NumberFound Doubt(string why) => new() { No = f.No, Made = f.Made, Own = true, Raw = raw, Row = f.Row, Why = why };
    }

    static NumberFound Printed(Sheet s, ReaderMemory memory, CodeFacts codes, string content, TotalFound total, DayFound day)
    {
        // A paper seen before has the number it was given then (its place may have been learned since).
        if (s.Exact && memory.Seen.FirstOrDefault(p => p.Paper == content) is { } seen)
            // Two sales of one day with the same things, no number and no time cannot be told from one sale printed twice.
            return new NumberFound { No = NumberCandidate.Normal(seen.No), Certain = seen.Sure && (!seen.Made || day.HasTime), Made = seen.Made, Why = "the same paper as before", Row = -1 };

        // The place the owner showed. One whose number then stayed the same on different sales was a mistake, and one that five
        // sales in a row do not have went with an old program.
        var taught = memory.Numbers.FirstOrDefault(n => n.Taught && !(n.Changed == 0 && n.Same >= 2) && n.Idle < 5);
        var all = Collect(s, codes, c => c.Key == taught?.Key);
        foreach (var c in all) c.Learned = memory.Numbers.FirstOrDefault(n => n.Key == c.Key);
        // A place whose number stayed the same on different sales is another number (a tax number, a licence).
        all.RemoveAll(c => c.Learned is { Changed: 0, Same: >= 2 });
        if (memory.TaughtNoNumber) return Made(content, "the shop says there is none", s, total, day);

        if (taught != null)
        {
            var c = all.FirstOrDefault(x => x.Key == taught.Key);
            // (A tax number's or a phone's label on it: only once it was seen to grow.)
            if (c is { Rank: -1, Order: false } && taught.Grew == 0) c = null;
            if (c != null) return Found(c, (s.Exact || (c.Token.Sure || Expected(c, memory) || c.Twice) && !Half(s, c) && !Beside(s, c) && !Shorter(c)) && !(c.Learned is { Changed: 0, Same: >= 1 }), "the place the shop showed");
        }

        // By its label.
        var labelled = all.Where(c => c.Rank >= 1.5).OrderByDescending(c => c.Rank).ThenByDescending(c => c.Learned?.Changed > 0).ToList();
        foreach (var c in labelled)
        {
            // «Transaction», «serial»: a machine's own number may be so called. It counts once it was seen to change.
            if (c.Rank < 2 && !(c.Learned is { Same: 0, Changed: >= 1 })) continue;
            bool rival = labelled.Any(x => x != c && x.Rank == c.Rank && x.Text != c.Text && !(c.Learned?.Changed > 0 && !(x.Learned?.Changed > 0)));
            bool stuck = c.Learned is { Changed: 0 } l && NumberCandidate.Normal(l.Last) == c.Text;
            bool read = s.Exact || !Leaps(c, memory) && !(c.Slight && !Expected(c, memory)) && !VagueRx.IsMatch(c.Text) && !Half(s, c) && (c.Token.Sure || c.Twice || Expected(c, memory)) && !Back(c, memory, day);
            return Found(c, !rival && !stuck && read, rival ? "two numbers with the same label" : stuck ? "the number of the last sale" : read ? "label" : Leaps(c, memory) || c.Slight || VagueRx.IsMatch(c.Text) || Half(s, c) || Back(c, memory, day) ? "label, out of its series" : Once);
        }

        // No label: the number that grew by small steps over the last papers, at one place.
        // One or two digits may be anything (a count, a table). A balance of points grows too, by leaps: two of them are no series yet. A place known well also gives the number of a reprint.
        var grown = all.Where(c => c.Rank > -1 && c.Text.Count(char.IsDigit) >= 3 && c.Learned is { Same: 0, Grew: >= 1 } l
                && (l.Grew >= 3 ? c.Text != l.Last || memory.Seen.Any(p => p.No == c.Text) : NumberCandidate.Growth(l.Last, c.Text) is { } g && g > 0 && (g <= 3 && l.Step <= 3 || g <= MaxStep && l.Grew >= 2) || memory.Seen.Any(p => p.No == c.Text && !p.Made)))
            .OrderByDescending(c => c.Twice).ThenByDescending(c => c.Text.Count(char.IsDigit)).ThenByDescending(c => c.Learned!.Grew).ToList();
        if (grown.Count > 0) return Found(grown[0], s.Exact || !VagueRx.IsMatch(grown[0].Text) && (grown[0].Token.Sure || Expected(grown[0], memory) || grown[0].Twice) && !Back(grown[0], memory, day), "grows from paper to paper");

        // A barcode or a tax code that is also printed.
        if (!all.Any(c => c.Order) && all.Where(c => c.Rank > -1 && c.Coded).OrderByDescending(c => c.Rank).FirstOrDefault() is { } coded) return Found(coded, true, "printed and in a code");
        // On a picture its label may be misread: a number that nothing explains may be the invoice's, so none is made with certainty.
        // So on any paper is a number that may be another's: it grows with the next sale, or stays and is none.
        bool unread = all.Any(c => c.Open && !(OwnNames && s.Exact) || !s.Exact && c.Rank > -1 && c.Text.Count(char.IsDigit) >= 3);
        return Made(content, unread ? "a number whose label was not read" : "no number printed", s, total, day, memory.Numbered >= 3 || taught != null, unread);
    }

    static NumberFound Found(NumberCandidate c, bool certain, string why) => new() { No = Cut(c.Text), Certain = certain, Sure = c.Token.Sure && !MixedRx.IsMatch(c.Text), Grows = c.Learned is { Grew: >= 1 } l && NumberCandidate.Growth(l.Last, c.Text) > 0, Why = why, Row = c.Token.PageRow };

    static string Cut(string no) => no.Length <= 40 ? no : no.Substring(no.Length - 40);

    static NumberFound Made(string content, string why, Sheet s, TotalFound total, DayFound day, bool missing = false, bool unread = false) => new()
    {
        No = "M" + content, Made = true, Missing = missing, Unread = unread, Why = why + (missing ? ", though this shop's papers have one" : ""),
        Certain = !missing && !unread && (s.Exact || total.Certain && day.HasTime),
    };

    /// <summary>«888958» after «88957»: a colon or a line beside a picture's number was read as one more digit.</summary>
    static bool Leaps(NumberCandidate c, ReaderMemory memory)
    {
        var before = memory.Seen.Where(p => !p.Made).Select(p => p.No).ToList();
        if (before.Count < 2 || before.Skip(before.Count - 2).Any(n => n.Length != before[before.Count - 1].Length)) return false;
        string last = before[before.Count - 1];
        return last.Length != c.Text.Length && NumberCandidate.Growth(last, c.Text) is { } g && Math.Abs(g) > 1000;
    }

    /// <summary>«رقم ٢٩٤ # Invoice ٠٨٠٧٦» is ٠٨٠٧٦٢٩٤ torn apart by a narrow blank: a piece of a number, whatever grew.</summary>
    static bool Half(Sheet s, NumberCandidate c) =>
        c.Token.Torn && s.Rows[c.Token.Row].Tokens.Any(t => t != c.Token && t.Kind == TokenKind.Number && t.Torn && t.Text.Length >= 2 && t.Text.All(char.IsDigit));

    /// <summary>«2026/07» after «2026/106»: a till's numbers do not get shorter, a picture loses a digit.</summary>
    static bool Shorter(NumberCandidate c) => c.Learned is { } l && NumberCandidate.Normal(l.Last).Count(char.IsDigit) > c.Text.Count(char.IsDigit);

    /// <summary>Digits stand right beside it, a letter's width away: «٢٠٢٦/٣ ٠٨٨» is one thing cut in two.</summary>
    static bool Beside(Sheet s, NumberCandidate c) =>
        !s.Exact && s.Rows[c.Token.Row].Tokens.Any(t => t != c.Token && !t.Right.Equals(c.Token.Right) && t.Text.Any(char.IsDigit) && Math.Max(t.X - c.Token.Right, c.Token.X - t.Right) < 0.9 * c.Token.Height);

    /// <summary>A number from before the last one, on a paper whose day was not read: an older sale printed again.</summary>
    static bool Back(NumberCandidate c, ReaderMemory memory, DayFound day) =>
        !day.Printed && c.Learned is { } l && NumberCandidate.Growth(c.Text, l.Last) is > 0 and <= 1000 && !memory.Seen.Any(p => p.No == NumberCandidate.Normal(c.Text));

    /// <summary>
    /// One more than the last number: what the next sale prints. A till that was seen to skip numbers (its own steps, five at
    /// most) may skip as many again.
    /// </summary>
    static bool Expected(NumberCandidate c, ReaderMemory memory) =>
        c.Learned != null ? NumberCandidate.Growth(c.Learned.Last, c.Text) is { } g && (g == 1 || g > 1 && c.Learned.Grew >= 4 && g <= Math.Min(5, c.Learned.Step)) : memory.Seen.LastOrDefault(p => !p.Made) is { } last && NumberCandidate.Growth(last.No, c.Text) == 1;

    // ---- The numbers of the page ----

    /// <summary>Every number that no item and no amount is. keep: one that counts wherever it stands (the owner's own).</summary>
    public static List<NumberCandidate> Collect(Sheet s, CodeFacts codes, Func<NumberCandidate, bool>? keep = null)
    {
        var r = new List<NumberCandidate>();
        var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
        string wordy = "";
        for (int i = 0; i < s.Rows.Count; i++)
        {
            var row = s.Rows[i];
            string own = row.Static, above = wordy;
            if (own.Count(char.IsLetter) >= 2) wordy = own;
            // An item's row, a total's. (A header's number may be taken for the first item: a real label tells.)
            bool item = i >= s.FirstItem && i <= s.ItemsEnd && s.FirstItem >= 0, amount = s.ByRow[i].Any(a => a.Decimals > 0 || a.Token.Text.IndexOfAny(PageText.Seps) > 0 || a.Role != Role.None);
            if (amount && keep == null) continue;
            int nth = 0;
            for (int k = 0; k < row.Tokens.Count; k++)
            {
                var t = row.Tokens[k];
                if (t.Kind is TokenKind.Date or TokenKind.Time or TokenKind.Percent || t.Kind == TokenKind.Number && t.Text.IndexOfAny(PageText.Seps) >= 0) { nth++; continue; }
                if (t.Kind is not (TokenKind.Number or TokenKind.Code)) continue;
                nth++;
                if (t.Unit || t.Factor || !t.Text.Any(char.IsDigit) || t.Text.Length > 45) continue;
                // «Receipt no 60-TAKE AWAY»: the way of the sale, printed at the number.
                if (WayRx.Match(t.Text) is { Success: true } way)
                    t = new Token { Kind = TokenKind.Number, Text = way.Groups[1].Value, Row = t.Row, PageRow = t.PageRow, X = t.X, Right = t.Right, Height = t.Height, Bold = t.Bold, Sure = t.Sure, Hash = t.Hash };
                // «Till-1», «POS 2»: the till's own name.
                if (TillRx.IsMatch(t.Text) || !s.Exact && (MonthRx.IsMatch(t.Text) || DayRx.IsMatch(t.Text))) continue;
                if (!s.Exact && t.Kind == TokenKind.Number && t.Text == "0") continue; // the label's colon, read as «٠»
                // «Sl-91131» on a picture: the small l among capitals is the I of «SI», a sales invoice.
                if (!s.Exact && t.Kind == TokenKind.Code && SmallRx.IsMatch(t.Text))
                    t = new Token { Kind = t.Kind, Text = t.Text.Replace('l', 'I'), Row = t.Row, PageRow = t.PageRow, X = t.X, Right = t.Right, Height = t.Height, Bold = t.Bold, Sure = t.Sure, Hash = t.Hash };
                var c = new NumberCandidate { Token = t };
                bool fromAbove;
                int first = k;
                (c.Rank, fromAbove) = Rank(s, i, k);
                if (c.Rank == Apart) (c.Rank, c.Open) = (c.Text.Count(char.IsDigit) >= 4 ? 0.9 : -1, c.Text.Count(char.IsDigit) >= 4);
                if (c.Rank >= 2 && !fromAbove && t.Kind == TokenKind.Number)
                    for (; k + 1 < row.Tokens.Count && Continues(row.Tokens, k + 1); k++) c.Token = Joined(c.Token, row.Tokens[k + 1]);
                // «No 7» among the items is a remark. «Gift voucher 95250» under a total of 95250 is an amount.
                if (c.Rank is > 1 and < 2.5 && c.Text.Length < 3 || c.Rank is > 0 and < 3 && s.Amounts.Any(a => a.Money && a.Token != t && a.Units >= 1000 && a.Token.Text == t.Text)) c.Rank = Math.Min(c.Rank, 1);
                // «صندوق رقم: 04» on a picture, its first word lost: one or two digits under a bare «No» are the till's or the table's.
                c.Slight = !s.Exact && c.Rank is >= 2.5 and < 4 && c.Text.Count(char.IsDigit) < 3;
                c.Order = s.Hits[i].LastOrDefault(h => h.To < first).Role == Role.Order;
                if (codes.Seller != null && Plain(c.Text) == codes.Seller || c.Rank == 3 && fromAbove && c.Text.Length >= 13 && c.Text.All(char.IsDigit)) c.Rank = -1;
                string at = fromAbove ? "^" + s.Rows[i - 1].Static + "|" + ColumnOf(s, i, first) : own.Count(char.IsLetter) >= 2 ? own + "|" + nth : own + "^" + above + "|" + nth;
                int o = ordinals.TryGetValue(at, out int n) ? n : 0;
                ordinals[at] = o + 1;
                c.Key = at + "|" + o;
                if (!(amount || item && c.Rank < 2.5) || keep?.Invoke(c) == true) r.Add(c);
                nth += k - first;
            }
        }
        // The same number again, or in a code. A number that is another one elsewhere (a tax number) is not it here either.
        foreach (var c in r)
        {
            string p = Plain(c.Text);
            if (c.Rank > -1 && r.Any(x => x.Rank == -1 && x.Text.Length >= 6 && Plain(x.Text) == p)) { c.Rank = -1; continue; }
            if (p.Length < 3) continue;
            c.Twice = r.Any(x => x != c && Plain(x.Text) == p);
            bool coded = codes.Plain.Any(x => Plain(x) == p || p.Length >= 5 && Plain(x).EndsWith(p, StringComparison.Ordinal)) || codes.Number != null && Plain(codes.Number).EndsWith(p, StringComparison.Ordinal);
            if (!coded) continue;
            c.Twice = c.Coded = true;
            if (c.Rank >= 0 && codes.Number != null) c.Rank = Math.Max(c.Rank, 3.5);
        }
        return r;
    }

    /// <summary>A date whose parts changed places («Nov-2026-22»).</summary>
    static readonly Regex MonthRx = new(@"(?:^|[-/. ])(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|0ct|nov|dec)[a-z]*[-/. ]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    /// <summary>A date with what stands beside it («22/04/202615.58»).</summary>
    static readonly Regex DayRx = new(@"^(?:\d{1,2}[-/.]\d{1,2}[-/.](?:19|20)\d\d|(?:19|20)\d\d[-/]\d{1,2}[-/]\d{1,2})", RegexOptions.Compiled);
    /// <summary>«7R0NP0AN»: digits and letters in one word, where an O and a 0 (an I and a 1) are told apart by nobody on a picture.</summary>
    static readonly Regex MixedRx = new(@"(?=[A-Za-z0-9]*[01OIl])(?:[A-Za-z]+\d+[A-Za-z]|\d+[A-Za-z]+\d|\d+[A-Za-z]*[OIl]|[A-Za-z]*[OIl]\d)", RegexOptions.Compiled);
    static readonly Regex SmallRx = new(@"^(?=[A-Zl]*[A-Z])(?=[A-Zl]*l)[A-Zl]+[-/_.#]?\d", RegexOptions.Compiled);
    /// <summary>«S1-0091» is «SI-0091» on most papers, and «07MC» a piece of a code: on a picture the program's own mark is the better name.</summary>
    static readonly Regex VagueRx = new(@"^[A-Z]{1,3}1[-/]|^\d{1,4}[A-Za-z]{1,3}$", RegexOptions.Compiled);
    static readonly Regex TillRx = new(@"^(?:TILL|POS|TERMINAL|COUNTER|REG|STATION|DESK)[-_ ]?\d{1,3}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex WayRx = new(@"^(\d+)[-/](?:TAKE(?:-?AWAY|-?OUT)?|DINE(?:-?IN)?|EAT(?:-?IN)?|DELIVERY|PICK-?UP|WALK(?:-?IN)?|TABLE|CASH|CREDIT|COPY)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// «Invoice No 0191 6086»: a number printed in groups, one blank apart. A short group before a word is that word's
    /// («Check 1234 2 guests»).
    /// </summary>
    static bool Continues(List<Token> tokens, int k)
    {
        Token a = tokens[k - 1], b = tokens[k];
        if (b.Kind != TokenKind.Number || b.Unit || b.Hash || b.Currency || b.Text.Any(c => !char.IsDigit(c) && c != ' ') || a.Text.Any(c => !char.IsDigit(c) && c != ' ')) return false;
        double letter = (b.Right - b.X) / b.Text.Length;
        if (Math.Max(b.X - a.Right, a.X - b.Right) > 1.6 * letter) return false;
        return b.Text.Length >= 3 || b.Text.Length == 2 && (k + 1 == tokens.Count || tokens[k + 1].Kind != TokenKind.Word);
    }

    static Token Joined(Token a, Token b) => new()
    {
        Kind = TokenKind.Number, Text = a.Text + b.Text, Row = a.Row, PageRow = a.PageRow, X = Math.Min(a.X, b.X), Right = Math.Max(a.Right, b.Right), Height = a.Height, Bold = a.Bold, Sure = a.Sure && b.Sure, Hash = a.Hash,
    };

    public static string Plain(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>What Worth says of a bare «No» that stands apart from another number's label on its row.</summary>
    const double Apart = 0.9;

    static (double rank, bool above) Rank(Sheet s, int r, int k)
    {
        var tokens = s.Rows[r].Tokens;
        var hits = s.Hits[r];
        Hit? label = null;
        for (int h = hits.Count - 1; h >= 0; h--) if (hits[h].To < k) { label = hits[h]; break; }
        if (label is { } l)
        {
            // Only the number's own label: no other number between, and at most one word without a meaning.
            int words = 0;
            for (int i = l.To + 1; i < k; i++)
            {
                if (!s.Exact && tokens[i] is { Kind: TokenKind.Number, Text: "0" }) continue; // the label's colon, read as «٠»
                if (tokens[i].Kind is TokenKind.Number or TokenKind.Code or TokenKind.Date or TokenKind.Time) { words = 9; break; }
                if (tokens[i].Kind == TokenKind.Word) words++;
            }
            // «Keep this receipt for 30 days» is no number.
            if (hits.Any(h => h.Role == Role.Policy)) return (0, false);
            double w = Worth(s, r, hits, l, tokens[k].Hash);
            return words <= (l.Role is Role.InvoiceNo or Role.No || w < 0 ? 1 : 0) ? (w, false) : (0, false);
        }
        if (tokens[k].Hash) return (Title(s, r) > 0 ? 3 : 1, false);
        if (hits.Count > 0 && hits[0].From > k && !tokens.Skip(k + 1).Take(hits[0].From - k - 1).Any(t => t.Kind != TokenKind.Mark))
        {
            // «10432  Invoice No»: the label after its number.
            double after = Worth(s, r, hits, hits[0], false);
            if (after >= 2.5) return (after - 0.5, false);
            // («51005352  الإيصال», and nothing else on the row: too long to be a count of anything.)
            if (after >= 2.2 && tokens[k].Text.Count(char.IsDigit) >= 5 && tokens.Count(t => t.Kind != TokenKind.Mark) == hits[0].To - hits[0].From + 2) return (2.1, false);
        }
        // The row above holds the labels.
        if (r > 0 && hits.Count == 0 && (s.Hits[r - 1].Count >= 2 || !tokens.Any(t => t.Kind == TokenKind.Word && t.Canon.Length > 1)) && s.Hits[r - 1].Count > 0 && !s.Rows[r - 1].Tokens.Any(t => t.Kind is TokenKind.Number or TokenKind.Code or TokenKind.Date)
            && s.Rows[r - 1].Top + 3.5 * s.Rows[r - 1].Height >= s.Rows[r].Top)
        {
            int c = ColumnOf(s, r, k);
            if (c >= 0) return (Worth(s, r - 1, s.Hits[r - 1], s.Hits[r - 1][c], false), true);
        }
        return (0, false);
    }

    /// <summary>The phrase of the row above that stands over this token, -1 when none does.</summary>
    static int ColumnOf(Sheet s, int r, int k)
    {
        var above = s.Rows[r - 1];
        var hits = s.Hits[r - 1];
        var t = s.Rows[r].Tokens[k];
        int best = -1;
        double dist = double.MaxValue;
        bool alone = s.Rows[r].Tokens.Count(x => x.Kind is TokenKind.Number or TokenKind.Code or TokenKind.Date or TokenKind.Time) == 1;
        for (int i = 0; i < hits.Count; i++)
        {
            var span = above.Tokens.Skip(hits[i].From).Take(hits[i].To - hits[i].From + 1).ToList();
            double l = span.Min(x => x.X), rr = span.Max(x => x.Right), d = Math.Min(Math.Min(Math.Abs(l - t.X), Math.Abs(rr - t.Right)), Math.Abs((l + rr) / 2 - t.Center));
            if (!alone && (rr + t.Height * 3 < t.X || l > t.Right + t.Height * 3) || d >= dist) continue;
            best = i;
            dist = d;
        }
        return best;
    }

    static double Worth(Sheet s, int r, List<Hit> hits, Hit l, bool hash)
    {
        switch (l.Role)
        {
            case Role.InvoiceNo: return 4;
            case Role.ReceiptNo: return 3;
            case Role.InvoiceWord: return hash ? 4 : 3;
            case Role.Check: return hash ? 4 : 2.5;
            case Role.ReceiptWord: return hash ? 3 : 2.2;
            case Role.SerialNo: return 1.6;
            case Role.No:
                // «Loyalty No 50829»: a word that is not known names another number.
                if (l.From > 0 && s.Rows[r].Tokens[l.From - 1] is { Kind: TokenKind.Word } name && name.Canon.Length > 2 && !Lexicon.IsCurrency(name.Text) && !hits.Any(h => h.From <= l.From - 1 && l.From - 1 <= h.To)) return 1;
                // «Invoice ... No»: the word before it tells which number.
                for (int i = hits.Count - 1; i >= 0; i--)
                    if (hits[i].To < l.From) return hits[i].Role is Role.InvoiceNo or Role.InvoiceWord or Role.Check ? 4 : hits[i].Role is Role.ReceiptWord or Role.ReceiptNo ? 3 : hits[i].Role is Role.Other or Role.Date ? Gap(s.Rows[r], hits[i], l) ? Apart : -1 : 1;
                double t = Title(s, r);
                if (t > 0) return t;
                // «NO. 009399/SARI/01» alone on its row, or beside the date: not a street's number.
                return hits.All(h => h.Role is Role.No or Role.Date) && s.Rows[r].Tokens.Count(x => x.Kind is TokenKind.Number or TokenKind.Code) == 1
                    && s.Rows[r].Tokens.All(x => x.Kind != TokenKind.Word || x.Canon.Length <= 2 || Lexicon.IsCurrency(x.Text) || hits.Any(h => s.Rows[r].Tokens.IndexOf(x) >= h.From && s.Rows[r].Tokens.IndexOf(x) <= h.To)) ? 2.2 : 1;
            case Role.Refund or Role.Policy or Role.Kitchen or Role.Copy or Role.CustomerCopy or Role.Incl or Role.Excl or Role.None: return 0;
            default: return -1;
        }
    }

    /// <summary>A column's white between two labels of one row, and no number of the first one's in between.</summary>
    static bool Gap(TextRow row, Hit a, Hit b)
    {
        Token x = row.Tokens[a.To], y = row.Tokens[b.From];
        return Math.Max(y.X - x.Right, x.X - y.Right) > 3 * Math.Max(x.Height, y.Height) && !row.Tokens.Skip(a.To + 1).Take(b.From - a.To - 1).Any(t => t.Kind is TokenKind.Number or TokenKind.Code or TokenKind.Word);
    }

    /// <summary>A bare «No:» right under «فاتورة ضريبية»: the invoice's number.</summary>
    static double Title(Sheet s, int r)
    {
        for (int i = r - 1; i >= 0 && i >= r - 2; i--)
        {
            if (s.Hits[i].Any(h => h.Role is Role.InvoiceWord or Role.Check)) return 3;
            if (s.Hits[i].Any(h => h.Role is Role.ReceiptWord or Role.ReceiptNo)) return 2.6;
        }
        return 0;
    }
}
