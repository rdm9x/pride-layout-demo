"""Нестинг LayoutPlugin без CorelDRAW — построчный порт C#-ядра на Python.

Источник (и эталон поведения) — plugin/src/LayoutPlugin.Core:
  Nesting/MaxRectsBin.cs   -> MaxRectsBin
  Nesting/NestingEngine.cs -> pack()
  Nesting/MarkGeometry.cs  -> mark_margin()
  Corel/MarkDrawer.cs      -> marks()   (геометрия меток; в плагине она рисуется через COM)

Порядок обхода списков, допуски (EPS) и правила тай-брейка сохранены один в один,
поэтому раскладка совпадает с C#-версией до координаты. Совпадение проверяется
в CI: демо-консоль demo/NestDemo собирает те же .cs-файлы ядра и сравнивает вывод.

Координаты — миллиметры, начало в левом верхнем углу листа, ось Y вниз.
Только стандартная библиотека, Python 3.8+.
"""

import math

EPS = 1e-6

# NestingEngine.cs
MAX_ROLL_LENGTH = 30000.0  # максимальная длина одной страницы рулона, мм
ROLL_ROUNDING = 10.0       # длина рулонной страницы округляется вверх, мм
CAPTION_BAND_MM = 4.0      # полоса служебной подписи внизу сборки, мм


class NestingError(Exception):
    pass


class RectD(object):
    __slots__ = ("x", "y", "w", "h")

    def __init__(self, x, y, w, h):
        self.x, self.y, self.w, self.h = x, y, w, h

    def contains(self, o):
        return (o.x >= self.x - EPS and o.y >= self.y - EPS and
                o.x + o.w <= self.x + self.w + EPS and o.y + o.h <= self.y + self.h + EPS)


class MaxRectsBin(object):
    """MaxRects, эвристика Bottom-Left: минимальный нижний край (Y+H) → левее → плотнее."""

    def __init__(self, width, height, allow_rotation):
        self.width = width
        self.height = height
        self.allow_rotation = allow_rotation
        self._free = [RectD(0.0, 0.0, width, height)]

    def insert(self, w, h):
        """Возвращает (RectD, rotated) или None, если не влезло."""
        best = [float("inf"), float("inf"), float("inf")]  # top, x, short-side-fit
        placed, rotated = None, False

        for fr in self._free:
            if fr.w >= w - EPS and fr.h >= h - EPS:
                top = fr.y + h
                sf = min(fr.w - w, fr.h - h)
                if _better(top, fr.x, sf, best):
                    placed, rotated = RectD(fr.x, fr.y, w, h), False

            if (self.allow_rotation and abs(w - h) > EPS and
                    fr.w >= h - EPS and fr.h >= w - EPS):
                top = fr.y + w
                sf = min(fr.w - h, fr.h - w)
                if _better(top, fr.x, sf, best):
                    placed, rotated = RectD(fr.x, fr.y, h, w), True

        if placed is None:
            return None
        self._place_rect(placed)
        return placed, rotated

    def _place_rect(self, node):
        new_free = []
        free = self._free
        for i in range(len(free) - 1, -1, -1):
            fr = free[i]
            if (node.x >= fr.x + fr.w - EPS or node.x + node.w <= fr.x + EPS or
                    node.y >= fr.y + fr.h - EPS or node.y + node.h <= fr.y + EPS):
                continue  # не пересекаются
            del free[i]

            if node.x - fr.x > EPS:
                new_free.append(RectD(fr.x, fr.y, node.x - fr.x, fr.h))
            node_right, fr_right = node.x + node.w, fr.x + fr.w
            if fr_right - node_right > EPS:
                new_free.append(RectD(node_right, fr.y, fr_right - node_right, fr.h))
            if node.y - fr.y > EPS:
                new_free.append(RectD(fr.x, fr.y, fr.w, node.y - fr.y))
            node_bottom, fr_bottom = node.y + node.h, fr.y + fr.h
            if fr_bottom - node_bottom > EPS:
                new_free.append(RectD(fr.x, node_bottom, fr.w, fr_bottom - node_bottom))

        free.extend(new_free)
        self._prune()

    def _prune(self):
        free = self._free
        i = 0
        while i < len(free):
            j = i + 1
            removed_i = False
            while j < len(free):
                if free[j].contains(free[i]):
                    del free[i]
                    removed_i = True
                    break
                if free[i].contains(free[j]):
                    del free[j]
                    continue
                j += 1
            if not removed_i:
                i += 1


def _better(top, x, sf, best):
    b_top, b_x, b_short = best
    better = (top < b_top - EPS or
              (abs(top - b_top) < EPS and
               (x < b_x - EPS or (abs(x - b_x) < EPS and sf < b_short - EPS))))
    if better:
        best[0], best[1], best[2] = top, x, sf
    return better


# ---------------------------------------------------------------- MarkGeometry.cs

def mark_margin(profile, large_marks):
    """Ширина зоны меток по периметру раскладки, мм."""
    m = profile.get("mark") or {}
    t = profile.get("markType", "frame")
    if t == "cornerTicks":
        size = _nz(m.get("sizeLarge"), 25) if large_marks else _nz(m.get("sizeSmall"), 15)
        return size + _nz(m.get("clearance"), 2)
    if t == "cameraDot":
        return _nz(m.get("diameter"), 6) + _nz(m.get("clearance"), 3)
    if t == "frame":
        return _nz(m.get("offset"), 2) + _nz(m.get("strokeWidth"), 0.5)
    return 5.0


def _nz(v, default):
    return default if v is None else float(v)


# --------------------------------------------------------------- NestingEngine.cs

def pack(items, profile, field_width, field_length=0.0, gap=None, bleed=None,
         bleed_enabled=False, allow_rotation=None):
    """Раскладка копий по листам/рулону.

    items: [{"name", "w", "h", "copies"}], размеры — мм (габарит = контур реза).
    Возвращает {"roll": bool, "sheets": [sheet...]}, где sheet — dict с полями
    index, width, length, margin, largeMarks, pad, captionBand, bbox, items[].
    """
    if not items:
        raise NestingError("Список макетов пуст.")
    if gap is None:
        gap = float(profile.get("gapDefault", 2))
    if bleed is None:
        bleed = float(profile.get("bleedDefault", 3))
    if allow_rotation is None:
        allow_rotation = bool(profile.get("allowRotation", True))

    roll = (profile.get("field") or {}).get("mode") == "roll"
    pad = bleed if bleed_enabled else 0.0
    mark = profile.get("mark") or {}

    # Mimaki: размер уголка зависит от длины сборки → до двух проходов
    large = False
    attempt = 0
    while True:
        margin = mark_margin(profile, large)
        result = _pack_once(items, profile, field_width, field_length, gap,
                            allow_rotation, roll, pad, margin, large)
        threshold = mark.get("sizeThreshold")
        threshold = float("inf") if threshold is None else float(threshold)
        max_dim = max((max(s["width"], s["length"]) for s in result["sheets"]), default=0)
        if (profile.get("markType") == "cornerTicks" and not large and attempt == 0
                and max_dim > threshold):
            large = True
            attempt += 1
            continue
        return result


def _pack_once(items, profile, field_width, field_length, gap, allow_rotation,
               roll, pad, margin, large):
    field_len = field_length if field_length > 0 else (MAX_ROLL_LENGTH if roll else 0)
    if field_len <= 0:
        raise NestingError("Для листового станка укажите длину поля (Д).")

    usable_w = field_width - 2 * margin
    usable_h = field_len - 2 * margin - CAPTION_BAND_MM
    if usable_w <= 0 or usable_h <= 0:
        raise NestingError("Поле меньше зоны меток — увеличьте размеры поля.")

    # трюк с зазором: деталь и контейнер расширяются на gap
    bin_w = usable_w + gap
    bin_h = usable_h + gap

    # очередь: крупные макеты первыми (по площади), копии одного макета подряд;
    # sorted() устойчив, как OrderByDescending().ThenBy(idx)
    order = sorted(range(len(items)), key=lambda i: (-items[i]["w"] * items[i]["h"], i))
    queue = [(idx, c) for idx in order for c in range(1, max(1, int(items[idx].get("copies", 1))) + 1)]

    bins, sheets = [], []
    for idx, copy in queue:
        it = items[idx]
        w = it["w"] + 2 * pad + gap
        h = it["h"] + 2 * pad + gap

        fits = ((w <= bin_w + EPS and h <= bin_h + EPS) or
                (allow_rotation and h <= bin_w + EPS and w <= bin_h + EPS))
        if not fits:
            raise NestingError(
                "Строка %d («%s», %g×%g мм): деталь с зазором, вылетом и зоной меток "
                "не помещается в поле." % (idx + 1, it.get("name", ""), it["w"], it["h"]))

        res, bin_idx = None, -1
        for i, b in enumerate(bins):
            res = b.insert(w, h)
            if res is not None:
                bin_idx = i
                break
        if bin_idx < 0:
            b = MaxRectsBin(bin_w, bin_h, allow_rotation)
            res = b.insert(w, h)
            if res is None:
                raise NestingError("Строка %d («%s»): деталь не поместилась даже на пустой лист."
                                   % (idx + 1, it.get("name", "")))
            bins.append(b)
            sheets.append({
                "index": len(sheets) + 1, "width": field_width, "length": field_len,
                "margin": margin, "largeMarks": large, "pad": pad,
                "captionBand": CAPTION_BAND_MM, "items": [],
            })
            bin_idx = len(bins) - 1

        node, rot = res
        gw, gh = (it["h"], it["w"]) if rot else (it["w"], it["h"])
        sheets[bin_idx]["items"].append({
            "item": idx, "name": it.get("name", ""), "copy": copy,
            "x": margin + node.x + pad, "y": margin + node.y + pad,
            "w": gw, "h": gh, "rotated": rot,
        })

    for sh in sheets:
        its, p = sh["items"], sh["pad"]
        sh["bbox"] = [
            min(i["x"] for i in its) - p,
            min(i["y"] for i in its) - p,
            max(i["x"] + i["w"] for i in its) + p,
            # снизу — полоса подписи, рамка/метки охватывают её
            max(i["y"] + i["h"] for i in its) + p + sh["captionBand"],
        ]
        if roll and not field_length > 0:
            ln = sh["bbox"][3] + sh["margin"]
            sh["length"] = math.ceil(ln / ROLL_ROUNDING) * ROLL_ROUNDING

    return {"roll": roll, "sheets": sheets}


# ------------------------------------------------------------------ MarkDrawer.cs

def marks(sheet, profile):
    """Геометрия меток станка для листа (те же формулы, что в MarkDrawer.cs,
    пересчитанные в систему «Y вниз»).

    Возвращает dict: {"type", "frame": [x1,y1,x2,y2,stroke] | None,
                      "dots": [[cx,cy,r]...], "ticks": [[(x,y),...]...], "stroke"}
    """
    m = profile.get("mark") or {}
    x1, y_top, x2, y_bot = sheet["bbox"]
    t = profile.get("markType", "frame")
    out = {"type": t, "frame": None, "dots": [], "ticks": [], "stroke": 0.0}
    length = y_bot - y_top

    if t == "frame":
        off = _nz(m.get("offset"), 2)
        out["stroke"] = _nz(m.get("strokeWidth"), 0.5)
        out["frame"] = [x1 - off, y_top - off, x2 + off, y_bot + off]

    elif t == "cameraDot":
        c = _nz(m.get("clearance"), 3)
        r = _nz(m.get("diameter"), 6) / 2.0
        cx_l, cx_r = x1 - c - r, x2 + c + r
        dots = [[cx_l, y_top - c - r, r], [cx_r, y_top - c - r, r],
                [cx_l, y_bot + c + r, r], [cx_r, y_bot + c + r, r]]
        step = _nz(m.get("intermediateStep"), 0)
        frm = m.get("intermediateFrom")
        if frm is not None and length > frm and step > 0:
            d = step
            while d < length - 1:
                dots.append([cx_l, y_top + d, r])
                dots.append([cx_r, y_top + d, r])
                d += step
        out["dots"] = dots

    elif t == "cornerTicks":
        c = _nz(m.get("clearance"), 2)
        size = _nz(m.get("sizeLarge"), 25) if sheet["largeMarks"] else _nz(m.get("sizeSmall"), 15)
        out["stroke"] = _nz(m.get("strokeWidth"), 1.0)
        bx1, bx2, by_t, by_b = x1 - c, x2 + c, y_top - c, y_bot + c
        # уголок: «кончик плеча → вершина → кончик плеча», плечи наружу от центра
        out["ticks"] = [
            [(bx1 - size, by_t), (bx1, by_t), (bx1, by_t - size)],  # левый верхний
            [(bx2 + size, by_t), (bx2, by_t), (bx2, by_t - size)],  # правый верхний
            [(bx1 - size, by_b), (bx1, by_b), (bx1, by_b + size)],  # левый нижний
            [(bx2 + size, by_b), (bx2, by_b), (bx2, by_b + size)],  # правый нижний
        ]
        step = _nz(m.get("intermediateStep"), 0)
        frm = m.get("intermediateFrom")
        if frm is not None and length > frm and step > 0:
            d = step
            while d < length - 1:
                y = y_top + d
                out["ticks"].append([(bx1, y), (bx1 - size, y)])
                out["ticks"].append([(bx2, y), (bx2 + size, y)])
                d += step
    return out


def fill_ratio(items, result):
    """% заполнения как в tests/NestBench.ps1: площадь деталей / площадь bbox сборок."""
    area = sum(i["w"] * i["h"] * max(1, int(i.get("copies", 1))) for i in items)
    bbox_area = sum((s["bbox"][2] - s["bbox"][0]) * (s["bbox"][3] - s["bbox"][1])
                    for s in result["sheets"])
    return 100.0 * area / bbox_area
