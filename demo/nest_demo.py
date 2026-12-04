#!/usr/bin/env python3
"""Демо нестинга LayoutPlugin без CorelDRAW: задание JSON -> раскладка -> SVG.

  python3 demo/nest_demo.py demo/examples/laser-sheet.json            # SVG в demo/out/
  python3 demo/nest_demo.py demo/examples/mimaki-roll.json -o /tmp/x  # своя папка
  python3 demo/nest_demo.py demo/examples/laser-sheet.json --json     # раскладка JSON в stdout
  python3 demo/nest_demo.py --bench                                   # бенчмарк из plugin/tests/NestBench.ps1

Алгоритм — layoutnest.py, построчный порт C#-ядра (plugin/src/LayoutPlugin.Core/Nesting).
SVG рисует то, что панель строит в документе Corel: слой печати (габарит + вылет),
слой реза (hairline в цвете профиля), слой меток станка и служебную подпись.
"""

import argparse
import json
import os
import sys
import time
from xml.sax.saxutils import escape

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import layoutnest as ln  # noqa: E402

DEFAULT_PROFILES = os.path.join(HERE, "..", "docs", "profiles.json")

# спокойная палитра заливок «печати» (по макету), различимая и в светлой, и в тёмной теме GitHub
FILLS = ["#7aa6d8", "#e8a87c", "#8cc9a1", "#c49bd8", "#e6cf6e", "#e08f9a",
         "#7fc4c9", "#b9b07a", "#a3a8e0", "#d6a37a"]


def load_profiles(path=DEFAULT_PROFILES):
    with open(path, encoding="utf-8") as f:
        return {p["id"]: p for p in json.load(f)["profiles"]}


def run_job(job, profiles):
    profile = profiles[job["profile"]]
    fw, fl = job["field"]
    result = ln.pack(job["items"], profile, float(fw), float(fl),
                     gap=job.get("gap"), bleed=job.get("bleed"),
                     bleed_enabled=job.get("bleedEnabled", False),
                     allow_rotation=job.get("allowRotation"))
    return profile, result


def caption(job, profile, sheet, total):
    meta = job.get("caption", {})
    parts = [meta.get("project", "DEMO"), meta.get("material", ""), meta.get("assembly", ""),
             profile.get("name", profile["id"]), meta.get("date", ""),
             "лист %d/%d" % (sheet["index"], total)]
    return " - ".join(p for p in parts if p)


def _rgb(c):
    return "rgb(%d,%d,%d)" % tuple(c)


def render_svg(job, profile, result, sheet, scale=None, header=True):
    """SVG одного листа. Единицы внутри — мм (viewBox), размер в px — по scale."""
    W, L = sheet["width"], sheet["length"]
    head = 60.0 if header else 0.0       # px под шапку
    if scale is None:
        scale = min(1100.0 / W, 1400.0 / L)
    pad_mm = 12.0 / scale                # поле вокруг листа
    vb_w, vb_h = W + 2 * pad_mm, L + 2 * pad_mm + head / scale
    ox, oy = pad_mm, pad_mm + head / scale
    px = lambda v: "%.3f" % v  # noqa: E731
    hair = 1.0 / scale                   # hairline = 1 px
    cut = _rgb(profile.get("cutColor", [255, 0, 255]))
    marks = ln.marks(sheet, profile)
    items = job["items"]
    total = len(result["sheets"])
    copies = len(sheet["items"])

    o = []
    o.append('<svg xmlns="http://www.w3.org/2000/svg" width="%d" height="%d" viewBox="0 0 %s %s" '
             'font-family="Inter, Segoe UI, Helvetica, Arial, sans-serif">'
             % (round(vb_w * scale), round(vb_h * scale), px(vb_w), px(vb_h)))
    o.append('<rect width="100%" height="100%" fill="#eef0f3"/>')
    if header:
        fs = 15.0 / scale
        o.append('<text x="%s" y="%s" font-size="%s" font-weight="600" fill="#1f2430">%s</text>'
                 % (px(pad_mm), px(pad_mm + 18 / scale), px(fs * 1.15),
                    escape("%s · %s" % (profile.get("name", ""), job.get("title", "")))))
        sub = "%s %g × %s мм · копий: %d · лист %d/%d · заполнение %.1f%%" % (
            "рулон" if result["roll"] else "лист", W, ("%g" % L) + (" (по факту)" if result["roll"] and not job["field"][1] else ""),
            copies, sheet["index"], total, _sheet_fill(items, sheet))
        o.append('<text x="%s" y="%s" font-size="%s" fill="#5b6270">%s</text>'
                 % (px(pad_mm), px(pad_mm + 40 / scale), px(fs * 0.9), escape(sub)))

    o.append('<g transform="translate(%s %s)">' % (px(ox), px(oy)))
    # материал / страница сборки
    o.append('<rect x="0" y="0" width="%s" height="%s" fill="#ffffff" stroke="#9aa1ad" stroke-width="%s"/>'
             % (px(W), px(L), px(hair)))
    # зона меток (служебная, в Corel не рисуется)
    mg = sheet["margin"]
    o.append('<rect x="%s" y="%s" width="%s" height="%s" fill="none" stroke="#c9ced6" '
             'stroke-width="%s" stroke-dasharray="%s %s"/>'
             % (px(mg), px(mg), px(W - 2 * mg), px(L - 2 * mg), px(hair), px(4 * hair), px(4 * hair)))

    pad = sheet["pad"]
    # слой Print: габарит + вылет
    o.append('<g id="print">')
    for p in sheet["items"]:
        fill = FILLS[p["item"] % len(FILLS)]
        o.append('<rect x="%s" y="%s" width="%s" height="%s" fill="%s" fill-opacity="%s"/>'
                 % (px(p["x"] - pad), px(p["y"] - pad), px(p["w"] + 2 * pad), px(p["h"] + 2 * pad),
                    fill, "0.55" if pad > 0 else "0.85"))
        if pad > 0:
            o.append('<rect x="%s" y="%s" width="%s" height="%s" fill="%s" fill-opacity="0.85"/>'
                     % (px(p["x"]), px(p["y"]), px(p["w"]), px(p["h"]), fill))
        # подпись макета, если влезает
        name = items[p["item"]].get("name", "")
        size_txt = "%g×%g%s" % (items[p["item"]]["w"], items[p["item"]]["h"], " ↻90°" if p["rotated"] else "")
        chars = max(6, len(name), 0.75 * len(size_txt))
        fs = min(p["h"] * 0.22, p["w"] / chars * 1.7, 24.0 / scale)
        if fs * scale >= 6.5:
            cx, cy = p["x"] + p["w"] / 2, p["y"] + p["h"] / 2
            o.append('<text x="%s" y="%s" font-size="%s" text-anchor="middle" fill="#1f2430">%s</text>'
                     % (px(cx), px(cy - fs * 0.15), px(fs), escape(name)))
            o.append('<text x="%s" y="%s" font-size="%s" text-anchor="middle" fill="#3b4250">%s</text>'
                     % (px(cx), px(cy + fs * 0.95), px(fs * 0.75), escape(size_txt)))
    o.append('</g>')

    # слой Cut: контур реза по габариту, hairline
    o.append('<g id="cut" fill="none" stroke="%s" stroke-width="%s">' % (cut, px(max(hair, 0.25))))
    for p in sheet["items"]:
        o.append('<rect x="%s" y="%s" width="%s" height="%s"/>' % (px(p["x"]), px(p["y"]), px(p["w"]), px(p["h"])))
    o.append('</g>')

    # слой Marks
    o.append('<g id="marks">')
    if marks["frame"]:
        x1, y1, x2, y2 = marks["frame"]
        o.append('<rect x="%s" y="%s" width="%s" height="%s" fill="none" stroke="#000" stroke-width="%s"/>'
                 % (px(x1), px(y1), px(x2 - x1), px(y2 - y1), px(marks["stroke"])))
    for cx, cy, r in marks["dots"]:
        o.append('<circle cx="%s" cy="%s" r="%s" fill="#000"/>' % (px(cx), px(cy), px(r)))
    for t in marks["ticks"]:
        pts = " ".join("%s,%s" % (px(x), px(y)) for x, y in t)
        o.append('<polyline points="%s" fill="none" stroke="#000" stroke-width="%s" stroke-linecap="square"/>'
                 % (pts, px(marks["stroke"])))
    # служебная подпись — в полосе внизу сборки (5 pt ≈ 1.76 мм)
    bx1, _, _, by2 = sheet["bbox"]
    cap_fs = max(1.76, 7.0 / scale)
    o.append('<text x="%s" y="%s" font-size="%s" fill="#000">%s</text>'
             % (px(bx1 + 1), px(by2 - 0.8), px(cap_fs), escape(caption(job, profile, sheet, total))))
    o.append('</g>')

    o.append('</g></svg>')
    return "\n".join(o)


def _sheet_fill(items, sheet):
    area = sum(p["w"] * p["h"] for p in sheet["items"])
    b = sheet["bbox"]
    return 100.0 * area / ((b[2] - b[0]) * (b[3] - b[1]))


def to_plain(result, profile_marks=None):
    """Тот же формат, что печатает C#-консоль demo/NestDemo (для сравнения в CI)."""
    sheets = []
    for s in result["sheets"]:
        sheets.append({
            "index": s["index"], "width": s["width"], "length": s["length"],
            "margin": s["margin"], "largeMarks": s["largeMarks"], "bbox": s["bbox"],
            "items": [{k: p[k] for k in ("item", "copy", "x", "y", "w", "h", "rotated")}
                      for p in s["items"]],
        })
    return {"roll": result["roll"], "sheets": sheets}


# ------------------------------------------------------------------ бенчмарк

def _items(*rows):
    return [{"name": n, "w": w, "h": h, "copies": c} for n, w, h, c in rows]


# Наборы и эталон v1.0.1 — те же, что в plugin/tests/NestBench.ps1 (C#, Windows).
BENCH = [
    ("A", "рулон 1000, 100x50 x20, 80x80 x10, 120x40 x15", "mimaki", 1000, 0, 2,
     _items(("a", 100, 50, 20), ("b", 80, 80, 10), ("c", 120, 40, 15)), "962x272", 90.2),
    ("B", "рулон 1000, 300x200 x6, 250x150 x8, 400x100 x4", "mimaki", 1000, 0, 2,
     _items(("a", 300, 200, 6), ("b", 250, 150, 8), ("c", 400, 100, 4)), "954x914", 94.0),
    ("C", "рулон 1000, 450x320 x5, 210x160 x12", "mimaki", 1000, 0, 2,
     _items(("a", 450, 320, 5), ("b", 210, 160, 12)), "902x1294", 96.2),
    ("D", "рулон 1000, смесь 9 размеров", "mimaki", 1000, 0, 2,
     _items(("a", 150, 100, 8), ("b", 90, 90, 12), ("c", 200, 70, 6), ("d", 60, 120, 10),
            ("e", 300, 150, 4), ("f", 45, 45, 20), ("g", 110, 80, 7), ("h", 170, 130, 5),
            ("i", 75, 60, 15)), "966x954", 90.4),
    ("E", "лист 600x900, 100x50 x5, 80x80 x10, 120x40 x3", "laser", 600, 900, 3,
     _items(("a", 100, 50, 5), ("b", 80, 80, 10), ("c", 120, 40, 3)), None, 85.2),
    ("F", "лист 600x900, 210x148 x12 (А5)", "laser", 600, 900, 3,
     _items(("a", 210, 148, 12)), None, 85.9),
    ("G", "рулон 1520, 10 макетов x 100 копий (1000 деталей)", "mimaki", 1520, 0, 2,
     _items(*[(c, w, h, 100) for c, w, h in [
         ("a", 50, 30), ("b", 40, 40), ("c", 60, 25), ("d", 35, 55), ("e", 45, 45),
         ("f", 70, 30), ("g", 30, 30), ("h", 55, 35), ("i", 25, 60), ("j", 65, 20)]]), None, None),
]


def bench(profiles):
    ok = True
    for key, label, pid, fw, fl, gap, items, ref_size, ref_fill in BENCH:
        t0 = time.time()
        r = ln.pack(items, profiles[pid], fw, fl, gap=gap, bleed_enabled=False, allow_rotation=True)
        ms = (time.time() - t0) * 1000
        sizes = ["%dx%d" % (round(s["bbox"][2] - s["bbox"][0]), round(s["bbox"][3] - s["bbox"][1]))
                 for s in r["sheets"]]
        fill = ln.fill_ratio(items, r)
        match = ((ref_size is None or sizes == [ref_size]) and
                 (ref_fill is None or abs(round(fill, 1) - ref_fill) < 1e-9))
        ok &= match
        ref = ""
        if ref_size or ref_fill:
            ref = "  эталон C#: %s%s  %s" % (ref_size + " " if ref_size else "",
                                            "%.1f%%" % ref_fill, "OK" if match else "РАСХОЖДЕНИЕ")
        print("%s: %-52s листов=%d %-10s заполнение=%5.1f%% %6.0f мс%s"
              % (key, label, len(r["sheets"]), " ".join(sizes), fill, ms, ref))
    return ok


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("job", nargs="?", help="JSON-задание (см. demo/examples)")
    ap.add_argument("-o", "--out", default=os.path.join(HERE, "out"), help="папка для SVG")
    ap.add_argument("--profiles", default=DEFAULT_PROFILES, help="profiles.json")
    ap.add_argument("--json", action="store_true", help="вывести раскладку JSON в stdout")
    ap.add_argument("--bench", action="store_true", help="бенчмарк против эталона C#")
    a = ap.parse_args(argv)

    profiles = load_profiles(a.profiles)
    if a.bench:
        return 0 if bench(profiles) else 1
    if not a.job:
        ap.error("укажите JSON-задание или --bench")

    with open(a.job, encoding="utf-8") as f:
        job = json.load(f)
    try:
        profile, result = run_job(job, profiles)
    except ln.NestingError as e:
        print(e, file=sys.stderr)
        return 1

    if a.json:
        print(json.dumps(to_plain(result), ensure_ascii=False, indent=2))
        return 0

    os.makedirs(a.out, exist_ok=True)
    base = os.path.splitext(os.path.basename(a.job))[0]
    copies = sum(len(s["items"]) for s in result["sheets"])
    print("%s: %s, листов %d, копий %d, заполнение %.1f%%"
          % (base, profile["name"], len(result["sheets"]), copies, ln.fill_ratio(job["items"], result)))
    for s in result["sheets"]:
        path = os.path.join(a.out, "%s_sheet%d.svg" % (base, s["index"]))
        with open(path, "w", encoding="utf-8") as f:
            f.write(render_svg(job, profile, result, s))
        b = s["bbox"]
        print("  лист %d: %g × %g мм, сборка %.0f × %.0f мм, деталей %d -> %s"
              % (s["index"], s["width"], s["length"], b[2] - b[0], b[3] - b[1], len(s["items"]), path))
    return 0


if __name__ == "__main__":
    sys.exit(main())
