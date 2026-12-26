"""Paints the papers of ReceiptLab -draw as a till prints pictures: one bit per dot, 576 or 384 dots wide (203 dpi), or the
larger page the program renders from a Windows drawing. Each shop has one look (font, size, weight, threshold).

  python3 draw.py DIR FONTS [--held] [--forms]

FONTS: a folder of <name>-400.ttf and <name>-700.ttf with Arabic and Latin letters. --held: only the fonts kept away from development.
--forms: the shapes a printed receipt takes besides plain rows, one per shop in turn (FORMS), written to forms.json.
"""
import json, os, random, sys
from PIL import Image, ImageDraw, ImageFont

HELD = {"tajawal", "ibm-plex-sans-arabic", "noto-kufi-arabic", "roboto-mono"}
folder, fonts, held, forms = sys.argv[1], sys.argv[2], "--held" in sys.argv, "--forms" in sys.argv
# table: every row and column ruled. cells: a box around each amount. touch: a frame its text touches. total: the total alone in a box.
# black: the total's amount white on black. heads: the header rows white on black. shade: grey under the total. pale: broken, light print.
# small: small letters. tall, wide: letters doubled by the printer. logo: a picture above. double: the frame has two lines. dotted: frames of dots.
FORMS = ["table", "cells", "touch", "total", "black", "heads", "shade", "pale", "small", "tall", "wide", "logo", "double", "dotted"]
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
                lines=r.random() < 0.35, seed=shop, form=FORMS[shop % len(FORMS)] if forms else "")


def paint(p, k, cells):
    zoom = 3 if k["way"] == "drawn" else 1
    width = (384 if p["w"] <= 32 else 576) * zoom
    side = 6 * zoom  # white at both edges, as on every printed page
    col = (width - 2 * side) / p["w"]
    form = k["form"]
    if form:
        k = dict(k, bar=False, boxed=False, way="raster" if form in ("tall", "wide", "pale", "shade") else k["way"], size=0.72 if form == "small" else k["size"])
        zoom = 3 if k["way"] == "drawn" else 1
        width, side = (384 if p["w"] <= 32 else 576) * zoom, (16 if form in ("table", "double", "dotted", "cells") else 6) * zoom
        if form == "wide":
            width //= 2
        col = (width - 2 * side) / p["w"]
    base = col / 0.6 * 0.92 * k["size"] * (1.5 if form == "wide" else 1)
    frames, rows, white = [], [], set()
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
        rows.append((y - h * 0.16, y + h * 1.3, len(row["c"]), final, len(pieces)))
        if form == "heads" and len(row["c"]) == 1 and row["s"] >= 1 and len(rows) in (1, 2, 4):
            white.add(len(pieces))
            marks.append(("bar", y - h * 0.18, y + h * 1.35))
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
        y += h * (1.62 if form in ("table", "cells", "touch", "double", "dotted") else 1.38)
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
    thick = max(1, round(1.5 * zoom))
    boxes = [(x + c[0], y0 + c[1], x + c[2], y0 + c[3]) for (x, y0, t, f, kw, _) in pieces for c in [f.getbbox(t, anchor="ls", **kw)]]

    def frame(a, b, c, e):
        if form == "dotted":
            for x in range(int(a), int(c), 4 * zoom):
                d.line([(x, b), (x + zoom, b)], fill=0, width=zoom), d.line([(x, e), (x + zoom, e)], fill=0, width=zoom)
            for y0 in range(int(b), int(e), 4 * zoom):
                d.line([(a, y0), (a, y0 + zoom)], fill=0, width=zoom), d.line([(c, y0), (c, y0 + zoom)], fill=0, width=zoom)
        else:
            d.rectangle([a, b, c, e], outline=0, width=thick)
            if form == "double":
                d.rectangle([a - 3 * thick, b - 3 * thick, c + 3 * thick, e + 3 * thick], outline=0, width=thick)

    if form in ("table", "touch", "double", "dotted"):
        for top, bottom, n, final, at in rows:
            if n < 2:
                continue
            row = sorted(boxes[at:at + n])
            if form == "touch":
                d.rectangle([2, min(b[1] for b in row) - thick, width - 3, max(b[3] for b in row) + thick], outline=0, width=thick)
                continue
            frame(2 + 3 * thick, top, width - 3 - 3 * thick, bottom)
            for left, right in zip(row, row[1:]):
                if right[0] - left[2] > 6 * zoom and form != "double":
                    d.line([((left[2] + right[0]) / 2, top), ((left[2] + right[0]) / 2, bottom)], fill=0, width=thick)
    final = [(i, r) for i, r in enumerate(rows) if r[3]]
    for i, (x, y0, text, f, kw, _) in enumerate(pieces):
        amount = any(ch.isdigit() for ch in text) and len(text) < 14
        mine = any(at <= i < at + n for _, (_, _, n, _, at) in final)
        a, b, c, e = boxes[i]
        if form == "cells" and amount or form == "total" and mine and amount:
            frame(max(1, a - 6 * zoom), b - 5 * zoom, min(width - 2, c + 6 * zoom), e + 5 * zoom)
        elif form == "black" and mine and amount:
            d.rectangle([max(0, a - 8 * zoom), b - 6 * zoom, min(width, c + 8 * zoom), e + 6 * zoom], fill=0)
            white.add(i)
    shaded = [r for _, r in final] if form == "shade" else []
    if form == "logo":
        r = random.Random(k["seed"])
        size = int(width * 0.28)
        logo = Image.new("L", (width, img.height + size + 20 * zoom), 255)
        ld = ImageDraw.Draw(logo)
        x0 = (width - size) // 2
        ld.ellipse([x0, 5 * zoom, x0 + size, 5 * zoom + size], fill=r.choice([0, 120]))
        ld.polygon([(x0 + r.randrange(size), 5 * zoom + r.randrange(size)) for _ in range(5)], fill=255)
        up = size + 20 * zoom
        logo.paste(img, (0, up))
        img, d = logo, ImageDraw.Draw(logo)
        pieces = [(x, y0 + up, *rest) for x, y0, *rest in pieces]
        for c in cells:
            c[6] += up
    for i, (x, base_y, text, f, kw, bar) in enumerate(pieces):
        d.text((x, base_y), text, font=f, fill=255 if bar or i in white else 0, anchor="ls", **kw)
    if form in ("tall", "wide"):  # the printer doubles its dots
        img = img.point(lambda v: 255 if v >= k["level"] else 0).resize((img.width * (2 if form == "wide" else 1), img.height * (2 if form == "tall" else 1)), Image.NEAREST)
        fx, fy = (2, 1) if form == "wide" else (1, 2)
        for c in cells:
            c[1], c[3], c[5], c[2], c[4], c[6] = c[1] * fx, c[3] * fx, c[5] * fx, c[2] * fy, c[4] * fy, c[6] * fy
    if k["way"] == "grey":
        g = img.point(lambda v: 60 + v * 195 // 255)  # a driver that halftones: grey print
        return g.convert("1", dither=Image.Dither.FLOYDSTEINBERG)
    out = img.point(lambda v: 255 if v >= k["level"] else 0)
    r = random.Random(k["seed"])
    for top, bottom, *_ in shaded:  # every fourth or second dot of the ground
        step = r.choice([2, 3, 4])
        for y0 in range(int(top), int(bottom)):
            for x in range((y0 * 2 if step == 4 else y0) % step, out.width, step):
                if step != 3 or y0 % 2:
                    out.putpixel((x, y0), 0)
    if form == "pale":
        lost = Image.effect_noise(out.size, 90).point(lambda v: 255 if v > 200 else 0)  # about one dot in five does not print
        out.paste(255, mask=lost)
    if k["specks"]:
        r = random.Random(k["seed"])
        for _ in range(out.width * out.height // 3000):
            out.putpixel((r.randrange(out.width), r.randrange(out.height)), 0)
    return out.convert("1", dither=Image.Dither.NONE)


# Every text with its box: for a test of the recognition alone.
where = open(f"{folder}/cells.jsonl", "w", encoding="utf-8")
named = {}
for line in open(f"{folder}/papers.jsonl", encoding="utf-8"):
    p = json.loads(line)
    cells = []
    k = look(p["shop"])
    named[p["shop"]] = k["form"]
    im = paint(p, k, cells)
    where.write(json.dumps({"id": p["id"], "cells": [[c[0], c[1] + c[5], c[2] + c[6], c[3] + c[5], c[4] + c[6]] for c in cells]}, ensure_ascii=False) + "\n")
    # P4: 1 is black.
    raw = im.point(lambda v: 0 if v else 255, mode="1").tobytes() if im.mode == "1" else None
    with open(f"{folder}/{p['id']}.pbm", "wb") as o:
        o.write(b"P4\n%d %d\n" % im.size + raw)
if forms:
    json.dump(named, open(f"{folder}/forms.json", "w"))
