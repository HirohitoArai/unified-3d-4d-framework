using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Force.Crc32;

// Plex reader/writer.
//
// Writing always produces format version 2:
//   Global header: magic "PLEX", major uint16 (=2), minor uint16 (=0).
//   Then chunks, no padding. Each chunk is a 4-byte type, a uint64
//   payload length, the payload, and a CRC32 (CRC-32/ISO-HDLC) over
//   type + length field + payload. META has a 36-byte fixed part
//   followed by the software name (UTF-8): int32 dimension, uint32
//   reserved (0), uint64 vertex count, uint64 creation time, uint64
//   modified time (Unix timestamps), uint32 software name length.
//   Precision (single/double) is chosen per chunk: VERT/VERD,
//   NORM/NRMD, CENT/CNTD (optional).
//
// Reading accepts both version 2 and version 1 files; any other
// major version is rejected. The minor version is not interpreted:
// a file whose minor version differs is still read (minor-version
// differences are skipped over). Version 1 differs in that META has
// a 40-byte fixed part (a precision flag byte and padding before the
// software name length) and the CRC covers the payload only; a
// version 1 CRC mismatch is reported as a warning and reading
// continues, as the previous implementation did, while a version 2
// CRC mismatch rejects the whole file. That warning-and-continue
// behaviour is version 1 only.
//
// Input validation on read (both versions, except the CRC rule
// above): chunk types must be 4 printable ASCII characters; the
// required chunks META, FACE, VERT/VERD and NORM/NRMD must be
// present; no known chunk type may appear twice, and the single-
// and double-precision forms of a chunk (VERT/VERD, NORM/NRMD,
// CENT/CNTD) may not both be present; every payload length must
// match exactly what the dimension and counts imply (for META,
// exactly the fixed part plus the software name, and the reserved
// field must be zero); facet indices must satisfy 0 <= i < vertex
// count; coordinates must be finite (no NaN, no Infinity) and
// facet normals must not be the zero vector (unit length is not
// required); the vertex count must not exceed 2^32, the number of
// distinct uint32 indices. Counts and lengths are checked with
// overflow-safe arithmetic before anything is allocated from them.
// This implementation stores vertices and facets in lists, so a
// count above int.MaxValue is additionally rejected as an
// implementation limit even when the format would allow it.
//
// Unknown chunks are retained with their raw payloads, in file
// order, and written back keeping their relative order (at their
// original positions when known; see PlexUnknownChunk.Position).
// Custom chunks are reserved to identifiers containing at least
// one lowercase letter: a newly created unknown chunk (Position
// < 0, i.e. not read from a file) whose type has no lowercase
// letter is rejected on write, because identifiers without one
// are reserved for standard chunks. An unknown chunk read from a
// file is retained and written back whatever its type, so a
// future standard chunk is skipped on read and preserved on
// write instead of being rejected. Known chunks are written in
// canonical order. When there is no
// CENT/CNTD chunk, facet centers are computed as the mean of the
// facet vertices and HasCenterChunk is false, so writing the data
// back does not add a center chunk.
//
// The dimension is not restricted here, and neither is it in the
// Unity JSON converter in ConvertMeshData.cs. Only conversion to
// a Unity MeshData asset is limited to dimensions 3 and 4,
// because those are the asset types that exist; that is an
// implementation limitation of the asset conversion, not of this
// parser, of the JSON form, or of the format.
//
// Creation/modified times and the software name are transferred
// as-is in both directions; writing does not stamp the current
// time or a fixed software name.
public static class PlexParser
{
    private const ushort MajorVersion = 2;
    private const ushort MinorVersion = 0;

    // 2^32: the largest vertex count whose indices fit in uint32.
    private const ulong MaxVertexCount = 4294967296UL;

    private static readonly HashSet<string> KnownChunkTypes =
        new HashSet<string>
        {
            "META", "FACE", "VERT", "VERD",
            "NORM", "NRMD", "CENT", "CNTD"
        };

    // Strict UTF-8: invalid byte sequences (on read) and unpaired
    // surrogates (on write) are errors, not replacement characters.
    private static readonly Encoding StrictUtf8 =
        new UTF8Encoding(false, true);

    private sealed class RawChunk
    {
        public string Type;
        public byte[] Header;  // type + length field, as stored
        public byte[] Payload;
        public uint StoredCrc;
        public int Position;   // index among all chunks in the file
    }

    #region Write

    public static void Write(string filePath, PlexData data)
    {
        ValidateForWrite(data);

        var chunks = new List<KeyValuePair<string, byte[]>>();
        chunks.Add(new KeyValuePair<string, byte[]>(
            "META", MetaPayload(data)));
        chunks.Add(new KeyValuePair<string, byte[]>(
            "FACE", FacePayload(data)));
        chunks.Add(new KeyValuePair<string, byte[]>(
            data.VertexPrecision == PlexPrecision.Double
                ? "VERD" : "VERT",
            VectorPayload(data.Vertices, data.Dimension,
                          data.VertexPrecision, "vertex")));
        chunks.Add(new KeyValuePair<string, byte[]>(
            data.NormalPrecision == PlexPrecision.Double
                ? "NRMD" : "NORM",
            VectorPayload(NormalsOf(data), data.Dimension,
                          data.NormalPrecision, "normal")));
        if (data.HasCenterChunk)
        {
            chunks.Add(new KeyValuePair<string, byte[]>(
                data.CenterPrecision == PlexPrecision.Double
                    ? "CNTD" : "CENT",
                VectorPayload(CentersOf(data), data.Dimension,
                              data.CenterPrecision, "center")));
        }
        InsertUnknownChunks(chunks, data.UnknownChunks);

        using (var stream = File.Open(filePath, FileMode.Create))
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, false))
        {
            writer.Write(Encoding.ASCII.GetBytes("PLEX"));
            writer.Write(MajorVersion);
            writer.Write(MinorVersion);
            foreach (KeyValuePair<string, byte[]> chunk in chunks)
                WriteChunk(writer, chunk.Key, chunk.Value);
        }
    }

    // Unknown chunks keep their relative (list) order. When every
    // position is known and increasing in list order, each chunk is
    // inserted back at its original position among the known
    // chunks; otherwise they are appended in list order.
    private static void InsertUnknownChunks(
        List<KeyValuePair<string, byte[]>> chunks,
        List<PlexUnknownChunk> unknownChunks)
    {
        if (unknownChunks == null || unknownChunks.Count == 0)
            return;
        bool positionsUsable = true;
        int previous = -1;
        foreach (PlexUnknownChunk unknown in unknownChunks)
        {
            if (unknown.Position <= previous)
            {
                positionsUsable = false;
                break;
            }
            previous = unknown.Position;
        }
        foreach (PlexUnknownChunk unknown in unknownChunks)
        {
            var entry = new KeyValuePair<string, byte[]>(
                unknown.Type, unknown.Payload);
            if (positionsUsable)
            {
                int at = unknown.Position;
                if (at > chunks.Count)
                    at = chunks.Count;
                chunks.Insert(at, entry);
            }
            else
            {
                chunks.Add(entry);
            }
        }
    }

    private static void ValidateForWrite(PlexData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));
        if (data.Dimension <= 0)
            throw new InvalidDataException(
                "Dimension must be positive: " + data.Dimension);
        if (data.Vertices == null || data.Facets == null)
            throw new InvalidDataException(
                "Vertices or Facets is null.");
        if ((ulong)data.Vertices.Count > MaxVertexCount)
            throw new InvalidDataException(
                "Vertex count exceeds 2^32: " + data.Vertices.Count);
        ValidatePrecision(data.VertexPrecision, "VertexPrecision");
        ValidatePrecision(data.NormalPrecision, "NormalPrecision");
        ValidatePrecision(data.CenterPrecision, "CenterPrecision");

        for (int i = 0; i < data.Vertices.Count; i++)
            ValidateVector(data.Vertices[i], data.Dimension,
                           "Vertex " + i, false);
        for (int i = 0; i < data.Facets.Count; i++)
        {
            PlexFacet facet = data.Facets[i];
            if (facet == null)
                throw new InvalidDataException(
                    "Facet " + i + " is null.");
            if (facet.Indices == null ||
                facet.Indices.Length != data.Dimension)
            {
                throw new InvalidDataException(
                    "Facet " + i + " must contain exactly " +
                    data.Dimension + " indices.");
            }
            for (int j = 0; j < data.Dimension; j++)
            {
                if (facet.Indices[j] >= (ulong)data.Vertices.Count)
                {
                    throw new InvalidDataException(
                        "Facet " + i + " contains vertex index " +
                        facet.Indices[j] +
                        " outside the vertex count " +
                        data.Vertices.Count + ".");
                }
            }
            ValidateVector(facet.Normal, data.Dimension,
                           "Facet " + i + " normal", true);
            if (data.HasCenterChunk)
            {
                ValidateVector(facet.Center, data.Dimension,
                               "Facet " + i + " center", false);
            }
        }
        if (data.UnknownChunks != null)
        {
            foreach (PlexUnknownChunk unknown in data.UnknownChunks)
            {
                if (unknown == null)
                    throw new InvalidDataException(
                        "Unknown chunk is null.");
                ValidateChunkType(unknown.Type);
                ValidateCustomChunkType(unknown);
                if (KnownChunkTypes.Contains(unknown.Type))
                {
                    throw new InvalidDataException(
                        "Unknown chunk type '" + unknown.Type +
                        "' is a known chunk type.");
                }
                if (unknown.Payload == null)
                {
                    throw new InvalidDataException(
                        "Unknown chunk '" + unknown.Type +
                        "' has a null payload.");
                }
            }
        }
    }

    private static void ValidatePrecision(
        PlexPrecision precision, string field)
    {
        if (precision != PlexPrecision.Single &&
            precision != PlexPrecision.Double)
        {
            throw new InvalidDataException(
                field + " is not a valid precision: " +
                (int)precision);
        }
    }

    private static void ValidateVector(
        PlexVector vector, int dimension, string what,
        bool rejectZero)
    {
        if (vector == null || vector.Coordinates == null ||
            vector.Coordinates.Length != dimension)
        {
            throw new InvalidDataException(
                what + " must contain exactly " + dimension +
                " coordinates.");
        }
        bool allZero = true;
        for (int i = 0; i < dimension; i++)
        {
            double value = vector.Coordinates[i];
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new InvalidDataException(
                    what + " coordinate " + i +
                    " is not finite: " + value + ".");
            }
            if (value != 0.0)
                allZero = false;
        }
        if (rejectZero && allZero)
            throw new InvalidDataException(
                what + " is the zero vector.");
    }

    // Custom-chunk naming rule: identifiers containing at least
    // one lowercase letter are reserved for custom chunks, and
    // identifiers without one are reserved for standard chunks.
    // Only a newly created chunk (Position < 0) is checked: an
    // unknown chunk retained from a file may be a future standard
    // chunk, and writing it back must preserve it.
    private static void ValidateCustomChunkType(
        PlexUnknownChunk unknown)
    {
        if (unknown.Position >= 0)
            return;
        for (int i = 0; i < unknown.Type.Length; i++)
        {
            if (unknown.Type[i] >= 'a' && unknown.Type[i] <= 'z')
                return;
        }
        throw new InvalidDataException(
            "Custom chunk type '" + unknown.Type +
            "' must contain at least one lowercase letter; " +
            "identifiers without one are reserved for " +
            "standard chunks.");
    }

    private static void ValidateChunkType(string type)
    {
        if (type == null || type.Length != 4)
        {
            throw new InvalidDataException(
                "Chunk type must be 4 characters: " +
                (type ?? "(null)"));
        }
        for (int i = 0; i < 4; i++)
        {
            if (type[i] < 0x20 || type[i] > 0x7E)
            {
                throw new InvalidDataException(
                    "Chunk type must be printable ASCII: '" +
                    type + "'.");
            }
        }
    }

    private static void WriteChunk(
        BinaryWriter writer, string type, byte[] payload)
    {
        byte[] header = new byte[12];
        Encoding.ASCII.GetBytes(type, 0, 4, header, 0);
        Buffer.BlockCopy(
            BitConverter.GetBytes((ulong)payload.Length),
            0, header, 4, 8);

        // CRC32 over type + length field + payload (version 2).
        if (payload.Length > int.MaxValue - header.Length)
            throw new InvalidDataException(
                "Chunk '" + type + "' payload is too large.");
        byte[] crcInput = new byte[header.Length + payload.Length];
        Buffer.BlockCopy(header, 0, crcInput, 0, header.Length);
        Buffer.BlockCopy(payload, 0, crcInput, header.Length,
                         payload.Length);
        uint crc32 = Crc32Algorithm.Compute(crcInput);

        writer.Write(header);
        writer.Write(payload);
        writer.Write(crc32);
    }

    private static byte[] MetaPayload(PlexData data)
    {
        byte[] softwareNameBytes;
        try
        {
            softwareNameBytes =
                StrictUtf8.GetBytes(data.SoftwareName ?? "");
        }
        catch (EncoderFallbackException exception)
        {
            throw new InvalidDataException(
                "Software name is not valid Unicode text.",
                exception);
        }
        if (softwareNameBytes.Length > int.MaxValue - 36)
            throw new InvalidDataException(
                "Software name is too long.");
        using (var ms = new MemoryStream(36 + softwareNameBytes.Length))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(data.Dimension);
            bw.Write((uint)0); // reserved
            bw.Write((ulong)data.Vertices.Count);
            bw.Write(data.CreationTime);
            bw.Write(data.ModifiedTime);
            bw.Write((uint)softwareNameBytes.Length);
            bw.Write(softwareNameBytes);
            bw.Flush();
            return ms.ToArray();
        }
    }

    private static byte[] FacePayload(PlexData data)
    {
        long size = CheckedPayloadSize(
            (ulong)data.Facets.Count, data.Dimension, 4, "FACE");
        if (size > int.MaxValue - 8)
            throw new InvalidDataException("FACE payload is too large.");
        using (var ms = new MemoryStream(8 + (int)size))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write((ulong)data.Facets.Count);
            foreach (PlexFacet facet in data.Facets)
            {
                for (int i = 0; i < data.Dimension; i++)
                    bw.Write(facet.Indices[i]);
            }
            bw.Flush();
            return ms.ToArray();
        }
    }

    private static List<PlexVector> NormalsOf(PlexData data)
    {
        var normals = new List<PlexVector>(data.Facets.Count);
        foreach (PlexFacet facet in data.Facets)
            normals.Add(facet.Normal);
        return normals;
    }

    private static List<PlexVector> CentersOf(PlexData data)
    {
        var centers = new List<PlexVector>(data.Facets.Count);
        foreach (PlexFacet facet in data.Facets)
            centers.Add(facet.Center);
        return centers;
    }

    private static byte[] VectorPayload(
        List<PlexVector> vectors, int dimension,
        PlexPrecision precision, string what)
    {
        bool isDouble = precision == PlexPrecision.Double;
        long size = CheckedPayloadSize(
            (ulong)vectors.Count, dimension, isDouble ? 8 : 4, what);
        if (size > int.MaxValue)
            throw new InvalidDataException(
                "The " + what + " payload is too large.");
        using (var ms = new MemoryStream((int)size))
        using (var bw = new BinaryWriter(ms))
        {
            foreach (PlexVector vector in vectors)
            {
                for (int i = 0; i < dimension; i++)
                {
                    if (isDouble)
                    {
                        bw.Write(vector.Coordinates[i]);
                    }
                    else
                    {
                        float value = (float)vector.Coordinates[i];
                        if (float.IsNaN(value) ||
                            float.IsInfinity(value))
                        {
                            throw new InvalidDataException(
                                "A " + what + " coordinate " +
                                vector.Coordinates[i] +
                                " does not fit in single precision.");
                        }
                        bw.Write(value);
                    }
                }
            }
            bw.Flush();
            return ms.ToArray();
        }
    }

    // count * dimension * elementSize, rejecting overflow instead
    // of wrapping around.
    private static long CheckedPayloadSize(
        ulong count, int dimension, int elementSize, string what)
    {
        ulong perVector =
            (ulong)dimension * (ulong)elementSize;
        if (perVector != 0 && count > ulong.MaxValue / perVector)
        {
            throw new InvalidDataException(
                "The " + what + " payload size overflows.");
        }
        ulong size = count * perVector;
        if (size > (ulong)long.MaxValue)
        {
            throw new InvalidDataException(
                "The " + what + " payload size overflows.");
        }
        return (long)size;
    }

    #endregion

    #region Read

    public static PlexData Read(string filePath)
    {
        byte[] raw = File.ReadAllBytes(filePath);
        if (raw.Length < 8 ||
            raw[0] != (byte)'P' || raw[1] != (byte)'L' ||
            raw[2] != (byte)'E' || raw[3] != (byte)'X')
        {
            throw new InvalidDataException("Invalid PLEX file format.");
        }
        ushort majorVersion = BitConverter.ToUInt16(raw, 4);
        if (majorVersion != 1 && majorVersion != 2)
        {
            throw new InvalidDataException(
                "Unsupported PLEX major version: " + majorVersion);
        }
        // The minor version (bytes 6-7) is not interpreted: files
        // with a different minor version are read as-is.

        List<RawChunk> chunks = ParseChunks(raw);
        foreach (RawChunk chunk in chunks)
            VerifyCrc(chunk, majorVersion);
        ValidateChunkSet(chunks);

        var data = new PlexData();
        ParseMeta(data, FirstChunk(chunks, "META").Payload,
                  majorVersion);
        int dimension = data.Dimension;
        if (dimension <= 0)
        {
            throw new InvalidDataException(
                "Dimension must be positive: " + dimension);
        }
        if (data.VertexCount > MaxVertexCount)
        {
            throw new InvalidDataException(
                "Vertex count exceeds 2^32: " + data.VertexCount);
        }
        if (data.VertexCount > int.MaxValue)
        {
            throw new InvalidDataException(
                "Vertex count " + data.VertexCount +
                " is too large for this implementation.");
        }

        List<uint[]> facetIndices = ParseFace(
            FirstChunk(chunks, "FACE").Payload, dimension,
            data.VertexCount);
        int facetCount = facetIndices.Count;

        PlexPrecision vertexPrecision;
        RawChunk vertexChunk = PickChunk(
            chunks, "VERT", "VERD", out vertexPrecision);
        data.VertexPrecision = vertexPrecision;
        List<PlexVector> vertices = ParseVectors(
            vertexChunk, (int)data.VertexCount, dimension,
            vertexPrecision, false);
        data.Vertices = vertices;

        PlexPrecision normalPrecision;
        RawChunk normalChunk = PickChunk(
            chunks, "NORM", "NRMD", out normalPrecision);
        data.NormalPrecision = normalPrecision;
        List<PlexVector> normals = ParseVectors(
            normalChunk, facetCount, dimension, normalPrecision,
            true);

        PlexPrecision centerPrecision;
        RawChunk centerChunk = PickChunk(
            chunks, "CENT", "CNTD", out centerPrecision);
        List<PlexVector> centers = null;
        if (centerChunk != null)
        {
            data.CenterPrecision = centerPrecision;
            data.HasCenterChunk = true;
            centers = ParseVectors(
                centerChunk, facetCount, dimension, centerPrecision,
                false);
        }
        else
        {
            data.HasCenterChunk = false;
        }

        data.Facets = new List<PlexFacet>(facetCount);
        for (int i = 0; i < facetCount; i++)
        {
            var facet = new PlexFacet(dimension);
            facet.Indices = facetIndices[i];
            facet.Normal = normals[i];
            facet.Center = centers != null
                ? centers[i]
                : ComputeCenter(vertices, facetIndices[i], dimension);
            data.Facets.Add(facet);
        }

        data.UnknownChunks = new List<PlexUnknownChunk>();
        foreach (RawChunk chunk in chunks)
        {
            if (!KnownChunkTypes.Contains(chunk.Type))
            {
                data.UnknownChunks.Add(new PlexUnknownChunk
                {
                    Type = chunk.Type,
                    Payload = chunk.Payload,
                    Position = chunk.Position
                });
            }
        }
        return data;
    }

    private static List<RawChunk> ParseChunks(byte[] raw)
    {
        var chunks = new List<RawChunk>();
        int pos = 8;
        while (pos < raw.Length)
        {
            int remaining = raw.Length - pos;
            if (remaining < 16)
            {
                throw new InvalidDataException(
                    "Truncated chunk at " + pos + ": " + remaining +
                    " bytes remain, a chunk needs at least 16.");
            }
            for (int i = 0; i < 4; i++)
            {
                byte b = raw[pos + i];
                if (b < 0x20 || b > 0x7E)
                {
                    throw new InvalidDataException(
                        "Chunk type at " + pos +
                        " is not 4 printable ASCII characters.");
                }
            }
            string type = Encoding.ASCII.GetString(raw, pos, 4);
            ulong length = BitConverter.ToUInt64(raw, pos + 4);
            if (length > (ulong)(remaining - 16))
            {
                throw new InvalidDataException(
                    "Incomplete chunk '" + type + "' found.");
            }
            var header = new byte[12];
            Buffer.BlockCopy(raw, pos, header, 0, 12);
            var payload = new byte[(int)length];
            Buffer.BlockCopy(raw, pos + 12, payload, 0, (int)length);
            uint storedCrc =
                BitConverter.ToUInt32(raw, pos + 12 + (int)length);
            chunks.Add(new RawChunk
            {
                Type = type,
                Header = header,
                Payload = payload,
                StoredCrc = storedCrc,
                Position = chunks.Count
            });
            pos += 16 + (int)length;
        }
        return chunks;
    }

    private static void VerifyCrc(RawChunk chunk, ushort majorVersion)
    {
        uint calculated;
        if (majorVersion == 2)
        {
            byte[] crcInput =
                new byte[chunk.Header.Length + chunk.Payload.Length];
            Buffer.BlockCopy(chunk.Header, 0, crcInput, 0,
                             chunk.Header.Length);
            Buffer.BlockCopy(chunk.Payload, 0, crcInput,
                             chunk.Header.Length, chunk.Payload.Length);
            calculated = Crc32Algorithm.Compute(crcInput);
            if (chunk.StoredCrc != calculated)
            {
                throw new InvalidDataException(
                    "CRC mismatch in chunk '" + chunk.Type + "'.");
            }
        }
        else
        {
            // Version 1 only: CRC covers the payload only, and a
            // mismatch was a warning, not an error.
            calculated = Crc32Algorithm.Compute(chunk.Payload);
            if (chunk.StoredCrc != calculated)
            {
                Console.WriteLine(
                    "Warning: CRC mismatch for chunk '" + chunk.Type +
                    "'. Data may be corrupt.");
            }
        }
    }

    // Required chunks present, no known type twice, and the single-
    // and double-precision forms of a chunk never together.
    private static void ValidateChunkSet(List<RawChunk> chunks)
    {
        var counts = new Dictionary<string, int>();
        foreach (RawChunk chunk in chunks)
        {
            if (!KnownChunkTypes.Contains(chunk.Type))
                continue;
            int count;
            counts.TryGetValue(chunk.Type, out count);
            if (count > 0)
            {
                throw new InvalidDataException(
                    "Duplicate '" + chunk.Type + "' chunk.");
            }
            counts[chunk.Type] = count + 1;
        }
        RequireChunk(counts, "META");
        RequireChunk(counts, "FACE");
        RequirePair(counts, "VERT", "VERD");
        RequirePair(counts, "NORM", "NRMD");
        RejectPairTogether(counts, "CENT", "CNTD");
    }

    private static void RequireChunk(
        Dictionary<string, int> counts, string type)
    {
        if (!counts.ContainsKey(type))
        {
            throw new InvalidDataException(
                "Required '" + type + "' chunk not found.");
        }
    }

    private static void RequirePair(
        Dictionary<string, int> counts,
        string singleType, string doubleType)
    {
        RejectPairTogether(counts, singleType, doubleType);
        if (!counts.ContainsKey(singleType) &&
            !counts.ContainsKey(doubleType))
        {
            throw new InvalidDataException(
                "Required '" + singleType + "'/'" + doubleType +
                "' chunk not found.");
        }
    }

    private static void RejectPairTogether(
        Dictionary<string, int> counts,
        string singleType, string doubleType)
    {
        if (counts.ContainsKey(singleType) &&
            counts.ContainsKey(doubleType))
        {
            throw new InvalidDataException(
                "Both '" + singleType + "' and '" + doubleType +
                "' chunks are present.");
        }
    }

    private static RawChunk FirstChunk(
        List<RawChunk> chunks, string type)
    {
        foreach (RawChunk chunk in chunks)
        {
            if (chunk.Type == type)
                return chunk;
        }
        return null;
    }

    // Exactly one form is present for a required pair (checked in
    // ValidateChunkSet); for the optional center pair, neither may
    // be present.
    private static RawChunk PickChunk(
        List<RawChunk> chunks, string singleType, string doubleType,
        out PlexPrecision precision)
    {
        RawChunk doubleChunk = FirstChunk(chunks, doubleType);
        if (doubleChunk != null)
        {
            precision = PlexPrecision.Double;
            return doubleChunk;
        }
        precision = PlexPrecision.Single;
        return FirstChunk(chunks, singleType);
    }

    private static void ParseMeta(
        PlexData data, byte[] payload, ushort majorVersion)
    {
        int fixedLength = majorVersion == 2 ? 36 : 40;
        if (payload.Length < fixedLength)
        {
            throw new InvalidDataException(
                "META chunk is too short: " + payload.Length + " bytes.");
        }
        data.Dimension = BitConverter.ToInt32(payload, 0);
        uint reserved = BitConverter.ToUInt32(payload, 4);
        if (reserved != 0)
        {
            throw new InvalidDataException(
                "META reserved field must be zero: " + reserved);
        }
        data.VertexCount = BitConverter.ToUInt64(payload, 8);
        data.CreationTime = BitConverter.ToUInt64(payload, 16);
        data.ModifiedTime = BitConverter.ToUInt64(payload, 24);
        uint softwareLength;
        int softwareOffset;
        if (majorVersion == 2)
        {
            softwareLength = BitConverter.ToUInt32(payload, 32);
            softwareOffset = 36;
        }
        else
        {
            // Version 1: precision flag byte at 32, padding, then the
            // software name length at 36. The flag is the default for
            // all chunks; the chunk types actually present override
            // it for the chunks that exist.
            PlexPrecision precision = payload[32] == 1
                ? PlexPrecision.Double
                : PlexPrecision.Single;
            data.VertexPrecision = precision;
            data.NormalPrecision = precision;
            data.CenterPrecision = precision;
            softwareLength = BitConverter.ToUInt32(payload, 36);
            softwareOffset = 40;
        }
        if ((ulong)softwareLength !=
            (ulong)(payload.Length - softwareOffset))
        {
            throw new InvalidDataException(
                "META chunk is " + payload.Length +
                " bytes, expected exactly " +
                ((ulong)softwareOffset + softwareLength) +
                " (fixed part plus software name).");
        }
        try
        {
            data.SoftwareName = StrictUtf8.GetString(
                payload, softwareOffset, (int)softwareLength);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException(
                "META software name is not valid UTF-8.",
                exception);
        }
    }

    private static List<uint[]> ParseFace(
        byte[] payload, int dimension, ulong vertexCount)
    {
        if (payload.Length < 8)
            throw new InvalidDataException("FACE chunk is too short.");
        ulong facetCount = BitConverter.ToUInt64(payload, 0);
        ulong perFacet = (ulong)dimension * 4UL;
        if (facetCount > (ulong.MaxValue - 8UL) / perFacet)
        {
            throw new InvalidDataException(
                "FACE payload size overflows.");
        }
        ulong expected = 8UL + facetCount * perFacet;
        if ((ulong)payload.Length != expected)
        {
            throw new InvalidDataException(
                "FACE chunk is " + payload.Length +
                " bytes, expected exactly " + expected + ".");
        }
        if (facetCount > int.MaxValue)
        {
            throw new InvalidDataException(
                "Facet count " + facetCount +
                " is too large for this implementation.");
        }
        var facets = new List<uint[]>((int)facetCount);
        for (int i = 0; i < (int)facetCount; i++)
        {
            var indices = new uint[dimension];
            for (int j = 0; j < dimension; j++)
            {
                long offset = 8L + ((long)i * dimension + j) * 4L;
                uint index =
                    BitConverter.ToUInt32(payload, (int)offset);
                if (index >= vertexCount)
                {
                    throw new InvalidDataException(
                        "Facet " + i + " contains vertex index " +
                        index + " outside the vertex count " +
                        vertexCount + ".");
                }
                indices[j] = index;
            }
            facets.Add(indices);
        }
        return facets;
    }

    private static List<PlexVector> ParseVectors(
        RawChunk chunk, int count, int dimension,
        PlexPrecision precision, bool rejectZero)
    {
        bool isDouble = precision == PlexPrecision.Double;
        int elementSize = isDouble ? 8 : 4;
        ulong perVector =
            (ulong)dimension * (ulong)elementSize;
        if (perVector != 0 &&
            (ulong)count > ulong.MaxValue / perVector)
        {
            throw new InvalidDataException(
                chunk.Type + " payload size overflows.");
        }
        ulong expected = (ulong)count * perVector;
        if ((ulong)chunk.Payload.Length != expected)
        {
            throw new InvalidDataException(
                chunk.Type + " chunk is " + chunk.Payload.Length +
                " bytes, expected exactly " + expected + ".");
        }
        var vectors = new List<PlexVector>(count);
        for (int i = 0; i < count; i++)
        {
            var vector = new PlexVector(dimension);
            bool allZero = true;
            for (int j = 0; j < dimension; j++)
            {
                long offset =
                    ((long)i * dimension + j) * elementSize;
                double value = isDouble
                    ? BitConverter.ToDouble(chunk.Payload, (int)offset)
                    : BitConverter.ToSingle(chunk.Payload, (int)offset);
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    throw new InvalidDataException(
                        chunk.Type + " vector " + i +
                        " coordinate " + j +
                        " is not finite: " + value + ".");
                }
                if (value != 0.0)
                    allZero = false;
                vector.Coordinates[j] = value;
            }
            if (rejectZero && allZero)
            {
                throw new InvalidDataException(
                    chunk.Type + " vector " + i +
                    " is the zero vector.");
            }
            vectors.Add(vector);
        }
        return vectors;
    }

    private static PlexVector ComputeCenter(
        List<PlexVector> vertices, uint[] indices, int dimension)
    {
        // Indices were already range-checked in ParseFace.
        var center = new PlexVector(dimension);
        foreach (uint index in indices)
        {
            for (int j = 0; j < dimension; j++)
                center.Coordinates[j] +=
                    vertices[(int)index].Coordinates[j] / dimension;
        }
        for (int j = 0; j < dimension; j++)
        {
            if (double.IsNaN(center.Coordinates[j]) ||
                double.IsInfinity(center.Coordinates[j]))
            {
                throw new InvalidDataException(
                    "Computed facet center is not finite.");
            }
        }
        return center;
    }

    #endregion
}
