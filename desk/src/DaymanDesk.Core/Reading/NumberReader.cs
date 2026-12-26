using System.Globalization;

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
    public LearnedNumber? Learned;

    /// <summary>
    /// The one form of a printed number, whatever found it: no blanks, no label glued to it by a mark or in another script
    /// («#1701», «wydr.007010», «رقم4755»). Latin letters glued without a mark are its own («HD006796», «INV-0283»).
    /// </summary>
    public static string Normal(string text)
    {
        string s = text.Replace(" ", "").TrimEnd('.', ':', '#', '-', '/', '_', '\\');
        int cut = 0;
        for (int i = 0; i < s.Length && !char.IsDigit(s[i]); i++) if (s[i] is '.' or ':' or '#' || s[i] >= 0x80) cut = i + 1;
        return cut < s.Length ? s.Substring(cut) : s;
    }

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
    /// <summary>The papers of this printer always carry a number, and this one does not.</summary>
    public bool Missing;
}

/// <summary>Finds the invoice number: by its label, by a code that repeats it, by what grew since the last papers, or makes one.</summary>
internal static class NumberReader
{
    /// <summary>The largest step between two sales of one till that still counts as growing.</summary>
    const long MaxStep = 50;

    public static NumberFound Read(Sheet s, ReaderMemory memory, CodeFacts codes, string content, TotalFound total, DayFound day)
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
            if (c != null) return Found(c, (s.Exact || c.Token.Sure || Expected(c, memory) || c.Twice) && !(c.Learned is { Changed: 0, Same: >= 1 }), "the place the shop showed");
        }

        // By its label.
        var labelled = all.Where(c => c.Rank >= 1.5).OrderByDescending(c => c.Rank).ThenByDescending(c => c.Learned?.Changed > 0).ToList();
        foreach (var c in labelled)
        {
            // «Transaction», «serial»: a machine's own number may be so called. It counts once it was seen to change.
            if (c.Rank < 2 && !(c.Learned is { Same: 0, Changed: >= 1 })) continue;
            bool rival = labelled.Any(x => x != c && x.Rank == c.Rank && x.Text != c.Text && !(c.Learned?.Changed > 0 && !(x.Learned?.Changed > 0)));
            bool stuck = c.Learned is { Changed: 0 } l && NumberCandidate.Normal(l.Last) == c.Text;
            bool read = s.Exact || c.Token.Sure || c.Twice || Expected(c, memory);
            return Found(c, !rival && !stuck && read, rival ? "two numbers with the same label" : stuck ? "the number of the last sale" : read ? "label" : "label, read by OCR once");
        }

        // No label: the number that grew by small steps over the last papers, at one place.
        // One or two digits may be anything (a count, a table). A balance of points grows too, by leaps: two of them are no series yet. A place known well also gives the number of a reprint.
        var grown = all.Where(c => c.Rank > -1 && c.Text.Count(char.IsDigit) >= 3 && c.Learned is { Same: 0, Grew: >= 1 } l
                && (l.Grew >= 3 ? c.Text != l.Last || memory.Seen.Any(p => p.No == c.Text) : NumberCandidate.Growth(l.Last, c.Text) is { } g && g > 0 && (g <= 3 && l.Step <= 3 || g <= MaxStep && l.Grew >= 2) || memory.Seen.Any(p => p.No == c.Text && !p.Made)))
            .OrderByDescending(c => c.Twice).ThenByDescending(c => c.Text.Count(char.IsDigit)).ThenByDescending(c => c.Learned!.Grew).ToList();
        if (grown.Count > 0) return Found(grown[0], s.Exact || grown[0].Token.Sure || Expected(grown[0], memory) || grown[0].Twice, "grows from paper to paper");

        // A barcode or a tax code that is also printed.
        if (!all.Any(c => c.Order) && all.Where(c => c.Rank > -1 && c.Coded).OrderByDescending(c => c.Rank).FirstOrDefault() is { } coded) return Found(coded, true, "printed and in a code");
        // On a picture its label may be misread: a number that nothing explains may be the invoice's, so none is made with certainty.
        bool unread = !s.Exact && all.Any(c => c.Rank > -1 && c.Text.Count(char.IsDigit) >= 3);
        return Made(content, unread ? "a number whose label was not read" : "no number printed", s, total, day, memory.Numbered >= 3 || taught != null, unread);
    }

    static NumberFound Found(NumberCandidate c, bool certain, string why) => new() { No = Cut(c.Text), Certain = certain, Sure = c.Token.Sure, Why = why, Row = c.Token.PageRow };

    static string Cut(string no) => no.Length <= 40 ? no : no.Substring(no.Length - 40);

    static NumberFound Made(string content, string why, Sheet s, TotalFound total, DayFound day, bool missing = false, bool unread = false) => new()
    {
        No = "M" + content, Made = true, Missing = missing, Why = why + (missing ? ", though this shop's papers have one" : ""),
        Certain = !missing && !unread && (s.Exact || total.Certain && day.HasTime),
    };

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
                var c = new NumberCandidate { Token = t };
                bool fromAbove;
                int first = k;
                (c.Rank, fromAbove) = Rank(s, i, k);
                if (c.Rank >= 2 && !fromAbove && t.Kind == TokenKind.Number)
                    for (; k + 1 < row.Tokens.Count && Continues(row.Tokens, k + 1); k++) c.Token = Joined(c.Token, row.Tokens[k + 1]);
                // «No 7» among the items is a remark. «Gift voucher 95250» under a total of 95250 is an amount.
                if (c.Rank is > 1 and < 2.5 && c.Text.Length < 3 || c.Rank is > 0 and < 3 && s.Amounts.Any(a => a.Money && a.Token != t && a.Units >= 1000 && a.Token.Text == t.Text)) c.Rank = Math.Min(c.Rank, 1);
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
                if (l.From > 0 && s.Rows[r].Tokens[l.From - 1] is { Kind: TokenKind.Word } name && name.Canon.Length > 2 && !hits.Any(h => h.From <= l.From - 1 && l.From - 1 <= h.To)) return 1;
                // «Invoice ... No»: the word before it tells which number.
                for (int i = hits.Count - 1; i >= 0; i--)
                    if (hits[i].To < l.From) return hits[i].Role is Role.InvoiceNo or Role.InvoiceWord or Role.Check ? 4 : hits[i].Role is Role.ReceiptWord or Role.ReceiptNo ? 3 : hits[i].Role is Role.Other or Role.Date ? -1 : 1;
                double t = Title(s, r);
                if (t > 0) return t;
                // «NO. 009399/SARI/01» alone on its row, or beside the date: not a street's number.
                return hits.All(h => h.Role is Role.No or Role.Date) && s.Rows[r].Tokens.Count(x => x.Kind is TokenKind.Number or TokenKind.Code) == 1
                    && s.Rows[r].Tokens.All(x => x.Kind != TokenKind.Word || x.Canon.Length <= 2 || hits.Any(h => s.Rows[r].Tokens.IndexOf(x) >= h.From && s.Rows[r].Tokens.IndexOf(x) <= h.To)) ? 2.2 : 1;
            case Role.Refund or Role.Policy or Role.Copy or Role.CustomerCopy or Role.Incl or Role.Excl or Role.None: return 0;
            default: return -1;
        }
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
