namespace DaymanDesk.Core;

/// <summary>
/// What SelfCare may try when this shop's receipts lose their slips. Each is safe by itself: it changes nothing on a customer's paper and
/// weakens no rule of reading. Try: true when there was something to do (the next receipts then say whether it helped).
/// </summary>
public sealed class Remedy
{
    public Remedy(string id, string[]? causes, Func<string, Task<bool>> apply, Action<string>? undo = null) { Id = id; Causes = causes; Try = apply; Undo = undo; }
    public string Id { get; }
    /// <summary>The causes it can help with (null: any).</summary>
    public string[]? Causes { get; }
    /// <summary>For this printer.</summary>
    public Func<string, Task<bool>> Try { get; }
    /// <summary>It did not help: as before. Null: it was a repair, there is nothing to take back.</summary>
    public Action<string>? Undo { get; }
}

/// <summary>Desk 3: the program adapts to the PC and the printers it finds, and heals itself (docs/ADAPT.md).</summary>
public sealed partial class DeskAgent
{
    static readonly string[] Unsure = { Missed.UnsureTotal, Missed.UnsureNumber, Missed.Unreadable, Missed.Error };

    /// <summary>Repairs of Windows, which the App adds; tried first, in this order.</summary>
    public List<Remedy> Repairs { get; set; } = new();
    int _caring;

    // ---------- the self-check ----------

    /// <summary>A receipt that asked for a QR. The server's own refusals say nothing about this PC. Under the config's lock.</summary>
    SelfCare.Step Watched(DeskConfig c, ReceiptRecord rec, string printer, int ms) =>
        !c.Listen || rec.Missed is Missed.Refused or Missed.OutOfRange or Missed.Several ? SelfCare.Step.None
            : c.Care.Add(new Outcome { Why = rec.QrPrinted ? "" : rec.Missed ?? Missed.Late, Printer = printer, Ms = ms }, _version, _now());

    async Task CareAsync(SelfCare.Step step)
    {
        if (Interlocked.Exchange(ref _caring, 1) == 1) return;
        try
        {
            var care = _cfg.Current.Care;
            var (cause, printer, told, last) = _cfg.Read(_ => (care.Cause, care.Printer, care.Told(), care.Tried.LastOrDefault()));
            if (cause == null) return;
            if (step == SelfCare.Step.Helped)
            {
                int left = _cfg.Read(_ => care.Recent.Count(o => o.Why.Length > 0));
                _cfg.Update(_ => care.End(healed: true, _now()));
                await SayAsync("info", $"self-check: {told}; {last} helped, now {left} of {SelfCare.TrialPapers} without").ConfigureAwait(false);
                return;
            }
            var all = AllRemedies();
            if (step == SelfCare.Step.DidNot) all.FirstOrDefault(r => r.Id == last)?.Undo?.Invoke(printer);
            else _log.Warn("self-check: " + told);
            foreach (var r in all)
            {
                if (_cfg.Read(_ => care.Tried.Contains(r.Id)) || r.Causes?.Contains(cause) == false) continue;
                bool applied;
                try { applied = await r.Try(printer).ConfigureAwait(false); }
                catch (Exception ex) { applied = false; _log.Warn($"self-check: {r.Id} failed: {ex.GetType().Name}"); }
                if (!applied) continue;
                _log.Info($"self-check: trying {r.Id}");
                _cfg.Update(_ => { if (care.Cause != null) care.Begin(r.Id); });
                return;
            }
            string tried = _cfg.Read(_ => care.Tried.Count == 0 ? "no remedy fits" : "tried without help: " + string.Join(", ", care.Tried));
            _cfg.Update(_ => care.End(healed: false, _now()));
            await SayAsync("warn", $"self-check: {told}; {tried}").ConfigureAwait(false);
        }
        catch (Exception ex) { _log.Error("self-check: " + ex.GetType().Name + ": " + ex.Message); }
        finally { Interlocked.Exchange(ref _caring, 0); }
    }

    /// <summary>To the log and to us. Never a printer's name: the shop gave it.</summary>
    async Task SayAsync(string level, string message)
    {
        if (level == "warn") _log.Warn(message); else _log.Info(message);
        await ReportAsync(level, "other", message, force: true).ConfigureAwait(false);
    }

    /// <summary>The App found out something about a printer by itself (another way for its slips): the log has it already, we hear it too.</summary>
    public Task AdaptedAsync(string what) => ReportAsync("info", "other", "adapted: " + what, force: true);

    List<Remedy> AllRemedies()
    {
        var o = Repairs.ToList();
        // The second reader set aside where it only costs time; asked for every paper again where numbers are in doubt.
        o.Add(new Remedy("second_reader_off", new[] { Missed.Late, SelfCare.Slow }, p => Task.FromResult(SetSecond(p, true)), p => SetSecond(p, false)));
        o.Add(new Remedy("second_reader_on", Unsure, p => Task.FromResult(SetSecond(p, false))));
        // What was learned of the shapes of digits: a new head or font may contradict it. The arithmetic proves them again.
        o.Add(new Remedy("shapes_again", Unsure, p => Task.FromResult(ForgetShapes(p))));
        return o;
    }

    // ---------- the second reader ----------

    static string SecondKey(string printer, bool sale) => printer + (sale ? "|sale" : "|other");

    /// <summary>Tesseract for this paper. Where our own letters cannot read at all it is the only reader, and always asked.</summary>
    SecondReader.Gate? SecondFor(PaperRead r, string printer) => _ocr == null ? null : new SecondReader.Gate(_ocr, gate =>
    {
        if (r.Readings.Count == 0 || !Trusted(printer)) return true;
        string key = gate.Key = SecondKey(printer, SaleLike(Judge(r, printer)));
        bool ask = _cfg.Read(c => !c.SecondReaders.TryGetValue(key, out var s) || s.Ask());
        if (!ask) _log.Info("ocr: the second reader is passed over: it did not help here for long");
        return ask;
    });

    /// <summary>It read this paper. It helped when the paper is certain now: the first reading alone was not enough, or nobody else was asked.</summary>
    void ToldBySecond(SecondReader.Gate gate, bool helped, string printer)
    {
        if (gate is not { Used: true, Key: { } key }) return;
        long ms = gate.Ms;
        _cfg.UpdateSoon(c =>
        {
            if (!c.SecondReaders.TryGetValue(key, out var s)) c.SecondReaders[key] = s = new SecondReader();
            bool rested = s.Resting;
            s.Tell(helped, ms);
            if (rested != s.Resting) _log.Info($"ocr: the second reader on «{printer}» is " + (s.Resting ? "asked rarely now" : "asked for every paper again"));
        });
    }

    /// <summary>True when that changed something.</summary>
    bool SetSecond(string printer, bool off)
    {
        if (_ocr == null || PrintLetters.Shipped == null) return false;
        bool changed = false;
        _cfg.Update(c =>
        {
            foreach (bool sale in new[] { true, false })
                if (c.SecondReaders.TryGetValue(SecondKey(printer, sale), out var s) && s.Resting != off) { (s.Off, s.InVain, changed) = (off, 0, true); }
        });
        return changed;
    }

    bool ForgetShapes(string printer)
    {
        bool had = false;
        lock (_reader)
            _cfg.Update(c =>
            {
                if (c.Memories.TryGetValue(printer, out var m) && m.Digits.Shapes.Count > 0) { m.Digits = new DigitMemory(); had = true; }
                if (c.Shapes.Remove(printer)) had = true;
            });
        return had;
    }

    // ---------- where the paper is ----------

    static (double Left, double Right)? Span(ReceiptPage? page)
    {
        if (page is not { Exact: true, Width: > 0, Runs.Count: >= 5 } || page.Source is not ("emf" or "xps")) return null;
        double left = page.Runs.Min(r => r.X) / page.Width, right = page.Runs.Max(r => r.Right) / page.Width;
        return left >= -0.01 && right <= 1.01 && right > left ? (Math.Max(0, left), Math.Min(1, right)) : null;
    }

    /// <summary>The ends of the receipts seen on this printer, this one too.</summary>
    (double Left, double Right)? InkOf(string printer, ReceiptPage? page)
    {
        var known = _cfg.Read(c => c.Ink.TryGetValue(printer, out var i) && i is { Length: 2 } ? (i[0], i[1]) : ((double Left, double Right)?)null);
        if (Span(page) is not { } now) return known;
        return known is { } k ? (Math.Min(k.Left, now.Left), Math.Max(k.Right, now.Right)) : now;
    }

    void KeepInk(string printer, ReceiptPage? page)
    {
        if (Span(page) == null || InkOf(printer, page) is not { } all) return;
        if (InkOf(printer, null) is { } known && known == all) return;
        _cfg.UpdateSoon(c => c.Ink[printer] = new[] { all.Left, all.Right });
    }
}
