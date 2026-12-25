using System.Drawing.Drawing2D;
using System.Globalization;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>
/// Desk 3: the one window of a shop that listens: three lines that tick by themselves, what the doctor says when one does
/// not, and afterwards «كل شيء جاهز». No printer list and no field confirmation; both stay behind a quiet link.
/// </summary>
sealed class SetupForm : Form
{
    static readonly int W = Ui.Px(640), TextW = W - 60 - Ui.Px(56);
    readonly Runtime _rt;
    readonly AutoSetup _auto;
    readonly MainForm? _main;

    readonly Label _heading = Ui.Text("", Ui.Huge), _sub = Ui.Text("", Ui.Large, Ui.Muted, W - 80);
    readonly StepLine _pair = new(1), _print = new(2), _qr = new(3);
    readonly Card _ready = new("", W), _stopped = new("", W);
    readonly Label _today = Ui.Text("", Ui.Large, Ui.Ink2, W - 60);
    readonly Callout _callout = new(W);
    readonly LatinTextBox _code = new() { Width = Ui.Px(260), MaxLength = 14, RightToLeft = RightToLeft.No, CharacterCasing = CharacterCasing.Upper, Font = new Font("Consolas", 16f), Margin = new Padding(4, 8, 4, 4), TextAlign = HorizontalAlignment.Center };
    readonly RoundButton _usecode = Ui.Primary("ربط"), _retry = Ui.Primary("إعادة المحاولة"), _yes = Ui.Primary("نعم، خرجت"), _no = Ui.Secondary("لا، لم تخرج"), _again = Ui.Secondary("أعد الفحص"), _show = Ui.Secondary("حدّد السطرين"), _ok = Ui.Primary("تمام"), _start = Ui.Primary("تشغيل"),
        _right = Ui.Primary("نعم، صحيحة"), _notRight = Ui.Secondary("لا، غير صحيحة");
    readonly LinkLabel _otherShop = Link("ليس محلك؟"), _wrong = Link("الأرقام غير صحيحة"), _wrongLater = Link("الأرقام غير صحيحة"), _add = Link("إضافة طابعة فواتير أخرى"), _examine = Link("افحص الجهاز"), _copy = Link("انسخ التقرير"), _details = Link("تفاصيل"), _remove = Link("إزالة البرنامج");
    readonly FlowLayoutPanel _codeRow, _question, _numbers, _slots, _stack;
    readonly SaleSlot _first = new("الفاتورة 1"), _second = new("الفاتورة 2");
    readonly System.Windows.Forms.Timer _hide = new() { Interval = 12_000 };
    AutoSetup.Step? _shown;
    ReceiptRecord? _offered;
    bool _asked, _copied, _linesOpen, _declined, _askingShop;
    string _said = "";

    static LinkLabel Link(string text) => new()
    {
        Text = text, AutoSize = true, Font = Ui.Body, LinkColor = Ui.Accent, ActiveLinkColor = Ui.Ink, LinkBehavior = LinkBehavior.HoverUnderline, Margin = new Padding(4, 6, 14, 6),
    };

    public SetupForm(Runtime rt, AutoSetup auto, MainForm? main)
    {
        _rt = rt; _auto = auto; _main = main;
        Text = "دايماً ديسك";
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = Ui.Body;
        BackColor = Ui.Canvas;
        ClientSize = new Size(W + 60, Ui.Px(690));
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon.Value;

        var stack = _stack = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, AutoScroll = true, BackColor = Ui.Canvas, Padding = new Padding(20, 16, 20, 8) };
        var logo = new PictureBox { Size = new Size(Ui.Px(48), Ui.Px(48)), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(4, 8, 4, 4), BackColor = Ui.Canvas };
        try { logo.Image = new Icon(AppIcon.Value, 48, 48).ToBitmap(); } catch (ArgumentException) { }
        _heading.Margin = new Padding(4, 0, 4, 0);
        _sub.Margin = new Padding(6, 0, 4, 0);
        var titles = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Ui.Canvas, Margin = new Padding(6, 0, 0, 0) };
        titles.Controls.Add(_heading);
        titles.Controls.Add(_sub);
        var head = Ui.Row(logo, titles);
        head.WrapContents = false;
        head.Margin = new Padding(0, 0, 0, 14);
        stack.Controls.Add(head);

        _codeRow = Ui.Row(new FieldBox(_code), _usecode);
        _pair.Add(_codeRow, _retry);
        _pair.Beside(_otherShop);
        _slots = Ui.Row(_first, _second);
        _slots.WrapContents = false;
        _numbers = Ui.Row(_right, _notRight);
        _print.Add(_slots, _numbers, _wrong);
        _question = Ui.Row(_yes, _no);
        _qr.Add(_question);
        foreach (var b in new[] { _yes, _no, _retry, _usecode, _right, _notRight }) { b.Font = Ui.Heading; b.MinimumSize = new Size(Ui.Px(130), Ui.Px(46)); }

        _ready.Body.Controls.Clear();
        var big = new IconTile(Glyph.Check, Ui.Success, Ui.SuccessBg, 72) { Margin = new Padding(4, 6, 4, 10) };
        _ok.Font = Ui.Heading;
        _ok.MinimumSize = new Size(Ui.Px(130), Ui.Px(46));
        _ready.Add(big, Ui.Text("تُطبع الفواتير كالمعتاد، وتخرج بعد كل فاتورة ورقة عليها كود QR يمسحه الزبون فتصله نقاطه.", Ui.Large, Ui.Ink, W - 60),
            Ui.Text("يبقى دايماً ديسك يعمل بجانب الساعة، ويبدأ وحده مع تشغيل الجهاز.", Ui.Large, Ui.Muted, W - 60), _today, Ui.Row(_wrongLater, _add), _ok);

        _start.Font = Ui.Heading;
        _start.MinimumSize = _ok.MinimumSize;
        _stopped.Body.Controls.Clear();
        _stopped.Add(Ui.Text("تُطبع الفواتير كالمعتاد، بلا ورقة كود QR.", Ui.Large, Ui.Ink, W - 60), _start);
        stack.Controls.Add(_stopped);
        stack.Controls.Add(_pair);
        stack.Controls.Add(_print);
        stack.Controls.Add(_qr);
        stack.Controls.Add(_ready);
        stack.Controls.Add(_callout);
        var links = Ui.Row(_examine, _copy, _details, _remove, Ui.Text("الإصدار " + Runtime.Version, Ui.Body, Ui.Subtle));
        links.Margin = new Padding(0, 0, 0, 8);
        stack.Controls.Add(links);
        Controls.Add(stack);

        _usecode.Click += (_, _) => UseCode();
        _code.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; UseCode(); } };
        _retry.Click += (_, _) => _auto.Begin(null);
        _otherShop.LinkClicked += (_, _) => OtherShop();
        _wrong.LinkClicked += (_, _) => ShowLines(_auto.Steps.ToCorrect);
        _wrongLater.LinkClicked += (_, _) => ShowLines(_auto.Steps.ToCorrect);
        _add.LinkClicked += (_, _) => _auto.AddPrinter();
        _notRight.Click += (_, _) => ShowLines(_auto.Steps.ToCorrect);
        _right.Click += (_, _) => { _right.Enabled = false; _auto.NumbersRight(); };
        // The owner knows which of the two is wrong: a tap on it opens its lines.
        _first.Click += (_, _) => ShowLines(_auto.Steps.Sales.FirstOrDefault());
        _second.Click += (_, _) => ShowLines(_auto.Steps.Sales.Skip(1).FirstOrDefault());
        _yes.Click += (_, _) => _auto.SlipCame(true);
        _no.Click += (_, _) => _auto.SlipCame(false);
        _start.Click += (_, _) => _auto.Begin(null);
        _again.Click += (_, _) => Examine();
        _show.Click += (_, _) => ShowLines(_auto.Steps.ToCorrect);
        _examine.LinkClicked += (_, _) => Examine();
        _copy.LinkClicked += async (_, _) => await CopyReport();
        _details.LinkClicked += (_, _) => _main?.ShowDetails();
        _remove.LinkClicked += (_, _) => _main?.Uninstall(this);
        _ok.Click += (_, _) => Hide();
        _hide.Tick += (_, _) => { _hide.Stop(); if (Visible && _auto.Now == AutoSetup.Step.Ready && _auto.Blocker == null) { Hide(); _main?.Balloon("كل شيء جاهز. يعمل دايماً ديسك بجانب الساعة."); } };
        _auto.Changed += () => { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(new Action(RefreshSteps)); } catch (InvalidOperationException) { } };
        VisibleChanged += (_, _) => { if (!Visible) _hide.Stop(); };
        Load += (_, _) =>
        {
            Fit();
            var wa = Screen.FromControl(this).WorkingArea;
            Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
        };
        RefreshSteps();
        Ui.LatinDigits(this);
    }

    /// <summary>
    /// The setup keeps one height, so nothing jumps while its lines grow; the short windows after it take what they need.
    /// WO-135: a small screen shows the whole window, what does not fit scrolls.
    /// </summary>
    void Fit()
    {
        if (!IsHandleCreated) return;
        var wa = Screen.FromControl(this).WorkingArea;
        int want = _stack.Padding.Vertical + _stack.Controls.Cast<Control>().Where(c => c.Visible).Sum(c => c.Height + c.Margin.Vertical);
        if (_pair.Visible) want = Math.Max(want, Ui.Px(690));
        int frame = Height - ClientSize.Height, height = Math.Min(want + frame, wa.Height);
        if (height == Height) return;
        Height = height;
        if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
    }

    /// <summary>The window in front, whatever it was doing.</summary>
    public void Open()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        RefreshSteps();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _auto.StopAdding();
            Hide();
            _main?.Balloon(_auto.Now == AutoSetup.Step.Ready ? "البرنامج يعمل في الخلفية بجانب الساعة." : "لم يكتمل الإعداد بعد. افتح دايماً ديسك من الأيقونة بجانب الساعة لإكماله.");
            return;
        }
        base.OnFormClosing(e);
    }

    // ---------- what each state shows ----------

    internal void RefreshSteps()
    {
        var c = _rt.Cfg.Current;
        var now = _auto.Now;
        var steps = _auto.Steps;
        bool paired = now > AutoSetup.Step.NeedCode;
        // «إيقاف» in the details window: this one says it and starts it again.
        bool stopped = paired && !c.Listen && !_auto.IsPreview, ready = now == AutoSetup.Step.Ready && !stopped;
        SuspendLayout();
        _heading.Text = stopped ? "دايماً ديسك متوقف" : _auto.Adding ? "إضافة طابعة فواتير" : ready ? "كل شيء جاهز" : "إعداد دايماً ديسك";
        _sub.Text = ready || stopped ? c.ShopName ?? "" : _auto.Adding ? "اطبع عليها فاتورتين. تبقى الطابعة الأولى تعمل كالمعتاد." : "ثلاث خطوات، ثم يعمل وحده.";
        _pair.Visible = _print.Visible = _qr.Visible = !ready && !stopped;
        _ready.Visible = ready;
        _stopped.Visible = stopped;

        // 1. The shop.
        _codeRow.Visible = now == AutoSetup.Step.NeedCode;
        _retry.Visible = now == AutoSetup.Step.InstallFailed;
        _otherShop.Visible = paired && steps.LastPaper == null;
        switch (now)
        {
            case AutoSetup.Step.Installing: _pair.Set(StepState.Working, "نجهّز البرنامج على هذا الجهاز", "لحظات قليلة."); break;
            case AutoSetup.Step.InstallFailed: _pair.Set(StepState.Attention, "لم يكتمل تجهيز البرنامج", _auto.InstallError ?? ""); break;
            case AutoSetup.Step.Pairing: _pair.Set(StepState.Working, "نربط الجهاز بمحلك", "يحتاج هذا إلى الإنترنت."); break;
            case AutoSetup.Step.NeedCode: _pair.Set(StepState.Attention, "اكتب رمز الربط", _auto.CodeText ?? "تجد الرمز في لوحة التحكم ← الإعدادات ← دايماً ديسك."); break;
            default: if (_auto.Sending) _pair.Set(StepState.Working, "نرسل فواتير المحل الحالي أولاً", "حتى تصل نقاط زبائنه."); else _pair.Set(StepState.Done, "ربط الجهاز " + At(c), ""); break;
        }

        // 2. Two receipts.
        _slots.Visible = paired;
        _first.Set(steps.Sales.Count > 0 ? steps.Sales[0] : null);
        _second.Set(steps.Sales.Count > 1 ? steps.Sales[1] : null);
        var last = steps.LastPaper;
        bool ask = now == AutoSetup.Step.AskNumbers, unread = steps.Unread != null;
        _numbers.Visible = ask;
        if (!ask) _right.Enabled = true;
        _wrong.Visible = paired && !ask && steps.ToCorrect != null;
        _wrong.Text = unread ? "حدّد السطرين" : "الأرقام غير صحيحة";
        string print = !paired ? "أي فاتورتين حقيقيتين، كما تطبع كل يوم."
            : ask ? (steps.Printer.Length > 0 ? $"خرجتا من الطابعة «{steps.Printer}». " : "") + "هل هما فاتورتا بيع لزبائنك، والمجموع ورقم الفاتورة صحيحان؟ إن كانتا أوراقاً أخرى فاطبع فاتورتين من برنامج الكاشير."
            : steps.BadSlip ? "حفظنا التصحيح. ارمِ ورقة QR التي خرجت مع هذه الفاتورة، واطبع فاتورة أخرى."
            : steps.OneMore ? "اطبع فاتورة أخرى لتخرج معها ورقة QR."
            : steps.SalesDone ? steps.Sales.Any(s => s.Result?.InvoiceMade == true)
                ? "لم نجد رقماً للفاتورة. إن كان على الورق رقم فاضغط «الأرقام غير صحيحة» وأرِنا مكانه."
                : "قارنها بالورق. إن كان رقم خاطئاً فاضغط «الأرقام غير صحيحة»."
            : last == null ? "ننتظر أول فاتورة…"
            : unread ? "وصلت ورقة ولم نجد عليها المجموع. حدّد السطرين، أو اطبع فاتورة أخرى."
            : last.NonReceipt ? last.Result?.Kind switch
            {
                PaperKind.PreBill => "وصلت فاتورة مبدئية قبل الدفع. اطبع فاتورة الزبون النهائية.",
                PaperKind.Kitchen => "وصل طلب المطبخ. اطبع فاتورة الزبون.",
                PaperKind.Refund => "وصلت فاتورة مرتجع. اطبع فاتورة بيع.",
                PaperKind.Report => "وصل تقرير. اطبع فاتورة بيع.",
                _ => "وصلت ورقة ليست فاتورة بيع. اطبع فاتورة من برنامج الكاشير.",
            }
            : steps.Repeated ? "هذه الفاتورة نفسها مرة أخرى. اطبع فاتورة مختلفة."
            : "وصلت الأولى. اطبع فاتورة ثانية.";
        _print.Set(!paired ? StepState.Waiting : ask ? StepState.Attention : steps.SalesDone && !steps.OneMore ? StepState.Done : StepState.Working, "اطبع فاتورتين من برنامج الكاشير", print);

        // 3. The slip, asked once.
        _question.Visible = now == AutoSetup.Step.AskQr;
        if (now == AutoSetup.Step.AskQr) _qr.Set(StepState.Attention, "هل خرجت ورقة عليها كود QR؟", "تخرج من طابعة الفواتير بعد الفاتورة مباشرة.");
        else if (now == AutoSetup.Step.OtherSlip) _qr.Set(StepState.Working, "نجرّب طباعة الورقة بطريقة أخرى", "انتظر خروج الورقة من الطابعة.");
        else if (steps.SlipFailed) _qr.Set(StepState.Attention, "ورقة كود QR", "لم تخرج بالطريقتين.");
        else _qr.Set(StepState.Waiting, "ورقة كود QR بعد الفاتورة", "");

        string day = Amman.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _today.Visible = c.StatsDay == day && c.TodayReceipts > 0;
        _wrongLater.Visible = steps.ToCorrect != null; // also months later, while the last receipt is in memory
        _today.Text = Ui.Latin($"اليوم: {c.TodayReceipts} فاتورة، وخرجت {c.TodayQr} ورقة QR.");
        bool news = ShowFindings(c);
        ResumeLayout(true);
        if (IsHandleCreated) Fit();
        if (news && _callout.Visible) _stack.ScrollControlIntoView(_callout); // below the fold on a small screen

        if (Visible && _auto.OtherCode != null && !_askingShop) BeginInvoke(new Action(AskOtherShop));

        if (Visible && _auto.Unsent > 0 && !_askingShop) BeginInvoke(new Action(AskUnsent));

        // Once for each paper, and never again after he closed it: it is his window.
        if (Visible && !_declined && _auto.Offer is { } offer && offer != _offered)
        {
            _offered = offer;
            BeginInvoke(new Action(() => ShowLines(offer)));
        }

        if (_shown == now) return;
        // It goes to the tray by itself only right after the setup, never when the owner opened it.
        if (now == AutoSetup.Step.Ready && _shown == AutoSetup.Step.AskQr) { _hide.Start(); }
        if (now == AutoSetup.Step.NeedCode) _code.Focus();
        _shown = now;
    }

    /// <summary>The one next step: the doctor's first real cause, what it repaired, or that all is well when it was asked.</summary>
    /// <returns>True when it says something new.</returns>
    bool ShowFindings(DeskConfig c)
    {
        var fixedOnes = _auto.Findings.Where(f => f.State == FindingState.Fixed).ToList();
        _again.Text = _auto.Examining ? "جارٍ الفحص…" : "أعد الفحص";
        _again.Enabled = !_auto.Examining;
        if (_auto.Blocker is { } b) return Say(Glyph.Alert, Ui.Warning, Ui.WarningBg, b.Title, b.Next, b.Id == Doctor.Unreadable && _auto.Steps.ToCorrect != null ? _show : _again);
        if (_auto.Examining && _asked) return Say(Glyph.Info, Ui.Ink2, Ui.Surface2, "نفحص الجهاز…", "ثوانٍ قليلة.");
        if (fixedOnes.Count > 0) return Say(Glyph.Check, Ui.Success, Ui.SuccessBg, "وجدنا مشكلة وأصلحناها", string.Join("\n", fixedOnes.Select(f => f.Title + ".")));
        if ((_auto.Now == AutoSetup.Step.Ready || _auto.Steps.OneMore) && !string.IsNullOrEmpty(c.LastProblem))
            return Say(Glyph.Alert, Ui.Warning, Ui.WarningBg, "آخر مشكلة", Problems.Describe(c.LastProblem, c.LastProblemDetail));
        if (_asked && _auto.Findings.Count > 0) return Say(Glyph.Check, Ui.Success, Ui.SuccessBg, "الجهاز سليم", "فحصنا Windows والإنترنت والطابعات، وكلها تعمل.");
        _callout.Visible = false;
        _said = "";
        return false;
    }

    bool Say(Glyph glyph, Color fore, Color back, string title, string text, Control? action = null)
    {
        _callout.SetAction(action);
        _callout.Visible = true;
        if (_said == title + text) return false;
        _said = title + text;
        _callout.Set(glyph, fore, back, Ui.Latin(title), Ui.Latin(text));
        return true;
    }

    // ---------- what the owner can do ----------

    void UseCode()
    {
        string code = _code.Text.Trim();
        if (DeskAgent.PairCodeProblem(code) is { } why) { _pair.Set(StepState.Attention, "اكتب رمز الربط", why); return; }
        _code.Text = "";
        _auto.Begin(code);
    }

    /// <summary>«بمحل الياسمين», and not «بمحل محل الياسمين».</summary>
    internal static string At(DeskConfig c) => "ب" + (c.ShopName?.StartsWith("محل", StringComparison.Ordinal) == true ? "" : "محل ") + c.ShopName;

    internal static string MoveQuestion(DeskConfig c) => $"هذا الجهاز مربوط {At(c)}. هل تريد ربطه بالمحل الجديد؟\n\nإن كان هذا محلك فاختر «لا».";

    /// <summary>The setup file of another shop was opened here: nothing changes before he says so.</summary>
    void AskOtherShop()
    {
        if (_askingShop || _auto.OtherCode == null) return;
        _askingShop = true;
        try { _auto.AnswerOther(Ui.Ask(this, MoveQuestion(_rt.Cfg.Current), Text)); }
        finally { _askingShop = false; }
        RefreshSteps();
    }

    internal static string TryAgainQuestion(int left, DeskConfig c) =>
        $"بقيت {left} من فواتير {(c.ShopName is { Length: > 0 } shop ? "«" + shop + "»" : "المحل الحالي")} لم تصل إلى دايماً بعد، وفيها نقاط زبائنه.\n\nتأكد من الإنترنت. هل تريد المحاولة مرة أخرى؟";
    internal const string GoWithoutQuestion = "هل تريد ترك المحل الحالي بلا هذه الفواتير؟ لن يستطيع زبائنها أخذ نقاطهم.\n\nإن اخترت «لا» يبقى الجهاز مربوطاً بالمحل الحالي، وتُرسل الفواتير عند عودة الاتصال.";

    /// <summary>Receipts of the shop he leaves could not be sent: again, without them, or he stays.</summary>
    void AskUnsent()
    {
        if (_askingShop || _auto.Unsent == 0) return;
        _askingShop = true;
        string? code = _auto.LeavingFor;
        try
        {
            if (Ui.Ask(this, Ui.Latin(TryAgainQuestion(_auto.Unsent, _rt.Cfg.Current)), Text)) _auto.Leave(code);
            else if (Ui.Ask(this, GoWithoutQuestion, Text)) _auto.Leave(code, drop: true);
            else _auto.Stay();
        }
        finally { _askingShop = false; }
        RefreshSteps();
    }

    /// <summary>«الأرقام غير صحيحة» from the window behind «تفاصيل».</summary>
    internal void CorrectLast()
    {
        Open();
        if (_auto.Steps.ToCorrect is { } paper) ShowLines(paper);
        else Ui.Msg(this, "اطبع فاتورة من برنامج الكاشير، ثم اضغط مرة ثانية: تظهر أسطرها هنا لتختار السطرين الصحيحين.", Text, MessageBoxIcon.Information);
    }

    void OtherShop()
    {
        if (Ui.Ask(this, $"هذا الجهاز مربوط {At(_rt.Cfg.Current)}. هل تريد إلغاء الربط وكتابة رمز محل آخر؟", Text)) _auto.Leave(null);
    }

    /// <summary>The receipt's own lines: he taps the total and the invoice number, and every paper is read with that.</summary>
    void ShowLines(ReceiptRecord? paper)
    {
        if (_linesOpen || IsDisposed || paper == null) return;
        if (paper.Page == null)
        {
            Ui.Msg(this, "اطبع فاتورة أخرى، ثم اضغط مرة ثانية: لم تعد أسطر الفاتورة السابقة في ذاكرة البرنامج.", Text, MessageBoxIcon.Information);
            return;
        }
        _linesOpen = true;
        try
        {
            using var dlg = new PickRowsForm(paper, _rt.Agent);
            if (dlg.ShowDialog(this) != DialogResult.OK) _declined = true;
            else
            {
                _auto.Shown(paper);
                if (_auto.Now == AutoSetup.Step.Ready)
                    Ui.Msg(this, "حفظنا التصحيح. من الفاتورة التالية تُقرأ الأرقام من مكانها الصحيح." + (paper.QrPrinted ? "\n\nارمِ ورقة QR التي خرجت مع هذه الفاتورة." : ""), Text, MessageBoxIcon.Information);
            }
        }
        finally { _linesOpen = false; }
        RefreshSteps();
    }

    void Examine()
    {
        _asked = true;
        _ = _auto.ExamineAsync();
    }

    async Task CopyReport()
    {
        if (_copied) return;
        _copied = true;
        try
        {
            if (_auto.Findings.Count == 0) { _copy.Text = "نفحص الجهاز…"; await _auto.ExamineAsync(); }
            Clipboard.SetText(_auto.Report());
            _copy.Text = "نُسخ. الصقه في واتساب";
        }
        catch (System.Runtime.InteropServices.ExternalException) { _copy.Text = "تعذّر النسخ، جرّب مرة أخرى"; }
        await Task.Delay(5000);
        if (IsDisposed) return;
        _copy.Text = "انسخ التقرير";
        _copied = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _hide.Dispose();
        base.Dispose(disposing);
    }

    // ---------- parts ----------

    enum StepState { Waiting, Working, Attention, Done }

    /// <summary>One line of the setup: its mark, a large title, a sentence, and what belongs to it below.</summary>
    sealed class StepLine : Panel
    {
        readonly Mark _mark;
        readonly Label _title = Ui.Text("", Ui.Title, Ui.Ink, TextW), _note = Ui.Text("", Ui.Large, Ui.Muted, TextW);
        readonly FlowLayoutPanel _stack = new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Ui.Surface, Margin = new Padding(8, 0, 0, 0) };
        readonly FlowLayoutPanel _head = Ui.Row();

        public StepLine(int number)
        {
            BackColor = Ui.Canvas;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Margin = new Padding(0);
            _mark = new Mark(number);
            _title.Margin = new Padding(4, 4, 4, 0);
            _note.Margin = new Padding(4, 2, 4, 4);
            _head.WrapContents = false;
            _head.Margin = Padding.Empty;
            _head.Controls.Add(_title);
            _stack.Controls.Add(_head);
            _stack.Controls.Add(_note);
            var row = Ui.Row(_mark, _stack);
            row.WrapContents = false;
            row.Margin = Padding.Empty;
            row.BackColor = Ui.Surface;
            var card = new Card("", W);
            card.Margin = Padding.Empty;
            card.Body.Controls.Clear();
            card.Add(row);
            Controls.Add(card);
            Padding = new Padding(0, 0, 0, 12);
        }

        public void Add(params Control[] c) => _stack.Controls.AddRange(c);

        /// <summary>A quiet link on the title's own row.</summary>
        public void Beside(Control c)
        {
            c.Margin = new Padding(8, 10, 4, 0);
            _head.Controls.Add(c);
            _title.MaximumSize = new Size(TextW - Ui.Px(110), 0);
        }

        public void Set(StepState state, string title, string note)
        {
            _mark.Set(state);
            _title.Text = title;
            _title.ForeColor = state == StepState.Waiting ? Ui.Muted : Ui.Ink;
            _note.Text = note;
            _note.Visible = note.Length > 0;
        }
    }

    /// <summary>The number of a step in a circle, a turning arc while it works, a tick when it is done.</summary>
    sealed class Mark : Control
    {
        readonly int _number;
        readonly System.Windows.Forms.Timer _turn = new() { Interval = 60 };
        StepState _state = StepState.Waiting;
        float _angle;

        public Mark(int number)
        {
            _number = number;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Ui.Px(40), Ui.Px(40));
            Margin = new Padding(4, 2, 4, 2);
            Font = Ui.Heading;
            _turn.Tick += (_, _) => { _angle = (_angle + 14) % 360; Invalidate(); };
        }

        public void Set(StepState state)
        {
            if (state == _state) return;
            _state = state;
            _turn.Enabled = state == StepState.Working;
            Invalidate();
        }

        protected override void Dispose(bool disposing) { if (disposing) _turn.Dispose(); base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ui.BackOf(Parent));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(2, 2, Width - 5, Height - 5);
            var (back, fore) = _state switch
            {
                StepState.Done => (Ui.Success, Color.White), StepState.Attention => (Ui.Accent, Color.White), StepState.Working => (Ui.AccentSoft, Ui.Accent), _ => (Ui.Surface2, Ui.Muted),
            };
            using (var b = new SolidBrush(back)) g.FillEllipse(b, r);
            if (_state == StepState.Working)
            {
                using var arc = new Pen(Ui.Accent, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(arc, r, _angle, 80);
            }
            if (_state == StepState.Done) { float s = Width * 0.5f; Glyphs.Draw(g, Glyph.Check, new RectangleF((Width - s) / 2, (Height - s) / 2, s, s), fore, 3f); }
            else TextRenderer.DrawText(g, Ui.Latin(_number.ToString(CultureInfo.InvariantCulture)), Font, new Rectangle(0, 0, Width, Height), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>The place of one receipt: empty while we wait, then its total, large, and its number.</summary>
    sealed class SaleSlot : Control
    {
        readonly string _name;
        string? _total, _invoice;
        bool _sure;

        public SaleSlot(string name)
        {
            _name = name;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Ui.Px(246), Ui.Px(104));
            Margin = new Padding(4, 4, 8, 4);
        }

        public void Set(ReceiptRecord? r)
        {
            string? total = r?.Total?.ToString("0.00#", CultureInfo.InvariantCulture), invoice = r?.Result?.InvoiceMade == true ? null : r?.InvoiceNo;
            bool sure = r == null || !SetupSteps.Unsure(r);
            if (total == _total && invoice == _invoice && sure == _sure) return;
            _total = total; _invoice = invoice; _sure = sure;
            Cursor = r?.Page == null ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Ui.BackOf(Parent));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Ui.Round(new RectangleF(1, 1, Width - 3, Height - 3), 14))
            {
                using (var b = new SolidBrush(_total == null ? Ui.Surface : _sure ? Ui.SuccessBg : Ui.WarningBg)) g.FillPath(b, path);
                using var pen = new Pen(_total == null ? Ui.ControlLine : Color.FromArgb(90, _sure ? Ui.Success : Ui.Warning)) { DashStyle = _total == null ? DashStyle.Dash : DashStyle.Solid };
                g.DrawPath(pen, path);
            }
            const TextFormatFlags f = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (_total == null)
            {
                TextRenderer.DrawText(g, Ui.Latin(_name), Ui.Large, new Rectangle(8, 0, Width - 16, Height), Ui.Subtle, f);
                return;
            }
            int third = Height / 4;
            TextRenderer.DrawText(g, "المجموع", Ui.Body, new Rectangle(8, Ui.Px(6), Width - 16, third - 2), Ui.Muted, f);
            TextRenderer.DrawText(g, Ui.Latin(_total), Ui.BigNumber, new Rectangle(8, third, Width - 16, 2 * third - 2), Ui.Ink, f & ~TextFormatFlags.RightToLeft);
            TextRenderer.DrawText(g, _invoice == null ? "بلا رقم فاتورة" : Ui.Latin("رقم الفاتورة " + _invoice), Ui.Body, new Rectangle(8, 3 * third - Ui.Px(4), Width - 16, third), Ui.Ink2, f);
        }
    }
}
