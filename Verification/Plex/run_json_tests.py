#!/usr/bin/env python3
"""JSON round-trip tests for Plex v2 (.plex -> JSON -> .plex).

Separate from run_tests.py (the 20 binary cross-implementation items):
this checks that the JSON form preserves dimension, software name,
creation/modified times, per-chunk precision, vertex coordinates and
order, facet indices and order, normals, and centers (when a center
chunk exists), and that unknown chunks and chunk storage order are
not preserved through JSON.

Run from this directory:  python3 run_json_tests.py
"""
import json
import os
import struct
import subprocess
import sys

import plex_v2

HERE = os.path.dirname(os.path.abspath(__file__))
TMP = os.path.join(HERE, "test-output")
os.makedirs(TMP, exist_ok=True)

results = []


def check(name, condition, detail=""):
    results.append((name, bool(condition), detail))
    print(("PASS" if condition else "FAIL"), name, detail)


def bits(rows, is_double):
    code = "d" if is_double else "f"
    return [[struct.pack("<" + code, x) for x in row] for row in rows]


def chunk_types(path):
    raw = open(path, "rb").read()
    types = []
    pos = 8
    while pos < len(raw):
        types.append(raw[pos:pos + 4].decode("ascii"))
        (length,) = struct.unpack_from("<Q", raw, pos + 4)
        pos += 12 + length + 4
    return types


def same_preserved(a, b):
    """a: original PlexData, b: after JSON round trip."""
    if not (a.dimension == b.dimension
            and a.software_name == b.software_name
            and a.creation_time == b.creation_time
            and a.modified_time == b.modified_time
            and a.vertex_double == b.vertex_double
            and a.normal_double == b.normal_double
            and a.center_double == b.center_double
            and a.facets == b.facets):
        return False
    if bits(a.vertices, a.vertex_double) != bits(b.vertices,
                                                  b.vertex_double):
        return False
    if bits(a.normals, a.normal_double) != bits(b.normals,
                                                b.normal_double):
        return False
    a_has = a.centers is not None and not a.centers_computed
    b_has = b.centers is not None and not b.centers_computed
    if a_has != b_has:
        return False
    if a_has and bits(a.centers, a.center_double) != bits(
            b.centers, b.center_double):
        return False
    return True


def roundtrip(name, data, include_centers=True, chunk_order=None,
              extra_unknown=None):
    src = os.path.join(TMP, name + ".plex")
    js = os.path.join(TMP, name + ".json")
    dst = os.path.join(TMP, name + "_roundtrip.plex")
    plex_v2.write(src, data, include_centers=include_centers,
                  chunk_order=chunk_order, extra_unknown=extra_unknown)
    original = plex_v2.read(src)
    # Go through actual JSON text, not just the dict.
    with open(js, "w", encoding="utf-8") as fh:
        json.dump(plex_v2.to_json_dict(original), fh, ensure_ascii=False)
    with open(js, encoding="utf-8") as fh:
        restored = plex_v2.from_json_dict(json.load(fh))
    plex_v2.write(dst, restored)
    return original, json.load(open(js, encoding="utf-8")), \
        plex_v2.read(dst), src, dst


def synthetic(dimension, vertex_double=False, normal_double=False,
              center_double=False, with_centers=True):
    """Small deterministic shape: dimension+2 vertices, 3 facets."""
    n = dimension
    data = plex_v2.PlexData()
    data.dimension = n
    data.vertices = [
        [0.1 * (i + 1) + 0.01 * k * (1 if i % 2 else -1)
         for k in range(n)]
        for i in range(n + 2)]
    data.facets = [
        [(f + k) % (n + 2) for k in range(n)] for f in range(3)]
    data.normals = [
        [0.25 * (f + 1) - 0.125 * k for k in range(n)]
        for f in range(3)]
    if with_centers:
        data.centers = [
            [sum(data.vertices[i][k] for i in facet) / n
             for k in range(n)]
            for facet in data.facets]
        data.centers_computed = False
    else:
        data.centers = None
        data.centers_computed = True
    data.creation_time = 1700000000
    data.modified_time = 1700003600
    data.software_name = "json-test (合成)"
    data.vertex_double = vertex_double
    data.normal_double = normal_double
    data.center_double = center_double
    return data


def main():
    # 1. Normal sample shape (16 vertices / 53 facets), fixed metadata.
    sample = plex_v2.sample_data(os.path.join(HERE, "sample_data.json"))
    sample.creation_time = 1700000000
    sample.modified_time = 1700003600
    sample.software_name = "json-test sample"
    original, js, restored, _, _ = roundtrip("json_sample", sample)
    check("sample: JSON keys are the specified schema",
          set(js) == {"dimension", "softwarename", "creationtime",
                      "modifiedtime", "vertexprecision",
                      "normalprecision", "centerprecision",
                      "vertices", "facets"}
          and set(js["facets"][0]) == {"indices", "normal", "center"})
    check("sample: dimension/software/times/precision preserved",
          restored.dimension == 4
          and restored.software_name == "json-test sample"
          and restored.creation_time == 1700000000
          and restored.modified_time == 1700003600
          and not restored.vertex_double
          and not restored.normal_double
          and not restored.center_double)
    check("sample: vertices/facets/normals/centers bit-identical "
          "(16 vertices, 53 facets)",
          len(restored.vertices) == 16 and len(restored.facets) == 53
          and same_preserved(original, restored))

    # 2. The shipped sample file itself.
    shipped = plex_v2.read(os.path.join(HERE, "sample_random.plex"))
    js_text = json.dumps(plex_v2.to_json_dict(shipped),
                         ensure_ascii=False)
    restored = plex_v2.from_json_dict(json.loads(js_text))
    check("sample_random.plex: JSON round trip preserves all fields",
          same_preserved(shipped, restored))

    # 3. Double precision everywhere.
    original, js, restored, _, dst = roundtrip(
        "json_double", synthetic(4, True, True, True))
    check("double: precision names and chunk types",
          js["vertexprecision"] == js["normalprecision"]
          == js["centerprecision"] == "double"
          and chunk_types(dst) == ["META", "VERD", "FACE", "NRMD",
                                   "CNTD"])
    check("double: all fields bit-identical (float64)",
          same_preserved(original, restored))

    # 4. Mixed precision per chunk.
    original, js, restored, _, dst = roundtrip(
        "json_mixed", synthetic(4, vertex_double=True,
                                normal_double=False,
                                center_double=True))
    check("mixed precision: vertex double / normal single / "
          "center double preserved",
          (js["vertexprecision"], js["normalprecision"],
           js["centerprecision"]) == ("double", "single", "double")
          and chunk_types(dst) == ["META", "VERD", "FACE", "NORM",
                                   "CNTD"]
          and same_preserved(original, restored))

    # 5. No center chunk: JSON omits center, return has no chunk.
    original, js, restored, src, dst = roundtrip(
        "json_no_center", synthetic(4, with_centers=False),
        include_centers=False)
    check("no center: JSON facets have no center key",
          all("center" not in f for f in js["facets"]))
    check("no center: round trip still has no CENT/CNTD chunk",
          "CENT" not in chunk_types(src)
          and "CENT" not in chunk_types(dst)
          and "CNTD" not in chunk_types(dst)
          and restored.centers_computed
          and same_preserved(original, restored))

    # 6. Unknown chunk and chunk order: not preserved through JSON.
    original, js, restored, src, dst = roundtrip(
        "json_unknown", synthetic(4),
        chunk_order=["FACE", "CENT", "xtra", "NORM", "VERT", "META"],
        extra_unknown=[("xtra", b"unknown chunk payload")])
    check("unknown chunk present before, dropped after JSON",
          chunk_types(src)[0] == "FACE"
          and original.unknown_chunks == [("xtra",
                                           b"unknown chunk payload")]
          and restored.unknown_chunks == []
          and "xtra" not in chunk_types(dst))
    check("chunk order not preserved (canonical order after JSON), "
          "mesh fields preserved",
          chunk_types(dst) == ["META", "VERT", "FACE", "NORM", "CENT"]
          and same_preserved(original, restored))

    # 7. Other dimensions (N=3, N=5), non-ASCII software name.
    for n in (3, 5):
        original, js, restored, _, _ = roundtrip(
            "json_dim%d" % n, synthetic(n))
        check("dimension %d: round trip preserves all fields" % n,
              restored.dimension == n
              and restored.software_name == "json-test (合成)"
              and same_preserved(original, restored))

    # 8. CLI: to-json / from-json.
    cli_json = os.path.join(TMP, "json_cli.json")
    cli_plex = os.path.join(TMP, "json_cli.plex")
    subprocess.run([sys.executable, "plex_v2.py", "to-json",
                    os.path.join(HERE, "sample_random.plex"), cli_json],
                   cwd=HERE, check=True, capture_output=True)
    subprocess.run([sys.executable, "plex_v2.py", "from-json",
                    cli_json, cli_plex],
                   cwd=HERE, check=True, capture_output=True)
    check("CLI to-json/from-json round trip preserves all fields",
          same_preserved(shipped, plex_v2.read(cli_plex)))

    failed = [r for r in results if not r[1]]
    print("\n%d/%d passed" % (len(results) - len(failed), len(results)))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
