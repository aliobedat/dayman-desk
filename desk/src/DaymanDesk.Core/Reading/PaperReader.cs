using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

/// <summary>The day of a paper, and whether it is an old one.</summary>
internal sealed class DayFound
{
    /// <summary>The sale's day and, when printed near it, its time.</summary>
    public DateTime? Time;
    public bool HasTime;
    /// <summary>The sale's day is printed and it is not today.</summary>
    public bool Old;
    public bool Printed;
    /// <summary>A date's label is printed, whether the date was read or not.</summary>
    public bool Label;
    /// <summary>How many days the printed day is away from today (a PC with a wrong clock prints the same one every time).</summary>
    public int Away;
}

/// <summary>What a paper is (a sale, a refund, a report, a kitchen ticket, a pre-bill), its day, and its content as one number.</summary>
internal static class PaperReader
{
    // ---- The kind ----

    /// <summary>
    /// How many different things of a day's report the paper tells: its own words, and those a receipt may print too («gross
    /// sales», «returns», «card sales»).
    /// </summary>
    public static int Reports(Sheet s, ICollection<string> known)
    {
        int n = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int r = 0; r < s.Rows.Count; r++)
        {
            var hits = s.Hits[r];
            // «VATable Sales 535.71, Zero-Rated Sales 0.00» belong to a tax summary.
            if (hits.Any(h => h.Role is Role.Policy or Role.Tax or Role.Excl or Role.Incl) || s.Rows[r].Static is var text && (text.Contains("vat") || text.Contains("tax") || text.Contains("exempt") || text.Contains("rated")) || known.Contains(text)) continue;
            bool own = hits.Any(h => h.Role == Role.Report), sum = s.ByRow[r].Count > 0 && s.Rows[r].Tokens.Where(t => t.Kind == TokenKind.Word).Take(4).ToList() is var w
                && (hits.Any(h => h.Role == Role.Refund) || w.Any(t => t.Canon is "sales" or "مبيعات" or "ventes" or "ventas" or "vendas" or "vendite" or "satis" or "penjualan" or "umsatz" or "продажи" or "فروش"));
            if ((own || sum) && seen.Add(s.Rows[r].Static)) n++;
        }
        return n;
    }

    static readonly HashSet<string> Original = new("original|originale|originales|origine|orijinal|اصلي|اصليه|asli|asal|ursprungsbeleg|originalbeleg|исходный|исходного".Split('|'), StringComparer.Ordinal);

    /// <summary>
    /// Words that say «no sale» but may stand on a shop's own sales («DELIVERY ORDER», «سند قبض», «operation successful»): all but
    /// a refund's.
    /// </summary>
    static bool Doubtful(Role r) => r is Role.PreBill or Role.Kitchen or Role.Check or Role.Voucher or Role.Slip or Role.Report or Role.Copy;

    /// <summary>The rows of this paper that hold such a word, for the memory: the owner showed it as his sale.</summary>
    public static IEnumerable<string> Headings(Sheet s) =>
        s.Rows.Where(r => r.Static.Length >= 3 && (s.Hits[r.Index].Any(h => Doubtful(h.Role)) || r.Static.Contains("sales"))).Select(r => r.Static);

    /// <summary>known: such rows of the papers the owner showed as his sales, on a paper that looks like them.</summary>
    public static PaperKind Kind(Sheet s, TotalFound total, CodeFacts codes, List<string> known)
    {
        bool money = s.Amounts.Any(a => a.Money && a.Units != 0);
        int first = Enumerable.Range(0, s.Rows.Count).FirstOrDefault(r => s.ByRow[r].Any(a => a.Units != 0));
        int foot = s.Foot;
        int report = 0, slip = 0;
        bool closing = false, ticket = false;
        bool refund = codes.Refund, prebill = false, kitchen = false, voucher = false, check = false, paid = false;
        // The heading ends where the items begin: at their table's header, or at a row of several numbers.
        int items = Enumerable.Range(0, s.Rows.Count).FirstOrDefault(r => s.Hits[r].Count(h => h.Role is Role.Item or Role.Qty or Role.Amount) >= 2 || s.Numbers[r].Count >= 2 && !s.Hits[r].Any(h => h.Role is Role.Other or Role.Date or Role.No));
        // («1290 Elm Terrace, Suite 105» and a phone are numbers too: what stands above the sale's own date, when that is not at the
        // foot, is the heading, and no item's line.)
        int dated = s.Rows.FindIndex(r => r.Tokens.Any(t => t.Kind == TokenKind.Date));
        if (foot < 0 || dated < foot) items = Math.Max(items, Math.Min(dated, s.Rows.Count / 2));
        foreach (var (row, role) in Lexicon.Broken(s.Rows))
        {
            if (known.Contains(s.Rows[row].Static)) continue;
            if (role == Role.PreBill) prebill = true; else if (role == Role.Refund && row < Math.Max(items, first)) refund = true; else if (role == Role.Report) report += 2; else if (role == Role.Slip) slip++;
        }
        for (int r = 0; r < s.Rows.Count; r++)
        {
            var hits = s.Hits[r];
            // «حسا بقبلالدفع», «تقريرإغلاق»: a heading whose blanks were lost or moved.
            if (!s.Exact && s.Rows[r].Tokens.Count > 0 && s.Rows[r].Tokens.All(t => t.Kind == TokenKind.Word) && Lexicon.Whole(s.Rows[r].Tokens) is { } what)
            {
                if (what == Role.PreBill) prebill = true; else if (what == Role.Refund) refund = true; else if (what == Role.Report) report += 2; else if (what == Role.Kitchen) kitchen = true; else if (what != Role.Copy) slip++;
            }
            // «مرقجم مبيعات», «مرجع مبيعات»: a return's heading that lost its letters.
            if (!s.Exact && r < items && s.Rows[r].Tokens.Where(t => t.Kind == TokenKind.Word).Select(t => t.Canon).ToList() is { Count: >= 2 } head && (head[head.Count - 1] is "مبيعات" or "المبيعات" or "بيع")
                && head.Any(w => w.StartsWith("مر", StringComparison.Ordinal) && Places.Distance(w, "مرتجع", 2) <= 2)) refund = true;
            if (hits.Count == 0) continue;
            int words = s.Rows[r].Tokens.Count(t => t.Kind == TokenKind.Word && t.Canon.Length > 1);
            bool amounts = s.ByRow[r].Any(a => a.Decimals > 0 || a.Units >= 1000 && a.Token.Currency);
            bool policy = hits.Any(h => h.Role == Role.Policy);
            // «Ticket original 5028» beside the paper's own number: something is given back or exchanged.
            if ((hits.Any(h => h.Role == Role.Origin) || s.Rows[r].Tokens.Any(t => Original.Contains(t.Canon))) && s.Rows[r].Tokens.Any(t => t.Kind is TokenKind.Number or TokenKind.Code)
                && Enumerable.Range(0, s.Rows.Count).Any(i => i != r && s.Hits[i].Any(h => h.Role is Role.InvoiceNo or Role.ReceiptNo or Role.InvoiceWord or Role.No) && s.Rows[i].Tokens.Any(t => t.Kind is TokenKind.Number or TokenKind.Code))) refund = true;
            bool his = known.Any(k => Places.Same(s, k, s.Rows[r].Static));
            bool named = !s.Exact && total.SheetRow > r && dated >= 0 && r > dated && (s.Numbers[r].Count >= 2 || r + 1 < total.SheetRow && s.Numbers[r + 1].Count >= 2);
            foreach (var h in hits)
            {
                if (his && Doubtful(h.Role)) continue;
                // «ماء معدئي 500» (معدني) is one letter from «مبدئي»: an item's name on a picture says so only when it is spelled out.
                if (named && (Doubtful(h.Role) || h.Role == Role.Refund) && s.Rows[r].Tokens.Skip(h.From).Take(h.To - h.From + 1).Any(t => !Lexicon.Spelled(t))) continue;
                int covers = h.To - h.From + 1;
                // («THIS IS NOT A RECEIPT», «BILL NOT PAID»: a whole phrase of its own.)
                bool title = !amounts && (!policy || h.Role == Role.PreBill && covers >= 2) && words <= 7 && covers * 3 >= words;
                bool whole = !amounts && covers >= words - 1 && words <= covers + 1;
                // «CLOSING REPORT», «PREP TICKET»: the row says this and nothing else, in two words or more, spelled out.
                bool alone = !amounts && covers == words && covers >= 2 && s.Rows[r].Tokens.All(t => t.Kind is TokenKind.Word or TokenKind.Mark) && s.Rows[r].Tokens.Skip(h.From).Take(covers).All(Lexicon.Spelled);
                switch (h.Role)
                {
                    // Above the items, or a row that says nothing else and is not one of the items' lines.
                    case Role.Refund: if (title && (r < first || r < items || !money) || whole && !policy && (foot < 0 || r > foot || r <= first)) refund = true; break;
                    case Role.Report: report += whole || title && r < first ? 2 : 1; closing |= alone; break;
                    case Role.PreBill: if (title || whole) prebill = true; break;
                    // («CHECK # 13603» only names the number.)
                    case Role.Check: if (whole && !s.Rows[r].Tokens.Any(t => t.Kind is TokenKind.Number or TokenKind.Code)) check = true; break;
                    case Role.Kitchen: if (title) kitchen = true; ticket |= alone; break;
                    case Role.Voucher: if (title && r < Math.Max(first, 1) + 1 && !hits.Any(x => x.Role is Role.InvoiceNo or Role.ReceiptNo or Role.InvoiceWord)) voucher = true; break;
                    case Role.Slip: slip++; break;
                    case Role.Paid: case Role.Cash: case Role.Card: if (s.ByRow[r].Count > 0 || foot >= 0 && r > foot) paid = true; break;
                }
            }
        }
        // The total itself is negative.
        var totals = s.Amounts.Where(a => a.Money && a.Units != 0 && a.Role is Role.Grand or Role.Total).ToList();
        if (totals.Count > 0 && totals.All(a => a.Negative)) refund = true;
        bool proven = total.Best is { } b && b.Solid >= 1;
        if (refund) return PaperKind.Refund;
        if (closing || report >= 2 && !(report == 2 && total.Certain && s.Lines > 0) || Reports(s, known) >= 3) return PaperKind.Report;
        // «طلب #24», the things and how many of each, and no price anywhere: the cook's ticket, whatever it calls itself.
        kitchen |= !proven && s.Hits.Any(h => h.Any(x => x.Role == Role.Order)) && s.Hits.Any(h => h.Any(x => x.Role is Role.Qty or Role.Item))
            && !s.Hits.Any(h => h.Any(x => x.Role is Role.Grand or Role.Total or Role.Net or Role.Sub or Role.Tax or Role.Paid or Role.Cash or Role.Card or Role.Change))
            && !s.Rows.Any(r => r.Tokens.Any(t => t.Currency || t.Kind == TokenKind.Word && Lexicon.IsCurrency(t.Canon) && !Lexicon.IsWordToo(t.Canon)))
            && s.Amounts.All(x => x.Decimals == 0 && x.Units < 100_000);
        if (!money) return kitchen ? PaperKind.Kitchen : PaperKind.Other;
        if (prebill || check && !paid) return PaperKind.PreBill;
        // («Pine Hill Kitchen» is a shop's name: a ticket for the cook tells no payment.)
        if (kitchen && (!proven || ticket) && !paid) return PaperKind.Kitchen;
        if (voucher || slip >= 2 && !proven) return PaperKind.Other;
        return total.Best != null && total.Value > 0 ? PaperKind.Sale : PaperKind.Unknown;
    }

    /// <summary>A heading says that this is a printed sale printed again.</summary>
    public static bool Copied(Sheet s, List<string> known) =>
        !s.Exact && s.Rows.Any(r => r.Tokens.Count > 0 && r.Tokens.All(t => t.Kind == TokenKind.Word) && Lexicon.Whole(r.Tokens) == Role.Copy && !known.Any(k => Places.Same(s, k, r.Static))) ||
        s.Rows.Any(r => !known.Any(k => Places.Same(s, k, r.Static)) && !s.ByRow[r.Index].Any(a => a.Decimals > 0) && s.Hits[r.Index].Any(h => h.Role == Role.Copy)
            && !s.Hits[r.Index].Any(h => h.Role is Role.CustomerCopy or Role.Policy or Role.Qty) && r.Tokens.Count(t => t.Kind == TokenKind.Word && t.Canon.Length > 1) is var words && s.Hits[r.Index].Where(h => h.Role == Role.Copy).Sum(h => h.To - h.From + 1) >= words
            // («Key Copy» and «Copy Paper A4 500» are things one buys.)
            && !r.Tokens.Any(t => t.Kind == TokenKind.Code || t.Kind == TokenKind.Number && t.Text.Length > 1));

    // ---- The day ----

    static readonly Regex DateRx = new(@"(?<![\d./\-])(\d{1,4})([-/.])(\d{1,2})\2(\d{1,4})(?![\d/]|[.\-]\d(?!\d?:))", RegexOptions.Compiled);
    static readonly Regex BrokenRx = new(@"(?<!\d)(\d{2})[/\-.]?(\d{2})[/\-.]?(20\d{2})(?!\d)|(?<!\d)(20\d{2})[/\-.]?(\d{2})[/\-.]?(\d{2})(?!\d)", RegexOptions.Compiled);
    static readonly Regex BlankRx = new(@"(?<=\d) (?=\d)", RegexOptions.Compiled);
    static readonly Regex OctRx = new(@"(?<=[ \-/.])0ct", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex NamedRx = new(@"(?<!\d)(\d{1,2})[ \-/.,]{0,3}(\p{L}[\p{L}\p{M}]{2,12}(?: ا\p{L}{3,5})?)[ \-/.,']{0,3}(\d{4}|\d{2})(?!\d)|(\p{L}{3,10})[ .\-]{1,2}(\d{1,2}),? {1,2}(\d{4})(?!\d)|(?<!\d)(20\d{2})[\-/. ](\p{L}{3,10})[\-/. ](\d{1,2})(?!\d)", RegexOptions.Compiled);
    static readonly Regex TimeRx = new(@"(?<![\d:.])(\d{1,2}):(\d{2})(?::\d{2})?(?:\.\d+)?\s*([AaPp]\.?\s?[Mm]\b|صباحا|مساء|ص(?!\p{L})|م(?!\p{L}))?", RegexOptions.Compiled);

    /// <summary>Months by the first letters that tell them apart, 12 for each language, as PageText folds them.</summary>
    static readonly string[][] Months = new[]
    {
        "jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec", "janv|fev|mars|avr|mai|juin|juil|aou|sept|oct|nov|dec", "ene|feb|mar|abr|may|jun|jul|ago|set|oct|nov|dic",
        "jan|fev|mar|abr|mai|jun|jul|ago|set|out|nov|dez", "gen|feb|mar|apr|mag|giu|lug|ago|set|ott|nov|dic", "jan|feb|mrz|apr|mai|jun|jul|aug|sep|okt|nov|dez", "oca|sub|mar|nis|may|haz|tem|agu|eyl|eki|kas|ara",
        "jan|feb|mar|apr|mei|jun|jul|agu|sep|okt|nov|des", "янв|фев|мар|апр|мая|июн|июл|авг|сен|окт|ноя|дек",
        "يناير|فبراير|مارس|ابريل|مايو|يونيو|يوليو|اغسطس|سبتمبر|اكتوبر|نوفمبر|ديسمبر", "كانون الثاني|شباط|اذار|نيسان|ايار|حزيران|تموز|اب|ايلول|تشرين الاول|تشرين الثاني|كانون الاول",
        "जनवरी|फरवरी|मार्च|अप्रैल|मई|जून|जुलाई|अगस्त|सितंबर|अक्टूबर|नवंबर|दिसंबर", "جنوري|فروري|مارچ|اپريل|مئي|جون|جولائي|اگست|ستمبر|اكتوبر|نومبر|دسمبر",
    }.Select(l => l.Split('|')).ToArray();
    static readonly string[] Jalali = "فروردين|ارديبهشت|خرداد|تير|مرداد|شهريور|مهر|ابان|اذر|دي|بهمن|اسفند".Split('|');

    sealed class Found { public int Row, At; public List<DateTime> Days = new(); public bool Print, Skip, Labelled; }

    public static DayFound Day(Sheet s, DateTime now, int shift)
    {
        var all = new List<Found>();
        bool copy = false;
        for (int r = 0; r < s.Rows.Count; r++)
        {
            string text = s.Rows[r].Text;
            var hits = s.Hits[r];
            if (hits.Any(h => h.Role == Role.Copy)) copy = true;
            foreach (Match m in DateRx.Matches(text)) Add(Numeric(m.Groups[1].Value, m.Groups[3].Value, m.Groups[4].Value), m.Index);
            // («Table 1  Date  16-Sep-2026»: a word that is no month, then on from the next letter.)
            if (text.Any(char.IsLetter) && text.Any(char.IsDigit))
                for (var m = NamedRx.Match(text); m.Success;)
                {
                    var days = Named(m);
                    Add(days, m.Index);
                    m = NamedRx.Match(text, days.Count > 0 ? m.Index + m.Length : m.Index + 1);
                }
            void Add(List<DateTime> days, int at)
            {
                // «2626-06-24» on a picture: a misread year is no day at all.
                if (!s.Exact) days = days.Where(d => Math.Abs(d.Year - now.Year) <= 20).ToList();
                if (days.Count == 0) return;
                bool other = hits.Any(h => h.Role is Role.Policy or Role.Points or Role.Discount) || s.Rows[r].Tokens.Any(t => t.Canon is "until" or "valid" or "exp" or "expiry" or "حتي" or "ينتهي" or "صالح" or "since" or "منذ");
                // A date alone on its row has its label on the row above.
                var label = r > 0 && !s.Rows[r].Tokens.Any(t => t.Kind == TokenKind.Word && t.Canon.Length > 2) && !s.Rows[r - 1].Tokens.Any(t => t.Kind is TokenKind.Date or TokenKind.Time) ? s.Hits[r - 1] : hits;
                all.Add(new Found { Row = r, At = at, Days = days, Print = hits.Concat(label).Any(h => h.Role is Role.PrintTime or Role.Copy), Skip = other, Labelled = hits.Concat(label).Any(h => h.Role == Role.Date) });
            }
        }
        var day = new DayFound();
        // A picture's date may lose a mark («0801/2026», «20-062026») or take a letter for a digit («31-0ct-2026»).
        if (!s.Exact && !all.Any(f => !f.Skip))
            for (int r = 0; r < s.Rows.Count; r++)
            {
                var hits = s.Hits[r];
                if (hits.Any(h => h.Role is Role.Policy or Role.Points or Role.Discount or Role.InvoiceNo)) continue;
                string text = s.Rows[r].Text;
                // «التاريخ  2025 02 06»: small marks that no reader saw.
                if (hits.Any(h => h.Role == Role.Date)) text = BlankRx.Replace(text, "-");
                var days = BrokenRx.Matches(text).Cast<Match>().SelectMany(m => m.Groups[1].Success ? Numeric(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : Numeric(m.Groups[4].Value, m.Groups[5].Value, m.Groups[6].Value)).ToList();
                if (days.Count == 0 && OctRx.Replace(text, "Oct") is var mended && mended != text && NamedRx.Match(mended) is { Success: true } named) days = Named(named);
                if (days.Count > 0) all.Add(new Found { Row = r, At = 0, Days = days, Print = hits.Any(h => h.Role is Role.PrintTime or Role.Copy), Labelled = hits.Any(h => h.Role == Role.Date) });
            }
        day.Label = s.Hits.Any(h => h.Any(x => x.Role == Role.Date));
        var sale = all.Where(f => !f.Print && !f.Skip).ToList();
        if (sale.Count == 0) sale = all.Where(f => f.Print).ToList();
        DateTime today = now.Date.AddDays(shift);
        bool Today(DateTime d) => d == today || d == today.AddDays(-1) && now.Hour < 5;
        sale.RemoveAll(f => f.Days.All(d => d > today.AddDays(1)) && all.Count > 1); // a date to come is an offer's or a delivery's
        // A marked copy whose day cannot be read may be of any day.
        if (sale.Count == 0) { day.Old = copy && !s.Exact; return day; }
        day.Printed = true;
        // On a marked copy the sale's own labelled day decides; else any day printed as the sale's that is today.
        var pick = copy && sale.Any(f => f.Labelled) ? sale.First(f => f.Labelled) : sale.FirstOrDefault(f => f.Days.Any(Today)) ?? sale.FirstOrDefault(f => f.Labelled) ?? sale[0];
        DateTime best = pick.Days.Any(Today) ? pick.Days.First(Today) : pick.Days[0];
        day.Old = !Today(best);
        day.Away = (int)(best - now.Date).TotalDays;
        day.Time = best;
        // The time stands right after the date, or on a row nearby.
        // «Printed at 17:16» is the sale's own time when the paper has no other one, and is no copy.
        var near = new[] { pick.Row, pick.Row + 1, pick.Row - 1, pick.Row + 2, pick.Row - 2 }.Where(r => r >= 0 && r < s.Rows.Count).ToList();
        bool Print(int r) => s.Hits[r].Any(h => h.Role is Role.PrintTime or Role.Copy);
        foreach (int r in near.Where(r => !Print(r) || pick.Print).Concat(copy ? new List<int>() : near.Where(Print)))
        {
            var m = TimeRx.Matches(s.Rows[r].Text).Cast<Match>().OrderBy(x => r == pick.Row && x.Index < pick.At ? 1 : 0).FirstOrDefault(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture) < 24 && int.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture) < 60);
            if (m == null) continue;
            day.Time = best + At(m)!.Value;
            day.HasTime = true;
            break;
        }
        // «Time 3:26 PM» on a row further away: the only time of the paper, under its own label.
        if (!day.HasTime && !copy)
        {
            var times = Enumerable.Range(0, s.Rows.Count).SelectMany(r => TimeRx.Matches(s.Rows[r].Text).Cast<Match>().Select(m => (r, m))).ToList();
            if (times.Count == 1 && times[0] is var (row, one) && !Print(row) && s.Hits[row].Any(h => h.Role == Role.Date) && !s.Hits[row].Any(h => h.Role is Role.Policy or Role.Points or Role.Discount) && At(one) is { } at) { day.Time = best + at; day.HasTime = true; }
        }
        return day;
    }

    static TimeSpan? At(Match m)
    {
        int hour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), minute = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        string half = m.Groups[3].Value.ToLowerInvariant();
        if (hour > 23 || minute > 59) return null;
        if (half.Length > 0 && hour <= 12) hour = hour % 12 + (half[0] is 'p' or 'م' ? 12 : 0);
        return new TimeSpan(hour, minute, 0);
    }

    /// <summary>What three numbers may mean as a day: the usual order first. Hijri, Persian and Buddhist years are turned into ours.</summary>
    static List<DateTime> Numeric(string a, string b, string c)
    {
        var r = new List<DateTime>();
        int x = int.Parse(a, CultureInfo.InvariantCulture), y = int.Parse(b, CultureInfo.InvariantCulture), z = int.Parse(c, CultureInfo.InvariantCulture);
        void Try(int year, int month, int day, bool four)
        {
            if (Make(year, month, day, four) is { } d && !r.Contains(d)) r.Add(d);
        }
        if (a.Length == 4) { Try(x, y, z, true); Try(x, z, y, true); }
        else if (c.Length == 4) { Try(z, y, x, true); Try(z, x, y, true); }
        else if (a.Length <= 2 && c.Length <= 2 && (a.Length + c.Length >= 3)) { Try(z, y, x, false); Try(z, x, y, false); Try(x, y, z, false); }
        return r;
    }

    static DateTime? Make(int year, int month, int day, bool four)
    {
        if (month is < 1 or > 12 || day is < 1 or > 31) return null;
        try
        {
            if (!four) year += year > 80 ? 1900 : 2000;
            if (year is >= 1380 and <= 1429) return new PersianCalendar().ToDateTime(year, month, day, 0, 0, 0, 0);
            if (year is >= 1430 and <= 1480) return new HijriCalendar().ToDateTime(year, month, day, 0, 0, 0, 0);
            if (year is >= 2540 and <= 2640) year -= 543;
            return year is >= 1990 and <= 2100 ? new DateTime(year, month, day) : null;
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    static List<DateTime> Named(Match m)
    {
        var r = new List<DateTime>();
        // «25 Dec 2026», «Dec 25, 2026», «2026-Dec-25».
        var (d0, n0, y0) = m.Groups[1].Success ? (1, 2, 3) : m.Groups[4].Success ? (5, 4, 6) : (9, 8, 7);
        string name = m.Groups[n0].Value.ToLowerInvariant();
        int day = int.Parse(m.Groups[d0].Value, CultureInfo.InvariantCulture);
        string y = m.Groups[y0].Value;
        int year = int.Parse(y, CultureInfo.InvariantCulture);
        int j = Array.FindIndex(Jalali, n => name == n);
        if (j >= 0 && y.Length == 4 && year < 1500) { if (Make(year, j + 1, day, true) is { } p) r.Add(p); return r; }
        foreach (var set in Months)
        {
            // The longest name that fits: «juillet» is not «juin», «مارس» not «ما».
            int best = -1;
            for (int i = 0; i < 12; i++) if (name.StartsWith(set[i], StringComparison.Ordinal) && (best < 0 || set[i].Length > set[best].Length)) best = i;
            if (best >= 0 && Make(year, best + 1, day, y.Length == 4) is { } d) { r.Add(d); break; }
        }
        return r;
    }

    // ---- The content ----

    /// <summary>
    /// The sale's own content as 10 letters and digits: the same for its reprint (marks of a copy, print times and point
    /// balances are left out), another for another sale. An OCR page: only its money and its time, which are checked.
    /// </summary>
    public static string Content(Sheet s, TotalFound total, DayFound day)
    {
        var sb = new StringBuilder();
        // «Printed at 09:54» is the sale's own time when the paper has no other one.
        bool dated = s.Rows.Any(r => s.Hits[r.Index].All(h => h.Role is not (Role.PrintTime or Role.Copy)) && r.Tokens.Any(t => t.Kind == TokenKind.Time));
        if (s.Exact)
            foreach (var row in s.Rows)
            {
                var hits = s.Hits[row.Index];
                if (hits.Any(h => h.Role is Role.Copy or Role.CustomerCopy or Role.Points or Role.Balance or Role.Debt) || dated && hits.Any(h => h.Role == Role.PrintTime)) continue;
                // The time of the reprint under its mark.
                if (row.Index > 0 && s.Hits[row.Index - 1].Any(h => h.Role == Role.Copy) && row.Tokens.All(t => t.Kind is TokenKind.Date or TokenKind.Time || t.Kind == TokenKind.Word && t.Canon.Length <= 2)) continue;
                // (In any order: two prints may lay the words of an Arabic and English row differently.)
                foreach (var word in row.Tokens.Select(t => t.Text.ToLowerInvariant()).OrderBy(w => w, StringComparer.Ordinal)) foreach (char c in word) if (char.IsLetterOrDigit(c)) sb.Append(c);
                sb.Append('\n');
            }
        else sb.Append(total.Value).Append('|').Append(day.Time?.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture));
        return Mark(sb.ToString());
    }

    /// <summary>A text as 10 letters and digits.</summary>
    public static string Mark(string sb)
    {
        ulong h64 = 14695981039346656037;
        for (int i = 0; i < sb.Length; i++) { h64 ^= sb[i]; h64 *= 1099511628211; }
        h64 ^= h64 >> 29;
        const string abc = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        var r = new char[10];
        for (int i = 0; i < 10; i++) { r[i] = abc[(int)(h64 & 31)]; h64 >>= 5; }
        return new string(r);
    }
}
