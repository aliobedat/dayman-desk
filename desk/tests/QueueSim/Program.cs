using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using DaymanDesk.App;
using DaymanDesk.Core;

// Does a slip ever come out under another receipt, or twice, or is a receipt held up? And how many receipts get theirs?
// Arguments: none (all of Runs), the start of a name, or one run by its numbers: rounds of six receipts, freezes per 1000 calls and
// their milliseconds, milliseconds on the printer, between two receipts, and to draw and to close the till's document (0 0: bytes).
var Runs = new (string Name, int Rounds, int Freezes, int FreezeMs, int PrintMs, int GapMs, int DrawMs, int OpenMs, double Least, string Also)[]
{
    ("normal: bytes, a receipt a second", 5, 0, 0, 300, 1000, 0, 0, 100, ""),
    ("normal: drawn, a receipt a second", 5, 0, 0, 300, 1000, 20, 15, 100, ""),
    ("normal: drawn, a busy PC", 5, 20, 30, 300, 1000, 20, 15, 100, ""),
    ("burst: bytes, 40 ms apart", 20, 0, 0, 100, 40, 0, 0, 100, ""),
    ("burst: drawn, 40 ms apart", 20, 0, 0, 100, 40, 15, 10, 100, ""),
    ("pressure: drawn, 40 ms apart, printer 30 ms", 60, 0, 0, 30, 40, 15, 10, 0, ""),
    ("pressure: the same on a freezing PC", 100, 20, 30, 30, 40, 15, 10, 0, ""),
    ("pressure: bytes on a freezing PC, printer 5 ms", 100, 20, 30, 5, 40, 0, 0, 0, ""),
    ("pressure: drawn on a freezing PC, printer 100 ms", 40, 20, 30, 100, 40, 15, 10, 0, ""),
    ("the program is started again and again", 30, 0, 0, 60, 30, 15, 10, 0, "restarts"),
    ("the printer gets another name again and again", 12, 0, 0, 100, 40, 0, 0, 100, "renames"),
    ("every third slip stops the printer", 4, 0, 0, 100, 1000, 0, 0, 50, "stops"),
};

if (args.Length < 7)
{
    int bad = 0;
    foreach (var r in Runs.Where(r => args.Length == 0 || r.Name.StartsWith(args[0])))
    {
        using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, (Path.GetFileNameWithoutExtension(Environment.ProcessPath!) == "dotnet" ? $"\"{typeof(DeskConfig).Assembly.Location.Replace("DaymanDesk.Core", "QueueSim")}\" " : "")
            + $"{r.Rounds} {r.Freezes} {r.FreezeMs} {r.PrintMs} {r.GapMs} {r.DrawMs} {r.OpenMs} {r.Least.ToString(System.Globalization.CultureInfo.InvariantCulture)} {r.Also}") { RedirectStandardOutput = true })!;
        string said = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) bad++;
        Console.Write($"{(p.ExitCode == 0 ? "PASS" : "FAIL")} {r.Name}: {said}");
    }
    return bad == 0 ? 0 : 1;
}

int[] a = args.Take(7).Select(int.Parse).ToArray();
double least = args.Length > 7 ? double.Parse(args[7], System.Globalization.CultureInfo.InvariantCulture) : 0;
string also = args.Length > 8 ? args[8] : "";
(SpoolNative.PrintMs, SpoolNative.Drawn, SpoolNative.DrawMs, SpoolNative.OpenMs) = (a[3], a[5] + a[6] > 0, a[5], a[6]);
var random = new Random(5);
if (a[1] > 0) SpoolNative.Freeze = () => { lock (random) return random.Next(1000) < a[1] ? a[2] : 0; };

string dir = Directory.CreateTempSubdirectory().FullName;
var cfg = new ConfigStore(Path.Combine(dir, "config.json"));
cfg.Update(c => c.ReceiptPrinters.Add("Till")); // the owner's yes
var log = new RollingLog(dir);
var lane = new BlockingCollection<SpoolJob>();
var reads = new ConcurrentDictionary<string, int>();
int told = 0, lost = 0;
SpoolWatcher watcher = Watch();
SpoolWatcher Watch()
{
    var w = new SpoolWatcher(cfg, log, new DriverSlip(cfg, log, dir));
    w.JobRead += j => { reads.AddOrUpdate(Name(j), 1, (_, n) => n + 1); lane.Add(j); };
    w.SlipLost += _ => Interlocked.Increment(ref lost);
    return w;
}
static string Name(SpoolJob j) => Encoding.ASCII.GetString(j.Data).Split(' ')[0];
new Thread(() =>
{
    foreach (var j in lane.GetConsumingEnumerable())
        if (watcher.PlaceSlip(j, new Slip("https://daymanjo.com/", Encoding.ASCII.GetBytes(Name(j)[1..]), null, true))) Interlocked.Increment(ref told);
}) { IsBackground = true, Name = "lane" }.Start();
new Thread(SpoolNative.Print) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
if (also == "stops") (SpoolNative.StopEvery, SpoolNative.StopWith) = (3, SpoolNative.Blocked);
SpoolNative.Leftover();
watcher.Start();
Thread.Sleep(400);
// One receipt before the counting starts: the program's own code is compiled by then.
SpoolNative.Till("R1000", Encoding.ASCII.GetBytes("R1000 a receipt of a till with some text"));
Thread.Sleep(a[3] * 2 + 1500);
lock (SpoolNative.Paper) SpoolNative.Paper.Clear();
(told, lost) = (0, 0);

int no = 1000;
for (int round = 0; round < a[0]; round++)
{
    for (int i = 0; i < 6; i++)
    {
        string name = "R" + ++no;
        var data = Encoding.ASCII.GetBytes(name + " a receipt of a till with some text");
        if (SpoolNative.Drawn) new Thread(() => SpoolNative.Till(name, data)) { IsBackground = true }.Start(); else SpoolNative.Till(name, data);
        Thread.Sleep(a[4]);
        if (also == "renames" && i == 1) SpoolNative.Rename("Till " + round);
        if (also == "restarts" && i == 3)
        {
            SpoolNative.Stopping = true;
            watcher.Stop();
            SpoolNative.Stopping = false;
            SpoolNative.Leftover();
            watcher = Watch();
            watcher.Start();
        }
    }
    var wait = Stopwatch.StartNew();
    while (SpoolNative.Waiting() > 0 && wait.ElapsedMilliseconds < 15_000) Thread.Sleep(5);
}
Thread.Sleep(1200);

var paper = SpoolNative.Paper.ToList();
int slips = 0, twice = 0, wrong = 0, receipts = no - 1000;
var right = new HashSet<string>();
for (int i = 0; i < paper.Count; i++)
{
    if (paper[i][0] != 'Q') continue;
    slips++;
    if (i > 0 && paper[i - 1] == "R" + paper[i][1..]) right.Add(paper[i]);
    else if (i > 0 && paper[i - 1] == paper[i]) twice++;
    else wrong++;
}
int came = paper.Where(x => x[0] == 'R').Distinct().Count(), again = paper.Count(x => x[0] == 'R') - came;
double coverage = 100.0 * right.Count / receipts;
// (A kept slip is counted by the program as printed: its own count must be what is on the paper.)
bool counts = also == "restarts" || told - lost == slips;
bool ok = wrong == 0 && twice == 0 && came == receipts && again == 0 && SpoolNative.Waiting() == 0 && coverage >= least && counts;
Console.WriteLine($"{receipts} receipts, {came} came out, {right.Count} with their slip ({coverage:0.0}%), under another receipt {wrong}, twice {twice}, the program counted {told - lost}, left waiting {SpoolNative.Waiting()}"
    + $" ({SpoolNative.Jumped} documents jumped, {SpoolNative.Halted} slips paused on the printer)");
foreach (var g in Directory.GetFiles(dir, "*.log*").SelectMany(File.ReadAllLines).Where(l => l.Contains(" not printed: ")).GroupBy(l => Regex.Replace(l[l.IndexOf("slip:")..], @"\d+", "#")).OrderByDescending(g => g.Count()))
    Console.WriteLine($"       {g.Count()} x {g.Key}");
if (wrong + twice > 0) Console.WriteLine("       " + string.Join(" ", paper.Select((x, i) => (x, i)).Where(x => x.x[0] == 'Q' && (x.i == 0 || paper[x.i - 1] != "R" + x.x[1..])).Take(5).Select(x => "[" + string.Join(" ", paper.Skip(x.i - 3).Take(5)) + "]")));
Environment.Exit(ok ? 0 : 1);
return 0;
