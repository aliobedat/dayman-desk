# The letters network (`Core/Capture/letters.bin`)

Reads one piece of printed text (Arabic, English, both kinds of digits) 32 dots high. About 285,000 weights (letters.bin of today; train.json holds the next, larger ones), one byte each. Made only
from open fonts (OFL) and invented text; no receipt of any shop was used. To make it again (two CPU cores, some hours):

1. `npm pack @fontsource/<name>` for the fonts, unpacked under `fs/<name>`; `python fonts.py` joins their Arabic and Latin parts into `fonts/`.
   Kept apart for the test: tajawal, ibm-plex-sans-arabic, noto-kufi-arabic, roboto-mono.
2. `vocab.txt`: the words of `Core/Reading/Lexicon*.cs`, one per line.
3. `python paint.py p1 150000 11 fonts` paints pieces (more with other seeds), `python train.py '{"pools":["p1","p2"],"steps":12000,"out":"a.pt"}'` trains,
   `"init":"a.pt"` goes on from it, `python export.py a.pt letters.bin` writes the file of the program.

Needs torch, pillow with raqm, python-bidi, fonttools, brotli, wordfreq: for this folder only, nothing of it is in the program.

## Since 31 Dec 2026: the wide network, taught on receipts too
`letters.bin` is the wide network (638 KB), first trained on painted lines (train.py), then five hours on batches that are half painted and
half cut from labelled receipts (`cut.py`, `train_mixed.py`; `grow.py` makes a shipped file trainable again; `reps.py` paints numbers with the same
digit side by side). Each batch must hold both kinds: with one kind at a time the running averages lean to the last one and it reads worse.
No picture of a receipt is in this repository. The labelled receipts, kept in the lab only:
- *Egyptian synthetic receipts (OCR with boxes)*, masterofaudio2077, Hugging Face, CC BY 4.0 (its author calls that licence provisional): 8,500 made-up receipts
  in Windows' own fonts. 819 of its shops were kept for the exam. Changed: cut into pieces, straightened, made black and white.
- *AraReceipt*, Mesabah et al. 2026, MIT: 70 of its 100 receipts; 30 kept for the exam.
