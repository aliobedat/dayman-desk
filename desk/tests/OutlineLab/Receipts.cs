using System.Globalization;
using System.Text;

/// <summary>Invented receipts as web pages, as cloud POS programs print them, each with the numbers it shows.</summary>
static class Receipts
{
    static readonly string[] Arabic = { "شاورما عربي", "بطاطا كبيرة", "بيبسي", "ماء صغير", "سلطة فتوش", "كباب حلبي", "خبز", "عصير برتقال", "قهوة وسط", "كيكة الشوكولاتة" };
    static readonly string[] Latin = { "Chicken Wrap", "Large Fries", "Pepsi", "Water", "Greek Salad", "Mixed Grill", "Bread", "Orange Juice", "Coffee M", "Chocolate Cake" };
    static readonly double[] Sizes = { 4, 5, 6, 8, 10, 12, 14, 16 };
    static readonly string[] Local = { "Tahoma", "Arial", "Segoe UI", "Verdana", "Times New Roman", "Courier New", "Calibri", "Trebuchet MS", "Consolas", "Microsoft Sans Serif" };
    static readonly string[] Web = { "cairo", "tajawal", "almarai", "roboto", "inter", "open-sans", "ibm-plex-sans-arabic" };

    public static void Write(string dir, int count, string fonts, int seed, IReadOnlyList<string> installed)
    {
        var system = Local.Where(f => installed.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
        var web = Web.Where(f => File.Exists(Path.Combine(fonts, $"{f}-latin-400-normal.woff2"))).ToList();
        var all = system.Select(f => (f, false)).Concat(web.Select(f => (f, true))).ToList();
        Console.WriteLine($"fonts of the PC: {string.Join(", ", system)}; web fonts: {string.Join(", ", web)}");
        var truth = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            var r = new Random(seed * 1000 + i);
            var (font, isWeb) = all[i % all.Count];
            double size = Sizes[(i / all.Count + i) % Sizes.Length];
            var page = new Page(r, i % 3, i % 9 == 8);
            string html = page.Html(font, isWeb ? Faces(font, fonts) : "", size, $"o{i:0000}", i + 1 < count ? $"o{i + 1:0000}.html" : null);
            File.WriteAllText(Path.Combine(dir, $"o{i:0000}.html"), html, new UTF8Encoding(false));
            truth.AppendLine(string.Join("\t", $"o{i:0000}", isWeb ? "web " + font : font, size.ToString(CultureInfo.InvariantCulture), "abc"[i % 3] + (i % 9 == 8 ? "-indic" : ""), string.Join(" ", page.Numbers), page.Total));
        }
        File.WriteAllText(Path.Combine(dir, "truth.tsv"), truth.ToString(), new UTF8Encoding(false));
    }

    static readonly Dictionary<string, string> Loaded = new();

    static string Faces(string font, string dir)
    {
        if (Loaded.TryGetValue(font, out var css)) return css;
        var sb = new StringBuilder();
        foreach (int w in new[] { 400, 700 })
            foreach (var (part, range) in new[] { ("latin", "U+0000-00FF,U+2000-206F"), ("arabic", "U+0600-06FF,U+FB50-FDFF,U+FE70-FEFF") })
            {
                var f = Path.Combine(dir, $"{font}-{part}-{w}-normal.woff2");
                if (File.Exists(f)) sb.Append($"@font-face{{font-family:'{font}';font-weight:{w};src:url(data:font/woff2;base64,{Convert.ToBase64String(File.ReadAllBytes(f))}) format('woff2');unicode-range:{range}}}\n");
            }
        return Loaded[font] = sb.ToString();
    }

    sealed class Page
    {
        readonly Random _r; readonly int _layout; readonly bool _indic;
        public readonly List<string> Numbers = new();
        public string Total = "";
        public Page(Random r, int layout, bool indic) { _r = r; _layout = layout; _indic = indic; }

        /// <summary>A text with its numbers: the plain digits are remembered, the page may show Arabic ones.</summary>
        string T(string s)
        {
            foreach (var n in Lab.NumbersIn(s)) Numbers.Add(n);
            if (!_indic) return s;
            return string.Concat(s.Select(c => c is >= '0' and <= '9' ? (char)(c - '0' + 0x660) : c));
        }

        public string Html(string font, string faces, double px, string name, string? next)
        {
            bool rtl = _layout != 1;
            int decimals = _r.Next(4) == 0 ? 2 : 3;
            string M(decimal d) => d.ToString((_layout == 2 ? "#,##0." : "0.") + new string('0', decimals), CultureInfo.InvariantCulture);
            string size = px.ToString(CultureInfo.InvariantCulture);
            var b = new StringBuilder();
            void Row(string l, string r, string css = "") => b.Append($"<div class='r {css}'><span>{l}</span><span>{r}</span></div>\n");
            if (_r.Next(2) == 0) b.Append("<svg class=logo viewBox='0 0 100 60'><path d='M50 2 L61 38 L98 38 L68 58 L80 90 L50 70 Z'/><circle cx=20 cy=30 r=14 /></svg>\n");
            b.Append($"<div class='c big'>{(rtl ? "مطعم التجربة" : "Test Restaurant")}</div>\n");
            b.Append($"<div class=c>{T((rtl ? "هاتف " : "Tel ") + "07" + _r.Next(10000000, 99999999))}</div>\n");
            Row(T((rtl ? "رقم الفاتورة: " : "Invoice No: ") + _r.Next(1000, 99999)), T($"{_r.Next(1, 29):00}/{_r.Next(1, 13):00}/2026 {_r.Next(0, 24):00}:{_r.Next(0, 60):00}"));
            b.Append(new[] { "<hr>", "<hr class=dash>", $"<div>{new string('-', 32)}</div>", $"<div>{new string('=', 24)}</div>" }[_r.Next(4)]);
            decimal sum = 0;
            b.Append("<table>");
            for (int n = _r.Next(2, 8), i = 0; i < n; i++)
            {
                int k = _r.Next(Arabic.Length), q = _r.Next(1, 13);
                decimal price = Math.Round((decimal)(_r.NextDouble() * (_layout == 2 ? 300 : 9) + 0.2), decimals); if (decimals == 3) price = Math.Round(price * 20) / 20;
                sum += q * price;
                b.Append($"<tr><td>{(_layout == 1 || _r.Next(5) == 0 ? Latin[k] : Arabic[k])}<td class=n>{T((_layout == 1 && _r.Next(2) == 0 ? "x" : "") + q)}<td class=n>{T(M(price))}<td class=n>{T(M(q * price))}\n");
            }
            b.Append("</table><hr>");
            decimal off = _r.Next(3) == 0 ? Math.Round(sum / 10, decimals) : 0, tax = Math.Round((sum - off) * 0.16m, decimals), total = sum - off + tax;
            Row(rtl ? "المجموع" : "Subtotal", T(M(sum)));
            if (off > 0) Row(rtl ? "خصم" : "Discount", T("-" + M(off)));
            Row(T(rtl ? "ضريبة 16%" : "Tax 16%"), T(M(tax)));
            Total = M(total);
            string cur = _layout == 0 ? " دينار" : _layout == 2 ? " JOD" : "";
            Row(rtl ? "الإجمالي" : "TOTAL", T(M(total)) + cur, "big");
            decimal paid = Math.Ceiling(total / 10) * 10;
            Row(T((rtl ? "نقداً " : "Cash ") + M(paid)), T((rtl ? "الباقي " : "Change ") + M(paid - total)));
            if (_r.Next(3) == 0) b.Append(Qr());
            b.Append($"<div class=c>{(rtl ? "شكراً لزيارتكم" : "Thank you, visit us again")}</div>");
            // At the left of the page and no wider than 72 mm, so that it fits a receipt printer's paper. Prints itself, then opens the next one: a browser is started once for all.
            string go = next == null ? "" : $"location.href='{next}'";
            return $@"<!doctype html><html><head><meta charset=utf-8><title>{name}</title><style>
{faces}@page{{margin:0}} body{{margin:4px}} main{{font:{size}px '{font}',sans-serif;width:{Math.Min(px * 26, 270).ToString(CultureInfo.InvariantCulture)}px;line-height:1.45}}
.big{{font-weight:700;font-size:1.35em}} .c{{text-align:center}} .r{{display:flex;justify-content:space-between}} table{{width:100%;border-collapse:collapse}} td{{padding:0 .3em}} .n{{text-align:{(rtl ? "left" : "right")}}}
hr{{border:0;border-top:1px solid #000;margin:.3em 0}} hr.dash{{border-top:1px dashed #000}} .logo{{display:block;margin:auto;width:8em;height:5em}} .qr{{display:block;margin:auto;width:9em;height:9em}}
</style></head><body><main dir={(rtl ? "rtl" : "ltr")}>
{b}</main><script>onload=async()=>{{await document.fonts.ready;let done=0;const go=()=>{{if(done++)return;setTimeout(()=>{{{go}}},30)}};onafterprint=go;setTimeout(()=>{{print();setTimeout(go,4000)}},30)}}</script></body></html>";
        }

        string Qr()
        {
            var sb = new StringBuilder("<svg class=qr viewBox='0 0 25 25' shape-rendering=crispEdges>");
            for (int y = 0; y < 25; y++) for (int x = 0; x < 25; x++) if (_r.Next(2) == 0) sb.Append($"<rect x={x} y={y} width=1 height=1 />");
            return sb.Append("</svg>").ToString();
        }
    }
}
