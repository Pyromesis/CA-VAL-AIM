#!/usr/bin/env python3
"""Find invisible walls on authored sight lines: enemy eye -> choke.

For every enemy spot whose straight sight line to the choke is blocked by the shipped collision,
report the first blocking box, the exact hit point, and the distance from that point to the nearest
drawn art triangle. A blocker whose hit point sits in empty air (no art surface within ~0.45 m) is
sealing a visible opening - an invisible wall. Small distances mean a real wall/glass/frame.

    python audit_openings.py [map_key]        (default: all maps with a real folder)

Read-only report.
"""

import glob
import json
import math
import os
import sys
from collections import defaultdict

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import audit_collision as ac
import gen_collision

BASE = os.path.join(HERE, "..", "..", "dist-maps", "maps")
CELL = 1.0


def first_blocker(a, b, boxes):
    d = [b[i] - a[i] for i in range(3)]
    L = math.dist(a, b)
    if L < 1e-4:
        return None
    dd = [v / L for v in d]
    best = None
    for bx in boxes:
        tmin, tmax = 0.0, float("inf")
        ok = True
        for i in range(3):
            lo, hi = bx[i], bx[i + 3]
            if abs(dd[i]) < 1e-8:
                if a[i] < lo or a[i] > hi:
                    ok = False
                    break
                continue
            t1, t2 = (lo - a[i]) / dd[i], (hi - a[i]) / dd[i]
            if t1 > t2:
                t1, t2 = t2, t1
            tmin, tmax = max(tmin, t1), min(tmax, t2)
            if tmin > tmax:
                ok = False
                break
        if ok and tmin < L - 0.05 and (best is None or tmin < best[0]):
            best = (tmin, bx, dd)
    return best


def tri_distance(p, a, b, c):
    """Exact distance from point p to triangle abc (closest point on the triangle)."""
    import numpy as np

    p = np.asarray(p, dtype=np.float64)
    a = np.asarray(a, dtype=np.float64)
    b = np.asarray(b, dtype=np.float64)
    c = np.asarray(c, dtype=np.float64)
    ab, ac, ap = b - a, c - a, p - a
    d1 = float(ab @ ap)
    d2 = float(ac @ ap)
    if d1 <= 0 and d2 <= 0:
        q = a
    else:
        bp = p - b
        d3 = float(ab @ bp)
        d4 = float(ac @ bp)
        if d3 >= 0 and d4 <= d3:
            q = b
        else:
            vc = d1 * d4 - d3 * d2
            if vc <= 0 and d1 >= 0 and d3 <= 0:
                v = d1 / (d1 - d3) if d1 != d3 else 0.0
                q = a + v * ab
            else:
                cp = p - c
                d5 = float(ab @ cp)
                d6 = float(ac @ cp)
                if d6 >= 0 and d5 <= d6:
                    q = c
                else:
                    vb = d5 * d2 - d1 * d6
                    if vb <= 0 and d2 >= 0 and d6 <= 0:
                        w = d2 / (d2 - d6) if d2 != d6 else 0.0
                        q = a + w * ac
                    else:
                        va = d3 * d6 - d5 * d4
                        if va <= 0 and (d4 - d3) >= 0 and (d5 - d6) >= 0:
                            w = (d4 - d3) / ((d4 - d3) + (d5 - d6))
                            q = b + w * (c - b)
                        else:
                            denom = 1.0 / (va + vb + vc) if (va + vb + vc) != 0 else 0.0
                            v = vb * denom
                            w = vc * denom
                            q = a + ab * v + ac * w
    return float(np.linalg.norm(p - q))


class ArtHash:
    """Drawn triangles of a map folder in the collision frame, hashed by AABB cells."""

    def __init__(self, folder, bounds):
        self.grid = defaultdict(list)
        levels, origin, _man = gen_collision.map_levels(folder)
        ox, oy, oz = origin
        bx0, by0, bz0, bx1, by1, bz1 = bounds
        total = 0
        for level in levels:
            if not gen_collision.level_drawn(level):
                continue
            path = os.path.join(folder, level + ".glb")
            if not os.path.exists(path) or os.path.getsize(path) < 1024:
                continue
            js = gen_collision.read_glb(path)
            for pos, tri in gen_collision.world_triangles(js):
                w = pos[tri]
                f = w.copy()
                f[:, :, 0] = w[:, :, 2] + ox
                f[:, :, 1] = w[:, :, 1] + oy
                f[:, :, 2] = -w[:, :, 0] + oz
                for t in f:
                    mn = t.min(axis=0)
                    mx = t.max(axis=0)
                    if (
                        mx[0] < bx0
                        or mn[0] > bx1
                        or mx[1] < by0
                        or mn[1] > by1
                        or mx[2] < bz0
                        or mn[2] > bz1
                    ):
                        continue
                    total += 1
                    i0, j0, k0 = (
                        math.floor(mn[0] / CELL),
                        math.floor(mn[1] / CELL),
                        math.floor(mn[2] / CELL),
                    )
                    i1, j1, k1 = (
                        math.floor(mx[0] / CELL),
                        math.floor(mx[1] / CELL),
                        math.floor(mx[2] / CELL),
                    )
                    if (i1 - i0 + 1) * (j1 - j0 + 1) * (k1 - k0 + 1) > 512:
                        # Huge backdrop plate: index by centroid only (queries near it still find it via neighbours).
                        c = t.mean(axis=0)
                        i0 = i1 = math.floor(c[0] / CELL)
                        j0 = j1 = math.floor(c[1] / CELL)
                        k0 = k1 = math.floor(c[2] / CELL)
                    tri = tuple(tuple(float(x) for x in v) for v in t)
                    for i in range(i0, i1 + 1):
                        for j in range(j0, j1 + 1):
                            for k in range(k0, k1 + 1):
                                self.grid[(i, j, k)].append(tri)
            del js
        print(f"    art triangles in bounds: {total}")

    def nearest(self, point, radius=2):
        ci = (
            math.floor(point[0] / CELL),
            math.floor(point[1] / CELL),
            math.floor(point[2] / CELL),
        )
        best = None
        seen = set()
        for dx in range(-radius, radius + 1):
            for dy in range(-radius, radius + 1):
                for dz in range(-radius, radius + 1):
                    for tri in self.grid.get((ci[0] + dx, ci[1] + dy, ci[2] + dz), ()):
                        key = id(tri)
                        if key in seen:
                            continue
                        seen.add(key)
                        d = tri_distance(point, tri[0], tri[1], tri[2])
                        if best is None or d < best:
                            best = d
                            if best < 0.02:
                                return best
        return best


def main():
    only = sys.argv[1] if len(sys.argv) > 1 else None
    suspects = 0
    for path in sorted(glob.glob(os.path.join(ac.SPOTS, "MapSpots.*.cs"))):
        spot = ac.read_spot(path)
        if not spot:
            continue
        key, start, choke, enemies, plants, retakes = spot
        if only and key != only:
            continue
        folder = os.path.join(BASE, key)
        cfile = os.path.join(folder, "collision.json")
        if not os.path.exists(cfile):
            print(f"== {key}: no collision.json")
            continue
        boxes = json.load(open(cfile))["boxes"]
        world = ac.World(boxes)
        choke_eye = [choke[0], choke[1] + 1.5, choke[2]]
        print(f"== {key}: {len(enemies)} enemy sights -> choke")
        art = None
        bounds = None
        for name, x, y, z in enemies:
            # Runtime resolves authored feet onto the real floor (SpawnSafety); mirror that for the eye,
            # otherwise a spot authored inside/under its prop reads as blocked by the prop itself.
            floor = world.ground(x, z, y, step=2.2)
            resolved_y = floor if floor > -1e8 else y
            eye = [x, resolved_y + 1.5, z]
            hit = first_blocker(eye, choke_eye, boxes)
            if hit is None:
                continue
            t, bx, dd = hit
            at = [eye[i] + dd[i] * t for i in range(3)]
            if art is None:
                pts = [start, choke] + [[x, y, z] for _n, x, y, z in enemies]
                bounds = (
                    min(p[0] for p in pts) - 25,
                    min(p[1] for p in pts) - 5,
                    min(p[2] for p in pts) - 25,
                    max(p[0] for p in pts) + 25,
                    max(p[1] for p in pts) + 10,
                    max(p[2] for p in pts) + 25,
                )
                art = ArtHash(folder, bounds)
            d = art.nearest(at)
            flag = "SUSPECT" if d is None or d > 0.45 else "real"
            if flag == "SUSPECT":
                suspects += 1
            print(
                f"   {flag:7s} {name}: hit=({at[0]:.2f},{at[1]:.2f},{at[2]:.2f}) box="
                f"x[{bx[0]:.2f}..{bx[3]:.2f}] y[{bx[1]:.2f}..{bx[4]:.2f}] z[{bx[2]:.2f}..{bx[5]:.2f}] "
                f"art_dist={d if d is None else round(d, 2)}"
            )
    print(f"\n{suspects} suspect sight line(s)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
