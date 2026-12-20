// Plex format version 2: independent C# implementation (no Unity dependency).
//
// Layout (little-endian throughout):
//   Global header: magic "PLEX" (4 bytes), major uint16 (=2), minor uint16.
//   Then a sequence of chunks, in any order, with no padding between them.
//   Each chunk: type (4 printable ASCII bytes), payload length L (uint64),
//   L payload bytes, CRC32 (uint32).
//   The CRC is CRC-32/ISO-HDLC over type + length field + payload.
//
// Chunks:
//   META (required): 36-byte fixed part + software name (UTF-8).
//       0x00 int32  dimension N (>= 1)
//       0x04 uint32 reserved (must be 0)
//       0x08 uint64 vertex count V (<= 2^32)
//       0x10 uint64 creation time (Unix timestamp, 0 = unknown)
//       0x18 uint64 modified time (Unix timestamp, 0 = unknown)
//       0x20 uint32 software name length in bytes
//       0x24 char[] software name (UTF-8, "" = unknown)
//   VERT / VERD (required, exactly one): V*N float32 / float64 coordinates.
//   FACE (required): uint64 facet count F, then F*N uint32 vertex indices,
//       each in [0, V).
//   NORM / NRMD (required, exactly one): F*N float32 / float64 normals.
//       Every normal must be finite and non-zero; unit length is not
//       required.
//   CENT / CNTD (optional, at most one): F*N float32 / float64 centers.
//       If absent, each center is the mean of the facet's vertices.
//   Unknown chunks: raw payload retained and written back in the same
//       relative order and position (the read chunk sequence is kept).
//       (The JSON form drops them.)
//
// Validation (reader rejects the whole file, writer refuses to write):
//   major version other than 2 (any minor is accepted: minor changes are
//   by definition skippable, i.e. unknown chunks; the minor value read is
//   preserved on rewrite), non-printable chunk type, truncated file,
//   CRC mismatch in any chunk including unknown ones, missing required
//   chunk, duplicated standard chunk, both precisions of one quantity,
//   payload length not exactly matching dimension / counts / software
//   name length, non-zero reserved field, dimension < 1, vertex count
//   above 2^32, index out of range, NaN/Infinity or zero normal at the
//   stored precision, and any length computation that would overflow.
//   Creation/modified times and the software name are carried through
//   unchanged; their defaults are 0 and "" (unknown).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

namespace PlexV2
{
    public sealed class PlexException : Exception
    {
        public PlexException(string message) : base(message) { }
    }

    public sealed class PlexData
    {
        public int Dimension;
        public List<double[]> Vertices = new List<double[]>();
        public List<uint[]> Facets = new List<uint[]>();
        public List<double[]> Normals = new List<double[]>();
        public List<double[]> Centers;          // null when absent
        public bool CentersComputed;
        public ulong CreationTime;              // 0 = unknown
        public ulong ModifiedTime;              // 0 = unknown
        public string SoftwareName = "";        // "" = unknown
        public ushort MinorVersion;             // minor read / to write
        public bool VertexDouble;
        public bool NormalDouble;
        public bool CenterDouble;
        public List<(string Type, byte[] Payload)> UnknownChunks =
            new List<(string, byte[])>();
        // Chunk types in the order they were read (unknown types repeat
        // per occurrence). A rewrite without an explicit chunkOrder
        // reproduces this sequence, so unknown chunks keep both their
        // relative order and their position among the standard chunks.
        // Empty for data built from scratch (canonical order is used).
        public List<string> ChunkSequence = new List<string>();
    }

    public static class Crc32
    {
        static readonly uint[] Table = BuildTable();

        static uint[] BuildTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                table[i] = c;
            }
            return table;
        }

        // CRC-32/ISO-HDLC (same polynomial and init/final XOR as zlib crc32).
        public static uint Compute(byte[] data, int offset, int count)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = offset; i < offset + count; i++)
                crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }
    }

    public static class PlexFile
    {
        public const ushort Major = 2;
        public const ushort Minor = 0;
        public const ulong MaxVertexCount = 1UL << 32;

        static readonly HashSet<string> StandardTypes = new HashSet<string>
        {
            "META", "VERT", "VERD", "FACE", "NORM", "NRMD", "CENT", "CNTD"
        };

        static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        // ---- little-endian scalar helpers (host-endianness independent) ----
        static ushort ReadU16(byte[] b, int o) =>
            (ushort)(b[o] | (b[o + 1] << 8));
        static uint ReadU32(byte[] b, int o) =>
            (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) |
                   (b[o + 3] << 24));
        static int ReadI32(byte[] b, int o) => (int)ReadU32(b, o);
        static ulong ReadU64(byte[] b, int o) =>
            ReadU32(b, o) | ((ulong)ReadU32(b, o + 4) << 32);

        static void AppendU32(List<byte> bytes, uint v)
        {
            bytes.Add((byte)v);
            bytes.Add((byte)(v >> 8));
            bytes.Add((byte)(v >> 16));
            bytes.Add((byte)(v >> 24));
        }

        static void AppendU64(List<byte> bytes, ulong v)
        {
            AppendU32(bytes, (uint)v);
            AppendU32(bytes, (uint)(v >> 32));
        }

        static bool IsPrintableAscii(byte b) => b >= 0x20 && b <= 0x7E;

        static void CheckChunkType(string type, string what)
        {
            if (type == null || type.Length != 4)
                throw new PlexException(
                    what + " chunk type must be 4 printable ASCII " +
                    "characters, got " +
                    (type == null ? "null" : "\"" + type + "\""));
            foreach (char c in type)
                if (c < 0x20 || c > 0x7E)
                    throw new PlexException(
                        what + " chunk type must be 4 printable ASCII " +
                        "characters, got \"" + type + "\"");
        }

        // True when two chunk types occupy the same slot: identical, or
        // the two precisions of one quantity (so a precision change on
        // rewrite keeps the chunk's position).
        static bool SameSlot(string a, string b)
        {
            if (a == b) return true;
            foreach (var (single, dbl) in new[]
                     {
                         ("VERT", "VERD"), ("NORM", "NRMD"),
                         ("CENT", "CNTD"),
                     })
                if ((a == single && b == dbl) ||
                    (a == dbl && b == single))
                    return true;
            return false;
        }

        static byte[] Chunk(string type, byte[] payload)
        {
            var bytes = new List<byte>(payload.Length + 16);
            foreach (char c in type) bytes.Add((byte)c);
            AppendU64(bytes, (ulong)payload.Length);
            bytes.AddRange(payload);
            byte[] body = bytes.ToArray();
            AppendU32(bytes, Crc32.Compute(body, 0, body.Length));
            return bytes.ToArray();
        }

        static byte[] FloatPayload(List<double[]> rows, bool isDouble)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                foreach (var row in rows)
                    foreach (double x in row)
                    {
                        if (isDouble) w.Write(x);
                        else w.Write((float)x);
                    }
                w.Flush();
                return ms.ToArray();
            }
        }

        // ---- writer-side validation ----
        // Everything is checked (and every chunk built) before the output
        // file is opened, so invalid data never truncates an existing file.

        static void CheckStoredFinite(double x, bool isDouble, string what)
        {
            bool finite = isDouble
                ? double.IsFinite(x)
                : float.IsFinite((float)x);
            if (!finite)
                throw new PlexException(
                    what + " is not finite at the stored " +
                    (isDouble ? "double" : "single") + " precision: " +
                    x.ToString("R", CultureInfo.InvariantCulture));
        }

        static void CheckRows(List<double[]> rows, int n, bool isDouble,
                              string what, bool requireNonZero)
        {
            for (int r = 0; r < rows.Count; r++)
            {
                double[] row = rows[r];
                if (row == null || row.Length != n)
                    throw new PlexException(
                        $"{what} row {r} must have {n} components, got " +
                        (row == null ? "null" : row.Length.ToString()));
                bool allZero = true;
                foreach (double x in row)
                {
                    CheckStoredFinite(x, isDouble, what + " component");
                    bool zero = isDouble ? x == 0.0 : (float)x == 0f;
                    if (!zero) allZero = false;
                }
                if (requireNonZero && allZero)
                    throw new PlexException(
                        what + " row " + r + " is the zero vector at the " +
                        "stored precision");
            }
        }

        static void CheckPayloadFits(long rows, int n, int elementSize,
                                     string what)
        {
            BigInteger size = (BigInteger)rows * n * elementSize;
            if (size > int.MaxValue)
                throw new PlexException(
                    what + " payload of " + size +
                    " bytes exceeds the maximum chunk size this " +
                    "implementation can write");
        }

        static List<(string, byte[])> CheckUnknown(
            List<(string, byte[])> unknown, string what)
        {
            var result = new List<(string, byte[])>();
            if (unknown == null) return result;
            foreach (var (type, payload) in unknown)
            {
                CheckChunkType(type, what);
                if (StandardTypes.Contains(type))
                    throw new PlexException(
                        what + " chunk type \"" + type + "\" is a standard " +
                        "chunk type and cannot be written as unknown");
                if (payload == null)
                    throw new PlexException(
                        what + " chunk \"" + type + "\" has a null payload");
                result.Add((type, payload));
            }
            return result;
        }

        public static void Write(string path, PlexData data,
                                 bool includeCenters = true,
                                 List<string> chunkOrder = null,
                                 List<(string, byte[])> extraUnknown = null)
        {
            if (data == null)
                throw new PlexException("data is null");
            int n = data.Dimension;
            if (n < 1)
                throw new PlexException(
                    "dimension must be >= 1, got " + n);
            if (data.Vertices == null || data.Facets == null ||
                data.Normals == null)
                throw new PlexException(
                    "vertices, facets and normals must not be null");
            if ((ulong)data.Vertices.Count > MaxVertexCount)
                throw new PlexException(
                    "vertex count " + data.Vertices.Count +
                    " exceeds the maximum " + MaxVertexCount);
            if (data.Normals.Count != data.Facets.Count)
                throw new PlexException(
                    "normal count " + data.Normals.Count +
                    " does not match facet count " + data.Facets.Count);
            bool writeCenters = includeCenters && data.Centers != null;
            if (writeCenters && data.Centers.Count != data.Facets.Count)
                throw new PlexException(
                    "center count " + data.Centers.Count +
                    " does not match facet count " + data.Facets.Count);
            if (chunkOrder != null)
            {
                var seenNames = new HashSet<string>();
                foreach (string name in chunkOrder)
                {
                    if (name == null)
                        throw new PlexException(
                            "chunk order contains a null entry");
                    if (!seenNames.Add(name))
                        throw new PlexException(
                            "chunk order lists " + name + " twice");
                }
            }

            CheckRows(data.Vertices, n, data.VertexDouble, "vertex", false);
            CheckRows(data.Normals, n, data.NormalDouble, "normal", true);
            if (writeCenters)
                CheckRows(data.Centers, n, data.CenterDouble,
                          "center", false);
            for (int f = 0; f < data.Facets.Count; f++)
            {
                uint[] facet = data.Facets[f];
                if (facet == null || facet.Length != n)
                    throw new PlexException(
                        $"facet {f} must have {n} indices, got " +
                        (facet == null ? "null" : facet.Length.ToString()));
                foreach (uint index in facet)
                    if (index >= (ulong)data.Vertices.Count)
                        throw new PlexException(
                            $"facet {f} index {index} is out of range " +
                            $"[0, {data.Vertices.Count})");
            }
            CheckPayloadFits(data.Vertices.Count, n,
                             data.VertexDouble ? 8 : 4, "vertex");
            CheckPayloadFits(data.Facets.Count, n, 4, "facet index");
            CheckPayloadFits(data.Normals.Count, n,
                             data.NormalDouble ? 8 : 4, "normal");
            if (writeCenters)
                CheckPayloadFits(data.Centers.Count, n,
                                 data.CenterDouble ? 8 : 4, "center");

            byte[] software;
            try
            {
                software = StrictUtf8.GetBytes(data.SoftwareName ?? "");
            }
            catch (EncoderFallbackException)
            {
                throw new PlexException(
                    "software name is not encodable as UTF-8");
            }
            if ((ulong)software.Length > uint.MaxValue)
                throw new PlexException("software name is too long");

            var unknown = CheckUnknown(data.UnknownChunks, "unknown");
            unknown.AddRange(CheckUnknown(extraUnknown, "extra unknown"));

            byte[] meta;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(n);
                w.Write(0u);
                w.Write((ulong)data.Vertices.Count);
                w.Write(data.CreationTime);
                w.Write(data.ModifiedTime);
                w.Write((uint)software.Length);
                w.Write(software);
                w.Flush();
                meta = ms.ToArray();
            }

            byte[] face;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((ulong)data.Facets.Count);
                foreach (var facet in data.Facets)
                    foreach (uint index in facet)
                        w.Write(index);
                w.Flush();
                face = ms.ToArray();
            }

            // Key is the chunk type for standard chunks; unknown chunks
            // carry their own type with IsUnknown set, so a chunkOrder
            // entry matches every chunk of that type in list order.
            var chunks = new List<(string Type, bool IsUnknown,
                                   byte[] Bytes)>();
            void Add(string type, byte[] payload) =>
                chunks.Add((type, false, Chunk(type, payload)));

            Add("META", meta);
            Add(data.VertexDouble ? "VERD" : "VERT",
                FloatPayload(data.Vertices, data.VertexDouble));
            Add("FACE", face);
            Add(data.NormalDouble ? "NRMD" : "NORM",
                FloatPayload(data.Normals, data.NormalDouble));
            if (writeCenters)
                Add(data.CenterDouble ? "CNTD" : "CENT",
                    FloatPayload(data.Centers, data.CenterDouble));
            foreach (var (type, payload) in unknown)
                chunks.Add((type, true, Chunk(type, payload)));

            var used = new bool[chunks.Count];
            var ordered = new List<byte[]>();
            if (chunkOrder != null)
            {
                // Explicit order: each entry takes every chunk of that
                // type, in list order (unknown types may repeat).
                foreach (string name in chunkOrder)
                    for (int i = 0; i < chunks.Count; i++)
                        if (!used[i] && chunks[i].Type == name)
                        {
                            used[i] = true;
                            ordered.Add(chunks[i].Bytes);
                        }
            }
            else if (data.ChunkSequence != null &&
                     data.ChunkSequence.Count > 0)
            {
                // Order read from a file: each entry takes the next
                // not-yet-placed chunk of that type, reproducing the
                // original sequence including unknown positions.
                // Chunks with no entry (added centers, extra unknowns,
                // a changed precision type) fall through to the end.
                foreach (string name in data.ChunkSequence)
                    for (int i = 0; i < chunks.Count; i++)
                        if (!used[i] && SameSlot(name, chunks[i].Type))
                        {
                            used[i] = true;
                            ordered.Add(chunks[i].Bytes);
                            break;
                        }
            }
            for (int i = 0; i < chunks.Count; i++)
                if (!used[i])
                    ordered.Add(chunks[i].Bytes);

            using (var fs = new FileStream(path, FileMode.Create))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(Encoding.ASCII.GetBytes("PLEX"));
                w.Write(Major);
                w.Write(data.MinorVersion);
                foreach (byte[] chunk in ordered)
                    w.Write(chunk);
            }
        }

        // ---- reader ----

        public static PlexData Read(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length < 8)
                throw new PlexException(
                    "file is " + raw.Length +
                    " bytes, shorter than the 8-byte header");
            if (raw[0] != (byte)'P' || raw[1] != (byte)'L' ||
                raw[2] != (byte)'E' || raw[3] != (byte)'X')
                throw new PlexException("bad magic");
            ushort major = ReadU16(raw, 4);
            if (major != Major)
                throw new PlexException(
                    "unsupported major version " + major +
                    " (this reader supports major " + Major + " only)");
            // Any minor is accepted: minor changes are skippable
            // (unknown chunks). The value is preserved for rewrite.
            ushort minor = ReadU16(raw, 6);

            var standard = new Dictionary<string, byte[]>();
            var unknown = new List<(string, byte[])>();
            var sequence = new List<string>();
            int pos = 8;
            while (pos < raw.Length)
            {
                if (raw.Length - pos < 12)
                    throw new PlexException(
                        "truncated chunk header at offset " + pos +
                        " (" + (raw.Length - pos) + " bytes remain)");
                for (int i = 0; i < 4; i++)
                    if (!IsPrintableAscii(raw[pos + i]))
                        throw new PlexException(
                            "chunk type at offset " + pos +
                            " is not 4 printable ASCII characters " +
                            "(byte " + i + " is 0x" +
                            raw[pos + i].ToString("x2") + ")");
                string type = Encoding.ASCII.GetString(raw, pos, 4);
                ulong length = ReadU64(raw, pos + 4);
                // Payload plus CRC must fit in what remains; compared in
                // ulong so a huge length cannot overflow the check.
                ulong remaining = (ulong)(raw.Length - pos - 12);
                if (length > remaining || remaining - length < 4)
                    throw new PlexException(
                        "truncated chunk " + type + " at offset " + pos +
                        ": payload length " + length +
                        " does not fit in the remaining " +
                        remaining + " bytes");
                int payloadLength = (int)length;
                int crcOffset = pos + 12 + payloadLength;
                uint stored = ReadU32(raw, crcOffset);
                uint actual = Crc32.Compute(raw, pos, 12 + payloadLength);
                if (stored != actual)
                    throw new PlexException(
                        $"CRC mismatch in chunk {type}: " +
                        $"stored {stored:x8}, computed {actual:x8}");
                var payload = new byte[payloadLength];
                Array.Copy(raw, pos + 12, payload, 0, payloadLength);
                if (StandardTypes.Contains(type))
                {
                    if (standard.ContainsKey(type))
                        throw new PlexException(
                            "duplicate standard chunk " + type);
                    standard[type] = payload;
                }
                else
                {
                    unknown.Add((type, payload));
                }
                sequence.Add(type);
                pos = crcOffset + 4;
            }

            foreach (var (single, dbl, what) in new[]
                     {
                         ("VERT", "VERD", "vertex"),
                         ("NORM", "NRMD", "normal"),
                         ("CENT", "CNTD", "center"),
                     })
            {
                if (standard.ContainsKey(single) &&
                    standard.ContainsKey(dbl))
                    throw new PlexException(
                        "both " + single + " and " + dbl + " present: " +
                        "only one " + what + " precision chunk is allowed");
            }
            foreach (string required in new[] { "META", "FACE" })
                if (!standard.ContainsKey(required))
                    throw new PlexException(
                        "missing required chunk " + required);
            if (!standard.ContainsKey("VERT") &&
                !standard.ContainsKey("VERD"))
                throw new PlexException("missing required chunk VERT/VERD");
            if (!standard.ContainsKey("NORM") &&
                !standard.ContainsKey("NRMD"))
                throw new PlexException("missing required chunk NORM/NRMD");

            var data = new PlexData
            {
                MinorVersion = minor,
                UnknownChunks = unknown,
                ChunkSequence = sequence,
            };

            byte[] meta = standard["META"];
            if (meta.Length < 36)
                throw new PlexException(
                    "META payload is " + meta.Length +
                    " bytes, shorter than the 36-byte fixed part");
            int n = ReadI32(meta, 0);
            if (n < 1)
                throw new PlexException(
                    "dimension must be >= 1, got " + n);
            uint reserved = ReadU32(meta, 4);
            if (reserved != 0)
                throw new PlexException(
                    "META reserved field must be 0, got " + reserved);
            ulong vertexCount = ReadU64(meta, 8);
            if (vertexCount > MaxVertexCount)
                throw new PlexException(
                    "vertex count " + vertexCount +
                    " exceeds the maximum " + MaxVertexCount);
            data.Dimension = n;
            data.CreationTime = ReadU64(meta, 16);
            data.ModifiedTime = ReadU64(meta, 24);
            uint softwareLength = ReadU32(meta, 32);
            if ((ulong)meta.Length != 36UL + softwareLength)
                throw new PlexException(
                    "META payload is " + meta.Length +
                    " bytes, expected exactly " +
                    (36UL + softwareLength) +
                    " (36-byte fixed part + " + softwareLength +
                    "-byte software name)");
            try
            {
                data.SoftwareName = StrictUtf8.GetString(
                    meta, 36, (int)softwareLength);
            }
            catch (DecoderFallbackException)
            {
                throw new PlexException(
                    "software name is not valid UTF-8");
            }

            // Exact payload length for a rows x n float chunk. BigInteger
            // keeps the expected size exact even when rows*n*size would
            // overflow 64 bits, so such a file is rejected on length,
            // never wrapped into a match.
            List<double[]> FloatRows(string single, string dbl, ulong rows,
                                     string what, bool requireNonZero,
                                     out bool isDouble)
            {
                isDouble = standard.ContainsKey(dbl);
                string type = isDouble ? dbl : single;
                byte[] payload = standard[type];
                int size = isDouble ? 8 : 4;
                BigInteger expected = (BigInteger)rows * n * size;
                if (expected != payload.Length)
                    throw new PlexException(
                        type + " payload is " + payload.Length +
                        " bytes, expected exactly " + expected +
                        " (" + rows + " rows x " + n + " components x " +
                        size + " bytes)");
                // Exact match against a real payload bounds rows by the
                // file size, so the int conversions below cannot overflow.
                var result = new List<double[]>((int)rows);
                for (ulong r = 0; r < rows; r++)
                {
                    var row = new double[n];
                    bool allZero = true;
                    for (int k = 0; k < n; k++)
                    {
                        int offset = (int)(((long)r * n + k) * size);
                        double x = isDouble
                            ? BitConverter.Int64BitsToDouble(
                                  (long)ReadU64(payload, offset))
                            : BitConverter.Int32BitsToSingle(
                                  (int)ReadU32(payload, offset));
                        if (!double.IsFinite(x))
                            throw new PlexException(
                                what + " row " + r + " component " + k +
                                " is not finite at the stored precision");
                        if (x != 0.0) allZero = false;
                        row[k] = x;
                    }
                    if (requireNonZero && allZero)
                        throw new PlexException(
                            what + " row " + r + " is the zero vector");
                    result.Add(row);
                }
                return result;
            }

            data.Vertices = FloatRows("VERT", "VERD", vertexCount,
                                      "vertex", false,
                                      out bool vertexDouble);
            data.VertexDouble = vertexDouble;

            byte[] face = standard["FACE"];
            if (face.Length < 8)
                throw new PlexException(
                    "FACE payload is " + face.Length +
                    " bytes, shorter than the 8-byte facet count");
            ulong facetCount = ReadU64(face, 0);
            BigInteger expectedFace = 8 + (BigInteger)facetCount * n * 4;
            if (expectedFace != face.Length)
                throw new PlexException(
                    "FACE payload is " + face.Length +
                    " bytes, expected exactly " + expectedFace +
                    " (8-byte facet count + " + facetCount +
                    " facets x " + n + " indices x 4 bytes)");
            for (ulong f = 0; f < facetCount; f++)
            {
                var facet = new uint[n];
                for (int k = 0; k < n; k++)
                {
                    uint index = ReadU32(
                        face, 8 + (int)(((long)f * n + k) * 4));
                    if (index >= vertexCount)
                        throw new PlexException(
                            "facet " + f + " index " + index +
                            " is out of range [0, " + vertexCount + ")");
                    facet[k] = index;
                }
                data.Facets.Add(facet);
            }

            data.Normals = FloatRows("NORM", "NRMD", facetCount,
                                     "normal", true,
                                     out bool normalDouble);
            data.NormalDouble = normalDouble;

            if (standard.ContainsKey("CENT") ||
                standard.ContainsKey("CNTD"))
            {
                data.Centers = FloatRows("CENT", "CNTD", facetCount,
                                         "center", false,
                                         out bool centerDouble);
                data.CenterDouble = centerDouble;
                data.CentersComputed = false;
            }
            else
            {
                data.Centers = new List<double[]>();
                foreach (var facet in data.Facets)
                {
                    var center = new double[n];
                    for (int i = 0; i < facet.Length; i++)
                    {
                        double[] vertex = data.Vertices[(int)facet[i]];
                        for (int k = 0; k < n; k++)
                            // Weighted running mean: stays finite for
                            // finite vertices of any magnitude.
                            center[k] = center[k] * ((double)i / (i + 1)) +
                                        vertex[k] / (i + 1);
                    }
                    data.Centers.Add(center);
                }
                data.CentersComputed = true;
            }
            return data;
        }
    }

    // Command line: write-sample <path> [--no-center] [--double]
    //               [--unknown] [--order=META,FACE,...]
    //               dump <path>   (prints JSON)
    public static class Program
    {
        static string Num(double x) =>
            x.ToString("R", CultureInfo.InvariantCulture);

        static string JsonString(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(
                                ((int)c).ToString("x4"));
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        static string Rows(List<double[]> rows)
        {
            var parts = new List<string>();
            foreach (var row in rows)
            {
                var cells = new List<string>();
                foreach (double x in row) cells.Add(Num(x));
                parts.Add("[" + string.Join(",", cells) + "]");
            }
            return "[" + string.Join(",", parts) + "]";
        }

        static PlexData SampleData(string jsonPath)
        {
            // Minimal reader for sample_data.json (fixed shape).
            string text = File.ReadAllText(jsonPath);
            List<double[]> ParseRows(string key)
            {
                int start = text.IndexOf("\"" + key + "\"",
                                         StringComparison.Ordinal);
                int open = text.IndexOf('[', start);
                int depth = 0, end = open;
                for (int i = open; i < text.Length; i++)
                {
                    if (text[i] == '[') depth++;
                    if (text[i] == ']' && --depth == 0) { end = i; break; }
                }
                string body = text.Substring(open, end - open + 1);
                var rows = new List<double[]>();
                foreach (string rowText in body.Split(
                             new[] { "], [" }, StringSplitOptions.None))
                {
                    string cleaned = rowText.Trim('[', ']', ' ', '\n');
                    if (cleaned.Length == 0) continue;
                    var cells = new List<double>();
                    foreach (string cell in cleaned.Split(','))
                        cells.Add(double.Parse(cell.Trim(),
                            CultureInfo.InvariantCulture));
                    rows.Add(cells.ToArray());
                }
                return rows;
            }

            var data = new PlexData { Dimension = 4 };
            data.Vertices = ParseRows("vertices");
            foreach (var row in ParseRows("facets"))
            {
                var facet = new uint[row.Length];
                for (int i = 0; i < row.Length; i++) facet[i] = (uint)row[i];
                data.Facets.Add(facet);
            }
            data.Normals = ParseRows("normals");
            data.Centers = new List<double[]>();
            foreach (var facet in data.Facets)
            {
                var center = new double[data.Dimension];
                foreach (uint index in facet)
                    for (int k = 0; k < data.Dimension; k++)
                        center[k] += data.Vertices[(int)index][k] /
                                     data.Dimension;
                data.Centers.Add(center);
            }
            ulong now = (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            data.CreationTime = now;
            data.ModifiedTime = now;
            data.SoftwareName = "PlexV2.cs (C#)";
            return data;
        }

        public static int Main(string[] args)
        {
            try
            {
                if (args.Length >= 2 && args[0] == "write-sample")
                {
                    var data = SampleData("sample_data.json");
                    bool includeCenters = true;
                    List<string> order = null;
                    List<(string, byte[])> extra = null;
                    foreach (string opt in args)
                    {
                        if (opt == "--no-center") includeCenters = false;
                        if (opt == "--double")
                            data.VertexDouble = data.NormalDouble =
                                data.CenterDouble = true;
                        if (opt == "--unknown")
                            extra = new List<(string, byte[])>
                            {
                                ("xtra",
                                 Encoding.ASCII.GetBytes(
                                     "unknown chunk payload"))
                            };
                        if (opt.StartsWith("--order="))
                            order = new List<string>(
                                opt.Substring(8).Split(','));
                    }
                    PlexFile.Write(args[1], data, includeCenters, order,
                                   extra);
                    Console.WriteLine("wrote " + args[1]);
                    return 0;
                }
                if (args.Length >= 2 && args[0] == "dump")
                {
                    var d = PlexFile.Read(args[1]);
                    var facets = new List<string>();
                    foreach (var facet in d.Facets)
                        facets.Add("[" + string.Join(",", facet) + "]");
                    var unknown = new List<string>();
                    foreach (var chunk in d.UnknownChunks)
                        unknown.Add(JsonString(chunk.Type));
                    Console.WriteLine(
                        "{\"dimension\":" + d.Dimension +
                        ",\"vertices\":" + Rows(d.Vertices) +
                        ",\"facets\":[" + string.Join(",", facets) + "]" +
                        ",\"normals\":" + Rows(d.Normals) +
                        ",\"centers\":" + Rows(d.Centers) +
                        ",\"centers_computed\":" +
                            (d.CentersComputed ? "true" : "false") +
                        ",\"creation_time\":" + d.CreationTime +
                        ",\"modified_time\":" + d.ModifiedTime +
                        ",\"software_name\":" +
                            JsonString(d.SoftwareName) +
                        ",\"vertex_double\":" +
                            (d.VertexDouble ? "true" : "false") +
                        ",\"normal_double\":" +
                            (d.NormalDouble ? "true" : "false") +
                        ",\"center_double\":" +
                            (d.CenterDouble ? "true" : "false") +
                        ",\"unknown_chunks\":[" +
                            string.Join(",", unknown) + "]}");
                    return 0;
                }
                Console.Error.WriteLine(
                    "usage: write-sample <path> [options] | dump <path>");
                return 2;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("error: " + e.Message);
                return 1;
            }
        }
    }
}
