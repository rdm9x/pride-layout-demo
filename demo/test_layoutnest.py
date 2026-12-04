"""Тесты порта нестинга: python3 -m unittest discover -s demo -v"""

import glob
import json
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import layoutnest as ln  # noqa: E402
import nest_demo as nd  # noqa: E402

PROFILES = nd.load_profiles()


def _overlap(a, b, gap):
    """Пересекаются ли печатные области (габарит + вылет) с учётом зазора."""
    return not (a[2] + gap <= b[0] + 1e-6 or b[2] + gap <= a[0] + 1e-6 or
                a[3] + gap <= b[1] + 1e-6 or b[3] + gap <= a[1] + 1e-6)


class BenchAgainstCSharp(unittest.TestCase):
    def test_reference_numbers_v101(self):
        """Длины сборок и % заполнения совпадают с эталоном C#-версии (NestBench.ps1)."""
        for key, _, pid, fw, fl, gap, items, ref_size, ref_fill in nd.BENCH:
            r = ln.pack(items, PROFILES[pid], fw, fl, gap=gap, bleed_enabled=False, allow_rotation=True)
            if ref_size:
                b = r["sheets"][0]["bbox"]
                self.assertEqual("%dx%d" % (round(b[2] - b[0]), round(b[3] - b[1])), ref_size, key)
            if ref_fill:
                self.assertAlmostEqual(round(ln.fill_ratio(items, r), 1), ref_fill, msg=key)


class Invariants(unittest.TestCase):
    def check(self, job):
        profile, r = nd.run_job(job, PROFILES)
        pad = job["bleed"] if job.get("bleedEnabled") else 0
        gap = job.get("gap", profile["gapDefault"])
        total = sum(i["copies"] for i in job["items"])
        self.assertEqual(sum(len(s["items"]) for s in r["sheets"]), total, "все копии разложены")
        for s in r["sheets"]:
            m = s["margin"]
            prints = []
            for p in s["items"]:
                box = (p["x"] - pad, p["y"] - pad, p["x"] + p["w"] + pad, p["y"] + p["h"] + pad)
                # внутри зоны раскладки: зона меток по периметру + полоса подписи снизу
                self.assertGreaterEqual(box[0], m - 1e-6)
                self.assertGreaterEqual(box[1], m - 1e-6)
                self.assertLessEqual(box[2], s["width"] - m + 1e-6)
                self.assertLessEqual(box[3], s["length"] - m - ln.CAPTION_BAND_MM + 1e-6)
                it = job["items"][p["item"]]
                self.assertEqual(sorted((p["w"], p["h"])), sorted((it["w"], it["h"])))
                prints.append(box)
            for i in range(len(prints)):
                for j in range(i + 1, len(prints)):
                    self.assertFalse(_overlap(prints[i], prints[j], gap - 1e-6),
                                     "печать деталей %d и %d пересекается или зазор < %g" % (i, j, gap))
            if r["roll"] and not job["field"][1]:
                self.assertEqual(s["length"] % ln.ROLL_ROUNDING, 0, "длина рулона кратна 10 мм")
        return profile, r

    def test_examples(self):
        for path in glob.glob(os.path.join(HERE, "examples", "*.json")):
            with open(path, encoding="utf-8") as f:
                with self.subTest(os.path.basename(path)):
                    self.check(json.load(f))

    def test_mimaki_large_ticks_on_long_roll(self):
        job = {"profile": "mimaki", "field": [1000, 0], "gap": 2, "bleed": 0,
               "items": [{"name": "x", "w": 300, "h": 200, "copies": 40}]}
        _, r = self.check(job)
        s = r["sheets"][0]
        self.assertGreater(s["length"], 1500)
        self.assertTrue(s["largeMarks"])
        self.assertEqual(s["margin"], 25 + 2)

    def test_mimaki_small_ticks_on_short_roll(self):
        job = {"profile": "mimaki", "field": [1000, 0], "gap": 2, "bleed": 0,
               "items": [{"name": "x", "w": 100, "h": 100, "copies": 9}]}
        _, r = self.check(job)
        self.assertFalse(r["sheets"][0]["largeMarks"])
        self.assertEqual(r["sheets"][0]["margin"], 15 + 2)

    def test_overflow_goes_to_next_sheet(self):
        job = {"profile": "laser", "field": [600, 900], "gap": 3, "bleed": 0,
               "items": [{"name": "A4", "w": 297, "h": 210, "copies": 12}]}
        _, r = self.check(job)
        self.assertGreater(len(r["sheets"]), 1)

    def test_too_big_item(self):
        with self.assertRaises(ln.NestingError):
            ln.pack([{"name": "big", "w": 700, "h": 700, "copies": 1}], PROFILES["laser"], 600, 900)

    def test_sheet_needs_length(self):
        with self.assertRaises(ln.NestingError):
            ln.pack([{"name": "x", "w": 10, "h": 10, "copies": 1}], PROFILES["laser"], 600, 0)

    def test_iecho_intermediate_dots_on_long_sheet(self):
        with open(os.path.join(HERE, "examples", "iecho-sheet.json"), encoding="utf-8") as f:
            job = json.load(f)
        profile, r = nd.run_job(job, PROFILES)
        s = r["sheets"][0]
        self.assertGreater(s["bbox"][3] - s["bbox"][1], 3000)
        self.assertGreater(len(ln.marks(s, profile)["dots"]), 4)


if __name__ == "__main__":
    unittest.main()
