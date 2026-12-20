#!/usr/bin/env python3
"""Plex format version 2: independent Python implementation.

Layout (little-endian throughout):
  Global header: magic "PLEX" (4 bytes), major uint16 (=2), minor uint16.
  Then a sequence of chunks, in any order, with no padding between them.
  Each chunk: type (4 printable ASCII bytes), payload length L (uint64),
  L payload bytes, CRC32 (uint32).
  The CRC is CRC-32/ISO-HDLC over type + length field + payload.

Chunks:
  META (required): 36-byte fixed part + software name (UTF-8).
      0x00 int32  dimension N (>= 1)
      0x04 uint32 reserved (0)
      0x08 uint64 vertex count V (<= 2**32)
      0x10 uint64 creation time (Unix timestamp)
      0x18 uint64 modified time (Unix timestamp)
      0x20 uint32 software name length in bytes
      0x24 char[] software name
  VERT / VERD (required): V*N float32 / float64 vertex coordinates,
      vertex by vertex, N components each. No count field.
  FACE (required): uint64 facet count F, then F*N uint32 vertex indices,
      facet by facet. Indices are 0-based, in VERT/VERD storage order,
      and must satisfy 0 <= index < V.
  NORM / NRMD (required): F*N float32 / float64 facet normals,
      in FACE facet order.
  CENT / CNTD (optional): F*N float32 / float64 facet centers,
      in FACE facet order. If absent, each center is the mean of the
      facet's vertex coordinates.
  Unknown chunks are skipped on read and their raw payload is retained,
  in the relative order they appeared, so a rewrite can preserve them.

Precision (single/double) is chosen independently per chunk.

Validation (read, write, and JSON conversion all enforce it; any
violation raises PlexError and nothing is read or written):
  - A different major version is rejected. Any minor version is
    accepted: a minor change may only add chunks a reader can skip,
    so unknown chunks are skipped (and retained) whatever the minor.
  - Every standard chunk (META, VERT, VERD, FACE, NORM, NRMD, CENT,
    CNTD) may appear at most once, and the two precisions of one kind
    (VERT/VERD, NORM/NRMD, CENT/CNTD) may not coexist. META, FACE,
    one vertex chunk, and one normal chunk are required.
  - Every payload length must match exactly the length implied by the
    dimension, vertex count, and facet count (META: exactly
    36 + software name length, with the reserved field zero). Length
    computations are checked against overflow of the uint64 length
    field. The CRC of every chunk, unknown chunks included, must
    match; one mismatch rejects the whole file.
  - Coordinates, normals, and centers must be finite at the precision
    they are stored in (so a finite double that overflows float32 is
    rejected for a single-precision chunk), and no facet normal may
    be the zero vector at its stored precision. Normals are not
    required to be unit length.
  - Creation/modified times and the software name are carried by
    plain conversion with no range interpretation; the defaults for
    unknown values are 0 and the empty string.

JSON form (to_json_dict / from_json_dict): an object with dimension,
softwarename, creationtime, modifiedtime, vertexprecision,
normalprecision, centerprecision ("single" or "double"), vertices
(list of coordinate lists), and facets (list of objects with indices,
normal, and center). The facet center is present only when the binary
form has a CENT/CNTD chunk; without it, writing the JSON form back
produces no center chunk. Unknown chunks and chunk storage order have
no place in the JSON form and are not preserved through it.
"""
import binascii
import json
import math
import struct
import sys
import time

MAGIC = b"PLEX"
MAJOR = 2
MINOR = 0

STANDARD_CHUNKS = frozenset(
    ("META", "VERT", "VERD", "FACE", "NORM", "NRMD", "CENT", "CNTD"))
_PRECISION_PAIRS = (("VERT", "VERD"), ("NORM", "NRMD"), ("CENT", "CNTD"))
MAX_VERTEX_COUNT = 1 << 32
_UINT32_MAX = (1 << 32) - 1
_UINT64_MAX = (1 << 64) - 1
_INT32_MAX = (1 << 31) - 1


class PlexError(Exception):
    pass


class PlexData:
    def __init__(self):
        self.dimension = 0
        self.vertices = []          # list of list of float
        self.facets = []            # list of list of int
        self.normals = []           # list of list of float
        self.centers = None         # list of list of float, or None
        self.centers_computed = False
        self.creation_time = 0
        self.modified_time = 0
        self.software_name = ""
        self.vertex_double = False
        self.normal_double = False
        self.center_double = False
        self.unknown_chunks = []    # list of (type_str, payload_bytes),
                                    # in the order they appeared
        # Storage order as read: list of ("std", chunk_type) and
        # ("unk", index into unknown_chunks) tokens, or None for data
        # not produced by read(). write() reproduces this order (with
        # precision chunk names following the current precision flags)
        # unless chunk_order is given explicitly.
        self.chunk_order = None


# ---------------------------------------------------------------------
# Validation helpers shared by the reader, the writer, and JSON input.
# ---------------------------------------------------------------------

def _is_int(value):
    return type(value) is int


def _checked_length(factors, what):
    """Product of factors, rejecting overflow of the uint64 length field."""
    result = 1
    for factor in factors:
        if factor != 0 and result > _UINT64_MAX // factor:
            raise PlexError("%s length overflows uint64" % what)
        result *= factor
    return result


def _validate_dimension(n):
    if not _is_int(n) or n < 1 or n > _INT32_MAX:
        raise PlexError(
            "dimension must be an integer >= 1, got %r" % (n,))
    return n


def _validate_time(value, field):
    if not _is_int(value) or value < 0 or value > _UINT64_MAX:
        raise PlexError(
            "%s must be an integer in [0, 2**64), got %r" % (field, value))
    return value


def _validate_software_name(name):
    """Return the UTF-8 encoding, rejecting anything unrepresentable."""
    if not isinstance(name, str):
        raise PlexError("software name must be a string, got %r" % (name,))
    try:
        encoded = name.encode("utf-8")
    except UnicodeEncodeError as exc:
        raise PlexError("software name is not encodable as UTF-8: %s" % exc)
    if len(encoded) > _UINT32_MAX:
        raise PlexError("software name exceeds the uint32 length field")
    return encoded


def _validate_chunk_type(ctype):
    if (not isinstance(ctype, str) or len(ctype) != 4
            or any(not 0x20 <= ord(ch) <= 0x7E for ch in ctype)):
        raise PlexError(
            "chunk type must be 4 printable ASCII characters, got %r"
            % (ctype,))
    return ctype


def _stored_value(value, double, what):
    """Value as it would be stored; reject non-finite at that precision."""
    if type(value) not in (int, float):
        raise PlexError("%s must be a number, got %r" % (what, value))
    try:
        number = float(value)
    except OverflowError:
        raise PlexError("%s is not finite: %r" % (what, value))
    if not math.isfinite(number):
        raise PlexError("%s is not finite: %r" % (what, value))
    if double:
        return number
    try:
        stored = struct.unpack("<f", struct.pack("<f", number))[0]
    except OverflowError:
        raise PlexError(
            "%s overflows single precision: %r" % (what, value))
    if not math.isfinite(stored):
        raise PlexError(
            "%s is not finite in single precision: %r" % (what, value))
    return stored


def _is_sequence(value):
    return isinstance(value, (list, tuple))


def _validate_float_rows(rows, n, double, what, nonzero=False):
    if not _is_sequence(rows):
        raise PlexError("%s must be a list of rows" % what)
    for row in rows:
        if not _is_sequence(row) or len(row) != n:
            raise PlexError(
                "each %s row must have %d components" % (what, n))
        stored = [_stored_value(x, double, what) for x in row]
        if nonzero and all(x == 0.0 for x in stored):
            raise PlexError(
                "%s must not be the zero vector at its stored precision"
                % what)
    return len(rows)


def _validate_unknown_chunks(unknown):
    validated = []
    for entry in unknown:
        if not _is_sequence(entry) or len(entry) != 2:
            raise PlexError(
                "unknown chunk must be a (type, payload) pair, got %r"
                % (entry,))
        ctype, payload = entry
        _validate_chunk_type(ctype)
        if ctype in STANDARD_CHUNKS:
            raise PlexError(
                "unknown chunk type %s collides with a standard chunk"
                % ctype)
        if not isinstance(payload, (bytes, bytearray, memoryview)):
            raise PlexError(
                "unknown chunk %s payload must be bytes" % ctype)
        payload = bytes(payload)
        if len(payload) > _UINT64_MAX:
            raise PlexError(
                "unknown chunk %s length overflows uint64" % ctype)
        validated.append((ctype, payload))
    return validated


def _validate_data(data, include_centers=True, extra_unknown=None,
                   validate_unknown=True):
    """Check everything write() / to_json_dict() would emit.

    Returns (software_name_bytes, unknown_chunks) with unknown chunks
    normalized to (type, bytes) pairs in order.
    """
    n = _validate_dimension(data.dimension)
    _validate_time(data.creation_time, "creation_time")
    _validate_time(data.modified_time, "modified_time")
    software = _validate_software_name(data.software_name)
    _checked_length((36 + len(software),), "META payload")
    for flag, field in ((data.vertex_double, "vertex_double"),
                        (data.normal_double, "normal_double"),
                        (data.center_double, "center_double")):
        if type(flag) is not bool:
            raise PlexError("%s must be a bool, got %r" % (field, flag))

    vertex_count = _validate_float_rows(
        data.vertices, n, data.vertex_double, "vertex")
    if vertex_count > MAX_VERTEX_COUNT:
        raise PlexError(
            "vertex count %d exceeds the limit of 2**32" % vertex_count)
    _checked_length(
        (vertex_count, n, 8 if data.vertex_double else 4),
        "vertex payload")

    if not _is_sequence(data.facets):
        raise PlexError("facets must be a list of index rows")
    for facet in data.facets:
        if not _is_sequence(facet) or len(facet) != n:
            raise PlexError(
                "each facet must have %d vertex indices" % n)
        for index in facet:
            if not _is_int(index) or not 0 <= index < vertex_count:
                raise PlexError(
                    "facet index %r is outside [0, %d)"
                    % (index, vertex_count))
    facet_count = len(data.facets)
    face_length = _checked_length((4, facet_count, n), "FACE payload")
    if face_length > _UINT64_MAX - 8:
        raise PlexError("FACE payload length overflows uint64")

    normal_count = _validate_float_rows(
        data.normals, n, data.normal_double, "facet normal",
        nonzero=True)
    if normal_count != facet_count:
        raise PlexError(
            "normal count %d does not match facet count %d"
            % (normal_count, facet_count))
    _checked_length(
        (facet_count, n, 8 if data.normal_double else 4),
        "normal payload")

    if include_centers and data.centers is not None:
        center_count = _validate_float_rows(
            data.centers, n, data.center_double, "facet center")
        if center_count != facet_count:
            raise PlexError(
                "center count %d does not match facet count %d"
                % (center_count, facet_count))
        _checked_length(
            (facet_count, n, 8 if data.center_double else 4),
            "center payload")

    unknown = []
    if validate_unknown:
        if not _is_sequence(data.unknown_chunks):
            raise PlexError("unknown_chunks must be a list")
        unknown = _validate_unknown_chunks(
            list(data.unknown_chunks) + list(extra_unknown or []))
    return software, unknown


def _chunk(chunk_type, payload):
    _validate_chunk_type(chunk_type)
    header = chunk_type.encode("ascii") + struct.pack("<Q", len(payload))
    crc = binascii.crc32(header + payload) & 0xFFFFFFFF
    return header + payload + struct.pack("<I", crc)


def _float_payload(rows, double):
    fmt = "<%d%s" % (sum(len(r) for r in rows), "d" if double else "f")
    flat = [x for row in rows for x in row]
    return struct.pack(fmt, *flat)


def write(path, data, include_centers=True, chunk_order=None,
          extra_unknown=None):
    """Write data (PlexData) to path in Plex v2 format.

    chunk_order: optional list of chunk type names giving storage order.
    extra_unknown: optional list of (type, payload) unknown chunks to add.
    Unknown chunks stored in data.unknown_chunks are written back as well,
    in their relative order. Without an explicit chunk_order, data read
    from a file is written back in the storage order it was read in;
    other data uses META, vertex, FACE, normal, center, then unknown
    chunks. Invalid data raises PlexError before the file is touched.
    """
    software, unknown = _validate_data(
        data, include_centers=include_centers,
        extra_unknown=extra_unknown)
    n = data.dimension
    meta = struct.pack(
        "<iIQQQI", n, 0, len(data.vertices),
        data.creation_time, data.modified_time, len(software)) + software
    vertex_name = "VERD" if data.vertex_double else "VERT"
    normal_name = "NRMD" if data.normal_double else "NORM"
    center_name = "CNTD" if data.center_double else "CENT"
    standard = {
        "META": _chunk("META", meta),
        vertex_name: _chunk(
            vertex_name, _float_payload(data.vertices,
                                        data.vertex_double)),
        "FACE": _chunk("FACE", struct.pack("<Q", len(data.facets)) +
                       b"".join(struct.pack("<%dI" % n, *f)
                                for f in data.facets)),
        normal_name: _chunk(
            normal_name, _float_payload(data.normals,
                                        data.normal_double)),
    }
    if include_centers and data.centers is not None:
        standard[center_name] = _chunk(
            center_name, _float_payload(data.centers,
                                        data.center_double))
    unknown_bytes = [_chunk(ctype, payload) for ctype, payload in unknown]

    # An item is ("std", chunk_type) or ("unk", index into unknown).
    canonical = [("std", name) for name in standard] + \
        [("unk", i) for i in range(len(unknown))]
    if chunk_order is not None:
        order = []
        for name in chunk_order:
            _validate_chunk_type(name)
            if name in standard:
                item = ("std", name)
                if item in order:
                    raise PlexError(
                        "chunk_order lists %s more than once" % name)
                order.append(item)
            else:
                # Unknown chunk named by its type: take the first
                # not-yet-placed unknown chunk of that type, if any.
                for i, (ctype, _payload) in enumerate(unknown):
                    if ctype == name and ("unk", i) not in order:
                        order.append(("unk", i))
                        break
        order += [item for item in canonical if item not in order]
    elif data.chunk_order:
        rename = {"VERT": vertex_name, "VERD": vertex_name,
                  "NORM": normal_name, "NRMD": normal_name,
                  "CENT": center_name, "CNTD": center_name}
        order = []
        for token in data.chunk_order:
            if not _is_sequence(token) or len(token) != 2:
                continue
            kind, key = token
            if kind == "std":
                name = rename.get(key, key)
                item = ("std", name)
                if name in standard and item not in order:
                    order.append(item)
            elif kind == "unk" and _is_int(key) \
                    and 0 <= key < len(data.unknown_chunks):
                item = ("unk", key)
                if item not in order:
                    order.append(item)
        order += [item for item in canonical if item not in order]
    else:
        order = canonical

    body = bytearray(MAGIC + struct.pack("<HH", MAJOR, MINOR))
    for kind, key in order:
        body += standard[key] if kind == "std" else unknown_bytes[key]
    with open(path, "wb") as fh:
        fh.write(body)


def read(path):
    """Read a Plex v2 file. Raises PlexError on any format or CRC error."""
    with open(path, "rb") as fh:
        raw = fh.read()
    if len(raw) < 8 or raw[:4] != MAGIC:
        raise PlexError("bad magic")
    major, _minor = struct.unpack_from("<HH", raw, 4)
    if major != MAJOR:
        raise PlexError("unsupported major version %d" % major)
    # Any minor version is accepted: a minor change may only add
    # chunks that a reader can skip, which the unknown-chunk handling
    # below does.

    # First pass: split into chunks and verify every CRC, unknown
    # chunks included. One bad CRC rejects the whole file before any
    # payload is interpreted.
    entries = []            # (type, payload) in storage order
    pos = 8
    while pos < len(raw):
        if len(raw) - pos < 12:
            raise PlexError("truncated chunk header at %d" % pos)
        type_bytes = raw[pos:pos + 4]
        if any(not 0x20 <= byte <= 0x7E for byte in type_bytes):
            raise PlexError(
                "chunk type at %d is not 4 printable ASCII characters"
                % pos)
        ctype = type_bytes.decode("ascii")
        (length,) = struct.unpack_from("<Q", raw, pos + 4)
        if length > len(raw) - pos - 16:
            raise PlexError(
                "chunk %s payload length %d exceeds the remaining "
                "file size" % (ctype, length))
        end = pos + 12 + length
        payload = raw[pos + 12:end]
        (stored_crc,) = struct.unpack_from("<I", raw, end)
        actual_crc = binascii.crc32(raw[pos:end]) & 0xFFFFFFFF
        if stored_crc != actual_crc:
            raise PlexError(
                "CRC mismatch in chunk %s: stored %08x, computed %08x"
                % (ctype, stored_crc, actual_crc))
        entries.append((ctype, payload))
        pos = end + 4

    # Standard chunks: at most one of each, no precision pair together,
    # required ones present.
    seen = {}
    for ctype, payload in entries:
        if ctype not in STANDARD_CHUNKS:
            continue
        if ctype in seen:
            raise PlexError("duplicate chunk %s" % ctype)
        seen[ctype] = payload
    for single, double in _PRECISION_PAIRS:
        if single in seen and double in seen:
            raise PlexError(
                "both %s and %s are present" % (single, double))
    for required in ("META", "FACE"):
        if required not in seen:
            raise PlexError("missing required chunk %s" % required)
    if "VERT" not in seen and "VERD" not in seen:
        raise PlexError("missing required chunk VERT/VERD")
    if "NORM" not in seen and "NRMD" not in seen:
        raise PlexError("missing required chunk NORM/NRMD")

    data = PlexData()
    meta = seen["META"]
    if len(meta) < 36:
        raise PlexError("META payload too short")
    (dimension, reserved, vertex_count, data.creation_time,
     data.modified_time, software_len) = struct.unpack_from(
        "<iIQQQI", meta)
    data.dimension = _validate_dimension(dimension)
    n = data.dimension
    if reserved != 0:
        raise PlexError("META reserved field must be 0, got %d" % reserved)
    if vertex_count > MAX_VERTEX_COUNT:
        raise PlexError(
            "vertex count %d exceeds the limit of 2**32" % vertex_count)
    if len(meta) != 36 + software_len:
        raise PlexError(
            "META payload is %d bytes, expected %d "
            "(36 + software name length)"
            % (len(meta), 36 + software_len))
    try:
        data.software_name = meta[36:].decode("utf-8")
    except UnicodeDecodeError as exc:
        raise PlexError("software name is not valid UTF-8: %s" % exc)

    face = seen["FACE"]
    if len(face) < 8:
        raise PlexError("FACE payload too short")
    (facet_count,) = struct.unpack_from("<Q", face)
    face_indices_length = _checked_length(
        (4, facet_count, n), "FACE payload")
    if face_indices_length > _UINT64_MAX - 8:
        raise PlexError("FACE payload length overflows uint64")
    if len(face) != 8 + face_indices_length:
        raise PlexError(
            "FACE payload is %d bytes, expected %d for %d facets"
            % (len(face), 8 + face_indices_length, facet_count))

    def float_rows(name_single, name_double, rows_expected, what,
                   nonzero=False):
        if name_double in seen:
            name, double, size, code = name_double, True, 8, "d"
        else:
            name, double, size, code = name_single, False, 4, "f"
        payload = seen[name]
        expected = _checked_length(
            (rows_expected, n, size), "%s payload" % name)
        if len(payload) != expected:
            raise PlexError(
                "%s payload is %d bytes, expected %d"
                % (name, len(payload), expected))
        count = rows_expected * n
        flat = struct.unpack("<%d%s" % (count, code), payload)
        rows = []
        for i in range(rows_expected):
            row = list(flat[i * n:(i + 1) * n])
            for value in row:
                if not math.isfinite(value):
                    raise PlexError("%s is not finite: %r" % (what, value))
            if nonzero and all(value == 0.0 for value in row):
                raise PlexError(
                    "%s must not be the zero vector" % what)
            rows.append(row)
        return rows, double

    data.vertices, data.vertex_double = float_rows(
        "VERT", "VERD", vertex_count, "vertex coordinate")
    flat_idx = struct.unpack_from("<%dI" % (facet_count * n), face, 8)
    data.facets = []
    for i in range(facet_count):
        facet = list(flat_idx[i * n:(i + 1) * n])
        for index in facet:
            if index >= vertex_count:
                raise PlexError(
                    "facet index %d is outside [0, %d)"
                    % (index, vertex_count))
        data.facets.append(facet)
    data.normals, data.normal_double = float_rows(
        "NORM", "NRMD", facet_count, "facet normal", nonzero=True)
    if "CENT" in seen or "CNTD" in seen:
        data.centers, data.center_double = float_rows(
            "CENT", "CNTD", facet_count, "facet center")
        data.centers_computed = False
    else:
        data.centers = []
        for facet in data.facets:
            center = [sum(data.vertices[i][k] for i in facet) / n
                      for k in range(n)]
            if not all(math.isfinite(x) for x in center):
                # Finite vertices whose plain sum overflows: the mean
                # itself is within the vertex range, so scale first.
                center = [sum(data.vertices[i][k] / n for i in facet)
                          for k in range(n)]
            data.centers.append(center)
        data.centers_computed = True

    data.unknown_chunks = [(ctype, payload) for ctype, payload in entries
                           if ctype not in STANDARD_CHUNKS]
    order = []
    unknown_index = 0
    for ctype, _payload in entries:
        if ctype in STANDARD_CHUNKS:
            order.append(("std", ctype))
        else:
            order.append(("unk", unknown_index))
            unknown_index += 1
    data.chunk_order = order
    return data


def _precision_name(is_double):
    return "double" if is_double else "single"


def _precision_is_double(name, field):
    if name == "double":
        return True
    if name == "single":
        return False
    raise PlexError("%s must be \"single\" or \"double\", got %r"
                    % (field, name))


def to_json_dict(data):
    """Convert PlexData to the JSON form (a plain dict).

    Facet centers are included only when they came from a CENT/CNTD
    chunk (centers_computed is False). Unknown chunks and chunk
    storage order are not represented. Invalid data raises PlexError,
    as it would on write().
    """
    has_centers = data.centers is not None and not data.centers_computed
    _validate_data(data, include_centers=has_centers,
                   validate_unknown=False)
    facets = []
    for i, facet in enumerate(data.facets):
        entry = {
            "indices": [int(index) for index in facet],
            "normal": [float(x) for x in data.normals[i]],
        }
        if has_centers:
            entry["center"] = [float(x) for x in data.centers[i]]
        facets.append(entry)
    return {
        "dimension": data.dimension,
        "softwarename": data.software_name,
        "creationtime": data.creation_time,
        "modifiedtime": data.modified_time,
        "vertexprecision": _precision_name(data.vertex_double),
        "normalprecision": _precision_name(data.normal_double),
        "centerprecision": _precision_name(data.center_double),
        "vertices": [[float(x) for x in row] for row in data.vertices],
        "facets": facets,
    }


def from_json_dict(obj):
    """Convert the JSON form (a plain dict) back to PlexData.

    If no facet carries a center, centers is None (and
    centers_computed is True), so writing the result produces no
    CENT/CNTD chunk. Unknown chunks are not restored. The same
    validation as the binary form applies, including index range and
    finiteness at the declared precision; a missing software name or
    time defaults to "" / 0 (unknown).
    """
    if not isinstance(obj, dict):
        raise PlexError("JSON form must be an object")
    for field in ("dimension", "vertices", "facets"):
        if field not in obj:
            raise PlexError("JSON form is missing %r" % field)
    data = PlexData()
    data.dimension = _validate_dimension(obj["dimension"])
    n = data.dimension
    data.software_name = obj.get("softwarename", "")
    _validate_software_name(data.software_name)
    data.creation_time = _validate_time(
        obj.get("creationtime", 0), "creationtime")
    data.modified_time = _validate_time(
        obj.get("modifiedtime", 0), "modifiedtime")
    data.vertex_double = _precision_is_double(
        obj.get("vertexprecision", "single"), "vertexprecision")
    data.normal_double = _precision_is_double(
        obj.get("normalprecision", "single"), "normalprecision")
    data.center_double = _precision_is_double(
        obj.get("centerprecision", "single"), "centerprecision")

    def row(values, what):
        if not _is_sequence(values) or len(values) != n:
            raise PlexError("%s must have %d components" % (what, n))
        result = []
        for value in values:
            if type(value) not in (int, float):
                raise PlexError(
                    "%s must be a number, got %r" % (what, value))
            try:
                result.append(float(value))
            except OverflowError:
                raise PlexError("%s is not finite: %r" % (what, value))
        return result

    if not _is_sequence(obj["vertices"]):
        raise PlexError("vertices must be a list")
    data.vertices = [row(v, "vertex") for v in obj["vertices"]]
    facets = obj["facets"]
    if not _is_sequence(facets):
        raise PlexError("facets must be a list")
    for facet in facets:
        if not isinstance(facet, dict):
            raise PlexError("each facet must be an object")
        for field in ("indices", "normal"):
            if field not in facet:
                raise PlexError("facet is missing %r" % field)
    center_flags = [f.get("center") is not None for f in facets]
    if any(center_flags) and not all(center_flags):
        raise PlexError("facet center must be present for all facets "
                        "or for none")
    data.facets = []
    data.normals = []
    centers = []
    for f in facets:
        indices = f["indices"]
        if not _is_sequence(indices) or len(indices) != n:
            raise PlexError("facet indices must have %d entries" % n)
        for index in indices:
            if not _is_int(index):
                raise PlexError(
                    "facet index must be an integer, got %r" % (index,))
        data.facets.append(list(indices))
        data.normals.append(row(f["normal"], "facet normal"))
        if center_flags and center_flags[0]:
            centers.append(row(f["center"], "facet center"))
    if centers:
        data.centers = centers
        data.centers_computed = False
    else:
        data.centers = None
        data.centers_computed = True
    _validate_data(data, include_centers=bool(centers),
                   validate_unknown=False)
    return data


def dump_dict(data):
    return {
        "dimension": data.dimension,
        "vertices": data.vertices,
        "facets": data.facets,
        "normals": data.normals,
        "centers": data.centers,
        "centers_computed": data.centers_computed,
        "creation_time": data.creation_time,
        "modified_time": data.modified_time,
        "software_name": data.software_name,
        "vertex_double": data.vertex_double,
        "normal_double": data.normal_double,
        "center_double": data.center_double,
        "unknown_chunks": [t for t, _ in data.unknown_chunks],
    }


def sample_data(path="sample_data.json"):
    with open(path) as fh:
        src = json.load(fh)
    data = PlexData()
    data.dimension = src["dimension"]
    data.vertices = src["vertices"]
    data.facets = src["facets"]
    data.normals = src["normals"]
    n = data.dimension
    data.centers = [
        [sum(data.vertices[i][k] for i in facet) / n for k in range(n)]
        for facet in data.facets]
    now = int(time.time())
    data.creation_time = now
    data.modified_time = now
    data.software_name = "plex_v2.py (Python)"
    return data


def main(argv):
    if len(argv) >= 3 and argv[1] == "write-sample":
        data = sample_data()
        opts = argv[3:]
        if "--double" in opts:
            data.vertex_double = data.normal_double = True
            data.center_double = True
        extra = [("xtra", b"unknown chunk payload")] \
            if "--unknown" in opts else None
        order = None
        for opt in opts:
            if opt.startswith("--order="):
                order = opt.split("=", 1)[1].split(",")
        write(argv[2], data, include_centers="--no-center" not in opts,
              chunk_order=order, extra_unknown=extra)
        print("wrote", argv[2])
        return 0
    if len(argv) >= 3 and argv[1] == "dump":
        print(json.dumps(dump_dict(read(argv[2]))))
        return 0
    if len(argv) >= 4 and argv[1] == "to-json":
        with open(argv[3], "w", encoding="utf-8") as fh:
            json.dump(to_json_dict(read(argv[2])), fh,
                      ensure_ascii=False, indent=2)
            fh.write("\n")
        print("wrote", argv[3])
        return 0
    if len(argv) >= 4 and argv[1] == "from-json":
        with open(argv[2], encoding="utf-8") as fh:
            data = from_json_dict(json.load(fh))
        write(argv[3], data)
        print("wrote", argv[3])
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
