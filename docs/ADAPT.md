# What Desk 3 finds out by itself

Ali, 31 Dec 2026: the program must adapt to whatever PC and devices it is on, so that we stop developing for every shop.
Every place where a person had to set, choose or fix something, or where a fixed number may be wrong on some machine.

**Before**: already so. **New**: built now (branch `desk3-adapt`). **No**: not built, with the reason.

Rules of every adaptation: it is tried on what the program prints or measures itself, it is judged by what followed, what does not help is
taken back, and the log says it. No rule of reading is loosened, no receipt waits, nothing is tried on a customer's paper.

## The slip and the printer

| What | How it knows that it is wrong here | What it does | State |
| --- | --- | --- | --- |
| Bytes (ESC/POS) or drawn by the driver | The receipt's own bytes; else the driver draws a small page into a file once | Bytes where the printer is known to speak ESC/POS, else drawn | Before |
| That way does not work | Windows or the driver refuses the slip; or it stops with an error while the till's next paper prints | Refused: the other way at once, for the same receipt. Twice in a row: the other way for all, only where the printer is known to take it (`SlipWays.Choose`). One that prints clears the count | **New** |
| A slip that stops the printer | «Blocked» for 3 s, or an error on the printer for 30 s, and not «no paper», «off» or «open» | Taken away: the till's next paper prints (`SpoolWatcher.WatchSlip`) | **New** |
| The paper came out with garbage, or empty | Nothing in Windows says it | The setup asks the owner once («لم تخرج الورقة أو لا تُمسح») and then goes the other way | Before; needs a person |
| Wider driver page than the roll (A4, 80 mm over 58) | The shop's own receipts leave the right side of the page empty | The slip stands where they stand (`SlipWays.Area`, `DeskConfig.Ink`) | **New** (drawn text receipts) |
| QR wider than the head (ESC/POS) | Its modules, and the width of the shop's receipt pictures (unknown: 384 dots) | Smaller dots, 6 down to 3 | **New** |
| QR density on a poor head | Nothing on the PC sees whether phones read it. The server knows the scans | 6 dots, about 34 mm drawn | No: needs the share of scanned slips in the heartbeat's answer |
| Cutter or none, feed | Nothing says it | Four lines, then feed and cut: a printer without a cutter ignores it | No signal, no known fault |
| Code page, Arabic letters | The receipt's own bytes, each time; else the words go as a picture | Follows the paper | Before |
| Advanced printing features off | A drawn job comes without its text | Switched on once, back when it does not help | Before |
| Another driver under the same name | Port and driver are compared every 5 s | What was found out about the old driver is forgotten and found out again (`DeskConfig.Placed`) | **New** |
| «Print directly», kept jobs, a spooler restart, a new name, another USB port, a new printer | `docs/COMPATIBILITY.md` | | Before |
| «Use Printer Offline» left on | The printer's own switch, not its state | Off, once; again on: somebody means it, the owner is told | **New** |
| Default copies of 2 in the driver | Readable (`dmCopies`) | Two slips with the same QR | No: harmless, needs real Windows |

## Time, memory and disk

| What | How it knows | What it does | State |
| --- | --- | --- | --- |
| A slow or fast printer, a busy PC | The time of the last ten papers on this printer | How old a look at the queue may be; a slip is held when Windows answers late | Before |
| The slow second reader (Tesseract) | It made no paper certain 60 times in a row and takes over 1 s; sales and other papers counted apart, per printer | Asked for every tenth paper; one that it helps brings it back (`SecondReader`). A paper it did not see stays in doubt, never «confirmed» | **New** |
| Tesseract did not start (antivirus, full disk) | The error | Tried again after 6 h, its files checked and written again. It was given up until the next start | **New** |
| Files of old versions | 40 MB for each update | Removed when the new version's reader works | **New** |
| Limits that stay fixed | | A copy within 30 s, a second half within 3 s, a slip behind a cook's ticket within 3 s: rules about sales, not about speed | |

## Network and clock

| What | How it knows | What it does | State |
| --- | --- | --- | --- |
| Only a proxy leads out | The straight way fails and Windows has a proxy | The call goes through it, and stays there until it fails (`ProxyFallback`) | **New** |
| No internet, DNS, login page | The doctor | Works offline, tells the owner | Before; needs a person |
| Wrong clock, missing certificates, stopped spooler, missing tasks, remains of an old Desk | The doctor | Repairs it | Before |
| Antivirus takes the program | The doctor | Names it and the folder to allow | Needs a person: we never get around it |

## The shop's receipts

| What | How it knows | What it does | State |
| --- | --- | --- | --- |
| The POS was updated and its receipt looks different | A number that grows, the shop's name, that minute | Learned after three certain sales (`SmartReader.Meet`) | Before |
| Learned shapes of digits that are wrong now | Numbers in doubt more often than usual | Learned again from proven totals (a remedy below) | **New** |
| Totals or numbers it cannot find | Three in a row | The owner shows the two lines once | Before; needs a person |

## The self-check: the heart of it

`SelfCare` (counts, in the config) and `DeskAgent.Care.cs` (what is done). After every receipt that asked for a QR, not once a day: it costs nothing and is
seen the same hour.

1. **Usual**: this shop's own share of receipts without a slip and time to read one, from its older receipts. The last 20 to 60 are held against it.
2. **Fallen**: far more missing than chance explains (5 more than usual and over three standard deviations), or most receipts without a
   slip, also in a new shop. Or reading takes three times as long and over 1.5 s. After an update the new version is judged by itself, against the old one's numbers.
3. **Remedies**, one after another, only those that fit the cause and have something to do:
   | Remedy | Causes | Taken back when it does not help |
   | --- | --- | --- |
   | `doctor`: everything the doctor can repair | any | a repair, nothing to take back |
   | `reader_again`: Tesseract started afresh | unreadable, in doubt, slow, error | the same |
   | `second_reader_off` | late, slow | yes |
   | `second_reader_on` | in doubt, unreadable, error | (the normal state) |
   | `shapes_again`: digit shapes learned again | in doubt, unreadable, error | no: the arithmetic proves them again |
4. **Judged** by the next 15 receipts: half as many missing as before, or better, and it stays. Else the next one.
5. **One report** (`/report`, kind `other`): `self-check: 40% of the receipts without a slip (late), usual 3%; second_reader_off helped, now 1 of 15
   without`, or `...; tried without help: doctor, reader_again`. Codes and counts only. After that quiet for 7 days, or until an update.

What the server refused, amounts out of range and two sales in one job are not counted: no PC can heal them.

## What still needs a person

The numbers of the first receipts (the owner's yes); garbage or a blank slip; a POS that prints past Windows; an antivirus; no internet; a driver that is
broken; Windows S or older than 7 SP1. The program names each, with one next step.

## Tests

`AdaptTests` (Core), `QueueSim` «every third slip stops the printer» (the real `SpoolWatcher`). Not seen by a real Windows or printer yet: `WatchSlip`'s states,
the proxy, «Use Printer Offline», the drawn slip's place, `reader_again`.
