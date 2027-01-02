using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace DaymanDesk.Core;

/// <summary>
/// Desk 3: papers read from the Windows print queue. They already went to the printer; here each is read by SmartReader
/// and, when it is certainly a sale, gets its QR slip and is registered like a receipt that came through a port.
/// </summary>
public sealed partial class DeskAgent
{
    /// <summary>This many sale-like papers in a row that stay unsure: the owner is asked which rows hold the two fields.</summary>
    public const int AskAfter = 3;

    /// <summary>The reader (tests and CI put a simple one here).</summary>
    public Func<ReceiptPage, ReaderMemory, DateTime, ReadResult> ReadPage { get; set; } = SmartReader.Read;
    /// <summary>Draws a page of a job (a standard EMF file) for the OCR; null when it cannot. Set by the App.</summary>
    public Func<byte[], MonoBitmap?>? RenderMetafile { get; set; }
    /// <summary>A picture file of a page (JPEG, TIFF) as dots, set by the program. PNG needs no help.</summary>
    public Func<byte[], MonoBitmap?>? DecodePicture { get; set; }
    /// <summary>The letters of this PC's fonts, to read a page whose letters are drawn as outlines (Chrome, Edge). Set by the App.</summary>
    public Func<OutlineFonts>? Fonts { get; set; }

    /// <summary>One paper, as text with places. Page is null when it could not be read (Status and Why say why).</summary>
    sealed class PaperRead
    {
        public ReceiptPage? Page => Readings.Count > 0 ? Readings[0] : null;
        /// <summary>
        /// Text of the job itself: one. A picture, or drawn letters in doubt: several independent readings, of which two must be
        /// certain of the same sale and none of another. The one that was believed comes first.
        /// </summary>
        public List<ReceiptPage> Readings = new();
        public ReceiptKind Kind = ReceiptKind.Unknown;
        /// <summary>A printer command (drawer kick, status query): no paper came out.</summary>
        public bool Nothing;
        public string Why = "";
        public string Status = "صيغة غير معروفة: بلا QR";
        /// <summary>The job came as ESC/POS bytes.</summary>
        public byte[]? Raw;
        /// <summary>And they are ESC/POS, not a Star printer's own commands: a slip in bytes would come out there as letters.</summary>
        public bool TakesEscPos => Raw != null && !EscPosParser.Parse(Raw).Star;
        public string? UnknownFormat;
        public bool NoEngine;
        /// <summary>Its letters were read from their outlines, but it holds pictures too: the sale may be in one of them.</summary>
        public SpoolContent? Pictures;
        /// <summary>Its letters, when they were read from their outlines: a proven total teaches their shapes.</summary>
        public OutlineReading? Outlines;
        public int? CodePage, CodeTable;
        /// <summary>The width in dots of a receipt that came as the printer's own picture.</summary>
        public int Head;
        public long? OcrMs;
        /// <summary>From its arrival until it was read, in milliseconds.</summary>
        public long Took;
        public string Wire => KindWire(Kind);
    }

    sealed class Paper
    {
        public Func<SpoolContent> Content = null!;
        public Func<Slip, bool> Place = null!;
        public Action<PaperForm>? Form;
        public DateTimeOffset At;
        /// <summary>Papers of confirmed printers when it came (FollowTheTill).</summary>
        public long Own;
        public readonly Stopwatch Since = Stopwatch.StartNew();
        public PaperRead? Read;
        public readonly TaskCompletionSource<ReceiptRecord> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>One printer's papers, handled one after another in print order.</summary>
    sealed class PaperLane
    {
        public readonly Queue<Paper> Waiting = new();
        public bool Running;
        public TaskCompletionSource<bool> Arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Unsure;
    }

    readonly Dictionary<string, PaperLane> _lanes = new();
    /// <summary>SmartReader and the memories it changes, one at a time.</summary>
    readonly object _reader = new();

    /// <summary>A paper taken from the Windows queue of <paramref name="printer"/>. Call in print order; returns at once.</summary>
    /// <param name="content">What the job holds (read here, in turn, never on the caller's thread).</param>
    /// <param name="place">Prints a slip right behind this paper; false when it is too late.</param>
    /// <param name="form">Told once what the job turned out to be, before any slip.</param>
    public Task<ReceiptRecord> ProcessPaperAsync(string printer, Func<SpoolContent> content, Func<Slip, bool> place, Action<PaperForm>? form = null)
    {
        var p = new Paper { Content = content, Place = place, Form = form, At = _now() };
        Interlocked.Increment(ref _handling);
        _ = p.Done.Task.ContinueWith(_ => Interlocked.Decrement(ref _handling), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        PaperLane? lane;
        bool start, own = Trusted(printer);
        lock (_lock)
        {
            p.Own = own ? ++_own : _own;
            if (!_lanes.TryGetValue(printer, out lane)) _lanes[printer] = lane = new PaperLane();
            lane.Waiting.Enqueue(p);
            lane.Arrived.TrySetResult(true);
            start = !lane.Running;
            lane.Running = true;
        }
        if (start) _ = Task.Run(() => RunLaneAsync(printer, lane));
        return p.Done.Task;
    }

    async Task RunLaneAsync(string printer, PaperLane lane)
    {
        Paper? next = null;
        var left = new Queue<Paper>(); // pieces that made no receipt together: each is what it is alone
        while (true)
        {
            Paper p;
            bool alone = false;
            lock (_lock)
            {
                if (left.Count > 0) (p, alone) = (left.Dequeue(), true);
                else if (next != null) p = next;
                else if (lane.Waiting.Count > 0) p = lane.Waiting.Dequeue();
                else { lane.Running = false; return; }
                if (!alone) next = null;
            }
            try
            {
                p.Read ??= await ReadPaperAsync(p, printer).ConfigureAwait(false);
                FollowTheTill(p.Read, printer, p.Own);
                var result = Judge(p.Read, printer);
                if (p.Read.Pictures is { } content && !result.Certain && !SaleLike(result))
                {
                    var picture = new PaperRead { Why = p.Read.Why, Kind = ReceiptKind.Image };
                    await ReadPictureAsync(picture, Blind ? null : Render(content), printer).ConfigureAwait(false);
                    var seen = Judge(picture, printer);
                    if (SaleLike(seen)) (p.Read, result) = (picture, seen);
                }
                p.Read.Took = p.Since.ElapsedMilliseconds;
                if (!alone && next == null && Piece(p.Read) && !result.Certain)
                {
                    var (pieces, other) = await PiecesAsync(lane, p, printer).ConfigureAwait(false);
                    next = other;
                    if (pieces.Count >= 3 && await TogetherAsync(pieces.Select(x => x.Read!).ToList(), printer).ConfigureAwait(false) is { } sum)
                    {
                        _log.Info($"{pieces.Count} jobs read as one receipt");
                        p = pieces[pieces.Count - 1]; // the slip goes behind the last one
                        p.Read = sum.Read;
                        p.Read.Took = p.Since.ElapsedMilliseconds;
                        FollowTheTill(p.Read, printer, p.Own);
                        result = sum.Result;
                        foreach (var x in pieces) if (x != p) _ = p.Done.Task.ContinueWith(t => x.Done.TrySetResult(t.Result), TaskContinuationOptions.OnlyOnRanToCompletion);
                    }
                    else if (pieces.Count == 2 && next == null) next = pieces[1]; // maybe two halves, as ever
                    else foreach (var x in pieces.Skip(1)) left.Enqueue(x);
                }
                if (!alone && p.Read.Page != null && MayBeAPart(result) && left.Count == 0)
                {
                    next ??= await NextPartAsync(lane, p).ConfigureAwait(false);
                    if (next != null)
                    {
                        next.Read ??= await ReadPaperAsync(next, printer).ConfigureAwait(false);
                        if (JoinParts(p.Read, result, next.Read, printer) is { } whole)
                        {
                            _log.Info("two jobs read as one receipt");
                            // The slip goes behind the second part.
                            var first = p;
                            (p, next) = (next, null);
                            p.Read = whole.Read;
                            p.Read.Took = p.Since.ElapsedMilliseconds;
                            result = whole.Result;
                            _ = p.Done.Task.ContinueWith(t => first.Done.TrySetResult(t.Result), TaskContinuationOptions.OnlyOnRanToCompletion);
                        }
                    }
                }
                // The next paper waits until this one's slip is placed, not for the server's answer after it.
                var placed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                // (On a thread of its own: a slip that waits for the cook's ticket must not hold up the reading of that ticket.)
                Paper own = p;
                var work = Task.Run(() => HandlePaperAsync(own, own.Read!, result, printer, lane, placed));
                await Task.WhenAny(work, placed.Task).ConfigureAwait(false);
                // (Another document teaches nothing: a second one like it would then pass for the shop's own. A new design of the shop's
                // own receipt is told from it by the shop's name and by a number that grows from sale to sale.)
                if (p.Read.Page is { } page && !TwoSales(page, result))
                {
                    bool adopted = false;
                    Learn(printer, m => { if (result.Unlike) adopted = SmartReader.Meet(page, m, TillTime); else SmartReader.Remember(page, result, m, TillTime); });
                    if (adopted) { _log.Info("a new design of the shop's receipt is known now"); await ReportAsync("info", "other", "a new design of the shop's receipt is known now", force: true).ConfigureAwait(false); }
                }
                if (p.Read.Outlines is { } letters && result.Certain)
                {
                    if (Trusted(printer)) _cfg.UpdateSoon(c => { if (c.Shapes.TryGetValue(printer, out var s)) s.Learn(letters, new[] { result.Total!.Value }); });
                    else lock (_reader) if (_triedShapes.TryGetValue(printer, out var s)) s.Learn(letters, new[] { result.Total!.Value });
                }
            }
            catch (Exception ex)
            {
                // Bad bytes must never take the program down: the paper already printed. Nor may telling of it silence the printer.
                var rec = new ReceiptRecord { At = p.At, Kind = ReceiptKind.Unknown, Status = "تعذّر تحليل الفاتورة: بلا QR", Printer = printer, Unconfirmed = !Trusted(printer), Missed = Missed.Error };
                bool mine = p.Done.TrySetResult(rec);
                try
                {
                    _log.Error("paper failed: " + ex);
                    if (Trusted(printer))
                    {
                        if (mine) Count(c => Add(c, Missed.Error));
                        await ReportAsync("error", "crash", "paper: " + ex.GetType().Name).ConfigureAwait(false);
                    }
                    if (mine) ReceiptProcessed?.Invoke(rec);
                }
                catch (Exception again) { _log.Error("paper failed, and telling of it: " + again.GetType().Name + ": " + again.Message); }
            }
        }
    }

    // ---------- a receipt sent row by row ----------

    /// <summary>A POS that prints row by row pauses no longer than this between two rows.</summary>
    static readonly TimeSpan RowPause = TimeSpan.FromSeconds(1);
    const int MaxPieces = 200;

    /// <summary>A few rows of text, or a printer command between them.</summary>
    static bool Piece(PaperRead r) => r.Nothing || r.Raw is { Length: <= 300 } || r.Page is { } page && (page.Exact || r.Raw != null) && page.Rows.Count <= 3;

    /// <summary>
    /// p and the pieces that follow it without a pause, and the paper that ended them when it is none. Only when they stop is it known
    /// where the receipt ends: a slip before that would come out in its middle.
    /// </summary>
    async Task<(List<Paper> Pieces, Paper? Other)> PiecesAsync(PaperLane lane, Paper p, string printer)
    {
        var all = new List<Paper> { p };
        while (all.Count < MaxPieces)
        {
            Paper? x = null;
            Task arrived;
            lock (_lock)
            {
                if (lane.Waiting.Count > 0)
                {
                    if (all[all.Count - 1].Since.Elapsed - lane.Waiting.Peek().Since.Elapsed > RowPause) return (all, null);
                    x = lane.Waiting.Dequeue();
                }
                if (lane.Arrived.Task.IsCompleted) lane.Arrived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                arrived = lane.Arrived.Task;
            }
            if (x == null)
            {
                var rest = RowPause - all[all.Count - 1].Since.Elapsed;
                if (rest <= TimeSpan.Zero || await Task.WhenAny(arrived, Task.Delay(rest)).ConfigureAwait(false) != arrived) return (all, null);
                continue;
            }
            x.Read ??= await ReadPaperAsync(x, printer).ConfigureAwait(false);
            if (!Piece(x.Read) || Judge(x.Read, printer).Certain) return (all, x);
            all.Add(x);
        }
        return (all, null);
    }

    /// <summary>The pieces one under the other, when they are a certain sale: one, not two in a row.</summary>
    async Task<(PaperRead Read, ReadResult Result)?> TogetherAsync(List<PaperRead> pieces, string printer)
    {
        PaperRead whole;
        if (pieces.All(x => x.Raw != null))
        {
            // Bytes are one stream to the printer: the code page set by the first row counts for the last.
            var job = new SpoolContent { Kind = SpoolKind.Raw, Raw = pieces.SelectMany(x => x.Raw!).ToArray() };
            whole = await ReadPaperAsync(new Paper { Content = () => job, At = _now() }, printer).ConfigureAwait(false);
        }
        else
        {
            var text = pieces.Where(x => x.Page != null).ToList();
            if (text.Count < 3 || text.Any(x => x.Page!.Source != text[0].Page!.Source || x.Kind != text[0].Kind)) return null;
            whole = new PaperRead { Kind = text[0].Kind, Why = text[0].Why, Readings = { text.Select(x => x.Page!).Aggregate(Under) } };
        }
        if (whole.Page == null) return null;
        whole.Why = $"{pieces.Count} jobs, {whole.Why}";
        var r = Judge(whole, printer);
        return r.Certain && !TwoSales(whole.Page, r) ? (whole, r) : null;
    }

    /// <summary>The next job of this printer, when it came within PartWindow of p (the other half of a receipt sent as two jobs).</summary>
    async Task<Paper?> NextPartAsync(PaperLane lane, Paper p)
    {
        while (true)
        {
            Task arrived;
            lock (_lock)
            {
                if (lane.Waiting.Count > 0)
                    return p.Since.Elapsed - lane.Waiting.Peek().Since.Elapsed <= PartWindow ? lane.Waiting.Dequeue() : null;
                if (lane.Arrived.Task.IsCompleted) lane.Arrived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                arrived = lane.Arrived.Task;
            }
            var left = PartWindow - p.Since.Elapsed;
            if (left <= TimeSpan.Zero || await Task.WhenAny(arrived, Task.Delay(left)).ConfigureAwait(false) != arrived) return null;
        }
    }

    // ---------- reading ----------

    /// <param name="trying">The owner just named digits of this very paper: they count for this reading alone.</param>
    async Task<PaperRead> ReadPaperAsync(Paper p, string printer, bool trying = false)
    {
        var c = p.Content();
        var r = new PaperRead { Why = $"{c.Kind} {c.Why}".Trim() };
        bool drawn = false;
        switch (c.Kind)
        {
            case SpoolKind.Page:
                r.Kind = ReceiptKind.Text;
                if (c.Page != null) r.Readings.Add(c.Page);
                break;
            case SpoolKind.Raw:
                var job = r.Raw = c.Raw ?? Array.Empty<byte>();
                var a = ReceiptAnalyzer.Analyze(job);
                r.Why = $"{a.Format} {a.Reason}";
                r.Kind = a.Kind;
                var letters = new List<TextRun>();
                var drawing = a.HasRaster && a.Kind != ReceiptKind.Unknown ? RasterDecoder.Decode(job, EscPosParser.Parse(job), out letters) : null;
                // The words as pictures and the numbers beside them as letters: the letters alone are a list of numbers, the pictures alone a list of words.
                if (a.Kind == ReceiptKind.Text && !Blind && drawing != null && RasterDecoder.Beside(drawing, letters)) r.Kind = ReceiptKind.Image;
                if (r.Kind == ReceiptKind.Text)
                {
                    (r.CodePage, r.CodeTable) = (a.CodePage, a.CodeTable);
                    // A QR among the text is a command, or a small picture.
                    var codes = a.Codes.ToList();
                    if (drawing != null) codes.AddRange(CodeReader.InPicture(drawing).Where(f => f.Text != null).Select(f => f.Text!));
                    r.Readings.Add(EscPosText.ToPage(a.Lines, codes));
                }
                else if (r.Kind == ReceiptKind.Image)
                {
                    drawn = true;
                    r.Head = a.ImageWidth;
                    p.Form?.Invoke(PaperForm.RawDrawn);
                    await ReadPictureAsync(r, Blind ? null : drawing, printer, letters, trying).ConfigureAwait(false);
                }
                else if (IsPrinterCommand(a) && job.Length < 512) r.Nothing = true; // (a longer one is a picture in a form not known here: it is told of, and Windows is asked for the drawing)
                else r.UnknownFormat = a.Format;
                break;
            case SpoolKind.Picture:
                p.Form?.Invoke(PaperForm.Drawing); // before the OCR, which takes seconds
                ReadOutlines(c, printer, r);
                if (r.Page is { Exact: true })
                {
                    r.Kind = ReceiptKind.Text;
                    if (c.Pictures > 0 && c.Metafiles.Count > 0) r.Pictures = c;
                    break;
                }
                r.Kind = ReceiptKind.Image;
                // Cut by the edge of the paper, where Windows drops the points of the numbers: the OCR would read the same wrong page and confirm it.
                if (c.Cut) { r.Status = "الفاتورة أعرض من الورق: بلا QR"; break; }
                await ReadPictureAsync(r, Blind ? null : Render(c), printer, trying: trying).ConfigureAwait(false);
                break;
        }
        if (c.Kind != SpoolKind.Picture && !drawn)
            p.Form?.Invoke(r.Nothing ? PaperForm.Nothing : c.Kind == SpoolKind.Unreadable ? PaperForm.Unreadable : c.Kind == SpoolKind.Page ? PaperForm.Drawing
                : r.Kind == ReceiptKind.Text ? PaperForm.RawText : PaperForm.RawDrawn);
        return r;
    }

    /// <summary>
    /// The page of a browser: its letters are drawn, each compared with the fonts of this PC. With every number to the dot as in
    /// a font (or as this shop's proven shapes) it is text; with one in doubt, or read only by what all fonts have in common, it
    /// is a reading like an OCR's, which another one must confirm.
    /// </summary>
    void ReadOutlines(SpoolContent c, string printer, PaperRead r)
    {
        if (c.Outlines.Count < 20 || Fonts == null) return;
        var watch = Stopwatch.StartNew();
        var fonts = Fonts();
        fonts.Prepare(TimeSpan.FromSeconds(8)); // once: later pages find it done
        OutlineMemory? shapes;
        if (Trusted(printer))
        {
            shapes = _cfg.Read(x => x.Shapes.TryGetValue(printer, out var m) ? m : null);
            if (shapes == null) _cfg.UpdateSoon(x => x.Shapes[printer] = shapes = new OutlineMemory());
        }
        else lock (_reader) if (!_triedShapes.TryGetValue(printer, out shapes)) _triedShapes[printer] = shapes = new OutlineMemory();
        var read = OutlineReader.Read(c, fonts, shapes);
        r.Why += ", " + read.Why;
        bool text = read.Exact && !read.Letters.Any(l => l.Font == OutlineReader.ByAgreement && (char.IsDigit(l.Char) || ".,:-".Contains(l.Char)));
        _log.Info($"outlines: {(text ? "text" : read.Exact ? "to confirm" : "in doubt")}, {read.Why}, {watch.ElapsedMilliseconds} ms");
        r.Outlines = read;
        // With the few letters the job holds as text (a browser's own header).
        var page = read.Page(c.Page?.Width ?? 0);
        page = new ReceiptPage(c.Page == null ? page.Runs : page.Runs.Concat(c.Page.Runs), page.Source, text && c.Page?.Exact != false, page.Width, c.Codes.Where(q => q.Text != null).Select(q => q.Text!));
        if (page.Runs.Count > 0) r.Readings.Add(page);
    }

    /// <summary>The job's pages drawn one under the other; of a job without metafiles, its pictures and its drawn letters.</summary>
    MonoBitmap? Render(SpoolContent c)
    {
        var pages = c.Metafiles;
        if (pages.Count == 0)
        {
            if (c.Pictures == 0) return OutlineRaster.Draw(c.Outlines);
            // Every picture of the page, or none: a missing one may hold the total.
            return c.Files.Count >= c.Pictures ? PagePictures.Draw(c.Files, c.Outlines, DecodePicture) : null;
        }
        var parts = new List<MonoBitmap>();
        long pixels = 0;
        foreach (var emf in pages)
        {
            var m = RenderMetafile?.Invoke(emf);
            if (m == null) return null;
            if ((pixels += (long)m.Width * m.Height) > OcrText.MaxScaledPixels) return null;
            parts.Add(m);
        }
        if (parts.Count <= 1) return parts.FirstOrDefault();
        var o = new MonoBitmap(parts.Max(m => m.Width), parts.Sum(m => m.Height));
        int y = 0;
        foreach (var m in parts)
            for (int row = 0; row < m.Height; row++, y++) Buffer.BlockCopy(m.Pixels, row * m.Width, o.Pixels, y * o.Width, m.Width);
        return o;
    }

    /// <summary>Nothing on this PC can read a picture.</summary>
    bool Blind => _ocr == null && PrintLetters.Shipped == null;

    /// <summary>Readings of a picture until two agree on a certain sale (OcrPages.ReadAsync).</summary>
    async Task ReadPictureAsync(PaperRead r, MonoBitmap? bmp, string printer, IReadOnlyList<TextRun>? printed = null, bool trying = false)
    {
        if (Blind) { r.Status = "فاتورة صورة: بلا QR"; return; }
        if (bmp == null) { r.Status = "صيغة صورة غير معروفة: بلا QR"; r.UnknownFormat = "picture-undecodable"; return; }
        var watch = Stopwatch.StartNew();
        int read = 0;
        var second = SecondFor(r, printer);
        bool Agreed(ReceiptPage? page)
        {
            if (page == null) return false;
            r.Readings.Add(page);
            read++;
            return OcrPages.Enough(Judge(r, printer), read);
        }
        try
        {
            DigitMemory? digits;
            lock (_reader) digits = MemoryOf(printer) is { } m ? new DigitMemory { Shapes = m.Digits.Shapes.ToList(), Trying = trying } : null;
            await OcrPages.ReadAsync(second, bmp, Agreed, known: digits, printed: printed).ConfigureAwait(false);
        }
        catch (Exception ex) { _log.Error("ocr failed: " + ex.GetType().Name + ": " + ex.Message); }
        // (Passed over is not «every reader has had its say»: the paper stays in doubt.)
        if (read > 0 && second?.Refused != true && !Judge(r, printer).Certain) foreach (var page in r.Readings) page.Done = true;
        if (second?.Used == true) ToldBySecond(second, Judge(r, printer).Certain, printer);
        r.OcrMs = watch.ElapsedMilliseconds;
        if (read > 0) { _log.Info($"ocr: {read} readings, {r.OcrMs} ms ({bmp.Width}x{bmp.Height})"); return; }
        r.NoEngine = true;
        r.Status = "فاتورة صورة: قراءة صور الفواتير غير متاحة على هذا الجهاز، بلا QR";
    }

    /// <summary>What the clock of this PC shows, right or wrong: the POS on it prints the same. It tells a new paper from an old one's reprint.</summary>
    DateTime TillTime => _clock().LocalDateTime;

    // ---------- whose papers these are ----------

    /// <summary>What was learned of printers the owner has not confirmed: in memory only, moved to the config when he does. Guarded by _reader.</summary>
    readonly Dictionary<string, ReaderMemory> _tried = new();
    readonly Dictionary<string, OutlineMemory> _triedShapes = new();
    /// <summary>Less of the shop's own rows than this: another document. (The lab: its receipts have nearly all, others under half.)</summary>
    public const double LooksLikeOurs = 0.5;

    /// <summary>The owner said that this printer prints his receipts.</summary>
    public bool IsReceiptPrinter(string? printer) => printer != null && _cfg.Read(c => c.ReceiptPrinters.Contains(printer));

    /// <summary>A confirmed printer, or a shop on ports, whose printers the owner chose himself.</summary>
    bool Trusted(string printer) => !_cfg.Current.Listen || IsReceiptPrinter(printer);

    /// <summary>From now on this printer's receipts get their slips. What was learned while the owner looked is kept.</summary>
    public void ConfirmPrinter(string? printer)
    {
        if (string.IsNullOrEmpty(printer) || IsReceiptPrinter(printer)) return;
        lock (_reader)
        {
            _tried.TryGetValue(printer!, out var memory);
            _triedShapes.TryGetValue(printer!, out var shapes);
            _cfg.Update(c =>
            {
                c.ReceiptPrinters.Add(printer!);
                if (memory != null) c.Memories[printer!] = memory;
                if (shapes != null) c.Shapes[printer!] = shapes;
                c.SalePrinters.RemoveAll(p => !c.ReceiptPrinters.Contains(p)); // an office printer seen during the setup
            });
            _tried.Remove(printer!);
            _triedShapes.Remove(printer!);
        }
        _log.Info($"the owner confirmed «{printer}» as a receipt printer");
    }

    /// <summary>What is known of a printer's papers, null when nothing is. Under _reader.</summary>
    ReaderMemory? MemoryOf(string printer) => Trusted(printer) ? _cfg.Read(c => c.Memories.TryGetValue(printer, out var m) ? m : null) : _tried.TryGetValue(printer, out var t) ? t : null;

    /// <summary>
    /// What the reader says of a paper now, with what this printer's earlier papers taught it. On a confirmed printer a paper
    /// that does not look like the receipts the owner saw is never certain, however well its numbers add up.
    /// </summary>
    ReadResult Judge(PaperRead read, string printer)
    {
        var r = JudgeNumbers(read, printer);
        if (read.Page == null || !SaleLike(r) || !_cfg.Current.Listen || !IsReceiptPrinter(printer)) return r;
        double alike;
        lock (_reader) alike = MemoryOf(printer) is { } memory ? SmartReader.Alike(read.Page, memory) : 1;
        if (alike >= LooksLikeOurs) return r;
        return new ReadResult
        {
            Unlike = true, Kind = r.Kind, Total = r.Total, TotalCertain = r.TotalCertain, TotalWhy = r.TotalWhy, TotalRow = r.TotalRow, InvoiceNo = r.InvoiceNo,
            InvoiceWhy = $"not like this printer's receipts ({alike.ToString("0.00", CultureInfo.InvariantCulture)})", InvoiceRow = r.InvoiceRow, InvoiceMade = r.InvoiceMade,
            PrintedTime = r.PrintedTime, Old = r.Old,
        };
    }

    ReadResult JudgeNumbers(PaperRead r, string printer)
    {
        if (r.Page == null) return new ReadResult();
        lock (_reader)
        {
            var memory = MemoryOf(printer) ?? NewMemory();
            var now = TillTime;
            var first = ReadPage(r.Page, memory, now);
            if (r.Page.Exact) return first;
            return OcrPages.Judge(r.Readings, first, p => ReadPage(p, memory, now));
        }
    }

    /// <summary>The server counts in dinars (contract v1): money that a paper leaves open («1,500») has three decimals, until a paper shows another habit.</summary>
    static ReaderMemory NewMemory() => new() { Decimals = 3 };

    /// <summary>Changes what the reader knows of this printer; saved with the config once the owner confirmed the printer.</summary>
    void Learn(string printer, Action<ReaderMemory> change)
    {
        try
        {
            lock (_reader)
            {
                if (!Trusted(printer))
                {
                    if (!_tried.TryGetValue(printer, out var mine)) _tried[printer] = mine = NewMemory();
                    change(mine);
                    return;
                }
                _cfg.UpdateSoon(c =>
                {
                    if (!c.Memories.TryGetValue(printer, out var m)) c.Memories[printer] = m = NewMemory();
                    change(m);
                });
            }
        }
        catch (Exception ex) { _log.Warn("reader memory: " + ex.GetType().Name); }
    }

    /// <summary>Not a sale by itself, and not clearly something else: a receipt's head (its number, no money yet) or its body.</summary>
    static bool MayBeAPart(ReadResult r) => !r.Certain && !r.Old
        && (r.Kind is PaperKind.Sale or PaperKind.Unknown || (r.Kind == PaperKind.Other && r.InvoiceNo != null && !r.InvoiceMade));

    /// <summary>
    /// The two papers as one, only when neither is a certain sale alone and the join is. Two totals or two invoice numbers
    /// are two receipts, never a header and a body.
    /// </summary>
    (PaperRead Read, ReadResult Result)? JoinParts(PaperRead a, ReadResult ra, PaperRead b, string printer)
    {
        if (a.Page == null || b.Page == null || a.Kind != b.Kind) return null;
        var rb = Judge(b, printer);
        if (!MayBeAPart(rb)) return null;
        // An amount without any evidence is only a guess («King Street 12»), not a total.
        static bool Says(ReadResult r) => r.Total != null && (r.TotalCertain || r.TotalWhy.Length > 0);
        if (Says(ra) && Says(rb) && ra.Total != rb.Total) return null;
        if (ra.InvoiceNo != null && rb.InvoiceNo != null && !ra.InvoiceMade && !rb.InvoiceMade && ra.InvoiceNo != rb.InvoiceNo) return null;
        var whole = new PaperRead
        {
            Kind = a.Kind, Why = a.Why + " + " + b.Why, Raw = b.Raw, CodePage = a.CodePage ?? b.CodePage, CodeTable = a.CodeTable ?? b.CodeTable,
            // Each reading of the head with the same kind of reading of the body (each kind has its own unit).
            Readings = a.Readings.GroupBy(x => x.Source).SelectMany(g => g.Zip(b.Readings.Where(y => y.Source == g.Key), Under)).ToList(),
            OcrMs = a.OcrMs == null ? null : a.OcrMs + (b.OcrMs ?? 0),
        };
        var r = Judge(whole, printer);
        return r.Certain ? (whole, r) : null;
    }

    static ReceiptPage Under(ReceiptPage a, ReceiptPage b)
    {
        if (a.Runs.Count == 0) return b;
        double gap = a.Runs.Max(r => r.Y + 2 * r.Height);
        double top = b.Runs.Count == 0 ? 0 : b.Runs.Min(r => r.Y);
        return new ReceiptPage(a.Runs.Concat(b.Runs.Select(r => new TextRun(r.Text, r.X, r.Y - top + gap, r.Width, r.Height, r.Bold) { Sure = r.Sure, Torn = r.Torn })),
            a.Source, a.Exact && b.Exact, Math.Max(a.Width, b.Width), a.Codes.Concat(b.Codes)) { Done = a.Done || b.Done };
    }

    // ---------- after reading ----------

    static bool SaleLike(ReadResult r) => r.Kind == PaperKind.Sale || (r.Kind == PaperKind.Unknown && r.Total != null);

    async Task HandlePaperAsync(Paper p, PaperRead read, ReadResult r, string printer, PaperLane lane, TaskCompletionSource<bool> placed)
    {
        var rec = RecordOf(new KeptPaper { Paper = p, Read = read, Printer = printer, Lane = lane }, r);
        try { await JudgePaperAsync(p, read, r, printer, lane, rec, placed).ConfigureAwait(false); }
        catch (Exception ex)
        {
            rec.Status = "خطأ داخلي: بلا QR";
            _log.Error("paper: process failed: " + ex);
            await ReportAsync("error", "crash", "process paper: " + ex.GetType().Name + ": " + ex.Message).ConfigureAwait(false);
        }
        finally { placed.TrySetResult(true); }
        _log.Info($"paper: {PaperSummary(read, r)}: {(rec.QrPrinted ? "qr" : rec.Watched ? "watched" : "no qr")}");
        if (!read.Nothing)
            try { Days?.Paper(rec.At.DateTime, _version + EnginePack.Running, !rec.NonReceipt, r.Certain, rec.OcrMs ?? 0); } catch (Exception ex) { _log.Warn("day not counted: " + ex.GetType().Name); }
        if (rec.Watched && !read.Nothing)
            try { Watch?.Add(rec, _version + EnginePack.Running); } catch (Exception ex) { _log.Warn("watch not written: " + ex.GetType().Name); }
        bool paired = _cfg.Current.Paired;
        var care = SelfCare.Step.None;
        if (!rec.NonReceipt && !rec.Unconfirmed && !rec.Copy && !rec.Watched) Count(c =>
        {
            c.TodayReceipts++;
            if (rec.Registered) c.TodayRegistered++;
            else if (paired && !r.Old && rec.Status != StatusCashier && rec.Status != StatusVoided && rec.Status != StatusSmall) c.TodayNotRegistered++;
            if (rec.QrPrinted) c.TodayQr++;
            // Asked for a QR and got none: a receipt of this day that the shop's customer stands with.
            else if (paired && c.QrEnabled && !r.Old && rec.Status != StatusCashier && rec.Status != StatusVoided && rec.Status != StatusSmall)
                Add(c, rec.Missed ??= !r.Certain ? Missed.Error : rec.Status.StartsWith("رفضها", StringComparison.Ordinal) ? Missed.Refused
                    : r.Total is < MinAmount or > MaxAmount ? Missed.OutOfRange : Missed.Late);
            else return;
            care = Watched(c, rec, printer, (int)Math.Min(p.Read?.Took ?? 0, 600_000));
        });
        if (care != SelfCare.Step.None) _ = Task.Run(() => CareAsync(care));
        if (rec.QrPrinted && r.Certain && !rec.Unconfirmed) KeepInk(printer, read.Page);
        try { ReceiptProcessed?.Invoke(rec); }
        catch (Exception ex) { _log.Error("paper: its listener failed: " + ex.GetType().Name + ": " + ex.Message); }
        p.Done.TrySetResult(rec);
        ReserveSeqs();
        if (rec.Registered) await RefillPoolAsync().ConfigureAwait(false);
    }

    async Task JudgePaperAsync(Paper p, PaperRead read, ReadResult r, string printer, PaperLane lane, ReceiptRecord rec, TaskCompletionSource<bool> placed)
    {
        if (read.Nothing) { rec.Status = StatusCommand; return; }
        var cfg = _cfg.Current;
        if (!Trusted(printer))
        {
            // Maybe the shop's receipt, maybe a pay slip of the office: the owner is shown it, and nothing of it leaves this method.
            placed.TrySetResult(true);
            rec.Unconfirmed = true;
            rec.Unsure = read.Page != null && !rec.NonReceipt && !r.Certain;
            rec.Status = rec.NonReceipt ? KindStatus(r) : read.Page == null ? read.Status : "لم يؤكد صاحب المحل هذه الطابعة بعد: بلا QR";
            if (read.NoEngine) SetProblem(Problems.OcrUnavailable, _ocr?.Failure);
            if (cfg.LastPrintKind != read.Wire && read.Page != null && SaleLike(r)) _cfg.UpdateSoon(c => c.LastPrintKind = read.Wire);
            return;
        }
        if (cfg.LastPrintKind != read.Wire && read.Page != null && SaleLike(r)) _cfg.UpdateSoon(c => c.LastPrintKind = read.Wire);
        if (!r.Certain) placed.TrySetResult(true); // nothing will print: the next paper goes on
        if (cfg.Watching)
        {
            placed.TrySetResult(true);
            rec.Watched = true;
            rec.Status = rec.NonReceipt ? KindStatus(r) : read.Page == null ? read.Status : r.Old ? "نسخة من فاتورة سابقة" : IsCopy(printer, r, (_, _) => false) ? Twin() : r.Certain ? $"قرئت: المجموع {r.Total:0.000}" : UnsureStatus(r);
            if (r.Certain && !rec.Copy) lock (_slips) _slips[printer] = new LastSlip { Sale = r, At = _now() };
            if (read.Page != null && !rec.NonReceipt && !r.Certain && !r.Old && !r.Unlike) KeepCase(read.Page, r, r.TotalCertain ? Missed.UnsureNumber : Missed.UnsureTotal, printer);
            string Twin() { rec.Copy = true; return "نسخة ثانية من الفاتورة نفسها"; }
            return;
        }
        if (!cfg.Paired) { rec.Status = "الجهاز غير مربوط بالمحل"; return; }
        if (read.Page == null)
        {
            rec.Status = read.Status;
            rec.Missed = Missed.Unreadable;
            if (read.NoEngine)
            {
                SetProblem(Problems.OcrUnavailable, _ocr?.Failure);
                await ReportAsync("warn", "other", "picture receipt: no OCR engine (" + read.Why + ")").ConfigureAwait(false);
            }
            else await ReportUnknownFormatAsync(read.UnknownFormat ?? "spool", read.Why, read.Raw ?? Array.Empty<byte>()).ConfigureAwait(false);
            return;
        }
        if (read.Kind == ReceiptKind.Image) ClearProblem(Problems.OcrUnavailable);
        if (rec.NonReceipt)
        {
            rec.Status = KindStatus(r);
            // The cook's ticket of the sale before it: when it was faster than the slip, the slip goes behind it (Ali, 31 Dec 2026).
            if (r.Kind == PaperKind.Kitchen)
                lock (_slips)
                    if (_slips.TryGetValue(printer, out var sale) && (_now() - sale.At).Duration() <= CopyWindow)
                        sale.Copy = (url, slip) => p.Place(new Slip(url, slip, sale.Sale.InvoiceMade ? null : ReceiptExtractor.CleanInvoice(sale.Sale.InvoiceNo ?? ""), read.TakesEscPos) { Ink = InkOf(printer, null) });
            return;
        }
        if (r.Unlike)
        {
            // We hear that it happened (a shop may have changed its receipt), never what stands on it.
            rec.Status = "لا تشبه فواتير المحل: بلا QR";
            rec.Missed = Missed.Unlike;
            rec.Unsure = true;
            await ReportAsync("info", "other", "a paper unlike the shop's receipts: " + PaperSummary(read, r)).ConfigureAwait(false);
            return;
        }
        // The first papers that look like a sale, as rows with places (never another document of this PC).
        byte[]? rows = null;
        if (cfg.SamplesSent < FirstSamples)
        {
            _cfg.UpdateSoon(c => c.SamplesSent++);
            rows = SampleOf(read.Page);
        }
        if (r.Certain && TwoSales(read.Page, r))
        {
            placed.TrySetResult(true);
            rec.Status = "أكثر من فاتورة في مستند واحد: بلا QR";
            rec.Missed = Missed.Several;
            return;
        }
        bool Behind(string url, byte[] slip) => p.Place(new Slip(url, slip, r.InvoiceMade ? null : ReceiptExtractor.CleanInvoice(r.InvoiceNo ?? ""), read.TakesEscPos) { Ink = InkOf(printer, read.Page) });
        if (r.Old) rec.Status = "نسخة من فاتورة سابقة: بلا QR";
        else if (IsCopy(printer, r, Behind))
        {
            placed.TrySetResult(true);
            rec.Copy = true;
            rec.Unsure = false;
            rec.Status = "نسخة ثانية من الفاتورة نفسها: كودها مع الأولى";
        }
        else if (r.Certain && ReceiptExtractor.CleanInvoice(r.InvoiceNo ?? "") is { Length: > 0 and <= 40 } invoice)
        {
            lane.Unsure = 0;
            invoice = OneName(read.Page, r, invoice);
            if (!cfg.QrEnabled) placed.TrySetResult(true);
            await RegisterAsync(new Sale
            {
                InvoiceNo = invoice, Total = Math.Round(r.Total!.Value, 3), Printed = r.PrintedTime, Kind = read.Wire, Summary = PaperSummary(read, r),
                OwnPage = true, Quick = true, CodePage = read.CodePage, CodeTable = read.CodeTable, Head = read.Head,
                Print = (url, slip) =>
                {
                    var last = new LastSlip { Sale = r, At = _now(), Url = url, Bytes = slip };
                    bool ok = Behind(url, slip);
                    lock (_slips) _slips[printer] = last;
                    placed.TrySetResult(true); // the next paper may be read
                    return ok || Later(printer, last);
                },
            }, rec, null).ConfigureAwait(false);
        }
        else
        {
            rec.Status = UnsureStatus(r);
            KeepCase(read.Page, r, r.TotalCertain ? Missed.UnsureNumber : Missed.UnsureTotal, printer);
            rec.Missed = r.TotalCertain ? Missed.UnsureNumber : Missed.UnsureTotal;
            SetProblem(read.Kind == ReceiptKind.Image ? Problems.ImageUnreadable : Problems.ParseFailed);
            rec.Unsure = true;
            if (++lane.Unsure >= AskAfter) await AskOwnerAsync(read, r, printer).ConfigureAwait(false);
            await ReportAsync("warn", "parse_failed", PaperSummary(read, r), SampleOf(read.Page)).ConfigureAwait(false);
        }
        if (rows != null) await ReportAsync("info", "sample", PaperSummary(read, r), rows, force: true).ConfigureAwait(false);
    }

    // ---------- the POS prints two copies ----------

    /// <summary>The last slip of a printer, and the paper of the same sale that came right behind it: a copy of the receipt, or the cook's ticket.</summary>
    sealed class LastSlip
    {
        public ReadResult Sale = new();
        public string Url = "";
        public DateTimeOffset At;
        public byte[] Bytes = Array.Empty<byte>();
        public volatile Func<string, byte[], bool>? Copy;
    }

    /// <summary>How long a slip waits for the paper that went before it to be read.</summary>
    internal static TimeSpan LaterFor = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Another paper went before this slip. When it is of the same sale (its copy, the cook's ticket, one after the other), the slip goes
    /// behind it; never behind another sale.
    /// </summary>
    bool Later(string printer, LastSlip last)
    {
        Func<string, byte[], bool>? tried = null;
        for (var since = Stopwatch.StartNew(); since.Elapsed < LaterFor; Thread.Sleep(20))
        {
            lock (_slips) if (!_slips.TryGetValue(printer, out var now) || now != last) return false; // another sale has its slip there
            var next = last.Copy;
            if (next == null || next == tried) continue;
            tried = next;
            if (!next(last.Url, last.Bytes)) continue;
            _log.Info("the slip goes behind the next paper of the same sale");
            return true;
        }
        // (A copy that comes later still gets a slip of its own.)
        lock (_slips) if (_slips.TryGetValue(printer, out var mine) && mine == last) _slips.Remove(printer);
        return false;
    }

    /// <summary>Per printer; its own lock.</summary>
    readonly Dictionary<string, LastSlip> _slips = new();
    /// <summary>The same sale on the same printer within this long is the POS's second copy; later it is a reprint someone asked for, and gets the same QR.</summary>
    public static readonly TimeSpan CopyWindow = TimeSpan.FromSeconds(30);

    /// <summary>
    /// One sale, one slip: the paper repeats the sale that this printer's last slip was printed for. Without a printed number: its
    /// total, and its minute or the next one (two copies may stand on both sides of a full minute, and got two codes).
    /// </summary>
    bool IsCopy(string printer, ReadResult r, Func<string, byte[], bool> place)
    {
        lock (_slips)
        {
            if (!_slips.TryGetValue(printer, out var last) || r.Total == null || r.Total != last.Sale.Total || (_now() - last.At).Duration() > CopyWindow) return false;
            bool same = r.InvoiceMade && last.Sale.InvoiceMade ? r.InvoiceNo == last.Sale.InvoiceNo || r.PrintedTime is { } a && last.Sale.PrintedTime is { } b && (a - b).Duration() <= TimeSpan.FromMinutes(1)
                : r.InvoiceNo != null && r.InvoiceMade == last.Sale.InvoiceMade && r.InvoiceNo == last.Sale.InvoiceNo;
            if (!same) return false;
            last.Copy = place;
            return true;
        }
    }

    /// <summary>
    /// A slip that had its place did not come out after all. When the paper that went before it was the copy of its own receipt or the
    /// cook's ticket, it goes behind that. Else its customer has no QR.
    /// </summary>
    public void SlipLost(string? printer = null)
    {
        LastSlip? last = null;
        if (printer != null) lock (_slips) _slips.TryGetValue(printer, out last);
        try { if (last != null && Later(printer!, last)) return; }
        catch (Exception ex) { _log.Warn("slip behind the copy: " + ex.GetType().Name); }
        CountLost(printer);
    }

    static string UnsureStatus(ReadResult r) => r.TotalWhy == OcrPages.Disagree ? "قراءتا الصورة مختلفتان: بلا QR"
        : !r.TotalCertain && r.Name == PaperName.Conflict ? "على الفاتورة مجموعان مختلفان: بلا QR"
        : !r.TotalCertain ? "لم يتأكد البرنامج من المجموع: بلا QR" : "لم يتأكد البرنامج من رقم الفاتورة: بلا QR";

    /// <summary>What the watch and the cases are written to; null: nowhere (tests, a PC without the folder).</summary>
    public WatchLog? Watch { get; init; }
    public CaseBook? Cases { get; init; }
    public DayBook? Days { get; init; }
    /// <summary>The name of a printer's driver («XP-80C»): the same trouble on two drivers is two cases.</summary>
    public Func<string, string>? DriverOf { get; init; }

    void KeepCase(ReceiptPage page, ReadResult r, string cause, string printer, (decimal, string?)? truth = null)
    {
        if (Cases == null) return;
        try { Cases.Add(page, r, cause, _version + EnginePack.Running, DriverOf?.Invoke(printer) ?? "", truth); }
        catch (Exception ex) { _log.Warn("case not kept: " + ex.GetType().Name); }
    }

    static string KindStatus(ReadResult r) => r.Name switch
    {
        PaperName.Quote => "ليست فاتورة بيع (عرض سعر): بلا QR",
        PaperName.DeliveryNote => "ليست فاتورة بيع (إذن تسليم): بلا QR",
        PaperName.Training => "ليست فاتورة بيع (تجربة أو تدريب): بلا QR",
        PaperName.Deposit => "ليست فاتورة بيع (عربون): بلا QR",
        PaperName.Unpaid => "ليست فاتورة بيع (لم تُدفع بعد): بلا QR",
        PaperName.Void => "ليست فاتورة بيع (ملغاة): بلا QR",
        PaperName.Packing => "ليست فاتورة (طلب تجهيز): بلا QR",
        _ => KindStatus(r.Kind),
    };

    static string KindStatus(PaperKind kind) => kind switch
    {
        PaperKind.Refund => StatusRefund,
        PaperKind.Report => StatusReport,
        PaperKind.PreBill => StatusPreBill,
        PaperKind.Kitchen => StatusKitchen,
        _ => "ليست فاتورة بيع: بلا QR",
    };

    static string PaperSummary(PaperRead read, ReadResult r)
    {
        string Sure(bool certain, bool any, string why) => (certain ? "certain" : any ? "unsure" : "none") + (why.Length > 0 ? " (" + why + ")" : "");
        return $"{read.Why}, rows {read.Page?.Rows.Count ?? 0}, kind {r.Kind}{(r.Old ? ", old" : "")}, total {Sure(r.TotalCertain, r.Total != null, r.TotalWhy)}, "
            + $"invoice {Sure(r.InvoiceCertain, r.InvoiceNo != null, r.InvoiceWhy)}{(r.InvoiceMade ? " made" : "")}";
    }

    /// <summary>The paper's rows with the place of each piece (x,y,width,height, b = bold), mobile numbers hidden.</summary>
    static byte[] SampleOf(ReceiptPage page)
    {
        string N(double v) => Math.Round(v, 1).ToString(CultureInfo.InvariantCulture);
        var o = new StringBuilder($"page {page.Source} width {N(page.Width)}\n");
        foreach (var row in page.Rows)
        {
            foreach (var r in row) o.Append($"{N(r.X)},{N(r.Y)},{N(r.Width)},{N(r.Height)}{(r.Bold ? "b" : "")}:{ScrubLine(r.Text)}\t");
            o.Append('\n');
        }
        return Encoding.UTF8.GetBytes(o.ToString());
    }

    // ---------- the owner teaches the reader ----------

    /// <summary>Sends this paper's rows to the owner's dashboard («تأكيد الحقول»), unless one is waiting there already.</summary>
    async Task AskOwnerAsync(PaperRead read, ReadResult r, string printer)
    {
        var ask = Confirmation(read, r, printer);
        bool send = false;
        lock (_lock)
        {
            _pending = ask;
            if (_remote == null) { _remote = ask; _remoteSent = false; _remoteProblem = null; send = true; }
        }
        if (!send) return;
        _log.Info($"{AskAfter} unsure papers in a row: asking the owner");
        await SendFieldsAsync().ConfigureAwait(false);
    }

    /// <summary>The owner's rows for a paper of the queue. Null on success, else the Arabic reason.</summary>
    string? TeachReader(FieldConfirmation p, int invoiceRow, int totalRow)
    {
        if (totalRow < 0 || totalRow >= p.Page!.Rows.Count || !p.Lines[totalRow].Any(char.IsDigit)) return "اختر السطر الذي فيه مجموع الفاتورة.";
        if (invoiceRow >= p.Page.Rows.Count || (invoiceRow >= 0 && !p.Lines[invoiceRow].Any(char.IsDigit))) return "اختر السطر الذي فيه رقم الفاتورة.";
        bool taught = false;
        Learn(p.Printer ?? "", m => taught = SmartReader.Teach(p.Page, invoiceRow, totalRow, m, TillTime));
        if (!taught) return "لم يجد البرنامج رقماً في أحد السطرين. اختر سطر المجموع وسطر رقم الفاتورة كما طُبعا.";
        Answered();
        _log.Info($"the owner showed the reader the fields (invoice row {invoiceRow}, total row {totalRow}, of {p.Lines.Count})");
        _ = ReportAsync("info", "other", "the owner showed the reader the fields", force: true);
        return null;
    }

    // ---------- shadow: a shop still on ports ----------

    /// <summary>
    /// After an old-path receipt is done: SmartReader reads it too and only counts are kept (same, different, only new,
    /// only old), reported once a day. It changes nothing of what was printed or registered.
    /// </summary>
    /// <param name="old">What the old extractor was sure of; null when it would not register this paper.</param>
    async Task ShadowAsync(IReadOnlyList<string> lines, bool ocr, string? printer, ExtractResult? old)
    {
        if (lines.Count == 0 || !_cfg.Current.Paired) return;
        string? report = null;
        try
        {
            var page = ocr ? ReceiptPage.FromLines(lines, "ocr", exact: false) : EscPosText.ToPage(lines);
            string key = printer ?? "", day = _now().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            lock (_reader)
            {
                var now = TillTime;
                var memory = _cfg.Read(c => c.Memories.TryGetValue(key, out var m) ? m : null) ?? NewMemory();
                var r = ReadPage(page, memory, now);
                Learn(key, m => SmartReader.Remember(page, r, m, now));
                _cfg.UpdateSoon(c =>
                {
                    if (c.ShadowDay != day)
                    {
                        if (c.ShadowDay != null && c.ShadowSame + c.ShadowDifferent + c.ShadowOnlyNew + c.ShadowOnlyOld > 0)
                            report = $"shadow {c.ShadowDay}: same {c.ShadowSame}, different {c.ShadowDifferent}, only new {c.ShadowOnlyNew}, only old {c.ShadowOnlyOld}";
                        c.ShadowDay = day;
                        c.ShadowSame = c.ShadowDifferent = c.ShadowOnlyNew = c.ShadowOnlyOld = 0;
                    }
                    if (old == null) { if (r.Certain) c.ShadowOnlyNew++; }
                    else if (!r.Certain) c.ShadowOnlyOld++;
                    else if (Math.Round(old.Total!.Value, 3) == Math.Round(r.Total!.Value, 3)
                        && ReceiptExtractor.CleanInvoice(old.InvoiceNo!) == ReceiptExtractor.CleanInvoice(r.InvoiceNo!)) c.ShadowSame++;
                    else c.ShadowDifferent++;
                });
            }
        }
        catch (Exception ex) { _log.Warn("shadow: " + ex.GetType().Name); }
        if (report != null) await ReportAsync("info", "other", report, force: true).ConfigureAwait(false);
    }
}
