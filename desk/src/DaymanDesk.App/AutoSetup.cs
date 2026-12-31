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
    /// <summary>One run of the flow at a time, and the code it runs with.</summary>
    readonly SemaphoreSlim _one = new(1);
    bool _busy, _installed, _listening;
    string? _code;

    public Step Now { get; private set; } = Step.Installing;
    public SetupSteps Steps { get; } = new();
    /// <summary>A receipt nobody could read: the window shows its lines, once, instead of waiting for another one.</summary>
    public ReceiptRecord? Offer { get; private set; }
    /// <summary>Why a code is asked for (null: simply none came with the file).</summary>
    public string? CodeText { get; private set; }
    public string? InstallError { get; private set; }
    /// <summary>Which step of the install was refused, for the copied report.</summary>
    public string? InstallErrorId { get; private set; }
    /// <summary>The code of a setup file opened on a PC that belongs to a shop already: the window asks before anything changes.</summary>
    public string? OtherCode { get; private set; }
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
        // The self-check's first remedy: whatever the doctor can repair.
        _rt.Repairs.Insert(0, new Remedy("doctor", null, async _ => { await ExamineAsync().ConfigureAwait(false); return Findings.Any(f => f.State == FindingState.Fixed); }));
        _clock = new System.Threading.Timer(_ => Tick(), null, 5000, 5000);
        if (rt.Cfg.Current.Listen && rt.Cfg.Current.Paired && SetupSteps.Done(rt.Cfg.Current)) Now = Step.Ready;
    }

    /// <summary>No Desk was ever set up on this PC with its printers: it is set up to listen. A 2.x shop keeps its ways.</summary>
    public static bool Fresh(DeskConfig c) => c.Listen || c.SetupCode != null || (!c.Active && c.Printers.Count == 0 && !c.Network.Enabled);

    /// <summary>
    /// The whole flow, in the background: at the program's start, for a code that was typed or came with the setup file opened
    /// again, and after a refusal. What is done already is passed over.
    /// </summary>
    public void Begin(string? code) => Task.Run(async () =>
    {
        code ??= _rt.Cfg.Current is { Paired: false, SetupCode: { Length: > 0 } left } ? left : null; // a restart before the pairing goes on with the same code
        lock (_lock)
        {
            // The file opened twice: the code works once, so two never try it at the same time.
            if (_busy && (code == null || code == _code)) return;
            _pairing.Cancel();
        }
        await _one.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_lock) (_busy, _code) = (true, code);
            await RunAsync(code).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _rt.Log.Error("setup: " + ex);
            (InstallError, InstallErrorId) = ("حدث خطأ غير متوقع أثناء الإعداد.", ex.GetType().Name);
            Go(Step.InstallFailed);
        }
        finally
        {
            lock (_lock) _busy = false;
            _one.Release();
        }
    });

    async Task RunAsync(string? code)
    {
        if (SetupSteps.OtherShop(_rt.Cfg.Current, code)) (OtherCode, code) = (code, null); // the window asks; until then nothing changes
        if (_listening && !_rt.Cfg.Current.Listen) _installed = _listening = false; // «إيقاف» took the tasks away
        if (_listening && _rt.Cfg.Current.Paired) { Changed?.Invoke(); return; }
        if (!_rt.Cfg.Current.Paired) _rt.Cfg.Update(c => c.SetupCode = code ?? "");
        if (!Install()) return;
        if (!_rt.Cfg.Current.Paired)
        {
            if (DeskAgent.PairCodeProblem(code) != null) { AskCode(null); return; }
            if (!await PairAsync(code!).ConfigureAwait(false)) return;
        }
        Listen();
    }

    /// <summary>The owner's answer to «هل تريد ربطه بالمحل الجديد؟». Yes: nothing of the old shop stays on this PC.</summary>
    public void AnswerOther(bool move)
    {
        if (OtherCode is not { } code) return;
        OtherCode = null;
        if (move) Leave(code);
        else _rt.Log.Info("setup: another shop's code, the owner keeps the shop this pc has");
    }

    /// <summary>The old shop's receipts are being sent.</summary>
    public bool Sending { get; private set; }

    /// <summary>
    /// This PC goes to another shop (code null: the window asks for it). The old shop's waiting receipts are its customers' points:
    /// they are sent first; those that cannot be stay apart and go out as that shop's when the server answers (FormerShops).
    /// </summary>
    public void Leave(string? code) => InBackground(async () =>
    {
        if (Sending) return;
        Sending = true;
        Changed?.Invoke();
        bool reading = _rt.Queues.Running;
        try
        {
            _rt.Queues.Stop(); // no new paper between the last receipt sent and the new shop
            await _rt.Agent.SendWaitingAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
            _rt.Agent.ForgetShop(code ?? "");
        }
        finally
        {
            Sending = false;
            if (reading) _rt.Queues.Start();
            Changed?.Invoke();
        }
        _listening = false;
        Steps.Restart();
        _number = null;
        Findings = Array.Empty<Finding>();
        Offer = null;
        _hints.Unread = _hints.NotSales = 0;
        _hints.SlipFailed = false;
        Begin(code);
    });

    /// <summary>The program in Program Files with its two tasks, before anything else: a restart then goes on by itself.</summary>
    bool Install()
    {
        if (_installed) return true;
        Go(Step.Installing);
        try
        {
            if (!_rt.Cfg.Current.Listen || !Installer.RunningInstalled) Installer.EnsureInstalled(_rt.Shell, _rt.Log);
            (_hints.Blocked, InstallErrorId) = (null, null);
            return _installed = true;
        }
        catch (SetupException ex)
        {
            _rt.Log.Error("setup: install: " + ex.Message);
            (InstallError, InstallErrorId) = (ex.Arabic, ex.Id);
            // Windows refused our file or our task: most often the antivirus, and then the doctor says what to do there.
            _hints.Blocked = "install refused: " + ex.Id;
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

    /// <summary>Pairs, waiting out a slow or missing network as long as it takes; only the code's own refusal asks for another.</summary>
    async Task<bool> PairAsync(string code)
    {
        var cancel = new CancellationTokenSource();
        lock (_lock) _pairing = cancel;
        Go(Step.Pairing);
        for (int attempt = 1; ; attempt++)
        {
            var r = await _rt.Agent.PairAsync(code, Environment.MachineName).ConfigureAwait(false);
            if (r.Ok || _rt.Cfg.Current.Paired) // (paired meanwhile behind «تفاصيل»)
            {
                _rt.Cfg.Update(c => { c.SetupStage = SetupSteps.Paired; c.SetupCode = null; c.Doctor = null; });
                Steps.Restart();
                _number = null;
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
        _listening = true;
        if (_rt.Cfg.Current.SetupCode != null) _rt.Cfg.Update(c => c.SetupCode = null);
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
        if (!Adding) _rt.Queues.All = false;
    }

    /// <summary>
    /// What brings the doctor in by itself: a minute without the first paper, a start of the program, a problem that has just
    /// begun, or a till that had papers yesterday and none since while the PC has been on for hours.
    /// </summary>
    void Tick()
    {
        if (Now == Step.AskQr && _number == null) PrintCheck();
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
            _rt.Queues.All = true; // maybe the POS prints on another printer of this PC now: looked for until a receipt comes (DeskAgent.FollowTheTill)
            _ = ExamineAsync();
        }
    }

    void OnState()
    {
        var p = _rt.Cfg.Current.LastProblem;
        if (p != _problem && Worth.Contains(p)) _problemStarted = true;
        _problem = p;
        // Paired behind «تفاصيل»; or unpaired there or by the dashboard: never «كل شيء جاهز» without a shop.
        if (_rt.Cfg.Current.Paired ? Now == Step.NeedCode : Now > Step.NeedCode) Begin(null);
        Changed?.Invoke();
    }

    void OnPaper(ReceiptRecord r)
    {
        if (!_rt.Cfg.Current.Listen) return;
        if (r.Unconfirmed && Now == Step.Ready) return; // another printer, looked at only to find where the till prints now
        _rt.Cfg.Update(c =>
        {
            c.LastPaperAt = DateTimeOffset.UtcNow;
            if (r.NonReceipt || r.Total is not > 0 || r.Printer == null || c.SalePrinters.FirstOrDefault() == r.Printer) return;
            c.SalePrinters.Remove(r.Printer);
            c.SalePrinters.Insert(0, r.Printer);
            if (c.SalePrinters.Count > 3) c.SalePrinters.RemoveAt(3);
        });
        if (Adding && !r.Unconfirmed) return; // the till goes on selling while another printer is added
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
        if (Steps.AskQr) PrintCheck();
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

    /// <summary>The owner adds a second receipt printer: two receipts from it and his yes, as in the setup. The first one goes on meanwhile.</summary>
    public bool Adding { get; private set; }

    public void AddPrinter()
    {
        if (Now != Step.Ready || Adding || !_rt.Cfg.Current.Listen) return;
        Adding = _rt.Agent.AddingPrinter = true;
        Steps.Restart();
        _number = null;
        Offer = null;
        _hints.Unread = _hints.NotSales = 0;
        _rt.Queues.All = true;
        WaitForPaper();
        Go(Step.Papers);
    }

    /// <summary>He closed the window, or the printer is confirmed: only confirmed printers are read again.</summary>
    public void StopAdding()
    {
        if (!Adding) return;
        Adding = _rt.Agent.AddingPrinter = false;
        _rt.Queues.All = false;
        StopWaiting();
        if (Now != Step.Ready) { Steps.Restart(); Go(Step.Ready); }
    }

    /// <summary>«نعم، صحيحة»: they are his receipts, and their numbers are right.</summary>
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

    /// <summary>The digits on the page of the check slip that was printed last; null: it waits for the server (no internet).</summary>
    string? _number;
    int _printing;
    public bool CheckPrinted => _number != null;
    /// <summary>He typed other digits.</summary>
    public bool WrongNumber { get; private set; }

    /// <summary>One check slip for the newest receipt, as soon as the server has told us where its page is.</summary>
    void PrintCheck(bool again = false)
    {
        if (_number != null && !again || IsPreview || Interlocked.Exchange(ref _printing, 1) == 1) return;
        InBackground(async () =>
        {
            try
            {
                if (Steps.Sales.LastOrDefault() is not { } last) return;
                if (_rt.Agent.CheckSlip(last) is not { } check)
                {
                    _rt.Log.Info("setup: the check slip waits for the server");
                    await _rt.Agent.EnsureKeyAsync().ConfigureAwait(false);
                    await _rt.Agent.RefillPoolAsync().ConfigureAwait(false);
                    if (_rt.Agent.CheckSlip(last) is not { } later) return; // Tick asks again
                    check = later;
                }
                if (_rt.PrintCheck(Steps.Printer, check.Slip)) (_number, WrongNumber) = (check.Number, false);
            }
            finally { Interlocked.Exchange(ref _printing, 0); Changed?.Invoke(); }
        });
    }

    /// <summary>What he typed after scanning the check slip. Right: his phone read a slip of this printer, and the server knew the shop and the device.</summary>
    public bool Check(string typed)
    {
        string digits = new(Ui.Latin(typed).Where(ch => ch is >= '0' and <= '9').ToArray());
        if (_number == null || digits != _number)
        {
            WrongNumber = true;
            Changed?.Invoke();
            return false;
        }
        (_number, WrongNumber) = (null, false);
        Steps.Answer(true);
        Findings = Array.Empty<Finding>();
        _rt.Log.Info("setup: the owner scanned the check slip");
        Reach(SetupSteps.QrPrinted);
        Go(Step.Ready);
        return true;
    }

    /// <summary>After both ways failed and the printer was seen to: the check from its own place, nothing is installed or paired again.</summary>
    public void CheckAgain()
    {
        _hints.SlipFailed = false;
        _number = null;
        Steps.CheckAgain();
        Go(Step.AskQr);
        PrintCheck();
    }

    /// <summary>No check slip came out, or the phone does not read it.</summary>
    public void NoSlip()
    {
        Go(Step.OtherSlip);
        Task.Run(async () =>
        {
            // First the printer itself: paused, out of paper or off, no way of printing helps. Repaired or explained, then asked again.
            while (Examining) await Task.Delay(200).ConfigureAwait(false); // one that began before the question
            await ExamineAsync().ConfigureAwait(false);
            if (Findings.Any(f => f.State != FindingState.Ok && Doctor.OfPrinter(f.Id))) { Go(Step.AskQr); PrintCheck(again: true); return; }
            Steps.Answer(false);
            if (!Steps.SlipFailed && _rt.TryOtherSlip()) { Steps.SlipPrinted(); Go(Step.AskQr); return; }
            _hints.SlipFailed = true;
            _number = null;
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
            var pc = new DoctorPc(_rt.Cfg, _rt.Log, _rt.Shell, () => _hints, _rt.Cfg.Current.Listen, reads: _rt.Queues.Running);
            var found = await Task.Run(() => Doctor.Run(pc)).ConfigureAwait(false);
            // A receipt that came meanwhile answered the question.
            if (!_hints.NoPaper) found = found.Where(x => x.Id != Doctor.NoPaper).ToList();
            Findings = found;
            var ids = Doctor.Ids(found);
            _rt.Log.Info("doctor: " + (ids.Count == 0 ? "all well" : string.Join(", ", found.Where(x => x.Problem).Select(x => x.Id + " (" + x.Detail + ")"))));
            var before = _rt.Cfg.Current.Doctor;
            _rt.Cfg.Update(c => c.Doctor = ids);
            // By code only (the heartbeat's doctor field): details may name a program or a printer, they stay in this PC's log and report.
            if (before == null || !before.SequenceEqual(ids)) Tell();
        }
        catch (Exception ex) { _rt.Log.Error("doctor: " + ex); }
        finally
        {
            _lastExam = DateTimeOffset.UtcNow;
            Interlocked.Exchange(ref _examining, 0);
            Changed?.Invoke();
        }
    }

    public string Report() => Doctor.Report(Findings, Runtime.Version, DoctorPc.WindowsName, _rt.Cfg.Current.ShopName, _rt.Cfg.Current.SetupStage, Amman.Now, InstallErrorId);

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
        if (step == Step.Ready) StopAdding();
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
