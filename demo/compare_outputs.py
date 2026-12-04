#!/usr/bin/env python3
"""Сравнивает раскладку C# (demo/NestDemo) и Python-порта: compare_outputs.py cs.json py.json"""

import json
import sys


def walk(a, b, path="$"):
    if isinstance(a, dict):
        assert isinstance(b, dict) and set(a) == set(b), "%s: разные ключи %s / %s" % (path, sorted(a), sorted(b))
        for k in a:
            walk(a[k], b[k], "%s.%s" % (path, k))
    elif isinstance(a, list):
        assert isinstance(b, list) and len(a) == len(b), "%s: разная длина" % path
        for i, (x, y) in enumerate(zip(a, b)):
            walk(x, y, "%s[%d]" % (path, i))
    elif isinstance(a, bool) or isinstance(b, bool):
        assert a == b, "%s: %r != %r" % (path, a, b)
    elif isinstance(a, (int, float)):
        assert abs(a - b) <= 1e-6, "%s: %r != %r" % (path, a, b)
    else:
        assert a == b, "%s: %r != %r" % (path, a, b)


if __name__ == "__main__":
    with open(sys.argv[1], encoding="utf-8-sig") as f:
        cs = json.load(f)
    with open(sys.argv[2], encoding="utf-8") as f:
        py = json.load(f)
    walk(cs, py)
    n = sum(len(s["items"]) for s in cs["sheets"])
    print("OK: C# и Python совпадают (%d листов, %d размещений)" % (len(cs["sheets"]), n))
