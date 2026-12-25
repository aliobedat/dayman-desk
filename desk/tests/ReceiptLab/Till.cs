using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DaymanDesk.ReceiptLab;

/// <summary>Where a till prints the invoice number.</summary>
public enum NoAt { Meta, Title, TitleMiddle, Foot, BesideDate, Alone, UnderBarcode, None, OrderOnly }

/// <summary>A till whose whole template is drawn at random from real habits.</summary>
public sealed class Till : Shop
{
    readonly string _trade;
    readonly NoAt _noAt;
    readonly List<string> _head = new(), _tail = new(), _meta = new();
    readonly string _colon, _program, _qtyForm, _taxName;
    readonly int _metaLay, _items, _amounts, _bi, _nameWrap, _payLay;
    readonly double _totalScale;
    readonly bool _totalBold, _totalOwnRow, _totalFramed, _totalCentre, _header, _alwaysSub, _zeroRows, _taxLetter, _taxTable, _ruleText, _markTop, _barcode, _barcodeIsNo, _reprintTime, _offPercentInLabel, _index, _countPieces, _zatca, _custCopy, _blankRows, _markCopies, _twice;
    readonly char _rule;
    readonly decimal _fx;
    readonly string _fxCur = "";
    readonly string _cashier, _till, _titleNo;

    public Till(int seed, Country c, double noise, Way? way = null) : base(seed, "till", c, noise, way)
    {
        bool lines = Path.Way is Way.Lines or Way.LinesPlaced or Way.Visual or Way.Garbled;
        W = R.Of(32, 40, 42, 42, 48, 48);
        _trade = R.Of("food", "food", "food", "shop", "shop", "wear", "care", "tool", "serv");
        if (!Goods.Has(S.Lang, _trade)) _trade = R.P(0.5) && Goods.Has(S.Lang, "shop") ? "shop" : "food";
        bool table = _trade == "food" && R.P(0.5);

        // ---- prices and sums
        bool few = R.P(0.2);
        Stock(_trade, few);
        int size = R.Int(0, 99);
        (P.Min, P.Max, P.SingleP) = few ? (1, 3, 0.55) : size < 15 ? (1, 2, 0.7) : size < 82 ? (1, 8, 0.15) : size < 94 ? (4, 22, 0.05) : (25, 48, 0.02);
        string rates = R.Word(c.Rates);
        P.Halves = rates.Contains('&');
        P.Rates = P.Halves ? new[] { 2 * Num(rates.Split('&')[0]) } : rates == "0" ? Array.Empty<decimal>() : rates.Split('+').Select(Num).ToArray();
        P.TaxIncluded = P.Rates.Length == 0 || R.P(c.TaxIncluded);
        P.ServicePercent = table && R.P(0.25) ? R.Of(5m, 10, 10, 12) : 0;
        P.OffP = R.Of(0, 0.05, 0.12, 0.3);
        P.LineOffP = R.Of(0, 0, 0, 0.06, 0.2);
        P.DeliveryP = R.P(0.2) ? 0.2 : 0;
        P.ExtraP = _trade == "food" && R.P(0.45) ? 0.25 : 0;
        P.VoidP = R.P(0.15) ? 0.05 : 0;
        P.FreeP = R.P(0.1) ? 0.04 : 0;
        P.QtyP = R.Of(0.15, 0.3, 0.5);
        P.Coin = c.Iso switch { "MY" => 0.05m, "IN" when R.P(0.5) => 1, "KW" when S.M.Dec == 3 && R.P(0.4) => 0.005m, "JO" when S.M.Dec == 3 && R.P(0.25) => 0.05m, "EG" when R.P(0.2) => 0.25m, "LB" => 1000, "ID" when R.P(0.3) => 100, _ => 0 };
        if (S.M.Dec == 0 && P.Coin < 1) P.Coin = 0;
        if (c.Iso == "TN" && R.P(0.35)) P.Stamp = 0.1m;

        // ---- traffic
        Has.KitchenToo = _trade == "food" && R.P(0.12);
        Has.PreBillToo = table && R.P(0.15);
        Has.SlipToo = R.P(0.08);
        Has.GapMinutes = R.Of(3, 9, 25, 60);
        RefundNegative = R.P(0.75) || Path.Way is Way.Garbled or Way.GarbledRuns;

        // ---- the number
        _noAt = R.Of(NoAt.Meta, NoAt.Meta, NoAt.Meta, NoAt.Meta, NoAt.Meta, NoAt.Meta, NoAt.Title, NoAt.Title, NoAt.TitleMiddle, NoAt.Foot, NoAt.BesideDate, NoAt.Alone, NoAt.UnderBarcode, NoAt.None, NoAt.None, NoAt.OrderOnly);
        NumberPrinted = _noAt != NoAt.None;
        No.Form = R.Of(NoForm.Plain, NoForm.Plain, NoForm.Plain, NoForm.Plain, NoForm.Padded, NoForm.Padded, NoForm.Padded, NoForm.Prefix, NoForm.Prefix, NoForm.DateCode, NoForm.TillPrefix, NoForm.YearSlash, NoForm.Random);
        No.Next = R.Of(R.Int(1, 99), R.Int(100, 9999), R.Int(1000, 99999), R.Int(100000, 9999999));
        No.StepMax = R.Of(1, 1, 1, 1, 2, 4);
        No.Pad = R.Of(4, 5, 6, 6, 8);
        if (No.Form == NoForm.Prefix) No.Prefix = R.Of("INV-", "INV", "S-", "A", "SI-", "R", "TKT-", "#", "POS-");
        if (No.Form == NoForm.TillPrefix) No.Prefix = R.Of("01-", "2-", "03", "1/", "001-01-");
        if (No.Form == NoForm.DateCode) { No.Prefix = R.Of("yyMMdd", "yyMMdd-", "yyyyMMdd", "yyyyMMdd-", "ddMMyy"); }
        if (_noAt is NoAt.OrderOnly) { S.Say("order", R.Word(Words.Of(S.Lang, "orderno"))); No.Form = NoForm.Plain; No.Daily = R.P(0.6); if (No.Daily) No.Next = 1; }
        if (_noAt is NoAt.Alone or NoAt.BesideDate or NoAt.TitleMiddle && No.Form is NoForm.Random or NoForm.YearSlash) No.Form = NoForm.Plain;

        // ---- words
        _colon = R.Of(":", ":", ":", " :", "", "", ".", " -");
        _bi = S.Lang2 == "" ? 0 : R.Of(1, 1, 3, 3, 4);
        ChooseTotals();
        _taxName = c.TaxNames == "" ? "" : R.Word(c.TaxNames);
        if (_taxName != "" && S.Lang is not ("hi" or "ur")) S.Say("tax", _taxName);
        _cashier = Goods.Person(S.Lang, R);
        _till = R.Of("1", "2", "3", "01", "POS1", "T-04");
        _titleNo = S.W("titleno");

        // ---- head
        string shop = Goods.ShopName(S.Lang, R);
        _head.Add(shop);
        if (S.Lang2 != "" && Goods.ShopName(S.Lang2, R) is var second && R.P(0.7)) _head.Add(second);
        if (R.P(0.6)) _head.Add(R.Word(c.Cities) + (R.P(0.5) ? " - " + Goods.Street(S.Lang, R) : ""));
        else if (R.P(0.5)) _head.Add(Goods.Street(S.Lang, R));
        if (R.P(0.65)) _head.Add(S.W("phone") + (R.P(0.7) ? ": " : " ") + S.D(R.Fill(R.Word(c.Phones))) + (R.P(0.2) ? " / " + S.D(R.Fill(R.Word(c.Phones))) : ""));
        if (P.Rates.Length > 0 ? R.P(0.75) : R.P(0.1)) _head.Add(S.W("taxno") + ": " + S.D(R.Fill(c.TaxNos)));
        if (R.P(0.25)) _head.Add(S.W("cr") + " " + S.D(R.Fill("######")));

        // ---- meta rows
        bool sole = _noAt is NoAt.Alone or NoAt.UnderBarcode or NoAt.None or NoAt.BesideDate; // then no other counter that a human would take for it
        int dates = R.Int(0, 99);
        DatePrinted = dates < 95 || _noAt == NoAt.BesideDate;
        TimePrinted = dates < 88 || dates >= 98;
        if (_noAt is NoAt.Meta) _meta.Add("inv");
        if (_noAt is NoAt.OrderOnly) _meta.Add("order");
        if (_noAt != NoAt.BesideDate)
        {
            if (DatePrinted && TimePrinted) { if (R.P(0.6)) _meta.Add("datetime"); else { _meta.Add("date"); _meta.Add("time"); } }
            else if (DatePrinted) _meta.Add("date");
            else if (TimePrinted) _meta.Add("time");
        }
        if (R.P(0.5)) _meta.Add("cashier");
        if (R.P(0.25)) _meta.Add("till");
        if (R.P(0.15)) _meta.Add("shift");
        if (table) _meta.Add("table");
        if (table && R.P(0.3)) _meta.Add("covers");
        if (R.P(0.12)) _meta.Add("member");
        if (!sole && _noAt != NoAt.OrderOnly && R.P(0.3)) _meta.Add("order");
        if (!sole && _noAt != NoAt.OrderOnly && R.P(0.15)) _meta.Add("trans");
        if (_trade == "food" && R.P(0.3)) _meta.Add("dinein");
        if (R.P(0.6)) R.Shuffle(_meta);
        _metaLay = R.Of(0, 0, 0, 1, 1, 2, 2, 3, 4);
        if (_bi == 3) _metaLay = 0;

        // ---- items
        _items = W >= 40 ? R.Of(0, 0, 0, 1, 2, 2, 3, 3, 4, 5, 6, 7) : R.Of(1, 1, 2, 2, 3, 3, 4);
        _header = R.P(0.6);
        _index = R.P(0.1);
        _nameWrap = R.Of(0, 0, 1, 2);
        _qtyForm = R.Of("0", "0", "0", "0.00", "0.000", "x", "xafter", "PCS");
        _taxLetter = P.Rates.Length > 0 && R.P(0.2) && _items is 0 or 1 or 2;

        // ---- foot
        _program = P.TaxIncluded
            ? R.Of("count sub off svc deliv stamp round TOTAL incl fx pay table", "sub off svc deliv stamp round TOTAL pay count incl", "TOTAL pay count net tax", "count off TOTAL pay", "off svc net tax deliv stamp round TOTAL pay count",
                   "sub off TOTAL incl count pay table", "off TOTAL", "sub off svc deliv round TOTAL incl pay fx", "count sub off svc deliv TOTAL pay table")
            : R.Of("count sub off svc deliv tax stamp round TOTAL fx pay table", "sub off svc net tax deliv stamp round TOTAL pay count", "sub off svc tax deliv round TOTAL count pay", "off svc net tax deliv round TOTAL pay", "sub off tax TOTAL pay fx count");
        _alwaysSub = R.P(0.6);
        _zeroRows = R.P(0.2);
        _amounts = R.Of(0, 0, 0, 0, 1, 2, 3, 4);
        _totalScale = R.Of(1, 1, 1.3, 1.5, 1.5, 2);
        _totalBold = R.P(0.6);
        _totalOwnRow = R.P(0.07);
        _totalCentre = R.P(0.06);
        _totalFramed = R.P(0.2);
        _payLay = R.Of(0, 0, 0, 1, 1, 2, 3);
        _offPercentInLabel = R.P(0.6);
        _countPieces = R.P(0.6) || Regex.IsMatch(S.W("count"), "Qty|QTY|كمي|Kuantiti|Adet|Qt|unidad|Pezzi|Pieces|PIECES|قطع|تعداد کل|मात्रा", RegexOptions.IgnoreCase);
        _taxTable = _program.Contains("table") && P.Rates.Length > 0;
        if (c.Iso == "LB" || R.P(0.03) && S.M.Dec == 2) { _fxCur = c.Cur == "USD" ? "EUR" : "USD"; _fx = c.Iso == "LB" ? 89500 : (decimal)Math.Round(c.PerDollar * R.Real(0.97, 1.03), 4); if (_fx <= 1.2m) _fxCur = ""; }

        // ---- tail
        _ruleText = lines || R.P(0.6);
        _rule = R.Of('-', '-', '-', '=', '*', '_', '.');
        _blankRows = R.P(0.4);
        _markTop = R.P(0.6);
        _markCopies = R.P(0.6);
        _twice = R.P(0.03);
        _reprintTime = R.P(0.3);
        _custCopy = S.Lang is not "ur" && R.P(0.05);
        // Where the number has no label, no second number may stand beside it: a human could not tell them apart.
        _barcode = _noAt == NoAt.UnderBarcode || NumberPrinted && R.P(0.2);
        _barcodeIsNo = sole || R.P(0.7);
        _zatca = c.Iso is "SA" && R.P(0.8) || c.Iso is "JO" or "AE" or "BH" && P.Rates.Length > 0 && R.P(0.25);
        if (R.P(0.8)) _tail.Add(S.Both("thanks"));
        if (R.P(0.35)) _tail.Add(S.W("policy"));
        if (R.P(0.12)) _tail.Add(S.W("wifi") + ": " + R.Fill(R.Of("guest#### ", "########", "lumen@####")));
        if (R.P(0.08)) _tail.Add(S.W("survey") + " " + R.Fill("####-####-##"));
        if (R.P(0.12)) _tail.Add("www." + R.Of("lumenhill", "sevenalmonds", "bluefern") + ".example");
        if (R.P(0.15)) _tail.Add(R.Of("Powered by KasaPro v3.2.1", "Software: TillWise 0600 000 111", "SmartPOS 2.14", "@bluefern.shop"));
        if (R.P(0.12)) _tail.Add("saved");
        if (R.P(0.12)) _tail.Add("points");

        // ---- what the tables of the bench show
        Features.Add("number " + _noAt switch { NoAt.Meta => "labelled", NoAt.Title => "in the title row", NoAt.TitleMiddle => "in the middle of a title", NoAt.Foot => "at the bottom", NoAt.BesideDate => "beside the date, no label", NoAt.Alone => "alone, no label", NoAt.UnderBarcode => "under a barcode", NoAt.None => "none", _ => "order number only" });
        if (NumberPrinted) Features.Add("number form " + No.Form);
        Features.Add(P.Rates.Length == 0 ? "no tax" : P.TaxIncluded ? "tax included" : "tax added");
        Features.Add(P.Few ? "few round prices" : "many prices");
        Features.Add(P.Max <= 2 ? "baskets of 1-2" : P.Max >= 25 ? "baskets of 25-48" : P.Max > 8 ? "baskets of 4-22" : "baskets of 1-8");
        Features.Add("items " + new[] { "name qty price amount", "qty name amount", "name amount, qty below", "two rows", "code, then qty price off amount", "numbered, name amount", "amount first", "no line amount" }[_items]);
        Features.Add("money " + S.M.Dec + " decimals '" + S.M.Point + S.M.Group + "'");
        if (S.M.Digits != Digits.Latin) Features.Add("digits " + S.M.Digits);
        Features.Add("language " + S.Lang + (S.Lang2 == "" ? "" : "+" + S.Lang2));
        if (_program.StartsWith("TOTAL")) Features.Add("total before the breakdown");
        if (_totalOwnRow) Features.Add("total under its label");
        if (Has.KitchenToo) Features.Add("kitchen tickets too");
        if (Has.PreBillToo) Features.Add("pre-bills too");
        if (Has.SlipToo) Features.Add("card slips too");
        if (_fxCur != "") Features.Add("second currency");
        if (P.LineOffP > 0) Features.Add("line discounts");
        if (P.ServicePercent > 0) Features.Add("service charge");
        if (P.Coin > 0) Features.Add("cash rounding");
        if (!DatePrinted) Features.Add("no date");
        if (_zatca) Features.Add("tax QR");
        if (_twice) Features.Add("two copies in one job");
        if (_payLay == 3 || !_program.Contains("pay")) Features.Add("no payment rows");
    }

    static decimal Num(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Words for the total and the subtotal that a human cannot mix up.</summary>
    void ChooseTotals()
    {
        foreach (var lang in new[] { S.Lang, S.Lang2 }.Where(l => l != ""))
        {
            bool loose = R.P(0.35);
            string sub = R.Word(Words.Of(lang, loose ? "sub?" : "sub")), total;
            do total = R.Word(Words.Of(lang, loose ? "total!" : "total")); while (total.Equals(sub, StringComparison.OrdinalIgnoreCase));
            if (S.Caps && lang == S.Lang) (sub, total) = (S.Upper(sub), S.Upper(total));
            if (lang == S.Lang && R.P(0.06)) total = lang is "ar" or "fa" ? Stretch(total) : lang is "en" or "fr" && total.Length < 7 ? string.Join(" ", total.ToUpperInvariant().ToCharArray()) : total;
            if (lang == S.Lang) { S.Say("sub", sub); S.Say("total", total); }
            else { S.Say2("sub", sub); S.Say2("total", total); }
        }
    }

    /// <summary>المجموع as المجمـــوع.</summary>
    static string Stretch(string word)
    {
        int i = word.LastIndexOf('م');
        return i <= 0 || i + 1 >= word.Length ? word : word.Substring(0, i + 1) + "ـــ" + word.Substring(i + 1);
    }

    // ---------- the paper ----------

    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        for (int i = 0; i < _head.Count; i++) s.Line(_head[i], Al.Center, i == 0 && W >= 40 ? 1.4 : 1, i == 0);
        if (_blankRows) s.Blank();
        if (mark == Mark.Copy ? _markTop && _markCopies : mark != Mark.None) Banner(s, mark);
        Title(s, x, mark);
        Meta(s, x, mark);
        Rule(s);
        ItemTable(s, x);
        Rule(s);
        Foot(s, x, mark);
        if (_blankRows) s.Blank();
        Tail(s, x, mark);
        if (mark == Mark.Copy && !_markTop && _markCopies) Banner(s, mark);
        if (_custCopy && mark is Mark.None or Mark.Copy) s.Line(S.W("custcopy"), Al.Center);
        if (!_twice || !Numbered(mark)) return;
        // The customer's copy and the shop's copy in one print job.
        var again = s.Rows.ToList();
        s.Blank().Rule('-').Blank().Rows.AddRange(again);
    }

    void Rule(Sheet s) { if (_ruleText) s.Rule(_rule); else s.Blank(); }
    string Lab(string key, bool both = true) => (both && _bi is 1 or 4 ? S.Both(key) : S.W(key)) + _colon;

    void Title(Sheet s, Sale x, Mark mark)
    {
        string no = S.D(x.Number);
        if (Numbered(mark))
        {
            if (_noAt == NoAt.Title) { s.Line(S.W("inv") + (_colon == "" ? " " : _colon + " ") + no, Al.Center, 1.3, true); return; }
            if (_noAt == NoAt.TitleMiddle) { s.Line(string.Format(CultureInfo.InvariantCulture, _titleNo, no), Al.Center, 1, true); return; }
            if (_noAt == NoAt.Alone) { s.Line(no, Al.Center, 1.5, true); return; }
            if (_noAt == NoAt.BesideDate) { s.Pair(S.Date(x.Time) + (TimePrinted ? " " + S.Time(x.Time) : ""), no); return; }
        }
        else if (_noAt == NoAt.BesideDate) s.Line(S.Date(x.Time) + (TimePrinted ? " " + S.Time(x.Time) : ""));
        if (mark is Mark.None or Mark.Copy && _head.Count % 2 == 0) s.Line(S.Both("title"), Al.Center, 1, true);
    }

    void Meta(Sheet s, Sale x, Mark mark)
    {
        var rows = new List<(string key, string value)>();
        foreach (var k in _meta)
        {
            string? v = k switch
            {
                "inv" => Numbered(mark) ? S.D(x.Number) : null,
                "order" => _noAt == NoAt.OrderOnly ? (Numbered(mark) ? S.D(x.Number) : null) : S.D(x.Order.ToString()),
                "date" => S.Date(x.Time),
                "time" => S.Time(x.Time),
                "datetime" => S.Date(x.Time) + "  " + S.Time(x.Time),
                "cashier" => _cashier,
                "till" => S.D(_till),
                "shift" => S.D("1"),
                "table" => S.D(x.Table),
                "covers" => S.D(x.Covers.ToString()),
                "member" => S.D(x.Member),
                "trans" => S.D(x.Trans.ToString()),
                _ => S.W("dinein"),
            };
            if (v != null) rows.Add((k == "datetime" ? "date" : k, v));
        }
        if (mark == Mark.Refund && x.Of != null && NumberPrinted) rows.Add(("refundref", S.D(x.Of.Number)));
        if (mark == Mark.Copy && _reprintTime && _markCopies) rows.Add(("copy", S.Date(Clock) + " " + S.Time(Clock)));

        string One((string key, string value) q) => q.key == "dinein" ? q.value : Lab(q.key) + " " + q.value;
        if (_metaLay == 4 && rows.Count is >= 2 and <= 4 && _bi != 3)
        {
            // A little table: the labels in one row, the values under them.
            int w = W / rows.Count;
            if (rows.All(q => Sheet.Wide(q.value) < w && Sheet.Wide(S.W(q.key)) < w))
            {
                s.Cells(rows.Select((q, i) => new Cell(q.key == "dinein" ? "" : S.W(q.key), i * w, w)).ToArray());
                s.Cells(rows.Select((q, i) => new Cell(q.value, i * w, w)).ToArray());
                return;
            }
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var q = rows[i];
            if (_bi == 3 && q.key != "dinein") s.Triple(S.W(q.key), q.value, S.W2(q.key));
            else if (_metaLay == 1 && i + 1 < rows.Count && Sheet.Wide(One(q)) + Sheet.Wide(One(rows[i + 1])) + 2 <= W) s.Pair(One(q), One(rows[++i]));
            else if (_metaLay == 2 && q.key != "dinein") s.Pair(Lab(q.key), q.value);
            else if (_metaLay == 3 && q.key != "dinein" && Sheet.Wide(Lab(q.key)) < 15) s.Cells(new Cell(Lab(q.key), 0, 15), new Cell(q.value, 15, W - 15));
            else s.Line(One(q));
        }
    }

    // ---------- items ----------

    string Qty(Item it)
    {
        if (it.Weighed) return S.M.Star + Dec(it.Qty.ToString("0.000", CultureInfo.InvariantCulture)) + (_qtyForm is "0" or "PCS" ? S.Lang is "ar" ? " كغم" : " kg" : "");
        string n = it.Qty.ToString(CultureInfo.InvariantCulture);
        return _qtyForm switch
        {
            "0.00" or "0.000" => Dec(it.Qty.ToString(_qtyForm, CultureInfo.InvariantCulture)),
            "x" => "x" + S.D(n), "xafter" => S.D(n) + "x",
            "PCS" => S.D(n) + (S.Rtl ? "" : " PCS"),
            _ => S.D(n),
        };
    }
    string Dec(string s) => MoneyStyle.Script(S.M.Point == "" ? s : s.Replace(".", S.M.Point), S.M.Digits);
    string Money(decimal v, CurOn rank = CurOn.All) => S.M.Show(v, rank);

    void ItemTable(Sheet s, Sale x)
    {
        int qw = _qtyForm is "0" or "x" or "xafter" ? 5 : 8, aw = Math.Max(9, x.Items.Max(i => Sheet.Wide(Money(i.Net))) + 1), pw = Math.Max(8, x.Items.Max(i => Sheet.Wide(Money(i.Price))) + 1);
        if (x.Items.Any(i => i.Weighed)) qw = Math.Max(qw, 9);
        int lay = _items;
        if (lay is 0 or 6 or 7 && W - qw - aw - pw < 9) lay = 3; // no room for the name on such a row
        string h(string key) => _bi is 1 ? S.Both(key) : S.W(key);
        if (_header)
        {
            if (lay == 0) Fit(s, (S.W("hname"), 0, W - qw - pw - aw, Al.Start), (S.W("hqty"), W - qw - pw - aw, qw, Al.End), (S.W("hprice"), W - pw - aw, pw, Al.End), (S.W("hamt"), W - aw, aw, Al.End));
            else if (lay == 1) Fit(s, (S.W("hqty"), 0, qw, Al.Start), (h("hname"), qw + 1, W - qw - aw - 1, Al.Start), (S.W("hamt"), W - aw, aw, Al.End));
            else if (lay is 2 or 3 or 5) s.Pair(h("hname"), S.W("hamt"));
            else if (lay == 4) { s.Line(S.W("hcode") + " " + S.W("hname")); Fit(s, (S.W("hqty"), 0, qw, Al.End), (S.W("hprice"), qw, W / 4, Al.End), (S.W("hdisc"), qw + W / 4, W / 5, Al.End), (S.W("hamt"), W - aw, aw, Al.End)); }
            else if (lay == 6) Fit(s, (S.W("hamt"), 0, aw, Al.Start), (S.W("hprice"), aw, pw, Al.Start), (S.W("hqty"), aw + pw, qw, Al.Start), (S.W("hname"), aw + pw + qw, W - aw - pw - qw, Al.End));
            else Fit(s, (S.W("hname"), 0, W - qw - pw - 1, Al.Start), (S.W("hqty"), W - qw - pw, qw, Al.End), (S.W("hprice"), W - pw, pw, Al.End));
            Rule(s);
        }
        int n = 0;
        foreach (var it in x.Items) ItemRows(s, it, ++n, lay, qw, pw, aw);
    }

    /// <summary>A row of boxes; a text wider than its box is cut, as tills do.</summary>
    static void Fit(Sheet s, params (string text, int col, int width, Al al)[] cells) =>
        s.Cells(cells.Select(c => new Cell(Sheet.Wide(c.text) < c.width ? c.text : Cut(c.text, c.width - (c.al == Al.End ? 0 : 1)), c.col, c.width, c.al)).ToArray());
    static string Cut(string t, int w)
    {
        int i = 0, have = 0;
        while (i < t.Length && have + Sheet.Wide(t[i]) <= w) have += Sheet.Wide(t[i++]);
        return t.Substring(0, i).TrimEnd();
    }

    void ItemRows(Sheet s, Item it, int n, int lay, int qw, int pw, int aw)
    {
        string name = (it.Void ? S.W("void") + " " : "") + (_index || lay == 5 ? S.D(n + ". ") : "") + it.Name;
        // A line discount is taken off the amount in the tables with a column for it, else it has its own row.
        bool offRow = it.Off != 0 && lay != 4;
        string amount = Money(offRow ? it.Gross : it.Net) + (_taxLetter ? " " + "ABCDE"[Math.Max(0, Array.IndexOf(P.Rates, it.Rate))] : "");
        if (_taxLetter) aw += 2;
        string qty = Qty(it), price = Money(it.Price);
        void Named(int col, int width, params (string text, int col, int width, Al al)[] rest)
        {
            var parts = _nameWrap == 1 ? new List<string> { Cut(name, width - 1) } : Sheet.Wrap(name, width - 1);
            int with = _nameWrap == 2 ? parts.Count - 1 : 0;
            for (int i = 0; i < parts.Count; i++)
                Fit(s, (i == with ? rest : Array.Empty<(string, int, int, Al)>()).Prepend((parts[i], col, width, lay == 6 ? Al.End : Al.Start)).ToArray());
        }
        switch (lay)
        {
            case 0: Named(0, W - qw - pw - aw, (qty, W - qw - pw - aw, qw, Al.End), (price, W - pw - aw, pw, Al.End), (amount, W - aw, aw, Al.End)); break;
            case 1: Named(qw + 1, W - qw - aw - 1, (qty, 0, qw + 1, Al.Start), (amount, W - aw, aw, Al.End)); break;
            case 2:
            case 5:
                Named(0, W - aw, (amount, W - aw, aw, Al.End));
                if (it.Qty != 1) s.Line("   " + qty + (qty.StartsWith('x') || qty.EndsWith('x') ? " " : " x ") + price);
                break;
            case 3:
                s.Line(name);
                s.Pair("  " + qty + (qty.StartsWith('x') || qty.EndsWith('x') ? " " : " x ") + price, amount);
                break;
            case 4:
                s.Line((it.Code == "" ? "" : S.D(it.Code) + " ") + name);
                Fit(s, (qty, 0, qw, Al.End), (price, qw, W / 4, Al.End), (it.Off != 0 ? Money(it.Off) : _zeroRows ? Money(0) : "", qw + W / 4, W / 5, Al.End), (amount, W - aw, aw, Al.End));
                break;
            case 6: Named(aw + pw + qw, W - aw - pw - qw, (amount, 0, aw, Al.Start), (price, aw, pw, Al.Start), (qty, aw + pw, qw, Al.Start)); break;
            default: Named(0, W - qw - pw - 1, (qty, W - qw - pw, qw, Al.End), (price, W - pw, pw, Al.End)); break;
        }
        if (offRow) s.Pair("   " + S.W("linedisc"), Money(-it.Off));
        foreach (var e in it.Extras)
            if (e.Price is decimal p) s.Pair("   + " + e.Name, Money(p));
            else s.Line("   " + (_index ? "* " : "- ") + e.Name);
    }

    protected override string CodeOf(int good) => (_items == 4 ? 6250000000000L + good * 7919L % 99999 : good * 37 + 101).ToString();

    // ---------- the sums ----------

    void Amount(Sheet s, string label, string value, bool final = false)
    {
        double scale = final ? _totalScale : 1;
        bool bold = final && _totalBold;
        switch (_amounts)
        {
            case 1: s.Line(label + " " + value, Al.Start, scale, bold); break;
            case 2:
                // The labels stand beside the amounts, on the far half of the paper.
                int v = Math.Max(10, Sheet.Wide(value) + 1);
                if (scale > 1 || Sheet.Wide(label) > W - v) s.Pair(label, value, scale, bold);
                else s.Cells(scale, bold, new Cell(label, 0, W - v, Al.End), new Cell(value, W - v, v, Al.End));
                break;
            case 3 when scale == 1 && Sheet.Wide(label) + Sheet.Wide(value) + 4 <= W:
                s.Line(label + " " + new string('.', W - Sheet.Wide(label) - Sheet.Wide(value) - 2) + " " + value, Al.Start, 1, bold); break;
            case 4 when scale == 1 && Sheet.Wide(label) < W / 2 && Sheet.Wide(value) < W / 2 - 1:
                s.Cells(1, bold, new Cell(label, 0, W / 2), new Cell(value, W / 2, W / 2)); break;
            default: s.Pair(label, value, scale, bold); break;
        }
    }

    void Row(Sheet s, string key, decimal v, string extra = "")
    {
        if (_bi == 3) s.Triple(S.W(key) + extra, Money(v, CurOn.Foot), S.W2(key));
        else Amount(s, Lab(key).TrimEnd(':', ' ', '.', '-') + extra + _colon, Money(v, CurOn.Foot));
    }

    string Pc(decimal p) => S.D(p.ToString("0.##", CultureInfo.InvariantCulture)) + "%";

    void Foot(Sheet s, Sale x, Mark mark)
    {
        var steps = _program.Split(' ').ToList();
        // What changes the sum is always printed; a template without a place for it gets it before the total.
        void Need(string key, bool there) { if (there && !steps.Contains(key)) steps.Insert(steps.IndexOf("TOTAL"), key); }
        bool changes = x.Off != 0 || x.Service != 0 || x.Delivery != 0 || x.Stamp != 0 || x.Round != 0 || (!P.TaxIncluded && x.Tax != 0);
        Need("off", x.Off != 0); Need("svc", x.Service != 0); Need("deliv", x.Delivery != 0); Need("stamp", x.Stamp != 0);
        Need("tax", !P.TaxIncluded && x.Tax != 0); Need("round", x.Round != 0);
        foreach (var step in steps)
            switch (step)
            {
                case "count": Amount(s, Lab("count", false), S.D((_countPieces ? x.Pieces : x.Items.Count(i => !i.Void)).ToString())); break;
                case "sub": if (changes || _alwaysSub) Row(s, "sub", x.Sub); break;
                case "off": if (x.Off != 0 || _zeroRows) Row(s, "off", -x.Off, x.OffPercent is decimal p && _offPercentInLabel && x.Off != 0 ? " " + Pc(p) : ""); break;
                case "svc": if (x.Service != 0) Row(s, "svc", x.Service, " " + Pc(P.ServicePercent)); break;
                case "deliv": if (x.Delivery != 0 || _zeroRows && P.DeliveryP > 0) Row(s, "deliv", x.Delivery); break;
                case "stamp": if (x.Stamp != 0) Amount(s, S.Lang == "ar" ? "طابع جبائي" : "Timbre fiscal", Money(x.Stamp, CurOn.Foot)); break;
                case "round": if (x.Round != 0 || _zeroRows && P.Coin > 0) Row(s, "round", x.Round); break;
                case "net": if (x.Tax != 0) Row(s, "net", x.Net); break;
                case "tax": if (x.Taxes.Count > 0) Taxes(s, x); break;
                case "incl": if (x.Tax != 0) Amount(s, S.W("taxinc") + " " + (x.Taxes.Count == 1 ? Pc(x.Taxes[0].Rate) : ""), Money(x.Tax)); break;
                case "TOTAL": Total(s, x); break;
                case "fx":
                    if (_fxCur == "" || x.Total == 0) break;
                    Amount(s, string.Format(CultureInfo.InvariantCulture, S.W("fx"), _fxCur), _fxCur + " " + (x.Total / _fx).ToString("0.00", CultureInfo.InvariantCulture));
                    if (_zeroRows) Amount(s, S.W("rate"), "1 " + _fxCur + " = " + _fx.ToString("0.####", CultureInfo.InvariantCulture));
                    break;
                case "pay": if (mark is Mark.None or Mark.Copy or Mark.Refund) PayRows(s, x); break;
                case "table": if (_taxTable && x.Tax != 0) TaxTable(s, x); break;
            }
        if (mark == Mark.PreBill) s.Line(S.W("prebillnote"), Al.Center, 1, true);
        if (mark == Mark.Quote) s.Line(S.W("quotenote"), Al.Center);
    }

    void Taxes(Sheet s, Sale x)
    {
        foreach (var t in x.Taxes)
            if (P.Halves)
            {
                Amount(s, "CGST " + Pc(t.Rate / 2), Money(t.Tax / 2, CurOn.Foot));
                Amount(s, "SGST " + Pc(t.Rate / 2), Money(t.Tax / 2, CurOn.Foot));
            }
            else Row(s, "tax", t.Tax, " " + Pc(t.Rate));
    }

    void Total(Sheet s, Sale x)
    {
        string value = Money(x.Total, CurOn.Total);
        if (_totalFramed && _ruleText) s.Rule('=');
        if (_bi == 4) s.Line(S.Both("total"), Al.Start, 1, _totalBold);
        if (_totalOwnRow || _bi == 4)
        {
            if (_bi != 4) s.Line(Lab("total"), Al.Center, _totalScale, _totalBold);
            s.Line(value, _bi == 4 ? Al.End : Al.Center, Math.Max(1.5, _totalScale), true);
        }
        else if (_bi == 3) s.Triple(S.W("total"), value, S.W2("total"), Math.Min(1.3, _totalScale), _totalBold);
        else if (_totalCentre) s.Line(Lab("total") + " " + value, Al.Center, _totalScale, _totalBold);
        else Amount(s, Lab("total"), value, true);
        if (_totalFramed && _ruleText) s.Rule('=');
    }

    void PayRows(Sheet s, Sale x)
    {
        if (_payLay == 3 || x.Paid.Count == 0) return;
        if (_payLay == 2) { Amount(s, S.W("paid") + _colon, string.Join(" + ", x.Paid.Select(p => S.W(p.how)))); return; }
        if (_payLay == 1 && x.Paid.Count == 1) Row(s, "paid", x.Paid[0].amount);
        else foreach (var (how, amount) in x.Paid) Row(s, how, amount);
        if (x.Change != 0 || _zeroRows) Row(s, "change", x.Change);
    }

    void TaxTable(Sheet s, Sale x)
    {
        int w = W / 4;
        Rule(s);
        Fit(s, (S.W("hrate"), 0, w, Al.Start), (S.W("hnet"), w, w, Al.End), (S.W("htax"), 2 * w, w, Al.End), (S.W("hgross"), 3 * w, W - 3 * w, Al.End));
        foreach (var t in x.Taxes)
            Fit(s, (Pc(t.Rate), 0, w, Al.Start), (S.M.Plain(t.Net), w, w, Al.End), (S.M.Plain(t.Tax), 2 * w, w, Al.End), (S.M.Plain(t.Net + t.Tax), 3 * w, W - 3 * w, Al.End));
    }

    // ---------- the bottom ----------

    void Tail(Sheet s, Sale x, Mark mark)
    {
        if (_noAt == NoAt.Foot && Numbered(mark)) s.Line(S.W("inv") + (_colon == "" ? " " : _colon + " ") + S.D(x.Number), Al.Center);
        foreach (var t in _tail)
            if (t == "saved") { decimal off = x.Off + x.Items.Sum(i => i.Off); if (off > 0) s.Line(S.W("saved") + " " + Money(off, CurOn.Foot), Al.Center); }
            else if (t == "points")
            {
                int got = (int)Math.Max(1, Math.Floor(x.Total / (decimal)S.C.Few));
                s.Line(S.W("earned") + ": " + S.D(got.ToString()), Al.Center);
                s.Line(S.W("balance") + ": " + S.D((got + x.Member.Length * 40).ToString()), Al.Center);
            }
            else s.Line(t, Al.Center);
        if (_barcode && Numbered(mark))
        {
            string code = _barcodeIsNo ? x.Number : x.Trans.ToString().PadLeft(12, '0');
            s.Codes.Add(code);
            if (_noAt == NoAt.UnderBarcode || _zeroRows) s.Line(_barcodeIsNo ? code : "* " + code + " *", Al.Center);
        }
        if (_zatca && Numbered(mark)) s.Codes.Add(TaxQr(_head[0], x));
        else if (_tail.Count > 3 && NumberPrinted) s.Codes.Add("https://bluefern.example/r?b=" + x.Trans);
    }

    /// <summary>The Saudi tax QR: tag, length, value for the seller, his tax number, the time, the total and the tax, in base64.</summary>
    public static string TaxQr(string seller, Sale x)
    {
        var o = new List<byte>();
        void Tag(byte tag, string v) { var b = Encoding.UTF8.GetBytes(v); o.Add(tag); o.Add((byte)b.Length); o.AddRange(b); }
        Tag(1, seller);
        Tag(2, "300000012300003");
        Tag(3, x.Time.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + (x.Id % 2 == 0 ? "Z" : ""));
        Tag(4, x.Total.ToString("0.00##", CultureInfo.InvariantCulture));
        Tag(5, x.Tax.ToString("0.00##", CultureInfo.InvariantCulture));
        return Convert.ToBase64String(o.ToArray());
    }
}
