# The letters network (`Core/Capture/letters.bin`)

Reads one piece of printed text (Arabic, English, both kinds of digits) 32 dots high. About 285,000 weights (letters.bin of today; train.json holds the next, larger ones), one byte each. Made only
from open fonts (OFL) and invented text; no receipt of any shop was used. To make it again (two CPU cores, some hours):

1. `npm pack @fontsource/<name>` for the fonts, unpacked under `fs/<name>`; `python fonts.py` joins their Arabic and Latin parts into `fonts/`.
   Kept apart for the test: tajawal, ibm-plex-sans-arabic, noto-kufi-arabic, roboto-mono.
2. `vocab.txt`: the words of `Core/Reading/Lexicon*.cs`, one per line.
3. `python paint.py p1 150000 11 fonts` paints pieces (more with other seeds), `python train.py '{"pools":["p1","p2"],"steps":12000,"out":"a.pt"}'` trains,
   `"init":"a.pt"` goes on from it, `python export.py a.pt letters.bin` writes the file of the program.

Needs torch, pillow with raqm, python-bidi, fonttools, brotli, wordfreq: for this folder only, nothing of it is in the program.
