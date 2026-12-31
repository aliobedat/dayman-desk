using System.Globalization;
using System.Text;

namespace DaymanDesk.Core;

public enum FindingState { Ok, Fixed, Problem }

/// <summary>One thing the doctor looked at: what is wrong (or was, or is not) and the one next step for the owner.</summary>
public sealed class Finding
{
    public Finding(string id, FindingState state, string title, string next = "", string detail = "", string? whenFixed = null)
    { Id = id; State = state; Title = title; Next = next; Detail = detail; WhenFixed = whenFixed; }

    /// <summary>[a-z_], what the server and our support see (docs/desk-api.md lists them).</summary>
    public string Id { get; }
    public FindingState State { get; }
    public string Title { get; }
    public string Next { get; }
    /// <summary>Short English for our support, never personal data.</summary>
    public string Detail { get; }
    /// <summary>Set when Desk can repair it by itself: the title once it did.</summary>
    public string? WhenFixed { get; }
    public bool Problem => State == FindingState.Problem;
}

/// <summary>One printer as Windows describes it.</summary>
public sealed class PrinterFact
{
    public string Name { get; set; } = "";
    public string Driver { get; set; } = "";
    public string Port { get; set; } = "";
    /// <summary>The PC that shares it, null for a printer of this PC.</summary>
    public string? OtherPc { get; set; }
    public bool Default { get; set; }
    /// <summary>A receipt came through it since Desk listens.</summary>
    public bool Used { get; set; }
    /// <summary>It was paused before and this program started it again: paused once more, somebody means it.</summary>
    public bool Resumed { get; set; }
    /// <summary>«Print directly to the printer»: its jobs never stay in the queue.</summary>
    public bool Direct { get; set; }
    public bool Paused { get; set; }
    public bool Offline { get; set; }
    public bool PaperOut { get; set; }
    public bool Error { get; set; }
    /// <summary>Jobs still to print, and how long the oldest has waited.</summary>
    public int Waiting { get; set; }
    public double OldestMinutes { get; set; }

    public bool Raw => Name.StartsWith("Dayman Raw (", StringComparison.Ordinal);

    /// <summary>Never prints on paper here: PDF, fax, OneNote, a remote-control program's printer.</summary>
    public bool Virtual => (OtherPc == null && QueueFilter.Skip(Name, Port, Driver)?.StartsWith("no paper", StringComparison.Ordinal) == true)
        || Virtuals.Any(v => Name.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0 || Driver.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0)
        || Redirected;

    /// <summary>The printer of the PC in front of the user, over Remote Desktop.</summary>
    public bool Redirected => QueueFilter.Redirected(Name, Port, Driver);

    static readonly string[] Virtuals = { "PDF", "AnyDesk", "TeamViewer", "RustDesk", "Remote Desktop", "OneNote", "Fax", "Image Writer", "Document Writer" };
    /// <summary>A real printer of this PC.</summary>
    public bool Real => OtherPc == null && !Virtual && !Raw;
}

/// <summary>What the PC looks like. Unknown (a probe that failed or took too long) is null or empty: it gives no finding.</summary>
public sealed class PcFacts
{
    public Version? Windows { get; set; }
    public int ServicePack { get; set; }
    public bool SMode { get; set; }
    public bool? Admin { get; set; }
    /// <summary>The till is signed in with this account, which is no administrator: ours was started with somebody else's password.</summary>
    public string? OtherAccount { get; set; }
    /// <summary>The .NET Framework Release number (528040 = 4.8).</summary>
    public int? NetRelease { get; set; }
    public long? FreeMb { get; set; }

    /// <summary>The program was installed on this PC (its file must be there).</summary>
    public bool Installed { get; set; }
    public bool? ExeFound { get; set; }
    /// <summary>Why Windows refused to write or run our file, when it looks like an antivirus (English).</summary>
    public string? Blocked { get; set; }
    public List<string> Antivirus { get; set; } = new();
    /// <summary>The scheduled tasks that are missing or disabled.</summary>
    public List<string> BadTasks { get; set; } = new();
    /// <summary>Programs that undo every change at a restart (Deep Freeze and the like).</summary>
    public List<string> Freezers { get; set; } = new();
    /// <summary>Our settings are older than the last start of Windows: whatever freezes the PC, it kept them.</summary>
    public bool SurvivedRestart { get; set; }

    public bool? ServerOk { get; set; }
    /// <summary>The server's own answer when it was reached (0: not reached).</summary>
    public int ServerStatus { get; set; }
    public bool? NetworkUp { get; set; }
    /// <summary>Microsoft's connection test: true the open internet, false nothing answered.</summary>
    public bool? Internet { get; set; }
    /// <summary>Something else answered that test: the login page of a hotel, mall or guest network.</summary>
    public bool LoginPage { get; set; }
    public bool? DnsOk { get; set; }
    /// <summary>An address on the internet answers without DNS.</summary>
    public bool? RawInternet { get; set; }
    public string? Proxy { get; set; }
    /// <summary>What Windows said about the server's certificate: "", "root", "other" (someone else's certificate), "time" or "failed".</summary>
    public string Tls { get; set; } = "";
    /// <summary>Who issued the certificate we were shown (an antivirus or a company, when it is not ours).</summary>
    public string? TlsIssuer { get; set; }
    public List<string> MissingRoots { get; set; } = new();
    public DateTimeOffset PcNow { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>The server's clock (the Date of its answer), when it was read.</summary>
    public DateTimeOffset? ServerNow { get; set; }
    public DateTime? Build { get; set; }

    /// <summary>"running", "stopped", "disabled" or "missing".</summary>
    public string? Spooler { get; set; }
    /// <summary>Null: the list could not be read.</summary>
    public List<PrinterFact>? Printers { get; set; }
    /// <summary>This PC is meant to listen to the Windows queue only: a DAYMAN port or a raw queue is an old Desk's leftover.</summary>
    public bool Listening { get; set; }
    /// <summary>Desk waits for a receipt and none came through Windows.</summary>
    public bool NoPaper { get; set; }
    /// <summary>Programs of this PC seen talking to a printer's network port (9100 to 9109).</summary>
    public List<string> NetworkPrinting { get; set; } = new();
    /// <summary>Receipt printers registered for OPOS programs.</summary>
    public List<string> Opos { get; set; } = new();
    /// <summary>"COM3|pos.exe": a program that holds a serial port open.</summary>
    public List<string> Serial { get; set; } = new();
    /// <summary>The shop's receipts are pictures, and why reading pictures does not work.</summary>
    public bool PrintsPictures { get; set; }
    public string? OcrFailure { get; set; }
    /// <summary>The POS sends the kitchen ticket behind the receipt in the same job: no slip can stand behind the receipt.</summary>
    public bool KitchenBehind { get; set; }
    /// <summary>The owner said twice that no paper with the QR came out.</summary>
    public bool SlipFailed { get; set; }
    /// <summary>Receipts in a row whose two numbers were not certain.</summary>
    public int Unread { get; set; }
    /// <summary>Papers that came during the setup and say that they are no sale (a pre-bill, a kitchen order), when no sale came.</summary>
    public int NotSales { get; set; }

    /// <summary>The probes that did not answer in time.</summary>
    public List<string> TimedOut { get; set; } = new();
}

/// <summary>The PC the doctor works on (App/DoctorFacts.cs; a made-up one in the tests).</summary>
public interface IDoctorPc
{
    PcFacts Collect();
    /// <summary>Repairs one finding. True when Windows accepted it; the next Collect says whether it helped.</summary>
    bool Fix(string id, PcFacts facts);
}

/// <summary>
/// Desk 3: why a till does not work, in the order of what blocks what: at most one finding per area, so the first problem
/// is the real cause and not its symptoms. It decides on facts only; DoctorFacts reads them and does the repairs.
/// </summary>
public static class Doctor
{
    // The ids the server has a text for (docs/desk-api.md v1.6). Several causes may share one: the title, the next step and
    // the English detail tell them apart.
    public const string WindowsOld = "windows_old", WindowsS = "windows_s_mode", NoAdmin = "no_admin", DiskFull = "disk_full", Antivirus = "antivirus",
        NoInternet = "no_internet", LoginPage = "captive_portal", DnsBroken = "dns", ProxyNeeded = "proxy", Tls = "tls", ServerDown = "server_down",
        ClockWrong = "clock_wrong", SpoolerOff = "spooler_off", TwoDesks = "two_desks", NoPrinter = "no_printer", PrinterShared = "printer_shared",
        PrinterDirect = "printer_direct", PrinterOffline = "printer_offline", PrinterError = "printer_error", QueueStuck = "queue_stuck",
        PosBypasses = "pos_bypasses_windows", OcrBroken = "ocr_broken", Unreadable = "unreadable_receipts", QrNotPrinted = "qr_not_printed",
        ResetOnRestart = "reset_on_restart";
    // Without a text there: the server says «تواصل معنا» for the first two; NoPaper stays on the till and in a report to us
    // (the setup's stage tells the owner already that we wait for a receipt).
    public const string NetMissing = "net_missing", TasksMissing = "tasks_missing", NoPaper = "no_paper";

    /// <summary>The heartbeat carries at most this many problem ids.</summary>
    public const int MaxIds = 12;
    /// <summary>So many uncertain receipts in a row are no accident: the owner shows the rows once.</summary>
    public const int UnreadLimit = 3;
    /// <summary>The program corrects a smaller clock error by itself (the server's time); a bigger one breaks HTTPS.</summary>
    public static readonly TimeSpan ClockLimit = TimeSpan.FromHours(24);

    /// <summary>Looks, repairs what it can, looks again. A repair is tried once.</summary>
    public static List<Finding> Run(IDoctorPc pc, bool repair = true)
    {
        var facts = pc.Collect();
        var found = Examine(facts);
        var tried = new List<Finding>();
        for (int round = 0; repair && round < 3; round++)
        {
            var todo = found.Where(x => x.Problem && x.WhenFixed != null && tried.All(t => t.Id != x.Id)).ToList();
            if (todo.Count == 0) break;
            tried.AddRange(todo);
            bool any = false;
            foreach (var x in todo) any |= pc.Fix(x.Id, facts);
            if (!any) continue;
            facts = pc.Collect();
            found = Examine(facts);
        }
        var done = tried.Where(t => found.All(x => x.Id != t.Id)).Select(t => new Finding(t.Id, FindingState.Fixed, t.WhenFixed!, "", t.Detail));
        return found.Where(x => x.Problem).Concat(done).Concat(found.Where(x => !x.Problem)).ToList();
    }

    /// <summary>The first real cause, or null when nothing is wrong.</summary>
    public static Finding? First(IEnumerable<Finding> findings) => findings.FirstOrDefault(x => x.Problem);

    /// <summary>What the heartbeat tells the server.</summary>
    public static List<string> Ids(IEnumerable<Finding> findings) =>
        findings.Where(x => x.Problem && x.Id != NoPaper).Select(x => x.Id).Distinct().Take(MaxIds).ToList();

    /// <summary>The finding explains why nothing comes out of the printer.</summary>
    public static bool OfPrinter(string id) => id is SpoolerOff or PrinterDirect or PrinterOffline or PrinterError or QueueStuck;

    /// <summary>A till that was busy before and is quiet now: no paper for more than a day while the PC has been on for hours.</summary>
    public static bool QuietTooLong(DateTimeOffset? lastPaper, DateTimeOffset now, DateTimeOffset startedAt) =>
        lastPaper is { } last && now - last >= TimeSpan.FromHours(26) && now - startedAt >= TimeSpan.FromHours(4);

    public static List<Finding> Examine(PcFacts f)
    {
        var list = new List<Finding>();
        void Area(string id, string ok, Finding? problem) => list.Add(problem ?? new Finding(id, FindingState.Ok, ok));

        Area("windows", "Windows مناسب", Windows(f));
        Area("program", "برنامج الحماية لا يمنعنا", Program(f));
        Area("internet", "الاتصال بدايماً يعمل", Internet(f));
        var queue = Queue(f);
        var pos = f.NoPaper ? Pos(f) : null;
        var printers = queue == null ? Printers(f) : null;
        if (queue != null) list.Add(queue);
        // A POS seen printing past Windows is the cause; that Windows has no printer is then only its symptom.
        if (pos != null) list.Add(pos);
        if (printers != null && !(pos != null && (printers.Id is NoPrinter or PrinterShared))) list.Add(printers);
        if (queue == null && pos == null && printers == null)
            Area("printers", "الطابعات جاهزة", f.NoPaper ? Nothing(f) : f.KitchenBehind
                ? P(QrNotPrinted, "يخرج طلب المطبخ مع الفاتورة في ورقة واحدة وبعدها، فلا مكان لورقة QR", "من إعدادات الطباعة في برنامج الكاشير اجعل طلب المطبخ يُطبع قبل الفاتورة، أو وحده، أو على طابعة أخرى.", "kitchen ticket behind the receipt in one job")
                : !f.SlipFailed ? null
                : P(QrNotPrinted, "ورقة كود QR لا تخرج من الطابعة", "انسخ التقرير وأرسله لنا: نضبط طباعتها على طابعتك. تطبع الفواتير كالمعتاد.", "both ways of printing the slip refused by the owner"));
        Area("reading", "قراءة الفواتير جاهزة", f.PrintsPictures && f.OcrFailure != null
            ? P(OcrBroken, "قراءة الفواتير المصوّرة لا تعمل على هذا الجهاز", "أعد تشغيل الجهاز. إن بقيت المشكلة فأرسل لنا التقرير.", f.OcrFailure)
            : f.Unread >= UnreadLimit ? P(Unreadable, "تصل الفواتير، لكن شكلها جديد على دايماً ديسك", "اضغط «حدّد السطرين» واختر سطر المجموع وسطر رقم الفاتورة. مرة واحدة فقط.",
                $"{f.Unread} receipts in a row not certain")
            : f.NotSales >= UnreadLimit ? P(Unreadable, "وصلت أوراق، ولا واحدة منها فاتورة بيع نهائية", "اطبع فاتورة الزبون بعد الدفع. إن كانت هذه هي فانسخ التقرير وأرسله لنا.",
                $"{f.NotSales} papers, none a sale") : null);
        Area("restart", "يعمل مع تشغيل الجهاز", Restart(f));
        return list;
    }

    static Finding P(string id, string title, string next, string detail = "", string? whenFixed = null) =>
        new(id, FindingState.Problem, title, next, detail, whenFixed);

    static Finding? Windows(PcFacts f)
    {
        var v = f.Windows;
        if (v != null && (v < new Version(6, 1) || (v.Major == 6 && v.Minor == 1 && f.ServicePack < 1) || (v.Major == 6 && v.Minor == 2)))
            return P(WindowsOld, "إصدار Windows على هذا الجهاز قديم", "حدّث Windows إلى إصدار أحدث (Windows 7 SP1 أو 8.1 أو 10 أو 11)، ثم شغّل ملف التثبيت مرة أخرى.",
                $"windows {v} sp{f.ServicePack}");
        if (f.SMode)
            return P(WindowsS, "Windows على هذا الجهاز بوضع S الذي يمنع البرامج", "افتح Settings ← System ← Activation واختر الخروج من وضع S (Switch out of S mode)، ثم شغّل ملف التثبيت.", "s mode");
        if (f.NetRelease is int r && r < 528040)
            return P(NetMissing, "ينقص هذا الجهاز ‎.NET Framework 4.8", "شغّل ملف التثبيت DaymanDeskSetup مرة أخرى والجهاز متصل بالإنترنت، فيثبّته وحده.", $"net release {r}");
        if (f.Admin == false)
            return P(NoAdmin, "البرنامج يعمل بلا صلاحيات المدير", "أغلق البرنامج، ثم افتحه ووافق على رسالة Windows (نعم). إن طُلبت كلمة مرور فاطلبها ممن جهّز الجهاز.", "not elevated");
        if (f.FreeMb is long mb && mb < 300)
            return P(DiskFull, "القرص C ممتلئ", "احذف ملفات لا تحتاجها أو أفرغ سلة المحذوفات، ثم أعد الفحص.", $"free {mb} MB");
        return null;
    }

    static Finding? Program(PcFacts f)
    {
        if (f.Blocked == null && !(f.Installed && f.ExeFound == false)) return null;
        string name = Names(f.Antivirus.Where(a => !Defender(a)).DefaultIfEmpty(f.Antivirus.FirstOrDefault()));
        return P(Antivirus, name.Length > 0 ? $"برنامج الحماية {name} يمنع دايماً ديسك" : "برنامج الحماية يمنع دايماً ديسك",
            $@"افتح {(name.Length > 0 ? name : "برنامج الحماية")} وأضف المجلد C:\Program Files\DaymanDesk إلى الاستثناءات (Exclusions)، ثم شغّل ملف التثبيت مرة أخرى.",
            $"{(f.Blocked ?? "installed exe is gone")}; av: {(f.Antivirus.Count > 0 ? string.Join(", ", f.Antivirus) : "unknown")}");
    }

    static bool Defender(string name) => name.IndexOf("Defender", StringComparison.OrdinalIgnoreCase) >= 0;

    static Finding? Internet(PcFacts f)
    {
        var clock = Clock(f);
        if (f.ServerOk == true) return clock; // connected: nothing else matters, but such a clock spoils every date
        if (f.ServerOk == null) return clock;
        if (f.NetworkUp == false)
            return P(NoInternet, "الجهاز غير متصل بالشبكة", "صِل كابل الإنترنت أو اختر شبكة Wi-Fi من أيقونة الشبكة بجانب الساعة.", "no network adapter with a gateway");
        if (clock != null) return clock;
        if (f.LoginPage)
            return P(LoginPage, "الشبكة تطلب تسجيل الدخول", "افتح المتصفح على هذا الجهاز وسجّل الدخول في صفحة الشبكة التي تظهر.", "connection test answered by another page");
        if (f.Internet == false)
        {
            if (!string.IsNullOrEmpty(f.Proxy)) return Proxy(f);
            if (f.RawInternet == true) return Dns("internet answers by address only");
            return P(NoInternet, "الإنترنت مقطوع عن هذا الجهاز", "أطفئ الراوتر نصف دقيقة ثم شغّله، وتأكد أن الإنترنت يعمل على جهاز آخر.", "connection test: no answer");
        }
        if (f.DnsOk == false) return Dns("server name not resolved, internet works");
        if (f.MissingRoots.Count > 0 && f.Tls == "root") // our own certificate was shown, and Windows does not know who signed it
            return P(Tls, "تنقص هذا الجهاز شهادات الاتصال الآمن", "شغّل ملف التثبيت DaymanDeskSetup مرة أخرى، فيضيفها وحده.",
                "missing: " + string.Join(", ", f.MissingRoots), "أضفنا شهادات الاتصال الآمن الناقصة");
        if (f.Tls is "other" or "root")
        {
            string who = f.TlsIssuer ?? "";
            return P(Tls, who.Length > 0 ? $"«{who}» يعترض الاتصال الآمن بخادم دايماً" : "برنامج أو شبكة تعترض الاتصال الآمن بخادم دايماً",
                "أضف الموقع daymanjo.com إلى المواقع المستثناة من فحص HTTPS في برنامج الحماية أو عند مسؤول الشبكة.", $"certificate from: {(who.Length > 0 ? who : "unknown")}");
        }
        if (f.ServerStatus >= 500)
            return P(ServerDown, "خادم دايماً متوقف مؤقتاً", "لا تفعل شيئاً: تطبع الفواتير كالمعتاد، ويعود الاتصال وحده.", $"server answered {f.ServerStatus}");
        if (!string.IsNullOrEmpty(f.Proxy)) return Proxy(f);
        return P(ServerDown, "الإنترنت يعمل، لكن خادم دايماً لا يُفتح من هذه الشبكة", "افتح daymanjo.com من هاتفك بلا Wi-Fi. إن فتح فاطلب من مسؤول الشبكة السماح به، وإن لم يفتح فانتظر قليلاً.",
            $"server not reached, tls {(f.Tls.Length > 0 ? f.Tls : "-")}");
    }

    static Finding Dns(string detail) =>
        P(DnsBroken, "الشبكة لا تجد عناوين المواقع (DNS)", "أطفئ الراوتر نصف دقيقة ثم شغّله. إن بقيت المشكلة فاطلب من مزود الإنترنت إصلاح DNS.", detail);

    static Finding Proxy(PcFacts f) =>
        P(ProxyNeeded, "هذا الجهاز يدخل الإنترنت عبر خادم وسيط (Proxy)", "اطلب من مسؤول الشبكة السماح لهذا الجهاز بالاتصال المباشر بالموقع daymanjo.com.", "proxy set in windows");

    static Finding? Clock(PcFacts f)
    {
        bool wrong = f.ServerNow is { } server ? (f.PcNow - server).Duration() > ClockLimit : DeskAgent.WrongClock(f.PcNow, f.Build) != null;
        if (!wrong) return null;
        string day = f.PcNow.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        return P(ClockWrong, $"تاريخ الجهاز خاطئ ({day})", "اضغط بزر الفأرة الأيمن على الساعة ← Adjust date/time، وصحّح التاريخ والساعة.",
            f.ServerNow is { } s ? $"pc clock off by {(f.PcNow - s).TotalHours:0} h" : "pc clock before the build day", "صحّحنا تاريخ الجهاز وساعته");
    }

    /// <summary>What stops the Windows queue itself. Desk repairs all but a missing service.</summary>
    static Finding? Queue(PcFacts f)
    {
        if (f.Spooler is "stopped" or "disabled")
            return P(SpoolerOff, "خدمة الطباعة في Windows متوقفة", "أعد تشغيل الجهاز، ثم أعد الفحص.", "spooler " + f.Spooler, "شغّلنا خدمة الطباعة في Windows");
        if (f.Spooler == "missing")
            return P(SpoolerOff, "خدمة الطباعة محذوفة من Windows", "يحتاج Windows على هذا الجهاز إلى إصلاح: أرسل لنا التقرير.", "no spooler service");
        if (f.Printers is not { } all) return null;
        if (f.Listening)
        {
            var old = all.Where(p => p.OtherPc == null && (DeskConfig.IsDaymanPort(p.Port) || p.Raw)).ToList();
            var stuck = old.Where(p => !p.Raw && !all.Any(r => r.Raw && !DeskConfig.IsDaymanPort(r.Port) && r.Name.StartsWith($"Dayman Raw ({p.Name})", StringComparison.Ordinal))).ToList();
            if (stuck.Count > 0) // its own port is known to nobody
                return P(TwoDesks, $"الطابعة «{stuck[0].Name}» موجّهة إلى نسخة قديمة من دايماً ديسك",
                    $"افتح خصائص الطابعة «{stuck[0].Name}» ← Ports واختر منفذها الحقيقي (USB أو عنوان الطابعة).", $"{stuck.Count} on a dayman port, original unknown");
            if (old.Count > 0)
                return P(TwoDesks, "بقايا نسخة قديمة من دايماً ديسك على الطابعات", "أعد تشغيل الجهاز، ثم أعد الفحص.", $"{old.Count} old queues or ports", "أزلنا بقايا النسخة القديمة من دايماً ديسك");
        }
        // Only once the program listens: its watcher then changes it itself, and remembers how it was.
        var direct = f.Listening ? all.Where(p => p.Real && p.Direct).ToList() : new List<PrinterFact>();
        if (direct.Count > 0)
            return P(PrinterDirect, $"الطابعة «{direct[0].Name}» مضبوطة على الطباعة المباشرة", $"افتح خصائص الطابعة «{direct[0].Name}» ← Advanced واختر Spool print documents.",
                $"{direct.Count} printer(s) print directly", $"غيّرنا «{direct[0].Name}» من الطباعة المباشرة إلى طابور Windows");
        // The receipt printer only: the shop may keep another one paused, and this one too after we started it once.
        var paused = Ours(all).Where(p => p.Paused).OrderBy(p => p.Resumed).ToList();
        if (paused.Count > 0)
            return P(PrinterError, $"الطابعة «{paused[0].Name}» موقوفة مؤقتاً", $"افتح نافذة الطابعة «{paused[0].Name}» وألغِ Pause Printing.",
                $"{paused.Count} paused", paused.All(p => p.Resumed) ? null : $"أعدنا تشغيل الطابعة «{paused[0].Name}» بعد أن كانت موقوفة");
        return null;
    }

    /// <summary>The printers that matter here: the ones that printed receipts, else the default one and those with waiting jobs.</summary>
    public static List<PrinterFact> Ours(IEnumerable<PrinterFact> all)
    {
        var real = all.Where(p => p.Real).ToList();
        return real.Any(p => p.Used) ? real.Where(p => p.Used).ToList() : real.Where(p => p.Default || p.Waiting > 0 || real.Count == 1).ToList();
    }

    static Finding? Printers(PcFacts f)
    {
        if (f.Printers is not { } all) return null;
        var real = all.Where(p => p.Real).ToList();
        var other = all.FirstOrDefault(p => p.OtherPc != null);
        // A printer of another PC: its jobs wait in the queue there, so Desk belongs there.
        if (other != null && (real.Count == 0 || (f.NoPaper && other.Default)))
            return P(PrinterShared, $"الطابعة موصولة بجهاز آخر اسمه «{other.OtherPc}»", $"نزّل ملف تثبيت جديداً من لوحة التحكم وشغّله على الجهاز «{other.OtherPc}»، ثم أزل دايماً ديسك من هذا الجهاز.", "printer shared by another pc");
        // Remote Desktop: the printer stands at the PC in front of him, and every job goes through a queue there.
        if (all.FirstOrDefault(p => p.Redirected) is { } far && (real.Count == 0 || (f.NoPaper && far.Default)))
            return P(PrinterShared, "الطابعة موصولة بالجهاز الذي أمامك، وأنت تعمل على جهاز بعيد (Remote Desktop)",
                "نزّل ملف تثبيت جديداً من لوحة التحكم وشغّله على الجهاز الموصولة به الطابعة نفسها، خارج نافذة الاتصال البعيد، ثم أزل دايماً ديسك من الجهاز البعيد.", "printer redirected by remote desktop");
        if (real.Count == 0)
            return all.Any(p => p.Virtual)
                ? P(NoPrinter, "لا توجد طابعة فواتير على هذا الجهاز", "الموجود يحفظ ملفات فقط (مثل PDF). ثبّت طابعة الفواتير في Windows وجرّب ورقة منها، ثم أعد الفحص.", $"{all.Count} virtual printers only")
                : P(NoPrinter, "لا توجد أي طابعة في Windows", "ثبّت طابعة الفواتير في Windows وجرّب ورقة منها، ثم أعد الفحص.", "no printers");
        var ours = Ours(all);
        if (ours.FirstOrDefault(p => QueueFilter.Pool(p.Port)) is { } pool)
            return P(PrinterError, $"الطابعة «{pool.Name}» موزّعة على أكثر من منفذ، فقد تخرج ورقة QR من طابعة أخرى", $"افتح خصائص الطابعة «{pool.Name}» ← Ports، وألغِ Enable printer pooling، ثم اختر منفذ طابعة الفواتير وحده.", "printer pooling: no slips on it");
        if (ours.FirstOrDefault(p => p.PaperOut) is { } empty)
            return P(PrinterError, $"لا ورق في الطابعة «{empty.Name}»", "ضع لفّة ورق وأغلق الغطاء جيداً.", "paper out");
        if (ours.FirstOrDefault(p => p.Offline) is { } off)
            return P(PrinterOffline, $"الطابعة «{off.Name}» غير متصلة", "شغّل الطابعة وتأكد من كابلها، ثم أعد الفحص.", $"offline, {off.Waiting} waiting");
        if (ours.FirstOrDefault(p => p.Error) is { } bad)
            return P(PrinterError, $"الطابعة «{bad.Name}» فيها عطل", "أطفئ الطابعة ثم شغّلها، وتأكد أن الورق غير عالق وأن الغطاء مغلق.", $"error state, {bad.Waiting} waiting");
        if (ours.FirstOrDefault(p => p.Waiting > 0 && p.OldestMinutes >= 2) is { } stuck)
            return P(QueueStuck, $"أوراق عالقة في طابور الطابعة «{stuck.Name}»", $"أطفئ الطابعة ثم شغّلها. إن لم تطبع فافتح نافذة «{stuck.Name}» واحذف أول ورقة عالقة.",
                $"{stuck.Waiting} waiting, oldest {stuck.OldestMinutes:0} min");
        return null;
    }

    /// <summary>The POS prints past Windows, with proof of how.</summary>
    static Finding? Pos(PcFacts f)
    {
        string choose = Target(f) is { } printer
            ? $"واختر «{printer}» كطابعة Windows، ثم اطبع فاتورة."
            : "واختر طابعة Windows. إن لم تكن الطابعة في Windows فثبّتها أولاً.";
        if (f.NetworkPrinting.Count > 0)
            return P(PosBypasses, $"البرنامج «{f.NetworkPrinting[0]}» يطبع على عنوان الطابعة في الشبكة، لا عبر Windows",
                $"افتح إعدادات الطباعة في «{f.NetworkPrinting[0]}» {choose} إن كان لا يقبل طابعات Windows ففعّل «وضع الشبكة» من «تفاصيل».", "network printing by: " + string.Join(", ", f.NetworkPrinting));
        // A serial port is only proof when a program holds it and no receipt comes; OPOS programs hold one too.
        var serial = f.Serial.Select(s => s.Split('|')).FirstOrDefault(s => s.Length == 2);
        if (f.Opos.Count > 0)
            return P(PosBypasses, serial != null ? $"البرنامج «{serial[1]}» يطبع بطريقة OPOS، لا عبر Windows" : "برنامج الكاشير يطبع بطريقة OPOS، لا عبر Windows",
                $"افتح إعدادات الطباعة في برنامج الكاشير، وغيّر نوع الطابعة من OPOS إلى Windows {choose}", $"opos printers: {f.Opos.Count}{(serial != null ? ", " + serial[0] + " held" : "")}");
        if (serial != null)
            return P(PosBypasses, $"البرنامج «{serial[1]}» يطبع على المنفذ {serial[0]} مباشرة، لا عبر Windows",
                $"افتح إعدادات الطباعة في «{serial[1]}» {choose}", "serial: " + string.Join(", ", f.Serial));
        return null;
    }

    static Finding Nothing(PcFacts f) =>
        P(NoPaper, "لم تصل أي فاتورة إلى Windows", Target(f) is { } printer
            ? $"افتح إعدادات الطباعة في برنامج الكاشير واختر الطابعة «{printer}»، ثم اطبع فاتورة." + Tablet
            : "افتح إعدادات الطباعة في برنامج الكاشير واختر طابعة الفواتير من طابعات Windows، ثم اطبع فاتورة." + Tablet, "no job seen in any queue");

    const string Tablet = " إن كان الكاشير تابلت أو هاتفاً ففعّل «وضع الشبكة» من «تفاصيل».";

    /// <summary>The printer the POS should print on: the one that printed receipts, the default one, or the only one.</summary>
    static string? Target(PcFacts f)
    {
        var real = f.Printers?.Where(p => p.Real).ToList() ?? new List<PrinterFact>();
        return (real.FirstOrDefault(p => p.Used) ?? real.FirstOrDefault(p => p.Default) ?? (real.Count == 1 ? real[0] : null))?.Name;
    }

    static Finding? Restart(PcFacts f)
    {
        if (f.OtherAccount != null)
            return P(NoAdmin, $"حساب Windows «{f.OtherAccount}» ليس مديراً، فلن يبدأ دايماً ديسك بعد إعادة تشغيل الجهاز",
                $"افتح Settings ← Accounts ← Other users، واختر «{f.OtherAccount}» ثم Change account type ← Administrator، وأعد تشغيل الجهاز.", "the till's account is not an administrator");
        if (f.Installed && f.BadTasks.Count > 0)
            return P(TasksMissing, "لن يعمل دايماً ديسك وحده مع تشغيل الجهاز", "شغّل ملف التثبيت DaymanDeskSetup مرة أخرى.", "tasks: " + string.Join(", ", f.BadTasks),
                "أعدنا تشغيل دايماً ديسك التلقائي مع الجهاز");
        if (f.Freezers.Count > 0 && !f.SurvivedRestart)
            return P(ResetOnRestart, $"البرنامج «{f.Freezers[0]}» يمسح كل جديد عند إعادة تشغيل الجهاز",
                $"أوقف الحماية في «{f.Freezers[0]}»، ثم نزّل ملف تثبيت جديداً من لوحة التحكم وشغّله، ثم أعد الحماية. إن لم تعرف كلمة مروره فاسأل من جهّز الجهاز.", "freezer: " + string.Join(", ", f.Freezers));
        return null;
    }

    static string Names(IEnumerable<string?> names) => string.Join(" و", names.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct());

    /// <summary>«نسخ التقرير»: what the owner sends us. No receipt, code, token, phone or address in it.</summary>
    public static string Report(IEnumerable<Finding> findings, string version, string windows, string? shop, string? stage, DateTimeOffset at, string? install = null)
    {
        var sb = new StringBuilder("تقرير دايماً ديسك\n");
        sb.Append("المحل: ").Append(string.IsNullOrEmpty(shop) ? "غير مربوط" : shop).Append('\n');
        sb.Append($"v{version} | {windows} | {stage ?? "-"} | {at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\n");
        if (install != null) sb.Append("install refused: ").Append(install).Append('\n');
        foreach (var x in findings)
        {
            if (x.State == FindingState.Ok) continue;
            sb.Append(x.Problem ? "✗ " : "✓ ").Append(x.Title).Append("\n   ").Append(x.Id);
            if (x.Detail.Length > 0) sb.Append(": ").Append(x.Detail);
            sb.Append('\n');
        }
        var ok = findings.Where(x => x.State == FindingState.Ok).Select(x => x.Id).ToList();
        if (ok.Count > 0) sb.Append("ok: ").Append(string.Join(", ", ok)).Append('\n');
        return sb.ToString();
    }
}
