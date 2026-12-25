using System.Globalization;

namespace DaymanDesk.ReceiptLab;

/// <summary>What the tills of one country have in common.</summary>
/// <param name="PerDollar">Price level: units of the currency for about one US dollar.</param>
/// <param name="Steps">What prices are multiples of; a shop picks one.</param>
/// <param name="Few">The unit of a shop with a handful of round prices (1.000, 2.000, 0.500).</param>
/// <param name="Langs">"ar|ar+en|en": printed languages, the first gives the direction.</param>
/// <param name="Curs">Currency signs; the first is unmistakable.</param>
/// <param name="Seps">Decimal mark and group mark, two characters each: _ none, s a space.</param>
/// <param name="Rates">Tax rates in percent a shop may use ("5+12" two rates in one shop, "2.5&amp;2.5" one tax printed as two halves).</param>
public sealed record Country(string Iso, string Cur, int Dec, double PerDollar, double[] Steps, double Few, string Langs, string Curs, string Seps,
    string Rates, string TaxNames, double TaxIncluded, string Phones, string TaxNos, string Cities, string Dates, double NativeDigits = 0, double AltDec = 0, int Alt = 0)
{
    const string Dmy = "dd/MM/yyyy|dd/MM/yyyy|dd-MM-yyyy|yyyy-MM-dd|dd/MM/yy|d/M/yyyy|yyyy/MM/dd|dd-MMM-yyyy";
    const string Dots = "dd.MM.yyyy|dd.MM.yy|dd/MM/yyyy|dd-MM-yyyy";

    // Phone numbers hold 555 0 or 000 so that they are nobody's.
    public static readonly Country[] All =
    {
        new("JO", "JOD", 3, 0.7, new[] { 0.05, 0.25, 0.01, 0.1 }, 1, "ar|ar|ar|ar+en|ar+en|en|en+ar", "JOD|JD|د.أ|دينار|JOD", ".,|._|._|._", "0|0|16|16|16+4|8|10|5", "", 0.55,
            "06 555 01##|070 000 0###|+962 6 555 01##|0705550###", "########|1########", "عمان|Amman|إربد|الزرقاء", Dmy, 0.2, 0.15, 2),
        new("KW", "KWD", 3, 0.31, new[] { 0.05, 0.1, 0.25, 0.005 }, 0.5, "ar|ar+en|en+ar|en", "K.D.|KD|KWD|د.ك", ".,|._|._", "0", "", 1, "2555 0###|1800 0##", "######", "الكويت|حولي|Salmiya", Dmy, 0.2),
        new("BH", "BHD", 3, 0.38, new[] { 0.05, 0.1, 0.005 }, 0.5, "en|en+ar|ar+en|ar", "BD|BHD|د.ب", ".,|._", "10|10|0", "", 0.5, "1755 0###|3600 00##", "20000#######00#", "Manama|المنامة|Riffa", Dmy, 0.1),
        new("OM", "OMR", 3, 0.385, new[] { 0.05, 0.1, 0.025 }, 0.5, "ar|en+ar|ar+en|en", "R.O.|OMR|ر.ع", ".,|._", "5|5|0", "", 0.4, "2455 0###|9555 0###", "OM11000#####", "Muscat|مسقط|صلالة", Dmy, 0.15),
        new("TN", "TND", 3, 3.1, new[] { 0.1, 0.05, 0.5 }, 1, "fr|fr|ar+fr|fr+ar", "DT|TND|د.ت", ",_|._|,s", "19|7|19+7|0|13", "", 0.7, "71 555 0##|+216 71 000 ###", "#######/A/M/000", "Tunis|Sfax|Sousse", Dmy),
        new("SA", "SAR", 2, 3.75, new[] { 0.5, 1, 0.25, 0.01 }, 5, "ar|ar|ar+en|ar+en|en+ar", "SAR|SR|ر.س|ريال", ".,|._|._", "15", "", 0.65, "011 555 0###|920000###|0500 000 ###", "3000000####0003", "الرياض|جدة|Dammam|Riyadh", Dmy, 0.15),
        new("AE", "AED", 2, 3.67, new[] { 0.5, 1, 0.25, 0.01 }, 5, "en|en|en+ar|ar+en", "AED|Dhs|Dhs.|درهم", ".,|._", "5", "", 0.7, "04 555 0###|+971 4 000 0###|800 000", "1000000########", "Dubai|Sharjah|أبوظبي", Dmy),
        new("QA", "QAR", 2, 3.64, new[] { 0.5, 1, 0.25 }, 5, "en|en+ar|ar", "QAR|QR|ر.ق", ".,|._", "0", "", 1, "4455 0###|+974 4000 0###", "######", "Doha|الدوحة|Al Wakrah", Dmy, 0.1),
        new("EG", "EGP", 2, 20, new[] { 0.5, 1, 5, 0.25 }, 5, "ar|ar|en|ar+en", "EGP|LE|ج.م|جنيه", ".,|._", "14|14|0", "", 0.4, "02 2555 0###|0130 000 0###|19###", "###-###-###", "القاهرة|Cairo|الإسكندرية", Dmy, 0.3),
        new("MA", "MAD", 2, 9.5, new[] { 0.5, 1, 0.1 }, 5, "fr|fr|fr+ar|ar+fr", "DH|MAD|DHS|درهم", ",_|._|,s|.,", "20|10|20+10|7", "", 0.85, "0522 55 50 ##|05 00 00 ## ##", "0000####", "Casablanca|Rabat|Fès", Dmy),
        new("TR", "TRY", 2, 22, new[] { 0.5, 1, 5, 0.05 }, 10, "tr", "TL|₺|TRY", ",.|,_|._", "10|20|1+10+20|10+20", "", 1, "0212 555 0# ##|0850 000 0###", "555 000 ####", "İSTANBUL|ANKARA|İZMİR", Dots),
        new("FR", "EUR", 2, 1, new[] { 0.1, 0.05, 0.01 }, 1, "fr", "EUR|€", ",_|,s|._", "10|20|5.5+20|5.5+10+20", "", 1, "01 55 50 ## ##|04 00 00 ## ##", "FR00#########", "Lyon|Nantes|Lille", Dmy),
        new("DE", "EUR", 2, 1, new[] { 0.1, 0.05, 0.01 }, 1, "de", "EUR|€", ",.|,_", "19|7|7+19", "", 1, "030 555 0##|0221 0000 ##", "DE000######", "Köln|Leipzig|Bremen", Dots),
        new("ES", "EUR", 2, 1, new[] { 0.1, 0.05, 0.01 }, 1, "es", "EUR|€", ",.|,_|._", "10|21|4+10+21|10+21", "", 0.95, "91 555 0# ##|900 000 ###", "B0000####", "Valencia|Sevilla|Bilbao", Dmy),
        new("IT", "EUR", 2, 1, new[] { 0.1, 0.5, 0.01 }, 1, "it", "EUR|€|EURO", ",.|,_", "10|22|4+22|10+22", "", 1, "02 555 0###|06 0000 ###", "0000#######", "Torino|Bari|Verona", Dmy),
        new("GB", "GBP", 2, 0.8, new[] { 0.05, 0.01, 0.1 }, 1, "en", "£|£|GBP", ".,|._", "20|20|0+20|0", "", 0.95, "020 7946 0###|01632 960###", "GB 000 #### ##", "Leeds|Bristol|London", Dmy),
        new("US", "USD", 2, 1, new[] { 0.01, 0.05, 0.25 }, 1, "en", "$|$|USD", ".,|._", "8.25|7|6.35|9.5|0", "Tax|Sales Tax|TAX|TAX 1|State Tax", 0, "(212) 555-01##|800-555-01##", "00-000####", "Austin, TX 78701|Dayton, OH 45402", "MM/dd/yyyy|MM/dd/yy|M/d/yyyy|MM-dd-yyyy|MMM dd, yyyy"),
        new("IN", "INR", 2, 45, new[] { 1.0, 5, 0.5 }, 10, "en|en|en|hi|hi+en", "Rs.|₹|INR|Rs", ".,|._", "2.5&2.5|9&9|6&6|2.5&2.5|0", "GST", 0.35, "080 5550 0###|98000 00###", "29AAAAA####A1Z5", "Bengaluru|Pune|Jaipur", Dmy, 0.4, 0.2),
        new("PK", "PKR", 2, 150, new[] { 5.0, 10, 1 }, 50, "en|en|en|ur|ur+en", "Rs.|PKR|Rs", ".,|._", "16|5|17|0", "GST|PST", 0.4, "042 3555 0###|0300 0000###", "000####-#", "Lahore|Karachi|لاہور", Dmy, 0, 0.35),
        new("MY", "MYR", 2, 3, new[] { 0.1, 0.05, 0.5 }, 1, "en|en|ms|en+ms", "RM|RM|MYR", ".,|._", "6|8|0|6", "SST|Service Tax", 0.4, "03-5550 0###|07-000 0###", "W10-0000-########", "Kuala Lumpur|Ipoh|Johor Bahru", Dmy),
        new("IQ", "IQD", 0, 1400, new[] { 250.0, 500, 1000 }, 1000, "ar|ar|ar+en|en", "IQD|د.ع|ع.د|دينار", "_,|_,|__", "0", "", 1, "0700 000 0###|0700 555 0###", "######", "بغداد|أربيل|البصرة", Dmy, 0.25, 0.06, 2),
        new("SY", "SYP", 0, 12000, new[] { 500.0, 1000, 100 }, 1000, "ar", "ل.س|SYP|ل.س", "_,|__|_,", "0|0|10", "", 0.6, "011 555 0###|0900 000 ###", "######", "دمشق|حلب|حمص", Dmy, 0.3),
        new("LB", "LBP", 0, 89500, new[] { 10000.0, 5000, 1000 }, 50000, "ar|en|ar+en|fr", "LBP|L.L.|ل.ل", "_,|_,|_,", "11|0", "", 0.7, "01 555 0##|03 000 ###", "######-601", "بيروت|Beirut|طرابلس", Dmy, 0.1),
        new("ID", "IDR", 0, 15500, new[] { 500.0, 1000, 100 }, 5000, "id|id|id|en", "Rp|Rp|IDR", "_.|_.|_,", "10|11|0", "", 0.45, "021 5550 0###|0811 0000 ###", "00.000.###.#-000.000", "Jakarta|Bandung|Surabaya", Dmy, 0, 0.12, 2),
        new("IR", "IRR", 0, 550000, new[] { 10000.0, 5000, 50000 }, 100000, "fa", "ریال|ریال|IRR", "_,|_,|_٬", "10|9|0", "", 0.4, "021 5550 0###|0900 000 0###", "###########", "تهران|شیراز|اصفهان", "yyyy/MM/dd", 0.85),
    };

    public static Country Of(string iso) => All.First(c => c.Iso == iso);
}

/// <summary>How one shop writes: languages, words, money, digits, dates. Every choice is made once.</summary>
public sealed class Style
{
    readonly Rnd _r;
    readonly Dictionary<string, string> _said = new();

    public Style(Country c, Rnd r, bool latinDigits, string? langs = null)
    {
        C = c;
        _r = r;
        var l = r.Word(langs ?? c.Langs).Split('+');
        Lang = l[0];
        Lang2 = l.Length > 1 ? l[1] : "";
        Rtl = Words.Of(Lang, "total").Any(Arrival.IsRtl);
        bool native = Lang is "ar" or "fa" or "hi" && !latinDigits && r.P(c.NativeDigits);
        string sep = r.Word(c.Seps);
        M = new MoneyStyle
        {
            Dec = r.P(c.AltDec) ? c.Alt : c.Dec,
            Point = Mark(sep[0]), Group = Mark(sep[1]),
            Indian = c.Iso == "IN",
            Digits = !native ? Digits.Latin : Lang == "fa" ? Digits.Persian : Lang == "hi" ? Digits.Devanagari : Digits.Arabic,
            Minus = r.Of(Minus.Front, Minus.Front, Minus.Front, Minus.Back, Minus.Brackets),
            On = r.Of(CurOn.Never, CurOn.Never, CurOn.Total, CurOn.Total, CurOn.Foot, CurOn.All),
        };
        if (M.Dec > 0 && c.Dec == 0) { M.Point = M.Group == "." ? "," : "."; }
        if (native && M.Digits != Digits.Devanagari && r.P(0.6)) { if (M.Point != "") M.Point = r.Of("٫", ","); if (M.Group != "") M.Group = "٬"; }
        SetCurrency(r.Word(c.Curs));
        // 2,500 is two and a half or two thousand five hundred: only the currency tells, so such a shop prints it.
        if ((M.Dec == 3 && M.Point is not ("." or "٫")) || (M.Dec == 0 && M.Group != ""))
        {
            SetCurrency(c.Curs.Split('|')[0]);
            if (M.On == CurOn.Never) M.On = CurOn.Total;
        }
        if (c.Iso == "TR" && r.P(0.45)) { M.Star = "*"; M.On = CurOn.Never; }
        AllDigits = native && r.P(0.8);
        DateFormat = r.Word(c.Dates);
        TimeFormat = r.Of("HH:mm", "HH:mm", "HH:mm:ss", "HH:mm:ss", "hh:mm tt", "h:mm:ss tt");
        PersianDates = c.Iso == "IR";
        Caps = !Rtl && Lang != "hi" && r.P(0.25);
        BiJoin = r.Of(" ", " ", " / ", " - ");
    }

    static string Mark(char c) => c switch { '_' => "", 's' => " ", _ => c.ToString() };
    void SetCurrency(string cur)
    {
        M.Cur = cur;
        bool front = C.Iso is "US" or "GB" or "ID" or "IN" or "PK" or "MY" || (C.Dec == 2 && _r.P(0.25));
        M.At = front ? _r.Of(CurAt.GluedBefore, cur.Length > 1 ? CurAt.Before : CurAt.GluedBefore) : _r.Of(CurAt.After, CurAt.After, CurAt.GluedAfter);
        if (cur.Any(Arrival.IsRtl)) M.At = CurAt.After;
    }

    public Country C { get; }
    public MoneyStyle M { get; }
    public string Lang { get; }
    public string Lang2 { get; }
    public bool Rtl { get; }
    public bool Caps { get; set; }
    /// <summary>Dates, numbers and counts are in the shop's own digits too, not only the money.</summary>
    public bool AllDigits { get; set; }
    public string DateFormat { get; set; }
    public string TimeFormat { get; set; }
    public bool PersianDates { get; set; }
    public string BiJoin { get; set; }

    /// <summary>The shop's own wording of a key, in its first language.</summary>
    public string W(string key) => Said(Lang, key);
    /// <summary>The same in its second language ("" when it prints one).</summary>
    public string W2(string key) => Lang2 == "" ? "" : Said(Lang2, key);
    /// <summary>Both languages in one text.</summary>
    public string Both(string key)
    {
        string a = W(key), b = W2(key);
        return b == "" || b == a ? a : a + BiJoin + b;
    }
    public void Say(string key, string word) => _said[Lang + ":" + key] = word;
    public void Say2(string key, string word) => _said[Lang2 + ":" + key] = word;
    string Said(string lang, string key)
    {
        string k = lang + ":" + key;
        if (_said.TryGetValue(k, out var v)) return v;
        v = _r.Word(Words.Of(lang, key));
        if (Caps && lang == Lang) v = Upper(v);
        return _said[k] = v;
    }

    public string Upper(string v) => (Lang == "tr" ? v.Replace('i', 'İ').Replace('ı', 'I') : v).ToUpperInvariant();

    /// <summary>Numbers that are not money, in the shop's digits.</summary>
    public string D(string s) => AllDigits ? MoneyStyle.Script(s, M.Digits) : s;

    public string Date(DateTime t)
    {
        if (PersianDates)
        {
            var p = new PersianCalendar();
            return D($"{p.GetYear(t):0000}/{p.GetMonth(t):00}/{p.GetDayOfMonth(t):00}");
        }
        return D(t.ToString(DateFormat, CultureInfo.InvariantCulture));
    }

    public string Time(DateTime t)
    {
        string s = t.ToString(TimeFormat, CultureInfo.InvariantCulture);
        if (Lang is "ar" or "ur" && TimeFormat.Contains("tt")) s = s.Replace("AM", "ص").Replace("PM", "م");
        return D(s);
    }

    /// <summary>A price of this country near so many dollars.</summary>
    public decimal Price(double dollars, double step)
    {
        double v = dollars * C.PerDollar;
        decimal d = (decimal)(Math.Max(1, Math.Round(v / step)) * step);
        return M.Round(d);
    }
}
