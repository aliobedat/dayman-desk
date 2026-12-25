using System.Net;
using System.Net.NetworkInformation;
using DaymanDesk.Core;

namespace DaymanDesk.App;

static class Program
{
    static Mutex? _single;
    /// <summary>Held while the program runs; the watchdog looks for it.</summary>
    public const string SingleName = @"Global\DaymanDesk.App";

    /// <summary>WO-96: the old version lets the new one start (call on the main thread, the mutex owner).</summary>
    public static void ReleaseSingle() { try { _single?.ReleaseMutex(); } catch (ApplicationException) { } }

    /// <summary>WO-96: the update was rolled back; this process owns the program again.</summary>
    public static bool RetakeSingle()
    {
        try { return _single?.WaitOne(5000) ?? false; } catch (AbandonedMutexException) { return true; }
    }

    internal const string NeedsNet48 = "يحتاج دايماً ديسك إلى ‎.NET Framework 4.8 (وليس 4.8.1). نزّل ملف التثبيت من daymanjo.com/desk/download وشغّله، فيثبّت 4.8 تلقائياً.";
    internal const string AlreadyRunning = "دايماً ديسك يعمل الآن. افتحه من الأيقونة بجانب الساعة.\n\nلتثبيت إصدار جديد: اختر «خروج (إرجاع الطابعة)» من الأيقونة، ثم شغّل هذا الملف مرة أخرى.";

    /// <summary>WO-101: a message before the main window exists, in the themed dialog (the system box if it cannot be drawn).</summary>
    static void Notice(string text, MessageBoxIcon icon)
    {
        try
        {
            Application.EnableVisualStyles();
            Ui.Msg(null, text, "دايماً ديسك", icon);
        }
        catch
        {
            MessageBox.Show(text, "دايماً ديسك", MessageBoxButtons.OK, icon, MessageBoxDefaultButton.Button1,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        }
    }

    const uint SEM_FAILCRITICALERRORS = 0x0001, SEM_NOOPENFILEERRORBOX = 0x8000;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetErrorMode(uint mode);

    /// <summary>
    /// WO-115: the slip caption as a GS v 0 raster, 384 dots wide (fits 58 and 80 mm; centred by ESC a 1), drawn with
    /// Tahoma bold so Windows shapes the Arabic; black where the drawn pixel is dark.
    /// </summary>
    static byte[]? CaptionPicture(string text)
    {
        const int width = 384;
        using var font = new System.Drawing.Font("Tahoma", 22, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
        using var format = new System.Drawing.StringFormat(System.Drawing.StringFormatFlags.DirectionRightToLeft)
        { Alignment = System.Drawing.StringAlignment.Center };
        int height;
        using (var probe = new System.Drawing.Bitmap(1, 1))
        using (var g = System.Drawing.Graphics.FromImage(probe))
            height = (int)Math.Ceiling(g.MeasureString(text, font, width, format).Height) + 4;
        if (height <= 4 || height > 400) return null;
        using var bmp = new System.Drawing.Bitmap(width, height);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;
            g.DrawString(text, font, System.Drawing.Brushes.Black, new System.Drawing.RectangleF(0, 2, width, height - 2), format);
        }
        int row = width / 8;
        var o = new List<byte> { 0x1D, 0x76, 0x30, 0x00, (byte)(row & 0xFF), (byte)(row >> 8), (byte)(height & 0xFF), (byte)(height >> 8) };
        for (int y = 0; y < height; y++)
            for (int b = 0; b < row; b++)
            {
                byte v = 0;
                for (int i = 0; i < 8; i++)
                    if (bmp.GetPixel(b * 8 + i, y).GetBrightness() < 0.5f) v |= (byte)(0x80 >> i);
                o.Add(v);
            }
        return o.ToArray();
    }

    [STAThread]
    static int Main(string[] args)
    {
        // WO-108: a failed native load (a missing DLL or entry point) returns an error and never shows a modal dialog.
        SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOOPENFILEERRORBOX);
        // WO-95b: on an older .NET Framework 4.x the exe would start and fail later; say what is missing instead.
        if (!HasNet48())
        {
            if (!args.Contains("--watchdog") && !args.Contains("--tray"))
                Notice(NeedsNet48, MessageBoxIcon.Warning);
            return 2;
        }
        ReceiptAnalyzer.EnsureCodePages();
        if (args.Contains("--watchdog")) return RunWatchdog();
        // CI only (WO-95): reads a receipt picture with the bundled OCR, as an image receipt is read.
        int selftest = Array.IndexOf(args, "--ocr-selftest");
        if (selftest >= 0 && selftest + 1 < args.Length) return OcrSelfTest(args[selftest + 1], selftest + 2 < args.Length ? args[selftest + 2] : null,
            selftest + 3 < args.Length ? args[selftest + 3] : null);
        int signtest = Array.IndexOf(args, "--sign-selftest");
        if (signtest >= 0 && signtest + 1 < args.Length) return SignSelfTest(args[signtest + 1]);
        // Desk 3: one examination of this PC, written to a file (CI, and our support on a call).
        int doctor = Array.IndexOf(args, "--doctor");
        if (doctor >= 0 && doctor + 1 < args.Length)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return DoctorPc.Command(args[doctor + 1], args);
        }
        int updtest = Array.IndexOf(args, "--update-selftest");
        if (updtest >= 0 && updtest + 2 < args.Length) return AutoUpdate.SelfTest(args[updtest + 1], args[updtest + 2]);
        int from = Array.IndexOf(args, "--updated-from");
        string? updatedFrom = from >= 0 && from + 1 < args.Length ? args[from + 1] : null;

        using var single = new Mutex(true, SingleName, out bool first);
        // WO-96: started by the previous version, which releases the mutex just before.
        if (!first && updatedFrom != null)
        {
            try { first = single.WaitOne(15000); } catch (AbandonedMutexException) { first = true; }
        }
        _single = single;
        // Desk 3: «--setup [CODE]» from DaymanDeskSetup-<CODE>.exe.
        int setupAt = Array.IndexOf(args, "--setup");
        string? code = setupAt >= 0 && setupAt + 1 < args.Length && DeskAgent.PairCodeProblem(args[setupAt + 1]) == null ? DeskAgent.CleanPairCode(args[setupAt + 1]) : null;
        bool uninstall = args.Contains("--uninstall");
        if (!first)
        {
            string wish = uninstall ? "uninstall" : setupAt >= 0 ? ("setup " + code).Trim() : "show";
            if (!args.Contains("--tray") && !HandOver.Send(wish))
                Notice(AlreadyRunning, MessageBoxIcon.Information);
            return 0;
        }

        // WO-95: .NET Framework 4.8 on Windows 7 does not offer TLS 1.2 by default; the server accepts nothing older.
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        // WO-116b: offline, .NET Framework's HttpClient holds a pool thread per call (DNS, connect): enough threads that
        // the listeners and slips never wait for the pool to grow (on 2 cores it adds one thread every ~0.5 s).
        ThreadPool.GetMinThreads(out int minWorkers, out int minIo);
        ThreadPool.SetMinThreads(Math.Max(minWorkers, 32), Math.Max(minIo, 32));
        ServicePointManager.DefaultConnectionLimit = 8;
        Roots.Add(); // WO-103, best effort
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // CI only: renders every tab and dialog to PNG files (no printer, no network, no Start), on a fresh temporary
        // data folder: the preview writes a fake pairing, which must never reach a shop's real config (WO-101).
        int shots = Array.IndexOf(args, "--screenshots");
        if (shots >= 0)
        {
            if (Environment.GetEnvironmentVariable("CI") != "true" || shots + 1 >= args.Length) return 2;
            Runtime.UseTempDataDir();
            using var preview = new Runtime();
            return Screenshots.Run(preview, args[shots + 1]);
        }
        using var rt = new Runtime();
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            rt.Log.Error("CRASH " + e.ExceptionObject);
            try { rt.Agent.ReportAsync("error", "crash", e.ExceptionObject.ToString() ?? "crash").Wait(3000); } catch { }
            rt.ExitRestore(crash: true); // WO-116b: the watchdog starts it again
        };
        Application.ThreadException += (_, e) =>
        {
            rt.Log.Error("UI error " + e.Exception);
            _ = rt.Agent.ReportAsync("error", "crash", "ui: " + e.Exception.Message);
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { rt.Log.Error("task error " + e.Exception.Message); e.SetObserved(); };

        QrReceipt.RasterText = CaptionPicture;
        QrReceipt.Log = rt.Log.Warn;
        if (!uninstall) rt.Start(updatedFrom);
        Run(rt, tray: args.Contains("--tray"), setup: setupAt >= 0, code, uninstall);
        return 0;
    }

    /// <summary>The windows: the setup window on a PC that listens, or that has no Desk yet and was started by the setup file; else as in 2.x.</summary>
    static void Run(Runtime rt, bool tray, bool setup, string? code, bool uninstall)
    {
        bool open = rt.Cfg.Current.SetupCode != null || SetupSteps.Unfinished(rt.Cfg.Current), listens = rt.Cfg.Current.Listen || open || (setup && AutoSetup.Fresh(rt.Cfg.Current));
        using var main = new MainForm(rt, startHidden: tray || listens || uninstall);
        using var auto = listens ? new AutoSetup(rt) : null;
        using var window = auto != null ? new SetupForm(rt, auto, main) : null;
        if (window != null) (main.Home, main.Correct) = (window.Open, window.CorrectLast);
        void Wish(string wish)
        {
            if (!main.IsHandleCreated || main.IsDisposed) return;
            string? c = wish.StartsWith("setup ", StringComparison.Ordinal) ? wish.Substring(6) : null;
            main.BeginInvoke(new Action(() =>
            {
                if (wish == "uninstall") main.Uninstall(null);
                else if (window == null) _ = main.PairFromSetup(c);
                else
                {
                    window.Open();
                    if (c != null) auto!.Begin(c);
                }
            }));
        }
        HandOver.Listen(rt.Log, Wish);
        main.Shown += (_, _) =>
        {
            if (uninstall) main.BeginInvoke(new Action(() => { main.Uninstall(null); Application.Exit(); }));
            else if (window != null)
            {
                if (!tray || open) window.Open(); // a setup that a restart interrupted still needs its owner
                auto!.Begin(code);
            }
            else if (setup) _ = main.PairFromSetup(code);
        };
        Application.Run(main);
    }

    /// <summary>
    /// Reads a receipt picture (a PNG, or WO-104 a raw print job .bin with its raster decoded) twice (as printed and
    /// upscaled, with the line re-reads, as DeskAgent does) and writes the result to &lt;file&gt;.txt. Exit 0 only when
    /// both reads give the same invoice number and total, or both say it is not a receipt. With invoiceHint (WO-104)
    /// the owner's confirmation is played first: the invoice is learned from the first line holding the hint and the
    /// total from the first line holding totalHint (WO-105), else the detected total line, and both reads then use them,
    /// as on a shop's later receipts.
    /// </summary>
    static int OcrSelfTest(string file, string? invoiceHint, string? totalHint)
    {
        var o = new System.Text.StringBuilder();
        int code = 1;
        try
        {
            MonoBitmap? m;
            if (file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) m = RasterDecoder.Decode(File.ReadAllBytes(file));
            else
            {
                using var bmp = new System.Drawing.Bitmap(file);
                m = new MonoBitmap(bmp.Width, bmp.Height);
                for (int y = 0; y < bmp.Height; y++)
                    for (int x = 0; x < bmp.Width; x++)
                        m.Pixels[y * bmp.Width + x] = bmp.GetPixel(x, y).GetBrightness() < 0.5f ? (byte)1 : (byte)0;
            }
            if (m == null) throw new InvalidDataException("no raster image in the job");
            var log = new RollingLog(Path.Combine(Path.GetTempPath(), "dayman-ocr-selftest"));
            TesseractOcr.ForcePreload = true; // WO-108: CI runs the Windows 7 preload
            using var ocr = new TesseractOcr(log, Installer.LockDataDir(log));
            // WO-105: the shared self-test (OcrText.SelfTestAsync) logs each read's invoice and total.
            var (report, ok) = OcrText.SelfTestAsync(ocr, m, invoiceHint, totalHint).GetAwaiter().GetResult();
            o.Append(report);
            if (ok) code = 0;
        }
        catch (Exception ex) { o.AppendLine("error: " + ex); }
        File.WriteAllText(file + ".txt", o.ToString());
        return code;
    }

    /// <summary>.NET Framework 4.8 or later (registry Release 528040+).</summary>
    static bool HasNet48()
    {
        try
        {
            using var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full");
            return k?.GetValue("Release") is int r && r >= 528040;
        }
        catch { return true; } // unreadable: try to run
    }

    /// <summary>
    /// CI only (WO-95b): the signing path on .NET Framework: a new key sealed with DPAPI and opened again, a payload
    /// signed, and the signature verified with the public key rebuilt from the SPKI. Result in &lt;out&gt;.
    /// </summary>
    static int SignSelfTest(string outFile)
    {
        string result; int code = 1;
        try
        {
            var (priv, spki) = DeskSigner.CreateKey();
            var dp = new DpapiProtector();
            var opened = dp.Unprotect(dp.Protect(priv)) ?? throw new InvalidOperationException("DPAPI round trip");
            var payload = DeskSigner.Payload(1, 42, 12_500, DeskSigner.Day(Amman.Now), "10432");
            using var key = DeskSigner.Open(opened);
            var token = DeskSigner.Token(payload, key);
            var sig = DeskSigner.FromB64Url(token.Split('.')[1]);
            var der = Convert.FromBase64String(spki);
            var q = new System.Security.Cryptography.ECParameters
            {
                Curve = System.Security.Cryptography.ECCurve.NamedCurves.nistP256,
                Q = new System.Security.Cryptography.ECPoint { X = der.Skip(27).Take(32).ToArray(), Y = der.Skip(59).Take(32).ToArray() },
            };
            using var pub = System.Security.Cryptography.ECDsa.Create(q);
            bool ok = der.Length == 91 && sig.Length == 64 && pub.VerifyData(payload, sig, System.Security.Cryptography.HashAlgorithmName.SHA256)
                && DeskSigner.SeqOf(token) == 42;
            result = $"{(ok ? "ok" : "FAILED")} {key.GetType().Name} sig {sig.Length} B, token {token.Length} chars";
            if (ok) code = 0;
        }
        catch (Exception ex) { result = "error: " + ex; }
        File.WriteAllText(outFile, result);
        return code;
    }

    /// <summary>Run by the scheduled task every minute as SYSTEM. Cheap when all is well: one socket table read.</summary>
    static int RunWatchdog()
    {
        try
        {
            var cfgPath = Path.Combine(Runtime.DataDir, "config.json");
            if (!File.Exists(cfgPath) && !File.Exists(cfgPath + ".bak")) return 0;
            // No token protector and no Update: the watchdog never writes config.json, so it never writes the token.
            var store = new ConfigStore(cfgPath); // falls back to config.json.bak
            var cfg = store.Current;
            try { Runtime.WatchQueues(store, () => new RollingLog(Path.Combine(Runtime.DataDir, "logs"))); }
            catch (Exception) { } // the ports below still need their watch
            // WO-91: after a confirmed «خروج» restore the printers are on their own ports: nothing to watch, no PowerShell.
            bool printersIdle = cfg.Printers.Count == 0 || cfg.RestoredAtExit;
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            bool Listening(int port) => listeners.Any(e => e.Port == port && (IPAddress.IsLoopback(e.Address) || e.Address.Equals(IPAddress.Any)));
            bool networkDown = Watchdog.NetworkDown(cfg, Listening);
            // WO-116b: on but not listening (a crash, or Windows started without the program, Talla): start it again, as
            // for network mode; it points the printers at itself once it listens. Not after the owner's «خروج».
            bool restart = cfg.Active && !cfg.OwnerExited && !networkDown
                && cfg.Printers.Any(r => !string.IsNullOrEmpty(r.PrinterName) && !Listening(r.ListenPort));
            if (!restart && (printersIdle || cfg.Printers.All(r => Listening(r.ListenPort))) && !networkDown) return 0;
            var log = new RollingLog(Path.Combine(Runtime.DataDir, "logs"));
            if (store.LoadedFromBackup) log.Warn("watchdog: config.json unreadable, using config.json.bak");
            var shell = new PowerShellShell(log);
            if (networkDown)
            {
                // Network mode has no Windows port to restore (the address is set on the tablet): start the program again.
                log.Warn($"watchdog: nothing listens on network-mode port {cfg.Network.ListenPort}, starting the tray task");
                shell.Run(ScheduledTasks.StartTrayScript());
            }
            if (restart)
            {
                log.Warn("watchdog: printing is on but a printer port has no listener, starting the tray task");
                shell.Run(ScheduledTasks.StartTrayScript());
            }
            if (printersIdle) return 0;
            int rc = 0;
            try { Watchdog.Run(cfg, new PrinterSetup(shell, log), Listening, log); }
            catch (Exception ex) { log.Error("watchdog: restore not confirmed: " + ex.Message); rc = 1; }
            return rc;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
