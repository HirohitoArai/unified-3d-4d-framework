#!/usr/bin/env python3
"""Cross-implementation tests for Plex v2 (C# <-> Python).

Run from this directory:  python3 run_tests.py
Requires the .NET SDK (dotnet on PATH, or set DOTNET to your dotnet executable).
"""
import json
import os
import struct
import subprocess
import sys

import plex_v2

HERE = os.path.dirname(os.path.abspath(__file__))
CS_DLL = os.path.join(HERE, "bin", "Debug", "net10.0", "PlexV2.dll")
DOTNET = os.environ.get("DOTNET", "dotnet")
TMP = os.path.join(HERE, "test-output")
os.makedirs(TMP, exist_ok=True)

results = []


def check(name, condition, detail=""):
    results.append((name, bool(condition), detail))
    print(("PASS" if condition else "FAIL"), name, detail)


def run_cs(*args):
    return subprocess.run([DOTNET, CS_DLL] + list(args), cwd=HERE,
                          capture_output=True, text=True)


def cs_dump(path):
    proc = run_cs("dump", path)
    if proc.returncode != 0:
        raise RuntimeError("C# dump failed: " + proc.stderr)
    return json.loads(proc.stdout)


def py_dump(path):
    return plex_v2.dump_dict(plex_v2.read(path))


def f32(rows):
    return [[struct.unpack("<f", struct.pack("<f", x))[0] for x in row]
            for row in rows]


def same_mesh(a, b):
    # b may be the JSON sample data (decimal text). Single-precision
    # storage rounds those values, so compare against float32-rounded b
    # unless a was stored in double precision.
    if a.get("vertex_double"):
        verts_ok = a["vertices"] == b["vertices"]
    else:
        verts_ok = a["vertices"] == f32(b["vertices"])
    if a.get("normal_double"):
        normals_ok = a["normals"] == b["normals"]
    else:
        normals_ok = a["normals"] == f32(b["normals"])
    return (a["dimension"] == b["dimension"]
            and verts_ok
            and a["facets"] == b["facets"]
            and normals_ok)


def main():
    if not os.path.exists(CS_DLL):
        subprocess.run([DOTNET, "build", "-v", "q", "--nologo"],
                       cwd=HERE, check=True)

    src = json.load(open(os.path.join(HERE, "sample_data.json")))
    check("sample data is 16 vertices / 53 facets",
          len(src["vertices"]) == 16 and len(src["facets"]) == 53)

    # 1. C# writes, Python reads; Python writes, C# reads.
    cs_file = os.path.join(TMP, "from_cs.plex")
    proc = run_cs("write-sample", cs_file)
    check("C# write-sample exits 0", proc.returncode == 0, proc.stderr)
    py_file = os.path.join(TMP, "from_py.plex")
    subprocess.run([sys.executable, "plex_v2.py", "write-sample", py_file],
                   cwd=HERE, check=True, capture_output=True)

    from_cs = py_dump(cs_file)
    from_py = cs_dump(py_file)
    check("C# -> Python: vertices/facets/normals match sample",
          same_mesh(from_cs, src))
    check("Python -> C#: vertices/facets/normals match sample",
          same_mesh(from_py, src))
    # Centers are computed by each writer from the sample vertices;
    # summation order differs, so allow last-bit differences there.
    centers_close = all(
        abs(a - b) < 1e-6
        for row_a, row_b in zip(from_cs["centers"], from_py["centers"])
        for a, b in zip(row_a, row_b))
    check("cross dumps agree with each other",
          same_mesh(from_cs, from_py) and centers_close)
    check("centers present and not computed",
          from_cs["centers_computed"] is False
          and len(from_cs["centers"]) == 53)

    # 2. Round trip within each implementation, via the other as reader.
    rt = os.path.join(TMP, "roundtrip.plex")
    plex_v2.write(rt, plex_v2.read(cs_file))
    check("Python rewrite of C# file, read by C#",
          same_mesh(cs_dump(rt), src))
    rt2 = os.path.join(TMP, "roundtrip2.plex")
    data = plex_v2.read(py_file)
    plex_v2.write(rt2, data)
    check("Python rewrite of Python file, read by Python",
          same_mesh(py_dump(rt2), src))

    # 3. CRC: flip one payload byte, both readers must reject.
    raw = bytearray(open(cs_file, "rb").read())
    raw[40] ^= 0xFF
    bad = os.path.join(TMP, "corrupted.plex")
    open(bad, "wb").write(raw)
    try:
        plex_v2.read(bad)
        check("Python detects corrupted byte via CRC", False)
    except plex_v2.PlexError as e:
        check("Python detects corrupted byte via CRC", "CRC" in str(e),
              str(e))
    proc = run_cs("dump", bad)
    check("C# detects corrupted byte via CRC",
          proc.returncode != 0 and "CRC" in proc.stderr,
          proc.stderr.strip())

    # 4. No center chunk: centers are computed as facet vertex means.
    nc_cs = os.path.join(TMP, "no_center_cs.plex")
    run_cs("write-sample", nc_cs, "--no-center")
    dump = py_dump(nc_cs)
    expected = [[sum(src["vertices"][i][k] for i in facet) / 4
                 for k in range(4)] for facet in src["facets"]]
    # Single-precision vertices make exact equality with the double
    # computation above unreliable at the last bits; compare with tol.
    close = all(abs(a - b) < 1e-6
                for row_a, row_b in zip(dump["centers"], expected)
                for a, b in zip(row_a, row_b))
    check("no CENT chunk (C# file): Python computes centers",
          dump["centers_computed"] is True and close)
    nc_py = os.path.join(TMP, "no_center_py.plex")
    subprocess.run([sys.executable, "plex_v2.py", "write-sample", nc_py,
                    "--no-center"], cwd=HERE, check=True,
                   capture_output=True)
    dump = cs_dump(nc_py)
    check("no CENT chunk (Python file): C# computes centers",
          dump["centers_computed"] is True and len(dump["centers"]) == 53)

    # 5. Unknown chunk: skipped on read, preserved on rewrite.
    unk = os.path.join(TMP, "unknown.plex")
    run_cs("write-sample", unk, "--unknown")
    dump = py_dump(unk)
    check("unknown chunk skipped, mesh intact (C# -> Python)",
          dump["unknown_chunks"] == ["xtra"] and same_mesh(dump, src))
    unk_rt = os.path.join(TMP, "unknown_roundtrip.plex")
    plex_v2.write(unk_rt, plex_v2.read(unk))
    dump = cs_dump(unk_rt)
    check("unknown chunk preserved through Python rewrite (read by C#)",
          dump["unknown_chunks"] == ["xtra"] and same_mesh(dump, src))

    # 6. Chunk order change.
    order = "FACE,NORM,xtra,VERT,CENT,META"
    reordered = os.path.join(TMP, "reordered.plex")
    run_cs("write-sample", reordered, "--unknown", "--order=" + order)
    raw = open(reordered, "rb").read()
    first_type = raw[8:12].decode("ascii")
    dump = py_dump(reordered)
    check("chunk order changed (FACE first), Python reads it",
          first_type == "FACE" and same_mesh(dump, src)
          and dump["unknown_chunks"] == ["xtra"],
          "first chunk: " + first_type)
    reordered_py = os.path.join(TMP, "reordered_py.plex")
    subprocess.run([sys.executable, "plex_v2.py", "write-sample",
                    reordered_py, "--order=CENT,FACE,META,NORM,VERT"],
                   cwd=HERE, check=True, capture_output=True)
    dump = cs_dump(reordered_py)
    check("chunk order changed (Python file), C# reads it",
          same_mesh(dump, src))

    # 7. Double precision chunks (VERD/NRMD/CNTD).
    dbl = os.path.join(TMP, "double_cs.plex")
    run_cs("write-sample", dbl, "--double")
    dump = py_dump(dbl)
    check("double precision (C# -> Python)",
          dump["vertex_double"] and dump["normal_double"]
          and dump["center_double"] and same_mesh(dump, src))
    dbl_py = os.path.join(TMP, "double_py.plex")
    subprocess.run([sys.executable, "plex_v2.py", "write-sample", dbl_py,
                    "--double"], cwd=HERE, check=True, capture_output=True)
    dump = cs_dump(dbl_py)
    check("double precision (Python -> C#)",
          dump["vertex_double"] and same_mesh(dump, src))

    # 8. Independent CRC / layout verification of the sample file.
    sample = os.path.join(HERE, "sample_random.plex")
    plex_v2.write(sample, plex_v2.sample_data(
        os.path.join(HERE, "sample_data.json")))
    raw = open(sample, "rb").read()
    check("sample header is PLEX + major 2",
          raw[:4] == b"PLEX" and struct.unpack_from("<H", raw, 4)[0] == 2)
    dump = cs_dump(sample)
    check("sample_random.plex read by C# matches sample data",
          same_mesh(dump, src), "%d bytes" % len(raw))

    failed = [r for r in results if not r[1]]
    print("\n%d/%d passed" % (len(results) - len(failed), len(results)))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
