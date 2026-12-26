using System.Globalization;

namespace DaymanDesk.ReceiptLab;

/// <summary>What invented shops sell: "name:price in about one US dollar" by language and trade, and how such shops are called.</summary>
public static class Goods
{
    public static readonly string[] Trades = { "food", "shop", "wear", "care", "tool", "serv" };

    static readonly Dictionary<string, string> Text = new()
    {
        ["en food"] = "Espresso:2.5|Cappuccino:3.5|Latte Large:4.2|Iced Tea Peach:3|Chicken Burger:6.5|Beef Burger Double:9|French Fries:2.8|Caesar Salad:7|Club Sandwich:8|Margherita Pizza 12\":11|Cola Can 330ml:1.5|Mineral Water 0.5L:1|Fresh Orange Juice:4|Cheesecake Slice:5|Chocolate Muffin:2.7|Grilled Chicken 1/2:12|Fish & Chips:13|Tomato Soup:4.5|Mixed Grill for 2:28|Spaghetti Bolognese:12|Garlic Bread 4pcs:3.6|Hot Chocolate:3.8|Breakfast Special No 7:9.5|Kids Meal:6",
        ["en shop"] = "Milk 1L:1.3|Brown Bread 600g:1.8|Eggs 12pk:3.2|Bananas kg*:1.4|Tomatoes loose kg*:2.1|Basmati Rice 5kg:11|Sunflower Oil 1.5L:4|Sugar 1kg:1.2|Black Tea 100 bags:3.9|Tuna Chunks 185g:1.9|Cheddar Block kg*:9.8|Dish Soap 750ml:2.4|Paper Towels 2ply x6:5.5|Potato Chips Salted:1.6|Yoghurt 4x125g:2.2|Chicken Breast kg*:8.5|Apples Red kg*:2.6|Butter 250g:3.1|Pasta No.5 500g:1.1|Laundry Powder 3kg:8.9|Batteries AA 4's:4.6|Orange Juice 100% 1L:2.7|Ground Coffee 250g:5.2|Plastic Bag:0.1",
        ["en wear"] = "T-Shirt Basic M:12|Jeans Slim 32/34:45|Hoodie Grey XL:38|Socks 3-Pack:8|Leather Belt 110cm:25|Kids Dress Size 6:22|Sneakers White 42:65|Cotton Shirt L:30|Winter Jacket:95|Baseball Cap:15|Scarf Wool:19|Sport Shorts S:18",
        ["en care"] = "Paracetamol 500mg 24s:3|Vitamin C 1000mg:9|Hand Cream 75ml:6|Shampoo 400ml:7.5|Toothpaste Mint:3.5|Sunscreen SPF50:16|Plasters 20s:2.9|Cough Syrup 120ml:6.8|Face Wash:9.2|Cotton Buds 200:1.8|Eye Drops 10ml:11|Baby Wipes 72s:3.3",
        ["en tool"] = "LED Bulb 9W:3|Masking Tape 24mm:2.2|Screwdriver Set 6pc:14|Paint White 4L:32|Notebook A5:2.5|Ball Pen Blue:0.8|Extension Cable 3m:9|Wall Plugs 8mm x50:4.5|Super Glue 3g:2.8|USB Cable Type-C 1m:7|Copy Paper A4 500:5.9|Phone Case:12",
        ["en serv"] = "Haircut Men:15|Haircut & Beard:22|Shirt Wash & Iron:3|Suit Dry Clean:14|Car Wash Exterior:10|Tyre Repair:12|Manicure:18|Key Copy:5|Phone Screen Repair:60|Blow Dry:20",
        ["ar food"] = "شاورما عربي:3.5|شاورما دجاج سوبر:2.5|برجر لحم:4|بطاطا وسط:1.4|بيبسي 330 مل:0.7|ماء صغير:0.35|شاي بالنعناع:1|قهوة تركية:1.5|كابتشينو:2.8|لاتيه كبير:3.5|منسف لحم بلدي:11|مسخن دجاج:7|حمص بيروتي:2.2|فلافل 10 حبات:1.2|كنافة ناعمة:2|عصير برتقال طازج:2.8|سلطة سيزر:4.5|بيتزا خضار وسط:6|مشاوي مشكلة 1 كيلو:22|كباب حلبي:8|شوربة عدس:2|أرز بسمتي:2|رقائق جبنة:2.5|وجبة عائلية 4 أشخاص:25",
        ["ar shop"] = "خبز عربي كبير:0.45|حليب طازج 1 لتر:1.5|بيض طبق 30:4.8|بندورة كغم*:0.9|خيار بلدي كغم*:1.1|موز كغم*:1.6|أرز 5 كغم:9|سكر 2 كغم:2|زيت دوار الشمس 1.8:4.5|لبنة 500 غم:2.7|جبنة بيضاء كغم*:7.5|تونة 160غم:1.7|شيبس ملح:0.35|علكة:0.15|مناديل 10 حبات:3.9|سائل جلي 750 مل:2.2|لحمة مفرومة كغم*:12|دجاج طازج كغم*:4|معكرونة 400غم:0.8|شاي 100 ظرف:3.6|عصير مانجا 1ل:1.9|كيس نايلون:0.05",
        ["ar wear"] = "قميص رجالي L:18|بنطلون جينز 34:28|فستان أطفال مقاس 6:20|حذاء رياضي 42:45|جاكيت شتوي:60|جرابات 3 أزواج:5|حجاب قطن:7|عباية سوداء:55|حزام جلد:14|بيجاما ولادي:16",
        ["ar care"] = "بنادول اكسترا 24 حبة:3|فيتامين سي 1000:8|شامبو 400 مل:6|معجون أسنان:3|كريم يدين:5|واقي شمس 50:17|شراب سعال 120مل:5.5|قطرة عيون:9|لاصق جروح:1.5|حفاضات مقاس 4:14|عطر 100 مل:35",
        ["ar tool"] = "لمبة ليد 9 واط:2.5|شريط لاصق:0.8|دفتر 100 ورقة:1.5|قلم حبر ازرق:0.4|كيبل شاحن 1م:5|طقم مفكات 6 قطع:12|دهان ابيض 4 لتر:26|سلك كهرباء 3 متر:7|براغي 50 حبة:2|كفر موبايل:6|بطارية AA عدد 4:3.5",
        ["ar serv"] = "حلاقة رجالي:7|حلاقة ولحية:10|غسيل وكوي قميص:1.4|تنظيف جاف بدلة:7|غسيل سيارة:5|بنشر:4|سشوار:12|مناكير:10|نسخ مفتاح:2|تصوير 10 ورقات:1",
        ["fr food"] = "Café expresso:1.8|Café crème:3|Croissant beurre:1.3|Pain au chocolat:1.5|Baguette tradition:1.3|Jambon-beurre:4.5|Salade niçoise:12|Steak frites:17|Menu midi:15.5|Eau minérale 50cl:2|Thé à la menthe:2.5|Tajine poulet:9|Couscous royal:14|Crêpe sucre:3.5|Tarte aux pommes:4.8|Jus d'orange pressé:4|Verre de limonade:3",
        ["fr shop"] = "Lait demi-écrémé 1L:1.1|Oeufs x12:3.4|Tomates grappe kg*:2.9|Pommes Golden kg*:2.2|Beurre doux 250g:2.8|Riz long 1kg:2.1|Yaourt nature x8:2|Fromage comté kg*:19|Huile d'olive 75cl:8|Pâtes 500g:1|Eau 6x1,5L:3.2|Lessive 27 doses:9.9|Papier toilette x12:5.6|Sucre 1kg:1.6|Sac cabas:0.8",
        ["fr care"] = "Doliprane 1000mg:2.2|Gel douche 250ml:3.5|Dentifrice:2.9|Crème mains 50ml:5.5|Pansements x20:3.8|Sérum physiologique:4.2",
        ["fr wear"] = "Chemise blanche T41:35|Jean slim 38:49|Chaussettes x3:9|Pull laine M:55|Ceinture cuir:28",
        ["tr food"] = "Çay:1|Türk Kahvesi:3|Lahmacun:3.5|Adana Dürüm:7|İskender:14|Ayran:1.2|Künefe:5|Su 0,5L:0.5|Mercimek Çorbası:3|Karışık Izgara:18|Pide Kıymalı:7.5|Simit:0.6|Latte:3.8|Kola 330ml:1.4|Baklava 4 dilim:6",
        ["tr shop"] = "EKMEK 250 GR:0.4|SÜT 1 LT:1.3|YUMURTA 30LU:4.4|DOMATES KG*:1.2|SALATALIK KG*:1|BEYAZ PEYNİR KG*:9|AYÇİÇEK YAĞI 2L:4.2|MAKARNA 500G:0.6|ÇAY 1000G:7|ŞEKER 1KG:1.3|DETERJAN 4KG:9|TAVUK GÖĞÜS KG*:5|ZEYTİN 500G:3.6|SU 5L:1|POŞET:0.03",
        ["tr wear"] = "Gömlek Beyaz M:22|Kot Pantolon 32:35|Çorap 5li:6|Spor Ayakkabı 42:58|Kazak Yün:30",
        ["es food"] = "Café solo:1.4|Café con leche:1.8|Tostada tomate:2.5|Caña:2|Tortilla ración:6|Menú del día:13.5|Bocadillo jamón:5.5|Agua 50cl:1.5|Croquetas 6 uds:7|Ensalada mixta:8|Paella 2 pers:28|Flan casero:4|Zumo naranja:3.2",
        ["es shop"] = "LECHE ENTERA 1L:0.95|PAN DE MOLDE:1.6|HUEVOS L 12U:2.7|TOMATE RAMA KG*:2.3|PLATANO KG*:1.9|ACEITE OLIVA 1L:8.5|ARROZ REDONDO 1KG:1.4|QUESO CURADO KG*:14|YOGUR X8:1.8|AGUA 1,5L:0.6|DETERGENTE 40D:8.2|BOLSA PLASTICO:0.1|CAFE MOLIDO 250G:3.1",
        ["es care"] = "Ibuprofeno 400mg:2.5|Gel de ducha:3.2|Crema solar 50:14|Tiritas 20u:2.4|Champú 300ml:4.5",
        ["de food"] = "Kaffee Crema:2.8|Cappuccino:3.4|Schnitzel m. Pommes:14.5|Currywurst:4.5|Apfelschorle 0,4:3.6|Döner Teller:9.5|Brezel:1.2|Gulaschsuppe:5.9|Käsekuchen:3.9|Mineralwasser 0,25:2.4|Salatteller groß:9.8|Tagesgericht 2:11.9",
        ["de shop"] = "Vollmilch 3,5% 1L:1.2|Bauernbrot 750g:2.9|Eier 10er:2.5|Tomaten kg*:2.8|Bananen kg*:1.6|Butter 250g:2.2|Gouda jung kg*:8.9|Nudeln 500g:0.9|Mehl Type 405:0.8|Waschmittel 20WL:5.5|Apfelsaft 1L:1.5|Pfand 0,25:0.25|Schokolade 100g:1.3|Tragetasche:0.2",
        ["de tool"] = "Dübel 8mm 50St:4.2|LED Lampe E27:5.9|Klebeband:2.5|Wandfarbe 10L:35|Batterien AA 8er:6.9",
        ["it food"] = "CAFFE':1.2|CAPPUCCINO:1.6|CORNETTO:1.4|PIZZA MARGHERITA:7|ACQUA 0,5L:1.2|SPAGHETTI VONGOLE:14|INSALATA MISTA:5|TIRAMISU':5.5|COPERTO X2:4|BISTECCA:18|PANINO COTTO:4.5|SPREMUTA:3.5",
        ["it shop"] = "LATTE INTERO 1L:1.6|PANE KG*:3.9|POMODORI KG*:2.4|PASTA 500G:1.1|PARMIGIANO KG*:19.5|OLIO EVO 1L:9|MELE KG*:2.1|DETERSIVO:4.9|SHOPPER BIO:0.1|UOVA X6:2.2|BISCOTTI:2.6",
        ["fa food"] = "چلوکباب کوبیده:5|جوجه کباب:6|دوغ:0.6|نوشابه قوطی:0.7|سالاد شیرازی:1.2|چای:0.5|قهوه ترک:1.5|پیتزا مخلوط:6|همبرگر ویژه:4|آب معدنی:0.2|سیب زمینی سرخ کرده:2|قورمه سبزی:4.5",
        ["fa shop"] = "نان بربری:0.3|شیر 1 لیتری:0.8|تخم مرغ 20 عددی:2.5|برنج ایرانی 5 کیلو:15|روغن 1.5 لیتر:2.8|پنیر سفید 400 گرم:1.6|گوجه فرنگی کیلو*:0.7|ماکارونی 500 گرم:0.5|چای 500 گرم:4|شکر 1 کیلو:0.7|مایع ظرفشویی:1.3",
        ["ur food"] = "چکن بریانی:2.5|بیف نہاری:3.5|نان:0.2|چائے:0.4|لسی:0.9|سیخ کباب 4 عدد:3|چکن کڑاہی ہاف:6|کولڈ ڈرنک:0.5|کھیر:1",
        ["ur shop"] = "آٹا 10 کلو:4|دودھ 1 لیٹر:1|انڈے درجن:1.2|چینی 1 کلو:0.6|چاول باسمتی 5 کلو:6|گھی 1 کلو:2|چائے کی پتی:1.8|صابن:0.4|ٹماٹر کلو*:0.6",
        ["hi food"] = "मसाला चाय:0.4|समोसा 2 पीस:0.6|पनीर टिक्का:3|वेज थाली:2.5|लस्सी मीठी:0.9|मसाला डोसा:1.5|गुलाब जामुन:0.8|पानी बोतल 1L:0.25|छोले भटूरे:1.6|दाल मखनी:2.4",
        ["hi shop"] = "आटा 5 किलो:3|चावल बासमती 1 किलो:1.5|दूध 500 मिली:0.4|चीनी 1 किलो:0.6|सरसों तेल 1L:2|नमक:0.3|साबुन 4 पैक:1.4|टमाटर किलो*:0.5|चाय पत्ती 250 ग्राम:1.7",
        ["id food"] = "Nasi Goreng Spesial:2|Mie Ayam Bakso:1.4|Es Teh Manis:0.4|Ayam Geprek Lv 3:1.5|Kopi Susu Gula Aren:1.4|Sate Ayam 10 tsk:2|Air Mineral 600ml:0.3|Soto Betawi:2.2|Es Jeruk:0.6|Kerupuk:0.2|Paket Hemat 2:2.8",
        ["id shop"] = "BERAS 5KG:4.8|INDOMIE GORENG:0.2|MINYAK 2L:2.4|TELUR 10 BTR:1.6|GULA PASIR 1KG:1.1|SUSU UHT 1L:1.3|SABUN MANDI:0.3|TISU 250S:0.8|KOPI SACHET 10S:0.9|ROTI TAWAR:1.1|KANTONG PLASTIK:0.02",
        ["ms food"] = "Nasi Lemak Ayam:2.5|Teh Tarik:0.7|Roti Canai:0.5|Mee Goreng Mamak:1.8|Milo Ais:0.9|Satay 10 cucuk:3|Ais Kacang:1.4|Ayam Penyet:3.2|Air Suam:0.1",
        ["ms shop"] = "BERAS WANGI 5KG:6|TELUR GRED A 30:3.4|MINYAK MASAK 2KG:3|GULA 1KG:0.7|SUSU PEKAT:0.8|ROTI GANDUM:1|SABUN CUCI 3KG:4|BISKUT KERING:1.2|BEG PLASTIK:0.05",
    };

    public sealed record Good(string Name, double Price, bool ByWeight);

    static readonly Dictionary<string, Good[]> Cache = Text.ToDictionary(kv => kv.Key, kv => Parse(kv.Value));

    public static Good[] Parse(string text) => text.Split('|').Select(t =>
    {
        int i = t.LastIndexOf(':');
        string name = t.Substring(0, i);
        return new Good(name.TrimEnd('*'), double.Parse(t.Substring(i + 1), CultureInfo.InvariantCulture), name.EndsWith('*'));
    }).ToArray();

    /// <summary>The goods of a trade in a language; food in that language when the trade has no list there.</summary>
    public static Good[] Of(string lang, string trade) =>
        Cache.TryGetValue(lang + " " + trade, out var g) ? g : Cache.TryGetValue(lang + " food", out g) ? g : Cache["en " + trade];
    public static bool Has(string lang, string trade) => Cache.ContainsKey(lang + " " + trade);

    static readonly Dictionary<string, string> Extra = new()
    {
        ["en"] = "Extra cheese|No onions|Large size|Oat milk|Extra shot|Spicy|Well done|Garlic sauce|Less sugar",
        ["ar"] = "زيادة جبنة|بدون بصل|حجم كبير|حار|صوص ثومية|سكر وسط|بدون مخلل|إضافة بطاطا",
        ["fr"] = "Sans oignon|Supplément fromage|A point|Lait d'avoine|Sauce blanche",
        ["tr"] = "Acısız|Bol soğanlı|Ekstra peynir|Şekersiz",
        ["es"] = "Sin cebolla|Extra queso|Con hielo|Poco hecho",
        ["de"] = "ohne Zwiebeln|extra Käse|mit Hafermilch|scharf",
        ["it"] = "senza cipolla|doppia mozzarella|macchiato",
        ["fa"] = "بدون پیاز|پنیر اضافه|تند",
        ["ur"] = "زیادہ مرچ|بغیر پیاز",
        ["hi"] = "कम मीठा|एक्स्ट्रा चीज़",
        ["id"] = "Pedas|Tanpa bawang|Extra keju|Less sugar",
        ["ms"] = "Kurang manis|Tambah telur|Pedas",
    };
    public static string Extras(string lang) => Extra.TryGetValue(lang, out var v) ? v : Extra["en"];

    // Two halves of invented names, by language: no real shop.
    static readonly Dictionary<string, (string kinds, string names)> Names = new()
    {
        ["en"] = ("{0} CAFE|{0} Kitchen|{0} MARKET|{0} Stores|The {0} Bakery|{0} & SONS TRADING|{0} Grill House|{0} MINI MART|{0} Pharmacy|{0} Boutique|{0} Hardware", "Lumen Hill|Harbour Fig|Marlow Pine|Quillon|Tamarind Bay|Osprey Lane|Copper Reed|Juniper & Oak|Velmora|Sandgrouse|Bluefern"),
        ["ar"] = ("مطعم {0}|مقهى {0}|سوبرماركت {0}|محلات {0} التجارية|مخبز {0}|صيدلية {0}|مؤسسة {0} للتجارة|بوتيك {0}|حلويات {0}|شركة {0} ذ.م.م|كافيه {0}", "زيتونة القمر|بيت الرمان|الريحان الذهبي|غيمة|سنابل الوادي|نجمة الندى|درب الياسمين|قنديل البحر|الهدهد الأزرق|ركن السماق"),
        ["fr"] = ("BOULANGERIE {0}|Café {0}|RESTAURANT {0}|SUPERETTE {0}|Épicerie {0}|PHARMACIE {0}|SARL {0}", "du Vieux Tilleul|Aux Trois Figues|La Mirabelle Bleue|Belorage|Pré Fleuron|L'Oseille"),
        ["tr"] = ("{0} MARKET|{0} LOKANTASI|{0} KAFE|{0} GIDA LTD. ŞTİ.|{0} PASTANESİ|{0} TEKSTİL", "ÇINARDİBİ|MAVİ NARLIK|YEDİ BADEM|GÖLGELİ KONAK|TURNA|ZEYTİNPARE"),
        ["es"] = ("BAR {0}|RESTAURANTE {0}|SUPERMERCADOS {0} S.L.|PANADERIA {0}|FARMACIA {0}", "La Higuera Azul|Tres Almendros|Costa Jazmín|El Zarzal Alto|Miraluna"),
        ["de"] = ("Bäckerei {0}|{0} Markt GmbH|Gasthaus {0}|Café {0}|{0} Baumarkt|Imbiss {0}", "Lindenquell|Zum Blauen Specht|Haselgrund|Mohnwiese|Eibenhof"),
        ["it"] = ("BAR {0}|TRATTORIA {0}|{0} S.R.L.|PANIFICIO {0}|ALIMENTARI {0}", "Il Melograno Blu|Due Ginestre|Pratoverde Alto|La Civetta Rossa"),
        ["fa"] = ("رستوران {0}|کافه {0}|فروشگاه {0}|سوپرمارکت {0}|نانوایی {0}", "انار آبی|باغ زیتون|ستاره شمال|نارنجستان نو"),
        ["ur"] = ("{0} ریسٹورنٹ|{0} جنرل اسٹور|{0} بیکرز|{0} سویٹس", "نیلا انار|چاندنی باغ|سنہری چڑیا"),
        ["hi"] = ("{0} भोजनालय|{0} किराना स्टोर|{0} मिष्ठान भंडार|{0} मार्ट", "नीला अनार|चांदनी बाग|सुनहरी चिड़िया"),
        ["id"] = ("WARUNG {0}|TOKO {0}|RM {0}|KEDAI KOPI {0}|{0} MART", "Delima Biru|Tiga Kenari|Pucuk Senja|Rawa Melati"),
        ["ms"] = ("KEDAI {0}|RESTORAN {0} SDN BHD|{0} MINI MARKET|KOPITIAM {0}", "Delima Biru|Seri Kenanga|Tiga Rusa|Bayu Lembah"),
    };

    public static string ShopName(string lang, Rnd r)
    {
        var (kinds, names) = Names.TryGetValue(lang, out var n) ? n : Names["en"];
        return string.Format(CultureInfo.InvariantCulture, r.Word(kinds), r.Word(names));
    }

    static readonly Dictionary<string, string> Streets = new()
    {
        ["en"] = "12 Palm Row, Unit 4|Shop 7, Level 2, Riverside Mall|448 North Quarry Road|Block C, 3rd Street, Bldg 21|1290 Elm Terrace, Suite 105",
        ["ar"] = "شارع النخيل - بناية 21|المجمع التجاري، محل رقم 7|شارع 15، قطعة 4|الطابق الأول، محل 112|مقابل الدوار الثالث",
        ["fr"] = "14 bis, rue des Tilleuls|3 place du Marché Neuf|Zone d'activité Est, Lot 27|221 avenue des Peupliers",
        ["tr"] = "Çınar Mah. 1204 Sok. No:8/A|Atölye Cad. No:112 K:1|Liman Mah. Gül Sok. 5/3",
        ["es"] = "C/ Almendro, 18 bajo|Avda. del Puerto 204, local 3|Plaza Nueva 7",
        ["de"] = "Lindenstraße 48|Am Marktplatz 3a|Industrieweg 112, Halle 2",
        ["it"] = "Via delle Ginestre 22|Piazza Nuova 5/B|Corso Levante 118",
        ["fa"] = "خیابان بهار، پلاک 112|بلوار نارنج، نبش کوچه 7|میدان نو، پلاک 21",
        ["ur"] = "دکان نمبر 7، مین بازار|پلاٹ 112، بلاک سی",
        ["hi"] = "दुकान नं 7, मुख्य बाजार|प्लॉट 112, सेक्टर 21",
        ["id"] = "Jl. Melati Raya No. 21|Ruko Senja Blok C/7|Jl. Kenari III No. 112",
        ["ms"] = "No 12, Jalan Kenanga 3/7|Lot 21-G, Jalan Bayu 5|No.8 & 10, Jalan Delima",
    };
    public static string Street(string lang, Rnd r) => r.Word(Streets.TryGetValue(lang, out var v) ? v : Streets["en"]);

    static readonly Dictionary<string, string> People = new()
    {
        ["en"] = "Sam|Dana|Admin|Cashier 2|Nora|Lee|user1|Mia T.", ["ar"] = "سامر|ليلى|كاشير 1|مدير|هبة|عمر|محمد م.|admin", ["fr"] = "Chloé|Marc|Caisse 1|Inès",
        ["tr"] = "Elif|KASİYER 2|Can|Deniz", ["es"] = "Lucía|Pablo|Caja1|Marta", ["de"] = "Jana|Fr. Vogel|Tim|Kasse 3", ["it"] = "Giulia|OP. 02|Luca",
        ["fa"] = "سارا|کاربر 1|رضا", ["ur"] = "احمد|کیشیئر 1|ثنا", ["hi"] = "अनिल|काउंटर 1|पूजा", ["id"] = "Sari|Kasir 1|Budi", ["ms"] = "Aina|Juruwang 1|Farid",
    };
    public static string Person(string lang, Rnd r) => r.Word(People.TryGetValue(lang, out var v) ? v : People["en"]);
}
