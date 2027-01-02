using System.Diagnostics;
using System.Globalization;
using System.Text;
using DaymanDesk.ReceiptLab;

// D3-3, the receipt lab: invented shops against SmartReader.
//   ReceiptLab [shops] [papers] [switches]
//   -seed N        first shop (a shop is its seed: -shop N prints it)
//   -limit P       exit code 1 when more than P percent of the QRs are wrong (default 100: never)
//   -show N        print N wrong papers (8); -unsure N prints N unsure sales
//   -way W, -country XX, -family F   only such shops
//   -noise X       OCR: mistakes per digit (0.004)
//   -owner N       the owner looks at the first N sales at setup and points at the two rows; counted from then on
//   -types         ... and types the two numbers as his paper shows them (with -owner)
//   -hidden, -hidden-only            with, or only, the families of the file a build took with -p:Hidden=<file>
//   -print N       print N papers as text with their truth, no reading
//   -shop N        one shop's day with what the reader said
//   -fake K        a pretended reader: honest unsure total number cut notsale old clash split throw mutate
//   -no-own        without the program's own mark for a sale whose number is in doubt
//   -selftest      proves that the bench catches each kind of wrong
//   -draw DIR      writes the papers for pictures/draw.py; -pictures DIR reads the pictures it made with the real OCR (same shops,
//                  papers, seed and countries; -country takes several: JO,IQ,AE)
//   -kept F.jsonl  the readings of those pictures kept once (KeptReader)
//   -data F.jsonl  real receipts converted by datasets/convert.py, each as one paper never seen before; -ocr takes them as OCR
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = new UTF8Encoding(false);

var bench = new Bench();
int print = 0, one = int.MinValue, place = 0;
bool self = false, exact = true;
string? draw = null, pictures = null, letters = null;
bool noOcr = false;
var data = new List<string>();
try
{
    for (int i = 0; i < args.Length; i++)
    {
        string Next() => ++i < args.Length ? args[i] : throw new ArgumentException(args[i - 1] + " needs a value");
        double Real() => double.Parse(Next(), CultureInfo.InvariantCulture);
        switch (args[i].TrimStart('-').ToLowerInvariant())
        {
            case "seed": bench.Seed = int.Parse(Next()); break;
            case "limit": bench.Limit = Real(); break;
            case "show": bench.Show = int.Parse(Next()); break;
            case "unsure": bench.ShowUnsure = int.Parse(Next()); break;
            case "way": bench.Way = Enum.Parse<Way>(Next(), true); break;
            case "country": bench.Country = Next().ToUpperInvariant(); break;
            case "family": bench.Family = Next(); break;
            case "noise": bench.Noise = Real(); break;
            case "threads": bench.Threads = int.Parse(Next()); break;
            case "owner": bench.Owner = int.Parse(Next()); break;
            case "types": bench.Types = true; break;
            case "hidden": bench.Hidden = 1; break;
            case "hidden-only": bench.Hidden = 2; break;
            case "print": print = int.Parse(Next()); break;
            case "shop": one = int.Parse(Next()); break;
            case "fake": bench.Reader = new FakeReader(Next()); break;
            case "selftest": self = true; break;
            case "data": data.Add(Next()); break;
            case "ocr": exact = false; break;
            case "draw": draw = Next(); break;
            case "pictures": pictures = Next(); break;
            case "letters": letters = Next(); break;
            case "kept": bench.Reader = new KeptReader(Next()); break;
            case "truth": bench.Reader = new TrueLetters(); break;
            case "no-own": DaymanDesk.Core.SmartReader.OwnNames = false; break;
            case "no-ocr": noOcr = true; break;
            default:
                int n = int.Parse(args[i]);
                if (place++ == 0) bench.Shops = n; else bench.Papers = n;
                break;
        }
    }
    if (draw != null) { Pictures.Write(bench, draw); return 0; }
    if (pictures != null) bench.Reader = new PictureReader(pictures, noOcr ? null : new SystemTesseract(System.IO.Path.Combine(pictures, "said")),
        letters == null ? null : new DaymanDesk.Core.PrintLetters(File.OpenRead(letters)));
    if (pictures != null && System.IO.Path.Combine(pictures, "forms.json") is var shapes && File.Exists(shapes)) bench.Shapes = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(shapes))!;
    if (self) return SelfTest.Run(bench.Hidden);
    if (data.Count > 0) return data.Select(f => Datasets.Run(f, exact, bench.Show, bench.Limit, bench.Reader)).ToList().Max();
    if (print > 0)
    {
        for (int i = 0; i < print; i++)
        {
            var shop = bench.Open(bench.Seed + i);
            var p = shop.Next();
            Console.WriteLine($"=== shop {bench.Seed + i} ({shop.Family} {shop.Country} {shop.Path.Way}) {Bench.Say(p.Truth)}");
            foreach (var l in p.Page.Lines) Console.WriteLine("  | " + l);
            foreach (var c in p.Page.Codes) Console.WriteLine("    code " + c);
        }
        return 0;
    }
    if (one != int.MinValue) { bench.PrintShop(one); return 0; }
    var clock = Stopwatch.StartNew();
    var all = bench.Run();
    return bench.Report(all, clock.Elapsed.TotalSeconds);
}
catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException) { Console.Error.WriteLine(e.Message); return 2; }
