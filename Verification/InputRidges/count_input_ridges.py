#!/usr/bin/env python3
"""Count input ridges of the paper benchmark objects.

Reads the literal vertex / facet-index / facet-normal arrays in
Assets/PaperBenchmark/PaperObjects3D.cs and PaperObjects4D.cs (no C#
is executed) and, for each input object (Cube / Pole / Hollow Cube /
Random, 3D and 4D), reports the vertex and facet counts, the volume
and area-vector-sum norm implied by the stored normals, and how many
ridges (facet subsets of size dim-1) are shared by 1, 2, 3, ...
facets -- counted both by vertex index (byID) and by rounded vertex
position (byPosition1e_4). This is the input-side ridge tally behind
the paper's input description; it measures incidence of input
ridges, not geometric gaps, watertightness, or output accuracy.

Provenance: extracted from the audit script that cross-checked the
paper's input arrays; the summary-table checks of that script are
omitted, the counting code is unchanged.

Requires: Python 3.10+ (standard library only).
Run:  python3 count_input_ridges.py [path-to-unity-project]
      (default: the project root two levels above this file)
"""
import hashlib
import itertools
import math
from collections import Counter
from pathlib import Path
import re
import struct
import sys


def require(value, reason):
    if not value:
        raise ValueError(reason)


def f32(x):
    return struct.unpack('<f', struct.pack('<f', x))[0]


def num(s):
    # Accept only numeric literals and simple rational literals. Fail on other C# expressions.
    t = s.strip().split('/')
    require(1 <= len(t) <= 2, 'Unrecognized expression ' + s[:60])
    x = [f32(float(v.strip().rstrip('fF'))) for v in t]
    return x[0] if len(x) == 1 else f32(x[0] / x[1])


def chunks(xs, n):
    require(len(xs) % n == 0, 'Wrong element count')
    return [tuple(xs[i:i + n]) for i in range(0, len(xs), n)]


def incidence(points, faces, epsilon=None):
    ids = range(len(points)) if epsilon is None else [tuple(round(x / epsilon) for x in v) for v in points]
    freq = Counter()
    for f in faces:
        for ridge in itertools.combinations(f, len(f) - 1):
            freq[tuple(sorted(ids[i] for i in ridge))] += 1
    return dict(sorted(Counter(freq.values()).items()))


def det(m):
    if len(m) == 1:
        return m[0][0]
    return sum((-1) ** j * x * det([r[:j] + r[j + 1:] for r in m[1:]]) for j, x in enumerate(m[0]))


def mesh_stats(vertices, faces, normals):
    dim = len(vertices[0])
    require(len(faces) == len(normals) and dim in [3, 4], 'Bad facet data')
    require(all(0 <= i < len(vertices) for f in faces for i in f), 'Index out of bounds')
    S = [0.0] * dim
    volume = 0.0
    for face, normal in zip(faces, normals):
        start = vertices[face[0]]
        edges = [[x - y for x, y in zip(vertices[i], start)] for i in face[1:]]
        area = math.hypot(*(det([e[:j] + e[j + 1:] for e in edges]) for j in range(dim))) / math.factorial(dim - 1)
        length = math.hypot(*normal)
        require(0 < length < math.inf, 'Invalid normal')
        for j in range(dim):
            w = area * normal[j] / length
            volume += start[j] * w / dim
            S[j] += w
    return dict(V=len(vertices), F=len(faces), byID=incidence(vertices, faces),
                byPosition1e_4=incidence(vertices, faces, 1e-4), volume=volume, S=math.hypot(*S))


def scan(src, dim):
    print(src.name, 'SHA-256', hashlib.sha256(src.read_bytes()).hexdigest())
    text = re.sub(r'//[^\n]*|/\*.*?\*/', '', src.read_text(encoding='utf-8-sig'), flags=re.S)
    blocks = re.split(r'public\s+static\s+ObjectData\s+', text)[1:]
    count = 0
    for block in blocks:
        matches = re.findall(r'(Vertices|FacetIndices|FacetNormals)\s*=\s*new\s+(?:float|int)\s*\[\s*\]\s*\{([^}]+)\}', block)
        if not matches:
            continue
        require(len(matches) == 3, 'Expected one set of three arrays per factory')
        a = {k: chunks([(int(v) if k == 'FacetIndices' else num(v)) for v in vals.strip().rstrip(',').split(',')], dim)
             for k, vals in matches}
        print(block.split('(')[0], mesh_stats(a['Vertices'], a['FacetIndices'], a['FacetNormals']))
        count += 1
    require(count == 4, 'Expected four literal input objects. Check the source layout before using these results.')


if __name__ == '__main__':
    project = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[2]
    for dim in [3, 4]:
        scan(project / 'Assets' / 'PaperBenchmark' / f'PaperObjects{dim}D.cs', dim)
