using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Desk 3: the setup without questions, behind SetupForm: installs the program, pairs with the code of the setup's file
/// name, listens to the Windows queue, counts the two receipts, and calls the doctor when something does not move. It lives
/// as long as the program on a PC that listens, so the server always knows the stage and what is wrong.
/// </summary>
sealed class AutoSetup : IDisposable
{
    public enum Step { Installing, InstallFailed, Pairing, NeedCode, Papers, AskNumbers, AskQr, OtherSlip, Ready }

    /// <summary>After this long without any paper the window says why (the doctor), not «please wait».</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(60), LookAgain = TimeSpan.FromSeconds(90), LookRarely = TimeSpan.FromMinutes(30);
    /// <summary>Problems of the running program whose cause the doctor may find (and repair).</summary>
    static readonly string[] Worth = { Problems.Offline, Problems.ClockWrong, Problems.QrPrintFailed, Problems.PrinterUnreachable, Problems.OcrUnavailable };

    readonly Runtime _rt;
    readonly DoctorHints _hints = new();
    readonly object _lock = new();
    PosWatch? _pos;
    DateTimeOffset _waitingSince = DateTimeOffset.MaxValue;
    DateTimeOffset _lastExam = DateTimeOffset.MinValue, _quietExam = DateTimeOffset.MinValue;
    readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    readonly System.Threading.Timer? _clock;
    string? _problem;
    bool _problemStarted;
    int _examining;
    CancellationTokenSource _pairing = new();

    public Step Now { get; private set; } = Step.Installing;
    public SetupSteps Steps { get; } = new();
    /// <summary>A receipt nobody could read: the window shows its lines, once, instead of waiting for another one.</summary>
    public ReceiptRecord? Offer { get; private set; }
    /// <summary>Why a code is asked for (null: simply none came with the file).</summary>
    public string? CodeText { get; private set; }
    public string? InstallError { get; private set; }
    public IReadOnlyList<Finding> Findings { get; private set; } = Array.Empty<Finding>();
    public bool Examining => _examining != 0;
    /// <summary>The first real cause, shown in the window.</summary>
    public Finding? Blocker => Doctor.First(Findings);
    internal bool IsPreview { get; }
    /// <summary>Raised on any thread.</summary>
    public event Action? Changed;

    /// <param name="preview">--screenshots: no clock, nothing happens by itself.</param>
    public AutoSetup(Runtime rt, bool preview = false)
    {
        _rt = rt;
        IsPreview = preview;
        if (preview) return;
        _rt.ReceiptProcessed += OnPaper;
        _rt.StateChanged += OnState;
        _clock = new System.Threading.Timer(_ => Tick(), null, 5000, 5000);
        if (rt.Cfg.Current.Listen && rt.Cfg.Current.Paired && SetupSteps.Done(rt.Cfg.Current)) Now = Step.Ready;
    }

    /// <summary>No Desk was ever set up on this PC with its printers: it is set up to listen. A 2.x shop keeps its ways.</summary>
    public static bool Fresh(DeskConfig c) => c.Listen || c.SetupCode != null || (!c.Active && c.Printers.Count == 0 && !c.Network.Enabled);

    /// <summary>The whole flow, in the background. Already done parts are passed over, so it can be started again any time.</summary>
    public void Begin(string? code) => Task.Run(async () =>
    {
        try { await RunAsync(code).ConfigureAwait(false); }
        catch (Exception ex)
        {
            _rt.Log.Error("setup: " + ex);
            InstallError = "حدث خطأ غير متوقع أثناء الإعداد.";
            Go(Step.InstallFailed);
        }
    });

    async Task RunAsync(string? code)
    {
        // A restart before the pairing (a missing network often asks for one) goes on with the same code.
        if (!_rt.Cfg.Current.Paired)
        {
            code ??= _rt.Cfg.Current.SetupCode;
            _rt.Cfg.Update(c => c.SetupCode = code ?? "");
        }
        if (!Install()) return;
        if (!_rt.Cfg.Current.Paired)
        {
            if (DeskAgent.PairCodeProblem(code) != null) { AskCode(null); return; }
            if (!await PairAsync(code!).ConfigureAwait(false)) return;
        }
        Listen();
    }

    /// <summary>The program in Program Files with its two tasks, before anything else: a restart then goes on by itself.</summary>
    bool Install()
    {
        Go(Step.Installing);
        try
        {
            if (!_rt.Cfg.Current.Listen || !Installer.RunningInstalled) Installer.EnsureInstalled(_rt.Shell, _rt.Log);
            _hints.Blocked = null;
            return true;
        }
        catch (SetupException ex)
        {
            _rt.Log.Error("setup: install: " + ex.Message);
            InstallError = ex.Arabic;
            // The copy refused by Windows is most often the antivirus; a refused task is told by the tasks themselves.
            if (!File.Exists(Installer.InstalledExe)) _hints.Blocked = "copy to program files refused";
            Go(Step.InstallFailed);
            _ = ExamineAsync();
            return false;
        }
    }

    void AskCode(string? why)
    {
        CodeText = why;
        Go(Step.NeedCode);
    }

    /// <summary>A code typed in the window, or one handed over by the setup file run again.</summary>
    public void UseCode(string code) => Task.Run(async () =>
    {
        _pairing.Cancel();
        if (_rt.Cfg.Current.Paired) return;
        _rt.Cfg.Update(c => c.SetupCode = code);
        if (await PairAsync(code).ConfigureAwait(false)) Listen();
    });

    /// <summary>Pairs, waiting out a slow or missing network as long as it takes; only the code's own refusal asks for another.</summary>
    async Task<bool> PairAsync(string code)
    {
        var cancel = new CancellationTokenSource();
        lock (_lock) _pairing = cancel;
        Go(Step.Pairing);
        for (int attempt = 1; ; attempt++)
        {
            var r = await _rt.Agent.PairAsync(code, Environment.MachineName).ConfigureAwait(false);
            if (r.Ok)
            {
                _rt.Cfg.Update(c => { c.SetupStage = SetupSteps.Paired; c.SetupCode = null; c.Doctor = null; });
                Steps.Restart();
                return true;
            }
            if (cancel.IsCancellationRequested) return false;
            if (!r.Transient)
            {
                _rt.Cfg.Update(c => c.SetupCode = "");
                AskCode(r.Error switch
                {
                    "CODE_EXPIRED" => "انتهت صلاحية رمز هذا الملف. نزّل ملف التثبيت من جديد من لوحة التحكم، أو اكتب هنا رمزاً جديداً.",
                    "CODE_NOT_FOUND" => "رمز هذا الملف استُعمل من قبل أو غير صحيح. نزّل ملف التثبيت من جديد من لوحة التحكم، أو اكتب هنا رمزاً جديداً.",
                    _ => DeskAgent.PairError(r),
                });
                return false;
            }
            // Once is a slow start of the network; twice has a cause to show (and a wrong clock or missing root to repair).
            if (attempt % 6 == 2) await ExamineAsync().ConfigureAwait(false);
            try { await Task.Delay(Math.Min(60, Math.Max(5, r.RetryAfterSeconds ?? 5)) * 1000, cancel.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return false; }
        }
    }

    void Listen()
    {
        _rt.ListenFromSetup();
        Installer.AddUninstallEntry(_rt.Log);
        Findings = Array.Empty<Finding>();
        bool done = SetupSteps.Done(_rt.Cfg.Current);
        if (!done) { Reach(SetupSteps.Listening); WaitForPaper(); }
        Go(done ? Step.Ready : Step.Papers);
        // Before the owner prints: a paused printer, an old Desk, a till that forgets everything. At a later start a minute
        // passes first (Tick): the spooler and the network come up after us.
        if (!done) _ = ExamineAsync();
    }

    void WaitForPaper()
    {
        _waitingSince = DateTimeOffset.UtcNow;
        _pos ??= new PosWatch();
    }

    void StopWaiting()
    {
        _waitingSince = DateTimeOffset.MaxValue;
        _hints.NoPaper = false;
        _pos?.Dispose();
        _pos = null;
    }

    /// <summary>
    /// What brings the doctor in by itself: a minute without the first paper, a start of the program, a problem that has just
    /// begun, or a till that had papers yesterday and none since while the PC has been on for hours.
    /// </summary>
    void Tick()
    {
        if (Examining || !_rt.Cfg.Current.Listen) return;
        var now = DateTimeOffset.UtcNow;
        bool waiting = _waitingSince != DateTimeOffset.MaxValue, waited = waiting && now - _waitingSince >= Patience;
        if (Now == Step.Papers && waited && (!_hints.NoPaper || now - _lastExam >= (now - _waitingSince < TimeSpan.FromMinutes(15) ? LookAgain : LookRarely)))
        {
            _hints.NoPaper = true;
            _ = ExamineAsync();
        }
        else if (Now == Step.Papers && _problemStarted && now - _lastExam >= Patience)
        {
            _problemStarted = false; // a slip that could not print, a printer that went off in the middle of the setup
            _ = ExamineAsync();
        }
        else if (Now == Step.Ready && (_lastExam == DateTimeOffset.MinValue ? now - _startedAt >= Patience : (_problemStarted || Blocker != null) && now - _lastExam >= LookRarely))
        {
            _problemStarted = false; // once at each start, when a problem starts, and until what was found is gone
            _ = ExamineAsync();
        }
        else if (Now == Step.Ready && now - _quietExam >= TimeSpan.FromHours(20) && Doctor.QuietTooLong(_rt.Cfg.Current.LastPaperAt, now, _startedAt))
        {
            if (!waiting) { WaitForPaper(); return; } // first watch for a minute whether the POS prints past Windows
            if (!waited) return;
            _quietExam = now;
            _hints.NoPaper = true;
            _ = ExamineAsync();
        }
    }

    void OnState()
    {
        var p = _rt.Cfg.Current.LastProblem;
        if (p != _problem && Worth.Contains(p)) _problemStarted = true;
        _problem = p;
        Changed?.Invoke();
    }

    void OnPaper(ReceiptRecord r)
    {
        if (!_rt.Cfg.Current.Listen) return;
        _rt.Cfg.Update(c =>
        {
            c.LastPaperAt = DateTimeOffset.UtcNow;
            if (r.NonReceipt || r.Total is not > 0 || r.Printer == null || c.SalePrinters.FirstOrDefault() == r.Printer) return;
            c.SalePrinters.Remove(r.Printer);
            c.SalePrinters.Insert(0, r.Printer);
            if (c.SalePrinters.Count > 3) c.SalePrinters.RemoveAt(3);
        });
        bool waited = _waitingSince != DateTimeOffset.MaxValue;
        if (waited) StopWaiting();
        if (Blocker != null && (waited || DateTimeOffset.UtcNow - _lastExam > TimeSpan.FromMinutes(1))) _ = ExamineAsync(); // it may be gone: the server hears that too
        // Three receipts in a row that are not understood: the owner is shown what to do; one that is clears it.
        int unread = _hints.Unread;
        _hints.Unread = r.Unsure || (r.Kind == ReceiptKind.Unknown && !r.NonReceipt) ? unread + 1 : r.NonReceipt ? unread : 0;
        if (_hints.Unread == Doctor.UnreadLimit || (unread >= Doctor.UnreadLimit && _hints.Unread == 0)) _ = ExamineAsync();
        Reach(Steps.Paper(r));
        if (Steps.Unread is { } lost && Steps.Sales.Count == 0) _ = OfferAsync(lost);
        int none = _hints.NotSales;
        _hints.NotSales = Now == Step.Ready ? 0 : Steps.NotSales;
        if (_hints.NotSales == Doctor.UnreadLimit && none < Doctor.UnreadLimit) _ = _rt.Agent.ReportNoSaleAsync(r);
        if (none >= Doctor.UnreadLimit != _hints.NotSales >= Doctor.UnreadLimit) _ = ExamineAsync();
        Follow();
    }

    /// <summary>Where the papers stand, after one came or the owner said something.</summary>
    void Follow()
    {
        if (Now is not (Step.Papers or Step.AskNumbers or Step.AskQr)) { Changed?.Invoke(); return; }
        if (Steps.Finished) { Reach(SetupSteps.QrPrinted); Go(Step.Ready); }
        else if (Steps.OneMore && !_rt.Cfg.Current.QrEnabled) Go(Step.Ready); // the owner switched the QR off: there is no slip to ask about
        else Go(Steps.AskQr ? Step.AskQr : Steps.AskNumbers ? Step.AskNumbers : Step.Papers);
    }

    /// <summary>A few seconds later, for a kitchen ticket is often followed by the receipt itself.</summary>
    async Task OfferAsync(ReceiptRecord paper)
    {
        await Task.Delay(6000).ConfigureAwait(false);
        if (Steps.Unread != paper || Steps.Sales.Count > 0 || Now != Step.Papers) return;
        Offer = paper;
        Changed?.Invoke();
    }

    /// <summary>«نعم، صحيحة»: the reader was not sure of the numbers, a person is.</summary>
    public void NumbersRight() => InBackground(async () =>
    {
        _rt.Agent.ConfirmPapers(Steps.Sales);
        Steps.Accept();
        await SettleAsync().ConfigureAwait(false);
    });

    /// <summary>The owner showed the two lines on this paper: the other one is read again with that.</summary>
    public void Shown(ReceiptRecord paper) => InBackground(async () =>
    {
        Offer = null;
        _hints.Unread = 0;
        Steps.Corrected(paper, _rt.Agent.ReadAgain);
        if (Blocker?.Id == Doctor.Unreadable) { Findings = Array.Empty<Finding>(); _rt.Cfg.Update(c => c.Doctor = new List<string>()); Tell(); }
        if (Steps.Sales.Count > 0) Reach(SetupSteps.FirstSale);
        await SettleAsync().ConfigureAwait(false);
    });

    /// <summary>The newest receipt still lies on top at the printer: now that its numbers are settled its slip comes out, no other receipt is needed.</summary>
    async Task SettleAsync()
    {
        if (Steps.Sales.LastOrDefault() is { Registered: false } last) Steps.Settled(last, await _rt.Agent.SettleAsync(last).ConfigureAwait(false));
        Follow();
    }

    void InBackground(Func<Task> work) => Task.Run(async () =>
    {
        try { await work().ConfigureAwait(false); }
        catch (Exception ex) { _rt.Log.Error("setup: " + ex); Follow(); }
    });

    /// <summary>«هل خرجت ورقة عليها كود QR؟»</summary>
    public void SlipCame(bool yes)
    {
        if (yes)
        {
            Steps.Answer(true);
            // He saw the numbers of both receipts above this question and went on: from now on they count as confirmed by a person.
            var seen = Steps.Sales.ToList();
            InBackground(() => { _rt.Agent.ConfirmPapers(seen); return Task.CompletedTask; });
            Findings = Array.Empty<Finding>();
            Reach(SetupSteps.QrPrinted);
            Go(Step.Ready);
            return;
        }
        Go(Step.OtherSlip);
        Task.Run(async () =>
        {
            // First the printer itself: paused, out of paper or off, no way of printing helps. Repaired or explained, then asked again.
            while (Examining) await Task.Delay(200).ConfigureAwait(false); // one that began before the question
            await ExamineAsync().ConfigureAwait(false);
            if (Findings.Any(f => f.State != FindingState.Ok && Doctor.OfPrinter(f.Id))) { Go(Step.AskQr); return; }
            Steps.Answer(false);
            if (!Steps.SlipFailed && _rt.TryOtherSlip()) { Steps.SlipPrinted(); Go(Step.AskQr); return; }
            _hints.SlipFailed = true;
            _rt.UsualSlip();
            Go(Step.Papers);
            await ExamineAsync().ConfigureAwait(false);
        });
    }

    /// <summary>«افحص الجهاز», and by itself when something does not move. Repairs what it can, shows and sends the rest.</summary>
    public async Task ExamineAsync()
    {
        if (Interlocked.Exchange(ref _examining, 1) == 1) return;
        Changed?.Invoke();
        try
        {
            if (_rt.Cfg.Current.LastPrintKind == "image") _hints.OcrFailure = _rt.Cfg.Current.LastProblem == Problems.OcrUnavailable ? _rt.Ocr.Failure ?? "unavailable" : null;
            _hints.NetworkPrinting = _pos?.Programs ?? new List<string>();
            var pc = new DoctorPc(_rt.Cfg.Current, _rt.Log, _rt.Shell, () => _hints, _rt.Queues.Running);
            var found = await Task.Run(() => Doctor.Run(pc)).ConfigureAwait(false);
            // A receipt that came meanwhile answered the question.
            if (!_hints.NoPaper) found = found.Where(x => x.Id != Doctor.NoPaper).ToList();
            Findings = found;
            var ids = Doctor.Ids(found);
            _rt.Log.Info("doctor: " + (ids.Count == 0 ? "all well" : string.Join(", ", found.Where(x => x.Problem).Select(x => x.Id + " (" + x.Detail + ")"))));
            var before = _rt.Cfg.Current.Doctor;
            _rt.Cfg.Update(c => c.Doctor = ids);
            if (before == null || !before.SequenceEqual(ids))
            {
                Tell();
                if (ids.Count > 0) _ = _rt.Agent.ReportAsync("warn", "other", "doctor: " + string.Join("; ", found.Where(x => x.Problem).Select(x => $"{x.Id} ({x.Detail})")), force: true);
            }
        }
        catch (Exception ex) { _rt.Log.Error("doctor: " + ex); }
        finally
        {
            _lastExam = DateTimeOffset.UtcNow;
            Interlocked.Exchange(ref _examining, 0);
            Changed?.Invoke();
        }
    }

    public string Report() => Doctor.Report(Findings, Runtime.Version, DoctorPc.WindowsName, _rt.Cfg.Current.ShopName, _rt.Cfg.Current.SetupStage, Amman.Now);

    void Reach(string stage)
    {
        if (SetupSteps.Advance(_rt.Cfg, stage)) Tell();
    }

    /// <summary>The server hears of a new stage or finding now, not at the next heartbeat.</summary>
    void Tell() => Task.Run(async () =>
    {
        try { await _rt.Agent.HeartbeatAsync().ConfigureAwait(false); }
        catch (Exception ex) { _rt.Log.Warn("setup: heartbeat: " + ex.Message); }
    });

    void Go(Step step)
    {
        Now = step;
        Changed?.Invoke();
    }

    /// <summary>--screenshots: a state without Windows, a server or a printer.</summary>
    internal void Preview(Step step, IReadOnlyList<Finding>? findings = null, string? code = null)
    {
        Findings = findings ?? Array.Empty<Finding>();
        CodeText = code;
        Go(step);
    }

    public void Dispose()
    {
        _clock?.Dispose();
        _rt.ReceiptProcessed -= OnPaper;
        _rt.StateChanged -= OnState;
        _pairing.Cancel();
        StopWaiting();
    }
}
