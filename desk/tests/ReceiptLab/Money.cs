using System.Globalization;
using System.Text;

namespace DaymanDesk.ReceiptLab;

public enum Digits { Latin, Arabic, Persian, Devanagari }
/// <summary>Where the currency stands around an amount.</summary>
public enum CurAt { Before, After, GluedBefore, GluedAfter }
/// <summary>Which amounts carry the currency.</summary>
public enum CurOn { Never, Total, Foot, All }
public enum Minus { Front, Back, Brackets }

/// <summary>How one shop writes numbers and money.</summary>
public sealed class MoneyStyle
{
    public int Dec = 2;
    public string Point = ".";
    public string Group = "";
    /// <summary>1,23,456.00</summary>
    public bool Indian;
    public string Cur = "";
    public CurAt At = CurAt.After;
    public CurOn On = CurOn.Never;
    public Digits Digits = Digits.Latin;
    public Minus Minus = Minus.Front;
    /// <summary>A mark the fiscal printer puts before each amount (Turkey: *12,50).</summary>
    public string Star = "";

    public decimal Round(decimal v) => Math.Round(v, Dec, MidpointRounding.AwayFromZero);

    /// <summary>The amount alone, in the shop's digits.</summary>
    public string Plain(decimal v)
    {
        string s = Math.Abs(v).ToString(Dec == 0 ? "0" : "0." + new string('0', Dec), CultureInfo.InvariantCulture);
        string whole = Dec == 0 ? s : s.Substring(0, s.Length - Dec - 1), part = Dec == 0 ? "" : s.Substring(s.Length - Dec);
        s = Grouped(whole) + (Dec == 0 ? "" : Point + part);
        if (v < 0) s = Minus switch { Minus.Front => "-" + s, Minus.Back => s + "-", _ => "(" + s + ")" };
        return Script(s, Digits);
    }

    string Grouped(string whole)
    {
        if (Group == "" || whole.Length <= 3) return whole;
        var sb = new StringBuilder();
        for (int i = 0; i < whole.Length; i++)
        {
            int left = whole.Length - i;
            if (i > 0 && (Indian ? left == 3 || (left > 3 && (left - 3) % 2 == 0) : left % 3 == 0)) sb.Append(Group);
            sb.Append(whole[i]);
        }
        return sb.ToString();
    }

    /// <summary>The amount as a line of the given rank prints it, with the currency when this shop puts it there.</summary>
    public string Show(decimal v, CurOn rank = CurOn.All)
    {
        string n = Star + Plain(v);
        if (Cur == "" || On == CurOn.Never || rank > On) return n;
        return At switch
        {
            CurAt.Before => Cur + " " + n,
            CurAt.After => n + " " + Cur,
            CurAt.GluedBefore => v < 0 && Minus == Minus.Front ? "-" + Cur + n.Replace("-", "") : Cur + n,
            _ => n + Cur,
        };
    }

    public static string Script(string s, Digits d)
    {
        if (d == Digits.Latin) return s;
        char zero = d == Digits.Arabic ? '٠' : d == Digits.Persian ? '۰' : '०';
        return new string(s.Select(c => c is >= '0' and <= '9' ? (char)(zero + c - '0') : c).ToArray());
    }

    /// <summary>Any digit of the scripts above as 0-9, everything else untouched.</summary>
    public static string ToLatin(string s) => new(s.Select(c =>
        c is >= '٠' and <= '٩' ? (char)('0' + c - '٠') : c is >= '۰' and <= '۹' ? (char)('0' + c - '۰') :
        char.IsDigit(c) ? (char)('0' + (int)char.GetNumericValue(c)) : c).ToArray());
}
