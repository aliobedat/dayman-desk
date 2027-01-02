using System.Text.Json;
using System.Text.Json.Serialization;

namespace DaymanDesk.Core;

/// <summary>
/// One intercepted printer (WO-89). A Windows route: the POS printer queue is moved to DAYMAN_&lt;ListenPort&gt;
/// (127.0.0.1:ListenPort) and a hidden raw queue keeps its original port. The network-mode route (Lan) has no
/// Windows printer: it listens on the LAN and proxies to DirectHost:DirectPort.
/// </summary>
public sealed class PrinterRoute
{
    public string? PrinterName { get; set; }
    public string? OriginalPort { get; set; }
    public string? OriginalDriver { get; set; }
    public string? RawQueueName { get; set; }
    public int ListenPort { get; set; } = DeskConfig.ListenPort;
    /// <summary>The original port is a Standard TCP/IP (RAW) port: the forwarder sends straight to this printer.</summary>
    public string? DirectHost { get; set; }
    public int DirectPort { get; set; }
    /// <summary>The network-mode route (built from DeskConfig.Network, never stored in Printers).</summary>
    [JsonIgnore] public bool Lan { get; set; }

    [JsonIgnore] public string TcpPortName => DeskConfig.PortNameFor(ListenPort);
    /// <summary>The listener key: the printer name, or "\\network" (a backslash is never in a Windows printer name).</summary>
    [JsonIgnore] public string Id => Lan ? "\\network" : PrinterName ?? "";
}

/// <summary>«وضع الشبكة» (WO-89): POS devices without Windows print to this PC, which forwards to the real printer.</summary>
public sealed class NetworkSettings
{
    public bool Enabled { get; set; }
    public int ListenPort { get; set; } = DeskConfig.ListenPort;
    public string? PrinterHost { get; set; }
    public int PrinterPort { get; set; } = DeskConfig.ListenPort;
    /// <summary>WO-135: this PC's IPv4 when «حفظ وضع الشبكة» was pressed: the address typed in the cashier devices.</summary>
    public string? PcAddress { get; set; }

    /// <summary>WO-135: "old|new" when network mode is on and this PC no longer has the saved address; else null.</summary>
    public string? AddressMoved(IReadOnlyList<string> current) =>
        Enabled && !string.IsNullOrEmpty(PcAddress) && current.Count > 0 && !current.Contains(PcAddress!) ? PcAddress + "|" + current[0] : null;

    public PrinterRoute? Route() => Enabled && !string.IsNullOrEmpty(PrinterHost)
        ? new PrinterRoute { Lan = true, ListenPort = ListenPort, DirectHost = PrinterHost, DirectPort = PrinterPort }
        : null;
}

/// <summary>WO-90: one pre-issued code and when this program stops printing it (before the server's 30 days run out).</summary>
public sealed class PoolCode
{
    public string Code { get; set; } = "";
    public DateTimeOffset Until { get; set; }
}

/// <summary>Desk 3: a printer whose Windows settings the program changed to read its queue, and how they were before.</summary>
public sealed class ListenedPrinter
{
    public string Name { get; set; } = "";
    /// <summary>«Keep printed documents» was already on: its finished jobs are the shop's, never removed.</summary>
    public bool KeptJobs { get; set; }
    /// <summary>«Print directly to the printer» was on.</summary>
    public bool Direct { get; set; }
    /// <summary>«Enable advanced printing features» was off, and the program switched it on (see DeskConfig.KeepsText).</summary>
    public bool RawOnly { get; set; }
}

/// <summary>Desk 3: a shop this PC belonged to, while receipts of its customers still wait here to be sent.</summary>
public sealed class FormerShop
{
    /// <summary>The mark of its receipts in the queue (DeskAgent.OwnerOf).</summary>
    public string Owner { get; set; } = "";
    /// <summary>Its device token, sealed as the current one is; null when the server refused it: they wait until this very shop pairs again.</summary>
    public string? Token { get; set; }
    /// <summary>Its claim address, the one thing that names a shop for sure (two may have the same name).</summary>
    public string? ClaimBase { get; set; }
    public string? Shop { get; set; }
}

public sealed class DeskConfig
{
    public const int ListenPort = 9100;
    public static string PortNameFor(int port) => "DAYMAN_" + port;
    public static bool IsDaymanPort(string? port) => port != null && port.StartsWith("DAYMAN_", StringComparison.Ordinal);

    // Printer interception (WO-89: one route per receipt printer)
    public List<PrinterRoute> Printers { get; set; } = new();
    public NetworkSettings Network { get; set; } = new();
    // v1.0 single-printer fields: read once into Printers, then written as a mirror of Printers[0] so that a v1.0
    // watchdog left installed by a failed update still restores the first printer.
    public string? PrinterName { get; set; }
    public string? OriginalPort { get; set; }
    public string? OriginalDriver { get; set; }
    public string? RawQueueName { get; set; }
    /// <summary>True while the program should hold the POS printers on their DAYMAN_ ports.</summary>
    public bool Active { get; set; }

    // Desk 3: read the Windows print queue instead of standing on the printer's port. Off: the DAYMAN_ ports as before.
    public bool Listen { get; set; }
    /// <summary>The printers whose settings were changed for Listen; put back exactly, then removed from here.</summary>
    public List<ListenedPrinter> Listened { get; set; } = new();
    /// <summary>
    /// The printers whose papers the owner said are his receipts (in the setup, or added later). Only they are read, get slips and
    /// are spoken of to the server. Empty: the setup is not over, every printer's papers are shown to him and go nowhere.
    /// </summary>
    public List<string> ReceiptPrinters { get; set; } = new();
    /// <summary>
    /// The printers Windows had when the receipt printers were known. One that comes later may be the till's new printer: its papers are
    /// looked at, in memory only, until they are told apart (DeskAgent.FollowTheTill). Null: not noted yet.
    /// </summary>
    public List<string>? KnownPrinters { get; set; }

    /// <summary>
    /// Whether a printer's papers are read: the confirmed ones; every one while none is confirmed, or when none of them is in Windows any
    /// more; and one that is new on this PC. An office printer that was there stays as it was before Desk.
    /// </summary>
    public bool Reads(string printer, IReadOnlyList<string> now)
    {
        bool Has(IEnumerable<string> list, string n) => list.Contains(n, StringComparer.OrdinalIgnoreCase);
        return ReceiptPrinters.Count == 0 || Has(ReceiptPrinters, printer) || !ReceiptPrinters.Any(r => Has(now, r)) || KnownPrinters is { } known && !Has(known, printer);
    }
    /// <summary>"port|driver" of each printer we read or changed: Windows may give it another name.</summary>
    public Dictionary<string, string> PrinterPlaces { get; set; } = new();
    /// <summary>
    /// For a printer that came with «advanced printing features» off: its driver makes the printer's bytes before the queue, and
    /// the text is lost. True: switched on, a drawn job kept its text and printed, so it is switched on at every start. False: it
    /// did not help, or the POS sends its text itself: never touched again. Kept when the printers are put back.
    /// </summary>
    public Dictionary<string, bool> KeepsText { get; set; } = new();
    /// <summary>"printer|driver" -> true when the printer speaks ESC/POS, false when its slip is drawn through the driver.</summary>
    public Dictionary<string, bool> SpeaksEscPos { get; set; } = new();
    /// <summary>What SmartReader learned, per printer (by route in a shop on ports, where it only watches).</summary>
    public Dictionary<string, ReaderMemory> Memories { get; set; } = new();
    /// <summary>Per printer that gets pages from a browser: the shop's own letter shapes (OutlineReader).</summary>
    public Dictionary<string, OutlineMemory> Shapes { get; set; } = new();
    /// <summary>Shadow of a shop on ports: what SmartReader would have read against what was registered, one day's counts.</summary>
    public string? ShadowDay { get; set; }
    public int ShadowSame { get; set; }
    public int ShadowDifferent { get; set; }
    public int ShadowOnlyNew { get; set; }
    public int ShadowOnlyOld { get; set; }

    // Server
    public string ServerUrl { get; set; } = DeskApiClient.DefaultBaseUrl;
    /// <summary>The device token in memory. Never written as is when a protector is set (see ConfigStore).</summary>
    [JsonIgnore] public string? DeviceToken { get; set; }
    /// <summary>On disk: the plain token (v0 files, or no protector). Migrated to TokenProtected on load.</summary>
    [JsonPropertyName("deviceToken")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TokenPlain { get; set; }
    /// <summary>On disk: the token sealed with DPAPI (LocalMachine), base64.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TokenProtected { get; set; }
    /// <summary>Desk 3: shops this PC left with receipts unsent. They are sent with their own token, never with the current one.</summary>
    public List<FormerShop> FormerShops { get; set; } = new();
    public string? DeviceName { get; set; }
    public string? ShopName { get; set; }
    public bool QrEnabled { get; set; } = true;
    /// <summary>
    /// The owner's choice on this PC (Ali, 1 Jan 2027): a receipt below this amount prints no QR and is not registered. Never below
    /// DeskAgent.MinAmount, under which the server takes none.
    /// </summary>
    public decimal QrFrom { get; set; } = DeskAgent.MinAmount;
    /// <summary>The watch: papers are read and written down on this PC; nothing is registered, and no QR is printed.</summary>
    public bool Watching { get; set; }
    /// <summary>Once a day the cases and counts of this PC go to Dayman (POST /cases), nobody in them. Off until Ali says so; then the shop's own
    /// «ساعد في تحسين دايماً ديسك» still decides what the server keeps.</summary>
    public bool ShareCases { get; set; }
    public int CodeValidityDays { get; set; } = 2;

    // WO-90 pool (contract v1.2): codes the server reserved for this device (POST /codes), printed at once on the
    // next receipts and bound by /receipt afterwards; the shop's claim URL prefix; and the code printed per
    // invoice per local day ("yyyy-MM-dd|invoice" -> code, "" = refused by the server: no QR on a reprint).
    public List<PoolCode> CodePool { get; set; } = new();
    public string? ClaimBase { get; set; }
    public Dictionary<string, string> PrintedCodes { get; set; } = new();

    // WO-105: image receipts print a pool QR before the OCR. A kitchen ticket is an image too, so the picture's height
    // tells them apart, learned from the OCR's verdicts: the shortest receipt seen and the tallest image that was not
    // one (0 = none yet). WO-106: the QR is printed at once for a picture taller than 1.5x the second, or, before
    // any non-receipt was seen, at least 60% of the first.
    public int ImageReceiptMinHeight { get; set; }
    public int ImageOtherMaxHeight { get; set; }

    // WO-95 (contract v1.3): the signing key (base64 X|Y|D, sealed with DPAPI like the token), this device's number in
    // the shop, whether the server holds the key, and the next seq of a signed QR (never reused, kept across pairings).
    // PrintedCodes holds "r:" + token for an invoice that got a signed QR (a reprint prints the same QR).
    public string? SignKeyProtected { get; set; }
    public int? DeviceNumber { get; set; }
    public bool KeyRegistered { get; set; }
    public long NextSeq { get; set; } = 1;
    /// <summary>
    /// Desk 3: numbers below this are on disk as used, so a slip prints without waiting for the disk (0: none reserved). A
    /// program that stopped before it saved NextSeq starts here.
    /// </summary>
    public long SeqReserved { get; set; }

    /// <summary>
    /// WO-118: unbound pool codes whose slip printed but that will never be bound (not a receipt, unreadable, a dropped
    /// queue item). Sent with the next /codes call («void») so the server voids them; cleared once sent.
    /// </summary>
    public List<string> VoidCodes { get; set; } = new();

    /// <summary>WO-118: the server's clock minus this PC's (ms), from the last heartbeat; 0 before any.</summary>
    public long ClockOffsetMs { get; set; }

    // Learned from the shop's receipts
    public int? CodePage { get; set; }
    public int? CodeTable { get; set; }
    public string LastPrintKind { get; set; } = "unknown";
    public int SamplesSent { get; set; }

    // First-receipt confirmation (WO-86 item 1): the owner confirmed which lines hold the two fields.
    public bool FieldsConfirmed { get; set; }
    public LearnedField? LearnedInvoice { get; set; }
    public LearnedField? LearnedTotal { get; set; }
    /// <summary>WO-91: the OCR language of an image receipt the fields were confirmed on; another language asks again.</summary>
    public string? FieldsOcrLanguage { get; set; }

    /// <summary>
    /// WO-129: the last ReceiptExtractor.RecentInvoiceCount invoice numbers read confidently on this device, newest last.
    /// A numeric invoice number far from all of them is refused (a misread); cleared with the learned fields.
    /// </summary>
    public List<string> RecentInvoices { get; set; } = new();

    /// <summary>
    /// WO-138: the same memory per printer route (DeskAgent's printer name, "" for one printer), newest last: two tills
    /// with their own counters on two printers never judge each other's numbers. A route with none yet uses RecentInvoices
    /// (the confirmed invoice and the numbers read before WO-138).
    /// </summary>
    public Dictionary<string, List<string>> RecentInvoicesByPrinter { get; set; } = new();

    /// <summary>
    /// WO-91: «خروج» put every printer back on its own port (confirmed). The watchdog then has nothing to restore and
    /// starts no PowerShell; cleared before any printer is pointed at the program again.
    /// </summary>
    public bool RestoredAtExit { get; set; }

    /// <summary>
    /// WO-116b: the owner chose «خروج»: the watchdog does not start the program again (it does after a crash, or when
    /// Windows started without it). Cleared when the program points the printers at itself again.
    /// </summary>
    public bool OwnerExited { get; set; }

    // Update check (heartbeat latestVersion / downloadUrl); null when this build is current.
    public string? UpdateVersion { get; set; }
    public string? UpdateUrl { get; set; }
    // WO-96: the silent auto-update. One attempt per hour; a version that failed is skipped for 24 hours.
    public DateTimeOffset? UpdateLastAttempt { get; set; }
    public string? UpdateBadVersion { get; set; }
    public DateTimeOffset? UpdateBadUntil { get; set; }
    /// <summary>The version this program updated itself to (the status window says «تم التحديث إلى»).</summary>
    public string? UpdatedTo { get; set; }

    // Today's counters (local day) and the last problem, for the status window.
    public string? StatsDay { get; set; }
    public int TodayReceipts { get; set; }
    public int TodayRegistered { get; set; }
    public int TodayQr { get; set; }
    public int TodayNotRegistered { get; set; }
    /// <summary>Desk 3: today's receipts that got no QR, by reason (Missed). How right the QRs are is another number (TodayCorrected).</summary>
    public Dictionary<string, int> TodayMissed { get; set; } = new();
    /// <summary>Desk 3: receipts read as certain that the owner corrected: the wrong QRs we know of.</summary>
    public int TodayCorrected { get; set; }
    public string? LastProblem { get; set; }
    public string? LastProblemDetail { get; set; }
    public DateTimeOffset? LastProblemAt { get; set; }

    // Desk 3 (contract v1.6): how far the setup went (SetupSteps), what the doctor found wrong last (null: it never ran,
    // empty: all is well), and when the last paper of a sale was read.
    public string? SetupStage { get; set; }
    /// <summary>The setup began and the PC is not paired yet: its code ("" when none came), for a restart in between. Null: no setup is open.</summary>
    public string? SetupCode { get; set; }
    /// <summary>The code this PC was paired with (used, worth nothing now): the same setup file opened again asks no question.</summary>
    public string? PairedCode { get; set; }
    public List<string>? Doctor { get; set; }
    /// <summary>Windows' limits for correcting its own clock while the doctor has lifted them; null: they are as Windows has them.</summary>
    public Dictionary<string, int>? ClockLimits { get; set; }
    public DateTimeOffset? LastPaperAt { get; set; }
    /// <summary>The printers sales came through (the last three): the ones the doctor looks at.</summary>
    public List<string> SalePrinters { get; set; } = new();
    /// <summary>Printer -> true: its slip goes as ESC/POS bytes, false: drawn by its driver. Only where the owner said the usual way gave no paper.</summary>
    public Dictionary<string, bool> SlipWay { get; set; } = new();

    /// <summary>When the watchdog last asked Windows to start the program for its own user (null: it asked for another account's).</summary>
    public DateTimeOffset? TrayTriedAt { get; set; }
    // What the program found out by itself about this PC and its printers (SelfCare.cs, docs/ADAPT.md).
    public SelfCare Care { get; set; } = new();
    /// <summary>"printer|sale" or "printer|other": whether the slow second reader of pictures is any use there.</summary>
    public Dictionary<string, SecondReader> SecondReaders { get; set; } = new();
    /// <summary>"printer|raw" or "printer|drawn": how often in a row Windows refused or stopped on a slip sent that way (SlipWays).</summary>
    public Dictionary<string, int> SlipFails { get; set; } = new();
    /// <summary>Printer -> the left and right end of the shop's drawn receipts, as parts of the driver's page.</summary>
    public Dictionary<string, double[]> Ink { get; set; } = new();

    // Unknown print formats already reported today (WO-89: one report per format per day).
    public string? UnknownFormatsDay { get; set; }
    public List<string> UnknownFormatsReported { get; set; } = new();

    /// <summary>
    /// The printers of this PC as Windows has them now, and what became of ours: (old, new, both). A name that is gone while exactly one
    /// unknown printer stands on its port with its driver was renamed. A till's printer plugged in again elsewhere comes back as
    /// «XP-80 (Copy 1)» with its driver, while the old one stays without a printer: then both are ours.
    /// </summary>
    public List<(string Old, string New, bool Both)> Moved(IReadOnlyList<(string Name, string Port, string Driver)> now)
    {
        var o = new List<(string, string, bool)>();
        if (now.Count == 0) return o;
        bool Ours(string n) => ReceiptPrinters.Contains(n) || Listened.Any(l => l.Name == n);
        foreach (var old in ReceiptPrinters.Concat(Listened.Select(l => l.Name)).Distinct().ToList())
        {
            if (!PrinterPlaces.TryGetValue(old, out var place)) continue;
            if (!now.Any(p => p.Name.Equals(old, StringComparison.OrdinalIgnoreCase)))
            {
                var same = now.Where(p => p.Port + "|" + p.Driver == place && !Ours(p.Name)).ToList();
                if (same.Count == 1) o.Add((old, same[0].Name, false));
            }
            else if (ReceiptPrinters.Contains(old))
                foreach (var p in now)
                    if (!ReceiptPrinters.Contains(p.Name) && place.EndsWith("|" + p.Driver, StringComparison.Ordinal) && p.Name.StartsWith(old + " (", StringComparison.Ordinal)
                        && System.Text.RegularExpressions.Regex.IsMatch(p.Name.Substring(old.Length), @"^ \(\D*\d+\)$")) o.Add((old, p.Name, true));
        }
        return o;
    }

    /// <summary>
    /// A printer's port and driver. Another driver than before (a repair, an update, another model under the old name): what was found
    /// out about the old one's ways is found out again. What the shop's receipts look like stays.
    /// </summary>
    public void Placed(string printer, string port, string driver)
    {
        if (PrinterPlaces.TryGetValue(printer, out var was) && !was.EndsWith("|" + driver, StringComparison.Ordinal))
        {
            SlipWay.Remove(printer);
            SlipFails.Remove(printer + "|raw");
            SlipFails.Remove(printer + "|drawn");
            Ink.Remove(printer);
            if (KeepsText.TryGetValue(printer, out bool keeps) && !keeps && !Listened.Any(l => l.Name == printer && l.RawOnly)) KeepsText.Remove(printer);
        }
        PrinterPlaces[printer] = port + "|" + driver;
    }

    /// <summary>What is known of a printer goes to its new name; both: the old one keeps it too (its Windows settings are its own).</summary>
    public void Follow(string old, string name, bool both)
    {
        void Take<T>(Dictionary<string, T> d) { if (d.TryGetValue(old, out var v)) { d[name] = v; if (!both) d.Remove(old); } }
        Take(Memories); Take(Shapes); Take(SlipWay); Take(Ink); Take(PrinterPlaces);
        foreach (var list in new[] { ReceiptPrinters, SalePrinters })
        {
            int i = list.IndexOf(old);
            if (i < 0) continue;
            if (both) { if (!list.Contains(name)) list.Add(name); } else list[i] = name;
        }
        if (both) return;
        Take(KeepsText);
        foreach (var l in Listened) if (l.Name == old) l.Name = name;
    }

    public bool Paired => !string.IsNullOrEmpty(DeviceToken);
    /// <summary>The raw queue on the real port; WO-91: its name tells the POS user not to pick it.</summary>
    public static string RawQueueFor(string printer) => $"Dayman Raw ({printer}) - لا تختر هذه الطابعة";

    /// <summary>A v1.0 file: its single printer becomes the first route.</summary>
    internal void MigrateLegacy()
    {
        Printers ??= new();
        Network ??= new();
        UnknownFormatsReported ??= new();
        CodePool ??= new();
        PrintedCodes ??= new();
        VoidCodes ??= new();
        RecentInvoices ??= new();
        RecentInvoicesByPrinter ??= new();
        Listened ??= new();
        KeepsText ??= new();
        SpeaksEscPos ??= new();
        Memories ??= new();
        SalePrinters ??= new();
        ReceiptPrinters ??= new();
        FormerShops ??= new();
        TodayMissed ??= new();
        PrinterPlaces ??= new();
        SlipWay ??= new();
        Shapes ??= new();
        Care ??= new();
        SecondReaders ??= new();
        SlipFails ??= new();
        Ink ??= new();
        if (Printers.Count == 0 && !string.IsNullOrEmpty(PrinterName))
            Printers.Add(new PrinterRoute
            {
                PrinterName = PrinterName, OriginalPort = OriginalPort, OriginalDriver = OriginalDriver,
                RawQueueName = RawQueueName ?? $"Dayman Raw ({PrinterName})", ListenPort = ListenPort, // the 1.0 name
            });
    }

    internal void MirrorLegacy()
    {
        var first = Printers.FirstOrDefault(r => r.ListenPort == ListenPort);
        PrinterName = first?.PrinterName; OriginalPort = first?.OriginalPort;
        OriginalDriver = first?.OriginalDriver; RawQueueName = first?.RawQueueName;
    }
}

/// <summary>Seals the device token at rest (DPAPI on Windows). Unprotect returns null when it cannot.</summary>
public interface ITokenProtector
{
    string Protect(string plain);
    string? Unprotect(string sealedBase64);
}

/// <summary>
/// Loads and atomically saves config.json. Thread-safe. With a protector the token is only ever written
/// sealed; a plain token from a v0 file is sealed by MigrateToken, in config.json and config.json.bak. Until a
/// seal succeeds the v0 plain token stays on disk as it was (never dropped, never replaced by nothing).
/// </summary>
public sealed class ConfigStore
{
    readonly string _path;
    readonly object _lock = new();
    readonly ITokenProtector? _protector;
    public DeskConfig Current { get; private set; }
    /// <summary>WO-95: seals the signing key as it seals the token (null: stored as is, tests only).</summary>
    public ITokenProtector? Protector => _protector;

    /// <param name="migrateNow">False defers sealing a plain v0 token until MigrateToken is called.</param>
    public ConfigStore(string path, ITokenProtector? protector = null, bool migrateNow = true)
    {
        _path = path;
        _protector = protector;
        Current = Load();
        OpenToken();
        if (migrateNow) MigrateToken();
    }

    /// <summary>True when a sealed token was found but could not be opened (config copied from another PC).</summary>
    public bool TokenUnreadable { get; private set; }
    /// <summary>True when a plain v0 token was sealed by this store.</summary>
    public bool TokenMigrated { get; private set; }

    /// <summary>The plain v0 token still on disk, written back as is until sealing it succeeds.</summary>
    string? _plainPending;
    bool _migrationAllowed;

    void OpenToken()
    {
        var c = Current;
        if (_protector == null)
        {
            c.DeviceToken = c.TokenPlain;
            return;
        }
        if (!string.IsNullOrEmpty(c.TokenProtected))
        {
            try { c.DeviceToken = _protector.Unprotect(c.TokenProtected); }
            catch (Exception) { c.DeviceToken = null; }
            if (c.DeviceToken == null) TokenUnreadable = true;
            else { _sealedFor = c.DeviceToken; _sealed = c.TokenProtected; }
            // A dead sealed token, or a plain leftover beside a good sealed one: drop it now.
            // Twice: the second save replaces config.json.bak, which still held it.
            if (TokenUnreadable || !string.IsNullOrEmpty(c.TokenPlain))
            {
                try { Update(_ => { }); Update(_ => { }); }
                catch (Exception) { } // a read-only disk must not stop the program; it retries on the next save
            }
        }
        else
        {
            c.DeviceToken = c.TokenPlain;
            if (!string.IsNullOrEmpty(c.TokenPlain)) _plainPending = c.TokenPlain;
        }
    }

    /// <summary>
    /// Seals a plain v0 token, in config.json and config.json.bak. When DPAPI fails nothing is saved: the v0
    /// file stays untouched, and later saves keep its plain token until a seal succeeds. True when no plain
    /// token is left pending.
    /// </summary>
    public bool MigrateToken()
    {
        lock (_lock)
        {
            _migrationAllowed = true;
            if (_plainPending == null) return true;
            if (Current.DeviceToken == _plainPending && Seal(_plainPending) == null) return false;
            try { Update(_ => { }); }
            catch (Exception) { } // a read-only disk must not stop the program; it retries on the next save
            return _plainPending == null;
        }
    }

    public string Path => _path;

    public string BackupPath => _path + ".bak";
    /// <summary>True when config.json was missing or unreadable and config.json.bak was used.</summary>
    public bool LoadedFromBackup { get; private set; }

    /// <summary>
    /// WO-131: which file failed to load and the exception type (never its contents), e.g. "config.json: JsonException";
    /// null when config.json loaded or neither file exists. The App logs it.
    /// </summary>
    public string? LoadProblem { get; private set; }

    DeskConfig Load()
    {
        var problems = new List<string>();
        var main = TryRead(_path, problems);
        if (main != null) return main;
        var bak = TryRead(BackupPath, problems);
        if (problems.Count > 0) LoadProblem = string.Join("; ", problems);
        if (bak != null)
        {
            LoadedFromBackup = true;
            // WO-118: config.json.bak is up to a minute older than the lost config.json. A signed seq is never reused,
            // and the first pool codes (taken first) may already be on a printed slip: forgotten here, never printed again.
            bak.NextSeq += BackupSeqMargin;
            bak.CodePool.RemoveRange(0, Math.Min(BackupPoolMargin, bak.CodePool.Count));
            return bak;
        }
        return new DeskConfig();
    }

    /// <summary>WO-118: what a restore from config.json.bak skips (seqs) and drops (pool codes from the front).</summary>
    public const int BackupSeqMargin = 1000, BackupPoolMargin = 50;
    /// <summary>WO-118: config.json.bak is rewritten at most this often (and whenever the stored token changes).</summary>
    public static readonly TimeSpan BackupEvery = TimeSpan.FromMinutes(1);

    static DeskConfig? TryRead(string path, List<string> problems)
    {
        try
        {
            if (File.Exists(path))
            {
                var c = JsonSerializer.Deserialize<DeskConfig>(File.ReadAllText(path), DeskApiClient.Json);
                c?.MigrateLegacy();
                if (c != null && c.SeqReserved > c.NextSeq) c.NextSeq = c.SeqReserved;
                return c;
            }
        }
        catch (Exception ex) { problems.Add(System.IO.Path.GetFileName(path) + ": " + ex.GetType().Name); }
        return null;
    }

    string? _sealedFor, _sealed;

    /// <summary>True when sealing failed: the token then lives in memory only (never written in plain text).</summary>
    public bool SealFailed { get; private set; }

    /// <summary>Seals once per token value (DPAPI is not called on every save). A failure writes no token at all.</summary>
    string? Seal(string? token)
    {
        if (string.IsNullOrEmpty(token)) { _sealedFor = _sealed = null; return null; }
        if (token == _sealedFor && _sealed != null) return _sealed;
        try
        {
            _sealed = _protector!.Protect(token);
            _sealedFor = token;
            SealFailed = false;
            return _sealed;
        }
        catch (Exception)
        {
            SealFailed = true;
            _sealedFor = _sealed = null;
            return null;
        }
    }

    /// <summary>WO-129: reads (copies) part of the config under the same lock as Update, never a list mid-change.</summary>
    public T Read<T>(Func<DeskConfig, T> read)
    {
        lock (_lock) return read(Current);
    }

    // WO-118: the change and its serialization happen under _lock; the disk write under _writeLock, so a slow flush
    // never holds back a change in memory. A write older than the one already on disk is skipped (it is contained in it).
    readonly object _writeLock = new();
    long _serialized, _written;
    DateTime _lastBackupUtc = DateTime.MinValue;
    (string?, string?) _backupToken;

    /// <summary>Changes stay in memory: another process owns the file (--doctor beside the running program).</summary>
    public bool MemoryOnly { get; set; }

    public void Update(Action<DeskConfig> change)
    {
        string json;
        long version;
        (string?, string?) token;
        lock (_lock)
        {
            change(Current);
            var c = Current;
            if (_protector != null)
            {
                if (_plainPending != null && c.DeviceToken == _plainPending)
                {
                    var s = _migrationAllowed ? Seal(c.DeviceToken) : null;
                    if (s == null) { c.TokenPlain = _plainPending; c.TokenProtected = null; } // the v0 token stays as it was
                    else { c.TokenProtected = s; c.TokenPlain = null; _plainPending = null; TokenMigrated = true; }
                }
                else
                {
                    _plainPending = null; // unpaired or paired again: the old plain token goes
                    c.TokenProtected = Seal(c.DeviceToken);
                    c.TokenPlain = null;
                }
            }
            else c.TokenPlain = string.IsNullOrEmpty(c.DeviceToken) ? null : c.DeviceToken;
            c.MirrorLegacy();
            json = JsonSerializer.Serialize(c, WriteOptions);
            version = ++_serialized;
            token = (c.TokenPlain, c.TokenProtected);
        }
        if (MemoryOnly) return;
        lock (_writeLock)
        {
            if (version <= _written) return; // a later state is already on disk
            Write(json, token);
            _written = version;
        }
    }

    int _soon;

    /// <summary>
    /// Desk 3: changes the config in memory now and writes it a moment later, for what may be lost in a power cut: a slip must
    /// not wait for the disk while the next paper goes to the printer.
    /// </summary>
    public void UpdateSoon(Action<DeskConfig> change)
    {
        lock (_lock) change(Current);
        if (Interlocked.Exchange(ref _soon, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(300).ConfigureAwait(false);
            Interlocked.Exchange(ref _soon, 0);
            try { Update(_ => { }); }
            catch (Exception) { } // a full or read-only disk: the next change writes it
        });
    }

    static readonly JsonSerializerOptions WriteOptions = new(DeskApiClient.Json) { WriteIndented = true };

    void Write(string json, (string?, string?) token)
    {
        var dir = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        FileUtil.WriteAllTextDurable(tmp, json);
        FileUtil.MoveOverwrite(tmp, _path);
        // Keep a recent good copy: the watchdog falls back to it if config.json is ever unreadable. WO-118: written from
        // this same text (never re-read), at most once a minute, and at once when the stored token changed (a plain or
        // revoked token never lingers in it). The first write after a start always refreshes it.
        var now = DateTime.UtcNow;
        if (token != _backupToken || now - _lastBackupUtc >= ConfigStore.BackupEvery || now < _lastBackupUtc)
        {
            FileUtil.WriteAllTextDurable(BackupPath, json);
            _lastBackupUtc = now;
            _backupToken = token;
        }
    }

    /// <summary>
    /// Sets the server URL. Only an absolute https URL is accepted. A different host clears the device token
    /// (the program must pair again with the new server). Returns false when the URL is refused.
    /// </summary>
    public bool SetServerUrl(string? input)
    {
        string url = string.IsNullOrWhiteSpace(input) ? DeskApiClient.DefaultBaseUrl : input.Trim().TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo) || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            return false;
        Update(c =>
        {
            Uri.TryCreate(c.ServerUrl, UriKind.Absolute, out var old);
            if (old == null || !string.Equals(old.Host, uri.Host, StringComparison.OrdinalIgnoreCase) || old.Port != uri.Port)
            {
                c.DeviceToken = null;
                c.ShopName = null;
            }
            c.ServerUrl = url;
        });
        return true;
    }
}
