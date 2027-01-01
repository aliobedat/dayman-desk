# Which tills Desk 3 works with

Every way a POS may print, what Desk does with it, and how we know. 31 Dec 2026.

- **Common**: how often we expect it in small Jordanian shops (H often, M sometimes, L rare). Our judgement, not a count.
- **Test**: a unit test's name. *e2e*: `SpoolE2E` on real Windows (GitHub, not run for this change). *sim*: `QueueSim`. **none**: nobody has
  tried it, on a test or on a printer.
- «Doctor» is «افحص الجهاز»; it also runs by itself when no receipt comes for a minute in the setup.

First run: no setting is asked for. Until the owner confirms his receipts, every queue of this PC that prints on paper is read
(`SpoolWatcher.FindPrinters`, `QueueFilter`). `TestTheSetupWaitsForTheOwner`, `TestWhichPrintersAreRead`, e2e.

## Copies and several papers

| Case | Common | Works | How | Test |
| --- | --- | --- | --- | --- |
| One copy | H | yes | One slip right behind it | `TestCertainPaperGetsASignedSlipAndIsRegistered`, e2e |
| N copies by the driver (`dmCopies`) | M | yes | One job for us: the slip comes after the last copy | **none** (by design of the queue) |
| Two or three copies as separate jobs | H | yes | Same sale, same printer, 30 s: one slip (`IsCopy`). It goes behind the second copy if that one was quicker | `TestTwoCopiesAreOneReceipt`, `TestTheCopyCarriesTheSlipOfTheFirst` |
| Customer copy and shop copy, with their own titles | M | yes | The same rule; the title does not matter | `TestTwoCopiesInOneJobAreOneSale` |
| Copies in one job, with or without a cut between | M | yes | Read as one sale, one slip at the end | `TestTwoCopiesInOneJobAreOneSale` |
| The same receipt on two printers | M | yes | Both papers carry the same code: points once. **New**: also when only one printer has learned the number (`OneName`) | `TestOneSaleOnTwoPrintersIsOneCode` |
| Reprint later | H | yes | The same code again | `TestOneClaimForEachSale`, `TestAReprintAfterMidnightKeepsItsCode` |
| Reprint of another day | M | yes | No slip | `TestNotASaleGetsNothing`, `TestOtherDocumentsNeverBecomeADesign` |
| Two different receipts in one job | L | no | **New**: no slip, nothing registered. It gave the first number with the second total | `TestTwoSalesInOneJobGiveNothing` |
| One receipt cut into two jobs | M | yes | Joined within 3 s | `TestTwoJobsReadAsOneReceipt`, `TestRealReaderJoinsTwoHalves` |
| One receipt in many jobs (a job for each row) | L | yes | **New**: text rows that follow each other within a second are one receipt; the slip comes behind the last. Two customers' rows mixed give nothing | `TestAReceiptSentRowByRow` |

## Kitchen, bills and other papers

| Case | Common | Works | How | Test |
| --- | --- | --- | --- | --- |
| Kitchen ticket before the receipt, same printer | H | yes | Ignored | `TestNotASaleGetsNothing`, `TestTheReceiptLastInItsJobKeepsItsSlip` |
| Kitchen ticket after the receipt, its own job | H | yes | The slip goes between them if the reading is quicker than the ticket. Else it waits up to 3 s for the ticket to be read and goes behind it, never behind another sale (Ali, 31 Dec) | `TestTheSlipGoesBehindAFasterKitchenTicket` |
| Kitchen ticket after the receipt in the **same** job | M | yes | The slip comes behind both | `TestKitchenTicketBehindTheReceiptInOneJob` |
| Kitchen or bar printer of its own | H | yes | Never confirmed, so never read after the setup | `TestAnotherPrinterGivesNothing`, `TestWhatIsNotFollowed` |
| Pre-bill, then the final bill | H | yes | Only the final one | `TestNotASaleGetsNothing` |
| Bank card slip, Z report, refund, quotation, pay slip | H | yes | No slip | `TestOtherDocumentsOnTheReceiptPrinter` |
| Drawer kick or status query | H | yes | No paper: never counts | `TestDrawerKickPrintsNothing`, e2e |

## What is in the job

| Case | Common | Works | How | Test |
| --- | --- | --- | --- | --- |
| ESC/POS text, any Arabic code page | H | yes | `EscPosText` | `TestArabicEscPosIsReadAsTheEyeSeesIt`, `TestReceiptMatrix`, e2e |
| ESC/POS picture | H | yes | Our own letters, then Tesseract | `TestAPictureNeedsTwoEqualReadings` |
| Star commands | L | partly | Read. **New**: the slip is drawn by the Star driver, never sent as ESC/POS letters. On a «Generic / Text» driver it stays wrong | `TestAStarPrinterGetsADrawnSlip` |
| Generic / Text Only driver | M | yes | The slip goes as bytes | `TestPrinterLanguage`, sim |
| Drawn (EMF), v3 driver | H | yes | The text itself | `TestSpoolSamePaperFromEveryProgram`, e2e |
| A real thermal driver (HP Receipt, signed, ESC/POS) | H | yes | Found out as ESC/POS by itself; Arabic, English and picture receipts | e2e `drivers.yml`, 56 of 56 on Server 2022 and 2025 |
| Bixolon's own driver (SRP-350plusV: a greeting strewn with bytes, pictures packed in bands `08 43 52`) | H | yes | **New** (1 Jan 2027): unpacked and read; its greeting is no longer taken for a cut or a Star printer. 42 jobs captured from PosMasr 6.2.1, 80 and 58 mm: every sale's total and number right, no other paper got a slip | `TestBixolonPackedPicture` |
| Every other way a driver sends a picture: bands with feeds between (Xprinter XP-80 `GS U B`), blank rows left out, columns (`ESC *`), halves side by side, a margin (`ESC $`, `GS L`), `GS ( L` 112, 113, 83/85, `GS *`, `GS Q 0`, `FS q`, Star raster, StarPRNT and Star line mode | H | yes | **New** (1 Jan 2027): each piece goes where the head stood on the paper (`PaperHead`), as in the printer. 13 of these 22 gave no picture or a wrong one before | `TestEveryWayADriverSendsAPicture` (written from the makers' command books; of real drivers: HP, Bixolon) |
| Epson's own driver (APD 6.12 for TM-T20III, 180 and 203 dpi) | H | yes | The maker's signed driver on a Windows Server 2022 machine (1 Jan 2027, branch `desk3-drivers`), invented Arabic receipts in three ways of printing (GDI+, one picture, GDI): 14 of 14 | the run «makers» of that branch |
| Citizen's own driver (CT-S310II v3000) | M | yes | The same way: 7 of 7 | the run «makers» of that branch |
| The words as pictures and the numbers in the printer's **own font** (tills of their own; Citizen's driver with «15 cpi», «FontB11») | M | yes | **New**: before, either the numbers or the words were lost and the paper got no slip. The letters go beside their words, also where the driver puts them a line higher | `TestPrinterLettersBesidePictures` |
| A picture in a form nobody here knows | L | from the second receipt | Told of as an unknown format, and Windows is asked for the drawing instead (advanced printing features on). One that stays raw: no slip | the switch: e2e |
| A cook's ticket that never says «kitchen» («طلب #24», counts, no price) | H | yes | **New**: known as the cook's | `TestAnOrderWithoutPricesIsTheCooks` |
| XPS, v4 driver | M | yes | The text itself | `TestSpoolXpsPages`, e2e |
| «Advanced printing features» off | M | yes | Switched on once, back when it does not help | e2e |
| Chrome or Edge, also `--kiosk-printing` | M | yes | Letters read from their outlines | `OutlineTests`, e2e |
| PCL or PostScript made by the driver | L | yes | We read the drawing before it | e2e (ARM) |
| PCL, PostScript or PDF sent raw by the POS | L | no | No slip, one report a day | `TestAnotherPrinterGivesNothing` |
| Upside down (a driver set to print from the foot) | L | yes | **New**: a picture whose letters are seen badly is turned and read again | the lab: 97.5% of 240, as upright |
| 180, 203, 300 and 600 dpi, grey (dithered) print | M | yes | Nothing wrong in the lab; 180 dpi and grey print leave more receipts without a slip | the lab, 240 each |
| 58 mm and 80 mm | H | yes | The slip is at most 384 dots wide (58 mm) | `TestQrCodeShape`; on paper: **none** |
| A page wider than the paper | L | no | «الفاتورة أعرض من الورق» | `TestOutlineCutByThePaper` |
| No cutter | M | yes | Four lines are fed before the cut; tear by hand | **none** |

## Printers and ports

| Case | Common | Works | How | Test |
| --- | --- | --- | --- | --- |
| USB, COM, LPT, Bluetooth, IP 9100, WSD, IPP, maker's port, as a **Windows printer** | H | yes | The queue is the same for all | `TestQueuesAndTheirPorts`; each port on a real printer: **none** |
| «Print directly to the printer» | L | yes | Switched off, put back on removal | e2e, `TestQueueAndPrinters` |
| «Keep printed documents» | L | yes | The shop's jobs stay (`KeptJobs`) | **none** |
| Printer renamed | L | yes | Followed by port and driver | `TestAPrinterKeepsItsPlaceUnderAnotherName`, sim, e2e |
| Other USB port, «(Copy 1)» | H | yes | Both are ours | `TestAPrinterKeepsItsPlaceUnderAnotherName` |
| Printer **replaced** by another model, or a new driver with a new name | M | yes | **New** (approved by Ali, 31 Dec): a printer that is new here (or all, when the old one is gone) is looked at. After two different sales known as the shop's it is followed. The first has no slip | `TestAReplacedPrinterIsFollowed` |
| POS set to another printer that was here already | M | partly | **New**: found after 26 quiet hours, or at once with «إضافة طابعة فواتير أخرى» | as above; the wait: **none** |
| Windows changes the default printer | M | partly | The two rows above | as above |
| Printer pooling (one queue, several ports) | L | no | **New**: no slip (it may come out elsewhere); the doctor says to end it | `TestTheDoctorSaysWhatCannotBeDone` |
| Printer of another PC | M | on that PC | The doctor names the PC | `TestQueueAndPrinters` |
| Several tills on one shared printer | M | yes | One Desk, on the PC with the printer | **none** |
| `\\localhost\till` or this PC's own name | M | yes | **New**: no longer called another PC; read once | `TestQueuesAndTheirPorts` |
| Remote Desktop, Citrix | L | on the near PC | **New**: the doctor says to install where the printer is plugged in. A thin client cannot | `TestTheDoctorSaysWhatCannotBeDone`; the way itself: **none** |
| PDF, OneNote, fax, AnyDesk printers | H | ignored | They make no paper. A POS that makes a PDF and then prints it is read when it prints | `TestQueueAndPrinters` |

## POS programs that go past Windows

No queue sees these. The doctor looks for the proof and says what to change.

| Case | Common | Works | What the owner reads | Test |
| --- | --- | --- | --- | --- |
| POS on this PC to the printer's IP (ports 9100-9109; **new**: 515) | M | after a change | Choose the Windows printer, or **new**: switch on «وضع الشبكة» | `TestPosPrintsPastWindows` |
| POS on a COM port | M | after a change | The program and the port by name | `TestPosPrintsPastWindows` |
| OPOS, JavaPOS | L | after a change | OPOS is named; JavaPOS only as a COM port | `TestPosPrintsPastWindows` |
| Straight to USB or LPT (`CreateFile`) | L | after a change | Only «لم تصل أي فاتورة إلى Windows» with the printer to choose: the cause cannot be seen | `TestPosPrintsPastWindows` |
| Tablet, iPad or Android to a network printer | M | with «وضع الشبكة» | **New**: the doctor says so. The tablet prints to this PC, which must stay on | `TestNetworkModeProxiesBothWaysAndCapturesTheJob` |
| Tablet with a USB or Bluetooth printer, or its own printer | M | no | The same sentence; the cashier enters the invoice by hand | cannot be tested here |

## The PC

| Case | Common | Works | How | Test |
| --- | --- | --- | --- | --- |
| POS as administrator, as a service, or of another user | M | yes | Queues belong to the PC, not to a user | **none** |
| Two POS programs, one printer | L | yes | The second design is learned after three sales | `TestANewDesignOfTheShopIsLearned` |
| A second Windows account that is an administrator | L | yes | **New**: a logon task for any administrator (`TrayOthers`) | `TestAnotherWindowsAccount`; on Windows: **none** |
| A second account that is **not** an administrator | L | no | Desk does not start there, and nothing can say so on that screen. Make it an administrator | **none** |
| Two users signed in at once | L | yes | The first one's Desk reads for both | **none** |
| Windows 7 SP1 to 11 | H | yes | .NET Framework 4.8 | e2e on Server 2022, 2025, 11 ARM; Windows 7: **none** |
| Windows S | L | no | The doctor says how to leave it | `TestWindowsAndProgram` |
| ARM | L | yes | Drawn receipts; RAW depends on the driver | e2e |
| Antivirus, stopped spooler, wrong clock, Deep Freeze | M | yes | Repaired or explained | `DoctorTests`, doctor-e2e |
| Spooler restart | M | yes | The queue is opened again | e2e |
| Sleep | M | yes | The poll goes on after it | **none** |

## Limits of what is new

- A replaced printer: a kitchen printer that is new and repeats receipts is not followed, because the receipt printer had the same sale.
- Two receipts in one job are told by the invoice row, in text only, not in pictures.

## Where this comes from

- [Printing pool](https://learn.microsoft.com/en-us/previous-versions/windows/it-pro/windows-server-2003/cc757086(v=ws.10)): a job goes to the first idle port, and users cannot know which printer has it.
- [Easy Print](https://techcommunity.microsoft.com/blog/microsoft-security-blog/introducing-terminal-services-easy-print-part-1/246528): the server makes an XPS, and the near PC prints it on its own printer.
- [LogonTrigger.UserId](https://learn.microsoft.com/en-us/windows/win32/taskschd/logontrigger-userid): without a user, with a group as principal, it starts for any member.
- [Foodics](https://help.foodics.com/hc/en-us/articles/7022004973468-How-to-Configure-one-Printer-as-Cashier-and-Kitchen-Printer-Type-at-the-Same-Time): one printer, by its IP, may be the cashier's and the kitchen's.
- [Toast](https://support.toasttab.com/en/article/Use-Same-Printer-for-Kitchen-Tickets-and-Receipts?lang=en_US): receipts and kitchen tickets from one printer.
- [Aronium](https://help.aronium.com/hc/en-us/articles/209393985): prints on a Windows printer or as Generic / Text Only.
- [POSGuys](https://posguys.com/Faq/Details/1042/My-USB-receipt-printer-worked-in-the-past-but-has-stopped-printing.): USB receipt printers stop because of the wrong port.
- The Windows queue itself: measured in our own lab (`docs/DESK3.md`).
