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

## D3-2 Capture
- `SpoolWatcher` (App): every real local printer; sets the attribute through winspool `SetPrinter`, remembers in the
  config which printers it changed and puts them back on uninstall; waits on printer change notifications plus a slow
  poll; reads `"<printer>,Job <id>"`; removes only jobs that printed; ignores our own documents; never touches a paused
  or failed job; clears leftovers at start. A printer set to "print directly" is set to spool.
- `SpoolReader` (Core): bytes to RAW ESC/POS (today's path), or pages of runs, or "picture needed". Unknown records are
  skipped, sizes checked: a broken job never throws out of it.
- Glyph numbers become characters with the same font on the same PC (`GetGlyphIndices`), or the font inside the job.
- Slip: raw ESC/POS on the same printer with a higher job priority; when the driver is not ESC/POS (found once by
  letting the driver draw a test page into a file, no paper used), the slip is drawn through the driver.
- A receipt sent straight to a printer's IP from this PC is read with a raw socket, and its slip sent to the same IP.

## D3-4 Setup and doctor
- The owner downloads `DaymanDeskSetup-<CODE>.exe` from his dashboard. The code in the name pairs the till: nothing to
  type. The code lives 7 days and works once. Typing a code still works.
- Then one screen: «اطبع فاتورتين من برنامج الكاشير». Desk listens to all printers, finds the one that printed a sale,
  shows what it read, prints a slip, done. No printer list, no field confirmation; both stay as a fallback.
- The doctor checks and repairs what it can, and says one clear next step for the rest, on the till, on the owner's
  dashboard and to us: Windows version, .NET, administrator, antivirus block, clock, TLS and root certificates,
  internet and server, spooler service, printers (none, offline, paused, direct, shared from another PC, virtual),
  POS that prints without Windows, OCR engine, QR language, start with Windows, sleep, a PC that forgets everything at
  restart.

## Proof before a shop gets it
All old tests green. The receipt lab: right, unsure and wrong counts on generated receipts (countries, languages,
currencies, layouts, noise) and on public real-receipt sets, fetched on the runner and never stored here. End to end on
real Windows: install from the named setup, print, read, slip after its receipt, kill Desk and keep printing, uninstall
and find the PC as it was.
