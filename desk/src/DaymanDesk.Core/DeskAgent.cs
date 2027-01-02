using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DaymanDesk.Core;

public sealed class ReceiptRecord
{
    public DateTimeOffset At { get; init; }
    public ReceiptKind Kind { get; init; }
    public string? InvoiceNo { get; init; }
    public decimal? Total { get; init; }
    public double Confidence { get; init; }
    public string Status { get; set; } = "";
    public bool QrPrinted { get; set; }
    public bool Registered { get; set; }
    /// <summary>WO-89: a kitchen or order ticket, not a receipt (no QR, no report, not counted).</summary>
    public bool NonReceipt { get; set; }
    /// <summary>WO-139: how long the OCR of an image receipt took (ms; null for text and for an image not read).</summary>
    public long? OcrMs { get; init; }
    /// <summary>Desk 3: the printer whose queue it came through (null on a port).</summary>
    public string? Printer { get; init; }
    /// <summary>Desk 3: a sale whose total or number the reader is not sure of (no QR).</summary>
    public bool Unsure { get; set; }
    /// <summary>Desk 3: it came from a printer the owner has not confirmed: only shown to him, nothing of it is kept or sent.</summary>
    public bool Unconfirmed { get; set; }
    /// <summary>Desk 3: the POS's second copy of the sale before it: its QR is with the first.</summary>
    public bool Copy { get; set; }
    /// <summary>The watch only wrote it down: not registered, no QR.</summary>
    public bool Watched { get; set; }
    /// <summary>Desk 3: why this receipt got no QR (Missed), null when it did or needed none.</summary>
    public string? Missed { get; set; }
    /// <summary>Desk 3: the paper's text with places and what the reader said of it, while this record lives (never stored).</summary>
    public ReceiptPage? Page { get; init; }
    public ReadResult? Result { get; init; }
    /// <summary>What DeskAgent needs to read the paper again or to print its slip later.</summary>
    internal object? Kept { get; init; }
    public string KindLabel => NonReceipt ? "ليست فاتورة" : Kind switch { ReceiptKind.Text => "نص", ReceiptKind.Image => "صورة", _ => "غير معروف" };
}

/// <summary>
/// The first text receipt after pairing, waiting for the owner to confirm (or correct) which line holds the
/// invoice number and which holds the total («تأكيد الحقول»). Indexes are into Lines; -1 = nothing detected.
/// </summary>
public sealed class FieldConfirmation
{
    public IReadOnlyList<string> Lines { get; init; } = Array.Empty<string>();
    public int InvoiceLine { get; init; } = -1;
    public int TotalLine { get; init; } = -1;
    public string? InvoiceNo { get; init; }
    public decimal? Total { get; init; }
    public DateTimeOffset At { get; init; }
    /// <summary>The lines were read by OCR from an image receipt (the OCR rules of the extractor apply).</summary>
    public bool FromImage { get; init; }
    /// <summary>The OCR language that read it (FromImage only).</summary>
    public string? OcrLanguage { get; init; }
    /// <summary>WO-124: the receipt picture as the program decoded it (FromImage only, in memory, never sent).</summary>
    public MonoBitmap? Picture { get; init; }
    /// <summary>WO-97: names this receipt on the server, so the owner's choice applies only to the lines he saw.</summary>
    public string SampleId { get; init; } = Guid.NewGuid().ToString();
    /// <summary>Desk 3: the paper of the Windows queue the lines are the rows of: the owner's choice teaches SmartReader.</summary>
    public ReceiptPage? Page { get; init; }
    public string? Printer { get; init; }
}

/// <summary>Problems the status window shows, each with what the cashier or the owner should do.</summary>
public static class Problems
{
    public const string Offline = "offline", Revoked = "revoked", ParseFailed = "parse_failed", Rejected = "rejected",
        RateLimited = "rate_limited", QrPrintFailed = "qr_print_failed", ForwardFailed = "forward_failed",
        TokenUnreadable = "token_unreadable", ListenerBusy = "listener_busy", RestoreFailed = "restore_failed",
        OutOfRange = "out_of_range", UpdateInstallFailed = "update_install_failed", PrinterUnreachable = "printer_unreachable",
        OcrUnavailable = "ocr_unavailable", ImageUnreadable = "image_unreadable",
        // WO-135
        ClockWrong = "clock_wrong", AddressChanged = "address_changed";

    /// <summary>Arabic text: the problem, then what to do. Printing is never stopped by any of these.</summary>
    public static string Describe(string? code, string? detail = null) => code switch
    {
        Offline => "لا يوجد اتصال بخادم دايماً. تُطبع الفواتير كالمعتاد، ومعها QR ما دامت على الجهاز رموز جاهزة، وتُرسل إلى الخادم عند عودة الاتصال. تأكد من اتصال الإنترنت.",
        Revoked => "أُلغي ربط هذا الجهاز من لوحة التحكم. أنشئ رمز ربط جديداً من الإعدادات ← دايماً ديسك، واكتبه في تبويب «الربط».",
        ParseFailed => "لم يقرأ البرنامج رقم الفاتورة أو المجموع، فطُبعت بلا QR. إن تكرر ذلك فاضغط «إعادة تأكيد الحقول» في تبويب «الربط».",
        Rejected => "رفض الخادم الفاتورة" + (detail != null ? $" ({detail})" : "") + "، فطُبعت بلا QR. إن تكرر ذلك فتواصل مع دعم دايماً.",
        OutOfRange => "مبلغ الفاتورة خارج الحد المسموح للنقاط، فطُبعت بلا QR. تحقق من المبلغ المقروء في تبويب «الفواتير».",
        RateLimited => "وصل الجهاز إلى الحد المسموح من الطلبات في الساعة. تُطبع الفواتير كالمعتاد بلا QR، وتُرسل لاحقاً.",
        QrPrintFailed => "تعذّرت طباعة قسيمة QR. تأكد أن الطابعة متصلة وفيها ورق.",
        ForwardFailed => "تعذّر إرسال فاتورة إلى الطابعة عبر دايماً ديسك، فأُعيدت الطابعة إلى منفذها الأصلي وطُبعت مباشرة. افحص الطابعة ثم اضغط «تشغيل دايماً ديسك».",
        TokenUnreadable => "تعذّرت قراءة بيانات الربط المحفوظة على هذا الجهاز. اربط الجهاز من جديد برمز من لوحة التحكم.",
        ListenerBusy => $"المنفذ {detail ?? "9100"} مستخدم من برنامج آخر، فتطبع الطابعة مباشرة بلا دايماً ديسك. أغلق البرنامج الآخر ثم اضغط «تشغيل دايماً ديسك».",
        PrinterUnreachable => $"تعذّر الوصول إلى طابعة الشبكة{(detail != null ? " " + detail : "")}، فطُبعت الفاتورة بلا QR (أو تنتظر عودة الطابعة كما كانت قبل دايماً ديسك). تأكد أن الطابعة تعمل ومتصلة بالشبكة.",
        OcrUnavailable => "فواتير هذا المحل صور، وقراءة النص من الصورة لا تعمل على هذا الجهاز، فتُطبع بلا QR. أعد تشغيل الجهاز، وإن تكرر ذلك فتواصل مع دعم دايماً."
            + (detail != null ? " " + detail : ""),
        ClockWrong => $"تاريخ الجهاز خاطئ ({detail}). صحّح التاريخ والساعة من Windows ثم أعد المحاولة.",
        // detail: "old|new" (WO-135)
        AddressChanged => detail?.Split('|') is { Length: 2 } a
            ? $"تغيّر عنوان هذا الجهاز من {a[0]} إلى {a[1]}. غيّر عنوان الطابعة في جهاز الكاشير إلى {a[1]}."
            : "تغيّر عنوان هذا الجهاز. غيّر عنوان الطابعة في جهاز الكاشير إلى عنوانه الجديد.",
        ImageUnreadable => "لم يقرأ البرنامج رقم الفاتورة أو المجموع من صورة الفاتورة، فطُبعت بلا QR. إن تكرر ذلك فاضغط «إعادة تأكيد الحقول» في تبويب «الربط».",
        RestoreFailed => "لم نتأكد من إرجاع الطابعة إلى منفذها الأصلي. إن لم تطبع الفواتير فافتح خصائص الطابعة ← Ports واختر منفذها الأصلي.",
        UpdateInstallFailed => (detail ?? "تعذّر تثبيت الإصدار الجديد.") + " يعمل الإصدار المثبّت السابق كما كان.",
        null or "" => "",
        _ => "حدث خطأ غير متوقع. تُطبع الفواتير كالمعتاد. التفاصيل في سجل البرنامج.",
    };
}

/// <summary>Semantic version compare for the update check ("1.2.3"; a "-beta" suffix ranks below its release).</summary>
public static class SemVer
{
    public static bool TryParse(string? s, out (int major, int minor, int patch, bool pre) v)
    {
        v = default;
        if (string.IsNullOrWhiteSpace(s) || s.Length > 32) return false;
        var t = s.Trim().TrimStart('v', 'V');
        bool pre = false;
        int dash = t.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) { pre = t[dash] == '-'; t = t[..dash]; }
        var p = t.Split('.');
        if (p.Length < 2 || p.Length > 3) return false;
        var n = new int[3];
        for (int i = 0; i < p.Length; i++)
            if (!int.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]) || n[i] > 99999) return false;
        v = (n[0], n[1], n[2], pre);
        return true;
    }

    /// <summary>True only when both parse and latest is strictly newer than current.</summary>
    public static bool IsNewer(string? latest, string? current)
    {
        if (!TryParse(latest, out var l) || !TryParse(current, out var c)) return false;
        int cmp = (l.major, l.minor, l.patch).CompareTo((c.major, c.minor, c.patch));
        if (cmp != 0) return cmp > 0;
        return c.pre && !l.pre;
    }

    /// <summary>A download link the tray may open: an absolute https URL without user info.</summary>
    public static bool SafeUrl(string? url) =>
        url != null && url.Length <= 500 && Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(u.UserInfo) && !string.IsNullOrEmpty(u.Host);
}

/// <summary>
/// Everything that happens to a print job after it was forwarded to the printer: analyse, extract,
/// register at /receipt, print the QR slip, report. It never touches the forwarded bytes.
/// </summary>
public sealed partial class DeskAgent
{
    /// <summary>WO-86: a receipt is registered only when both fields reach this confidence.</summary>
    public const double MinConfidence = 0.75;
    public const int FirstSamples = 10;
    public const int MaxSampleBytes = 48 * 1024; // base64 stays under 64 KB
    public static readonly TimeSpan ReportInterval = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan QrDeadline = TimeSpan.FromSeconds(15);
    /// <summary>WO-116b: after a call that did not reach the server, /receipt and reports go straight to the queue this long.</summary>
    public static readonly TimeSpan OfflineHold = TimeSpan.FromSeconds(60);

    readonly ConfigStore _cfg;
    readonly DeskApiClient _api;
    readonly OfflineQueue _queue;
    readonly RollingLog _log;
    readonly Func<long, byte[], bool> _printIfCurrent;
    /// <summary>WO-118: the corrected Amman time: the PC clock (_clock) plus the server offset from the last heartbeat.</summary>
    readonly Func<DateTimeOffset> _now;
    readonly Func<DateTimeOffset> _clock;
    readonly IOcr? _ocr;
    readonly string _version;
    readonly Dictionary<string, DateTimeOffset> _lastReport = new();
    readonly object _lock = new();
    FieldConfirmation? _pending;
    // WO-97: the receipt sent to the owner's dashboard («تأكيد الحقول» there), whether the server has it, and
    // why the owner's last choice was refused (shown to him with the re-sent receipt).
    FieldConfirmation? _remote;
    bool _remoteSent;
    string? _remoteProblem;
    // WO-97: the last owner choice handled (applied, refused or stale); acknowledged on every heartbeat.
    string? _appliedSampleId;

    string? AppliedSampleId { get { lock (_lock) return _appliedSampleId; } }

    // WO-116b: UTC ticks until which the server is taken as unreachable (0: not held). Offline on .NET Framework each
    // call holds a pool thread ~10 s; the heartbeat still tries and clears it on success.
    long _offlineUntil;

    /// <summary>/receipt and /report: not called while the offline hold lasts (a not-reached result, queued by the caller).</summary>
    async Task<ApiResult<T>> CallAsync<T>(Func<Task<ApiResult<T>>> call)
    {
        if (_now().UtcTicks < Interlocked.Read(ref _offlineUntil)) return new ApiResult<T> { Status = 0, Error = "OFFLINE_HOLD" };
        var r = await call().ConfigureAwait(false);
        NoteReach(r.Status);
        return r;
    }

    void NoteReach(int status) =>
        Interlocked.Exchange(ref _offlineUntil, status == 0 ? (_now() + OfflineHold).UtcTicks : 0);

    /// <summary>WO-97: the program's status while the owner has not confirmed the fields on his dashboard.</summary>
    public const string AwaitingOwner = "بانتظار تأكيد صاحب المحل من لوحة التحكم";
    public const int MaxSampleLines = 60, MaxSampleChars = 80;

    public long LastForwardMs { get; set; }
    public event Action<ReceiptRecord>? ReceiptProcessed;
    /// <summary>Raised once, for the first text receipt after pairing: the UI opens «تأكيد الحقول».</summary>
    public event Action<FieldConfirmation>? ConfirmationNeeded;
    /// <summary>The engine pack the server wants here (version, link), or none: on each heartbeat.</summary>
    public event Action<string?, string?>? EngineNamed;
    /// <summary>A newer version is available (version, https download link). Raised on each heartbeat that says so.</summary>
    public event Action<string, string>? UpdateAvailable;

    /// <param name="printIfCurrent">
    /// (sequence of the receipt, slip) -> prints the slip only if no other job was forwarded after that receipt,
    /// checking and printing under the same lock the forwarder holds. Returns false when it did not print.
    /// </param>
    /// <param name="ocr">Reads image receipts (WO-89); null keeps them unread (no QR, a report).</param>
    public DeskAgent(ConfigStore cfg, DeskApiClient api, OfflineQueue queue, RollingLog log,
        Func<long, byte[], bool> printIfCurrent, string appVersion, Func<DateTimeOffset>? now = null, IOcr? ocr = null)
    {
        _cfg = cfg; _api = api; _queue = queue; _log = log; _printIfCurrent = printIfCurrent;
        _version = appVersion; _ocr = ocr;
        var clock = _clock = now ?? (() => Amman.PcNow);
        _now = () => clock() + TimeSpan.FromMilliseconds(_cfg.Current.ClockOffsetMs);
        Amman.Correction = TimeSpan.FromMilliseconds(cfg.Current.ClockOffsetMs);
        _queue.Dropped = OnQueueDropped;
        // Written by a version that knew one shop only: this PC's, or of nobody we could name.
        _queue.Retag(null, cfg.Current.DeviceToken is { Length: > 0 } mine ? OwnerOf(mine) : "unknown");
    }

    /// <summary>WO-118: a server clock further than this from the PC's is taken as a mistake and ignored.</summary>
    public static readonly TimeSpan MaxClockOffset = TimeSpan.FromHours(48);
    /// <summary>WO-118: a second copy of an image receipt within this long prints no instant QR.</summary>
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(60);
    /// <summary>At most this many codes wait for voiding (the oldest go first); /codes takes 100 per call.</summary>
    public const int MaxVoidCodes = 2000, VoidPerCall = 100;

    public static string KindWire(ReceiptKind k) => k switch { ReceiptKind.Text => "text", ReceiptKind.Image => "image", _ => "unknown" };

    /// <summary>The receipt waiting for «تأكيد الحقول», if any.</summary>
    public FieldConfirmation? PendingConfirmation { get { lock (_lock) return _pending; } }

    /// <summary>What happened to an image receipt before the extractor (WO-89).</summary>
    enum ImageRead { NotImage, NoOcr, Undecodable, NoEngine, Read }

    /// <summary>WO-127: an image or text job with no cut at its end waits this long for its continuation on the same printer.</summary>
    public static readonly TimeSpan PartWindow = TimeSpan.FromSeconds(3);

    /// <summary>WO-127: a receipt whose parts are still arriving (one per printer).</summary>
    sealed class HeldReceipt
    {
        public byte[] Job = Array.Empty<byte>();
        public readonly List<byte[]> Parts = new();
        public long ForwardMs, Seq;
        public bool Unreachable, Closed;
        public ReceiptKind Kind;
        public int Width;
        public int? CodePage, CodeTable;
        public TaskCompletionSource<bool> Wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<ReceiptRecord> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    readonly Dictionary<string, HeldReceipt> _held = new();

    /// <summary>WO-91: a drawer kick, an init or a status query sent as a print job: a few control bytes, no picture.</summary>
    static bool IsPrinterCommand(AnalysisResult a) => a.Kind == ReceiptKind.Unknown && a.Format is "escpos-other" or "empty" && a.TextChars < 20;

    /// <summary>Desk 3: a short job that is only a printer command (drawer kick, status query): nothing came out on paper.</summary>
    public static bool PrintsNothing(byte[] job) => job.Length < 512 && IsPrinterCommand(ReceiptAnalyzer.Analyze(job));

    /// <summary>
    /// WO-127: the next part of the held (uncut) receipt: same kind, under 8 MB together, same picture width (an image
    /// part may start with ESC @: Windows drivers start every job with it) or same code page and no ESC @ (text).
    /// </summary>
    static bool Continues(HeldReceipt h, AnalysisResult a, byte[] job, long seq)
    {
        if (a.Kind != h.Kind || seq <= h.Seq || h.Job.Length + job.Length > PassThroughServer.MaxCapture) return false;
        if (a.Kind == ReceiptKind.Image) return a.ImageWidth == h.Width;
        if (job.Length >= 2 && job[0] == 0x1B && job[1] == 0x40) return false;
        // Text: no Arabic (null) decodes the same on any page; ESC t is compared only when both set it.
        return (a.CodePage == null || h.CodePage == null || a.CodePage == h.CodePage)
            && (a.CodeTable == null || h.CodeTable == null || a.CodeTable == h.CodeTable);
    }

    /// <summary>WO-127: the extractor (with the learned fields) reads a confident total in these text lines.</summary>
    bool HasTotal(IReadOnlyList<string> lines)
    {
        var c = _cfg.Current;
        var e = ReceiptExtractor.Extract(lines, c.FieldsConfirmed ? c.LearnedInvoice : null, c.FieldsConfirmed ? c.LearnedTotal : null);
        return e.Total != null && e.TotalConfidence >= MinConfidence;
    }

    /// <param name="printerUnreachable">The TCP/IP printer did not answer and the job went to the spooler queue: no QR.</param>
    /// <param name="printedNothing">WO-91: called when the job is a printer command, not paper (it releases its sequence).</param>
    /// <param name="printer">WO-118: the route the job came through (a second copy is compared per printer).</param>
    public async Task<ReceiptRecord> ProcessJobAsync(byte[] job, long forwardMs, long seqAfterForward, bool printerUnreachable = false,
        Action? printedNothing = null, string? printer = null)
    {
        AnalysisResult? pre = null;
        try { pre = ReceiptAnalyzer.Analyze(job); }
        catch (Exception) { } // ProcessOneAsync analyses it again and reports the failure
        // WO-127: an image or text job without a cut at its end is held for its continuation (a POS that sends the
        // header and the body as two jobs); a whole receipt (cut at the end) goes at once, as before. A printer command
        // (drawer kick, status query) neither breaks a hold nor counts as a part.
        bool part = pre != null && pre.Kind is ReceiptKind.Image or ReceiptKind.Text;
        if (pre != null && IsPrinterCommand(pre))
            return await ProcessOneAsync(job, forwardMs, seqAfterForward, printerUnreachable, printedNothing, printer, pre).ConfigureAwait(false);
        // WO-127: a text job whose total the extractor already finds is complete without a cut (no hold, QR at once).
        bool complete = pre != null && (pre.CutAtEnd || (pre.Kind == ReceiptKind.Text && HasTotal(pre.Lines)));
        string key = printer ?? "";
        HeldReceipt? joined = null, mine = null;
        lock (_lock)
        {
            if (_held.TryGetValue(key, out var h))
            {
                bool cont = part && Continues(h, pre!, job, seqAfterForward);
                if (cont)
                {
                    var merged = new byte[h.Job.Length + job.Length];
                    Buffer.BlockCopy(h.Job, 0, merged, 0, h.Job.Length);
                    Buffer.BlockCopy(job, 0, merged, h.Job.Length, job.Length);
                    h.Job = merged;
                    h.Parts.Add(job);
                    h.Seq = seqAfterForward;
                    h.ForwardMs = Math.Max(h.ForwardMs, forwardMs);
                    h.Unreachable |= printerUnreachable;
                    h.CodePage ??= pre!.CodePage;
                    h.CodeTable ??= pre!.CodeTable;
                    joined = h;
                }
                if (!cont || complete) { h.Closed = true; _held.Remove(key); }
                h.Wake.TrySetResult(true);
            }
            if (joined == null && pre != null && part && !complete)
            {
                mine = new HeldReceipt
                {
                    Job = job, ForwardMs = forwardMs, Seq = seqAfterForward, Unreachable = printerUnreachable,
                    Kind = pre.Kind, Width = pre.ImageWidth, CodePage = pre.CodePage, CodeTable = pre.CodeTable,
                };
                mine.Parts.Add(job);
                _held[key] = mine;
            }
        }
        if (joined != null)
        {
            _log.Info($"{pre!.Kind} job: continuation of the held receipt ({job.Length} B)");
            return await joined.Done.Task.ConfigureAwait(false);
        }
        if (mine == null) return await ProcessOneAsync(job, forwardMs, seqAfterForward, printerUnreachable, printedNothing, printer, pre).ConfigureAwait(false);
        // WO-127: wait for the next part; each part without a cut restarts the window.
        while (true)
        {
            Task wake;
            lock (_lock) wake = mine.Wake.Task;
            await Task.WhenAny(wake, Task.Delay(PartWindow)).ConfigureAwait(false);
            lock (_lock)
            {
                if (mine.Closed) break;
                if (!mine.Wake.Task.IsCompleted)
                {
                    mine.Closed = true;
                    if (_held.TryGetValue(key, out var cur) && cur == mine) _held.Remove(key);
                    _log.Info("job without a cut: no continuation, processed alone");
                    break;
                }
                mine.Wake = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        byte[] whole; long fwd, seq; bool unreachable; List<byte[]> parts;
        lock (_lock) { whole = mine.Job; fwd = mine.ForwardMs; seq = mine.Seq; unreachable = mine.Unreachable; parts = mine.Parts.ToList(); }
        bool single = ReferenceEquals(whole, job);
        if (!single) _log.Info($"receipt in parts: merged to {whole.Length} B");
        try
        {
            var rec = await ProcessOneAsync(whole, fwd, seq, unreachable, single ? printedNothing : null, printer, single ? pre : null,
                single ? null : parts).ConfigureAwait(false);
            mine.Done.TrySetResult(rec);
            return rec;
        }
        catch (Exception ex)
        {
            mine.Done.TrySetException(ex);
            throw;
        }
    }

    /// <param name="parts">WO-127: the jobs a merged receipt was joined from (null: one job).</param>
    async Task<ReceiptRecord> ProcessOneAsync(byte[] job, long forwardMs, long seqAfterForward, bool printerUnreachable,
        Action? printedNothing, string? printer, AnalysisResult? pre, IReadOnlyList<byte[]>? parts = null)
    {
        IReadOnlyList<int> rows = Array.Empty<int>();
        bool twoReceipts = false;
        var at = _now();
        LastForwardMs = forwardMs;
        ReceiptRecord rec;
        AnalysisResult analysis;
        ExtractResult? ext = null;
        IReadOnlyList<string> lines;
        var image = ImageRead.NotImage;
        int height = 0;
        MonoBitmap? picture = null;
        bool nonReceipt = false, ocrAgree = true, pageJoined = false;
        IReadOnlyList<string> second = Array.Empty<string>();
        (string? Invoice, decimal? Total)? verified = null; // WO-139: the values the row re-reads confirmed
        Instant? instant = null;
        string? instantSkipped = null;
        long? ocrMs = null;
        try
        {
            analysis = pre ?? ReceiptAnalyzer.Analyze(job);
            lines = analysis.Lines;
            if (analysis.Kind == ReceiptKind.Image)
            {
                var bmp = _ocr == null ? null : RasterDecoder.Decode(job);
                picture = bmp;
                // WO-105: a pool QR right after the receipt, before the OCR (the next job, a kitchen ticket, comes ~1 s later).
                // WO-118: a second copy of the same picture (the POS printed two) prints no instant QR: the first copy's
                // slip stands (a fresh pool code here would be voided by the server as the invoice already has one).
                // WO-134: a browser receipt split into pages, each page a job with its own cut: a page whose picture runs to
                // its bottom edge may continue in the next job; a picture that starts at its top edge may continue the last one.
                bool pages = bmp != null && parts == null && _ocr != null;
                bool top = pages && FirstInkRow(bmp!) < EdgeRows, bottom = pages && bmp!.Height - 1 - LastInkRow(bmp) < EdgeRows;
                if (bmp != null && !printerUnreachable)
                {
                    if (SameAsLastImage(printer, bmp, at)) _log.Info("image job: same picture as the previous one on this printer: no instant qr");
                    // A browser page that may continue in the next job prints no QR between the pages: the QR comes after the
                    // OCR. A tight-cropped receipt (ink to its edge, shorter than a page) keeps its instant QR.
                    else if (bottom && bmp.Height >= PageMinRows) _log.Info("image job: page-sized, ink to the bottom edge: no instant qr");
                    else (instant, instantSkipped) = PrintInstant(bmp.Height, seqAfterForward);
                }
                PageBreak? before = null, mine = null;
                if (pages)
                {
                    lock (_lock)
                    {
                        if (top && _pages.TryGetValue(printer ?? "", out var pb) && pb.Follower == null && pb.Width == bmp.Width
                            && System.Diagnostics.Stopwatch.GetTimestamp() - pb.Arrived <= PageWindowTicks)
                        { before = pb; pb.Follower = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); }
                        if (bottom) _pages[printer ?? ""] = mine = new PageBreak { Width = bmp.Width, Arrived = System.Diagnostics.Stopwatch.GetTimestamp() };
                    }
                }
                var ocrWatch = System.Diagnostics.Stopwatch.StartNew();
                image = await ReadImageAsync(bmp, (a, b, v) => { lines = a; second = b; verified = v; }, parts == null ? null : r => rows = r).ConfigureAwait(false);
                // WO-139: one line per image receipt with the time its OCR took (shown in «الفواتير»).
                if (image == ImageRead.Read)
                {
                    ocrMs = ocrWatch.ElapsedMilliseconds;
                    _log.Info($"ocr: {ocrMs} ms ({bmp!.Width}x{bmp.Height})");
                }
                if (image == ImageRead.Read && bmp != null) height = bmp.Height;
                mine?.Lines.TrySetResult(image == ImageRead.Read ? (lines, second, verified) : null);
                if (image == ImageRead.Read && (before != null || mine != null))
                    (lines, second, verified, pageJoined) = await JoinPagesAsync(before, mine, lines, second, verified, printer ?? "").ConfigureAwait(false);
            }
            if (image == ImageRead.Read) CheckOcrLanguage();
            var c0 = _cfg.Current;
            if (pageJoined) nonReceipt = true; // WO-134: this page was read with the next one
            else if (analysis.Kind == ReceiptKind.Text || image == ImageRead.Read)
            {
                ext = ReceiptExtractor.Extract(lines, c0.FieldsConfirmed ? c0.LearnedInvoice : null, c0.FieldsConfirmed ? c0.LearnedTotal : null,
                    ocr: image == ImageRead.Read, recentInvoices: RecentFor(printer));
                nonReceipt = ReceiptExtractor.IsNonReceipt(lines, ext);
                if (image == ImageRead.Read)
                {
                    // OCR gives no per-digit confidence: the second read (WO-139: the rows read again) must give the same two values.
                    var ext2 = ReceiptExtractor.Extract(second, c0.FieldsConfirmed ? c0.LearnedInvoice : null, c0.FieldsConfirmed ? c0.LearnedTotal : null, ocr: true);
                    // WO-105: compared normalized (edge punctuation, direction marks, amounts to 3 decimals); still mandatory.
                    // WO-139: and the values sent are the ones the row re-reads confirmed (fields confirmed during this OCR
                    // read ext with a newer config than ReadTwiceAsync used: a value it never checked registers nothing).
                    ocrAgree = ReceiptExtractor.SameRead(ext, ext2) && verified is { Invoice: { } vInv, Total: { } vTot }
                        && ReceiptExtractor.CleanInvoice(ext.InvoiceNo!) == vInv && Math.Round(ext.Total!.Value, 3) == vTot;
                    if (ocrAgree) ext = new ExtractResult
                    {
                        InvoiceNo = ReceiptExtractor.CleanInvoice(ext.InvoiceNo!), Total = ext.Total, InvoiceConfidence = ext.InvoiceConfidence,
                        TotalConfidence = ext.TotalConfidence, InvoiceLine = ext.InvoiceLine, TotalLine = ext.TotalLine,
                        InvoiceFar = ext.InvoiceFar,
                    };
                    // WO-133: a refund, report or pre-bill is as tall as a receipt: never the «not a receipt» height.
                    LearnHeight(height, receipt: !nonReceipt && ocrAgree && ext.Confidence >= MinConfidence,
                        other: nonReceipt && ReceiptExtractor.IsNonReceipt(second, ext2) && ReceiptExtractor.NonSaleKind(lines, ext) == null);
                }
                if (parts != null && !nonReceipt) twoReceipts = PartsDisagree(parts, lines, rows, image == ImageRead.Read);
            }
            // WO-91: a drawer kick, an init or a status query sent as a print job: a few control bytes, no picture.
            else if (IsPrinterCommand(analysis))
            {
                nonReceipt = true;
                // It printed no receipt: the previous receipt's pending QR may still print (PassThroughServer.Release).
                printedNothing?.Invoke();
            }
        }
        catch (Exception ex)
        {
            // Bad bytes must never take the program down: the receipt already printed.
            _log.Error("analyse failed: " + ex.GetType().Name + ": " + ex.Message);
            if (instant != null) MarkVoid(instant.Code); // WO-118: its slip printed, it is never bound
            rec = new ReceiptRecord { At = at, Kind = ReceiptKind.Unknown, Status = "تعذّر تحليل الفاتورة: بلا QR" };
            Count(c => { c.TodayReceipts++; if (c.Paired) c.TodayNotRegistered++; });
            await ReportAsync("error", "crash", "analyse: " + ex.GetType().Name + ": " + ex.Message, job).ConfigureAwait(false);
            ReceiptProcessed?.Invoke(rec);
            return rec;
        }
        rec = new ReceiptRecord
        {
            At = at, Kind = analysis.Kind, InvoiceNo = ext?.InvoiceNo, Total = ext?.Total, Confidence = ext?.Confidence ?? 0,
            NonReceipt = nonReceipt, OcrMs = ocrMs,
        };
        var after = new List<Func<Task>>();
        _log.Info($"job {job.Length} B, forward {forwardMs} ms, {analysis.Kind} ({analysis.Reason}){(image != ImageRead.NotImage ? ", image " + image : "")}{(nonReceipt ? ", not a receipt" : "")}, invoice {(ext?.InvoiceNo != null ? "found" : "none")} {ext?.InvoiceConfidence:0.00}, total {(ext?.Total != null ? "found" : "none")} {ext?.TotalConfidence:0.00}");

        try
        {
            // WO-116b: written only when something changed (not on every job).
            var kind = KindWire(analysis.Kind);
            bool learnPage = analysis.Kind == ReceiptKind.Text && analysis.CodePage != null;
            var cc = _cfg.Current;
            if (cc.LastPrintKind != kind || (learnPage && (cc.CodePage != analysis.CodePage || (analysis.CodeTable != null && cc.CodeTable != analysis.CodeTable))))
                _cfg.Update(c =>
                {
                    c.LastPrintKind = kind;
                    if (learnPage)
                    {
                        c.CodePage = analysis.CodePage;
                        if (analysis.CodeTable != null) c.CodeTable = analysis.CodeTable;
                    }
                });
            if (pageJoined)
            {
                rec.Status = StatusFirstPage;
                _log.Info("image page without a total, joined to the next page");
            }
            else if (twoReceipts)
            {
                // WO-127: two different receipts were joined: never register (its printed instant code is voided below).
                rec.Status = StatusTwoReceipts;
                _log.Warn("merged parts carry different invoice numbers or totals: not registered");
            }
            else await HandleAsync(job, forwardMs, seqAfterForward, analysis, lines, image, ext, rec, printerUnreachable, ocrAgree, after, instant, picture, printer).ConfigureAwait(false);
            // WO-106: why an image receipt got no QR before the OCR, on its row (a kitchen ticket's is expected, not shown).
            if (instantSkipped != null && !rec.NonReceipt && !rec.QrPrinted) rec.Status += " (QR فوري: " + instantSkipped + ")";
            if (instant != null && !instant.Used)
            {
                // The slip printed before the OCR, and this job turned out not to be a readable receipt: its code stays unbound.
                rec.Status += " (QR المطبوع لا يعمل)";
                _log.Warn("instant pool qr printed, not bound: " + rec.Status);
            }
            // WO-90: after a registered receipt (never before its QR) the pool is topped up; offline the heartbeat does it.
            if (rec.Registered) await RefillPoolAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            rec.Status = "خطأ داخلي: بلا QR";
            _log.Error("process failed: " + ex);
            await ReportAsync("error", "crash", "process: " + ex.GetType().Name + ": " + ex.Message).ConfigureAwait(false);
        }
        // WO-118: a printed instant code that was never sent for binding is reported for voiding (no false promise).
        if (instant != null && !instant.Used) MarkVoid(instant.Code);
        // WO-91: the sample and slow-forward reports go after the slip, never before it.
        foreach (var report in after)
        {
            try { await report().ConfigureAwait(false); }
            catch (Exception ex) { _log.Warn("deferred report: " + ex.Message); }
        }
        bool paired = _cfg.Current.Paired;
        // A kitchen or order ticket is not a receipt: not counted at all.
        if (!rec.NonReceipt && !rec.Copy) Count(c =>
        {
            c.TodayReceipts++;
            if (rec.Registered) c.TodayRegistered++;
            else if (paired && rec.Status != StatusCashier && rec.Status != StatusVoided && rec.Status != StatusSmall) c.TodayNotRegistered++;
            if (rec.QrPrinted) c.TodayQr++;
        });
        ReceiptProcessed?.Invoke(rec);
        bool sure = !rec.NonReceipt && ocrAgree && ext?.InvoiceNo != null && ext.Total != null && ext.InvoiceConfidence >= MinConfidence && ext.TotalConfidence >= MinConfidence;
        await ShadowAsync(lines, image == ImageRead.Read, printer, sure ? ext : null).ConfigureAwait(false);
        return rec;
    }

    const string StatusCommand = "ليست فاتورة (أمر قصير للطابعة): بلا QR", StatusRefund = "ليست فاتورة بيع (مرتجع): بلا QR",
        StatusReport = "ليست فاتورة بيع (تقرير إغلاق أو وردية): بلا QR", StatusPreBill = "ليست فاتورة بيع (فاتورة مبدئية قبل الدفع): بلا QR",
        StatusKitchen = "ليست فاتورة (طلب مطبخ أو تحضير): بلا QR";
    const string StatusSmall = "أقل من الحد الذي اختاره المحل: بلا QR";
    const string StatusCashier = "سجّلها الكاشير يدوياً: بلا QR";
    const string StatusFirstPage = "الصفحة الأولى من فاتورة طويلة: قُرئت مع الصفحة التالية";

    /// <summary>WO-134: a browser page whose picture runs to its bottom edge (it may continue in the next job).</summary>
    sealed class PageBreak
    {
        public int Width;
        public long Arrived;
        /// <summary>Set when the next job (a picture starting at its top edge) took this page as its first part.</summary>
        public TaskCompletionSource<bool>? Follower;
        public readonly TaskCompletionSource<(IReadOnlyList<string> First, IReadOnlyList<string> Second, (string? Invoice, decimal? Total)? Verified)?> Lines =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    readonly Dictionary<string, PageBreak> _pages = new();

    /// <summary>WO-134: the next page must arrive within this long of the page before it.</summary>
    public static readonly TimeSpan PageWindow = TimeSpan.FromSeconds(5);
    static readonly long PageWindowTicks = (long)(PageWindow.TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
    /// <summary>WO-134: ink this close to a picture's edge (3 mm) means its text runs on past the page.</summary>
    const int EdgeRows = 24;
    /// <summary>WO-134: a browser page is at least ~250 mm at 203 dpi; a shorter picture is a receipt, never a page break.</summary>
    const int PageMinRows = 2000;

    static int FirstInkRow(MonoBitmap m) { for (int y = 0; y < m.Height; y++) if (!m.BlankRow(y)) return y; return m.Height; }
    static int LastInkRow(MonoBitmap m) { for (int y = m.Height - 1; y >= 0; y--) if (!m.BlankRow(y)) return y; return -1; }

    /// <summary>
    /// WO-134: joins two browser pages. The later page (before != null) takes the earlier one's reads in front of its own
    /// when the earlier read an invoice number and no total and this one a total and no invoice number (the two reads of
    /// the joined page must still agree). The earlier page (mine != null) without a total waits for a next page for
    /// PageWindow; when that page joins it, this page registers nothing (pageJoined).
    /// </summary>
    async Task<(IReadOnlyList<string>, IReadOnlyList<string>, (string? Invoice, decimal? Total)?, bool)> JoinPagesAsync(PageBreak? before, PageBreak? mine,
        IReadOnlyList<string> lines, IReadOnlyList<string> second, (string? Invoice, decimal? Total)? verified, string printer)
    {
        var c = _cfg.Current;
        ExtractResult Read(IReadOnlyList<string> l) =>
            ReceiptExtractor.Extract(l, c.FieldsConfirmed ? c.LearnedInvoice : null, c.FieldsConfirmed ? c.LearnedTotal : null, ocr: true);
        var own = Read(lines);
        if (before != null)
        {
            bool join = false;
            var got = await Task.WhenAny(before.Lines.Task, Task.Delay(TimeSpan.FromSeconds(90))).ConfigureAwait(false) == before.Lines.Task ? before.Lines.Task.Result : null;
            if (got != null)
            {
                var prev = Read(got.Value.First);
                join = prev.InvoiceNo != null && prev.Total == null && own.Total != null && own.InvoiceNo == null;
            }
            before.Follower!.TrySetResult(join);
            if (join)
            {
                _log.Info("image page joined to the page before it");
                // WO-139: the joined receipt's values: the invoice number the earlier page confirmed, the total this one did.
                var joinedVerified = got!.Value.Verified is { Invoice: { } pi } && verified is { Total: { } ot } ? (pi, ot) : ((string?, decimal?)?)null;
                return (got.Value.First.Concat(lines).ToList(), got.Value.Second.Concat(second).ToList(), joinedVerified, false);
            }
        }
        if (mine != null)
        {
            bool joined = false;
            if (own.InvoiceNo != null && own.Total == null)
            {
                // Wait for the next page to arrive (PageWindow from this page's arrival), then for its decision.
                while (true)
                {
                    TaskCompletionSource<bool>? f;
                    lock (_lock) f = mine.Follower;
                    if (f != null) { joined = await Task.WhenAny(f.Task, Task.Delay(TimeSpan.FromSeconds(90))).ConfigureAwait(false) == f.Task && f.Task.Result; break; }
                    if (System.Diagnostics.Stopwatch.GetTimestamp() - mine.Arrived > PageWindowTicks) break;
                    await Task.Delay(100).ConfigureAwait(false);
                }
            }
            lock (_lock)
            {
                if (_pages.TryGetValue(printer, out var cur) && cur == mine && (joined || mine.Follower == null)) _pages.Remove(printer);
            }
            if (joined) return (lines, second, verified, true);
        }
        return (lines, second, verified, false);
    }
    const string StatusTwoReceipts = "وصلت فاتورتان معاً: سجّلها الكاشير يدوياً";

    /// <summary>
    /// WO-127: a merged receipt's parts each read alone (image: the first read's lines by their middle row; text: each
    /// part's own lines). True when two parts carry different invoice numbers or different totals (two receipts, not
    /// a header and a body; equal values, a customer and a merchant copy, are one receipt).
    /// </summary>
    bool PartsDisagree(IReadOnlyList<byte[]> parts, IReadOnlyList<string> lines, IReadOnlyList<int> rows, bool fromImage)
    {
        var perPart = new List<IReadOnlyList<string>>();
        if (fromImage)
        {
            if (rows.Count != lines.Count) return false;
            int top = 0;
            foreach (var p in parts)
            {
                int bottom = top + (RasterDecoder.Decode(p)?.Height ?? 0);
                perPart.Add(lines.Where((_, i) => rows[i] >= top && rows[i] < bottom).ToList());
                top = bottom;
            }
        }
        else perPart.AddRange(parts.Select(p => ReceiptAnalyzer.Analyze(p).Lines));
        var c = _cfg.Current;
        var reads = perPart.Select(l => ReceiptExtractor.Extract(l, c.FieldsConfirmed ? c.LearnedInvoice : null,
            c.FieldsConfirmed ? c.LearnedTotal : null, ocr: fromImage)).ToList();
        int invoices = reads.Where(e => e.InvoiceNo != null && e.InvoiceConfidence >= MinConfidence).Select(e => ReceiptExtractor.CleanInvoice(e.InvoiceNo!)).Distinct().Count();
        int totals = reads.Where(e => e.Total != null && e.TotalConfidence >= MinConfidence).Select(e => Math.Round(e.Total!.Value, 3)).Distinct().Count();
        return invoices > 1 || totals > 1;
    }
    const string StatusVoided = "ألغى صاحب المحل كودها: بلا QR";

    /// <summary>
    /// Decodes the raster to a bitmap and reads it with the OCR (OcrText.ReadTwiceAsync; WO-139: the page once, then the
    /// invoice and total rows again; a receipt registers only when the reads agree on both). Never throws.
    /// </summary>
    async Task<ImageRead> ReadImageAsync(MonoBitmap? bmp, Action<IReadOnlyList<string>, IReadOnlyList<string>, (string? Invoice, decimal? Total)?> setLines,
        Action<IReadOnlyList<int>>? firstRows = null)
    {
        if (_ocr == null) return ImageRead.NoOcr;
        if (bmp == null) return ImageRead.Undecodable;
        IReadOnlyList<string>? first, second;
        (string? Invoice, decimal? Total)? verified = null;
        // WO-104: each read also reads the confirmed invoice and total lines again on their own.
        var c = _cfg.Current;
        var inv = c.FieldsConfirmed ? c.LearnedInvoice : null;
        var tot = c.FieldsConfirmed ? c.LearnedTotal : null;
        try
        {
            (first, second, verified) = await OcrText.ReadTwiceAsync(_ocr, bmp, inv, tot, firstRows, _log.Info).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error("ocr failed: " + ex.GetType().Name + ": " + ex.Message);
            first = second = null;
        }
        if (first == null) return ImageRead.NoEngine;
        setLines(first, second ?? Array.Empty<string>(), verified);
        return ImageRead.Read;
    }

    /// <summary>WO-105: a pool code whose slip printed before the OCR; Used once /receipt was asked to bind it.</summary>
    sealed class Instant
    {
        public Instant(string code) { Code = code; }
        public string Code { get; }
        public bool Used { get; set; }
    }

    /// <summary>
    /// WO-105: for an image tall enough to be a receipt (WO-106: above 1.5x the tallest non-receipt picture, else 60% of the
    /// receipts' learned height), prints a slip with the next pool code at once: no invoice line (the OCR has not read it
    /// yet). Not printed: the Arabic reason for the row (null when QR does not apply); the receipt then goes as before.
    /// </summary>
    (Instant?, string?) PrintInstant(int height, long seq)
    {
        var c = _cfg.Current;
        if (!c.Paired || !c.FieldsConfirmed || !c.QrEnabled || c.Watching) return (null, null);
        // WO-106: a picture is a receipt candidate when it is clearly taller (x1.5) than any picture that was not a
        // receipt; before such a picture was seen, when it reaches 60% of the receipts' learned height.
        int floor = c.ImageOtherMaxHeight > 0 ? c.ImageOtherMaxHeight * 3 / 2 + 1 : c.ImageReceiptMinHeight * 6 / 10;
        if (c.ImageOtherMaxHeight <= 0 && c.ImageReceiptMinHeight <= 0) return Skip("not learned", "لم يتعلّم البرنامج طول الفاتورة بعد");
        if (height < floor) return Skip($"below height ({height} < {floor} rows)", "أقصر من حد الفاتورة");
        PoolCode? taken = null;
        // Saved to disk before printing: a power cut after the print must never leave a printed code in the pool
        // (it would go on a second receipt). WO-118 made the write itself fast (no re-read, .bak once a minute).
        _cfg.Update(x =>
        {
            var now = _now();
            x.CodePool.RemoveAll(p => p.Until <= now);
            if (!ValidClaimBase(x.ClaimBase) || x.CodePool.Count == 0) return;
            taken = x.CodePool[0];
            x.CodePool.RemoveAt(0);
        });
        if (taken == null) return Skip("pool empty", "لا أكواد جاهزة");
        c = _cfg.Current;
        bool printed = false;
        try { printed = _printIfCurrent(seq, QrReceipt.Build(c.ClaimBase + taken.Code, c.CodePage, c.CodeTable)); }
        catch (ArgumentException) { _log.Error("pool slip not printable"); }
        finally
        {
            try
            {
                if (!printed) _cfg.Update(x => { if (!x.CodePool.Any(p => p.Code == taken.Code)) x.CodePool.Insert(0, taken); });
            }
            catch (Exception ex) { _log.Warn("pool not saved: " + ex.GetType().Name); }
        }
        if (!printed) return Skip("slip not printed (another job came first)", "طُبع شيء بعدها");
        _log.Info($"image receipt: pool qr printed before the ocr ({height} rows)");
        ClearProblem(Problems.QrPrintFailed);
        return (new Instant(taken.Code), null);
    }

    readonly Dictionary<string, (string Hash, DateTimeOffset At)> _lastImage = new();

    /// <summary>WO-118: true when this picture is byte for byte the previous image job on the same printer, within 60 s.</summary>
    bool SameAsLastImage(string? printer, MonoBitmap bmp, DateTimeOffset at)
    {
        string hash;
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            var size = BitConverter.GetBytes(bmp.Width);
            sha.TransformBlock(size, 0, size.Length, null, 0);
            sha.TransformFinalBlock(bmp.Pixels, 0, bmp.Pixels.Length);
            hash = Convert.ToBase64String(sha.Hash!);
        }
        string key = printer ?? "";
        lock (_lock)
        {
            bool same = _lastImage.TryGetValue(key, out var last) && last.Hash == hash
                && at >= last.At && at - last.At <= DuplicateWindow;
            _lastImage[key] = (hash, at);
            return same;
        }
    }

    /// <summary>WO-118: a printed pool code that will never be bound; the next /codes call asks the server to void it.</summary>
    void MarkVoid(string code)
    {
        try
        {
            _cfg.Update(c =>
            {
                if (!c.Paired || c.VoidCodes.Contains(code)) return;
                c.VoidCodes.Add(code);
                if (c.VoidCodes.Count > MaxVoidCodes) c.VoidCodes.RemoveRange(0, c.VoidCodes.Count - MaxVoidCodes);
            });
            _log.Warn("printed pool code not bound: reported for voiding");
        }
        catch (Exception ex) { _log.Warn("void code not saved: " + ex.GetType().Name); }
    }

    /// <summary>WO-118: a queued binding dropped unsent (7 days, or the 5000 cap): its printed pool code is voided.</summary>
    void OnQueueDropped(QueueItem item)
    {
        if (item.Type != "receipt") return;
        _log.Warn("a receipt that could not be sent for too long is dropped");
        if (item.Owner != OwnerNow) return; // a former shop's code is not this shop's to void
        ReceiptRequest? req = null;
        try { req = JsonSerializer.Deserialize<ReceiptRequest>(item.Payload, DeskApiClient.Json); }
        catch (JsonException) { }
        if (req?.Code != null && ValidCode(req.Code)) MarkVoid(req.Code);
    }

    (Instant?, string?) Skip(string why, string arabic)
    {
        _log.Info("instant qr skipped: " + why);
        return (null, arabic);
    }

    /// <summary>WO-105: the OCR's verdict on an image teaches the heights PrintInstant goes by.</summary>
    void LearnHeight(int height, bool receipt, bool other)
    {
        if (height <= 0 || !(receipt || other) || !_cfg.Current.Paired) return;
        _cfg.Update(c =>
        {
            if (receipt && (c.ImageReceiptMinHeight == 0 || height < c.ImageReceiptMinHeight)) c.ImageReceiptMinHeight = height;
            if (other && height > c.ImageOtherMaxHeight) c.ImageOtherMaxHeight = height;
        });
    }

    async Task HandleAsync(byte[] job, long forwardMs, long seq, AnalysisResult analysis, IReadOnlyList<string> lines, ImageRead image,
        ExtractResult? ext, ReceiptRecord rec, bool printerUnreachable, bool ocrAgree, List<Func<Task>> after, Instant? instant = null,
        MonoBitmap? picture = null, string? printer = null)
    {
        var cfg = _cfg.Current;
        if (forwardMs > 300)
        {
            _log.Warn($"slow forward: {forwardMs} ms");
            after.Add(() => ReportAsync("warn", "slow_forward", $"forward {forwardMs} ms for {job.Length} bytes"));
        }
        if (rec.NonReceipt)
        {
            // WO-89: forwarded and nothing else (no QR, no report, no sample, not a failure).
            rec.Status = analysis.Kind == ReceiptKind.Unknown ? StatusCommand : ReceiptExtractor.NonSaleKind(lines, ext) switch
            {
                // WO-133: documents that are never a sale.
                ReceiptExtractor.Refund => StatusRefund,
                ReceiptExtractor.Report => StatusReport,
                ReceiptExtractor.PreBill => StatusPreBill,
                _ => StatusKitchen,
            };
            return;
        }
        if (printerUnreachable)
        {
            rec.Status = "الطابعة لم تُجب: الفاتورة في طابور Windows، بلا QR";
            SetProblem(Problems.PrinterUnreachable);
            await ReportAsync("warn", "other", "tcp/ip printer unreachable: job sent to the spooler queue, no qr").ConfigureAwait(false);
            return;
        }
        if (cfg.Watching)
        {
            // The watch gives nothing to anybody, whatever way the job came.
            bool sure = ext is { InvoiceNo: not null, Total: not null } && ext.InvoiceConfidence >= MinConfidence && ext.TotalConfidence >= MinConfidence && ocrAgree;
            rec.Watched = true;
            rec.Status = sure ? $"قرئت: المجموع {ext!.Total:0.000}" : image == ImageRead.Read || analysis.Kind == ReceiptKind.Text ? "لم تُقرأ الفاتورة: بلا QR" : "فاتورة صورة: بلا QR";
            try { Watch?.Add(rec, _version + EnginePack.Running, new ReadResult { Kind = PaperKind.Sale, Total = ext?.Total, TotalCertain = sure, InvoiceNo = ext?.InvoiceNo, InvoiceCertain = sure }); } catch (Exception ex) { _log.Warn("watch not written: " + ex.GetType().Name); }
            return;
        }
        if (cfg.Paired && cfg.SamplesSent < FirstSamples)
        {
            _cfg.Update(c => c.SamplesSent++);
            string summary = Summary(analysis, ext, image);
            after.Add(() => ReportAsync("info", "sample", summary, job, force: true));
        }
        if (!cfg.Paired)
        {
            rec.Status = "الجهاز غير مربوط بالمحل";
            return;
        }
        if (analysis.Kind == ReceiptKind.Image && image != ImageRead.Read)
        {
            switch (image)
            {
                case ImageRead.Undecodable:
                    rec.Status = "صيغة صورة غير معروفة: بلا QR";
                    await ReportUnknownFormatAsync("escpos-raster-undecodable", analysis.Reason, job).ConfigureAwait(false);
                    break;
                case ImageRead.NoEngine:
                    rec.Status = "فاتورة صورة: قراءة صور الفواتير غير متاحة على هذا الجهاز، بلا QR";
                    SetProblem(Problems.OcrUnavailable, _ocr?.Failure);
                    await ReportAsync("warn", "other", "image receipt: no OCR engine (" + analysis.Reason + ")", job).ConfigureAwait(false);
                    break;
                default:
                    rec.Status = "فاتورة صورة: بلا QR";
                    await ReportAsync("info", "other", "image receipt: " + analysis.Reason, job).ConfigureAwait(false);
                    break;
            }
            return;
        }
        if (analysis.Kind == ReceiptKind.Unknown)
        {
            rec.Status = "صيغة غير معروفة: بلا QR";
            await ReportUnknownFormatAsync(analysis.Format, analysis.Reason, job).ConfigureAwait(false);
            return;
        }
        bool fromImage = image == ImageRead.Read;
        if (fromImage) ClearProblem(Problems.OcrUnavailable);
        if (!cfg.FieldsConfirmed)
        {
            // The first receipt after pairing: the owner confirms the two fields before anything registers.
            // WO-91: the newest receipt replaces the pending one (a better print after a garbled one is the one
            // «تأكيد الحقول» shows); only a receipt with nothing pending (the first, or after «لاحقاً») opens the window.
            // WO-97: the owner confirms on his dashboard; the first such receipt is the one sent there (his choice
            // applies to the lines he saw). The window stays for an installer, on a button.
            FieldConfirmation? raise = null;
            bool send = false;
            var fresh = BuildConfirmation(lines, ext, fromImage, fromImage ? _ocr?.LanguageTag : null, picture);
            lock (_lock)
            {
                if (_pending == null) raise = fresh;
                _pending = fresh;
                if (_remote == null) { _remote = fresh; _remoteSent = false; _remoteProblem = null; send = true; }
            }
            rec.Status = AwaitingOwner + ": بلا QR";
            if (raise != null)
            {
                _log.Info("field confirmation requested");
                ConfirmationNeeded?.Invoke(raise);
            }
            if (send) await SendFieldsAsync().ConfigureAwait(false);
            return;
        }
        if (ext != null && ocrAgree) RememberInvoice(ext, printer);
        if (ext == null || ext.InvoiceNo == null || ext.Total == null
            || ext.InvoiceConfidence < MinConfidence || ext.TotalConfidence < MinConfidence || !ocrAgree)
        {
            if (ext?.InvoiceFar == true) _log.Warn("invoice number far from this device's recent ones: no qr");
            if (!ocrAgree) _log.Warn("ocr: the two reads disagree on the invoice number or the total: no qr");
            rec.Status = fromImage ? "لم تُقرأ صورة الفاتورة: بلا QR" : "لم تُقرأ الفاتورة: بلا QR";
            SetProblem(fromImage ? Problems.ImageUnreadable : Problems.ParseFailed);
            await ReportAsync("warn", "parse_failed", Summary(analysis, ext, image), job).ConfigureAwait(false);
            return;
        }

        await RegisterAsync(new Sale
        {
            InvoiceNo = ext.InvoiceNo, Total = ext.Total.Value, Kind = KindWire(analysis.Kind), Summary = Summary(analysis, ext, image),
            Print = (_, slip) => _printIfCurrent(seq, slip),
        }, rec, instant).ConfigureAwait(false);
    }

    /// <summary>Desk 3: a sale whose two fields are sure, from a print job or a paper of the Windows queue, and how its slip prints.</summary>
    sealed class Sale
    {
        public string InvoiceNo { get => _invoiceNo; init => _invoiceNo = DeskSigner.NormalizeInvoice(value); }
        readonly string _invoiceNo = "";
        public decimal Total { get; init; }
        /// <summary>The day and minute the paper shows, when it shows one.</summary>
        public DateTime? Printed { get; init; }
        /// <summary>"text" or "image", as /receipt wants it.</summary>
        public string Kind { get; init; } = "";
        /// <summary>For a report when the server refuses it: never the receipt's content.</summary>
        public string Summary { get; init; } = "";
        /// <summary>(claim URL, ESC/POS slip) -> true when the slip printed behind this very receipt.</summary>
        public Func<string, byte[], bool> Print { get; init; } = (_, _) => false;
        /// <summary>The caption's code page is this paper's own (a null one draws the caption), not the shop's learned one.</summary>
        public bool OwnPage { get; init; }
        /// <summary>The slip races the next paper: no disk write before it (see DeskConfig.SeqReserved).</summary>
        public bool Quick { get; init; }
        public int? CodePage { get; init; }
        public int? CodeTable { get; init; }
        /// <summary>The dots of the printer's head, when the receipt was a picture (0: not known).</summary>
        public int Head { get; init; }
        /// <summary>The shop it was sold in: every call about it carries this token, whatever this PC is paired with by then.</summary>
        public string Token { get; set; } = "";

        public byte[] Slip(string url, DeskConfig c) =>
            OwnPage ? QrReceipt.Build(url, CodePage, CodeTable, head: Head) : QrReceipt.Build(url, c.CodePage, c.CodeTable);
    }

    /// <summary>Prints the sale's QR and registers it (signed QR, else a pool code, else the server's answer), or queues it.</summary>
    async Task RegisterAsync(Sale sale, ReceiptRecord rec, Instant? instant)
    {
        var cfg = _cfg.Current;
        if (cfg.DeviceToken is not { Length: > 0 } shop) { rec.Status = "الجهاز غير مربوط بالمحل"; return; }
        sale.Token = shop;
        // (Not when its slip is out already: then its code is bound, or the server voids it.)
        if (instant == null && sale.Total < Math.Max(cfg.QrFrom, MinAmount)) { rec.Status = StatusSmall; return; }
        // WO-90: with a pool code the slip prints now and the receipt is bound afterwards (also offline). A reprint
        // of the same invoice the same day prints the same code. No pool code: wait for /receipt as before.
        // WO-118: the amount (fils) is part of the key: another receipt with a reused or misread number never gets this one's code.
        string invoiceKey = _now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + sale.InvoiceNo + "|"
            + ((long)Math.Round(sale.Total * 1000m, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
        // Before five in the morning a paper may be the reprint of a sale before midnight: that one's code, never a second one.
        if (_now().Hour < 5 && sale.Printed?.Date != _now().Date)
        {
            string before = _now().AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + invoiceKey.Substring(10);
            if (_cfg.Read(c => !c.PrintedCodes.ContainsKey(invoiceKey) && c.PrintedCodes.ContainsKey(before))) invoiceKey = before;
        }
        // A shop still on ports (Desk 3 has its own, per printer: IsCopy): the POS's second copy prints no second slip.
        if (!sale.OwnPage && instant == null && _lastSold.Key == invoiceKey && (_now() - _lastSold.At).Duration() <= CopyWindow)
        {
            rec.Copy = rec.Registered = true;
            rec.Status = "نسخة ثانية من الفاتورة نفسها: كودها مع الأولى";
            return;
        }
        try { await RegisterOnceAsync(sale, rec, instant, cfg, invoiceKey).ConfigureAwait(false); }
        finally { if (!sale.OwnPage && rec.QrPrinted && rec.Status.StartsWith("QR مطبوع", StringComparison.Ordinal)) _lastSold = (invoiceKey, _now()); }
    }

    (string Key, DateTimeOffset At) _lastSold = ("", default);

    async Task RegisterOnceAsync(Sale sale, ReceiptRecord rec, Instant? instant, DeskConfig cfg, string invoiceKey)
    {
        // The server's amount bounds (lib/desk.ts: DELIVERY_MIN_FILS to PURCHASE_MAX_FILS): outside them no pool code
        // is printed; /receipt answers 422 and the receipt gets no QR, as before.
        bool inRange = sale.Total >= MinAmount && sale.Total <= MaxAmount;
        if (instant != null)
        {
            // WO-105: the slip is out; bind its pool code to this receipt (queued when offline).
            instant.Used = true;
            // WO-118: out of range, the binding is still sent: the server refuses it (422) and voids the printed code.
            if (inRange) _cfg.Update(c => { if (!c.PrintedCodes.ContainsKey(invoiceKey)) c.PrintedCodes[invoiceKey] = instant.Code; });
            var bind = new ReceiptRequest(
                Guid.NewGuid().ToString(), sale.InvoiceNo, sale.Total.ToString("0.000", CultureInfo.InvariantCulture),
                _now().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), sale.Kind, instant.Code, null);
            await PrePrintedAsync(bind, sale, rec, invoiceKey, printed: true).ConfigureAwait(false);
            return;
        }
        // WO-95: a device whose key the server holds signs the QR itself (contract v1.3); only without one (no key yet,
        // an older server) does it take a pool code as in 1.2.
        string? signedToken = cfg.QrEnabled && inRange ? TakeSigned(invoiceKey, sale.InvoiceNo, sale.Total, sale.Quick) : null;
        string? poolCode = signedToken == null && cfg.QrEnabled && inRange ? TakeCode(invoiceKey) : null;
        var req = new ReceiptRequest(
            Guid.NewGuid().ToString(), sale.InvoiceNo, sale.Total.ToString("0.000", CultureInfo.InvariantCulture),
            _now().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture), sale.Kind, poolCode,
            signedToken == null ? null : DeskSigner.SeqOf(signedToken));
        if (signedToken != null || poolCode != null)
        {
            await PrePrintedAsync(req, sale, rec, invoiceKey, signedToken).ConfigureAwait(false);
            return;
        }
        var started = _now();
        var res = await CallAsync(() => _api.ReceiptAsync(sale.Token, req)).ConfigureAwait(false);
        _log.Info($"receipt -> {res}");

        if (res.Ok && res.Value != null)
        {
            rec.Registered = true;
            ClearProblem(Problems.Offline, Problems.RateLimited, Problems.ParseFailed, Problems.Rejected, Problems.OutOfRange,
                Problems.ImageUnreadable, Problems.PrinterUnreachable, Problems.ClockWrong);
            if (ValidCode(res.Value.Code)) Remember(invoiceKey, res.Value.Code); // a reprint prints this code at once
            if (!_cfg.Current.QrEnabled) { rec.Status = "مسجّلة (أوقف صاحب المحل QR)"; return; }
            var c = _cfg.Current;
            byte[] slip;
            try { slip = sale.Slip(res.Value.ClaimUrl, c); }
            catch (ArgumentException)
            {
                rec.Status = "مسجّلة: رابط QR غير صالح";
                await ReportAsync("error", "other", "claimUrl not printable").ConfigureAwait(false);
                return;
            }
            bool late = _now() - started > QrDeadline;
            bool printed = !late && sale.Print(res.Value.ClaimUrl, slip);
            if (!printed)
            {
                // Another receipt printed meanwhile (or the answer came late): a QR now would sit under the wrong receipt.
                rec.Status = "مسجّلة: QR لم يُطبع (طُبعت فاتورة بعدها أو تأخر الرد)";
                _log.Warn("qr skipped: another job was forwarded, the answer was late, or the slip did not print");
                await ReportAsync("warn", "other", "qr skipped: late answer, next job already printed, or print failed").ConfigureAwait(false);
                return;
            }
            rec.QrPrinted = true;
            ClearProblem(Problems.QrPrintFailed);
            rec.Status = res.Value.Already ? "QR مطبوع (فاتورة مكررة)" : "QR مطبوع";
            return;
        }
        if (res.Unauthorized)
        {
            Refused(sale.Token, res.Error);
            rec.Status = "أُلغي ربط الجهاز: بلا QR";
            return;
        }
        if (res.Transient || res.NotOurs)
        {
            _queue.Enqueue("receipt", req, OwnerOf(sale.Token));
            if (res.Status == 429) SetProblem(Problems.RateLimited); else SetOffline();
            rec.Status = res.Status == 429 ? "حد الطلبات: بلا QR، تُرسل لاحقاً" : "لا اتصال: بلا QR، تُرسل لاحقاً";
            await ReportAsync("warn", "other", $"receipt queued: {res}").ConfigureAwait(false);
            return;
        }
        if (res.Status == 409 || res.Status == 422) Remember(invoiceKey, ""); // a reprint prints no QR either
        if (res.Status == 409)
        {
            // WO-88: INVOICE_VOIDED, the owner voided this invoice's code; otherwise the cashier entered it.
            rec.Status = res.Error == "INVOICE_VOIDED" ? StatusVoided : StatusCashier;
            return;
        }
        if (res.Status == 422)
        {
            rec.Status = "المبلغ خارج الحد: بلا QR";
            SetProblem(Problems.OutOfRange);
        }
        else
        {
            rec.Status = $"رفضها الخادم ({res.Error}): بلا QR";
            SetProblem(Problems.Rejected, res.Error);
        }
        await ReportAsync("error", "parse_failed", $"receipt rejected {res}: {sale.Summary}").ConfigureAwait(false);
    }

    // ---------- WO-90: the pool of pre-issued codes ----------

    /// <summary>
    /// Refill when fewer codes than this are left; ask for this many per call, up to PoolTarget (WO-116: a busy shop
    /// offline for an evening keeps printing instant QRs; the server allows 1000 unbound per device, 100 per call).
    /// </summary>
    public const int PoolRefillAt = 500;
    public const int PoolRefillCount = 100;
    public const int PoolTarget = 980;
    /// <summary>JOD; the server's DELIVERY_MIN_FILS (1000) and PURCHASE_MAX_FILS (10,000,000) bounds.</summary>
    public const decimal MinAmount = 1.000m, MaxAmount = 10000.000m;
    /// <summary>The server expires an unbound pool code 30 days after the refill; the program stops printing it at 25.</summary>
    public static readonly TimeSpan PoolLifetime = TimeSpan.FromDays(25);
    static readonly TimeSpan PoolRetry = TimeSpan.FromMinutes(1);
    const string CodeAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    int _refilling;
    DateTimeOffset _poolFailedAt = DateTimeOffset.MinValue;

    /// <summary>A stamp code as the server sends it: 10 characters of Crockford base 32.</summary>
    public static bool ValidCode(string? code) => code != null && code.Length == 10 && code.All(ch => CodeAlphabet.Contains(ch));

    /// <summary>The claim URL prefix: absolute https, printable ASCII, ending in /s/ (the slip's QR is it plus the code).</summary>
    public static bool ValidClaimBase(string? url) =>
        url != null && url.Length <= 600 && url.EndsWith("/s/", StringComparison.Ordinal) && url.All(ch => ch > 0x20 && ch < 0x7F)
        && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(u.UserInfo);

    /// <summary>
    /// The code to print for this invoice today: the one already printed for it, else the next pool code (recorded
    /// for a reprint). Null: refused before, no pool, or no claim base. Also forgets invoices older than 8 days.
    /// </summary>
    string? TakeCode(string key)
    {
        string? code = null;
        string cutoff = _now().AddDays(-8).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _cfg.Update(c =>
        {
            foreach (var old in c.PrintedCodes.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList()) c.PrintedCodes.Remove(old);
            if (c.PrintedCodes.TryGetValue(key, out var had)) { code = had.Length == 0 ? null : had; return; }
            var now = _now();
            c.CodePool.RemoveAll(p => p.Until <= now); // never bound in time: the server has expired it
            if (!ValidClaimBase(c.ClaimBase) || c.CodePool.Count == 0) return;
            code = c.CodePool[0].Code;
            c.CodePool.RemoveAt(0);
            c.PrintedCodes[key] = code;
        });
        return code;
    }

    /// <summary>
    /// WO-95: the signed QR token for this invoice today: the one already printed for it, else a new one with the next
    /// seq (recorded for a reprint). Null: no registered key, no claim base, refused before, or a pool code was printed.
    /// </summary>
    string? TakeSigned(string key, string invoiceNo, decimal total, bool quick = false)
    {
        string? token = null;
        var signer = Signer();
        string inv = DeskSigner.NormalizeInvoice(invoiceNo);
        long fils = (long)Math.Round(total * 1000m, MidpointRounding.AwayFromZero);
        string cutoff = _now().AddDays(-8).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (quick && _cfg.Read(c => c.NextSeq < c.SeqReserved)) _cfg.UpdateSoon(Take);
        else _cfg.Update(Take);
        return token;

        void Take(DeskConfig c)
        {
            foreach (var old in c.PrintedCodes.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList()) c.PrintedCodes.Remove(old);
            if (c.PrintedCodes.TryGetValue(key, out var had))
            {
                if (had.StartsWith("r:", StringComparison.Ordinal)) token = had.Substring(2);
                return;
            }
            if (signer == null || !c.KeyRegistered || c.DeviceNumber is not int num || num < 1 || num > 32767
                || !ValidClaimBase(c.ClaimBase) || inv.Length == 0 || inv.Length > 40 || c.NextSeq < 0 || c.NextSeq > uint.MaxValue) return;
            uint s = (uint)c.NextSeq;
            c.NextSeq++;
            token = DeskSigner.Token(DeskSigner.Payload(num, s, fils, DeskSigner.Day(_now()), inv), signer);
            c.PrintedCodes[key] = "r:" + token;
        }
    }

    /// <summary>Numbers for the next slips, saved as used before they are (DeskConfig.SeqReserved).</summary>
    void ReserveSeqs()
    {
        try
        {
            if (_cfg.Read(c => c.KeyRegistered && c.SeqReserved - c.NextSeq < 10)) _cfg.Update(c => c.SeqReserved = c.NextSeq + 20);
        }
        catch (Exception ex) { _log.Warn("signed numbers not reserved: " + ex.GetType().Name); }
    }

    System.Security.Cryptography.ECDsa? _signKey;
    string? _signKeyFor;

    /// <summary>The signing key opened from its DPAPI seal (cached per sealed value), or null.</summary>
    System.Security.Cryptography.ECDsa? Signer()
    {
        var sealedKey = _cfg.Current.SignKeyProtected;
        if (sealedKey == null) return null;
        lock (_lock)
        {
            if (_signKeyFor == sealedKey) return _signKey;
            _signKey?.Dispose();
            _signKey = null;
            _signKeyFor = sealedKey;
            try
            {
                var plain = OpenKey(sealedKey);
                if (plain != null) _signKey = DeskSigner.Open(plain);
                else _log.Warn("signing key could not be opened (DPAPI): pool codes only");
            }
            catch (Exception ex) { _log.Warn("signing key unusable: " + ex.GetType().Name); }
            return _signKey;
        }
    }

    string? OpenKey(string sealedKey) => _cfg.Protector == null ? sealedKey : _cfg.Protector.Unprotect(sealedKey);
    string SealKey(string plain) => _cfg.Protector == null ? plain : _cfg.Protector.Protect(plain);

    /// <summary>A new key pair, sealed. Null when this PC cannot make or seal one (the program then uses pool codes).</summary>
    (string Sealed, string Spki)? NewKey()
    {
        try
        {
            var (priv, spki) = DeskSigner.CreateKey();
            return (SealKey(priv), spki);
        }
        catch (Exception ex) { _log.Warn("signing key not created: " + ex.GetType().Name); return null; }
    }

    bool _keyRefused;

    /// <summary>
    /// WO-95: a device paired without a key (1.x, or an older server) makes one and registers it (POST /key), which
    /// also answers its device number. KEY_SET: the server holds another key; signed QR waits for a new pairing.
    /// </summary>
    public async Task EnsureKeyAsync()
    {
        var cfg = _cfg.Current;
        if (!cfg.Paired || cfg.KeyRegistered || _keyRefused) return;
        string token = cfg.DeviceToken!;
        if (cfg.SignKeyProtected == null)
        {
            var k = NewKey();
            if (k == null) return;
            _cfg.Update(c => { if (c.DeviceToken == token && c.SignKeyProtected == null) c.SignKeyProtected = k.Value.Sealed; });
        }
        var sealedKey = _cfg.Current.SignKeyProtected;
        string? plain = sealedKey == null ? null : OpenKey(sealedKey);
        if (plain == null) return;
        var res = await _api.KeyAsync(token, new KeyRequest(DeskSigner.SpkiOf(plain))).ConfigureAwait(false);
        if (res.Ok && res.Value != null)
        {
            _cfg.Update(c => { if (c.DeviceToken == token) { c.DeviceNumber = res.Value.DeviceNumber; c.KeyRegistered = true; } });
            _log.Info("signing key registered");
        }
        else if (res.Unauthorized) Refused(token, res.Error);
        else
        {
            if (res.Status == 409) _keyRefused = true;
            _log.Warn($"key: {res}"); // a server before v1.3 has no /key: pool codes as before
        }
    }

    void Remember(string key, string code)
    {
        try { _cfg.Update(c => c.PrintedCodes[key] = code); }
        catch (Exception ex) { _log.Warn("printed code not saved: " + ex.GetType().Name); }
    }

    /// <summary>The slip with a pool code printed at once; then the binding (/receipt with code), queued when offline.</summary>
    async Task PrePrintedAsync(ReceiptRequest req, Sale sale, ReceiptRecord rec, string invoiceKey, string? signedToken = null, bool printed = false)
    {
        var c = _cfg.Current;
        if (printed) rec.QrPrinted = true; // WO-105: printed before the OCR
        else
        {
            byte[]? slip = null;
            string url = signedToken != null ? DeskSigner.Url(c.ClaimBase!, signedToken) : c.ClaimBase + req.Code;
            try { slip = sale.Slip(url, c); }
            catch (ArgumentException) { _log.Error("pool slip not printable"); }
            rec.QrPrinted = slip != null && sale.Print(url, slip);
            if (rec.QrPrinted) ClearProblem(Problems.QrPrintFailed);
            else _log.Warn("pool qr skipped: another job was forwarded or the slip did not print");
        }

        var res = await CallAsync(() => _api.ReceiptAsync(sale.Token, req)).ConfigureAwait(false);
        _log.Info($"receipt ({(signedToken != null ? "signed" : "pool")}) -> {res}");
        string printedText = rec.QrPrinted ? "QR مطبوع" : "QR لم يُطبع (طُبعت فاتورة بعدها)";
        if (res.Ok && res.Value != null)
        {
            rec.Registered = true;
            ClearProblem(Problems.Offline, Problems.RateLimited, Problems.ParseFailed, Problems.Rejected, Problems.OutOfRange,
                Problems.ImageUnreadable, Problems.PrinterUnreachable, Problems.ClockWrong);
            if (req.Code != null && res.Value.Code != req.Code)
            {
                // Accepted edge case: another till registered this invoice first. Its code stands, this slip's is void.
                if (ValidCode(res.Value.Code)) Remember(invoiceKey, res.Value.Code);
                rec.Status = "مسجّلة على جهاز آخر: QR هذه النسخة لا يعمل";
                await ReportAsync("warn", "other", "pool code replaced: the invoice already had another code (printed on another till)").ConfigureAwait(false);
            }
            else rec.Status = printedText + (res.Value.Already ? " (فاتورة مكررة)" : "");
        }
        else if (res.Unauthorized)
        {
            Refused(sale.Token, res.Error);
            rec.Status = "أُلغي ربط الجهاز: QR هذه الفاتورة لا يعمل";
        }
        else if (res.Transient || res.NotOurs)
        {
            // The printed code stays this receipt's: the queue binds it when the server answers again.
            _queue.Enqueue("receipt", req, OwnerOf(sale.Token));
            if (res.Status == 429) SetProblem(Problems.RateLimited); else SetOffline();
            rec.Status = printedText + "، يُسجَّل عند عودة الاتصال";
            await ReportAsync("warn", "other", $"receipt queued with its pool code: {res}").ConfigureAwait(false);
        }
        else
        {
            // Refused: the server voided the printed code (a scan says so). A reprint today prints no QR.
            Remember(invoiceKey, "");
            if (res.Status == 409 && res.Error == "INVOICE_VOIDED") rec.Status = StatusVoided;
            else if (res.Status == 409 && res.Error == "INVOICE_USED") rec.Status = StatusCashier;
            else
            {
                if (res.Status == 422) { rec.Status = "المبلغ خارج الحد: QR المطبوع لا يعمل"; SetProblem(Problems.OutOfRange); }
                else { rec.Status = $"رفضها الخادم ({res.Error}): QR المطبوع لا يعمل"; SetProblem(Problems.Rejected, res.Error); }
                await ReportAsync("error", "parse_failed", $"receipt with pool code rejected {res}: {sale.Summary}").ConfigureAwait(false);
            }
        }
    }

    /// <summary>Tops the pool up (POST /codes) when it runs low. One at a time; after a failure, not again for a minute.</summary>
    public async Task RefillPoolAsync()
    {
        var cfg = _cfg.Current;
        var now = _now();
        // WO-118: codes waiting for voiding also make the call (with a pool that needs nothing, it asks for 1).
        if (!cfg.Paired || !cfg.QrEnabled || (cfg.CodePool.Count(p => p.Until > now) >= PoolRefillAt && cfg.VoidCodes.Count == 0)
            || now - _poolFailedAt < PoolRetry) return;
        if (Interlocked.Exchange(ref _refilling, 1) == 1) return;
        try
        {
            string token = cfg.DeviceToken!;
            for (int round = 0; round < 10; round++)
            {
                int ready = _cfg.Current.CodePool.Count(p => p.Until > _now());
                bool voids = _cfg.Current.VoidCodes.Count > 0;
                if (ready >= PoolTarget - 20 && !voids) return;
                if (!await RefillOnceAsync(token, Math.Max(1, Math.Min(PoolRefillCount, PoolTarget - ready))).ConfigureAwait(false)) return;
            }
        }
        catch (Exception ex) { _poolFailedAt = _now(); _log.Warn("pool refill failed: " + ex.GetType().Name); }
        finally { Interlocked.Exchange(ref _refilling, 0); }
    }

    /// <summary>One /codes call; false when it failed or gave nothing (no further round).</summary>
    async Task<bool> RefillOnceAsync(string token, int count)
    {
        {
            int added = 0;
            var voids = _cfg.Current.VoidCodes.Take(VoidPerCall).ToList();
            var res = await _api.CodesAsync(token, new CodesRequest(count, voids.Count > 0 ? voids : null)).ConfigureAwait(false);
            if (res.Ok && res.Value != null && ValidClaimBase(res.Value.ClaimBase))
            {
                var fresh = (res.Value.Codes ?? new()).Where(ValidCode).Distinct().ToList();
                if (voids.Count > 0) _log.Info($"pool: {voids.Count} sent for voiding, {res.Value.Voided?.ToString(CultureInfo.InvariantCulture) ?? "?"} voided");
                _cfg.Update(c =>
                {
                    if (c.DeviceToken != token) return; // paired again meanwhile: these codes belong to the old device
                    c.VoidCodes.RemoveAll(voids.Contains); // WO-118: sent; the server voids those still unbound
                    c.ClaimBase = res.Value.ClaimBase;
                    var until = _now() + PoolLifetime;
                    foreach (var code in fresh)
                        if (!c.CodePool.Any(p => p.Code == code)) { c.CodePool.Add(new PoolCode { Code = code, Until = until }); added++; }
                });
                Reunite(token);
                if (fresh.Count == 0) _poolFailedAt = _now();
                _log.Info($"pool: +{fresh.Count}, {_cfg.Current.CodePool.Count} ready");
                // A short answer (the server's 1000 cap) or nothing new: no further round (unless codes still wait for voiding).
                return (added >= count || (voids.Count > 0 && _cfg.Current.VoidCodes.Count > 0)) && _cfg.Current.DeviceToken == token;
            }
            _poolFailedAt = _now();
            if (res.Unauthorized) Refused(token, res.Error);
            else _log.Warn($"pool refill: {res}"); // a 1.1 server has no /codes: receipts wait for /receipt as before
            return false;
        }
    }

    /// <summary>WO-89: an unknown print format is reported once per format per day, not per receipt.</summary>
    async Task ReportUnknownFormatAsync(string format, string reason, byte[] job)
    {
        string day = _now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bool first = false;
        try
        {
            _cfg.Update(c =>
            {
                if (c.UnknownFormatsDay != day) { c.UnknownFormatsDay = day; c.UnknownFormatsReported.Clear(); }
                if (!c.UnknownFormatsReported.Contains(format)) { c.UnknownFormatsReported.Add(format); first = true; }
            });
        }
        catch (Exception ex) { _log.Warn("unknown format not saved: " + ex.GetType().Name); }
        if (!first) return;
        string head = BitConverter.ToString(job, 0, Math.Min(job.Length, 8)).Replace("-", "");
        // Desk 3 reads whole documents of the PC: never one of their bytes. On a port only receipts come.
        await ReportAsync("warn", "unknown_format", $"format {format}: {reason}, first bytes {head}", _cfg.Current.Listen ? null : job, force: true).ConfigureAwait(false);
    }

    static FieldConfirmation BuildConfirmation(IReadOnlyList<string> lines, ExtractResult? ext, bool fromImage, string? ocrLanguage, MonoBitmap? picture = null)
    {
        int inv = -1, tot = -1;
        if (ext?.InvoiceNo != null)
        {
            inv = IndexOfLine(lines, ext.InvoiceLine);
            // The heuristic may name the label line while the number sits on the next one.
            if (inv >= 0 && !ReceiptExtractor.InvoiceTokens(lines[inv]).Contains(ext.InvoiceNo) && inv + 1 < lines.Count
                && ReceiptExtractor.InvoiceTokens(lines[inv + 1]).Contains(ext.InvoiceNo)) inv++;
            if (inv >= 0 && !ReceiptExtractor.InvoiceTokens(lines[inv]).Contains(ext.InvoiceNo)) inv = -1;
        }
        if (ext?.Total != null)
        {
            tot = IndexOfLine(lines, ext.TotalLine, last: true);
            if (tot >= 0 && ReceiptExtractor.AmountOf(lines[tot]) != ext.Total && tot + 1 < lines.Count
                && ReceiptExtractor.AmountOf(lines[tot + 1]) == ext.Total) tot++;
            if (tot >= 0 && ReceiptExtractor.AmountOf(lines[tot]) != ext.Total) tot = -1;
        }
        return new FieldConfirmation
        {
            Lines = lines.ToList(),
            InvoiceLine = inv,
            TotalLine = tot,
            InvoiceNo = inv >= 0 ? ext!.InvoiceNo : null,
            Total = tot >= 0 ? ext!.Total : null,
            At = Amman.Now,
            FromImage = fromImage,
            OcrLanguage = ocrLanguage,
            Picture = fromImage ? picture : null,
        };
    }

    static int IndexOfLine(IReadOnlyList<string> lines, string? line, bool last = false)
    {
        if (line == null) return -1;
        if (last) { for (int i = lines.Count - 1; i >= 0; i--) if (lines[i] == line) return i; return -1; }
        for (int i = 0; i < lines.Count; i++) if (lines[i] == line) return i;
        return -1;
    }

    /// <summary>
    /// The owner's choice in «تأكيد الحقول». Learns both fields, stores them, and from now on receipts register.
    /// Returns null on success, else the Arabic reason (nothing is stored then).
    /// </summary>
    public string? ConfirmFields(FieldConfirmation p, int invoiceLine, int totalLine)
    {
        if (invoiceLine == totalLine && invoiceLine >= 0) return "اختر سطرين مختلفين لرقم الفاتورة والمجموع.";
        if (p.Page != null) return TeachReader(p, invoiceLine, totalLine);
        // WO-91: the same rule as the window (ReceiptExtractor.*LineProblem), so a value it shows is never refused here.
        if (ReceiptExtractor.InvoiceLineProblem(p.Lines, invoiceLine) is { } invProblem) return invProblem;
        if (ReceiptExtractor.TotalLineProblem(p.Lines, totalLine) is { } totProblem) return totProblem;
        var inv = ReceiptExtractor.LearnInvoice(p.Lines, invoiceLine, invoiceLine == p.InvoiceLine ? p.InvoiceNo : null)!;
        var tot = ReceiptExtractor.LearnTotal(p.Lines, totalLine)!;
        // WO-91: shapes only count together, so when one field has no letter label both are learned by shape.
        bool invShape = inv.Value.field.Shape != null, totShape = tot.Value.field.Shape != null;
        if (invShape && !totShape) tot = ReceiptExtractor.LearnTotal(p.Lines, totalLine, forceShape: true) ?? tot;
        if (totShape && !invShape) inv = ReceiptExtractor.LearnInvoice(p.Lines, invoiceLine, invoiceLine == p.InvoiceLine ? p.InvoiceNo : null, forceShape: true) ?? inv;
        // The learned labels must find the same values on this very receipt, confidently (a shape that repeats on the
        // receipt is not), or later receipts would go wrong.
        bool Finds(LearnedField i, LearnedField t)
        {
            var check = ReceiptExtractor.Extract(p.Lines, i, t, ocr: p.FromImage);
            return check.InvoiceNo == inv.Value.value && check.Total == tot.Value.value
                && check.InvoiceConfidence >= MinConfidence && check.TotalConfidence >= MinConfidence;
        }
        if (!Finds(inv.Value.field, tot.Value.field))
            return "يتكرر عنوان السطر المختار في الفاتورة. اختر السطر الأقرب إلى العنوان الصحيح، أو تواصل مع دعم دايماً.";
        LearnedField learnedInv = inv.Value.field, learnedTot = tot.Value.field;
        // WO-138: an OCR receipt's labels are kept as printed, not as this one read misspelled them, when they still find
        // the same values here (an unlabeled number's anchor line and shape fields stay as read).
        if (p.FromImage)
        {
            LearnedField Canon(LearnedField f, bool total) => string.IsNullOrEmpty(f.Label) || f.ValueAbove ? f : new LearnedField
            {
                Label = ReceiptExtractor.CanonicalLabel(f.Label, total), Shape = f.Shape, Neighbor = f.Neighbor, ValueOnNextLine = f.ValueOnNextLine,
                Position = f.Position, TokenIndex = f.TokenIndex, ValueAbove = f.ValueAbove, MinDigits = f.MinDigits,
            };
            LearnedField ci = Canon(learnedInv, false), ct = Canon(learnedTot, true);
            if (Finds(ci, ct)) (learnedInv, learnedTot) = (ci, ct);
        }
        _cfg.Update(c =>
        {
            c.LearnedInvoice = learnedInv;
            c.LearnedTotal = learnedTot;
            c.FieldsConfirmed = true;
            c.FieldsOcrLanguage = p.FromImage ? p.OcrLanguage : null;
            // Al-Hunaini hotfix, WO-138 for every invoice: the confirmed value starts the plausibility check (WO-129: drift,
            // fewer digits) at once, so a neighbouring bare number or a digit the OCR lost is never taken for it.
            string v = ReceiptExtractor.CleanInvoice(inv.Value.value);
            c.RecentInvoices.Remove(v);
            c.RecentInvoices.Add(v);
        });
        // WO-97: the sample on the owner's dashboard is done too (acknowledged on the next heartbeat).
        lock (_lock) { if (_remote != null) _appliedSampleId = _remote.SampleId; _pending = null; _remote = null; _remoteProblem = null; }
        _log.Info($"fields confirmed (invoice line {invoiceLine}, total line {totalLine}, of {p.Lines.Count})");
        _ = ReportAsync("info", "other", $"fields confirmed by owner: invoice {(invoiceLine == p.InvoiceLine ? "as detected" : "corrected")}, total {(totalLine == p.TotalLine ? "as detected" : "corrected")}");
        return null;
    }

    /// <summary>«لاحقاً» in «تأكيد الحقول» (WO-91): drop the pending receipt; the next receipt opens the window fresh.</summary>
    public void DismissConfirmation()
    {
        lock (_lock) _pending = null;
        _log.Info("field confirmation postponed by owner");
    }

    /// <summary>«إعادة تأكيد الحقول»: forget the learned fields; the next text receipt asks again.</summary>
    public void RequestReconfirm()
    {
        _cfg.Update(c => { c.FieldsConfirmed = false; c.LearnedInvoice = null; c.LearnedTotal = null; c.FieldsOcrLanguage = null; c.RecentInvoices.Clear(); c.RecentInvoicesByPrinter.Clear(); c.Memories.Clear(); });
        lock (_lock) { _pending = null; _remote = null; _remoteProblem = null; }
        _log.Info("fields confirmation reset by owner");
    }

    /// <summary>
    /// WO-129: keeps a confidently read invoice number (with a confident total) for the plausibility check. One refused
    /// only for being far from the recent ones is kept too: after a real jump (a new year, a new POS) the next receipt passes.
    /// </summary>
    void RememberInvoice(ExtractResult ext, string? printer)
    {
        if (ext.InvoiceNo == null || ext.Total == null || ext.TotalConfidence < MinConfidence) return;
        if (ext.InvoiceConfidence < MinConfidence && !ext.InvoiceFar) return;
        string inv = ReceiptExtractor.CleanInvoice(ext.InvoiceNo);
        _cfg.Update(c =>
        {
            // WO-138: per printer route; a route's first number starts from what the device knew (the confirmed invoice).
            if (!c.RecentInvoicesByPrinter.TryGetValue(printer ?? "", out var list) || list.Count == 0)
                c.RecentInvoicesByPrinter[printer ?? ""] = list = new List<string>(c.RecentInvoices);
            list.Remove(inv);
            list.Add(inv);
            while (list.Count > ReceiptExtractor.RecentInvoiceCount) list.RemoveAt(0);
        });
    }

    /// <summary>WO-138: the recent invoice numbers of this printer route, or the device's when the route has none yet.</summary>
    string[] RecentFor(string? printer) => _cfg.Read(c =>
        c.RecentInvoicesByPrinter.TryGetValue(printer ?? "", out var l) && l.Count > 0 ? l.ToArray() : c.RecentInvoices.ToArray());

    // A Jordanian mobile (07x, 7x, (+|00)?9627x, spaces or dashes allowed), never part of a longer digit run.
    static readonly Regex PhoneRe = new(@"(?<![0-9])(?:(?:\+|00)?962[\s-]?|0)?7[789](?:[\s-]?[0-9]){7}(?![0-9])", RegexOptions.CultureInvariant);

    /// <summary>WO-97: Latin digits, Jordanian mobile numbers hidden (the server does the same); long invoice numbers stay.</summary>
    public static string ScrubLine(string line)
    {
        var latin = new string(line.Select(ch => ch is >= '\u0660' and <= '\u0669' ? (char)('0' + ch - '\u0660')
            : ch is >= '\u06F0' and <= '\u06F9' ? (char)('0' + ch - '\u06F0') : ch).ToArray());
        return PhoneRe.Replace(latin, "[رقم مخفي]");
    }

    /// <summary>WO-97: the receipt as sent to the owner (POST /fields): the first 60 lines, scrubbed, 80 characters each.</summary>
    public static FieldsRequest FieldsSample(FieldConfirmation p, string? problem = null)
    {
        var lines = p.Lines.Take(MaxSampleLines).Select(l => { var t = ScrubLine(l); return t.Length > MaxSampleChars ? t[..MaxSampleChars] : t; }).ToList();
        int Index(int i) => i >= 0 && i < lines.Count ? i : -1;
        return new FieldsRequest(p.SampleId, lines, Index(p.InvoiceLine), Index(p.TotalLine), problem == null ? null : ScrubLine(problem));
    }

    /// <summary>WO-97: sends the receipt waiting for the owner, once (again after a failure, on the next heartbeat).</summary>
    public async Task SendFieldsAsync()
    {
        FieldConfirmation? p;
        string? problem;
        lock (_lock) { p = _remote; problem = _remoteProblem; if (p == null || _remoteSent) return; }
        var cfg = _cfg.Current;
        if (!cfg.Paired || p.Lines.Count == 0) return;
        if (cfg.DeviceToken is not { Length: > 0 } token) return;
        var res = await _api.FieldsAsync(token, FieldsSample(p, problem)).ConfigureAwait(false);
        if (res.Ok) { lock (_lock) if (_remote == p) _remoteSent = true; _log.Info("first receipt sent for the owner's confirmation"); }
        else if (res.Unauthorized) Refused(token, res.Error);
        else _log.Warn($"fields sample: {res}");
    }

    /// <summary>
    /// WO-97: the owner's choice from his dashboard (/heartbeat fieldsConfirmed), applied through the same
    /// ConfirmFields as the window. Null on success, else the reason (the receipt goes back to him with it).
    /// </summary>
    public string? ApplyOwnerFields(FieldsChoice choice)
    {
        FieldConfirmation? p;
        lock (_lock)
        {
            if (_appliedSampleId == choice.SampleId) return null; // already handled; the server is waiting for the ack
            _appliedSampleId = choice.SampleId;
            p = _remote;
        }
        if (p == null || p.SampleId != choice.SampleId)
        {
            _log.Warn("owner's fields are for another receipt: ignored");
            return "not pending";
        }
        var err = ConfirmFields(p, choice.InvoiceLine, choice.TotalLine);
        if (err != null)
        {
            _log.Warn("owner's fields refused: sent back to the owner");
            // Back to the owner under a fresh id, so his next choice is not taken for the one just handled.
            var again = new FieldConfirmation
            {
                Lines = p.Lines, InvoiceLine = p.InvoiceLine, TotalLine = p.TotalLine, InvoiceNo = p.InvoiceNo, Total = p.Total,
                At = p.At, FromImage = p.FromImage, OcrLanguage = p.OcrLanguage, Picture = p.Picture, Page = p.Page, Printer = p.Printer,
            };
            lock (_lock)
            {
                if (_remote == p) { _remote = again; _remoteProblem = err; _remoteSent = false; }
                if (_pending == p) _pending = again;
            }
        }
        return err;
    }

    /// <summary>Raised when the learned fields were dropped because the OCR language changed (the UI says «أكّد الحقول مرة أخرى»).</summary>
    public event Action? ReconfirmNeeded;

    /// <summary>
    /// WO-91: fields confirmed on an image receipt belong to the OCR language that read it. Arabic OCR often arrives
    /// after the first receipts (Windows Update); its lines differ from the English read, so the learned labels would
    /// stop matching (no QR, silently). Another language: forget the fields and ask again on this very receipt.
    /// </summary>
    void CheckOcrLanguage()
    {
        var c = _cfg.Current;
        string? now = _ocr?.LanguageTag;
        if (!c.FieldsConfirmed || now == null) return;
        if (c.FieldsOcrLanguage == null)
        {
            // Confirmed before 1.2.2 (or on a text receipt): this read's language becomes the one the fields belong to.
            _cfg.Update(x => x.FieldsOcrLanguage = now);
            return;
        }
        if (now == c.FieldsOcrLanguage) return;
        _log.Warn($"ocr language changed ({c.FieldsOcrLanguage} -> {now}): fields must be confirmed again");
        RequestReconfirm();
        ReconfirmNeeded?.Invoke();
    }

    const string PairAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    /// <summary>Contract v1.6: case, spaces and dashes do not matter («ab2cd-ef3gh»).</summary>
    public static string CleanPairCode(string? code) => new((code ?? "").ToUpperInvariant().Where(ch => !char.IsWhiteSpace(ch) && ch is not ('-' or '–' or '\u206F' or '\u200E' or '\u200F')).ToArray());

    /// <summary>
    /// WO-91: the pairing code as the server makes it (6 characters of PairAlphabet, case-insensitive; contract v1.6:
    /// 10 in an install link). Null when valid, else the Arabic reason; Arabic letters mean the keyboard is on Arabic.
    /// </summary>
    public static string? PairCodeProblem(string? code)
    {
        string c = CleanPairCode(code);
        if (c.Any(TextNormalizer.IsArabicLetter))
            return "لوحة المفاتيح على العربية. بدّل لوحة المفاتيح إلى الإنجليزية (Alt+Shift) ثم اكتب رمز الربط.";
        if (c.Length is not (6 or 10) || !c.All(ch => PairAlphabet.Contains(ch)))
            return "رمز الربط 6 خانات (أو 10) من حروف إنجليزية وأرقام (بلا 0 ولا 1 ولا O ولا I ولا L). انسخه كما يظهر في لوحة التحكم.";
        return null;
    }

    static string Summary(AnalysisResult a, ExtractResult? e, ImageRead image) =>
        $"kind {KindWire(a.Kind)}, enc {a.EncodingName}, {a.Reason}, lines {a.Lines.Count}{(image != ImageRead.NotImage ? ", image " + image : "")}, " +
        $"invoice {(e?.InvoiceNo != null ? "found" : "none")} {e?.InvoiceConfidence:0.00}, " +
        $"total {(e?.Total != null ? "found" : "none")} {e?.TotalConfidence:0.00}";

    // ---------- whose waiting receipts these are ----------

    /// <summary>The mark a token leaves on what waits in the queue: tells shops apart, tells nothing of the token.</summary>
    public static string OwnerOf(string token)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("dayman desk queue|" + token)), 0, 8).Replace("-", "");
    }

    string? OwnerNow => _cfg.Current.DeviceToken is { Length: > 0 } t ? OwnerOf(t) : null;

    /// <summary>The server refused a token: this PC's own (unpaired), or a former shop's (its receipts wait for that shop).</summary>
    void Refused(string token, string? why)
    {
        if (_cfg.Current.DeviceToken == token) { Unpair(why); return; }
        string owner = OwnerOf(token);
        _log.Warn("a former shop's token was refused (" + why + ")");
        _cfg.Update(c => { foreach (var f in c.FormerShops.Where(f => f.Owner == owner)) f.Token = null; });
    }

    /// <summary>
    /// The claim address of the shop just paired is known. Receipts that waited since this very shop revoked the PC are its own:
    /// they go out with the new token. Another shop's stay apart, also one of the same name.
    /// </summary>
    void Reunite(string token)
    {
        var (here, former) = _cfg.Read(c => (c.DeviceToken == token ? c.ClaimBase : null, c.FormerShops.Where(f => f.Token == null && f.ClaimBase != null).ToList()));
        foreach (var f in former.Where(f => f.ClaimBase == here))
        {
            int n = _queue.Retag(f.Owner, OwnerOf(token));
            _cfg.Update(c => c.FormerShops.RemoveAll(x => x.Owner == f.Owner));
            if (n > 0) _log.Info($"{n} receipts that waited belong to this shop: sent now");
        }
    }

    string? Sealed(string token)
    {
        if (_cfg.Protector is not { } p) return token; // as the current token (tests only)
        try { return p.Protect(token); }
        catch (Exception ex) { _log.Error("a former shop's token could not be sealed: " + ex.GetType().Name); return null; }
    }

    string? Opened(string? stored)
    {
        if (stored == null || _cfg.Protector is not { } p) return stored;
        try { return p.Unprotect(stored); }
        catch (Exception) { return null; }
    }

    void Unpair(string? why)
    {
        _log.Error("device token refused (" + why + "): unpaired");
        ClearPairing(refused: true);
        SetProblem(Problems.Revoked);
    }

    /// <summary>WO-101: «إلغاء الربط» in the window: this device forgets its pairing (the owner revokes it in the dashboard).</summary>
    public void ForgetPairing()
    {
        _log.Info("unpaired from the window");
        ClearPairing();
    }

    /// <summary>Receipts of this shop that still wait to be sent: each is a customer's points.</summary>
    public int WaitingReceipts => OwnerNow is { } mine ? _queue.Snapshot().Count(i => i.Type == "receipt" && i.Owner == mine) : 0;
    /// <summary>Receipts of shops this PC has left, sent with their own token when the server answers.</summary>
    public int FormerReceipts => OwnerNow is var mine ? _queue.Snapshot().Count(i => i.Type == "receipt" && i.Owner != mine) : 0;
    /// <summary>Papers taken from a queue and not finished: one may still have to be sent.</summary>
    int _handling;

    /// <summary>
    /// Before this PC leaves its shop: the papers in hand are finished and every waiting receipt is sent, with this shop's token.
    /// Returns how many are left after <paramref name="most"/> (no internet, a server that is down, a token that was refused); 0: none.
    /// </summary>
    public async Task<int> SendWaitingAsync(TimeSpan most)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            bool busy = Volatile.Read(ref _handling) > 0;
            if (!busy)
            {
                if (WaitingReceipts == 0) return 0;
                Interlocked.Exchange(ref _offlineUntil, 0); // he waits for an answer: asked now, not a minute after the last failure
                await FlushQueueAsync().ConfigureAwait(false);
                if (WaitingReceipts == 0 && Volatile.Read(ref _handling) == 0) return 0;
            }
            if (watch.Elapsed >= most || !_cfg.Current.Paired) return Math.Max(1, WaitingReceipts);
            await Task.Delay(busy ? 50 : 1000).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Desk 3: this PC goes to another shop. Nothing of the old one reaches the new one: what was learned from its papers is gone, and
    /// its receipts that still wait stay apart (FormerShops) and are sent as that shop's. (code: the new shop's, kept for a restart
    /// before it is paired.)
    /// </summary>
    public void ForgetShop(string? code = null)
    {
        if (WaitingReceipts is > 0 and var left) _log.Warn($"{left} receipts of the shop this pc leaves wait apart, for its own token");
        _log.Info("this pc goes to another shop: everything of the old one forgotten");
        ClearPairing();
        RequestReconfirm();
        _cfg.Update(c =>
        {
            c.ShopName = null; c.PairedCode = null; c.SetupCode = code; c.SetupStage = null; c.Doctor = null;
            c.Care = new(); c.SecondReaders.Clear(); c.Ink.Clear();
            c.Shapes.Clear(); c.SalePrinters.Clear(); c.ReceiptPrinters.Clear(); c.KnownPrinters = null; c.LastPaperAt = null; c.CodePage = null; c.CodeTable = null; c.LastPrintKind = "unknown";
            c.StatsDay = null; c.TodayReceipts = c.TodayRegistered = c.TodayQr = c.TodayNotRegistered = c.TodayCorrected = 0;
            c.TodayMissed.Clear();
            c.LastProblem = null; c.LastProblemDetail = null; c.LastProblemAt = null;
        });
        lock (_reader) { _tried.Clear(); _triedShapes.Clear(); }
        _elsewhere.Clear();
    }

    void ClearPairing(bool refused = false)
    {
        var (token, claims, shop) = _cfg.Read(c => (c.DeviceToken, c.ClaimBase, c.ShopName));
        var former = string.IsNullOrEmpty(token) ? null : new FormerShop { Owner = OwnerOf(token!), Token = refused ? null : Sealed(token!), ClaimBase = claims, Shop = shop };
        // WO-90: a revoked device's pool is void on the server; a new pairing starts a new one.
        _cfg.Update(c =>
        {
            // Desk 3: kept in the same write that forgets the token (gone again once nothing of that shop waits).
            if (former != null) { c.FormerShops.RemoveAll(f => f.Owner == former.Owner); c.FormerShops.Add(former); }
            c.DeviceToken = null; c.CodePool.Clear(); c.ClaimBase = null; c.PrintedCodes.Clear(); c.VoidCodes.Clear();
            // WO-95: a key belongs to one pairing (a new pairing sends a new one).
            c.SignKeyProtected = null; c.DeviceNumber = null; c.KeyRegistered = false;
        });
    }

    /// <summary>Why a receipt got no QR. Codes only: they go to the server once a day, with counts.</summary>
    public static class Missed
    {
        public const string Late = "late", UnsureTotal = "unsure_total", UnsureNumber = "unsure_number", Unlike = "unlike", Unreadable = "unreadable",
            NoCode = "no_code", OutOfRange = "out_of_range", Refused = "refused", Error = "error",
            Several = "several_sales";
    }

    /// <summary>A slip that had its place did not come out: its receipt was registered, its customer has no QR.</summary>
    void CountLost(string? printer) => Count(c =>
    {
        c.Care.TakeBack(printer ?? "", Missed.Late);
        c.TodayQr = Math.Max(0, c.TodayQr - 1);
        Add(c, Missed.Late);
    });

    static void Add(DeskConfig c, string why) => c.TodayMissed[why] = (c.TodayMissed.TryGetValue(why, out int n) ? n : 0) + 1;

    /// <summary>One line about a day: how many receipts got a QR, and why the others did not; the wrong ones we know of apart.</summary>
    static string? Coverage(DeskConfig c)
    {
        int asked = c.TodayQr + c.TodayMissed.Values.Sum();
        if (!c.Listen || asked == 0) return null;
        return $"coverage {c.StatsDay}: qr {c.TodayQr} of {asked} ({(100.0 * c.TodayQr / asked).ToString("0.0", CultureInfo.InvariantCulture)}%)"
            + string.Concat(c.TodayMissed.OrderByDescending(m => m.Value).Select(m => $", {m.Key} {m.Value}")) + $"; corrected by the owner {c.TodayCorrected}";
    }

    /// <summary>Today's counters roll over at local midnight. A disk error here is logged, never thrown.</summary>
    void Count(Action<DeskConfig> change)
    {
        string? yesterday = null;
        try
        {
            _cfg.Update(c =>
            {
                string day = _now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (c.StatsDay != day)
                {
                    yesterday = Coverage(c);
                    c.StatsDay = day;
                    c.TodayReceipts = c.TodayRegistered = c.TodayQr = c.TodayNotRegistered = c.TodayCorrected = 0;
                    c.TodayMissed.Clear();
                }
                change(c);
            });
            if (yesterday != null) _ = ReportAsync("info", "other", yesterday, force: true);
        }
        catch (Exception ex) { _log.Warn("counters not saved: " + ex.GetType().Name); }
    }

    public void SetProblem(string code, string? detail = null)
    {
        var c = _cfg.Current;
        if (c.LastProblem == code && c.LastProblemDetail == detail && c.LastProblemAt != null && _now() - c.LastProblemAt < TimeSpan.FromMinutes(1)) return;
        try { _cfg.Update(x => { x.LastProblem = code; x.LastProblemDetail = detail; x.LastProblemAt = _now(); }); }
        catch (Exception ex) { _log.Warn("problem not saved: " + ex.GetType().Name); }
    }

    /// <summary>WO-135: «offline», or the wrong PC date when that is the likely cause (the real PC clock, never a test's).</summary>
    void SetOffline()
    {
        var day = WrongClock(Amman.PcNow, BuildDate);
        SetProblem(day != null ? Problems.ClockWrong : Problems.Offline, day);
    }

    public void ClearProblem(params string[] codes)
    {
        var p = _cfg.Current.LastProblem;
        if (p == null || !codes.Contains(p)) return;
        try { _cfg.Update(x => { x.LastProblem = null; x.LastProblemDetail = null; x.LastProblemAt = null; }); }
        catch (Exception ex) { _log.Warn("problem not cleared: " + ex.GetType().Name); }
    }

    /// <summary>Sends a report. Rate-limited per kind (samples only by FirstSamples); queued when offline.</summary>
    public async Task ReportAsync(string level, string kind, string message, byte[]? sample = null, bool force = false)
    {
        var cfg = _cfg.Current;
        if (!cfg.Paired) return;
        lock (_lock)
        {
            var now = _now();
            if (!force && _lastReport.TryGetValue(kind, out var last) && now - last < ReportInterval) return;
            _lastReport[kind] = now;
        }
        if (message.Length > 2000) message = message[..2000];
        string? b64 = null;
        if (sample != null) b64 = Convert.ToBase64String(sample, 0, Math.Min(sample.Length, MaxSampleBytes));
        if (cfg.DeviceToken is not { Length: > 0 } token) return;
        var req = new ReportRequest(level, kind, message, _version, b64);
        var res = await CallAsync(() => _api.ReportAsync(token, req)).ConfigureAwait(false);
        if (res.Ok) return;
        if (res.Unauthorized) { Refused(token, res.Error); return; }
        if (res.Transient) _queue.Enqueue("report", req with { Sample = null }, OwnerOf(token));
        else _log.Warn($"report {kind} refused: {res}");
    }

    public async Task<ApiResult<HeartbeatResponse>?> HeartbeatAsync()
    {
        var cfg = _cfg.Current;
        if (!cfg.Paired) { await FlushQueueAsync().ConfigureAwait(false); return null; } // a former shop's receipts need no new shop
        string? problemText = string.IsNullOrEmpty(cfg.LastProblem) ? null : ScrubLine(Problems.Describe(cfg.LastProblem, cfg.LastProblemDetail));
        if (problemText?.Length > 400) problemText = problemText[..400];
        var sentAt = _clock();
        if (cfg.DeviceToken is not { Length: > 0 } token) return null;
        var res = await _api.HeartbeatAsync(token, new HeartbeatRequest(_version, cfg.LastPrintKind, _queue.Count, LastForwardMs,
            string.IsNullOrEmpty(cfg.LastProblem) ? null : cfg.LastProblem, problemText, AppliedSampleId, cfg.SetupStage, cfg.Doctor)).ConfigureAwait(false);
        NoteReach(res.Status);
        if (res.Ok && res.Value != null)
        {
            var v = res.Value;
            bool newer = SemVer.IsNewer(v.LatestVersion, _version) && SemVer.SafeUrl(v.DownloadUrl);
            long? offsetMs = ClockOffset(v.ServerTime, sentAt, _clock());
            _cfg.Update(c =>
            {
                if (offsetMs != null) c.ClockOffsetMs = offsetMs.Value;
                c.QrEnabled = v.QrEnabled; c.CodeValidityDays = v.CodeValidityDays;
                c.UpdateVersion = newer ? v.LatestVersion!.Trim() : null;
                c.UpdateUrl = newer ? v.DownloadUrl : null;
            });
            if (offsetMs != null) Amman.Correction = TimeSpan.FromMilliseconds(offsetMs.Value);
            ClearProblem(Problems.Offline, Problems.RateLimited, Problems.ClockWrong);
            if (newer) UpdateAvailable?.Invoke(v.LatestVersion!.Trim(), v.DownloadUrl!);
            if (v.FieldsConfirmed != null) ApplyOwnerFields(v.FieldsConfirmed);
            await SendFieldsAsync().ConfigureAwait(false);
            await FlushQueueAsync().ConfigureAwait(false);
            await EnsureKeyAsync().ConfigureAwait(false);
            await RefillPoolAsync().ConfigureAwait(false);
            await SendCasesAsync(token).ConfigureAwait(false);
            EngineNamed?.Invoke(v.EngineVersion, v.EngineUrl);
        }
        else if (res.Unauthorized) Refused(token, res.Error);
        else
        {
            _log.Warn($"heartbeat: {res}");
            if (res.Status == 0) SetOffline();
        }
        return res;
    }

    DateTimeOffset _casesNext = DateTimeOffset.MinValue;
    const int CasesBytes = 80_000;

    /// <summary>What this PC learned from goes to Dayman at most once an hour while there is any, after everything a shop waits for.</summary>
    async Task SendCasesAsync(string token)
    {
        if (!_cfg.Current.ShareCases || _clock() < _casesNext) return;
        _casesNext = _clock().AddHours(1);
        try
        {
            var days = Days?.Unsent(_now().DateTime) ?? Array.Empty<DayBook.Line>();
            var cases = Cases?.Unsent(20, CasesBytes) ?? Array.Empty<(string, string, int)>();
            if (days.Count == 0 && cases.Count == 0) return;
            string json = "{\"cases\":[" + string.Join(",", cases.Select(c => $"{{\"signature\":\"{c.Signature}\",\"times\":{c.Times.ToString(CultureInfo.InvariantCulture)},\"body\":{c.Json}}}"))
                + "],\"days\":" + JsonSerializer.Serialize(days.Select(d => new { day = d.Day, engine = d.Engine, papers = d.Papers, sales = d.Sales, sure = d.Sure, corrected = d.Corrected, wrong = d.Wrong, p95Ms = d.P95Ms })) + "}";
            var res = await _api.CasesAsync(token, json).ConfigureAwait(false);
            // (An older server knows no /cases, and a refusal will not change by asking again the same hour: tomorrow.)
            if (!res.Ok) { _casesNext = _clock().AddDays(res.Transient ? 0.1 : 1); _log.Info($"cases not taken: {res.Status}"); }
            if (!res.Ok && res.Error != "BAD_INPUT") return;
            Cases?.Sent(cases);
            if (res.Ok || cases.Count == 0) Days?.Sent(days); // (refused with cases beside them: the days go alone next time)
        }
        catch (Exception ex) { _log.Warn("cases not sent: " + ex.GetType().Name); }
    }

    /// <summary>
    /// WO-118: the server's clock minus the PC's (ms), the PC's taken halfway through the call. Null when serverTime does
    /// not parse or is more than 48 hours away (a mistake, not a wrong PC clock): the last offset then stays.
    /// </summary>
    public static long? ClockOffset(string? serverTime, DateTimeOffset sentAt, DateTimeOffset receivedAt)
    {
        if (string.IsNullOrEmpty(serverTime) || !DateTimeOffset.TryParse(serverTime, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var server)) return null;
        var local = sentAt + TimeSpan.FromTicks((receivedAt - sentAt).Ticks / 2);
        var offset = server - local;
        if (offset.Duration() > MaxClockOffset) return null;
        return (long)offset.TotalMilliseconds;
    }

    public async Task<int> FlushQueueAsync()
    {
        if (_queue.Count == 0) { ForgetFormer(); return 0; }
        // Each with the token of the shop it was sold in, whatever this PC is paired with now.
        var tokens = _cfg.Read(c => c.FormerShops.ToList()).GroupBy(f => f.Owner).ToDictionary(g => g.Key, g => Opened(g.First().Token));
        if (_cfg.Current.DeviceToken is { Length: > 0 } now) tokens[OwnerOf(now)] = now;
        int n = await _queue.FlushAsync(async item =>
        {
            if (item.Owner == null || !tokens.TryGetValue(item.Owner, out var token) || token == null) return SendOutcome.Kept;
            int status; bool ok, transient, unauthorized;
            try
            {
                if (item.Type == "receipt")
                {
                    var req = JsonSerializer.Deserialize<ReceiptRequest>(item.Payload, DeskApiClient.Json);
                    if (req == null) return SendOutcome.Rejected;
                    var r = await CallAsync(() => _api.ReceiptAsync(token, req)).ConfigureAwait(false);
                    (status, ok, transient, unauthorized) = (r.Status, r.Ok, r.Transient || r.NotOurs, r.Unauthorized);
                    // WO-90: another till registered this invoice first; the code printed here is void (accepted edge case).
                    if (r.Ok && req.Code != null && r.Value != null && r.Value.Code != req.Code)
                        _log.Warn("queued receipt: the invoice already had another code, the printed pool code is void");
                }
                else
                {
                    var req = JsonSerializer.Deserialize<ReportRequest>(item.Payload, DeskApiClient.Json);
                    if (req == null) return SendOutcome.Rejected;
                    var r = await CallAsync(() => _api.ReportAsync(token, req)).ConfigureAwait(false);
                    (status, ok, transient, unauthorized) = (r.Status, r.Ok, r.Transient, r.Unauthorized);
                }
            }
            catch (JsonException) { return SendOutcome.Rejected; } // a damaged item must not block the queue
            if (ok) return SendOutcome.Sent;
            if (unauthorized) { Refused(token, "queue"); tokens[item.Owner] = null; return SendOutcome.Kept; }
            // WO-116b: not reached: the flush stops; a 429/5xx: this item waits, the others still go.
            if (status == 0) return SendOutcome.Offline;
            if (transient) return SendOutcome.Transient;
            _log.Warn($"queued {item.Type} refused: {status}");
            return SendOutcome.Rejected;
        }).ConfigureAwait(false);
        if (n > 0) _log.Info($"queue: sent {n}, left {_queue.Count}");
        ForgetFormer();
        return n;
    }

    /// <summary>A former shop of which nothing waits any more: its token goes.</summary>
    void ForgetFormer()
    {
        if (Volatile.Read(ref _handling) > 0 || _cfg.Read(c => c.FormerShops.Count) == 0) return;
        var waiting = new HashSet<string?>(_queue.Snapshot().Select(i => i.Owner));
        if (_cfg.Read(c => c.FormerShops.All(f => waiting.Contains(f.Owner)))) return;
        _cfg.Update(c => c.FormerShops.RemoveAll(f => !waiting.Contains(f.Owner)));
    }

    public async Task<ApiResult<PairResponse>> PairAsync(string code, string deviceName)
    {
        var key = NewKey(); // WO-95: one key per pairing, sent with it (v1.3)
        var res = await _api.PairAsync(new PairRequest(CleanPairCode(code), deviceName, _version, key?.Spki)).ConfigureAwait(false);
        if (res.Ok && res.Value != null && !string.IsNullOrEmpty(res.Value.Token))
        {
            var v = res.Value;
            NoteReach(res.Status); // the server answers: the first receipt is not held back by an earlier failure
            _cfg.Update(c =>
            {
                c.DeviceToken = v.Token; c.ShopName = v.ShopName; c.PairedCode = CleanPairCode(code);
                c.CodeValidityDays = v.CodeValidityDays; c.QrEnabled = v.QrEnabled; c.DeviceName = deviceName;
                c.SamplesSent = 0;
                // WO-90: the old pool belongs to the old device (the server refuses it for this one).
                c.CodePool.Clear(); c.ClaimBase = null; c.PrintedCodes.Clear(); c.VoidCodes.Clear();
                c.SignKeyProtected = key?.Sealed; c.DeviceNumber = v.DeviceNumber;
                c.KeyRegistered = key != null && v.DeviceNumber != null; // an older server ignored the key: /key later
                // A new pairing asks again on the first receipt (it may be another shop or another POS).
                c.FieldsConfirmed = false; c.LearnedInvoice = null; c.LearnedTotal = null; c.RecentInvoices.Clear(); c.RecentInvoicesByPrinter.Clear(); c.Memories.Clear();
                if (c.LastProblem is Problems.Revoked or Problems.TokenUnreadable) { c.LastProblem = null; c.LastProblemDetail = null; c.LastProblemAt = null; }
            });
            lock (_lock) { _pending = null; _remote = null; _remoteProblem = null; }
            _keyRefused = false;
            _log.Info("paired with shop");
        }
        else _log.Warn($"pair failed: {res}");
        return res;
    }

    /// <summary>WO-135: the day this build was made (Core's BuildDate metadata), or null.</summary>
    public static DateTime? BuildDate { get; } = typeof(DeskAgent).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .OfType<System.Reflection.AssemblyMetadataAttribute>().Where(a => a.Key == "BuildDate")
        .Select(a => DateTime.TryParseExact(a.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTime?)null)
        .FirstOrDefault();

    /// <summary>
    /// WO-135: the PC's date («dd.MM.yyyy») when it is more than a day before this build: HTTPS then fails, so a failed
    /// connection is really the clock. Null when the date is plausible or the build day is unknown.
    /// </summary>
    public static string? WrongClock(DateTimeOffset pcNow, DateTime? build)
    {
        if (build is not { } b) return null;
        if (pcNow.UtcDateTime >= b.AddDays(-1)) return null;
        return pcNow.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
    }

    /// <summary>Arabic text for a pairing error.</summary>
    public static string PairError(ApiResult<PairResponse> r) => r.Error switch
    {
        "CODE_NOT_FOUND" => "رمز الربط غير صحيح. تأكد من الرمز في لوحة التحكم ثم أعد المحاولة.",
        "CODE_EXPIRED" => "انتهت صلاحية رمز الربط (10 دقائق). أنشئ رمزاً جديداً من الإعدادات ← دايماً ديسك.",
        "RATE_LIMITED" => "محاولات كثيرة. انتظر قليلاً ثم أعد المحاولة.",
        "NETWORK" or "TIMEOUT" => WrongClock(Amman.PcNow, BuildDate) is { } day ? Problems.Describe(Problems.ClockWrong, day)
            : "لا يوجد اتصال بالخادم. تأكد من اتصال الإنترنت ثم أعد المحاولة.",
        _ => r.Message ?? $"تعذّر الربط (الرمز {r.Status}). أعد المحاولة، وإن تكرر ذلك فتواصل مع دعم دايماً.",
    };
}
