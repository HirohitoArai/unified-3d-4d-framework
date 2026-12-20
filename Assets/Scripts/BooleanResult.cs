using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

// Shared construction of Boolean operation results.
//
// The normal Play-mode path (BooleanManager3D/4D menus) and the paper
// benchmark path select output facets, flip the difference normals and
// build the display/save mesh through these methods, so both paths
// produce the same result from the same classified facet sets.
//
// Numbering choice (recorded 2026-12-18): a Boolean result facet has
// no vertex IDs of its own, so each facet gets its own vertex slots
// (facet i owns vertices i*N .. i*N+N-1, in the facet's own vertex
// order), exactly like the benchmark display mesh. No approximate
// vertex merging is applied on the save path: merging vertices whose
// coordinates merely fall in the same 1e-4 cell can give one facet
// the same index twice and move its vertices. Two slots may hold
// exactly equal coordinates; they stay distinct IDs, as they were
// distinct facet corners. Data that already has IDs (MeshData assets,
// Plex files) keeps them through the Editor converters and never
// passes through here.
public static class BooleanResult
{
    // Output facets for one operation from the four classified sets
    // left by CutMeshes(). Difference is B - A: the A-inside-B facets
    // become the inner wall, so their normals are flipped.
    public static List<Geometry3D.FacetData3D> Select3D(
        HashSet<Geometry3D.FacetData3D> aInB,
        HashSet<Geometry3D.FacetData3D> aOutB,
        HashSet<Geometry3D.FacetData3D> bInA,
        HashSet<Geometry3D.FacetData3D> bOutA,
        string operationName)
    {
        var list = new List<Geometry3D.FacetData3D>();
        switch (operationName)
        {
            case "Union":
                list.AddRange(aOutB);
                list.AddRange(bOutA);
                break;
            case "Intersection":
                list.AddRange(aInB);
                list.AddRange(bInA);
                break;
            case "Difference":
                foreach (var facet in aInB)
                    list.Add(new Geometry3D.FacetData3D(
                        facet.FacetVert, -facet.FacetNormal));
                list.AddRange(bOutA);
                break;
            default:
                throw new ArgumentException(
                    "Unknown Boolean operation: " + operationName,
                    nameof(operationName));
        }
        return list;
    }

    public static List<Geometry4D.FacetData4D> Select4D(
        HashSet<Geometry4D.FacetData4D> aInB,
        HashSet<Geometry4D.FacetData4D> aOutB,
        HashSet<Geometry4D.FacetData4D> bInA,
        HashSet<Geometry4D.FacetData4D> bOutA,
        string operationName)
    {
        var list = new List<Geometry4D.FacetData4D>();
        switch (operationName)
        {
            case "Union":
                list.AddRange(aOutB);
                list.AddRange(bOutA);
                break;
            case "Intersection":
                list.AddRange(aInB);
                list.AddRange(bInA);
                break;
            case "Difference":
                foreach (var facet in aInB)
                    list.Add(new Geometry4D.FacetData4D(
                        facet.FacetVert, -facet.FacetNormal));
                list.AddRange(bOutA);
                break;
            default:
                throw new ArgumentException(
                    "Unknown Boolean operation: " + operationName,
                    nameof(operationName));
        }
        return list;
    }

    // Display/save mesh from result facets, one vertex slot per facet
    // corner (see the numbering note above). Coordinates and normals
    // are copied unchanged; facet vertex order is preserved.
    public static MeshData3D ToMeshData3D(
        IReadOnlyList<Geometry3D.FacetData3D> facets)
    {
        var data = ScriptableObject.CreateInstance<MeshData3D>();
        data.Vertices = new Vector3[facets.Count * 3];
        data.SurfaceFaces = new Core.FacetInfo3D[facets.Count];
        for (int i = 0; i < facets.Count; i++)
        {
            var facet = facets[i];
            if (facet.FacetVert == null || facet.FacetVert.Length != 3)
                throw new InvalidOperationException(
                    "Boolean result facet " + i +
                    " does not have exactly 3 vertices.");
            for (int j = 0; j < 3; j++)
                data.Vertices[i * 3 + j] = facet.FacetVert[j];
            data.SurfaceFaces[i] = Core.FacetInfo3D.Ordered(
                i * 3, i * 3 + 1, i * 3 + 2, facet.FacetNormal);
        }
        return data;
    }

    public static MeshData4D ToMeshData4D(
        IReadOnlyList<Geometry4D.FacetData4D> facets)
    {
        var data = ScriptableObject.CreateInstance<MeshData4D>();
        data.Vertices = new Vector4[facets.Count * 4];
        data.SurfaceFaces = new Core.FacetInfo4D[facets.Count];
        for (int i = 0; i < facets.Count; i++)
        {
            var facet = facets[i];
            if (facet.FacetVert == null || facet.FacetVert.Length != 4)
                throw new InvalidOperationException(
                    "Boolean result facet " + i +
                    " does not have exactly 4 vertices.");
            for (int j = 0; j < 4; j++)
                data.Vertices[i * 4 + j] = facet.FacetVert[j];
            data.SurfaceFaces[i] = Core.FacetInfo4D.Ordered(
                i * 4, i * 4 + 1, i * 4 + 2, i * 4 + 3,
                facet.FacetNormal);
        }
        return data;
    }

    // Plex JSON form of a result, the same form the Editor converter
    // (Assets/Mesh Data/JSON to ScriptableObject) reads and the
    // ScriptableObject-to-JSON menu writes: dimension, vertices,
    // facets with indices/normal/center. Written here in the runtime
    // assembly because the converter classes are Editor-only; the
    // values are the face-slot mesh above, so saving and displaying
    // a result cannot drift apart. An empty result is written as an
    // explicit empty mesh (no vertices, no facets).
    public static string ToPlexJson3D(
        IReadOnlyList<Geometry3D.FacetData3D> facets)
    {
        var json = new StringBuilder();
        json.Append("{\n  \"dimension\": 3,\n");
        AppendPlexHeader(json);
        json.Append("  \"vertices\": [");
        for (int i = 0; i < facets.Count; i++)
        {
            var facet = facets[i];
            if (facet.FacetVert == null || facet.FacetVert.Length != 3)
                throw new InvalidOperationException(
                    "Boolean result facet " + i +
                    " does not have exactly 3 vertices.");
            for (int j = 0; j < 3; j++)
            {
                if (i > 0 || j > 0) json.Append(',');
                json.Append("\n    [");
                AppendNumber(json, facet.FacetVert[j].x);
                json.Append(", ");
                AppendNumber(json, facet.FacetVert[j].y);
                json.Append(", ");
                AppendNumber(json, facet.FacetVert[j].z);
                json.Append(']');
            }
        }
        json.Append(facets.Count > 0 ? "\n  ],\n" : "],\n");
        json.Append("  \"facets\": [");
        for (int i = 0; i < facets.Count; i++)
        {
            var facet = facets[i];
            if (i > 0) json.Append(',');
            json.Append("\n    {\"indices\": [");
            json.Append(i * 3).Append(", ")
                .Append(i * 3 + 1).Append(", ")
                .Append(i * 3 + 2);
            json.Append("], \"normal\": [");
            AppendNumber(json, facet.FacetNormal.x);
            json.Append(", ");
            AppendNumber(json, facet.FacetNormal.y);
            json.Append(", ");
            AppendNumber(json, facet.FacetNormal.z);
            // Same center the asset converter derives: vertex mean.
            Vector3 center = (facet.FacetVert[0] + facet.FacetVert[1]
                              + facet.FacetVert[2]) / 3f;
            json.Append("], \"center\": [");
            AppendNumber(json, center.x);
            json.Append(", ");
            AppendNumber(json, center.y);
            json.Append(", ");
            AppendNumber(json, center.z);
            json.Append("]}");
        }
        json.Append(facets.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
        return json.ToString();
    }

    public static string ToPlexJson4D(
        IReadOnlyList<Geometry4D.FacetData4D> facets)
    {
        var json = new StringBuilder();
        json.Append("{\n  \"dimension\": 4,\n");
        AppendPlexHeader(json);
        json.Append("  \"vertices\": [");
        for (int i = 0; i < facets.Count; i++)
        {
            var facet = facets[i];
            if (facet.FacetVert == null || facet.FacetVert.Length != 4)
                throw new InvalidOperationException(
                    "Boolean result facet " + i +
                    " does not have exactly 4 vertices.");
            for (int j = 0; j < 4; j++)
            {
                if (i > 0 || j > 0) json.Append(',');
                json.Append("\n    [");
                AppendNumber(json, facet.FacetVert[j].x);
                json.Append(", ");
                AppendNumber(json, facet.FacetVert[j].y);
                json.Append(", ");
                AppendNumber(json, facet.FacetVert[j].z);
                json.Append(", ");
                AppendNumber(json, facet.FacetVert[j].w);
                json.Append(']');
            }
        }
        json.Append(facets.Count > 0 ? "\n  ],\n" : "],\n");
        json.Append("  \"facets\": [");
        for (int i = 0; i < facets.Count; i++)
        {
            var facet = facets[i];
            if (i > 0) json.Append(',');
            json.Append("\n    {\"indices\": [");
            json.Append(i * 4).Append(", ")
                .Append(i * 4 + 1).Append(", ")
                .Append(i * 4 + 2).Append(", ")
                .Append(i * 4 + 3);
            json.Append("], \"normal\": [");
            AppendNumber(json, facet.FacetNormal.x);
            json.Append(", ");
            AppendNumber(json, facet.FacetNormal.y);
            json.Append(", ");
            AppendNumber(json, facet.FacetNormal.z);
            json.Append(", ");
            AppendNumber(json, facet.FacetNormal.w);
            // Same center the asset converter derives: vertex mean.
            Vector4 center = (facet.FacetVert[0] + facet.FacetVert[1]
                              + facet.FacetVert[2] + facet.FacetVert[3])
                             / 4f;
            json.Append("], \"center\": [");
            AppendNumber(json, center.x);
            json.Append(", ");
            AppendNumber(json, center.y);
            json.Append(", ");
            AppendNumber(json, center.z);
            json.Append(", ");
            AppendNumber(json, center.w);
            json.Append("]}");
        }
        json.Append(facets.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
        return json.ToString();
    }

    // Plain-transfer defaults, matching the Editor converter: no
    // software name, no conversion-time stamp, single precision
    // (the result coordinates are float).
    private static void AppendPlexHeader(StringBuilder json)
    {
        json.Append("  \"softwarename\": \"\",\n");
        json.Append("  \"creationtime\": 0,\n");
        json.Append("  \"modifiedtime\": 0,\n");
        json.Append("  \"vertexprecision\": \"single\",\n");
        json.Append("  \"normalprecision\": \"single\",\n");
        json.Append("  \"centerprecision\": \"single\",\n");
    }

    // Round-trippable float text, so reading the JSON back gives the
    // exact float that was written. Non-finite values have no JSON
    // form and are rejected instead of being written as invalid JSON.
    private static void AppendNumber(StringBuilder json, float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value))
            throw new InvalidOperationException(
                "Boolean result contains a non-finite coordinate: "
                + value.ToString(CultureInfo.InvariantCulture));
        json.Append(value.ToString("R", CultureInfo.InvariantCulture));
    }
}
