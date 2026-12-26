"""Paints the papers of ReceiptLab -draw as a till prints pictures: one bit per dot, 576 or 384 dots wide (203 dpi), or the
larger page the program renders from a Windows drawing. Each shop has one look (font, size, weight, threshold).

  python3 draw.py DIR FONTS [--held]

FONTS: a folder of <name>-400.ttf and <name>-700.ttf with Arabic and Latin letters. --held: only the fonts kept away from development.
"""
import json, os, random, sys
from PIL import Image, ImageDraw, ImageFont

HELD = {"tajawal", "ibm-plex-sans-arabic", "noto-kufi-arabic", "roboto-mono"}
folder, fonts, held = sys.argv[1], sys.argv[2], "--held" in sys.argv
names = sorted({f.rsplit("-", 1)[0] for f in os.listdir(fonts) if f.endswith("-400.ttf")})
cache = {}


def font(name, bold, size):
    key = name, bold, size
    if key not in cache:
        cache[key] = ImageFont.truetype(f"{fonts}/{name}-{'700' if bold else '400'}.ttf", size, layout_engine=ImageFont.Layout.RAQM)
    return cache[key]


def arabic(t):
    return any("\u0590" <= c <= "\u08ff" or "\ufb1d" <= c <= "\ufefc" for c in t)


def look(shop):
    r = random.Random(shop * 7919 + 13)
    pool = [n for n in names if (n in HELD) == held]
    ar = [n for n in pool if "roboto" not in n and "open-sans" not in n]
    return dict(ar=r.choice(ar), la=r.choice(pool), way=r.choices(["raster", "drawn", "grey"], [6, 3, 1])[0], size=r.choice([0.82, 0.92, 1.0, 1.0, 1.08]),
                bold=r.random() < 0.2, level=r.choice([96, 128, 128, 128, 160]), specks=r.random() < 0.08, bar=r.random() < 0.1, boxed=r.random() < 0.1,
                lines=r.random() < 0.35, seed=shop)


def paint(p, k, cells):
    zoom = 3 if k["way"] == "drawn" else 1
    width = (384 if p["w"] <= 32 else 576) * zoom
    side = 6 * zoom  # white at both edges, as on every printed page
    col = (width - 2 * side) / p["w"]
    base = col / 0.6 * 0.92 * k["size"]
    y, pieces, marks = 10 * zoom, [], []
    for row in p["rows"]:
        h = base * row["s"]
        if not row["c"]:
            y += h * 0.6
            continue
        texts = [c[0] for c in row["c"]]
        whole = "".join(texts)
        if k["lines"] and len(whole) > 10 and len(set(whole.strip())) == 1 and whole.strip()[0] in "-=_*.":
            marks.append(("rule", y + h * 0.5, whole.strip()[0]))
            y += h * 0.9
            continue
        final = row["s"] > 1 and len(row["c"]) == 2 and any(ch.isdigit() for ch in texts[1])
        if final and (k["bar"] or k["boxed"]):
            marks.append(("bar" if k["bar"] else "box", y - h * 0.18, y + h * 1.35))
        for text, at, w, al in row["c"]:
            rtl = arabic(text)
            size = max(8, round(h))
            f = font(k["ar"] if rtl or p["rtl"] else k["la"], row["b"] or k["bold"], size)
            kw = dict(direction="rtl", language="ar") if rtl else dict(direction="ltr")
            n = f.getlength(text, **kw)
            if n > w * col and al != 1:  # a till cuts nothing here: smaller letters, as a narrow font would
                room = max(w * col, 1) if len(row["c"]) > 1 else width
                if n > room * 1.02:
                    size = max(8, int(size * room / n))
                    f = font(k["ar"] if rtl or p["rtl"] else k["la"], row["b"] or k["bold"], size)
                    n = f.getlength(text, **kw)
            x, box = at * col, w * col
            free = max(0, box - n)
            x += side + {0: 0, 1: free / 2, 2: free}[al]
            if p["rtl"]:
                x = width - x - n
            pieces.append((x, y + h, text, f, kw, final and k["bar"]))  # on one baseline
            cells.append([text, *(round(v) for v in f.getbbox(text, anchor="ls", **kw)), round(x), round(y + h)])
        y += h * 1.38
    img = Image.new("L", (width, int(y + base)), 255)
    d = ImageDraw.Draw(img)
    for m in marks:
        if m[0] == "rule":
            t = max(1, zoom)
            if m[2] in "-.*":
                for x in range(0, width, 8 * zoom):
                    d.line([(x, m[1]), (x + 5 * zoom, m[1])], fill=0, width=t)
            else:
                d.line([(0, m[1]), (width, m[1])], fill=0, width=2 * t)
        elif m[0] == "bar":
            d.rectangle([0, m[1], width, m[2]], fill=0)
        else:
            d.rectangle([2, m[1], width - 3, m[2]], outline=0, width=2 * zoom)
    for x, base_y, text, f, kw, white in pieces:
        d.text((x, base_y), text, font=f, fill=255 if white else 0, anchor="ls", **kw)
    if k["way"] == "grey":
        g = img.point(lambda v: 60 + v * 195 // 255)  # a driver that halftones: grey print
        return g.convert("1", dither=Image.Dither.FLOYDSTEINBERG)
    out = img.point(lambda v: 255 if v >= k["level"] else 0)
    if k["specks"]:
        r = random.Random(k["seed"])
        for _ in range(out.width * out.height // 3000):
            out.putpixel((r.randrange(out.width), r.randrange(out.height)), 0)
    return out.convert("1", dither=Image.Dither.NONE)


# Every text with its box: for a test of the recognition alone.
where = open(f"{folder}/cells.jsonl", "w", encoding="utf-8")
for line in open(f"{folder}/papers.jsonl", encoding="utf-8"):
    p = json.loads(line)
    cells = []
    im = paint(p, look(p["shop"]), cells)
    where.write(json.dumps({"id": p["id"], "cells": [[c[0], c[1] + c[5], c[2] + c[6], c[3] + c[5], c[4] + c[6]] for c in cells]}, ensure_ascii=False) + "\n")
    # P4: 1 is black.
    raw = im.point(lambda v: 0 if v else 255, mode="1").tobytes() if im.mode == "1" else None
    with open(f"{folder}/{p['id']}.pbm", "wb") as o:
        o.write(b"P4\n%d %d\n" % im.size + raw)
