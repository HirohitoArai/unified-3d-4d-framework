// PaperBenchmarkCommon.cs
// Shared helpers for the paper benchmark tools (PaperBenchmark,
// GridAblationBenchmark, RenderBenchmark): building input
// shapes from PaperObjects4D and selecting Boolean output facets.
//
// Behavior note: the callers historically differed in small details
// (hide flags, whether the object starts inactive, whether
// InitializeData is invoked, which character transform is set).
// Those differences are kept as parameters so that refactoring does
// not change any existing measurement.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using FacetData4D = Geometry4D.FacetData4D;

public static class PaperBenchmarkCommon
{
    const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Instance;

    public static PaperObjects4D.ObjectData Obj4D(string name)
    {
        switch (name)
        {
            case "Cube": return PaperObjects4D.Cube();
            case "Pole": return PaperObjects4D.Pole();
            case "Random": return PaperObjects4D.Random();
            default: return PaperObjects4D.HollowCube();
        }
    }

    public static void SetPrivate(object o, string name, object v) =>
        o.GetType().GetField(name, BF).SetValue(o, v);

    public static object GetPrivate(object o, string name) =>
        o.GetType().GetField(name, BF).GetValue(o);

    // MeshData4D for an input object, vertices shifted by `shift`.
    // Facet indices are assigned by direct field assignment: the
    // Core.FacetInfo4D constructor sorts the indices, which would
    // change the facet vertex order of the data.
    public static MeshData4D MakeMeshData4D(PaperObjects4D.ObjectData data,
                                            Vector4 shift,
                                            bool hideAndDontSave = false)
    {
        var md = ScriptableObject.CreateInstance<MeshData4D>();
        if (hideAndDontSave) md.hideFlags = HideFlags.HideAndDontSave;
        md.Vertices = new Vector4[data.VertexCount];
        for (int i = 0; i < data.VertexCount; i++)
            md.Vertices[i] = new Vector4(data.Vertices[i * 4], data.Vertices[i * 4 + 1],
                                         data.Vertices[i * 4 + 2], data.Vertices[i * 4 + 3]) + shift;
        md.SurfaceFaces = new Core.FacetInfo4D[data.FacetCount];
        for (int i = 0; i < data.FacetCount; i++)
        {
            var fi = new Core.FacetInfo4D();
            fi.V0 = data.FacetIndices[i * 4];
            fi.V1 = data.FacetIndices[i * 4 + 1];
            fi.V2 = data.FacetIndices[i * 4 + 2];
            fi.V3 = data.FacetIndices[i * 4 + 3];
            fi.Normal = new Vector4(data.FacetNormals[i * 4], data.FacetNormals[i * 4 + 1],
                                    data.FacetNormals[i * 4 + 2], data.FacetNormals[i * 4 + 3]);
            md.SurfaceFaces[i] = fi;
        }
        return md;
    }

    // MeshData4D from Boolean output facets (vertices duplicated per
    // facet). Shared with the normal save path (BooleanResult), so
    // the displayed mesh and the saved mesh are built the same way.
    public static MeshData4D MakeMeshDataFromFacets(List<FacetData4D> facets) =>
        BooleanResult.ToMeshData4D(facets);

    // RenderMesh4D holding an input object. The created GameObject is
    // appended to `created` for later destruction by the caller.
    // character == null: the object's own Transform4D is used as both
    // object and character transform (PaperBenchmark form).
    // character != null: only _characterTransform is set to it
    // (RenderBenchmark form).
    public static RenderMesh4D MakeRender4D(PaperObjects4D.ObjectData data,
                                            Vector4 shift,
                                            List<GameObject> created,
                                            string objectName,
                                            Transform4D character = null,
                                            bool hideAndDontSave = false,
                                            bool startInactive = false,
                                            bool initializeData = false)
    {
        var go = new GameObject(objectName);
        if (hideAndDontSave) go.hideFlags = HideFlags.HideAndDontSave;
        created.Add(go);
        if (startInactive) go.SetActive(false);
        go.AddComponent<MeshFilter>();
        go.AddComponent<MeshRenderer>();
        var tr4 = go.AddComponent<Transform4D>();
        var rm = go.AddComponent<RenderMesh4D>();
        if (character == null)
        {
            SetPrivate(rm, "_objectTransform", tr4);
            SetPrivate(rm, "_characterTransform", tr4);
        }
        else
        {
            SetPrivate(rm, "_characterTransform", character);
        }
        SetPrivate(rm, "_meshData", MakeMeshData4D(data, shift, hideAndDontSave));
        if (initializeData)
            typeof(RenderMesh4D).GetMethod("InitializeData", BF).Invoke(rm, null);
        return rm;
    }

    // The four classification sets left in the manager by CutMeshes().
    public static HashSet<FacetData4D> ResultSet(BooleanManager4D mgr, string name) =>
        (HashSet<FacetData4D>)typeof(BooleanManager4D).GetField(name, BF).GetValue(mgr);

    // Output facets for one operation. Difference is B - A (inner wall
    // normals flipped), matching the paper conditions. Shared with
    // the normal Play-mode path through BooleanResult.Select4D.
    public static List<FacetData4D> SelectOutput(BooleanManager4D mgr, string op) =>
        BooleanResult.Select4D(
            ResultSet(mgr, "_AinB"), ResultSet(mgr, "_AoutB"),
            ResultSet(mgr, "_BinA"), ResultSet(mgr, "_BoutA"), op);

    public static Action CutAction(BooleanManager4D mgr) =>
        (Action)Delegate.CreateDelegate(typeof(Action), mgr,
            typeof(BooleanManager4D).GetMethod("CutMeshes", BF));
}
