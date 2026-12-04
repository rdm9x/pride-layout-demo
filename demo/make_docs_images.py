#!/usr/bin/env python3
"""Пересобирает картинки для README из настоящего вывода нестинга.

  python3 demo/make_docs_images.py            # SVG в docs/img/
  python3 demo/make_docs_images.py --png      # + docs/cover.png (нужен Google Chrome / Chromium)

Все раскладки на картинках — результат layoutnest.pack() на файлах demo/examples/*.json,
ничего не нарисовано руками.
"""

import glob
import json
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, HERE)
import layoutnest as ln  # noqa: E402
import nest_demo as nd  # noqa: E402

IMG = os.path.join(ROOT, "docs", "img")


def sheets_svg(profiles):
    out = []
    for path in sorted(glob.glob(os.path.join(HERE, "examples", "*.json"))):
        with open(path, encoding="utf-8") as f:
            job = json.load(f)
        profile, result = nd.run_job(job, profiles)
        base = os.path.splitext(os.path.basename(path))[0]
        for s in result["sheets"]:
            name = "%s_sheet%d.svg" % (base, s["index"])
            with open(os.path.join(IMG, name), "w", encoding="utf-8") as f:
                f.write(nd.render_svg(job, profile, result, s))
            out.append(name)
    return out


MINI_ITEMS = [
    {"name": "A", "w": 60, "h": 40, "copies": 5},
    {"name": "B", "w": 40, "h": 40, "copies": 4},
    {"name": "C", "w": 70, "h": 25, "copies": 3},
]


def marks_svg(profiles):
    """Три мини-сборки одного набора под три типа меток — бок о бок."""
    cells = []
    for pid, field, title in (("laser", [240, 190], "Лазер / фреза: рамка 0.5 мм"),
                              ("iecho", [240, 215], "iEcho: круги Ø6 для камеры"),
                              ("mimaki", [200, 0], "Mimaki FineCut: уголки")):
        job = {"profile": pid, "field": field, "gap": 3, "bleed": 2, "bleedEnabled": True,
               "items": MINI_ITEMS, "caption": {"project": "DEMO", "assembly": "СБ-0"}}
        profile, result = nd.run_job(job, profiles)
        svg = nd.render_svg(job, profile, result, result["sheets"][0], scale=2.0, header=False)
        cells.append((title, svg))
    w_cell = 420
    parts = ['<svg xmlns="http://www.w3.org/2000/svg" width="%d" height="%d" '
             'font-family="Inter, Segoe UI, Helvetica, Arial, sans-serif">' % (w_cell * 3, 400),
             '<rect width="100%" height="100%" fill="#eef0f3"/>']
    for i, (title, svg) in enumerate(cells):
        x = i * w_cell + 10
        parts.append('<text x="%d" y="24" font-size="15" font-weight="600" fill="#1f2430">%s</text>'
                     % (x, title))
        inner = svg.split(">", 1)[1].rsplit("</svg>", 1)[0]
        head = svg.split(">", 1)[0]
        vb = head.split('viewBox="')[1].split('"')[0]
        parts.append('<svg x="%d" y="36" width="%d" height="360" viewBox="%s" '
                     'preserveAspectRatio="xMidYMin meet">%s</svg>' % (x, w_cell - 20, vb, inner))
    parts.append("</svg>")
    with open(os.path.join(IMG, "marks.svg"), "w", encoding="utf-8") as f:
        f.write("\n".join(parts))


def find_chrome():
    for c in ("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
              "/Applications/Chromium.app/Contents/MacOS/Chromium",
              shutil.which("google-chrome"), shutil.which("chromium"), shutil.which("chromium-browser")):
        if c and os.path.exists(c):
            return c
    return None


def cover_png(profiles):
    with open(os.path.join(HERE, "examples", "mimaki-roll.json"), encoding="utf-8") as f:
        job = json.load(f)
    profile, result = nd.run_job(job, profiles)
    svg = nd.render_svg(job, profile, result, result["sheets"][0], scale=0.52, header=False)
    fill = ln.fill_ratio(job["items"], result)
    copies = sum(len(s["items"]) for s in result["sheets"])
    html = """<!doctype html><html><head><meta charset="utf-8"><style>
body{margin:0;width:1280px;height:640px;background:#151a23;font-family:Inter,"Segoe UI",Helvetica,Arial,sans-serif;
color:#e9edf3;display:flex;overflow:hidden}
.l{width:600px;padding:64px 0 0 64px;box-sizing:border-box}
.k{font-size:15px;letter-spacing:.14em;text-transform:uppercase;color:#8fa3bf}
h1{font-size:50px;line-height:1.05;margin:18px 0 18px;font-weight:700}
p{font-size:21px;line-height:1.45;color:#b8c3d3;margin:0 0 28px}
.chips span{display:inline-block;border:1px solid #33405a;border-radius:18px;padding:6px 14px;margin:0 8px 10px 0;
font-size:15px;color:#cfd8e6;background:#1c2330}
.stat{margin-top:22px;font-size:15px;color:#8fa3bf}.stat b{color:#e9edf3;font-size:22px;margin-right:4px}
.r{flex:1;display:flex;align-items:center;justify-content:center;padding-right:40px}
.r svg{border-radius:10px;box-shadow:0 12px 40px rgba(0,0,0,.45)}
</style></head><body><div class="l"><div class="k">PRIDE · печать и резка</div>
<h1>LayoutPlugin<br>для CorelDRAW</h1>
<p>Раскладывает тиражи макетов по листу или рулону, ставит метки станка и выгружает PDF печати + файл реза.</p>
<div class="chips"><span>C# · .NET 4.8</span><span>MaxRects</span><span>Mimaki · iEcho</span><span>лазер · фреза</span></div>
<div class="stat"><b>%d</b>копий &nbsp;·&nbsp; <b>%.0f%%</b>заполнение &nbsp;·&nbsp; рулон <b>%g</b>мм</div>
</div><div class="r">%s</div></body></html>""" % (copies, fill, result["sheets"][0]["width"], svg)
    chrome = find_chrome()
    if not chrome:
        print("Chrome/Chromium не найден — docs/cover.png не обновлён")
        return
    tmp = tempfile.mkdtemp()
    page = os.path.join(tmp, "cover.html")
    with open(page, "w", encoding="utf-8") as f:
        f.write(html)
    out = os.path.join(ROOT, "docs", "cover.png")
    subprocess.run([chrome, "--headless=new", "--disable-gpu", "--hide-scrollbars",
                    "--user-data-dir=" + os.path.join(tmp, "profile"),
                    "--window-size=1280,640", "--screenshot=" + out, "file://" + page],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    shutil.rmtree(tmp, ignore_errors=True)
    print("docs/cover.png")


def main():
    os.makedirs(IMG, exist_ok=True)
    profiles = nd.load_profiles()
    for n in sheets_svg(profiles):
        print("docs/img/" + n)
    marks_svg(profiles)
    print("docs/img/marks.svg")
    if "--png" in sys.argv:
        cover_png(profiles)


if __name__ == "__main__":
    main()
