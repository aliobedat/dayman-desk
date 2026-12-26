using System.Globalization;

namespace DaymanDesk.ReceiptLab;

// Templates written by hand, each for a printing habit the random till does not have. Invented shops only.

/// <summary>A restaurant in the USA: guest check with suggested tips, a printed tip on some, blank lines to fill in.</summary>
sealed class UsDiner : Shop
{
    readonly bool _tips = false, _suggest, _blank;
    public UsDiner(int seed, double noise, Way? way) : base(seed, "us-diner", DaymanDesk.ReceiptLab.Country.Of("US"), noise, way)
    {
        W = R.Of(40, 42, 48);
        Stock("food", false);
        Taxed(false, R.Of(8.25m, 7, 6.5m));
        Baskets(1, 7, 0.1);
        Counts(NoForm.Plain, R.Int(1000, 9000), step: R.Of(1, 3));
        S.M.On = R.Of(CurOn.Never, CurOn.Foot, CurOn.All);
        _tips = R.P(0.4); _suggest = R.P(0.6); _blank = !_tips && R.P(0.5);
        Features.Add("tips");
    }
    protected override void AddUp(Sale x, Sale? like)
    {
        base.AddUp(x, like);
        if (!_tips || x.Total <= 0 || !x.Paid.Any(p => p.how == "card")) return;
        x.Extra = Bare(S.M.Round(x.Total * 0.18m));
        decimal tip = S.M.Round(x.Total * 0.18m);
        x.Stamp = tip;                       // the tip is part of what was charged
        x.Total += tip;
        x.Paid.Clear(); x.Paid.Add(("card", x.Total)); x.Change = 0;
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("OSPREY LANE DINER", Al.Center, 1.4, true).Line("448 North Quarry Road", Al.Center).Line("Dayton, OH 45402", Al.Center).Line("(212) 555-0142", Al.Center).Blank();
        Banner(s, mark);
        s.Pair("Server: Dana", S.Date(x.Time));
        s.Pair("Table " + x.Table + "/1", S.Time(x.Time));
        s.Pair("Guests: " + x.Covers, Numbered(mark) ? "#" + x.Number : "");
        s.Rule();
        foreach (var i in x.Items)
        {
            s.Pair((i.Void ? "VOID " : "") + (i.Weighed ? i.Qty.ToString("0.00") + " lb " : i.Qty + " ") + i.Name, Cash(i.Net));
            foreach (var e in i.Extras) s.Pair("    " + e.Name, e.Price is decimal p ? Cash(p) : "");
        }
        s.Blank().Pair("Subtotal", Cash(x.Sub, CurOn.Foot));
        if (x.Off != 0) s.Pair("Comp/Disc", Cash(-x.Off, CurOn.Foot));
        s.Pair("Tax", Cash(x.Tax, CurOn.Foot));
        if (x.Stamp != 0) s.Pair("Total before tip", Cash(x.Total - x.Stamp, CurOn.Foot)).Pair("Tip", Cash(x.Stamp, CurOn.Foot));
        s.Pair(x.Stamp != 0 ? "TOTAL CHARGED" : "Total", Cash(x.Total, CurOn.Total), 1.5, true);
        if (Numbered(mark) && x.Paid.Count > 0)
        {
            foreach (var (how, amount) in x.Paid) s.Pair(how == "cash" ? "Cash" : "Visa xx" + 4000 + x.Id, Cash(amount, CurOn.Foot));
            if (x.Change != 0) s.Pair("Change", Cash(x.Change, CurOn.Foot));
        }
        if (_blank) s.Blank().Line("Tip   ______________").Blank().Line("Total ______________").Blank().Line("X ___________________________");
        if (_suggest && x.Stamp == 0)
        {
            s.Blank().Line("Suggested Tip:", Al.Center);
            foreach (int p in new[] { 18, 20, 22 }) s.Line($"{p}% is {Bare(S.M.Round(x.Sub * p / 100))}", Al.Center);
        }
        if (mark == Mark.PreBill) s.Line("GUEST CHECK - PLEASE PAY YOUR SERVER", Al.Center);
        s.Line("Thank You! Come back y'all", Al.Center);
    }
}

/// <summary>A Turkish fiscal printer: %rate beside the name, a star before each amount, the slip number starts again after each Z.</summary>
sealed class TrFiscal : Shop
{
    readonly int _z;
    public TrFiscal(int seed, double noise, Way? way) : base(seed, "tr-fiscal", DaymanDesk.ReceiptLab.Country.Of("TR"), noise, way)
    {
        W = R.Of(32, 40);
        Stock(R.Of("shop", "food"), R.P(0.3));
        Taxed(true, R.P(0.5) ? new[] { 1m, 10, 20 } : new[] { 10m });
        Baskets(1, 9, 0.25);
        S.M.Star = "*"; S.M.On = CurOn.Never; S.M.Point = ","; S.M.Group = R.Of("", ".");
        Counts(NoForm.Padded, 1, 4);
        No.Daily = true;
        S.DateFormat = "dd/MM/yyyy"; S.TimeFormat = "HH:mm";
        _z = R.Int(12, 990);
        Features.Add("daily number");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("MAVİ NARLIK GIDA LTD. ŞTİ.", Al.Center).Line("Liman Mah. Gül Sok. 5/3", Al.Center).Line("İZMİR", Al.Center).Line("KEMERALTI V.D. 555 000 4418", Al.Center).Blank();
        Banner(s, mark);
        s.Pair("TARİH : " + S.Date(x.Time), "SAAT : " + S.Time(x.Time));
        if (Numbered(mark)) s.Line("FİŞ NO : " + x.Number);
        s.Blank();
        foreach (var i in x.Items)
        {
            if (i.Qty != 1) s.Line((i.Weighed ? i.Qty.ToString("0.000").Replace('.', ',') + " KG X " : i.Qty + " AD X ") + Bare(i.Price));
            s.Pair((i.Void ? "SATIR İPT. " : "") + i.Name + "  %" + i.Rate.ToString("00"), Cash(i.Gross));
            if (i.Off != 0) s.Pair("İNDİRİM", Cash(-i.Off));
        }
        s.Rule();
        if (x.Off != 0) s.Pair("ARA TOPLAM", Cash(x.Sub)).Pair("İSKONTO", Cash(-x.Off));
        s.Pair("TOPKDV", Cash(x.Tax));
        s.Pair("TOPLAM", Cash(x.Total), 1.5, true);
        s.Rule();
        if (Numbered(mark)) foreach (var (how, amount) in x.Paid) s.Pair(how == "cash" ? "NAKİT" : "KREDİ", Cash(amount));
        if (x.Change != 0) s.Pair("PARA ÜSTÜ", Cash(x.Change));
        s.Line("KASİYER : 02  KASA NO : 1").Blank();
        s.Pair("EKÜ NO : 0001", "Z NO : " + (_z + x.Time.DayOfYear % 7).ToString("0000"));
        s.Line("MF AB 00005512", Al.Center, 1, true);
    }
}

/// <summary>A French supermarket: rate codes beside the amounts, "Solde" for the payable, a tax table with codes.</summary>
sealed class FrTicket : Shop
{
    public FrTicket(int seed, double noise, Way? way) : base(seed, "fr-ticket", DaymanDesk.ReceiptLab.Country.Of("FR"), noise, way, "fr")
    {
        W = R.Of(40, 42);
        Stock("shop", false);
        Taxed(true, 5.5m, 20m);
        Baskets(1, 14, 0.12);
        P.LineOffP = 0.08;
        S.M.Point = ","; S.M.Group = " "; S.M.On = CurOn.Total; S.M.Cur = "€"; S.M.At = CurAt.After;
        Counts(NoForm.Plain, R.Int(100, 9000));
        Features.Add("rate codes");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("SUPERETTE LA MIRABELLE BLEUE", Al.Center, 1, true).Line("3 place du Marché Neuf 44000 Nantes", Al.Center).Line("Tél 04 00 00 18 22", Al.Center).Line("Du lundi au samedi 8h30 - 20h00", Al.Center);
        Banner(s, mark);
        s.Rule('=');
        foreach (var i in x.Items)
        {
            s.Pair(i.Name, Bare(i.Gross) + (i.Rate == 20 ? "  2" : "  1"));
            if (i.Weighed) s.Line("     " + i.Qty.ToString("0.000").Replace('.', ',') + " kg x " + Bare(i.Price) + " €/kg");
            else if (i.Qty != 1) s.Line("     " + i.Qty + " x " + Bare(i.Price));
            if (i.Off != 0) s.Pair("  Remise fidélité", Bare(-i.Off) + "   ");
        }
        s.Rule('=');
        if (x.Off != 0) s.Pair("Sous-total", Bare(x.Sub)).Pair("Bon de réduction", Bare(-x.Off));
        s.Pair(x.Pieces + " article(s)      SOLDE", Cash(x.Total, CurOn.Total), 1, true);
        if (Numbered(mark)) foreach (var (how, amount) in x.Paid) s.Pair(how == "cash" ? "ESPECES" : how == "card" ? "CARTE BANCAIRE EMV" : "TITRE RESTAURANT", Bare(amount));
        if (x.Change != 0) s.Pair("RENDU", Bare(x.Change));
        s.Blank().Cells(new Cell("Code", 0, 6), new Cell("Taux", 6, 8), new Cell("H.T.", 14, 9, Al.End), new Cell("T.V.A.", 23, 8, Al.End), new Cell("T.T.C.", 31, W - 31, Al.End));
        foreach (var t in x.Taxes) s.Cells(new Cell(t.Rate == 20 ? "2" : "1", 0, 6), new Cell(t.Rate.ToString("0.0").Replace('.', ',') + "%", 6, 8), new Cell(Bare(t.Net), 14, 9, Al.End), new Cell(Bare(t.Tax), 23, 8, Al.End), new Cell(Bare(t.Net + t.Tax), 31, W - 31, Al.End));
        s.Cells(new Cell("Total", 0, 14), new Cell(Bare(x.Net), 14, 9, Al.End), new Cell(Bare(x.Tax), 23, 8, Al.End), new Cell(Bare(x.Net + x.Tax), 31, W - 31, Al.End));
        s.Blank();
        if (Numbered(mark)) s.Line($"Magasin 0417  Caisse 003  Ticket {x.Number}");
        s.Line("Le " + S.Date(x.Time) + " à " + S.Time(x.Time) + "  Hôtesse 12");
        s.Line("MERCI DE VOTRE VISITE", Al.Center);
        s.Codes.Add("0417003" + x.Trans.ToString().PadLeft(10, '0'));
    }
}

/// <summary>A Saudi simplified tax invoice: a bilingual table with two header rows, long bilingual labels for the sums, the tax QR.</summary>
sealed class SaTax : Shop
{
    public SaTax(int seed, double noise, Way? way) : base(seed, "sa-tax-invoice", DaymanDesk.ReceiptLab.Country.Of("SA"), noise, way, "ar+en")
    {
        W = 48;
        Stock(R.Of("food", "shop", "care"), R.P(0.25));
        Taxed(R.P(0.5), 15);
        Baskets(1, 8, 0.2);
        P.OffP = 0.15;
        S.M.On = CurOn.Never;
        Counts(R.Of(NoForm.Plain, NoForm.Padded, NoForm.Prefix), R.Int(1, 60000), 6, "INV");
        Features.Add("tax QR");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("شركة نجمة الندى للمأكولات", Al.Center, 1.3, true).Line("Dew Star Foods Co.", Al.Center).Line("الرياض - شارع النخيل", Al.Center);
        s.Line("رقم التسجيل الضريبي : 300000417700003", Al.Center);
        if (mark is Mark.None or Mark.Copy) s.Line("فاتورة ضريبية مبسطة", Al.Center, 1.2, true).Line("Simplified Tax Invoice", Al.Center);
        Banner(s, mark);
        if (Numbered(mark)) s.Triple("رقم الفاتورة", N(x.Number), "Invoice No");
        s.Triple("التاريخ", S.Date(x.Time) + " " + S.Time(x.Time), "Date");
        s.Rule();
        s.Cells(new Cell("الصنف", 0, 20), new Cell("الكمية", 20, 7, Al.Center), new Cell("السعر", 27, 10, Al.Center), new Cell("الإجمالي", 37, 11, Al.End));
        s.Cells(new Cell("Item", 0, 20), new Cell("Qty", 20, 7, Al.Center), new Cell("Price", 27, 10, Al.Center), new Cell("Total", 37, 11, Al.End));
        s.Rule();
        foreach (var i in x.Items)
            s.Cells(new Cell(i.Name.Length > 19 ? i.Name.Substring(0, 19) : i.Name, 0, 20), new Cell(N(i.Qty), 20, 7, Al.Center), new Cell(Bare(i.Price), 27, 10, Al.Center), new Cell(Bare(i.Net), 37, 11, Al.End));
        s.Rule();
        if (x.Off != 0) s.Pair("الخصم Discount", Bare(x.Off));
        s.Line("الإجمالي الخاضع للضريبة (غير شامل ضريبة القيمة المضافة)").Pair("Total Taxable (Excluding VAT)", Bare(x.Net));
        s.Pair("مجموع ضريبة القيمة المضافة 15% VAT", Bare(x.Tax));
        s.Line("إجمالي المبلغ المستحق", Al.Start, 1, true).Pair("Total Amount Due", Bare(x.Total), 1, true);
        if (Numbered(mark)) foreach (var (how, amount) in x.Paid) s.Pair(how == "cash" ? "نقدي Cash" : "شبكة Mada", Bare(amount));
        if (x.Change != 0) s.Pair("المتبقي Change", Bare(x.Change));
        s.Line("شكرا لزيارتكم", Al.Center);
        if (Numbered(mark)) s.Codes.Add(Till.TaxQr("شركة نجمة الندى للمأكولات", x));
    }
}

/// <summary>A Jordanian grocery: the required, paid and returned amounts stand side by side under their three labels.</summary>
sealed class JoGrocer : Shop
{
    public JoGrocer(int seed, double noise, Way? way) : base(seed, "jo-grocer", DaymanDesk.ReceiptLab.Country.Of("JO"), noise, way, "ar")
    {
        W = R.Of(42, 48);
        Stock("shop", R.P(0.3));
        Baskets(1, 12, 0.2);
        P.OffP = 0.15;
        S.M.On = CurOn.Never; S.M.Dec = 3; if (S.M.Point == ",") S.M.Point = ".";
        Counts(R.Of(NoForm.Plain, NoForm.Plain, NoForm.Padded), R.Int(100, 90000));
        Features.Add("total, paid and change side by side");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("سوبرماركت سنابل الوادي", Al.Center, 1.5, true).Line("إربد - شارع 15 - 0705550114", Al.Center);
        Banner(s, mark);
        s.Pair((Numbered(mark) ? "فاتورة نقدية : " + N(x.Number) : ""), S.Date(x.Time));
        s.Pair("الكاشير : هبة", S.Time(x.Time));
        s.Rule('=');
        s.Cells(new Cell("المادة", 0, W - 26), new Cell("الكمية", W - 26, 8, Al.End), new Cell("السعر", W - 18, 8, Al.End), new Cell("المجموع", W - 10, 10, Al.End));
        foreach (var i in x.Items)
            s.Cells(new Cell(i.Name.Length > W - 27 ? i.Name.Substring(0, W - 27) : i.Name, 0, W - 26), new Cell(N(i.Qty, i.Weighed ? "0.000" : "0"), W - 26, 8, Al.End), new Cell(Bare(i.Price), W - 18, 8, Al.End), new Cell(Bare(i.Net), W - 10, 10, Al.End));
        s.Rule('=');
        s.Pair("عدد المواد : " + N(x.Items.Count.ToString()), "المجموع : " + Bare(x.Sub));
        if (x.Off != 0) s.Pair("", "الخصم : " + Bare(x.Off));
        int c = W / 3;
        if (Numbered(mark))
        {
            s.Cells(1, true, new Cell("المطلوب", 0, c, Al.Center), new Cell("المدفوع", c, c, Al.Center), new Cell("الباقي", 2 * c, c, Al.Center));
            s.Cells(1.3, true, new Cell(Bare(x.Total), 0, c, Al.Center), new Cell(Bare(Given(x)), c, c, Al.Center), new Cell(Bare(x.Change), 2 * c, c, Al.Center));
        }
        else s.Pair("المطلوب", Bare(x.Total), 1.3, true);
        s.Line("البضاعة المباعة ترد خلال 3 أيام", Al.Center);
    }
}

/// <summary>A fuel station: litres at a price with three decimals, one line, plate and pump numbers.</summary>
sealed class Fuel : Shop
{
    readonly decimal _perLitre;
    public Fuel(int seed, double noise, Way? way) : base(seed, "fuel", DaymanDesk.ReceiptLab.Country.Of("AE"), noise, way, "en")
    {
        W = 40;
        Stock("tool", false);
        Taxed(true, 5);
        Baskets(1, 1, 1);
        P.QtyP = 0; P.OffP = 0; P.LineOffP = 0;
        _perLitre = R.Of(2.98m, 3.05m, 2.79m);
        Counts(NoForm.Plain, R.Int(100000, 900000), step: 4);
        Features.Add("one line by the litre");
    }
    protected override void AddUp(Sale x, Sale? like)
    {
        if (like == null) { var i = x.Items[0]; i.Name = T.Of("Super 98", "Special 95", "Diesel"); i.Weighed = true; i.Price = _perLitre; i.Qty = T.P(0.5) ? S.M.Round(T.Of(20m, 50, 100, 30) / _perLitre) : Math.Round((decimal)T.Real(8, 70), 2); i.Gross = S.M.Round(i.Qty * i.Price); i.Extras.Clear(); }
        base.AddUp(x, like);
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        var i = x.Items[0];
        s.Line("COPPER REED FUEL STATION 0117", Al.Center, 1, true).Line("Emirates Rd Exit 58, Sharjah", Al.Center).Line("TRN 100000417700003", Al.Center).Line("TAX INVOICE", Al.Center);
        Banner(s, mark);
        if (Numbered(mark)) s.Line("Receipt No. : " + x.Number);
        s.Line("Date        : " + S.Date(x.Time) + " " + S.Time(x.Time)).Line("Pump / Nozzle: " + x.Covers + " / 2").Line("Attendant   : 20417").Line("Plate       : B " + x.Member);
        s.Blank().Line(i.Name, Al.Start, 1.2, true).Pair("Volume", N(i.Qty, "0.00") + " L").Pair("Price / L", N(_perLitre, "0.00")).Blank();
        s.Pair("Net amount", Bare(x.Net)).Pair("VAT 5%", Bare(x.Tax)).Pair("TOTAL AED", Bare(x.Total), 1.4, true);
        if (Numbered(mark)) s.Pair(PaidBy(x, "CASH", "CARD", "FLEET CARD"), Bare(Given(x)));
        if (x.Change != 0) s.Pair("CHANGE", Bare(x.Change));
        s.Line("Drive safely", Al.Center);
    }
}

/// <summary>An Indian shop: tax codes for goods, two half taxes, round-off, the total in words.</summary>
sealed class InGst : Shop
{
    public InGst(int seed, double noise, Way? way) : base(seed, "in-gst", DaymanDesk.ReceiptLab.Country.Of("IN"), noise, way, "en")
    {
        W = 48;
        Stock(R.Of("shop", "care", "tool"), R.P(0.2));
        Taxed(false, R.Of(5m, 12, 18));
        P.Halves = true; P.Coin = 1;
        Baskets(1, 9, 0.15);
        S.M.On = R.Of(CurOn.Never, CurOn.Total); S.M.Group = ",";
        Counts(R.Of(NoForm.Prefix, NoForm.YearSlash, NoForm.Plain), R.Int(1, 5000), 4, "GST/");
        Features.Add("amount in words");
    }
    static string Say(int n)
    {
        string[] ones = { "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen" };
        string[] tens = { "", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety" };
        if (n >= 100000) return (Say(n / 100000) + " Lakh " + Say(n % 100000)).Trim();
        if (n >= 1000) return (Say(n / 1000) + " Thousand " + Say(n % 1000)).Trim();
        if (n >= 100) return (ones[n / 100] + " Hundred " + Say(n % 100)).Trim();
        return n < 20 ? ones[n] : (tens[n / 10] + " " + ones[n % 10]).Trim();
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("BLUEFERN TRADERS", Al.Center, 1.4, true).Line("Plot 112, Sector 21, Jaipur", Al.Center).Line("GSTIN : 08AAAAA0417A1Z5", Al.Center).Line("Phone : 98000 00417", Al.Center);
        Banner(s, mark);
        s.Rule();
        s.Pair(Numbered(mark) ? "Bill No : " + x.Number : "Bill", "Date : " + S.Date(x.Time));
        s.Pair("Customer : CASH", "Time : " + S.Time(x.Time));
        s.Rule();
        s.Cells(new Cell("Particulars", 0, 18), new Cell("HSN", 18, 6), new Cell("Qty", 24, 5, Al.End), new Cell("Rate", 29, 9, Al.End), new Cell("Amount", 38, 10, Al.End));
        s.Rule();
        foreach (var i in x.Items)
            s.Cells(new Cell(i.Name.Length > 17 ? i.Name.Substring(0, 17) : i.Name, 0, 18), new Cell((1000 + i.Name.Length * 97 % 8999).ToString(), 18, 6), new Cell(N(i.Qty, i.Weighed ? "0.00#" : "0"), 24, 5, Al.End), new Cell(Bare(i.Price), 29, 9, Al.End), new Cell(Bare(i.Net), 38, 10, Al.End));
        s.Rule();
        s.Pair("Total Qty : " + x.Pieces, Bare(x.Sub));
        if (x.Off != 0) s.Pair("Less : Discount", Bare(-x.Off));
        foreach (var t in x.Taxes) s.Pair($"Add : CGST @ {t.Rate / 2:0.##}%", Bare(t.Tax / 2)).Pair($"Add : SGST @ {t.Rate / 2:0.##}%", Bare(t.Tax / 2));
        if (x.Round != 0) s.Pair("Round Off", (x.Round > 0 ? "+" : "") + Bare(x.Round));
        s.Rule().Pair("Net Payable", Cash(x.Total, CurOn.Total), 1.3, true).Rule();
        if (x.Total > 0) s.Line("Rupees " + Say((int)x.Total) + " Only");
        if (Numbered(mark)) s.Line("Paid by : " + PaidBy(x, "CASH", "CARD", "UPI"));
        s.Line("E. & O.E.").Line("Goods once sold will not be taken back", Al.Center);
    }
}

/// <summary>A laundry: a ticket with the day the clothes are ready (a second date, in the future) and what is still to pay.</summary>
sealed class Laundry : Shop
{
    public Laundry(int seed, double noise, Way? way) : base(seed, "laundry", DaymanDesk.ReceiptLab.Country.Of("KW"), noise, way, "en+ar")
    {
        W = 42;
        Stock("serv", true);
        Baskets(1, 5, 0.3);
        S.M.On = CurOn.Total;
        Counts(NoForm.Plain, R.Int(300, 9000));
        Features.Add("a second date");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("SANDGROUSE LAUNDRY", Al.Center, 1.4, true).Line("مصبغة غيمة", Al.Center, 1.2).Line("Tel: 2555 0417", Al.Center);
        Banner(s, mark);
        if (Numbered(mark)) s.Line("TICKET " + N(x.Number), Al.Center, 1.5, true);
        s.Pair("Received " + S.Date(x.Time), S.Time(x.Time));
        s.Pair("Ready on " + S.Date(x.Time.AddDays(2)), "6:00 PM");
        s.Line("Customer : " + x.Member);
        s.Rule();
        foreach (var i in x.Items) s.Pair(N(i.Qty, "0") + " " + i.Name, Bare(i.Net));
        s.Rule();
        s.Pair("Pieces القطع", N(x.Pieces.ToString()));
        if (x.Off != 0) s.Pair("Discount الخصم", Bare(-x.Off));
        s.Pair("Total المجموع", Cash(x.Total, CurOn.Total), 1.3, true);
        if (Numbered(mark)) s.Line(x.Id % 3 == 0 ? "PAY ON COLLECTION" : "PAID - " + PaidBy(x, "CASH", "K-NET", "LINK"), Al.Center);
        s.Line("Not responsible for items left over 30 days", Al.Center);
    }
}

/// <summary>A burger counter: the order number is the biggest thing on the paper, the invoice number is small at the bottom.</summary>
sealed class BigOrder : Shop
{
    public BigOrder(int seed, double noise, Way? way) : base(seed, "big-order-number", DaymanDesk.ReceiptLab.Country.Of("JO"), noise, way, "ar|en")
    {
        W = 42;
        Stock("food", R.P(0.4));
        Taxed(true, R.Of(8m, 16));
        Baskets(1, 6, 0.2);
        P.ExtraP = 0.3;
        S.M.On = CurOn.Never; S.M.Dec = 3; if (S.M.Point == ",") S.M.Point = ".";
        Counts(R.Of(NoForm.Plain, NoForm.Padded, NoForm.DateCode), R.Int(2000, 300000), 7, "yyMMdd");
        Has.KitchenToo = R.P(0.3);
        Features.Add("a big order number too");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        bool ar = S.Rtl;
        s.Line(ar ? "رقم طلبك" : "YOUR ORDER", Al.Center).Line(N(x.Order.ToString()), Al.Center, 3, true);
        s.Line(ar ? "برجر الهدهد الأزرق" : "COPPER REED BURGERS", Al.Center, 1.2, true).Line(ar ? "عمان - الدوار الثالث" : "Amman - 3rd circle", Al.Center);
        Banner(s, mark);
        s.Line(S.W("dinein"), Al.Center, 1.3);
        s.Rule();
        foreach (var i in x.Items)
        {
            s.Pair(N(i.Qty, "0") + "  " + i.Name, Bare(i.Net));
            foreach (var e in i.Extras) s.Pair("     + " + e.Name, e.Price is decimal p ? Bare(p) : "");
        }
        s.Rule();
        if (x.Off != 0) s.Pair(ar ? "خصم" : "Offer", Bare(-x.Off));
        s.Pair(ar ? "الإجمالي" : "Total", Bare(x.Total), 1.6, true);
        s.Pair((ar ? "الضريبة" : "Tax incl.") + " " + N(P.Rates[0]) + "%", Bare(x.Tax));
        if (Numbered(mark)) s.Pair(PaidBy(x, S.W("cash"), S.W("card"), S.W("wallet")), Bare(Given(x)));
        if (x.Change != 0) s.Pair(ar ? "الباقي" : "Change", Bare(x.Change));
        s.Blank();
        if (Numbered(mark)) s.Line((ar ? "فاتورة رقم " : "Inv. ") + N(x.Number) + "  " + S.Date(x.Time) + " " + S.Time(x.Time), Al.Center);
    }
}

/// <summary>An old DOS till: no words at all, a rule and the sum under it.</summary>
sealed class NoWords : Shop
{
    readonly bool _date;
    public NoWords(int seed, double noise, Way? way) : base(seed, "no-words", DaymanDesk.ReceiptLab.Country.Of(new Rnd(seed).Of("JO", "KW", "IQ", "EG")), noise, way, "ar", true)
    {
        W = 32;
        Stock(R.Of("food", "shop"), R.P(0.5));
        P.Rates = Array.Empty<decimal>(); P.OffP = 0; P.LineOffP = 0; P.ExtraP = 0; Has.Zero = 0;
        Baskets(2, 7, 0);
        S.M.On = CurOn.Never; if (S.M.Dec == 0) { S.M.Group = R.Of("", ""); } else if (S.M.Point is "," or "٫") S.M.Point = ".";
        Counts(NoForm.Plain, R.Int(10, 9000));
        _date = R.P(0.8);
        DatePrinted = TimePrinted = _date;
        Has.Quote = 0;
        Features.Add("no words at all");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("محلات نجمة الندى", Al.Center);
        Banner(s, mark);
        if (Numbered(mark)) s.Pair(N(x.Number), _date ? S.Date(x.Time) + " " + S.Time(x.Time) : "");
        s.Rule();
        foreach (var i in x.Items) s.Pair((i.Qty == 1 ? "" : N(i.Qty) + " ") + i.Name, Bare(i.Net));
        s.Rule();
        s.Pair("", Bare(x.Total), 1.5, true);
        if (Numbered(mark) && x.Change != 0) s.Pair("", Bare(Given(x))).Pair("", Bare(x.Change));
    }
}

/// <summary>An Indonesian minimarket: labels and amounts joined by a colon, the tax base and the tax in one row.</summary>
sealed class IdMart : Shop
{
    public IdMart(int seed, double noise, Way? way) : base(seed, "id-minimart", DaymanDesk.ReceiptLab.Country.Of("ID"), noise, way, "id")
    {
        W = 40;
        Stock("shop", false);
        Taxed(true, 11);
        Baskets(1, 10, 0.2);
        S.M.Dec = 0; S.M.Group = R.Of(".", ","); S.M.On = CurOn.Never;
        Counts(NoForm.Padded, R.Int(1, 90000), 6);
        Features.Add("tax base and tax in one row");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("PT DELIMA BIRU SENJA", Al.Center).Line("JL. KENARI III NO. 112 JAKARTA", Al.Center).Line("NPWP 00.000.417.7-000.000", Al.Center);
        Banner(s, mark);
        s.Rule('=');
        s.Pair(S.Date(x.Time) + "-" + S.Time(x.Time), Numbered(mark) ? "NO. " + x.Number + "/SARI/01" : "SARI/01");
        s.Rule('=');
        foreach (var i in x.Items)
        {
            s.Cells(new Cell(i.Name, 0, 18), new Cell(N(i.Qty, i.Weighed ? "0.000" : "0"), 18, 5, Al.End), new Cell(Bare(i.Price), 23, 8, Al.End), new Cell(Bare(i.Gross), 31, 9, Al.End));
            if (i.Off != 0) s.Pair("   DISKON", "(" + Bare(i.Off) + ")");
        }
        s.Rule('-');
        void Row(string label, decimal v) => s.Cells(new Cell(label, 8, 14), new Cell(":", 22, 2), new Cell(Bare(v), 24, 16, Al.End));
        Row("HARGA JUAL", x.Sub);
        if (x.Off != 0) Row("POTONGAN", -x.Off);
        s.Cells(1, true, new Cell("TOTAL", 8, 14), new Cell(":", 22, 2), new Cell(Bare(x.Total), 24, 16, Al.End));
        if (Numbered(mark)) foreach (var (how, amount) in x.Paid) Row(how == "cash" ? "TUNAI" : how == "card" ? "DEBIT" : "QRIS", amount);
        if (x.Change != 0) Row("KEMBALI", x.Change);
        s.Line($"PPN  DPP= {Bare(x.Net)}  PPN= {Bare(x.Tax)}");
        s.Line("LAYANAN KONSUMEN 0800 000 117", Al.Center).Line("TERIMA KASIH. SELAMAT BELANJA KEMBALI", Al.Center);
    }

    /// <summary>The number stands in one word with the cashier and the till; the whole word is a fair answer too.</summary>
    protected override List<string> Forms(Sale x) => new() { x.Number, x.Number + "/SARI/01" };
}

/// <summary>An A4 invoice of a wholesaler: a wide page, boxes, the sums in the far corner.</summary>
sealed class WideInvoice : Shop
{
    public WideInvoice(int seed, double noise, Way? way) : base(seed, "a4-invoice", DaymanDesk.ReceiptLab.Country.Of("AE"), noise, way, "en")
    {
        W = 90;
        Stock("tool", false);
        Taxed(false, 5);
        Baskets(1, 12, 0.1);
        P.QtyP = 0.7; P.OffP = 0.2;
        S.M.Group = ","; S.M.On = CurOn.Never;
        Counts(NoForm.Prefix, R.Int(1, 4000), 5, "SI-26-");
        Features.Add("A4 page");
    }
    protected override List<string> Forms(Sale x) => new() { x.Number };
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Pair("OSPREY LANE TRADING LLC", mark == Mark.Refund ? "" : "TAX INVOICE", 1.6, true);
        s.Line("P.O. Box 41177, Sharjah, U.A.E.").Line("Tel +971 4 000 0417   TRN 100000417700003").Blank();
        Banner(s, mark);
        s.Pair("Bill to: Walk-in customer " + x.Member, Numbered(mark) ? "Invoice No.  " + x.Number : "");
        s.Pair("Sales person: Nora", "Date  " + S.Date(x.Time) + " " + S.Time(x.Time)).Blank();
        void Row(string n, string code, string name, string qty, string unit, string amount, string tax, string gross) =>
            s.Cells(new Cell(n, 0, 4), new Cell(code, 4, 8), new Cell(name, 12, 28), new Cell(qty, 40, 8, Al.End), new Cell(unit, 48, 10, Al.End), new Cell(amount, 58, 11, Al.End), new Cell(tax, 69, 9, Al.End), new Cell(gross, 78, 12, Al.End));
        Row("#", "Code", "Description", "Qty", "Unit Price", "Amount", "VAT 5%", "Total");
        int k = 0;
        foreach (var i in x.Items)
        {
            decimal tax = S.M.Round(i.Net * 0.05m);
            Row((++k).ToString(), "T" + (100 + i.Name.Length * 7), i.Name, N(i.Qty), Bare(i.Price), Bare(i.Net), Bare(tax), Bare(i.Net + tax));
        }
        s.Blank();
        void Sum(string label, decimal v, bool bold = false) => s.Cells(1, bold, new Cell(label, 56, 20, Al.End), new Cell(Bare(v), 76, 14, Al.End));
        Sum("Sub Total", x.Sub);
        if (x.Off != 0) Sum("Discount", -x.Off);
        Sum("Taxable Amount", x.Net);
        Sum("VAT 5%", x.Tax);
        Sum("Invoice Total AED", x.Total, true);
        s.Blank().Line("Payment: " + PaidBy(x, "Cash", "Card", "Bank transfer")).Line("Received the above goods in good order and condition.").Blank().Pair("Receiver's signature ____________", "For OSPREY LANE TRADING LLC");
    }
}

/// <summary>A Malaysian eating house: tax inside the prices, the total, then the rounding and what is really paid.</summary>
sealed class MyKopitiam : Shop
{
    public MyKopitiam(int seed, double noise, Way? way) : base(seed, "my-kopitiam", DaymanDesk.ReceiptLab.Country.Of("MY"), noise, way, "en|ms")
    {
        W = R.Of(32, 40);
        Stock("food", false);
        Taxed(true, 6);
        Baskets(1, 7, 0.2);
        P.Coin = 0.05m;
        S.M.On = R.Of(CurOn.Never, CurOn.Total);
        Counts(NoForm.Prefix, R.Int(1, 9000), 6, R.Of("CS-", "A", "R"));
        Features.Add("total before and after rounding");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("KOPITIAM SERI KENANGA SDN BHD", Al.Center, 1, true).Line("(000417-X)", Al.Center).Line("No 12, Jalan Kenanga 3/7, Ipoh", Al.Center).Line("GST ID : 000000417792", Al.Center);
        Banner(s, mark);
        if (Numbered(mark)) s.Line("Receipt No : " + x.Number);
        s.Line("Date : " + S.Date(x.Time) + "  " + S.Time(x.Time)).Line("Table : " + x.Table + "   Pax : " + x.Covers);
        s.Rule();
        foreach (var i in x.Items) s.Cells(new Cell(N(i.Qty, "0"), 0, 3), new Cell(i.Name.Length > W - 13 ? i.Name.Substring(0, W - 13) : i.Name, 3, W - 12), new Cell(Bare(i.Net), W - 9, 9, Al.End));
        s.Rule();
        decimal before = x.Total - x.Round;
        if (x.Off != 0) s.Pair("Discount", Bare(-x.Off));
        s.Pair("Total Incl. GST", Bare(before)).Pair("Rounding Adjustment", Bare(x.Round)).Pair("NET TOTAL", Cash(x.Total, CurOn.Total), 1.4, true);
        if (Numbered(mark)) s.Pair(PaidBy(x, "CASH", "CARD", "TNG"), Bare(Given(x))).Pair("CHANGE", Bare(x.Change));
        s.Blank().Line("GST Summary   Amount(RM)   Tax(RM)").Line($"SR @ 6%       {Bare(x.Net)}        {Bare(x.Tax)}");
        s.Line("TERIMA KASIH, DATANG LAGI", Al.Center);
    }
}

/// <summary>A car park: two times, a duration, one amount.</summary>
sealed class Parking : Shop
{
    public Parking(int seed, double noise, Way? way) : base(seed, "parking", DaymanDesk.ReceiptLab.Country.Of(new Rnd(seed).Of("GB", "ES", "QA")), noise, way, "en")
    {
        W = 32;
        Stock("serv", true);
        Baskets(1, 1, 1);
        P.QtyP = 0; P.OffP = 0; P.LineOffP = 0; Has.Zero = 0; Has.Quote = 0; Has.PreBill = 0;
        Counts(NoForm.Padded, R.Int(1, 90000), 8);
        Features.Add("one amount only");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        var from = x.Time.AddMinutes(-(20 + x.Order * 13 % 300));
        s.Line("HARBOUR FIG CAR PARK", Al.Center, 1.2, true);
        Banner(s, mark);
        if (Numbered(mark)) s.Line("Receipt " + x.Number);
        s.Pair("In", S.Date(from) + " " + S.Time(from)).Pair("Out", S.Date(x.Time) + " " + S.Time(x.Time));
        var stay = x.Time - from;
        s.Pair("Stay", $"{(int)stay.TotalHours}h {stay.Minutes:00}m").Pair("Reg.", "FG" + x.Member);
        s.Blank().Pair("Amount paid", Cash(x.Total, CurOn.Total), 1.3, true);
        s.Line("Paid by " + PaidBy(x, "cash", "card", "app"));
    }
}

/// <summary>An Egyptian restaurant: service on the sum, then the tax on both.</summary>
sealed class EgRestaurant : Shop
{
    public EgRestaurant(int seed, double noise, Way? way) : base(seed, "eg-restaurant", DaymanDesk.ReceiptLab.Country.Of("EG"), noise, way, "ar|ar+en")
    {
        W = 42;
        Stock("food", false);
        Taxed(false, 14);
        Baskets(2, 9, 0.05);
        P.ServicePercent = 12;
        Counts(NoForm.Plain, R.Int(100, 40000));
        Has.PreBillToo = R.P(0.5);
        Features.Add("tax on the service too");
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark)
    {
        s.Line("مطعم بيت الرمان", Al.Center, 1.5, true).Line("شارع النخيل - القاهرة", Al.Center);
        Banner(s, mark);
        if (mark == Mark.PreBill) s.Line("شيك غير مدفوع - ليس ايصال", Al.Center);
        s.Pair(Numbered(mark) ? "شيك رقم " + N(x.Number) : "شيك", "ترابيزة " + N(x.Table));
        s.Pair("كابتن سامر", S.Date(x.Time) + " " + S.Time(x.Time));
        s.Rule('=');
        foreach (var i in x.Items) s.Cells(new Cell(N(i.Qty, "0"), 0, 4), new Cell(i.Name.Length > 26 ? i.Name.Substring(0, 26) : i.Name, 4, 27), new Cell(Bare(i.Net), 31, 11, Al.End));
        s.Rule('=');
        s.Pair("الاجمالي", Bare(x.Sub));
        if (x.Off != 0) s.Pair("خصم", Bare(-x.Off));
        s.Pair("خدمة 12%", Bare(x.Service)).Pair("ض.ق.م 14%", Bare(x.Tax));
        s.Rule().Pair("المطلوب سداده", Cash(x.Total, CurOn.Total), 1.5, true).Rule();
        if (Numbered(mark)) s.Pair(PaidBy(x, "كاش", "فيزا", "محفظة"), Bare(Given(x)));
        if (x.Change != 0) s.Pair("الباقي", Bare(x.Change));
        s.Line("شرفتونا", Al.Center);
    }
}

/// <summary>A till whose program was updated or replaced: another template from some paper on, learned again by itself.</summary>
sealed class Changed : Shop
{
    readonly Shop _a, _b;
    readonly int _at;
    int _n;
    public Changed(int seed, double noise, Way? way) : base(seed, "changed-template", Of(seed), noise, way)
    {
        // The second program prints a week later; both on the same machine, so on the same path.
        (_a, _b) = (new Till(seed, Of(seed), noise, Path.Way), new Till(unchecked(seed + 500_000_000), Of(seed), noise, Path.Way));
        _at = R.Int(5, 12);
        Features.Add("another template after some papers");
    }
    static Country Of(int seed) => new Rnd(seed).Pick(DaymanDesk.ReceiptLab.Country.All);
    public override Paper Next()
    {
        bool second = ++_n > _at;
        if (_n == _at + 1) _b.StartAt(_a.Now.AddDays(7));
        var p = (second ? _b : _a).Next();
        if (second) p.Truth.SaleId += 100_000;
        return p;
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark) { }
}

/// <summary>Two programs on one printer (the till and a delivery program), each with its own template and numbers.</summary>
sealed class TwoPrograms : Shop
{
    readonly Shop _a, _b;
    readonly double _share;
    public TwoPrograms(int seed, double noise, Way? way) : base(seed, "two-programs", Of(seed), noise, way)
    {
        (_a, _b) = (new Till(seed, Of(seed), noise, way), new Till(unchecked(seed + 600_000_000), Of(seed), noise, way));
        _b.StartAt(_a.Now);
        _share = R.Of(0.15, 0.3, 0.5);
        Features.Add("two templates mixed");
    }
    static Country Of(int seed) => new Rnd(seed).Pick(DaymanDesk.ReceiptLab.Country.All);
    public override Paper Next()
    {
        bool second = T.P(_share);
        (second ? _b : _a).NotBefore((second ? _a : _b).Now);
        var p = (second ? _b : _a).Next();
        if (second) p.Truth.SaleId += 100_000;
        return p;
    }
    protected override void DrawSale(Sheet s, Sale x, Mark mark) { }
}
