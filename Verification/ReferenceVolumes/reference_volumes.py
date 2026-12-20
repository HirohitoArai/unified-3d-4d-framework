#!/usr/bin/env python3
"""Recompute the paper's reference volumes with SciPy and compare them
against the `ref` column of the bundled mesh-export CSV.

Provenance: the calculation is the one used for the paper's reference
values (convex shapes as intersections of supporting half-spaces,
Hollow Cube as outer box minus through-hole box, inclusion-exclusion
for pairs involving the hole; each convex intersection volume from
SciPy HalfspaceIntersection + ConvexHull). It was originally run as
an audit script against a private directory layout; here the paths
point at ../reference-data/ and ../Experiment2/ so it runs as-is.
The grid-ablation profiling summary of the original audit script is
not part of the reference-volume calculation and is omitted.

Requires: Python 3, NumPy, SciPy.
Run:  python3 reference_volumes.py
"""
import importlib.util
import csv
import sys
from pathlib import Path
import numpy as np
from scipy.spatial import ConvexHull, HalfspaceIntersection
from scipy.optimize import linprog

HERE = Path(__file__).resolve().parent
DATA = HERE.parent / "reference-data"


def box(a):
    return np.c_[np.r_[np.eye(4), -np.eye(4)], np.tile(-np.asarray(a), 2)]


def overlap(a, b):
    shifted = b.copy().astype(float)
    shifted[:, -1] -= .5 * shifted[:, :4].sum(axis=1)
    eq = np.vstack([a, shifted])
    A, b = eq[:, :4], -eq[:, -1]
    result = linprog([0, 0, 0, 0, -1], np.c_[A, np.linalg.norm(A, axis=1)], b,
                     bounds=[(None, None)] * 5)
    assert result.success and result.x[-1] > 0
    vs = HalfspaceIntersection(eq, result.x[:4]).intersections
    return ConvexHull(vs).volume


def records(prefix):
    lines = next(DATA.glob(prefix + '*.csv')).read_text(
        encoding="utf-8-sig").splitlines()
    return list(csv.reader(line for line in lines
                           if not line.startswith('#') and line.strip()))


def main():
    spec = importlib.util.spec_from_file_location(
        "ex", HERE.parent / "Experiment2" / "analyze_export.py")
    ex = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(ex)
    _, obj, _ = ex.read_bin(
        next(DATA.glob("paper_mesh_export_*.bin")))
    t5 = records('paper_bench')
    t6 = records('paper_mesh')
    assert all(a[:4] + a[15:] == b for a, b in zip(t5[1:31], t6[1:], strict=True))
    print("30 pairs of 4D summary/export records match all 8 reported values")
    C, P, T = box([1] * 4), box([.3, .3, 2, .3]), box([.7, .7, 1, .7])
    hull = ConvexHull(obj['Random']['verts'])
    H = {'Cube': [(1, C)], 'Pole': [(1, P)],
         'Hollow Cube': [(1, C), (-1, T)], 'Random': [(1, hull.equations)]}
    V = {'Cube': 16, 'Pole': .864, 'Hollow Cube': 10.512, 'Random': hull.volume}
    worst = 0.0
    for j in range(1, len(t6), 3):
        a, b = t6[j][:2]
        if 'Random' not in (a, b):
            continue
        I = sum(s1 * s2 * overlap(h1, h2) for s1, h1 in H[a] for s2, h2 in H[b])
        vals = np.array([V[a] + V[b] - I, I, V[b] - I])
        diff = vals - np.array([float(row[5]) for row in t6[j:j + 3]])
        worst = max(worst, float(np.abs(diff).max()))
        print(a, b, 'vs reference (union, intersection, B-A)', diff)
    print('max |recomputed - reported reference| over Random pairs:', worst)


if __name__ == "__main__":
    sys.dont_write_bytecode = True
    main()
