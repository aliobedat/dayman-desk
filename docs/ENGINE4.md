# The reading engine of Desk 4 (branch `desk4-engine`, trial, not published)

State on 2 Jan 2027. Base: `desk3` at d7af559 («before»). Nothing is merged, tagged or published; `DESK_LATEST_VERSION` is untouched.
Server side: branch `desk4-learning` of the platform repository (WO-147), not merged either.

## What is new
| Part | Where | What it does |
| --- | --- | --- |
| A paper's own name | `Reading/PaperNames.cs`, `PaperReader.cs` | 14 kinds that are no sale (kitchen, packing, pre-bill, quotation, delivery note, training, reprint, void, refund, unpaid, deposit, report, conflict, incomplete). The name has the last word |
| Two totals that disagree, a paper cut short | `TotalReader.Torn`, `Cut` | In doubt, never a guess |
| Arabic in any code page, letters in either order | `Capture/ArabicLook.cs` | The table and the order whose words look like Arabic receipts |
| Money of Iraq, currency read badly, glued and broken words | `Money.cs`, `Lexicon.cs` | |
| Faster pictures | `PictureText.cs` | Pieces are read side by side, at most 4 threads |
| The printed number before our own mark | `OcrPages.Judge` | Two networks that read the same number settle it; the sale keeps that name for its reprints |
| The owner types the right numbers once | `OwnerWord.cs`, `SmartReader.Tell` | His digits wait for a second paper or two sums of the same one: one slip of his makes later papers doubtful, never wrong |
| The watch | `Learning.WatchLog`, `DeskConfig.Watching` | Reads and writes a CSV a day, gives nothing to anybody, on every way a job can come |
| Cases and counts | `CaseFile`, `CaseBook`, `DayBook` | What was hard, with nobody in it. Sent only with `ShareCases`, which is **off** and has no switch in the window yet |
| Engine pack | `EnginePack.cs` | Networks and words in one file signed by the release key. Exam on the PC before use, a few shops first (`DESK_ENGINE_SHOPS`), taken back by naming none |

## Results
Blind set of Challenge-300k (30,000 papers, run once with commit d1c55b4, answers opened after both versions had finished; the reader had bytes only):

| | Before | Engine 4 |
| --- | --- | --- |
| Sales with the right amount, accepted alone (23,600) | 20,947 (88.8%) | 23,496 (99.56%) |
| ... and the printed number too | 6,890 (29.2%) | 23,309 (98.77%) |
| Wrong amount accepted | 60 | 1 |
| Papers that are no sale, accepted (6,400) | 1,468 | 4 |
| Sale and its twin that is none, both right (3,700) | not comparable | 3,671 (99.2%) |

Not in the 88.8%: four sales whose number was read wrong and amount right count as right amounts. The five money errors were looked at afterwards and
their general causes mended (commit fb436b3); the blind set was **not** run again, so the numbers above are of the version before that.
Real print jobs (49: PosMasr on Bixolon, Jamra): all the same as the checked version before. Our own harder exam of unseen pictures (small and faint fonts): 72.5% and
78.8% certain on a first paper, no wrong amount, 75 to 82% after the owner's one answer. That is the honest picture of bad printers.

Speed, 2 slow cores, one paper at a time, a shop never seen before (.NET 8 on Linux, not a shop's PC):

| | Before p50 / p95 / p99 | Engine 4 |
| --- | --- | --- |
| Text | 1.0 / 5.7 / 9.7 ms | 1.2 / 6.2 / 10.6 ms |
| Pictures | 512 / 1,647 / 2,651 ms | 562 / 1,193 / 1,623 ms |
| Peak memory (pictures) | 163 MB | 238 MB |

Program folder zipped: 26.2 MB before, 26.3 MB now.

## Known limits
- Very small or faint letters (Arabic Typesetting, Courier New at small sizes): in doubt, no slip. Sakkal Majalla: a 6 may be read as 0 in an invoice number (4 of 4,737 pictures); amounts are proven by their sums.
- A paper with neither number nor time cannot be told from its reprint.
- Never tried: a real thermal printer with this branch, Windows 7, a shop's own receipts from Talla and Jamra on the new engine beyond the jobs above.
- Engine packs need a signing step in the release workflow before the first one can be made.

## Going on
Scripts of the lab live outside the repository on purpose (labelled receipts never come here). Gates before any change goes in: real jobs 49 of 49, Challenge start-here,
train and validation with no wrong amount and no paper taken that is no sale, ReceiptLab regression, all tests.
