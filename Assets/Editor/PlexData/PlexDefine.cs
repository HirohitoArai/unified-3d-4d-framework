using System;
using System.Collections.Generic;

// Enumeration for indicating data precision
public enum PlexPrecision
{
    Single, // Single Precision (float)
    Double  // double precision (double)
}

// A class that represents an N-dimensional vector
public class PlexVector
{
    // Always store as double and convert precision when saving
    public double[] Coordinates;

    public PlexVector(int dimension)
    {
        // Consider the unusual case where the dimension becomes negative, and make it safe.
        if (dimension < 0) dimension = 0;
        Coordinates = new double[dimension];
    }
}

// A class that represents one facet
public class PlexFacet
{
    // Changed to uint because the specification uses uint (4 bytes)
    public uint[] Indices;

    public PlexVector Normal;
    public PlexVector Center; // Optional

    public PlexFacet(int dimension)
    {
        if (dimension < 0) dimension = 0;
        Indices = new uint[dimension];
    }
}

// A chunk this implementation does not interpret. The raw payload is
// retained so that writing the data back preserves the chunk.
public class PlexUnknownChunk
{
    // Exactly 4 printable ASCII characters (0x20-0x7E), and not one
    // of the known chunk types. A newly created custom chunk must
    // also contain at least one lowercase letter (identifiers
    // without one are reserved for standard chunks); a chunk
    // retained from a file is exempt, so future standard chunks
    // survive a read/write round trip. See Position.
    public string Type;
    public byte[] Payload;

    // Index of this chunk among all chunks in the file it was read
    // from, or -1 when it did not come from a file. On write, the
    // unknown chunks keep their relative order and, when these
    // positions are increasing in list order, are put back at their
    // original positions among the known chunks (which are written
    // in canonical order).
    public int Position = -1;
}

public class PlexData
{
    // Fields in the META chunk (fixed length 36 bytes in version 2;
    // version 1 files, which are still read, have a 40-byte fixed part)
    public int Dimension;
    public ulong VertexCount; // The total number of vertices to read from the META chunk
    public ulong CreationTime; // Unix Time Stamp
    public ulong ModifiedTime; // Unix Time Stamp

    // Precision is chosen independently per chunk in version 2.
    public PlexPrecision VertexPrecision = PlexPrecision.Single;
    public PlexPrecision NormalPrecision = PlexPrecision.Single;
    public PlexPrecision CenterPrecision = PlexPrecision.Single;

    // Legacy single precision flag (version 1 had one flag for all
    // chunks). Setting it sets all three per-chunk precisions;
    // getting it returns the vertex precision, so use the per-chunk
    // fields when the precisions differ.
    public PlexPrecision Precision
    {
        get { return VertexPrecision; }
        set
        {
            VertexPrecision = value;
            NormalPrecision = value;
            CenterPrecision = value;
        }
    }

    public string SoftwareName = ""; // Variable length data following LSoftware

    // MeshData
    public List<PlexVector> Vertices = new List<PlexVector>();
    public List<PlexFacet> Facets = new List<PlexFacet>();

    // Whether the facet centers come from a CENT/CNTD chunk. When a
    // file has no center chunk, the centers are computed as facet
    // vertex means on read and this is false, so writing the data
    // back does not add a center chunk.
    public bool HasCenterChunk = true;

    // Unknown chunks retained from the file that was read, in file
    // order, with their raw payloads. They are written back keeping
    // their relative order (see PlexUnknownChunk.Position). The JSON
    // form has no place for them, so conversion through JSON drops
    // them.
    public List<PlexUnknownChunk> UnknownChunks =
        new List<PlexUnknownChunk>();

    public PlexData()
    {
        // Conversion is a plain transfer of values: nothing is
        // invented here. In particular the creation/modified times
        // are not set to the conversion time and the software name
        // is not set to a fixed name; the defaults are 0 and empty,
        // the same defaults the JSON form uses for absent fields.
        CreationTime = 0;
        ModifiedTime = 0;
        SoftwareName = "";
    }
}
