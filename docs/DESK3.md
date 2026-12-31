# Desk 3: a till anywhere, installed by its owner

Goal (Ali, 25 Dec 2026): a shop we never visit, in any country, installs Desk alone in five minutes, and Desk
understands whatever receipt its POS prints. Today an install takes hours and visits, for two reasons: we sit in
the middle of the printing (ports, hidden queues, drivers), and we read words in a picture the driver made.

## Three ideas
1. **Listen, never stand in the middle.** Windows keeps every print job in its queue. Desk asks it to keep the job a
   moment longer (`PRINTER_ATTRIBUTE_KEEPPRINTEDJOBS`), reads it, and removes it. No port, no hidden queue, no driver, no
   PowerShell. If Desk is closed or broken, printing goes on exactly as before Desk.
2. **Read the text before it becomes a picture.** The job in the queue is still the POS's own drawing: real characters
   with real positions. OCR is the last resort, only for a POS that prints a picture.
3. **Understand the arithmetic, not the words.** The total is the number the items add up to, that paid minus change
   gives, that net plus tax gives. The invoice number is the number that grows between two receipts. This works in any
   language, with any label, or none.

Proved in the lab (GitHub `lab/spool`, real Windows Server 2022 and 2025, 25 Dec 2026):
- GDI+, GDI, ANSI 1256, RDLC-style metafile, the Internet Explorer control and Java, on a v3 driver: the exact text and
  every position came back from the spool file (EMF), letter by letter. On v4 drivers the same from XPS.
- Chrome and Edge print letters as outlines (a path per letter), and a metafile on a v4 driver becomes small pictures:
  these need the picture path (render the spool file large and clean, then OCR), never a driver's 203 dpi raster.
- A live watcher read each job 1 to 4 ms after it was spooled and queued a slip right behind its receipt, three receipts
  back to back, leaving nothing in the queue.
- A raw socket (administrator, no driver) saw what this PC sends to a printer's own IP address.

## Rules that never bend
- A wrong award is worse than a missing one. The reader says "certain" only with proof; otherwise no QR and a report.
- Printing never waits for us and never fails because of us.
- Existing shops (2.x, on DAYMAN ports, fields confirmed) keep working exactly as today until Ali moves them. The old
  extractor stays unchanged. In them the new reader only runs in the shadow and reports counts.
- This repository is public: no shop's receipt, name, phone or key, no dataset, ever. Synthetic data only.
- Windows 7 SP1 to 11, x86 and x64, .NET Framework 4.8. No new package. PowerShell only where Windows has no API.
- Arabic UI, masculine, Latin digits. Code and comments in English, plain and short, in the style of the files around.

## Parts and who owns what
| Part | Files | Branch |
| --- | --- | --- |
| Shared model | `Core/Reading/ReceiptPage.cs`, `ReadResult`/`ReaderMemory` in `Core/Reading/SmartReader.cs` | `desk3` |
| D3-1 Reader | `Core/Reading/*` | `desk3-reader` |
| D3-2 Capture | `Core/Capture/*` (EMFSPOOL, EMF, XPS to `ReceiptPage`), `App/Spool*.cs`, slip printing, agent wiring | `desk3-capture` |
| D3-3 Receipt lab | `desk/tests/ReceiptLab/*` (generator, bench, public datasets on the runner), `.github/workflows/lab.yml` | `desk3-lab` |
| D3-4 Setup and doctor | `App/AutoSetup*.cs`, `Core/Doctor*.cs`, `setup/setup.cpp` | `desk3-setup` |

`ReceiptPage` is the only thing capture and reading share. Text in it is what the eye sees, in reading order: capture
rebuilds each row from the place of every letter, so a POS that sends Arabic reversed, shaped or letter by letter gives
the same row. Merge order: reader, lab, capture, setup. Everything meets on `desk3`; nothing goes to `master` (which
releases) before the reviewer approves and Ali says so.

## D3-1 Reader: `SmartReader.Read(page, memory, now)`
Evidence, strongest first. A tax QR's total (ZATCA TLV and its look-alikes). Items that add up (a column of amounts
over contiguous rows). Net plus tax at a known rate, subtotal minus discount plus service or delivery, cash rounding
(a printed rounding amount). Paid minus change. The same amount repeated. Biggest or boldest amount near the end. A
total word in any of the lexicon's languages. Against: words for subtotal, tax, discount, change, paid, quantity.
- Money is parsed by the page's own habit: decimals 0, 2 or 3; `.`, `,`, `٫`, `٬`, space or `'`; Arabic-Indic, Persian,
  Devanagari and Bengali digits; the currency glued before or after; negative as `-`, trailing `-` or brackets.
- The payable amount wins: after discount, tax and rounding, before cash and change.
- `TotalCertain` needs an arithmetic proof plus a word, a second independent proof, or a learned place that agrees.
  A learned place that disagrees with the arithmetic is not certain.
- Invoice number: a labelled number (many languages), a barcode or tax-QR value that is also printed; checked against
  memory: a number that stays the same on two different sales is not it. No label: the number that grows by small steps
  over 3 or more papers at the same place. None: `InvoiceMade`, a short hash of the sale's own content without reprint
  marks, so the same paper gives the same number and a different sale another.
- Memory (per printer, small, JSON): the places (static text of the row with its numbers removed, and position) that
  held the proven total and the number, the last numbers, the static text of a sale paper. A layout that changes is
  learned again by itself.
- Not a sale: refund, end-of-day report, kitchen ticket, pre-bill, quotation, by words, by negative totals, by many
  unrelated totals, or because the paper is not the sale paper it learned. A paper whose printed day is not today is a
  reprint (`Old`).
- OCR pages (`Exact` false): one misread digit must never pass. Arithmetic and the expected next number may confirm a
  read, or repair one digit only when exactly one repair fits all equations; otherwise not certain.

## Receipts that arrive as pictures (26 Dec 2026)
- `PictureClean` takes away what is no letter: frames and table lines (also ones the text touches), a grey ground, dotted lines; white on
  black becomes black on white, a row or one cell. `PictureText` finds rows and pieces from the ink itself (a till's picture is drawn by a
  program: straight and clean) and `PrintLetters` reads each piece: a small network of our own (`letters.bin`, 300 KB, plain C#, no package,
  no internet), trained on open fonts and invented text only (`tests/ReceiptLab/pictures/letters`, workflow `letters`).
- A number is `Sure` when two looks agree, every digit is clear, no shape among them was left unread, and the equal shapes of the page were
  read as one digit (`DigitShapes`). `Torn`: it may be a part of a number, never certain. Mixed codes with O, 0, I or 1 are not sure.
  One reading whose total and number are sure is enough (`ReadResult.Clear`); else Tesseract must say the same.
- `DigitMemory`: the digits of a proven total are remembered per printer.
- `CodeReader` decodes QR, Code 128 and Code 39 (bitmap, drawn squares, ESC/POS commands). Text for `TaxCodes` only: no link is opened, and a
  code alone never makes a sale. The JoFotara layout is not published: a real one is needed.
- `SmartReader.Meet`: a new design of the shop is adopted after three certain sales with its name, printed that minute, with a growing number.
- Measured on 60 invented shops and fonts never used in development (720 pictures): right 23.8% before, about 60% now; wrong among the certain
  9.8% before, 0.3 to 0.5% now. With perfect letters the reader itself reaches about 91% on such shops (`-truth`): the rest is the letters.
- PaddleOCR (PP-OCRv5 Arabic) against ours on the same pieces: Latin numbers 100 / 96.6%, Arabic words 52 / 79%, Arabic digits 41 / 75%. Not taken.
- Weak: Arabic digits, pale print, letters the printer doubles.

## D3-2 Capture
- `DeskConfig.Listen` switches a shop from ports to listening; `Runtime.Listen()` moves it (its printers go back to their own
  ports first). Off by default: a shop on ports keeps the old path, unchanged.
- Only receipt printers (`DeskConfig.ReceiptPrinters`): the owner says in the setup, or later with «إضافة طابعة فواتير أخرى», that
  two papers of a printer are his receipts. Until then they are only shown to him: no slip, no registration, no sample, no
  report, and what the reader learns stays in memory. Afterwards no other printer is read and its settings go back. The exception (31 Dec 2026): a printer that
  is new on this PC, or any when the confirmed ones are gone, is looked at in memory only; two different sales known as the shop's own, which no
  confirmed printer had, make it a receipt printer too (`DeskAgent.FollowTheTill`). Every case of a till: `docs/COMPATIBILITY.md`.
- On a receipt printer a right sum is not enough: a paper that shares less than half of the rows known from the owner's sales
  (`SmartReader.Alike`) is another document (a pay slip, a supplier's invoice). It is never certain, teaches nothing, and we
  hear only that it happened. Cost in the lab (300 invented shops, owner looks at 2): 1.1% fewer receipts read.
- `SpoolWatcher` (App): every local printer that puts ink on paper (`QueueFilter`), also one plugged in later, until the first
  is confirmed; a printer of another PC is only named («shared from PC X»). How a printer was is saved in the config (`Listened`) before it is changed, and
  `Disarm` puts back exactly that on «إيقاف», «خروج», uninstall and Windows shutdown. One thread: change notifications and a 1 s
  poll; it reopens its handles after a spooler restart. It reads `"<printer>,Job <id>"` once the job is spooled and hands jobs on
  in print order; it removes only jobs that printed with nothing wrong. A shop that keeps its printed documents itself keeps them.
- «Print directly» is switched off (Windows keeps no job then). «Enable advanced printing features» off (`RAW_ONLY`, as one
  maker ships it) loses the text before the queue: it is switched on once, only after a drawn job came without its text, and put
  back for good when the next job is no better or fails. A POS that sends ESC/POS text itself is never touched.
- `SpoolReader` (Core): bytes to RAW ESC/POS, or pages of runs, or "picture needed" with the outlines and the pages as EMF.
  Glyph numbers become characters with the same font on the same PC (`GdiGlyphMap`), or the font inside the job.
- `DeskAgent.Papers` (Core), one lane per printer, strictly in order. RAW text: `EscPosText` puts each character in its column and
  reads the rows back (Arabic sent turned, shaped or in reading order gives the same paper). Outlines: `OutlineReader`, and only a
  page it calls exact, with every number in one font of this PC, is text. Anything else is drawn large in black and white
  (`MetafileRenderer`; the letters of a v4 job by `OutlineRaster`) and read by the OCR, up to five times: the page, then each
  number again on its own as digits only (`OcrPages`), at two or three sizes. Two certain readings must give the same sale and
  none may disagree. A page cut by the edge of the paper is never certain: Windows drops the points of its numbers there, and
  the OCR would see the same. On a picture no number is made for a paper that holds one nothing explains. A paper that is not certain waits up to 3 s for the next job; the two are read as one only when
  just the join is a certain sale.
- Certain: the same registration as the old path (`RegisterAsync`). Three sale-like papers in a row that stay unsure: the
  owner's dashboard gets the rows (`/fields`), and his choice teaches the reader. Reports carry rows with places of papers that
  look like a sale, never of another document, never the spool file.
- Slip: a job of ours begun and paused, written to its end, moved to the place right behind its receipt (`SetJob`, `Position`), and
  let go when nothing can print between the two (below). A higher priority puts slips before their receipts: never use it. When a
  newer paper went already, the paused slip is deleted: no slip rather than one under another receipt. ESC/POS
  bytes when the POS or the driver speaks ESC/POS (`DriverSlip` lets the driver draw a small page into a file, once per printer,
  no paper); otherwise the slip is drawn through the driver. No disk write comes before a slip: its signed number was reserved on
  disk before (`SeqReserved`).
- The watchdog task (SYSTEM, every minute) starts the program again when it died, not after the owner's «خروج»; while it stays
  dead it removes the printed jobs Windows kept.
- Shadow: in a shop on ports the new reader also reads each receipt after everything is done and only counts (same, different,
  only new, only old); one report a day.
- End to end on real Windows: `desk/tests/SpoolE2E`, `.github/workflows/spool-e2e.yml` (Server 2022 and 2025, Windows 11 on ARM).
  The ARM runner has only the PCL6 class driver, which refuses every RAW job (event 372) with or without Desk: the test says SKIP
  and its tills print the same receipts by drawing.
- Next, not built: a POS that sends receipts straight to a printer's IP from this PC (`App/PrinterTap.cs`: a raw socket with
  `SIO_RCVALL` rebuilds each TCP stream to port 9100-9109 as one job, and the slip goes to the same IP before the next stream).
  The lab saw such bytes on Windows Server.
- A job is read once (`Listed`: the list is asked for and noted under one lock; `Handed`: number and time sent). A slip is let go
  only after one more look that no newer paper went, and an answer that took over 8 ms is asked again.
- Known limits: when Windows begins a newer paper in the same moment a slip is let go, the slip may lie under it (its invoice
  number and amount are printed on it). A picture inside an XPS job (a v4 driver) is not read; a printer faster than the program (a receipt of a few
  hundred bytes with the next one right behind it) may leave a receipt without its slip.

## D3-4 Setup and doctor
- The owner downloads `DaymanDeskSetup-<CODE>.exe` from his dashboard. The code in the name pairs the till: nothing to
  type (`setup.cpp` finds it in renamed copies too). It lives 7 days and works once; without one the window asks for a code.
- One window (`SetupForm`, `AutoSetup`, `SetupSteps`): the shop's name, two receipts of one printer, «هل هما فاتورتا بيع
  لزبائنك؟» (this confirms the printer, and the newest receipt gets its slip), «هل خرجت ورقة عليها كود QR؟», ready. No
  printer list, no field confirmation; both stay behind «تفاصيل». A restart in the middle goes on where it was.
- The two receipts are where a person sees the numbers. He goes on: `SmartReader.Confirm`. «الأرقام غير صحيحة», or a paper
  without a total: its lines (`PickRowsForm`), he taps the two lines or says there is no number: `SmartReader.Teach`, the other paper
  is read again, the newest gets its slip. The pages of these papers stay in memory, never on disk.
- Another shop's setup file on this PC: a question, then the papers in hand are finished and the old shop's waiting receipts are
  sent. What cannot be sent stays apart: each queued receipt carries a mark of the token it was sold under (`QueueItem.Owner`) and
  goes out with that token or not at all (`FormerShops`, sealed like the current token, forgotten when nothing waits). After a
  revoked pairing they wait for that very shop, known by its claim address, never by its name. As ever, 7 days at most.
- «لم تخرج الورقة أو لا تُمسح»: first the printer (doctor), then the same slip the other way (ESC/POS bytes or through the driver), which is kept.
- `Doctor` (Core) decides from facts alone, one finding per area, causes first. `DoctorPc` (App) collects them, each probe with
  its own time limit, and repairs. It runs in the setup, on «افحص الجهاز», at each start, when a problem begins, and when a till that
  had papers has none for a working day. Its ids go with the heartbeat (`setupStage`, `doctor`, contract v1.6).
- Real Windows: «Install as an owner does» in `desk.yml` (`SpoolE2E setup`), and `doctor-e2e.yml`, which breaks a PC in one
  way after another.

### The check slip (needs one page of the server, not built yet)
After two different receipts of the till and the owner's «نعم، صحيحة», a slip «ورقة فحص، بلا نقاط» goes the same way as every slip.
Its QR is the claim address with `/s/` replaced by `/k/` plus base64url(payload) "." base64url(signature): the payload of a receipt's
QR with version 2 (the seq is a random number), signed by the device's key over the ASCII bytes `dayman-check|` followed by the payload.
`GET /c/<slug>/k/<token>` checks the signature with the key of that device of that shop, shows the shop, the device, the invoice
number, the amount and currency, «فحص، بلا نقاط», and four digits: the first 4 bytes of SHA-256(token) as a big-endian number, modulo
10000. It makes no code, purchase, visit or count. The owner types the digits: only then the stage is `qr_printed`. Silence is never
a yes. Without the server the setup says «بانتظار التحقق» and goes on by itself. Not out, or not read by the phone: the doctor
looks at the printer, then the other way of printing, then «أعد ورقة الفحص», all from the same place.

### Why a slip lay under another receipt (26 Dec 2026)
Windows prints a drawn document whose page is written but which is not closed before all that wait, when the printer becomes free in
that moment. Without Desk: 7 of 9 tries on Server 2022, 2025 and Windows 11 (`SpoolE2E probe`), 0 of 9 when the document is still
empty, never with ESC/POS bytes. Holding a slip empty until its receipt printed was not enough: on Windows 11 ARM 1 of 144 slips in
bursts and 2 of 148 on a quick printer still came out under the next receipt, because the POS's own open documents jump over a slip
that is ready, and a slip that is ready cannot always be deleted before it prints.

So a slip waits paused. Measured on all three (`SpoolE2E hold`, 45 of 45): Windows passes a paused job over at once (it holds nobody
up), and one let go while its receipt waits or prints comes out right behind it. Rules (`SpoolWatcher.Decide`, `Sure`):
- let go while its receipt prints (one of bytes: also while it waits), unless a drawn document is open behind it; then it is paused
  again until that one is closed. After its receipt has printed only when no complete paper waits;
- a newer paper went: the paused slip is deleted, counted in `TodayMissed` («late»);
- the PC answers slower than half the time the quickest paper takes on this printer, while other papers are about: it stays paused. Alone
  for 0.3 s: let go;
- the program stops, or was killed: slips not on the printer yet are taken back, nobody would watch over them. A receipt that still waits
  is read again at the next start and gets the same QR;
- a renamed printer keeps its queue and all that is known of it; a job that could not be read is read again;
- if one comes out wrong all the same, the log says «IT CAME OUT UNDER ANOTHER PAPER» and it is never counted as a QR.
Also tried and refused: an empty slip never gets the printer, and linking it to its receipt (`JOB_INFO_3`) made Windows throw a drawn
receipt away.

`desk/tests/QueueSim` runs this very watcher over an invented spooler that behaves as measured, with calls that freeze: it fails when a slip
is under another receipt or doubled, a receipt is held up, or a normal case is below 100%.

## Proof before a shop gets it
All old tests green. The receipt lab: right, unsure and wrong counts on generated receipts (countries, languages,
currencies, layouts, noise) and on public real-receipt sets, fetched on the runner and never stored here. End to end on
real Windows: install from the named setup, print, read, slip after its receipt, kill Desk and keep printing, uninstall
and find the PC as it was.

## Which sale is it (26 Dec 2026, evening)

- A bare «NO 53430» in the next column of another number's row («الكاشير») is open: it counts once it grew over papers, never while it stays.
- `SmartReader.OwnNames` (**on** since 30 Dec 2026, Ali; `-no-own` measures without it): a sale with a proven total and its printed minute, whose number is in
  doubt, goes by the program's own mark (`NumberReader.Named`). The number as read, right or wrong, is kept (`SeenPaper.Raw`): a till
  prints the same dots again, so a reprint with a new time is known by it. A sale of the same amount on the same day gets a mark only when a
  number read without doubt grew since; else no QR. The total alone never names a sale.
- New shops nobody looked at (seed 7001, 60 x 12, held fonts, both readers): 70.5% to 84.5% right, 1 wrong before and after; a first QR
  within 2 sales in 60% and 92% of the shops. Shapes (seed 9001): 47.4% and 65.4%. Text, 1000 x 20: 91.0% and about 92.8%, 15 and 16 wrong.
- Open: a sale entered by hand at the cashier's with its printed number is another name for the server than the mark. Two customers
  with the same things in one minute may share one QR. A paper without any number, reprinted with a new time, is a new sale (as before).
- The bench reports by shop: first QR by the 1st, 2nd, 5th, 10th sale, whether it works from there on, and why shops had none.
- Windows Server 2022: a slip needs 35 to 50 ms; a printer that swallows a paper sooner, with another right behind it, leaves none
  (`bursts`: text, at once, 0 ms apart). The slip is then held back, never misplaced; the log says the times. The «Q?» was the
  test's own eye: it scanned on the thread that watches the queue.
- CORU / ReceiptSense: photos of paper (2253 x 3840, grey), not a till's dots. Its card says CC BY 4.0 and MIT at once. 83% of its test lines
  come from receipts that are in its training part, and no shop is named. Not used.

## A total that lost its point (field, 26 Dec 2026)

- A till that prints pictures, two copies on one paper, amounts of 0.25 and 1.25: the 2.5 reader lost the point of the total only. Desk 3's own
  letters read the redrawn paper right (240 pictures, five fonts), but had the reading lost it, a place the owner had confirmed made «125»
  certain: 90 of 90. Published 3.0.0 has this hole. Closed on `desk3` in `TotalReader.Unlike` (pictures only): no certain total when it
  has no point in a shop (`ReaderMemory.Pointed`) or on a paper that prints them, when it reads «025», or when nothing on the paper agrees with it.
- Two copies on one paper are one sale. If the copies differ, the first counts, and only when the items agree with it.
- **A 2.x shop that updates to 3.0.0 keeps the old reader** (`AutoSetup.Fresh`; `Listen` stays off): Tesseract and `ReceiptExtractor`. The new one
  comes only with a new setup after the old one is removed.
- Not tried: a real Windows 7 PC.

## Failures looked for before the shops (30 Dec 2026)
One reading of the whole program, each finding proven before it was fixed:
- **Two copies.** A POS that prints two copies as two jobs got a slip behind each (one code). Now one sale has one slip: the same sale on the
  same printer within 30 s (`DeskAgent.IsCopy`). If the copy went before the first one's slip, the slip goes behind the copy. Later than
  that it is a reprint someone asked for: the same code again. A shop still on ports has the same rule for a copy that reads the same.
- **A receipt printed twice by us (2.x path, network printer).** A connection that broke in the middle sent the whole job again through the
  spooler. A job of which a part was printed is never sent again (`PartlySentException`); a stalled printer is waited for a minute.
- **After midnight** a reprint of a sale before midnight got a second code. It gets its own (`RegisterAsync`, until 05:00).
- **The exe taken away by an antivirus**: Windows would have kept every printed job until the disk was full. The watchdog task alone ends it.
- A 4xx that is not ours (a filter, a captive portal) no longer drops receipts; those sold under a clock that said 2009 are sent; a
  second receipt printer no longer fills the memory; a slip paused while it printed goes on after a crash; more words of papers that are no sale.
- Open: a receipt followed at once by a kitchen ticket on the same printer gets no slip when reading takes longer than the ticket (Ali
  decides whether the slip may stand behind the ticket). Two customers with the same total in the same minute and no printed number are one
  sale. Shops with a proxy. A queue where the shop keeps thousands of printed jobs.
- **The slip stands right behind its receipt, never behind a kitchen ticket (Ali, 31 Dec 2026).** So the reading must be quick: a piece whose
  dots were read before is told from memory (`PrintLetters.Read`, compared dot by dot, the answer is the very same), and the program reads
  a page that means nothing at its start (`PictureText.Warm`). Four real receipts of one shop, on a busy PC: 972, then 107, 486 and 149 ms.

## The letters network taught on receipts (31 Dec 2026)
Old and new, the letters reader alone (no second reader), own mark on, same rules:

| exam | right, old | right, new | wrong, old | wrong, new |
|---|---|---|---|---|
| 60 closed shops (seed 7001) | 75.4% | 75.7% | 1 | 1 (the same paper) |
| 60 shops (seed 5001) | 80.1% | 82.0% | 1 | 0 |
| 60 shops of the development (seed 1) | 66.1% | 66.1% | 1 | 0 |
| receipt shapes (seed 9001) | 60.8% | 61.0% | 0 | 0 |
| total right on a drawn bench of Jordan and Egypt (160) | 88.1% | 97.5% | 1 certain | 0 |
| total right on real Arabic receipts, phone pictures (30 unseen) | 37% | 63% | 0 | 0 |
| four real print jobs of a shop: total certain | 3 | 4 | 0 | 0 |

Rules found by it: a refund's title under an address with numbers was no title (`PaperReader.Kind`); «11,000» beside «11.000K.D.» is eleven
(`Habit.Either`); «Receipt no 60-TAKE AWAY» is number 60. What is left is mostly rules and faint print, not letters.
