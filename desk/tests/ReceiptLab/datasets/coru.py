"""Looks at CORU / ReceiptSense (Arabic receipts) on the runner. Prints counts and shapes only, never what stands on a receipt."""
import collections, csv, hashlib, io, json, random, re, statistics as st, sys, unicodedata, urllib.request, zipfile
from PIL import Image

base = "https://huggingface.co/datasets/abdoelsayed/CORU/resolve/main/"
card = urllib.request.urlopen(base + "README.md").read().decode("utf-8", "replace")
print("card license:", re.findall(r"^license:.*$", card, re.M), "| says:", [l.strip()[:120] for l in card.splitlines() if "icense" in l][:6])
files = json.load(urllib.request.urlopen("https://huggingface.co/api/datasets/abdoelsayed/CORU/tree/main?recursive=1"))
for f in files:
    print("file", f["path"], f.get("size"))


def shape(s):
    return re.sub(r"[^\W\d_]+", "a", re.sub(r"\d+", "9", s))[:60]


def csvs(name):
    raw = urllib.request.urlopen(base + name).read().decode("utf-8", "replace")
    return list(csv.DictReader(io.StringIO(raw)))


sets = {}
for part in ("train", "val", "test"):
    try:
        rows = csvs(f"IE/{part}.csv")
        print("IE", part, len(rows), "columns", list(rows[0])[:12])
        sets[part] = {k: collections.Counter(str(r[k]).strip().lower() for r in rows) for k in rows[0]}
    except Exception as e:
        print("IE", part, type(e).__name__, e)
for k in sets.get("test", {}):
    if k in sets.get("train", {}):
        t = sets["test"][k]
        print(f"IE test values of «{k}» also in train: {sum(n for v, n in t.items() if v in sets['train'][k]) / max(1, sum(t.values())):.0%} of rows, {len(t)} different")

for name in sys.argv[1:]:
    urllib.request.urlretrieve(base + name, "/tmp/a.zip")
    z = zipfile.ZipFile("/tmp/a.zip")
    names = [n for n in z.namelist() if not n.endswith("/")]
    kinds = collections.Counter(n.rsplit(".", 1)[-1].lower() for n in names)
    print("==", name, dict(kinds.most_common(6)), "names like", [shape(n) for n in random.Random(1).sample(names, min(4, len(names)))])
    pics = [n for n in names if n.lower().endswith((".jpg", ".jpeg", ".png"))]
    some = random.Random(2).sample(pics, min(400, len(pics)))
    size, grey, same = [], [], collections.Counter()
    for n in some:
        im = Image.open(io.BytesIO(z.read(n)))
        size.append(im.size)
        small = im.convert("L").resize((64, 64))
        h = small.histogram()
        grey.append(sum(h[40:216]) / 4096)
        same[hashlib.md5(small.tobytes()).hexdigest()] += 1
    if size:
        print("  width", st.median(w for w, _ in size), "height", st.median(h for _, h in size), f"dots that are neither black nor white {st.mean(grey):.0%} (a till's own picture: about 0%)", "doubles", sum(c - 1 for c in same.values()))
    texts = [n for n in names if n.lower().endswith((".txt", ".json", ".csv"))]
    for n in texts[:2]:
        body = z.read(n)
        print("  text file", shape(n), len(body), "looks like", repr(shape(body[:300].decode("utf-8", "replace"))))

# Do lines of one receipt stand in more than one part? (Its file is named after the receipt.)
who = {}
for part in ("train", "val", "test"):
    urllib.request.urlretrieve(base + f"OCR/{part}.zip", "/tmp/b.zip")
    who[part] = collections.Counter(re.sub(r"_[^_]*_\d+\.jpg$", "", n.rsplit("/", 1)[-1]) for n in zipfile.ZipFile("/tmp/b.zip").namelist() if n.endswith(".jpg"))
    print("OCR", part, "lines", sum(who[part].values()), "receipts", len(who[part]))
for a, b in (("test", "train"), ("val", "train"), ("test", "val")):
    print(f"lines of {a} from a receipt that is in {b} too: {sum(n for k, n in who[a].items() if k in who[b]) / sum(who[a].values()):.0%}")
