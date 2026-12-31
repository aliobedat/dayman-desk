using System.Globalization;

namespace DaymanDesk.Core;

/// <summary>One receipt that asked for a QR: "" when its slip came out, else why not (DeskAgent.Missed), its printer, and how long the reading took.</summary>
public sealed class Outcome
{
    public string Why { get; set; } = "";
    public string Printer { get; set; } = "";
    public int Ms { get; set; }
}

/// <summary>
/// The shop's program watches itself: its last receipts against what is usual in this very shop. When they fall, the known remedies are
/// tried one after another (DeskAgent.Care.cs), each for a few receipts: what helps stays, what does not is taken back. Counts and codes
/// only, never anything of a receipt. Kept in the config; changed under its lock.
/// </summary>
public sealed class SelfCare
{
    /// <summary>The receipts looked at, the fewest that say anything, and how many judge a remedy.</summary>
    public const int Most = 60, Fewest = 20, TrialPapers = 15;
    /// <summary>After every remedy failed: quiet for so long (or until an update), then once more.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromDays(7);
    public const string Slow = "slow";

    /// <summary>The program's version the last receipts were read with.</summary>
    public string? Version { get; set; }
    public List<Outcome> Recent { get; set; } = new();
    /// <summary>What is usual here: receipts, how many of them had no slip, and the time one takes.</summary>
    public int UsualPapers { get; set; }
    public int UsualMissed { get; set; }
    public double UsualMs { get; set; }

    /// <summary>What fell (a reason of DeskAgent.Missed, or "slow") and on which printer; null: all is as usual.</summary>
    public string? Cause { get; set; }
    public string Printer { get; set; } = "";
    /// <summary>How bad it was: the share of receipts without a slip, or milliseconds.</summary>
    public double Before { get; set; }
    /// <summary>The remedy that is being tried (null: the next one is looked for), and those that were.</summary>
    public string? Trial { get; set; }
    public List<string> Tried { get; set; } = new();
    public DateTimeOffset? RestUntil { get; set; }

    public enum Step { None, Fell, Helped, DidNot }

    static double Middle(IEnumerable<int> of) { var o = of.OrderBy(v => v).ToList(); return o.Count == 0 ? 0 : o[o.Count / 2]; }
    int Missed => Recent.Count(o => o.Why.Length > 0);
    double UsualShare => UsualPapers < 2 * Fewest ? 0 : (double)UsualMissed / UsualPapers;

    public Step Add(Outcome o, string version, DateTimeOffset now)
    {
        if (Version != version)
        {
            // An update: what was before it is what is usual, and it is judged by itself. A remedy of the old version is over: it stays.
            if (Cause == null) while (Recent.Count > 0) Absorb();
            (Version, Cause, Trial, RestUntil) = (version, null, null, null);
            Recent.Clear();
            Tried.Clear();
        }
        Recent.Add(o);
        if (Trial != null) return Judge();
        if (Cause != null) return Step.Fell; // the next remedy is on its way, or the program was closed before it
        if (Recent.Count > Most) if (RestUntil == null) Absorb(); else Recent.RemoveAt(0);
        if (RestUntil is { } rest) { if (now < rest) return Step.None; RestUntil = null; }
        if (Recent.Count < Fewest || Fallen() is not { } cause) return Step.None;
        Cause = cause;
        Before = cause == Slow ? Middle(Recent.Select(x => x.Ms)) : (double)Missed / Recent.Count;
        Printer = Recent.Where(x => cause == Slow || x.Why == cause).GroupBy(x => x.Printer).OrderByDescending(g => g.Count()).First().Key;
        return Step.Fell;
    }

    /// <summary>A slip that was counted did not come out after all.</summary>
    public void TakeBack(string printer, string why)
    {
        var o = Recent.LastOrDefault(x => x.Why.Length == 0 && (printer.Length == 0 || x.Printer == printer));
        if (o != null) o.Why = why;
    }

    void Absorb()
    {
        var o = Recent[0];
        Recent.RemoveAt(0);
        if (UsualPapers >= 1000) { UsualPapers /= 2; UsualMissed /= 2; }
        UsualPapers++;
        if (o.Why.Length > 0) UsualMissed++;
        UsualMs = UsualMs == 0 ? o.Ms : UsualMs + 0.03 * (Math.Min(o.Ms, 5 * UsualMs) - UsualMs); // (one paper that waited for a busy PC says little)
    }

    /// <summary>What is much worse than usual, by far more than chance; or most receipts without a slip, usual or not.</summary>
    string? Fallen()
    {
        int n = Recent.Count, missed = Missed;
        double usual = UsualShare, more = missed - usual * n;
        if (missed * 2 > n || (UsualPapers >= 2 * Fewest && more >= 5 && more > 3 * Math.Sqrt(n * usual * (1 - usual) + 1)))
            return Recent.Where(o => o.Why.Length > 0).GroupBy(o => o.Why).OrderByDescending(g => g.Count()).First().Key;
        double ms = Middle(Recent.Select(o => o.Ms));
        return UsualPapers >= 2 * Fewest && ms >= 1500 && ms > 3 * UsualMs ? Slow : null;
    }

    Step Judge()
    {
        bool slow = Cause == Slow;
        // (Over before its time when it cannot get well any more: no more customers than needed wait for the next remedy.)
        if (Recent.Count < TrialPapers && (slow || Missed <= TrialPapers * Before / 2)) return Step.None;
        bool well = slow ? Middle(Recent.Select(o => o.Ms)) <= Before / 2 : Missed <= TrialPapers * Before / 2;
        if (!well) { Trial = null; return Step.DidNot; }
        return Step.Helped;
    }

    /// <summary>A remedy was applied: from now on the receipts judge it.</summary>
    public void Begin(string remedy) { Trial = remedy; Tried.Add(remedy); Recent.Clear(); }

    /// <summary>The end of it. Healed: watched on as usual. Not: quiet for a while.</summary>
    public void End(bool healed, DateTimeOffset now)
    {
        (Cause, Trial) = (null, null);
        Tried.Clear();
        Recent.Clear();
        RestUntil = healed ? null : now + Rest;
    }

    /// <summary>For our support, in English: numbers and codes only.</summary>
    public string Told()
    {
        string P(double v) => (100 * v).ToString("0", CultureInfo.InvariantCulture) + "%";
        return Cause == Slow ? $"reading takes {Before:0} ms, usual {UsualMs:0} ms" : $"{P(Before)} of the receipts without a slip ({Cause}), usual {(UsualPapers < 2 * Fewest ? "not known" : P(UsualShare))}";
    }
}

/// <summary>
/// The slow second reader of pictures (Tesseract, seconds on an old PC), per printer and kind of paper: where it made no paper certain
/// for a long time it is asked for every tenth paper only, and used again as soon as one of these was helped.
/// </summary>
public sealed class SecondReader
{
    public const int Useless = 60, Every = 10, SlowMs = 1000;

    /// <summary>Papers in a row it was asked for and did not help with; its usual time.</summary>
    public int InVain { get; set; }
    public double Ms { get; set; }
    public int Skipped { get; set; }
    /// <summary>A remedy of SelfCare set it aside.</summary>
    public bool Off { get; set; }

    public bool Resting => Off || (InVain >= Useless && Ms >= SlowMs);

    /// <summary>Whether this paper is read by it.</summary>
    public bool Ask()
    {
        if (!Resting || ++Skipped >= Every) { Skipped = 0; return true; }
        return false;
    }

    public void Tell(bool helped, long ms)
    {
        Ms = Ms == 0 ? ms : Ms + 0.2 * (ms - Ms);
        InVain = helped ? 0 : Math.Min(InVain + 1, 10 * Useless);
    }

    /// <summary>In front of the reader, for one paper: asks whether it is wanted when its turn comes, and takes its time.</summary>
    internal sealed class Gate : IOcr
    {
        readonly IOcr _ocr;
        readonly Func<Gate, bool> _wanted;
        readonly System.Diagnostics.Stopwatch _time = new();
        public Gate(IOcr ocr, Func<Gate, bool> wanted) { _ocr = ocr; _wanted = wanted; }

        /// <summary>Which count this paper belongs to; null: it is not counted.</summary>
        public string? Key { get; set; }
        /// <summary>It read something; it was passed over.</summary>
        public bool Used { get; private set; }
        public bool Refused { get; private set; }
        public long Ms => _time.ElapsedMilliseconds;
        public string? LanguageTag => _ocr.LanguageTag;
        public string? Failure => _ocr.Failure;

        public async Task<IReadOnlyList<OcrLine>?> ReadAsync(MonoBitmap image)
        {
            if (!_wanted(this)) { Refused = true; return null; }
            var lines = await Timed(() => _ocr.ReadAsync(image)).ConfigureAwait(false);
            Used = lines != null;
            return lines;
        }

        public Task<IReadOnlyList<OcrLine>?> ReadBlockAsync(MonoBitmap image) => Timed(() => _ocr.ReadBlockAsync(image));
        public Task<string?> ReadLineAsync(MonoBitmap crop, string allowedChars) => Timed(() => _ocr.ReadLineAsync(crop, allowedChars));

        async Task<T> Timed<T>(Func<Task<T>> read)
        {
            _time.Start();
            try { return await read().ConfigureAwait(false); }
            finally { _time.Stop(); }
        }
    }
}

/// <summary>
/// How a printer's slip goes: as ESC/POS bytes or drawn by its driver. The usual way (what the owner found, the driver, the receipt's own
/// bytes) until Windows refused or stopped on it twice in a row; then the other one, where the printer is known to take it.
/// </summary>
public static class SlipWays
{
    public const int Enough = 2;

    static string Key(string printer, bool raw) => printer + (raw ? "|raw" : "|drawn");
    static int Fails(DeskConfig c, string printer, bool raw) => c.SlipFails.TryGetValue(Key(printer, raw), out int n) ? n : 0;

    /// <param name="usual">True: bytes.</param>
    /// <param name="other">The other way is safe on this printer: bytes only on one known to speak ESC/POS, a drawing only through a driver that can draw.</param>
    public static bool Choose(DeskConfig c, string printer, bool usual, bool other) =>
        other && Fails(c, printer, usual) is var n && n >= Enough && n > Fails(c, printer, !usual) ? !usual : usual;

    /// <summary>What became of a slip. True when this changes something that is worth writing down.</summary>
    public static bool Tell(ConfigStore cfg, string printer, bool raw, bool ok)
    {
        string key = Key(printer, raw);
        if (ok && !cfg.Read(c => c.SlipFails.ContainsKey(key))) return false;
        cfg.UpdateSoon(c => { if (ok) c.SlipFails.Remove(key); else c.SlipFails[key] = Math.Min(1000, Fails(c, printer, raw) + 1); });
        return true;
    }

    /// <summary>
    /// Where a drawn slip stands: the middle of what the driver can print, at most 72 mm wide. A driver often has a wider page than the
    /// roll in the printer (A4, or 80 mm over 58): the shop's own receipts, which came out whole, then say where the paper is.
    /// </summary>
    /// <param name="ink">The left and right end of the shop's receipts as parts of the page; null: not known.</param>
    public static (int X, int Width) Area(int width, int dpi, (double Left, double Right)? ink)
    {
        int Mm(int mm) => dpi * mm * 10 / 254;
        int w = Math.Min(width, Mm(72));
        if (ink is { } i && i.Right > i.Left && (width > Mm(80) || i.Right < 0.8))
        {
            int left = Math.Max(0, (int)(i.Left * width)), right = Math.Min(width, (int)(i.Right * width));
            if (right - left < Mm(40)) (left, right) = (Math.Max(0, Math.Min(left, width - Mm(40))), Math.Min(width, left + Mm(40)));
            int most = Math.Min(right - left, Mm(72));
            return (left + (right - left - most) / 2, most);
        }
        return ((width - w) / 2, w);
    }

    /// <summary>The largest dots of a QR of this many modules, at most 6, that fit a head of this many dots (0: not known, the narrowest usual one).</summary>
    public static int Dots(int modules, int head) => Math.Max(3, Math.Min(6, (head is >= 200 and < 384 ? head : 384) / Math.Max(1, modules)));
}
