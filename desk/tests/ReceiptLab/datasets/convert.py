"""D3-3: public receipt sets to one neutral form, run on the GitHub runner only. Nothing it writes is kept in the repository.

  python convert.py sroie <clone of ICDAR-2019-SROIE> out.jsonl
  python convert.py wildreceipt <folder of wildreceipt.tar> out.jsonl
  python convert.py cord out.jsonl <parquet> [<parquet> ...]      (needs pyarrow)

One receipt per line: {"id", "runs": [[x, y, w, h, text], ...], "total": "12.50", "date": "2018-12-25" or absent}
"""
import datetime
import glob
import json
import os
import re
import sys


# Papers whose label contradicts the paper itself (the total before a coupon, a total without its tax): seen by eye.
WRONG_LABELS = {"sroie": {"173", "187", "296", "297"}, "wildreceipt": set(), "cord": set()}


def amount(text, whole=False):
    """A printed amount as a plain number, or None. whole: a currency without decimals (45.500 is 45500)."""
    t = re.sub(r"[^\d.,-]", "", text.replace("O", "0") if re.search(r"\d", text) else text).strip(".,-")
    if not re.search(r"\d", t):
        return None
    m = re.fullmatch(r"(.*?)[.,](\d{1,2})", t)
    if m and re.search(r"\d", m.group(1)):
        return re.sub(r"\D", "", m.group(1)) + "." + m.group(2).ljust(2, "0")
    if whole or re.fullmatch(r"\d{1,3}(,\d{3})+", t) or re.fullmatch(r"\d+", t):
        return re.sub(r"\D", "", t)
    return None


def box(points, text):
    """A slanted box of four corners (clockwise from the top left) as x, y, width, height with its own middle."""
    xs, ys = points[0::2], points[1::2]
    h = (abs(ys[3] - ys[0]) + abs(ys[2] - ys[1])) / 2 or 1
    mid = sum(ys) / 4
    return [min(xs), round(mid - h / 2, 1), max(xs) - min(xs), round(h, 1), text]


def day(text):
    """A printed day, day first; None when the two readings differ too much to matter."""
    m = re.search(r"(\d{1,4})[/\-. ]([A-Za-z]{3}|\d{1,2})[/\-. ](\d{2,4})", text)
    if not m:
        return None
    a, b, c = m.groups()
    try:
        month = datetime.datetime.strptime(b.title(), "%b").month if b.isalpha() else int(b)
        if len(a) == 4:
            y, d = int(a), int(c)
        else:
            y, d = int(c), int(a)
        if month > 12:
            month, d = d, month
        return datetime.date(y + 2000 if y < 100 else y, month, d).isoformat()
    except ValueError:
        return None


def sroie(folder):
    for path in sorted(glob.glob(os.path.join(folder, "data", "box", "*.csv"))):
        name = os.path.splitext(os.path.basename(path))[0]
        key = json.load(open(os.path.join(folder, "data", "key", name + ".json"), encoding="utf-8", errors="replace"))
        runs = []
        for line in open(path, encoding="utf-8", errors="replace"):
            p = line.rstrip("\n").split(",", 8)
            if len(p) == 9:
                runs.append(box([float(v) for v in p[:8]], p[8]))
        yield name, runs, amount(key.get("total", "")), day(key.get("date", ""))


def wildreceipt(folder):
    root = folder if os.path.exists(os.path.join(folder, "class_list.txt")) else os.path.join(folder, "wildreceipt")
    names = dict(line.split(None, 1) for line in open(os.path.join(root, "class_list.txt"), encoding="utf-8") if line.strip())
    label = {k: v.strip().lower() for k, v in names.items()}
    for part in ("train.txt", "test.txt"):
        for n, line in enumerate(open(os.path.join(root, part), encoding="utf-8")):
            if not line.strip():
                continue
            r = json.loads(line)
            runs, totals, days = [], set(), []
            for a in r["annotations"]:
                runs.append(box(a["box"], a["text"]))
                kind = label.get(str(a["label"]), "")
                if kind == "total_value":
                    totals.add(amount(a["text"]))
                elif kind == "date_value":
                    days.append(day(a["text"]))
            # Several different totals on one paper: its label cannot be trusted.
            yield f"{part[:-4]}-{n}", runs, totals.pop() if len(totals) == 1 else None, days[0] if days else None


def cord(files):
    import pyarrow.parquet as pq
    for f in files:
        for n, cell in enumerate(pq.read_table(f, columns=["ground_truth"]).column(0).to_pylist()):
            g = json.loads(cell)
            runs = []
            for line in g.get("valid_line", []):
                for w in line["words"]:
                    q = w["quad"]
                    runs.append(box([q[k] for k in ("x1", "y1", "x2", "y2", "x3", "y3", "x4", "y4")], w["text"]))
            t = g.get("gt_parse", {}).get("total", {})
            t = t.get("total_price") if isinstance(t, dict) else None
            yield f"{os.path.basename(f)[:5]}-{n}", runs, amount(t, whole=True) if isinstance(t, str) else None, None


def printed(total, runs):
    """The label is worth something only when the amount stands on the paper."""
    want = {re.sub(r"\D", "", total), re.sub(r"\D", "", re.sub(r"\.0+$", "", total))}
    row = "".join(r[4] for r in runs)
    return any(re.sub(r"\D", "", r[4]) in want for r in runs) or any(re.search(r"(?<!\d)" + r"[.,\s]?".join(w) + r"(?!\d)", row) for w in want if w)


def main():
    kind = sys.argv[1]
    out, source = (sys.argv[2], cord(sys.argv[3:])) if kind == "cord" else (sys.argv[3], (sroie if kind == "sroie" else wildreceipt)(sys.argv[2]))
    kept = dropped = absent = 0
    with open(out, "w", encoding="utf-8") as o:
        for name, runs, total, date in source:
            if total is None or not runs or name in WRONG_LABELS[kind]:
                dropped += 1
                continue
            if not printed(total, runs):
                absent += 1
                continue
            kept += 1
            o.write(json.dumps({"id": name, "runs": runs, "total": total, **({"date": date} if date else {})}, ensure_ascii=False) + "\n")
    print(f"{kind}: {kept} receipts, {dropped} without a usable total, {absent} whose total is not on the paper")


main()
