#!/usr/bin/env python3
"""Diff the shipped collision.json of a map against a fresh regeneration from the art GLBs.

The shipped files were produced by earlier versions of the generator/classifier. Cells that only
exist in the shipped file are stale solids: geometry the current art filter no longer considers
collidable (or that moved), which the player feels as an invisible wall. Cells only in the fresh
generation are the opposite: visible art you can walk through. Both are reported as connected
components (in world metres) so a real offender can be cut or restored by hand.

    python audit_art_collision.py [map_key] [maps_dir] [cell]

`cell` is the regeneration voxel size in metres (default 0.35, the current ship size; the occupancy
sampling grid uses the same cell so box alignment matches and the diff has no sampling aliasing).
Exit code 0 always (this is a report); inspect the components before touching collision.
"""

import json
import os
import sys
from collections import defaultdict, deque

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import gen_collision  # noqa: E402

CELL = 0.35


def occupancy(boxes):
    cells = set()
    for bx in boxes:
        for i in range(int(bx[0] / CELL), int(bx[3] / CELL) + 1):
            cx = (i + 0.5) * CELL
            if cx < bx[0] or cx > bx[3]:
                continue
            for j in range(int(bx[2] / CELL), int(bx[5] / CELL) + 1):
                cz = (j + 0.5) * CELL
                if cz < bx[2] or cz > bx[5]:
                    continue
                for k in range(int(bx[1] / CELL), int(bx[4] / CELL) + 1):
                    cy = (k + 0.5) * CELL
                    if bx[1] <= cy <= bx[4]:
                        cells.add((i, j, k))
    return cells


def components(cells, min_cells=8):
    seen = set()
    out = []
    for seed in cells:
        if seed in seen:
            continue
        q = deque([seed])
        seen.add(seed)
        comp = []
        while q:
            c = q.popleft()
            comp.append(c)
            for d in (
                (1, 0, 0),
                (-1, 0, 0),
                (0, 1, 0),
                (0, -1, 0),
                (0, 0, 1),
                (0, 0, -1),
            ):
                n = (c[0] + d[0], c[1] + d[1], c[2] + d[2])
                if n in cells and n not in seen:
                    seen.add(n)
                    q.append(n)
        if len(comp) >= min_cells:
            # cells are (i, j, k) = (x, z, y) indices, matching occupancy().
            xs = [c[0] for c in comp]
            zs = [c[1] for c in comp]
            ys = [c[2] for c in comp]
            out.append(
                {
                    "cells": len(comp),
                    "vol": len(comp) * CELL**3,
                    "center": (
                        (min(xs) + max(xs) + 1) * CELL / 2,
                        (min(ys) + max(ys) + 1) * CELL / 2,
                        (min(zs) + max(zs) + 1) * CELL / 2,
                    ),
                    "bbox": (
                        min(xs) * CELL,
                        min(ys) * CELL,
                        min(zs) * CELL,
                        (max(xs) + 1) * CELL,
                        (max(ys) + 1) * CELL,
                        (max(zs) + 1) * CELL,
                    ),
                }
            )
    return sorted(out, key=lambda c: -c["vol"])


def report(label, diff, bounds=None, limit=20):
    comps = components(diff)
    if bounds is not None:
        bx0, by0, bz0, bx1, by1, bz1 = bounds
        comps = [
            c
            for c in comps
            if c["bbox"][3] >= bx0
            and c["bbox"][0] <= bx1
            and c["bbox"][5] >= bz0
            and c["bbox"][2] <= bz1
            and c["bbox"][4] >= by0
            and c["bbox"][1] <= by1
        ]
    print(
        f"{label}: {len(diff)} cells ({len(diff) * CELL**3:.1f} m3), {len(comps)} components >= 1 m3 in drill area"
    )
    for c in comps[:limit]:
        ctr = c["center"]
        bb = c["bbox"]
        print(
            f"   vol={c['vol']:6.1f} m3 center=({ctr[0]:7.2f},{ctr[1]:6.2f},{ctr[2]:7.2f}) "
            f"bbox x[{bb[0]:.1f}..{bb[3]:.1f}] y[{bb[1]:.1f}..{bb[4]:.1f}] z[{bb[2]:.1f}..{bb[5]:.1f}]"
        )
    return comps


def drill_bounds(key, pad=8.0):
    """Authored-point bounds of the map's drill spots (mirrored when the spot file says so), padded."""
    import glob
    import re

    vt = re.compile(r"V\(\s*(-?[\d.]+)f?\s*,\s*(-?[\d.]+)f?\s*,\s*(-?[\d.]+)f?\s*\)")
    pts = []
    for path in glob.glob(
        os.path.join(HERE, "..", "..", "CaValAim", "src", "Maps", "MapSpots.*.cs")
    ):
        txt = open(path, encoding="utf-8", errors="replace").read()
        folder = re.search(r'RealMapFolder\s*=\s*"maps/([a-z]+)"', txt)
        if not folder or folder.group(1) != key:
            continue
        mirrored = bool(re.search(r"\}\s*\.Mirrored\(\)", txt))
        for t in vt.findall(txt):
            x, y, z = (float(v) for v in t)
            pts.append((-x if mirrored else x, y, z))
    if not pts:
        return None
    return (
        min(p[0] for p in pts) - pad,
        min(p[1] for p in pts) - 3.0,
        min(p[2] for p in pts) - pad,
        max(p[0] for p in pts) + pad,
        max(p[1] for p in pts) + 6.0,
        max(p[2] for p in pts) + pad,
    )


def main():
    global CELL
    key = sys.argv[1] if len(sys.argv) > 1 else "ascent"
    base = (
        sys.argv[2]
        if len(sys.argv) > 2
        else os.path.join(HERE, "..", "..", "dist-maps", "maps")
    )
    if len(sys.argv) > 3:
        CELL = float(sys.argv[3])
    folder = os.path.join(base, key)
    shipped_path = os.path.join(folder, "collision.json")
    shipped = json.load(open(shipped_path))["boxes"]
    print(
        f"[{key}] shipped={len(shipped)} boxes; regenerating from art (cell={CELL})..."
    )
    fresh, tris = gen_collision.generate(folder, cell=CELL)
    print(f"[{key}] fresh={len(fresh)} boxes from {tris} tris")
    a = occupancy(shipped)
    b = occupancy(fresh)
    print(
        f"[{key}] occupied cells: shipped={len(a)} fresh={len(b)} shared={len(a & b)}"
    )
    bounds = drill_bounds(key)
    print(
        f"[{key}] drill bounds: {None if bounds is None else [round(v, 1) for v in bounds]}"
    )
    report("shipped-only (invisible-wall candidates)", a - b, bounds)
    report("fresh-only (walk-through candidates)", b - a, bounds)
    return 0


if __name__ == "__main__":
    sys.exit(main())
