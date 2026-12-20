#!/usr/bin/env python3
"""Abnormal-input tests for Plex v2 validation (plex_v2.py).

Every binary case is made by mutating the normal sample file
(sample_random.plex) and recomputing chunk CRCs, so each rejection is
caused by the mutated field itself, not by a stale CRC -- except the
CRC cases, which corrupt a byte without recomputing. JSON and writer
cases mutate the sample data / its JSON form the same way.

Run from this directory:  python3 run_validation_tests.py
"""
import binascii
import copy
import math
import os
import struct
import sys
import tempfile

import plex_v2

HERE = os.path.dirname(os.path.abspath(__file__))
SAMPLE = os.path.join(HERE, "sample_random.plex")
TMP = tempfile.mkdtemp(prefix="plex-validation-")

results = []


def check(name, condition, detail=""):
    results.append((name, bool(condition), detail))
    print(("PASS" if condition else "FAIL"), name, detail)


# ---------------------------------------------------------------------
# Chunk-level mutation helpers over the normal sample.
# ---------------------------------------------------------------------

def parse(raw):
    major, minor = struct.unpack_from("<HH", raw, 4)
    chunks = []
    pos = 8
    while pos < len(raw):
        ctype = raw[pos:pos + 4].decode("ascii")
        (length,) = struct.unpack_from("<Q", raw, pos + 4)
        chunks.append([ctype, raw[pos + 12:pos + 12 + length]])
        pos += 12 + length + 4
    return major, minor, chunks


def build(chunks, major=2, minor=0):
    out = bytearray(b"PLEX" + struct.pack("<HH", major, minor))
    for ctype, payload in chunks:
        header = ctype.encode("ascii") + struct.pack("<Q", len(payload))
        crc = binascii.crc32(header + payload) & 0xFFFFFFFF
        out += header + payload + struct.pack("<I", crc)
    return bytes(out)


RAW = open(SAMPLE, "rb").read()
_, _, BASE_CHUNKS = parse(RAW)
BASE = plex_v2.read(SAMPLE)
N = BASE.dimension
V = len(BASE.vertices)
F = len(BASE.facets)


def chunks():
    return [[ctype, bytes(payload)] for ctype, payload in BASE_CHUNKS]


def payload_of(cs, ctype):
    return next(p for t, p in cs if t == ctype)


def replace(cs, ctype, payload):
    return [[t, payload if t == ctype else p] for t, p in cs]


def drop(cs, ctype):
    return [[t, p] for t, p in cs if t != ctype]


def meta_payload(dimension=None, reserved=0, vertex_count=None,
                 creation=None, modified=None, software=None,
                 software_len=None):
    (dim0, _r, v0, c0, m0, slen0) = struct.unpack_from(
        "<iIQQQI", payload_of(BASE_CHUNKS, "META"))
    name = payload_of(BASE_CHUNKS, "META")[36:] \
        if software is None else software
    return struct.pack(
        "<iIQQQI",
        dim0 if dimension is None else dimension,
        reserved,
        v0 if vertex_count is None else vertex_count,
        c0 if creation is None else creation,
        m0 if modified is None else modified,
        len(name) if software_len is None else software_len) + name


def face_payload(facet_count=None, first_index=None, extra=b""):
    face = payload_of(BASE_CHUNKS, "FACE")
    (f0,) = struct.unpack_from("<Q", face)
    body = bytearray(face[8:])
    if first_index is not None:
        struct.pack_into("<I", body, 0, first_index)
    return struct.pack(
        "<Q", f0 if facet_count is None else facet_count) \
        + bytes(body) + extra


def float_payload(ctype, first_values=None, truncate=0, extra=b""):
    payload = bytearray(payload_of(BASE_CHUNKS, ctype))
    if first_values is not None:
        struct.pack_into("<%df" % len(first_values), payload, 0,
                         *first_values)
    if truncate:
        payload = payload[:-truncate]
    return bytes(payload) + extra


_counter = [0]


def expect_reject(name, raw):
    _counter[0] += 1
    path = os.path.join(TMP, "case%d.plex" % _counter[0])
    with open(path, "wb") as fh:
        fh.write(raw)
    try:
        plex_v2.read(path)
    except plex_v2.PlexError as exc:
        check(name, True, str(exc))
    except Exception as exc:  # wrong exception type is a failure
        check(name, False, "raised %r instead of PlexError" % (exc,))
    else:
        check(name, False, "was accepted")


def expect_accept(name, raw):
    _counter[0] += 1
    path = os.path.join(TMP, "case%d.plex" % _counter[0])
    with open(path, "wb") as fh:
        fh.write(raw)
    try:
        data = plex_v2.read(path)
    except Exception as exc:
        check(name, False, "raised %r" % (exc,))
        return None
    check(name, True)
    return data


def main():
    check("base sample is dimension 4 / 16 vertices / 53 facets",
          (N, V, F) == (4, 16, 53))
    data = expect_accept("unmutated sample (CRC recomputed) accepted",
                         build(chunks()))
    check("unmutated sample keeps vertices/facets",
          data is not None and data.vertices == BASE.vertices
          and data.facets == BASE.facets)

    # Truncation and bad framing.
    expect_reject("truncated midway", RAW[:len(RAW) // 2])
    expect_reject("truncated inside final CRC", RAW[:-2])
    expect_reject("trailing partial chunk header", RAW + b"AB")
    expect_reject("empty file", b"")
    expect_reject("bad magic", b"PLEY" + RAW[4:])
    expect_reject("header only, no chunks", RAW[:8])

    # Invalid chunk length fields (CRC recomputed where a CRC exists).
    huge = bytearray(RAW)
    struct.pack_into("<Q", huge, 12, (1 << 64) - 1)
    expect_reject("chunk length 2**64-1 exceeds file", bytes(huge))
    over = bytearray(RAW)
    struct.pack_into("<Q", over, 12, len(RAW))
    expect_reject("chunk length beyond remaining file", bytes(over))

    # CRC corruption, standard and unknown chunks.
    corrupt = bytearray(RAW)
    corrupt[40] ^= 0xFF
    expect_reject("CRC mismatch in standard chunk", bytes(corrupt))
    with_unknown = build(chunks() + [["xtra", b"payload"]])
    corrupt = bytearray(with_unknown)
    corrupt[-6] ^= 0xFF  # inside the unknown chunk payload
    expect_reject("CRC mismatch in unknown chunk rejects whole file",
                  bytes(corrupt))

    # Missing required chunks.
    for ctype in ("META", "FACE", "VERT", "NORM"):
        expect_reject("missing required chunk %s" % ctype,
                      build(drop(chunks(), ctype)))

    # Duplicate standard chunks (META/FACE/CENT included).
    for ctype in ("META", "VERT", "FACE", "NORM", "CENT"):
        expect_reject("duplicate chunk %s" % ctype,
                      build(chunks() + [[ctype,
                                          payload_of(BASE_CHUNKS,
                                                     ctype)]]))

    # Precision pairs coexisting.
    for single, double in (("VERT", "VERD"), ("NORM", "NRMD"),
                           ("CENT", "CNTD")):
        rows = {"VERT": BASE.vertices, "NORM": BASE.normals,
                "CENT": BASE.centers}[single]
        flat = [x for row in rows for x in row]
        expect_reject("both %s and %s present" % (single, double),
                      build(chunks() + [[double, struct.pack(
                          "<%dd" % len(flat), *flat)]]))

    # Index range.
    expect_reject("facet index == vertex count",
                  build(replace(chunks(), "FACE",
                                face_payload(first_index=V))))
    expect_reject("facet index == 2**32-1",
                  build(replace(chunks(), "FACE",
                                face_payload(first_index=(1 << 32) - 1))))

    # Invalid dimension.
    for dim in (0, -1, (1 << 31) - 1):
        expect_reject("dimension %d" % dim,
                      build(replace(chunks(), "META",
                                    meta_payload(dimension=dim))))

    # Vertex count / payload length mismatches.
    expect_reject("META vertex count one too many",
                  build(replace(chunks(), "META",
                                meta_payload(vertex_count=V + 1))))
    expect_reject("META vertex count one too few",
                  build(replace(chunks(), "META",
                                meta_payload(vertex_count=V - 1))))
    expect_reject("VERT payload one float short",
                  build(replace(chunks(), "VERT",
                                float_payload("VERT", truncate=4))))
    expect_reject("VERT payload one float extra",
                  build(replace(chunks(), "VERT",
                                float_payload("VERT",
                                              extra=b"\x00" * 4))))

    # Facet / normal / center count mismatches.
    expect_reject("FACE facet count one too many",
                  build(replace(chunks(), "FACE",
                                face_payload(facet_count=F + 1))))
    expect_reject("FACE payload one extra byte",
                  build(replace(chunks(), "FACE",
                                face_payload(extra=b"\x00"))))
    expect_reject("FACE payload shorter than count field",
                  build(replace(chunks(), "FACE", b"\x01\x00\x00")))
    expect_reject("NORM payload one row short",
                  build(replace(chunks(), "NORM",
                                float_payload("NORM", truncate=4 * N))))
    expect_reject("NORM payload one row extra",
                  build(replace(chunks(), "NORM",
                                float_payload("NORM",
                                              extra=b"\x00" * 4 * N))))
    expect_reject("CENT payload one float short",
                  build(replace(chunks(), "CENT",
                                float_payload("CENT", truncate=4))))

    # META exactness.
    expect_reject("META reserved field nonzero",
                  build(replace(chunks(), "META",
                                meta_payload(reserved=1))))
    expect_reject("META one trailing byte",
                  build(replace(chunks(), "META",
                                meta_payload() + b"\x00")))
    expect_reject("META software length one too large",
                  build(replace(chunks(), "META", meta_payload(
                      software_len=len(BASE.software_name.encode())
                      + 1))))
    expect_reject("META software name not UTF-8",
                  build(replace(chunks(), "META",
                                meta_payload(software=b"\xff\xfe"))))
    expect_reject("META payload shorter than fixed part",
                  build(replace(chunks(), "META", meta_payload()[:35])))

    # Non-finite values and zero normals.
    for label, value in (("NaN", math.nan), ("+Infinity", math.inf),
                         ("-Infinity", -math.inf)):
        expect_reject("vertex coordinate %s" % label,
                      build(replace(chunks(), "VERT",
                                    float_payload("VERT", [value]))))
    expect_reject("normal component NaN",
                  build(replace(chunks(), "NORM",
                                float_payload("NORM", [math.nan]))))
    expect_reject("center component Infinity",
                  build(replace(chunks(), "CENT",
                                float_payload("CENT", [math.inf]))))
    expect_reject("zero facet normal",
                  build(replace(chunks(), "NORM",
                                float_payload("NORM", [0.0] * N))))
    expect_reject("zero facet normal with -0.0 components",
                  build(replace(chunks(), "NORM",
                                float_payload("NORM", [-0.0] * N))))

    # Crafted overflow values.
    expect_reject("vertex count 2**32+1 over the limit",
                  build(replace(chunks(), "META",
                                meta_payload(vertex_count=(1 << 32) + 1))))
    # With F = 0 the FACE/NORM/CENT lengths match, so the vertex
    # payload length computation itself is what overflows.
    overflow = replace(chunks(), "META", meta_payload(
        dimension=(1 << 31) - 1, vertex_count=1 << 32))
    overflow = replace(overflow, "FACE", struct.pack("<Q", 0))
    overflow = replace(overflow, "NORM", b"")
    overflow = replace(overflow, "CENT", b"")
    expect_reject("dimension x vertex count length overflows uint64",
                  build(overflow))
    expect_reject("facet count length overflows uint64",
                  build(replace(chunks(), "FACE",
                                face_payload(facet_count=1 << 62))))
    # 8 + 4*N*F would wrap to the real payload length in uint64
    # arithmetic for F = 53 + 2**62 with N = 4; exact arithmetic
    # must still reject it.
    expect_reject("facet count crafted to wrap uint64 length",
                  build(replace(chunks(), "FACE",
                                face_payload(facet_count=F + (1 << 62)))))
    expect_reject("software length 2**32-1 with short META",
                  build(replace(chunks(), "META", meta_payload(
                      software_len=(1 << 32) - 1))))

    # Version handling.
    expect_reject("major version 1", build(chunks(), major=1))
    expect_reject("major version 3", build(chunks(), major=3))
    data = expect_accept(
        "minor version 999 with unknown chunk accepted (skipped)",
        build(chunks() + [["xtra", b"future"]], minor=999))
    check("minor-version unknown chunk retained",
          data is not None
          and data.unknown_chunks == [("xtra", b"future")])

    # Chunk type must be printable ASCII.
    for label, ctype in (("NUL byte", "XT\x00A"),
                         ("DEL byte", "XT\x7fA"),
                         ("non-ASCII byte", "XT\x80A")):
        raw = build(chunks())
        header = ctype.encode("latin-1") + struct.pack("<Q", 1)
        crc = binascii.crc32(header + b"x") & 0xFFFFFFFF
        expect_reject("chunk type with %s" % label,
                      raw + header + b"x" + struct.pack("<I", crc))
    data = expect_accept("unknown chunk type with space accepted",
                         build(chunks() + [["XT A", b"x"]]))
    check("space-type unknown chunk retained",
          data is not None and data.unknown_chunks == [("XT A", b"x")])

    # Unknown chunks: raw payload and relative order preserved on
    # rewrite, duplicate unknown types allowed, dropped through JSON.
    interleaved = ([["aaaa", b"first"]] + chunks()[:2]
                   + [["zzzz", b"second"]] + chunks()[2:]
                   + [["aaaa", b"third"]])
    raw = build(interleaved)
    data = expect_accept("interleaved unknown chunks accepted", raw)
    check("unknown chunks kept in relative order",
          data is not None and data.unknown_chunks == [
              ("aaaa", b"first"), ("zzzz", b"second"),
              ("aaaa", b"third")])
    rewritten = os.path.join(TMP, "rewritten.plex")
    plex_v2.write(rewritten, data)
    check("rewrite reproduces chunk order and payloads byte for byte",
          open(rewritten, "rb").read() == raw)
    restored = plex_v2.from_json_dict(plex_v2.to_json_dict(data))
    check("unknown chunks dropped through JSON",
          restored.unknown_chunks == [])

    # Times and software name: plain conversion, defaults unknown.
    data = expect_accept(
        "zero times and empty software name accepted",
        build(replace(chunks(), "META", meta_payload(
            creation=0, modified=0, software=b""))))
    check("zero times / empty name preserved as unknown",
          data is not None and data.creation_time == 0
          and data.modified_time == 0 and data.software_name == "")
    data = expect_accept(
        "max uint64 times and Unicode software name accepted",
        build(replace(chunks(), "META", meta_payload(
            creation=(1 << 64) - 1, modified=(1 << 64) - 1,
            software="検証 (test)".encode("utf-8")))))
    check("max times / Unicode name preserved",
          data is not None
          and data.creation_time == (1 << 64) - 1
          and data.software_name == "検証 (test)")

    # Non-unit normals are fine; only the zero vector is rejected.
    scaled = copy.deepcopy(BASE)
    scaled.normals = [[x * 7.5 for x in row] for row in BASE.normals]
    path = os.path.join(TMP, "scaled.plex")
    plex_v2.write(path, scaled)
    check("non-unit normals accepted on write and read",
          plex_v2.read(path).normals[0]
          == [struct.unpack("<f", struct.pack("<f", x * 7.5))[0]
              for x in BASE.normals[0]])

    # Empty mesh boundary.
    empty = plex_v2.PlexData()
    empty.dimension = 3
    empty.centers = []
    path = os.path.join(TMP, "empty.plex")
    plex_v2.write(path, empty)
    back = plex_v2.read(path)
    check("empty mesh (0 vertices, 0 facets) round trips",
          back.vertices == [] and back.facets == []
          and back.creation_time == 0 and back.software_name == "")

    json_cases()
    writer_cases()

    failed = [r for r in results if not r[1]]
    print("\n%d/%d passed" % (len(results) - len(failed), len(results)))
    return 1 if failed else 0


def expect_json_reject(name, mutate):
    obj = plex_v2.to_json_dict(BASE)
    mutate(obj)
    try:
        plex_v2.from_json_dict(obj)
    except plex_v2.PlexError as exc:
        check(name, True, str(exc))
    except Exception as exc:
        check(name, False, "raised %r instead of PlexError" % (exc,))
    else:
        check(name, False, "was accepted")


def json_cases():
    expect_json_reject(
        "JSON facet index == vertex count",
        lambda o: o["facets"][0]["indices"].__setitem__(0, V))
    expect_json_reject(
        "JSON facet index negative",
        lambda o: o["facets"][0]["indices"].__setitem__(0, -1))
    expect_json_reject(
        "JSON facet index is a float",
        lambda o: o["facets"][0]["indices"].__setitem__(0, 1.0))
    expect_json_reject(
        "JSON facet index is a bool",
        lambda o: o["facets"][0]["indices"].__setitem__(0, True))
    expect_json_reject(
        "JSON vertex coordinate NaN",
        lambda o: o["vertices"][0].__setitem__(0, math.nan))
    expect_json_reject(
        "JSON normal component Infinity",
        lambda o: o["facets"][0]["normal"].__setitem__(0, math.inf))
    expect_json_reject(
        "JSON zero facet normal",
        lambda o: o["facets"][0].__setitem__("normal", [0.0] * N))
    expect_json_reject(
        "JSON vertex overflows single precision",
        lambda o: o["vertices"][0].__setitem__(0, 1e39))
    expect_json_reject(
        "JSON normal underflows to zero in single precision",
        lambda o: o["facets"][0].__setitem__("normal", [1e-50] * N))
    expect_json_reject("JSON dimension 0",
                       lambda o: o.__setitem__("dimension", 0))
    expect_json_reject("JSON dimension bool",
                       lambda o: o.__setitem__("dimension", True))
    expect_json_reject("JSON creationtime negative",
                       lambda o: o.__setitem__("creationtime", -1))
    expect_json_reject("JSON creationtime float",
                       lambda o: o.__setitem__("creationtime", 1.5))
    expect_json_reject("JSON creationtime 2**64",
                       lambda o: o.__setitem__("creationtime", 1 << 64))
    expect_json_reject("JSON softwarename not a string",
                       lambda o: o.__setitem__("softwarename", 42))
    expect_json_reject("JSON missing vertices",
                       lambda o: o.pop("vertices"))
    expect_json_reject("JSON facet missing normal",
                       lambda o: o["facets"][0].pop("normal"))
    expect_json_reject(
        "JSON center on only some facets",
        lambda o: o["facets"][0].pop("center"))
    expect_json_reject(
        "JSON vertex row wrong length",
        lambda o: o["vertices"].__setitem__(0, [0.0] * (N - 1)))

    obj = plex_v2.to_json_dict(BASE)
    for field in ("softwarename", "creationtime", "modifiedtime"):
        obj.pop(field)
    data = plex_v2.from_json_dict(obj)
    check("JSON missing name/times default to empty / 0",
          data.software_name == "" and data.creation_time == 0
          and data.modified_time == 0)

    # The same tiny normal is fine stored in double precision.
    obj = plex_v2.to_json_dict(BASE)
    obj["normalprecision"] = "double"
    obj["facets"][0]["normal"] = [1e-50] * N
    data = plex_v2.from_json_dict(obj)
    check("JSON tiny normal accepted in double precision",
          data.normals[0] == [1e-50] * N)


def expect_write_reject(name, mutate, **write_kwargs):
    data = copy.deepcopy(BASE)
    mutate(data)
    path = os.path.join(TMP, "writer.plex")
    with open(path, "wb") as fh:
        fh.write(b"sentinel")
    try:
        plex_v2.write(path, data, **write_kwargs)
    except plex_v2.PlexError as exc:
        check(name, open(path, "rb").read() == b"sentinel",
              str(exc) + " (file untouched)")
    except Exception as exc:
        check(name, False, "raised %r instead of PlexError" % (exc,))
    else:
        check(name, False, "was accepted")


def writer_cases():
    expect_write_reject(
        "writer: facet index out of range",
        lambda d: d.facets[0].__setitem__(0, V))
    expect_write_reject(
        "writer: NaN vertex coordinate",
        lambda d: d.vertices[0].__setitem__(0, math.nan))
    expect_write_reject(
        "writer: vertex overflows single precision",
        lambda d: d.vertices[0].__setitem__(0, 1e39))
    expect_write_reject(
        "writer: zero facet normal",
        lambda d: d.normals.__setitem__(0, [0.0] * N))
    expect_write_reject(
        "writer: normal underflows to zero in single precision",
        lambda d: d.normals.__setitem__(0, [1e-50] * N))
    expect_write_reject(
        "writer: normal count mismatch",
        lambda d: d.normals.pop())
    expect_write_reject(
        "writer: center count mismatch",
        lambda d: d.centers.pop())
    expect_write_reject("writer: dimension 0",
                        lambda d: setattr(d, "dimension", 0))
    expect_write_reject(
        "writer: vertex row wrong length",
        lambda d: d.vertices.__setitem__(0, [0.0] * (N + 1)))
    expect_write_reject(
        "writer: facet row wrong length",
        lambda d: d.facets.__setitem__(0, [0] * (N - 1)))
    expect_write_reject(
        "writer: negative creation time",
        lambda d: setattr(d, "creation_time", -1))
    expect_write_reject(
        "writer: software name not a string",
        lambda d: setattr(d, "software_name", 42))
    expect_write_reject(
        "writer: unknown chunk with standard type",
        lambda d: d.unknown_chunks.append(("META", b"x")))
    expect_write_reject(
        "writer: unknown chunk type not printable ASCII",
        lambda d: d.unknown_chunks.append(("XT\x00A", b"x")))
    expect_write_reject(
        "writer: extra unknown chunk with standard type",
        lambda d: None, extra_unknown=[("FACE", b"x")])
    expect_write_reject(
        "writer: chunk_order lists META twice",
        lambda d: None, chunk_order=["META", "META"])

    # to_json_dict applies the same checks.
    data = copy.deepcopy(BASE)
    data.vertices[0][0] = math.inf
    try:
        plex_v2.to_json_dict(data)
        check("to_json_dict: Infinity vertex rejected", False,
              "was accepted")
    except plex_v2.PlexError as exc:
        check("to_json_dict: Infinity vertex rejected", True, str(exc))


if __name__ == "__main__":
    sys.exit(main())
