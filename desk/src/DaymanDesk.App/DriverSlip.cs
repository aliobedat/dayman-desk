using System.Runtime.InteropServices;
using DaymanDesk.Core;

namespace DaymanDesk.App;

/// <summary>One slip as a print job: begun with nothing in it (so it can be moved to its place), then printed.</summary>
abstract class SlipJob : IDisposable
{
    /// <summary>The job's number in the queue, 0 when refused.</summary>
    public abstract uint Begin();
    public abstract bool Print();
    public abstract void End();
    public abstract void Dispose();
}

/// <summary>The slip's ESC/POS bytes, untouched.</summary>
sealed class RawSlipJob : SlipJob
{
    readonly byte[] _data;
    IntPtr _h;
    bool _begun;

    public RawSlipJob(string printer, Slip slip) { _h = SpoolNative.Open(printer); _data = slip.EscPos; }
    public override uint Begin() { uint id = SpoolNative.StartRaw(_h, SpoolNative.SlipName); _begun = id != 0; return id; }
    public override bool Print() => SpoolNative.WriteRaw(_h, _data);
    public override void End() { if (_begun) SpoolNative.EndRaw(_h); _begun = false; }
    public override void Dispose() { End(); SpoolNative.Close(_h); _h = IntPtr.Zero; }
}

/// <summary>
/// Desk 3: slips for a printer that does not speak ESC/POS, drawn through its own driver with GDI, and how to know: its
/// driver draws a small page into a file (no paper), once per printer.
/// </summary>
sealed class DriverSlip
{
    readonly ConfigStore _cfg;
    readonly RollingLog _log;
    readonly string _dir;

    public DriverSlip(ConfigStore cfg, RollingLog log, string dir) { _cfg = cfg; _log = log; _dir = dir; }

    public SlipJob Drawn(string printer, Slip slip) => new DrawnSlipJob(printer, slip);

    /// <summary>
    /// ESC/POS bytes when the printer takes them: a driver may cut the paper or open the cash drawer at every document of
    /// its own. Not known yet: false (a drawn slip is right on any printer, and no slip waits for the answer), and the driver
    /// is asked right after.
    /// </summary>
    public bool SpeaksEscPos(string printer, string driver)
    {
        if (TextOnly(driver)) return true;
        string key = printer + "|" + driver;
        if (_cfg.Read(c => c.SpeaksEscPos.TryGetValue(key, out var known) ? known : (bool?)null) is { } yes) return yes;
        lock (_asked)
        {
            _asked.TryGetValue(key, out int times);
            if (times >= MostTimes) return false;
            _asked[key] = times + 1;
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500).ConfigureAwait(false); // the slip first
            Ask(printer, driver, key);
        });
        return false;
    }

    /// <summary>It can draw no QR.</summary>
    public static bool TextOnly(string driver) => driver.StartsWith("Generic / Text", StringComparison.OrdinalIgnoreCase);

    /// <summary>A driver that gives no page is asked this often, once per slip.</summary>
    const int MostTimes = 3;
    readonly Dictionary<string, int> _asked = new();

    void Ask(string printer, string driver, string key)
    {
        var file = Path.Combine(_dir, "language-" + Guid.NewGuid().ToString("N") + ".prn");
        try
        {
            using (var job = new DrawnSlipJob(printer, null, file))
            {
                if (job.Begin() == 0 || !job.Print()) return;
                job.End();
            }
            var page = Written(file);
            if (page == null) { _log.Warn($"slip: the driver of «{printer}» gave no page"); return; }
            bool yes = PrinterLanguage.IsEscPos(page);
            _log.Info($"slip: «{printer}» ({driver}) " + (yes ? "speaks ESC/POS" : "gets its slip through the driver") + $" ({page.Length} B page)");
            _cfg.Update(c => c.SpeaksEscPos[key] = yes);
        }
        catch (Exception ex) { _log.Warn("slip: language: " + ex.Message); }
        finally { try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>The file once the spooler closed it, or null after 30 s (it prints after what is in the queue).</summary>
    static byte[]? Written(string file)
    {
        for (int i = 0; i < 300; i++)
        {
            Thread.Sleep(100);
            try
            {
                using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                if (f.Length == 0) continue;
                var b = new byte[(int)Math.Min(f.Length, 1 << 20)];
                int n = 0, r;
                while (n < b.Length && (r = f.Read(b, n, b.Length - n)) > 0) n += r;
                return b;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>The caption, the QR and the receipt's number, centred on the printable width (a null slip: a small test page).</summary>
    sealed class DrawnSlipJob : SlipJob
    {
        readonly Slip? _slip;
        readonly string? _file;
        IntPtr _dc;
        bool _begun;

        public DrawnSlipJob(string printer, Slip? slip, string? file = null)
        {
            _slip = slip;
            _file = file;
            _dc = CreateDC("WINSPOOL", printer, null, IntPtr.Zero);
            if (_dc == IntPtr.Zero) throw SpoolNative.Last("CreateDC");
        }

        public override uint Begin()
        {
            var info = new DOCINFO { cbSize = Marshal.SizeOf<DOCINFO>(), lpszDocName = _slip == null ? SpoolNative.LanguageName : SpoolNative.SlipName, lpszOutput = _file };
            int id = StartDoc(_dc, ref info);
            _begun = id > 0;
            return id > 0 ? (uint)id : 0;
        }

        public override bool Print()
        {
            if (StartPage(_dc) <= 0) return false;
            int width = GetDeviceCaps(_dc, 8), dpi = Math.Max(72, GetDeviceCaps(_dc, 88));
            SetBkMode(_dc, 1);
            if (_slip == null)
            {
                Text(PrinterLanguage.TestText, 0, 0, width, dpi / 6, bold: false);
                PatBlt(_dc, 0, dpi / 4, Math.Min(width, dpi / 2), dpi / 8, Blackness);
                return EndPage(_dc) > 0;
            }
            // Receipt paper prints at most 72 mm wide; on a big page the slip stays that size, at the top, where the receipts are.
            var (x, w) = SlipWays.Area(width, dpi, _slip.Ink);
            int y = dpi / 12;
            y += Text(_slip.Caption, x, y, w, dpi / 7, bold: true) + dpi / 12;
            var qr = QrCode.Encode(System.Text.Encoding.ASCII.GetBytes(_slip.Url));
            int n = qr.GetLength(0);
            // About 34 mm: whole dots per module, or the camera sees uneven squares.
            int dot = Math.Max(2, Math.Min(dpi * 34 * 10 / 254 / (n + 8), w / (n + 8)));
            int left = x + (w - dot * n) / 2;
            y += dot * 2;
            for (int row = 0; row < n; row++)
                for (int col = 0; col < n; col++)
                {
                    if (!qr[col, row]) continue;
                    int run = 1;
                    while (col + run < n && qr[col + run, row]) run++;
                    PatBlt(_dc, left + col * dot, y + row * dot, run * dot, dot, Blackness);
                    col += run;
                }
            y += dot * (n + 4);
            if (_slip.InvoiceNo != null) Text(_slip.InvoiceNo, x, y, w, dpi / 9, bold: false);
            return EndPage(_dc) > 0;
        }

        /// <summary>One centred paragraph in Tahoma (Windows shapes the Arabic); its height.</summary>
        int Text(string text, int x, int y, int width, int size, bool bold)
        {
            var font = CreateFont(-size, 0, 0, 0, bold ? 700 : 400, 0, 0, 0, 1, 0, 0, 0, 0, "Tahoma");
            var old = SelectObject(_dc, font);
            try
            {
                const uint center = 1, wrap = 0x10, noPrefix = 0x800, rtl = 0x20000;
                var r = new RECT { Left = x, Top = y, Right = x + width, Bottom = y + size * 12 };
                return DrawText(_dc, text, text.Length, ref r, center | wrap | noPrefix | (text.Any(TextNormalizer.IsArabicLetter) ? rtl : 0));
            }
            finally { SelectObject(_dc, old); DeleteObject(font); }
        }

        public override void End() { if (_begun) EndDoc(_dc); _begun = false; }

        public override void Dispose()
        {
            if (_dc == IntPtr.Zero) return;
            if (_begun) AbortDoc(_dc);
            DeleteDC(_dc);
            _dc = IntPtr.Zero;
        }
    }

    const uint Blackness = 0x42;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DOCINFO
    {
        public int cbSize;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpszDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszOutput;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszDatatype;
        public uint fwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("gdi32.dll", EntryPoint = "CreateDCW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDC(string driver, string device, string? port, IntPtr devMode);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll", EntryPoint = "StartDocW", CharSet = CharSet.Unicode, SetLastError = true)] static extern int StartDoc(IntPtr dc, ref DOCINFO info);
    [DllImport("gdi32.dll")] static extern int EndDoc(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int AbortDoc(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int StartPage(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int EndPage(IntPtr dc);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int index);
    [DllImport("gdi32.dll")] static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint rop);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut,
        uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitch, string face);
    [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode)]
    static extern int DrawText(IntPtr dc, string text, int count, ref RECT r, uint format);
}
